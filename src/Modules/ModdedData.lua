-- evryBuild - POB for LocalExile
--
-- Module: Modded Data
-- What the mods of a LocalExile server change: passives, masteries, ascendancies, uniques, bases, modifiers and gems.
-- The server mod evryBuild Sync writes it to data/mods/evrybuildsync/modded.json with the values the server ends up with,
-- so changes on top of each other are already worked out. Here it becomes a tree version of its own, "3.29 Modded", which
-- is the latest one while there is such a file. Items, bases and modifiers have no version: they are the server's in every
-- build. Gems, the tree and the characters' own stats follow the version of the tree.
--
local pairs = pairs
local ipairs = ipairs
local type = type
local tonumber = tonumber
local t_insert = table.insert
local t_remove = table.remove
local t_sort = table.sort
local t_concat = table.concat
local m_abs = math.abs
local m_max = math.max
local m_min = math.min
local m_floor = math.floor

local M = { }
M.format = 1
M.fileName = "mods/evrybuildsync/modded.json"
M.maxSize = 64 * 1024 * 1024
-- The most prefixes and suffixes an item can be crafted with here; the game has 6.
M.maxAffixes = 6

-- A version ending in this is the bundled one before it, changed.
local suffix = "_modded"

---The bundled tree version of another: 3_29 for 3_29_modded, itself for the others.
---@param treeVersion string
---@return string
function M.BaseVersion(treeVersion)
	return (treeVersion:gsub(suffix.."$", ""))
end

---The version to open a saved tree with: a modded one is the bundled one without the mods' data.
function M.Available(treeVersion)
	if treeVersion and not treeVersions[treeVersion] then
		return M.BaseVersion(treeVersion)
	end
	return treeVersion
end

---Whether a tree is of the latest version or of another form of it (ruthless, alternate).
function M.IsLatest(treeVersion)
	return treeVersion == latestTreeVersion or treeVersion:match("^"..baseTreeVersion.."_") ~= nil
end

---The version to convert a tree to. One of another form of the latest version (ruthless) stays that; for the ones of older
---versions, converting looks for the form itself, as it can be for several trees.
function M.LatestLike(treeVersion)
	local form = M.BaseVersion(treeVersion):match("^"..baseTreeVersion.."(_.+)$")
	return form and treeVersions[baseTreeVersion..form] and baseTreeVersion..form or latestTreeVersion
end

-- ---- What the entries look like ----

-- Everything is checked against this before it is used: evryBuild calculates with these values in many places, where one of
-- another kind would only be noticed later.
local shape = { }

local function wholeNumber(value) return type(value) == "number" and value % 1 == 0 end

function shape.number(value) return type(value) == "number" and m_abs(value) < 1e10 end
function shape.whole(value) return shape.number(value) and wholeNumber(value) end
function shape.count(value) return shape.whole(value) and value >= 0 end
-- The game's own are 16 bits, and a build is saved with them.
function shape.passive(value) return shape.whole(value) and value > 0 and value < 65536 end
function shape.positive(value) return shape.number(value) and value > 0 end
function shape.text(value) return type(value) == "string" end
function shape.truth(value) return type(value) == "boolean" end

local function fits(value, wanted, optional)
	return value == nil and optional or value ~= nil and wanted(value)
end

local function list(of, length)
	return function(value)
		if type(value) ~= "table" or length and #value ~= length then return false end
		local count = 0
		for _, one in pairs(value) do
			count = count + 1
			if not of(one) then return false end
		end
		return count == #value
	end
end

local function map(of)
	return function(value)
		if type(value) ~= "table" then return false end
		for key, one in pairs(value) do
			if type(key) ~= "string" or not of(one) then return false end
		end
		return true
	end
end

-- Fields with a "?" can be missing.
local function record(fields)
	return function(value)
		if type(value) ~= "table" then return false end
		for name, of in pairs(fields) do
			local field = name:gsub("%?$", "")
			if not fits(value[field], of, field ~= name) then return false, field end
		end
		return true
	end
end

local function pair(first, second)
	return function(value) return type(value) == "table" and first(value[1]) and second(value[2]) end
end

-- {id, value} or {id, lowest, highest}
local function stat(value)
	return type(value) == "table" and shape.text(value[1]) and shape.number(value[2]) and fits(value[3], shape.number, true)
end
local stats = list(stat)
local texts = list(shape.text)
local modifier = record({ id = shape.text, stats = stats, ["tags?"] = texts })
local modifiers = list(modifier)
local weights = list(pair(shape.text, shape.number))
local roll = list(shape.number, 2)

local shapes = {
	ascendancies = record({ name = shape.text, character = shape.text }),
	classes = record({ strength = shape.count, dexterity = shape.count, intelligence = shape.count, life = shape.number, mana = shape.number }),
	passives = record({
		skill = shape.passive, name = shape.text, stats = stats, ["at?"] = list(shape.number, 4), ["links?"] = list(shape.whole), ["icon?"] = shape.text,
		["points?"] = shape.count, ["ascendancy?"] = shape.text, ["flavour?"] = shape.text, ["mastery?"] = shape.text, ["notable?"] = shape.truth,
		["keystone?"] = shape.truth, ["socket?"] = shape.truth, ["choice?"] = shape.truth, ["option?"] = shape.truth, ["ascendancyStart?"] = shape.truth,
	}),
	masteries = record({ effect = shape.whole, stats = stats }),
	cluster = record({ thousand = shape.number }),
	modifiers = record({
		name = shape.text, domain = shape.whole, type = shape.whole, level = shape.count, group = shape.text, stats = stats,
		["weights?"] = weights, ["multipliers?"] = weights, ["tags?"] = texts,
	}),
	bases = record({
		name = shape.text, class = shape.text, tags = texts, level = shape.count, requires = list(shape.count, 3), implicits = modifiers,
		["affixes?"] = list(shape.count, 2),
		["weapon?"] = record({ min = shape.count, max = shape.count, critical = shape.count, time = shape.positive, range = shape.count }),
		["armour?"] = record({ armour = roll, evasion = roll, energyShield = roll, ward = roll, block = shape.count }),
		["flask?"] = record({ life = shape.number, mana = shape.number, seconds = shape.number, used = shape.number, max = shape.number, ["stats?"] = stats }),
		["tincture?"] = record({ manaBurn = shape.number, cooldown = shape.number }),
	}),
	baseLevels = record({ name = shape.text, level = shape.count }),
	uniques = record({
		name = shape.text, base = shape.text, implicits = modifiers, mods = modifiers, ["limit?"] = shape.count, ["corrupted?"] = shape.truth, ["corruptedImplicit?"] = shape.truth, ["influences?"] = shape.text,
		["groups?"] = list(record({ count = shape.count, options = modifiers, ["section?"] = shape.text })),
		["variants?"] = list(record({ ["name?"] = shape.text, ["base?"] = shape.text, mods = modifiers, ["implicits?"] = modifiers })),
	}),
	uniqueLevels = record({ name = shape.text, base = shape.text, level = shape.count }),
	foulborn = record({ pairs = list(pair(shape.text, modifier)) }),
	-- What a number after ":" is left out for is 0 at every level, a cost multiplier too: Mjolner's gem has that one in the game.
	skills = record({
		cast = shape.count, ["quality?"] = weights,
		stats = map(function(value) return shape.number(value) or list(shape.number)(value) end),
	}),
}

local attributeNames = { strength = "Str", dexterity = "Dex", intelligence = "Int" }
local grantsShape = record({
	["player?"] = list(record({ ["class?"] = shape.text, ["ascendancies?"] = texts, stats = stats })),
	["attributes?"] = map(map(pair(shape.number, shape.positive))),
	["attributeStats?"] = list(record({ attribute = function(value) return attributeNames[value] ~= nil end, per = shape.positive, stats = stats })),
})

-- Leaves out what isn't as it should be; the game's stays in its place.
local function dropUnfit(entries, wanted, name)
	for id, entry in pairs(entries) do
		local ok, field = wanted(entry)
		if type(id) ~= "string" or not ok then
			ConPrintf("Modded data: %s %s is left out: %s", name, tostring(id), field and "its "..field.." can't be read" or "it can't be read")
			entries[id] = nil
		end
	end
end

-- ---- Finding and reading the file ----

local function readFile(path, maxSize)
	local file = io.open(path, "rb")
	if not file then return end
	local size = file:seek("end")
	file:seek("set")
	local text = size and size <= (maxSize or M.maxSize) and file:read("*a") or nil
	file:close()
	return text, size
end

-- Where the settings are, worked out as Main.lua does; it isn't known yet when the versions are.
local function userFolder()
	if launch.devMode or (GetScriptPath() == GetRuntimePath() and not launch.installedMode and not launch.appImage) then
		return GetScriptPath().."/"
	end
	local path = GetUserPath()
	return path and path.."/evryBuild/"
end

---The folder of the server's data, as chosen in the LocalExile dialogs.
---@return string?
function M.DataFolder(folder)
	-- As large as LocalExile.ReadPreferences takes it.
	local text = folder and readFile(folder.."LocalExile.json", 16384)
	local ok, preferences = pcall(require("dkjson").decode, text or "")
	if not ok or type(preferences) ~= "table" then return end
	local function chosen(key)
		return type(preferences[key]) == "string" and preferences[key]:match("%S") and preferences[key]:gsub("[/\\]+$", "")
	end
	local data = chosen("dataFolder")
	if data then return data end
	local database = chosen("database")
	return database and database:match("^(.*)[/\\]")
end

