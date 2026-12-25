"""Checks of the "3.29 Modded" version: the whole program is loaded with a small modded.json, as the server mod evryBuild Sync
writes it, and with none.
  python tests/evrybuild/test_modded.py -v
"""
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
RUNTIME = ROOT / 'runtime'

# Of the game's item classes that share a type here.
NEW_BASES = [('Life', 'LifeFlask'), ('Mana', 'ManaFlask'), ('Hybrid', 'HybridFlask'), ('Utility', 'UtilityFlask'), ('Sword', 'One Hand Sword'),
    ('Rapier', 'Thrusting One Hand Sword'), ('Dagger', 'Dagger'), ('Rune', 'Rune Dagger'), ('Staff', 'Staff'), ('Warstaff', 'Warstaff'), ('Eye', 'AbyssJewel'), ('Charm', 'AnimalCharm')]
# Only an older tree has its image.
ICON = 'Art/2DArt/SkillIcons/passives/AttackTotemMultiple.png'
def stat_mod(stat, low, high): return {'id': 'Test', 'stats': [[stat, low, high]]}

# life189 gives 5% increased Armour and maximum Life in the game. Here one mod made it +5 to maximum Life and another
# doubles every passive: the server's own total, 10, is what counts.
SNAPSHOT = {
    'format': 1,
    'changed': {
        'passives': {
            'life189': {'skill': 50904, 'name': 'Life and Armour', 'stats': [['base_maximum_life', 10]],
                'icon': 'Art/2DArt/SkillIcons/passives/increasedarmorandlife.dds', 'links': [408, 6981, 22627, 24755, 47175],
                'at': [-2824.3, 1642.4, 3, 9]},
            # One that only cluster jewels have, put on the tree.
            'mana_mastery': {'skill': 63559, 'name': 'Mana Mastery', 'stats': [], 'icon': '', 'mastery': 'Mana'},
            'tester_start': {'skill': 62001, 'name': 'Tester', 'stats': [], 'icon': '', 'ascendancy': 'TestAscendancy', 'ascendancyStart': True, 'links': [62002], 'at': [9000, -9000, 0, 0]},
            'tester_life': {'skill': 62002, 'name': 'Tested', 'stats': [['base_maximum_life', 30]], 'icon': '', 'ascendancy': 'TestAscendancy', 'links': [62001], 'at': [300, 0, 0, 0]},
            'cooked_alive': {'skill': 408, 'name': 'Cooked Alive', 'notable': True, 'stats': [['base_maximum_life', 7]], 'icon': '', 'links': [50904], 'at': [-2700, 1500, 0, 0]},
            # Renamed.
            'resolute_technique1138': {'skill': 31961, 'name': 'Steady Hand', 'stats': [['resolute_technique', 1]], 'icon': 'Art/2DArt/SkillIcons/passives/KeystoneResoluteTechnique.dds', 'keystone': True, 'flavour': 'Great tacticians learn that consistency often trumps potential.', 'links': [63282], 'at': [-7952.3, 487.6, 0, 0]},
            'life_notable1697': {'skill': 55485, 'name': 'Iron Constitution', 'stats': [['maximum_life_+%', 10], ['base_maximum_life', 20]], 'icon': 'Art/2DArt/SkillIcons/passives/Constitution.dds', 'notable': True, 'links': [12382, 13714, 65034], 'at': [-1402.8, 818.7, 3, 11]},
            # A passive at a place no tree has, and a jewel socket that was taken out.
            'broken': {'skill': 61000, 'name': 'Broken', 'stats': [], 'icon': '', 'links': [], 'at': [100, 100, 2, 40]},
            'made_socket': {'skill': 61198, 'name': 'Basic Jewel Socket', 'stats': [], 'icon': '', 'socket': True, 'links': [], 'at': [9000, 9000, 0, 0]},
            'removed_socket': {'skill': 31683, 'name': 'Basic Jewel Socket', 'stats': [], 'icon': '', 'socket': True},
            # What a hand-edited or damaged file can have: none of it may cost the other changes.
            'text': 'no passive', 'nameless': {'skill': 61001, 'stats': [], 'links': [], 'at': [100, 100, 2, 1]},
            'between_places': {'skill': 61002, 'name': 'Half', 'stats': [], 'links': [], 'at': [100, 100, 2, 1.5]},
            'own_neighbour': {'skill': 61003, 'name': 'Alone', 'stats': [], 'icon': '', 'links': [61003], 'at': [9000, 9000, 0, 0]},
            'affliction_maximum_life': {'skill': 1, 'name': 'Life', 'stats': [['maximum_life_+%', 8]], 'icon': ''},
        },
        'ascendancies': {'TestAscendancy': {'name': 'Tester', 'character': 'Witch', 'rect': '', 'colour': '', 'flavour': ''},
            'Necromancer': {'name': 'Bonecaller', 'character': 'Witch', 'rect': '', 'colour': '300, 10, 20', 'flavour': ''}},
        'uniques': {'Facebreaker': {'name': 'Facebreaker', 'base': 'Stealth Gloves', 'level': 1, 'implicits': [], 'mods': [{'id': 'CriticalMultiplierUniqueGlovesDexInt2', 'stats': [['base_critical_strike_multiplier_+', 90, 90]]}]},
            # On another base, on one of several with that name, with a base for each variant, and on a base evryBuild writes without the umlaut.
            "Kaom's Sign": {'name': "Kaom's Sign", 'base': 'Coral Ring', 'implicits': [stat_mod('base_maximum_life', 20, 30)], 'mods': [stat_mod('additional_strength', 10, 20)],
                'variants': [{'name': '', 'base': 'Gold Ring', 'mods': [stat_mod('base_maximum_mana', 5, 6)], 'implicits': [stat_mod('base_item_found_rarity_+%', 6, 15)]}]},
            'Call of the Brotherhood': {'name': 'Call of the Brotherhood', 'base': 'Two-Stone Ring', 'implicits': [stat_mod('base_maximum_life', 20, 30)], 'mods': []},
            'Beacon of Madness': {'name': 'Beacon of Madness', 'base': 'Two-Toned Boots', 'implicits': [], 'mods': [stat_mod('base_maximum_life', 500, 600)], 'variants': [
                {'name': name, 'base': 'Two-Toned Boots', 'mods': [stat_mod(stat, 10, 20)], 'implicits': [{'id': id, 'stats': [['base_maximum_mana', 1, 2]]}]}
                for name, stat, id in (('Chaos', 'additional_dexterity', 'ColdAndLightningResistImplicitBoots1'), ('Physical', 'additional_strength', 'FireAndColdResistImplicitBoots1_'))]},
            'Duskdawn': {'name': 'Duskdawn', 'base': 'Maelstr\u00f6m Staff', 'implicits': [], 'mods': [stat_mod('base_maximum_life', 7, 7)]},
            # evryBuild knows its gems, the server only a number. The other is one unique for each of its bases there.
            "Replica Dragonfang's Flight": {'name': "Replica Dragonfang's Flight", 'base': 'Onyx Amulet', 'implicits': [stat_mod('additional_all_attributes', 15, 20)],
                'mods': [stat_mod('random_skill_gem_level_+_index', 1, 287), stat_mod('base_maximum_life', 500, 600)]},
            "Precursor's Emblem|Ruby Ring": {'name': "Precursor's Emblem", 'base': 'Ruby Ring', 'implicits': [stat_mod('base_fire_damage_resistance_%', 40, 50)], 'mods': []},
            'Pure Talent': {'name': 'Pure Talent', 'base': 'Viridian Jewel', 'implicits': [], 'limit': 1, 'mods': [
                stat_mod('local_unique_jewel_movement_speed_+%_with_passive_tree_connected_to_ranger_start', 9, 9)]},
            'Mightblood Ire': {'name': 'Mightblood Ire', 'base': 'Ironwood Tincture', 'implicits': [
                {'id': 'TinctureStunThresholdImplicit1', 'stats': [['stun_duration_+%_with_tinctured_weapons', 15, 25], ['stun_threshold_reduction_+%_with_tinctured_weapons', 40, 40]]}],
                'mods': [stat_mod('local_tincture_toxicity_rate_+%', -50, -40)]},
            'Pearl of Tsoatha': {'name': 'Pearl of Tsoatha', 'base': 'Prismatic Ring', 'implicits': [{'id': 'AllResistancesImplicitRing1', 'stats': [['base_resist_all_elements_%', 8, 10]]}],
                'mods': [{'id': 'AllResistancesUniqueRing98', 'stats': [['base_resist_all_elements_%', 27, 34]]}, {'id': 'ElementalDamageUnique__5', 'stats': [['elemental_damage_+%', 60, 90]]},
                    stat_mod('local_pearl_random_support_gem_1_index', 1, 164)]},
            'Test Band': {'name': 'Test Band', 'base': 'Iron Ring', 'level': 1, 'implicits': [], 'mods': [{'id': 'TestUnique', 'stats': [['base_maximum_life', 30, 40]]}, {'id': 'TestOneValue', 'stats': [['base_maximum_mana', 25]]}]}},
        # Mjolner's gem has no cost in the game either, which the server leaves out.
        'skills': {'SupportUniqueMjolnerLightningSpellsCastOnHit': {'cast': 1000, 'stats': {':requires': 1}}, 'Fireball': {'cast': 500, 'stats': {':requires': 1}}, 'EnduringCry': {'cast': 800, 'stats': {':requires': 16}}, 'FlamethrowerTrap': {'cast': 1000, 'stats': {':requires': 16, 'base_skill_effect_duration': 8000}}},
        # Of a wrong kind where evryBuild would only notice when it calculates.
        'classes': {'Witch': {'strength': 14, 'dexterity': 14, 'intelligence': 32, 'life': 'abc', 'mana': 34},
            'Marauder': {'strength': 40, 'dexterity': 20, 'intelligence': 25, 'life': 138, 'mana': 134}},
        'baseLevels': {'Metadata/Items/Rings/Ring1': {'name': 'Iron Ring', 'level': 33}},
        'uniqueLevels': {'KaomsSign': {'name': "Kaom's Sign", 'base': 'Coral Ring', 'level': 44}},
        'cluster': {'alsoGrant': {'thousand': 2000}},
        'modifiers': {
            'TinctureCooldownRecovery1': {'hash': 42402, 'name': 'Lucid', 'domain': 34, 'type': 1, 'level': 1, 'group': 'TinctureCooldownRecovery',
                'stats': [['local_tincture_cooldown_recovery_+%', 26, 34]], 'weights': [['tincture', 800], ['default', 0]]},
            'IncreasedLife12': {'hash': 1, 'name': 'Prime', 'domain': 1, 'type': 1, 'level': 86, 'group': 'IncreasedLife',
                'stats': [['base_maximum_life', 200, 210]], 'weights': [['body_armour', 1000], ['default', 0]], 'tags': ['life']},
            # A prefix of the game's that is a suffix now.
            'IncreasedLife8': {'hash': 3, 'name': 'of Life', 'domain': 1, 'type': 2, 'level': 1, 'group': 'IncreasedLife', 'stats': [['base_maximum_life', 90, 99]], 'weights': [['default', 1000]]},
            **{id: {'hash': 3, 'name': 'Other', 'domain': 1, 'type': 1, 'level': 1, 'group': 'IncreasedLife', 'stats': [stat], 'weights': [['default', 1000]]}
                for id, stat in (('IncreasedLife5', ['base_cannot_be_frozen', 1, 1]), ('IncreasedLife6', ['attack_speed_+%', 10, 15]), ('IncreasedLife7', ['base_maximum_life', -50, -40]))},
            # One the game keeps for uniques, which a server lets items have.
            'LocalIncreaseSocketedProjectileGemLevel1': {'hash': 58554, 'name': '', 'domain': 1, 'type': 3, 'level': 1, 'group': 'Any', 'stats': [['local_socketed_projectile_gem_level_+', 1, 1]], 'weights': [['default', 1000]]},
            **{id: {'hash': 4, 'name': '', 'domain': 1, 'type': 28, 'level': 1, 'group': 'TestExarch', 'stats': [['base_maximum_life', *roll]], 'weights': [['default', 1000]]}
                for id, roll in (('TestExarchLife', (1, 2)), ('TestExarchMoreLife', (3, 4)))},
            'TestNewSuffix': {'hash': 2, 'name': 'of Tests', 'domain': 1, 'type': 2, 'level': 1, 'group': 'TestNewSuffix',
                'stats': [['base_maximum_mana', 500, 600]], 'weights': [['body_armour', 1000], ['default', 0]], 'tags': ['mana']},
        },
        'bases': {
            # The game's own, one of a race event with the same name, and a quiver of the first ones.
            'Metadata/Items/Tinctures/Tincture2': {'name': 'Rosethorn Tincture', 'class': 'Tincture', 'domain': 34, 'tags': ['default', 'tincture'], 'level': 18, 'requires': [0, 0, 0],
                'implicits': [{'id': 'TinctureCriticalStrikeChanceImplicit1', 'stats': [['critical_strike_chance_+%_with_tinctured_weapons', 140, 200]]}], 'tincture': {'manaBurn': 0.7, 'cooldown': 4}},
            'Metadata/Items/Tinctures/TinctureCriticalStrike': {'name': 'Rosethorn Tincture', 'class': 'Tincture', 'domain': 34, 'tags': ['default', 'tincture'], 'level': 1, 'requires': [0, 0, 0],
                'implicits': [], 'tincture': {'manaBurn': 1, 'cooldown': 20}},
            'Metadata/Items/Quivers/Quiver5': {'name': 'Light Quiver', 'class': 'Quiver', 'domain': 1, 'tags': ['default', 'quiver'], 'level': 1, 'requires': [0, 0, 0],
                'implicits': [stat_mod('additional_dexterity', 100, 120)]},
            'Metadata/Items/Armours/BodyArmours/BodyInt17': {'name': 'Vaal Regalia', 'class': 'Body Armour', 'domain': 1,
                'tags': ['armour', 'body_armour', 'default', 'int_armour', 'top_tier_base_item_type'], 'level': 60,
                'requires': [0, 0, 150], 'implicits': [], 'affixes': [4, 5],
                'armour': {'armour': [0, 0], 'evasion': [0, 0], 'energyShield': [300, 400], 'ward': [0, 0], 'block': 0}},
            'Metadata/Items/Armours/BodyArmours/BodyStr17': {'name': 'Glorious Plate', 'class': 'Body Armour', 'domain': 1, 'tags': ['body_armour', 'str_armour', 'armour', 'default'],
                'level': 1, 'requires': ['abc', 0, 0], 'implicits': []},
            'Metadata/Items/Test/Graft': {'name': 'Freezing Tulgraft', 'class': 'Graft', 'domain': 38, 'tags': ['default', 'graft'], 'level': 1, 'requires': [0, 0, 0],
                'implicits': [], 'affixes': [3, 3]},
            **{f'Metadata/Items/Test/New{n}': {'name': 'New '+name, 'class': kind, 'domain': 1, 'tags': ['default'], 'level': 1, 'requires': [0, 0, 0], 'implicits': []}
                for n, (name, kind) in enumerate(NEW_BASES)},
            # The numbers of its affixes are missing, so none of it is used.
            'Metadata/Items/Armours/Helmets/HelmetStr11': {'name': 'Eternal Burgonet', 'class': 'Helmet', 'domain': 1,
                'tags': ['armour', 'default', 'helmet', 'str_armour', 'top_tier_base_item_type'], 'level': 69, 'requires': [1, 0, 0], 'implicits': [], 'affixes': [],
                'armour': {'armour': [1, 2], 'evasion': [0, 0], 'energyShield': [0, 0], 'ward': [0, 0], 'block': 0}},
        },
    },
    'removed': {'uniques': [5], 'modifiers': ['DivergentCommandmentOfInfernoOnCritUnique__1', 'AllResistancesImplicitRing1', 'ElementalDamageUnique__5']},
    'grants': {'damaged': 5, 'no_points': {'attributeStats': [{'attribute': 'strength', 'per': 0, 'stats': [['base_maximum_life', 1]]}]}, 'a_first': {'attributes': {'strength': {'life': [3, 1]}}}, 'example': {
        'player': [{'class': None, 'ascendancies': None, 'stats': [['base_movement_velocity_+%', 20]]},
            {'class': 'Witch', 'ascendancies': None, 'stats': [['base_maximum_life', 1000]]}],
        'attributes': {'strength': {'life': [1, 1]}},
        'attributeStats': [{'attribute': 'intelligence', 'per': 10, 'stats': [['base_maximum_energy_shield', 2]]}]}},
}

