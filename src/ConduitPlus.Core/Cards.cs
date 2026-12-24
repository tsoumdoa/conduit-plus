using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConduitPlus.Core;

public enum CardKind { Metric, Bar, Table, Line, Text, Legend, Title, Distribution, Scatter }
public enum Slot { Tl, Tr, Bl, Br, Lc, Rc, Tc, Bc }
public enum TitleBackground { Plain, Card }
public sealed record TableRow(string Key, string?[] Cells);
public sealed record CardSpec
{
    public required string Id { get; init; }
    public long Rev { get; init; }
    public CardKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public TitleBackground Background { get; init; } = TitleBackground.Plain;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TitleStyle? TitleStyle { get; init; }
    public string? Value { get; init; }
    public string Unit { get; init; } = "";
    public string Text { get; init; } = "";
    public string[] Colors { get; init; } = [];
    public ColourMapping? Mapping { get; init; }
    public ThresholdSet? Thresholds { get; init; }
    public DistributionOptions? Distribution { get; init; }
    [JsonIgnore] public DistributionMode? DistributionChoice { get; init; }
    /// <summary>Optional normalized gradient stop positions; empty means uniformly spaced.</summary>
    public double[] ColorPositions { get; init; } = [];
    /// <summary>Optional #RRGGBB extend caps for values outside a gradient legend's range.</summary>
    public string? BelowColor { get; init; }
    public string? AboveColor { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double?[] Values { get; init; } = [];
    /// <summary>Scatter X coordinates, paired with the Y coordinates in Values.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double?[]? XValues { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double[]? PointSizes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? XAxis { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? YAxis { get; init; }
    public string[] Labels { get; init; } = [];
    /// <summary>Optional per-row display text for categorical legends, separate from numeric chart Values.</summary>
    public string[] ValueLabels { get; init; } = [];
    public string[] Keys { get; init; } = [];
    private readonly ImmutableDictionary<string, GroupDefinition> _groups = ImmutableDictionary<string, GroupDefinition>.Empty.WithComparers(StringComparer.Ordinal);
    /// <summary>Entry keys with explicit group membership; absent entries retain individual-key semantics.</summary>
    public ImmutableDictionary<string, GroupDefinition> Groups
    {
        get => _groups;
        init => _groups = value.WithComparers(StringComparer.Ordinal);
    }
    /// <summary>Effective hovered individual entries; group state lives in GroupStates. A2 consumes these fields.</summary>
    public ImmutableArray<string> HoveredKeys { get; init; } = [];
    public ImmutableDictionary<string, GroupProjection> GroupStates { get; init; } = ImmutableDictionary<string, GroupProjection>.Empty.WithComparers(StringComparer.Ordinal);
    public double Threshold { get; init; } = 1;
    /// <summary>False for a Bar with no supplied threshold; legacy specs retain their threshold.</summary>
    public bool HasThreshold { get; init; } = true;
    public BarGoodWhen GoodWhen { get; init; }
    public BarOrder BarSort { get; init; }
    public string[] Headers { get; init; } = [];
    public TableRow[] Rows { get; init; } = [];
    /// <summary>Table-only numeric display precision; raw cells and sort values are preserved.</summary>
    public int? Decimals { get; init; }
    public Slot? WiredSlot { get; init; }
    public double Width { get; init; } = 280;
    public string? HoverKey { get; init; }
    public string[] SelectedKeys { get; init; } = [];
    public bool OwnerHasSelection { get; init; }
    private readonly int? _maxRows;
    /// <summary>Table, Bar and categorical Legend: rows shown at once; Bar and Legend also accept zero for all rows.</summary>
    public int MaxRows { get => _maxRows ?? (Kind == CardKind.Bar ? BarPresentation.DefaultVisibleRows : Kind == CardKind.Legend ? LegendCardPainter.DefaultVisibleRows : TableScroll.DefaultVisibleRows); init => _maxRows = value; }
    [JsonIgnore]
    public int RowLimit => Kind is CardKind.Bar or CardKind.Legend && MaxRows == 0 ? int.MaxValue : MaxRows;
    /// <summary>Compact form chosen by the viewport layout. Presentation state, like ScrollOffset.</summary>
    public CardForm Form { get; init; } = CardForm.None;
    /// <summary>Table, Bar and categorical Legend: first visible row. View state owned by the overlay session, clamped when painted.</summary>
    public int ScrollOffset { get; init; }
    /// <summary>Table only: session-owned display sort; null preserves the incoming row order.</summary>
    public int? SortColumn { get; init; }
    public bool SortDescending { get; init; }

    public override string ToString()
    {
        var title = string.IsNullOrWhiteSpace(Title) ? "Untitled" : Title;
        var count = Kind switch { CardKind.Bar => $"{Values.Length} bars", CardKind.Line => $"{Values.Length} samples", CardKind.Scatter => $"{Scatter.PointIndices(this).Count()} points", CardKind.Table => $"{Rows.Length} rows", CardKind.Legend => $"{Colors.Length} colours", _ => null };
        var slot = WiredSlot switch { Slot.Tl => "top left", Slot.Tr => "top right", Slot.Bl => "bottom left", Slot.Br => "bottom right", Slot.Lc => "left centre", Slot.Rc => "right centre", Slot.Tc => "top centre", Slot.Bc => "bottom centre", _ => "auto" };
        return string.Join(" · ", new[] { Kind.ToString(), title, count, slot }.Where(v => v is not null));
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id)) throw new ArgumentException("Card ID is required.");
        if (BelowColor is not null || AboveColor is not null)
        {
            if (Kind != CardKind.Legend || !Min.HasValue || !Max.HasValue)
                throw new ArgumentException("BelowColor and AboveColor are only allowed on gradient legends.");
            foreach (var (colour, name) in new[] { (BelowColor, nameof(BelowColor)), (AboveColor, nameof(AboveColor)) })
                if (colour is not null && (colour.Length != 7 || colour[0] != '#' || !colour.Skip(1).All(Uri.IsHexDigit)))
                    throw new ArgumentException($"{name} must be a #RRGGBB string.");
        }
        if (WiredSlot is { } wired && !Enum.IsDefined(wired)) throw new ArgumentException("Invalid card layout.");
        TitleStyle?.Validate();
        if (Kind == CardKind.Title)
        {
            if (new[] { Title, Subtitle, Text }.All(string.IsNullOrWhiteSpace) || Keys.Length > 0) throw new ArgumentException("Titles need text and cannot have keys.");
            if (WiredSlot is Slot.Lc or Slot.Rc) throw new ArgumentException("Invalid title position.");
            if (Colors.Length > 1 || Colors.Any(color => color is null || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))) throw new ArgumentException("A title takes one #RRGGBB text colour.");
        }
        else if (WiredSlot is Slot.Tc or Slot.Bc) throw new ArgumentException("Title-only position.");
        if (!double.IsFinite(Width) || Width < 180 || Width > 1200) throw new ArgumentException("Width must be 180–1200 CSS pixels.");
        if (!double.IsFinite(Threshold) || (Threshold < 0 && !(Kind == CardKind.Bar && GoodWhen == BarGoodWhen.Within)) || (Kind is not (CardKind.Line or CardKind.Bar) && Threshold == 0)) throw new ArgumentException("Threshold must be positive and finite (Bar/Line also accept zero).");
        if (Values.Any(v => v.HasValue && !double.IsFinite(v.Value))) throw new ArgumentException("Use null for missing values; infinity/NaN are invalid.");
        if (Kind is CardKind.Bar or CardKind.Line or CardKind.Distribution or CardKind.Scatter && (Values.Length != Keys.Length || Values.Length != Labels.Length)) throw new ArgumentException("Chart values, labels and keys must have equal lengths.");
        if (Kind == CardKind.Scatter)
        {
            if (XValues is null || XValues.Length != Values.Length) throw new ArgumentException("Scatter X and Y must have equal lengths.");
            if (XValues.Any(v => v.HasValue && !double.IsFinite(v.Value))) throw new ArgumentException("Use null for missing values; infinity/NaN are invalid.");
            if ((Colors.Length is not (0 or 1) && Colors.Length != Values.Length) || !Colors.All(IsHex))
                throw new ArgumentException("Scatter needs one colour or one per pair, as #RRGGBB strings.");
            if (PointSizes is { Length: > 0 } sizes && ((sizes.Length != 1 && sizes.Length != Values.Length) ||
                sizes.Any(s => !double.IsFinite(s) || s < Scatter.MinSize || s > Scatter.MaxSize)))
                throw new ArgumentException($"Scatter needs one size or one per pair, each between {Scatter.MinSize} and {Scatter.MaxSize}.");
        }
        if (Kind == CardKind.Distribution)
        {
            if (Colors.Length != 0 && (Colors.Length != Values.Length || Colors.Any(color =>
                color is null || color.Length != 0 && (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit)))))
                throw new ArgumentException("Distribution needs one colour per value.");
            if (Distribution?.BinWidth is { } width && (!double.IsFinite(width) || width <= 0))
                throw new ArgumentException("Bin width must be positive and finite.");
        }
        if (Kind == CardKind.Line && Values.Length < 2) throw new ArgumentException("Line cards need at least two samples.");
        if (Kind == CardKind.Bar && Colors.Length != 0 && (Colors.Length != 1 && Colors.Length != Values.Length || !Colors.All(IsHex))) throw new ArgumentException("Optional bar colours must be one colour or one per value, as #RRGGBB strings.");
        if (Kind is CardKind.Line or CardKind.Metric && (Colors.Length > 1 || !Colors.All(IsHex))) throw new ArgumentException($"A {Kind.ToString().ToLowerInvariant()} card takes one #RRGGBB colour.");
        if (Kind == CardKind.Table && Colors.Length != 0 && (Colors.Length != Rows.Length || Colors.Any(color => color is null || color.Length != 0 && !IsHex(color)))) throw new ArgumentException("Table colours must have one #RRGGBB (or empty) entry per row.");
        if (Kind == CardKind.Text && (Text is null || Keys.Length > 0)) throw new ArgumentException("Text cards require text and are not keyed.");
        if (Kind == CardKind.Legend)
        {
            if (Colors.Length == 0 || Colors.Any(color => color is null || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))) throw new ArgumentException("Legend colors must be #RRGGBB strings.");
            if (Min.HasValue != Max.HasValue) throw new ArgumentException("Gradient legends need both Min and Max.");
            if (ValueLabels.Length != 0 && (Min.HasValue || ValueLabels.Length != Colors.Length)) throw new ArgumentException("Legend value labels must match categorical colors and cannot be used with a gradient.");
            if (Min.HasValue)
            {
                if (Colors.Length < 2 || !double.IsFinite(Min.Value) || !double.IsFinite(Max!.Value) || Min.Value > Max.Value || (Min.Value == Max.Value && Colors.Distinct().Count() != 1)) throw new ArgumentException("A gradient legend needs at least 2 colours and Min less than Max.");
                if (ColorPositions.Length > 0 && (ColorPositions.Length != Colors.Length || ColorPositions[0] != 0 || ColorPositions[^1] != 1 ||
                    ColorPositions.Any(p => !double.IsFinite(p)) || ColorPositions.Zip(ColorPositions.Skip(1)).Any(p => p.First >= p.Second)))
                    throw new ArgumentException("Gradient positions must match colors and increase strictly from 0 to 1.");
                if (Keys.Length > 0) throw new ArgumentException("Only categorical legends can have keys.");
            }
            else if (ColorPositions.Length > 0) throw new ArgumentException("Only gradient legends can have color positions.");
            else if (Labels.Length != Colors.Length || (Keys.Length != 0 && Keys.Length != Colors.Length)) throw new ArgumentException("Categorical colors, labels and optional keys must match.");
        }
        var keys = Kind == CardKind.Table ? Rows.Select(r => r.Key).ToArray() : Keys;
        if (InputKeys.Repeated(keys) is { } repeated) throw new ArgumentException(repeated);
        if (keys.Any(k => string.IsNullOrWhiteSpace(k) || CardMeasure.IsReserved(k)) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length) throw new ArgumentException("Row/bar keys must be nonempty, non-reserved and unique within a card.");
        if (Kind == CardKind.Table && (Headers.Length == 0 || Rows.Any(r => r.Cells.Length != Headers.Length))) throw new ArgumentException("Each row must match the table headers.");
        if (Kind == CardKind.Table) TablePresentation.ValidateDecimals(Decimals);
        GroupDefinition.Validate(this);
        if (Kind == CardKind.Bar) BarPresentation.Validate(this);
        else if (Kind == CardKind.Legend ? MaxRows is < 0 or > 200 : MaxRows is < 1 or > 200)
            throw new ArgumentException(Kind == CardKind.Legend ? "Visible rows must be 0–200." : "Visible rows must be 1–200.");
    }
    private static bool IsHex(string? color) => color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);
}