local function decode(text)
	local ok, value, _, err = pcall(require("dkjson").decode, text)
	if not ok then return nil, value end
	-- dkjson marks what was a list: one without entries looks like an object otherwise.
	if type(value) ~= "table" or type(value.changed) ~= "table" or (getmetatable(value.changed) or { }).__jsontype == "array" then
		return nil, err or "it is no list of changes"
	end
	if value.format ~= M.format then
		return nil, type(value.format) == "number" and value.format > M.format and "it is from a newer evryBuild Sync; update evryBuild" or "its format is unknown"
	end
	for name, entries in pairs(value.changed) do
		if shapes[name] and type(entries) == "table" then
			dropUnfit(entries, shapes[name], name)
		else
			value.changed[name] = nil
		end
		if value.changed[name] and not next(entries) then value.changed[name] = nil end
	end
	value.removed = type(value.removed) == "table" and value.removed or { }
	dropUnfit(value.removed, texts, "removed")
	value.grants = type(value.grants) == "table" and value.grants or { }
	dropUnfit(value.grants, grantsShape, "stats of")
	return value
end

local function filePath(folder)
	local path = os.getenv("EVRYBUILD_MODDED")
	if path then return path end
	local data = M.DataFolder(folder)
	return data and data.."/"..M.fileName
end

---Reads the file and, when mods change something, makes the modded version the latest one.
function M:Load()
	local path = filePath(userFolder())
	if not path then return end
	local size
	self.text, size = readFile(path)
	if not self.text then
		if size then self.error = "The changes of your mods could not be read: the file is too large" end
		return
	end
	self.loaded = self.text
	local snapshot, err = decode(self.text)
	if not snapshot then
		self.error = "The changes of your mods could not be read: "..tostring(err)
		ConPrintf("Modded data: %s: %s", path, tostring(err))
		return
	end
	if not (next(snapshot.changed) or next(snapshot.removed) or next(snapshot.grants)) then return end
	self.changed, self.removed = snapshot.changed, snapshot.removed
	for name, ids in pairs(snapshot.removed) do
		if not (name == "modifiers" or name == "uniques" or name == "foulborn") then
			ConPrintf("Modded data: still here, though the server has them no longer: %s %s", name, t_concat(ids, ", "))
		end
	end
	-- By the mod's id, so that what two mods set the same is always the last one's.
	self.grants = { }
	for id, grants in pairsSortByKey(snapshot.grants) do t_insert(self.grants, { id = id, grants = grants }) end
	self.version = baseTreeVersion..suffix
	local base = treeVersions[baseTreeVersion]
	treeVersions[self.version] = { display = base.display.." Modded", num = base.num, url = base.url }
	t_insert(treeVersionList, self.version)
	latestTreeVersion = self.version
	ConPrintf("Modded data: read %s", path)
end

---Whether there are other changes than those read: the server wrote them, or another database was chosen. Says so once
---for each time.
function M:HasChanged()
	local path = filePath(main.userPath)
	if not path then return false end
	local text = readFile(path)
	-- Another program can hold the file for a moment: it is gone when it is the next time too.
	self.missing = not text and not self.missing
	if self.missing or text == self.text then return false end
	self.text = text
	-- Changed back to what this program has.
	if text == self.loaded then return false end
	-- A server without changes writes the file too: that is nothing new to a program that has none.
	local snapshot = text and decode(text)
	return self.version ~= nil or snapshot ~= nil and (next(snapshot.changed) or next(snapshot.removed) or next(snapshot.grants)) ~= nil
end

local function kind(name)
	return M.changed and M.changed[name] or { }
end

local function removed(name)
	return M.removed and M.removed[name] or { }
end

-- Each entry by itself: one that can't be read leaves the game's in its place and never stops evryBuild from starting.
local function each(name, func)
	local ids = { }
	for id in pairs(kind(name)) do t_insert(ids, id) end
	t_sort(ids)
	for _, id in ipairs(ids) do
		local ok, err = pcall(func, id, kind(name)[id])
		if not ok then ConPrintf("Modded data: %s %s: %s", name, id, tostring(err)) end
	end
end

-- ---- Texts ----

-- The file of descriptions that only has a stat for tinctures or grafts.
local ownScopes
local function ownScope(name)
	if not ownScopes then
		ownScopes = { }
		local usual = LoadModule("Data/StatDescriptions/stat_descriptions")
		for _, scope in ipairs({ "tincture_stat_descriptions", "graft_stat_descriptions" }) do
			for stat in pairs(LoadModule("Data/StatDescriptions/"..scope)) do
				if type(stat) == "string" and not usual[stat] then ownScopes[stat] = ownScopes[stat] or scope end
			end
		end
	end
	return ownScopes[name]
end

---The lines of stats, as the game writes them.
---@param stats any[] {id, value} or {id, lowest, highest} each
---@param scope string?
---@return string[]
function M.Lines(stats, scope)
	local values = { }
	for _, stat in ipairs(stats or { }) do
		local min, max = stat[2], stat[3] or stat[2]
		local before = values[stat[1]]
		values[stat[1]] = { min = min + (before and before.min or 0), max = max + (before and before.max or 0) }
	end
	-- What only tinctures and grafts have is in files of their own, which go on with the usual one.
	for _, stat in ipairs(not scope and stats or { }) do scope = scope or ownScope(stat[1]) end
	local lines = data.describeStats(values, scope or "stat_descriptions")
	local out, class = { }, nil
	for _, line in ipairs(lines) do
		line = sanitiseText(line)
		-- Pure Talent: evryBuild reads the class in the line itself.
		local start, rest = line:match("^While your Passive Skill Tree connects to the (%a+)'s starting location, you gain:\n?(.*)$")
		if start then class, line = start, rest end
		if line ~= "" then
			t_insert(out, class and class..": "..line or line)
			class = nil
		end
	end
	return out
end

local function set(list)
	local out = { }
	for _, value in ipairs(list or { }) do out[value] = true end
	return out
end

-- ---- The passive tree ----

-- What some passives do to others is a buff of theirs, which their stats don't say: these lines stay when the stats change.
-- By the passive's number; only while it has its name.
local buffLines = {
	[13374] = { "Master of Metal", "You and nearby Allies deal 6 to 12 added Physical Damage for\neach Impale on Enemy" },
	[17315] = { "Overwhelm", "Nearby Enemies have -30% to Critical Strike Multiplier" },
	[19641] = { "Unwavering Crusade", "25% chance to Trigger Level 20 Summon Elemental Relic when you or a nearby Ally Kill an Enemy, or Hit a Rare or Unique Enemy" },
	[23225] = { "One Step Ahead", "Nearby Enemy Monsters' Action Speed is at most 90% of base value" },
	[24848] = { "Gathering Winds", "You and nearby Allies have Tailwind" },
	[25309] = { "Withering Presence", "Every second, inflict Withered on nearby Enemies for 15 seconds", "Nearby Hindered Enemies deal 15% reduced Damage over Time" },
	[27096] = { "Void Beacon", "Nearby Enemies have -20% to Cold Resistance", "Nearby Enemies have -20% to Chaos Resistance", "Nearby Enemies have 100% reduced Life Regeneration rate" },
	[34567] = { "Deadeye", "You and nearby Allies have Tailwind" },
	[40059] = { "Augury of Penitence", "Nearby Enemies take 16% increased Elemental Damage", "Nearby Enemies deal 8% less Elemental Damage" },
	[43962] = { "Inquisitor", "Nearby Enemies take 10% increased Elemental Damage" },
	[47630] = { "Frigid Wake", "Every 4 seconds, 50% chance to Freeze nearby Non-Frozen Enemies for 0.4 seconds", "Nearby Chilled Enemies deal 10% reduced Damage with Hits" },
	[51462] = { "Like Clockwork", "Nearby Enemies have 10% reduced Cooldown Recovery Rate" },
	[61355] = { "Ramako, Sun's Light", "Nearby Enemy Monsters' Fire Resistance against\nDamage over Time is -20% while you are Stationary" },
	[62634] = { "Replenishing Presence", "You and nearby Allies Regenerate 1.00% of Life per second" },
	[6778] = { "Trickster", "Nearby Enemy Monsters' Action Speed is at most 90% of base value" },
}

local function passiveLines(entry)
	local lines = M.Lines(entry.stats, "passive_skill_stat_descriptions")
	local points = tonumber(entry.points) or 0
	if points > 0 then
		t_insert(lines, "Grants "..points.." Passive Skill Point"..(points > 1 and "s" or ""))
	end
	local buffs = buffLines[entry.skill]
	if buffs and buffs[1] == entry.name then
		for i = 2, #buffs do t_insert(lines, buffs[i]) end
	end
	return lines
end

local function numbers(list)
	local out = { }
	for _, id in ipairs(list or { }) do out[tonumber(id)] = true end
	return out
end

local function dropNumber(list, id)
	for i = #(list or { }), 1, -1 do
		if tonumber(list[i]) == id then t_remove(list, i) end
	end
end

local function unlink(nodes, a, b)
	for one, other in pairs({ [a] = b, [b] = a }) do
		if nodes[one] then
			dropNumber(nodes[one].out, other)
			dropNumber(nodes[one]["in"], other)
		end
	end
end

local function neighbours(node)
	local all = numbers(node.out)
	for id in pairs(numbers(node["in"])) do all[id] = true end
	return all
end

-- Builds of other trees can have a jewel in it.
local function noLongerSocket(tree, node, id)
	if not node.isJewelSocket then return end
	tree.formerSockets = tree.formerSockets or { }
	t_insert(tree.formerSockets, id)
	node.isJewelSocket, node.expansionJewel = nil, nil
end

local function removeNode(tree, id)
	local node = tree.nodes[id]
	for other in pairs(neighbours(node)) do unlink(tree.nodes, id, other) end
	dropNumber(tree.groups[node.group] and tree.groups[node.group].nodes, id)
	noLongerSocket(tree, node, id)
	tree.nodes[id] = nil
