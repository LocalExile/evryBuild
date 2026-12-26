using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using Microsoft.Data.Sqlite;

/// <summary>
/// Reads one character from a LocalExile save database and writes it as the character JSON Path of Building imports from
/// the official site (ImportTab:ImportItemsAndSkills and ImportPassiveTreeAndJewels): equipment and tree jewels with
/// their modifier lines, socketed gems, the allocated passives with masteries, tattoos and cluster jewel nodes, the
/// ascendancy and the pantheon. Nothing is written: the database is opened read-only.
/// </summary>
static class CharacterImport
{
    /// <summary>LocalExile's PlayerInventories ids and the inventoryId the official API gives the same slot.</summary>
    static readonly Dictionary<byte, string> Slots = new()
    {
        [1] = "BodyArmour", [2] = "Weapon", [3] = "Offhand", [4] = "Helm", [5] = "Amulet", [6] = "Ring", [7] = "Ring2",
        [8] = "Gloves", [9] = "Boots", [10] = "Belt", [11] = "Flask", [14] = "Weapon2", [15] = "Offhand2", [102] = "Ring3",
    };
    const byte PassiveJewels = 23;

    internal sealed record NativeItem(long Id, uint Type, byte ItemLevel, byte Quality, ItemRarity Rarity, bool Corrupted,
        byte Fractured, bool Mirrored, bool Split, bool Synthesised, bool Foulborn, byte Influences, byte DefenceBaseRoll,
        int GemExperience, int GemVariant, IReadOnlyList<uint> Name, IReadOnlyList<SocketColour> Sockets,
        IReadOnlyList<byte> Links, IReadOnlyList<CharacterSaves.SavedMod> Mods, IReadOnlyDictionary<int, NativeItem> Socketed,
        ushort Visual = 0, byte? AlternateQualityType = null, string? CustomName = null);
    internal sealed record Placed(byte Inventory, byte X, byte Y, NativeItem Item);
    internal sealed record NativeCharacter(string Name, CharacterClass Class, int Level, string League, string? Ascendancy,
        string? AscendancyFamily, List<ushort> Passives, List<ushort> AscendancyNodes, Dictionary<ushort, ushort> Masteries,
        Dictionary<ushort, string> Tattoos, Dictionary<ushort, ushort> TattooKeystones, List<ushort> ClusterPassives,
        string? PantheonMajor, string? PantheonMinor, List<Placed> Items, byte? Descendancy = null,
        List<ushort>? DescendancyNodes = null);

