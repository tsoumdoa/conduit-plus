namespace ConduitPlus.Core;

/// <summary>Preflight the 32-bit card bitmaps of one captured overlay before allocating any of them.
/// Allow two full 8K frames of card pixels. The host image and native textures are additional.</summary>
public static class CaptureRasterBudget
{
    public static void Check(IEnumerable<Size2> sizes, double scale, int margin)
    {
        long remainingPixels = 256L * 1024 * 1024 / 4;
        foreach (var size in sizes)
        {
            var width = checked((int)Math.Ceiling(size.Width * scale) + 2 * margin);
            var height = checked((int)Math.Ceiling(size.Height * scale) + 2 * margin);
            remainingPixels -= (long)width * height;
            if (remainingPixels < 0)
                throw new ArgumentOutOfRangeException(nameof(scale), "Card rasters exceed 256 MiB per overlay. Reduce capture resolution.");
        }
    }
}
