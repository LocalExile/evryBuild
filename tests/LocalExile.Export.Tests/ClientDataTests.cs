using System.Text.Json;
using Microsoft.Data.Sqlite;

public sealed class ClientDataTests : IDisposable
{
    readonly string _root;

    public ClientDataTests()
    {
        _root = Directory.CreateTempSubdirectory("evrybuild-clientdb-").FullName;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Theory]
    [InlineData("3.29.3b")]
    [InlineData("3.29.3c")]
    [InlineData("3.29.3d")]
    public void AcceptsSupported3293PassiveGraphRevisionsInJson(string revision)
    {
        string folder = Path.Combine(_root, "json-" + revision);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "passive-skill-graphs.json"), JsonSerializer.Serialize(new
        {
            revision,
            normal = new { nodes = new object[] { new { id = 10, adjacent = new[] { 11 } }, new { id = 11, adjacent = new[] { 10 } } } }
        }));

        var graph = NativeGraph.Load(folder);
        Assert.Equal([11u], graph[10u]);
        Assert.Equal([10u], graph[11u]);
    }

    [Fact]
    public void RejectsUnsupportedPassiveGraphRevision()
    {
        string folder = Path.Combine(_root, "json-330");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "passive-skill-graphs.json"), JsonSerializer.Serialize(new
        {
            revision = "3.30.0",
            normal = new { nodes = Array.Empty<object>() }
        }));

        var ex = Assert.Throws<ArgumentException>(() => NativeGraph.Load(folder));
        Assert.Contains("3.29.3c", ex.Message);
    }

    [Fact]
    public void ExportsCharacterAndReadsWorldTattoosFromClientDbWithoutJsonTables()
    {
        string data = Path.Combine(_root, "data");
        Directory.CreateDirectory(data);
        BuildClientDb(Path.Combine(data, "client.db"), revision: "3.29.3c");
        BuildWorldDb(Path.Combine(data, "world.db"));

        string authDb = Path.Combine(data, "auth.db");
        string charsDb = Path.Combine(data, "characters.db");
        string accountId = Guid.NewGuid().ToString();
        BuildSplitSaveDb(authDb, charsDb, accountId);

        Assert.False(Directory.Exists(Path.Combine(data, "tables")));
        Assert.False(File.Exists(Path.Combine(data, "item-types.json")));
        Assert.False(File.Exists(Path.Combine(data, "passive-skill-graphs.json")));

        var inspect = Run(new { operation = "inspect", database = charsDb });
        Assert.True(inspect.GetProperty("ok").GetBoolean());
        Assert.Equal(data, inspect.GetProperty("dataFolder").GetString());

        string xml = "<PathOfBuilding><Build level=\"20\" className=\"Witch\"/>"
            + "<Tree activeSpec=\"1\"><Spec nodes=\"11,12\" masteryEffects=\"{12,500}\" classId=\"3\" ascendClassId=\"0\" treeVersion=\"3_29\">"
            + "<Overrides><Override nodeId=\"11\" dn=\"Loyalty Tattoo of Kaom\">Trigger Level 1 Summon Spirit of Kaom</Override></Overrides>"
            + "</Spec></Tree>"
            + "<Items activeItemSet=\"1\"><Item id=\"1\">Rarity: NORMAL\nIron Ring\nImplicits: 0</Item>"
            + "<ItemSet id=\"1\"><Slot name=\"Ring 1\" itemId=\"1\"/></ItemSet></Items></PathOfBuilding>";

        var preview = Run(new { operation = "preview", database = charsDb, account = "alice", name = "ClientDbWitch", league = "Standard", code = xml });
        Assert.True(preview.GetProperty("ok").GetBoolean(), preview.ToString());
        Assert.Equal(1, preview.GetProperty("items").GetInt32());
        Assert.Equal(2, preview.GetProperty("passives").GetInt32());
        Assert.Equal(1, preview.GetProperty("masteries").GetInt32());
        Assert.Equal(1, preview.GetProperty("tattoos").GetInt32());

        var created = Run(new
        {
            operation = "export",
            database = charsDb,
            account = "alice",
            name = "ClientDbWitch",
            league = "Standard",
            code = xml,
            previewKey = preview.GetProperty("previewKey").GetString(),
        });
        Assert.True(created.GetProperty("ok").GetBoolean(), created.ToString());

        using var conn = new SqliteConnection($"Data Source={charsDb};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT tattoo FROM character_tattoos WHERE node = 11";
        Assert.Equal("Loyalty Tattoo of Kaom", cmd.ExecuteScalar() as string);
    }

    static JsonElement Run(object payload)
    {
        using var input = new StringReader(JsonSerializer.Serialize(payload));
        using var output = new StringWriter();
        ExportCommand.Run(input, output, _ => new(false, false, null));
        return JsonDocument.Parse(output.ToString()).RootElement.Clone();
    }

    static void Exec(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    static void BuildClientDb(string path, string revision)
    {
        Exec(path, $"""
            CREATE TABLE "Characters" ("_row" INTEGER PRIMARY KEY, "IntegerId" INTEGER);
            INSERT INTO "Characters" VALUES (0, 3);

            CREATE TABLE "ExperienceLevels" ("_row" INTEGER PRIMARY KEY, "Level" INTEGER, "Experience" INTEGER);
            INSERT INTO "ExperienceLevels" VALUES (0, 20, 123000);

            CREATE TABLE "Stats" ("_row" INTEGER PRIMARY KEY, "Id" TEXT, "IsLocal" BOOLEAN);
            INSERT INTO "Stats" VALUES (0, 'base_strength', 0);

            CREATE TABLE "PassiveSkills" (
                "_row" INTEGER PRIMARY KEY, "PassiveSkillGraphId" INTEGER, "Id" TEXT, "Name" TEXT,
                "Characters" JSON, "Stats" JSON, "Stat1Value" INTEGER, "SkillPointsGranted" INTEGER,
                "AscendancyKey" INTEGER, "IsExpansion" BOOLEAN, "IsMultipleChoice" BOOLEAN,
                "IsNotable" BOOLEAN, "IsKeystone" BOOLEAN, "IsJewelSocket" BOOLEAN, "IsProxyPassive" BOOLEAN,
                "MasteryGroup" INTEGER, "SkillType" INTEGER, "DescendancyKey" INTEGER
            );
            INSERT INTO "PassiveSkills" VALUES
                (0, 10, 'WitchStart', 'Witch', '[0]', '[]', 0, 0, NULL, 0, 0, 0, 0, 0, 0, NULL, 0, NULL),
                (1, 11, 'StrNode', 'Strength', '[]', '[0]', 10, 0, NULL, 0, 0, 0, 0, 0, 0, NULL, 0, NULL),
                (2, 12, 'MasteryNode', 'Mastery', '[]', '[]', 0, 0, NULL, 0, 0, 0, 0, 0, 0, 0, 0, NULL);

            CREATE TABLE "PassiveSkillMasteryGroups" ("_row" INTEGER PRIMARY KEY, "MasteryEffects" JSON);
            INSERT INTO "PassiveSkillMasteryGroups" VALUES (0, '[0]');

            CREATE TABLE "PassiveSkillMasteryEffects" ("_row" INTEGER PRIMARY KEY, "Id" TEXT, "HASH16" INTEGER, "Stats" JSON, "Stat1Value" INTEGER);
            INSERT INTO "PassiveSkillMasteryEffects" VALUES (0, 'MasteryEffect1', 500, '[0]', 5);

            CREATE TABLE "passive_graphs_info" ("_row" INTEGER PRIMARY KEY, "revision" TEXT);
            INSERT INTO "passive_graphs_info" VALUES (0, '{revision}');

            CREATE TABLE "passive_graphs" ("_row" INTEGER PRIMARY KEY, "graph" TEXT);
            INSERT INTO "passive_graphs" VALUES (0, 'normal');

            CREATE TABLE "passive_graph_nodes" ("_row" INTEGER PRIMARY KEY, "graph" INTEGER, "ord" INTEGER, "id" INTEGER, "adjacent" JSON);
            INSERT INTO "passive_graph_nodes" VALUES
                (0, 0, 0, 10, '[11]'),
                (1, 0, 1, 11, '[10,12]'),
                (2, 0, 2, 12, '[11]');

            CREATE TABLE "ItemClasses" ("_row" INTEGER PRIMARY KEY, "Id" TEXT, "ItemStance" INTEGER);
            INSERT INTO "ItemClasses" VALUES (0, 'Ring', NULL);

            CREATE TABLE "Tags" ("_row" INTEGER PRIMARY KEY, "Id" TEXT);
            INSERT INTO "Tags" VALUES (0, 'default');

            CREATE TABLE "ItemVisualIdentity" ("_row" INTEGER PRIMARY KEY, "HASH16" INTEGER);
            INSERT INTO "ItemVisualIdentity" VALUES (0, 7);

            CREATE TABLE "BaseItemTypes" (
                "_row" INTEGER PRIMARY KEY, "Id" TEXT, "Name" TEXT, "HASH32" INTEGER,
                "Width" INTEGER, "Height" INTEGER, "ItemVisualIdentity" INTEGER,
                "ItemClassesKey" INTEGER, "ItemStance" JSON, "DropLevel" INTEGER,
                "Implicit_ModsKeys" JSON, "TagsKeys" JSON, "ModDomain" INTEGER
            );
            INSERT INTO "BaseItemTypes" VALUES
                (0, 'Metadata/Items/Ring', 'Iron Ring', 1001, 1, 1, 0, 0, NULL, 1, '[]', '[0]', 1),
                (1, 'Metadata/Items/TattooKaom', 'Loyalty Tattoo of Kaom', 1002, 1, 1, 0, 0, NULL, 1, '[]', '[0]', 1);

            CREATE TABLE "item_types" ("_row" INTEGER PRIMARY KEY, "type" TEXT, "components" JSON, "read" INTEGER, "tags" JSON);
            INSERT INTO "item_types" VALUES (0, 'Metadata/Items/Ring', '["Base","Mods"]', 2, '["default"]');

            CREATE TABLE "PassiveSkillTattooTargetSets" ("_row" INTEGER PRIMARY KEY, "Name" TEXT, "Qualifier" TEXT);
            INSERT INTO "PassiveSkillTattooTargetSets" VALUES (0, 'Small Strength', '');

            CREATE TABLE "PassiveSkillOverrides" ("_row" INTEGER PRIMARY KEY, "Limit" INTEGER, "Type" INTEGER, "AllocatedPassiveSkill" INTEGER);
            INSERT INTO "PassiveSkillOverrides" VALUES (0, 0, 1, NULL);

            CREATE TABLE "PassiveSkillTattoos" ("_row" INTEGER PRIMARY KEY, "Tattoo" INTEGER, "Set" INTEGER, "Override" INTEGER);
            INSERT INTO "PassiveSkillTattoos" VALUES (0, 1, 0, 0);

            CREATE TABLE "Mods" ("_row" INTEGER PRIMARY KEY, "Id" TEXT, "HASH16" INTEGER, "Name" TEXT, "Domain" INTEGER, "GenerationType" INTEGER, "Level" INTEGER,
                "StatsKey1" INTEGER, "Stat1Min" INTEGER, "Stat1Max" INTEGER,
                "Families" JSON, "SpawnWeight_TagsKeys" JSON, "SpawnWeight_Values" JSON,
                "GenerationWeight_TagsKeys" JSON, "GenerationWeight_Values" JSON, "IsEssenceOnlyModifier" BOOLEAN);
            """);
    }

    static void BuildWorldDb(string path)
    {
        Exec(path, """
            CREATE TABLE tattoo_effects (name TEXT NOT NULL PRIMARY KEY, enabled INTEGER NOT NULL DEFAULT 1) STRICT;
            INSERT INTO tattoo_effects VALUES ('Loyalty Tattoo of Kaom', 1);
            """);
    }

    static void BuildSplitSaveDb(string authPath, string charsPath, string accountId)
    {
        Exec(authPath, $"""
            CREATE TABLE accounts(id TEXT PRIMARY KEY, name TEXT UNIQUE COLLATE NOCASE, account TEXT NOT NULL) STRICT;
            INSERT INTO accounts VALUES ('{accountId}', 'alice', '{"{}"}');
            """);
        Exec(charsPath, """
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
            INSERT INTO meta VALUES ('relational_saves', '1');
            CREATE TABLE account_characters(id TEXT PRIMARY KEY, account_id TEXT NOT NULL, name TEXT UNIQUE COLLATE NOCASE,
                class INTEGER NOT NULL, level INTEGER NOT NULL, league TEXT NOT NULL, area_id TEXT NOT NULL,
                created_utc TEXT NOT NULL, last_played_utc TEXT NOT NULL, last_town TEXT, portrait INTEGER NOT NULL DEFAULT 0) STRICT;
            CREATE TABLE character_saves(id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE, deleted_utc TEXT,
                has_inventories INTEGER NOT NULL, experience INTEGER, passives TEXT, waypoints TEXT, visited TEXT, extra_passive_points INTEGER) STRICT;
            CREATE TABLE character_inventories(save INTEGER NOT NULL, inventory INTEGER NOT NULL, PRIMARY KEY(save, inventory)) STRICT;
            CREATE TABLE character_skill_bar(save INTEGER NOT NULL, slot INTEGER NOT NULL, skill TEXT NOT NULL, PRIMARY KEY(save, slot)) STRICT;
            CREATE TABLE character_masteries(save INTEGER NOT NULL, node INTEGER NOT NULL, effect INTEGER NOT NULL, PRIMARY KEY(save, node)) STRICT;
            CREATE TABLE character_tattoos(save INTEGER NOT NULL, node INTEGER NOT NULL, tattoo TEXT NOT NULL, PRIMARY KEY(save, node)) STRICT;
            CREATE TABLE character_tattoo_keystones(save INTEGER NOT NULL, node INTEGER NOT NULL, keystone INTEGER NOT NULL, PRIMARY KEY(save, node)) STRICT;
            CREATE TABLE items(id INTEGER PRIMARY KEY, character INTEGER, stash INTEGER, inventory INTEGER, role TEXT NOT NULL,
                parent INTEGER, ord INTEGER NOT NULL, placement INTEGER, x INTEGER, y INTEGER, type INTEGER NOT NULL,
                item_level INTEGER NOT NULL, quality INTEGER NOT NULL, charges INTEGER NOT NULL, stack_size INTEGER NOT NULL,
                sockets TEXT, links TEXT, gem_experience INTEGER NOT NULL, rarity INTEGER NOT NULL, identified INTEGER NOT NULL,
                has_mods INTEGER NOT NULL, name TEXT, gem_variant INTEGER NOT NULL, corrupted INTEGER NOT NULL,
                fractured INTEGER NOT NULL, mirrored INTEGER NOT NULL, gem_flags INTEGER NOT NULL, visual INTEGER,
                defence_base_roll INTEGER NOT NULL, influences INTEGER NOT NULL, split INTEGER NOT NULL,
                synthesised INTEGER NOT NULL, foreseeing INTEGER NOT NULL, foresee_seed INTEGER NOT NULL) STRICT;
            CREATE TABLE item_mods(item INTEGER NOT NULL, ord INTEGER NOT NULL, mod TEXT NOT NULL, section INTEGER NOT NULL,
                stat_values TEXT NOT NULL, PRIMARY KEY(item, ord)) STRICT;
            """);
    }
}