SCRIPT = r'''
dofile("HeadlessWrapper.lua")
local result = { latest = latestTreeVersion, display = treeVersions[latestTreeVersion].display, count = #treeVersionList, error = moddedData.error }
newBuild()
local function frame() build.buildFlag = true; runCallback("OnFrame"); return build.calcsTab.mainOutput end
local spec = build.spec
local function passive() local node = build.spec.tree.nodes[50904]; return { lines = node.sd, life = node.modList:Sum("BASE", nil, "Life") } end
result.alsoGrant = spec.tree.clusterAlsoGrant
for _, class in pairs(spec.tree.classes) do for _, own in pairs(class.classes) do if own.name == "Tester" then result.ascendancy = class.name end end end
for _, raw in ipairs(data.uniques.modded or {}) do result.unique = raw end
result.version, result.passive = spec.treeVersion, passive()
local regalia = data.itemBases["Vaal Regalia"]
result.base = { min = regalia.armour.EnergyShieldBaseMin, max = regalia.armour.EnergyShieldBaseMax }
result.damaged = { data.itemBases["Eternal Burgonet"].armour.ArmourBaseMin, data.itemBases["Eternal Burgonet"].req.str }
result.roll, result.new = data.itemMods.Item.IncreasedLife12[1], data.itemMods.Item.TestNewSuffix and data.itemMods.Item.TestNewSuffix[1]
local rare = new("Item"):Item("Rarity: RARE\nTest\nVaal Regalia\nCrafted: true\nImplicits: 0\n")
result.limits = { rare.prefixes.limit or rare.affixLimit / 2, rare.suffixes.limit or rare.affixLimit / 2 }
result.graft = new("Item"):Item("Rarity: RARE\nTest\nFreezing Tulgraft\nCrafted: true\nImplicits: 0\n").affixLimit
result.newBases = {}
for name, base in pairs(data.itemBases) do if name:find("^New ") then result.newBases[name] = { base.type, base.subType } end end
result.fromZero = moddedData.Lines({ { "base_maximum_life", 0, 10 } })[1]
result.controls = build.itemsTab.controls.displayItemAffix9 ~= nil
spec:SelectClass(0); local o = frame()
result.scion = { life = o.Life, speed = o.MovementSpeedMod, shield = o.EnergyShield, str = o.Str, int = o.Int }
spec:SelectClass(3); result.witch = frame().Life
local LE = LoadModule("Modules/LocalExile")
local item = { explicitMods = { "{modded:TestNewSuffix;base_maximum_mana=555}", { description = "{modded:IncreasedLife12;base_maximum_life=205}", flags = { fractured = true } }, "+1 to Level" },
	enchantMods = { "{modded:TestEffect;display_nothing=1}", "{modded:TestOther;local_display_no_such_thing=1}", "{modded:TestThird;dummy_stat_display_nothing=1}", "{modded:TestBare}" } }
LE.WordModdedLines(item)
result.item = item
local function treeOf(class) build.importTab:ImportPassiveTreeAndJewels({ class = class, level = 1, league = "Standard", jewels = {}, passives = { hashes = {}, hashes_ex = {} } }, false) end
treeOf("Witch"); result.imported = build.spec.treeVersion
local ok, message = pcall(treeOf, "Nobody"); result.unknown = not ok and message
local cluster = data.clusterJewels.jewels["Medium Cluster Jewel"].skills
result.otherSize = cluster.affliction_maximum_life ~= nil; result.listed = rawget(cluster, "affliction_maximum_life") ~= nil
result.socket = { tree = build.latestTree.nodes[31683] ~= nil, slot = build.itemsTab.sockets[31683] ~= nil, broken = (build.latestTree.nodes[61000] or build.latestTree.nodes[61001] or build.latestTree.nodes[61002]) ~= nil }
result.alone = build.latestTree.nodes[61003] ~= nil
local function fireball(group)
	local gem = build.skillsTab.socketGroupList[group or 1].gemList[1]
	return { cast = data.skills.Fireball.castTime, level = gem.reqLevel }
end
build.skillsTab:PasteSocketGroup("Slot: Body Armour\nFireball 20/0  1\n"); frame()
result.gem = fireball()
if moddedData.version then
	local other = new("PassiveSpec"):PassiveSpec(build, "3_29")
	build.calcsTab:GetMiscCalculator()({ spec = other }); local during = data.skills.Fireball.castTime
	runCallback("OnFrame"); result.between = { during = during, after = fireball() }
	build.treeTab:ConvertToVersion("3_29", true, false, true); frame()
	result.stock = { gem = fireball(), version = build.spec.treeVersion, passive = passive(), offered = build.treeTab.showConvert }
	build.treeTab:ConvertToVersion(moddedData.LatestLike(build.spec.treeVersion), true, false); frame()
	result.back = { gem = fireball(), version = build.spec.treeVersion, passive = passive(), offered = build.treeTab.showConvert }
end
-- A mod took the cooldown of a warcry and a trap away.
result.cries = {}
for _, name in ipairs({ "Enduring Cry", "Flamethrower Trap" }) do
	newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..name.." 20/0  1\n"); build.mainSocketGroup = 1; frame()
	table.insert(result.cries, launch.promptMsg or build.calcsTab.mainOutput.Life); launch.promptMsg = nil
end
for _, class in pairs(build.spec.tree.classes) do for _, own in pairs(class.classes) do if own.name == "Tester" then result.colour = own.flavourTextColour end end end
-- A Foulborn modifier put on and taken off again.
if moddedData.version then
	for _, list in pairs(data.uniques) do for _, raw in pairs(list) do if raw:match("^%s*Facebreaker\n") then
		local item = new("Item"):Item("Rarity: Unique\n"..raw)
		for old, now in pairs(data.foulbornMap.Facebreaker) do item:MutateMod(old, now, true); item:MutateMod(now, old, false) end
		result.restored = {} for _, line in ipairs(item.explicitModLines) do table.insert(result.restored, line.line) end
	end end end
	local path = os.getenv("EVRYBUILD_MODDED"); local open = io.open
	result.held = { moddedData:HasChanged() }
	io.open = function(name, ...) if name == path then return nil, "held" end return open(name, ...) end
	table.insert(result.held, moddedData:HasChanged()); io.open = open; table.insert(result.held, moddedData:HasChanged())
	io.open = function(name, ...) if name == path then return nil, "gone" end return open(name, ...) end
	table.insert(result.held, moddedData:HasChanged()); table.insert(result.held, moddedData:HasChanged()); io.open = open
	-- Gone, and then as it was read again.
	result.again = moddedData:HasChanged()
end
do
	local node = main:LoadTree(latestTreeVersion).nodes[408]
	result.fromCluster = {}
	for _, other in ipairs(node.linkedId or {}) do table.insert(result.fromCluster, tonumber(other)) end
end
-- Affixes that do something else now, on an item with one that kept the old line.
if moddedData.version then
	result.crafted = {}
	for _, id in ipairs({"IncreasedLife5", "IncreasedLife6", "IncreasedLife7"}) do
		for _, order in ipairs({{id, "IncreasedLifeEnhancedBodyMod___"}, {"IncreasedLifeEnhancedBodyMod___", id}}) do
			local item = new("Item"):Item("Rarity: RARE\nTest\nAstral Plate\nCrafted: true\nPrefix: {range:0}"..order[1].."\nPrefix: {range:0}"..order[2].."\nItem Level: 90\nImplicits: 0")
			item:Craft()
			local lines = {} for _, line in ipairs(item.explicitModLines) do table.insert(lines, line.line) end
			table.sort(lines) table.insert(result.crafted, lines)
		end
	end
end
if moddedData.version then
	newBuild(); build.spec:SelectClass(3); build.spec:SelectAscendClass(#build.spec.curClass.classes)
	build.treeTab:ConvertToVersion("3_29"); result.leftBehind = { build.spec.treeVersion, build.spec.curAscendClassId, build.spec.curAscendClassName }
end
-- Windows that go through what mods added and took out.
do
	local popup = require("Modules.AddImplicitPopup")
	local function add(raw)
		build.itemsTab:SetDisplayItem(new("Item"):Item(raw))
		local ok, err = pcall(popup.AddImplicitToDisplayItem, build.itemsTab, build.itemsTab.displayItem)
		while main.popups[1] do main:ClosePopup() end
		return ok or tostring(err)
	end
	result.implicits = { add("Rarity: RARE\nTest\nEternal Burgonet\nSearing Exarch Item\nItem Level: 100\nCrafted: true\nImplicits: 0\n"),
		add("Rarity: UNIQUE\n"..main.uniqueDB.byTitle["the squire"].raw) }
	local linked = new("PassiveSpec"):PassiveSpec(build, latestTreeVersion)
	local ok, err = pcall(linked.DecodeURL, linked, "https://www.pathofexile.com/passive-skill-tree/3.29.0/AAAABgAACyj6KlNilWh0gseUoLJw2E3aYvhH-egAAQtW-Ec=")
	result.masteryLink = { ok or tostring(err), linked.nodes[63559] ~= nil }
end
-- The game's own two prefix and suffix lines of life regeneration, of which one has decimals.
do
	local item = new("Item"):Item("Rarity: RARE\nTest\nVaal Regalia\nCrafted: true\nPrefix: {range:0}IncreasedEnergyShieldEnhancedModRegen_\nSuffix: {range:0}EnergyShieldRegenerationPerMinute2\nItem Level: 90\nImplicits: 0")
	local ok, err = pcall(item.Craft, item)
	result.summed = { ok or tostring(err) } for _, line in ipairs(item.explicitModLines) do table.insert(result.summed, line.line) end
	local mods = data.itemMods.Item.TestNewSuffix
	result.byLines = mods and mods.tradeHashes == nil
	result.retired = { moddedData.ModifierLines("TestOwn", { { "old_do_not_use_life_leech_from_attack_damage_permyriad_vs_chilled_enemies", 1, 1 } })[1],
		moddedData.ModifierLines("LifeLeechFromAttacksAgainstChilledEnemiesUniqueBelt14", { { "old_do_not_use_life_leech_from_attack_damage_permyriad_vs_chilled_enemies", 100, 100 } })[1] }
end
-- From an ascendancy with a start of its own to a tree without it, and back.
if moddedData.version then
	newBuild(); build.spec:SelectClass(3); build.spec:SelectAscendClass(#build.spec.curClass.classes); build.spec:AddUndoState()
	result.start = build.spec.curAscendClass.startNodeId
	local function import(class, league)
		return pcall(build.importTab.ImportPassiveTreeAndJewels, build.importTab, { class = class, league = league, level = 90, jewels = {},
			passives = { hashes = {}, hashes_ex = {}, mastery_effects = {}, skill_overrides = {}, jewel_data = {} } }, true)
	end
	result.away = {}
	local function note(ok, err) table.insert(result.away, ok and build.spec.treeVersion.." "..build.spec.curAscendClassName or tostring(err)) end
	note(import("Witch", "Ruthless Standard")); note(pcall(build.spec.Undo, build.spec)); note(pcall(build.spec.Redo, build.spec))
	note(import("Tester", "Standard")); note(pcall(build.spec.Undo, build.spec))
	result.refused = { (import("Nobody", "Standard")), build.spec.treeVersion }
end
if moddedData.version then
	local base, mod = data.itemBases["Rosethorn Tincture"], nil
	for _, list in pairs(data.itemMods) do mod = mod or list.TinctureCooldownRecovery1 end
	result.tincture = { base.tincture.cooldown, base.tincture.manaBurn, base.implicit, data.itemBases["Light Quiver"].implicit, mod[1] }
end
-- What an item grants by the game's name.
newBuild()
local amulet = new("Item"):Item("Rarity: Rare\nTest\nOnyx Amulet\nImplicits: 0\nResolute Technique\nAllocates Constitution"); build.itemsTab:AddItem(amulet, true)
build.itemsTab.slots["Amulet"]:SetSelItemId(amulet.id); frame()
local granted = { }
for id in pairs(build.calcsTab.mainEnv.grantedPassives) do table.insert(granted, build.spec.nodes[id].dn) end
result.renamed = { build.calcsTab.mainEnv.modDB:Flag(nil, "NeverCrit") == true, granted, build.calcsTab.mainEnv.keystonesAdded["Resolute Technique"] == true }
-- Two trees of one name, and a class the changed tree doesn't have.
newBuild(); treeOf("Witch")
build.treeTab.specList[2] = new("PassiveSpec"):PassiveSpec(build, latestTreeVersion); build.treeTab:SetActiveSpec(1)
result.active = { }
for _, class in ipairs({ "Necromancer", "Necromancer" }) do treeOf(class); table.insert(result.active, build.treeTab.activeSpec) end
newBuild()
-- A jewel in a passive that is a socket only in one version.
if moddedData.version then
	newBuild(); build.itemsTab:UpdateSockets()
	local slot, item = build.itemsTab.sockets[61198], new("Item"):Item("Rarity: Rare\nTest\nCobalt Jewel\nImplicits: 0\n+500 to maximum Life")
	build.itemsTab:AddItem(item, true); slot:SetSelItemId(item.id); build.itemsTab:PopulateSlots()
	result.sockets = {}
	for _, version in ipairs({ "3_29_modded", "3_29" }) do
		build.treeTab:ConvertToVersion(version, false, false, true)
		local node
		local function life(id)
			slot:SetSelItemId(id); node = build.spec.nodes[61198]
			node.alloc = true; build.spec.allocNodes[61198] = node; build.itemsTab:UpdateSockets()
			return frame().Life
		end
		local without = life(0); local with = life(item.id)
		table.insert(result.sockets, { node.type == "Socket", slot.inactive, with - without >= 500 })
	end
	-- As it is made, before a server's change to it.
	local made = data.uniques.generated
	data.uniques.generated = { }; LoadModule("Data/Uniques/Special/Generated")
	data.uniques.generated, made = made, data.uniques.generated
	for _, raw in ipairs(made) do if raw:match("^Pearl of Tsoatha") then
		result.pearl = #new("Item"):Item(raw, "UNIQUE").implicitModLines
	end end
end
if moddedData.version then
	result.moved, result.emblems = {}, 0
	for _, list in pairs(data.uniques) do for _, raw in pairs(list) do
		local title = raw:match("^%s*([^\n]+)")
		if title == "Pure Talent" or title == "Mightblood Ire" then
			result[title] = { }
			local item = new("Item"):Item(raw, "UNIQUE")
			for _, list in ipairs({ item.implicitModLines, item.explicitModLines }) do
				for _, line in ipairs(list) do table.insert(result[title], line.line) end
			end
		elseif title == "Pearl of Tsoatha" then
			local item, active = new("Item"):Item(raw, "UNIQUE"), 0
			for _, line in ipairs(item.explicitModLines) do if item:CheckModLineVariant(line) then active = active + 1 end end
			result.pearlChanged = { #item.variantList, #item.implicitModLines, active, raw:find("(60-90)% increased Elemental Damage", 1, true) ~= nil }
		end
		if title == "Precursor's Emblem" then result.emblems = result.emblems + 1 end
		if title == "Replica Dragonfang's Flight" then
			local item = new("Item"):Item(raw, "UNIQUE")
			result.dragonfang = { #item.variantList, item.implicitModLines[1].line, #item.implicitModLines, (raw:find("+(500-600) to maximum Life", 1, true)) ~= nil, raw:find("(1-287)", 1, true) == nil }
		end
		if title == "Kaom's Sign" or title == "Call of the Brotherhood" or title == "Beacon of Madness" or title == "Duskdawn" then
			local function show(item)
				local lines = { item.baseName or "none" }
				for _, of in ipairs({ item.implicitModLines, item.explicitModLines }) do for _, line in ipairs(of) do
					if item:CheckModLineVariant(line) then table.insert(lines, line.line) end
				end end
				return table.concat(lines, ", ")
			end
			local item = new("Item"):Item(raw, "UNIQUE")
			result.moved[title] = { show(item) }
			if item.usesVariantGroups then
				item.variantGroupSelections = { 2 }; item:BuildAndParseRaw(); table.insert(result.moved[title], show(item))
			end
		end
	end end
end
-- A second set of skills isn't shown when the version changes.
if moddedData.version then
	newBuild()
	-- The first group is looked at anew when its set is shown.
	for _ = 1, 2 do build.skillsTab:PasteSocketGroup("Slot: Body Armour\nFireball 20/0  1\n") end
	frame()
	local shown = build.skillsTab.activeSkillSetId
	build.skillsTab:NewSkillSet(shown + 1); table.insert(build.skillsTab.skillSetOrderList, shown + 1); build.skillsTab:SetActiveSkillSet(shown + 1)
	build.treeTab:ConvertToVersion("3_29", true, false, true); frame()
	build.skillsTab:SetActiveSkillSet(shown); result.otherSet = fireball(2).level
	-- The build of a modded server where its changes are and aren't.
	local asked; local popup = main.OpenMessagePopup
	main.OpenMessagePopup = function(_, title) asked = (asked or "")..title end
	local function open()
		asked = nil
		local function saved() return { elem = "Spec", attrib = { treeVersion = "3_29_modded", classId = "3", ascendClassId = "0", nodes = "" } } end
		build.treeTab:Load({ elem = "Tree", attrib = {}, saved(), saved() }) return { build.spec.treeVersion, asked or "" } end
	result.opened = open()
	local modded = treeVersions["3_29_modded"]; treeVersions["3_29_modded"] = nil
	result.openedWithout = open(); treeVersions["3_29_modded"] = modded; main.OpenMessagePopup = popup
end
-- Importing a class no tree has leaves the build alone.
result.kept = {}
for _, who in ipairs({ { "Nobody", "Standard" }, { "Tester", "Ruthless SSF" } }) do
	newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\nFireball 20/0  1\n")
	local ok, message = pcall(LE.ApplyImport, build.importTab, { class = who[1], level = 50, league = who[2], equipment = {}, jewels = {}, passives = { hashes = {}, hashes_ex = {} } }, { tree = true, items = true, clearItems = true, clearSkills = true })
	table.insert(result.kept, { ok, message:match(who[1]), #build.skillsTab.socketGroupList })
end
newBuild(); LE.ApplyImport(build.importTab, { class = "Occultist", level = 50, league = "Ruthless", equipment = {}, jewels = {}, passives = { hashes = {}, hashes_ex = {} } }, { tree = true })
result.ruthless = { build.spec.treeVersion, build.spec.curAscendClassName }
-- One that a mod replaced: by its new and its old name, in the normal and the Ruthless tree.
result.replaced = {}
for _, who in ipairs(moddedData.version and { { "Bonecaller", "Standard" }, { "Bonecaller", "Ruthless" }, { "Necromancer", "Standard" }, { "Necromancer", "Ruthless" } } or { { "Necromancer", "Standard" } }) do
	newBuild(); LE.ApplyImport(build.importTab, { class = who[1], level = 50, league = who[2], equipment = {}, jewels = {}, passives = { hashes = {}, hashes_ex = {} } }, { tree = true })
	table.insert(result.replaced, { build.spec.treeVersion, build.spec.curAscendClassName })
end
-- The loadouts of a build of 3.29.
newBuild()
for i, name in ipairs({ "A", "B" }) do
	build.treeTab.specList[i] = new("PassiveSpec"):PassiveSpec(build, "3_29"); build.treeTab.specList[i].title = name
	if i > 1 then build.itemsTab:NewItemSet(i); build.itemsTab.itemSetOrderList[i] = i end
	build.itemsTab.itemSets[i].title = name
end
local function loadouts()
	build:SyncLoadouts(); local found = {}
	for _, entry in ipairs(build.controls.buildLoadouts.list) do if entry == "A" or entry == "B" then table.insert(found, entry) end end
	return found
end
build.treeTab:SetActiveSpec(1); result.loadouts = loadouts()
build.controls.buildLoadouts.selFunc(1, "B"); result.chosen = { build.treeTab.activeSpec, build.itemsTab.activeItemSetId }
-- With a converted copy of the same name, the name is that one's.
build.treeTab.specList[3] = new("PassiveSpec"):PassiveSpec(build, latestTreeVersion); build.treeTab.specList[3].title = "A"
build.controls.buildLoadouts.selFunc(1, "A"); result.converted_chosen = build.treeTab.activeSpec
result.lines = {}
for _, line in ipairs({ "Non-Travel Attack Skills Repeat 2 additional Times", "Gain 2 Flask Charges when you deal a Critical Strike", "You can apply 2 additional Curses",
	"Attack Skills fire 2 additional Projectiles while wielding a Claw or Dagger", "You can inflict +2 Hallowing Flames on Enemies",
	"Inflict Withered for two seconds on Hit if there are 5 or fewer Withered Debuffs on Enemy", "Minions Hits ignore Enemy Physical Damage Reduction",
	"40% increased Critical Strike Chance if you've Summoned a Totem in the past 8 seconds" }) do
	local mods, extra = modLib.parseMod(line)
	local value = mods and not extra and mods[1].value or "not read"
	table.insert(result.lines, type(value) == "table" and value.mod.value or value)
end
-- An ascendancy is found again when other mods add theirs before it, and isn't mistaken for another when it is gone.
if moddedData.version then
	newBuild(); build.spec:SelectClass(3); build.spec:SelectAscendClass(#build.spec.curClass.classes)
	local xml = { elem = "Spec" }; build.spec:Save(xml)
	local classes = build.spec.curClass.classes
	local function reopened() local spec = new("PassiveSpec"):PassiveSpec(build, moddedData.version); spec:Load(xml, "test"); return { spec.curAscendClassId, spec.curAscendClassName } end
	local mine = #classes
	table.insert(classes, mine, { id = "Another", name = "Another", startNodeId = classes[mine - 1].startNodeId })
	result.ascendancies = { { mine }, reopened() }
	table.remove(classes); table.insert(result.ascendancies, reopened()); table.remove(classes); table.insert(classes, main.tree[moddedData.version].ascendNameMap.Tester.ascendClass)
end
-- A jewel in a socket nobody knows doesn't stop an import.
do
	newBuild()
	local jewel = { inventoryId = "PassiveJewels", x = 60, y = 0, frameType = 2, name = "Lost Eye", typeLine = "Cobalt Jewel", id = "1", properties = {}, explicitMods = {} }
	local ok, _, unplaced = pcall(LE.ApplyImport, build.importTab, { class = "Witch", level = 50, league = "Standard", equipment = {}, jewels = { jewel }, passives = { hashes = {}, hashes_ex = {} } }, { tree = true, items = true })
	result.unplaced = { ok, unplaced, build.spec.curClassName, LE.DescribeImport({}, {}, unplaced):find("Lost Eye", 1, true) ~= nil }
end
-- A link has no version of the server's changes.
newBuild(); build.spec:SelectClass(3); build.spec:SelectAscendClass(#build.spec.curClass.classes)
result.link = { #build.spec.curClass.classes }
local link = build.spec:EncodeURL(treeVersions[build.spec.treeVersion].url)
build.treeTab:OpenImportPopup(); local popup = main.popups[1].controls
popup.name:SetText("Linked", true); popup.edit:SetText(link, true); popup.import.onClick()
result.link = { build.spec.title, build.spec.treeVersion, build.spec.curClassName, build.spec.curSecondaryAscendClassId or 0 }
local decode = common.classes.PassiveSpec.DecodePoePlannerURL
common.classes.PassiveSpec.DecodePoePlannerURL = function(_, _, versionOnly) return versionOnly and "3_29" or nil end
build.treeTab:OpenImportPopup(); popup = main.popups[1].controls
popup.name:SetText("Planned", true); popup.edit:SetText("https://poeplanner.com/abc", true); popup.import.onClick()
common.classes.PassiveSpec.DecodePoePlannerURL = decode
result.planned = { build.spec.title, build.spec.treeVersion }
result.vanity = #data.readLUT(4000, 61003, 1)
-- Converting all trees asks for one version, and each keeps its form.
newBuild()
build.treeTab.specList[1] = new("PassiveSpec"):PassiveSpec(build, "3_28_ruthless"); build.treeTab.specList[2] = new("PassiveSpec"):PassiveSpec(build, "3_28")
build.treeTab:SetActiveSpec(1)
local target = moddedData.LatestLike("3_28_ruthless")
result.converted = { target }
for i = 1, 2 do build.treeTab:SetActiveSpec(i); build.treeTab:ConvertToVersion(target, true, false); table.insert(result.converted, build.treeTab.specList[i].treeVersion) end
result.stays = moddedData.LatestLike("3_29_ruthless")
-- What the server leaves out of a gem.
result.gems = { #data.skills.Fireball.qualityStats, data.skills.SupportUniqueMjolnerLightningSpellsCastOnHit.levels[1].manaMultiplier }
result.withoutLevel = pcall(build.skillsTab.SetGemRequirements, build.skillsTab, { level = 99, gemData = { grantedEffect = data.skills.Fireball } })
do
	-- A jewel without a place or a name.
	newBuild()
	local jewels = { { inventoryId = "PassiveJewels", typeLine = "Cobalt Jewel" }, { inventoryId = "PassiveJewels", x = 60, name = " " } }
	for i, jewel in ipairs(jewels) do jewel.id, jewel.frameType, jewel.properties, jewel.explicitMods = tostring(i), 2, {}, {} end
	local ok, _, unplaced = pcall(LE.ApplyImport, build.importTab, { class = "Witch", level = 50, league = "Standard", equipment = {}, jewels = jewels, passives = { hashes = {}, hashes_ex = {} } }, { tree = true, items = true })
	result.nameless = { ok, unplaced }
	-- Totems of the last 8 seconds.
	local function condition(option, skill)
		newBuild(); if option then build.configTab.input[option] = true end
		if skill then build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..skill.." 20/0  1\n"); build.mainSocketGroup = 1 end
		build.configTab:BuildModList(); frame()
		local modDB = build.calcsTab.mainEnv.modDB
		local function met(name) return modDB:Flag(nil, "Condition:"..name) == true or modDB.conditions[name] == true end
		return { met("SummonedTotemRecently"), met("SummonedTotemInPast8Sec") }
	end
	result.totems = { condition(), condition("conditionSummonedTotemInPast8Sec"), condition("conditionSummonedTotemRecently"), condition(nil, "Holy Flame Totem"),
		modLib.parseMod("40% increased Critical Strike Chance if you've Summoned a Totem in the past 8 seconds")[1][1].var }
	-- Numbers with more than one full stop.
	local first, second = copyTable(data.itemMods.Item.IncreasedLife3), copyTable(data.itemMods.Item.IncreasedLife4)
	first[1], second[1] = "Version 1.2.3 of 10..", "Version 1.2.3 of 5.."; second.statOrder = first.statOrder
	data.itemMods.Item.TestDots1, data.itemMods.Item.TestDots2 = first, second
	local item = new("Item"):Item("Rarity: RARE\nTest\nAstral Plate\nCrafted: true\nPrefix: TestDots1\nPrefix: TestDots2\nItem Level: 90\nImplicits: 0")
	local ok, err = pcall(item.Craft, item)
	result.dots = ok and item.explicitModLines[1].line or tostring(err)
	data.itemMods.Item.TestDots1, data.itemMods.Item.TestDots2 = nil, nil
	-- With variant groups, a line that is only for a variant is of no group and stays hidden: the exporter does the same.
	item = new("Item"):Item("Rarity: MAGIC\nIron Ring\nVariant: A\nVariant: B\nSelected Variant Group: 1=1\nImplicits: 0\n{group:1}{variant:1}+12 to maximum Life\n{variant:1,2}+16 to maximum Life\n+3 to maximum Mana")
	result.ungrouped = {}
	for _, line in ipairs(item.explicitModLines) do table.insert(result.ungrouped, item:CheckModLineVariant(line) == true) end
end
result.leech = moddedData.ModifierLines("LifeLeechFromAttacksAgainstChilledEnemiesUniqueBelt14", { { "old_do_not_use_life_leech_from_attack_damage_permyriad_vs_chilled_enemies", 300, 300 } })
result.granted = { moddedData.Lines({ { "mod_granted_passive_hash", -14586, -14586 } })[1], moddedData.Lines({ { "mod_granted_passive_hash", 50950, 50950 } })[1] }
for _, class in pairs(main:LoadTree(latestTreeVersion).classes) do for _, own in pairs(class.classes) do if own.name == "Bonecaller" then result.clamped = own.flavourTextColour end end end
if moddedData.version then
	local last for _, raw in pairs(data.uniques.modded) do if raw:match("^%s*Precursor's Emblem\n") then last = raw end end
	result.lastByTitle = last ~= nil and main.uniqueDB.byTitle["precursor's emblem"].raw == new("Item"):Item(last, "UNIQUE").raw
end
result.side = data.itemMods.Item.IncreasedLife8.type
-- Which cluster jewels the list of notables says one can be on.
result.canAppear = { pcall(function()
	local tab = build.itemsTab
	tab:SetDisplayItem(new("Item"):Item("Rarity: MAGIC\nMedium Cluster Jewel\nCrafted: true\nPrefix: None\nSuffix: None\nItem Level: 84\nCluster Jewel Skill: affliction_chaos_damage_over_time_multiplier\nCluster Jewel Node Count: 4\nImplicits: 0"))
	for _, name in ipairs({ "displayItemAffix1", "displayItemAffix2" }) do
		local control = tab.controls[name]
		for index, value in ipairs(control.list) do
			local mod = type(value) == "table" and value.modList and tab.displayItem.affixes[value.modId or value.modList[1]]
			if mod and mod[1] == "1 Added Passive Skill is Eldritch Inspiration" then
				local tooltip = new("Tooltip"):Tooltip()
				local popups = main.popups -- there is no tooltip while one is open
				main.popups, tab.selControl = { }, nil
				control.tooltipFunc(tooltip, "DROP", index, value)
				main.popups = popups
				local size, lines = nil, { }
				for _, line in ipairs(tooltip.lines) do
					local text = StripEscapes(line.text or "")
					if text:find("^%a+ Cluster Jewel:") then size = text; lines[size] = { } elseif size and text:find("^    ") then table.insert(lines[size], (text:gsub("^ +", ""))) end
				end
				result.appearsOn = lines
			end
		end
	end
end) }
result.bloodline = select(2, pcall(build.importTab.TreeVersionOf, build.importTab, { class = "Oshabi", league = "Ruthless" }))
result.levels = { base = data.itemBases["Iron Ring"].req.level }
for _, list in pairs(data.uniques) do
	for _, raw in ipairs(type(list) == "table" and list or { }) do
		if type(raw) == "string" and raw:find("^%s*Kaom's Sign\n") then result.levels.unique = raw:match("LevelReq: (%d+)") end
	end
end
for _, class in pairs(build.spec.tree.classes) do
	if class.name == "Marauder" then result.levels.class = { class.base_str, class.base_dex, class.base_int, class.moddedLife, class.moddedMana } end
end
io.stdout:write("\nRESULT ", require("dkjson").encode(result), "\n")
'''

