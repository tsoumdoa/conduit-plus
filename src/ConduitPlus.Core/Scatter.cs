using System.Globalization;

namespace ConduitPlus.Core;

public static class Scatter
{
    public const double DefaultSize = 6;
    public const double MinSize = 2;
    public const double MaxSize = 24;
    private const double AxisFontSize = 10;

    public sealed record Point(int Index, Point2 Center, double Diameter);
    public sealed record Axis(double[] Ticks)
    {
        public double Position(double value)
        {
            var lo = Ticks[0];
            var hi = Ticks[^1];
            if (lo == hi) return .5;
            var span = hi - lo;
            return double.IsFinite(span) ? (value - lo) / span :
                (value / 2 - lo / 2) / (hi / 2 - lo / 2);
        }
    }
    public sealed record Layout(Rect2 Plot, Axis X, Axis Y, string[] XLabels, string[] YLabels, Point[] Points)
    {
        public double XAt(double value) => Plot.X + X.Position(value) * Plot.Width;
        public double YAt(double value) => Plot.Y + (1 - Y.Position(value)) * Plot.Height;
    }

    public static double Height(CardForm form) => form.Compact ? 158 : 228;

    public static bool HasPoint(CardSpec c, int i) => c.XValues is { } xs && i < xs.Length &&
        xs[i].HasValue && c.Values[i].HasValue;

    public static IEnumerable<int> PointIndices(CardSpec c) =>
        Enumerable.Range(0, c.Values.Length).Where(i => HasPoint(c, i));

    public static Layout Geometry(CardSpec c, Theme? theme = null)
    {
        var indices = PointIndices(c).ToArray();
        var x = Range(indices.Select(i => c.XValues![i]!.Value));
        var y = Range(indices.Select(i => c.Values[i]!.Value));
        var xLabels = TickLabels(x);
        var yLabels = TickLabels(y);
        var font = (theme ?? Theme.Paper).Font;
        var yWidth = yLabels.Max(label => TextMetrics.Measurer(label, AxisFontSize, font).Width);
        var left = Math.Clamp(Math.Ceiling(yWidth) + 21, 58, c.Width - 104);
        var plot = new Rect2(left, 55, c.Width - left - 46, Height(c.Form) - 104);
        var layout = new Layout(plot, x, y, xLabels, yLabels, []);
        var sizes = c.PointSizes;
        return layout with
        {
            Points = indices.Select(i => new Point(i, new(layout.XAt(c.XValues![i]!.Value),
                layout.YAt(c.Values[i]!.Value)), At(sizes, i, DefaultSize))).ToArray()
        };
    }

    private static Axis Range(IEnumerable<double> values)
    {
        var lo = double.PositiveInfinity;
        var hi = double.NegativeInfinity;
        foreach (var value in values)
        {
            lo = Math.Min(lo, value);
            hi = Math.Max(hi, value);
        }
        if (lo > hi) return new([0, 1]);
        if (lo == hi) return new([lo]);
        var ticks = ChartTicks.Nice(lo, hi).Distinct().ToArray();
        return new(ticks[0] <= lo && ticks[^1] >= hi ? ticks : [lo, hi]);
    }

    private static T At<T>(T[]? values, int index, T fallback) =>
        values is { Length: > 0 } ? values[values.Length == 1 ? 0 : index] : fallback;

    public static HitRegion[] Hits(CardSpec c, Theme t) => Geometry(c, t).Points.Select(p =>
    {
        var bounds = Circle(p.Center, Math.Max(8, p.Diameter));
        return new HitRegion(c.Keys[p.Index], bounds.X, bounds.Y, bounds.Width, bounds.Height) { Circular = true };
    }).ToArray();

    public static string[]? Tooltip(CardSpec c, int i)
    {
        if (!HasPoint(c, i)) return null;
        var label = string.IsNullOrWhiteSpace(c.Labels[i]) ? c.Keys[i] : c.Labels[i];
        return [label, $"{AxisName(c.XAxis, "X")}: {Format(c.XValues![i]!.Value, "R")}",
            $"{AxisName(c.YAxis, "Y")}: {Format(c.Values[i]!.Value, "R")}"];
    }

    private static string AxisName(string? caption, string fallback) =>
        string.IsNullOrWhiteSpace(caption) ? fallback : caption;

    private static string Format(double value, string precision) =>
        NumericText.TrueMinus(value.ToString(precision, CultureInfo.InvariantCulture));

