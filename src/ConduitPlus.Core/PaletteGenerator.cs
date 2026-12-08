using System.Collections.Concurrent;

namespace ConduitPlus.Core;

/// <summary>How a categorical palette grows past its curated lead colours.</summary>
public enum PaletteOrderMode
{
    /// <summary>The first N colours never change when Count grows.</summary>
    Stable,
    /// <summary>All N colours are balanced together; earlier colours may change when Count grows.</summary>
    Spread,
}

/// <summary>
/// The OKLCH envelope a style's generated colours are drawn from. Chroma is capped at
/// <paramref name="RelativeGamutCap"/> of the sRGB maximum for each lightness and hue; candidates whose
/// capped chroma falls below <paramref name="MinActualC"/> are discarded. <paramref name="HueArcs"/> are
/// inclusive degree ranges (null is the full wheel). <paramref name="CvdWeight"/> weights colour-blind
/// distance in the farthest-point score. <paramref name="IncludeGreyRamp"/> also offers neutral greys.
/// </summary>
public sealed record StyleProfile(double MinL, double MaxL, double MinC, double MaxC, double RelativeGamutCap,
    double MinActualC, (double Start, double End)[]? HueArcs, double CvdWeight, bool IncludeGreyRamp = false);

/// <summary>
/// Deterministic categorical palette extension: a 3D R3 quasirandom candidate pool inside a style's
/// OKLCH envelope, then greedy OKLab farthest-point sampling from the curated lead colours.
/// </summary>
public static class PaletteGenerator
{
    public const double MissingGuard = 5.0;
    private const double GreyShare = .35;
    private static readonly double G = 1.2207440846057595;
    private static readonly double A1 = 1 / G, A2 = 1 / (G * G), A3 = 1 / (G * G * G);

    public static StyleProfile Programme { get; } = new(.44, .83, .06, .125, .72, .045, null, .4);
    public static StyleProfile Primary { get; } = new(.38, .83, .11, .21, .90, .08, null, .3);
    public static StyleProfile Pop { get; } = new(.54, .88, .15, .27, .98, .11, null, 0);
    public static StyleProfile Pastel { get; } = new(.80, .93, .04, .105, .75, .03, null, 0);
    public static StyleProfile Earth { get; } = new(.36, .85, .03, .095, .65, .02, [(15, 155), (205, 255)], 0);
    public static StyleProfile Cool { get; } = new(.35, .87, .045, .15, .78, .035, [(135, 295)], .3);
    public static StyleProfile Accent { get; } = new(.20, .92, 0, .17, .85, 0, [(16, 36)], 0, IncludeGreyRamp: true);
    public static StyleProfile Categorical { get; } = new(.42, .82, .07, .16, .80, .05, null, 1.5);