# The first tree again, with images of an older one (a passive's and its disabled one) that have no size and then with ones
# that can't be loaded.
SPRITES = r'''
dofile("HeadlessWrapper.lua")
local version, icon = moddedData.version, "ICON"
local result, handle, asked = { }, NewImageHandle, 0
local function again(load)
	NewImageHandle = function()
		local own = handle()
		local usual = own.Load
		function own:Load(name, ...) self.old = name:find("3_24", 1, true) ~= nil; if self.old then asked = asked + 1; load() end return usual(self, name, ...) end
		function own:ImageSize() if self.old then return end return 100, 100 end
		return own
	end
	main.tree[version] = nil
	local ok, tree = pcall(main.LoadTree, main, version)
	NewImageHandle = handle
	table.insert(result, { ok or tostring(tree), ok and tree.nodes[50904] ~= nil and tree.spriteMap[icon] == nil, ok and tree.nodes[62002] ~= nil, asked, moddedData.treeFailed == true })
end
again(function() end); again(function() error("no such image") end)
io.stdout:write("\nRESULT ", require("dkjson").encode(result), "\n")
'''

# The file while the program runs: broken, without changes, with some. And preferences nobody can read.
WATCHED = r'''
dofile("HeadlessWrapper.lua")
local path = os.getenv("EVRYBUILD_MODDED")
local folder = path:gsub("[^/\\]+$", "")
local function write(name, text) local file = io.open(name, "wb"); file:write(text); file:close() end
local result = { changed = { }, folders = { } }
for _, text in ipairs({ '{"format":1,"changed":{},"removed":{},"grants":{}}', '{"form', '{"format":1,"changed":{"ascendancies":{"A":{"name":"A","character":"Witch"}}}}' }) do
	write(path, text); table.insert(result.changed, moddedData:HasChanged())
end
for _, text in ipairs({ '{"dataFolder', '[1', '7', '{"a":"'..("x"):rep(20000)..'"}' }) do
	write(folder.."LocalExile.json", text)
	local ok, found = pcall(moddedData.DataFolder, folder)
	table.insert(result.folders, ok and found == nil or tostring(found))
end
io.stdout:write("\nRESULT ", require("dkjson").encode(result), "\n")
'''