end

-- A socket that only a cluster jewel in another one makes: the tree shown is without it.
local function inClusterJewel(node)
	return node and node.expansionJewel and node.expansionJewel.parent
end

-- A group with its centre there, which is made when there is none. Connections of an orbit are only drawn within one.
local function groupAt(tree, x, y, ascendancy)
	local last = 0
	for id, group in pairs(tree.groups) do
		last = m_max(last, id)
		local first = group.nodes[1] and tree.nodes[tonumber(group.nodes[1])]
		if m_abs(group.x - x) < 2 and m_abs(group.y - y) < 2 and first and first.ascendancyName == ascendancy then return id end
	end
	tree.groups[last + 1] = { x = x, y = y, orbits = { }, nodes = { } }
	return last + 1
end

local function placeNode(tree, id, x, y, orbit, index)
	local node = tree.nodes[id]
	local old = node.group and tree.groups[node.group]
	if not old or m_abs(old.x - x) > 2 or m_abs(old.y - y) > 2 then
		if old then dropNumber(old.nodes, id) end
		node.group = groupAt(tree, x, y, node.ascendancyName)
		t_insert(tree.groups[node.group].nodes, tostring(id))
	end
	node.orbit, node.orbitIndex = orbit, index
	local orbits = tree.groups[node.group].orbits
	if not isValueInArray(orbits, orbit) then t_insert(orbits, orbit) end
end

local function patchAscendancy(tree, id, entry)
	local rect = { }
	for number in tostring(entry.rect or ""):gmatch("%-?%d+") do t_insert(rect, tonumber(number)) end
	local r, g, b = tostring(entry.colour or ""):match("(%d+)%D+(%d+)%D+(%d+)")
	for _, class in pairs(tree.classes) do
		if class.name == entry.character then
			local ascendancy
			for _, own in ipairs(class.ascendancies) do
				if own.id == id then ascendancy = own end
			end
			if not ascendancy then
				ascendancy = { id = id }
				t_insert(class.ascendancies, ascendancy)
			end
			ascendancy.name = entry.name
			ascendancy.flavourText = tostring(entry.flavour or ""):gsub("\r", "")
			ascendancy.flavourTextColour = r and ("%02x%02x%02x"):format(m_min(r, 255), m_min(g, 255), m_min(b, 255)) or ascendancy.flavourTextColour or "ffffff"
			if #rect == 4 then
				ascendancy.flavourTextRect = { x = rect[1], y = rect[2], width = rect[3], height = rect[4] }
			end
			return
		end
	end
end

---Changes a tree as it was read from its file.
---@param tree PassiveTree
function M:PatchTree(tree)
	each("ascendancies", function(id, entry) patchAscendancy(tree, id, entry) end)
	each("classes", function(name, entry)
		for _, class in pairs(tree.classes) do
			if class.name == name then
				class.base_str, class.base_dex, class.base_int = entry.strength, entry.dexterity, entry.intelligence
				class.moddedLife, class.moddedMana = entry.life, entry.mana
			end
		end
	end)

	local known = { }
	for _, class in pairs(tree.classes) do
		for _, ascendancy in ipairs(class.ascendancies) do known[ascendancy.id] = true end
	end
	for _, ascendancy in pairs(tree.alternate_ascendancies or { }) do known[ascendancy.id] = true end
	-- Where each ascendancy starts here: its passives are placed from there.
	local starts = { }
	for _, node in pairs(tree.nodes) do
		if node.isAscendancyStart and tree.groups[node.group] then starts[node.ascendancyName] = tree.groups[node.group] end
	end

	-- Notables of old leagues, which only Forbidden Flame and Flesh give, are on their own.
	local alone = { }
	for id, node in pairs(tree.nodes) do
		if type(id) == "number" and not next(neighbours(node)) then alone[id] = true end
	end

	tree.clusterSkillStats = { }
	local linked = { }
	-- The starts first, for the others of a new ascendancy.
	local order = { }
	for id, entry in pairs(kind("passives")) do
		t_insert(order, { id = id, entry = entry })
	end
	t_sort(order, function(a, b)
		local first, second = a.entry.ascendancyStart and 0 or 1, b.entry.ascendancyStart and 0 or 1
		if first ~= second then return first < second end
		return a.id < b.id
	end)
	for _, change in ipairs(order) do
		local ok, err = pcall(function()
			local entry = change.entry
			local id = entry.skill
			local node = tree.nodes[id]
			local ascendancy = entry.ascendancy
			if change.id:find("^affliction_") then tree.clusterSkillStats[change.id] = passiveLines(entry) end
			-- Those with a place in the bundled tree and none on the server were taken out of it, which is how a mod gives an
			-- ascendancy other passives. One with no place in either is of a cluster jewel, or not used at all.
			if not entry.at then
				-- Cluster jewels need their proxies, and characters where they start.
				if node and node.group and not node.classStartIndex and not alone[id] and node.name ~= "Position Proxy" and not inClusterJewel(node) then
					removeNode(tree, id)
					linked[id] = nil
				elseif node then
					node.stats = passiveLines(entry)
				end
				return
			end
			if ascendancy and not known[ascendancy] then return end
			if inClusterJewel(node) then error("a socket of cluster jewels can't be put on the tree") end
			local inOrbit = tree.constants.skillsPerOrbit[entry.at[3] + 1]
			if not (inOrbit and wholeNumber(entry.at[4]) and entry.at[4] >= 0 and entry.at[4] < inOrbit) then
				error("no such place in the tree")
			end
			-- The server doesn't say which of its passives are a bloodline's: those keep their place.
			if node and node.ascendancyName and not ascendancy then
				if node.name ~= entry.name then node.formerName = node.name end
				node.name, node.stats, node.reminderText = entry.name, passiveLines(entry), nil
				return
			end
			-- An ascendancy that was not here is drawn where the server has it.
			local x, y = entry.at[1], entry.at[2]
			if entry.ascendancyStart then
				if starts[ascendancy] then x, y = starts[ascendancy].x, starts[ascendancy].y end
			elseif ascendancy then
				if not starts[ascendancy] then return end
				x, y = x + starts[ascendancy].x, y + starts[ascendancy].y
			end
			if not node then
				node = { skill = id, out = { }, ["in"] = { } }
				tree.nodes[id] = node
			elseif node.name ~= entry.name and node.ascendancyName == ascendancy then
				-- Items go on naming it as the game does.
				node.formerName = node.name
			end
			if not node.group and (node.isNotable or node.isKeystone) then
				node.clusterForm = { name = node.name, type = node.isKeystone and "Keystone" or "Notable" }
			end
			node.name, node.stats, node.reminderText = entry.name, passiveLines(entry), nil
			if type(entry.icon) == "string" then node.icon = entry.icon:gsub("%.dds$", ".png") end
			node.ascendancyName = ascendancy
			node.isNotable, node.isKeystone = entry.notable, entry.keystone
			if not entry.socket then noLongerSocket(tree, node, id) end
			node.isJewelSocket, node.isAscendancyStart = entry.socket, entry.ascendancyStart
			node.isMultipleChoice, node.isMultipleChoiceOption = entry.choice, entry.option
			node.grantedPassivePoints = entry.points
			node.flavourText = entry.flavour and { (entry.flavour:gsub("\r", "")) } or nil
			local mastery = entry.mastery and not (entry.socket or entry.notable or entry.keystone)
			node.isMastery, node.masteryEffects = mastery and true or nil, mastery and (node.masteryEffects or { }) or nil
			placeNode(tree, id, x, y, entry.at[3], entry.at[4])
			if entry.ascendancyStart then starts[ascendancy] = tree.groups[node.group] end
			linked[id] = numbers(entry.links)
		end)
		if not ok then ConPrintf("Modded data: passives %s: %s", change.id, tostring(err)) end
	end

	-- Once every passive is there. One side has the connection; the server says it for both.
	for id, links in pairs(linked) do
		local node = tree.nodes[id]
		for other in pairs(neighbours(node)) do
			if not links[other] then unlink(tree.nodes, id, other) end
		end
		for other in pairs(links) do
			local to = tree.nodes[other]
			-- Not to one that isn't shown, nor to one at the same place: there is no line to draw.
			local together = to and to.group and to.group == node.group and to.orbit == 0 and node.orbit == 0
			local shown = to and to.group and not inClusterJewel(to) and not together
			if together and other ~= id then unlink(tree.nodes, id, other) end
			if other ~= id and shown and not neighbours(node)[other] then
				-- The passives that only cluster jewels have come without these lists.
				node.out, to["in"] = node.out or { }, to["in"] or { }
				t_insert(node.out, tostring(other))
				t_insert(to["in"], tostring(id))
			end
		end
	end

	local effects = { }
	each("masteries", function(_, entry) effects[entry.effect] = M.Lines(entry.stats, "passive_skill_stat_descriptions") end)
	for _, node in pairs(tree.nodes) do
		for _, effect in ipairs(node.masteryEffects or { }) do
			if effects[effect.effect] then effect.stats, effect.reminderText = copyTable(effects[effect.effect]), nil end
		end
	end

	local alsoGrant = kind("cluster").alsoGrant
	tree.clusterAlsoGrant = alsoGrant and tonumber(alsoGrant.thousand) and alsoGrant.thousand / 1000
end

