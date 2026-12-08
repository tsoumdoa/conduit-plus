namespace ConduitPlus.Core;

/// <summary>A colour in OKLab: L is lightness 0–1, A and B are the opponent axes.</summary>
public readonly record struct OkLab(double L, double A, double B);

/// <summary>A colour in OKLCH: L is lightness 0–1, C is chroma, H is hue in degrees 0–360.</summary>
public readonly record struct OkLch(double L, double C, double H);

public enum CvdKind { Protan, Deutan }

/// <summary>
/// sRGB ↔ linear RGB ↔ OKLab ↔ OKLCH (Björn Ottosson), gamut mapping, colour distance and
/// colour-vision-deficiency simulation. Conversions and Machado matrices match docs/diagram-palettes/make_palettes.py
/// (PaletteGenerator's score blends CVD distance differently).
/// </summary>
public static class OkColor
{
    private static readonly double[] LinearTable = Enumerable.Range(0, 256).Select(i => ToLinear(i / 255d)).ToArray();

    public static double ToLinear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
    public static double FromLinear(double c) => c <= .0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - .055;
    public static double ToLinear(byte c) => LinearTable[c];

    public static OkLab FromLinearRgb(double r, double g, double b)
    {
        var l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
        var m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
        var s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        return new(.2104542553 * l + .7936177850 * m - .0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
            .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }

    public static (double R, double G, double B) ToLinearRgb(OkLab lab)
    {
        var l = lab.L + .3963377774 * lab.A + .2158037573 * lab.B;
        var m = lab.L - .1055613458 * lab.A - .0638541728 * lab.B;
        var s = lab.L - .0894841775 * lab.A - 1.2914855480 * lab.B;
        l *= l * l; m *= m * m; s *= s * s;
        return (4.0767416621 * l - 3.3077115913 * m + .2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s,
            -.0041960863 * l - .7034186147 * m + 1.7076147010 * s);
    }

    public static OkLab ToOkLab(ColorRgba colour) => FromLinearRgb(ToLinear(colour.R), ToLinear(colour.G), ToLinear(colour.B));
    public static OkLab ToOkLab(string hex) => ToOkLab(ColorRgba.Parse(hex));

    public static OkLch ToOklch(OkLab lab)
    {
        var hue = Math.Atan2(lab.B, lab.A) * 180 / Math.PI;
        return new(lab.L, Math.Sqrt(lab.A * lab.A + lab.B * lab.B), hue < 0 ? hue + 360 : hue);
    }
    public static OkLch ToOklch(ColorRgba colour) => ToOklch(ToOkLab(colour));

    public static OkLab FromLch(double l, double c, double hueDeg)
    {
        var h = hueDeg * Math.PI / 180;
        return new(l, c * Math.Cos(h), c * Math.Sin(h));
    }

    /// <summary>Opaque sRGB bytes; linear channels are clamped to [0, 1] before encoding.</summary>
    public static ColorRgba ToColor(OkLab lab, byte alpha = 255)
    {
        var (r, g, b) = ToLinearRgb(lab);
        return new(Encode(r), Encode(g), Encode(b), alpha);
    }

    private static byte Encode(double linear) =>
        (byte)Math.Clamp(Math.Round(FromLinear(Math.Clamp(linear, 0, 1)) * 255, MidpointRounding.AwayFromZero), 0, 255);

    public static bool InGamut(OkLab lab, double tolerance = 1e-9)
    {
        var (r, g, b) = ToLinearRgb(lab);
        return r >= -tolerance && r <= 1 + tolerance && g >= -tolerance && g <= 1 + tolerance && b >= -tolerance && b <= 1 + tolerance;
    }

    /// <summary>Largest chroma at this lightness and hue that stays inside sRGB [0, 1]³ (18-step binary search).</summary>
    public static double MaxChroma(double l, double hueDeg)
    {
        if (!double.IsFinite(l) || !double.IsFinite(hueDeg) || l <= 0 || l >= 1) return 0;
        double lo = 0, hi = .5;
        for (var i = 0; i < 18; i++)
        {
            var mid = (lo + hi) / 2;
            if (InGamut(FromLch(l, mid, hueDeg))) lo = mid; else hi = mid;
        }
        return lo;
    }

    /// <summary>An sRGB colour from OKLCH, reducing chroma until it is inside the gamut.</summary>
    public static ColorRgba FromOklch(double l, double c, double hueDeg)
    {
        if (!double.IsFinite(l) || !double.IsFinite(c) || !double.IsFinite(hueDeg))
            throw new ArgumentException("OKLCH components must be finite.");
        l = Math.Clamp(l, 0, 1);
        c = Math.Max(0, c);
        var lab = FromLch(l, c, hueDeg);
        if (!InGamut(lab)) lab = FromLch(l, Math.Min(c, MaxChroma(l, hueDeg)), hueDeg);
        return ToColor(lab);
    }

    /// <summary>Euclidean OKLab distance scaled by 100 (ΔE OK).</summary>
    public static double Distance(OkLab a, OkLab b)
    {
        var dl = a.L - b.L; var da = a.A - b.A; var db = a.B - b.B;
        return 100 * Math.Sqrt(dl * dl + da * da + db * db);
    }
    public static double Distance(ColorRgba a, ColorRgba b) => Distance(ToOkLab(a), ToOkLab(b));

    // Machado, Oliveira & Fernandes 2009, severity 1.0, applied to linear RGB.
    private static readonly double[,] Protan = { { .152286, 1.052583, -.204868 }, { .114503, .786281, .099216 }, { -.003882, -.048116, 1.051998 } };
    private static readonly double[,] Deutan = { { .367322, .860646, -.227968 }, { .280085, .672501, .047413 }, { -.011820, .042940, .968881 } };

    /// <summary>OKLab of the colour as seen with full protanopia or deuteranopia (unrounded).</summary>
    public static OkLab SimulateCvdLab(ColorRgba colour, CvdKind kind)
    {
        var m = kind == CvdKind.Protan ? Protan : Deutan;
        double r = ToLinear(colour.R), g = ToLinear(colour.G), b = ToLinear(colour.B);
        double Row(int i) => Math.Clamp(m[i, 0] * r + m[i, 1] * g + m[i, 2] * b, 0, 1);
        return FromLinearRgb(Row(0), Row(1), Row(2));
    }

    /// <summary>The colour as seen with full protanopia or deuteranopia, keeping its alpha.</summary>
    public static ColorRgba SimulateCvd(ColorRgba colour, CvdKind kind) => ToColor(SimulateCvdLab(colour, kind), colour.A);

    /// <summary>
    /// Linear interpolation in OKLab with linear alpha. Exact endpoints: t ≤ 0 returns
    /// <paramref name="a"/> and t ≥ 1 returns <paramref name="b"/>.
    /// </summary>
    public static ColorRgba Interpolate(ColorRgba a, ColorRgba b, double t)
    {
        if (!(t > 0)) return a;
        if (t >= 1) return b;
        if (a.R == b.R && a.G == b.G && a.B == b.B)
            return a with { A = MixAlpha(a.A, b.A, t) };
        var p = ToOkLab(a); var q = ToOkLab(b);
        var lab = new OkLab(p.L + (q.L - p.L) * t, p.A + (q.A - p.A) * t, p.B + (q.B - p.B) * t);
        return ToColor(lab, MixAlpha(a.A, b.A, t));
    }

    private static byte MixAlpha(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t, MidpointRounding.AwayFromZero);
}
