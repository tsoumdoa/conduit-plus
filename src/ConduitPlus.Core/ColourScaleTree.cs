namespace ConduitPlus.Core;

/// <summary>One Grasshopper branch: its path text (e.g. "{0;1}") and items in order.</summary>
public sealed record ScaleBranch<T>(string Path, IReadOnlyList<T> Items);
public sealed record ScaleBranchColours(string Path, string[] Colours);
public sealed record ScaleBranchLegend(string Path, CardSpec Legend);

/// <summary>Colour Scale inputs as trees. Null items fall back to the input's default.</summary>
public sealed record ColourScaleTreeRequest
{
    public IReadOnlyList<ScaleBranch<double?>> Values { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string>> Palette { get; init; } = [];
    public IReadOnlyList<ScaleBranch<double?>> Min { get; init; } = [];
    public IReadOnlyList<ScaleBranch<double?>> Max { get; init; } = [];
    public IReadOnlyList<ScaleBranch<double?>> Mid { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string?>> Unit { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string?>> Title { get; init; } = [];
    public IReadOnlyList<ScaleBranch<Slot?>> Slot { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string?>> Below { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string?>> Above { get; init; } = [];
    public IReadOnlyList<ScaleBranch<double>> Thresholds { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string>> ThresholdColours { get; init; } = [];
    public IReadOnlyList<ScaleBranch<string>> ThresholdSides { get; init; } = [];
    public bool ThresholdColoursSupplied { get; init; }
    public bool ThresholdSidesSupplied { get; init; }
    public string CardId { get; init; } = "colour-scale";
    public ColourRangeMode RangeMode { get; init; }
    public int ClipPercent { get; init; } = 2;
    public ColourScaleScope Scope { get; init; }
}

public sealed record ColourScaleTreeResult(ScaleBranchColours[] ColourBranches, ScaleBranchLegend[] Legends,
    bool IsPerBranch, ColourMessage[] Messages);

/// <summary>
/// Matches Colour Scale controls to Values branches. One shared scale unless a control has one value per
/// branch (Auto) or Scale scope says Per branch; each branch then gets its own bounds and legend.
/// </summary>
public static class ColourScaleTree
{
    public const string RootPath = "{0}";
    private const string ConnectValues = "Connect Values (or set Min and Max).";
    private enum Shape { Default, Broadcast, Flat, Tree }

    public static ColourScaleTreeResult Create(ColourScaleTreeRequest request)
    {
        var values = request.Values;
        var branchCount = values.Count;
        var scalars = new IScalar[]
        {
            new Scalar<double?>("Min", request.Min), new Scalar<double?>("Max", request.Max), new Scalar<double?>("Mid", request.Mid),
            new Scalar<string?>("Title", request.Title), new Scalar<string?>("Unit", request.Unit),
            new Scalar<string?>("Below", request.Below), new Scalar<string?>("Above", request.Above), new Scalar<Slot?>("Slot", request.Slot),
        };
        var palette = PaletteShape(request.Palette, request.Scope, branchCount == 0 ? null : branchCount);
        var lists = new[] { ListShape(request.Thresholds), ListShape(request.ThresholdColours), ListShape(request.ThresholdSides) };
        var multiScalar = scalars.FirstOrDefault(s => s.Shape is Shape.Flat or Shape.Tree);
        var anyMulti = multiScalar is not null || palette.Shape is Shape.Flat or Shape.Tree || lists.Any(s => s == Shape.Tree);

        if (request.Scope == ColourScaleScope.Shared)
        {
            var name = multiScalar?.Name ?? (palette.Shape is Shape.Flat or Shape.Tree ? "Palette" : null);
            if (name is not null)
                throw new ArgumentException($"{name} has several values, but Scale scope is Shared across tree. Choose Per branch or Auto to make one scale per branch, or give one {name}.");
        }
        var perBranch = request.Scope == ColourScaleScope.PerBranch || request.Scope == ColourScaleScope.Auto && anyMulti;
        // Without Values, only multi-value controls can make several legends.
        if (!perBranch || branchCount == 0 && !anyMulti) return Shared(request, scalars, palette);

        var messages = new List<ColourMessage>();
        string[] targets;
        if (branchCount > 0) targets = values.Select(b => b.Path).ToArray();
        else
        {
            if (!new[] { request.Min, request.Max }.Any(t => t.Any(b => b.Items.Any(v => v.HasValue))))
                return new([], [], true, [new(ColourMessageLevel.Warning, ConnectValues)]);
            targets = scalars.Where(s => s.Shape is Shape.Flat or Shape.Tree).Select(s => s.Paths()).FirstOrDefault()
                ?? (palette.Shape is Shape.Flat or Shape.Tree ? palette.Paths : null)
                ?? new[] { (lists[0], request.Thresholds.Select(b => b.Path)), (lists[1], request.ThresholdColours.Select(b => b.Path)),
                    (lists[2], request.ThresholdSides.Select(b => b.Path)) }.First(t => t.Item1 == Shape.Tree).Item2.ToArray();
        }
        if (request.Scope == ColourScaleScope.Auto && targets.Length > 1)
            messages.Add(new(ColourMessageLevel.Remark, $"Per-branch scales ({targets.Length} branches)."));

        var min = ((Scalar<double?>)scalars[0]).Match(targets);
        var max = ((Scalar<double?>)scalars[1]).Match(targets);
        var mid = ((Scalar<double?>)scalars[2]).Match(targets);
        var titles = ((Scalar<string?>)scalars[3]).Match(targets);
        var units = ((Scalar<string?>)scalars[4]).Match(targets);
        var below = ((Scalar<string?>)scalars[5]).Match(targets);
        var above = ((Scalar<string?>)scalars[6]).Match(targets);
        var slots = ((Scalar<Slot?>)scalars[7]).Match(targets);
        var palettes = palette.Match(targets);
        var thresholds = MatchLists("Thresholds", request.Thresholds, lists[0], targets, true);
        var thresholdColours = MatchLists("Threshold colours", request.ThresholdColours, lists[1], targets, request.ThresholdColoursSupplied);
        var thresholdSides = MatchLists("Threshold sides", request.ThresholdSides, lists[2], targets, request.ThresholdSidesSupplied);
        // A branch left out of per-branch Thresholds has none by design; don't warn that its colours are unused.
        bool Unused(int i) => lists[0] == Shape.Tree && thresholds[i].Items.Count == 0;
        var titleExplicit = scalars[3].Shape is Shape.Flat or Shape.Tree;
        var prefixed = targets.Length > 1;

        var colourBranches = new List<ScaleBranchColours>();
        var legends = new List<ScaleBranchLegend>();
        for (var i = 0; i < targets.Length; i++)
        {
            var path = targets[i];
            var items = branchCount > 0 ? values[i].Items : [];
            var bounded = min[i].HasValue && max[i].HasValue;
            var finite = items.Count(v => v.HasValue && double.IsFinite(v.Value));
            if (items.Count == 0 && !bounded)
            {
                if (branchCount > 0) colourBranches.Add(new(path, []));
                messages.Add(new(ColourMessageLevel.Remark, branchCount > 0
                    ? $"Branch {path} is empty and has no Min/Max; omitted from Legend."
                    : $"Branch {path} has no Min/Max pair; omitted from Legend."));
                continue;
            }
            if (finite == 0 && !bounded)
            {
                colourBranches.Add(new(path, items.Select(_ => Palettes.Missing).ToArray()));
                messages.Add(new(ColourMessageLevel.Warning, $"Branch {path} has no finite values and no Min/Max; shown in grey and omitted from Legend."));
                continue;
            }
            // Per-branch titles are verbatim; a shared title is suffixed so legends stay distinguishable.
            var title = titleExplicit
                ? titles[i] ?? $"Legend {path}"
                : !prefixed
                    ? titles[i] ?? "Legend"
                    : titles[i] is null
                        ? $"Legend {path}"
                        : string.IsNullOrWhiteSpace(titles[i])
                            ? path
                            : $"{titles[i]} {path}";
            ColourScaleResult result;
            try
            {
                result = ColourScale.Create(items, palettes[i], min[i], max[i], mid[i], title, units[i] ?? "",
                    prefixed ? CardIdentity.ForBranch(request.CardId, path) : request.CardId, slots[i], below[i], above[i], request.RangeMode, request.ClipPercent,
                    thresholds[i].Items, thresholdColours[i].Supplied && !Unused(i) ? thresholdColours[i].Items : null,
                    thresholdSides[i].Supplied && !Unused(i) ? thresholdSides[i].Items : null);
            }
            catch (ArgumentException e) when (prefixed) { throw new ArgumentException($"{path}: {e.Message}", e); }
            if (branchCount > 0) colourBranches.Add(new(path, result.Colours));
            legends.Add(new(path, result.Legend));
            messages.AddRange(result.Messages.Select(m => prefixed ? m with { Text = $"{path}: {m.Text}" } : m));
        }
        if (legends.Count == 0 && !messages.Any(m => m.Level == ColourMessageLevel.Warning))
            messages.Add(new(ColourMessageLevel.Warning, ConnectValues));
        return new([.. colourBranches], [.. legends], true, [.. messages]);
    }

    private static ColourScaleTreeResult Shared(ColourScaleTreeRequest request, IScalar[] scalars, PaletteInput palette)
    {
        T? One<T>(int index) => ((Scalar<T>)scalars[index]).Single;
        double? min = One<double?>(0), max = One<double?>(1);
        var all = request.Values.SelectMany(b => b.Items).ToArray();
        if (all.Length == 0 && min is null && max is null)
            return new(request.Values.Select(b => new ScaleBranchColours(b.Path, [])).ToArray(), [], false,
                [new(ColourMessageLevel.Warning, ConnectValues)]);
        static T[] Flatten<T>(IReadOnlyList<ScaleBranch<T>> tree) => tree.SelectMany(b => b.Items).ToArray();
        var result = ColourScale.Create(all, palette.Single, min, max, One<double?>(2), One<string?>(3) ?? "Legend",
            One<string?>(4) ?? "", request.CardId, One<Slot?>(7), One<string?>(5), One<string?>(6), request.RangeMode, request.ClipPercent,
            Flatten(request.Thresholds), request.ThresholdColoursSupplied ? Flatten(request.ThresholdColours) : null,
            request.ThresholdSidesSupplied ? Flatten(request.ThresholdSides) : null);
        var index = 0;
        var colours = request.Values.Select(b =>
        {
            var slice = result.Colours[index..(index + b.Items.Count)];
            index += b.Items.Count;
            return new ScaleBranchColours(b.Path, slice);
        }).ToArray();
        return new(colours, [new(RootPath, result.Legend)], false, result.Messages);
    }

    private interface IScalar
    {
        string Name { get; }
        Shape Shape { get; }
        string[] Paths();
    }

    private sealed class Scalar<T> : IScalar
    {
        private readonly IReadOnlyList<ScaleBranch<T>> _branches;
        public Scalar(string name, IReadOnlyList<ScaleBranch<T>> branches)
        {
            Name = name; _branches = branches;
            var total = branches.Sum(b => b.Items.Count);
            Shape = total == 0 ? Shape.Default : branches.Count == 1 ? branches[0].Items.Count == 1 ? Shape.Broadcast : Shape.Flat : Shape.Tree;
            if (Shape == Shape.Tree && branches.FirstOrDefault(b => b.Items.Count > 1) is { } crowded)
                throw new ArgumentException($"{name} branch {crowded.Path} has {crowded.Items.Count} values; give one {name} per branch.");
        }
        public string Name { get; }
        public Shape Shape { get; }
        public T? Single => Shape == Shape.Broadcast ? _branches[0].Items[0] : default;
        public string[] Paths() => Shape == Shape.Flat ? IndexPaths(_branches[0].Items.Count) : _branches.Select(b => b.Path).ToArray();
        public T?[] Match(string[] targets)
        {
            switch (Shape)
            {
                case Shape.Default: return new T?[targets.Length];
                case Shape.Broadcast: return targets.Select(_ => Single).ToArray();
                case Shape.Flat:
                    var items = _branches[0].Items;
                    if (items.Count != targets.Length)
                        throw new ArgumentException($"{Name} has {items.Count} values but there are {targets.Length} branches; give one per branch, or a single value for all.");
                    return items.ToArray();
                default:
                    var map = MatchBranches(Name, _branches.Select(b => (b.Path, b.Items.Count > 0)).ToArray(), targets);
                    return map.Select(i => i < 0 || _branches[i].Items.Count == 0 ? default : _branches[i].Items[0]).ToArray();
            }
        }
    }

    private sealed record PaletteInput(Shape Shape, string[] Single, IReadOnlyList<ScaleBranch<string>> Branches, string[] Paths)
    {
        public IReadOnlyList<string>[] Match(string[] targets)
        {
            switch (Shape)
            {
                case Shape.Default: case Shape.Broadcast: return targets.Select(_ => (IReadOnlyList<string>)Single).ToArray();
                case Shape.Flat:
                    var names = Branches[0].Items;
                    if (names.Count != targets.Length)
                        throw new ArgumentException($"Palette has {names.Count} palette names but there are {targets.Length} branches; give one per branch, or a single palette for all.");
                    return names.Select(n => (IReadOnlyList<string>)new[] { n }).ToArray();
                default:
                    var map = MatchBranches("Palette", Branches.Select(b => (b.Path, b.Items.Count > 0)).ToArray(), targets);
                    return map.Select(i => (IReadOnlyList<string>)(i < 0 ? [] : Palettes.NormalizeInput(Branches[i].Items))).ToArray();
            }
        }
    }

    private static PaletteInput PaletteShape(IReadOnlyList<ScaleBranch<string>> branches, ColourScaleScope scope, int? branchCount)
    {
        var all = branches.SelectMany(b => b.Items).ToArray();
        string[] paths = branches.Select(b => b.Path).ToArray();
        if (all.Length == 0) return new(Shape.Default, [], branches, paths);
        // Grafted stops ({0}: #000, {1}: #FFF, or {0}: Red, {1}: Blue) and Shared colour trees flatten into one custom palette.
        var nonEmpty = branches.Where(b => b.Items.Count > 0).ToArray();
        if (scope == ColourScaleScope.Shared && branches.Count >= 2 && all.All(Palettes.IsColour))
            return new(Shape.Broadcast, Palettes.NormalizeInput(all), branches, paths);
        if (scope == ColourScaleScope.Auto && branchCount == 1 && branches.Count >= 2 && all.All(Palettes.IsColour) && all.Any(i => !Palettes.IsName(i)))
            return new(Shape.Broadcast, Palettes.NormalizeInput(all), branches, paths);
        if (branches.Count >= 2 && nonEmpty.All(b => b.Items.Count == 1 && Palettes.IsColour(b.Items[0])) &&
            (scope != ColourScaleScope.PerBranch || nonEmpty.Any(b => !Palettes.IsName(b.Items[0]))))
            return new(Shape.Broadcast, Palettes.NormalizeInput(all), branches, paths);
        if (branches.Count == 1)
        {
            var items = branches[0].Items;
            if (items.Count == 1) return new(Shape.Broadcast, Palettes.NormalizeInput(items), branches, paths);
            // Names that are also CSS colours ("Teal", "Blue") stay colour stops unless Per branch asks for one each.
            if (items.All(Palettes.IsName) && (items.Any(i => !Palettes.IsColour(i)) ||
                scope == ColourScaleScope.PerBranch && (branchCount is null || items.Count == branchCount)))
                return new(Shape.Flat, [], branches, IndexPaths(items.Count));
            return new(Shape.Broadcast, Palettes.NormalizeInput(items), branches, paths);
        }
        return new(Shape.Tree, [], branches, paths);
    }

    private static Shape ListShape<T>(IReadOnlyList<ScaleBranch<T>> branches) =>
        branches.Sum(b => b.Items.Count) == 0 ? Shape.Default : branches.Count == 1 ? Shape.Broadcast : Shape.Tree;

    private static (IReadOnlyList<T> Items, bool Supplied)[] MatchLists<T>(string name, IReadOnlyList<ScaleBranch<T>> branches,
        Shape shape, string[] targets, bool supplied)
    {
        switch (shape)
        {
            case Shape.Default: return targets.Select(_ => ((IReadOnlyList<T>)[], supplied)).ToArray();
            case Shape.Broadcast: return targets.Select(_ => (branches[0].Items, supplied)).ToArray();
            default:
                var map = MatchBranches(name, branches.Select(b => (b.Path, b.Items.Count > 0)).ToArray(), targets);
                return map.Select(i => i < 0 || branches[i].Items.Count == 0
                    ? ((IReadOnlyList<T>)[], false) : (branches[i].Items, supplied)).ToArray();
        }
    }

    /// <summary>Exact paths when any path matches (sparse allowed); otherwise branch order when counts agree.</summary>
    private static int[] MatchBranches(string name, (string Path, bool HasItems)[] branches, string[] targets)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < targets.Length; i++) index.TryAdd(targets[i], i);
        var map = Enumerable.Repeat(-1, targets.Length).ToArray();
        if (branches.Any(b => index.ContainsKey(b.Path)))
        {
            for (var i = 0; i < branches.Length; i++)
            {
                if (index.TryGetValue(branches[i].Path, out var target)) map[target] = i;
                else if (branches[i].HasItems)
                    throw new ArgumentException($"{name} branch {branches[i].Path} matches no Values branch; use the same paths as Values.");
            }
            return map;
        }
        if (branches.Length == targets.Length) return Enumerable.Range(0, targets.Length).ToArray();
        throw new ArgumentException($"{name} has {branches.Length} branches but there are {targets.Length} Values branches, and no paths match; use the same paths as Values or one branch per Values branch.");
    }

    private static string[] IndexPaths(int count) => Enumerable.Range(0, count).Select(i => $"{{{i}}}").ToArray();
}
