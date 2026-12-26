-- evryBuild - POB for LocalExile. Entirely local SQLite exporter.
local json = require("dkjson")
local M = { }
local attachedTab = ...
local BUTTON = "Export to LocalExile"
local IMPORT_BUTTON = "Import from LocalExile"
-- A whole character (every item's modifier lines, tree jewels and gems) is larger than an export summary.
M.MaxReply = 4*1024*1024
local function trim(value) return tostring(value or ""):gsub("^%s+", ""):gsub("%s+$", "") end
function M.ReadPreferences(path)
	local defaults = { database = "", dataFolder = "", account = "", league = "Standard" }
	local file = io.open(path, "rb")
	if not file then return defaults end
	local contents = file:read(16385)
	file:close()
	if not contents or #contents > 16384 then return defaults, "LocalExile preferences are too large; defaults were loaded." end
	local value, _, err = json.decode(contents)
	if err or type(value) ~= "table" then return defaults, "LocalExile preferences could not be read; defaults were loaded." end
	for key, maximum in pairs({ database = 32768, dataFolder = 32768, account = 128, league = 128 }) do
		if type(value[key]) == "string" and #value[key] <= maximum then defaults[key] = value[key] end
	end
	return defaults
end

-- Only nonsecret settings belong in this file. Tokens are intentionally not accepted by this writer.
function M.SavePreferences(path, preferences)
	local contents = json.encode({ database = preferences.database, dataFolder = preferences.dataFolder, account = preferences.account, league = preferences.league }, { indent = true })
	local temp = path .. ".tmp"
	local file, err = io.open(temp, "wb")
	if not file then return nil, err end
	local written, writeError = file:write(contents .. "\n")
	local closed, closeError = file:close()
	if not written or not closed then os.remove(temp); return nil, writeError or closeError end
	-- Windows rename cannot replace an existing file. Preserve the old preferences until the new file is complete.
	local backup = path .. ".backup"
	local old = io.open(path, "rb")
	if old then
		old:close()
		os.remove(backup)
		local moved, moveError = os.rename(path, backup)
		if not moved then os.remove(temp); return nil, moveError end
	end
	local moved, moveError = os.rename(temp, path)
	if not moved then
		if old then os.rename(backup, path) end
		os.remove(temp)
		return nil, moveError
	end
	if old then os.remove(backup) end
	return true
end
-- The database is remembered once it was read: what the server's mods changed is looked for beside it.
local function keepDatabase(path, controls)
	local database, dataFolder = trim(controls.database.buf), trim(controls.dataFolder.buf)
	local preferences = M.ReadPreferences(path)
	if database == preferences.database and dataFolder == preferences.dataFolder then return end
	preferences.database, preferences.dataFolder = database, dataFolder
	M.SavePreferences(path, preferences)
end

local function display(value) return tostring(value or ""):gsub("%c", " "):gsub("%^", "") end
M.WorkerScript = [[
    local modulePath, executable, body = ...
    local native = assert(loadfile(modulePath))()
    return native.Run(executable, body, 60000)
]]
-- In the Linux AppImage, Wine maps drive Z: to the Linux root, so a pasted /home/... path is Z:\home\... to the exporter.
function M.ExporterPath(path)
    if type(path) == "string" and path:sub(1, 1) == "/" and launch and launch.appImage then
        return "Z:" .. (path:gsub("/", "\\"))
    end
    return path
end
function M.Request(payload, callback)
    local outgoing = { }
    for key, value in pairs(payload) do outgoing[key] = value end
    outgoing.database, outgoing.dataFolder = M.ExporterPath(outgoing.database), M.ExporterPath(outgoing.dataFolder)
    local body, encodeError = json.encode(outgoing)
    if not body then callback(nil, encodeError); return end
    local root = GetRuntimePath():gsub("[/\\]+$", "")
    local id = LaunchSubScript(M.WorkerScript, "", "", GetScriptPath() .. "/Modules/LocalExileNative.lua",
        root .. "/LocalExile/evryBuild.Export.exe", body)
    if not id then callback(nil, "Could not start the local export worker."); return end
    launch.subScripts[id] = { type = "DOWNLOAD", callback = function(text, err)
        if err then callback(nil, err); return end
        if type(text) ~= "string" or #text > M.MaxReply then callback(nil, "Invalid exporter result."); return end
        local reply, _, decodeError = json.decode(text)
        if decodeError or type(reply) ~= "table" or type(reply.ok) ~= "boolean" then callback(nil, "The bundled exporter did not return valid JSON."); return end
        if not reply.ok then callback(nil, reply.error or "Export failed."); return end
        callback(reply)
    end }
end
function M.Describe(reply)
    local lines = { reply.preview and "Preview complete. No character was created." or "Character created: " .. display(reply.character),
        string.format("%s level %s | %s",display(reply.class),display(reply.level),display(reply.league)),
        string.format("%s items, %s gems, %s passives, %s masteries, %s tattoos",display(reply.items),display(reply.gems),display(reply.passives),display(reply.masteries),display(reply.tattoos)),
        string.format("Omitted encoding: %s items, %s enabled gems",display(reply.skippedItems),display(reply.skippedGems)) }
    lines[#lines+1]=display(reply.next)
    if reply.backup then lines[#lines+1]="SQLite backup: "..display(reply.backup) end
    if reply.compatibilityReport then lines[#lines+1]="Full compatibility report: "..display(reply.compatibilityReport) end
    for _, warning in ipairs(reply.warnings or {}) do lines[#lines+1]="- "..display(warning) end
    lines[#lines+1]="Gameplay compatibility (valid entries are kept):"
    for _, finding in ipairs(reply.compatibility or {}) do
        lines[#lines+1]=string.format("[%s] %s: %s — %s",display(finding.status),display(finding.source),display(finding.effect),display(finding.reason))
    end
    if reply.warningsTruncated or (reply.compatibilityCount or 0)>#(reply.compatibility or {}) then
        lines[#lines+1]="Details shortened; counts cover the complete export."
    end
    local text=table.concat(lines,"\n")
    if #text>32768 then return text:sub(1,32500).."\nDisplay shortened. Export saves the full compatibility report beside the backup." end
    return text
end
local function pickFile(kind,report)
    local ok,native=pcall(function() return assert(loadfile(GetScriptPath().."/Modules/LocalExileNative.lua"))() end)
    if not ok then report(native); return end
    local chosen,err=native.PickFile(kind)
    if err then report(err); return end
    return chosen
end
function M.DescribeItem(reply)
    local lines={}
    if not reply.preview then
        lines[#lines+1]="Sent: "..display(reply.item).." to "..display(reply.character)
    else
        lines[#lines+1]=display(reply.item)..(reply.character and " for "..display(reply.character) or "")
    end
    if reply.x then lines[#lines+1]=string.format("Main inventory cell: column %d, row %d",reply.x+1,reply.y+1) end
    lines[#lines+1]=display(reply.next)
    if reply.backup then lines[#lines+1]="Previous save: "..display(reply.backup) end
    if reply.incompleteUnique then lines[#lines+1]="This unique would lose the modifiers listed below. Copy Command makes the complete item." end
    for _,warning in ipairs(reply.warnings or {}) do lines[#lines+1]="- "..display(warning) end
    if (reply.warningCount or 0)>#(reply.warnings or {}) then lines[#lines+1]="More warnings were shortened." end
    if reply.commands and #reply.commands>0 then
        lines[#lines+1]="Chat commands (work while you play):"
        for _,command in ipairs(reply.commands) do lines[#lines+1]="  "..display(command) end
        for _,note in ipairs(reply.commandNotes or {}) do lines[#lines+1]="  "..display(note) end
    end
    return table.concat(lines,"\n")
end
function M.OpenItem(tab)
    if not tab.displayItem then return end
    local itemText=tab.displayItem:BuildRaw()
    local path=main.userPath.."LocalExile.json"
    local preferences,warning=M.ReadPreferences(path)
    local controls={}; local busy=false; local closed=false; local previewKey; local checked; local commands={}; local nextCommand=1
    local function field(name,label,y,value,width)
        controls[name.."Label"]=new("LabelControl"):LabelControl({"TOPLEFT",nil,"TOPLEFT"},{20,y+3,0,16},label)
        controls[name]=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{160,y,width or 490,22},value,nil,"%c",32768)
        controls[name].enabled=function() return not busy end
    end
    field("database","Save database",42,preferences.database,395)
    field("dataFolder","Game data folder",76,preferences.dataFolder,395)
    field("account","Existing account",110,preferences.account)
    field("name","Character",144,tab.localExileCharacter or "")
    controls.results=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{20,180,630,325},warning or "Choose characters.db (or legacy saves.db). Game data is detected beside it; Browse if stored elsewhere.",nil,"%z",32768,nil,16)
    local function result(text) controls.results:SetText(text) end
    local function fingerprint() return json.encode({trim(controls.database.buf),trim(controls.dataFolder.buf),trim(controls.account.buf),trim(controls.name.buf)}) end
    local function request(operation,key)
        return {operation=operation,database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf),name=trim(controls.name.buf),item=itemText,previewKey=key}
    end
    local function check(heading)
        if busy then return end
        previewKey=nil; busy=true; result("Checking the item and character...")
        local sent=fingerprint()
        M.Request(request("item-preview"),function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            commands=reply.commands or {}; nextCommand=1
            if not reply.blocked then previewKey=reply.previewKey; checked=sent end
            result((heading or "")..M.DescribeItem(reply))
        end)
    end
    local function inspect()
        if busy then return end
        previewKey=nil; busy=true
        M.Request({operation="inspect",database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf)},function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            if reply.dataFolder then controls.dataFolder:SetText(reply.dataFolder) end
            keepDatabase(path,controls)
            local accounts=reply.accounts or {}
            local selected=trim(controls.account.buf):lower()
            local matched
            for _,account in ipairs(accounts) do if account:lower()==selected then matched=account; break end end
            -- A database can belong to several people. Never silently choose its first account.
            controls.account:SetText(matched or (#accounts==1 and accounts[1]) or "")
            local characters=reply.characters or {}
            local wanted=trim(controls.name.buf):lower(); local found; local names={}
            for _,character in ipairs(characters) do
                names[#names+1]=display(character.name)
                if character.name:lower()==wanted then found=character.name end
            end
            controls.name:SetText(found or (#characters==1 and characters[1].name) or "")
            if trim(controls.account.buf)=="" then result("Accounts: "..table.concat(accounts,", ").."\nEnter the account that owns the character."); return end
            check(trim(controls.name.buf)=="" and "Characters: "..table.concat(names,", ").."\n" or nil)
        end)
    end
    local function browse(kind)
        if busy then return end
        local chosen=pickFile(kind,result)
        if chosen then
            if kind=="data" then controls.dataFolder:SetText(chosen:match("^(.*)[/\\]"))
            else controls.database:SetText(chosen); controls.dataFolder:SetText("") end
            previewKey=nil; inspect()
        end
    end
    local function send()
        if busy then return end
        if not previewKey or checked~=fingerprint() then previewKey=nil; result("The destination changed. Click Check Again before sending."); return end
        M.SavePreferences(path,{database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf),league=preferences.league})
        local key=previewKey; previewKey=nil; busy=true; result("Sending the item...")
        local character=trim(controls.name.buf)
        M.Request(request("item-send",key),function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            tab.localExileCharacter=character -- On the tab: LoadModule runs this file again for every dialog.
            result(M.DescribeItem(reply))
        end)
    end
    local function copyCommand()
        if #commands==0 then return end
        Copy(commands[nextCommand])
        nextCommand=nextCommand%#commands+1
    end
    controls.databaseBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,42,85,22},"Browse...",function() browse("database") end)
    controls.dataBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,76,85,22},"Browse...",function() browse("data") end)
    controls.check=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{20,525,105,26},"Check Again",function() if trim(controls.name.buf)=="" then inspect() else check() end end)
    controls.send=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{140,525,130,26},"Send",send)
    controls.copy=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{285,525,150,26},"Copy Command",copyCommand)
    controls.copy.label=function() return #commands>1 and string.format("Copy Command %d/%d",nextCommand,#commands) or "Copy Command" end
    controls.close=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{540,525,110,26},"Close",function() if not busy then closed=true; main:ClosePopup() end end)
    for _,name in ipairs({"check","close","databaseBrowse","dataBrowse"}) do controls[name].enabled=function() return not busy end end
    controls.send.enabled=function() return not busy and previewKey~=nil end
    controls.copy.enabled=function() return #commands>0 end
    local popup=main:OpenPopup(670,570,"evryBuild - Send Item to LocalExile",controls,"check","database","close")
    if trim(controls.database.buf)~="" then inspect() end
    return popup
end
function M.Open(tab)
    local path=main.userPath.."LocalExile.json"
    local preferences,warning=M.ReadPreferences(path)
    local controls={}; local busy=false; local closed=false; local previewKey; local checkedBuild
    local function field(name,label,y,value,width)
        controls[name.."Label"]=new("LabelControl"):LabelControl({"TOPLEFT",nil,"TOPLEFT"},{20,y+3,0,16},label)
        controls[name]=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{160,y,width or 490,22},value,nil,"%c",32768)
        controls[name].enabled=function() return not busy end
    end
    field("database","Save database",42,preferences.database,395)
    field("dataFolder","Game data folder",76,preferences.dataFolder,395)
    field("account","Existing account",110,preferences.account)
    field("name","New character",144,"")
    field("league","League",178,preferences.league)
    controls.note=new("LabelControl"):LabelControl({"TOPLEFT",nil,"TOPLEFT"},{20,214,0,14},"Local export: no API or token. Missing gameplay effects are kept when loadable.")
    controls.results=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{20,240,630,265},warning or "Choose characters.db (or legacy saves.db). Game data is detected beside it; Browse if stored elsewhere.",nil,"%z",32768,nil,16)
    local function result(text) controls.results:SetText(text) end
    local function inspect()
        if busy then return end
        previewKey=nil; busy=true
        M.Request({operation="inspect",database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf)},function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            if reply.dataFolder then controls.dataFolder:SetText(reply.dataFolder) end
            keepDatabase(path,controls)
            local accounts=reply.accounts or {}
            local selected=trim(controls.account.buf):lower()
            local matched
            for _,account in ipairs(accounts) do if account:lower()==selected then matched=account; break end end
            -- A database can belong to several people. Never silently choose its first account.
            controls.account:SetText(matched or (#accounts==1 and accounts[1]) or "")
            result("Accounts: "..table.concat(reply.accounts or {},", ").."\nExisting leagues: "..table.concat(reply.leagues or {},", ")..
                "\nServer version: "..display(reply.serverVersion).."\n"..display(reply.next))
        end)
    end
    local function browse(kind)
        if busy then return end
        local chosen=pickFile(kind,result)
        if chosen then
            if kind=="data" then controls.dataFolder:SetText(chosen:match("^(.*)[/\\]"))
            else controls.database:SetText(chosen); controls.dataFolder:SetText("") end
            previewKey=nil; inspect()
        end
    end
    controls.databaseBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,42,85,22},"Browse...",function() browse("database") end)
    controls.dataBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,76,85,22},"Browse...",function() browse("data") end)
    local function submit(preview)
        if busy then return end
        local ok,code=pcall(function() return tab.build:SaveDB("code") end)
        if not ok or type(code)~="string" then result("Could not export the active build."); return end
        local request={operation=preview and "preview" or "export", database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),
            account=trim(controls.account.buf),name=trim(controls.name.buf),league=trim(controls.league.buf),code=code}
        local fingerprint=json.encode({request.database,request.dataFolder,request.account,request.name,request.league,code})
        if not preview and (not previewKey or checkedBuild~=fingerprint) then previewKey=nil; result("Preview the current build and destination before exporting."); return end
        request.previewKey=preview and nil or previewKey; previewKey=nil
        M.SavePreferences(path,request)
        busy=true; result(preview and "Checking the local build and database..." or "Backing up SQLite and exporting the character...")
        M.Request(request,function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            if preview then previewKey=reply.previewKey; checkedBuild=fingerprint end
            result(M.Describe(reply))
        end)
    end
    controls.inspect=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{20,525,105,26},"Inspect DB",inspect)
    controls.preview=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{140,525,110,26},"Preview",function() submit(true) end)
    controls.create=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{265,525,220,26},BUTTON,function() submit(false) end)
    controls.close=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{540,525,110,26},"Close",function() if not busy then closed=true; main:ClosePopup() end end)
    for _,name in ipairs({"inspect","preview","create","close","databaseBrowse","dataBrowse"}) do controls[name].enabled=function() return not busy end end
    controls.create.enabled=function() return not busy and previewKey~=nil end
    return main:OpenPopup(670,570,"evryBuild - Export to LocalExile",controls,"databaseBrowse","database","close")