---Icons the bundled version no longer has, from an older one: passives brought back look as they did.
---@param tree PassiveTree
function M:AddOldSprites(tree)
	local missing = { }
	for _, node in pairs(tree.nodes) do
		if node.icon and not tree.spriteMap[node.icon] and not node.isMastery then missing[node.icon] = true end
	end
	if not next(missing) then return end
	local older = "3_24"
	local text = readFile("TreeData/"..older.."/tree.lua")
	local sprites = text and loadstring("return {"..(text:match('\n    %["sprites"%]= .*$') or "}"))
	local ok, found = pcall(sprites or error)
	if not ok or type(found) ~= "table" or type(found.sprites) ~= "table" then return end
	local sheets = { }
	for spriteType, zooms in pairs(found.sprites) do
		local sprites = type(zooms) == "table" and zooms[0.3835]
		for name, coords in pairs(sprites and sprites.coords or { }) do
			if missing[name] then
				local file = older.."/"..sprites.filename:gsub("%?%x+$", ""):gsub(".*/", "")
				local sheet = sheets[file]
				if not sheet then
					sheet = { }
					tree:LoadImage(file, sprites.filename, sheet, "CLAMP")
					sheets[file] = sheet
				end
				-- An image that isn't there or can't be read has no size: the passive goes without its icon.
				if (sheet.width or 0) > 0 and (sheet.height or 0) > 0 then
					tree.spriteMap[name] = tree.spriteMap[name] or { }
					tree.spriteMap[name][spriteType] = {
						handle = sheet.handle, width = coords.w, height = coords.h,
						coords.x / sheet.width, coords.y / sheet.height, (coords.x + coords.w) / sheet.width, (coords.y + coords.h) / sheet.height,
					}
				end
			end
		end
	end
end

---A line of "Added Small Passive Skills also grant" with what the server makes of its value.
function M.ScaleAlsoGrant(line, scale)
	return (line:gsub("%d+%.?%d*", function(number)
		local value = tonumber(number) * scale
		return number:find("%.") and ("%.2f"):format(m_floor(value * 100 + 0.0001) / 100) or tostring(m_floor(value + 0.0001))
	end, 1))
end

-- ---- Modifiers ----

local domain = { item = 1, flask = 2, jewel = 10, abyssJewel = 13, delve = 16, clusterJewel = 21, unveiled = 28, tincture = 34, charm = 35, graft = 38, mercenary = 41 }
local generation = { prefix = 1, suffix = 2, unique = 3, corrupted = 5, searingExarch = 28, eaterOfWorlds = 29 }

-- Where a new modifier belongs, as Export/Scripts/mods.lua sorts the game's own.
local function listsFor(mods, entry)
	local affix = entry.type == generation.prefix or entry.type == generation.suffix
	local corrupted = entry.type == generation.corrupted
	if entry.domain == domain.item then
		if affix then return { mods.Explicit } end
		if corrupted then return { mods.Corrupted } end
		if entry.type == generation.searingExarch or entry.type == generation.eaterOfWorlds then return { mods.Eldritch } end
	elseif entry.domain == domain.flask and affix then return { mods.Flask }
	elseif entry.domain == domain.tincture and affix then return { mods.Tincture }
	elseif entry.domain == domain.jewel and affix then return { mods.Jewel }
	elseif entry.domain == domain.jewel and corrupted then return { mods.Jewel, mods.JewelCluster }
	elseif entry.domain == domain.abyssJewel and (affix or corrupted) then return { mods.JewelAbyss }
	elseif entry.domain == domain.delve and affix then return { mods.Delve, mods.Jewel, mods.JewelAbyss }
	elseif entry.domain == domain.clusterJewel and affix then return { mods.JewelCluster }
	elseif entry.domain == domain.charm and affix then return { mods.JewelCharm }
	elseif entry.domain == domain.graft and (affix or corrupted) then return { mods.Graft }
	elseif entry.domain == domain.mercenary and affix then return { mods.Mercenary }
	end
	return { }
end

-- "(10-20)% increased Damage" and "15% increased Damage" are the same line with other values. Crafting adds up the numbers of
-- such lines without their signs, so one that takes away is another line.
local function normalised(line)
	return (line:lower():gsub("%(%-[%d%.]+%-%-[%d%.]+%)", "-#"):gsub("%(%-[%d%.]+%-[%d%.]+%)", "~#")
		:gsub("%([%d%.]+%-[%d%.]+%)", "#"):gsub("[%d%.]+", "#"):gsub("%+#", "#"))
end

local function presence(id)
	return id:find("EldritchImplicitUniquePresence") and "While a Unique Enemy is in your Presence, "
		or id:find("EldritchImplicitPinnaclePresence") and "While a Pinnacle Atlas Boss is in your Presence, " or ""
end

-- Modifiers that a mod added to the lists.
local ownModifiers = { }

local function isGames(id)
	if ownModifiers[id] then return false end
	for _, list in pairs(data.itemMods) do
		if list[id] then return true end
	end
	return false
end

---The lines of a modifier.
---@param id string
---@param stats any[]
function M.ModifierLines(id, stats)
	-- An effect a mod made up borrows stats that only say something, or that the game retired: the text would be another
	-- effect's, or none.
	local borrowed = #stats > 0
	for _, stat in ipairs(stats) do borrowed = borrowed and (stat[1]:find("^display_") or stat[1]:find("^old_do_not_use_")) ~= nil end
	borrowed = borrowed and not isGames(id)
	local lines, before = borrowed and { } or M.Lines(stats), presence(id)
	if #lines == 0 then return { "Has an effect of its own ("..id..")" }, true end
	for i, line in ipairs(lines) do lines[i] = before..line end
	return lines
end

