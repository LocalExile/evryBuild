"""Regenerate mod-text.json and stat-units.json in tools/LocalExile.Export from PoB's own data, after updating src/Data.

Each entry is a Mods.dat Id with the lines PoB shows for that modifier. The exporter matches item text against this
index, so it can name a modifier its hand-written translations do not cover. The units are how many of what the game saves
for a stat are 1 of what it shows, with the decimals it is rounded to (null: not rounded). Run from any folder:
  python scripts/generate-mod-text.py
"""
import json
import re
from pathlib import Path

import parity

OUTPUT = parity.ROOT / 'tools/LocalExile.Export/mod-text.json'
# ModScalability, ModCache and the map files describe other things and are not item modifiers.
FILES = ['ModExplicit', 'ModItemExclusive', 'ModCorrupted', 'ModDelve', 'ModSynthesis', 'ModScourge', 'ModEldritch', 'ModFlask', 'ModTincture',
    'ModGraft', 'ModJewel', 'ModJewelAbyss', 'ModJewelCluster', 'ModJewelCharm', 'ModVeiled', 'ModMaster', 'ModFoulborn', 'ModNecropolis']
UNITS = OUTPUT.with_name('stat-units.json')
DESCRIPTIONS = ['stat_descriptions', 'tincture_stat_descriptions', 'graft_stat_descriptions']
# As in src/Modules/StatDescriber.lua.
NUMBERS = {'two': 2, 'three': 3, 'four': 4, 'five': 5, 'six': 6, 'ten': 10, 'twelve': 12, 'fifteen': 15, 'twenty': 20, 'one_hundred': 100, 'one_thousand': 1000}
OTHERS = {'per_minute_to_per_second': (60, 1), 'permyriad_per_minute_to_%_per_second': (6000, 1), 'milliseconds_to_seconds': (1000, None),
    'deciseconds_to_seconds': (10, None), 'locations_to_metres': (10, None), 'old_leech_percent': (5, None), 'old_leech_permyriad': (500, None),
    'divide_by_one_hundred_and_negate': (100, 1), 'divide_by_twenty_then_double_0dp': (10, 0)}


def unit(name):
    """The unit and decimals of one of the ways the game shows a value, or None when it isn't in larger units."""
    if name in OTHERS: return OTHERS[name]
    plain, decimals = re.fullmatch(r'(.+?)(?:_(\d)dp(?:_if_required)?)?', name).groups()
    decimals = int(decimals) if decimals else None
    if plain in OTHERS: return OTHERS[plain][0], decimals
    if plain.startswith('divide_by_'): return NUMBERS[plain[len('divide_by_'):]], decimals
    if '_to_' in plain and plain != 'mod_value_to_item_class': raise ValueError(f'Unknown unit: {name}')
    return None


def write_units(rows):
    units = {}
    for stat, name in rows:
        if not (found := unit(name)): continue
        own = units.setdefault(stat, {})
        # The coarsest, when the text depends on the value.
        own[found[0]] = found[1] if found[0] not in own else min((d for d in (found[1], own[found[0]]) if d is not None), default=None)
    with UNITS.open('w', encoding='utf-8', newline='\n') as out:
        out.write('{\n' + ',\n'.join(f'{json.dumps(k)}:{json.dumps(dict(sorted(units[k].items())), separators=(",", ":"))}' for k in sorted(units)) + '\n}\n')
    print(f'{len(units)} stats written to {UNITS}')


def main():
    temporary = OUTPUT.with_suffix('.raw.json')
    run = parity.open_lua()
    run(f'outPath={json.dumps(temporary.as_posix())}; files={json.dumps(json.dumps(FILES))}; descriptions={json.dumps(json.dumps(DESCRIPTIONS))}')
    run(r'''
        local json=require('dkjson')
        local lines={}
        for _,name in ipairs(json.decode(files)) do
            for id,mod in pairs(dofile('Data/'..name..'.lua')) do
                local text={}
                for _,value in ipairs(mod) do
                    if type(value)=='string' then
                        for line in value:gmatch('[^\n]+') do text[#text+1]=line end
                    end
                end
                -- Numbered entries are lists of crafting options, not Mods.dat rows.
                if type(id)=='string' and #text>0 and not lines[id] then lines[id]=text end
            end
        end
        local units={}
        for _,name in ipairs(json.decode(descriptions)) do
            for _,entry in pairs(dofile('Data/StatDescriptions/'..name..'.lua')) do
                for _,language in ipairs(type(entry)=='table' and entry.stats and entry or {}) do
                    for _,text in ipairs(language) do
                        for _,special in ipairs(text) do
                            local stat=entry.stats[tonumber(special.v)]
                            if stat then units[#units+1]={stat,special.k} end
                        end
                    end
                end
            end
        end
        local out=assert(io.open(outPath,'wb')); out:write(json.encode({lines=lines,units=units})); out:close()
    ''')
    read = json.loads(temporary.read_text(encoding='utf-8'))
    temporary.unlink()
    write_units(read['units'])
    mods = read['lines']
    with OUTPUT.open('w', encoding='utf-8', newline='\n') as out:
        out.write('{\n' + ',\n'.join(f'{json.dumps(k, ensure_ascii=False)}:{json.dumps(mods[k], ensure_ascii=False, separators=(",", ":"))}' for k in sorted(mods)) + '\n}\n')
    print(f'{len(mods)} modifiers written to {OUTPUT}')


if __name__ == '__main__':
    main()
