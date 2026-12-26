using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;

/// <summary>
/// Names modifiers from the text PoB shows for them. mod-text.json (scripts/generate-mod-text.py) holds PoB's lines by
/// Mods.dat Id, so a line is matched by its wording with the numbers ignored, and several lines can be one hybrid
/// modifier. The numbers then become stat values: exactly when a displayed roll is the stat's own range, otherwise in
/// proportion to it, because the text can show a stat in other units (40 per mille of leech reads 0.4%).
/// </summary>
sealed class ModText(IReadOnlyDictionary<string, string[]> entries)
{
    internal sealed record Line(ModSection Section, string Text);

    /// <summary>A modifier for these indices of the given lines. OutsideRoll: a value beyond the native roll, which
    /// catalysts and magnitude modifiers can cause; the value is kept. Astray: numbers
    /// that say nothing about the stats, with the game's in their place.
    /// Untold: the stats that no number says anything about; they have the game's value.
    /// Unread: the text has a fixed number that no stat took.</summary>
    internal sealed record Found(ItemMod Mod, IReadOnlyList<int> Lines, bool OutsideRoll,
        IReadOnlyList<(double Now, double Was)> Astray, IReadOnlyList<int> Untold, bool Unread)
    {
        public bool Lost => Astray.Count > 0;
    }

    /// <summary>What a text says of a modifier. Precision: how far each value can be from what the server saves, as the text
    /// can show a stat in larger units. Shown: the number itself, for a fixed value in units the game has for it.</summary>
    internal sealed record Reading(IReadOnlyList<int> Values, IReadOnlyList<double> Precision, IReadOnlyList<double?> Shown, IReadOnlyList<int> Untold, IReadOnlyList<int> Lines);

    sealed record Entry(string Id, string[] Lines);
    sealed record Token(double Low, double High)
    {
        public bool Holds(double value) => value >= Math.Min(Low, High) - 1e-6 && value <= Math.Max(Low, High) + 1e-6;
        public double Distance(double value) => Math.Max(0, Math.Max(Math.Min(Low, High) - value, value - Math.Max(Low, High)));
    }
    sealed record Candidate(Entry Entry, ModCatalog.Mod Mod, ModSection Section, int[] Lines, int[] Values, bool Outside, double Distance, (double, double)[] Astray, int[] Untold, bool Unread, double[] Precision, double?[] Shown);

    static readonly Regex Number = new(@"([+-]?)\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)|[+-]?\d+(?:\.\d+)?", RegexOptions.CultureInvariant);
    static readonly Lazy<ModText> Bundled = new(() => new(Read<Dictionary<string, string[]>>("mod-text.json")));

    static T Read<T>(string name)
    {
        using var stream = typeof(ModText).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The bundled {name} is missing.");
        return JsonSerializer.Deserialize<T>(stream)!;
    }

    public static ModText Embedded => Bundled.Value;

    readonly Lazy<ILookup<string, Entry>> byWording = new(() => entries
        .Select(e => new Entry(e.Key, e.Value))
        .SelectMany(e => e.Lines.Select(l => (Wording: Wording(l), Entry: e))).ToLookup(p => p.Wording, p => p.Entry));

    // Capitals differ between PoB's trade-derived text and its mod data ("All Lightning" and "all Lightning").
    internal static string Wording(string line) => Number.Replace(line, "#").ToLowerInvariant();

    static double Parse(string value) => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

    static IEnumerable<Token> Tokens(string line) => Number.Matches(line).Select(m =>
    {
        if (!m.Groups[2].Success) { double value = Parse(m.Value); return new Token(value, value); }
        int sign = m.Groups[1].Value == "-" ? -1 : 1;
        return new Token(sign * Parse(m.Groups[2].Value), sign * Parse(m.Groups[3].Value));
    });

    internal static IEnumerable<double> Numbers(string line) => Tokens(line).SelectMany(t => new[] { t.Low, t.High });

    static IEnumerable<double> Values(string line) => Number.Matches(line).Select(m => Parse(m.Value));

