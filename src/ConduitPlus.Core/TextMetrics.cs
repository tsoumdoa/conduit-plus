using System.Globalization;

namespace ConduitPlus.Core;

public sealed record TextLayout(string[] Lines, double Top, double LineHeight, double Height);

/// <summary>CSS-pixel metrics. Hosts register once, before layout; the fallback needs no graphics runtime.</summary>
public static class TextMetrics
{
    public const int MaxLines = 30;
    public static Func<string, double, string, Size2> Measurer { get; set; } = Estimate;
    public static Size2 Estimate(string text, double size, string font) => new(text.Length * size * .6, size * 1.5);
    public static TextLayout Layout(CardSpec c, Theme t) => Layout(c, t, Measurer, c.Form.Compact ? 2 : MaxLines);
    public static TextLayout Layout(CardSpec c, Theme t, Func<string, double, string, Size2> measure, int maxLines = MaxLines)
    {

        var width = c.Width - 2 * t.Padding;
        double W(string text) => measure(text, t.FontSize, t.Font).Width;
        var lines = Wrap(c.Text, width, W, maxLines);
        var top = string.IsNullOrEmpty(c.Title) ? t.Padding : 36;
        var lineHeight = Math.Ceiling(Math.Max(t.FontSize * 1.5, measure("Mg", t.FontSize, t.Font).Height));
        return new(lines, top, lineHeight, top + lines.Length * lineHeight + t.Padding);
    }

    internal static string[] Wrap(string text, double width, Func<string, double> measure, int maxLines)
    {
        if (maxLines <= 0) return [];
        var lines = EnumerateLines().Take(maxLines + 1).ToList();
        if (lines.Count > maxLines)
        {
            lines.RemoveAt(maxLines);
            var last = lines[^1].TrimEnd();
            var elements = StringInfo.ParseCombiningCharacters(last);
            for (var i = elements.Length - 1; i >= 0 && measure(last + "…") > width; i--)
                last = last[..elements[i]];
            lines[^1] = last + "…";
        }
        return lines.ToArray();

        IEnumerable<string> EnumerateLines()
        {
            foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var line = "";
                foreach (var word in paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (measure(candidate) <= width) { line = candidate; continue; }
                    if (line.Length > 0) { yield return line; line = ""; }
                    var rest = word;
                    while (rest.Length > 0 && measure(rest) > width)
                    {
                        var boundaries = StringInfo.ParseCombiningCharacters(rest);
                        var low = 1;
                        var high = boundaries.Length;
                        while (low < high)
                        {
                            var mid = (low + high + 1) / 2;
                            if (measure(rest[..End(mid)]) <= width) low = mid;
                            else high = mid - 1;
                        }
                        var end = End(low);
                        yield return rest[..end];
                        rest = rest[end..];

                        int End(int count) => count == boundaries.Length ? rest.Length : boundaries[count];
                    }
                    line = rest;
                }
                yield return line;
            }
        }
    }
}

