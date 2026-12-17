using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class TitleStyleTests
{
    private static CardSpec Card => new()
    {
        Id = "title", Kind = CardKind.Title, Title = "Heading", Text = "First line\r\nSecond line"
    };

    private static Size2 Measure(string text, double size, string font) => new(text.Length * size / 2, size * 1.2);
    private static TitleLayout Layout(CardSpec card, Theme? theme = null) => TitleMetrics.Layout(card, theme ?? Theme.Paper, Measure);

    [Fact]
    public void ExplicitHeightAddsSpacePerLineAndGapAppliesOnce()
    {
        var style = new TitleStyle { Description = new() { LineHeight = 20 } };
        var card = Card with { TitleStyle = style };
        var initial = Layout(card);
        var taller = Layout(card with { TitleStyle = style with {
            Description = style.Description with { LineHeight = 28 }, DescriptionGap = 12, SubtitleGap = 60
        } });
        Assert.Equal(24, taller.Size.Height - initial.Size.Height);
        Assert.Equal(28, taller.Blocks[2].Lines[1].Origin.Y - taller.Blocks[2].Lines[0].Origin.Y);
        var descriptionOnly = Layout(card with { Title = "" });
        Assert.Equal(descriptionOnly.Padding, descriptionOnly.Blocks[2].Lines[0].Origin.Y);
    }

    [Fact]
    public void SafeHeightAndLargerTypeAffectWrapping()
    {
        var style = new TitleStyle { Description = new() { Size = 30, LineHeight = 3 } };
        var card = Card with { Text = string.Join(" ", Enumerable.Repeat("description", 40)), Form = new(Width: 160) };
        var layout = Layout(card with { TitleStyle = style });
        var block = layout.Blocks[2];
        Assert.Equal(36, block.LineHeight);
        Assert.Equal(block.MinimumLineHeight, block.LineHeight);
        Assert.Equal(4, block.Lines.Count);
        Assert.EndsWith("…", block.Lines[^1].Text);
        Assert.NotEqual(Layout(card).Description[0], layout.Description[0]);
    }

    [Fact]
    public void WrapAndEllipsisPreserveJoinedTextElements()
    {
        const string element = "e\u0301👩‍🔧";
        var card = Card with { Title = "", Text = string.Concat(Enumerable.Repeat(element, 5)),
            Form = new(Width: 28, DescriptionLines: 2) };
        static Size2 Graphemes(string s, double size, string font) =>
            new(System.Globalization.StringInfo.ParseCombiningCharacters(s).Length * 10, 12);
        var layout = TitleMetrics.Layout(card, Theme.Paper, Graphemes);
        Assert.Equal(new[] { element, "e\u0301…" }, layout.Description);
    }

    [Fact]
    public void InkUsesGradientExtremesAndExplicitInkTakesPrecedence()
    {
        var theme = Theme.Paper with { ViewportBackground = "#000000,#FFFFFF" };
        var style = new TitleStyle { Fill = "#12345600", Title = new() { Colour = "#777777" } };
        var card = Card with { TitleStyle = style };
        var overGradient = Layout(card, theme);
        Assert.Equal("#777777", overGradient.Blocks[0].Ink);
        Assert.True(overGradient.Blocks[0].LowContrast);
        Assert.Null(overGradient.Blocks[0].Halo);
        Assert.NotNull(overGradient.Blocks[2].Halo);
        Assert.Equal("#FFFFFF", Layout(card with { TitleStyle = style with { Fill = "#000000" } }, theme).Blocks[2].Ink);
        Assert.Equal("#ABCDEF", Layout(card with { Colors = ["#ABCDEF"] }, theme).Blocks[2].Ink);
    }

    [Fact]
    public void StyleRoundTripsAndInvalidStylesFailValidation()
    {
        var styled = Card with { TitleStyle = new() {
            Alignment = TitleAlignment.Left, Fill = "#12345678", Padding = 0,
            Title = new() { Font = "Arial", Weight = TitleWeight.Bold, Italic = true, Tracking = -1 }
        } };
        styled.Validate();
        Assert.Equal(styled.TitleStyle, CardJson.Deserialize<CardSpec>(CardJson.Serialize(styled)).TitleStyle);
        Assert.Throws<ArgumentException>(() => (styled with { TitleStyle = new() { Padding = double.MaxValue } }).Validate());
        Assert.Throws<ArgumentException>(() => (styled with { TitleStyle = new() { Fill = "white" } }).Validate());
        Assert.Throws<ArgumentException>(() => (styled with { TitleStyle = new() { Title = new() { Size = double.Epsilon } } }).Validate());
    }
}
