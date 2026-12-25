"""Run the actual self-contained offline exporter against temporary SQLite databases."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import unittest
import uuid
from concurrent.futures import ThreadPoolExecutor

ROOT = Path(__file__).resolve().parents[2]
EXE = ROOT / 'runtime/LocalExile/evryBuild.Export.exe'
DATA = None
BUILD = None
# Elsewhere the Windows exporter runs under Wine, as in the Linux AppImage, and sees this machine's files on drive Z:.
WINE = None if os.name == 'nt' else os.environ.get('EVRYBUILD_TEST_WINE') or shutil.which('wine')
PATH_FIELDS = ('database', 'dataFolder', 'backup', 'compatibilityReport')
XML = '<PathOfBuilding><Build level="20" className="Witch"/><Tree activeSpec="1"><Spec nodes="" classId="3" ascendClassId="0" treeVersion="3_29"/></Tree></PathOfBuilding>'


@contextmanager
def connect(path):
    connection=sqlite3.connect(path)
    try:
        with connection:
            yield connection
    finally:
        connection.close()


def exporter_path(path):
    """A local path as the exporter sees it: unchanged on Windows, Z:\\... under Wine."""
    if os.name == 'nt' or not path.startswith('/'): return path
    return str(PureWindowsPath('Z:\\', *Path(path).parts[1:]))


def local_path(path):
    """A Z:\\ path from the exporter as a path on this machine."""
    if os.name == 'nt' or not isinstance(path, str) or not path[:3].upper() == 'Z:\\': return path
    return str(Path('/', *PureWindowsPath(path).parts[1:]))


def run_exporter(payload, env=None):
    """Sends one request to the exporter and returns the reply, its exit code and its stderr."""
    if os.name != 'nt':
        if not WINE: raise unittest.SkipTest('The Windows exporter needs Wine here (set EVRYBUILD_TEST_WINE or put wine on PATH).')
        payload = {k: exporter_path(v) if k in PATH_FIELDS and isinstance(v, str) else v for k, v in payload.items()}
        env = dict(os.environ if env is None else env, WINEDEBUG='-all')
        env.setdefault('WINEDLLOVERRIDES', 'mscoree,mshtml=;winemenubuilder.exe=d')
    command = [str(EXE)] if os.name == 'nt' else [WINE, str(EXE)]
    result = subprocess.run(command, input=json.dumps(payload), capture_output=True, text=True, encoding='utf-8',
                            timeout=45 if os.name == 'nt' else 90, env=env)  # Wine starts more slowly
    reply = json.loads(result.stdout)
    for key in PATH_FIELDS:
        if key in reply: reply[key] = local_path(reply[key])
    return reply, result.returncode, result.stderr


RING = 'Rarity: NORMAL\nIron Ring'
RING_HASH, ARMOUR_HASH = 1001, 1002


class ExportBase(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='evrybuild-offline-')
        self.addCleanup(self.temp.cleanup)
        self.folder = Path(self.temp.name)
        self.data = self.folder/'data'; (self.data/'tables').mkdir(parents=True)
        self.database = self.data/'saves.db'; self.account = str(uuid.uuid4())
        with connect(self.database) as db:
            db.executescript('''PRAGMA journal_mode=WAL;
                CREATE TABLE accounts(id TEXT PRIMARY KEY,name TEXT UNIQUE COLLATE NOCASE,account TEXT NOT NULL) STRICT;
                CREATE TABLE account_characters(id TEXT PRIMARY KEY,account_id TEXT NOT NULL,name TEXT UNIQUE COLLATE NOCASE,created_utc TEXT NOT NULL,character TEXT NOT NULL) STRICT;
                CREATE TABLE characters(name TEXT PRIMARY KEY COLLATE NOCASE,save TEXT NOT NULL) STRICT;''')
            db.execute('INSERT INTO accounts VALUES(?,?,?)',(self.account,'alice','{"private":"untouched"}'))
        self.table('Characters',[{'IntegerId':3}])
        self.table('ExperienceLevels',[{'Level':20,'Experience':123000}])
        for name in ('PassiveSkills','BaseItemTypes','ItemVisualIdentity','Stats'):
            self.table(name,[])
        (self.data/'item-types.json').write_text('{"types":[]}')

    def table(self, name, rows):
        (self.data/'tables'/f'{name}.json').write_text(json.dumps(rows),encoding='utf-8')

    def request(self, operation='preview', **values):
        payload=dict(operation=operation,database=str(self.database),account='alice',name='ExternalWitch',league='Standard',code=XML)
        payload.update(values)
        reply,code,stderr=run_exporter(payload)
        self.assertEqual(0 if reply['ok'] else 1,code,stderr)
        return reply

    def state(self):
        with connect(self.database) as db:
            return tuple(db.execute(f'SELECT * FROM {table} ORDER BY 1').fetchall() for table in ('accounts','account_characters','characters'))


class ExportTests(ExportBase):
    def test_inspect_detects_data_and_lists_accounts_without_credentials(self):
        before=self.state(); reply=self.request('inspect')
        self.assertTrue(reply['ok']); self.assertEqual(['alice'],reply['accounts'])
        self.assertEqual(str(self.data),reply['dataFolder']); self.assertNotIn('private',json.dumps(reply))
        self.assertEqual(before,self.state())

    def test_preview_is_read_only_and_does_not_create_backups(self):
        before=self.state(); digest=hashlib.sha256(self.database.read_bytes()).hexdigest()
        reply=self.request(); self.assertTrue(reply['preview']); self.assertTrue(reply['previewKey'])
        self.assertEqual(before,self.state()); self.assertEqual(digest,hashlib.sha256(self.database.read_bytes()).hexdigest())
        self.assertFalse((self.data/'evryBuild-backups').exists())

    def test_export_commits_both_records_and_online_backup_has_prior_state(self):
        before=self.state(); preview=self.request(); created=self.request('export',previewKey=preview['previewKey'])
        self.assertTrue(created['ok'],created); self.assertFalse(created['preview'])
        report=json.loads(Path(created['compatibilityReport']).read_text(encoding='utf-8'))
        self.assertIn('prepared export',report['status']); self.assertEqual('ExternalWitch',report['character'])
        with connect(self.database) as db:
            character=json.loads(db.execute('SELECT character FROM account_characters').fetchone()[0])
            save=json.loads(db.execute('SELECT save FROM characters').fetchone()[0])
            self.assertEqual(20,character['Level']); self.assertEqual(self.account,character['AccountId'])
            self.assertEqual(123000,save['Experience']); self.assertEqual('1_1_town',character['LastTown'])
        with connect(created['backup']) as backup:
            self.assertEqual([],backup.execute('SELECT * FROM account_characters').fetchall())
            self.assertEqual(before[0],backup.execute('SELECT * FROM accounts ORDER BY 1').fetchall())

    def test_existing_name_is_refused_case_insensitively(self):
        preview=self.request(); self.assertTrue(self.request('export',previewKey=preview['previewKey'])['ok'])
        before=self.state(); duplicate=self.request(name='externalwitch')
        self.assertFalse(duplicate['ok']); self.assertEqual(before,self.state())

    def test_failed_save_rolls_back_metadata_and_preserves_accounts(self):
        preview=self.request(); before=self.state()
        with connect(self.database) as db:
            db.execute("CREATE TRIGGER failure BEFORE INSERT ON characters BEGIN SELECT RAISE(FAIL,'intentional'); END")
        reply=self.request('export',previewKey=preview['previewKey'])
        self.assertFalse(reply['ok']); self.assertEqual(before,self.state()); self.assertNotIn('intentional',reply['error'])

    def test_changed_destination_or_build_requires_new_preview(self):
        preview=self.request()
        for change in ({'name':'OtherName'},{'league':'OtherLeague'},{'code':XML.replace('level="20"','level="20" extra="changed"')}):
            with self.subTest(change=change):
                reply=self.request('export',previewKey=preview['previewKey'],**change)
                self.assertFalse(reply['ok']); self.assertIn('Preview again',reply['error'])
        self.assertEqual([],self.state()[1])

    def test_unknown_account_invalid_names_and_ruthless_are_refused(self):
        for change in ({'account':'missing'},{'name':'x'},{'name':'bad name'},{'name':'bad/../name'},{'league':'Ruthless Standard'}):
            with self.subTest(change=change): self.assertFalse(self.request(**change)['ok'])

    def test_two_exports_of_same_preview_create_only_one_character(self):
        preview=self.request()
        with ThreadPoolExecutor(max_workers=2) as executor:
            replies=list(executor.map(lambda _:self.request('export',previewKey=preview['previewKey']),range(2)))
        self.assertEqual(1,sum(r['ok'] for r in replies))
        with connect(self.database) as db:
            self.assertEqual(1,db.execute('SELECT count(*) FROM account_characters').fetchone()[0])
            self.assertEqual(1,db.execute('SELECT count(*) FROM characters').fetchone()[0])

    def test_native_encoding_and_xml_errors_do_not_write(self):
        before=self.state()
        for code in ('<broken', '<!DOCTYPE PathOfBuilding [<!ENTITY x SYSTEM "file:///private">]><PathOfBuilding>&x;</PathOfBuilding>',
                     XML.replace('treeVersion="3_29"','treeVersion="3_28"')):
            with self.subTest(code=code): self.assertFalse(self.request(code=code)['ok'])
        self.assertEqual(before,self.state())

    def test_a_build_of_the_modded_tree_version_is_taken(self):
        self.assertTrue(self.request(code=XML.replace('3_29','3_29_modded'))['ok'])
        # An ascendancy that a mod added to the three of a class.
        reply=self.request(code=XML.replace('3_29','3_29_modded').replace('ascendClassId="0"','ascendClassId="4" ascendancy="Own"'))
        self.assertTrue(reply['ok'],reply); self.assertTrue(any('Skipped ascendancy' in w for w in reply['warnings']),reply['warnings'])

    def test_full_account_is_refused_before_conversion(self):
        with connect(self.database) as db:
            for n in range(24): db.execute('INSERT INTO account_characters VALUES(?,?,?,?,?)',(str(uuid.uuid4()),self.account,'Slot'+str(n),'2026-01-01','{}'))
        self.assertIn('24-character',self.request()['error'])

    def test_legacy_save_collision_is_refused(self):
        legacy=self.data/'saves'; legacy.mkdir(); (legacy/'externalwitch.json').write_text('{}')
        self.assertIn('legacy save',self.request()['error'])

    def test_missing_database_is_never_created_and_wrong_schema_is_not_migrated(self):
        missing=self.folder/'missing.db'; self.assertFalse(self.request(database=str(missing))['ok']); self.assertFalse(missing.exists())
        wrong=self.folder/'wrong.db'
        with connect(wrong) as db: db.execute('CREATE TABLE unrelated(value TEXT)')
        digest=hashlib.sha256(wrong.read_bytes()).hexdigest()
        self.assertFalse(self.request(database=str(wrong))['ok']); self.assertEqual(digest,hashlib.sha256(wrong.read_bytes()).hexdigest())

    def test_unknown_mechanic_passive_is_retained_and_reported(self):
        def node(graph, starts, stats):
            return dict(PassiveSkillGraphId=graph,Id='Node'+str(graph),Name='Fixture',Characters=starts,Stats=stats,Stat1Value=10,
                SkillPointsGranted=0,AscendancyKey=None,IsExpansion=False,IsMultipleChoice=False,MasteryGroup=None,SkillType=0,DescendancyKey=None)
        self.table('Stats',[{'Id':'unknown_fixture_mechanic'}]); self.table('PassiveSkills',[node(10,[0],[]),node(11,[],[0])])
        (self.data/'passive-skill-graphs.json').write_text(json.dumps({'revision':'3.29.3b','normal':{'nodes':[{'id':10,'adjacent':[11]},{'id':11,'adjacent':[10]}]}}))
        reply=self.request(code=XML.replace('nodes=""','nodes="11"'))
        self.assertTrue(reply['ok'],reply); self.assertEqual(1,reply['passives'])
        self.assertTrue(any(f['effect']=='unknown_fixture_mechanic' and f['status']=='unknown' and f['action']=='kept' for f in reply['compatibility']))

    def test_real_saved_build_preserves_equipment_gems_and_passives(self):
        if not (DATA and BUILD): self.skipTest('Pass --data-folder and --build to validate a real saved build.')
        preview=self.request(dataFolder=str(DATA),code=BUILD.read_text(encoding='utf-8-sig'))
        self.assertTrue(preview['ok'],preview); self.assertGreater(preview['items'],0); self.assertGreater(preview['gems'],0)
        self.assertGreater(preview['passives'],0)
        created=self.request('export',dataFolder=str(DATA),code=BUILD.read_text(encoding='utf-8-sig'),previewKey=preview['previewKey'])
        self.assertTrue(created['ok'],created)
        with connect(self.database) as db:
            save=json.loads(db.execute('SELECT save FROM characters').fetchone()[0])
            self.assertEqual(preview['items'],sum(len(v) for v in save['Inventories'].values()))
            self.assertEqual(preview['gems'],sum(sum(1 for s in (i['Item'].get('Sockets') or []) if s['Gem']) for v in save['Inventories'].values() for i in v))
        self.assertTrue(any(f['status']=='unknown' for f in created['compatibility']))


class ItemSendTests(ExportBase):
    """Gateway states are simulated on a private port, so a running local Gateway cannot affect these tests."""
    def setUp(self):
        super().setUp()
        self.port=self.free_port(); self.gateway_env=dict(os.environ,Game_GATEWAY_PORT=str(self.port))
        def row(name,hash32,width,height):
            return dict(Id='Metadata/Items/'+name.replace(' ',''),Name=name,HASH32=hash32,Width=width,Height=height,ItemVisualIdentity=0,
                ItemClassesKey=None,ItemStance=None,DropLevel=1,Implicit_ModsKeys=[],TagsKeys=[],ModDomain=1)
        self.table('BaseItemTypes',[row('Iron Ring',RING_HASH,1,1),row('Plate Vest',ARMOUR_HASH,2,3)])
        self.table('ItemVisualIdentity',[{'HASH16':7}])
        (self.data/'item-types.json').write_text(json.dumps({'types':[
            {'type':'Metadata/Items/IronRing','components':['Base','Mods'],'read':2},
            {'type':'Metadata/Items/PlateVest','components':['Base','Mods','Armour'],'read':3}]}))
        self.character('Witch')

    def free_port(self):
        with socket.socket() as probe:
            probe.bind(('127.0.0.1',0)); return probe.getsockname()[1]

    def character(self, name, played='2026-01-01T00:00:00+00:00', league='Standard', save=None):
        record=dict(Name=name,Level=90,League=league,LastPlayedUtc=played)
        saved={'Inventories':{'0':[{'Id':4,'X':0,'Y':0,'Item':{'Type':RING_HASH}}],'2':[{'Id':9,'X':0,'Y':0,'Item':{'Type':RING_HASH}}]},
            'Passives':[11],'FutureServerField':{'kept':True}} if save is None else save
        with connect(self.database) as db:
            db.execute('INSERT INTO account_characters VALUES(?,?,?,?,?)',(str(uuid.uuid4()),self.account,name,'2026-01-01',json.dumps(record)))
            if saved is not False: db.execute('INSERT INTO characters VALUES(?,?)',(name,json.dumps(saved)))

    def send(self, operation='item-preview', item=RING, **values):
        payload=dict(operation=operation,database=str(self.database),account='alice',name='Witch',item=item); payload.update(values)
        return run_exporter(payload,self.gateway_env)[0]

    def saved(self, name='Witch'):
        with connect(self.database) as db:
            return json.loads(db.execute('SELECT save FROM characters WHERE name=?',(name,)).fetchone()[0])

    @contextmanager
    def gateway(self, connected=False):
        """Listens on the private port as a Gateway would. This Python process's start time stands in for the Gateway's."""
        if os.name != 'nt':
            # Known limitation, not a test problem: Wine's GetExtendedTcpTable lists no Linux connections, so under Wine
            # the exporter cannot see a Gateway (docs/LocalExile.md, "Send an item to a character").
            self.skipTest('Under Wine the exporter cannot see a Linux Gateway in the TCP table.')
        with socket.socket() as listener:
            listener.bind(('127.0.0.1',self.port)); listener.listen()
            if not connected: yield; return
            with socket.create_connection(('127.0.0.1',self.port)) as client:
                accepted,_=listener.accept()
                with accepted: yield

    def test_inspect_lists_the_accounts_characters(self):
        reply=self.request('inspect')
        self.assertEqual([{'name':'Witch','level':90,'league':'Standard'}],reply['characters'])

    def test_items_a_servers_mods_changed_are_taken_with_its_numbers(self):
        def stats(low,high): return {**{f'StatsKey{i}':0 if i==1 else None for i in range(1,9)},**{f'Stat{i}{end}':value if i==1 else 0 for i in range(1,9) for end,value in (('Min',low),('Max',high))}}
        self.table('Stats',[{'Id':'base_maximum_life','IsLocal':False}])
        self.table('Mods',[dict(Id='IncreasedLife1',HASH16=77,Name='Hale',Domain=1,GenerationType=1,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**stats(3,9))])
        item='Rarity: MAGIC\nIron Ring\nCrafted: true\nPrefix: {range:0.5}IncreasedLife1\nLevelReq: 30\nImplicits: 0\n{prefix}+205 to maximum Life'
        self.assertIn('level requirement 30',self.send(item=item)['error'])
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'baseLevels':{'Metadata/Items/IronRing':{'name':'Iron Ring','level':30}},
            'modifiers':{'IncreasedLife1':{'hash':77,'name':'Hale','domain':1,'type':1,'level':1,'group':'','stats':[['base_maximum_life',200,210]]}}}}))
        preview=self.send(item=item)
        self.assertTrue(preview['ok'],preview); self.assertFalse(any('level' in w for w in preview['warnings']),preview['warnings'])
        self.assertTrue(self.send('item-send',item=item,previewKey=preview['previewKey'])['ok'])
        self.assertIn('[205]',json.dumps(self.saved()['Inventories']))
        # The planner can have other numbers than the server by now.
        self.assertTrue(self.send(item=item.replace('30','40'))['ok'])

    def test_the_level_of_a_unique_that_only_the_server_has_is_told(self):
        self.table('Words',[{'Text':'Fixture','HASH32':5,'Wordlist':6}]); self.table('UniqueStashLayout',[{'WordsKey':0,'ItemVisualIdentityKey':0}])
        item='Rarity: UNIQUE\nFixture\nIron Ring\nLevelReq: 30\nImplicits: 0'
        self.assertIn('level requirement 30',self.send(item=item)['error'])
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        for changed in ({'uniqueLevels':{'Fixture':{'name':'Fixture','base':'Iron Ring','level':30}}},{'uniques':{'Fixture':{'name':'Fixture','base':'Iron Ring','class':'Ring','implicits':[],'mods':[],'groups':[]}}}):
            (folder/'modded.json').write_text(json.dumps({'format':1,'changed':changed})); preview=self.send(item=item)
            self.assertTrue(preview['ok'],preview); self.assertTrue(any('level' in w for w in preview['warnings']),preview['warnings'])

    def test_a_crafted_affix_the_server_changed_or_removed_is_told(self):
        def stats(low,high): return {**{f'StatsKey{i}':0 if i==1 else None for i in range(1,9)},**{f'Stat{i}{end}':value if i==1 else 0 for i in range(1,9) for end,value in (('Min',low),('Max',high))}}
        self.table('Stats',[{'Id':'base_maximum_life','IsLocal':False}])
        self.table('Mods',[dict(Id='IncreasedLife1',HASH16=77,Name='Hale',Domain=1,GenerationType=1,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**stats(10,24))])
        item='Rarity: MAGIC\nIron Ring\nCrafted: true\nPrefix: {range:0.5}IncreasedLife1\nImplicits: 0\n{prefix}+17 to maximum Life'
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        def server(**data): (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{},**data}))
        def life(low,high): return {'modifiers':{'IncreasedLife1':{'hash':77,'name':'Hale','domain':1,'type':1,'level':1,'group':'','stats':[['base_maximum_life',low,high]]}}}
        def told(text): return [w for w in self.send(item=text)['warnings'] if 'IncreasedLife1' in w]
        server(); self.assertEqual([],told(item))
        server(changed=life(200,210)); self.assertIn("the server's values (205)",told(item)[0])
        self.assertEqual([],told(item.replace('+17','+205')))
        server(removed={'modifiers':['IncreasedLife1']}); self.assertIn("the server doesn't have",told(item)[0])
        self.character('Gone'); preview=self.send(name='Gone',item=item)
        self.assertTrue(self.send('item-send',name='Gone',item=item,previewKey=preview['previewKey'])['ok'])
        self.assertEqual([],self.saved('Gone')['Inventories']['0'][-1]['Item']['Mods'])

    def test_what_an_affix_shows_is_compared_in_its_own_line_and_units(self):
        def mod(id,hash16,type,stat,low,high): return dict(Id=id,HASH16=hash16,Name='',Domain=1,GenerationType=type,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**{f'StatsKey{i}':stat if i==1 else None for i in range(1,9)},
            **{f'Stat{i}{end}':value if i==1 else 0 for i in range(1,9) for end,value in (('Min',low),('Max',high))})
        self.table('Stats',[{'Id':id,'IsLocal':False} for id in ('base_maximum_life','base_maximum_mana','base_life_regeneration_rate_per_minute')])
        self.table('Mods',[mod('IncreasedLife1',77,1,0,10,24),mod('IncreasedMana1',78,1,1,15,19),mod('LifeRegeneration1',79,2,2,60,120),mod('IncreasedLife2',80,1,0,25,39)])
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        def told(id,type,stat,low,high,affixes,lines):
            (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'modifiers':{id:{'hash':90,'name':'','domain':1,'type':type,'level':1,'group':'','stats':[[stat,low,high]]}}}}))
            reply=self.send(item='Rarity: MAGIC\nIron Ring\nCrafted: true\n'+affixes+'\nImplicits: 0\n'+lines); self.assertTrue(reply['ok'],reply)
            return any("the server's values" in w for w in reply['warnings'])
        life=('IncreasedLife1',1,'base_maximum_life',200,210,'Prefix: {range:0.5}IncreasedLife1')
        self.assertFalse(told(*life,'{prefix}{range:0.5}+(200-210) to maximum Life')); self.assertTrue(told(*life,'{prefix}{range:0.5}+(10-24) to maximum Life'))
        # Life each second for what the server saves for each minute.
        regeneration=('LifeRegeneration1',2,'base_life_regeneration_rate_per_minute',1200,1200,'Suffix: {range:0.5}LifeRegeneration1')
        self.assertFalse(told(*regeneration,'{suffix}Regenerate 20 Life per second')); self.assertTrue(told(*regeneration,'{suffix}Regenerate 1.5 Life per second'))
        # Another affix with the server's number, and two affixes in one line.
        self.assertTrue(told('IncreasedLife1',1,'base_maximum_life',17,17,'Prefix: {range:0.5}IncreasedLife1\nPrefix: {range:0.5}IncreasedMana1','{prefix}+12 to maximum Life\n{prefix}+17 to maximum Mana'))
        self.assertFalse(told('IncreasedLife1',1,'base_maximum_life',200,210,'Prefix: {range:0.5}IncreasedLife1\nPrefix: {range:0.5}IncreasedLife2','{prefix}+237 to maximum Life'))
        # Two stats of one wording, each in a line of its own.
        self.assertFalse(told('IncreasedLife1',1,'base_maximum_life',17,17,'Prefix: {range:0.5}IncreasedLife1','{prefix}+30 to maximum Life\n{prefix}+17 to maximum Life'))
        # 3343 for each minute is 55.7 for each second, but both the range and the roll are rounded.
        self.assertFalse(told('LifeRegeneration1',2,'base_life_regeneration_rate_per_minute',3343,3343,'Suffix: {range:0.5}LifeRegeneration1','{suffix}Regenerate 55.8 Life per second'))
        self.assertTrue(told('LifeRegeneration1',2,'base_life_regeneration_rate_per_minute',126,126,'Suffix: {range:0.5}LifeRegeneration1','{suffix}Regenerate 2 Life per second'))

    def test_an_affix_of_two_lines_is_found_when_the_second_is_there_twice(self):
        id='LocalIncreasedPhysicalDamagePercentAndAccuracyRating1'
        self.table('Stats',[{'Id':id,'IsLocal':False} for id in ('local_physical_damage_+%','local_accuracy_rating')])
        row=dict(Id=id,HASH16=77,Name='',Domain=1,GenerationType=1,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False)
        for i in range(1,9): row|={f'StatsKey{i}':i-1 if i<3 else None,f'Stat{i}Min':{1:15,2:16}.get(i,0),f'Stat{i}Max':{1:19,2:20}.get(i,0)}
        self.table('Mods',[row])
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'modifiers':{id:{'hash':77,'name':'','domain':1,'type':1,'level':1,'group':'','stats':[['local_physical_damage_+%',17,17],['local_accuracy_rating',90,90]]}}}}))
        for accuracy,warns in ((90,False),(80,True)):
            reply=self.send(item='Rarity: MAGIC\nIron Ring\nCrafted: true\nPrefix: {range:0.5}'+id+'\nImplicits: 0\n{prefix}17% increased Physical Damage\n{suffix}+30 to Accuracy Rating\n{prefix}'+f'+{accuracy} to Accuracy Rating')
            self.assertTrue(reply['ok'],reply); self.assertEqual(warns,any("the server's values" in w for w in reply['warnings']),reply['warnings'])
        # Many lines of both wordings: each pair is looked at once, not each order in which lines can be left out.
        many='\n'.join(f'{{prefix}}{20+i}% increased Physical Damage\n{{prefix}}+{100+i} to Accuracy Rating' for i in range(20))
        for last,warns in (('',True),('\n{prefix}17% increased Physical Damage\n{prefix}+90 to Accuracy Rating',False)):
            reply=self.send(item='Rarity: MAGIC\nIron Ring\nCrafted: true\nPrefix: {range:0.5}'+id+'\nImplicits: 0\n'+many+last)
            self.assertTrue(reply['ok'],reply); self.assertEqual(warns,any("the server's values" in w for w in reply['warnings']),reply['warnings'])

    def test_a_number_no_item_can_save_is_skipped(self):
        reply=self.send(item='Rarity: MAGIC\nIron Ring\nImplicits: 0\n+99999999999 to maximum Life'); self.assertTrue(reply['ok'],reply)
        self.assertTrue(any('99999999999' in w for w in reply['warnings']),reply['warnings'])

    def test_a_crafted_affix_that_became_another_kind_is_kept_and_told(self):
        def stats(low,high): return {**{f'StatsKey{i}':0 if i==1 else None for i in range(1,9)},**{f'Stat{i}{end}':value if i==1 else 0 for i in range(1,9) for end,value in (('Min',low),('Max',high))}}
        self.table('Stats',[{'Id':'base_maximum_life','IsLocal':False}])
        self.table('Mods',[dict(Id='IncreasedLife1',HASH16=77,Name='Hale',Domain=1,GenerationType=1,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**stats(10,24))])
        item='Rarity: MAGIC\nIron Ring\nCrafted: true\nPrefix: {range:0.5}IncreasedLife1\nImplicits: 0\n{prefix}+17 to maximum Life'
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        for domain,type in ((1,2),(3,1)):
            (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'modifiers':{'IncreasedLife1':{'hash':77,'name':'Hale','domain':domain,'type':type,'level':1,'group':'','stats':[['base_maximum_life',10,24]]}}}}))
            name=f'Kind{domain}'; self.character(name); preview=self.send(name=name,item=item); self.assertTrue(preview['ok'],preview)
            self.assertTrue(any("kept 'IncreasedLife1'" in w for w in preview['warnings']),preview['warnings'])
            self.assertTrue(self.send('item-send',name=name,item=item,previewKey=preview['previewKey'])['ok'])
            self.assertEqual([17],self.saved(name)['Inventories']['0'][-1]['Item']['Mods'][0]['Values'])
        self.assertIn('is not a suffix',self.send(item=item.replace('Prefix:','Suffix:'))['error'])

    def test_a_choice_of_modifiers_is_taken_as_selected(self):
        def stats(low,high): return {**{f'StatsKey{i}':0 if i==1 else None for i in range(1,9)},**{f'Stat{i}{end}':value if i==1 else 0 for i in range(1,9) for end,value in (('Min',low),('Max',high))}}
        self.table('Stats',[{'Id':'base_maximum_life','IsLocal':False}])
        self.table('Mods',[dict(Id='IncreasedLife1',HASH16=77,Name='Hale',Domain=1,GenerationType=1,Level=1,Families=[],SpawnWeight_TagsKeys=[0],SpawnWeight_Values=[1000],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**stats(10,24))])
        self.table('Tags',[{'Id':'default'}])
        def choose(variant): return ('Rarity: MAGIC\nIron Ring\nItem Level: 90\nVariant: A\nVariant: B\n'
            f'Selected Variant Group: 1={variant}\n{{group:1}}{{variant:1}}Iron Ring\n{{group:1}}{{variant:2}}Iron Ring\nImplicits: 0\n'
            '{group:1}{variant:1}+12 to maximum Life\n{variant:2}{group:1}+17 to maximum Life\n{group:2}{variant:1,2}+15 to maximum Life\n{variant:1,2}+16 to maximum Life')
        for variant,value in ((1,12),(2,17)):
            preview=self.send(item=choose(variant)); self.assertTrue(preview['ok'],preview)
            skipped=[w for w in preview['warnings'] if 'Skipped' in w]; self.assertFalse([w for w in skipped if 'Iron Ring\'' in w],skipped)
            self.character(f'Choice{variant}'); preview=self.send(name=f'Choice{variant}',item=choose(variant))
            sent=self.send('item-send',name=f'Choice{variant}',item=choose(variant),previewKey=preview['previewKey']); self.assertTrue(sent['ok'],sent)
            placed=json.dumps(self.saved(f'Choice{variant}')['Inventories'])
            for other in (12,17,15,16): (self.assertIn if other==value else self.assertNotIn)(f'[{other}]',placed)

    def test_preview_is_read_only_and_finds_a_free_cell(self):
        before=self.state(); digest=hashlib.sha256(self.database.read_bytes()).hexdigest()
        reply=self.send()
        self.assertTrue(reply['ok'],reply); self.assertIsNone(reply['blocked']); self.assertEqual((0,1),(reply['x'],reply['y']))
        self.assertEqual(['/item Iron Ring'],reply['commands'])
        self.assertEqual(before,self.state()); self.assertEqual(digest,hashlib.sha256(self.database.read_bytes()).hexdigest())

    def test_send_adds_only_the_item_and_backs_up_the_row(self):
        before=self.saved(); preview=self.send()
        sent=self.send('item-send',previewKey=preview['previewKey'])
        self.assertTrue(sent['ok'],sent); after=self.saved()
        placed=after['Inventories']['0'][1]
        self.assertEqual(10,placed['Id']); self.assertEqual((0,1),(placed['X'],placed['Y'])); self.assertEqual(RING_HASH,placed['Item']['Type'])
        after['Inventories']['0'].pop(); self.assertEqual(before,after)
        self.assertEqual(before,json.loads(Path(sent['backup']).read_text(encoding='utf-8')))

    def test_item_ids_ignore_stash_ids_held_by_the_character(self):
        save={'Inventories':{'0':[{'Id':0x40000005,'X':0,'Y':0,'Item':{'Type':RING_HASH}}]}}
        self.character('Stashed',save=save); preview=self.send(name='Stashed')
        self.assertTrue(self.send('item-send',name='Stashed',previewKey=preview['previewKey'])['ok'])
        self.assertEqual(1,self.saved('Stashed')['Inventories']['0'][1]['Id'])

    def test_large_items_respect_their_shape_and_a_full_inventory_is_refused(self):
        rings=[{'Id':n+1,'X':n%12,'Y':n//12,'Item':{'Type':RING_HASH}} for n in range(59)]
        self.character('Full',save={'Inventories':{'0':rings}})
        self.assertEqual((11,4),(lambda r:(r['x'],r['y']))(self.send(name='Full')))
        self.assertIn('no free 2x3',self.send(name='Full',item='Rarity: NORMAL\nPlate Vest')['error'])

    def test_client_in_game_blocks_send_but_keeps_chat_commands(self):
        preview=self.send(); before=self.state()
        with self.gateway(connected=True):
            blocked=self.send()
            self.assertIn('Log out',blocked['blocked']); self.assertEqual(['/item Iron Ring'],blocked['commands'])
            refused=self.send('item-send',previewKey=preview['previewKey'])
        self.assertFalse(refused['ok']); self.assertIn('Log out',refused['error']); self.assertEqual(before,self.state())

    def test_character_played_since_gateway_start_needs_a_restart(self):
        now=datetime.now(timezone.utc).isoformat(); self.character('Recent',played=now)
        with self.gateway():
            reply=self.send(name='Recent'); self.assertIn('Restart the Gateway',reply['blocked']); self.assertIn('live.ps1 -Only Gateway',reply['blocked'])
            preview=self.send(name='Recent')
            self.assertFalse(self.send('item-send',name='Recent',previewKey=preview['previewKey'])['ok'])

    def test_character_not_played_since_gateway_start_can_be_sent_to(self):
        with self.gateway():
            preview=self.send(); self.assertIsNone(preview['blocked'],preview)
            self.assertTrue(self.send('item-send',previewKey=preview['previewKey'])['ok'])

    def test_changed_save_needs_a_new_preview(self):
        preview=self.send()
        with connect(self.database) as db: db.execute("UPDATE characters SET save=replace(save,'[11]','[12]') WHERE name='Witch'")
        before=self.state(); reply=self.send('item-send',previewKey=preview['previewKey'])
        self.assertFalse(reply['ok']); self.assertIn('Preview again',reply['error']); self.assertEqual(before,self.state())

    def test_unknown_character_ruthless_and_unsaved_characters_are_refused(self):
        self.character('Hard',league='Ruthless Standard'); self.character('Unplayed',save=False)
        self.assertIn('no character named',self.send(name='Missing')['error'])
        self.assertIn('Ruthless',self.send(name='Hard')['error'])
        self.assertIn('no save yet',self.send(name='Unplayed')['error'])

    def test_no_character_still_gives_the_chat_commands(self):
        reply=self.send(name='')
        self.assertTrue(reply['ok'],reply); self.assertIn('Choose a character',reply['blocked']); self.assertEqual(['/item Iron Ring'],reply['commands'])

    def test_unknown_item_type_in_the_inventory_stops_the_send(self):
        self.character('Odd',save={'Inventories':{'0':[{'Id':1,'X':0,'Y':0,'Item':{'Type':999}}]}})
        self.assertIn('does not know',self.send(name='Odd')['error'])

    def test_a_database_without_the_unique_catalogue_still_previews(self):
        self.table('Words',[{'Text':'Fixture','HASH32':5,'Wordlist':6}])
        self.table('UniqueStashLayout',[{'WordsKey':0,'ItemVisualIdentityKey':0}])
        reply=self.send(item='Rarity: UNIQUE\nFixture\nIron Ring')
        self.assertTrue(reply['ok'],reply); self.assertEqual(['/item Fixture'],reply['commands'])

    def test_a_unique_a_mod_changed_has_the_servers_modifiers(self):
        def mod(id,hash16): return dict(Id=id,HASH16=hash16,Name='',Domain=1,GenerationType=3,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**{f'StatsKey{i}':hash16-100 if i==1 else None for i in range(1,9)},
            **{f'Stat{i}{end}':10 if i==1 else 0 for i in range(1,9) for end in ('Min','Max')})
        self.table('Stats',[{'Id':'no_sockets','IsLocal':False},{'Id':'base_maximum_life','IsLocal':False},{'Id':'speed','IsLocal':False}])
        self.table('Mods',[mod('NoSockets',100),mod('Life',101),mod('Speed',102)])
        self.table('Words',[{'Text':'Fixture','HASH32':5,'Wordlist':6}]); self.table('UniqueStashLayout',[{'WordsKey':0,'ItemVisualIdentityKey':0}])
        with connect(self.data/'world.db') as world:
            world.execute('CREATE TABLE catalog_entries(kind TEXT,key TEXT,payload TEXT,enabled INTEGER)')
            world.execute("INSERT INTO catalog_entries VALUES('unique_item','Fixture|Metadata/Items/IronRing',?,1)",(json.dumps({'Name':'Fixture','BaseTypeId':'Metadata/Items/IronRing','Mods':['NoSockets','Life']}),))
        def sent(name):
            self.character(name); preview=self.send(name=name,item='Rarity: UNIQUE\nFixture\nIron Ring'); self.assertTrue(preview['ok'],preview)
            self.assertTrue(self.send('item-send',name=name,item='Rarity: UNIQUE\nFixture\nIron Ring',previewKey=preview['previewKey'])['ok'])
            return [(m['Id'],m['Values']) for m in self.saved(name)['Inventories']['0'][-1]['Item']['Mods']],preview['warnings']
        self.assertEqual([('NoSockets',[10]),('Life',[10])],sent('Before')[0])
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'uniques':{'Fixture':{'name':'Fixture','base':'Iron Ring','class':'Ring','implicits':[],
            'mods':[{'id':'Life','stats':[['base_maximum_life',900,1000]]},{'id':'OnlyTheServers','stats':[]}],
            'groups':[{'count':1,'options':[{'id':'Speed','stats':[['speed',5,7]]}]},{'count':1,'options':[{'id':'NoSockets','stats':[]},{'id':'Life','stats':[]}]}]}}}}))
        mods,warnings=sent('After')
        # Its Foulborn copy is the same unique.
        self.character('Foul'); foul=self.send(name='Foul',item='Rarity: UNIQUE\nFoulborn Fixture\nIron Ring'); self.assertTrue(any("doesn't have 1 of them" in w for w in foul['warnings']),foul)
        self.character('Checked'); self.assertTrue(self.send(name='Checked',item='Rarity: UNIQUE\nFixture\nIron Ring')['incompleteUnique'])
        self.assertEqual([('Life',[1000]),('Speed',[7])],mods); self.assertTrue(any("doesn't have 1 of them" in w for w in warnings),warnings)

    def test_a_roll_keeps_the_decimals_of_its_range(self):
        # evryBuild shows half of 0.3% to 0.5% as 0.4%, and half of 0.4% to 0.5% as 0.45%.
        leech,chaos='LifeLeechPermyriadUnique__7','ChaosDamageLifeLeechPermyriadUnique__3'
        self.assertEqual([(leech,[40]),(chaos,[45])],self.ordinary_unique([False,False],[(leech,3,(0,30,50)),(chaos,3,(1,40,50))],[leech,chaos],
            'Implicits: 0\n{range:0.5}(0.3-0.5)% of Physical Attack Damage Leeched as Life\n{range:0.5}(0.4-0.5)% of Chaos Damage Leeched as Life',
            ['life_leech_from_physical_attack_damage_permyriad','base_life_leech_from_chaos_damage_permyriad']))

    def ordinary_unique(self, stats, mods, own, text, names=None):
        def mod(id,hash16,type,*stats): return dict(Id=id,HASH16=hash16,Name='',Domain=1,GenerationType=type,Level=1,Families=[],SpawnWeight_TagsKeys=[],SpawnWeight_Values=[],
            GenerationWeight_TagsKeys=[],GenerationWeight_Values=[],IsEssenceOnlyModifier=False,**{f'StatsKey{i+1}':stats[i][0] if i<len(stats) else None for i in range(8)},
            **{f'Stat{i+1}{end}':stats[i][1+(end=='Max')] if i<len(stats) else 0 for i in range(8) for end in ('Min','Max')})
        self.table('Stats',[{'Id':names[i] if names else f'stat{i}','IsLocal':local} for i,local in enumerate(stats)]); self.table('Mods',[mod(id,100+i,*rest) for i,(id,*rest) in enumerate(mods)])
        self.table('Words',[{'Text':'Fixture','HASH32':5,'Wordlist':6}]); self.table('UniqueStashLayout',[{'WordsKey':0,'ItemVisualIdentityKey':0}])
        with connect(self.data/'world.db') as world:
            world.execute('CREATE TABLE catalog_entries(kind TEXT,key TEXT,payload TEXT,enabled INTEGER)')
            world.execute("INSERT INTO catalog_entries VALUES('unique_item','Fixture|Metadata/Items/IronRing',?,1)",(json.dumps({'Name':'Fixture','BaseTypeId':'Metadata/Items/IronRing','Mods':own}),))
        self.character('Ordinary'); item='Rarity: UNIQUE\nFixture\nIron Ring\n'+text
        preview=self.send(name='Ordinary',item=item); self.assertTrue(preview['ok'],preview); self.assertEqual([],preview['warnings'])
        self.assertTrue(self.send('item-send',name='Ordinary',item=item,previewKey=preview['previewKey'])['ok'])
        return [(m['Id'],m['Values']) for m in self.saved('Ordinary')['Inventories']['0'][-1]['Item']['Mods']]

    def test_the_lines_of_any_unique_are_its_own_modifiers_and_not_a_hybrid_of_them(self):
        # On a ring, a hybrid of stats that aren't local fits better by itself.
        armour,block='LocalIncreasedPhysicalDamageReductionRatingPercentUnique__25','AdditionalBlockChanceUnique__9'
        self.assertEqual([(armour,[178]),(block,[23])],self.ordinary_unique([True,True,False,False],[(armour,3,(0,150,250)),(block,3,(1,20,25)),
            ('LocalIncreasedPhysicalDamageReductionRatingPercentAndAdditionalBlockChance2',1,(2,31,36),(3,3,3))],[armour,block],
            'Implicits: 0\n178% increased Armour\n+23% Chance to Block'))

    def test_an_implicit_and_an_explicit_with_the_same_text_keep_their_values(self):
        implicit,explicit='ItemFoundRarityIncreaseImplicitRing1','ItemFoundRarityIncreaseUniqueRing3'
        self.table('BaseItemTypes',[{**row,'Implicit_ModsKeys':[0]} for row in json.loads((self.data/'tables/BaseItemTypes.json').read_text())])
        self.assertEqual([(implicit,[12]),(explicit,[65])],self.ordinary_unique([False],[(implicit,3,(0,6,15)),(explicit,3,(0,50,70))],[explicit],
            'Implicits: 1\n12% increased Rarity of Items found\n65% increased Rarity of Items found'))

    def test_a_chosen_modifier_is_taken_by_its_id_or_named_as_left_out(self):
        self.test_a_unique_a_mod_changed_has_the_servers_modifiers()
        item='Rarity: UNIQUE\nFixture\nIron Ring\nVariant: A\nVariant: B\nSelected Variant Group: 1=2\nImplicits: 0\n{variant:1}{group:1}Other\n{variant:2}{group:1}%s'
        self.character('Chosen')
        preview=self.send(name='Chosen',item=item%'Has an effect of its own (NoSockets)'); self.assertFalse(any('chosen' in w for w in preview['warnings']),preview)
        self.assertTrue(self.send('item-send',name='Chosen',item=item%'Has an effect of its own (NoSockets)',previewKey=preview['previewKey'])['ok'])
        self.assertEqual(['Life','Speed','NoSockets'],[m['Id'] for m in self.saved('Chosen')['Inventories']['0'][-1]['Item']['Mods']])
        # As an import has it: without the marks.
        plain=self.send(name='Chosen',item='Rarity: UNIQUE\nFixture\nIron Ring\nImplicits: 0\nNobody knows this')
        self.assertTrue(plain['incompleteUnique'] and any('Nobody knows this' in w for w in plain['warnings']),plain)
        preview=self.send(name='Chosen',item=item%'Nobody knows this'); self.assertTrue(preview['incompleteUnique'],preview)
        self.assertTrue(any('Skipped chosen modifier' in w and 'Nobody knows this' in w for w in preview['warnings']),preview['warnings'])

    def test_the_top_of_a_roll_that_is_not_in_the_text_is_told(self):
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        self.table('Stats',[]); self.table('Mods',[])
        def own(format,*roll): (folder/'modded.json').write_text(json.dumps({'format':format,'changed':{'modifiers':{'OwnFx':{'hash':777,'name':'','domain':1,'type':1,
            'level':1,'group':'OwnFx','stats':[['display_own_effect',*roll]],'weights':[]}}}}))
        def warned(text): return any(text in w for w in self.send(item='Rarity: MAGIC\nIron Ring\nImplicits: 0\nHas an effect of its own (OwnFx)')['warnings'])
        own(1,1,10); self.assertTrue(warned('top of its roll')); own(1,3,3); self.assertFalse(warned('top of its roll'))
        self.assertFalse(warned('could not be read'))
        for damaged in ('{"format":','{"format":1,"changed":[]}','{"format":"x"}','{"format":0}','[]'):
            (folder/'modded.json').write_text(damaged); self.assertTrue(warned('could not be read'),damaged)
        (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'ascendancies':{},'modifiers':{'Broken':{'hash':1}}}})); self.assertTrue(warned('change of Broken'))
        own(1,3,3); (folder/'modifiers.json').write_text('{'); self.assertTrue(warned('modifiers.json')); (folder/'modifiers.json').unlink()
        self.assertFalse(warned('older than')); self.character('Newer'); own(2,1,10)
        self.assertTrue(any('older than' in w for w in self.send(name='Newer')['warnings']))
        reply=run_exporter(dict(operation='import',database=str(self.database),dataFolder=str(self.data),account='alice',league='Standard',name='Newer'),self.gateway_env)[0]
        self.assertTrue(any('older than' in w for w in reply['warnings']),reply)

    def test_a_base_a_mod_renamed(self):
        folder=self.data/'mods/evrybuildsync'; folder.mkdir(parents=True)
        (folder/'modded.json').write_text(json.dumps({'format':1,'changed':{'bases':{'Metadata/Items/IronRing':{'name':'Forged Ring','tags':[],'implicits':[]}}}}))
        for name in ('Iron Ring','Forged Ring'):
            self.assertTrue(self.send(item=f'Rarity: NORMAL\n{name}')['ok'],name)
            self.assertTrue(self.send(item=f'Rarity: MAGIC\nHale {name} of Tests')['ok'],name)
        # The line of a variant's base, by either name and in any case, is no modifier.
        variant='Rarity: MAGIC\nIron Ring\nVariant: A\nSelected Variant: 1\n{variant:1}%s\nImplicits: 0'
        for name in ('iron ring','FORGED RING'): self.assertFalse(any(name in w for w in self.send(item=variant%name)['warnings']),name)
        self.character('Renamed',save={'Inventories':{'7':[{'Id':1,'X':0,'Y':0,'Item':{'Type':RING_HASH,'Rarity':0,'ItemLevel':80,'Mods':[]}}]}})
        reply=run_exporter(dict(operation='import',database=str(self.database),dataFolder=str(self.data),account='alice',league='Standard',name='Renamed'),self.gateway_env)[0]
        self.assertEqual(['Forged Ring'],[i['baseType'] for i in reply['character']['equipment']],reply)

    def test_import_takes_the_name_saved_with_a_unique(self):
        self.table('Words',[{'Text':'Fixture','HASH32':5,'Wordlist':6}])
        def named(**item): return {'Id':1,'X':0,'Y':0,'Item':{'Type':RING_HASH,'Rarity':3,'ItemLevel':80,'Mods':[],**item}}
        for name,item,expected in (('Own',dict(Name=[99],CustomName='Own Thing'),'Own Thing'),('Marks',dict(Name=[99],CustomName='Own\nThing\x07'),'OwnThing'),('Game',dict(Name=[5],CustomName='Own Thing'),'Fixture')):
            self.character(name,save={'Inventories':{'7':[named(**item)]}})
            reply=run_exporter(dict(operation='import',database=str(self.database),dataFolder=str(self.data),account='alice',league='Standard',name=name),self.gateway_env)[0]
            self.assertTrue(reply['ok'],reply); self.assertEqual([expected],[i['name'] for i in reply['character']['equipment']],reply)

    def test_unsupported_base_is_refused_without_writing(self):
        before=self.state()
        self.assertIn('cannot be sent',self.send(item='Rarity: NORMAL\nNo Such Base')['error']); self.assertEqual(before,self.state())


if __name__=='__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('--data-folder',type=Path); parser.add_argument('--build',type=Path)
    args,remaining=parser.parse_known_args(); DATA=args.data_folder; BUILD=args.build
    if not EXE.is_file(): raise SystemExit('Run .\\scripts\\build-exporter.ps1 first.')
    unittest.main(argv=[__file__]+remaining)