    public static object Execute(ExportCommand.Request request, string data, SqliteConnection connection, SaveLayout layout,
        List<ExportCommand.Destination> accounts, string? version)
    {
        var account = accounts.SingleOrDefault(a => a.Name.Equals(request.Account, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Select the account that owns the character.");
        if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Select the character to import.");
        var character = Read(connection, layout, account.Id, request.Name);
        var warnings = new List<string>();
        var result = Convert(character, data, warnings);
        int gems = result.Equipment.Sum(i => (i["socketedItems"] as JsonArray)?.Count(s => s?["abyssJewel"] is null) ?? 0);
        return new
        {
            ok = true, character = result.Json, serverVersion = version,
            summary = new { name = character.Name, @class = result.ClassName, level = character.Level, league = character.League,
                items = result.Equipment.Count, jewels = result.Jewels.Count, gems, passives = result.Passives },
            warnings = warnings.Distinct().Take(45).Select(w => w[..Math.Min(w.Length, 240)]), warningCount = warnings.Distinct().Count(),
        };
    }

    internal sealed record Converted(JsonObject Json, string ClassName, List<JsonObject> Equipment, List<JsonObject> Jewels, int Passives);

    internal static Converted Convert(NativeCharacter character, string data, List<string> warnings)
    {
        var catalog = new ItemCatalog(data);
        if (catalog.Error is { } error) throw new ArgumentException(error);
        var types = catalog.All.GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First());
        var words = LoadWords(data, out var wordRows);
        var tree = new PassiveTree(data);
        var text = ModText.Embedded;
        var modded = ModdedMods.Load(data);
        warnings.AddRange(modded.Unread);
        // What kind of modifier it is on the server, for those it added too.
        var serverMods = modded.Modifiers.Count > 0 ? new ModCatalog(data, modded: modded) : catalog.Mods;
        var context = new ItemContext(catalog, serverMods, types, words, UniqueArt(data, wordRows), tree, text, modded,
            LoadClusterThemes(data), LoadAlternateQualities(data), warnings);

        var equipment = new List<JsonObject>();
        var jewels = new List<JsonObject>();
        foreach (var placed in character.Items.OrderBy(p => p.Inventory).ThenBy(p => p.X).ThenBy(p => p.Y))
        {
            string? slot = placed.Inventory == PassiveJewels ? "PassiveJewels" : Slots.GetValueOrDefault(placed.Inventory);
            if (slot is null) continue;
            var entry = context.Equipment(placed.Item, slot, placed.X, placed.Y);
            if (entry is null) continue;
            (placed.Inventory == PassiveJewels ? jewels : equipment).Add(entry);
        }

        var hashes = new SortedSet<int>(character.Passives.Select(p => (int)p));
        string className = character.Class.ToString();
        bool normalFamily = string.IsNullOrEmpty(character.AscendancyFamily)
            || character.AscendancyFamily.Equals("Normal", StringComparison.OrdinalIgnoreCase);
        if (!normalFamily)
            warnings.Add($"The character's {character.AscendancyFamily} ascendancy{(character.Ascendancy is { Length: > 0 } a ? $" ({a})" : "")} has no PoB 3.29 tree; imported as unascended {className}.");
        else if (character.Ascendancy is { Length: > 0 } ascendancy && !ascendancy.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            var ascendancyNames = LoadAscendancyNames(data, modded);
            if (ascendancyNames.Count == 0)
            {
                className = ascendancy;
                foreach (ushort node in character.AscendancyNodes) hashes.Add(node);
            }
            else if (ascendancyNames.TryGetValue(ascendancy, out string? display))
            {
                // PoB's ImportTab checks ascendancy display names ("Warden", not Ascendancy.Id "Raider").
                className = display;
                foreach (ushort node in character.AscendancyNodes) hashes.Add(node);
            }
            else
                warnings.Add($"The character's ascendancy ({ascendancy}) is not on PoB's 3.29 tree; imported as unascended {className}.");
        }
        string? alternateAscendancy = null;
        if (character.Descendancy is byte descRow and > 0)
        {
            var descendancies = LoadDescendancies(data);
            var entry = descRow < descendancies.Count ? descendancies[descRow] : default;
            if (descRow <= 3)
                warnings.Add($"The character's Wildwood specialisation{(entry.Name is { Length: > 0 } n ? $" ({n})" : "")} has no PoB 3.29 tree and was left out.");
            else if (entry.Id is { Length: > 0 } bloodlineId)
            {
                alternateAscendancy = bloodlineId;
                foreach (ushort node in character.DescendancyNodes ?? []) hashes.Add(node);
            }
        }
        if (character.ClusterPassives.Count > 0)
        {
            var layout = ClusterLayout.Load(data);
            var socketed = character.Items.Where(p => p.Inventory == PassiveJewels)
                .Select(p => (Cell: (int)p.X, Base: types.GetValueOrDefault(p.Item.Type), p.Item)).ToList();
            var mapped = layout.Map(character.ClusterPassives, socketed, catalog.Mods, out int unmapped);
            foreach (int id in mapped) hashes.Add(id);
            if (unmapped > 0)
                warnings.Add($"{unmapped} allocated cluster jewel passive(s) could not be placed on PoB's cluster layout and were left out.");
        }

        var masteries = new JsonObject();
        foreach (var (node, effect) in character.Masteries.OrderBy(m => m.Key)) masteries[node.ToString(CultureInfo.InvariantCulture)] = effect;
        var overrides = new JsonObject();
        foreach (var (node, tattoo) in character.Tattoos.OrderBy(t => t.Key))
        {
            string name = tattoo;
            if (tattoo == PathOfBuildingTattoos.Makanui)
            {
                // PoB saves Journey Tattoo of Makanui as the keystone it granted.
                if (character.TattooKeystones.TryGetValue(node, out ushort keystone) && tree.Find(keystone) is { } granted) name = granted.Name;
                else { warnings.Add($"Journey Tattoo of Makanui on passive {node} has no recorded keystone and was left out."); continue; }
            }
            overrides[node.ToString(CultureInfo.InvariantCulture)] = new JsonObject { ["name"] = name };
        }

        var passives = new JsonObject
        {
            ["hashes"] = new JsonArray([.. hashes.Select(h => (JsonNode)h)]),
            ["mastery_effects"] = masteries,
            ["skill_overrides"] = overrides,
            // Cluster jewel nodes are already PoB ids in hashes; PoB copies these two unconditionally.
            ["hashes_ex"] = new JsonArray(),
            ["jewel_data"] = new JsonObject(),
        };
        if (alternateAscendancy is not null) passives["alternate_ascendancy"] = alternateAscendancy;
        if (!string.IsNullOrEmpty(character.PantheonMajor)) passives["pantheon_major"] = character.PantheonMajor;
        if (!string.IsNullOrEmpty(character.PantheonMinor)) passives["pantheon_minor"] = character.PantheonMinor;
        var json = new JsonObject
        {
            ["name"] = character.Name, ["class"] = className, ["level"] = character.Level, ["league"] = character.League,
            ["equipment"] = new JsonArray([.. equipment]), ["jewels"] = new JsonArray([.. jewels]), ["passives"] = passives,
        };
        // JsonArray takes ownership of the nodes; callers count them through the lists only.
        return new(json, className, equipment, jewels, hashes.Count);
    }

    sealed class ItemContext(ItemCatalog catalog, ModCatalog serverMods, Dictionary<uint, ItemCatalog.BaseType> types, Dictionary<uint, string> words,
        Dictionary<ushort, string> uniqueArt, PassiveTree tree, ModText text, ModdedMods modded, IReadOnlyList<string> clusterThemes,
        IReadOnlyList<CatalystRule> alternateQualities, List<string> warnings)
    {
        static readonly string[] Colours = ["", "R", "G", "B", "W", "A", "DV"];
        static readonly (byte Bit, string Name)[] InfluenceNames =
            [(1, "shaper"), (2, "elder"), (4, "crusader"), (8, "redeemer"), (16, "hunter"), (32, "warlord")];

        public JsonObject? Equipment(NativeItem item, string slot, byte x, byte y)
        {
            var json = Body(item);
            if (json is null) return null;
            json["inventoryId"] = slot;
            json["x"] = x;
            json["y"] = y;
            return json;
        }

        JsonObject? Body(NativeItem item)
        {
            if (!types.TryGetValue(item.Type, out var type))
            {
                warnings.Add($"Skipped an item of unknown base type {item.Type}.");
                return null;
            }
            string baseName = PathOfBuildingBaseName(type);
            // evryBuild has the values of a base a mod renamed under its new name.
            if (modded.Bases.TryGetValue(type.Id, out var renamed) && renamed.Name != type.Name) type = type with { Name = baseName = renamed.Name };
            string uniqueName = item.Name.Count > 0 ? Word(item.Name[0]) : uniqueArt.GetValueOrDefault(item.Visual, "");
            string name = item.Rarity switch
            {
                // A unique the server made without name words is still known by its art.
                ItemRarity.Unique => uniqueName.Length > 0 ? (item.Foulborn ? "Foulborn " : "") + uniqueName : "",
                ItemRarity.Rare => string.Concat(item.Name.Select(Word)),
                _ => "",
            };
            // A unique a mod added has a name the client's word list hasn't. A line break in it would make lines of the item.
            string customName = new([.. (item.CustomName ?? "").Where(c => !char.IsControl(c))]);
            if (item.Rarity == ItemRarity.Unique && (item.Name.Count == 0 || Word(item.Name[0]).Length == 0) && !string.IsNullOrWhiteSpace(customName))
                name = (item.Foulborn ? "Foulborn " : "") + customName;
            if (item.Rarity is ItemRarity.Rare or ItemRarity.Unique && name.Length == 0)
                name = item.Rarity == ItemRarity.Unique ? "Unknown Unique" : "Imported Item";
            var json = new JsonObject
            {
                ["id"] = "localexile-" + item.Id.ToString(CultureInfo.InvariantCulture),
                ["name"] = name, ["typeLine"] = type.Name, ["baseType"] = baseName,
                ["frameType"] = (int)item.Rarity, ["ilvl"] = (int)item.ItemLevel, ["identified"] = true,
            };
            if (item.Corrupted) json["corrupted"] = true;
            if (item.Mirrored) json["duplicated"] = true;
            if (item.Split) json["split"] = true;
            if (item.Synthesised) json["synthesised"] = true;
            if (item.Fractured > 0) json["fractured"] = true;
            if (item.Influences != 0)
            {
                var influences = new JsonObject();
                foreach (var (bit, influence) in InfluenceNames) if ((item.Influences & bit) != 0) influences[influence] = true;
                json["influences"] = influences;
            }
            CatalystRule? catalyst = item.Quality > 0 && item.AlternateQualityType is byte aq && aq < alternateQualities.Count
                && alternateQualities[aq].Description.StartsWith("Quality (", StringComparison.Ordinal)
                ? alternateQualities[aq] : null;
            if (item.Quality > 0)
                json["properties"] = new JsonArray(Property(catalyst?.Description ?? "Quality", $"+{item.Quality}%"));
            // evryBuild: the native defence roll is PoB's base percentile (31 steps, 32 is the minimum).
            if (type.Components.Contains("Armour") && catalog.Defences(type) is not null)
                json["defenceBasePercentile"] = item.DefenceBaseRoll >= Item.SpecialDefenceBaseRoll ? 0
                    : Math.Round(item.DefenceBaseRoll / (double)Item.MaximumDefenceBaseRoll, 4);

            var implicits = new JsonArray(); var explicits = new JsonArray(); var enchants = new JsonArray(); var scourge = new JsonArray();
            int fractured = item.Fractured;
            var missing = new List<string>();
            foreach (var saved in item.Mods)
            {
                if (saved.Section == ModSection.Hidden) continue;
                // LocalExile marks the first item.Fractured explicit mods as fractured (Item.FracturedIndexes).
                bool isFractured = saved.Section == ModSection.Explicit && fractured > 0;
                if (isFractured) fractured--;
                var mod = catalog.Mods.ById(saved.Id);
                var own = serverMods.ById(saved.Id) ?? mod;
                IReadOnlyList<int> values = saved.Values;
                if (own is not null && catalyst is not null && own.GrantedEffects == 0 && catalyst.Matches(saved.Section, own))
                    values = [.. saved.Values.Select(v => (int)Math.Clamp(decimal.Truncate((decimal)v * (100 + item.Quality) / 100), int.MinValue, int.MaxValue))];
                var lines = mod is null ? null : ClusterEnchants(mod, saved.Values, json) ?? Allocates(mod, saved.Values);
                if (lines is null && modded.Line(saved.Id, values) is { } worded) lines = [worded];
                if (mod is not null) lines ??= text.Render(mod, values);
                if (lines is null) { missing.Add(saved.Id); continue; }
                foreach (string line in lines)
                {
                    switch (saved.Section)
                    {
                        case ModSection.Implicit: implicits.Add(line); break;
                        case ModSection.Enchant: enchants.Add(line); break;
                        case ModSection.Scourge: scourge.Add(line); break;
                        default:
                            var flags = new JsonObject();
                            if (own?.Domain == 9) flags["crafted"] = true;
                            else if (isFractured) flags["fractured"] = true;
                            if (saved.Id.StartsWith("Mutated", StringComparison.Ordinal)) flags["mutated"] = true;
                            explicits.Add(flags.Count == 0 ? line : new JsonObject { ["description"] = line, ["flags"] = flags });
                            break;
                    }
                }
            }
            // Mods.dat rows PoB has no line for carry nothing it can calculate (socket links, hidden markers).
            if (missing.Count > 0 && missing.Any(id => catalog.Mods.ById(id) is not { } m || m.Stats.Any(s => !s.Id.Contains("socket", StringComparison.Ordinal))))
                warnings.Add($"{(name.Length > 0 ? name : type.Name)}: no PoB text for {string.Join(", ", missing.Take(4))}{(missing.Count > 4 ? ", …" : "")}.");
            if (implicits.Count > 0) json["implicitMods"] = implicits;
            if (explicits.Count > 0) json["explicitMods"] = explicits;
            if (enchants.Count > 0) json["enchantMods"] = enchants;
            if (scourge.Count > 0) json["scourgeMods"] = scourge;

            if (item.Sockets.Count > 0)
            {
                var sockets = new JsonArray();
                int group = 0, left = item.Links.Count > 0 ? item.Links[0] : 1, link = 0;
                for (int i = 0; i < item.Sockets.Count; i++)
                {
                    if (left == 0) { group++; link++; left = link < item.Links.Count ? item.Links[link] : 1; }
                    int colour = (int)item.Sockets[i];
                    sockets.Add(new JsonObject { ["group"] = group, ["sColour"] = colour < Colours.Length ? Colours[colour] : "W" });
                    left--;
                }
                json["sockets"] = sockets;
                var socketed = new JsonArray();
                foreach (var (index, child) in item.Socketed.OrderBy(s => s.Key))
                {
                    if (index >= item.Sockets.Count) continue;
                    if (Socketed(child, index) is { } entry) socketed.Add(entry);
                }
                if (socketed.Count > 0) json["socketedItems"] = socketed;
            }
            return json;
        }

        JsonObject? Socketed(NativeItem child, int socket)
        {
            if (!types.TryGetValue(child.Type, out var type)) { warnings.Add($"Skipped a socketed item of unknown base type {child.Type}."); return null; }
            if (catalog.Gem(type) is { } gem)
            {
                var variant = gem.Variant(child.GemVariant);
                string name = variant.Name.Length > 0 && !variant.Name.StartsWith('[') ? variant.Name : type.Name;
                int level = gem.MaxLevel > 0 ? Math.Max(1, gem.Level(child.GemExperience)) : 20;
                var properties = new JsonArray(Property("Level", level.ToString(CultureInfo.InvariantCulture)));
                if (child.Quality > 0) properties.Add(Property("Quality", $"+{child.Quality}%"));
                var json = new JsonObject
                {
                    ["id"] = "localexile-" + child.Id.ToString(CultureInfo.InvariantCulture), ["typeLine"] = name, ["baseType"] = type.Name,
                    ["frameType"] = 4, ["support"] = gem.IsSupport, ["socket"] = socket, ["properties"] = properties,
                };
                if (child.Corrupted) json["corrupted"] = true;
                return json;
            }
            if (type.Class == "AbyssJewel" && Body(child) is { } jewel)
            {
                jewel["abyssJewel"] = true;
                jewel["socket"] = socket;
                return jewel;
            }
            return null;
        }

        string Word(uint hash) => words.TryGetValue(hash, out var word) ? word : "";

        /// <summary>Cluster jewel passive-count enchant (JewelExpansionPassiveNodes) stores [themeRow+1, count] with
        /// 0..0 stat bounds in Mods.dat; emit the exact count line and PoB's clusterJewelSkill id.</summary>
        IReadOnlyList<string>? ClusterEnchants(ModCatalog.Mod mod, IReadOnlyList<int> values, JsonObject json)
        {
            int countIndex = Enumerable.Range(0, Math.Min(mod.Stats.Count, values.Count)).FirstOrDefault(i =>
                mod.Stats[i].Id == "local_jewel_expansion_passive_node_count" && mod.Stats[i].Min == 0 && mod.Stats[i].Max == 0, -1);
            if (countIndex < 0) return null;
            var result = new List<string>();
            if (values[countIndex] > 0) result.Add($"Adds {values[countIndex]} Passive Skills");
            int themeIndex = Enumerable.Range(0, Math.Min(mod.Stats.Count, values.Count)).FirstOrDefault(i =>
                mod.Stats[i].Id == "local_jewel_expansion_passive_node_index", -1);
            if (themeIndex >= 0)
            {
                int theme = values[themeIndex];
                if (theme >= 1 && theme <= clusterThemes.Count && clusterThemes[theme - 1].Length > 0)
                    json["clusterJewelSkill"] = clusterThemes[theme - 1];
                else if (theme == 0)
                    result.Add("Added Small Passive Skills grant nothing");
            }
            return result;
        }

        /// <summary>Anointments and Forbidden Flesh/Flame save the granted passive's graph id; PoB reads its name
        /// ("Allocates Forbidden Power if you have the matching modifier on Forbidden Flame").</summary>
        IReadOnlyList<string>? Allocates(ModCatalog.Mod mod, IReadOnlyList<int> values)
        {
            int index = Enumerable.Range(0, Math.Min(mod.Stats.Count, values.Count)).FirstOrDefault(i =>
                mod.Stats[i].Id.StartsWith("mod_granted_passive_hash", StringComparison.Ordinal)
                || mod.Stats[i].Id.StartsWith("unique_jewel_grants_notable_hash", StringComparison.Ordinal), -1);
            if (index < 0) return null;
            int hash = values[index] is >= short.MinValue and < 0 ? unchecked((ushort)values[index]) : values[index];
            if (hash is < 1 or > ushort.MaxValue) return [];
            if ((modded.Passives.GetValueOrDefault(hash) ?? tree.Find((ushort)hash)?.Name) is not { Length: > 0 } passive)
            {
                warnings.Add($"An item allocates passive {hash}, which this client's data doesn't have; it was left out.");
                return [];
            }
            string? template = text.Render(mod, values)?.FirstOrDefault(l => l.StartsWith("Allocates ", StringComparison.Ordinal));
            return [template is null ? "Allocates " + passive
                : System.Text.RegularExpressions.Regex.Replace(template, @"^Allocates [+-]?\d+", _ => "Allocates " + passive)];
        }

        static JsonObject Property(string name, string value) =>
            new() { ["name"] = name, ["values"] = new JsonArray(new JsonArray(value, 0)), ["displayMode"] = 0 };

        /// <summary>PoB's base name: one Two-Toned Boots per defence pair, the rest by their client name.</summary>
        string PathOfBuildingBaseName(ItemCatalog.BaseType type)
        {
            if (type.Name != "Two-Toned Boots" || catalog.Defences(type) is not { } d) return type.Name;
            bool armour = d.ArmourMax > 0, evasion = d.EvasionMax > 0;
            return armour && evasion ? "Two-Toned Boots (Armour/Evasion)" : armour ? "Two-Toned Boots (Armour/Energy Shield)"
                : "Two-Toned Boots (Evasion/Energy Shield)";
        }
    }

    static Dictionary<uint, string> LoadWords(string data, out List<string> rows)
    {
        var words = new Dictionary<uint, string>();
        rows = [];
        using var doc = ClientData.TryReadTable(data, "Words");
        if (doc is null) return words;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string text = row.GetProperty("Text").GetString() ?? "";
            rows.Add(text);
            if (row.TryGetProperty("HASH32", out var hash) && hash.ValueKind == JsonValueKind.Number) words.TryAdd(hash.GetUInt32(), text);
        }
        return words;
    }

