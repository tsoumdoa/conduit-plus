using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using ConduitPlus.Core;
using ConduitPlus.Grasshopper;
using ConduitPlus.Rendering;
using ConduitPlus.Rhino;
using GH_IO.Serialization;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Rhino;
using Rhino.Display;

internal static class TitleStyleHostChecks
{
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run(RhinoDoc doc, RhinoView view, string output, bool exports, bool pdf)
    {
        Directory.CreateDirectory(output);
        GH_Document.EnableSolutions = true;
        CheckDashboard();
        CheckLegacy();
        CheckBlank();
        CheckUndo();

        using var source = new GH_Document();
        GH_NumberSlider Slider(string label, int max, int value, int x, int y)
        {
            var control = Add(source, new GH_NumberSlider { NickName = label }, x, y);
            control.Slider.Type = global::Grasshopper.GUI.Base.GH_SliderAccuracy.Integer;
            control.Slider.Maximum = max;
            control.Slider.Minimum = 0;
            control.SetSliderValue(value);
            return control;
        }
        var slider = Slider("Shared heading size", 64, 34, 50, 215);
        slider.Slider.Minimum = 10;
        var lineHeight = Slider("Description line height", 42, 22, 75, 285);
        lineHeight.Slider.Minimum = 16;
        var gap = Slider("Description gap", 36, 12, 75, 335);
        var swatch = Add(source, new GH_ColourSwatch { NickName = "Background", SwatchColour = Color.FromArgb(217, 116, 36, 59) }, 397, 151);
        var helper = Add(source, new TitleStyleComponent(), 381, 215);
        var shared = new TitleStyle
        {
            Title = new() { Font = "Arial", Colour = "#FFFFFF", Size = 30, Weight = TitleWeight.Bold, Tracking = 1 },
            Subtitle = new() { Font = "Arial", Colour = "#9CE6D7", Italic = true, Size = 16 },
            Description = new() { Colour = "#E2EFF1", Size = 14 },
            SubtitleGap = 3, DescriptionGap = 6, Padding = 18, Fill = "#102B36EF"
        };
        SetStyle(helper, shared);
        Expose(helper, "Title.Size");
        helper.Params.Input.Single().AddSource(slider);
        var first = Add(source, new TitleComponent(), 800, 180);
        var second = Add(source, new TitleComponent(), 800, 450);
        var heading = Add(source, new GH_Panel { NickName = "Project name", UserText = "Harbour Hall" }, 395, 30);
        heading.Attributes.Bounds = new(395, 30, 170, 64);
        first.Params.Input[0].AddSource(heading);
        Text(first, 1, "Café — façade");
        Text(first, 2, "Latin, Ελληνικά, العربية\n24 m span · 20 timber ribs");
        Text(first, 3, "bl");
        Text(second, 0, "Canopy study");
        Text(second, 1, "Option B");
        Text(second, 2, "Disconnect Style to restore this title’s local appearance.");
        Text(second, 3, "tr");
        var local = new TitleStyle { Title = new() { Size = 24 }, Padding = 12, Fill = "#F3CC71" };
        SetStyle(second, local);
        first.Params.Input[6].AddSource(swatch);
        foreach (var title in new[] { first, second }) title.Params.Input[7].AddSource(helper.Params.Output[0]);
        Expose(first, "Description.LineHeight");
        Expose(first, "DescriptionGap");
        first.Params.Input[8].AddSource(lineHeight);
        first.Params.Input[9].AddSource(gap);
        var overlay = Add(source, new OverlayComponent(), 1110, 300);
        overlay.Params.Input[0].AddSource(first.Params.Output[0]);
        overlay.Params.Input[0].AddSource(second.Params.Output[0]);

        var path = Path.Combine(output, "title-style-demo.gh");
        var archive = Save(source);
        Require(archive.WriteToFile(path, true, false), "Cannot write the Title demo.");
        using var reopened = new GH_Document();
        var saved = new GH_Archive();
        Require(saved.ReadFromFile(path) && saved.ExtractObject(reopened, "Definition"), "Cannot reopen the Title demo.");
        DisplayLifecycleChecks.ArchiveClean(saved, path);
        var restoredHelper = reopened.Objects.OfType<TitleStyleComponent>().Single();
        GH_NumberSlider Restored(GH_NumberSlider input) => reopened.Objects.OfType<GH_NumberSlider>().Single(s => s.InstanceGuid == input.InstanceGuid);
        var restoredSlider = Restored(slider);
        var restoredFirst = reopened.Objects.OfType<TitleComponent>().Single(t => t.InstanceGuid == first.InstanceGuid);
        var restoredSecond = reopened.Objects.OfType<TitleComponent>().Single(t => t.InstanceGuid == second.InstanceGuid);
        Require(restoredHelper.Params.Input.Single().Sources.Single().InstanceGuid == restoredSlider.InstanceGuid &&
            restoredFirst.Params.Input[6].Sources.Single().InstanceGuid == swatch.InstanceGuid &&
            restoredFirst.Params.Input[8].Sources.Single().InstanceGuid == lineHeight.InstanceGuid &&
            restoredFirst.Params.Input[9].Sources.Single().InstanceGuid == gap.InstanceGuid &&
            restoredSecond.Params.Input[6].SourceCount == 0 &&
            new[] { restoredFirst, restoredSecond }.All(t => t.Params.Input[7].Sources.Single().InstanceGuid == restoredHelper.Params.Output[0].InstanceGuid),
            "Title demo lost slider, Fill or Style wires on disk roundtrip.");
        Instances.DocumentServer.AddDocument(reopened);
        try
        {
            reopened.Enabled = true;
            reopened.NewSolution(false);
            var messages = reopened.Objects.OfType<IGH_ActiveObject>().SelectMany(o =>
                new[] { GH_RuntimeMessageLevel.Warning, GH_RuntimeMessageLevel.Error }.SelectMany(level => o.RuntimeMessages(level))).ToArray();
            Require(messages.Length == 0, string.Join(Environment.NewLine, messages));
            var a = Card(restoredFirst);
            var b = Card(restoredSecond);
            Require(a.Title == "Harbour Hall" && a.TitleStyle == shared with { Title = shared.Title with { Size = 34 }, Fill = "#74243BD9",
                    Description = shared.Description with { LineHeight = 22 }, DescriptionGap = 12 } &&
                b.TitleStyle == shared with { Title = shared.Title with { Size = 34 } },
                $"Shared style, slider size or direct Fill alpha precedence did not reach solved titles. First: {CardJson.Serialize(a.TitleStyle)}. Second: {CardJson.Serialize(b.TitleStyle)}.");

            // Also check a lower-alpha Fill while keeping the saved example legible on a white viewport.
            var restoredSwatch = reopened.Objects.OfType<GH_ColourSwatch>().Single();
            Restored(lineHeight).SetSliderValue(30);
            Restored(lineHeight).ExpireSolution(false);
            Restored(gap).SetSliderValue(20);
            Restored(gap).ExpireSolution(false);
            restoredSwatch.SwatchColour = Color.FromArgb(102, 116, 36, 59);
            restoredSwatch.ExpireSolution(false);
            reopened.NewSolution(false);
            var translucent = Card(restoredFirst);
            Require(CardMeasure.Measure(translucent, Theme.Paper).Height - CardMeasure.Measure(a, Theme.Paper).Height == 24,
                "Two 8 px line-height increases plus one 8 px description gap should add 24 px.");
            Require(translucent.TitleStyle?.Fill == "#74243B66", "Changing the direct Fill swatch lost its 40% alpha.");
            using (var png = RasterDrawing.Render(translucent, Theme.Paper, 2))
            {
                Require(Enumerable.Range(0, png.Width).Select(x => png.GetPixel(x, png.Height / 2)).Any(pixel => pixel.A == 102),
                    "Styled raster lacks the expected translucent Fill.");
                Require(Enumerable.Range(0, png.Height).Any(y =>
                    Enumerable.Range(0, png.Width).Any(x => png.GetPixel(x, y) == Color.FromArgb(255, 255, 255, 255))),
                    "The translucent Fill reduced the heading ink opacity.");
                png.Save(Path.Combine(output, "title-style-card.png"), ImageFormat.Png);
            }
            restoredSwatch.SwatchColour = swatch.SwatchColour;
            restoredSwatch.ExpireSolution(false);

            restoredSecond.Params.Input[7].RemoveSource(restoredHelper.Params.Output[0]);
            restoredSecond.ExpireSolution(false);
            reopened.NewSolution(false);
            Require(Card(restoredSecond).TitleStyle == local, "Disconnecting Style did not restore the saved local style.");
            restoredSecond.Params.Input[7].AddSource(restoredHelper.Params.Output[0]);
            restoredSlider.SetSliderValue(42);
            restoredSlider.ExpireSolution(false);
            restoredSecond.ExpireSolution(false);
            reopened.NewSolution(false);
            Require(Card(restoredFirst).TitleStyle?.Title.Size == 42 && Card(restoredSecond).TitleStyle?.Title.Size == 42,
                "Changing the shared size slider did not update both titles.");

            // Keep one viewport capture per hidden host. A second can fail inside Rhino.
            if (exports || pdf)
            {
                if (pdf) ConduitPlusPdf.RunAutomatedWithModel(doc, view, shaded: true);
                else typeof(ConduitPlusCapture).GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [doc, view, 1]);
                var file = pdf ? "overlay-vector.pdf" : "raster-1x.png";
                Require(new FileInfo(Path.Combine(output, "captures", file)).Length > 0, $"Empty export: {file}.");
            }
            using (var canvas = new GH_Canvas())
            {
                _ = canvas.Handle;
                canvas.Document = reopened;
                foreach (var obj in reopened.Objects) { obj.Attributes.ExpireLayout(); obj.Attributes.PerformLayout(); }
                var bounds = Rectangle.Ceiling(reopened.Objects.Select(o => o.Attributes.Bounds).Aggregate(RectangleF.Union));
                bounds.Inflate(36, 36);
                var viewport = new GH_Viewport(canvas.Viewport) { Width = bounds.Width, Height = bounds.Height, Zoom = 1, Tx = -bounds.X, Ty = -bounds.Y };
                using var snapshot = canvas.GenerateHiResImageTile(viewport, Color.FromArgb(212, 212, 212));
                snapshot.Save(Path.Combine(output, "title-style-canvas.png"), ImageFormat.Png);
                canvas.Document = null;
            }
            reopened.Enabled = true; reopened.Context = GH_DocumentContext.Loaded;
            Console.WriteLine($"Title styles: solved shared size, Fill alpha and local fallback. Demo saved to {path}.");
        }
        finally { Instances.DocumentServer.RemoveDocument(reopened); }
    }

    private static void CheckDashboard()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "ConduitPlus.sln"))) root = root.Parent;
        using var old = new GH_Document();
        var archive = new GH_Archive();
        var path = Path.Combine(root!.FullName, "examples", "structural-dashboard.gh");
        Require(archive.ReadFromFile(path) && archive.ExtractObject(old, "Definition"), "Cannot read the existing dashboard.");
        DisplayLifecycleChecks.ArchiveClean(archive, path);
        var title = old.Objects.OfType<TitleComponent>().Single();
        Require(title.Params.Input.Count == 8 && title.Params.Output[0].Recipients.Count > 0 &&
            ((Param_String)title.Params.Input[0]).PersistentData.AllData(true).OfType<GH_String>().Single().Value == "Truss utilisation review",
            "Existing dashboard title or output wire changed.");
    }

    private static void CheckLegacy()
    {
        using var legacy = new GH_Document();
        var text = Add(legacy, new Param_String(), 40, 100);
        text.PersistentData.Append(new GH_String("Legacy wired title"));
        var title = Add(legacy, new TitleComponent(), 340, 100);
        while (title.Params.Input.Count > 6)
            title.Params.UnregisterInputParameter(title.Params.Input[^1], false);
        title.Params.Input[0].AddSource(text);
        Text(title, 1, "Legacy subtitle");
        Text(title, 2, "Legacy description\nSecond line");
        SetOption(title, 3, "bl");
        SetOption(title, 4, "Card");
        ((Param_Colour)title.Params.Input[5]).PersistentData.Append(new GH_Colour(Color.Navy));
        var ids = title.Params.Input.Select(p => p.InstanceGuid).ToArray();
        var archive = Save(legacy);
        using var reopened = new GH_Document { Enabled = true };
        Require(archive.ExtractObject(reopened, "Definition"), "Cannot read six-input Title archive.");
        DisplayLifecycleChecks.ArchiveClean(archive, "legacy six-input Title");
        reopened.NewSolution(false);
        var restored = reopened.Objects.OfType<TitleComponent>().Single();
        Require(restored.Params.Input.Count == 8 && restored.Params.Input.Take(6).Select(p => p.InstanceGuid).SequenceEqual(ids) &&
            restored.Params.Input[0].Sources.Single().InstanceGuid == text.InstanceGuid &&
            restored.Params.Input.Skip(6).All(p => p.Optional && p.SourceCount == 0), "Legacy Title input IDs, wire or optional appended inputs changed.");
        var card = Card(restored);
        Require(card is { Title: "Legacy wired title", Subtitle: "Legacy subtitle",
                WiredSlot: Slot.Bl, Background: TitleBackground.Card, TitleStyle: null } &&
            card.Text.ReplaceLineEndings("\n") == "Legacy description\nSecond line" && card.Colors.SequenceEqual(["#000080"]),
            $"Legacy Title content or appearance changed: {CardJson.Serialize(card)}. " +
            $"Position: {Values(restored, 3)}. Background: {Values(restored, 4)}.");
    }

    private static void CheckBlank()
    {
        using var document = new GH_Document { Enabled = true };
        var title = Add(document, new TitleComponent(), 0, 0);
        for (var i = 0; i < 3; i++) Text(title, i, " ");
        document.NewSolution(true);
        var errors = title.RuntimeMessages(GH_RuntimeMessageLevel.Error);
        // Grasshopper can emit an empty data slot after a solve error.
        Require(!title.Params.Output[0].VolatileData.AllData(true).Any() &&
            errors.Any(message => message.Contains("Add a title", StringComparison.Ordinal)),
            "Three blank blocks must produce an error and no card.");
    }

    private static void CheckUndo()
    {
        using var gh = new GH_Document { Enabled = true };
        var title = Add(gh, new TitleComponent(), 0, 0);
        gh.NewSolution(true);
        Choose(title, "Appearance", "Presets", "Ink");
        CardSpec Current() => Card(gh.Objects.OfType<TitleComponent>().Single());
        Require(Current().TitleStyle is { Padding: 18, DescriptionGap: 12 } && Current().Title == "Title",
            "Applying the menu style did not preserve the text.");
        gh.UndoServer.PerformUndo();
        gh.NewSolution(false);
        Require(Current() is { Title: "Title", Subtitle: "", Text: "", TitleStyle: null },
            "Undo did not restore the previous appearance.");
        Choose(gh.Objects.OfType<TitleComponent>().Single(), "Style inputs", "Description", "Line height");
        Require(gh.Objects.OfType<TitleComponent>().Single().Params.Input[8].Name == "Description line height",
            "Menu did not add the requested number input.");
        gh.UndoServer.PerformUndo();
        Require(gh.Objects.OfType<TitleComponent>().Single().Params.Input.Count == 8, "Undo did not remove the extra port.");
    }

    private static void Choose(TitleComponent title, params string[] names)
    {
        using var menu = new ContextMenuStrip();
        typeof(TitleComponent).GetMethod("AppendAdditionalComponentMenuItems", Internal)!.Invoke(title, [menu]);
        var items = menu.Items;
        ToolStripMenuItem? selected = null;
        foreach (var name in names)
        {
            selected = items.OfType<ToolStripMenuItem>().Single(i => i.Text == name);
            items = selected.DropDownItems;
        }
        selected!.PerformClick();
    }

    private static void Expose(GH_Component component, string key) =>
        component.GetType().GetMethod("SetInputExposed", Internal)!.Invoke(component, [key, true]);

    private static void SetOption(TitleComponent title, int index, string value)
    {
        var option = (Param_TextOption)title.Params.Input[index];
        option.ApplyOption(option.Options.Single(o => o.Matches(value)));
    }

    private static string Values(TitleComponent title, int index) =>
        string.Join(", ", ((Param_TextOption)title.Params.Input[index]).PersistentData.AllData(true).OfType<GH_String>().Select(g => g.Value));

    private static GH_Archive Save(GH_Document document)
    {
        var archive = new GH_Archive();
        Require(archive.AppendObject(document, "Definition"), "Cannot archive the Title definition.");
        return archive;
    }

    private static T Add<T>(GH_Document document, T obj, float x, float y) where T : IGH_DocumentObject
    {
        obj.CreateAttributes();
        obj.Attributes.Pivot = new(x, y);
        document.AddObject(obj, false);
        return obj;
    }

    private static void SetStyle(GH_Component component, TitleStyle style) =>
        component.GetType().GetField("_style", Internal)!.SetValue(component, style);

    private static void Text(TitleComponent title, int index, string value)
    {
        var parameter = (Param_String)title.Params.Input[index];
        parameter.PersistentData.Clear();
        parameter.PersistentData.Append(new GH_String(value));
    }

    private static CardSpec Card(TitleComponent title) =>
        title.Params.Output[0].VolatileData.AllData(true).Select(g => g.ScriptVariable()).OfType<CardSpec>().Single();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