/// <summary>Scroll geometry for Table, Bar and categorical Legend cards, shared by painting and hit testing.</summary>
public static class TableScroll
{
    public const int DefaultVisibleRows = 8;
    public const double BarWidth = 6;
    public static bool IsScrollableKind(CardSpec c) => c.Kind is CardKind.Table or CardKind.Bar || (c.Kind == CardKind.Legend && !c.Min.HasValue);
    /// <summary>Scrollable rows in the card's data, before any visible-row limit.</summary>
    public static int RowCount(CardSpec c) => c.Kind switch
    {
        CardKind.Table => c.Rows.Length,
        CardKind.Bar => c.Values.Length,
        CardKind.Legend when !c.Min.HasValue => c.Colors.Length,
        _ => 0
    };
    public static int Visible(CardSpec c) => Math.Min(Math.Min(RowCount(c), c.RowLimit), c.Form.VisibleRows ?? int.MaxValue);
    public static int MaxOffset(CardSpec c) => Math.Max(0, RowCount(c) - Visible(c));
    public static int Offset(CardSpec c) => Math.Clamp(c.ScrollOffset, 0, MaxOffset(c));
    public static bool CanScroll(CardSpec c) => IsScrollableKind(c) && MaxOffset(c) > 0;
    /// <summary>Painted card width: categorical legends fit their content rather than the authored width.</summary>
    public static double CardWidth(CardSpec c, Theme t) => c.Kind == CardKind.Legend && !c.Min.HasValue ? CardMeasure.Measure(c, t).Width : c.Width;

