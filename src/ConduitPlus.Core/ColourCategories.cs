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
            rows = [.. rows.Order(StringComparer.OrdinalIgnoreCase).ThenBy(s => s, StringComparer.Ordinal)];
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
        if (scheme.Kind == PaletteKind.Categorical && scheme.Name == "Custom" && ordinary > scheme.Colours.Length)
            messages.Add(new(ColourMessageLevel.Remark, $"Custom palette has {scheme.Colours.Length} colours; {ordinary - scheme.Colours.Length} more generated to match."));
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
    /// Hashes each name (FNV-1a, 32-bit, UTF-8) into a fixed pool of palette colours, resolving collisions by
    /// linear probing in (slot, name) order. A category keeps its colour when others are filtered out unless it
    /// had probed past one of them; active categories never share a colour.
    /// </summary>
    private static string[] HashedColours(string[] names, ColourPalette scheme)
    {
        var size = Math.Min(ColourPalette.MaximumCount, Math.Max(24, names.Length * 2));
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

    /// <summary>FNV-1a 32-bit hash of the UTF-8 name: the same on every machine and run.</summary>
    public static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text)) { hash ^= b; hash *= 16777619u; }
        return hash;
    }
}