    /// <summary>Unique names by their art (ItemVisualIdentity HASH16), where only one unique uses that art.</summary>
    static Dictionary<ushort, string> UniqueArt(string data, List<string> words)
    {
        var result = new Dictionary<ushort, string>();
        using var layout = ClientData.TryReadTable(data, "UniqueStashLayout");
        using var visuals = ClientData.TryReadTable(data, "ItemVisualIdentity");
        if (layout is null || visuals is null) return result;
        var hashes = visuals.RootElement.EnumerateArray().Select(r => (ushort)r.GetProperty("HASH16").GetInt32()).ToArray();
        var names = new Dictionary<ushort, HashSet<string>>();
        foreach (var row in layout.RootElement.EnumerateArray())
        {
            if (row.GetProperty("WordsKey") is not { ValueKind: JsonValueKind.Number } w || w.GetInt32() is not (>= 0 and var word) || word >= words.Count) continue;
            if (row.GetProperty("ItemVisualIdentityKey") is not { ValueKind: JsonValueKind.Number } v || v.GetInt32() is not (>= 0 and var visual) || visual >= hashes.Length) continue;
            if (!names.TryGetValue(hashes[visual], out var set)) names[hashes[visual]] = set = [];
            set.Add(words[word]);
        }
        foreach (var (hash, set) in names) if (set.Count == 1) result[hash] = set.First();
        return result;
    }

