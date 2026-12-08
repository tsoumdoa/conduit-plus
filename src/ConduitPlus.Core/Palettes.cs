using System.Drawing;
using System.Collections.Immutable;
using System.Globalization;

namespace ConduitPlus.Core;

public enum PaletteKind { Categorical, Sequential, Diverging, Status }
public enum ColourMessageLevel { Warning, Remark }
public sealed record ColourMessage(ColourMessageLevel Level, string Text);
public sealed record ColourPalette(string Name, PaletteKind Kind, ImmutableArray<string> Colours)
{
    public const int MaximumCount = 256;

    internal static void ValidateCount(int count)
    {
        if (count is < 0 or > MaximumCount) throw new ArgumentException("Count must be 0–256.");
    }

    /// <summary>
    /// Accepts 0–256 colours. Zero returns empty. Categorical palettes never repeat: past their curated colours
    /// they grow by OKLCH farthest-point extension (<see cref="PaletteGenerator"/>). Within 0–256,
    /// <c>Take(n, k) == Take(n + k).Skip(k)</c>; a negative Shift, or one running past 256, wraps around the
    /// first max(curated, n) colours. Ordered palettes sample evenly and ignore Shift and mode.
    /// </summary>
    public string[] Take(int count, int shift = 0, PaletteOrderMode mode = PaletteOrderMode.Stable)
    {
        ValidateCount(count);
        if (count == 0) return [];
        if (Kind != PaletteKind.Categorical)
            return Enumerable.Range(0, count).Select(i => ColourAt(count == 1 ? .5 : (double)i / (count - 1))).ToArray();
        if (shift >= 0 && (long)shift + count <= MaximumCount)
            return PaletteGenerator.Sequence(this, shift + count, mode)[shift..];
        var span = Math.Max(Colours.Length, count);
        var sequence = PaletteGenerator.Sequence(this, span, mode);
        var start = (int)(((long)shift % span + span) % span);
        return Enumerable.Range(0, count).Select(i => sequence[(start + i) % span]).ToArray();
    }

    public string ColourAt(double position)
    {
        var p = Math.Clamp(position, 0, 1) * (Colours.Length - 1);
        var i = Math.Min((int)p, Colours.Length - 2);
        var a = ColorRgba.Parse(Colours[i]); var b = ColorRgba.Parse(Colours[i + 1]);
        var c = ColourGradient.Interpolate(a, b, p - i);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}

/// <summary>
/// Theme-independent, owner-approved palettes. Diagram styles hold their curated lead colours; longer
/// categorical runs are generated in OKLCH. Ordered palettes interpolate linearly in OKLab.
/// </summary>
public static class Palettes
{
    public const string Missing = "#B4B7BD";
    private static ColourPalette Make(string name, PaletteKind kind, string hex) => new(name, kind, [.. hex.Split(' ')]);
    public static ImmutableArray<ColourPalette> Styles { get; } = [
        Make("Programme", PaletteKind.Categorical, "#F5C63C #3D7FC4 #E2553F #6DB36A #8750A8 #F0903A #2E4A75 #8A929B #45B6C8 #E98AB2 #A9C43E #A9714A"),
        Make("Primary", PaletteKind.Categorical, "#E4322B #1F56C8 #FFD500 #111111 #0F8F4A #FF8A1F #38B6E8 #9B9B9B #6B3FA0 #F29AB8"),
        Make("Pop", PaletteKind.Categorical, "#FF2E93 #00B4F0 #FFE600 #8F4BFF #FF6A13 #2FD67B #1437E0 #FFA8D8 #00D1B2 #FF3B30 #B6F000"),
        Make("Pastel", PaletteKind.Categorical, "#FEB2C3 #ACD6FF #F7EA9B #AEF4D0 #BFAFF2 #BEDE97 #86D7E0 #FFD0AE #F2BDEE #CFCAC2"),
        Make("Earth", PaletteKind.Categorical, "#B85C38 #D2A24C #8A9A6B #5E7480 #D8C3A5 #4E342A #8C3B2A #3F5E5A #86A3B8 #C99A8E #5F6B3A #A39E93"),
        Make("Accent", PaletteKind.Categorical, "#E8372C #111111 #8C8C8C #D2D2D2 #4A4A4A #F3A59E #ECECEC #6B6B6B"),
        Make("Cool", PaletteKind.Categorical, "#1F3A6E #2F6FDE #7CC0F2 #1F9E9A #FF7A59 #9ADBC5 #2E7D5B #9A95EE #CFE6F5")];

