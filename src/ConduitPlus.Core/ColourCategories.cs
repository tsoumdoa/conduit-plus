using System.Globalization;

namespace ConduitPlus.Core;

public sealed record ColourCategoriesResult(string[] Colours, CardSpec Legend, string[] Categories,
    string[] CategoryColours, string[] GroupKeys, string[][] Members, ColourMessage[] Messages);

/// <summary>How colours are assigned when Order is not wired.</summary>
public enum CategoryAssignMode
{
    /// <summary>Legend rows and colours follow the order categories first appear.</summary>
    FirstAppearance,
    /// <summary>Legend rows and colours follow category names, case-insensitively.</summary>
    Alphabetical,
    /// <summary>Each name hashes to a fixed palette slot, so filtering keeps the remaining colours.</summary>
    StableHash,
}

public static class ColourCategories
{
    private static string Category(string? s) => string.IsNullOrWhiteSpace(s) ? "No data" : s;

    public static ColourCategoriesResult Create(IReadOnlyList<string?> categories, IReadOnlyList<string?>? keys = null,
        IReadOnlyList<string>? palette = null, IReadOnlyList<string?>? order = null, string title = "Legend",
        bool showCounts = true, string id = "colour-categories", Slot? slot = null, string groupNamespace = "colour-categories",
        CategoryAssignMode assignMode = CategoryAssignMode.FirstAppearance)
    {
        var messages = new List<ColourMessage>();
        var scheme = Palettes.Resolve(palette, "Programme", messages);
        var ordered = order is { Count: > 0 };
        var items = categories.Select(Category).ToArray();
        var rows = (order ?? []).Select(Category).ToList();
        if (rows.Distinct(StringComparer.Ordinal).Count() != rows.Count) throw new ArgumentException("Order must contain unique categories.");
        var extra = items.Distinct(StringComparer.Ordinal).Except(rows, StringComparer.Ordinal).ToArray();
        var unlisted = extra.Where(s => s != "No data").ToArray();
        if (order is { Count: > 0 } && unlisted.Length > 0)
            messages.Add(new(ColourMessageLevel.Warning, $"{unlisted.Length} {(unlisted.Length == 1 ? "category is" : "categories are")} not in Order ({string.Join(", ", unlisted.Take(2).Select(s => $"'{s}'"))}); added after the listed ones."));
        rows.AddRange(extra);
        if (!ordered && assignMode == CategoryAssignMode.Alphabetical)
            rows = [.. rows.OrderBy(s => s, Comparer<string>.Create(CompareNatural))];
        if (rows.Remove("No data")) rows.Add("No data");
        if (rows.Count == 0) throw new ArgumentException("Connect Categories (or set Order).");
        var ordinary = rows.Count(s => s != "No data");
        string[] ordinaryColours;
        if (scheme.Kind != PaletteKind.Categorical)
            ordinaryColours = Enumerable.Range(0, ordinary).Select(i => scheme.ColourAt(ordinary <= 1 ? .5 : (double)i / (ordinary - 1))).ToArray();
        else if (ordinary > ColourPalette.MaximumCount)
        {
            var distinct = scheme.Take(ColourPalette.MaximumCount);
            ordinaryColours = Enumerable.Range(0, ordinary).Select(i => distinct[i % distinct.Length]).ToArray();
            messages.Add(new(ColourMessageLevel.Warning, $"{ordinary} categories but only {ColourPalette.MaximumCount} distinct colours; colours repeat from '{rows[ColourPalette.MaximumCount]}'."));
        }
        else if (!ordered && assignMode == CategoryAssignMode.StableHash)
            ordinaryColours = HashedColours(rows.Where(s => s != "No data").ToArray(), scheme);
        else ordinaryColours = scheme.Take(ordinary);
        var colours = new string[rows.Count];
        for (int i = 0, next = 0; i < rows.Count; i++) colours[i] = rows[i] == "No data" ? Palettes.Missing : ordinaryColours[next++];
        if (scheme.Kind == PaletteKind.Categorical && scheme.Name == "Custom")
        {
            var seeds = scheme.Colours.ToHashSet(StringComparer.Ordinal);
            var generated = ordinaryColours.Count(c => !seeds.Contains(c));
            if (generated > 0)
                messages.Add(new(ColourMessageLevel.Remark, $"Custom palette has {scheme.Colours.Length} colours; {generated} more generated to match."));
        }
        if (scheme.Kind == PaletteKind.Categorical && ordinary > 24 && ordinary <= ColourPalette.MaximumCount)
            messages.Add(new(ColourMessageLevel.Remark, $"{ordinary} categories: colours beyond 24 are harder to distinguish at a glance."));
        if (scheme.Kind != PaletteKind.Categorical && !ordered && assignMode != CategoryAssignMode.Alphabetical)
            messages.Add(new(scheme.Kind == PaletteKind.Status ? ColourMessageLevel.Warning : ColourMessageLevel.Remark, $"{scheme.Name} is an ordered palette. Wire Order, best first, so colours do not follow data order."));
        if (keys is not null && keys.Count != items.Length)
            throw new ArgumentException($"Keys has {keys.Count} {(keys.Count == 1 ? "item" : "items")} and Categories has {items.Length}; wire one key per item.");
        if (keys is not null)
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                if (string.IsNullOrWhiteSpace(key) || CardMeasure.IsReserved(key)) throw new ArgumentException($"Keys item [{i}] must be nonblank and non-reserved.");
                if (seen.TryGetValue(key, out var category) && category != items[i]) throw new ArgumentException($"Member key '{key}' occurs in different categories.");
                seen[key] = items[i];
            }
        }
        var groupKeys = keys is null ? [] : rows.Select(s => $"{title}:{s}@{groupNamespace}").ToArray();
        if (keys is not null && groupKeys.FirstOrDefault(g => keys.Contains(g, StringComparer.Ordinal)) is { } collision)
            throw new ArgumentException($"Generated group key '{collision}' collides with a member key.");
        var members = keys is null ? [] : rows.Select(s => items.Select((category, i) => (category, i)).Where(x => x.category == s)
            .Select(x => keys[x.i]!).Distinct(StringComparer.Ordinal).ToArray()).ToArray();
        var groups = GroupInputs.Create(groupKeys, rows.Count, keys is not null, keys is null ? null : members.Select((m, i) => new MemberInputBranch($"{{{i}}}", m)).ToArray());
        var counts = rows.Select((s, i) => keys is null ? items.Count(c => c == s) : members[i].Length).ToArray();
        var legend = new CardSpec { Id = id, Kind = CardKind.Legend, Title = title, Labels = rows.ToArray(), Colors = colours,
            Keys = groupKeys, Groups = groups, WiredSlot = slot,
            ValueLabels = showCounts && !counts.All(n => n == 1) ? counts.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray() : [] };
        legend.Validate();
        var lookup = rows.Select((s, i) => (s, colour: colours[i])).ToDictionary(x => x.s, x => x.colour, StringComparer.Ordinal);
        return new(items.Select(s => lookup[s]).ToArray(), legend, rows.ToArray(), colours, groupKeys, members, messages.ToArray());
    }

    /// <summary>
    /// Hashes each name (FNV-1a, 32-bit, UTF-8) into a fixed 256-colour palette pool, resolving collisions by
    /// linear probing in (slot, name) order. Because the pool size is fixed, filtering never resizes or reshuffles
    /// unrelated slots; a surviving category keeps its colour unless it had probed past a removed category.
    /// </summary>
    private static string[] HashedColours(string[] names, ColourPalette scheme)
    {
        const int size = ColourPalette.MaximumCount;
        var pool = scheme.Take(size);
        var used = new bool[size];
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, home) in names.Select(n => (n, (int)(Fnv1a(n) % (uint)size))).OrderBy(x => x.Item2).ThenBy(x => x.n, StringComparer.Ordinal))
        {
            var slot = home;
            while (used[slot]) slot = (slot + 1) % size;
            used[slot] = true;
            assigned[name] = pool[slot];
        }
        return names.Select(n => assigned[n]).ToArray();
    }

    private static int CompareNatural(string a, string b)
    {
        int ia = 0, ib = 0, zeroTieBreak = 0;
        while (ia < a.Length && ib < b.Length)
        {
            var ca = a[ia]; var cb = b[ib];
            if (IsAsciiDigit(ca) && IsAsciiDigit(cb))
            {
                int endA = ia, endB = ib;
                while (endA < a.Length && IsAsciiDigit(a[endA])) endA++;
                while (endB < b.Length && IsAsciiDigit(b[endB])) endB++;
                int nzA = ia, nzB = ib;
                while (nzA < endA && a[nzA] == '0') nzA++;
                while (nzB < endB && b[nzB] == '0') nzB++;
                var lenCmp = (endA - nzA).CompareTo(endB - nzB);
                if (lenCmp != 0) return lenCmp;
                while (nzA < endA)
                {
                    var d = a[nzA++].CompareTo(b[nzB++]);
                    if (d != 0) return d;
                }
                if (zeroTieBreak == 0) zeroTieBreak = (endA - ia).CompareTo(endB - ib);
                ia = endA; ib = endB;
                continue;
            }
            var fold = char.ToUpperInvariant(ca).CompareTo(char.ToUpperInvariant(cb));
            if (fold != 0) return fold;
            ia++; ib++;
        }
        if (ia < a.Length || ib < b.Length) return ia == a.Length ? -1 : 1;
        return zeroTieBreak != 0 ? zeroTieBreak : StringComparer.Ordinal.Compare(a, b);
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    /// <summary>FNV-1a 32-bit hash of the UTF-8 name: the same on every machine and run.</summary>
    public static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text)) { hash ^= b; hash *= 16777619u; }
        return hash;
    }
}
