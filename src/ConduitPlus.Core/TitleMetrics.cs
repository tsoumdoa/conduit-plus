namespace ConduitPlus.Core;

public sealed record TitleLayout(string[] Title, string[] Subtitle, string[] Description, double ContentWidth, Size2 Size)
{
    public IReadOnlyList<TitleBlockLayout> Blocks { get; init; } = [];
    public double Padding { get; init; }
}

public sealed record TitleLineLayout(string Text, double Width, Point2 Origin);
public sealed record TitleBlockLayout(IReadOnlyList<TitleLineLayout> Lines, string Font, double FontSize,
    double LineHeight, double MinimumLineHeight, string Ink, string? Halo, bool LowContrast);

public static class TitleMetrics
{
    private static readonly (double Size, double LineHeight, TitleWeight Weight)[] Defaults =
        [(26, 32, TitleWeight.Semibold), (14, 20, TitleWeight.Regular), (12, 18, TitleWeight.Regular)];
    private static readonly Point2[] HaloOffsets =
        [new(-.6, 0), new(.6, 0), new(0, -.6), new(0, .6), new(-.4, -.4), new(.4, -.4), new(-.4, .4), new(.4, .4)];
    /// <summary>Inset of plain title text from its slot edge, in design units.</summary>
    public const double PlainPadding = 4;
    /// <summary>Text colour of a plain Title with no Colour set.</summary>
    public const string PlainInk = "#000000";
    public sealed record InkChoice(string Ink, string? Halo);
    private static double Luminance(ColorRgba color)
    {
        static double Linear(byte channel)
        {
            var v = channel / 255d;
            return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
    /// <summary>Choose the higher-contrast black or white ink using relative sRGB luminance.</summary>
    public static string InkForBackground(ColorRgba background) =>
        Luminance(background) > Math.Sqrt(.0525) - .05 ? PlainInk : "#FFFFFF";

    /// <summary>Maximise worst-case contrast over gradient corners / render background colours.
    /// Mixed light and dark backgrounds need a thin translucent contrasting halo at the glyph edges.</summary>
    public static InkChoice ChooseInk(IEnumerable<ColorRgba> backgrounds, ColorRgba surface)
    {
        var luminances = backgrounds.Select(Luminance).ToArray();
        if (luminances.Length == 0) throw new ArgumentException("At least one background is required.", nameof(backgrounds));
        var black = (luminances.Min() + .05) / .05;
        var white = 1.05 / (luminances.Max() + .05);
        var ink = black == white ? InkForBackground(surface) : black > white ? PlainInk : "#FFFFFF";
        if (Math.Max(black, white) >= 3) return new(ink, null);
        // 65% opposite ink keeps >3:1 even composited onto the worst black/white
        // background, with less visual weight than the former opaque surface outline.
        var halo = ink == PlainInk ? "#FFFFFFA6" : "#000000A6";
        return new(ink, halo);
    }
    public static TitleLayout Layout(CardSpec c, Theme t, Func<string, double, string, Size2> measure)
    {
        var style = c.TitleStyle ?? new TitleStyle();
        var max = c.Form.Width ?? 400;
        var padding = Math.Min(max / 2, style.Padding ?? (c.Background == TitleBackground.Plain ? PlainPadding : t.Padding));
        var width = Math.Max(0, max - 2 * padding);
        var alignment = style.Alignment ?? c.WiredSlot switch
        {
            Slot.Tc or Slot.Bc => TitleAlignment.Centre,
            Slot.Tr or Slot.Br => TitleAlignment.Right,
            _ => TitleAlignment.Left
        };
        var backgrounds = TextBackgrounds(c, t);
        var automatic = style.Fill is null ? null : ChooseInk(backgrounds, ColorRgba.Parse(t.Surface));
        var blocks = new[]
        {
            Measure(c.Title, style.Title, 0, c.Form.TitleLines ?? 2),
            Measure(c.Subtitle, style.Subtitle, 1, c.Form.DropSubtitle ? 0 : 2),
            Measure(c.Text, style.Description, 2, c.Form.DescriptionLines ?? 4)
        };
        var widest = blocks.SelectMany(b => b.Lines).Select(line => line.Width).DefaultIfEmpty().Max();
        var contentWidth = Math.Min(width, widest);
        double[] gaps = [0, style.SubtitleGap ?? 2, style.DescriptionGap ?? 4];
        var y = padding;
        var hasText = false;
        for (var i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            if (block.Lines.Count == 0) continue;
            if (hasText) y += gaps[i];
            hasText = true;
            var positioned = new TitleLineLayout[block.Lines.Count];
            for (var j = 0; j < positioned.Length; j++)
            {
                var line = block.Lines[j];
                var extra = contentWidth - line.Width;
                var x = padding + (alignment switch
                {
                    TitleAlignment.Centre => extra / 2,
                    TitleAlignment.Right => extra,
                    _ => 0
                });
                positioned[j] = line with { Origin = new(x, y) };
                y += block.LineHeight;
            }
            blocks[i] = block with { Lines = positioned };
        }
        string[] Lines(int index) => blocks[index].Lines.Select(line => line.Text).ToArray();
        return new(Lines(0), Lines(1), Lines(2), contentWidth, new(contentWidth + 2 * padding, y + padding))
        {
            Padding = padding,
            Blocks = blocks
        };

        TitleBlockLayout Measure(string text, TitleTextStyle block, int index, int cap)
        {
            var (font, fontSize, height, minimum) = Typography(block, t, index, measure);
            var explicitInk = block.Colour ?? c.Colors.FirstOrDefault();
            var ink = explicitInk ?? automatic?.Ink ??
                (c.Background == TitleBackground.Card ? (index == 2 ? t.Muted : t.Ink) : t.PlainTitleInk);
            var halo = explicitInk is not null ? null : automatic is not null ? automatic.Halo
                : c.Background == TitleBackground.Plain ? t.PlainTitleHalo : null;
            double MeasureWidth(string line) => measure(line, fontSize, font).Width;
            var lines = string.IsNullOrWhiteSpace(text) ? [] :
                TextMetrics.Wrap(text, width, MeasureWidth, cap).Select(line => new TitleLineLayout(line, MeasureWidth(line), default)).ToArray();
            return new(lines, font, fontSize, height, minimum, ink, halo,
                explicitInk is not null && Contrast(ColorRgba.Parse(explicitInk), backgrounds) < 4.5);
        }
    }

    public static double MinimumLineHeight(TitleTextStyle style, Theme theme, int blockIndex) =>
        Typography(style, theme, blockIndex, TextMetrics.Measurer).Minimum;

    private static (string Font, double Size, double LineHeight, double Minimum) Typography(TitleTextStyle style,
        Theme theme, int index, Func<string, double, string, Size2> measure)
    {
        var defaults = Defaults[index];
        var size = style.Size ?? defaults.Size;
        var customized = style.Font is not null || style.Weight is not null || style.Italic == true ||
            style.Size is not null || style.LineHeight is not null || style.Tracking is not (null or 0);
        var font = customized
            ? TitleFont.Encode(style.Font ?? theme.Font, style.Weight ?? defaults.Weight, style.Italic ?? false, style.Tracking ?? 0)
            : index == 0 ? theme.Font + " Semibold" : theme.Font;
        var minimum = Math.Ceiling(measure("Mg", size, font).Height);
        var auto = defaults.LineHeight * size / defaults.Size;
        return (font, size, customized ? Math.Max(style.LineHeight ?? auto, minimum) : defaults.LineHeight, minimum);
    }

    private static ColorRgba[] TextBackgrounds(CardSpec card, Theme theme)
    {
        var host = (theme.ViewportBackground ?? (theme.PlainTitleInk == "#FFFFFF" ? "#000000" : "#FFFFFF"))
            .Split(',').Select(ColorRgba.Parse).ToArray();
        var fill = card.TitleStyle?.Fill ?? (card.Background == TitleBackground.Card ? theme.Surface : null);
        if (fill is null) return host;
        var colour = ColorRgba.Parse(fill);
        return host.Select(background => colour.Over(background, colour.A)).ToArray();
    }

    private static double Contrast(ColorRgba ink, IReadOnlyList<ColorRgba> backgrounds)
    {
        var a = Luminance(ink);
        var min = backgrounds.Min(Luminance);
        var max = backgrounds.Max(Luminance);
        var b = Math.Clamp(a, min, max);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    public static void Paint(ICanvas2D canvas, CardSpec c, Theme t)
    {
        var layout = Layout(c, t, TextMetrics.Measurer);
        var size = layout.Size;
        var fill = c.TitleStyle?.Fill;
        var themedCard = fill is null && c.Background == TitleBackground.Card;
        if (themedCard) ThemePainter.Shadow(canvas, size, t);
        using var clip = canvas.Clip(new(0, 0, size.Width, size.Height));
        if (themedCard)
        {
            canvas.RoundedRect(new(0, 0, size.Width, size.Height), t.Radius, t.Surface);
            ThemePainter.Border(canvas, size, t);
        }
        else if (fill is not null && ColorRgba.Parse(fill).A > 0)
            canvas.TitleFill(new(0, 0, size.Width, size.Height), t.Radius, fill);
        foreach (var block in layout.Blocks)
        {
            foreach (var line in block.Lines)
            {
                using var lineClip = canvas.Clip(new(layout.Padding - 1, line.Origin.Y - 1, layout.ContentWidth + 2, block.LineHeight + 2));
                if (block.Halo is { } halo)
                    foreach (var offset in HaloOffsets)
                        canvas.Text(line.Text, new(line.Origin.X + offset.X, line.Origin.Y + offset.Y), block.FontSize, halo, block.Font);
                canvas.Text(line.Text, line.Origin, block.FontSize, block.Ink, block.Font);
            }
        }
    }
}
