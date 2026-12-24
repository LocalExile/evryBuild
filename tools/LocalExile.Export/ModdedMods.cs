using System.Globalization;
using System.Text.Json;

/// <summary>
/// What mods of the server added or changed, as the server mod evryBuild Sync leaves it in <c>data/mods/evrybuildsync</c>:
/// in <c>modifiers.json</c> each modifier's Mods.dat Id with the stat of every value, in <c>modded.json</c> the ascendancies,
/// modifiers and base items. Neither PoB's texts nor client.db have them: an import hands on a modifier's stats, which
/// evryBuild words, and an export takes the server's numbers instead of the game's.
/// </summary>
sealed class ModdedMods
{
    const long MaxSize = 64 * 1024 * 1024;

    readonly Dictionary<string, string[]> _stats = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What to tell the player when the changes are there and can't be read.</summary>
    public string[] Unread { get; private set; } = [];

    /// <summary>The names of new and changed ascendancies by their Ascendancy.dat Id.</summary>
    public Dictionary<string, string> Ascendancies { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Values is every stat of the modifier in the order an item saves them, "-" before those without a range here.</summary>
    public sealed record Modifier(ushort Hash, string Name, int Domain, int GenerationType, int Level, IReadOnlyList<string> Values,
        IReadOnlyDictionary<string, (int Min, int Max)> Rolls, string Group, IReadOnlyList<(string, int)> Weights,
        IReadOnlyList<(string, int)> Multipliers, IReadOnlySet<string> Tags, bool Named);

    public sealed record BaseItem(string Name, IReadOnlySet<string> Tags, IReadOnlyList<string> Implicits, ItemCatalog.BaseDefences? Defences);

    public Dictionary<string, Modifier> Modifiers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, BaseItem> Bases { get; } = new(StringComparer.Ordinal);

    /// <summary>The names of new and changed passives by their PassiveSkillGraphId.</summary>
    public Dictionary<int, string> Passives { get; } = [];
    public Dictionary<string, int> BaseLevels { get; } = new(StringComparer.Ordinal);

    /// <summary>A changed unique with the modifiers every one of them has, and the highest value of each of their stats.</summary>
    public sealed record Unique(string Name, string Base, string[] Implicits, string[] Mods, bool Corrupted, IReadOnlyDictionary<(string Mod, string Stat), int> Tops,
        IReadOnlyList<Variant> Variants, bool Choices);

    /// <summary>An item is always one of a unique's variants. The only one is how the server moves a unique to another base.
    /// Without implicits of its own it has the unique's.</summary>
    public sealed record Variant(string Base, string[] Mods, string[]? Implicits);

    // ModCatalog finds a modifier in any case.
    static readonly IEqualityComparer<(string Mod, string Stat)> TopKeys = EqualityComparer<(string Mod, string Stat)>.Create(
        (a, b) => a.Mod.Equals(b.Mod, StringComparison.OrdinalIgnoreCase) && a.Stat == b.Stat,
        key => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Mod), key.Stat));

    public List<Unique> Uniques { get; } = [];

    /// <summary>What the server makes of a unique: its own modifiers in place of those in the catalogue it changed.</summary>
    public ItemSend.UniqueDefinition? Apply(ItemSend.UniqueDefinition? stored, string name, ItemCatalog.BaseType type)
    {
        if (Changed(name, type) is not { } own) return stored;
        return (stored ?? new(own.Name, type.Id, [])) with
        {
            Mods = own.Variants.Count == 1 ? [.. own.Mods, .. own.Variants[0].Mods] : own.Mods, Corrupted = own.Corrupted, Tops = own.Tops,
            Implicits = own.Variants.FirstOrDefault(v => v.Base == type.Name && v.Implicits is not null)?.Implicits ?? own.Implicits,
        };
    }

    /// <summary>A Foulborn unique is its ordinary one with other modifiers.</summary>
    public Unique? Changed(string name, ItemCatalog.BaseType type) => Uniques.FirstOrDefault(u =>
        u.Name.Equals(name.StartsWith("Foulborn ", StringComparison.Ordinal) ? name["Foulborn ".Length..] : name, StringComparison.OrdinalIgnoreCase) && (u.Base == type.Name || u.Variants.Any(v => v.Base == type.Name)));

    /// <summary>The game's modifiers the server doesn't have.</summary>
    public HashSet<string> Removed { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether one of the game's modifiers still does the same on the server, whatever its numbers.</summary>
    public bool Keeps(ModCatalog.Mod game) => !Removed.Contains(game.Id) &&
        (!Modifiers.TryGetValue(game.Id, out var own) || own.Values.Select(v => v.TrimStart('-')).SequenceEqual(game.Stats.Select(s => s.Id)));

    /// <summary>Whether these are values the server rolls for a modifier it changed.</summary>
    public bool Allows(GameServer.Core.Protocol.Instance.ItemMod mod) => Modifiers.Values.Any(own => own.Hash == mod.Hash && own.Values.Count == mod.Values.Count
        && own.Values.Zip(mod.Values).All(v => !own.Rolls.TryGetValue(v.First, out var roll) || v.Second >= Math.Min(roll.Min, roll.Max) && v.Second <= Math.Max(roll.Min, roll.Max)));

    /// <summary>Whether items can differ from the game's own.</summary>
    public bool ChangesItems => Modifiers.Count > 0 || Removed.Count > 0 || Bases.Count > 0 || BaseLevels.Count > 0 || Uniques.Count > 0 || _levels;

    bool _levels; // of uniques, which only their texts have

    /// <summary>Always the server's own file. evryBuild's EVRYBUILD_MODDED is for the planner alone: the character is that server's.</summary>
    public static ModdedMods Load(string folder)
    {
        var modded = new ModdedMods();
        Read(folder, "modifiers.json", root =>
        {
            foreach (var mod in root.EnumerateObject())
                try { modded._stats[mod.Name] = [.. mod.Value.EnumerateArray().Select(s => s.GetString() ?? "")]; }
                catch (Exception e) when (Unreadable(e)) { modded.Unread = [.. modded.Unread, $"The names of the server's modifier {mod.Name} could not be read."]; }
        }, () => modded.Unread = [.. modded.Unread, "The names of the server's modifiers could not be read from mods/evrybuildsync/modifiers.json: an import can leave some out, and Export and Send can lack values."]);
        Read(folder, "modded.json", root =>
        {
            int format = root.GetProperty("format").GetInt32();
            if (format > 1) modded.Unread = [.. modded.Unread, "The server's changes were left out: this evryBuild is older than its evryBuild Sync."];
            else if (format < 1) throw new FormatException("no such format");
            if (format != 1) return;
            var changed = root.GetProperty("changed");
            modded.Each(changed, "ascendancies", (id, own) => { if (Text(own, "name") is { Length: > 0 } name) modded.Ascendancies[id] = name; });
            modded.Each(changed, "passives", (_, own) => modded.Passives[own.GetProperty("skill").GetInt32()] = Text(own, "name"));
            modded.Each(changed, "modifiers", (id, own) => modded.Modifiers[id] = ReadModifier(own, modded._stats.GetValueOrDefault(id)));
            modded.Each(changed, "bases", (id, own) => modded.Bases[id] = ReadBase(own));
            modded.Each(changed, "uniques", (_, own) => modded.Uniques.Add(ReadUnique(own)));
            modded.Each(changed, "baseLevels", (id, own) => modded.BaseLevels[id] = own.GetProperty("level").GetInt32());
            modded.Each(changed, "uniqueLevels", (_, _) => modded._levels = true);
            if (root.TryGetProperty("removed", out var removed)) modded.ReadRemoved(removed);
        }, () => modded.Unread = [.. modded.Unread, "Changes of the server could not be read from mods/evrybuildsync/modded.json: the game's own numbers are used for them."]);
        return modded;
    }

    /// <summary>An entry that can't be read is left out; the game's stays.</summary>
    void Each(JsonElement changed, string kind, Action<string, JsonElement> read)
    {
        if (!changed.TryGetProperty(kind, out var entries)) return;
        if (entries.ValueKind != JsonValueKind.Object) { Unread = [.. Unread, $"The server's changes of {kind} could not be read."]; return; }
        foreach (var entry in entries.EnumerateObject())
            try { read(entry.Name, entry.Value); }
            catch (Exception e) when (Unreadable(e)) { Unread = [.. Unread, $"The server's change of {entry.Name} ({kind}) could not be read."]; }
    }

    void ReadRemoved(JsonElement removed)
    {
        try { Removed.UnionWith(Texts(removed, "modifiers")); }
        catch (Exception e) when (Unreadable(e)) { Unread = [.. Unread, "The list of modifiers the server removed could not be read."]; }
    }

    static bool Unreadable(Exception e) => e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException
        or OverflowException or IndexOutOfRangeException or ArgumentException;

    static string Text(JsonElement entry, string name) => entry.GetProperty(name).GetString() ?? "";

    static List<string> Texts(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(t => t.GetString() ?? "")] : [];

    static List<(string, int)> Weights(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(w => (w[0].GetString() ?? "", w[1].GetInt32()))] : [];

    /// <summary>The highest value of <c>[id, min, max]</c>, or of <c>[id, value]</c>.</summary>
    static int Top(JsonElement stat) => stat[Math.Max(1, stat.GetArrayLength() - 1)].GetInt32();

    // Of a stat that a modifier has twice, the first roll counts for both.
    static Modifier ReadModifier(JsonElement own, string[]? values)
    {
        var rolls = own.GetProperty("stats").EnumerateArray().Select(s => (Id: s[0].GetString() ?? "", Min: s[1].GetInt32(), Max: Top(s))).ToArray();
        return new(own.GetProperty("hash").GetUInt16(), Text(own, "name"), own.GetProperty("domain").GetInt32(), own.GetProperty("type").GetInt32(),
            own.GetProperty("level").GetInt32(), values ?? rolls.Select(r => r.Id).ToArray(),
            rolls.GroupBy(r => r.Id).ToDictionary(r => r.Key, r => (r.First().Min, r.First().Max)), Text(own, "group"),
            Weights(own, "weights"), Weights(own, "multipliers"), Texts(own, "tags").ToHashSet(), values is not null);
    }

    static Unique ReadUnique(JsonElement own)
    {
        var tops = new Dictionary<(string Mod, string Stat), int>(TopKeys);
        string[] Ids(JsonElement mods) => [.. mods.EnumerateArray().Select(mod =>
        {
            string id = Text(mod, "id");
            foreach (var stat in mod.GetProperty("stats").EnumerateArray()) tops[(id, stat[0].GetString() ?? "")] = Top(stat);
            return id;
        })];
        List<string> implicits = [.. Ids(own.GetProperty("implicits"))], mods = [.. Ids(own.GetProperty("mods"))];
        bool choices = false;
        // A list of which every item has all, as Item Forge writes what it adds. Enchantments are not among a unique's own.
        if (own.TryGetProperty("groups", out var groups))
            foreach (var group in groups.EnumerateArray())
            {
                string section = group.TryGetProperty("section", out var named) ? named.GetString() ?? "" : "Explicit";
                var options = group.GetProperty("options");
                int count = group.GetProperty("count").GetInt32();
                choices |= section != "Hidden" && count > 0 && options.GetArrayLength() > count;
                if (options.GetArrayLength() > count || section is not ("Explicit" or "Implicit")) continue;
                (section == "Implicit" ? implicits : mods).AddRange(Ids(options));
            }
        var variants = new List<Variant>();
        if (own.TryGetProperty("variants", out var others))
            foreach (var one in others.EnumerateArray())
            {
                string on = one.TryGetProperty("base", out var moved) && moved.ValueKind == JsonValueKind.String ? moved.GetString()! : Text(own, "base");
                variants.Add(new(on, Ids(one.GetProperty("mods")), one.TryGetProperty("implicits", out var its) ? Ids(its) : null));
            }
        return new(Text(own, "name"), Text(own, "base"), [.. implicits], [.. mods], own.TryGetProperty("corrupted", out var corrupted) && corrupted.GetBoolean(), tops, variants, choices || variants.Count > 1);
    }

    static BaseItem ReadBase(JsonElement own)
    {
        if (string.IsNullOrWhiteSpace(Text(own, "name"))) throw new FormatException("a base item needs a name");
        ItemCatalog.BaseDefences? defences = null;
        if (own.TryGetProperty("armour", out var armour))
        {
            int At(string name, int i) => armour.GetProperty(name)[i].GetInt32();
            defences = new(At("armour", 0), At("armour", 1), At("evasion", 0), At("evasion", 1), At("energyShield", 0), At("energyShield", 1), At("ward", 0), At("ward", 1));
        }
        return new(Text(own, "name"), Texts(own, "tags").ToHashSet(), [.. own.GetProperty("implicits").EnumerateArray().Select(m => Text(m, "id"))], defences);
    }

    /// <summary>The server's modifiers instead of the game's, with the new ones after them.</summary>
    public void Apply(List<ModCatalog.Mod> rows, IReadOnlySet<string> localStats)
    {
        var added = new Dictionary<string, Modifier>(Modifiers, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Count; i++)
            if (added.Remove(rows[i].Id, out var own)) rows[i] = Changed(rows[i], own);
        foreach (var (id, own) in added)
            rows.Add(Changed(new(rows.Count, id, own.Hash, own.Name, own.Domain, own.GenerationType, own.Level, []), own));

        ModCatalog.Mod Changed(ModCatalog.Mod mod, Modifier own) => mod with
        {
            Hash = own.Hash, Name = own.Name, Level = own.Level, GenerationType = own.GenerationType, Domain = own.Domain, ModType = own.Group,
            SpawnWeights = own.Weights, GenerationWeights = own.Multipliers, Tags = own.Tags,
            Stats = [.. Names(mod, own).Select(value =>
            {
                string stat = value.TrimStart('-');
                if (own.Rolls.TryGetValue(value, out var roll)) return new ModCatalog.ModStat(value, roll.Min, roll.Max, localStats.Contains(value));
                return mod.Stats.FirstOrDefault(s => s.Id == stat) ?? new ModCatalog.ModStat(stat, 0, 0);
            })],
        };
    }

    // An item has a value for every stat of a modifier. Without the names of the server's, those of the game's have them all.
    static IReadOnlyList<string> Names(ModCatalog.Mod mod, Modifier own) =>
        own.Named || own.Values.Any(value => mod.Stats.All(s => s.Id != value)) ? own.Values : [.. mod.Stats.Select(s => s.Id)];

    /// <summary>The server's base item instead of the game's.</summary>
    public ItemCatalog.BaseType Apply(ItemCatalog.BaseType type, ModCatalog mods)
    {
        if (BaseLevels.TryGetValue(type.Id, out int level)) type = type with { DropLevel = level };
        return !Bases.TryGetValue(type.Id, out var own) ? type
            : type with { Name = own.Name, GameName = own.Name == type.Name ? null : type.Name, Tags = own.Tags, Implicits = [.. own.Implicits.Select(mods.ById).OfType<ModCatalog.Mod>()] };
    }

    /// <summary>Without the server mod there is no file; one that can't be read counts as none.</summary>
    static void Read(string folder, string name, Action<JsonElement> read, Action? unread = null)
    {
        var file = new FileInfo(Path.Combine(folder, "mods", "evrybuildsync", name));
        try
        {
            if (!file.Exists) return;
            if (file.Length > MaxSize) throw new IOException("too large");
            using var document = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            read(document.RootElement);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || Unreadable(e)) { unread?.Invoke(); }
    }

    /// <summary>The modifier for evryBuild to word: <c>{modded:Id;stat=value;stat=value}</c>. Null: it is the game's own.
    /// A stat after "-" is the size of a buff, which says nothing about who wears the item. A name with one of the marks this
    /// is written with can't be told.</summary>
    public string? Line(string id, IReadOnlyList<int> values) => !Plain(id) || !_stats.TryGetValue(id, out var named) ? null
        : $"{{modded:{id}{string.Concat(named.Take(values.Count).Select((s, i) => s.StartsWith('-') || !Plain(s) ? "" : $";{s}={values[i].ToString(CultureInfo.InvariantCulture)}"))}}}";

    static bool Plain(string name) => name.Length > 0 && !name.Any(c => c is ';' or '=' or '{' or '}' || char.IsControl(c));
}