    /// <summary>The best modifiers for these lines. Each line is used at most once; a line no modifier fits is left out.</summary>
    public IReadOnlyList<Found> Resolve(IReadOnlyList<Line> lines, ItemCatalog.BaseType type, Item item, ModCatalog mods, ModdedMods? modded = null,
        IReadOnlySet<(ModSection Section, string Id)>? own = null)
    {
        var candidates = new List<Candidate>();
        var seen = new HashSet<(string, ModSection)>();
        foreach (var line in lines)
            foreach (var entry in byWording.Value[Wording(line.Text)])
                if (seen.Add((entry.Id, line.Section)) && mods.ById(entry.Id) is { } mod && modded?.Keeps(mod) != false && Match(entry, mod, line.Section, lines) is { } candidate)
                    candidates.Add(candidate);
        var used = new HashSet<int>();
        var result = new List<Found>();
        // What a modifier does outranks how well its roll fits: "+397 to Armour" on a body armour is the item's own armour
        // even when a catalyst lifts it past every local roll, and an in-range global armour stat would be a different item.
        // Before all of that come the modifiers a unique is known to have: two of its lines can read as a hybrid of the game.
        foreach (var candidate in candidates.OrderByDescending(c => own?.Contains((c.Section, c.Mod.Id.ToLowerInvariant())) == true)
            .ThenByDescending(c => DomainFit(c.Mod, type)).ThenByDescending(c => LocalFit(c.Mod, type))
            .ThenByDescending(c => SectionFits(c.Mod, c.Section, item))
            .ThenBy(c => c.Outside).ThenByDescending(c => c.Lines.Length).ThenBy(c => c.Distance)
            .ThenBy(c => c.Mod.Stats.Sum(s => Math.Abs((long)s.Max - s.Min)))
            .ThenByDescending(c => c.Mod.WeightFor(type.Tags) > 0).ThenByDescending(c => c.Mod.Level).ThenBy(c => c.Mod.Id, StringComparer.Ordinal))
        {
            if (candidate.Lines.Any(used.Contains)) continue;
            used.UnionWith(candidate.Lines);
            result.Add(new(new(candidate.Section, candidate.Mod.Hash, candidate.Values), candidate.Lines, candidate.Outside, candidate.Astray, candidate.Untold, candidate.Unread));
        }
        return result;
    }

    // No item has as many lines of one wording as it takes to get here.
    const int MostReadings = 1000;

    /// <summary>All that these lines can say of one of the game's modifiers, each choice of lines once: another stat can have the
    /// same wording, in a line of its own. None when they don't have it.</summary>
    public IEnumerable<Reading> Readings(ModCatalog.Mod mod, ModSection section, IReadOnlyList<Line> lines)
    {
        if (!entries.TryGetValue(mod.Id, out var texts)) yield break;
        var entry = new Entry(mod.Id, texts);
        string[] wordings = [.. texts.Select(Wording)];
        string?[] own = [.. lines.Select(l => l.Section == section ? Wording(l.Text) : null)];
        int[][] places = [.. wordings.Select(w => Enumerable.Range(0, own.Length).Where(i => own[i] == w).ToArray())];
        // Without a line for each text there is nothing to choose.
        if (Enumerable.Range(0, wordings.Length).Any(i => places[i].Length < wordings.Count(w => w == wordings[i]))) yield break;
        var chosen = new int[wordings.Length];
        foreach (bool _ in Choices(0).Take(MostReadings))
            if (Read(entry, mod, section, [.. chosen], lines) is { } found) yield return new(found.Values, found.Precision, found.Shown, found.Untold, found.Lines);

        // Two texts of the modifier with one wording take two lines, in either order. There is a line for each, so every choice ends in one.
        IEnumerable<bool> Choices(int at)
        {
            if (at == chosen.Length) { yield return true; yield break; }
            foreach (int place in places[at])
            {
                if (Array.IndexOf(chosen, place, 0, at) >= 0) continue;
                chosen[at] = place;
                foreach (bool choice in Choices(at + 1)) yield return choice;
            }
        }
    }

    // A modifier's Domain says which items it belongs to; 9 is the crafting bench's. Wording alone can repeat across them.
    static int DomainFit(ModCatalog.Mod mod, ItemCatalog.BaseType type) => mod.Domain == type.ModDomain ? 2 : mod.Domain == 9 ? 1 : 0;

    // Weapons, armour and flasks carry their own local stats. Elsewhere the same wording is the global stat.
    static int LocalFit(ModCatalog.Mod mod, ItemCatalog.BaseType type)
    {
        int local = mod.Stats.Count(s => s.Local);
        return type.Components.Contains("Armour") || type.Components.Contains("Weapon") || type.Components.Contains("Flask") ? local : -local;
    }