    public static ImmutableArray<ColourPalette> All { get; } = [
        Make("Categorical", PaletteKind.Categorical, "#2466C3 #9A9606 #B54303 #15A2B6 #8E7DEC #93518E #E36586 #2E7A50"),
        Make("Blue", PaletteKind.Sequential, "#CFE8FE #8CC0F2 #5196DF #296CBA #184687"),
        Make("Teal", PaletteKind.Sequential, "#C8EEE8 #7BCBC6 #31A5A5 #017B80 #095258"),
        Make("Heat", PaletteKind.Sequential, "#EFE6B1 #E3B25A #D37812 #B4410D #831826"),
        Make("Blue–Red", PaletteKind.Diverging, "#0B4C92 #6D9BD5 #DFDEDA #CF7F79 #862726"),
        Make("Purple–Green", PaletteKind.Diverging, "#633481 #AB87C7 #DFDEDA #69AA77 #015E28"),
        Make("Status", PaletteKind.Status, "#209993 #EBC75E #C83846"),
        .. Styles,
        Make("Viridis", PaletteKind.Sequential, "#440154 #3B528B #21918C #5EC962 #FDE725"),
        Make("Magma", PaletteKind.Sequential, "#000004 #51127C #B73779 #FC8961 #FCFDBF"),
        Make("Cividis", PaletteKind.Sequential, "#00204D #414D6B #7C7B78 #BCAF6F #FFEA46"),
        Make("Greys", PaletteKind.Sequential, "#F2F2F2 #BDBDBD #8A8A8A #525252 #1F1F1F"),
        Make("Greens", PaletteKind.Sequential, "#E5F5E0 #A1D99B #5DB66D #238B45 #00441B"),
        Make("Red–Yellow–Green", PaletteKind.Diverging, "#A50026 #F46D43 #FFFFBF #66BD63 #006837"),
        Make("Brown–Teal", PaletteKind.Diverging, "#8C510A #D8B365 #F5F5F5 #5AB4AC #01665E"),
        Make("Orange–Purple", PaletteKind.Diverging, "#B35806 #F1A340 #F7F7F7 #998EC3 #542788"),
        Make("Spectral", PaletteKind.Diverging, "#9E0142 #F46D43 #FFFFBF #66C2A5 #5E4FA2"),
        Make("Daylight", PaletteKind.Sequential, "#1B1F4B #2D5DA8 #3FB0C9 #F2E35B #FFF8E0"),
        Make("Solar", PaletteKind.Sequential, "#2A0B4F #7B1E7A #D9483B #F7A12B #FCF4A3"),
        Make("Comfort", PaletteKind.Diverging, "#2B5DA8 #8FC1E3 #F2F0E6 #F2A36B #B8322A"),
        Make("Wind", PaletteKind.Sequential, "#F4F8FB #A9D3E8 #4F9BC9 #2A5A9E #3B2A6B"),
    ];

    /// <summary>Normalizes named colours from the Grasshopper Palette input.</summary>
    public static string[] NormalizeInput(IReadOnlyList<string> values) => values.Select(value =>
    {
        if (values.Count == 1 && All.Any(p => string.Equals(p.Name, value, StringComparison.OrdinalIgnoreCase)))
            return value;
        var colour = Color.FromName(value);
        return colour.IsKnownColor ? $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}" : value;
    }).ToArray();

    public static ColourPalette Resolve(IReadOnlyList<string>? input, string fallback, ICollection<ColourMessage> messages)
    {
        if (input is null || input.Count == 0) input = [fallback];
        if (input.Count == 1 && !input[0].StartsWith('#') && !input[0].Contains(',') && !TryColour(input[0], out _))
        {
            var name = input[0].Trim();
            var reversed = name.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase);
            if (reversed) name = name[..^9].TrimEnd();
            static string Normal(string s) => s.Replace('–', '-').ToUpperInvariant();
            var palette = All.FirstOrDefault(p => Normal(p.Name) == Normal(name));
            if (palette is null)
            {
                messages.Add(new(ColourMessageLevel.Warning, $"Unknown palette '{input[0]}'; using {fallback}. Right-click Palette for the list."));
                palette = All.Single(p => p.Name == fallback);
            }
            return reversed ? palette with { Name = palette.Name + " reversed", Colours = [.. palette.Colours.Reverse()] } : palette;
        }
        if (input.Count < 2 || input.Count > ColourPalette.MaximumCount || input.Any(s => !TryColour(s, out _)))
            throw new ArgumentException($"Palette needs a name or 2–256 colours; got {input.Count} {(input.Count == 1 ? "colour" : "items")}.");
        return new("Custom", PaletteKind.Categorical, [.. input.Select(s => { TryColour(s, out var hex); return hex; })]);
    }

    /// <summary>A named palette (case-insensitive, ASCII hyphen allowed, optional " reversed").</summary>
    internal static bool IsName(string? value)
    {
        var name = value?.Trim() ?? "";
        if (name.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase)) name = name[..^9].TrimEnd();
        static string Normal(string s) => s.Replace('–', '-').ToUpperInvariant();
        return name.Length > 0 && All.Any(p => Normal(p.Name) == Normal(name));
    }

    /// <summary>A single colour: hex, R,G,B text or a CSS/known colour name.</summary>
    internal static bool IsColour(string? value) => value is not null && (TryColour(value, out _) || Color.FromName(value.Trim()).IsKnownColor);

    // GH colour-to-text casts use comma-separated RGB (or ARGB); hex is also useful from panels.
    internal static bool TryColour(string value, out string hex)
    {
        hex = "";
        if (value.StartsWith('#'))
        {
            try { var c = ColorRgba.Parse(value); hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}"; return true; }
            catch (FormatException) { return false; }
        }
        var alpha = value.IndexOf(" (", StringComparison.Ordinal);
        if (alpha >= 0) value = value[..alpha];
        var parts = value.Split(',');
        var bytes = parts.Select(p => byte.TryParse(p.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? (int)b : -1).ToArray();
        if (bytes.Length is not (3 or 4) || bytes.Any(b => b < 0)) return false;
        hex = $"#{bytes[^3]:X2}{bytes[^2]:X2}{bytes[^1]:X2}";
        return true;
    }
}