def unusual(level, duration, corpse, radius):
    return {name: {'cast': 1000, 'stats': stats} for name, stats in {
        'HolyFlameTotem': {':requires': level}, 'StormBrand': {':requires': 1, 'base_skill_effect_duration': duration, 'base_sigil_repeat_frequency_ms': 750},
        'SupportSpellTotem': {':requires': 1, 'totem_support_gem_level': level},
        'Unearth': {':requires': 1, 'unearth_base_corpse_level': corpse},
        **{name: {':requires': 1, 'base_skill_effect_duration': duration} for name in ('Spark', 'Blight', 'PenanceBrandAltX', 'EarthquakeAltX', 'FlamethrowerTrap')},
        # The game's has both of its stats twice.
        'ExsanguinateAltX': {':requires': 1, 'spell_minimum_base_physical_damage': 1000, 'spell_maximum_base_physical_damage': 2000},
        'ExplosiveTrap': {':requires': 1, 'active_skill_base_tertiary_area_of_effect_radius': radius}}.items()}

# Two linked passives of the game, and one of a league that evryBuild takes out of the tree.
PAIR, WILDWOOD = (60472, 23027), 699

# Values a mod can give that the game never has. 36931 is a socket within a large cluster jewel, 26725 the one it is in.
UNUSUAL = {'format': 1, 'changed': {'skills': unusual(0, 0, 0, 0),
    'passives': {'nested': {'skill': 36931, 'name': 'Small Jewel Socket', 'socket': True, 'stats': [], 'icon': '', 'links': [26725], 'at': [-6915.5, 2421.9, 2, 3]},
        # At the same place as another, and beside one that only a cluster jewel has.
        **{f'twin{n}': {'skill': 62010 + n, 'name': 'Twin', 'stats': [], 'icon': '', 'links': [62011 - n, 408], 'at': [9500, 9500, 0, 0]} for n in (0, 1)},
        # Masteries that become something else, a socket far from everything, and a cluster jewel's notable on the tree.
        'was_mastery': {'skill': 9586, 'name': 'Socket Now', 'socket': True, 'stats': [], 'icon': '', 'links': [62020], 'at': [13000, 13000, 0, 0]},
        'was_mastery2': {'skill': 10141, 'name': 'Life Now', 'stats': [['base_maximum_life', 50]], 'icon': '', 'links': [], 'at': [-13000, 13000, 0, 0]},
        'beside_socket': {'skill': 62020, 'name': 'Far Away', 'stats': [], 'icon': '', 'links': [65536], 'at': [11000, 11000, 0, 0]},
        'cluster_notable': {'skill': 45128, 'name': 'Fanned', 'notable': True, 'stats': [['base_maximum_life', 70]], 'icon': '', 'links': [], 'at': [-13000, -13000, 0, 0]},
        'new_mastery': {'skill': 62022, 'name': 'Life Focus', 'mastery': 'Life', 'stats': [], 'icon': '', 'links': [], 'at': [-9900, 9900, 0, 0]},
        # A notable that is none any more, two linked passives moved together, and a link to a passive that isn't loaded.
        'was_notable': {'skill': 52789, 'name': 'Circle of Life', 'stats': [], 'icon': '', 'links': [], 'at': [12500, 12500, 0, 0]},
        **{f'moved{n}': {'skill': PAIR[n], 'name': 'Moved', 'stats': [], 'icon': '', 'links': [PAIR[1 - n]], 'at': [-9500, -9500, 0, 0]} for n in (0, 1)},
        'to_wildwood': {'skill': 62021, 'name': 'Wild', 'stats': [], 'icon': '', 'links': [WILDWOOD], 'at': [-9700, 9700, 0, 0]},
        # Sockets of a cluster jewel, without their place.
        'nested2': {'skill': 10532, 'name': 'Medium Jewel Socket', 'socket': True, 'stats': [], 'icon': ''},
        # More than a build can be saved with.
        'large_id': {'skill': 65536, 'name': 'Large', 'stats': [], 'icon': '', 'links': [], 'at': [9600, 9600, 0, 0]},
        'by_nested': {'skill': 62005, 'name': 'Beside', 'stats': [], 'icon': '', 'links': [36931], 'at': [9000, 9000, 0, 0]},
        'small': {'skill': 33989, 'name': 'Small Now', 'stats': [], 'icon': '', 'links': [], 'at': [-9000, -9000, 0, 0]},
        'notable': {'skill': 26725, 'name': 'Once a Socket', 'notable': True, 'stats': [['base_maximum_life', 50]], 'icon': '', 'links': [], 'at': [-9000, 9000, 0, 0]}},
    'bases': {'Metadata/Items/Armours/BodyArmours/BodyInt17': {**SNAPSHOT['changed']['bases']['Metadata/Items/Armours/BodyArmours/BodyInt17'], 'affixes': [20, 20]},
        'Metadata/Items/Armours/Shields/ShieldInt99': {'name': 'Titanium Spirit Shield', 'class': 'Shield', 'domain': 1, 'tags': ['armour', 'default', 'focus', 'int_armour', 'shield', 'top_tier_base_item_type'],
            'level': 68, 'requires': [0, 0, 159], 'implicits': [], 'armour': {'armour': [0, 0], 'evasion': [0, 0], 'energyShield': [67, 77], 'ward': [0, 0], 'block': 0}},
        'Metadata/Items/Test/Accent': {'name': 'Caf\u00e9 Band', 'class': 'Ring', 'domain': 1, 'tags': ['default', 'ring'], 'level': 1, 'requires': [0, 0, 0], 'implicits': []}},
    'uniques': {'Accented': {'name': 'Accented', 'base': 'Caf\u00e9 Band', 'implicits': [], 'mods': [stat_mod('base_maximum_life', 1, 1)]}, 'Skin of the Lords': {'name': 'Skin of the Lords', 'base': 'Simple Robe', 'implicits': [], 'mods': []}, 'Test Band': {'name': 'Test Band', 'base': 'Iron Ring', 'implicits': [], 'mods': [], 'groups': [
        {'section': 'Explicit', 'count': 0, 'options': [stat_mod('base_maximum_life', 5, 5), stat_mod('base_maximum_mana', 6, 6)]},
        {'section': 'Explicit', 'count': 2, 'options': [stat_mod('additional_strength', n, n) for n in (1, 2, 3)]}]}}},
    'removed': {}, 'grants': {'odd': {'attributeStats': [{'attribute': 'strength', 'per': 1, 'stats': [['base_cannot_be_frozen', 1], ['base_maximum_mana', 1000]]}],
        'player': [{'class': None, 'ascendancies': None, 'stats': [['support_gems_socketed_in_amulet_also_support_body_skills', 1], ['attribute_requirements_can_be_satisfied_by_%_of_ascendance', 10]]}]}}}