    // Rare and magic explicit lines are prefixes and suffixes. A unique's own modifiers can share their wording.
    static bool SectionFits(ModCatalog.Mod mod, ModSection section, Item item) => section switch
    {
        ModSection.Enchant => mod.GenerationType == 10,
        ModSection.Implicit => mod.GenerationType is not (1 or 2),
        ModSection.Explicit => item.Rarity == ItemRarity.Unique || mod.GenerationType is 1 or 2,
        _ => true,
    };

    static Candidate? Match(Entry entry, ModCatalog.Mod mod, ModSection section, IReadOnlyList<Line> lines)
    {
        var chosen = new List<int>();
        foreach (string text in entry.Lines)
        {
            string wording = Wording(text);
            int index = Enumerable.Range(0, lines.Count).FirstOrDefault(i => !chosen.Contains(i) && lines[i].Section == section && Wording(lines[i].Text) == wording, -1);
            if (index < 0) return null;
            chosen.Add(index);
        }
        return Read(entry, mod, section, [.. chosen], lines);
    }

    static Candidate? Read(Entry entry, ModCatalog.Mod mod, ModSection section, int[] chosen, IReadOnlyList<Line> lines)
    {
        var tokens = entry.Lines.SelectMany(Tokens).ToArray();
        var numbers = chosen.SelectMany(i => Values(lines[i].Text)).ToArray();
        if (tokens.Length != numbers.Length) return null;
        return StatValues(mod, tokens, numbers) is var (values, astray, untold, unread, precision, shown) ? new(entry, mod, section, chosen, values,
            Enumerable.Range(0, tokens.Length).Any(i => !tokens[i].Holds(numbers[i])),
            Enumerable.Range(0, tokens.Length).Sum(i => tokens[i].Distance(numbers[i])), astray, untold, unread, precision, shown) : null;
    }

    // From scripts/generate-mod-text.py: by stat, how many of what is saved are 1 of what is shown, and the decimals it is rounded to.
    static readonly Lazy<Dictionary<string, Dictionary<int, int?>>> Units = new(() => Read<Dictionary<string, Dictionary<int, int?>>>("stat-units.json"));

    /// <summary>How many of what the server saves are 1 of the number shown for it, and how far that number can be off. Null when
    /// it can't be the stat's: the game shows few stats in other units, and any number can be a tenth of another by chance.</summary>
    internal static (double Per, double Near)? Unit(ModCatalog.ModStat stat, double shown) => Unit(stat.Id, stat.Min, shown);

    static (double Per, double Near)? Unit(string stat, double saved, double shown)
    {
        saved = Math.Abs(saved);
        shown = Math.Abs(shown);
        if (saved == 0 || shown == 0) return null;
        if (Math.Abs(saved - shown) < 1e-6) return (1, 1e-6);
        foreach (var (unit, decimals) in Units.Value.GetValueOrDefault(stat) ?? [])
        {
            // 320 for each minute is 5.3 for each second. Without decimals the rest can be cut off.
            double near = decimals switch { null => 1e-6, 0 => 1, int some => 0.5 * Math.Pow(10, -some) + 1e-6 };
            if (Math.Abs(saved / unit - shown) < near) return (unit, near);
        }
        return null;
    }

    /// <summary>Whether this is the number shown for a value of the stat in one of its units. Where the game doesn't round,
    /// a crafted item still has two decimals.</summary>
    internal static bool Shows(string stat, long value, double number) => (Units.Value.GetValueOrDefault(stat) ?? []).Any(u =>
    {
        double shown = Math.Abs((double)value) / u.Key, off = Math.Abs(shown - Math.Abs(number));
        return u.Value switch
        {
            null => off < 0.005 + 1e-9,
            0 => off < 1,
            int decimals => Math.Abs(Math.Round(shown, decimals, MidpointRounding.AwayFromZero) - Math.Abs(number)) < 1e-6,
        };
    });

    // A chance of 100% that the text doesn't show is none of its numbers: "Cast Level 20 Fire Burst on Hit".
    static bool Unshown(ModCatalog.ModStat stat) => stat.Min == 100 && stat.Id.Contains('%') && !Units.Value.ContainsKey(stat.Id);

