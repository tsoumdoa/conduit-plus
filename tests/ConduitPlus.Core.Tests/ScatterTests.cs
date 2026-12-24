using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class ScatterTests
{
    internal static CardSpec PaintFixture() => Card();

    private static CardSpec Card() => new()
    {
        Id = "scatter", Kind = CardKind.Scatter, XValues = [10, 5000, 30], Values = [6, null, 2],
        Labels = ["Alpha", "Missing", "Charlie"], Keys = ["a", "b", "c"],
        Colors = ["#000000", "#008000", "#FF0000"], PointSizes = [4, 24, 11],
        XAxis = "Width", YAxis = "Height"
    };

    [Fact]
    public void MissingCoordinateOmitsThePairAndPreservesOriginalInputIndices()
    {
        var card = Card();
        card.Validate();
        var layout = Scatter.Geometry(card);
        Assert.Equal([0, 2], layout.Points.Select(p => p.Index));
        Assert.Equal([4d, 11d], layout.Points.Select(p => p.Diameter));
        Assert.Equal(30, layout.X.Ticks[^1]);
        Assert.True(layout.Points[0].Center.X < layout.Points[1].Center.X);
        Assert.True(layout.Points[0].Center.Y < layout.Points[1].Center.Y);
        Assert.Equal(["a", "c"], BrushState.Keys(card));
        Assert.Null(Tooltip.For(card, "b"));
        Assert.Equal(["Charlie", "Width: 30", "Height: 2"], Tooltip.For(card, "c")!);
    }

    [Fact]
    public void ConstantAxisCentersPointsAndCanvasHitsTheTopPoint()
    {
        var card = Card() with { XValues = [3, null, 3], Values = [2, 1000, 2] };
        var layout = Scatter.Geometry(card);
        var center = layout.Points[0].Center;
        Assert.Equal(layout.Plot.X + layout.Plot.Width / 2, center.X);
        Assert.Equal(layout.Plot.Y + layout.Plot.Height / 2, center.Y);
        var stack = new CanvasStackLayout([card], Theme.Paper);
        Assert.Equal("c", stack.Hit(center)?.Region.Key);
        Assert.Null(stack.Hit(new(center.X + 5, center.Y + 5)));
        Assert.Null(stack.Hit(new(layout.Plot.X, layout.Plot.Y)));
        var compact = card with { Form = new(Compact: true) };
        Assert.True(CardMeasure.Measure(compact, Theme.Paper).Height < stack.Size.Height);
    }

    [Fact]
    public void ExtremeRangesStayFiniteAndAnEmptyCardHasNoTargets()
    {
        var card = Card() with { XValues = [-double.MaxValue, null, double.MaxValue],
            Values = [double.Epsilon, null, Math.BitIncrement(double.Epsilon)] };
        var layout = Scatter.Geometry(card);
        Assert.Equal(layout.Plot.X, layout.Points[0].Center.X);
        Assert.Equal(layout.Plot.X + layout.Plot.Width, layout.Points[1].Center.X);
        Assert.Equal(layout.Plot.Y + layout.Plot.Height, layout.Points[0].Center.Y);
        Assert.Equal(layout.Plot.Y, layout.Points[1].Center.Y);
        Assert.Empty(CardMeasure.Hits(card with { XValues = [null, null, null] }, Theme.Paper));
    }

    [Fact]
    public void SharedKeysProjectSelectionAndHoverToScatter()
    {
        var scatter = Card();
        var table = new CardSpec { Id = "table", Kind = CardKind.Table, Headers = ["Member"], Rows = [new("a", ["Alpha"])] };
        var state = new BrushState();
        state.Prune([scatter, table], ["c"]);
        Assert.True(state.Toggle("c"));
        Assert.True(state.Hover("a"));
        Assert.False(state.Toggle("b"));
        var projected = state.Current.Project([scatter, table]);
        Assert.Equal(["c"], projected[0].SelectedKeys);
        Assert.Equal("a", Assert.Single(projected[0].HoveredKeys));
        Assert.Equal("a", Assert.Single(projected[1].HoveredKeys));
    }

    [Fact]
    public void StoreTracksPointDataAndRejectsInvalidInputs()
    {
        var card = Card();
        Assert.Throws<ArgumentException>(() => (card with { XValues = [1] }).Validate());
        Assert.Throws<ArgumentException>(() => (card with { XValues = [1, 2, double.PositiveInfinity] }).Validate());
        Assert.Throws<ArgumentException>(() => (card with { PointSizes = [double.NaN] }).Validate());
        Assert.Throws<ArgumentException>(() => (card with { Colors = ["#000000", "#FFFFFF"] }).Validate());
        var store = new CardStore();
        var original = Assert.Single(store.Update([card]));
        Assert.Empty(store.Update([CardJson.Deserialize<CardSpec>(CardJson.Serialize(original))]));
        card.XValues![0] = 12;
        card.PointSizes![0] = 8;
        var edited = Assert.Single(store.Update([card]));
        Assert.Equal(10, original.XValues![0]);
        Assert.Equal(4, original.PointSizes![0]);
        Assert.Equal(12, edited.XValues![0]);
        Assert.Equal(8, edited.PointSizes![0]);
        Assert.True(edited.Rev > original.Rev);
    }
}
