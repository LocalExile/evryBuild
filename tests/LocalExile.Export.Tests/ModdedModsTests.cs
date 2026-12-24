using GameServer.Core.Protocol.Instance;

public sealed class ModdedModsTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("evrybuild-modded-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    ModdedMods Load(string json)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(folder, "modifiers.json"), json);
        return ModdedMods.Load(_root);
    }

    [Fact]
    public void NamesEachValueByItsStat()
    {
        var mods = Load("""{"MyRing":["base_maximum_life","-a_buff_%","fire_damage_+%"]}""");
        Assert.Equal("{modded:MyRing;base_maximum_life=-5;fire_damage_+%=20}", mods.Line("MyRing", [-5, 7, 20]));
        Assert.Equal("{modded:MyRing;base_maximum_life=3}", mods.Line("MyRing", [3]));
        Assert.Equal("{modded:MyRing}", mods.Line("MyRing", []));
    }

    [Fact]
    public void LeavesTheGamesOwnModifiersAlone() => Assert.Null(Load("""{"MyRing":[]}""").Line("IncreasedLife1", [5]));

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    public void AFileThatCannotBeReadChangesNothing(string json) => Assert.Null(Load(json).Line("MyRing", [5]));

    [Fact]
    public void KnowsTheNamesOfModdedAscendancies()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(folder, "modded.json"), """{"format":1,"changed":{"ascendancies":{"Raider":{"name":"Raider"},"None":{"name":""}}}}""");
        Assert.Equal(new Dictionary<string, string> { ["Raider"] = "Raider" }, ModdedMods.Load(_root).Ascendancies);
        File.WriteAllText(Path.Combine(folder, "modded.json"), """{"format":2,"changed":{"ascendancies":{"Raider":{"name":"Raider"}}}}""");
        Assert.Empty(ModdedMods.Load(_root).Ascendancies);
    }

    [Fact]
    public void GivesModifiersTheServersNumbers()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(folder, "modded.json"), """
            {"format":1,"changed":{"modifiers":{
                "Life1":{"hash":7,"name":"Hale","domain":1,"type":1,"level":5,"stats":[["life",200,210]],"group":"Life","weights":[["ring",5]],"tags":["life"]},
                "New":{"hash":9,"name":"Own","domain":1,"type":2,"level":1,"stats":[["armour",1,2]],"group":""},
                "Damaged":{"hash":"x"}}},"removed":{"modifiers":["Gone"]}}
            """);
        File.WriteAllText(Path.Combine(folder, "modifiers.json"), """{"Life1":["-buff","life"]}""");
        var rows = new List<ModCatalog.Mod>
        {
            new(0, "Life1", 7, "Old", 1, 1, 1, [new("buff", 3, 4), new("life", 10, 20)]) { Families = [2] },
            new(1, "Damaged", 8, "Game", 1, 1, 1, [new("life", 1, 2)]),
        };
        var modded = ModdedMods.Load(_root);
        Assert.True(modded.Keeps(rows[0])); Assert.True(modded.Keeps(rows[1]));
        Assert.False(modded.Keeps(rows[0] with { Stats = [new("buff", 3, 4), new("armour", 10, 20)] }));
        Assert.False(modded.Keeps(rows[1] with { Id = "Gone" }));
        Assert.True(modded.Allows(new(ModSection.Explicit, 7, [99, 205])));
        Assert.False(modded.Allows(new(ModSection.Explicit, 7, [99, 15])));
        modded.Apply(rows, new HashSet<string> { "armour" });
        Assert.Equal(["Life1", "Damaged", "New"], rows.Select(r => r.Id));
        Assert.Equal([new("buff", 3, 4), new("life", 200, 210)], rows[0].Stats);
        Assert.Equal((5, "Hale", 2), (rows[0].Level, rows[0].Name, rows[0].Families[0]));
        Assert.Equal("Game", rows[1].Name);
        Assert.Equal((2, (ushort)9), (rows[2].Row, rows[2].Hash));
        Assert.Equal([new("armour", 1, 2, Local: true)], rows[2].Stats);
    }

    ModdedMods Changed(string changed)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(folder, "modded.json"), "{\"format\":1,\"changed\":" + changed + "}");
        return ModdedMods.Load(_root);
    }

    [Theory]
    [InlineData(";")]
    [InlineData("=")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("\n")]
    public void LeavesOutWhatTheTextOfAModifierCannotHold(string mark)
    {
        var mods = Load(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string[]>
        {
            [$"My{mark}Ring"] = ["life"], ["MyRing"] = ["life", $"a{mark}b", "fire_damage_+%"],
        }));
        Assert.Null(mods.Line($"My{mark}Ring", [1]));
        Assert.Equal("{modded:MyRing;life=1;fire_damage_+%=5}", mods.Line("MyRing", [1, 2, 5]));
    }

    [Theory]
    [InlineData("70000")]
    [InlineData("-1")]
    [InlineData("99999999999")]
    public void AModifierWhoseHashNoItemCanHaveIsLeftOut(string hash)
    {
        string Entry(string own) => """{"hash":HASH,"name":"","domain":1,"type":1,"level":1,"group":"","stats":[["life",5]]}""".Replace("HASH", own);
        var modded = Changed("{\"modifiers\":{\"Bad\":" + Entry(hash) + ",\"Good\":" + Entry("65535") + "}}");
        Assert.Equal(["Good"], modded.Modifiers.Keys);
        Assert.Equal((5, 5), modded.Modifiers["Good"].Rolls["life"]);
    }

    [Fact]
    public void ASectionOrANameThatCannotBeReadDoesNotTakeTheOthersAlong()
    {
        var named = Load("""{"Bad":5,"MyRing":["life"]}""");
        Assert.Equal("{modded:MyRing;life=1}", named.Line("MyRing", [1]));
        Assert.Contains("Bad", Assert.Single(named.Unread));
        var modded = Changed("""{"bases":[],"baseLevels":{"B":{"level":3}}}""");
        Assert.Equal(3, modded.BaseLevels["B"]);
        Assert.Contains("bases", modded.Unread[^1]);
    }

    [Fact]
    public void ABaseWithoutANameIsLeftOut()
    {
        var modded = Changed("""{"bases":{"A":{"name":" ","tags":[],"implicits":[]},"B":{"name":"B","tags":[],"implicits":[]}}}""");
        Assert.Equal(["B"], modded.Bases.Keys);
    }

    [Fact]
    public void AUniqueWithADamagedStatDoesNotTakeTheOthersAlong()
    {
        var modded = Changed("""{"uniques":{"A":{"name":"A","base":"Ring","implicits":[],"mods":[{"id":"M","stats":[["life"]]}]},"B":{"name":"B","base":"Ring","implicits":[],"mods":[{"id":"M","stats":[["life",3]]}]}}}""");
        Assert.Equal(3, Assert.Single(modded.Uniques).Tops[("m", "life")]);
    }

    [Fact]
    public void NoFileChangesNothing() => Assert.Null(ModdedMods.Load(Path.Combine(_root, "none")).Line("MyRing", [5]));
}