    public static double FooterHeight(CardSpec c, Theme t) => CanScroll(c) ? t.RowHeight : 0;
    public static string? Footer(CardSpec c) => !CanScroll(c) ? null :
        $"{Offset(c) + 1}–{Offset(c) + Visible(c)} of {RowCount(c)}";
    public static void Paint(ICanvas2D canvas, CardSpec c, Theme t)
    {
        if (Bar(c, t) is not { } bar) return;
        canvas.RoundedRect(bar.Track, BarWidth / 2, t.Track);
        canvas.RoundedRect(bar.Thumb, BarWidth / 2, t.Muted);
        using var clip = canvas.Clip(new(t.Padding, bar.Track.Y + bar.Track.Height + 2, CardWidth(c, t) - 2 * t.Padding, t.RowHeight));
        canvas.Text(Footer(c)!, new(t.Padding, bar.Track.Y + bar.Track.Height + 4), t.FontSize - 1, t.Muted, t.Font);
    }

    /// <summary>Minimal scroll to reveal a key in the sorted display order. Missing keys leave the offset alone.</summary>
    public static int Reveal(CardSpec c, string key)
    {
        var offset = Offset(c);
        if (!IsScrollableKind(c)) return offset;
        var index = c.Kind switch
        {
            CardKind.Bar => Array.FindIndex(BarPresentation.Order(c), i => c.Keys[i] == key),
            CardKind.Table => Array.FindIndex(TableSort.Rows(c), r => r.Key == key),
            _ => Array.IndexOf(c.Keys, key)
        };
        if (index < 0) return offset;
        return Math.Clamp(index < offset ? index : index >= offset + Visible(c) ? index - Visible(c) + 1 : offset, 0, MaxOffset(c));
    }

