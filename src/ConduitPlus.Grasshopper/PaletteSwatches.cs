using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using ConduitPlus.Core;

namespace ConduitPlus.Grasshopper;

/// <summary>Small preview strips for palette menu items; rendered once per option and kept for the session.</summary>
internal static class PaletteSwatches
{
    public const int Width = 48, Height = 12;
    private const int CategoricalBlocks = 8;
    private static readonly ConcurrentDictionary<string, Bitmap?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A swatch for a named palette option (optionally " reversed"), or null when it has no palette.
    /// Cloned per menu item so host menu teardown never disposes the cached master.</summary>
    public static Bitmap? For(InputOption option)
    {
        if (option.Value is not { Length: > 0 } value || Cache.GetOrAdd(value, Render) is not { } master) return null;
        try { return (Bitmap)master.Clone(); }
        catch (Exception e) when (e is ArgumentException or ExternalException or InvalidOperationException) { return null; }
    }

    private static Bitmap? Render(string name)
    {
        try
        {
            var messages = new List<ColourMessage>();
            var palette = Palettes.Resolve([name], "Programme", messages);
            if (messages.Count > 0) return null; // not a palette name
            var bitmap = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                if (palette.Kind == PaletteKind.Categorical)
                {
                    // Discrete blocks: the first colours a diagram would use.
                    var colours = palette.Take(CategoricalBlocks);
                    for (var i = 0; i < colours.Length; i++)
                    {
                        var left = i * Width / colours.Length; var right = (i + 1) * Width / colours.Length;
                        using var brush = new SolidBrush(Colour(colours[i]));
                        g.FillRectangle(brush, left, 0, right - left, Height);
                    }
                }
                else
                {
                    // Smooth OKLab gradient: one column per pixel, sampled exactly as Colour Scale maps values.
                    for (var x = 0; x < Width; x++)
                    {
                        using var pen = new Pen(Colour(palette.ColourAt((x + .5) / Width)));
                        g.DrawLine(pen, x, 0, x, Height - 1);
                    }
                }
                using var border = new Pen(Color.FromArgb(0x50, 0, 0, 0));
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
            return bitmap;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or InvalidOperationException or PlatformNotSupportedException or TypeInitializationException)
        {
            return null;
        }
    }

    private static Color Colour(string hex)
    {
        var c = ColorRgba.Parse(hex);
        return Color.FromArgb(c.R, c.G, c.B);
    }
}