UNUSUAL_SCRIPT = r'''
dofile("HeadlessWrapper.lua")
local result = { skills = { }, missing = 0, error = moddedData.error }
newBuild()
local spec = build.spec
for _, connector in pairs(spec.tree.connectors) do
	if not (spec.nodes[connector.nodeId1] and spec.nodes[connector.nodeId2]) then result.missing = result.missing + 1 end
end
local node = spec.nodes[26725]
result.node = { node.type, spec.tree.notableMap["once a socket"] ~= nil, spec.tree.sockets[26725] == nil, isValueInArray(spec.tree.formerSockets, 26725) ~= nil }
local rare = new("Item"):Item("Rarity: RARE\nTest\nVaal Regalia\nCrafted: true\nImplicits: 0\n")
result.limits = { rare.prefixes.limit, rare.suffixes.limit }
result.small = { spec.nodes[33989].type, spec.nodes[33989].isJewelSocket ~= nil }
result.uniques, result.large = #data.uniques.modded, spec.nodes[65536] ~= nil
for _, raw in ipairs(data.uniques.modded) do if raw:find("Test Band", 1, true) then result.unique = raw end end
result.accent = new("Item"):Item("Rarity: NORMAL\nCaf\195\169 Band\n").baseName
local function frame() build.buildFlag = true; runCallback("OnFrame"); build.calcsTab:BuildOutput(); return build.calcsTab.mainOutput end
result.mana = frame().Mana
build.itemsTab:CreateDisplayItemFromRaw("Rarity: NORMAL\nTitanium Spirit Shield\n"); build.itemsTab:AddDisplayItem()
result.shield = { frame().ShieldBlockChance, build.itemsTab.slots["Weapon 2"].selItemId ~= 0 }
newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\nFireball 20/0  1\nSpell Totem 20/0  1\n"); build.mainSocketGroup = 1
result.spellTotem = frame().TotemLife
for _, name in ipairs({ "Holy Flame Totem", "Storm Brand", "Unearth", "Explosive Trap" }) do
	newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..name.." 20/0  1\n"); build.mainSocketGroup = 1
	local ok, err = pcall(function()
		build.buildFlag = true; runCallback("OnFrame")
		build.calcsTab:BuildOutput(); build.viewMode = "CALCS"; runCallback("OnFrame")
		local output = build.calcsTab.mainOutput
		result.skills[name] = { output.TotemLife or 0, output.BrandTicks or 0, output.CorpseLevel or 0, output.AreaOfEffectRadiusTertiary or 0 }
	end)
	if not ok then result.skills[name] = tostring(err) elseif build.calcsTab.mainEnv == nil then result.skills[name] = "nothing calculated" end
end
local tree = spec.tree
result.masteries = { tree.nodes[9586].type, tree.nodes[10141].type, tree.nodes[10141].sd[1], tree.nodes[62020] ~= nil }
result.tooltip = pcall(function() build.treeTab.viewer:AddNodeName(new("Tooltip"):Tooltip(), spec.nodes[9586], build) end)
result.timeless = { pcall(function() build.treeTab:FindTimelessJewel() end) }
result.timeless[2] = tostring(result.timeless[2])
main:ClosePopup()
result.requirements = { pcall(function() for _, str in ipairs({ 0, 100 }) do build:AddRequirementsToTooltip(new("Tooltip"):Tooltip(), 1, str, 0, 0) end end) }
newBuild(); spec = build.spec
local socket = spec.nodes[2491]
spec:AllocNode(socket)
local jewel = new("Item"):Item("Rarity: RARE\nCluster\nLarge Cluster Jewel\nCluster Jewel Skill: affliction_fire_damage\nCluster Jewel Node Count: 8\nImplicits: 3\nAdds 8 Passive Skills\n2 Added Passive Skills are Jewel Sockets\nAdded Small Passive Skills grant: 12% increased Fire Damage\n1 Added Passive Skill is Fan the Flames\n")
build.itemsTab:AddItem(jewel, true); spec.jewels[2491] = jewel.id; spec:BuildClusterJewelGraphs()
result.jewel = { }
for id, node in pairs(spec.nodes) do if id >= 65536 and node.type == "Notable" then result.jewel = { node.dn, node.sd[1] } end end
-- What a timeless jewel says of a notable: more than one addition.
spec = build.spec
local plain, vain = spec.nodes[52789], new("Item"):Item("Rarity: UNIQUE\nGlorious Vanity\nTimeless Jewel\nRadius: Large\nImplicits: 0\nBathed in the blood of 2000 sacrificed in the name of Xibaqua\nPassives in radius are Conquered by the Vaal\nHistoric\n")
local readLUT = data.readLUT
data.readLUT = function() return { 3, 4, 5, 10, 11, 12 } end
plain.conqueredBy = nil
result.vain = { plain and plain.type }
build.itemsTab:AddItem(vain, true)
-- The socket isn't connected, so building the paths takes it back.
local function conquer()
	spec.nodes[9586].alloc = true; spec.allocNodes[9586] = spec.nodes[9586]; spec.jewels[9586] = vain.id
	spec:BuildAllDependsAndPaths()
end
result.vain[2] = pcall(conquer)
result.vain[3] = plain.conqueredBy ~= nil
-- Or another notable, which it doesn't become. An ordinary one's replacement it does.
for _, form in ipairs({ "vaal_notable_", "vaal_small_" }) do
	for index, node in ipairs(spec.tree.legion.nodes) do
		if node.id:find(form, 1, true) then
			data.readLUT = function() return { index - 1 + data.timelessJewelAdditions, 5 } end
			conquer()
			table.insert(result.vain, plain.dn == node.dn)
			break
		end
	end
end
spec.jewels[9586] = nil
data.readLUT = readLUT
result.popup = { spec.nodes[62022].type, pcall(function() build.treeTab:ModifyNodePopup(spec.nodes[62022]) end) }
local twice = data.skills.ExsanguinateAltX
result.twice = { }
for i, level in ipairs({ 1, 20 }) do
	local values = calcLib.buildSkillInstanceStats({ level = level, quality = 0 }, twice)
	result.twice[i] = { values.spell_minimum_base_physical_damage, values.spell_maximum_base_physical_damage }
end
-- Every part of those that are calculated by their duration.
result.parts = { }
for _, name in ipairs({ "Spark", "Blight", "Penance Brand of Dissipation", "Earthquake of Amplification", "Flamethrower Trap" }) do
	for part = 1, 2 do
		newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..name.." 20/0  1\n"); build.mainSocketGroup = 1
		build.skillsTab.socketGroupList[1].gemList[1].skillPart = part
		local ok, err = pcall(frame)
		result.parts[name..part] = ok and build.calcsTab.mainOutput.Duration or tostring(err)
	end
end
io.stdout:write("\nRESULT ", require("dkjson").encode(result), "\n")
'''


def child(script=SCRIPT):
    """Runs the script in its own process, whose environment and working directory are the program's."""
    sys.path.insert(0, str(Path(__file__).parent))
    from test_localexile import Lua
    lua = Lua(RUNTIME)
    os.chdir(ROOT / 'src')
    lua.run("io.stdout:setvbuf('line')\n" + script)


# What only a changed tree, skill or unique can have.
def skill(stat): return {'cast': 1000, 'stats': {':requires': 1, 'x': stat}}
ALL_EMBLEMS = 'Prismatic Ring, Ruby Ring, Sapphire Ring, Topaz Ring, Two-Stone Ring (Cold/Lightning), Two-Stone Ring (Fire/Cold), Two-Stone Ring (Fire/Lightning)'
EMBLEMS = ((7, 'Topaz Ring', 57), (8, 'Ruby Ring', 58), (9, 'Prismatic Ring', 59))
EDGES = {'format': 1, 'changed': {
    'skills': {'TestUnmarked': skill(50), 'TestMixed': skill(1000), 'TestStill': skill(20)},
    'passives': {'start': {'skill': 54447, 'name': 'WITCH', 'stats': [], 'icon': '', 'links': [WILDWOOD, 57264]}, # without a place, as one that was taken out
        'cluster_notable': {'skill': 45128, 'name': 'Fanned', 'stats': [['base_maximum_life', 70]], 'icon': '', 'links': [], 'at': [-13000, -13000, 0, 0]},
        'cluster_keystone': {'skill': 12953, 'name': 'Disciple', 'stats': [['base_maximum_life', 60]], 'icon': '', 'links': [], 'at': [-13000, 13000, 0, 0]},
        'still_keystone': {'skill': 3354, 'name': 'Messenger', 'keystone': True, 'stats': [['base_maximum_life', 60]], 'icon': '', 'links': [], 'at': [-14000, 13000, 0, 0]}},
    'uniques': {f'Twin{n}': {'name': 'Twin Band', 'base': base, 'implicits': [], 'mods': [stat_mod('base_maximum_life', n, n)]} for n, base in ((1, 'Iron Ring'), (2, 'Iron Ring'), (3, 'Coral Ring'))}
        # Stand beside evryBuild's own, which has all of these bases: the first, one between and the last.
        | {f'Emblem{n}': {'name': "Precursor's Emblem", 'base': base, 'implicits': [], 'mods': [stat_mod('base_maximum_life', n, n)]} for n, base, _ in EMBLEMS},
    'uniqueLevels': {f'Emblem{n}': {'name': "Precursor's Emblem", 'base': base, 'level': level} for n, base, level in EMBLEMS} | {
        # Of three with this name, and one with one base today, which has another for its old versions.
        'Delusion': {'name': "Doryani's Delusion", 'base': 'Leviathan Greaves', 'level': 71}, 'Moonsorrow': {'name': 'Moonsorrow', 'base': 'Kinetic Wand', 'level': 66},
        'Blightwell': {'name': 'Blightwell', 'base': 'Shield Crab Talisman', 'level': 13}, 'Twin': {'name': 'Twin Band', 'base': 'Iron Ring', 'level': 44}}}, 'removed': {}, 'grants': {}}
