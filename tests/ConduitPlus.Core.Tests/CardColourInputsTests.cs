using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

[Collection("Table text metrics")]
public sealed class CardColourInputsTests
{
    private static readonly Theme Theme = Theme.Paper;
    private const string Red = "#C2334D", Teal = "#1C8A86", Gold = "#E5B63D";

    private static CardSpec Bar => new()
    {
        Id = "bar", Kind = CardKind.Bar, Values = [1, 5, 9], Labels = ["A", "B", "C"], Keys = ["a", "b", "c"], Threshold = 4
    };

    [Fact]
    public void OneBarColourBroadcastsAndPerBarColoursStillWork()
    {
        var single = Bar with { Colors = [Teal] };
        single.Validate();
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(Teal, BarPresentation.Color(single, Theme, i)));
        var each = Bar with { Colors = [Red, Teal, Gold] };
        each.Validate();
        Assert.Equal([Red, Teal, Gold], Enumerable.Range(0, 3).Select(i => BarPresentation.Color(each, Theme, i)));
        Assert.Equal([Teal, Teal, Teal], BarFills(single));
        Assert.Throws<ArgumentException>(() => (Bar with { Colors = [Red, Teal] }).Validate());
        Assert.Throws<ArgumentException>(() => (Bar with { Colors = ["teal"] }).Validate());
    }

    [Fact]
    public void BarScaleColoursByValueBelowExplicitColoursAndAboveThresholds()
    {
        var mapping = ColourScale.Create([0, 10]).Legend.Mapping!;
        var scaled = Bar with { Mapping = mapping };
        scaled.Validate();
        var expected = scaled.Values.Select(v => mapping.ColourAt(v)).ToArray();
        Assert.Equal(expected, Enumerable.Range(0, 3).Select(i => BarPresentation.Color(scaled, Theme, i)));
        Assert.Equal(expected, BarFills(scaled));
        // Colours win over the Scale; without either, the threshold split applies.
        Assert.Equal([Red, Red, Red], BarFills(scaled with { Colors = [Red] }));
        Assert.Equal([Theme.Good, Theme.Bad, Theme.Bad], Enumerable.Range(0, 3).Select(i => BarPresentation.Color(Bar, Theme, i)));
        // Within keeps its tolerance band and axis, but a Scale colours whole bars instead of the good/bad split.
        var within = scaled with { GoodWhen = BarGoodWhen.Within, Values = [-6, 2, 8], Threshold = 3 };
        var fills = BarFills(within);
        Assert.DoesNotContain(Theme.Bad, fills);
        Assert.Equal(within.Values.Select(v => mapping.ColourAt(v)), fills);
    }

    [Fact]
    public void LineColourTintsLineSamplesAndDerivedAreaButNotSelectionRings()
    {
        var line = new CardSpec { Id = "line", Kind = CardKind.Line, Values = [1, 3, 2], Labels = ["1", "2", "3"], Keys = ["a", "b", "c"], Threshold = 0 };
        var plain = new RecordingCanvas(); CardPainter.Paint(plain, line, Theme);
        Assert.Contains(plain.Polygons, p => p == Theme.Area);
        Assert.Contains(plain.Polylines, p => p.Color == Theme.Accent && p.Width == 2);

        var tinted = line with { Colors = [Red], SelectedKeys = ["b"] };
        tinted.Validate();
        var canvas = new RecordingCanvas(); CardPainter.Paint(canvas, tinted, Theme);
        var area = ColorRgba.Parse(Red).Over(ColorRgba.Parse(Theme.Surface), 0x24).ToHex();
        Assert.Equal([area], canvas.Polygons);
        Assert.Equal(Red, Assert.Single(canvas.Polylines, p => p.Width == 2).Color);
        Assert.Equal(3, canvas.Rects.Count(r => r.Rect.Width == 4 && r.Fill == Red));
        // The selection ring and guide stay in the theme accent.
        Assert.Contains(canvas.Rects, r => r.Rect.Width == 8 && r.Fill == Theme.Accent);
        Assert.Contains(canvas.Lines, l => l == Theme.Accent);
        foreach (var theme in new[] { Theme.Night })
        {
            var themed = new RecordingCanvas(); CardPainter.Paint(themed, tinted, theme);
            Assert.Equal([ColorRgba.Parse(Red).Over(ColorRgba.Parse(theme.Surface), 0x24).ToHex()], themed.Polygons);
        }
        foreach (var theme in new[] { Theme.Smoke, Theme.Blueprint })
        {
            var themed = new RecordingCanvas(); CardPainter.Paint(themed, tinted, theme);
            Assert.Equal([ColorRgba.Parse(Red).WithAlpha(0x24).ToHex()], themed.Polygons);
        }
        Assert.Throws<ArgumentException>(() => (line with { Colors = [Red, Teal] }).Validate());
        Assert.Throws<ArgumentException>(() => (line with { Colors = ["#C2334"] }).Validate());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetricColourIsALeftStripThatLeavesTextInPlace(bool compact)
    {
        var metric = new CardSpec { Id = "metric", Kind = CardKind.Metric, Title = "Mass", Value = "24.8", Unit = "t", Keys = ["m"], SelectedKeys = ["m"], Form = compact ? new(Compact: true) : CardForm.None };
        var coloured = metric with { Colors = [Gold] };
        coloured.Validate();
        var plain = new RecordingCanvas(); CardPainter.Paint(plain, metric, Theme);
        var canvas = new RecordingCanvas(); CardPainter.Paint(canvas, coloured, Theme);
        var height = CardMeasure.Measure(coloured, Theme).Height;
        var strip = Assert.Single(canvas.Rounded, r => r.Fill == Gold);
        Assert.Equal(compact ? new Rect2(4, 6, 3, height - 12) : new Rect2(4, 8, 3, height - 16), strip.Rect);
        Assert.Equal(plain.Texts, canvas.Texts);
        // Selection keeps the row fill, and omits the accent stripe so it never clashes with the Metric colour strip.
        Assert.Contains(canvas.Rects, r => r.Fill == Theme.Highlight);
        Assert.DoesNotContain(canvas.Rects, r => r.Fill == Theme.Accent);
        Assert.True(canvas.Order.IndexOf(("rounded", Gold)) > canvas.Order.IndexOf(("rect", Theme.Highlight)));
        Assert.Throws<ArgumentException>(() => (metric with { Colors = [Gold, Red] }).Validate());
    }

    private static CardSpec Table => new()
    {
        Id = "table", Kind = CardKind.Table, Headers = ["Name", "Case"], MaxRows = 3,
        // Every Case cell repeats, so colour must follow row identity rather than text.
        Rows = [new("r0", ["b", "ULS"]), new("r1", ["a", "ULS"]), new("r2", ["d", "ULS"]), new("r3", ["c", "ULS"])],
        Colors = [Red, "", Teal, Gold]
    };

    private static (double Y, string Fill)[] Swatches(CardSpec c)
    {
        var canvas = new RecordingCanvas(); CardPainter.Paint(canvas, c, Theme);
        return canvas.Rounded.Where(r => r.Rect.Width == 8 && r.Rect.Height == 8)
            .Select(r => { Assert.Equal(Theme.Padding + 2, r.Rect.X); return (r.Rect.Y, r.Fill); }).ToArray();
    }
    private static double SwatchY(int row) => CardMeasure.BodyTop + (row + 1) * Theme.RowHeight + (Theme.RowHeight - 8) / 2;

    [Fact]
    public void TableSwatchesFollowRowsThroughSortingAndScrolling()
    {
        Table.Validate();
        Assert.Equal([(SwatchY(0), Red), (SwatchY(2), Teal)], Swatches(Table));
        // Sorted by Name: a (none), b (red), c (gold); d scrolls out of view.
        Assert.Equal([(SwatchY(1), Red), (SwatchY(2), Gold)], Swatches(Table with { SortColumn = 0 }));
        Assert.Equal([(SwatchY(0), Teal), (SwatchY(1), Gold), (SwatchY(2), Red)], Swatches(Table with { SortColumn = 0, SortDescending = true }));
        // Equal Case cells keep incoming order, and each colour stays with its row.
        Assert.Equal([(SwatchY(0), Red), (SwatchY(2), Teal)], Swatches(Table with { SortColumn = 1 }));
        Assert.Equal([(SwatchY(1), Teal), (SwatchY(2), Gold)], Swatches(Table with { ScrollOffset = 1 }));
        // CardStore copies rows; the copies keep their colours.
        var store = new CardStore();
        var owned = store.Update([Table with { SortColumn = 0 }]).Single();
        Assert.Equal([(SwatchY(1), Red), (SwatchY(2), Gold)], Swatches(owned));
    }

    [Fact]
    public void TableSwatchGutterShiftsColumnsAndHeaderHitsTogether()
    {
        var plain = Table with { Colors = [] };
        var columns = TablePresentation.Columns(Table, Theme);
        var plainColumns = TablePresentation.Columns(plain, Theme);
        Assert.Equal(Theme.Padding + TablePresentation.SwatchGutter, columns[0].X);
        Assert.Equal(Theme.Padding, plainColumns[0].X);
        Assert.Equal(Table.Width - Theme.Padding, columns[^1].X + columns[^1].Width, 6);
        Assert.Equal(columns.Select(c => c.X), TableSort.Headers(Table, Theme).Select(h => h.X));
        Assert.Equal(plainColumns.Select(c => c.X), TableSort.Headers(plain, Theme).Select(h => h.X));
        // Shared content: the cached layouts with and without swatches never collide.
        Assert.Equal(Theme.Padding + TablePresentation.SwatchGutter, TablePresentation.Columns(Table, Theme)[0].X);
        var headerText = new RecordingCanvas(); CardPainter.Paint(headerText, Table, Theme);
        Assert.Equal(columns[0].X + 6, headerText.Texts.First(t => t.Text == "Name").At.X);
    }

    [Fact]
    public void TableColoursMustMatchRowsAndAllowBlanks()
    {
        Assert.Throws<ArgumentException>(() => (Table with { Colors = [Red] }).Validate());
        Assert.Throws<ArgumentException>(() => (Table with { Colors = [Red, "", Teal, "gold"] }).Validate());
        var allBlank = Table with { Colors = ["", "", "", ""] };
        allBlank.Validate();
        Assert.Empty(Swatches(allBlank));
        Assert.Equal(Theme.Padding, TablePresentation.Columns(allBlank, Theme)[0].X);
        Assert.Equal(TablePresentation.Columns(allBlank, Theme).Select(c => c.X), TableSort.Headers(allBlank, Theme).Select(h => h.X));
    }

    [Fact]
    public void BarScaleNullValuesThresholdTickAndWithinTooltip()
    {
        var mapping = ColourScale.Create([0, 10]).Legend.Mapping!;
        var bar = new CardSpec
        {
            Id = "bar-null", Kind = CardKind.Bar, Values = [2, null, 8],
            Labels = ["A", "B", "C"], Keys = ["a", "b", "c"], Threshold = 5, Mapping = mapping
        };
        var canvas = new RecordingCanvas();
        CardPainter.Paint(canvas, bar, Theme);
        Assert.Equal([mapping.ColourAt(2), mapping.ColourAt(8)],
            canvas.Rects.Where(r => r.Rect.Height == 8 && r.Fill != Theme.Track).Select(r => r.Fill));
        Assert.Equal(3, canvas.Lines.Count(l => l == Theme.Muted));
        Assert.Contains("40% of threshold", Tooltip.For(bar, "a")!);

        var withinPlain = bar with { GoodWhen = BarGoodWhen.Within, Mapping = null };
        Assert.Contains("Within ±Threshold is good; the part beyond it is marked.", Tooltip.For(withinPlain, "a")!);
        Assert.Contains("Within ±Threshold is good.", Tooltip.For(withinPlain with { Colors = [Teal] }, "a")!);
        Assert.DoesNotContain("beyond it is marked", string.Join("\n", Tooltip.For(withinPlain with { Mapping = mapping }, "a")!));
    }

    [Fact]
    public void TableHeaderHoverAndLastPageDescendingSortKeepSwatchesAligned()
    {
        var hoveredHeader = Table with { HoverKey = TableSort.Key(0) };
        var canvas = new RecordingCanvas();
        CardPainter.Paint(canvas, hoveredHeader, Theme);
        var header = TableSort.Headers(hoveredHeader, Theme)[0];
        Assert.Contains(canvas.Rects, r => r.Rect == new Rect2(header.X, header.Y, header.W, header.H) && r.Fill == Theme.Track);

        var lastPage = Table with { SortColumn = 0, SortDescending = true, ScrollOffset = TableScroll.MaxOffset(Table) };
        Assert.Equal(1, TableScroll.MaxOffset(Table));
        Assert.Equal([(SwatchY(0), Gold), (SwatchY(1), Red)], Swatches(lastPage));
    }

    [Fact]
    public void CardStoreRevisesWhenColoursOrScaleChange()
    {
        var store = new CardStore();
        var mapping = ColourScale.Create([0, 10]).Legend.Mapping!;
        var card = Bar with { Colors = [Teal] };
        Assert.Single(store.Update([card]));
        Assert.Empty(store.Update([card with { Colors = [Teal] }]));
        Assert.Single(store.Update([card with { Colors = [Red] }]));
        Assert.Single(store.Update([Bar with { Mapping = mapping }]));
        Assert.Empty(store.Update([Bar with { Mapping = ColourScale.Create([0, 10]).Legend.Mapping }]));
        Assert.Single(store.Update([Bar with { Mapping = ColourScale.Create([0, 20]).Legend.Mapping }]));
        var table = Table;
        Assert.Single(store.Update([table]));
        Assert.Empty(store.Update([table with { Colors = [Red, "", Teal, Gold] }]));
        Assert.Single(store.Update([table with { Colors = [Red, Teal, Teal, Gold] }]));
    }

    private static string[] BarFills(CardSpec c)
    {
        var canvas = new RecordingCanvas(); CardPainter.Paint(canvas, c, Theme);
        // Bars are the 8px rows that are not the neutral track.
        return canvas.Rects.Where(r => r.Rect.Height == 8 && r.Fill != Theme.Track).Select(r => r.Fill).ToArray();
    }

    private sealed class RecordingCanvas : ICanvas2D
    {
        public List<(Rect2 Rect, string Fill)> Rects { get; } = [];
        public List<(Rect2 Rect, string Fill)> Rounded { get; } = [];
        public List<string> Polygons { get; } = [];
        public List<(string Color, double Width)> Polylines { get; } = [];
        public List<string> Lines { get; } = [];
        public List<(string Text, Point2 At)> Texts { get; } = [];
        public List<(string Kind, string Fill)> Order { get; } = [];
        public Size2 MeasureText(string text, double size, string font) => new(text.Length * size / 2, size + 2);
        public void Rect(Rect2 rect, string fill) { Rects.Add((rect, fill)); Order.Add(("rect", fill)); }
        public void RoundedRect(Rect2 rect, double radius, string fill) { Rounded.Add((rect, fill)); Order.Add(("rounded", fill)); }
        public void Gradient(Rect2 rect, IReadOnlyList<string> colors) { }
        public void Text(string text, Point2 topLeft, double size, string color, string font) => Texts.Add((text, topLeft));
        public void Line(Point2 from, Point2 to, string color, double width = 1) => Lines.Add(color);
        public void Polyline(IReadOnlyList<Point2> points, string color, double width = 1) => Polylines.Add((color, width));
        public void FillPolygon(IReadOnlyList<Point2> points, string fill) => Polygons.Add(fill);
        public IDisposable Clip(Rect2 rect) => new Scope();
        private sealed class Scope : IDisposable { public void Dispose() { } }
    }
}