    /// <summary>The built-in profile for a categorical palette name (ignoring " reversed"), or null.</summary>
    public static StyleProfile? ProfileFor(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^9].TrimEnd();
        return trimmed.ToUpperInvariant() switch
        {
            "PROGRAMME" => Programme,
            "PRIMARY" => Primary,
            "POP" => Pop,
            "PASTEL" => Pastel,
            "EARTH" => Earth,
            "COOL" => Cool,
            "ACCENT" => Accent,
            "CATEGORICAL" => Categorical,
            _ => null,
        };
    }

    /// <summary>An envelope that follows custom seed colours: their lightness range and typical chroma.</summary>
    public static StyleProfile AutoProfile(IReadOnlyList<string> seedHexes)
    {
        var lch = seedHexes.Select(h => OkColor.ToOklch(ColorRgba.Parse(h))).ToArray();
        if (lch.Length == 0) return Programme;
        var minL = Math.Max(.38, lch.Min(c => c.L) - .10);
        var maxL = Math.Min(.86, lch.Max(c => c.L) + .10);
        if (maxL - minL < .12)
        {
            minL = Math.Min(minL, .74);
            maxL = Math.Max(maxL, minL + .12);
        }
        var chroma = lch.Select(c => c.C).Order().ToArray();
        double Percentile(double p)
        {
            var rank = (chroma.Length - 1) * p;
            var i = (int)rank;
            return i + 1 < chroma.Length ? chroma[i] + (chroma[i + 1] - chroma[i]) * (rank - i) : chroma[i];
        }
        var medC = Percentile(.5); var p75C = Percentile(.75);
        var cMin = Math.Max(.04, medC * .6);
        var cMax = p75C > .14 ? Math.Min(.24, p75C) : Math.Min(.14, Math.Max(p75C, .08));
        cMin = Math.Min(cMin, cMax - .02);
        return new(minL, maxL, cMin, cMax, .72, Math.Max(.02, cMin * .5), null, .4);
    }

    private static readonly ConcurrentDictionary<string, string[]> BuiltInCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string[]> CustomCache = new(StringComparer.Ordinal);

    /// <summary>
    /// The first <paramref name="length"/> colours of a categorical palette's sequence, starting from its
    /// curated colours. Stable sequences are prefix-stable for every length up to 256.
    /// </summary>
    public static string[] Sequence(ColourPalette palette, int length, PaletteOrderMode mode = PaletteOrderMode.Stable)
    {
        ColourPalette.ValidateCount(length);
        var builtIn = Palettes.All.Contains(palette) || Palettes.All.Any(p => palette.Name == p.Name + " reversed");
        if (length <= palette.Colours.Length && (builtIn || palette.Colours.Distinct(StringComparer.Ordinal).Count() == palette.Colours.Length))
            return [.. palette.Colours.Take(length)];
        var cache = builtIn ? BuiltInCache : CustomCache;
        var key = $"{mode}|{(mode == PaletteOrderMode.Spread ? length : ColourPalette.MaximumCount)}|{palette.Name}|{string.Join(",", palette.Colours)}";
        if (!cache.TryGetValue(key, out var sequence))
        {
            var profile = ProfileFor(palette.Name) ?? AutoProfile(palette.Colours);
            sequence = mode == PaletteOrderMode.Stable
                ? Generate(palette.Colours, profile, ColourPalette.MaximumCount, mode)
                : Generate(palette.Colours, profile, length, mode);
            if (!builtIn && cache.Count > 64) cache.Clear();
            cache[key] = sequence;
        }
        return sequence[..length];
    }

    /// <summary>
    /// Extends <paramref name="seeds"/> to <paramref name="count"/> distinct colours. Stable keeps every seed
    /// in place and appends farthest-point picks; Spread keeps the first two seeds and balances the rest.
    /// </summary>
    public static string[] Generate(IReadOnlyList<string> seeds, StyleProfile profile, int count,
        PaletteOrderMode mode = PaletteOrderMode.Stable)
    {
        ColourPalette.ValidateCount(count);
        var normal = seeds.Select(s => ColorRgba.Parse(s).WithAlpha(255)).Select(Hex).Distinct(StringComparer.Ordinal).ToArray();
        if (count <= normal.Length) return normal[..count];
        var fixedSeeds = mode == PaletteOrderMode.Stable ? normal : normal.Take(Math.Min(2, normal.Length)).ToArray();
        var extraSeeds = mode == PaletteOrderMode.Stable ? [] : normal.Skip(fixedSeeds.Length).Distinct().ToArray();
        // Stable sizes the pool for the largest count so every prefix is identical.
        var poolSize = Math.Max(1400, (mode == PaletteOrderMode.Stable ? ColourPalette.MaximumCount : count) * 10);
        var needed = count - fixedSeeds.Length;
        var taken = new HashSet<string>(fixedSeeds, StringComparer.Ordinal);
        var pool = new List<Candidate>();
        foreach (var hex in extraSeeds)
            if (taken.Add(hex)) pool.Add(new(hex, profile.CvdWeight > 0));
        pool.AddRange(Candidates(profile, poolSize, needed - pool.Count, taken));

        var picks = new List<string>(fixedSeeds);
        var chosen = fixedSeeds.Select(h => new Candidate(h, profile.CvdWeight > 0)).ToList();
        var best = new double[pool.Count];
        for (var i = 0; i < pool.Count; i++)
        {
            best[i] = double.PositiveInfinity;
            foreach (var s in chosen) best[i] = Math.Min(best[i], Score(pool[i], s, profile.CvdWeight));
        }
        var used = new bool[pool.Count];
        while (picks.Count < count)
        {
            var index = -1; var score = double.NegativeInfinity;
            for (var i = 0; i < pool.Count; i++)
            {
                if (used[i]) continue;
                // Rounded scores make the first index win near-ties on every platform.
                var rounded = Math.Round(best[i], 6);
                if (rounded > score) { score = rounded; index = i; }
            }
            if (index < 0) throw new InvalidOperationException("Palette candidate pool exhausted.");
            used[index] = true;
            var pick = pool[index];
            picks.Add(pick.Hex);
            for (var i = 0; i < pool.Count; i++)
                if (!used[i]) best[i] = Math.Min(best[i], Score(pool[i], pick, profile.CvdWeight));
        }
        return [.. picks];
    }

    private static string Hex(ColorRgba c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Farthest-point distance; intentionally blends .7·dE + .3·min(dE, w·dCvd) rather than pure min(dE, w·dCvd) as in make_palettes.py.</summary>
    private static double Score(Candidate c, Candidate s, double w)
    {
        var dE = OkColor.Distance(c.Lab, s.Lab);
        if (w <= 0) return dE;
        var dCvd = Math.Min(OkColor.Distance(c.Protan, s.Protan), OkColor.Distance(c.Deutan, s.Deutan));
        return .7 * dE + .3 * Math.Min(dE, w * dCvd);
    }

    private sealed class Candidate
    {
        public Candidate(string hex, bool cvd)
        {
            Hex = hex;
            var c = ColorRgba.Parse(hex);
            Lab = OkColor.ToOkLab(c);
            if (cvd) { Protan = OkColor.SimulateCvdLab(c, CvdKind.Protan); Deutan = OkColor.SimulateCvdLab(c, CvdKind.Deutan); }
        }
        public string Hex { get; }
        public OkLab Lab { get; }
        public OkLab Protan { get; }
        public OkLab Deutan { get; }
    }

    /// <summary>
    /// Up to <paramref name="target"/> distinct, gamut-clipped candidates in the profile's envelope, away from
    /// the No data grey. Falls back (more samples, then relaxing the grey guard, then the whole gamut) only
    /// when the envelope cannot supply <paramref name="minimum"/> colours.
    /// </summary>
    private static List<Candidate> Candidates(StyleProfile profile, int target, int minimum, HashSet<string> taken)
    {
        var missing = OkColor.ToOkLab(ColorRgba.Parse(Palettes.Missing));
        var cvd = profile.CvdWeight > 0;
        var result = new List<Candidate>();
        var nearMissing = new List<string>();
        var arcs = profile.HueArcs is { Length: > 0 } a ? a : [(0d, 360d)];
        var arcTotal = arcs.Sum(r => r.End - r.Start);
        double Hue(double u)
        {
            var d = u * arcTotal;
            foreach (var (start, end) in arcs)
            {
                if (d <= end - start) return (start + d) % 360;
                d -= end - start;
            }
            return arcs[^1].End % 360;
        }
        void Add(ColorRgba colour)
        {
            var hex = Hex(colour);
            if (!taken.Add(hex)) return;
            if (OkColor.Distance(OkColor.ToOkLab(colour), missing) < MissingGuard) { nearMissing.Add(hex); return; }
            result.Add(new(hex, cvd));
        }
        ColorRgba Sample(StyleProfile p, long i)
        {
            var u1 = Frac(.5 + A1 * i); var u2 = Frac(.5 + A2 * i); var u3 = Frac(.5 + A3 * i);
            var l = p.MinL + u1 * (p.MaxL - p.MinL);
            if (p.IncludeGreyRamp && u3 < GreyShare) return OkColor.FromOklch(l, 0, 0);
            if (p.IncludeGreyRamp) u3 = (u3 - GreyShare) / (1 - GreyShare);
            var h = Hue(u2);
            // Uniform in the chroma annulus' area, then capped relative to the gamut boundary.
            var c = Math.Sqrt(p.MinC * p.MinC + u3 * (p.MaxC * p.MaxC - p.MinC * p.MinC));
            c = Math.Min(c, p.RelativeGamutCap * OkColor.MaxChroma(l, h));
            return c < p.MinActualC ? default : OkColor.FromOklch(l, c, h);
        }
        long index = 0;
        var limit = (long)target * 8;
        while (result.Count < target && index < limit)
        {
            index++;
            var colour = Sample(profile, index);
            if (colour.A == 0) continue;
            Add(colour);
        }
        if (result.Count >= minimum) return result;
        // Relax the No data guard before leaving the style's envelope.
        foreach (var hex in nearMissing) result.Add(new(hex, cvd));
        var relaxed = nearMissing.Count;
        if (result.Count >= minimum) return result;
        // Last resort for very large counts in a narrow envelope: sample the whole sRGB gamut.
        var wide = new StyleProfile(.15, .97, 0, .32, 1, 0, null, profile.CvdWeight);
        arcs = [(0d, 360d)]; arcTotal = 360;
        for (long i = 1; result.Count < minimum && i < 200_000; i++)
        {
            var colour = Sample(wide, i);
            if (colour.A != 0) Add(colour);
        }
        foreach (var hex in nearMissing.Skip(relaxed)) result.Add(new(hex, cvd));
        return result;
    }

    private static double Frac(double x) => x - Math.Floor(x);
}