    private static string[] TickLabels(Axis axis)
    {
        var labels = axis.Ticks.Select(tick => Format(tick, "G4")).ToArray();
        return labels.Distinct().Count() == labels.Length ? labels :
            axis.Ticks.Select(tick => Format(tick, "R")).ToArray();
    }

    private static Rect2 Circle(Point2 center, double diameter) =>
        new(center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);

    public static void Paint(ICanvas2D canvas, CardSpec c, Theme t)
    {
        var layout = Geometry(c, t);
        var plot = layout.Plot;
        var right = plot.X + plot.Width;
        var bottom = plot.Y + plot.Height;
        void Text(string text, Point2 p) => canvas.Text(text, p, AxisFontSize, t.Muted, t.Font);
        double Width(string text) => canvas.MeasureText(text, AxisFontSize, t.Font).Width;
        var yLabels = layout.YLabels;
        var labelWidth = plot.X - 19;
        var yFontSize = AxisFontSize * Math.Min(1, labelWidth / yLabels.Max(Width));
        // Keep endpoint labels visible and leave room for marks at axis bounds.
        var nextY = double.PositiveInfinity;
        for (var i = 0; i < yLabels.Length; i++)
        {
            var y = layout.YAt(layout.Y.Ticks[i]);
            canvas.Line(new(plot.X, y), new(right, y), t.Line);
            if (y > nextY - 15 || (i > 0 && i < yLabels.Length - 1 && y < plot.Y + 15)) continue;
            var width = canvas.MeasureText(yLabels[i], yFontSize, t.Font).Width;
            canvas.Text(yLabels[i], new(Math.Max(4, plot.X - 15 - width), y - 7), yFontSize, t.Muted, t.Font);
            nextY = y;
        }
        var xLabels = layout.XLabels;
        var nextX = 4d;
        var lastLeft = LabelLeft(layout.X.Ticks[^1], Width(xLabels[^1]));
        double LabelLeft(double value, double width) =>
            Math.Clamp(layout.XAt(value) - width / 2, 4, Math.Max(4, c.Width - 4 - width));
        for (var i = 0; i < xLabels.Length; i++)
        {
            var x = layout.XAt(layout.X.Ticks[i]);
            var width = Width(xLabels[i]);
            var left = LabelLeft(layout.X.Ticks[i], width);
            canvas.Line(new(x, plot.Y), new(x, bottom), t.Line);
            if (left < nextX || (i > 0 && i < xLabels.Length - 1 && left + width + 4 > lastLeft)) continue;
            Text(xLabels[i], new(left, bottom + 14));
            nextX = left + width + 4;
        }
        canvas.Line(new(plot.X, plot.Y), new(plot.X, bottom), t.Axis);
        canvas.Line(new(plot.X, bottom), new(right, bottom), t.Axis);
        using (canvas.Clip(new(t.Padding, 32, c.Width - 2 * t.Padding, 15)))
            Text(AxisName(c.YAxis, "Y"), new(t.Padding, 32));
        using (canvas.Clip(new(t.Padding, bottom + 30, c.Width - 2 * t.Padding, 15)))
        {
            var caption = AxisName(c.XAxis, "X");
            Text(caption, new(Math.Max(t.Padding, plot.X + (plot.Width - Width(caption)) / 2), bottom + 30));
        }
        if (layout.Points.Length == 0)
        {
            const string empty = "No valid points";
            Text(empty, new(plot.X + (plot.Width - Width(empty)) / 2, plot.Y + plot.Height / 2 - 7));
            return;
        }
        var selected = c.SelectedKeys.ToHashSet(StringComparer.Ordinal);
        var hovered = c.HoveredKeys.ToHashSet(StringComparer.Ordinal);
        foreach (var point in layout.Points)
        {
            var key = c.Keys[point.Index];
            var size = point.Diameter;
            if (selected.Contains(key)) Dot(point.Center, size + 6, t.Accent);
            else if (hovered.Contains(key) || c.HoverKey == key) Dot(point.Center, size + 6, t.Ink);
            if (selected.Contains(key) || hovered.Contains(key) || c.HoverKey == key)
                Dot(point.Center, size + 2, t.Surface);
            Dot(point.Center, size, At(c.Colors, point.Index, t.Accent));
        }
        void Dot(Point2 center, double diameter, string colour) =>
            canvas.RoundedRect(Circle(center, diameter), diameter / 2, colour);
    }
}
