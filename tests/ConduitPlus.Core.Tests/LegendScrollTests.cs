using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

// Fake text metrics: share the collection that isolates the process-wide measurer.
[Collection("Legend text metrics")]
public sealed class LegendScrollTests : IDisposable
{
    private readonly Func<string, double, string, Size2> _original = TextMetrics.Measurer;
    private static readonly Theme Theme = Theme.Paper with { FontSize = 12, Font = "Test font" };
    private static Size2 Measure(string text, double size, string font) => new(text.Length * size / 2, size + 2);
    public LegendScrollTests() => TextMetrics.Measurer = Measure;
    public void Dispose() => TextMetrics.Measurer = _original;

    private static CardSpec Legend(int rows, bool keyed = true) => new()
    {
        Id = "legend", Kind = CardKind.Legend, Title = "Key",
        Colors = Enumerable.Range(0, rows).Select(i => $"#{i * 6 % 256:X2}4080").ToArray(),
        // 20 characters at 6px: wide enough that the scrollbar gutter shows above the 120px minimum.
        Labels = Enumerable.Range(0, rows).Select(i => $"Category label {i:00}abc").ToArray(),
        Keys = keyed ? Enumerable.Range(0, rows).Select(i => $"k{i}").ToArray() : []
    };

    [Fact]
    public void ShowsSixteenRowsByDefaultAndScrollsTheRest()
    {
        var c = Legend(20);
        c.Validate();
        Assert.Equal(LegendCardPainter.DefaultVisibleRows, c.MaxRows);
        Assert.Equal(16, TableScroll.Visible(c));
        Assert.Equal(4, TableScroll.MaxOffset(c));
        Assert.True(TableScroll.CanScroll(c));
        Assert.True(TableScroll.IsScrollableKind(c));
        Assert.Equal(20, TableScroll.RowCount(c));
        Assert.Equal("1–16 of 20", TableScroll.Footer(c));
        // Header, sixteen rows, then the footer row.
        Assert.Equal(48 + 16 * Theme.RowHeight + Theme.RowHeight, CardMeasure.Measure(c, Theme).Height);

        // Sixteen rows or fewer: no scrollbar, no footer and no extra width.
        var fits = Legend(16);
        Assert.False(TableScroll.CanScroll(fits));
        Assert.Null(TableScroll.Bar(fits, Theme));
        Assert.Equal(48 + 16 * Theme.RowHeight, CardMeasure.Measure(fits, Theme).Height);
        Assert.Equal(164, CardMeasure.Measure(fits, Theme).Width); // 24 padding + 20 swatch/gap + 120 label.
        Assert.Equal(164 + TableScroll.BarWidth + 4, CardMeasure.Measure(c, Theme).Width);
    }

    [Fact]
    public void ZeroShowsEveryRowAndLimitsAreValidated()
    {
        var all = Legend(40) with { MaxRows = 0 };
        all.Validate();
        Assert.Equal(int.MaxValue, all.RowLimit);
        Assert.Equal(40, TableScroll.Visible(all));
        Assert.False(TableScroll.CanScroll(all));
        Assert.Equal(48 + 40 * Theme.RowHeight, CardMeasure.Measure(all, Theme).Height);
        (Legend(3) with { MaxRows = 200 }).Validate();
        Assert.Throws<ArgumentException>(() => (Legend(3) with { MaxRows = -1 }).Validate());
        Assert.Throws<ArgumentException>(() => (Legend(3) with { MaxRows = 201 }).Validate());
        // Gradient legends never scroll, whatever their row setting.
        var gradient = new CardSpec { Id = "g", Kind = CardKind.Legend, Colors = ["#000000", "#FFFFFF"], Min = 0, Max = 1, MaxRows = 1 };
        gradient.Validate();
        Assert.False(TableScroll.IsScrollableKind(gradient));
        Assert.False(TableScroll.CanScroll(gradient));
        Assert.Equal(0, TableScroll.RowCount(gradient));
    }

    [Fact]
    public void OffsetIsClampedAndHitsAreTheVisibleWindowClearOfTheScrollbar()
    {
        var c = Legend(20);
        Assert.Equal(0, TableScroll.Offset(c with { ScrollOffset = -3 }));
        Assert.Equal(4, TableScroll.Offset(c with { ScrollOffset = 99 }));
        var view = c with { ScrollOffset = 3 };
        var hits = CardMeasure.DataHits(view, Theme);
        Assert.Equal(c.Keys.Skip(3).Take(16), hits.Select(h => h.Key));
        Assert.Equal(CardMeasure.BodyTop, hits[0].Y);
        Assert.Equal(CardMeasure.BodyTop + 15 * Theme.RowHeight, hits[^1].Y);
        var width = CardMeasure.Measure(view, Theme).Width;
        var bar = TableScroll.Bar(view, Theme)!.Value;
        Assert.All(hits, h => Assert.True(h.X + h.W < bar.Track.X));
        Assert.Equal(width - 2 * Theme.Padding - TableScroll.BarWidth - 4, hits[0].W);
        // Without keys a legend has no hits, but still scrolls.
        var unkeyed = Legend(20, keyed: false) with { ScrollOffset = 3 };
        Assert.Empty(CardMeasure.DataHits(unkeyed, Theme));
        Assert.True(TableScroll.CanScroll(unkeyed));
    }

