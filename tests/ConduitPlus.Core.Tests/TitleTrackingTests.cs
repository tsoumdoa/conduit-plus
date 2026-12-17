using System.Drawing;
using ConduitPlus.Core;
using ConduitPlus.Rendering;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class TitleTrackingTests
{
    [Fact]
    public void TrackingWidensBothMeasuredTextAndPaintedInk()
    {
        const string text = "Office Café — Tracking";
        var natural = Render(text, 0);
        var tracked = Render(text, 2);

        Assert.Equal((text.Length - 1) * 2, tracked.Size.Width - natural.Size.Width, 4);
        Assert.Equal(natural.Size.Height, tracked.Size.Height);
        Assert.InRange(tracked.RightInk - natural.RightInk, 40, 44);
    }

    [Fact]
    public void NegativeTrackingKeepsNarrowGlyphsVisible()
    {
        var natural = Render("iiiiiiii", 0);
        var tightened = Render("iiiiiiii", -32);

        Assert.InRange(tightened.Size.Width, 10, natural.Size.Width - 1);
        Assert.InRange(tightened.RightInk, 10, natural.RightInk - 1);
    }

    [Fact]
    public void TrackingPreservesNativeShapingForJoinedScriptsAndCombiningMarks()
    {
        const string text = "Cafe\u0301 — العربية";
        Assert.Equal(Render(text, 0), Render(text, 2));
    }

    private static (Size2 Size, int RightInk) Render(string text, double tracking)
    {
        using var bitmap = new Bitmap(420, 60);
        using var graphics = Graphics.FromImage(bitmap);
        using var canvas = new GdiCanvas(graphics, transparentBackground: true);
        var font = TitleFont.Encode("Segoe UI", TitleWeight.Semibold, true, tracking);
        var size = canvas.MeasureText(text, 20, font);
        canvas.Text(text, new(3, 3), 20, "#000000", font);
        var rightInk = Enumerable.Range(0, bitmap.Width)
            .Last(x => Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(x, y).A > 0));
        return (size, rightInk);
    }
}
