namespace ConduitPlus.Core;

public sealed record DiagramPaletteResult(string[] Colours, ColourMessage[] Messages);

/// <summary>
/// Diagram colours, independent of the card theme. Categorical styles keep their curated lead colours and
/// grow without repeating; scales are sampled evenly.
/// </summary>
public static class DiagramPalette
{
    public static DiagramPaletteResult Create(string? style, int count, int shift = 0, PaletteOrderMode orderMode = PaletteOrderMode.Stable) =>
        CreateFromPalette(string.IsNullOrWhiteSpace(style) ? null : [style], count, shift, orderMode);

    /// <summary>A named style (optionally " reversed") or 2–256 custom seed colours; empty uses Programme.</summary>
    public static DiagramPaletteResult CreateFromPalette(IReadOnlyList<string>? palette, int count, int shift = 0, PaletteOrderMode orderMode = PaletteOrderMode.Stable)
    {
        ColourPalette.ValidateCount(count);
        var values = palette?.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToArray() ?? [];
        if (count == 0)
        {
            if (values.Length > 1)
            {
                ThrowIfMultiplePaletteNames(values);
                Palettes.Resolve(values, "Programme", []);
            }
            else if (values.Length == 1 && (values[0].StartsWith('#') || values[0].Contains(',') || Palettes.TryColour(values[0], out _)))
                Palettes.Resolve(values, "Programme", []);
            return new([], []);
        }
        var messages = new List<ColourMessage>();
        ColourPalette resolved;
        if (values.Length <= 1)
        {
            var name = values.Length == 0 ? "Programme" : values[0];
            var reversed = name.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase);
            var lookup = reversed ? name[..^9].TrimEnd() : name;
            var named = Palettes.All.FirstOrDefault(p => string.Equals(p.Name.Replace('–', '-'), lookup.Replace('–', '-'), StringComparison.OrdinalIgnoreCase));
            if (named is null)
            {
                if (name.StartsWith('#') || name.Contains(','))
                    Palettes.Resolve(values, "Programme", messages); // throws: one colour is not a palette
                messages.Add(new(ColourMessageLevel.Warning, $"Unknown style '{name}'; using Programme. Right-click Style for the list."));
                named = Palettes.Styles[0];
                reversed = false;
            }
            resolved = reversed ? named with { Name = named.Name + " reversed", Colours = [.. named.Colours.Reverse()] } : named;
        }
        else
        {
            ThrowIfMultiplePaletteNames(values);
            resolved = Palettes.Resolve(values, "Programme", messages);
        }

        if (resolved.Kind != PaletteKind.Categorical)
        {
            messages.Add(new(ColourMessageLevel.Remark, $"{resolved.Name} is a scale: sampled evenly; Shift is ignored."));
            return new(resolved.Take(count), messages.ToArray());
        }
        var colours = resolved.Take(count, shift, orderMode);
        if (resolved.Name == "Custom")
        {
            var seeds = resolved.Colours.ToHashSet(StringComparer.Ordinal);
            var generated = colours.Count(c => !seeds.Contains(c));
            if (generated > 0)
                messages.Add(new(ColourMessageLevel.Remark, $"Custom palette has {resolved.Colours.Length} colours; {generated} more generated to match."));
        }
        if (count > 24)
            messages.Add(new(ColourMessageLevel.Remark, $"{count} colours: colours beyond 24 are harder to distinguish at a glance."));
        return new(colours, messages.ToArray());
    }

    private static bool IsPaletteName(string value)
    {
        var name = value.Trim();
        if (name.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase)) name = name[..^9].TrimEnd();
        var normal = name.Replace('–', '-');
        return Palettes.All.Any(p => string.Equals(p.Name.Replace('–', '-'), normal, StringComparison.OrdinalIgnoreCase));
    }

    private static void ThrowIfMultiplePaletteNames(string[] values)
    {
        if (values.Length > 1 && values.Any(IsPaletteName))
            throw new ArgumentException("Style takes one palette name, or 2–256 seed colours; use separate Colour Palette components for multiple styles.");
    }
}