    /// <summary>Track and thumb in card-local CSS pixels; null when every row fits.</summary>
    public static (Rect2 Track, Rect2 Thumb)? Bar(CardSpec c, Theme t)
    {
        if (!CanScroll(c)) return null;
        var track = new Rect2(CardWidth(c, t) - t.Padding / 2 - BarWidth / 2, 36 + (c.Kind == CardKind.Table ? t.RowHeight : 0), BarWidth, Visible(c) * t.RowHeight);
        var thumbHeight = Math.Max(16, track.Height * Visible(c) / RowCount(c));
        var top = track.Y + (track.Height - thumbHeight) * Offset(c) / MaxOffset(c);
        return (track, new Rect2(track.X, top, BarWidth, thumbHeight));
    }

    /// <summary>Row offset that puts the thumb's top edge at <paramref name="thumbTop"/> (card-local CSS pixels).</summary>
    public static int OffsetForThumbTop(CardSpec c, Theme t, double thumbTop)
    {
        if (Bar(c, t) is not { } bar) return 0;
        var travel = bar.Track.Height - bar.Thumb.Height;
        return travel <= 0 ? 0 : (int)Math.Round(Math.Clamp((thumbTop - bar.Track.Y) / travel, 0, 1) * MaxOffset(c));
    }
}