---@param data table once its modifiers are loaded
function M:PatchModifiers(data)
	local mods = data.itemMods
	if not next(kind("modifiers")) and not next(removed("modifiers")) then return end
	local lists = { data.veiledMods, data.beastCraft, data.necropolisMods }
	for _, list in pairs(mods) do t_insert(lists, list) end

	local orders, last = { }, 0
	for _, list in ipairs(lists) do
		for _, mod in pairs(list) do
			for i, line in ipairs(mod) do
				local order = mod.statOrder and mod.statOrder[i]
				if order then
					last = m_max(last, order)
					-- The data has one number for both signs of a line.
					local key = normalised(line)
					if not key:find("[%-~]#") then orders[key] = orders[key] or order end
				end
			end
		end
	end
	local function orderOf(key)
		if not orders[key] then
			last = last + 1
			orders[key] = last
		end
		return orders[key]
	end

	each("modifiers", function(id, entry)
		local texts, unknown = M.ModifierLines(id, entry.stats)
		local lines, seen, found = { }, { }, false
		for _, text in ipairs(texts) do
			for line in text:gmatch("[^\n]+") do t_insert(lines, line) end
		end
		local function write(mod)
			if seen[mod] then return end
			seen[mod] = true
			local same = #lines == #mod
			for i = 1, #lines do same = same and lines[i] == mod[i] end
			if not same then
				local order = { }
				for i, line in ipairs(lines) do
					local key = unknown and line or normalised(line)
					order[i] = mod[i] and mod.statOrder and normalised(mod[i]) == key and mod.statOrder[i] or orderOf(key)
				end
				for i = 1, m_max(#mod, #lines) do mod[i] = lines[i] end
				mod.statOrder, mod.tradeHashes = order, nil
			end
			mod.affix, mod.level, mod.group = entry.name or "", entry.level, entry.group
			if mod.type == "Prefix" or mod.type == "Suffix" then
				mod.type = entry.type == generation.prefix and "Prefix" or entry.type == generation.suffix and "Suffix" or mod.type
			end
			mod.weightKey, mod.weightVal = { }, { }
			for i, weight in ipairs(entry.weights or { }) do mod.weightKey[i], mod.weightVal[i] = weight[1], weight[2] end
			-- A large cluster jewel's one notable suffix is a rule of evryBuild's own data.
			if not isValueInArray(mod.weightMultiplierKey or { }, "has_affliction_notable2") then
				mod.weightMultiplierKey, mod.weightMultiplierVal = nil, nil
				for i, weight in ipairs(entry.multipliers or { }) do
					mod.weightMultiplierKey, mod.weightMultiplierVal = mod.weightMultiplierKey or { }, mod.weightMultiplierVal or { }
					mod.weightMultiplierKey[i], mod.weightMultiplierVal[i] = weight[1], weight[2]
				end
			end
		end
		for _, list in ipairs(lists) do
			if list[id] then
				found = true
				-- Without a text for the stats, evryBuild's own is the better one.
				if not unknown then write(list[id]) end
			end
		end
		if found then return end
		ownModifiers[id] = true
		local mod = { type = ({ "Prefix", "Suffix", [generation.corrupted] = "Corrupted", [generation.searingExarch] = "Exarch", [generation.eaterOfWorlds] = "Eater" })[entry.type],
			modTags = entry.tags or { } }
		write(mod)
		for _, list in ipairs(listsFor(mods, entry)) do
			list[id] = mod
			if entry.domain == domain.item or entry.domain == domain.delve or entry.domain == domain.mercenary then mods.Item[id] = mod end
		end
	end)
	for _, id in ipairs(removed("modifiers")) do
		for _, list in ipairs(lists) do list[id] = nil end
	end
end

-- ---- Base items ----

-- Base items of old leagues and race events that have the name of one that is in the game.
local unusedBases = { "Royale", "QuiverDescent", "/Quivers/Quiver[6-9]$", "/Quivers/Quiver1[0-3]$", "/Tinctures/Tincture%a+$", "/TalismanBlackMaw$", "/TalismanGreatwolf$" }

-- evryBuild writes some names without the game's umlauts ("Maelstrom Staff").
local function plain(name)
	return (name:gsub("ö", "o"):gsub("ä", "a"))
end

local function basesNamed(data, name)
	local found = { }
	name = sanitiseText(plain(name))
	for key, base in pairs(data.itemBases) do
		if key == name or key:gsub(" %(.+%)$", "") == name then t_insert(found, { name = key, base = base }) end
	end
	t_sort(found, function(a, b) return a.name < b.name end)
	return found
end

local function implicitKey(ids) return t_concat(ids or { }, ",") end

local function idsOf(implicits)
	local ids = { }
	for i, mod in ipairs(implicits or { }) do ids[i] = mod.id end
	return ids
end

-- Some names are of several bases ("Two-Stone Ring (Fire/Cold)"): the one with these implicits, or these defences.
-- With other implicits it is the usual one, where the caller knows it.
local function sameBase(found, entry, usual)
	if #found < 2 then return found[1] end
	for _, one in ipairs(found) do
		if one.base.implicitIds and implicitKey(one.base.implicitIds) == implicitKey(idsOf(entry.implicits)) then
			local armour, has = one.base.armour or { }, entry.armour
			if not has or ((armour.ArmourBaseMax or 0) > 0) == (has.armour[2] > 0) and ((armour.EvasionBaseMax or 0) > 0) == (has.evasion[2] > 0)
				and ((armour.EnergyShieldBaseMax or 0) > 0) == (has.energyShield[2] > 0) then
				return one
			end
		end
	end
	for _, one in ipairs(found) do
		if one.name == usual then return one end
	end
	local wanted, best, most = set(entry.tags), nil, -math.huge
	for _, one in ipairs(found) do
		local score = 0
		for tag in pairs(one.base.tags) do score = score + (wanted[tag] and 1 or -1) end
		if score > most then best, most = one, score end
	end
	return best
end

-- evryBuild's types by the game's class.
local classTypes = {
	["One Hand Axe"] = "One Handed Axe", ["One Hand Mace"] = "One Handed Mace", ["One Hand Sword"] = "One Handed Sword", ["Thrusting One Hand Sword"] = "One Handed Sword",
	["Two Hand Axe"] = "Two Handed Axe", ["Two Hand Mace"] = "Two Handed Mace", ["Two Hand Sword"] = "Two Handed Sword", ["Rune Dagger"] = "Dagger", Warstaff = "Staff",
	FishingRod = "Fishing Rod", AbyssJewel = "Jewel", AnimalCharm = "Jewel", LifeFlask = "Flask", ManaFlask = "Flask", HybridFlask = "Flask", UtilityFlask = "Flask",
	BrequelFruit = "Graft",
}
-- The game's item classes that evryBuild tells apart by the subtype.
local classSubTypes = { ["Thrusting One Hand Sword"] = "Thrusting", ["Rune Dagger"] = "Rune Dagger", Warstaff = "Warstaff", AbyssJewel = "Abyss", AnimalCharm = "Charm",
	LifeFlask = "Life", ManaFlask = "Mana", HybridFlask = "Hybrid", UtilityFlask = "Utility" }
local classOfSubType = { }
for class, subType in pairs(classSubTypes) do classOfSubType[subType] = class end

-- A base a mod added is made as the ones of its class are.
local function newBase(data, entry)
	local wanted, best, most = set(entry.tags), nil, -math.huge
	local type = classTypes[entry.class] or entry.class
	for name, base in pairs(data.itemBases) do
		if base.type == type and classOfSubType[base.subType] == (classSubTypes[entry.class] and entry.class) and not base.hidden then
			local score = 0
			for tag in pairs(base.tags) do score = score + (wanted[tag] and 1 or -1) end
			if score > most or score == most and best and name < best then best, most = name, score end
		end
	end
	if not best then
		ConPrintf("Modded data: bases %s: no base item of %s to go by", entry.name, entry.class)
		return
	end
	local base = copyTable(data.itemBases[best])
	base.req, base.flavourText = { level = entry.level > 1 and entry.level or nil }, nil
	-- As the names of items are read.
	data.itemBases[sanitiseText(entry.name)] = base
	return base
end

local function nonZero(value) return value ~= 0 and value or nil end

local function patchBase(base, entry)
	base.tags = set(entry.tags)
	base.req.str, base.req.dex, base.req.int = nonZero(entry.requires[1]), nonZero(entry.requires[2]), nonZero(entry.requires[3])
	if implicitKey(idsOf(entry.implicits)) ~= implicitKey(base.implicitIds) or #entry.implicits > 0 then
		local lines, tags, ids, usual = { }, { }, { }, set(base.implicitIds)
		for _, mod in ipairs(entry.implicits) do
			for _, line in ipairs((usual[mod.id] and M.Lines or function(stats) return M.ModifierLines(mod.id, stats) end)(mod.stats)) do
				t_insert(lines, line)
				t_insert(tags, mod.tags or { })
			end
			t_insert(ids, mod.id)
		end
		base.implicit = #lines > 0 and t_concat(lines, "\n") or nil
		base.implicitModTypes, base.implicitIds = tags, #ids > 0 and ids or nil
	end
	local weapon, armour, flask, tincture = entry.weapon, entry.armour, entry.flask, entry.tincture
	if weapon and base.weapon then
		base.weapon.PhysicalMin, base.weapon.PhysicalMax = weapon.min, weapon.max
		base.weapon.CritChanceBase, base.weapon.AttackRateBase, base.weapon.Range = weapon.critical / 100, round(1000 / weapon.time, 2), weapon.range
	end
	if armour and base.armour then
		for name, values in pairs({ Armour = armour.armour, Evasion = armour.evasion, EnergyShield = armour.energyShield, Ward = armour.ward }) do
			base.armour[name.."BaseMin"], base.armour[name.."BaseMax"] = nonZero(values[1]), nonZero(values[2])
		end
		-- A shield always has one.
		base.armour.BlockChance = base.type == "Shield" and armour.block or nonZero(armour.block)
	end
	if flask and base.flask then
		base.flask.life, base.flask.mana = nonZero(flask.life), nonZero(flask.mana)
		base.flask.duration, base.flask.chargesUsed, base.flask.chargesMax = round(flask.seconds, 1), flask.used, flask.max
		local lines = type(flask.stats) == "table" and M.Lines(flask.stats) or { }
		-- Silver Flask's stat says nothing by itself, and Corundum Flask's says a part of what it does.
		if #lines > 0 and (#lines >= #(base.flask.buff or { }) or #flask.stats > 1) then base.flask.buff = lines end
	end
	if tincture and base.tincture then
		base.tincture.manaBurn, base.tincture.cooldown = tincture.manaBurn, tincture.cooldown
	end
	if entry.affixes then
		local usual = (base.type == "Jewel" or base.type == "Graft") and 2 or 3
		base.affixLimits = (entry.affixes[1] ~= usual or entry.affixes[2] ~= usual) and { prefix = entry.affixes[1], suffix = entry.affixes[2] } or nil
		-- A few more for what items themselves add.
		if base.affixLimits then M.maxAffixes = m_max(M.maxAffixes, m_min(entry.affixes[1] + entry.affixes[2] + 2, 30)) end
	end
end

---@param data table before its lists of bases are made
function M:PatchBases(data)
	local function find(id, entry)
		for _, pattern in ipairs(unusedBases) do
			if id:find(pattern) then return end
		end
		return entry.tags and sameBase(basesNamed(data, entry.name), entry), true
	end
	each("bases", function(id, entry)
		local found, used = find(id, entry)
		if not used then return end
		local base = found and found.base or newBase(data, entry)
		if not base then return end
		local before = copyTable(base)
		local ok, err = pcall(patchBase, base, entry)
		if ok then return end
		wipeTable(base)
		for name, value in pairs(before) do base[name] = value end
		error(err, 0)
	end)
	-- By themselves: evryBuild has other levels than the server for some bases nobody changed.
	each("baseLevels", function(id, entry)
		if not select(2, find(id, entry)) then return end
		for _, one in ipairs(basesNamed(data, entry.name)) do one.base.req.level = entry.level > 1 and entry.level or nil end
	end)
end

-- ---- Uniques ----

-- Lines of a unique in evryBuild that are not its modifiers and stay when it changes.
local keptLines = { League = true, Source = true, Upgrade = true, Radius = true, LevelReq = true, ["Requires Level"] = true, ["Talisman Tier"] = true }

-- evryBuild makes these once the tree is there.
local madeFromTree = { ["Impossible Escape"] = true, ["Skin of the Lords"] = true, ["Forbidden Flame"] = true, ["Forbidden Flesh"] = true }

local radiusStats = { local_jewel_effect_base_radius = true }

-- Whether the item has some of the list, and not all of it or something nobody sees.
local function isChoice(group)
	return group.section ~= "Hidden" and group.count > 0 and #group.options > group.count
end

local function uniqueHeader(raw)
	return raw:match("^%s*([^\n]+)\n([^\n]+)")
end

-- A base as the server names it: without which variant has it, and which of several of that name it is.
local function usualBase(text)
	return plain((text:gsub("%b{}", ""):gsub(" %(.+%)$", "")))
end

-- The bases a text names, how it has them, and the line of the last one. Some say where they are from first.
local function basesOf(raw)
	local found, texts, line, last = { }, { }, 0, 0
	for text in raw:gmatch("[^\n]+") do
		line = line + 1
		local name = text:gsub("%b{}", "")
		if line > 1 and (#found > 0 or not name:match("^%u[%a ]+: ")) then
			if name:find(":", 1, true) or #found > 0 and text:sub(1, 1) ~= "{" then break end
			t_insert(found, name)
			t_insert(texts, text)
			last = line
			-- The only one is for all variants.
			if text:sub(1, 1) ~= "{" then break end
		end
	end
	return found, texts, last
end

-- Those it has today, as the server names them. The others are of versions from before a patch.
local function currentBases(raw)
	local names, found, seen = { }, { }, { }
	for name in raw:gmatch("\nVariant: ([^\n]+)") do t_insert(names, name) end
	local _, texts = basesOf(raw)
	for _, text in ipairs(texts) do
		local variants, current = text:match("{variant:([%d,]+)}"), false
		for id in (variants or ""):gmatch("%d+") do current = current or not (names[tonumber(id)] or ""):match("Pre %d") end
		local base = usualBase(text)
		if (current or not variants) and not seen[base] then
			seen[base] = true
			t_insert(found, base)
		end
	end
	return found
end

local function ownChoices(raw)
	local count = 0
	for name in raw:gmatch("\nVariant: ([^\n]+)") do
		if name ~= "Current" and not name:match("^%d+%.%d+") and not name:match("Pre %d") then count = count + 1 end
	end
	return count
end

-- The number in these stands for one of a list that only the game has, such as a gem.
local function picksFromList(mod)
	for _, stat in ipairs(mod.stats) do
		if stat[3] and stat[2] ~= stat[3] and (stat[1]:match("_index") or stat[1] == "local_jewel_variable_ring_radius_value") then return true end
	end
	return false
end

local function wording(line)
	return (line:gsub("%b{}", ""):gsub("%(%-?[%d%.]+%-%-?[%d%.]+%)", "#"):gsub("[%+%-]?%d[%d%.]*", "#"):lower())
end

-- evryBuild knows choices of some uniques that the server's data doesn't tell. Those keep their text, with the server's numbers
-- and what a mod added.
local function updateUnique(entry, old, base, implicits, mods)
	local before, inImplicits, body, left = { }, { }, { }, nil
	local _, _, lastBase = basesOf(old)
	lastBase = m_max(lastBase, 1)
	for line in old:gmatch("%s*([^\n]+)") do
		-- Helmets and some others have no such line, as they have no implicits.
		if left == nil and #before >= lastBase and not line:match("^%u[%a ]+: ") and not line:match("^Requires ") and not line:match("^%a+ Item$") then left = 0 end
		if left == nil then
			left = tonumber(line:match("^Implicits: (%d+)"))
			if not left then t_insert(before, line) end
		elseif line:match("^Variant: ") then
			t_insert(before, line)
		elseif left > 0 then
			left = left - 1
			t_insert(inImplicits, line)
		else
			t_insert(body, line)
		end
	end
	-- Without those that have no text: evryBuild left the game's out too.
	local function linesOf(mod)
		local lines, unknown = M.ModifierLines(mod.id, mod.stats)
		if unknown and not ownModifiers[mod.id] then return { } end
		local single = { }
		for line in t_concat(lines, "\n"):gmatch("[^\n]+") do t_insert(single, line) end
		return single
	end
	local function update(to, mod)
		local added = { }
		for _, line in ipairs(linesOf(mod)) do
			local at, newest
			for i, own in ipairs(to) do
				if wording(own) == wording(line) then
					-- Of several versions the last one is the current.
					local variant = math.huge
					for list in own:gmatch("{variant:([%d,]+)}") do variant = tonumber(list:match("(%d+)$")) end
					if not at or variant >= newest then at, newest = i, variant end
				end
			end
			if at then
				local text = to[at]
				while text:match("^%b{}") do text = text:gsub("^%b{}", "") end
				to[at] = to[at]:sub(1, #to[at] - #text)..line
			else
				t_insert(added, line)
			end
		end
		return added
	end
	local named, _, baseLine = basesOf(old)
	if #named == 1 then before[baseLine] = base.name end
	if not entry.corruptedImplicit then
		local fresh, unknown = { }, false
		for _, mod in ipairs(implicits) do
			for _, line in ipairs(linesOf(mod)) do t_insert(fresh, line) end
			unknown = #update(inImplicits, mod) > 0 or unknown
		end
		if unknown or #fresh == 0 then inImplicits = fresh end
	end
	for _, mod in ipairs(mods) do
		if not picksFromList(mod) then
			for _, line in ipairs(update(body, mod)) do t_insert(body, line) end
		end
	end
	if #inImplicits > 0 or old:find("Implicits: ", 1, true) then t_insert(before, "Implicits: "..#inImplicits) end
	for _, line in ipairs(inImplicits) do t_insert(before, line) end
	for _, line in ipairs(body) do t_insert(before, line) end
	return t_concat(before, "\n").."\n"
end

local function writeUnique(data, entry, old)
	local _, usual = uniqueHeader(old or "")
	-- An item is always one of the variants. The only one is how the server moves a unique to another base.
	local choices = entry.variants or { }
	local only = #choices == 1 and choices[1]
	local bases, ownImplicits = { }, false
	for i, one in ipairs(#choices > 0 and choices or { { } }) do
		bases[i] = sameBase(basesNamed(data, one.base or entry.base), { implicits = one.implicits or entry.implicits }, usual and usual:gsub("%b{}", ""))
		if not bases[i] then
			ConPrintf("Modded data: %s stays as it is, its base '%s' is unknown", entry.name, tostring(one.base or entry.base))
			return
		end
		ownImplicits = ownImplicits or not only and one.implicits ~= nil
	end
	local fromList = false
	for _, mod in ipairs(entry.mods) do fromList = fromList or picksFromList(mod) end
	for _, one in ipairs(choices) do
		for _, mod in ipairs(one.mods) do fromList = fromList or picksFromList(mod) end
	end
	if old and (fromList or #choices < 2 and ownChoices(old) > 0) then
		local chooses, mods = false, { }
		for _, list in ipairs({ entry.mods, only and only.mods or { } }) do
			for _, mod in ipairs(list) do t_insert(mods, mod) end
		end
		for _, group in ipairs(entry.groups or { }) do
			chooses = chooses or isChoice(group)
			if not isChoice(group) and group.section ~= "Hidden" and group.section ~= "Enchant" and group.section ~= "Implicit" then
				for _, mod in ipairs(group.options) do t_insert(mods, mod) end
			end
		end
		local updated = not chooses and updateUnique(entry, old, bases[1], only and only.implicits or entry.implicits, mods)
		if updated then return updated end
	end
	local out, body, implicits, names = { entry.name }, { }, { }, { }
	local kept, hasRadius = { }, false
	for line in (old or ""):gmatch("[^\n]+") do
		local name = line:match("^([%a ]+): ")
		if name and keptLines[name] or line:match("^Requires Level %d") then
			t_insert(kept, line)
			hasRadius = hasRadius or name == "Radius"
		end
	end

	local function describe(mod, to, prefix)
		local lines, unknown = M.ModifierLines(mod.id, mod.stats)
		for _, stat in ipairs(mod.stats) do
			if radiusStats[stat[1]] and not hasRadius then
				for _, radius in ipairs(data.jewelRadii["3_16"]) do
					if radius.inner == 0 and radius.outer == (stat[3] or stat[2]) then
						t_insert(kept, "Radius: "..radius.label)
						hasRadius = true
					end
				end
			end
		end
		-- That one is the line above.
		if unknown and #mod.stats == 1 and radiusStats[mod.stats[1][1]] then lines = { } end
		for _, line in ipairs(lines) do
			t_insert(to, (prefix or "")..(mod.tags and #mod.tags > 0 and "{tags:"..t_concat(mod.tags, ",").."}" or "")..line)
		end
		return lines
	end

	-- Choices are evryBuild's variant groups: one group for each modifier the item has of a list.
	local groups, variants = 0, { }
	local function variant(name)
		t_insert(variants, (tostring(name):gsub("[{}\n]", " ")))
		return #variants
	end
	local baseLines, ofBase, times = { }, { }, { }
	for _, one in ipairs(choices) do times[one.name or ""] = (times[one.name or ""] or 0) + 1 end
	if only then
		for _, mod in ipairs(only.mods) do describe(mod, body) end
	elseif #choices > 0 then
		groups = groups + 1
		for i, one in ipairs(choices) do
			local name = one.name ~= "" and one.name or nil
			local last = one.mods[#one.mods] and M.Lines(one.mods[#one.mods].stats)[1]
			-- Those that differ in what they drew.
			if name and last and times[name] > 1 then name = name..": "..last end
			local id = variant(name or last or bases[i].name)
			local prefix = "{group:"..groups.."}{variant:"..id.."}"
			for _, mod in ipairs(one.mods) do describe(mod, body, prefix) end
			for _, mod in ipairs(ownImplicits and (one.implicits or entry.implicits) or { }) do describe(mod, implicits, prefix) end
			if not ofBase[bases[i].name] then
				ofBase[bases[i].name] = { }
				t_insert(baseLines, bases[i].name)
			end
			t_insert(ofBase[bases[i].name], id)
		end
	end
	for _, mod in ipairs(ownImplicits and { } or only and only.implicits or entry.implicits) do describe(mod, implicits) end
	for _, mod in ipairs(entry.mods) do describe(mod, body) end
	for _, group in ipairs(entry.groups or { }) do
		if group.count < 1 then goto next end
		if not isChoice(group) then
			-- Item Forge adds enchantments and the like so: a list of which every item has all.
			for _, mod in ipairs(group.section ~= "Hidden" and group.options or { }) do
				if group.section == "Enchant" then describe(mod, implicits, "{enchant}")
				else describe(mod, group.section == "Implicit" and implicits or body) end
			end
			goto next
		end
		local ids = { }
		if group.count > 12 then ConPrintf("Modded data: uniques %s: only 12 of its %d chosen modifiers are shown", tostring(entry.name), group.count) end
		for i = 1, m_min(group.count, 12) do ids[i] = groups + i end
		groups = groups + #ids
		for _, mod in ipairs(group.options) do
			local lines = M.Lines(mod.stats)
			local to = (group.section == "Implicit" or group.section == "Enchant") and implicits or body
			describe(mod, to, (group.section == "Enchant" and "{enchant}" or "").."{group:"..t_concat(ids, ",").."}{variant:"..variant(lines[1] or mod.id).."}")
		end
		::next::
	end

	if #baseLines < 2 then t_insert(out, bases[1].name) end
	for _, name in ipairs(variants) do t_insert(out, "Variant: "..name) end
	-- Each group starts with another of its choices.
	if groups > 0 then
		local at, group = 1, 1
		if #choices > 1 then
			t_insert(out, "Selected Variant Group: 1=1")
			at, group = at + #choices, 2
		end
		for _, choice in ipairs(entry.groups or { }) do
			for i = 1, isChoice(choice) and m_min(choice.count, 12) or 0 do
				t_insert(out, "Selected Variant Group: "..group.."="..(at + (i - 1) % #choice.options))
				group = group + 1
			end
			if isChoice(choice) then at = at + #choice.options end
		end
	end
	-- The base for each variant. The choice has to be known by then.
	for _, name in ipairs(#baseLines > 1 and baseLines or { }) do t_insert(out, "{group:1}{variant:"..t_concat(ofBase[name], ",").."}"..name) end
	for _, line in ipairs(kept) do t_insert(out, line) end
	if entry.limit then t_insert(out, "Limited to: "..entry.limit) end
	for influence in tostring(entry.influences or ""):gmatch("%a+") do t_insert(out, influence.." Item") end
	t_insert(out, "Implicits: "..#implicits)
	for _, line in ipairs(implicits) do t_insert(out, line) end
	for _, line in ipairs(body) do t_insert(out, line) end
	if entry.corrupted then t_insert(out, "Corrupted") end
	return t_concat(out, "\n").."\n"
end

---@param data table with all its uniques
function M:PatchUniques(data)
	local places = { }
	for list, uniques in pairs(data.uniques) do
		if list ~= "race" then
			for index, raw in pairs(uniques) do
				local name, base = uniqueHeader(raw)
				if name then
					name, base = plain(name), plain(base)
					places[name] = places[name] or { }
					t_insert(places[name], { list = uniques, index = index, raw = raw, base = base })
				end
			end
		end
	end
	local function numbersIn(lines)
		local found = { }
		for number in t_concat(lines, " "):gmatch("%d+%.?%d*") do found[#found + 1] = number end
		t_sort(found)
		return t_concat(found, " ")
	end
	-- One with other rolls. The texts of the rest stay evryBuild's own.
	local function reroll(mod, stats)
		local lines = M.Lines(stats)
		if #lines == 0 or numbersIn(lines) == numbersIn(mod) then return end
		for i = 1, m_max(#lines, #mod) do mod[i] = lines[i] end
		mod.statOrder = { }
		for i = 1, #lines do mod.statOrder[i] = i end
	end
	-- The base of a text from here, which can have more than one.
	local added, baseOf = { }, { }
	each("uniques", function(_, entry)
		if madeFromTree[plain(entry.name)] then return end
		local found = places[plain(entry.name)] or { }
		local place = #found == 1 and found[1]
		for _, one in ipairs(found) do
			if one.base and usualBase(one.base) == plain(entry.base) then place = one end
		end
		-- The server has one unique for each of these bases: the changed one stands beside evryBuild's own.
		if place and #basesOf(place.raw) > 1 and #(entry.variants or { }) < 2 then place = nil end
		local raw = writeUnique(data, entry, place and place.raw)
		if not raw then return end
		baseOf[raw] = entry.base
		if place then
			place.list[place.index] = raw
			-- What an item gets back when its Foulborn modifier is taken off.
			for _, one in ipairs(entry.mods) do
				local mod = (data.foulbornMap[entry.name] or { })[one.id] and data.itemMods.ItemExclusive[one.id]
				if mod then reroll(mod, one.stats) end
			end
		else
			t_insert(added, raw)
		end
	end)
	local levels, counts = { }, { }
	each("uniqueLevels", function(_, entry)
		local name = plain(entry.name)
		levels[name] = levels[name] or { }
		levels[name][plain(entry.base)] = entry.level
		counts[name] = #(places[name] or { })
	end)
	local beside = { }
	for _, raw in ipairs(added) do
		local name = plain((uniqueHeader(raw)))
		if counts[name] then counts[name] = counts[name] + 1 end
		beside[name.."|"..usualBase(baseOf[raw])] = true
	end
	local function level(raw, isOwn)
		local name = plain((uniqueHeader(raw)))
		local own = levels[name]
		if not own then return raw end
		local bases, new = baseOf[raw] and { usualBase(baseOf[raw]) } or currentBases(raw), nil
		if #bases > 1 then
			-- The server has a unique for each of these, and here is one level for all.
			for _, base in ipairs(bases) do
				if not own[base] or new and own[base] ~= new then
					ConPrintf("Modded data: %s keeps its level, as the server changed it for some of its bases only", name)
					return raw
				end
				new = own[base]
			end
		else
			-- With more than one of the name, here and beside evryBuild's own, only the one on the base that is meant.
			new = bases[1] and own[bases[1]]
			if not new and counts[name] == 1 then _, new = next(own) end
			-- Where the changed one stands beside it, this is still the game's.
			if not new or isOwn and bases[1] and beside[name.."|"..bases[1]] then return raw end
		end
		local levelled = raw:gsub("\n%s*LevelReq: %d+", ""):gsub("\n%s*Requires Level:? %d+[^\n]*", "")
		-- Below all of its bases, which are read up to the first line that is something else.
		local _, _, last = basesOf(levelled)
		local lines = { }
		for line in levelled:gmatch("[^\n]+") do
			t_insert(lines, line)
			if #lines == m_max(last, 1) then t_insert(lines, "LevelReq: "..new) end
		end
		levelled = t_concat(lines, "\n").."\n"
		baseOf[levelled] = baseOf[raw]
		return levelled
	end
	-- Each by itself, as in "each".
	local function put(list, index, isOwn)
		local ok, raw = pcall(level, list[index], isOwn)
		if ok then list[index] = raw else ConPrintf("Modded data: the level of %s: %s", tostring(uniqueHeader(list[index])), tostring(raw)) end
	end
	for name in pairs(levels) do
		for _, one in ipairs(places[name] or { }) do put(one.list, one.index, true) end
	end
	for i = 1, #added do put(added, i) end
	local gone = { }
	for _, id in ipairs(removed("uniques")) do
		local name, base = plain(id):match("^(.-)|(.+)$")
		name = name or plain(id)
		gone[name] = gone[name] or { }
		gone[name][base or "any"] = true
	end
	for name, bases in pairs(gone) do
		for _, one in ipairs(places[name] or { }) do
			local own = currentBases(one.raw)
			local all = true
			for _, base in ipairs(own) do all = all and bases[base] end
			-- One with several bases stays while the server still has one of them.
			if all or #places[name] == 1 and (#own == 1 or bases.any) then one.list[one.index] = nil end
		end
	end
	data.uniques.modded = added

	each("foulborn", function(name, entry)
		local pairsOf = { }
		for _, pair in ipairs(entry.pairs) do
			pairsOf[pair[1]] = pair[2].id
			local mod = data.itemMods.Foulborn[pair[2].id]
			if not mod then
				local lines = M.Lines(pair[2].stats)
				lines.statOrder = { }
				for i = 1, #lines do lines.statOrder[i] = i end
				lines.affix, lines.level, lines.group, lines.weightKey, lines.weightVal, lines.modTags = "", 1, pair[2].id, { }, { }, pair[2].tags or { }
				data.itemMods.Foulborn[pair[2].id] = lines
			else
				reroll(mod, pair[2].stats)
			end
		end
		data.foulbornMap[name] = pairsOf
	end)
	for _, name in ipairs(removed("foulborn")) do data.foulbornMap[name] = nil end
end

-- ---- Gems ----

local function at(values, level)
	if type(values) == "table" then return values[m_min(level, #values)] or 0 end
	return values
end

local costs = { "Mana", "Life", "ES", "Rage", "ManaPercent", "LifePercent", "ManaPerMinute", "LifePerMinute", "ManaPercentPerMinute", "LifePercentPerMinute", "ESPerMinute", "ESPercentPerMinute" }

-- Stats that say how evryBuild treats the skill, which the server leaves out of what it says.
local function keptStat(name) return name == "base_skill_is_instant" end

-- The parts of a skill that change, with the server's numbers.
local function moddedSkill(skill, entry)
	local new = { castTime = (skill.castTime or entry.cast ~= 1000) and entry.cast / 1000 or nil, stats = copyTable(skill.stats), constantStats = copyTable(skill.constantStats or { }), levels = copyTable(skill.levels), qualityStats = skill.qualityStats }
	if entry.quality then
		new.qualityStats = { }
		for i, stat in ipairs(entry.quality) do new.qualityStats[i] = { stat[1], stat[2] / 1000 } end
	end
	local values = entry.stats
	for level, numbers in pairs(new.levels) do
		local function value(name) return at(values[name] or 0, level) end
		local function put(field, now, usual, near)
			if m_abs((numbers[field] or usual or 0) - now) > (near or 0) then numbers[field] = now end
		end
		put("levelRequirement", value(":requires"))
		local hadCooldown = numbers.cooldown ~= nil
		put("cooldown", value(":cooldown") / 1000)
		-- Warcries and traps are calculated with the cooldown they always have in the game: a mod can take it away.
		if numbers.cooldown == 0 then numbers.cooldown = hadCooldown and 0.001 or nil end
		put("storedUses", value(":uses"))
		put("attackSpeedMultiplier", value(":speed"))
		put("attackTime", value(":time"))
		put("manaMultiplier", value(":costMultiplier") - 100)
		put("critChance", (values[":critical"] and value(":critical") or value(":attackCritical")) / 100, 0, 0.001)
		-- The server counts them in hundredths of a percent, and the first digits are what a gem says.
		put("baseMultiplier", (values[":damage"] and value(":damage") or 10000) / 10000, 1, 0.0051)
		put("damageEffectiveness", (values[":added"] and value(":added") or 10000) / 10000, 1, 0.0051)
		put("soulCost", numbers.soulCost and value(":souls") or 0)
		put("manaReservationFlat", value(":reserveMana"))
		put("manaReservationPercent", value(":reserveManaPercent") / 100, 0, 0.0051)
		put("lifeReservationFlat", value(":reserveLife"))
		put("lifeReservationPercent", value(":reserveLifePercent") / 100, 0, 0.0051)
		local soul = numbers.cost and numbers.cost.Soul
		local cost = { Soul = soul and value(":souls") }
		for _, name in ipairs(costs) do cost[name] = nonZero(value(":cost "..name)) end
		numbers.cost = (next(cost) or numbers.cost) and cost or nil
	end

	-- Each stat at each level. Those that grow with the level of who uses the skill, as a minion's do, still do: only
	-- their size changes.
	-- A few skills have a stat twice, and the two add up.
	local index, constant, others = { }, { }, { }
	for i, name in ipairs(new.stats) do
		if index[name] then others[name] = others[name] or { }; t_insert(others[name], index[name]) end
		index[name] = i
	end
	for i, stat in ipairs(new.constantStats) do constant[stat[1]] = i end
	local function perLevel(name)
		if index[name] then return index[name] end
		local i = #new.stats + 1
		new.stats[i] = name
		index[name] = i
		for _, numbers in pairs(new.levels) do
			numbers[i] = 0
			numbers.statInterpolation = numbers.statInterpolation or { }
			numbers.statInterpolation[i] = 1
		end
		return i
	end
	-- What 1 of a stat that grows with who uses the skill is worth at a level. The stats themselves are rounded.
	local function worth(level)
		return calcLib.buildSkillInstanceStats({ level = level, quality = 0 }, { stats = { "one" }, constantStats = { }, baseEffectiveness = skill.baseEffectiveness,
			incrementalEffectiveness = skill.incrementalEffectiveness, levels = { [level] = { 1e9, levelRequirement = new.levels[level].levelRequirement, statInterpolation = { 3 } } } }).one / 1e9
	end
	local before = { }
	for level in pairs(new.levels) do
		before[level] = calcLib.buildSkillInstanceStats({ level = level, quality = 0 }, { stats = new.stats, constantStats = new.constantStats, levels = new.levels,
			baseEffectiveness = skill.baseEffectiveness, incrementalEffectiveness = skill.incrementalEffectiveness })
	end
	local names = { }
	for name in pairs(values) do if name:sub(1, 1) ~= ":" then names[name] = true end end
	for name in pairs(index) do names[name] = names[name] or not keptStat(name) end
	for name in pairs(constant) do names[name] = names[name] or not keptStat(name) end
	local sorted = { }
	for name, wanted in pairs(names) do if wanted then t_insert(sorted, name) end end
	t_sort(sorted)
	-- As with cooldowns: many skills are calculated with the duration they always have in the game.
	local function wantedAt(name, level)
		local now = at(values[name] or 0, level)
		return name == "base_skill_effect_duration" and now < 1 and (before[level][name] or 0) > 0 and 1 or now
	end
	for _, name in ipairs(sorted) do
		local differs = false
		for level in pairs(new.levels) do differs = differs or (before[level][name] or 0) ~= wantedAt(name, level) end
		if differs then
			-- A stat can be in both lists: the parts add up.
			local fixed = constant[name] and new.constantStats[constant[name]][2] or 0
			if constant[name] and not index[name] and type(values[name]) ~= "table" then
				new.constantStats[constant[name]][2] = wantedAt(name, (next(new.levels)))
			else
				local i = perLevel(name)
				for level, numbers in pairs(new.levels) do
					local now, was = wantedAt(name, level) - fixed, (before[level][name] or 0) - fixed
					if now ~= was then
						numbers.statInterpolation = numbers.statInterpolation or { }
						local interpolation = numbers.statInterpolation
						local total = interpolation[i] == 3 and numbers[i] or 0
						for _, other in ipairs(others[name] or { }) do
							total = total + (interpolation[other] == 3 and numbers[other] or 0)
							numbers[other], interpolation[other] = 0, 1
						end
						-- Nothing grows with an effectiveness of 0.
						local one = total ~= 0 and worth(level) or 0
						numbers[i], interpolation[i] = one ~= 0 and now / one or now, one ~= 0 and 3 or 1
					end
				end
			end
		end
	end
	return new
end

local skillFields = { "castTime", "stats", "constantStats", "levels", "qualityStats" }

---@param data table with its skills
function M:PatchSkills(data)
	self.skills, self.skillsModded = { }, false
	each("skills", function(id, entry)
		local skill = data.skills[id]
		if not skill or not skill.levels then return end
		local old = { }
		for _, field in ipairs(skillFields) do old[field] = skill[field] end
		t_insert(self.skills, { skill = skill, old = old, entry = entry })
	end)
end

---Gives the gems the numbers of the tree's version. Called before anything is worked out with them.
---@param treeVersion string
function M:UseVersion(treeVersion)
	local modded = self.version ~= nil and treeVersion == self.version
	if not self.skills or modded == self.skillsModded then return end
	self.skillsModded = modded
	for _, change in ipairs(self.skills) do
		if modded and not change.new then
			local ok, new = pcall(moddedSkill, change.skill, change.entry)
			if not ok then ConPrintf("Modded data: skills %s: %s", change.skill.id, tostring(new)) end
			change.new = ok and new or change.old
		end
		for _, field in ipairs(skillFields) do change.skill[field] = (modded and change.new or change.old)[field] end
	end
end

-- ---- The characters' own stats ----

-- Bonuses of attributes, as Item Forge names them: the game's own rate.
M.attributeBonuses = {
	strength = { life = { 1, 2 }, melee_physical_damage = { 1, 5 } },
	dexterity = { accuracy = { 2, 1 }, evasion = { 1, 5 } },
	intelligence = { mana = { 1, 2 }, energy_shield = { 1, 10 } },
}

local notSupported = { }
-- Whether there is a number to multiply: "Cannot be Frozen" has none.
local function canScale(list)
	for _, mod in ipairs(list) do
		local value = mod.value
		if type(value) == "table" then value = value.mod and value.mod.value or value.value end
		if type(value) ~= "number" then return false end
	end
	return true
end

local function addLines(modDB, stats, source, tag)
	for _, line in ipairs(M.Lines(stats)) do
		local list, extra = modLib.parseMod(line)
		if list and not extra and (not tag or canScale(list)) then
			for _, mod in ipairs(list) do
				mod = modLib.setSource(copyTable(mod), source)
				if tag then t_insert(mod, copyTable(tag)) end
				modDB:AddMod(mod)
			end
		else
			-- Once: this is asked for each calculation.
			if not notSupported[line] then ConPrintf("Modded data: not supported: %s", line) end
			notSupported[line] = true
		end
	end
end

---What mods give every character, or the ones of a class or ascendancy.
function M:AddCharacterStats(env, modDB)
	if not self.version or env.spec.treeVersion ~= self.version then return end
	local class = env.spec.tree.classes[env.classId]
	if class and class.moddedLife and class.moddedMana then
		modDB:NewMod("Life", "BASE", class.moddedLife - 38, "Modded")
		modDB:NewMod("Mana", "BASE", class.moddedMana - 34, "Modded")
	end
	local ascendancy = class and class.classes and class.classes[env.spec.curAscendClassId]
	for _, of in ipairs(self.grants) do
		local id, grants = of.id, of.grants
		local ok, err = pcall(function()
			for _, grant in ipairs(grants.player or { }) do
				if (not grant.class or class and class.name == grant.class) and (not grant.ascendancies or ascendancy and isValueInArray(grant.ascendancies, ascendancy.id)) then
					addLines(modDB, grant.stats, "Modded")
				end
			end
			for _, bonus in ipairs(grants.attributeStats or { }) do
				addLines(modDB, bonus.stats, "Modded", { type = "PerStat", stat = attributeNames[bonus.attribute], div = bonus.per })
			end
		end)
		if not ok then ConPrintf("Modded data: %s: %s", id, tostring(err)) end
	end
end

---How much of a bonus an attribute gives: {gain, per}.
function M:AttributeRate(env, actor, attribute, bonus)
	local rate = self.attributeBonuses[attribute][bonus]
	if self.version and env.spec.treeVersion == self.version and actor == env.player then
		for _, of in ipairs(self.grants) do
			local own = of.grants.attributes and of.grants.attributes[attribute]
			rate = own and own[bonus] or rate
		end
	end
	return rate
end

---The changes to the tree can't be used after all: the version goes on without them.
function M:GiveUpTree(err)
	ConPrintf("Modded data: the passive tree could not be made: %s", tostring(err))
	self.treeFailed = true
	self.error = "The changes your mods make to the passive tree could not be used:\n"..tostring(err)
end

---What so many points give, rounded down as the game does.
function M:AttributeGain(env, actor, attribute, bonus, points)
	local rate = self:AttributeRate(env, actor, attribute, bonus)
	return m_floor(m_floor(points / rate[2]) * rate[1] + 1e-9)
end

return M