    static (int[] Values, (double, double)[] Astray, int[] Untold, bool Unread, double[] Precision, double?[] Shown)? StatValues(ModCatalog.Mod mod, Token[] tokens, double[] numbers)
    {
        var free = Enumerable.Range(0, tokens.Length).ToList();
        var values = new int?[mod.Stats.Count];
        var precision = new double[mod.Stats.Count];
        var shown = new double?[mod.Stats.Count];
        // Null: more than an item can save.
        static int? Whole(double value) => Math.Round(value, MidpointRounding.AwayFromZero) is >= int.MinValue and <= int.MaxValue and var whole ? (int)whole : null;
        // Texts have one decimal or more in larger units, and both the range and the roll in it are rounded.
        static double Within(double scale) => Math.Abs(scale) > 1 + 1e-6 ? Math.Abs(scale) * 0.0999 : 0;
        // For a roll of the server where the game has one number: the range and the roll in it are rounded to the decimals of the
        // text, which are two where the game doesn't round. Seconds have fewer on an item.
        static double Off((double Per, double Near) unit) => unit.Per * (unit.Near > 1e-5 ? 2 * unit.Near : unit.Per > 100 ? 0.0999 : 0.01) + 0.5;
        // A displayed range equal to the stat's, or its negative ("reduced" shows a negative stat as a positive number).
        for (int s = 0; s < values.Length; s++)
        {
            var stat = mod.Stats[s];
            if (stat.Min == stat.Max) continue;
            foreach (int sign in new[] { 1, -1 })
            {
                int token = free.FirstOrDefault(i => tokens[i].Low != tokens[i].High && Same(tokens[i], stat, sign), -1);
                if (token < 0) continue;
                if (Whole(sign * numbers[token]) is not { } value) return null;
                values[s] = value; free.Remove(token);
                break;
            }
        }
        // Anything else that varies is the next varying number, in proportion to its displayed range.
        for (int s = 0; s < values.Length; s++)
        {
            var stat = mod.Stats[s];
            if (values[s] is not null || stat.Min == stat.Max) continue;
            int token = free.FirstOrDefault(i => tokens[i].Low != tokens[i].High, -1);
            if (token < 0) return null;
            double scale = (stat.Max - (double)stat.Min) / (tokens[token].High - tokens[token].Low);
            double result = stat.Min + scale * (numbers[token] - tokens[token].Low);
            precision[s] = Within(scale);
            // Both ends of the range are rounded, which adds up outside of it. There it is the unit that counts.
            if (!tokens[token].Holds(numbers[token]) && Unit(stat.Id, stat.Min, tokens[token].Low) is { Per: > 1 } low
                && Unit(stat.Id, stat.Max, tokens[token].High) is { } high && low == high)
            {
                scale = low.Per * Math.Sign(stat.Min) * Math.Sign(tokens[token].Low);
                (result, precision[s]) = (scale * numbers[token], Math.Max(Within(low.Per), low.Per * low.Near));
            }
            if (Whole(result) is not { } value) return null;
            values[s] = value; free.Remove(token);
        }
        // A fixed number that is not the game's: a catalyst or a server's mod raised it.
        for (int s = 0; s < values.Length; s++)
        {
            var stat = mod.Stats[s];
            if (values[s] is not null || stat.Min == 0) continue;
            foreach (int sign in new[] { 1, -1 })
            {
                int token = free.FirstOrDefault(i => tokens[i].Low == tokens[i].High && Math.Abs(sign * tokens[i].Low - stat.Min) < 1e-6, -1);
                if (token < 0) continue;
                if (Whole(sign * numbers[token]) is not { } value) return null;
                values[s] = value; free.Remove(token);
                break;
            }
        }
        // The only one left can be in other units: 20 seconds for 20000.
        bool Changed(int token) => Math.Abs(numbers[token] - tokens[token].Low) > 1e-6;
        int[] changed = [.. free.Where(i => tokens[i].Low == tokens[i].High && Changed(i))];
        bool Hidden(int s) => values[s] is null && Unshown(mod.Stats[s]);
        bool InUnits(int s, int token) => Unit(mod.Stats[s], tokens[token].Low) is { Per: > 1 };
        int[] left = [.. Enumerable.Range(0, values.Length).Where(s => values[s] is null && mod.Stats[s].Min != 0 && !Hidden(s))];
        // Of several, the one whose units the text has: some do things that no number is about.
        if (left.Length > 1 && free.Where(i => tokens[i].Low == tokens[i].High).ToArray() is [var single] && left.Where(s => InUnits(s, single)).ToArray() is [var inUnits]) left = [inUnits];
        // Next to such a chance the number can also be of nothing here.
        bool alone = !Enumerable.Range(0, values.Length).Any(Hidden);
        if (changed is [var last] && left is [var only] && tokens[last].Low != 0 && (alone || InUnits(only, last)))
        {
            // The unit itself where it is known: the game's own number is rounded too, 20 for each minute is 0.3 for each second.
            var unit = Unit(mod.Stats[only], tokens[last].Low);
            double scale = unit is { } known ? known.Per * Math.Sign(mod.Stats[only].Min) * Math.Sign(tokens[last].Low) : mod.Stats[only].Min / tokens[last].Low;
            // The same as before: the number is of something else, or too close to tell.
            if (Whole(scale * numbers[last]) is { } value && value != mod.Stats[only].Min)
            { values[only] = value; free.Remove(last); (precision[only], shown[only]) = unit is { Per: > 1 } larger ? (Off(larger), (double?)numbers[last]) : (Within(scale), null); }
        }
        // Or still the game's number, in other units: 1.6% for a leech of 160.
        else if (left is [var same] && free.Where(i => tokens[i].Low == tokens[i].High).ToArray() is [var number] && !Changed(number) && tokens[number].Low != 0
            && Unit(mod.Stats[same], tokens[number].Low) is { Per: > 1 } own) { values[same] = mod.Stats[same].Min; free.Remove(number); (precision[same], shown[same]) = (Off(own), numbers[number]); }
        int[] untold = [.. Enumerable.Range(0, values.Length).Where(s => values[s] is null)];
        foreach (int s in untold) values[s] = mod.Stats[s].Min;
        return ([.. values.Select(v => v!.Value)], [.. free.Where(i => tokens[i].Low == tokens[i].High && Changed(i)).Select(i => (numbers[i], tokens[i].Low))], untold,
            free.Any(i => tokens[i].Low == tokens[i].High), precision, shown);
    }

