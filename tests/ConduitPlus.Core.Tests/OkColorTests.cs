using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class OkColorTests
{
    [Theory]
    [InlineData("#FFFFFF", 1.0, 0.0, 0.0)]
    [InlineData("#000000", 0.0, 0.0, 0.0)]
    [InlineData("#FF0000", 0.627955, 0.224863, 0.125846)]
    [InlineData("#00FF00", 0.866440, -0.233888, 0.179498)]
    [InlineData("#0000FF", 0.452014, -0.032457, -0.311528)]
    public void ReferenceColoursMatchOttosson(string hex, double l, double a, double b)
    {
        var lab = OkColor.ToOkLab(hex);
        Assert.Equal(l, lab.L, 4);
        Assert.Equal(a, lab.A, 4);
        Assert.Equal(b, lab.B, 4);
    }

    [Fact]
    public void EveryByteRoundTripsThroughOkLabAndOklch()
    {
        var random = new Random(7);
        for (var i = 0; i < 4000; i++)
        {
            var c = new ColorRgba((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            Assert.Equal(c, OkColor.ToColor(OkColor.ToOkLab(c)));
            var lch = OkColor.ToOklch(c);
            Assert.InRange(lch.H, 0, 360);
            Assert.Equal(c, OkColor.FromOklch(lch.L, lch.C, lch.H));
        }
        for (var v = 0; v < 256; v++) Assert.Equal(v / 255d, OkColor.FromLinear(OkColor.ToLinear((byte)v)), 9);
    }

    [Fact]
    public void MaxChromaIsOnTheGamutBoundaryAndFromOklchClips()
    {
        foreach (var l in new[] { .3, .5, .7, .9 })
        foreach (var h in new[] { 0d, 30, 110, 145, 200, 265, 330 })
        {
            var max = OkColor.MaxChroma(l, h);
            Assert.True(max > 0);
            Assert.True(OkColor.InGamut(OkColor.FromLch(l, max, h)));
            Assert.False(OkColor.InGamut(OkColor.FromLch(l, max + .002, h)));
            var clipped = OkColor.ToOklch(OkColor.FromOklch(l, .5, h));
            Assert.InRange(clipped.C, max - .01, max + .01);
            Assert.InRange(clipped.L, l - .01, l + .01);
        }
        Assert.Equal(0, OkColor.MaxChroma(0, 30));
        Assert.Equal(0, OkColor.MaxChroma(1, 30));
        Assert.Equal(0, OkColor.MaxChroma(double.NaN, 30));
        Assert.Equal(0, OkColor.MaxChroma(.5, double.NaN));
        Assert.Equal(0, OkColor.MaxChroma(double.PositiveInfinity, 30));
        Assert.Equal(new ColorRgba(255, 255, 255), OkColor.FromOklch(1, .3, 40));
        Assert.Throws<ArgumentException>(() => OkColor.FromOklch(double.NaN, .1, 30));
        Assert.Throws<ArgumentException>(() => OkColor.FromOklch(.5, double.NaN, 30));
        Assert.Throws<ArgumentException>(() => OkColor.FromOklch(.5, .1, double.PositiveInfinity));
    }

    [Fact]
    public void DistanceIsScaledEuclideanOkLab()
    {
        Assert.Equal(100, OkColor.Distance(new OkLab(0, 0, 0), new OkLab(1, 0, 0)), 9);
        Assert.Equal(50, OkColor.Distance(new OkLab(.5, .3, 0), new OkLab(.5, 0, .4)), 9);
        Assert.Equal(0, OkColor.Distance(ColorRgba.Parse("#3D7FC4"), ColorRgba.Parse("#3D7FC4")));
    }

    [Fact]
    public void CvdSimulationMatchesMachadoMatrices()
    {
        // Full protanopia and deuteranopia collapse red and green towards the same yellow-olive axis.
        var red = ColorRgba.Parse("#E4322B"); var green = ColorRgba.Parse("#0F8F4A");
        Assert.True(OkColor.Distance(red, green) > 25);
        foreach (var kind in new[] { CvdKind.Protan, CvdKind.Deutan })
        {
            var r = OkColor.SimulateCvdLab(red, kind); var g = OkColor.SimulateCvdLab(green, kind);
            Assert.True(OkColor.Distance(r, g) < OkColor.Distance(red, green) / 2, kind.ToString());
            // Blue–yellow stays distinguishable, and greys are unchanged.
            Assert.True(OkColor.Distance(OkColor.SimulateCvdLab(ColorRgba.Parse("#1F56C8"), kind), OkColor.SimulateCvdLab(ColorRgba.Parse("#FFD500"), kind)) > 40);
            var grey = ColorRgba.Parse("#808080");
            var simulated = OkColor.SimulateCvd(grey, kind);
            Assert.InRange(simulated.R, 126, 130); Assert.InRange(simulated.G, 126, 130); Assert.InRange(simulated.B, 126, 130);
            Assert.Equal(0x40, OkColor.SimulateCvd(grey.WithAlpha(0x40), kind).A);
        }
        // Linear-RGB matrix row for protan red: (0.152286, 0.114503, -0.003882) clamped.
        var pure = OkColor.SimulateCvdLab(new ColorRgba(255, 0, 0), CvdKind.Protan);
        var expected = OkColor.FromLinearRgb(.152286, .114503, 0);
        Assert.Equal(expected, pure);
    }

    [Fact]
    public void InterpolationIsExactAtEndsPerceptualInBetweenAndLinearInAlpha()
    {
        var a = ColorRgba.Parse("#0000FFFF"); var b = ColorRgba.Parse("#FFFF0080");
        Assert.Equal(a, OkColor.Interpolate(a, b, 0));
        Assert.Equal(a, OkColor.Interpolate(a, b, -3));
        Assert.Equal(a, OkColor.Interpolate(a, b, double.NaN));
        Assert.Equal(b, OkColor.Interpolate(a, b, 1));
        Assert.Equal(b, OkColor.Interpolate(a, b, 9));
        var mid = OkColor.Interpolate(a, b, .5);
        Assert.Equal((byte)Math.Round((255 + 128) / 2d, MidpointRounding.AwayFromZero), mid.A);
        var p = OkColor.ToOkLab(a); var q = OkColor.ToOkLab(b); var m = OkColor.ToOkLab(mid);
        Assert.Equal((p.L + q.L) / 2, m.L, 2);
        Assert.Equal((p.A + q.A) / 2, m.A, 2);
        Assert.Equal((p.B + q.B) / 2, m.B, 2);
        // The sRGB byte average of blue and yellow is a flat #808080 grey; the OKLab midpoint keeps its lightness.
        Assert.NotEqual(new ColorRgba(128, 128, 128, mid.A), mid);
        Assert.Equal(new ColorRgba(10, 20, 30, 100), OkColor.Interpolate(new(10, 20, 30, 0), new(10, 20, 30, 200), .5));
        Assert.Equal(ColourGradient.Interpolate(a, b, .3), OkColor.Interpolate(a, b, .3));
    }

    [Fact]
    public void InterpolationIsMonotoneInLightnessAcrossSequentialPalettes()
    {
        foreach (var name in new[] { "Blue", "Teal", "Greys", "Viridis" })
        {
            var p = Palettes.All.Single(x => x.Name == name);
            var l = Enumerable.Range(0, 65).Select(i => OkColor.ToOkLab(p.ColourAt(i / 64d)).L).ToArray();
            var increasing = l[^1] > l[0];
            for (var i = 1; i < l.Length; i++)
                Assert.True(increasing ? l[i] >= l[i - 1] - .004 : l[i] <= l[i - 1] + .004, $"{name} at {i}");
        }
    }
}