end
-- Character import: the exporter reads the save read-only and answers with the character JSON PoB imports from the
-- official site, so ImportTab's own importers place the items, gems, jewels and passives.
function M.DescribeImport(reply, skippedTattoos, unplacedJewels)
    local s=reply.summary or {}
    local lines={string.format("Imported %s: %s level %s (%s)",display(s.name),display(s.class),display(s.level),display(s.league)),
        string.format("%s items, %s gems, %s tree jewels, %s passives",display(s.items),display(s.gems),display(s.jewels),display(s.passives))}
    for _,name in ipairs(skippedTattoos or {}) do lines[#lines+1]="- PoB does not know the tattoo "..display(name).."; that passive keeps its own stats." end
    for _,name in ipairs(unplacedJewels or {}) do lines[#lines+1]="- PoB does not know the passive tree socket of "..display(name).."; that jewel was left out." end
    for _,warning in ipairs(reply.warnings or {}) do lines[#lines+1]="- "..display(warning) end
    if (reply.warningCount or 0)>#(reply.warnings or {}) then lines[#lines+1]="More warnings were shortened." end
    lines[#lines+1]="Close this window to see the build. Check the Configuration tab for buffs, charges and enemy settings."
    return table.concat(lines,"\n")
end
-- Modifiers of the server's mods come as their stats, which are worded here: "{modded:Id;stat=value}".
function M.WordModdedLines(item)
    for _,key in ipairs({"implicitMods","explicitMods","enchantMods","scourgeMods"}) do
        if type(item[key])=="table" then
            local lines={}
            for _,line in ipairs(item[key]) do
                local text=type(line)=="table" and line.description or line
                local id,stats=tostring(text):match("^{modded:([^;}]*)(.*)}$")
                if not id then lines[#lines+1]=line
                else
                    local values={}
                    for name,value in stats:gmatch(";([^=;]+)=(%-?%d+)") do values[#values+1]={name,tonumber(value)} end
                    for _,worded in ipairs(moddedData.ModifierLines(id,values)) do
                        -- One line each, as the official site has them.
                        for part in worded:gmatch("[^\n]+") do
                            lines[#lines+1]=type(line)=="table" and {description=part,flags=line.flags} or part
                        end
                    end
                end
            end
            item[key]=lines
        end
    end
    for _,socketed in ipairs(type(item.socketedItems)=="table" and item.socketedItems or {}) do M.WordModdedLines(socketed) end
end
function M.ApplyImport(tab, character, options)
    -- Fails for a class no tree has, before anything of the build is replaced.
    if options.tree then tab:TreeVersionOf(character) end
    for _,list in ipairs({"equipment","jewels"}) do
        for _,item in ipairs(type(character[list])=="table" and character[list] or {}) do M.WordModdedLines(item) end
    end
    local skipped={}
    local overrides=character.passives and character.passives.skill_overrides
    if options.tree and overrides then
        local spec=tab.build.spec
        local known=spec and spec.tree and spec.tree.tattoo and spec.tree.tattoo.nodes or {}
        for node,override in pairs(overrides) do
            if type(override)~="table" or not known[override.name] then
                skipped[#skipped+1]=type(override)=="table" and override.name or tostring(node); overrides[node]=nil
            end
        end
    end
    -- Sockets a server's mod added have a place in the save that isn't known here.
    local unplaced={}
    if options.tree and type(character.jewels)=="table" then
        for _,jewel in ipairs(character.jewels) do
            if jewel.inventoryId=="PassiveJewels" and not tab:JewelSocketOf(jewel) then
                unplaced[#unplaced+1]=trim(jewel.name)~="" and jewel.name or jewel.typeLine or "a jewel"
            end
        end
    end
    if options.items then tab:ImportItemsAndSkills(character,options.clearItems,options.clearSkills,options.ignoreSwap) end
    if options.tree then tab:ImportPassiveTreeAndJewels(character,options.clearJewels) end
    return skipped,unplaced
end
function M.OpenImport(tab)
    local path=main.userPath.."LocalExile.json"
    local preferences,warning=M.ReadPreferences(path)
    local controls={}; local busy=false; local closed=false; local characters={}
    local function field(name,label,y,value,width)
        controls[name.."Label"]=new("LabelControl"):LabelControl({"TOPLEFT",nil,"TOPLEFT"},{20,y+3,0,16},label)
        controls[name]=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{160,y,width or 490,22},value,nil,"%c",32768)
        controls[name].enabled=function() return not busy end
    end
    field("database","Save database",42,preferences.database,395)
    field("dataFolder","Game data folder",76,preferences.dataFolder,395)
    field("account","Account",110,preferences.account)
    controls.characterLabel=new("LabelControl"):LabelControl({"TOPLEFT",nil,"TOPLEFT"},{20,147,0,16},"Character")
    controls.character=new("DropDownControl"):DropDownControl({"TOPLEFT",nil,"TOPLEFT"},{160,144,490,22},{})
    controls.character.enabled=function() return not busy and #characters>0 end
    local function check(name,label,x,y,state,tooltip)
        controls[name]=new("CheckBoxControl"):CheckBoxControl({"TOPLEFT",nil,"TOPLEFT"},{x,y,18},label,nil,tooltip,state)
        controls[name].enabled=function() return not busy end
    end
    check("tree","Passive tree and jewels",180,180,true)
    check("items","Items and skills",400,180,true)
    check("clearJewels","Delete jewels",180,206,true,"Remove this build's tree jewels before importing the character's.")
    check("clearItems","Delete equipment",400,206,true,"Remove this build's equipped items before importing the character's.")
    check("clearSkills","Delete skills",180,232,true,"Remove this build's socket groups before importing the character's gems.")
    check("ignoreSwap","Ignore weapon swap",400,232,false,"Leave the second weapon set out.")
    controls.results=new("EditControl"):EditControl({"TOPLEFT",nil,"TOPLEFT"},{20,262,630,243},warning or "Choose characters.db (or legacy saves.db). The character is read only; nothing in the save changes.",nil,"%z",32768,nil,16)
    local function result(text) controls.results:SetText(text) end
    local function selected()
        local index=controls.character.selIndex
        return characters[index] and characters[index].name
    end
    local function inspect()
        if busy then return end
        busy=true
        M.Request({operation="inspect",database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf)},function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            if reply.dataFolder then controls.dataFolder:SetText(reply.dataFolder) end
            keepDatabase(path,controls)
            local accounts=reply.accounts or {}
            local wanted=trim(controls.account.buf):lower(); local matched
            for _,account in ipairs(accounts) do if account:lower()==wanted then matched=account; break end end
            -- A database can belong to several people. Never silently choose its first account.
            controls.account:SetText(matched or (#accounts==1 and accounts[1]) or "")
            characters={}
            local labels={}
            if trim(controls.account.buf)~="" then
                for _,character in ipairs(reply.characters or {}) do
                    characters[#characters+1]=character
                    labels[#labels+1]=string.format("%s (level %s, %s)",display(character.name),display(character.level),display(character.league))
                end
            end
            if controls.character.SetList then controls.character:SetList(labels) else controls.character.list=labels end
            controls.character.selIndex=1
            if trim(controls.account.buf)=="" then result("Accounts: "..table.concat(accounts,", ").."\nEnter the account that owns the character, then Inspect DB.")
            elseif #characters==0 then result("This account has no characters yet.")
            else result("Choose the character, then Import.\nImporting replaces what is ticked above in this build.") end
        end)
    end
    local function browse(kind)
        if busy then return end
        local chosen=pickFile(kind,result)
        if chosen then
            if kind=="data" then controls.dataFolder:SetText(chosen:match("^(.*)[/\\]"))
            else controls.database:SetText(chosen); controls.dataFolder:SetText("") end
            inspect()
        end
    end
    local function import()
        if busy then return end
        local name=selected()
        if not name then result("Inspect the database and choose a character first."); return end
        local options={tree=controls.tree.state,items=controls.items.state,clearJewels=controls.clearJewels.state,
            clearItems=controls.clearItems.state,clearSkills=controls.clearSkills.state,ignoreSwap=controls.ignoreSwap.state}
        if not options.tree and not options.items then result("Tick the passive tree, the items, or both."); return end
        M.SavePreferences(path,{database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf),league=preferences.league})
        busy=true; result("Reading "..display(name).."...")
        M.Request({operation="import",database=trim(controls.database.buf),dataFolder=trim(controls.dataFolder.buf),account=trim(controls.account.buf),name=name},function(reply,err)
            busy=false; if closed then return end
            if err then result(err); return end
            if type(reply.character)~="table" then result("The exporter did not return a character."); return end
            local ok,skipped,unplaced=pcall(M.ApplyImport,tab,reply.character,options)
            if not ok then result("The character was read but PoB could not import it: "..display(skipped)); return end
            result(M.DescribeImport(reply,skipped,unplaced))
        end)
    end
    controls.databaseBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,42,85,22},"Browse...",function() browse("database") end)
    controls.dataBrowse=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{565,76,85,22},"Browse...",function() browse("data") end)
    controls.inspect=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{20,525,105,26},"Inspect DB",inspect)
    controls.import=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{140,525,130,26},"Import",import)
    controls.close=new("ButtonControl"):ButtonControl({"TOPLEFT",nil,"TOPLEFT"},{540,525,110,26},"Close",function() if not busy then closed=true; main:ClosePopup() end end)
    for _,name in ipairs({"inspect","close","databaseBrowse","dataBrowse"}) do controls[name].enabled=function() return not busy end end
    controls.import.enabled=function() return not busy and selected()~=nil end
    local popup=main:OpenPopup(670,570,"evryBuild - Import from LocalExile",controls,"import","database","close")
    if trim(controls.database.buf)~="" then inspect() end
    return popup
end
function M.Attach(tab)
    if tab.controls.localExileSend then return end
    tab.controls.sectionBuild.height=250
    tab.controls.localExileSend=new("ButtonControl"):ButtonControl({"TOPLEFT",tab.controls.importCodeMode,"BOTTOMLEFT"},{0,12,190,24},BUTTON,function() M.Open(tab) end)
    tab.controls.localExileImport=new("ButtonControl"):ButtonControl({"LEFT",tab.controls.localExileSend,"RIGHT"},{8,0,200,24},IMPORT_BUTTON,function() M.OpenImport(tab) end)
    tab.controls.localExileNote=new("LabelControl"):LabelControl({"TOPLEFT",tab.controls.localExileSend,"BOTTOMLEFT"},{0,6,0,14},"Export to, or import a character from, a local characters.db or saves.db; no API required.")
end
if type(attachedTab)=="table" and attachedTab.controls then M.Attach(attachedTab) end
return M