    /// <summary>
    /// The lines PoB shows for a native modifier with these stat values: the inverse of <see cref="Resolve"/>. Each stat
    /// takes the token <see cref="StatValues"/> would read it from (its own range, or the next varying number), and its
    /// value is written there: as is for its own range or one of the same size whose roll bounds differ, divided by the
    /// scale for a number shown in other units (0.2-0.4% for 20-40), in proportion otherwise. A fixed number stays as PoB
    /// wrote it unless a fixed stat of the same size says otherwise. A line whose stats are all zero is left out, as the game hides it. Null: PoB has no text for
    /// the modifier.
    /// </summary>
    public IReadOnlyList<string>? Render(ModCatalog.Mod mod, IReadOnlyList<int> values)
    {
        if (!entries.TryGetValue(mod.Id, out var lines)) return null;
        var tokens = lines.SelectMany(Tokens).ToArray();
        // Per token: the stat written there and the factor its value is shown with (NaN: in proportion to the ranges).
        var stat = Enumerable.Repeat(-1, tokens.Length).ToArray();
        var sign = new double[tokens.Length];
        var free = Enumerable.Range(0, tokens.Length).ToList();
        int count = Math.Min(mod.Stats.Count, values.Count);
        var assigned = new bool[count];
        for (int s = 0; s < count; s++)
        {
            var row = mod.Stats[s];
            if (row.Min == row.Max) continue;
            foreach (int direction in new[] { 1, -1 })
            {
                int token = free.FirstOrDefault(i => tokens[i].Low != tokens[i].High && Same(tokens[i], row, direction), -1);
                if (token < 0) continue;
                (stat[token], sign[token], assigned[s]) = (s, direction, true); free.Remove(token);
                break;
            }
        }
        for (int s = 0; s < count; s++)
        {
            var row = mod.Stats[s];
            if (assigned[s] || row.Min == row.Max) continue;
            int token = free.FirstOrDefault(i => tokens[i].Low != tokens[i].High, -1);
            if (token < 0) break;
            (stat[token], sign[token], assigned[s]) = (s, Scale(tokens[token], row), true); free.Remove(token);
        }
        // A stat shown on multiple lines (flask Bleed/Corrupted Blood and Chill/Freeze immunity suffixes).
        foreach (int token in free.Where(i => tokens[i].Low != tokens[i].High).ToList())
        {
            for (int s = 0; s < count; s++)
            {
                var row = mod.Stats[s];
                if (!assigned[s] || row.Min == row.Max) continue;
                int direction = Same(tokens[token], row, 1) ? 1 : Same(tokens[token], row, -1) ? -1 : 0;
                if (direction == 0) continue;
                (stat[token], sign[token]) = (s, direction); free.Remove(token);
                break;
            }
        }
        // A fixed stat shown as the same fixed number (a unique's "+30% to Quality of Socketed Gems") takes its saved value.
        for (int s = 0; s < count; s++)
        {
            var row = mod.Stats[s];
            if (assigned[s] || row.Min != row.Max || row.Min == 0) continue;
            foreach (int direction in new[] { 1, -1 })
            {
                int token = free.FirstOrDefault(i => tokens[i].Low == tokens[i].High && Math.Abs(direction * tokens[i].Low - row.Min) < 1e-6, -1);
                if (token < 0) continue;
                (stat[token], sign[token], assigned[s]) = (s, direction, true); free.Remove(token);
                break;
            }
        }

        var result = new List<string>();
        int next = 0;
        foreach (string line in lines)
        {
            int written = 0, zero = 0;
            string text = Number.Replace(line, match =>
            {
                int t = next++;
                if (stat[t] < 0) return match.Value;
                var row = mod.Stats[stat[t]];
                int value = values[stat[t]];
                written++;
                if (value == 0) zero++;
                double shown;
                if (!double.IsNaN(sign[t])) shown = sign[t] * value;
                else
                {
                    bool inverted = (tokens[t].Low + tokens[t].High < 0) != ((long)row.Min + row.Max < 0);
                    double share = (value - (double)row.Min) / (row.Max - (double)row.Min);
                    shown = inverted
                        ? tokens[t].High - (tokens[t].High - tokens[t].Low) * share
                        : tokens[t].Low + (tokens[t].High - tokens[t].Low) * share;
                }
                return Format(shown, Decimals(match.Value), match.Value.StartsWith('+'));
            });
            if (written > 0 && zero == written) continue;
            result.Add(text);
        }
        return result;
    }