public sealed record Theme
{
    public string Name { get; init; } = "Paper";
    public string Surface { get; init; } = "#FFFFFF";
    public string Ink { get; init; } = "#17191E";
    public string Muted { get; init; } = "#626875";
    public string Line { get; init; } = "#E3E5E9";
    public string Track { get; init; } = "#EEF0F3";
    public string Accent { get; init; } = "#1F6FD1";
    public string Data { get; init; } = "#515968";
    public string Bad { get; init; } = "#C2334D";
    public string Good { get; init; } = "#1F8A5B";
    public string Area { get; init; } = "#E5EFFB";
    public string ThresholdBand { get; init; } = "#FCECEF";
    /// <summary>Translucent neutral Within tolerance zone; preserves row interaction feedback.</summary>
    public string ToleranceBand { get; init; } = "#00000012";
    /// <summary>Structural axis below data marks in the visual hierarchy.</summary>
    public string Axis { get; init; } = "#17191E73";
    public string Highlight { get; init; } = "#DDEAFB";
    /// <summary>Host-resolved ink against the viewport or canvas background, retained for transparent exports.</summary>
    public string PlainTitleInk { get; init; } = TitleMetrics.PlainInk;
    public string? PlainTitleHalo { get; init; }
    /// <summary>Host background hex colours separated by commas, including gradient corners.</summary>
    public string? ViewportBackground { get; init; }
    public string TooltipSurface { get; init; } = "#1F2329";
    public string TooltipInk { get; init; } = "#FFFFFF";
    public double TooltipRadius { get; init; } = 4;
    public string Border { get; init; } = "#00000000";
    public double BorderWidth { get; init; }
    // Legacy Paper has no painted shadow; keep its pixels and bitmap extent unchanged.
    public bool Shadow { get; init; }
    public string ShadowColor { get; init; } = "#00000008";
    public double ShadowExtent => Shadow ? 8 : 0;
    public double GhostOpacity { get; init; } = .85;
    public string LayoutOutline => ColorRgba.Parse(Accent).WithAlpha(100).ToHex();
    public string LayoutFill => ColorRgba.Parse(Accent).WithAlpha(15).ToHex();
    public string LayoutActiveFill => ColorRgba.Parse(Accent).WithAlpha(40).ToHex();
    public string Font { get; init; } = "Segoe UI";
    public double Padding { get; init; } = 12;
    public double FontSize { get; init; } = 12;
    public double RowHeight { get; init; } = 22;
    public double Radius { get; init; } = 5;
    public static Theme Paper { get; } = new();
    public static Theme Night { get; } = new()
    {
        Name = "Night", Surface = "#1A1D23", Ink = "#E9EAEE", Muted = "#9AA0AC",
        Line = "#2C3039", Track = "#262A31", Accent = "#5EA2F5", Data = "#A7AEBB",
        Good = "#4CC48E", Bad = "#F06D86", Area = "#1E2E44", ThresholdBand = "#3D2733", ToleranceBand = "#FFFFFF03", Axis = "#E9EAEE32",
        Highlight = "#21364F", TooltipSurface = "#262A31", TooltipInk = "#E9EAEE"
    };
    // Auto is a selection, not a paint palette. Hosts resolve it before measuring/caching/painting.
    public static Theme Auto { get; } = new() { Name = "Auto" };
    public static Theme NewComponentDefault => Auto;
    public static Theme Smoke { get; } = new()
    {
        Name = "Smoke", Surface = "#12151CCC", Ink = "#F2F4F8", Muted = "#A9B0BF",
        Line = "#FFFFFF1F", Track = "#FFFFFF1A", Accent = "#7DB8FF", Data = "#B8BFCC", Radius = 10,
        Good = "#2FAE74", Bad = "#E0546F", Area = "#7DB8FF26", ThresholdBand = "#E0546F26", ToleranceBand = "#FFFFFF02", Axis = "#F2F4F832",
        Highlight = "#7DB8FF33", TooltipSurface = "#12151CCC", TooltipInk = "#F2F4F8", TooltipRadius = 6
        // No shadow: stacked outline shadows rendered as a hard grey band in viewport and canvas captures.
    };
    public static Theme Blueprint { get; } = new()
    {
        Name = "Blueprint", Surface = "#0A2654CC", Ink = "#E6F1FF", Muted = "#8FB4E3",
        Line = "#8CBEFF40", Track = "#8CBEFF24", Accent = "#7FD3FF", Data = "#B5CBE8", Radius = 0,
        Good = "#2FAE74", Bad = "#E0546F", Area = "#7FD3FF26", ThresholdBand = "#E0546F2E", ToleranceBand = "#8CBEFF06", Axis = "#E6F1FF32",
        Highlight = "#7FD3FF33", TooltipSurface = "#0A2654CC", TooltipInk = "#E6F1FF", TooltipRadius = 0,
        Border = "#8CBEFF73", BorderWidth = 1
    };
    public static IReadOnlyList<Theme> Presets { get; } = Array.AsReadOnly(new[] { Auto, Paper, Night, Smoke, Blueprint });
    public Theme Resolve(bool darkMode) => this == Auto ? (darkMode ? Night : Paper) : this;
    /// <summary>Read must override the new-component default: old files without a theme stay Paper.</summary>
    public static Theme ReadSelection(string? savedName)
    {
        TryGet(savedName, out var selection);
        return selection;
    }
    /// <summary>Unknown names return false and the backwards-compatible Paper fallback.</summary>
    public static bool TryGet(string? name, out Theme theme)
    {
        theme = Presets.FirstOrDefault(t => string.Equals(t.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Paper;
        return Presets.Any(t => string.Equals(t.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

public static class CardJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Null spec.");
}

/// <summary>Owns revision numbers and snapshots. Caller-owned arrays are copied and compared by value,
/// so in-place mutations cannot defeat dirty tracking. Arrays exposed by Snapshot are store-owned:
/// treat them as immutable, including nested row cells. They can be reused in record copies for cheap interaction updates.</summary>
public sealed class CardStore
{
    // JSON distinguishes -0 from 0. Keep the same revision semantics for numeric arrays.
    private static readonly IEqualityComparer<double> DoubleContent = EqualityComparer<double>.Create(
        (a, b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b));
    private static readonly IEqualityComparer<double?> NullableDoubleContent = EqualityComparer<double?>.Create(
        (a, b) => a.HasValue == b.HasValue && (!a.HasValue || DoubleContent.Equals(a.Value, b!.Value)));
    private readonly Dictionary<string, (string Content, CardSpec Spec)> _cards = new(StringComparer.Ordinal);
    private long _revision;
    private string[] _order = [];
    private Theme _theme = Theme.Paper;
    public IReadOnlyList<CardSpec> Update(IEnumerable<CardSpec> specs, Theme? theme = null)
    {
        var incoming = specs.ToArray();
        if (incoming.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != incoming.Length) throw new ArgumentException("Duplicate card IDs.");
        foreach (var c in incoming) c.Validate();
        theme ??= Theme.Paper;
        var themeChanged = _theme != theme;
        var dirty = new List<CardSpec>();
        foreach (var input in incoming)
        {
            // Serialize only metadata. Bulk data has independent value equality, with an O(1)
            // shortcut exclusively for our own immutable arrays from an earlier snapshot.
            var content = CardJson.Serialize(input with { Rev = 0, Headers = [], Rows = [], Values = [],
                Labels = [], Keys = [], Colors = [], ColorPositions = [], ValueLabels = [], Mapping = null, Thresholds = null,
                XValues = null, PointSizes = null });
            _cards.TryGetValue(input.Id, out var old);
            var previous = old.Spec;
            var headers = Own(input.Headers, previous?.Headers);
            var rows = OwnRows(input.Rows, previous?.Rows);
            var values = Own(input.Values, previous?.Values, NullableDoubleContent);
            var xValues = input.XValues is { } x ? Own(x, previous?.XValues, NullableDoubleContent) : null;
            var pointSizes = input.PointSizes is { } sizes ? Own(sizes, previous?.PointSizes, DoubleContent) : null;
            var labels = Own(input.Labels, previous?.Labels);
            var keys = Own(input.Keys, previous?.Keys);
            var colors = Own(input.Colors, previous?.Colors);
            var positions = Own(input.ColorPositions, previous?.ColorPositions, DoubleContent);
            var valueLabels = Own(input.ValueLabels, previous?.ValueLabels);
            if (!themeChanged && previous is not null && old.Content == content && previous.DistributionChoice == input.DistributionChoice &&
                SameMapping(input.Mapping, previous.Mapping) && SameThresholds(input.Thresholds, previous.Thresholds) &&
                ReferenceEquals(headers, previous.Headers) && ReferenceEquals(rows, previous.Rows) &&
                ReferenceEquals(values, previous.Values) && ReferenceEquals(labels, previous.Labels) &&
                ReferenceEquals(xValues, previous.XValues) && ReferenceEquals(pointSizes, previous.PointSizes) &&
                ReferenceEquals(keys, previous.Keys) && ReferenceEquals(colors, previous.Colors) &&
                ReferenceEquals(positions, previous.ColorPositions) && ReferenceEquals(valueLabels, previous.ValueLabels)) continue;
            var snapshot = CardJson.Deserialize<CardSpec>(content) with { Rev = ++_revision, DistributionChoice = input.DistributionChoice,
                Mapping = input.Mapping, Thresholds = input.Thresholds,
                Headers = headers, Rows = rows, Values = values, XValues = xValues, PointSizes = pointSizes, Labels = labels, Keys = keys,
                Colors = colors, ColorPositions = positions, ValueLabels = valueLabels };
            _cards[input.Id] = (content, snapshot);
            dirty.Add(snapshot);
        }
        var live = incoming.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _cards.Keys.Where(k => !live.Contains(k)).ToArray()) _cards.Remove(id);
        _order = incoming.Select(c => c.Id).ToArray();
        _theme = theme;
        return dirty;
    }
    private static T[] Own<T>(T[] input, T[]? owned, IEqualityComparer<T>? comparer = null) =>
        ReferenceEquals(input, owned) || owned is not null && input.SequenceEqual(owned, comparer) ? owned! : [.. input];
    private static TableRow[] OwnRows(TableRow[] input, TableRow[]? owned) =>
        ReferenceEquals(input, owned) || owned is not null && input.Length == owned.Length && input.Zip(owned).All(p =>
            p.First.Key == p.Second.Key && p.First.Cells.SequenceEqual(p.Second.Cells))
            ? owned! : CopyRows(input);
    internal static TableRow[] CopyRows(TableRow[] input)
    {
        var rows = input.Select(r => r with { Cells = [.. r.Cells] }).ToArray();
        TableSort.MarkImmutable(rows);
        return rows;
    }
    private static bool SameMapping(ColourMapping? a, ColourMapping? b) =>
        ReferenceEquals(a, b) || a is not null && b is not null &&
        DoubleContent.Equals(a.Min, b.Min) && DoubleContent.Equals(a.Max, b.Max) &&
        DoubleContent.Equals(a.Mid, b.Mid) && a.Below == b.Below && a.Above == b.Above &&
        a.HasCollapsedClip == b.HasCollapsedClip && a.Palette.Name == b.Palette.Name &&
        a.Palette.Kind == b.Palette.Kind && a.Palette.Colours.SequenceEqual(b.Palette.Colours) &&
        SameThresholds(a.Thresholds, b.Thresholds);

    private static bool SameThresholds(ThresholdSet? a, ThresholdSet? b) =>
        ReferenceEquals(a, b) || a is not null && b is not null &&
        a.Entries.SequenceEqual(b.Entries, ThresholdContent);

    private static readonly IEqualityComparer<ThresholdEntry> ThresholdContent =
        EqualityComparer<ThresholdEntry>.Create((a, b) => ReferenceEquals(a, b) ||
            a is not null && b is not null && DoubleContent.Equals(a.Value, b.Value) &&
            a.Colour == b.Colour && a.Side == b.Side && a.Count == b.Count);

    public CardSpec[] Snapshot => _order.Select(id => _cards[id].Spec).ToArray();
}

public static class StructuralDemo
{
    public static CardSpec[] Extras() =>
    [
        new() { Id = "utilisation-legend", Kind = CardKind.Legend, Title = "Utilisation scale", Colors = ["#1F8A5B", "#E5B63D", "#C2334D"], Min = 0, Max = 1.2, Unit = "ratio", WiredSlot = Slot.Lc },
        new() { Id = "result-note", Kind = CardKind.Text, Title = "Design note", Text = "ULS envelope · preliminary results\nReview members above 1.0 utilisation before issuing the design.", WiredSlot = Slot.Lc },
        new() { Id = "status-legend", Kind = CardKind.Legend, Title = "Member status", Colors = ["#1F8A5B", "#C2334D"], Labels = ["Passing", "Requires review"], Keys = ["passes", "fails"], WiredSlot = Slot.Lc }
    ];
    public static CardSpec Line() => new() { Id = "load-cases", Kind = CardKind.Line, Title = "M01 utilisation / load case", Width = 340, Values = [.32, .58, .91, 1.12, null, .73, .86, 1.04], Keys = Enumerable.Range(1, 8).Select(i => $"LC{i:00}").ToArray(), Labels = Enumerable.Range(1, 8).Select(i => $"LC{i:00}").ToArray(), WiredSlot = Slot.Bl };
    public static CardSpec[] Create(int metricCount = 4)
    {
        var cards = new List<CardSpec>();
        string[] titles = ["Max deflection", "Max utilisation", "Total mass", "Members passing"];
        string[] values = ["18.4", "1.12", "24.8", "17 / 20"];
        string[] units = ["mm", "ratio", "t", ""];
        for (var i = 0; i < metricCount; i++) cards.Add(new CardSpec { Id = $"metric-{i}", Kind = CardKind.Metric, Title = titles[i % 4], Value = values[i % 4], Unit = units[i % 4], WiredSlot = Slot.Tl });
        var v = Enumerable.Range(0, 20).Select(i => (double?)(1.12 - i * .043)).ToArray();
        cards.Add(new CardSpec { Id = "members", Kind = CardKind.Bar, Title = "Member utilisation", Values = v, Keys = Enumerable.Range(1, 20).Select(i => $"M{i:00}").ToArray(), Labels = Enumerable.Range(1, 20).Select(i => $"M{i:00}").ToArray(), WiredSlot = Slot.Tr });
        cards.Add(new CardSpec { Id = "results", Kind = CardKind.Table, Title = "Structural results", Width = 380, Headers = ["Member", "Util.", "Defl. mm", "Case"], Rows = Enumerable.Range(1, 12).Select(i => new TableRow($"M{i:00}", [$"M{i:00}", v[i - 1]!.Value.ToString("0.00", CultureInfo.InvariantCulture), (18.4 - (i - 1) * .7).ToString("0.0", CultureInfo.InvariantCulture), "ULS-01"])).ToArray(), WiredSlot = Slot.Br });
        return cards.ToArray();
    }
}
