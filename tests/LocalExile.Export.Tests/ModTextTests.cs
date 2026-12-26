using System.Text.Json;
using GameServer.Core.Protocol.Instance;

public sealed class ModTextTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("evrybuild-mod-text-").FullName;
    readonly ModCatalog mods;
    static readonly ItemCatalog.BaseType Armour = new(0, "Metadata/Items/Vest", "Plate Vest", 1, 2, 3, 0, ["Base", "Mods", "Armour"], 0);
    static readonly ItemCatalog.BaseType Ring = new(1, "Metadata/Items/Ring", "Iron Ring", 2, 1, 1, 0, ["Base", "Mods"], 0);
    static readonly Item Rare = ItemCatalog.Create(Armour) with { Rarity = ItemRarity.Rare };

    static readonly (string Id, bool Local)[] Stats =
    [
        ("local_armour", true), ("armour", false), ("local_es", true), ("leech", false), ("recovery", false), ("life", false), ("burst_on_hit_%", false), ("max_fortification_+1_per_5", false),
        // Of the game, which shows them for each second, in hundredths, seconds, fifths, and for each second with two decimals.
        ("base_mana_regeneration_rate_per_minute", false), ("life_leech_from_any_damage_permyriad", false), ("adrenaline_on_vaal_skill_use_duration_ms", false),
        ("old_do_not_use_life_leech_from_physical_damage_%", false), ("life_regeneration_rate_per_minute_%", false), ("mana_regeneration_rate_per_minute_%", false),
    ];

    public ModTextTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "tables"));
        File.WriteAllText(Path.Combine(folder, "tables/Stats.json"), JsonSerializer.Serialize(Stats.Select(s => new { s.Id, IsLocal = s.Local })));
        object Row(int row, string id, int generation, int domain, params (int Stat, int Min, int Max)[] stats)
        {
            var values = new Dictionary<string, object?>
            {
                ["Id"] = id, ["HASH16"] = 100 + row, ["Name"] = id, ["Domain"] = domain, ["GenerationType"] = generation, ["Level"] = 1,
                ["Families"] = Array.Empty<int>(), ["SpawnWeight_TagsKeys"] = Array.Empty<int>(), ["SpawnWeight_Values"] = Array.Empty<int>(),
                ["GenerationWeight_TagsKeys"] = Array.Empty<int>(), ["GenerationWeight_Values"] = Array.Empty<int>(), ["IsEssenceOnlyModifier"] = false,
            };
            for (int i = 0; i < stats.Length; i++)
            {
                values[$"StatsKey{i + 1}"] = stats[i].Stat;
                values[$"Stat{i + 1}Min"] = stats[i].Min;
                values[$"Stat{i + 1}Max"] = stats[i].Max;
            }
            values[$"StatsKey{stats.Length + 1}"] = null;
            return values;
        }
        File.WriteAllText(Path.Combine(folder, "tables/Mods.json"), JsonSerializer.Serialize(new[]
        {
            Row(0, "GlobalArmour", 3, 1, (1, 350, 400)),
            Row(1, "LocalArmour", 1, 1, (0, 100, 200)),
            Row(2, "LocalHybrid", 1, 1, (0, 300, 375), (2, 60, 70)),
            Row(3, "Leech", 1, 1, (3, 20, 40)),
            Row(4, "SlowRecovery", 1, 1, (4, -20, -10)),
            Row(5, "UniqueLife", 3, 1, (5, 40, 50)),
            Row(6, "PrefixLife", 1, 1, (5, 40, 50)),
            Row(7, "CrossLife", 1, 1, (5, 1, 1)),
            Row(8, "ManaReservation", 2, 1, (4, -5, -3)),
            Row(9, "SpellSuppression150", 2, 1, (5, 9, 10)),
            Row(10, "FlaskImmunity", 2, 2, (5, 6, 8)),
            Row(11, "FixedLife", 3, 1, (5, 1000, 1000)),
            Row(12, "SoulEater", 3, 1, (10, 20000, 20000)),
            Row(13, "ManaLeech", 3, 1, (9, 60, 60)),
            Row(14, "Named", 3, 1, (5, 1, 1)),
            Row(15, "Radius", 3, 1, (5, 40, 50), (4, 800, 800)),
            Row(16, "Twins", 3, 1, (4, -9, -9), (5, -9, -9)),
            Row(17, "Echo", 3, 1, (5, 7, 7)),
            Row(18, "Pair", 3, 1, (8, 2400, 2400), (5, 7, 7)),
            Row(19, "OldLeech", 3, 1, (11, 10, 10)),
            Row(20, "Burst20", 3, 1, (6, 100, 100)),
            Row(21, "Burst10", 3, 1, (6, 100, 100)),
            Row(22, "Burst1", 3, 1, (6, 100, 100)),
            Row(23, "Presence", 3, 1, (6, 100, 100), (5, 1, 1)),
            Row(24, "Might", 3, 1, (6, 100, 100), (10, 10000, 10000)),
            Row(25, "Zone", 3, 1, (4, 800, 800), (5, 7, 7)),
            Row(26, "Fifth", 3, 1, (4, 100, 100), (5, 7, 7)),
            Row(27, "Fort", 3, 1, (7, 15, 15), (5, 7, 7)),
            Row(28, "Sixty", 3, 1, (8, 320, 320), (5, 7, 7)),
            Row(29, "Rage", 3, 1, (4, 500, 500), (5, 7, 7)),
            Row(30, "Twice", 3, 1, (5, 40, 50), (4, 60, 70)),
            Row(32, "Three", 3, 1, (0, 9, 9), (2, 4, 4), (5, 8, 8)),
            Row(31, "Chance", 3, 1, (6, 100, 100), (5, 7, 7)),
            Row(33, "R10", 3, 1, (4, 10, 10), (5, 7, 7)),
            Row(34, "R60", 3, 1, (4, 60, 60), (5, 7, 7)),
            Row(35, "R100", 3, 1, (4, 100, 100), (5, 7, 7)),
            Row(36, "R1000", 3, 1, (4, 1000, 1000), (5, 7, 7)),
            Row(37, "SlowMana", 3, 1, (8, 20, 20)),
            Row(38, "ManaLoss", 3, 1, (8, -20, -20)),
            Row(39, "PercentLife", 3, 1, (12, 100, 100), (5, 7, 7)),
            Row(40, "Many", 3, 1, (5, 1, 1)),
            Row(42, "ManaRange", 3, 1, (8, 196, 240)),
            // Their texts are the bundled ones.
            Row(44, "BaseManaRegenerationInfluence1_____", 1, 1, (13, 18, 18)),
            Row(45, "OnslaughtWhenHitNewEssence1", 1, 1, (10, 6000, 6000)),
            Row(46, "DelveRingFireLeech1", 1, 1, (9, 20, 20)),
            Row(47, "ConsecratedGroundStationaryInfluenceMaven", 1, 1, (4, 18, 18), (10, 1000, 1000)),
            Row(43, "Focus", 3, 1, (4, 1, 1), (10, 4000, 4000)),
            Row(41, "OnlyPercent", 3, 1, (12, 100, 100)),
        }));
        mods = new ModCatalog(folder);
    }

    public void Dispose() => Directory.Delete(folder, true);

    static readonly ModText Text = new(new Dictionary<string, string[]>
    {
        ["GlobalArmour"] = ["+(350-400) to Armour"],
        ["LocalArmour"] = ["+(100-200) to Armour"],
        ["LocalHybrid"] = ["+(300-375) to Armour", "+(60-70) to maximum Energy Shield"],
        ["Leech"] = ["(0.2-0.4)% of Damage Leeched as Life"],
        ["SlowRecovery"] = ["(10-20)% reduced Recovery"],
        ["UniqueLife"] = ["+(40-50) to Life"],
        ["PrefixLife"] = ["+(40-50) to Life"],
        ["CrossLife"] = ["Grants Level 1 Ward"],
        ["ManaReservation"] = ["(6-10)% increased Mana Reservation Efficiency of Skills"],
        ["SpellSuppression150"] = ["+(13-15)% chance to Suppress Spell Damage"],
        ["SoulEater"] = ["Gain Soul Eater for 20 seconds"],
        ["ManaLeech"] = ["0.6% of Damage Leeched as Mana"],
        ["Radius"] = ["(40-50)% of Passives in Radius"],
        ["Twins"] = ["Nearby Enemies have -9% to Resistance"],
        ["Echo"] = ["Supported by Level 3 Echo"],
        ["Pair"] = ["Recover 40, Level 3 Pair"],
        ["Zone"] = ["Radius of 40, Level 3 Zone"],
        ["Fifth"] = ["Cast Level 20 Fifth, with 3 Uses"],
        ["Fort"] = ["+3 to Fortification, with 2 Uses"],
        ["Sixty"] = ["Regenerate 5.3 Mana, with 3 Uses"],
        ["Rage"] = ["Gain 1 Rage, with 3 Uses"],
        ["Three"] = ["+9 to Armour", "+4 to maximum Energy Shield", "+8 to Life"],
        ["Chance"] = ["Explode for 10%, with 3 Uses"],
        ["R10"] = ["Gain 1 Ten, with 3 Uses"],
        ["R60"] = ["Gain 1 Sixty, with 3 Uses"],
        ["R100"] = ["Gain 1 Hundred, with 3 Uses"],
        ["R1000"] = ["Gain 1 Thousand, with 3 Uses"],
        ["SlowMana"] = ["Regenerate 0.3 slow Mana"],
        ["ManaLoss"] = ["Lose 0.3 Mana"],
        ["PercentLife"] = ["Regenerate 1.67% of Life, with 3 Uses"],
        ["ManaRange"] = ["Regenerate (3.3-4) ranged Mana"],
        ["Focus"] = ["Shock for 4 seconds on Focus"],
        ["OnlyPercent"] = ["Regenerate 1.67% of slow Life"],
        ["Many"] = [.. Enumerable.Repeat("+1 to Many", 20)],
        ["Twice"] = ["+(40-50) to Both", "+(60-70) to Both"],
        ["OldLeech"] = ["2% of Old Damage Leeched"],
        ["Burst20"] = ["Cast Level 20 Burst on Hit"],
        ["Burst10"] = ["Enemies Explode, dealing 10% of their Life"],
        ["Presence"] = ["Intimidate Enemies for 4 seconds on Hit"],
        ["Might"] = ["Gain Might for 10 seconds on Hit"],
        ["Burst1"] = ["Trigger a Burst, with a 1 second Cooldown"],
        ["Named"] = ["With 40 Intelligence, 5 Spectres follow"],
        ["FixedLife"] = ["+1000 to total Life"],
        ["FlaskImmunity"] = ["Grants Immunity to Bleeding for (6-8) seconds if used while Bleeding", "Grants Immunity to Corrupted Blood for (6-8) seconds if used while affected by Corrupted Blood"],
    });

    IReadOnlyList<ModText.Found> Resolve(ItemCatalog.BaseType type, Item item, params string[] lines) =>
        Text.Resolve([.. lines.Select(l => new ModText.Line(ModSection.Explicit, l))], type, item, mods);

    string Id(ModText.Found found) => mods.ByHash(found.Mod.Hash)!.Id;

    [Fact]
    public void Two_lines_become_one_hybrid_modifier_with_a_value_per_stat()
    {
        var found = Assert.Single(Resolve(Armour, Rare, "+320 to Armour", "+65 to maximum Energy Shield"));
        Assert.Equal("LocalHybrid", Id(found));
        Assert.Equal([320, 65], found.Mod.Values);
        Assert.Equal([0, 1], found.Lines);
    }

    [Theory]
    [InlineData("Gain Soul Eater for 30 seconds", 30000)]
    [InlineData("Gain Soul Eater for 20 seconds", 20000)]
    [InlineData("0.3% of Damage Leeched as Mana", 30)]
    public void A_fixed_number_in_other_units_is_kept(string line, int value)
    {
        var found = Assert.Single(Resolve(Ring, Rare, line));
        Assert.Equal([value], found.Mod.Values);
        Assert.False(found.Lost);
    }

    [Theory]
    [InlineData("[\"recovery\",1200]", 1200, false)]
    [InlineData("[\"recovery\",1000,1500]", 1500, true)]
    [InlineData("[\"recovery\",800]", 800, false)]
    public void What_the_text_does_not_say_is_the_servers(string stat, int value, bool rolls)
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(data, "modded.json"),
            """{"format":1,"changed":{"modifiers":{"Radius":{"hash":115,"name":"","domain":1,"type":3,"level":1,"group":"","stats":[["life",40,50],STAT]}}}}""".Replace("STAT", stat));
        var found = Assert.Single(Resolve(Ring, Rare, "45% of Passives in Radius"));
        Assert.Equal([45, 800], found.Mod.Values);
        var own = new ItemCatalog(folder, ModdedMods.Load(folder)).WithServerValues(found, out bool rolled, out bool unshown);
        Assert.Equal([45, value], own.Mod.Values);
        Assert.False(unshown);
        Assert.Equal(rolls, rolled);
    }

    [Theory]
    [InlineData("SoulEater", 112, "[\"adrenaline_on_vaal_skill_use_duration_ms\",30000]", "Gain Soul Eater for 20 seconds", new[] { 20000 }, false)]
    [InlineData("Might", 124, "[\"burst_on_hit_%\",100],[\"adrenaline_on_vaal_skill_use_duration_ms\",20000]", "Gain Might for 20 seconds on Hit", new[] { 100, 20000 }, false)]
    // Next to a chance the text doesn't show, a changed number isn't of the flag that is left.
    [InlineData("Presence", 123, "[\"burst_on_hit_%\",100],[\"life\",1]", "Intimidate Enemies for 8 seconds on Hit", new[] { 100, 1 }, false)]
    [InlineData("SoulEater", 112, "[\"adrenaline_on_vaal_skill_use_duration_ms\",30000]", "Gain Soul Eater for 30 seconds", new[] { 30000 }, false)]
    [InlineData("Twins", 116, "[\"recovery\",-13],[\"life\",-13]", "Nearby Enemies have -9% to Resistance", new[] { -9, -9 }, false)]
    [InlineData("Twins", 116, "[\"recovery\",-13],[\"life\",-13]", "Nearby Enemies have -13% to Resistance", new[] { -13, -13 }, false)]
    [InlineData("Echo", 117, "[\"life\",9]", "Supported by Level 3 Echo", new[] { 9 }, true)]
    // A hundred that the text does show, in its own unit.
    [InlineData("OnlyPercent", 141, "[\"life_regeneration_rate_per_minute_%\",200]", "Regenerate 1.67% of slow Life", new[] { 100 }, false)]
    // A number that would be the chance in fifths, tenths or hundredths.
    [InlineData("Burst20", 120, "[\"burst_on_hit_%\",50]", "Cast Level 20 Burst on Hit", new[] { 50 }, true)]
    [InlineData("Burst10", 121, "[\"burst_on_hit_%\",50]", "Enemies Explode, dealing 10% of their Life", new[] { 50 }, true)]
    [InlineData("Burst1", 122, "[\"burst_on_hit_%\",50]", "Trigger a Burst, with a 1 second Cooldown", new[] { 50 }, true)]
    public void A_text_from_before_the_servers_change_keeps_its_value_or_is_told(string id, int hash, string stats, string line, int[] values, bool told)
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(data, "modded.json"),
            """{"format":1,"changed":{"modifiers":{"ID":{"hash":HASH,"name":"","domain":1,"type":3,"level":1,"group":"","stats":[STATS]}}}}"""
                .Replace("ID", id).Replace("HASH", hash.ToString()).Replace("STATS", stats));
        var own = new ItemCatalog(folder, ModdedMods.Load(folder)).WithServerValues(Assert.Single(Resolve(Ring, Rare, line)), out _, out bool unshown);
        Assert.Equal(values, own.Mod.Values);
        Assert.Equal(told, unshown);
    }

    ModText.Found OnTheServer(string id, int hash, string stats, string line)
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(data, "modded.json"),
            """{"format":1,"changed":{"modifiers":{"ID":{"hash":HASH,"name":"","domain":1,"type":3,"level":1,"group":"","stats":[STATS]}}}}"""
                .Replace("ID", id).Replace("HASH", hash.ToString()).Replace("STATS", stats));
        return new ItemCatalog(folder, ModdedMods.Load(folder)).WithServerValues(Assert.Single(Resolve(Ring, Rare, line)), out _, out _);
    }

    [Theory]
    [InlineData("Recover 40, Level 5 Pair", true)] // of another number than what the server changed
    [InlineData("Recover 50, Level 3 Pair", false)] // 3000 for 2400
    [InlineData("Recover 50, Level 5 Pair", true)]
    public void A_number_the_servers_value_does_not_explain_stays_lost(string line, bool lost)
    {
        var own = OnTheServer("Pair", 118, "[\"base_mana_regeneration_rate_per_minute\",3000],[\"life\",7]", line);
        Assert.Equal([3000, 7], own.Mod.Values);
        Assert.Equal(lost, own.Lost);
    }

    [Theory]
    [InlineData("Zone", 125, "[\"recovery\",1000]", "Radius of 50, Level 3 Zone", true)] // twentieths are no unit
    [InlineData("Fifth", 126, "[\"recovery\",75]", "Cast Level 15 Fifth, with 3 Uses", true)] // 20 is a fifth of 100 by chance
    [InlineData("Rage", 129, "[\"recovery\",1000]", "Gain 2 Rage, with 3 Uses", true)] // as 1 is of 500
    [InlineData("R10", 133, "[\"recovery\",20]", "Gain 2 Ten, with 3 Uses", true)]
    [InlineData("R60", 134, "[\"recovery\",120]", "Gain 2 Sixty, with 3 Uses", true)]
    [InlineData("R100", 135, "[\"recovery\",200]", "Gain 2 Hundred, with 3 Uses", true)]
    [InlineData("R1000", 136, "[\"recovery\",2000]", "Gain 2 Thousand, with 3 Uses", true)]
    [InlineData("PercentLife", 139, "[\"life_regeneration_rate_per_minute_%\",200]", "Regenerate 3.33% of Life, with 3 Uses", false)] // 100, but a unit of its own
    [InlineData("Chance", 131, "[\"burst_on_hit_%\",50]", "Explode for 5%, with 3 Uses", true)] // a chance the text doesn't show
    [InlineData("Fort", 127, "[\"max_fortification_+1_per_5\",20]", "+4 to Fortification, with 2 Uses", false)]
    [InlineData("Sixty", 128, "[\"base_mana_regeneration_rate_per_minute\",640]", "Regenerate 10.7 Mana, with 3 Uses", false)]
    [InlineData("Sixty", 128, "[\"base_mana_regeneration_rate_per_minute\",640]", "Regenerate 9.7 Mana, with 3 Uses", true)]
    public void Only_a_unit_the_game_shows_a_stat_in_explains_a_number(string id, int hash, string stat, string line, bool lost) =>
        Assert.Equal(lost, OnTheServer(id, hash, stat + ",[\"life\",7]", line).Lost);

    [Fact]
    public void Each_choice_of_lines_is_read_once_and_not_without_end()
    {
        ModText.Line[] Lines(int count) => [.. Enumerable.Range(0, count).SelectMany(i => new[] { $"+{300 + i} to Armour", $"+{i} to maximum Energy Shield" })
            .Select(l => new ModText.Line(ModSection.Explicit, l))];
        var hybrid = Text.Readings(mods.ById("LocalHybrid")!, ModSection.Explicit, Lines(20)).Select(r => (r.Values[0], r.Values[1])).ToArray();
        Assert.Equal(400, hybrid.Length);
        Assert.Equal(400, hybrid.Distinct().Count());
        Assert.Equal(1000, Text.Readings(mods.ById("LocalHybrid")!, ModSection.Explicit, Lines(500)).Count());
        ModText.Line[] both = [.. new[] { 41, 62, 43 }.Select(n => new ModText.Line(ModSection.Explicit, $"+{n} to Both"))];
        Assert.Equal([(0, 1), (0, 2), (1, 0), (1, 2), (2, 0), (2, 1)], Text.Readings(mods.ById("Twice")!, ModSection.Explicit, both).Select(r => (r.Lines[0], r.Lines[1])));
        Assert.Empty(Text.Readings(mods.ById("LocalHybrid")!, ModSection.Implicit, Lines(1)));
        // Too few lines for one of the texts: the choices for the others are not gone through.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(Text.Readings(mods.ById("Three")!, ModSection.Explicit, Lines(40000)));
        Assert.Empty(Text.Readings(mods.ById("Twice")!, ModSection.Explicit, both[..1]));
        // Or as many as there are texts, all of one wording.
        foreach (int count in new[] { 19, 20, 21, 40 })
            Assert.Equal(count < 20 ? 0 : 1000, Text.Readings(mods.ById("Many")!, ModSection.Explicit,
                [.. Enumerable.Range(0, count).Select(i => new ModText.Line(ModSection.Explicit, $"+{i} to Many"))]).Count());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void Lines_of_one_wording_are_also_read_in_the_other_order()
    {
        ModText.Line[] swapped = [new(ModSection.Explicit, "+65 to Both"), new(ModSection.Explicit, "+45 to Both")];
        Assert.Contains(Text.Readings(mods.ById("Twice")!, ModSection.Explicit, swapped), r => r.Values.SequenceEqual([45, 65]));
    }

    [Theory]
    [InlineData("SlowMana", "Regenerate 3.3 slow Mana", 200)]
    [InlineData("SlowMana", "Regenerate 166.7 slow Mana", 10000)]
    [InlineData("ManaLoss", "Lose 3.3 Mana", -200)]
    [InlineData("SlowMana", "Regenerate 0.3 slow Mana", 18)] // looks the same as the game's 20
    [InlineData("ManaRange", "Regenerate 8 ranged Mana", 480)]
    [InlineData("ManaRange", "Regenerate 0.5 ranged Mana", 30)]
    [InlineData("ManaRange", "Regenerate 3.5 ranged Mana", 210)]
    [InlineData("SoulEater", "Gain Soul Eater for 30 seconds", 30000)]
    [InlineData("ManaLeech", "0.6% of Damage Leeched as Mana", 60)]
    public void A_small_number_that_is_rounded_still_fits_a_large_change(string id, string line, int value)
    {
        var text = Assert.Single(Text.Readings(mods.ById(id)!, ModSection.Explicit, [new(ModSection.Explicit, line)]));
        Assert.Empty(text.Untold);
        Assert.InRange(value, text.Values[0] - text.Precision[0], text.Values[0] + text.Precision[0]);
        Assert.InRange(text.Precision[0], 0, 101);
    }

    [Theory]
    [InlineData("life_leech_from_any_damage_permyriad", 60, 0.6, true)]
    [InlineData("life_leech_from_any_damage_permyriad", 61, 0.6, false)]
    [InlineData("life_leech_from_any_damage_permyriad", -61, 0.61, true)]
    [InlineData("base_mana_regeneration_rate_per_minute", 18, 0.3, true)]
    [InlineData("base_mana_regeneration_rate_per_minute", 20, 0.3, true)]
    [InlineData("base_mana_regeneration_rate_per_minute", 21, 0.3, false)] // 0.35 is shown as 0.4
    [InlineData("base_mana_regeneration_rate_per_minute", 315, 5.3, true)]
    [InlineData("base_mana_regeneration_rate_per_minute", 321, 5.3, false)]
    [InlineData("adrenaline_on_vaal_skill_use_duration_ms", 6822, 6.82, true)] // as on a crafted item
    [InlineData("adrenaline_on_vaal_skill_use_duration_ms", 6822, 6.822, true)]
    [InlineData("adrenaline_on_vaal_skill_use_duration_ms", 20050, 20, false)]
    [InlineData("life", 40, 4, false)]
    public void Only_the_number_that_is_shown_for_a_value_is_its_own(string stat, int value, double number, bool shows) =>
        Assert.Equal(shows, ModText.Shows(stat, value, number));

    [Theory]
    [InlineData("BaseManaRegenerationInfluence1_____", "21", 21, "0.4", true)]
    [InlineData("BaseManaRegenerationInfluence1_____", "27,45", 36, "0.7", true)] // rounded twice
    [InlineData("BaseManaRegenerationInfluence1_____", "24", 24, "0.3", false)]
    [InlineData("BaseManaRegenerationInfluence1_____", "18,27", 25, "0.5", true)] // a roll: 0.45 of 0.3 to 0.5
    [InlineData("BaseManaRegenerationInfluence1_____", "9,18", 14, "0.3", true)]
    [InlineData("DelveRingFireLeech1", "10,30", 11, "0.2", false)] // a roll, and still the game's text
    [InlineData("DelveRingFireLeech1", "10,30", 11, "0.11", true)]
    [InlineData("OnslaughtWhenHitNewEssence1", "4000,8000", 5333, "5.3", true)]
    [InlineData("OnslaughtWhenHitNewEssence1", "6822", 6822, "6.82", true)]
    [InlineData("OnslaughtWhenHitNewEssence1", "6822", 6822, "6", false)]
    [InlineData("DelveRingFireLeech1", "25", 25, "0.25", true)]
    [InlineData("DelveRingFireLeech1", "25", 25, "0.2", false)] // still the game's
    public void An_affix_shows_the_servers_value_or_not(string id, string stat, int value, string number, bool shows)
    {
        using var bundled = typeof(ModText).Assembly.GetManifestResourceStream("mod-text.json")!;
        string text = JsonSerializer.Deserialize<Dictionary<string, string[]>>(bundled)![id].Single();
        Assert.Equal(shows, ShowsAffix(id, stat, value, new System.Text.RegularExpressions.Regex(@"\d+(\.\d+)?").Replace(text, number, 1)));
    }

    [Theory]
    [InlineData("Effects of Consecrated Ground you create Linger for 2 seconds", true)] // the game's is "1 second"
    [InlineData("Effects of Consecrated Ground you create Linger for 3 seconds", false)]
    public void An_affix_whose_wording_changes_with_its_number_shows_it(string line, bool shows) =>
        Assert.Equal(shows, ShowsAffix("ConsecratedGroundStationaryInfluenceMaven", "2000", 2000, line, 18));

    bool ShowsAffix(string id, string stat, int value, string line, params int[] first)
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        var game = mods.ById(id)!;
        File.WriteAllText(Path.Combine(data, "modded.json"),
            """{"format":1,"changed":{"modifiers":{"ID":{"hash":HASH,"name":"","domain":1,"type":1,"level":1,"group":"","stats":[FIRST["STAT",VALUE]]}}}}"""
                .Replace("ID", id).Replace("HASH", game.Hash.ToString()).Replace("STAT", game.Stats[^1].Id)
                .Replace("FIRST", string.Concat(first.Select((v, i) => $"[\"{game.Stats[i].Id}\",{v}],"))).Replace("VALUE", stat));
        ItemMod[] affixes = [new(ModSection.Explicit, game.Hash, [.. first, value])];
        return PathOfBuildingItems.Shows([new(ModSection.Explicit, line)], id, [.. first, value], affixes, new ItemCatalog(folder, ModdedMods.Load(folder)));
    }

    [Fact]
    public void A_number_in_the_units_of_one_of_several_stats_is_of_that_one()
    {
        var found = Assert.Single(Resolve(Ring, Rare, "Shock for 8 seconds on Focus"));
        Assert.Equal([1, 8000], found.Mod.Values);
        Assert.False(found.Lost);
        var text = Assert.Single(Text.Readings(mods.ById("Focus")!, ModSection.Explicit, [new(ModSection.Explicit, "Shock for 4 seconds on Focus")]));
        Assert.Equal([null, 4.0], text.Shown);
    }

    [Theory]
    [InlineData("rallying_cry_buff_effect_1%_per_5_stat_value", 50, 10, 5)]
    [InlineData("max_fortification_while_affected_by_glorious_madness_+1_per_4", 60, 15, 4)]
    [InlineData("life_and_energy_shield_degeneration_permyriad_per_minute_per_minion", 3000, 0.5, 6000)]
    [InlineData("life_regeneration_rate_per_minute_%", 56, 0.93, 60)]
    [InlineData("projectiles_pierce_1_additional_target_per_10_stat_value", 25, 2, 10)] // the rest is cut off
    [InlineData("projectiles_pierce_1_additional_target_per_10_stat_value", 25, 4, null)]
    [InlineData("local_maximum_added_lightning_damage", 30, 3, null)] // Adds 3 to 30 Lightning Damage
    [InlineData("chance_to_intimidate_on_hit_%", 40, 4, null)]
    public void The_units_are_the_games(string stat, int saved, double shown, int? unit) =>
        Assert.Equal((double?)unit, ModText.Unit(new(stat, saved, saved), shown)?.Per);

    [Theory]
    [InlineData("[\"life\",7]")]
    [InlineData("[\"life\",9]")]
    public void A_modifier_has_the_number_it_has_on_the_server(string stats) =>
        Assert.Equal((ushort)200, OnTheServer("Echo", 200, stats, "Supported by Level 3 Echo").Mod.Hash);

    [Fact]
    public void A_number_too_large_to_save_is_not_taken()
    {
        var found = Assert.Single(Resolve(Ring, Rare, "Gain Soul Eater for 99999999999 seconds"));
        Assert.Equal([20000], found.Mod.Values);
        Assert.True(found.Lost);
        Assert.Empty(Resolve(Ring, Rare, "+99999999999 to Life"));
        Assert.Empty(Resolve(Ring, Rare, "99999999999% of Damage Leeched as Life"));
    }

    [Fact]
    public void The_games_number_in_fifths_is_read()
    {
        var found = Assert.Single(Resolve(Ring, Rare, "2% of Old Damage Leeched"));
        Assert.Equal([10], found.Mod.Values);
        Assert.Empty(found.Untold);
    }

    [Theory]
    [InlineData(106)] // the explicit modifier itself
    [InlineData(105)] // read as the implicit one, in an explicit line
    [InlineData(111)] // neither
    public void An_implicit_does_not_take_the_roll_of_an_explicit_modifier(int hash)
    {
        var parsed = Rare with { Rarity = ItemRarity.Unique, Mods = [new(ModSection.Explicit, (ushort)hash, [44])] };
        var item = ItemSend.Completed(parsed, Ring, new("Fixture", Ring.Id, ["PrefixLife"], Implicits: ["UniqueLife"]), mods, []);
        Assert.Equal([(105, 50), (106, 44)], item.Mods.Select(m => ((int)m.Hash, m.Values[0])));
    }

    [Theory]
    [InlineData("With 50 Intelligence, 6 Spectres follow")]
    [InlineData("With 50 Intelligence, 5 Spectres follow")]
    public void Numbers_that_say_nothing_about_the_stats_are_lost_and_said_to_be(string line)
    {
        var found = Assert.Single(Resolve(Ring, Rare, line));
        Assert.Equal([1], found.Mod.Values);
        Assert.True(found.Lost);
    }

    [Fact]
    public void A_uniques_own_modifiers_come_before_a_hybrid_of_the_same_lines()
    {
        var found = Text.Resolve([new(ModSection.Explicit, "+900 to Armour"), new(ModSection.Explicit, "+65 to maximum Energy Shield")], Armour,
            Rare with { Rarity = ItemRarity.Unique }, mods, own: new HashSet<(ModSection, string)> { (ModSection.Explicit, "localarmour") });
        Assert.Equal("LocalArmour", Id(Assert.Single(found)));
    }

    [Fact]
    public void A_unique_on_another_base_has_the_modifiers_of_its_only_variant()
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(data, "modded.json"), """
            {"format":1,"changed":{"uniques":{"Moved":{"name":"Moved","base":"Elsewhere","implicits":[{"id":"Leech","stats":[]}],"mods":[{"id":"UniqueLife","stats":[["life",80,90]]}],
                "variants":[{"name":"","base":"BASE","mods":[{"id":"CrossLife","stats":[]}],"implicits":[{"id":"RingLife","stats":[["life",25]]}]}]}}}}
            """.Replace("BASE", Ring.Name));
        var modded = ModdedMods.Load(folder)!;
        var unique = modded.Apply(null, "moved", Ring)!;
        Assert.Equal(["UniqueLife", "CrossLife"], unique.Mods);
        Assert.Equal(["RingLife"], unique.Implicits!);
        Assert.Equal((90, 25), (unique.Tops![("uniquelife", "life")], unique.Tops![("RingLife", "life")]));
        Assert.Null(modded.Apply(null, "Moved", Armour));
    }

    [Fact]
    public void A_catalysed_value_stays_on_the_local_modifier_instead_of_an_in_range_global_one()
    {
        var found = Assert.Single(Resolve(Armour, Rare, "+397 to Armour"));
        Assert.True(mods.ByHash(found.Mod.Hash)!.Stats.All(s => s.Local), Id(found));
        Assert.True(found.OutsideRoll);
        Assert.Equal([397], found.Mod.Values);
    }

    [Fact]
    public void A_modifier_that_does_something_else_on_the_server_is_not_used()
    {
        string data = Directory.CreateDirectory(Path.Combine(folder, "mods", "evrybuildsync")).FullName;
        File.WriteAllText(Path.Combine(data, "modded.json"), """
            {"format":1,"changed":{"modifiers":{"PrefixLife":{"hash":106,"name":"","domain":1,"type":1,"level":1,"group":"","stats":[["armour",40,50]]}}}}
            """);
        IReadOnlyList<ModText.Found> With(ModdedMods? modded) =>
            Text.Resolve([new(ModSection.Explicit, "+45 to Life")], Ring, Rare, mods, modded);
        Assert.Equal("PrefixLife", Id(Assert.Single(With(null))));
        Assert.DoesNotContain(With(ModdedMods.Load(folder)), found => Id(found) == "PrefixLife");
    }

    [Fact]
    public void A_fixed_number_that_was_raised_is_kept()
    {
        var found = Assert.Single(Resolve(Armour, Rare with { Rarity = ItemRarity.Unique }, "+1234 to total Life"));
        Assert.Equal([1234], found.Mod.Values);
        Assert.True(found.OutsideRoll);
    }

    [Fact]
    public void Armour_on_a_ring_is_the_global_stat()
    {
        var ring = ItemCatalog.Create(Ring) with { Rarity = ItemRarity.Unique };
        Assert.Equal("GlobalArmour", Id(Assert.Single(Resolve(Ring, ring, "+380 to Armour"))));
    }

    [Fact]
    public void A_number_shown_in_other_units_is_converted_to_the_stats_range()
    {
        Assert.Equal([30], Assert.Single(Resolve(Ring, Rare, "0.3% of Damage Leeched as Life")).Mod.Values);
    }

    [Fact]
    public void Reduced_text_is_a_negative_stat()
    {
        Assert.Equal([-15], Assert.Single(Resolve(Ring, Rare, "15% reduced Recovery")).Mod.Values);
    }

    [Fact]
    public void A_rare_line_prefers_a_prefix_over_a_unique_modifier_with_the_same_text()
    {
        Assert.Equal("PrefixLife", Id(Assert.Single(Resolve(Ring, Rare, "+45 to Life"))));
    }

    [Fact]
    public void Capitals_do_not_matter()
    {
        Assert.Single(Resolve(Ring, Rare, "15% REDUCED recovery"));
    }

    [Fact]
    public void Each_line_is_used_once_and_unknown_wording_is_left_out()
    {
        var found = Resolve(Ring, Rare, "+45 to Life", "Something new");
        Assert.Equal([0], Assert.Single(found).Lines);
    }

    [Fact]
    public void A_modifier_missing_from_this_client_is_not_used()
    {
        var text = new ModText(new Dictionary<string, string[]> { ["NotInMods"] = ["+(1-2) to Life"] });
        Assert.Empty(text.Resolve([new(ModSection.Explicit, "+1 to Life")], Ring, Rare, mods));
    }

    IReadOnlyList<string>? Render(string id, params int[] values) => Text.Render(mods.ById(id)!, values);

    [Fact]
    public void Rendering_writes_each_rolled_value_into_its_line()
    {
        Assert.Equal(["+320 to Armour", "+65 to maximum Energy Shield"], Render("LocalHybrid", 320, 65));
    }

    [Fact]
    public void Rendering_converts_a_stat_to_the_units_the_line_shows()
    {
        Assert.Equal(["0.3% of Damage Leeched as Life"], Render("Leech", 30));
    }

    [Fact]
    public void Rendering_a_negative_stat_uses_the_reduced_wording()
    {
        Assert.Equal(["15% reduced Recovery"], Render("SlowRecovery", -15));
    }

    [Fact]
    public void Rendering_keeps_a_value_outside_the_roll_range()
    {
        Assert.Equal(["+397 to Armour"], Render("LocalArmour", 397));
    }

    [Fact]
    public void Rendering_keeps_the_saved_value_when_pobs_roll_bounds_differ_from_this_clients()
    {
        var text = new ModText(new Dictionary<string, string[]> { ["LocalArmour"] = ["+(100-150) to Armour"], ["Leech"] = ["(0.25-0.5)% of Damage Leeched as Life"] });
        Assert.Equal(["+180 to Armour"], text.Render(mods.ById("LocalArmour")!, [180]));
        Assert.Equal(["0.38% of Damage Leeched as Life"], text.Render(mods.ById("Leech")!, [30]));
    }

    [Fact]
    public void Rendering_a_line_without_numbers_keeps_its_text()
    {
        Assert.Equal(["Grants Level 1 Ward"], Render("CrossLife", 1));
    }

    [Fact]
    public void Rendering_drops_a_line_whose_values_are_all_zero()
    {
        Assert.Equal(["+65 to maximum Energy Shield"], Render("LocalHybrid", 0, 65));
    }

    [Fact]
    public void Rendering_a_modifier_without_text_gives_nothing()
    {
        var text = new ModText(new Dictionary<string, string[]>());
        Assert.Null(text.Render(mods.ById("LocalArmour")!, [150]));
    }

    [Fact]
    public void Rendered_lines_resolve_back_to_the_same_modifier_and_values()
    {
        var lines = Render("LocalHybrid", 333, 61)!;
        var found = Assert.Single(Resolve(Armour, Rare, [.. lines]));
        Assert.Equal("LocalHybrid", Id(found));
        Assert.Equal([333, 61], found.Mod.Values);
    }

    [Fact]
    public void Rendering_scales_negative_and_truncated_unit_stats_and_fills_repeated_tokens()
    {
        Assert.Equal(["10% increased Mana Reservation Efficiency of Skills"], Render("ManaReservation", -5));
        Assert.Equal(["6% increased Mana Reservation Efficiency of Skills"], Render("ManaReservation", -3));
        Assert.Equal(["+15% chance to Suppress Spell Damage"], Render("SpellSuppression150", 10));
        Assert.Equal(["+13% chance to Suppress Spell Damage"], Render("SpellSuppression150", 9));
        Assert.Equal([
            "Grants Immunity to Bleeding for 7 seconds if used while Bleeding",
            "Grants Immunity to Corrupted Blood for 7 seconds if used while affected by Corrupted Blood",
        ], Render("FlaskImmunity", 7));
    }

    [Fact]
    public void The_bundled_index_loads_with_hybrids_intact()
    {
        var text = ModText.Embedded;
        Assert.Equal("# to armour", ModText.Wording("+(5-9) to Armour"));
        Assert.Equal(ModText.Wording("+397 to Armour"), ModText.Wording("+(5-9) to Armour"));
        Assert.NotNull(text);
    }
}