    /// <summary>
    /// The factor a stat's value is shown with on a token whose range is not its own: the unit conversion when both
    /// bounds scale by the same factor, plus or minus one when the numbers are the same size (the roll bounds of this
    /// client and PoB's text differ), NaN when the value can only be mapped in proportion.
    /// </summary>
    static double Scale(Token token, ModCatalog.ModStat stat)
    {
        double smin = Math.Min(stat.Min, stat.Max), smax = Math.Max(stat.Min, stat.Max);
        foreach (int direction in new[] { 1, -1 })
        {
            double low = Math.Min(direction * token.Low, direction * token.High);
            double high = Math.Max(direction * token.Low, direction * token.High);
            if (high == 0 || low == 0 || smax == 0) continue;
            double factor = high / smax;
            if (factor > 0 && Math.Abs(low - smin * factor) < 1e-6 * Math.Max(1, Math.Abs(low))) return direction * factor;
        }
        double tokenSize = Math.Max(Math.Abs(token.Low), Math.Abs(token.High)), statSize = Math.Max(Math.Abs(stat.Min), Math.Abs(stat.Max));
        if (tokenSize == 0 || statSize == 0 || statSize > tokenSize * 2 || tokenSize > statSize * 2) return double.NaN;
        bool tokenNegative = token.Low + token.High < 0, statNegative = stat.Min + stat.Max < 0;
        int sign = tokenNegative == statNegative ? 1 : -1;
        // Truncated unit scaling (e.g. 150% spell suppression: 9..10 -> 13..15) shifts both bounds in the same direction.
        double lo = Math.Min(sign * token.Low, sign * token.High), hi = Math.Max(sign * token.Low, sign * token.High);
        if (smin != 0 && smax != 0 && Math.Sign(lo) == Math.Sign(smin) && Math.Sign(hi) == Math.Sign(smax))
        {
            double rLow = lo / smin, rHigh = hi / smax;
            if ((rLow > 1.25 && rHigh > 1.25) || (rLow < 0.8 && rHigh < 0.8)) return double.NaN;
        }
        return sign;
    }

    static int Decimals(string token) => Regex.Matches(token, @"\.(\d+)").Select(m => m.Groups[1].Length).DefaultIfEmpty(0).Max();

    static string Format(double value, int decimals, bool plus)
    {
        double rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0; // no "-0"
        string text = rounded.ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);
        return plus && rounded >= 0 ? "+" + text : text;
    }

    static bool Same(Token token, ModCatalog.ModStat stat, int sign)
    {
        double low = Math.Min(sign * token.Low, sign * token.High), high = Math.Max(sign * token.Low, sign * token.High);
        return Math.Abs(low - Math.Min(stat.Min, stat.Max)) < 1e-6 && Math.Abs(high - Math.Max(stat.Min, stat.Max)) < 1e-6;
    }
}