    static List<string> LoadClusterThemes(string data)
    {
        var result = new List<string>();
        using var skills = ClientData.TryReadTable(data, "PassiveTreeExpansionSkills");
        using var passives = ClientData.TryReadTable(data, "PassiveSkills");
        if (skills is null || passives is null) return result;
        var ids = passives.RootElement.EnumerateArray().Select(r => r.GetProperty("Id").GetString() ?? "").ToArray();
        foreach (var row in skills.RootElement.EnumerateArray())
        {
            int key = row.TryGetProperty("PassiveSkillsKey", out var k) && k.ValueKind == JsonValueKind.Number ? k.GetInt32() : -1;
            result.Add(key >= 0 && key < ids.Length ? ids[key] : "");
        }
        return result;
    }

    static Dictionary<string, string> LoadAscendancyNames(string data, ModdedMods modded)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var doc = ClientData.TryReadTable(data, "Ascendancy");
        if (doc is null) return map;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string id = row.TryGetProperty("Id", out var i) ? i.GetString() ?? "" : "";
            string name = row.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
            if (name.Length == 0) continue;
            if (id.Length > 0) map.TryAdd(id, name);
            map.TryAdd(name, name);
        }
        // A mod can bring one back under another's id: the Raider for the Warden.
        foreach (var (id, name) in modded.Ascendancies) map[id] = map[name] = name;
        return map;
    }

    sealed record CatalystRule(string Description, HashSet<string> Tags, bool Explicit, bool Implicit, bool Prefix, bool Suffix, bool Enchant)
    {
        public bool Matches(ModSection section, ModCatalog.Mod mod) => (section switch
        {
            ModSection.Implicit => Implicit,
            ModSection.Explicit => Prefix || Suffix ? (Prefix && mod.GenerationType == 1) || (Suffix && mod.GenerationType == 2) : Explicit,
            ModSection.Enchant => Enchant,
            _ => false,
        }) && (Tags.Count == 0 || mod.Tags.Any(Tags.Contains));
    }

    static List<CatalystRule> LoadAlternateQualities(string data)
    {
        var list = new List<CatalystRule>();
        using var doc = ClientData.TryReadTable(data, "AlternateQualityTypes");
        if (doc is null) return list;
        string[] tags = [];
        using (var t = ClientData.TryReadTable(data, "Tags"))
            if (t is not null) tags = [.. t.RootElement.EnumerateArray().Select(r => r.GetProperty("Id").GetString() ?? "")];
        using var effectsDoc = ClientData.TryReadTable(data, "ModEffectStats");
        var effects = effectsDoc is not null ? effectsDoc.RootElement.EnumerateArray().ToArray() : [];
        static bool Flag(JsonElement r, string name) => r.TryGetProperty(name, out var v)
            && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.Number && v.GetInt32() != 0);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string desc = row.TryGetProperty("Description", out var d) ? d.GetString() ?? "" : "";
            // PoB's ImportTab catalystMap uses American spelling ("Defense") whereas client.db uses "Defence".
            if (desc == "Quality (Defence Modifiers)") desc = "Quality (Defense Modifiers)";
            int effectIdx = row.TryGetProperty("ModEffectStat", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : -1;
            if (effectIdx >= 0 && effectIdx < effects.Length)
            {
                var e = effects[effectIdx];
                var tagSet = new HashSet<string>(StringComparer.Ordinal);
                void AddTags(JsonElement arr)
                {
                    foreach (var el in arr.EnumerateArray())
                        if (el.GetInt32() is int ti && ti >= 0 && ti < tags.Length) tagSet.Add(tags[ti]);
                }
                if (e.TryGetProperty("TagsKeys", out var tk))
                {
                    if (tk.ValueKind == JsonValueKind.Array) AddTags(tk);
                    else if (tk.ValueKind == JsonValueKind.String && tk.GetString() is { } tks)
                    {
                        using var td = JsonDocument.Parse(tks);
                        AddTags(td.RootElement);
                    }
                }
                list.Add(new(desc, tagSet, Flag(e, "ApplyToExplicit"), Flag(e, "ApplyToImplicit"),
                    Flag(e, "ApplyToPrefix"), Flag(e, "ApplyToSuffix"), Flag(e, "ApplyToEnchant")));
            }
            else list.Add(new(desc, [], false, false, false, false, false));
        }
        return list;
    }

    static List<(string Id, string Name)> LoadDescendancies(string data)
    {
        var list = new List<(string, string)>();
        using var doc = ClientData.TryReadTable(data, "Descendancy");
        if (doc is null) return list;
        foreach (var row in doc.RootElement.EnumerateArray())
            list.Add((row.TryGetProperty("Id", out var i) ? i.GetString() ?? "" : "",
                row.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : ""));
        return list;
    }

    internal static NativeCharacter Read(SqliteConnection connection, SaveLayout layout, string accountId, string name)
    {
        var (found, characterClass, level, league) = Lookup(connection, layout, accountId, name);
        return layout.RelationalSaves
            ? ReadRelational(connection, found, characterClass, level, league)
            : ReadLegacy(connection, found, characterClass, level, league);
    }

    static (string Name, CharacterClass Class, int Level, string League) Lookup(SqliteConnection connection, SaveLayout layout,
        string accountId, string name)
    {
        using var c = connection.CreateCommand();
        c.CommandText = layout.ColumnarCharacters
            ? "SELECT name, class, level, league FROM account_characters WHERE account_id = $a AND name = $n COLLATE NOCASE"
            : "SELECT name, character FROM account_characters WHERE account_id = $a AND name = $n COLLATE NOCASE";
        c.Parameters.AddWithValue("$a", accountId);
        c.Parameters.AddWithValue("$n", name);
        using var r = c.ExecuteReader();
        if (!r.Read()) throw new ArgumentException($"This account has no character named {name}.");
        string found = r.GetString(0), league;
        long classId, level;
        if (layout.ColumnarCharacters)
            (classId, level, league) = (r.GetInt64(1), r.IsDBNull(2) ? 1 : r.GetInt64(2), r.IsDBNull(3) ? "Standard" : r.GetString(3));
        else
        {
            using var doc = JsonDocument.Parse(r.GetString(1));
            classId = Number(doc.RootElement, "Class");
            level = Number(doc.RootElement, "Level", 1);
            league = Get(doc.RootElement, "League") is { ValueKind: JsonValueKind.String } l ? l.GetString() ?? "Standard" : "Standard";
        }
        if (!Enum.IsDefined(typeof(CharacterClass), (int)classId)) throw new ArgumentException("The character's class is not one PoB knows.");
        return (found, (CharacterClass)(int)classId, (int)Math.Clamp(level, 1, 100), league);
    }

    static NativeCharacter ReadRelational(SqliteConnection connection, string name, CharacterClass characterClass, int level, string league)
    {
        long saveId;
        List<ushort> passives, cluster, descendancyNodes;
        string? major, minor;
        byte? descendancy;
        using (var c = connection.CreateCommand())
        {
            c.CommandText = "SELECT * FROM character_saves WHERE name = $n COLLATE NOCASE AND deleted_utc IS NULL ORDER BY id DESC LIMIT 1";
            c.Parameters.AddWithValue("$n", name);
            using var r = c.ExecuteReader();
            if (!r.Read()) throw new ArgumentException($"{name} has no save yet. Log in with it once, then import it.");
            saveId = r.GetInt64(r.GetOrdinal("id"));
            passives = Ushorts(Column(r, "passives") as string);
            cluster = Ushorts(Column(r, "cluster_passives") as string);
            major = Column(r, "pantheon_major") as string;
            minor = Column(r, "pantheon_minor") as string;
            descendancy = Column(r, "descendancy") is long d and >= 0 and <= byte.MaxValue ? (byte)d : null;
            descendancyNodes = Ushorts(Column(r, "descendancy_nodes") as string);
        }
        var masteries = Pairs(connection, "SELECT node, effect FROM character_masteries WHERE save = $s", saveId)
            .ToDictionary(p => (ushort)p.Key, p => (ushort)(long)p.Value);
        var tattoos = Pairs(connection, "SELECT node, tattoo FROM character_tattoos WHERE save = $s", saveId)
            .ToDictionary(p => (ushort)p.Key, p => (string)p.Value);
        var keystones = Pairs(connection, "SELECT node, keystone FROM character_tattoo_keystones WHERE save = $s", saveId)
            .ToDictionary(p => (ushort)p.Key, p => (ushort)(long)p.Value);

        string? ascendancy = null, family = null;
        var ascendancyNodes = new List<ushort>();
        if (HasTable(connection, "character_ascendancies"))
        {
            using var c = connection.CreateCommand();
            c.CommandText = "SELECT * FROM character_ascendancies WHERE save = $s";
            c.Parameters.AddWithValue("$s", saveId);
            using var r = c.ExecuteReader();
            if (r.Read())
            {
                ascendancy = Column(r, "ascendancy") as string;
                family = Column(r, "family") as string;
                ascendancyNodes = Ushorts(Column(r, "nodes") as string);
            }
        }

        var rows = new Dictionary<long, (long? Parent, byte Inventory, int Ord, byte X, byte Y, string Role, NativeItem Item)>();
        var mods = new Dictionary<long, List<CharacterSaves.SavedMod>>();
        using (var c = connection.CreateCommand())
        {
            c.CommandText = "SELECT item, mod, section, stat_values FROM item_mods WHERE item IN (SELECT id FROM items WHERE character = $s) ORDER BY item, ord";
            c.Parameters.AddWithValue("$s", saveId);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                if (!mods.TryGetValue(r.GetInt64(0), out var list)) mods[r.GetInt64(0)] = list = [];
                list.Add(new(r.GetString(1), (ModSection)r.GetInt64(2), Ints(r.GetString(3))));
            }
        }
        using (var c = connection.CreateCommand())
        {
            c.CommandText = "SELECT * FROM items WHERE character = $s AND role IN ('placed', 'socketed') ORDER BY id";
            c.Parameters.AddWithValue("$s", saveId);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                long id = r.GetInt64(r.GetOrdinal("id"));
                long? parent = Column(r, "parent") is long p ? p : null;
                byte inventory = Column(r, "inventory") is long inv ? (byte)Math.Clamp(inv, 0, 255) : (byte)0;
                if (parent is null && inventory != PassiveJewels && !Slots.ContainsKey(inventory)) continue;
                var item = new NativeItem(id, (uint)Long(r, "type"), (byte)Long(r, "item_level", 1), (byte)Long(r, "quality"),
                    (ItemRarity)Long(r, "rarity"), Long(r, "corrupted") != 0, (byte)Long(r, "fractured"), Long(r, "mirrored") != 0,
                    Long(r, "split") != 0, Long(r, "synthesised") != 0, Long(r, "foulborn") != 0, (byte)Long(r, "influences"),
                    (byte)Long(r, "defence_base_roll"), (int)Long(r, "gem_experience"), (int)Long(r, "gem_variant"),
                    [.. Longs(Column(r, "name") as string).Select(v => (uint)v)],
                    [.. Longs(Column(r, "sockets") as string).Select(v => (SocketColour)(byte)v)],
                    [.. Longs(Column(r, "links") as string).Select(v => (byte)v)],
                    mods.GetValueOrDefault(id) ?? [], new Dictionary<int, NativeItem>(), (ushort)Long(r, "visual"),
                    Column(r, "alternate_quality_type") is long aq and >= 0 and <= byte.MaxValue ? (byte)aq : null, Column(r, "custom_name") as string);
                rows[id] = (parent, inventory, (int)Long(r, "ord"), (byte)Long(r, "x"), (byte)Long(r, "y"), r["role"] as string ?? "", item);
            }
        }
        // Socketed items (gems, abyss jewels) hang off their parent by socket index; abyss jewels can hold nothing.
        foreach (var row in rows.Values.Where(v => v.Role == "socketed" && v.Parent is not null))
            if (rows.TryGetValue(row.Parent!.Value, out var parentRow))
                ((Dictionary<int, NativeItem>)parentRow.Item.Socketed)[row.Ord] = row.Item;
        var items = rows.Values.Where(v => v.Role == "placed" && v.Parent is null)
            .Select(v => new Placed(v.Inventory, v.X, v.Y, v.Item)).ToList();
        return new(name, characterClass, level, league, ascendancy, family, passives, ascendancyNodes, masteries, tattoos,
            keystones, cluster, major, minor, items, descendancy, descendancyNodes);
    }

    static NativeCharacter ReadLegacy(SqliteConnection connection, string name, CharacterClass characterClass, int level, string league)
    {
        using var c = connection.CreateCommand();
        c.CommandText = "SELECT save FROM characters WHERE name = $n COLLATE NOCASE";
        c.Parameters.AddWithValue("$n", name);
        string json = c.ExecuteScalar() as string ?? throw new ArgumentException($"{name} has no save yet. Log in with it once, then import it.");
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        var root = doc.RootElement;
        long next = 1;
        var items = new List<Placed>();
        if (Get(root, "Inventories") is { ValueKind: JsonValueKind.Object } inventories)
            foreach (var inventory in inventories.EnumerateObject())
            {
                if (!byte.TryParse(inventory.Name, NumberStyles.None, CultureInfo.InvariantCulture, out byte id)
                    || (id != PassiveJewels && !Slots.ContainsKey(id)) || inventory.Value.ValueKind != JsonValueKind.Array) continue;
                foreach (var placement in inventory.Value.EnumerateArray())
                    if (Get(placement, "Item") is { ValueKind: JsonValueKind.Object } item)
                        items.Add(new(id, (byte)Number(placement, "X"), (byte)Number(placement, "Y"), LegacyItem(item, ref next)));
            }
        var masteries = new Dictionary<ushort, ushort>();
        if (Get(root, "MasteryEffects") is { ValueKind: JsonValueKind.Object } m)
            foreach (var p in m.EnumerateObject())
                if (ushort.TryParse(p.Name, CultureInfo.InvariantCulture, out ushort node) && p.Value.TryGetUInt16(out ushort effect)) masteries[node] = effect;
        var tattoos = new Dictionary<ushort, string>();
        if (Get(root, "Tattoos") is { ValueKind: JsonValueKind.Object } t)
            foreach (var p in t.EnumerateObject())
                if (ushort.TryParse(p.Name, CultureInfo.InvariantCulture, out ushort node) && p.Value.GetString() is { } tattoo) tattoos[node] = tattoo;
        var keystones = new Dictionary<ushort, ushort>();
        if (Get(root, "TattooKeystones") is { ValueKind: JsonValueKind.Object } k)
            foreach (var p in k.EnumerateObject())
                if (ushort.TryParse(p.Name, CultureInfo.InvariantCulture, out ushort node) && p.Value.TryGetUInt16(out ushort keystone)) keystones[node] = keystone;
        string? ascendancy = null, family = null;
        var ascendancyNodes = new List<ushort>();
        if (Get(root, "MainAscendancy") is { ValueKind: JsonValueKind.Object } mainAsc)
        {
            if (Get(mainAsc, "Selection") is { ValueKind: JsonValueKind.Object } sel)
            {
                ascendancy = Get(sel, "Id")?.GetString();
                family = Get(sel, "Family")?.GetString();
            }
            ascendancyNodes = UshortArray(Get(mainAsc, "Nodes"));
        }
        byte? descendancy = Get(root, "Descendancy") is { ValueKind: JsonValueKind.Number } d && d.TryGetInt64(out long dv) && dv is >= 0 and <= byte.MaxValue
            ? (byte)dv : null;
        return new(name, characterClass, level, league, ascendancy, family, UshortArray(Get(root, "Passives")), ascendancyNodes, masteries, tattoos,
            keystones, UshortArray(Get(root, "ClusterPassives")), Get(root, "PantheonMajor")?.GetString(),
            Get(root, "PantheonMinor")?.GetString(), items, descendancy, UshortArray(Get(root, "DescendancyNodes")));
    }

    static NativeItem LegacyItem(JsonElement item, ref long next)
    {
        long id = next++;
        var sockets = new List<SocketColour>();
        var socketed = new Dictionary<int, NativeItem>();
        if (Get(item, "Sockets") is { ValueKind: JsonValueKind.Array } list)
        {
            int index = 0;
            foreach (var socket in list.EnumerateArray())
            {
                sockets.Add((SocketColour)(byte)Number(socket, "Colour"));
                if (Get(socket, "Gem") is { ValueKind: JsonValueKind.Object } gem) socketed[index] = LegacyItem(gem, ref next);
                index++;
            }
        }
        var mods = new List<CharacterSaves.SavedMod>();
        if (Get(item, "Mods") is { ValueKind: JsonValueKind.Array } modList)
            foreach (var mod in modList.EnumerateArray())
                if (Get(mod, "Id")?.GetString() is { } modId)
                    mods.Add(new(modId, (ModSection)Number(mod, "Section"),
                        Get(mod, "Values") is { ValueKind: JsonValueKind.Array } v ? [.. v.EnumerateArray().Select(e => e.GetInt32())] : []));
        return new NativeItem(id, (uint)Number(item, "Type"), (byte)Number(item, "ItemLevel", 1), (byte)Number(item, "Quality"),
            (ItemRarity)Number(item, "Rarity"), Bool(item, "Corrupted"), (byte)Number(item, "Fractured"), Bool(item, "Mirrored"),
            Bool(item, "Split"), Bool(item, "Synthesised"), Bool(item, "Foulborn"), (byte)Number(item, "Influences"),
            (byte)Number(item, "DefenceBaseRoll"), (int)Number(item, "GemExperience"), (int)Number(item, "GemVariant"),
            [.. UintArray(Get(item, "Name"))], sockets,
            Get(item, "Links") is { ValueKind: JsonValueKind.Array } links ? [.. links.EnumerateArray().Select(l => (byte)l.GetInt32())] : [],
            mods, socketed, (ushort)Number(item, "Visual"),
            Get(item, "AlternateQualityType") is { ValueKind: JsonValueKind.Number } aq && aq.TryGetInt64(out long aqv) && aqv is >= 0 and <= byte.MaxValue ? (byte)aqv : null,
            Get(item, "CustomName") is { ValueKind: JsonValueKind.String } custom ? custom.GetString() : null);
    }

    // ---- Small readers ----

    static JsonElement? Get(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in element.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }
    static long Number(JsonElement element, string name, long fallback = 0) =>
        Get(element, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long n) ? n : fallback;
    static bool Bool(JsonElement element, string name) => Get(element, name) is { } v
        && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) && n != 0);
    static List<ushort> UshortArray(JsonElement? element) => element is { ValueKind: JsonValueKind.Array } a
        ? [.. a.EnumerateArray().Where(e => e.TryGetUInt16(out _)).Select(e => e.GetUInt16())] : [];
    static List<uint> UintArray(JsonElement? element) => element is { ValueKind: JsonValueKind.Array } a
        ? [.. a.EnumerateArray().Where(e => e.TryGetUInt32(out _)).Select(e => e.GetUInt32())] : [];

    static object? Column(SqliteDataReader reader, string name)
    {
        for (int i = 0; i < reader.FieldCount; i++)
            if (reader.GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase)) return reader.IsDBNull(i) ? null : reader.GetValue(i);
        return null;
    }
    static long Long(SqliteDataReader reader, string name, long fallback = 0) => Column(reader, name) is long v ? v : fallback;
    static List<long> Longs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? [.. doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetInt64())] : [];
    }
    static List<ushort> Ushorts(string? json) => [.. Longs(json).Where(v => v is >= 0 and <= ushort.MaxValue).Select(v => (ushort)v)];
    static List<int> Ints(string json) => [.. Longs(json).Select(v => (int)Math.Clamp(v, int.MinValue, int.MaxValue))];
    static IEnumerable<KeyValuePair<long, object>> Pairs(SqliteConnection connection, string sql, long saveId)
    {
        var result = new List<KeyValuePair<long, object>>();
        using var c = connection.CreateCommand();
        c.CommandText = sql;
        c.Parameters.AddWithValue("$s", saveId);
        using var r = c.ExecuteReader();
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetValue(1)));
        return result;
    }
    static bool HasTable(SqliteConnection connection, string table)
    {
        using var c = connection.CreateCommand();
        c.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $t";
        c.Parameters.AddWithValue("$t", table);
        return c.ExecuteScalar() is not null;
    }
}