EDGES_SCRIPT = r"""
dofile("HeadlessWrapper.lua")
local result = { error = moddedData.error, skills = { }, levels = { } }
newBuild()
local tree = build.spec.tree
local patch = moddedData.PatchTree
moddedData.PatchTree = function(self, read)
	patch(self, read)
	table.insert(read.nodes[54447].out, "99999"); table.insert(read.nodes[54447]["in"], "99998")
	-- Part of an ascendancy now, and a keystone that has a cluster jewel's name in other capitals.
	local notable = read.nodes[45128]
	notable.ascendancyName, notable.isMultipleChoice, notable.isMultipleChoiceOption, notable.isAscendancyStart = "Necromancer", true, true, true
	notable.masteryEffects = { }
	read.nodes[31961].name = "DISCIPLE OF KITAVA"
end
local ok, linked = pcall(function() return new("PassiveTree"):PassiveTree(moddedData.version) end)
moddedData.PatchTree = patch
result.start = { tree.nodes[54447].type, ok or tostring(linked), ok and isValueInArray(linked.nodes[54447].linkedId, 99999) == nil and isValueInArray(linked.nodes[54447].linkedId, 99998) == nil, ok and #linked.nodes[54447].linkedId > 0 }
if ok then
	local form, map = linked.clusterNodeMap["Fan the Flames"], linked.keystoneMap
	result.flags = { linked.nodes[45128].ascendancyName, tostring(form.ascendancyName), tostring(form.isMultipleChoice), tostring(form.isMultipleChoiceOption), tostring(form.isAscendancyStart), tostring(form.masteryEffects) }
	result.capitals = { map["Disciple of Kitava"] == linked.clusterNodeMap["Disciple of Kitava"], map["DISCIPLE OF KITAVA"] == linked.nodes[31961], map["disciple of kitava"] == linked.nodes[31961] }
end
result.emblems = { }
for _, list in pairs(data.uniques) do for _, raw in pairs(type(list) == "table" and list or { }) do
	if type(raw) == "string" and raw:match("^%s*Precursor's Emblem\n") then table.insert(result.emblems, { raw:match("%+(%d) to maximum Life") or "", raw:match("LevelReq: (%d+)") or "", raw }) end
end end
table.sort(result.emblems, function(a, b) return a[1] < b[1] end)
-- The bases an item with this text can have, with the level it needs.
local function basesFrom(raw)
	local found, item = { }, new("Item"):Item("Rarity: UNIQUE\n"..raw)
	for name in pairs(item.baseLines) do table.insert(found, name) end
	table.sort(found)
	return { table.concat(found, ", "), item.requirements.level }
end
local function textsOf(uniques, title)
	local found = { }
	for _, list in pairs(uniques) do for _, raw in pairs(type(list) == "table" and list or { }) do
		if type(raw) == "string" and raw:match("^%s*([^\n]+)") == title then table.insert(found, basesFrom(raw)) end
	end end
	table.sort(found, function(a, b) return a[1] < b[1] end)
	return found
end
local emblem = result.emblems[1][3]
for _, one in ipairs(result.emblems) do one[3] = basesFrom(one[3])[1] end
result.several = { }
for _, title in ipairs({ "Doryani's Delusion", "Moonsorrow", "Blightwell" }) do result.several[title] = textsOf(data.uniques, title) end
for _, list in pairs(data.uniques) do for _, raw in pairs(type(list) == "table" and list or { }) do
	if type(raw) == "string" and raw:match("^%s*Moonsorrow\n") then result.below = raw:match("^%s*Moonsorrow\n{[^\n]+Imbued Wand\n{[^\n]+Kinetic Wand\nLevelReq: 66\n") ~= nil end
end end
-- One with several bases, when the server changes or takes out some of them, or all.
local changed, gone = moddedData.changed, moddedData.removed
local bases = { "Topaz Ring", "Sapphire Ring", "Ruby Ring", "Two-Stone Ring", "Prismatic Ring" }
result.some = { }
for _, count in ipairs({ 1, #bases }) do
	for _, kind in ipairs({ "changed", "removed" }) do
		local levels, ids = { }, { }
		for i = 1, count do levels[i], ids[i] = { name = "Precursor's Emblem", base = bases[i], level = 12 }, "Precursor's Emblem|"..bases[i] end
		moddedData.changed, moddedData.removed = kind == "changed" and { uniqueLevels = levels } or { }, kind == "removed" and { uniques = ids } or { }
		local fake = setmetatable({ uniques = { ring = { emblem } } }, { __index = data })
		moddedData:PatchUniques(fake)
		result.some[kind..count] = textsOf(fake.uniques, "Precursor's Emblem")
	end
end
-- Every unique of the game by its own base, and one that nobody would write.
local all, sources, long = { }, { ring = { "Zed\nIron Ring\n" } }, { "Long", ("{variant:1}Iron Ring\n"):rep(300) }
for list, uniques in pairs(data.uniques) do if type(uniques) == "table" and list ~= "race" and list ~= "modded" then sources[list] = copyTable(uniques) end end
table.insert(sources.ring, table.concat(long, "\n"))
all.Zed, all.Long = { name = "Zed", base = "Iron Ring", level = 91 }, { name = "Long", base = "Iron Ring", level = 91 }
local titles = { }
for _, uniques in pairs(sources) do for _, raw in pairs(uniques) do
	local title = raw:match("^%s*([^\n]+)")
	for line in raw:gmatch("\n([^\n]+)") do
		local base = line:gsub("%b{}", ""):match("^%s*(.*)$")
		if data.itemBases[base] then table.insert(titles, title); all[title..base] = { name = title, base = (base:gsub(" %(.+%)$", "")), level = 91 } end
	end
end end
moddedData.changed, moddedData.removed = { uniqueLevels = all }, { }
local swept = setmetatable({ uniques = sources }, { __index = data })
moddedData:PatchUniques(swept)
result.swept = { count = 0, missed = { } }
for _, uniques in pairs(sources) do for _, raw in pairs(uniques) do
	local title = raw:match("^%s*([^\n]+)")
	-- Not Forbidden Flame and Flesh, which are made from the tree and start with their rarity.
	if (isValueInArray(titles, title) or title == "Long") and title ~= "Rarity: UNIQUE" then
		result.swept.count = result.swept.count + 1
		local _, times = raw:gsub("LevelReq: ", "")
		if times ~= 1 or basesFrom(raw)[2] ~= 91 then table.insert(result.swept.missed, title) end
	end
end end
result.header = { }
for _, raw in pairs(sources.helmet) do if raw:match("^%s*Gorgon's Gaze\n") then result.header = { raw:match("Regicide Mask\nLevelReq: 91\n") ~= nil, basesFrom(raw)[2] } end end
moddedData.changed, moddedData.removed = changed, gone
local form, node = tree.clusterNodeMap["Fan the Flames"], tree.nodes[45128]
result.form = { form.name, form.isNotable == true, node.name, node.isNotable == true, form.sd[1], form.sd ~= node.sd, form.modList ~= node.modList, form.modKey == node.modKey, next(form.out) == nil and form.out ~= node.out }
local kitava = tree.clusterNodeMap["Disciple of Kitava"]
local before, after = build.calcsTab:GetMiscCalculator()
result.keystone = { kitava.type, before({ addNodes = { [kitava] = true } }).Life - after.Life }
-- One that stays a keystone: on the tree and from a cluster jewel it still counts once.
local least, most = math.huge, 0
for i = 1, 20 do
	local form = tree.clusterNodeMap["Lone Messenger"]
	local jewel = { type = "Keystone", id = 70000 + i, dn = form.dn, sd = form.sd, icon = "", expansionSkill = true }
	tree:ProcessNode(jewel)
	local life = before({ addNodes = { [tree.nodes[3354]] = true, [jewel] = true } }).Life - after.Life
	least, most = math.min(least, life), math.max(most, life)
end
result.once = { least, most }
for _, raw in ipairs(data.uniques.modded) do if raw:find("Twin Band", 1, true) then table.insert(result.levels, { raw:match("%+(%d+) to maximum Life"), raw:match("LevelReq: (%d+)") or "" }) end end
table.sort(result.levels, function(a, b) return a[1] < b[1] end)
local fake = { skills = {
	TestUnmarked = { id = "TestUnmarked", stats = { "x", "x" }, levels = { { 3, 4, levelRequirement = 1 } } },
	TestMixed = { id = "TestMixed", stats = { "x", "x" }, levels = { { 0.5, 5, levelRequirement = 1, statInterpolation = { 3, 1 } } } },
	TestStill = { id = "TestStill", stats = { "x" }, baseEffectiveness = 0, levels = { { 0.5, levelRequirement = 1, statInterpolation = { 3 } } } } } }
moddedData:PatchSkills(fake)
moddedData:UseVersion(moddedData.version)
for id, one in pairs(fake.skills) do result.skills[id] = calcLib.buildSkillInstanceStats({ level = 1, quality = 0 }, one).x end
result.grows = fake.skills.TestMixed.levels[1].statInterpolation
moddedData:PatchSkills(data)
result.hash = moddedData.Lines({ { "mod_granted_passive_hash", -100, 100 } })[1]
result.durations = { }
for _, name in ipairs({ "Flamethrower Trap", "Flamethrower Trap of Stability", "Spark", "Blight", "Storm Brand", "Earthquake of Amplification" }) do
	for part = 1, 2 do
		newBuild(); build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..name.." 20/0  1\n"); build.mainSocketGroup = 1
		local gem = build.skillsTab.socketGroupList[1].gemList[1]
		if gem.gemData then
			gem.skillPart = part
			build.configTab.modList:NewMod("Duration", "BASE", -1000, "Test")
			local ok, err = pcall(function() build.buildFlag = true; runCallback("OnFrame"); build.calcsTab:BuildOutput() end)
			result.durations[name..part] = ok and build.calcsTab.mainOutput.Duration or tostring(err)
		end
	end
end
-- What is calculated from a duration when there is none, or a cooldown of nothing.
local function finite(value) return type(value) == "number" and value == value and math.abs(value) < math.huge end
local function calculate(gems, part, source, ...)
	newBuild()
	if gems:find("Explosive Arrow", 1, true) then
		local bow = new("Item"):Item("Rarity: NORMAL\nShort Bow")
		build.itemsTab:AddItem(bow); build.itemsTab.slots["Weapon 1"]:SetSelItemId(bow.id)
	end
	build.skillsTab:PasteSocketGroup("Slot: Body Armour\n"..gems); build.mainSocketGroup = 1
	build.skillsTab.socketGroupList[1].gemList[1].skillPart = part
	build.configTab.input.doomBlastSource = source
	for _, mod in ipairs({ ... }) do build.configTab.modList:NewMod(mod[1], mod[2], mod[3], "Test") end
	local ok, err = pcall(function() build.buildFlag = true; runCallback("OnFrame"); build.calcsTab:BuildOutput() end)
	return ok and build.calcsTab or error(err)
end
local none, bad = { "Duration", "BASE", -1000 }, { }
result.stages, result.bad = { }, bad
local function check(name, tab)
	for _, env in ipairs({ tab.mainEnv, tab.calcsEnv }) do
		for key, value in pairs(env.player.output) do if type(value) == "number" and (value ~= value or (key == "AverageActiveTraps" or key == "HitSpeed" or key == "TotalDPS") and not finite(value)) then table.insert(bad, name.." "..key) end end
		for _, mod in ipairs(env.player.mainSkill.skillModList) do if type(mod.value) == "number" and not finite(mod.value) then table.insert(bad, name.." mod "..mod.name) end end
	end
end
for _, name in ipairs({ "Blight", "Blight of Contagion", "Blight of Atrophy" }) do
	local tab = calculate(name.." 20/0  1\n", 2, nil, none)
	local skill = tab.mainEnv.player.mainSkill
	local id = "Multiplier:"..name:gsub("%s+", "")
	result.stages[name] = { skill.skillModList:Sum("BASE", skill.skillCfg, id.."MaxStages"), skill.skillModList:Sum("BASE", skill.skillCfg, id.."StageAfterFirst") }
	check(name, tab)
end
result.brand = { }
for i, tail in ipairs({ 2000, 0, -1000 }) do
	local tab = calculate("Wintertide Brand 20/0  1\n", 1, nil, none, { "TertiaryDuration", "BASE", tail })
	check("Wintertide Brand "..tail, tab)
	for _, mod in ipairs(tab.mainEnv.player.mainSkill.skillModList) do if mod.source == "Wintertide Brand Average Multiplier" then result.brand[i] = mod.value end end
end
for _, name in ipairs({ "Flamethrower Trap", "Flamethrower Trap of Stability", "Seismic Trap", "Lightning Spire Trap", "Lightning Spire Trap of Zapping" }) do
	check(name, calculate(name.." 20/0  1\n", 1, nil, { "CooldownRecovery", "OVERRIDE", 0 }))
end
result.cry = calculate("Intimidating Cry 20/0  1\n", nil, nil, none).mainOutput.WarcryEffectMod
result.arrow = { }
for part = 1, 2 do
	local tab = calculate("Explosive Arrow 20/0  1\n", part, nil, none)
	check("Explosive Arrow "..part, tab)
	result.arrow[part] = tab.mainOutput.TotalDPS > 0 and tab.mainOutput.HitSpeed
end
result.doom = { }
for i, mod in ipairs({ none, { "Duration", "BASE", 0 } }) do
	local tab = calculate("Despair 20/0  1\nImpending Doom 20/0  1\n", nil, "expiration", mod)
	for index, skill in ipairs(tab.mainEnv.player.activeSkillList) do
		if skill.activeEffect.grantedEffect.name == "Doom Blast" then
			build.skillsTab.socketGroupList[1].mainActiveSkill, build.skillsTab.socketGroupList[1].mainActiveSkillCalcs = index, index
		end
	end
	tab.input.skill_number = 1
	build.buildFlag = true; runCallback("OnFrame"); tab:BuildOutput()
	local player = tab.calcsEnv.player
	result.doom[i] = { player.mainSkill.activeEffect.grantedEffect.name, finite(player.output.SkillTriggerRate), table.concat(player.breakdown.EffectiveSourceRate or { "none" }, " | ") }
end
newBuild()
build.calcsTab.mainEnv.modDB:NewMod("OmniscienceRequirements", "FLAG", true, "Test")
local tooltip = new("Tooltip"):Tooltip()
build:AddRequirementsToTooltip(tooltip, 1, 100, 0, 0)
result.omni = ""
new("CompareEntry"); common.classes.CompareEntry.AddRequirementsToTooltip(build, tooltip, 1, 100, 0, 0)
for _, line in ipairs(tooltip.lines) do result.omni = result.omni..tostring(line.text) end
-- Without the first of the three.
build.calcsTab.mainEnv.modDB:NewMod("OmniAttributeRequirements", "INC", 50, "Test")
result.omniOf = { }
for _, class in ipairs({ build, common.classes.CompareEntry }) do
	local tooltip = new("Tooltip"):Tooltip()
	class.AddRequirementsToTooltip(build, tooltip, 1, nil, 100, 40)
	table.insert(result.omniOf, tooltip.lines[1] and tooltip.lines[1].text or "")
end
newBuild()
local shield = new("Item"):Item("Rarity: UNIQUE\nShattershard\nCrimson Round Shield\nImplicits: 0\nTrigger Level 20 Shield Shatter when you Block")
build.itemsTab:AddItem(shield); build.itemsTab.slots["Weapon 2"]:SetSelItemId(shield.id)
build.configTab.modList:NewMod("Duration", "BASE", -1000, "Test")
result.shatter = { pcall(function()
	build.buildFlag = true; runCallback("OnFrame"); build.mainSocketGroup = #build.skillsTab.socketGroupList; build.calcsTab:BuildOutput()
	local rate = build.calcsTab.mainOutput.SkillTriggerRate or build.calcsTab.mainOutput.CombinedDPS
	return rate == rate and rate < math.huge
end) }
result.shatter[3] = build.calcsTab.mainEnv.player.mainSkill.activeEffect.grantedEffect.name
local order = { }
for i, value in ipairsYield({ "a", "b", "c" }) do order[i] = value end
result.order = table.concat(order)
io.stdout:write("\nRESULT ", require("dkjson").encode(result), "\n")
""".replace('WILDWOOD', str(WILDWOOD))


