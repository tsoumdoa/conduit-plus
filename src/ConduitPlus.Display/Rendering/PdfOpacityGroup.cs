using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using ConduitPlus.Core;

namespace ConduitPlus.Rendering;

/// <summary>Bridges Rhino's bundled PDF writer without shipping a second copy of its backend.</summary>
internal sealed class PdfOpacityGroup
{
    private readonly Assembly _backend;
    private readonly dynamic _form;
    private readonly dynamic _target;
    private readonly double _scale, _x, _y, _width, _height, _opacity;
    private const double Margin = 1;

    internal PdfOpacityGroup(object document, int page, double scale, double x, double y, Rect2 bounds, double opacity)
    {
        _backend = document.GetType().Assembly;
        _target = ((dynamic)document).Pages[page - 1].Graphics;
        _scale = scale;
        _x = x - Margin * scale;
        _y = y - Margin * scale;
        _width = (bounds.Width + 2 * Margin) * scale;
        _height = (bounds.Height + 2 * Margin) * scale;
        _opacity = opacity;
        _form = Create("PdfFormXObject", _width, _height);
        dynamic group = Create("PdfTransparencyGroup");
        group.Isolated = true;
        _form.TransparencyGroup = group;
    }

    private dynamic Create(string type, params object[] args) =>
        Activator.CreateInstance(_backend.GetType("Xfinium.Pdf.Graphics." + type, throwOnError: true)!, args)!;

    private dynamic State(double opacity)
    {
        dynamic state = Create("PdfExtendedGraphicState");
        state.FillAlpha = opacity;
        state.StrokeAlpha = opacity;
        return state;
    }

    private dynamic ColorValue(Color color) => Create("PdfRgbColor", color.R, color.G, color.B);

    internal void Path(IReadOnlyList<Point2> points, Color color, double? stroke = null)
    {
        dynamic path = Create("PdfPath");
        path.StartSubpath((points[0].X + Margin) * _scale, (points[0].Y + Margin) * _scale);
        foreach (var point in points.Skip(1))
            path.AddLineTo((point.X + Margin) * _scale, (point.Y + Margin) * _scale);
        path.CloseSubpath();
        dynamic graphics = _form.Graphics;
        graphics.SetExtendedGraphicState(State(color.A / 255d));
        if (stroke is double width) graphics.DrawPath(Create("PdfPen", ColorValue(color), width * _scale), path);
        else graphics.DrawPath(Create("PdfBrush", ColorValue(color)), path);
    }

    internal void Text(string text, Point2 position, double size, Color color, string fontName)
    {
        var title = TitleFont.Decode(fontName);
        using var font = title is null
            ? new Font(GdiCanvas.Family(fontName), (float)(size * _scale), GraphicsUnit.Point)
            : GdiCanvas.CreateTitleFont(title, (float)(size * _scale), GraphicsUnit.Point);
        dynamic embedded = Create("PdfUnicodeTrueTypeFont", font, true);
        var tracking = title?.Spacing(text, size) ?? 0;
        if (tracking != 0) embedded.CharacterSpacing = tracking * _scale;
        dynamic graphics = _form.Graphics;
        var outlined = title is not null && NeedsOutline(text) && Outline(text, position, size, color, title);
        graphics.SetExtendedGraphicState(State(outlined ? 0 : color.A / 255d));
        var replacement = tracking != 0 || outlined;
        if (replacement)
        {
            // Keep the original run for extraction. Readers can otherwise infer
            // word breaks from tracking or try to reorder the invisible copy.
            dynamic properties = Activator.CreateInstance(_backend.GetType("Xfinium.Pdf.Core.Cos.PdfCosDictionary", true)!)!;
            // Pass the original string. The PDF writer selects PDFDocEncoding or
            // UTF-16 for the complete run, including multilingual text.
            dynamic original = Activator.CreateInstance(_backend.GetType("Xfinium.Pdf.Core.Cos.PdfCosString", true)!, text)!;
            properties["/ActualText"] = original;
            graphics.BeginMarkedContent("/Span", properties);
        }
        try
        {
            // One invisible anchor lets readers substitute the complete Unicode
            // run once. Multiple glyphs can fragment the replacement during bidi
            // extraction. The visible line is carried by the vector outline.
            var searchable = outlined ? "M" : text;
            graphics.DrawString(searchable, embedded, Create("PdfBrush", ColorValue(color)),
                (position.X + Margin) * _scale, (position.Y + Margin) * _scale);
        }
        finally
        {
            if (replacement) graphics.EndMarkedContent();
        }
    }

    internal static bool NeedsOutline(string text) =>
        !text.Any(char.IsSurrogate) &&
        text.Any(c => c is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufdff' or >= '\ufe70' and <= '\ufefc');

    private bool Outline(string text, Point2 position, double size, Color color, TitleFont title)
    {
        using var face = GdiCanvas.CreateTitleFont(title, (float)size, GraphicsUnit.Pixel);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces
        };
        using var outline = new GraphicsPath(FillMode.Winding);
        try
        {
            outline.AddString(text, face.FontFamily, (int)face.Style, (float)size, PointF.Empty, format);
        }
        catch (ArgumentException) { return false; }
        if (outline.PointCount == 0) return false;
        var points = outline.PathPoints;
        var types = outline.PathTypes;
        dynamic path = Create("PdfPath");
        double X(int i) => (position.X + points[i].X + Margin) * _scale;
        double Y(int i) => (position.Y + points[i].Y + Margin) * _scale;
        for (var i = 0; i < points.Length; i++)
        {
            var type = (PathPointType)types[i] & PathPointType.PathTypeMask;
            switch (type)
            {
                case PathPointType.Start: path.StartSubpath(X(i), Y(i)); break;
                case PathPointType.Line: path.AddLineTo(X(i), Y(i)); break;
                case PathPointType.Bezier:
                    path.AddBezierTo(X(i), Y(i), X(i + 1), Y(i + 1), X(i + 2), Y(i + 2));
                    i += 2;
                    break;
            }
            if (((PathPointType)types[i] & PathPointType.CloseSubpath) != 0) path.CloseSubpath();
        }
        dynamic graphics = _form.Graphics;
        graphics.SetExtendedGraphicState(State(color.A / 255d));
        graphics.DrawPath(Create("PdfBrush", ColorValue(color)), path);
        return true;
    }

    internal void Draw()
    {
        _target.SaveGraphicsState();
        try
        {
            _target.SetExtendedGraphicState(State(_opacity));
            _target.DrawFormXObject(_form, _x, _y, _width, _height);
        }
        finally { _target.RestoreGraphicsState(); }
    }
}