/// <summary>
/// Turns the client's cluster jewel node ids (what LocalExile saves as ClusterPassives) into the ids PoB gives the same
/// nodes. Both number a jewel's nodes by their PassiveTreeExpansionJewels template index: the client as
/// <c>block base + (index + start) % total</c> (halved on an expansion cell's compressed ring), adapted from LocalExile
/// ClusterJewelLayout (see NOTICE.md); PoB as <c>0x10000 + large index &lt;&lt; 6 + medium index &lt;&lt; 9 + size &lt;&lt; 4 +
/// index</c> (PassiveSpec:BuildSubgraph), with a jewel socket kept as its own tree node.
/// </summary>
sealed class ClusterLayout
{
    sealed record Template(int[] Small, int[] Notable, int[] Socket, int Total);
    sealed record Cell(ushort Node, int Size, int ClusterIndex, int? Parent, int[] Starts);

    readonly Dictionary<int, Template> templates;
    readonly Dictionary<int, Cell> cells;

    ClusterLayout(Dictionary<int, Template> templates, Dictionary<int, Cell> cells) => (this.templates, this.cells) = (templates, cells);

    public static ClusterLayout Load(string data)
    {
        var templates = new Dictionary<int, Template>();
        var cells = new Dictionary<int, Cell>();
        using var expansion = ClientData.TryReadTable(data, "PassiveTreeExpansionJewels");
        using var slots = ClientData.TryReadTable(data, "PassiveJewelSlots");
        using var skills = ClientData.TryReadTable(data, "PassiveSkills");
        if (expansion is null || slots is null || skills is null) return new(templates, cells);
        foreach (var row in expansion.RootElement.EnumerateArray())
            templates[Int(row, "PassiveTreeExpansionJewelSizesKey")] = new(Ints(row, "SmallIndices"), Ints(row, "NotableIndices"),
                Ints(row, "SocketIndices"), Int(row, "TotalIndices"));
        var passives = skills.RootElement.EnumerateArray().ToArray();
        int index = 0;
        foreach (var row in slots.RootElement.EnumerateArray())
        {
            int cell = index++;
            int passive = Int(row, "Slot", -1);
            if (passive < 0 || passive >= passives.Length) continue;
            int graph = Int(passives[passive], "PassiveSkillGraphId");
            if (graph is <= 0 or > ushort.MaxValue) continue;
            if (row.TryGetProperty("__col6", out var charm) && charm.ValueKind == JsonValueKind.True) continue;
            int? size = row.TryGetProperty("ClusterJewelSize", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
            int? parent = row.TryGetProperty("ReplacesSlot", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;
            cells[cell] = new((ushort)graph, size ?? -1, Int(row, "ClusterIndex"), parent, Ints(row, "StartIndices"));
        }
        return new(templates, cells);
    }

    /// <summary>The PoB ids of the allocated client cluster ids; <paramref name="unmapped"/> counts those no socketed
    /// cluster jewel's layout explains.</summary>
    public List<int> Map(IReadOnlyCollection<ushort> allocated, IEnumerable<(int Cell, ItemCatalog.BaseType? Base, CharacterImport.NativeItem Item)> jewels,
        ModCatalog mods, out int unmapped)
    {
        var byNative = new Dictionary<int, int>();
        foreach (var (cell, type, item) in jewels)
            if (type is not null && Layout(cell, type, item, mods) is { } layout)
                foreach (var (native, pob) in layout) byNative.TryAdd(native, pob);
        var result = new List<int>();
        unmapped = 0;
        foreach (ushort id in allocated)
            if (byNative.TryGetValue(id, out int pob)) result.Add(pob);
            else unmapped++;
        return result;
    }

    static int? SizeOf(ItemCatalog.BaseType type) => type.Id switch
    {
        "Metadata/Items/Jewels/JewelPassiveTreeExpansionLarge" => 2,
        "Metadata/Items/Jewels/JewelPassiveTreeExpansionMedium" => 1,
        "Metadata/Items/Jewels/JewelPassiveTreeExpansionSmall" => 0,
        _ => null,
    };

    int? Base(int cell)
    {
        if (!cells.TryGetValue(cell, out var c)) return null;
        if (c.Parent is null) return c.Size == 2 ? 39 * c.ClusterIndex : null;
        if (!cells.TryGetValue(c.Parent.Value, out var parent)) return null;
        if (parent.Parent is null && parent.Size == 2) return 39 * parent.ClusterIndex + 9 * c.ClusterIndex + 12;
        return Base(c.Parent.Value) is int up ? up + 6 : null;
    }

    /// <summary>PoB's subgraph id for a jewel in this cell, before its size and template index are added.</summary>
    int? PathOfBuildingId(int cell)
    {
        if (!cells.TryGetValue(cell, out var c)) return null;
        int own = c.Size switch { 2 => c.ClusterIndex << 6, 1 => c.ClusterIndex << 9, _ => 0 };
        if (c.Parent is null) return 0x10000 + own;
        return PathOfBuildingId(c.Parent.Value) is int up ? up + own : null;
    }

    /// <summary>Client id -> PoB id for every node the jewel in this cell creates (LocalExile ClusterJewelLayout.Build).</summary>
    Dictionary<int, int>? Layout(int cell, ItemCatalog.BaseType type, CharacterImport.NativeItem jewel, ModCatalog mods)
    {
        if (SizeOf(type) is not int size || !templates.TryGetValue(size, out var template) || !cells.TryGetValue(cell, out var c)) return null;
        if (c.Size < 0 || Base(cell) is not int block || PathOfBuildingId(cell) is not int pobBase) return null;
        int start = size < c.Starts.Length ? c.Starts[size] : 0;
        int total = template.Total;
        if (total <= 0) return null;

        var entries = new List<(string Stat, int Value, bool Local)>();
        foreach (var saved in jewel.Mods)
            if (mods.ById(saved.Id) is { } row)
                for (int i = 0; i < row.Stats.Count && i < saved.Values.Count; i++) entries.Add((row.Stats[i].Id, saved.Values[i], row.Stats[i].Local));
        int Local(string stat) => entries.Where(e => e.Local && e.Stat == stat).Sum(e => e.Value);
        int notables = entries.Count(e => e.Stat.StartsWith("local_affliction_notable_", StringComparison.Ordinal));
        int keystones = entries.Count(e => e.Stat.StartsWith("local_jewel_expansion_keystone_", StringComparison.Ordinal));
        int sockets = Math.Min(SocketCount(size, Local, entries), template.Socket.Length);
        int empty = Local("local_unique_jewel_grants_x_empty_passives");
        int nodes = empty > 0 ? empty + SocketCount(size, Local, entries)
            : size == 0 && keystones > 0 ? 1 : Math.Max(0, Local("local_jewel_expansion_passive_node_count"));
        bool compressed = c.Size != 2;
        int Offset(int index)
        {
            int position = ((index + start) % total + total) % total;
            return compressed ? position / 2 : position;
        }
        int nodeId = pobBase + (size << 4);
        var map = new Dictionary<int, int>();
        if (size == 0 && keystones == 1 && nodes == 1)
        {
            map[block + Offset(0)] = nodeId;
            return map;
        }

        var used = new HashSet<int>();
        bool middleOnly = size == 2 && sockets == 1 && template.Socket.Length > 2;
        var socketIndices = new List<int>();
        for (int i = 0; i < sockets; i++)
        {
            int socket = middleOnly ? template.Socket[2] : template.Socket[i];
            used.Add(socket);
            socketIndices.Add(socket);
        }
        int NotablePosition(int index) => size != 1 ? index
            : sockets == 0 && notables == 2 ? index switch { 6 => 4, 10 => 8, _ => index }
            : nodes == 4 ? index switch { 10 => 9, 2 => 3, _ => index } : index;
        int SmallPosition(int index) => size != 1 ? index
            : nodes == 4 ? index switch { 8 => 9, 4 => 3, _ => index }
            : nodes == 5 && index == 4 ? 3 : index;
        foreach (int index in template.Notable.Select(NotablePosition).Where(i => !used.Contains(i)).Take(notables).Order().ToArray())
        {
            used.Add(index);
            map.TryAdd(block + Offset(index), nodeId + index);
        }
        int smalls = Math.Max(0, nodes - sockets - (used.Count - sockets) - keystones);
        foreach (int index in template.Small.Select(SmallPosition).Where(i => !used.Contains(i)).Take(smalls).ToArray())
        {
            used.Add(index);
            map.TryAdd(block + Offset(index), nodeId + index);
        }
        // A socket stays its own tree node in PoB: the expansion cell whose position it opens.
        foreach (var (childCell, child) in cells.Where(kv => kv.Value.Parent == cell))
        {
            int order = size == 2 ? child.ClusterIndex switch { 1 => 2, 2 => 1, var i => i } : child.ClusterIndex;
            int? socket = middleOnly ? child.ClusterIndex == 1 ? template.Socket[2] : null
                : order >= 0 && order < sockets && order < template.Socket.Length ? template.Socket[order] : null;
            if (socket is int s) map.TryAdd(block + Offset(s), child.Node);
        }
        return map;
    }

    static int SocketCount(int size, Func<string, int> local, List<(string Stat, int Value, bool Local)> entries)
    {
        int over = local("local_jewel_expansion_jewels_count_override");
        if (over > 0) return over;
        if (size == 1 && entries.Any(e => e.Stat == "local_affliction_jewel_display_small_nodes_grant_nothing" && e.Value != 0)) return 0;
        int sizeSockets = size switch { 2 => 2, 1 => 1, _ => 0 };
        int enchanted = local("local_jewel_expansion_jewels_count");
        return enchanted > 0 ? Math.Min(enchanted, sizeSockets) : sizeSockets;
    }

    static int Int(JsonElement row, string name, int fallback = 0) =>
        row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;
    static int[] Ints(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind == JsonValueKind.String && v.GetString() is { } text)
        {
            using var doc = JsonDocument.Parse(text);
            return [.. doc.RootElement.EnumerateArray().Select(e => e.GetInt32())];
        }
        return v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(e => e.GetInt32())] : [];
    }
}