    [Fact]
    public void ScrollbarSitsInsideTheContentFittedWidthNotTheAuthoredWidth()
    {
        foreach (var authored in new[] { 180d, 280, 1200 })
        foreach (var offset in new[] { 0, 2, 4 })
        {
            var c = Legend(20) with { Width = authored, ScrollOffset = offset };
            var size = CardMeasure.Measure(c, Theme);
            Assert.Equal(174, size.Width);
            var bar = TableScroll.Bar(c, Theme)!.Value;
            Assert.Equal(size.Width - Theme.Padding / 2 - TableScroll.BarWidth / 2, bar.Track.X);
            Assert.True(bar.Track.X + bar.Track.Width <= size.Width);
            Assert.Equal(CardMeasure.BodyTop, bar.Track.Y);
            Assert.Equal(16 * Theme.RowHeight, bar.Track.Height);
            Assert.True(bar.Track.Y + bar.Track.Height <= size.Height);
            Assert.True(bar.Thumb.Y >= bar.Track.Y && bar.Thumb.Y + bar.Thumb.Height <= bar.Track.Y + bar.Track.Height + 1e-9);
        }
    }

    [Fact]
    public void PaintsOnlyTheVisibleSliceWithAFooterAndKeepsTextClearOfTheScrollbar()
    {
        var c = Legend(20) with { ScrollOffset = 2, ValueLabels = Enumerable.Range(0, 20).Select(i => i.ToString()).ToArray() };
        var canvas = new RecordingCanvas();
        CardPainter.Paint(canvas, c, Theme);
        var labels = canvas.Texts.Where(t => t.Text.StartsWith("Category", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, labels.Length);
        Assert.StartsWith("Category label 02", labels[0].Text);
        Assert.Equal(CardMeasure.BodyTop + (Theme.RowHeight - 14) / 2, labels[0].At.Y);
        Assert.Contains(canvas.Texts, t => t.Text == "3–18 of 20");
        var bar = TableScroll.Bar(c, Theme)!.Value;
        var right = CardMeasure.Measure(c, Theme).Width - Theme.Padding - TableScroll.BarWidth - 4;
        foreach (var value in canvas.Texts.Where(t => int.TryParse(t.Text, out _)))
        {
            Assert.Equal(right, value.At.X + Measure(value.Text, 12, Theme.Font).Width, 6);
            Assert.True(value.At.X + Measure(value.Text, 12, Theme.Font).Width < bar.Track.X);
        }
        Assert.Contains(canvas.Rounded, r => r.Rect == bar.Track && r.Fill == Theme.Track);
        Assert.Contains(canvas.Rounded, r => r.Rect == bar.Thumb && r.Fill == Theme.Muted);
        // Swatches are only the visible rows.
        Assert.Equal(16, canvas.Rounded.Count(r => r.Rect.Width == 12 && r.Rect.Height == 12));
    }

    [Fact]
    public void RevealAndFirstNewRowFollowLegendOrder()
    {
        var c = Legend(20);
        Assert.Equal(4, TableScroll.Reveal(c, "k19"));
        Assert.Equal(0, TableScroll.Reveal(c with { ScrollOffset = 4 }, "k0"));
        Assert.Equal(2, TableScroll.Reveal(c with { ScrollOffset = 2 }, "k10"));
        Assert.Equal(3, TableScroll.Reveal(c with { ScrollOffset = 3 }, "missing"));
        Assert.Equal("k17", BrushPresentation.FirstNewRow(c, new HashSet<string> { "k2" }, new HashSet<string> { "k2", "k19", "k17" }));
    }

    [Fact]
    public void ViewportLayoutCompactsCategoricalLegendsToTenThenSixRows()
    {
        var options = new LayoutOptions(MinZoom: 1, MaxZoom: 1);
        var legend = Legend(30);
        ViewportSolution Solve(double height, params CardSpec[] cards) =>
            ViewportLayout.Solve(new(new(1600, height), 1, [new(Guid.Empty, 1, Theme, cards)], Measure, options));

        var roomy = Solve(900, legend);
        Assert.Empty(roomy.Report.CompactSteps);
        Assert.Equal(CardForm.None, roomy.Placements.Single().Form);

        var ten = Solve(360, legend);
        Assert.Equal(["Legends10"], ten.Report.CompactSteps);
        Assert.Equal(new CardForm(10), ten.Placements.Single().Form);
        Assert.Equal(48 + 11 * Theme.RowHeight, ten.Placements.Single().Height);
        Assert.Empty(ten.Hidden);

        var six = Solve(260, legend);
        Assert.Equal(["Legends10", "Legends6"], six.Report.CompactSteps);
        Assert.Equal(new CardForm(6), six.Placements.Single().Form);
        Assert.Empty(six.Hidden);

        // A legend with fewer rows than the step keeps its full form for that step.
        Assert.Equal(new Size2(CardMeasure.Measure(Legend(8), Theme).Width, 48 + 8 * Theme.RowHeight),
            FormMeasure.Size(Legend(8), Theme, new CardForm(8), Measure));

        // The gradient step never touches a categorical legend, and row steps never touch a gradient.
        var gradient = new CardSpec { Id = "gradient", Kind = CardKind.Legend, Colors = ["#000000", "#FFFFFF"], Min = 0, Max = 1, WiredSlot = Slot.Tr };
        var both = Solve(260, legend with { WiredSlot = Slot.Tl }, gradient);
        Assert.Equal(new CardForm(6), both.Placements.Single(p => p.CardId == "legend").Form);
        Assert.Null(both.Placements.Single(p => p.CardId == "gradient").Form.VisibleRows);
    }

    [Fact]
    public void CanvasStateKeepsAndClampsLegendScrollAndRevealsNewSelection()
    {
        var state = new CanvasCardState();
        state.Replace(Legend(20));
        state.Scroll(3);
        Assert.Equal(3, state.Spec!.ScrollOffset);
        state.Replace(Legend(20));
        Assert.Equal(3, state.Spec!.ScrollOffset);
        state.Scroll(99);
        Assert.Equal(4, state.Spec!.ScrollOffset);
        state.Replace(Legend(18));
        Assert.Equal(2, state.Spec!.ScrollOffset);
        state.Scroll(0);
        state.Activate("k17");
        Assert.Equal(2, state.Spec!.ScrollOffset);
        state.Scroll(0);
        // A gradient legend has no scroll state.
        state.Replace(new CardSpec { Id = "legend", Kind = CardKind.Legend, Colors = ["#000000", "#FFFFFF"], Min = 0, Max = 1 });
        Assert.Equal(0, state.Spec!.ScrollOffset);
    }

    [Fact]
    public void InteractionScrollbarDragsTheLegendThumb()
    {
        var spec = Legend(20) with { ScrollOffset = 1 };
        var frame = CardInteractionFrame.Stack([spec], Theme, new([spec], Theme));
        var bar = TableScroll.Bar(frame.Cards[0].Spec, Theme)!.Value;
        var p = new Point2(bar.Thumb.X + 1, bar.Thumb.Y + 1);
        var controller = new CardInteractionController();
        Assert.Equal(CardResponse.Capture, controller.Down(frame, p, p, CardModifiers.None).Response);
        Assert.True(controller.DraggingScroll);
        var moved = controller.Move(frame, new(p.X, p.Y + 1000), p, CardModifiers.None).Action!;
        Assert.Equal(CardActionKind.Scroll, moved.Kind);
        Assert.Equal(4, moved.Offset);
    }

    [Fact]
    public void ScrollingLegendHandlesMaxAndMinWidthsCleanly()
    {
        var wide = new CardSpec
        {
            Id = "wide", Kind = CardKind.Legend, Title = "Key",
            Colors = Enumerable.Range(0, 20).Select(i => $"#{i * 6 % 256:X2}4080").ToArray(),
            Labels = Enumerable.Range(0, 20).Select(i => $"Long_{i:00}_" + new string('x', 80)).ToArray(),
            Keys = Enumerable.Range(0, 20).Select(i => $"k{i}").ToArray()
        };
        Assert.Equal(280, CardMeasure.Measure(wide, Theme).Width);
        var wideCanvas = new RecordingCanvas();
        CardPainter.Paint(wideCanvas, wide, Theme);
        var wideBar = TableScroll.Bar(wide, Theme)!.Value;
        var ellipsized = wideCanvas.Texts.Where(t => t.Text.StartsWith("Long_", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, ellipsized.Length);
        Assert.All(ellipsized, t =>
        {
            Assert.EndsWith("…", t.Text);
            Assert.True(t.Clip.X + t.Clip.Width < wideBar.Track.X);
        });

        var narrow = new CardSpec
        {
            Id = "narrow", Kind = CardKind.Legend, Title = "Key", ScrollOffset = 184,
            Colors = Enumerable.Range(0, 200).Select(i => $"#{i % 256:X2}4080").ToArray(),
            Labels = Enumerable.Range(0, 200).Select(i => $"{i:X2}").ToArray()
        };
        Assert.Equal(120, CardMeasure.Measure(narrow, Theme).Width);
        var narrowCanvas = new RecordingCanvas();
        CardPainter.Paint(narrowCanvas, narrow, Theme);
        var narrowBar = TableScroll.Bar(narrow, Theme)!.Value;
        Assert.True(narrowBar.Track.X + narrowBar.Track.Width <= 120);
        var footer = Assert.Single(narrowCanvas.Texts, t => t.Text == "185–200 of 200");
        Assert.Equal(120 - 2 * Theme.Padding, footer.Clip.Width);
        Assert.True(Measure(footer.Text, Theme.FontSize - 1, Theme.Font).Width <= footer.Clip.Width);
    }

    [Fact]
    public void GradientCompactFormIsUnchangedByCategoricalRowStepsAndGroupedLegendReveals()
    {
        var options = new LayoutOptions(MinZoom: 1, MaxZoom: 1);
        var legend = Legend(30) with { WiredSlot = Slot.Tl };
        var gradient = new CardSpec { Id = "gradient", Kind = CardKind.Legend, Colors = ["#000000", "#FFFFFF"], Min = 0, Max = 1, WiredSlot = Slot.Tr };
        var solved = ViewportLayout.Solve(new(new(1600, 360), 1, [new(Guid.Empty, 1, Theme, [legend, gradient])], Measure, options));
        Assert.Equal(["Legends10"], solved.Report.CompactSteps);
        Assert.Equal(CardForm.None, solved.Placements.Single(p => p.CardId == "gradient").Form);

        var tight = ViewportLayout.Solve(new(new(1600, 260), 1, [new(Guid.Empty, 1, Theme, [legend, gradient])], Measure, options));
        Assert.Contains("Legends6", tight.Report.CompactSteps);
        Assert.Equal(new CardForm(VisibleRows: 6), tight.Placements.Single(p => p.CardId == "legend").Form);
        Assert.Equal(new CardForm(Compact: true), tight.Placements.Single(p => p.CardId == "gradient").Form);

        var groups = Enumerable.Range(0, 20).ToDictionary(
            i => $"g{i}", i => new GroupDefinition([$"m{i}"]), StringComparer.Ordinal);
        var grouped = Legend(20, keyed: false) with
        {
            Keys = Enumerable.Range(0, 20).Select(i => $"g{i}").ToArray(),
            Groups = System.Collections.Immutable.ImmutableDictionary.ToImmutableDictionary(groups, StringComparer.Ordinal)
        };
        var state = new CanvasCardState();
        state.Replace(grouped);
        state.Activate("g18");
        Assert.Equal(3, state.Spec!.ScrollOffset);
        Assert.Equal("g18", BrushPresentation.FirstNewRow(state.Spec!, new HashSet<string>(), new HashSet<string> { "m18" }));
        Assert.Equal(3, TableScroll.Reveal(state.Spec!, "g18"));
    }

    private sealed class RecordingCanvas : ICanvas2D
    {
        private readonly Stack<Rect2> _clips = new([new(-1e6, -1e6, 2e6, 2e6)]);
        public List<(Rect2 Rect, string Fill)> Rounded { get; } = [];
        public List<(string Text, Point2 At, Rect2 Clip)> Texts { get; } = [];
        public Size2 MeasureText(string text, double size, string font) => Measure(text, size, font);
        public void Rect(Rect2 rect, string fill) { }
        public void RoundedRect(Rect2 rect, double radius, string fill) => Rounded.Add((rect, fill));
        public void Gradient(Rect2 rect, IReadOnlyList<string> colors) { }
        public void Text(string text, Point2 topLeft, double size, string color, string font) => Texts.Add((text, topLeft, _clips.Peek()));
        public void Line(Point2 from, Point2 to, string color, double width = 1) { }
        public void Polyline(IReadOnlyList<Point2> points, string color, double width = 1) { }
        public void FillPolygon(IReadOnlyList<Point2> points, string fill) { }
        public IDisposable Clip(Rect2 rect) { _clips.Push(rect); return new ClipScope(_clips); }
        private sealed class ClipScope(Stack<Rect2> clips) : IDisposable { public void Dispose() => clips.Pop(); }
    }
}
