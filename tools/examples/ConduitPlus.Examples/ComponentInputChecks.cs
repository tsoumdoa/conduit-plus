using System.Drawing;
using System.Reflection;
using ConduitPlus.Core;
using ConduitPlus.Grasshopper;
using GH_IO.Serialization;
using Grasshopper.GUI;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;

internal static class ComponentInputChecks
{
    private const string Hide = "Hide unwired inputs";
    private const string Show = "Show all inputs";
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run(string output)
    {
        var componentTypes = typeof(LineComponent).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(GH_Component).IsAssignableFrom(type))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToArray();
        using var tooltipControl = new Control();
        foreach (var type in componentTypes)
        {
            using var document = new GH_Document { Enabled = false };
            var component = Add(document, (GH_Component)Activator.CreateInstance(type)!, 420);
            CheckComponent(component, tooltipControl);
        }

        CheckCanvasCardGeometry();
        CheckHistory(output);
        CheckLegacyNames();
        CheckScatterSolve();
        Console.WriteLine($"Component input checks passed for {componentTypes.Length} components, including native grips, menus, archive migration and undo/redo.");
    }

    private static void CheckComponent(GH_Component component, Control tooltipControl)
    {
        var inputs = component.Params.Input.ToArray();
        var optional = inputs.Where(input => input.Optional).ToArray();
        var required = Names(inputs.Where(input => !input.Optional));
        var fresh = DefaultVisible(component).Concat(required).ToHashSet(StringComparer.Ordinal);
        var all = Names(inputs);
        Require(fresh.IsSubsetOf(all), $"{component.Name} renamed or removed a default input.");
        CheckNames(component, inputs, 1);
        CheckNames(component, component.Params.Output, 2);
        CheckLayout(component, fresh);
        CheckMenu(component, optional, fresh, wired: null);
        foreach (var parameter in inputs.Where(input => fresh.Contains(input.Name)).Concat(component.Params.Output))
            CheckTooltip(parameter, tooltipControl);
        if (component is TitleStyleComponent helper) CheckStyleInputs(helper, tooltipControl);
        if (optional.Length == 0) return;

        var ids = inputs.Select(input => input.InstanceGuid).ToArray();
        var boundsWithDefaults = component.Attributes.Bounds;
        var wireTarget = optional.FirstOrDefault(input => !fresh.Contains(input.Name)) ?? optional[0];
        var document = component.OnPingDocument()!;
        var source = Add(document, new Param_GenericObject(), 80);
        wireTarget.AddSource(source);
        CheckLayout(component, fresh.Append(wireTarget.Name));
        if (optional.Any(input => input != wireTarget && !fresh.Contains(input.Name))) Choose(component, "Inputs", Show);
        CheckLayout(component, all);
        if (component is not CanvasCardComponent)
            Require(component.Attributes.Bounds.Height >= boundsWithDefaults.Height,
                $"{component.Name} shrank when showing all inputs.");
        CheckMenu(component, optional, all, wireTarget);

        var oldGrips = optional.Where(input => input != wireTarget)
            .Select(input => (Input: input, Point: input.Attributes.InputGrip)).ToArray();
        if (oldGrips.Length > 0) Choose(component, "Inputs", Hide);
        var visible = required.Append(wireTarget.Name).ToArray();
        CheckLayout(component, visible);
        CheckMenu(component, optional, visible, wireTarget);
        foreach (var (input, point) in oldGrips)
            Require(document.FindAttributeByGrip(point, false, 1) != input.Attributes &&
                document.FindAttribute(point, false) != input.Attributes,
                $"{component.Name}.{input.Name} is still selectable at its old grip.");
        Require(wireTarget.Sources.Single() == source && inputs.SequenceEqual(component.Params.Input, ReferenceEqualityComparer.Instance) &&
            ids.SequenceEqual(component.Params.Input.Select(input => input.InstanceGuid)),
            $"{component.Name} visibility changed its input objects, IDs or wire.");

        wireTarget.RemoveSource(source);
        using var menu = OpenMenu(component);
        var hide = Item(Item(menu.Items, "Inputs").DropDownItems, Hide);
        if (hide.Enabled) hide.PerformClick();
        CheckLayout(component, required);
        CheckMenu(component, optional, required, wired: null);
    }

    private static string[] DefaultVisible(GH_Component component) => component switch
    {
        MetricComponent => ["Value", "Title", "Unit"],
        BarComponent => ["Values", "Labels", "Keys", "Title", "Threshold", "Visible rows"],
        LineComponent => ["Values", "Labels", "Keys", "Title"],
        ScatterComponent => ["X", "Y", "Labels", "Keys", "Title"],
        TitleComponent => ["Title", "Subtitle", "Description", "Position"],
        TextComponent => ["Title", "Text", "Width"],
        LegendComponent => ["Colours", "Labels", "Min", "Max", "Unit", "Title"],
        KeyLegendComponent => ["Keys", "Colours", "Values", "Title"],
        TableComponent => ["Headers", "Rows", "Keys", "Title", "Visible rows", "Width"],
        DistributionComponent => ["Values", "Labels", "Keys", "Title", "Unit", "Show as"],
        LinkComponent => ["Geometry", "Keys"],
        OverlayComponent => ["Cards", "Links", "Theme", "Labels"],
        ColourScaleComponent => ["Values", "Palette", "Min", "Max", "Mid", "Title"],
        ColourCategoriesComponent => ["Categories", "Keys", "Palette", "Title"],
        ColourPaletteComponent => ["Style", "Count"],
        CanvasCardComponent => ["Cards"],
        CanvasOverlayComponent => ["Cards", "Theme"],
        LabelsComponent => ["Link", "Points", "Text", "Keys"],
        _ => Names(component.Params.Input)
    };

    private static void CheckScatterSolve()
    {
        using var document = new GH_Document { Enabled = true };
        var scatter = Add(document, new ScatterComponent(), 420);
        void Numbers(string name, params double[] values)
        {
            var input = (Param_Number)Input(scatter, name);
            foreach (var value in values) input.PersistentData.Append(new GH_Number(value));
        }
        Numbers("X", 8, -4);
        Numbers("Y", 20, 3);
        Numbers("Sizes", 4, 12);
        var keys = (Param_String)Input(scatter, "Keys");
        keys.PersistentData.Append(new GH_String("beam-west"));
        keys.PersistentData.Append(new GH_String("beam-east"));
        document.NewSolution(true);

        var card = scatter.Params.Output[0].VolatileData.AllData(true).Select(g => g.ScriptVariable()).OfType<CardSpec>().SingleOrDefault();
        Require(card is { Kind: CardKind.Scatter, XValues: [8, -4], Values: [20, 3],
            Keys: ["beam-west", "beam-east"], PointSizes: [4, 12] },
            "Scatter did not preserve the supplied X/Y, keys and sizes in pair order.");
    }

    private static void CheckNames(GH_Component component, IEnumerable<IGH_Param> parameters, int nicknameLength)
    {
        var ports = parameters.ToArray();
        Require(ports.All(port => !string.IsNullOrWhiteSpace(port.Name) && !string.IsNullOrWhiteSpace(port.NickName) &&
            port.NickName.Length <= nicknameLength) && ports.Select(port => port.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == ports.Length &&
            ports.Select(port => port.NickName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == ports.Length,
            $"{component.Name} has missing, overlong or duplicate parameter labels: {string.Join(", ", ports.Select(port => $"{port.Name} ({port.NickName})"))}.");
    }

    private static void CheckTooltip(IGH_Param parameter, Control control)
    {
        var attributes = parameter.Attributes;
        var bounds = attributes.Bounds;
        var point = new PointF(parameter.Kind == GH_ParamKind.input ? bounds.Right - 1 : bounds.Left + 1, bounds.Y + bounds.Height / 2);
        var constructor = typeof(GH_TooltipDisplayEventArgs).GetConstructor(Internal, null, [typeof(Control), typeof(Point)], null)!;
        var tooltip = (GH_TooltipDisplayEventArgs)constructor.Invoke([control, Point.Round(point)]);
        attributes.SetupTooltip(point, tooltip);
        Require(attributes.TooltipEnabled && tooltip.Valid && tooltip.Title?.StartsWith(parameter.Name, StringComparison.Ordinal) == true,
            $"The tooltip for {parameter.Name} omits its full name.");
    }

    private static void CheckLayout(GH_Component component, IEnumerable<string> visible)
    {
        var names = visible.ToHashSet(StringComparer.Ordinal);
        var document = component.OnPingDocument()!;
        component.Attributes.PerformLayout();
        foreach (var input in component.Params.Input)
        {
            var attrs = input.Attributes;
            var label = $"{component.Name}.{input.Name}";
            Require(document.FindAttribute(input.InstanceGuid) == attrs, $"{label} is missing from Grasshopper's attribute tree.");
            if (names.Contains(input.Name))
            {
                Require(attrs.HasInputGrip && attrs.Bounds.Width > 0 && attrs.Bounds.Height > 0 &&
                    document.FindAttributeByGrip(attrs.InputGrip, false, 1) == attrs,
                    $"{label} lacks a visible canvas grip at {attrs.InputGrip} with bounds {attrs.Bounds}.");
            }
            else
            {
                var box = component.Attributes.Bounds;
                box.Inflate(10, 10);
                Require(!attrs.HasInputGrip && !attrs.TooltipEnabled && attrs.Bounds.Width == 0 && attrs.Bounds.Height == 0 &&
                    !attrs.IsPickRegion(attrs.InputGrip) && !attrs.IsPickRegion(box, GH_PickBox.Crossing) &&
                    document.FindAttributeByGrip(attrs.InputGrip, false, 1) != attrs,
                    $"{label} still has canvas geometry while hidden.");
            }
        }
        foreach (var output in component.Params.Output)
            Require(output.Attributes.HasOutputGrip && document.FindAttributeByGrip(output.Attributes.OutputGrip, false, 1) == output.Attributes,
                $"{component.Name}.{output.Name} lacks a visible output grip.");
    }

    private static void CheckMenu(GH_Component component, IGH_Param[] optional, IEnumerable<string> visible, IGH_Param? wired)
    {
        var names = visible.ToHashSet(StringComparer.Ordinal);
        using var menu = OpenMenu(component);
        var inputs = menu.Items.OfType<ToolStripMenuItem>().SingleOrDefault(item => item.Text == "Inputs");
        Require((inputs is not null) == (optional.Length > 0), $"{component.Name} has an unexpected Inputs menu state.");
        if (inputs is not null)
        {
            var items = inputs.DropDownItems;
            Require(items.OfType<ToolStripMenuItem>().Select(item => item.Text).SequenceEqual(Names(optional).Append(Hide).Append(Show)),
                $"{component.Name} must list its optional inputs by full name and include both bulk actions.");
            foreach (var input in optional)
            {
                var toggle = Item(items, input.Name);
                Require(toggle.Checked == names.Contains(input.Name) && toggle.Enabled == (input != wired),
                    $"{component.Name}.{input.Name} has an unexpected menu toggle state.");
            }
            Require(Item(items, Hide).Enabled == optional.Any(input => input != wired && names.Contains(input.Name)) &&
                Item(items, Show).Enabled == optional.Any(input => input != wired && !names.Contains(input.Name)),
                $"{component.Name} bulk actions are enabled in the wrong state.");
        }

        string[] existing = component switch
        {
            TitleComponent or TitleStyleComponent => ["Appearance", "Style inputs"],
            DistributionComponent => ["Show as", "Median and quartiles", "Threshold lines"],
            ColourScaleComponent => ["Range", "Scale scope"],
            ColourCategoriesComponent => ["Show counts", "Assign by"],
            ColourPaletteComponent => ["Order"],
            OverlayComponent => ["Clear selection", "Show Link keys", "Copy card as image", "Theme", "Follow active viewport"],
            CanvasCardComponent => ["Copy card as image", "Theme"],
            CanvasOverlayComponent => ["Show pinned cards", "Theme"],
            _ => []
        };
        foreach (var label in existing) _ = Item(menu.Items, label);
    }

    private static void CheckStyleInputs(TitleStyleComponent helper, Control tooltipControl)
    {
        Choose(helper, "Style inputs", "Title", "Size");
        Require(helper.Params.Input.Single() is { Name: "Title size", NickName: "Z", Optional: true },
            "Title Style's specialized menu changed its size input.");
        CheckLayout(helper, ["Title size"]);
        CheckTooltip(helper.Params.Input.Single(), tooltipControl);
        Choose(helper, "Style inputs", Hide);
        CheckLayout(helper, []);
        Choose(helper, "Style inputs", Show);
        CheckLayout(helper, ["Title size"]);
    }

    private static void CheckCanvasCardGeometry()
    {
        using var document = new GH_Document { Enabled = false };
        var card = Add(document, new CanvasCardComponent(), 420);
        CheckLayout(card, ["Cards"]);
        var originalBody = Geometry("_body");
        Choose(card, "Inputs", Show);
        CheckLayout(card, ["Cards", "Scope"]);
        var shown = card.Attributes.Bounds;
        CheckHeader(card.Params.Input);
        Choose(card, "Inputs", Hide);
        CheckLayout(card, []);
        CheckHeader([]);
        Require(card.Attributes.Bounds.Left > shown.Left && card.Attributes.Bounds.Right == shown.Right,
            "Canvas Card must remove hidden input label padding and keep its output bounds.");

        RectangleF Geometry(string field) => (RectangleF)card.Attributes.GetType().GetField(field, Internal)!.GetValue(card.Attributes)!;

        void CheckHeader(IEnumerable<IGH_Param> inputs)
        {
            var header = Geometry("_strip");
            var body = Geometry("_body");
            var bounds = card.Attributes.Bounds;
            Require(header.Height >= 26 && header.Bottom == body.Top && bounds.Contains(header) && bounds.Contains(body) && body.Size == originalBody.Size,
                "Canvas Card visibility changed the body size or left it outside the component bounds.");
            foreach (var input in inputs.Concat(card.Params.Output))
            {
                var y = input.Kind == GH_ParamKind.input ? input.Attributes.InputGrip.Y : input.Attributes.OutputGrip.Y;
                Require(y > header.Top && y < header.Bottom, $"The Canvas Card {input.Name} grip sits outside the header.");
            }
        }
    }

    private static void CheckHistory(string output)
    {
        using var document = new GH_Document { Enabled = true };
        var source = Add(document, new Param_Number(), 80);
        source.PersistentData.Append(new GH_Number(2));
        source.PersistentData.Append(new GH_Number(7));
        var position = Add(document, new Param_String(), 160);
        position.PersistentData.Append(new GH_String("br"));
        var line = Add(document, new LineComponent(), 420);
        Input(line, "Values").AddSource(source);
        Input(line, "Slot").AddSource(position);
        ((Param_Number)Input(line, "Threshold")).PersistentData.Append(new GH_Number(3.25));
        var ids = line.Params.Input.Select(input => input.InstanceGuid).ToArray();
        string[] fresh = [.. DefaultVisible(line), "Slot"];
        CheckResult(document, fresh);
        Choose(line, "Inputs", "Threshold");
        CheckResult(document, [.. fresh, "Threshold"]);
        document.UndoServer.PerformUndo();
        CheckResult(document, fresh);
        document.UndoServer.PerformRedo();
        CheckResult(document, [.. fresh, "Threshold"]);
        Choose(document.Objects.OfType<LineComponent>().Single(), "Inputs", Hide);
        var compact = Names(line.Params.Input.Where(input => !input.Optional || input.SourceCount > 0));
        CheckResult(document, compact);

        Directory.CreateDirectory(output);
        var path = Path.Combine(output, $"component-inputs-{Guid.NewGuid():N}.gh");
        try
        {
            Require(Save(document).WriteToFile(path, false, false), "Cannot write the component input archive.");
            var archive = new GH_Archive();
            Require(archive.ReadFromFile(path), "Cannot read the component input archive.");
            using var reopened = Open(archive, "component input archive");
            CheckResult(reopened, compact);
        }
        finally { File.Delete(path); }

        void CheckResult(GH_Document definition, string[] visible)
        {
            var current = definition.Objects.OfType<LineComponent>().Single();
            CheckLayout(current, visible);
            definition.NewSolution(true);
            var result = current.Params.Output[0].VolatileData.AllData(true).Select(value => value.ScriptVariable()).OfType<CardSpec>().SingleOrDefault();
            Require(result is { Threshold: 3.25, WiredSlot: Slot.Br } && result.Values.SequenceEqual(new double?[] { 2, 7 }) &&
                Input(current, "Values").Sources.Single().InstanceGuid == source.InstanceGuid &&
                Input(current, "Slot").Sources.Single().InstanceGuid == position.InstanceGuid &&
                current.Params.Input.Select(input => input.InstanceGuid).SequenceEqual(ids),
                "Changing, undoing, redoing or reopening Line input visibility changed its stored threshold, values wire or input IDs.");
        }
    }

    private static void CheckLegacyNames()
    {
        using var document = new GH_Document { Enabled = false };
        var line = Add(document, new LineComponent(), 420);
        Input(line, "Threshold").NickName = "Th";
        Input(line, "Slot").NickName = "Panel location";
        Input(line, "Labels").NickName = "Labels";
        var categories = Add(document, new ColourCategoriesComponent(), 840);
        var oldOutput = categories.Params.Output.Single(output => output.Name == "Categories");
        oldOutput.NickName = "Ca";
        var archive = Save(document);
        StripVisibility(archive.GetRootNode);
        using var reopened = Open(archive, "simulated legacy component input archive");
        var restored = reopened.Objects.OfType<LineComponent>().Single();
        var migrated = reopened.Objects.OfType<ColourCategoriesComponent>().Single();
        CheckLayout(restored, Names(restored.Params.Input));
        CheckLayout(migrated, Names(migrated.Params.Input));
        Require(restored.Params.Input.Select(input => input.InstanceGuid).SequenceEqual(line.Params.Input.Select(input => input.InstanceGuid)) &&
            Input(restored, "Threshold").NickName == "H" && Input(restored, "Slot").NickName == "Panel location" &&
            Input(restored, "Labels").NickName == "Labels" &&
            migrated.Params.Output.Single(output => output.InstanceGuid == oldOutput.InstanceGuid).NickName == "A",
            "Legacy default aliases failed to migrate, or a custom nickname or parameter ID changed.");

        Input(restored, "Threshold").NickName = "Threshold";
        using var current = Open(Save(reopened), "current component input archive with an intentional full-name nickname");
        Require(Input(current.Objects.OfType<LineComponent>().Single(), "Threshold").NickName == "Threshold",
            "A current user-assigned nickname matching the full name changed on reopen.");

        static void StripVisibility(GH_IChunk chunk)
        {
            if (chunk is GH_IWriter writer) writer.RemoveItem("HiddenInputs");
            foreach (var child in chunk.Chunks) StripVisibility(child);
        }
    }

    private static ContextMenuStrip OpenMenu(GH_Component component)
    {
        var menu = new ContextMenuStrip();
        if (component.AppendMenuItems(menu)) return menu;
        menu.Dispose();
        throw new InvalidOperationException($"Cannot open the {component.Name} menu.");
    }

    private static ToolStripMenuItem Item(ToolStripItemCollection items, string label) =>
        items.OfType<ToolStripMenuItem>().SingleOrDefault(item => item.Text == label) ??
        throw new InvalidOperationException($"The menu is missing '{label}'.");

    private static void Choose(GH_Component component, params string[] path)
    {
        using var menu = OpenMenu(component);
        var item = Item(menu.Items, path[0]);
        foreach (var name in path.Skip(1)) item = Item(item.DropDownItems, name);
        Require(item.Enabled, $"{component.Name} menu item '{string.Join(" → ", path)}' is disabled.");
        item.PerformClick();
    }

    private static T Add<T>(GH_Document document, T obj, float x) where T : IGH_DocumentObject
    {
        obj.CreateAttributes();
        obj.Attributes.Pivot = new(x, 200);
        document.AddObject(obj, false);
        return obj;
    }

    private static IGH_Param Input(GH_Component component, string name) => component.Params.Input.Single(input => input.Name == name);
    private static string[] Names(IEnumerable<IGH_Param> parameters) => parameters.Select(parameter => parameter.Name).ToArray();

    private static GH_Archive Save(GH_Document document)
    {
        var archive = new GH_Archive();
        Require(archive.AppendObject(document, "Definition"), "Cannot archive the component input definition.");
        return archive;
    }

    private static GH_Document Open(GH_Archive archive, string context)
    {
        var document = new GH_Document { Enabled = true };
        Require(archive.ExtractObject(document, "Definition"), $"Cannot reopen the {context}.");
        DisplayLifecycleChecks.ArchiveClean(archive, context);
        document.Enabled = true;
        return document;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
