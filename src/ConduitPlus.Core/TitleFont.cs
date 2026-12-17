using System.Globalization;

namespace ConduitPlus.Core;

/// <summary>Passes title font properties through the existing canvas font argument.</summary>
public sealed record TitleFont(string Family, TitleWeight Weight, bool Italic, double Tracking)
{
    private const string Prefix = "\u0001title-font:";

    public static string Encode(string family, TitleWeight weight, bool italic, double tracking) =>
        FormattableString.Invariant($"{Prefix}{(int)weight}:{(italic ? 1 : 0)}:{tracking:R}:{family}");

    public static TitleFont? Decode(string font)
    {
        if (!font.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parts = font[Prefix.Length..].Split(':', 4);
        if (parts.Length != 4 || !Enum.TryParse<TitleWeight>(parts[0], out var weight) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var tracking)) return null;
        return new(parts[3], weight, parts[1] == "1", double.IsFinite(tracking) ? tracking : 0);
    }

    /// <summary>Use spacing only where both text engines can position individual glyphs safely.</summary>
    public double Spacing(string text, double size)
    {
        if (Tracking == 0 || text.Length < 2 || text.Any(c => !CanTrack(c))) return 0;
        // Keep the tightening below the advance of narrow Latin glyphs.
        return Math.Max(Tracking, -size * .1);
    }

    private static bool CanTrack(char c) =>
        c is >= ' ' and <= '~' or >= '\u00a0' and <= '\u02af' or >= '\u2010' and <= '\u2027';
}