def program(snapshot, script=SCRIPT):
    with tempfile.TemporaryDirectory(prefix='evrybuild-modded-') as directory:
        path = Path(directory) / 'modded.json'
        if snapshot is not None: path.write_text(snapshot, encoding='utf-8')
        run = subprocess.run([sys.executable, __file__, '--child', script], capture_output=True, text=True, encoding='utf-8', errors='replace',
            timeout=120, env=os.environ | {'EVRYBUILD_MODDED': str(path)})
    lines = [line[7:] for line in run.stdout.splitlines() if line.startswith('RESULT ')]
    if not lines: raise AssertionError((run.stdout + run.stderr)[-3000:])
    return json.loads(lines[0])


class Modded(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if os.name != 'nt': raise unittest.SkipTest('These checks use the Windows runtime DLLs.')
        newer = json.dumps({**SNAPSHOT, 'format': 2})
        empty = json.dumps({'format': 1, 'changed': {}, 'removed': {}, 'grants': {}})
        with ThreadPoolExecutor(5) as pool:
            sprites = pool.submit(program, json.dumps(SNAPSHOT).replace('"Tested", "stats": [["base_maximum_life", 30]], "icon": ""', f'"Tested", "stats": [["base_maximum_life", 30]], "icon": "{ICON}"'),
                SPRITES.replace('ICON', ICON))
            watched = pool.submit(program, '{"format":', WATCHED)
            high = {**UNUSUAL, 'changed': {**UNUSUAL['changed'], 'skills': unusual(150, 1000, 150, 1)}}
            unusual_values = [pool.submit(program, json.dumps(values), UNUSUAL_SCRIPT) for values in (UNUSUAL, high)]
            edges = pool.submit(program, json.dumps(EDGES), EDGES_SCRIPT)
            cls.modded, cls.none, cls.empty, cls.broken, cls.newer, cls.unmarked, cls.listed, cls.filled = pool.map(program,
                (json.dumps(SNAPSHOT), None, empty, '{"format":', newer, json.dumps({**SNAPSHOT, 'format': None}), '{"format":1,"changed":[]}', '{"format":1,"changed":[1]}'))
            cls.sprites, cls.watched, cls.edges = sprites.result(), watched.result(), edges.result()
            cls.unusual, cls.high = (values.result() for values in unusual_values)

    def test_the_modded_version_is_the_default(self):
        self.assertEqual(('3_29_modded', '3.29 Modded', '3_29_modded'), tuple(self.modded[k] for k in ('latest', 'display', 'version')))
        self.assertEqual(self.none['count'] + 1, self.modded['count'])

    def test_a_changed_passive_that_another_mod_doubles(self):
        self.assertEqual({'lines': ['+10 to maximum Life'], 'life': 10}, self.modded['passive'])

    def test_converting_changes_the_tree_and_offers_the_way_back(self):
        self.assertEqual({'gem': self.none['gem'], 'version': '3_29', 'passive': self.none['passive'], 'offered': True}, self.modded['stock'])
        self.assertEqual({'gem': self.modded['gem'], 'version': '3_29_modded', 'passive': self.modded['passive'], 'offered': False}, self.modded['back'])

    def test_gems_follow_the_tree_shown(self):
        self.assertEqual({'cast': 0.5, 'level': 1}, self.modded['gem'])
        self.assertEqual({'cast': 0.75, 'level': 70}, self.none['gem'])
        self.assertEqual({'during': 0.75, 'after': self.modded['gem']}, self.modded['between'])

    def test_converting_all_trees_keeps_their_forms(self):
        self.assertEqual(['3_29_modded', '3_29_ruthless', '3_29_modded'], self.modded['converted'])
        self.assertEqual(['3_29', '3_29_ruthless', '3_29'], self.none['converted'])
        self.assertEqual('3_29_ruthless', self.none['stays'])

    def test_a_removed_socket_keeps_its_slot_for_other_trees_and_a_bad_passive_is_left_out(self):
        self.assertEqual({'tree': False, 'slot': True, 'broken': False}, self.modded['socket'])
        self.assertEqual({'tree': True, 'slot': True, 'broken': False}, self.none['socket'])
        self.assertTrue(self.modded['alone'])
        self.assertNotIn('error', self.modded)

    def test_bases_and_modifiers(self):
        self.assertEqual({'min': 300, 'max': 400}, self.modded['base'])
        self.assertEqual(self.none['damaged'], self.modded['damaged'])
        self.assertEqual('+(200-210) to maximum Life', self.modded['roll'])
        self.assertEqual('+(500-600) to maximum Mana', self.modded['new'])
        self.assertEqual([4, 5], self.modded['limits'])
        self.assertEqual((6, 4), (self.modded['graft'], self.none['graft']))
        self.assertTrue(self.modded['controls'])

    def test_what_mods_give_the_character(self):
        stock, scion = self.none['scion'], self.modded['scion']
        self.assertEqual(stock['speed'] + 0.2, scion['speed'])
        self.assertEqual(stock['life'] + scion['str'] - scion['str'] // 2, scion['life'])
        self.assertGreater(scion['shield'], stock['shield'])
        self.assertGreater(self.modded['witch'], self.none['witch'] + 1000 - 1)

    def test_new_ascendancies_and_uniques(self):
        self.assertEqual('Witch', self.modded['ascendancy'])
        self.assertIn('Test Band', self.modded['unique'])
        self.assertIn('+(30-40) to maximum Life', self.modded['unique'])
        self.assertEqual(2, self.modded['alsoGrant'])

    def test_every_skill_set_gets_the_requirements_of_the_version(self):
        self.assertEqual(self.none['gem']['level'], self.modded['otherSet'])

    def test_a_modded_build_without_the_changes_is_told(self):
        self.assertEqual(['3_29_modded', ''], self.modded['opened'])
        self.assertEqual(['3_29', 'Modded Passive Tree'], self.modded['openedWithout'])

    def test_a_failed_import_changes_nothing(self):
        for result in (self.none, self.modded):
            self.assertEqual([[False, 'Nobody', 1], [False, 'Tester', 1]], result['kept'])
            self.assertEqual(['3_29_ruthless', 'Occultist'], result['ruthless'])

    def test_a_skill_without_its_cooldown_is_calculated(self):
        for result in (self.none, self.modded):
            self.assertTrue(all(isinstance(life, (int, float)) for life in result['cries']), result['cries'])

    def test_skills_with_values_the_game_never_has_are_calculated(self):
        for result in (self.unusual, self.high):
            for name, values in result['skills'].items(): self.assertIsInstance(values, list, name)
            self.assertGreater(result['skills']['Holy Flame Totem'][0], 0)
        self.assertEqual((0, 1), (self.unusual['skills']['Storm Brand'][1], self.unusual['skills']['Unearth'][2]))
        self.assertEqual(100, self.high['skills']['Unearth'][2])
        for name, duration in self.unusual['parts'].items(): self.assertIsInstance(duration, (int, float), name)
        self.assertEqual(10, len(self.unusual['parts']))
        self.assertGreater(self.high['spellTotem'], self.unusual['spellTotem'])

    def test_masteries_that_become_something_else(self):
        self.assertEqual(['Socket', 'Normal', '+50 to maximum Life', True], self.unusual['masteries'])
        self.assertTrue(self.unusual['tooltip'])
        self.assertEqual([True], self.unusual['requirements'])
        self.assertEqual(True, self.unusual['timeless'][0], self.unusual['timeless'])

    def test_a_class_start_linked_to_a_passive_that_is_not_loaded(self):
        self.assertNotIn('error', self.edges)
        self.assertEqual(['ClassStart', True, True, True], self.edges['start'])

    def test_a_cluster_jewels_notable_has_its_own_tables(self):
        self.assertEqual(['Fan the Flames', True, 'Fanned', False, '+70 to maximum Life', True, True, True, True], self.edges['form'])
        self.assertEqual('Keystone', self.edges['keystone'][0])
        self.assertGreaterEqual(self.edges['keystone'][1], 60)
        self.assertEqual([self.edges['keystone'][1]] * 2, self.edges['once'])

    def test_every_unique_of_the_name_and_base_gets_the_level(self):
        self.assertEqual([['1', '44'], ['2', '44'], ['3', '']], self.edges['levels'])

    def test_the_level_of_a_unique_beside_evrybuilds_own_is_only_its_own(self):
        self.assertEqual([['', '49', ALL_EMBLEMS]] + [[str(n), str(level), base] for n, base, level in EMBLEMS], self.edges['emblems'])

    def test_the_level_of_a_unique_with_several_bases(self):
        several = self.edges['several']
        self.assertEqual(['Leviathan Greaves, Titan Greaves', 71], several["Doryani's Delusion"][0])
        self.assertEqual(3, len(several["Doryani's Delusion"]))
        self.assertNotIn(71, [level for _, level in several["Doryani's Delusion"][1:]])
        self.assertEqual([['Imbued Wand, Kinetic Wand', 66]], several['Moonsorrow'])
        self.assertIs(True, self.edges['below'])
        self.assertEqual([['Clutching Talisman, Shield Crab Talisman', 13]], several['Blightwell'])

    def test_every_unique_takes_a_level(self):
        self.assertGreater(self.edges['swept']['count'], 1200)
        self.assertEqual([], self.edges['swept']['missed'] or [])
        self.assertEqual([True, 91], self.edges['header'])

    def test_a_unique_that_the_server_has_for_each_base_changes_when_all_of_them_do(self):
        self.assertEqual({'changed1': [[ALL_EMBLEMS, 49]], 'changed5': [[ALL_EMBLEMS, 12]], 'removed1': [[ALL_EMBLEMS, 49]], 'removed5': []},
            {name: list(found) for name, found in self.edges['some'].items()})

    def test_a_cluster_jewels_notable_is_in_no_ascendancy_and_a_name_in_other_capitals_stays(self):
        self.assertEqual(['Necromancer', 'nil', 'nil', 'nil', 'nil', 'nil'], self.edges['flags'])
        self.assertEqual([True, True, True], self.edges['capitals'])

    def test_what_is_counted_from_a_duration_that_is_gone(self):
        self.assertEqual({name: [0, 0] for name in ('Blight', 'Blight of Contagion', 'Blight of Atrophy')}, self.edges['stages'])
        self.assertEqual([], self.edges['bad'] or [])
        self.assertEqual(0, self.edges['cry'])
        # Two brands, with what is left when one ends and without it.
        self.assertEqual([200, 100, 100], self.edges['brand'])
        for speed in self.edges['arrow']: self.assertAlmostEqual(1 / 0.033, speed)
        for one in self.edges['doom']:
            self.assertEqual(['Doom Blast', True], one[:2])
            self.assertIn('source curse duration', one[2]); self.assertNotRegex(one[2], r'inf|nan|1 / 0\.00')

    def test_stats_that_are_there_twice_or_do_not_grow(self):
        self.assertEqual({'TestUnmarked': 50, 'TestMixed': 1000, 'TestStill': 20}, self.edges['skills'])
        self.assertEqual([1, 3], self.edges['grows'])

    def test_the_ends_of_a_passives_number_are_read_apart(self):
        self.assertIn('65436', self.edges['hash'])
        self.assertNotIn('65636', self.edges['hash'])

    def test_a_duration_that_flat_modifiers_take_away(self):
        self.assertEqual(12, len(self.edges['durations']), self.edges['durations'])
        for name, duration in self.edges['durations'].items(): self.assertEqual(0, duration, name)

    def test_requirements_that_no_omniscience_can_satisfy(self):
        self.assertNotRegex(self.edges['omni'], r'inf|nan|Omni')
        self.assertEqual('abc', self.edges['order'])
        for text in self.edges['omniOf']: self.assertIn('200 ^x7F7F7FOmni', text)

    def test_shield_shatter_without_a_duration(self):
        self.assertEqual([True, True, 'Shield Shatter'], self.edges['shatter'])

    def test_a_class_that_is_a_bloodline_is_told(self):
        self.assertIn('Oshabi', self.modded['bloodline'])
        self.assertNotIn('attempt to', self.modded['bloodline'])

    def test_the_levels_of_bases_and_uniques_and_what_a_class_starts_with(self):
        self.assertEqual({'base': 33, 'unique': '44', 'class': [40, 20, 25, 138, 134]}, self.modded['levels'])

    def test_a_timeless_jewel_on_a_notable_that_is_none_any_more(self):
        self.assertEqual(['Normal', True, True, False, True], self.unusual['vain'])
        self.assertEqual(['Mastery', True], self.unusual['popup'])

    def test_a_cluster_jewel_makes_a_notable_that_is_also_on_the_tree(self):
        self.assertEqual(['Fan the Flames', '+70 to maximum Life'], self.unusual['jewel'])

    def test_a_skill_that_has_a_stat_twice(self):
        self.assertEqual([[1000, 2000]] * 2, self.unusual['twice'])

    def test_a_shield_without_block_and_character_stats_that_cannot_be_scaled(self):
        self.assertEqual([0, True], self.unusual['shield'])
        self.assertGreater(self.unusual['mana'], 5000)

    def test_names_with_accents_and_uniques_made_from_the_tree(self):
        self.assertEqual('Caf?? Band', self.unusual['accent'])
        self.assertEqual(2, self.unusual['uniques'])

    def test_sockets_that_cannot_be_on_the_tree_and_those_that_are_none_any_more(self):
        self.assertEqual(0, self.unusual['missing'])
        self.assertNotIn('error', self.unusual)
        self.assertFalse(self.unusual['large'])
        self.assertEqual(['Notable', True, True, True], self.unusual['node'])
        self.assertEqual(['Normal', False], self.unusual['small'])

    def test_limits_over_the_cap_and_a_choice_of_nothing(self):
        self.assertEqual([15, 15], self.unusual['limits'])
        self.assertNotIn('maximum', self.unusual['unique'])
        self.assertEqual(['1=1', '2=2'], [line[24:] for line in self.unusual['unique'].splitlines() if line.startswith('Selected Variant Group: ')])

    def test_a_new_ascendancy_without_a_colour_can_be_drawn(self):
        self.assertEqual('ffffff', self.modded['colour'])

    def test_a_unique_gets_its_changed_roll_back_from_a_foulborn_one(self):
        self.assertTrue(any('90%' in line for line in self.modded['restored']), self.modded['restored'])

    def test_a_file_held_for_a_moment_is_no_change(self):
        self.assertFalse(self.modded['again'])
        self.assertEqual([False, False, False, False, True], self.modded['held'])

    def test_a_passive_of_cluster_jewels_can_be_put_on_the_tree(self):
        self.assertEqual([50904], self.modded['fromCluster'])

    def test_an_affix_that_does_something_else_is_a_line_of_its_own(self):
        kept = ['+110 to maximum Life', '8% increased maximum Life']
        own = ['Cannot be Frozen', '10% increased Attack Speed', '-50 to maximum Life']
        self.assertEqual([sorted(kept + [line]) for line in own for _ in range(2)], self.modded['crafted'])

    def test_converting_leaves_an_ascendancy_of_a_mod_behind(self):
        self.assertEqual(['3_29', 0, 'None'], self.modded['leftBehind'])

    def test_new_bases_of_classes_that_share_a_type(self):
        self.assertEqual({'New '+name: kind for (name, _), kind in zip(NEW_BASES, (['Flask', 'Life'], ['Flask', 'Mana'], ['Flask', 'Hybrid'], ['Flask', 'Utility'],
            ['One Handed Sword'], ['One Handed Sword', 'Thrusting'], ['Dagger'], ['Dagger', 'Rune Dagger'], ['Staff'], ['Staff', 'Warstaff'],
            ['Jewel', 'Abyss'], ['Jewel', 'Charm']))}, self.modded['newBases'])

    def test_a_roll_from_zero_is_worded_like_its_other_values(self):
        self.assertEqual('+(0-10) to maximum Life', self.modded['fromZero'])

    def test_implicits_can_be_added(self):
        for program in (self.modded, self.none): self.assertEqual([True, True], program['implicits'])

    def test_a_link_with_a_mastery_that_was_taken_out(self):
        self.assertEqual(([True, False], [True, True]), (self.modded['masteryLink'], self.none['masteryLink']))

    def test_a_retired_stat_is_only_the_games_own_to_word(self):
        own, game = self.modded['retired']
        self.assertIn('TestOwn', own); self.assertIn('Leeched as Life', game)

    def test_changed_modifiers_are_listed_by_their_lines(self):
        self.assertIs(True, self.modded['byLines'])

    def test_crafting_adds_up_decimals(self):
        self.assertEqual([True, '+44 to maximum Energy Shield', 'Regenerate 1.4% of Energy Shield per second'], self.none['summed'])

    def test_a_unique_on_another_base(self):
        self.assertEqual({"Kaom's Sign": ['Gold Ring, (6-15)% increased Rarity of Items found, +(5-6) to maximum Mana, +(10-20) to Strength'],
            'Call of the Brotherhood': ['Two-Stone Ring, +(20-30) to maximum Life'], 'Duskdawn': ['Maelstrom Staff, +7 to maximum Life'],
            'Beacon of Madness': ['Two-Toned Boots (Evasion/Energy Shield), +(1-2) to maximum Mana, +(10-20) to Dexterity, +(500-600) to maximum Life',
                'Two-Toned Boots (Armour/Evasion), +(1-2) to maximum Mana, +(10-20) to Strength, +(500-600) to maximum Life']}, self.modded['moved'])

    def test_a_unique_keeps_the_choices_only_evrybuild_knows(self):
        self.assertEqual([294, '+(15-20) to all Attributes', 1, True, True], self.modded['dragonfang'])
        self.assertEqual(2, self.modded['emblems'])

    def test_tinctures_and_the_first_quivers_change(self):
        base = self.modded['tincture']
        self.assertEqual([4, 0.7], base[:2])
        self.assertIn('(140-200)% increased Critical Strike Chance', base[2])
        self.assertEqual('+(100-120) to Dexterity', base[3])
        self.assertIn('(26-34)%', base[4])
        self.assertTrue(any('40% reduced Enemy Stun Threshold' in line for line in self.modded['Mightblood Ire']), self.modded['Mightblood Ire'])
        self.assertIn('(40-50)% reduced Mana Burn rate', self.modded['Mightblood Ire'])

    def test_the_class_of_a_pure_talent_line_and_the_choices_of_a_pearl_stay(self):
        self.assertIn('Ranger: 9% increased Movement Speed', self.modded['Pure Talent'])
        self.assertFalse([line for line in self.modded['Pure Talent'] if line == '9% increased Movement Speed'])
        self.assertEqual([656, 1, 4, True], self.modded['pearlChanged'])

    def test_a_renamed_passive_is_still_granted_by_items(self):
        self.assertEqual([True, ['Constitution'], True], self.none['renamed'])
        self.assertEqual([True, ['Iron Constitution'], True], self.modded['renamed'])

    def test_an_import_stays_on_its_tree(self):
        self.assertEqual([1, 1], self.modded['active'])
        self.assertEqual([1, 1], self.none['active'])

    def test_a_jewel_counts_only_where_its_passive_is_a_socket(self):
        self.assertEqual([[True, False, True], [False, True, False]], self.modded['sockets'])
        self.assertEqual(0, self.modded['pearl'])

    def test_changing_to_a_tree_without_the_ascendancy_and_back(self):
        self.assertEqual(['3_29_ruthless None', '3_29_modded Tester', '3_29_ruthless None', '3_29_modded Tester', '3_29_ruthless None'], self.modded['away'])
        self.assertEqual(62001, self.modded['start'])
        self.assertEqual([False, '3_29_ruthless'], self.modded['refused'])

    def test_an_ascendancy_a_mod_replaced(self):
        self.assertEqual([['3_29', 'Necromancer']], self.none['replaced'])
        self.assertEqual([['3_29_modded', 'Bonecaller'], ['3_29_ruthless', 'Necromancer'], ['3_29', 'Necromancer'], ['3_29_ruthless', 'Necromancer']], self.modded['replaced'])

    def test_loadouts_of_a_build_of_the_bundled_version_stay(self):
        for result in (self.none, self.modded):
            self.assertEqual(['A', 'B'], result['loadouts'])
            self.assertEqual([2, 2], result['chosen'])
        self.assertEqual((1, 3), (self.none['converted_chosen'], self.modded['converted_chosen']))

    def test_lines_that_mods_multiply(self):
        self.assertEqual([2, 200, 2, 2, 2, True, 100, 40], self.none['lines'])

    def test_a_link_opens_with_the_changes(self):
        self.assertEqual(['Linked', '3_29', 'Witch', 0], self.none['link'])
        self.assertEqual(['Linked', '3_29_modded', 'Witch', 0], self.modded['link'])

        self.assertEqual(['Planned', '3_29'], self.none['planned'])
        self.assertEqual(['Planned', '3_29_modded'], self.modded['planned'])

    def test_an_ascendancy_is_found_by_its_id(self):
        (mine,), moved, gone = self.modded['ascendancies']
        self.assertEqual([mine + 1, 'Tester'], moved)
        self.assertEqual([0, 'None'], gone)

    def test_a_jewel_in_an_unknown_socket_is_left_out(self):
        for result in (self.none, self.modded):
            self.assertEqual([True, ['Lost Eye'], 'Witch', True], result['unplaced'])

    def test_a_new_passive_is_nothing_to_glorious_vanity(self):
        self.assertEqual(0, self.modded['vanity'])

    def test_the_mod_cache_is_made_without_the_changes(self):
        with tempfile.TemporaryDirectory(prefix='evrybuild-modded-') as directory:
            path = Path(directory) / 'modded.json'
            path.write_text(json.dumps(SNAPSHOT), encoding='utf-8')
            # The first tree is read after the changes would be; that is as far as this has to go.
            script = ('local open = io.open; io.open = function(path, mode) if tostring(path):find("TreeData") then '
                'io.stdout:write("\\nRESULT ", moddedData.version and 1 or 0, "\\n"); io.stdout:flush(); os.exit(0) end return open(path, mode) end\n'
                'dofile("HeadlessWrapper.lua")')
            run = subprocess.run([sys.executable, __file__, '--child', script], capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=120,
                env=os.environ | {'EVRYBUILD_MODDED': str(path), 'REGENERATE_MOD_CACHE': '1'})
        self.assertIn('RESULT 0', run.stdout.splitlines(), (run.stdout + run.stderr)[-1500:])

    def test_imported_modifiers_are_worded(self):
        item = self.modded['item']
        self.assertEqual(['+555 to maximum Mana', {'description': '+205 to maximum Life', 'flags': {'fractured': True}}, '+1 to Level'], item['explicitMods'])
        self.assertEqual([f'Has an effect of its own ({name})' for name in ('TestEffect', 'TestOther', 'TestThird', 'TestBare')], item['enchantMods'])
        self.assertEqual('3_29_modded', self.modded['imported'])

    def test_a_class_no_tree_has_is_named(self):
        self.assertIn('Nobody', self.modded['unknown'])
        self.assertIn('evryBuild Sync', self.none['unknown'])

    def test_small_passives_of_other_cluster_sizes_work_but_are_not_offered(self):
        self.assertTrue(self.none['otherSize'])
        self.assertFalse(self.none['listed'])
        self.assertEqual({'Medium Cluster Jewel:': ['Chaos Damage over Time'], 'Small Cluster Jewel:': ['Mana']}, self.none.get('appearsOn'), self.none['canAppear'])

    def test_a_prefix_that_became_a_suffix(self):
        self.assertEqual(('Prefix', 'Suffix'), (self.none['side'], self.modded['side']))

    def test_what_the_server_leaves_out_of_a_gem(self):
        self.assertGreater(self.none['gems'][0], 0)
        self.assertEqual(-100, self.none['gems'][1])
        self.assertEqual(self.none['gems'], self.modded['gems'])
        self.assertIs(True, self.modded['withoutLevel'])

    def test_a_jewel_without_a_place_or_a_name(self):
        self.assertEqual([True, ['Cobalt Jewel', 'a jewel']], self.none['nameless'])

    def test_totems_of_the_last_eight_seconds(self):
        self.assertEqual([[False, False], [False, True], [True, True], [True, True], 'SummonedTotemInPast8Sec'], self.none['totems'])

    def test_crafting_with_more_than_one_full_stop(self):
        self.assertEqual('Version 2.4.6 of 15..', self.none['dots'])

    def test_a_line_only_for_a_variant_is_hidden_with_variant_groups(self):
        self.assertEqual([True, False, True], self.none['ungrouped'])

    def test_values_the_game_saves_in_another_form(self):
        self.assertEqual(['0.6% of Attack Damage Leeched as Life against Chilled Enemies'], self.none['leech'])
        self.assertEqual(self.none['granted'][1], self.none['granted'][0])
        self.assertIn('50950', self.none['granted'][0])

    def test_a_colour_that_is_out_of_range(self):
        self.assertEqual('ff0a14', self.modded['clamped'])

    def test_a_modifier_with_one_value(self):
        self.assertIn('+25 to maximum Mana', self.modded['unique'])

    def test_the_servers_unique_is_the_one_found_by_its_title(self):
        self.assertIs(True, self.modded['lastByTitle'])

    def test_images_that_cannot_be_used(self):
        self.assertEqual([[True, True, True, 2, False], [True, True, False, 3, True]], self.sprites)

    def test_files_that_change_while_it_runs(self):
        self.assertEqual({'changed': [False, False, True], 'folders': [True] * 4}, self.watched)

    def test_nothing_changes_without_changes(self):
        self.assertEqual('3_29', self.none['latest'])
        self.assertNotIn('error', self.none)
        self.assertEqual(self.none, self.empty)

    def test_a_file_that_cannot_be_read_is_told_and_ignored(self):
        for result in (self.broken, self.newer, self.unmarked, self.listed, self.filled):
            self.assertTrue(result.pop('error'))
            self.assertEqual(self.none, result)


if __name__ == '__main__':
    if sys.argv[1:2] == ['--child']: child(*sys.argv[2:])
    else: unittest.main()
