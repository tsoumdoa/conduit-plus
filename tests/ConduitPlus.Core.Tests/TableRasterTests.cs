using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ConduitPlus.Rendering;
using Xunit;

namespace ConduitPlus.Core.Tests;

[Collection("Table text metrics")]
public sealed class TableRasterTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void FittedTableTextHasNoAdditionalGdiEllipsesAcrossFourHundredWidths(double scale)
    {
        var previous = TextMetrics.Measurer;
        GdiCanvas.RegisterTextMetrics();
        try
        {
            foreach (var six in new[] { false, true })
            {
                var source = new CardSpec { Id = "raster", Kind = CardKind.Table, Title = "Analysis", Decimals = 1,
                    Headers = six ? ["Room", "Level", "Area m²", "DA %", "UDI %", "Glare"] : ["Room", "Daylight autonomy %", "UDI %"],
                    Rows = six ? [new("r", ["Room", "1", "25.5", "48.7", "61.4", "0.3"])] : [new("r", ["Room", "48.7", "61.4"])] };
                for (var width = 200; width <= 600; width++)
                {
                    var card = source with { Width = width, SortColumn = width % source.Headers.Length };
                    using var actual = RasterDrawing.Render(card, Theme.Paper, scale);
                    using var expected = new Bitmap(actual.Width, actual.Height, PixelFormat.Format32bppPArgb);
                    using (var graphics = Graphics.FromImage(expected))
                    {
                        graphics.ScaleTransform((float)scale, (float)scale);
                        using var canvas = new GdiCanvas(graphics, transparentBackground: true);
                        // Same paint commands and clips, with GDI's implicit ellipsis disabled.
                        // Pixel equality proves the real renderer drew every already-fitted string.
                        CardPainter.Paint(new NoImplicitEllipsis(canvas, graphics), card, Theme.Paper);
                    }
                    if (!Pixels(actual).AsSpan().SequenceEqual(Pixels(expected)))
                        Assert.Fail($"Unexpected GDI trimming: {source.Headers.Length} columns, width {width}, scale {scale}. {Evidence(card, scale, actual, expected)}");
                }
            }
        }
        finally { TextMetrics.Measurer = previous; }
    }

    // A mismatch here has been seen once and not reproduced. Say where it is and whether the renderer repeats it, so the
    // next occurrence tells real trimming (same place, repeatable) from a transient GDI+ or font difference.
    private static string Evidence(CardSpec card, double scale, Bitmap actual, Bitmap expected)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "raster-failures");
        Directory.CreateDirectory(folder);
        var name = FormattableString.Invariant($"{card.Headers.Length}-{card.Width}-{scale}");
        actual.Save(Path.Combine(folder, name + "-actual.png")); expected.Save(Path.Combine(folder, name + "-expected.png"));
        byte[] a = Pixels(actual), b = Pixels(expected);
        var changed = Enumerable.Range(0, a.Length / 4).Where(i => !a.AsSpan(i * 4, 4).SequenceEqual(b.AsSpan(i * 4, 4))).ToArray();
        int[] xs = changed.Select(i => i % actual.Width).ToArray(), ys = changed.Select(i => i / actual.Width).ToArray();
        using var again = RasterDrawing.Render(card, Theme.Paper, scale);
        return $"{changed.Length} pixels differ in x {xs.Min()}-{xs.Max()}, y {ys.Min()}-{ys.Max()}; rendering again gives " +
            (Pixels(again).AsSpan().SequenceEqual(a) ? "the same" : Pixels(again).AsSpan().SequenceEqual(b) ? "the expected" : "a third") + $" picture. Images: {folder}";
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var bytes = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { bitmap.UnlockBits(data); }
    }

    private sealed class NoImplicitEllipsis(GdiCanvas canvas, Graphics graphics) : ICanvas2D
    {
        public Size2 MeasureText(string text, double size, string font) => canvas.MeasureText(text, size, font);
        public void Text(string text, Point2 p, double size, string color, string font)
        {
            if (p.Y < CardMeasure.BodyTop) { canvas.Text(text, p, size, color, font); return; }
            using var typeface = new Font(font, (float)size, FontStyle.Regular, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(GdiCanvas.ParseColor(color));
            using var format = new StringFormat(StringFormat.GenericTypographic)
            {
                FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
                Trimming = StringTrimming.None
            };
            var bounds = graphics.ClipBounds;
            // Match the real canvas's gamma-correct glyph coverage over the card surface.
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.DrawString(text, typeface, brush, new RectangleF((float)p.X, (float)p.Y,
                bounds.Right - (float)p.X, Math.Max((float)(size * 1.5), bounds.Bottom - (float)p.Y)), format);
        }
        public void Rect(Rect2 rect, string fill) => canvas.Rect(rect, fill);
        public void Gradient(Rect2 rect, IReadOnlyList<string> colors) => canvas.Gradient(rect, colors);
        public void RoundedRect(Rect2 rect, double radius, string fill) => canvas.RoundedRect(rect, radius, fill);
        public void Line(Point2 from, Point2 to, string color, double width = 1) => canvas.Line(from, to, color, width);
        public void Polyline(IReadOnlyList<Point2> points, string color, double width = 1) => canvas.Polyline(points, color, width);
        public void FillPolygon(IReadOnlyList<Point2> points, string fill) => canvas.FillPolygon(points, fill);
        public IDisposable Clip(Rect2 rect) => canvas.Clip(rect);
    }
}
