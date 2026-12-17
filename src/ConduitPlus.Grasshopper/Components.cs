using System.Drawing;
using System.Collections.Immutable;
using System.Windows.Forms;
using GH_IO.Serialization;
using ConduitPlus.Core;
using ConduitPlus.Rhino;
using ConduitPlus.Rendering;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using Grasshopper.Kernel.Undo;
using Rhino;
using Rhino.Geometry;

namespace ConduitPlus.Grasshopper;

public sealed class AssemblyInfo : GH_AssemblyInfo
{
    public override string Name => "Conduit+";
    public override string Description => "Viewport cards for structural results";
    public override Guid Id => new("b02874c1-57b6-43d2-871a-3cb89603f101");
    public override string AuthorName => "aectooling by tomoS";
    public override string AuthorContact => "";
    public override GH_LibraryLicense License => GH_LibraryLicense.opensource;
    public override Bitmap Icon => ConduitIcons.Logo(24);
}

/// <summary>Gives the Conduit+ ribbon tab its logo.</summary>
public sealed class ConduitPlusPriority : GH_AssemblyPriority
{
    public override GH_LoadingInstruction PriorityLoad()
    {
        global::Grasshopper.Instances.ComponentServer.AddCategoryIcon("Conduit+", ConduitIcons.Logo(16));
        global::Grasshopper.Instances.ComponentServer.AddCategorySymbolName("Conduit+", 'C');
        ConduitPlus.Rendering.CanvasOverlayHost.Start();
        LabelOcclusionScene.PreviewSources = GhLabelOcclusionSources.ForDocument;
        return GH_LoadingInstruction.Proceed;
    }
}

/// <summary>Opens files saved before inputs were appended: inputs missing from the archive are set aside
/// while Grasshopper reads it (it would otherwise report a corrupt archive), then restored with defaults.</summary>
internal static class AppendedInputs
{
    public static bool Read(GH_Component component, GH_IReader reader, Func<bool> read)
    {
        var inputs = component.Params.Input; var removed = new List<(IGH_Param Param, int Index)>();
        for (var i = inputs.Count - 1; i >= 0 && !reader.ChunkExists("param_input", i); i--)
        { var parameter = inputs[i]; removed.Add((parameter, i)); component.Params.UnregisterInputParameter(parameter, false); }
        try { return read(); }
        finally { foreach (var entry in removed.OrderBy(e => e.Index)) component.Params.RegisterInputParam(entry.Param, entry.Index); }
    }
}

public abstract class CardComponent(string name, string nickname, string description, params string[] hiddenInputs)
    : ConduitComponent(name, nickname, description, "Conduit+", "Cards", hiddenInputs)
{
    private Bitmap? _icon;
    protected abstract ComponentIcon IconKind { get; }
    protected override Bitmap Icon => _icon ??= ConduitIcons.Create(IconKind);
    protected void Output(IGH_DataAccess da, CardSpec c) { c.Validate(); da.SetData(0, new GH_ObjectWrapper(c)); }
    /// <summary>Files saved before an input was appended still open cleanly.</summary>
    public override bool Read(GH_IReader reader) => AppendedInputs.Read(this, reader, () => base.Read(reader));
    protected bool HasInput(int index) => Params.Input[index].SourceCount > 0 || Params.Input[index].VolatileData.PathCount > 0;
    protected ImmutableDictionary<string, GroupDefinition> ReadMembers(IGH_DataAccess da, int index,
        string[] keys, int entries, bool explicitKeys, bool gradient = false)
    {
        if (!HasInput(index)) return GroupInputs.Create(keys, entries, explicitKeys, null, gradient);
        da.GetDataTree(index, out GH_Structure<GH_String> tree);
        var branches = tree is null ? [] : tree.Paths.Select((path, i) =>
            new MemberInputBranch(path.ToString(), tree.Branches[i].Select(v => v?.Value).ToArray())).ToArray();
        return GroupInputs.Create(keys, entries, explicitKeys, branches, gradient);
    }
    protected string CardId(IGH_DataAccess da) => CardIdentity.ForIteration(InstanceGuid.ToString("N"), da.Iteration);
    protected static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <summary>An optional single colour input: empty when unset.</summary>
    protected static string[] ReadColour(IGH_DataAccess da, int index)
    {
        GH_Colour? colour = null;
        return da.GetData(index, ref colour) && colour is { IsValid: true } ? [Hex(colour.Value)] : [];
    }
    protected static string[] ReadColours(IGH_DataAccess da, int index, bool allowBlank = false)
    {
        var items = new List<GH_Colour>();
        da.GetDataList(index, items);
        return items.Select(c => c is null || !c.IsValid || (allowBlank && c.Value.A == 0)
            ? (allowBlank ? "" : throw new ArgumentException("Colours cannot be missing."))
            : Hex(c.Value)).ToArray();
    }
    protected override void AfterSolveInstance()
    {
        base.AfterSolveInstance();
        if (this is not (BarComponent or LineComponent)) return;
        var data = Params.Input[0].VolatileData;
        if (data.PathCount > 1 && data.Paths.All(path => data.get_Branch(path).Count == 1))
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, this is BarComponent
                ? $"Values has {data.PathCount} branches of one item, so this made {data.PathCount} one-bar cards. Flatten Values for one chart."
                : $"Values has {data.PathCount} branches of one item. Line needs at least two samples per card. Flatten Values for one chart.");
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p) => p.AddGenericParameter("Card", "C", "Connect to Overlay", GH_ParamAccess.item);
    protected Slot? ReadSlot(IGH_DataAccess da, int index)
    {
        string slot = "";
        if (!da.GetData(index, ref slot) || string.IsNullOrWhiteSpace(slot)) return null;
        if (InputOptions.Slots.Any(o => o.Matches(slot)) && Enum.TryParse<Slot>(slot, true, out var value)) return value;
        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Unknown slot '{slot}'; use tl, tr, bl, br, lc or rc.");
        return null;
    }
    protected string[] ReadKeys(IReadOnlyList<string> labels, IReadOnlyList<string> supplied)
    {
        var keys = InputKeys.FromLabels(labels, supplied, out var numbered);
        if (numbered) AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Labels repeat, so keys are 1…n.");
        return keys;
    }
}

public sealed class MetricComponent : CardComponent
{
    private bool _multipleRuns;
    protected override void BeforeSolveInstance() { _multipleRuns = false; base.BeforeSolveInstance(); }
    public MetricComponent() : base("Metric", "Metric", "A result metric with optional numeric precision",
        "Slot", "Decimals", "Key", "Members", "Colour") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae201");
    protected override ComponentIcon IconKind => ComponentIcon.Metric;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Value", "V", "Formatted value; missing displays an em dash", GH_ParamAccess.item); p[0].Optional = true;
        p.AddTextParameter("Title", "T", "Metric title", GH_ParamAccess.item, "Metric");
        p.AddTextParameter("Unit", "U", "Unit suffix", GH_ParamAccess.item, "");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[3].Optional = true;
        p.AddIntegerParameter("Decimals", "D", "Optional numeric precision (0–12); right-click for 0–6, clear persistent data for automatic", GH_ParamAccess.item); p[4].Optional = true;
        for (var precision = 0; precision <= 6; precision++) ((global::Grasshopper.Kernel.Parameters.Param_Integer)p[4]).AddNamedValue(precision.ToString(), precision);
        p.AddTextParameter("Key", "K", "Optional stable member or group key", GH_ParamAccess.item); p[5].Optional = true;
        p.AddTextParameter("Members", "M", "Optional group members in exactly one branch; requires Key", GH_ParamAccess.tree); p[6].Optional = true;
        p.AddColourParameter("Colour", "C", "Optional accent colour, shown as a strip at the card's left edge. Alpha is ignored", GH_ParamAccess.item); p[7].Optional = true;
    }
    protected override void AfterSolveInstance()
    {
        base.AfterSolveInstance();
        if (!_multipleRuns || !HasInput(6)) return;
        Params.Output[0].ClearData();
        AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Members needs a single Value; use one Metric per group.");
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        _multipleRuns |= da.Iteration > 0;
        string value = "", title = "Metric", unit = ""; var hasValue = da.GetData(0, ref value); da.GetData(1, ref title); da.GetData(2, ref unit);
        int decimals = 0; var hasDecimals = da.GetData(4, ref decimals);
        string key = ""; var hasKey = da.GetData(5, ref key);
        try { Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Metric, Keys = hasKey ? [key] : [], Groups = ReadMembers(da, 6, hasKey ? [key] : [], 1, hasKey), Title = title, Value = MetricFormatting.Format(hasValue ? value : null, hasDecimals ? decimals : null), Unit = unit, Colors = ReadColour(da, 7), WiredSlot = ReadSlot(da, 3) }); }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class BarComponent : CardComponent
{
    private const string ColoursDescription = "Optional: one colour for every bar, or one per bar. Overrides Scale; otherwise set Threshold for good/bad colouring, or bars use the neutral theme data colour. Alpha is ignored";
    private const string GoodWhenDescription = "Below: good when value ≤ Threshold; Above: good when value ≥ Threshold; Within: good when −Threshold ≤ value ≤ Threshold (positive tolerance). Unset = Below; Colours and Scale override";
    private int _defaultsVersion = 1;
    public override bool Write(GH_IWriter writer)
    { writer.SetInt32("ConduitPlus.DefaultsVersion", _defaultsVersion); return base.Write(writer); }
    public override bool Read(GH_IReader reader)
    {
        _defaultsVersion = reader.ItemExists("ConduitPlus.DefaultsVersion") ? reader.GetInt32("ConduitPlus.DefaultsVersion") : 0;
        var result = base.Read(reader);
        Params.Input[4].Optional = true;
        Params.Input[6].Name = "Colours";
        Params.Input[6].Description = ColoursDescription;
        Params.Input[8].Description = GoodWhenDescription;
        return result;
    }
    public BarComponent() : base("Bar", "Bar", "Keyed signed bars with Below, Above or Within tolerance checks; NaN becomes a missing value",
        "Slot", "Colours", "Members", "Good when", "Sort", "Scale") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae202");
    protected override ComponentIcon IconKind => ComponentIcon.Bar;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddNumberParameter("Values", "V", "Numeric values", GH_ParamAccess.list);
        p.AddTextParameter("Labels", "L", "Optional labels (default 1…n)", GH_ParamAccess.list); p[1].Optional = true;
        p.AddTextParameter("Keys", "K", "Unique stable member keys; default labels", GH_ParamAccess.list); p[2].Optional = true;
        p.AddTextParameter("Title", "T", "Chart title", GH_ParamAccess.item, "Bar");
        p.AddNumberParameter("Threshold", "H", "Optional nonnegative threshold; Within needs a positive tolerance. Unset uses the neutral data colour; Below/Above accept zero for signed deltas", GH_ParamAccess.item); p[4].Optional = true;
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[5].Optional = true;
        p.AddColourParameter("Colours", "C", ColoursDescription, GH_ParamAccess.list); p[6].Optional = true;
        p.AddTextParameter("Members", "M", "One path-ordered branch per bar, including empty branches; requires explicit Keys", GH_ParamAccess.tree); p[7].Optional = true;
        p.AddParameter(new Param_TextOption { Options = InputOptions.BarGoodWhen }, "Good when", "G", GoodWhenDescription, GH_ParamAccess.item); p[8].Optional = true;
        p.AddParameter(new Param_TextOption { Options = InputOptions.BarSort }, "Sort", "O", "Original, Worst first or Best first; missing values sort last. Worst is highest for Below, lowest for Above, largest |value| for Within", GH_ParamAccess.item); p[9].Optional = true;
        p.AddIntegerParameter("Visible rows", "N", "Rows shown at once (default 12); 0 = all, 1–200 otherwise. Scroll with the viewport wheel or scrollbar; canvas uses the scrollbar", GH_ParamAccess.item, BarPresentation.DefaultVisibleRows);
        p.AddGenericParameter("Scale", "R", "Optional Legend output from Colour Scale; colours each bar by its value. Colours override it", GH_ParamAccess.item); p[11].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var values = new List<double>(); var labels = new List<string>(); var keys = new List<string>(); string title = "Bar"; double threshold = 0;
        if (!da.GetDataList(0, values)) return; da.GetDataList(1, labels); da.GetDataList(2, keys); da.GetData(3, ref title); var hasThreshold = da.GetData(4, ref threshold);
        string goodWhen = "", sort = ""; da.GetData(8, ref goodWhen); da.GetData(9, ref sort);
        var visibleRows = BarPresentation.DefaultVisibleRows; da.GetData(10, ref visibleRows);
        GH_ObjectWrapper? scale = null; da.GetData(11, ref scale);
        var explicitKeys = keys.Count > 0;
        if (labels.Count == 0) labels = InputKeys.Numbered(values.Count, _defaultsVersion == 0).ToList(); keys = ReadKeys(labels, keys).ToList();
        try
        {
            if (HasInput(11) && scale?.Value is not CardSpec { Kind: CardKind.Legend, Mapping: not null })
                throw new ArgumentException("Scale needs a Legend from Colour Scale");
            var colors = ReadColours(da, 6);
            if (HasInput(6) && colors.Length is not (1 or 0) && colors.Length != values.Count)
                throw new ArgumentException($"Colours needs one colour, or one per value ({values.Count}); it has {colors.Length}.");
            var card = new CardSpec { Id = CardId(da), Kind = CardKind.Bar, Mapping = (scale?.Value as CardSpec)?.Mapping, Groups = ReadMembers(da, 7, keys.ToArray(), values.Count, explicitKeys), Title = title, Values = values.Select(v => double.IsNaN(v) ? (double?)null : v).ToArray(), Labels = labels.ToArray(), Keys = keys.ToArray(), Colors = colors, Threshold = threshold, HasThreshold = hasThreshold, GoodWhen = BarPresentation.ParseGoodWhen(goodWhen), BarSort = BarPresentation.ParseSort(sort), MaxRows = visibleRows, WiredSlot = ReadSlot(da, 5) };
            Output(da, card);
            if (BarPresentation.ThresholdWarning(card) is { } warning) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, warning);
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class LineComponent : CardComponent
{
    public LineComponent() : base("Line", "Line", "Keyed result samples; NaN becomes a gap", "Threshold", "Slot", "Colour") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae206");
    protected override ComponentIcon IconKind => ComponentIcon.Line;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddNumberParameter("Values", "V", "Ordered sample values (at least two)", GH_ParamAccess.list);
        p.AddTextParameter("Labels", "L", "Optional labels; default 1…n", GH_ParamAccess.list); p[1].Optional = true;
        p.AddTextParameter("Keys", "K", "Unique stable keys; default labels", GH_ParamAccess.list); p[2].Optional = true;
        p.AddTextParameter("Title", "T", "Chart title", GH_ParamAccess.item, "Line");
        p.AddNumberParameter("Threshold", "H", "Set a positive threshold to show the band; unset or nonpositive hides it", GH_ParamAccess.item); p[4].Optional = true;
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[5].Optional = true;
        p.AddColourParameter("Colour", "C", "Optional line colour; the area under it uses a faint tint. Unset uses the theme accent. Alpha is ignored", GH_ParamAccess.item); p[6].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var values = new List<double>(); var labels = new List<string>(); var keys = new List<string>(); string title = "Line"; double threshold = 0;
        if (!da.GetDataList(0, values)) return; da.GetDataList(1, labels); da.GetDataList(2, keys); da.GetData(3, ref title);
        da.GetData(4, ref threshold);
        if (labels.Count == 0) labels = InputKeys.Numbered(values.Count).ToList(); keys = ReadKeys(labels, keys).ToList();
        try { Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Line, Title = title, Values = values.Select(v => double.IsNaN(v) ? (double?)null : v).ToArray(), Labels = labels.ToArray(), Keys = keys.ToArray(), Threshold = threshold <= 0 ? 0 : threshold, Colors = ReadColour(da, 6), WiredSlot = ReadSlot(da, 5) }); }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class TitleComponent : CardComponent
{
    private const int StyleInputStart = 8;
    private TitleStyle _style = new();
    private CardSpec? _firstResult;
    private bool _firstShared;
    private bool _firstFill;

    public TitleComponent() : base("Title", "Title", "Viewport title, subtitle and description",
        "Background", "Colour", "Fill", "Style") { }
    public override Guid ComponentGuid => new("c40c6535-a998-498b-bb34-0070ff874646");
    protected override ComponentIcon IconKind => ComponentIcon.Title;
    private protected override int InputMenuCount => StyleInputStart;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Title", "T", "Title", GH_ParamAccess.item, "Title");
        p.AddTextParameter("Subtitle", "S", "Subtitle", GH_ParamAccess.item);
        p.AddTextParameter("Description", "D", "Description; newlines are preserved", GH_ParamAccess.item);
        p.AddParameter(new Param_TextOption { Options = InputOptions.TitlePositions }, "Position", "P", "Right-click to choose, or wire tl, tc, tr, bl, bc or br", GH_ParamAccess.item);
        p.AddParameter(new Param_TextOption { Options = new InputOption[] { new("Plain", "Plain"), new("Card", "Card") } }, "Background", "B", "Plain or Card", GH_ParamAccess.item);
        p.AddColourParameter("Colour", "C", "Shared ink for blocks without their own colour. Leave unset for automatic ink.", GH_ParamAccess.item);
        p.AddColourParameter("Fill", "F", "Background colour and opacity. Overrides the Title Style fill.", GH_ParamAccess.item);
        p.AddGenericParameter("Style", "Y", "Reusable appearance from a Title Style component. Overrides local appearance.", GH_ParamAccess.item);
        for (var i = 0; i < 8; i++) p[i].Optional = true;
    }

    protected override void BeforeSolveInstance()
    {
        base.BeforeSolveInstance();
        _firstResult = null;
    }

    protected override void SolveInstance(IGH_DataAccess da)
    {
        string title = "", subtitle = "", description = "", position = "", background = "";
        da.GetData(0, ref title); da.GetData(1, ref subtitle); da.GetData(2, ref description); da.GetData(3, ref position); da.GetData(4, ref background);
        var colour = System.Drawing.Color.Empty; string[] colours = da.GetData(5, ref colour) ? [$"#{colour.R:X2}{colour.G:X2}{colour.B:X2}"] : [];
        var style = _style;
        GH_ObjectWrapper? styleInput = null;
        var shared = da.GetData(7, ref styleInput) ? styleInput?.Value as TitleStyle : null;
        if (shared is not null) style = shared;
        else if (HasInput(7))
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Connect a Title Style to Style. Using local appearance where no style is available.");
        try { style = TitleStyleInputs.Apply(this, da, StyleInputStart, style); }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); return; }
        var fill = Color.Empty;
        var hasFill = da.GetData(6, ref fill);
        if (hasFill) style = style with { Fill = TitleStyleArchive.Fill(fill) };
        Slot? slot = null;
        if (!string.IsNullOrEmpty(position))
        {
            if (InputOptions.TitlePositions.Any(o => o.Matches(position))) slot = Enum.Parse<Slot>(position, true);
            else AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Unknown position; using top left.");
        }
        var card = string.Equals(background, "Card", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(background) && !card && !string.Equals(background, "Plain", StringComparison.OrdinalIgnoreCase))
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Unknown background; using Plain.");
        var spec = new CardSpec
        {
            Id = CardId(da), Kind = CardKind.Title, Title = title, Subtitle = subtitle, Text = description,
            WiredSlot = slot, Background = card ? TitleBackground.Card : TitleBackground.Plain,
            Colors = colours, TitleStyle = style == new TitleStyle() ? null : style
        };
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(subtitle) && string.IsNullOrWhiteSpace(description))
        { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Add a title, subtitle or description."); return; }
        try { Output(da, spec); }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); return; }
        // Only validated styles may be measured for the menu's live values.
        if (_firstResult is null)
        {
            _firstShared = shared is not null;
            _firstFill = hasFill;
            _firstResult = spec;
        }
    }

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        var first = _firstResult;
        var locked = TitleStyleInputs.DrivenKeys(this, StyleInputStart);
        if (_firstShared && first is not null)
        {
            locked.UnionWith(TitleStyleInputs.AllKeys);
            Menu_AppendItem(menu, "Appearance from connected Style", (_, _) => { }, false);
        }
        if (_firstFill && first is not null) locked.Add("Fill");
        TitleStyleMenu.Append(menu, first is null ? _style : first.TitleStyle ?? new TitleStyle(),
            style => ApplyLocalStyle(TitleStyleInputs.RestoreLocked(style, _style, locked)), locked,
            first is null ? null : style => TitleMetrics.Layout(first with { TitleStyle = style },
                FindDisplayTheme(), TextMetrics.Measurer));
        TitleStyleInputs.AppendInputMenu(this, menu, StyleInputStart, includeFill: false, InputVisibility);
    }

    internal void ApplyLocalStyle(TitleStyle style)
    {
        if (style == _style) return;
        RecordUndoEvent("Set title appearance");
        _style = style;
        ExpireSolution(true);
    }

    internal void SetInputExposed(string key, bool exposed) =>
        TitleStyleInputs.SetInputExposed(this, StyleInputStart, key, exposed, InputVisibility);

    private Theme FindDisplayTheme()
    {
        var overlay = Params.Output[0].Recipients.Select(p => p.Attributes.GetTopLevel.DocObject)
            .OfType<OverlayComponent>().FirstOrDefault();
        if (overlay is not null && OverlayManager.ShownCards(overlay.InstanceGuid) is { } shown)
            return shown.Theme;
        var selection = overlay?.SelectedTheme ?? Theme.NewComponentDefault;
        var document = RhinoDoc.ActiveDoc;
        return document?.Views.ActiveView is { } view
            ? RhinoTheme.ForViewport(selection, view.MainViewport, document)
            : selection;
    }

    public override bool Write(GH_IWriter writer)
    {
        TitleStyleArchive.Write(writer, _style);
        TitleStyleInputs.Write(this, StyleInputStart, writer);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        _style = TitleStyleArchive.Read(reader);
        var parametersChanged = TitleStyleInputs.Read(this, StyleInputStart, reader, includeFill: false);
        var result = base.Read(reader);
        if (result && TitleStyleInputs.HasLegacyNickNames(reader))
        {
            var styleInput = Params.Input[StyleInputStart - 1];
            if (styleInput.NickName == "St") styleInput.NickName = "Y";
            TitleStyleInputs.UpgradeLegacyNickNames(this, StyleInputStart);
        }
        if (parametersChanged) Params.OnParametersChanged();
        else Attributes?.ExpireLayout();
        return result;
    }
}

public sealed class TextComponent : CardComponent
{
    public TextComponent() : base("Text", "Text", "A wrapped note with explicit newlines (up to 30 lines)", "Slot") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae207");
    protected override ComponentIcon IconKind => ComponentIcon.Text;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Title", "T", "Optional note title", GH_ParamAccess.item); p[0].Optional = true;
        p.AddTextParameter("Text", "N", "Note text; newlines are preserved", GH_ParamAccess.item);
        p.AddNumberParameter("Width", "W", "Card width in CSS pixels (180–1200)", GH_ParamAccess.item, 280);
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[3].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        string title = "", text = ""; double width = 280;
        da.GetData(0, ref title); if (!da.GetData(1, ref text)) return; da.GetData(2, ref width);
        try { Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Text, Title = title, Text = text, Width = width, WiredSlot = ReadSlot(da, 3) }); }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class LegendComponent : CardComponent
{
    private const string ColoursDescription = "Swatch colours or 2+ evenly spaced gradient stops. Alpha is ignored";
    private const string LabelsDescription = "One label per colour in categorical mode";
    public LegendComponent() : base("Legend", "Legend", "Categorical swatches or a gradient scale when Min and Max are set",
        "Keys", "Slot", "Members", "Visible rows") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae208");
    protected override ComponentIcon IconKind => ComponentIcon.Legend;
    public override bool Read(GH_IReader reader)
    {
        var result = base.Read(reader);
        Params.Input[0].Name = "Colours";
        Params.Input[0].Description = ColoursDescription;
        Params.Input[1].Description = LabelsDescription;
        return result;
    }
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddColourParameter("Colours", "C", ColoursDescription, GH_ParamAccess.list);
        p.AddTextParameter("Labels", "L", LabelsDescription, GH_ParamAccess.list); p[1].Optional = true;
        p.AddNumberParameter("Min", "I", "Set both Min and Max for a gradient", GH_ParamAccess.item); p[2].Optional = true;
        p.AddNumberParameter("Max", "X", "Gradient maximum", GH_ParamAccess.item); p[3].Optional = true;
        p.AddTextParameter("Unit", "U", "Optional gradient unit", GH_ParamAccess.item, "");
        p.AddTextParameter("Keys", "K", "Optional unique categorical selection keys", GH_ParamAccess.list); p[5].Optional = true;
        p.AddTextParameter("Title", "T", "Legend title", GH_ParamAccess.item, "Legend");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[7].Optional = true;
        p.AddTextParameter("Members", "M", "One path-ordered branch per category, including empty branches; requires explicit Keys", GH_ParamAccess.tree); p[8].Optional = true;
        p.AddIntegerParameter("Visible rows", "N", "Rows shown at once (default 16); 0 = all, 1–200 otherwise. More rows scroll (wheel or scrollbar). Swatch legends only", GH_ParamAccess.item, LegendCardPainter.DefaultVisibleRows); p[9].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var labels = new List<string>(); var keys = new List<string>(); string title = "Legend", unit = ""; double min = 0, max = 0;
        da.GetDataList(1, labels); da.GetData(4, ref unit); da.GetDataList(5, keys); da.GetData(6, ref title);
        var hasMin = da.GetData(2, ref min); var hasMax = da.GetData(3, ref max);
        var visibleRows = LegendCardPainter.DefaultVisibleRows; da.GetData(9, ref visibleRows);
        if ((Params.Input[2].SourceCount > 0 && !hasMin) || (Params.Input[3].SourceCount > 0 && !hasMax))
        { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Min and Max must each supply one number."); return; }
        var gradient = hasMin && hasMax;
        try
        {
            var colors = ReadColours(da, 0);
            if (colors.Length == 0) return;
            if (!gradient && labels.Count != colors.Length)
            { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Legend has {colors.Length} colours and {labels.Count} labels. Add one Label per colour, or set Min and Max for a gradient."); return; }
            if (hasMin != hasMax) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{(hasMin ? "Min" : "Max")} is set but {(hasMin ? "Max" : "Min")} isn't, so this stays a swatch legend. Set both for a gradient.");
            Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Legend, Groups = ReadMembers(da, 8, keys.ToArray(), colors.Length, keys.Count > 0, gradient), Title = title, Colors = colors, Labels = labels.ToArray(), Keys = keys.ToArray(), Min = gradient ? min : null, Max = gradient ? max : null, Unit = unit, MaxRows = visibleRows, WiredSlot = ReadSlot(da, 7) });
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class KeyLegendComponent : CardComponent
{
    private const string ColoursDescription = "One swatch colour per key. Alpha is ignored";
    public KeyLegendComponent() : base("Key Legend", "KeyLegend", "Simple colour key: one swatch and label per key, with optional values",
        "Slot", "Visible rows") { }
    public override Guid ComponentGuid => new("f1deb262-9f13-4293-bc5f-cb98b926dc3c");
    protected override ComponentIcon IconKind => ComponentIcon.KeyLegend;
    public override bool Read(GH_IReader reader)
    {
        var result = base.Read(reader);
        Params.Input[1].Name = "Colours";
        Params.Input[1].Description = ColoursDescription;
        return result;
    }
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Keys", "K", "Display label for each row", GH_ParamAccess.list);
        p.AddColourParameter("Colours", "C", ColoursDescription, GH_ParamAccess.list);
        p.AddTextParameter("Values", "V", "Optional display values; one per key", GH_ParamAccess.list); p[2].Optional = true;
        p.AddTextParameter("Title", "T", "Legend title", GH_ParamAccess.item, "Legend");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[4].Optional = true;
        p.AddIntegerParameter("Visible rows", "N", "Rows shown at once (default 16); 0 = all, 1–200 otherwise. More rows scroll (wheel or scrollbar)", GH_ParamAccess.item, LegendCardPainter.DefaultVisibleRows); p[5].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var labels = new List<string>(); var values = new List<string>(); string title = "Legend";
        if (!da.GetDataList(0, labels)) return;
        da.GetDataList(2, values); da.GetData(3, ref title);
        var visibleRows = LegendCardPainter.DefaultVisibleRows; da.GetData(5, ref visibleRows);
        try
        {
            var colors = ReadColours(da, 1);
            if (colors.Length == 0 && !HasInput(1)) return;
            if (labels.Count != colors.Length)
            { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Keys and Colours must have equal counts."); return; }
            if (HasInput(2) && values.Count != labels.Count)
            { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Values must have one entry per key."); return; }
            Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Legend, Title = title, Colors = colors, Labels = labels.ToArray(), ValueLabels = values.ToArray(), MaxRows = visibleRows, WiredSlot = ReadSlot(da, 4) });
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class TableComponent : CardComponent
{
    private const string ColoursDescription = "Optional swatch colour per row, shown at the row's left; one per row. Null or transparent omits a swatch; alpha is otherwise ignored";
    public TableComponent() : base("Table", "Table", "Rows or Columns as a text tree; optional stable row keys",
        "Slot", "Columns", "Decimals", "Colours") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae203");
    protected override ComponentIcon IconKind => ComponentIcon.Table;
    public override bool Read(GH_IReader reader)
    {
        var result = base.Read(reader);
        Params.Input[1].Optional = true;
        Params.Input[9].Name = "Colours";
        Params.Input[9].Description = ColoursDescription;
        return result;
    }
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Headers", "H", "Column headers", GH_ParamAccess.list);
        p.AddTextParameter("Rows", "R", "One branch per row, one item per column; set Rows or Columns", GH_ParamAccess.tree); p[1].Optional = true;
        p.AddTextParameter("Keys", "K", "Optional stable row keys; default first column when unique and valid, otherwise 1…n", GH_ParamAccess.list); p[2].Optional = true;
        p.AddTextParameter("Title", "T", "Table title", GH_ParamAccess.item, "Table");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item); p[4].Optional = true;
        p.AddIntegerParameter("Visible rows", "N", "Rows shown at once; more rows scroll (wheel or scrollbar)", GH_ParamAccess.item, TableScroll.DefaultVisibleRows);
        p.AddNumberParameter("Width", "W", "Table width in CSS pixels (180–1200)", GH_ParamAccess.item, 380);
        p.AddTextParameter("Columns", "O", "One branch per column in path order, one item per row; set Rows or Columns", GH_ParamAccess.tree); p[7].Optional = true;
        p.AddIntegerParameter("Decimals", "D", "Decimal places for numeric cells (0–12). Unset keeps your text, but tidies raw analysis numbers with long decimals. Sorting always uses the full value", GH_ParamAccess.item); p[8].Optional = true;
        p.AddColourParameter("Colours", "C", ColoursDescription, GH_ParamAccess.list); p[9].DataMapping = GH_DataMapping.Flatten; p[9].Optional = true;
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var headers = new List<string>(); var keys = new List<string>(); string title = "Table";
        if (!da.GetDataList(0, headers)) return;
        da.GetDataTree(1, out GH_Structure<GH_String> rowTree);
        da.GetDataTree(7, out GH_Structure<GH_String> columnTree);
        da.GetDataList(2, keys); da.GetData(3, ref title);
        var visibleRows = TableScroll.DefaultVisibleRows; da.GetData(5, ref visibleRows);
        double width = 380; da.GetData(6, ref width);
        var decimals = 0; var hasDecimals = da.GetData(8, ref decimals);
        bool Supplied(int index) => HasInput(index) ||
            Params.Input[index] is global::Grasshopper.Kernel.Parameters.Param_String { PersistentData.PathCount: > 0 };
        static string?[][] Branches(GH_Structure<GH_String>? tree) => tree is null ? [] :
            tree.Branches.Select(branch => branch.Select(v => v?.Value).ToArray()).ToArray();
        try
        {
            var result = TableInputs.Create(headers.ToArray(), Supplied(1) ? Branches(rowTree) : null,
                Supplied(7) ? Branches(columnTree) : null, Supplied(2) ? keys.ToArray() : null);
            if (result.Warning is { } warning) AddRuntimeMessage(
                !Supplied(1) && !Supplied(7) ? GH_RuntimeMessageLevel.Warning : GH_RuntimeMessageLevel.Remark, warning);
            if (!Supplied(1) && !Supplied(7)) return;
            var colours = ReadColours(da, 9, allowBlank: true);
            if (HasInput(9) && colours.Length != result.Rows.Length)
                throw new ArgumentException($"Colours needs one colour per row ({result.Rows.Length}); it has {colours.Length}.");
            Output(da, new CardSpec { Id = CardId(da), Kind = CardKind.Table, Title = title, Headers = headers.ToArray(), Rows = result.Rows, Colors = colours, Decimals = hasDecimals ? decimals : null, Width = width, MaxRows = visibleRows, WiredSlot = ReadSlot(da, 4) });
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class LinkComponent : ConduitComponent
{
    private Bitmap? _icon;
    public override bool Read(GH_IReader reader)
    { var result = base.Read(reader); Params.Input[1].Optional = true; return result; }
    public LinkComponent() : base("Link", "Link", "Map geometry branches or items to stable card keys", "Conduit+", "Display") { }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae205");
    protected override Bitmap Icon => _icon ??= ConduitIcons.Create(ComponentIcon.Link);
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddGenericParameter("Geometry", "G", "Points, lines, polylines, curves, breps, meshes, surfaces or extrusions", GH_ParamAccess.tree);
        p.AddTextParameter("Keys", "K", "Optional keys: default 1…n per branch (per item for one branch); repeated keys combine", GH_ParamAccess.list);
        p[1].DataMapping = GH_DataMapping.Flatten; p[1].Optional = true;
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p) => p.AddGenericParameter("Link", "L", "Connect to Overlay Links", GH_ParamAccess.item);
    protected override void SolveInstance(IGH_DataAccess da)
    {
        var keys = new List<string>();
        if (!da.GetDataTree(0, out GH_Structure<IGH_Goo> tree)) return;
        da.GetDataList(1, keys);
        if (keys.Count == 0 && Params.Input[1].SourceCount == 0) keys = InputKeys.ForGeometry(tree.Branches.Select(b => b.Count).ToArray()).ToList();
        try
        {
            var mapping = LinkKeyMapping.Create(tree.Branches.Select(b => b.Count).ToArray(), keys);
            var items = new List<(string Key, object Geometry, string Location)>();
            for (var branch = 0; branch < tree.PathCount; branch++)
            for (var index = 0; index < tree.Branches[branch].Count; index++)
            {
                try { items.Add((keys[mapping[branch][index]], Normalize(tree.Branches[branch][index]), $"Geometry path {tree.Paths[branch]}, item [{index}]")); }
                catch (ArgumentException e) { throw new ArgumentException($"Geometry path {tree.Paths[branch]}, item [{index}]: {e.Message}", e); }
            }
            da.SetData(0, new GH_ObjectWrapper(new Link(keys, items) { LabelSource = new(InstanceGuid, da.ParameterTargetPath(0).ToString()) }));
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
    private static object Normalize(object? value)
    {
        if (value is GH_ObjectWrapper wrapped) return Normalize(wrapped.Value);
        if (value is IGH_GeometricGoo geometric) geometric.LoadGeometry();
        object? geometry = value switch
        {
            GH_Point p => p.Value,
            GH_Line l => l.Value,
            GH_Curve c => c.Value,
            GH_Brep b => b.Value,
            GH_Mesh m => m.Value,
            GH_Surface s => s.Value,
            GH_Extrusion e => e.Value,
            Point3d or Line or Polyline or Curve or Brep or Mesh or Surface or Extrusion or global::Rhino.Geometry.Point => value,
            _ => null
        };
        var valid = geometry switch
        {
            Point3d p => p.IsValid,
            Line l => l.IsValid,
            Polyline p => p.IsValid,
            GeometryBase g => g.IsValid,
            _ => false
        };
        return valid ? geometry! : throw new ArgumentException($"Null, invalid or unsupported geometry ({value?.GetType().Name ?? "null"}).");
    }
}

public sealed class OverlayComponent : PreviewDisplayComponent
{
    private readonly Queue<string> _events = new();
    private ScopeBinding? _scope;
    private bool _scopeValid = true;
    private long _generation;
    private PendingPublish? _lastPublish;
    private bool _rhinoSuspended;
    private MembershipIndex? _membership;
    private readonly object _publishLock = new();
    private bool _publishScheduled;
    private sealed record PendingPublish(CardSpec[] Cards, Link[] Links, LabelAnchor[] Labels, Theme Theme, bool Interaction, uint? DocumentSerial, Guid? ViewId, long Generation, ScopeBinding? Scope, bool BrushEnabled, string? RequestedView, double Size);
    private PendingPublish? _pending;
    private bool _solveScheduled, _interactionSolve;
    private bool _active;
    private bool _followActiveView = true, _activeViewPending;
    internal bool ShowLinkKeys { get; private set; }
    internal void ToggleLinkKeys()
    {
        RecordUndoEvent("Show Link keys");
        ShowLinkKeys = !ShowLinkKeys;
        ExpireSolution(true);
    }
    private Bitmap? _icon;
    private DisplayVisibility Visibility => DisplayVisibility.Evaluate(Hidden, Locked);
    public OverlayComponent() : base("Overlay", "Overlay", "Display cards following the active Rhino viewport by default, or in a named viewport; click bars/rows for keyed selection",
        "Scope", "View", "Size")
    {
        ObjectChanged += (_, e) =>
        {
            if (!_active || e.Type is not (GH_ObjectEventType.Enabled or GH_ObjectEventType.Preview)) return;
            OverlayManager.SetPresentationVisible(InstanceGuid, Visibility.Shown);
            if (e.Type == GH_ObjectEventType.Enabled)
            {
                _scope?.SetEnabled(Visibility.ScopeEnabled && !_rhinoSuspended);
                OverlayManager.SetInteractionEnabled(InstanceGuid, !Locked && _scopeValid);
                if (!Locked) OverlayManager.RefreshDomain(InstanceGuid);
            }
        };
    }
    private CardSpec[] _originals = [];
    private Theme _menuTheme = Theme.NewComponentDefault;
    private Theme _selectedTheme = Theme.NewComponentDefault;
    internal Theme SelectedTheme => _selectedTheme;
    public override bool Write(GH_IWriter writer)
    {
        writer.SetString("ConduitPlus.Theme", _menuTheme.Name);
        writer.SetBoolean("ConduitPlus.FollowActiveView", _followActiveView);
        writer.SetBoolean("ConduitPlus.ShowLinkKeys", ShowLinkKeys);
        return base.Write(writer);
    }
    public override bool Read(GH_IReader reader)
    {
        var result = AppendedInputs.Read(this, reader, () => base.Read(reader));
        var themeName = "";
        var themeFound = reader.TryGetString("ConduitPlus.Theme", ref themeName);
        _menuTheme = Theme.ReadSelection(themeFound ? themeName : null);
        _selectedTheme = _menuTheme;
        var showLinkKeys = false;
        ShowLinkKeys = reader.TryGetBoolean("ConduitPlus.ShowLinkKeys", ref showLinkKeys) && showLinkKeys;
        var followActiveView = true;
        _followActiveView = !reader.TryGetBoolean("ConduitPlus.FollowActiveView", ref followActiveView) || followActiveView;
        Params.Input[0].Optional = true;
        Params.Input[0].Access = Params.Input[1].Access = GH_ParamAccess.tree;
        return result;
    }
    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendItem(menu, "Clear selection", (_, _) => OverlayManager.ClearSelection(InstanceGuid), !Locked);
        Menu_AppendItem(menu, "Show Link keys", (_, _) => ToggleLinkKeys(), true, ShowLinkKeys);
        var copy = Menu_AppendItem(menu, "Copy card as image");
        copy.Enabled = false;
        try
        {
            if (OverlayManager.ShownCards(InstanceGuid) is { Specs.Length: > 0 } shown)
            {
                copy.Enabled = true;
                var labels = CardImageExport.MenuLabels(shown.Specs);
                for (var i = 0; i < shown.Specs.Length; i++)
                {
                    var id = shown.Specs[i].Id;
                    Menu_AppendItem(copy.DropDown, labels[i].Replace("&", "&&", StringComparison.Ordinal), (_, _) => CopyCards(id));
                }
                if (shown.Specs.Length > 1)
                {
                    Menu_AppendSeparator(copy.DropDown);
                    Menu_AppendItem(copy.DropDown, "All cards", (_, _) => CopyCards(null));
                }
            }
        }
        catch (Exception error) { RhinoApp.WriteLine("Could not list cards to copy: " + error.Message); }
        // A wired or right-click-set Theme input wins, so the menu is shown but disabled while it has a value.
        var setByInput = ThemeInputSet;
        var themes = Menu_AppendItem(menu, setByInput ? "Theme (set by input)" : "Theme");
        foreach (var theme in Theme.Presets)
            Menu_AppendItem(themes.DropDown, theme.Name, (_, _) => ChangeTheme(theme), !setByInput, _menuTheme == theme);
        Menu_AppendItem(menu, ViewInputSet ? "Follow active viewport (View set by input)" : "Follow active viewport",
            (_, _) => ChangeFollowActiveView(), !ViewInputSet, _followActiveView);
    }
    // Re-read on click: a solve may update or remove cards while the menu is open. Null id copies all shown cards.
    private void CopyCards(string? id)
    {
        string? error;
        try
        {
            var shown = OverlayManager.ShownCards(InstanceGuid);
            var cards = shown?.Specs.Where(c => id is null || c.Id == id).ToArray() ?? [];
            error = cards.Length == 0 ? "Could not copy card as image: the card is no longer shown." : null;
            if (cards.Length > 0) CardClipboard.TryCopy(cards, shown!.Value.Theme, out error);
        }
        catch (Exception exception) { error = "Could not copy card as image: " + exception.Message; }
        if (error is not null) RhinoApp.WriteLine(error);
    }
    private bool ThemeInputSet => Params.Input[2] is Param_TextOption { HasValue: true };
    private bool ViewInputSet => Params.Input[4] is Param_TextOption { HasValue: true };
    private void ChangeFollowActiveView()
    {
        if (OnPingDocument() is null || ViewInputSet) return;
        RecordUndoEvent("Follow active viewport", new FollowActiveViewUndoAction(InstanceGuid, _followActiveView, !_followActiveView));
        ApplyFollowActiveView(!_followActiveView);
    }
    private void ApplyFollowActiveView(bool enabled)
    {
        _followActiveView = enabled;
        if (enabled) FollowActiveView();
        OnPingDocument()?.Modified();
    }
    public sealed class FollowActiveViewUndoAction : GH_ObjectUndoAction
    {
        private Guid _owner;
        private bool _before, _after;
        public FollowActiveViewUndoAction() : base(Guid.Empty) { }
        public FollowActiveViewUndoAction(Guid owner, bool before, bool after) : base(owner)
        { _owner = owner; _before = before; _after = after; }
        public override bool ExpiresSolution => false;
        public override bool ExpiresDisplay => true;
        protected override void Object_Undo(GH_Document doc, IGH_DocumentObject obj) { if (obj is OverlayComponent overlay) overlay.ApplyFollowActiveView(_before); }
        protected override void Object_Redo(GH_Document doc, IGH_DocumentObject obj) { if (obj is OverlayComponent overlay) overlay.ApplyFollowActiveView(_after); }
        protected override void Internal_Undo(GH_Document doc) => Object_Undo(doc, doc.FindObject(_owner, false));
        protected override void Internal_Redo(GH_Document doc) => Object_Redo(doc, doc.FindObject(_owner, false));
        public override bool Write(GH_IWriter writer)
        {
            writer.SetGuid("Owner", _owner); writer.SetBoolean("Before", _before); writer.SetBoolean("After", _after);
            return base.Write(writer);
        }
        public override bool Read(GH_IReader reader)
        {
            _owner = reader.GetGuid("Owner"); _before = reader.GetBoolean("Before"); _after = reader.GetBoolean("After");
            return base.Read(reader);
        }
    }
    private void ChangeTheme(Theme theme)
    {
        if (OnPingDocument() is null || _menuTheme == theme) return;
        RecordUndoEvent("Change theme", new ThemeUndoAction(InstanceGuid, _menuTheme.Name, theme.Name));
        ApplyTheme(theme.Name);
    }
    private void ApplyTheme(string name)
    {
        Theme.TryGet(name, out _menuTheme);
        // Menu edits and undo stay in the bound view and do not trigger a data solve.
        if (!ThemeInputSet)
        {
            lock (_publishLock)
            {
                _selectedTheme = _menuTheme;
                if (_pending is not null) _pending = _pending with { Theme = _selectedTheme };
            }
            OverlayManager.ReplaceTheme(InstanceGuid, _selectedTheme);
        }
        OnPingDocument()?.Modified();
    }
    public sealed class ThemeUndoAction : GH_ObjectUndoAction
    {
        private Guid _owner;
        private string _before = "Paper", _after = "Paper";
        public ThemeUndoAction() : base(Guid.Empty) { }
        public ThemeUndoAction(Guid owner, string before, string after) : base(owner)
        { _owner = owner; _before = before; _after = after; }
        public override bool ExpiresSolution => false;
        public override bool ExpiresDisplay => true;
        protected override void Object_Undo(GH_Document doc, IGH_DocumentObject obj) { if (obj is OverlayComponent overlay) overlay.ApplyTheme(_before); }
        protected override void Object_Redo(GH_Document doc, IGH_DocumentObject obj) { if (obj is OverlayComponent overlay) overlay.ApplyTheme(_after); }
        protected override void Internal_Undo(GH_Document doc) => Object_Undo(doc, doc.FindObject(_owner, false));
        protected override void Internal_Redo(GH_Document doc) => Object_Redo(doc, doc.FindObject(_owner, false));
        public override bool Write(GH_IWriter writer)
        {
            writer.SetGuid("Owner", _owner); writer.SetString("Before", _before); writer.SetString("After", _after);
            return base.Write(writer);
        }
        public override bool Read(GH_IReader reader)
        {
            _owner = reader.GetGuid("Owner"); _before = reader.GetString("Before"); _after = reader.GetString("After");
            return base.Read(reader);
        }
    }
    public override Guid ComponentGuid => new("a7f32adb-ce5f-49c8-a33f-e3834a0ae204");
    protected override Bitmap Icon => _icon ??= ConduitIcons.Create(ComponentIcon.Overlay);
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddGenericParameter("Cards", "C", "Metric, Bar, Table, Line, Title, Text, Legend or Key Legend cards", GH_ParamAccess.tree); p[0].Optional = true;
        p.AddGenericParameter("Links", "L", "Optional keyed geometry from Link", GH_ParamAccess.tree); p[1].Optional = true;
        p.AddParameter(new Param_TextOption { Options = InputOptions.Themes }, "Theme", "T", "Right-click to choose, or wire Auto, Paper, Night, Smoke or Blueprint (case-insensitive). Auto follows Rhino's UI mode. A set value overrides the Theme menu.", GH_ParamAccess.item); p[2].Optional = true;
        p.AddGenericParameter("Scope", "S", "Optional explicit selection Scope; exactly one token across the tree", GH_ParamAccess.tree); p[3].Optional = true;
        p.AddParameter(new Param_TextOption { OptionsProvider = ViewOptions }, "View", "V", "Active viewport or a named standard Rhino viewport", GH_ParamAccess.item); p[4].Optional = true;
        p.AddParameter(new Param_SizeOption(), "Size", "Z", "Card size multiplier, 0.75 to 1.5 (default 1)", GH_ParamAccess.item); p[5].Optional = true;
        p.AddGenericParameter("Labels", "B", "Optional Link or Labels specifications", GH_ParamAccess.tree); p[6].Optional = true;
    }
    private readonly Dictionary<string, (GH_RuntimeMessageLevel Level, string Text)> _notices = [];
    private readonly List<(GH_RuntimeMessageLevel Level, string Text)> _solveMessages = [];
    private bool _replaying;
    private GH_Document? _noticeDocument;
    public override void AddRuntimeMessage(GH_RuntimeMessageLevel level, string text)
    { if (!_replaying) _solveMessages.Add((level, text)); base.AddRuntimeMessage(level, text); }
    public override void ClearData() { _solveMessages.Clear(); base.ClearData(); }
    private void ReplayNotices()
    {
        _replaying = true;
        try { ClearRuntimeMessages(); foreach (var message in _solveMessages.Concat(_notices.Values)) base.AddRuntimeMessage(message.Level, message.Text); }
        finally { _replaying = false; }
        global::Grasshopper.Instances.ActiveCanvas?.Invalidate();
    }
    private void NoticeSolutionEnd(object sender, GH_SolutionEventArgs e)
    { if (_noticeDocument is { } doc) doc.SolutionEnd -= NoticeSolutionEnd; _noticeDocument = null; ReplayNotices(); }
    private void SetNotice(string kind, GH_RuntimeMessageLevel level, string? text)
    {
        if (text is null) _notices.Remove(kind); else _notices[kind] = (level, text);
        var doc = OnPingDocument();
        if (doc?.SolutionState == GH_ProcessStep.Process)
        { if (_noticeDocument is null) { _noticeDocument = doc; doc.SolutionEnd += NoticeSolutionEnd; } }
        else ReplayNotices();
    }
    protected override void AfterSolveInstance() { base.AfterSolveInstance(); ReplayNotices(); }
    private string? _requestedView;
    private IReadOnlyList<InputOption> ViewOptions()
    {
        var binding = OverlayManager.Binding(InstanceGuid);
        var doc = binding is { } b ? RhinoDoc.FromRuntimeSerialNumber(b.DocumentSerial) : RhinoDoc.ActiveDoc;
        var names = (doc?.Views.GetStandardRhinoViews() ?? []).Select(v => v.MainViewport.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (_requestedView is { } stored && !names.Contains(stored, StringComparer.OrdinalIgnoreCase)) names.Add(stored);
        return new[] { new InputOption("Active viewport", null) }.Concat(names.Select(n => new InputOption(n, n))).ToArray();
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p)
    { p.AddTextParameter("Selection", "S", "Clicked member keys", GH_ParamAccess.list); p.AddTextParameter("Events", "E", "Last 32 click events as JSON", GH_ParamAccess.list); }
    public override void AddedToDocument(GH_Document document) { base.AddedToDocument(document); Activate(); }
    private void Activate()
    {
        if (_active) return;
        OverlayManager.Start();
        _active = true; _generation++;
        OverlayManager.Interaction += OnInteraction;
        OverlayManager.BoundDocumentClosed += OnBoundDocumentClosed;
        OverlayManager.ViewsChanged += OnViewsChanged;
        global::Rhino.Display.RhinoView.SetActive += OnActiveViewChanged;
        OverlayManager.OverflowChanged += OnOverflowChanged;
        if (_scope is { IsValid: true } && _lastPublish is { } last)
        { _pending = last with { Interaction = true, Generation = _generation }; Publish(); }
    }
    public override void RemovedFromDocument(GH_Document document) { Deactivate(true); base.RemovedFromDocument(document); }
    public override void DocumentContextChanged(GH_Document document, GH_DocumentContext context)
    {
        base.DocumentContextChanged(document, context);
        if (context == GH_DocumentContext.Close) Deactivate(true);
        else if (context == GH_DocumentContext.Unloaded) Deactivate(false);
        else if (context is GH_DocumentContext.Loaded or GH_DocumentContext.Open) Activate();
        else if (context == GH_DocumentContext.Lock) _scope?.SetEnabled(false);
        else if (context == GH_DocumentContext.Unlock) { _scope?.SetEnabled(!_rhinoSuspended); OverlayManager.RefreshDomain(InstanceGuid); }
    }
    private void Deactivate(bool clear)
    {
        if (_noticeDocument is { } noticeDoc) noticeDoc.SolutionEnd -= NoticeSolutionEnd; _noticeDocument = null;
        _active = false; _generation++;
        lock (_publishLock) { _pending = null; _publishScheduled = false; _solveScheduled = false; _interactionSolve = false; }
        OverlayManager.Interaction -= OnInteraction;
        OverlayManager.BoundDocumentClosed -= OnBoundDocumentClosed;
        OverlayManager.ViewsChanged -= OnViewsChanged;
        global::Rhino.Display.RhinoView.SetActive -= OnActiveViewChanged;
        RhinoApp.Idle -= ActiveViewIdle; _activeViewPending = false;
        OverlayManager.OverflowChanged -= OnOverflowChanged;
        if (clear) { DetachScope(); _lastPublish = null; _events.Clear(); }
        OverlayManager.Remove(InstanceGuid);
    }
    private void OnOverflowChanged(Guid owner, string? text)
    { if (owner == InstanceGuid) SetNotice("overflow", GH_RuntimeMessageLevel.Warning, text); }
    private void OnViewsChanged()
    {
        if (!_active || _rhinoSuspended || Locked || _lastPublish is not { RequestedView: not null } last) return;
        // A queued publication has newer data and resolves the name itself.
        lock (_publishLock) { if (_pending is not null) return; _pending = last with { Interaction = true, Generation = _generation, Theme = _selectedTheme }; }
        Publish();
    }
    private void OnActiveViewChanged(object? sender, global::Rhino.Display.ViewEventArgs e)
    {
        try
        {
            if (!_active || !_followActiveView || _activeViewPending) return;
            _activeViewPending = true;
            RhinoApp.Idle += ActiveViewIdle;
        }
        catch (Exception error) { RhinoApp.WriteLine("Conduit+ Overlay active viewport: " + error.Message); }
    }
    private void ActiveViewIdle(object? sender, EventArgs e)
    {
        try
        {
            RhinoApp.Idle -= ActiveViewIdle; _activeViewPending = false;
            FollowActiveView();
        }
        catch (Exception error) { RhinoApp.WriteLine("Conduit+ Overlay active viewport: " + error.Message); }
    }
    private void FollowActiveView()
    {
        try
        {
            // A locked GH document or an inactive Scope withdraws scoped cards; following must not bring them back.
            if (!_active || !_followActiveView || ViewInputSet || _rhinoSuspended || Locked ||
                OnPingDocument() is not { Enabled: true } || _scope is { IsActive: false } ||
                _lastPublish is not { RequestedView: null, DocumentSerial: { } serial } last) return;
            var doc = RhinoDoc.FromRuntimeSerialNumber(serial);
            var activeDoc = RhinoDoc.ActiveDoc;
            var activeView = activeDoc?.Views.ActiveView;
            if (doc is null) return;
            var target = ActiveViewportFollow.Target(serial, last.ViewId, activeDoc?.RuntimeSerialNumber,
                activeView?.MainViewport.Id, doc.Views.GetStandardRhinoViews().Select(v => v.MainViewport.Id));
            if (target is null) return;
            lock (_publishLock)
            {
                // Keep newer queued data/theme/scope and its solve semantics when activation races a publication.
                var pending = _pending ?? (last with { Interaction = true, Generation = _generation, Theme = _selectedTheme });
                if (pending.RequestedView is not null || pending.DocumentSerial != serial) return;
                _pending = pending with { ViewId = target };
            }
            Publish(); // Presentation only: no GH solution or Scope publication.
        }
        catch (Exception error) { RhinoApp.WriteLine("Conduit+ Overlay active viewport: " + error.Message); }
    }
    private void OnBoundDocumentClosed(Guid owner)
    {
        if (owner != InstanceGuid) return;
        _rhinoSuspended = true;
        _lastPublish = null; _pending = null; _publishScheduled = false; _generation++;
        if (_scope is { } scope)
        {
            scope.SetEnabled(false);
            if (scope.BeginPublication() is { } ticket) scope.Stage(ticket, null);
        }
    }
    private void DetachScope() => ScopeBinding.DetachDisplay(ref _scope, ScopeInvalidated, ScopeActivity);
    private void ScopeInvalidated()
    {
        _scopeValid = false; _pending = null; _lastPublish = null; _publishScheduled = false; _generation++;
        AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Scope is no longer available; connect a live Scope from this document.");
        OverlayManager.Remove(InstanceGuid);
    }
    private void ScopeActivity(bool active)
    {
        if (!active) OverlayManager.Remove(InstanceGuid);
        else if (_active && _lastPublish is { } last)
        { _pending = last with { Interaction = true, Generation = _generation }; Publish(); }
    }
    private void OnInteraction(OverlayInteraction e)
    {
        if (!_active || _scope is not null || e.Owner != InstanceGuid) return;
        var snapshot = OverlayManager.Snapshot(InstanceGuid);
        var document = OnPingDocument();
        if (document is null) return;
        lock (_publishLock)
        {
            _events.Enqueue(CardJson.Serialize(e)); while (_events.Count > 32) _events.Dequeue();
            _interactionSolve = true;
            if (_solveScheduled) return;
            _solveScheduled = true;
        }
        // Read the manager snapshot now; SolveInstance reads it again after coalescing clicks.
        Message = $"{snapshot.SelectedKeys.Length} selected";
        document.ScheduleSolution(1, _ =>
        {
            lock (_publishLock) _solveScheduled = false;
            if (_active) ExpireSolution(false);
        });
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        string requested = ""; da.GetData(4, ref requested); _requestedView = ViewportNames.Requested(requested);
        if (Params.Input[4].VolatileData.DataCount > 1) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Several View values supplied; using the last.");
        lock (_publishLock) _solveScheduled = false;
        var theme = _menuTheme;
        if (ThemeInputSet)
        {
            var name = "";
            da.GetData(2, ref name);
            if (!Theme.TryGet(name, out theme)) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Unknown theme '{name}'. Use Auto, Paper, Night, Smoke or Blueprint; falling back to Paper.");
        }
        lock (_publishLock) _selectedTheme = theme;
        var token = ScopeInput.Read(this, da, 3, out _scopeValid);
        if (_scope?.Lease.Token != token || _scope?.IsValid == false)
        {
            DetachScope();
            _interactionSolve = false; _pending = null;
            _events.Clear();
            OverlayManager.Remove(InstanceGuid);
            _scope = ScopeBroker.AttachDisplay(token, this,
                snapshot => { OverlayManager.RefreshDomain(InstanceGuid); if (!ReferenceEquals(_diagnosticMembership, snapshot.Membership)) RefreshLinkDiagnostics(snapshot.Membership); },
                ScopeInvalidated, ScopeActivity, eventsOutput: true);
            if (_scope is not null) _scope.OutputRefreshRequested += () => _interactionSolve = true;
            _generation++;
        }
        double sizeValue = 1;
        var size = OverlaySize.Clamp(da.GetData(5, ref sizeValue) ? sizeValue : null);
        _size = size.Size;
        if (size.Clamped) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Size must be 0.75 to 1.5; using {_size}.");
        da.GetDataTree(0, out GH_Structure<IGH_Goo> cardTree);
        da.GetDataTree(1, out GH_Structure<IGH_Goo> linkTree);
        var wrapped = cardTree?.AllData(false).ToArray() ?? [];
        var wrappedLinks = linkTree?.AllData(false).ToArray() ?? [];
        var cards = ReadDisplayItems<CardSpec>(wrapped, 0, "Cards", "card", c => c.Id, c => c.Validate());
        var links = ReadDisplayItems<Link>(wrappedLinks, 1, "Links", "Link", null, null);
        da.GetDataTree(6, out GH_Structure<IGH_Goo> labelTree);
        var specs = new List<LabelSpec>();
        var direct = new List<Link>();
        if (labelTree is not null)
        {
            for (var branch = 0; branch < labelTree.PathCount; branch++)
            for (var i = 0; i < labelTree.Branches[branch].Count; i++)
            {
                switch (labelTree.Branches[branch][i]?.ScriptVariable())
                {
                    case LabelSpec spec: specs.Add(spec); break;
                    case Link link: direct.Add(link); break;
                    default:
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Error,
                            $"Labels path {labelTree.Paths[branch]}, item [{i}] must be a Link or Labels specification.");
                        break;
                }
            }
        }
        var explicitLinks = specs.Select(s => s.Link).OfType<Link>().ToHashSet();
        foreach (var link in direct.Concat(ShowLinkKeys ? links : []).Distinct())
        {
            if (explicitLinks.Contains(link)) continue;
            var spec = LabelSpec.FromLink(link, link.LabelSource);
            specs.Add(spec);
            foreach (var remark in spec.Remarks) AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, remark);
        }
        var labels = specs.SelectMany(s => s.Anchors).DistinctBy(a => a.Identity(InstanceGuid)).ToArray();
        links = links.Concat(direct).Concat(explicitLinks).Distinct().ToArray();
        var memberKeys = links.SelectMany(l => l.Keys).Concat(labels.Select(a => a.Style.Key).OfType<string>());
        _diagnosticCards = cards;
        _diagnosticGeometryKeys = links.SelectMany(l => l.LinkedGeometryKeys).ToArray();
        _diagnosticLinksWired = Params.Input[1].SourceCount > 0 || direct.Count != 0 || explicitLinks.Count != 0;
        if (_scope is { } scope)
        {
            var suspendedInteraction = _rhinoSuspended && _interactionSolve;
            scope.SetEnabled(!suspendedInteraction);
            try { if (!suspendedInteraction) scope.Publish(cards, memberKeys); }
            catch (ArgumentException e)
            {
                if (scope.BeginPublication() is { } ticket) scope.Stage(ticket, null);
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); QueuePublish([], [], []); return;
            }
            da.SetDataList(0, scope.Current.SelectedKeys);
            da.SetDataList(1, scope.Current.Events.Select(e => CardJson.Serialize(OverlayInteraction.From(e))));
            Message = $"{scope.Current.SelectedKeys.Count} selected";
            scope.RecordOutputs(); scope.ReportDiagnostics();
            RefreshLinkDiagnostics(scope.Current.Membership);
            QueuePublish(cards, links, labels); return;
        }
        var snapshot = OverlayManager.Snapshot(InstanceGuid);
        var membership = _membership = MembershipIndex.Create([new BrushRegistration("private", cards, memberKeys)], _membership);
        RefreshLinkDiagnostics(membership);
        foreach (var diagnostic in membership.Diagnostics)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Card {diagnostic.CardId}, key '{diagnostic.Key}': {diagnostic.Message}");
        var live = membership.MemberKeys;
        var selection = _scopeValid ? snapshot.SelectedKeys.Where(live.Contains).ToArray() : [];
        Message = $"{selection.Length} selected";
        da.SetDataList(0, selection);
        lock (_publishLock) da.SetDataList(1, _events.ToArray());
        QueuePublish(cards, links, labels);
    }
    private CardSpec[] _diagnosticCards = [];
    private string[] _diagnosticGeometryKeys = [];
    private bool _diagnosticLinksWired;
    private MembershipIndex? _diagnosticMembership;
    private void RefreshLinkDiagnostics(MembershipIndex membership)
    {
        _diagnosticMembership = membership;
        var diagnostics = LinkDiagnostics.Compare(_diagnosticCards, _diagnosticGeometryKeys, _diagnosticLinksWired, membership);
        foreach (var key in _notices.Keys.Where(k => k.StartsWith("keys:", StringComparison.Ordinal)).ToArray()) _notices.Remove(key);
        for (var i = 0; i < diagnostics.Length; i++)
            _notices[$"keys:{i}"] = (diagnostics[i].Warning ? GH_RuntimeMessageLevel.Warning : GH_RuntimeMessageLevel.Remark, diagnostics[i].Message);
        SetNotice("keys:refresh", GH_RuntimeMessageLevel.Remark, null);
    }
    private static string FriendlyType(object value) => value switch
    {
        CardSpec => "card", Link => "link", string => "text", bool => "boolean",
        byte or sbyte or short or ushort or int or uint or long or ulong => "integer",
        double or float or decimal => "number",
        GeometryBase or Point3d or Vector3d or Plane or Line or Circle or Arc or BoundingBox or Transform => "geometry",
        _ => "item"
    };
    private T[] ReadDisplayItems<T>(IReadOnlyList<IGH_Goo> items, int input, string plural, string singular,
        Func<T, string>? identity, Action<T>? validate) where T : class
    {
        var valid = new List<T>(); var seen = new HashSet<string>(StringComparer.Ordinal); var empty = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var value = items[i]?.ScriptVariable();
            if (value is null) { empty++; continue; }
            if (value is not T item)
            {
                var type = FriendlyType(value);
                var article = type is "text" or "geometry" ? "" : type is "integer" or "item" ? "an " : "a ";
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"{plural} item {i} is {article}{type}, not a Conduit+ {singular}."); continue;
            }
            try { validate?.Invoke(item); }
            catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"{plural} item {i}: {e.Message}"); continue; }
            if (identity is not null && !seen.Add(identity(item)))
            { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Cards item {i} is connected twice; connect each card once."); continue; }
            valid.Add(item);
        }
        var emptySources = Params.Input[input].Sources.Where(p => p.VolatileData.DataCount == 0).ToArray();
        empty += emptySources.Length;
        if (empty > 0)
        {
            var names = Params.Input[input].Sources.Where(p => p.VolatileData.DataCount == 0 || p.VolatileData.AllData(false).Any(g => g?.ScriptVariable() is null))
                .Select(p => p.Attributes?.GetTopLevel.DocObject).OfType<GH_Component>().Select(p => p.Name).Distinct().ToArray();
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                $"Showing {valid.Count} of {items.Count + emptySources.Length} {plural.ToLowerInvariant()}. {empty} {(empty == 1 ? "is empty because its component has an error" : "are empty because their components have errors")}{(names.Length > 0 ? " (" + string.Join(", ", names) + ")" : "")}.");
        }
        return valid.ToArray();
    }
    private double _size = 1;
    private void QueuePublish(CardSpec[] cards, Link[] links, LabelAnchor[] labels)
    {
        var binding = OverlayManager.Binding(InstanceGuid);
        lock (_publishLock)
        {
            _pending = new(cards, links, labels, _selectedTheme, _interactionSolve || (_pending?.Interaction ?? false), binding?.DocumentSerial, binding?.ViewId, _generation, _scope, _scopeValid, _requestedView, _size);
            _interactionSolve = false;
            if (_publishScheduled) return;
            _publishScheduled = true;
        }
        RhinoApp.InvokeOnUiThread((Action)Publish);
    }
    private void Publish()
    {
        PendingPublish? pending;
        lock (_publishLock)
        {
            pending = _pending;
            _pending = null;
            _publishScheduled = false;
        }
        if (!_active || pending is null || pending.Generation != _generation || Locked) return;
        try
        {
            SetNotice("publish", GH_RuntimeMessageLevel.Error, null);
            if (pending.Cards.Length == 0 && pending.Labels.Length == 0) { SetNotice("view", GH_RuntimeMessageLevel.Warning, null); OverlayManager.Remove(InstanceGuid); _lastPublish = null; return; }
            // A closed binding must not redirect a queued interaction to another active document.
            if (pending.Interaction && (pending.DocumentSerial is null || _rhinoSuspended)) return;
            var doc = pending.DocumentSerial is { } serial ? RhinoDoc.FromRuntimeSerialNumber(serial) : RhinoDoc.ActiveDoc;
            var view = pending.Interaction ? pending.ViewId is { } id ? doc?.Views.Find(id) : null : doc?.Views.ActiveView;
            if (doc is not null && pending.RequestedView is { } name)
            {
                // Keep the viewport only while it serves this same request, so changing View always looks the name up again.
                var bound = string.Equals(_lastPublish?.RequestedView, name, StringComparison.OrdinalIgnoreCase) ? pending.ViewId : null;
                var resolved = ViewportNames.Resolve(doc.Views.GetStandardRhinoViews().Select(v => (v.MainViewport.Id, v.MainViewport.Name)), name, bound);
                view = resolved.Id is { } target ? doc.Views.Find(target) : null;
                SetNotice("view", GH_RuntimeMessageLevel.Warning, view is null ? $"View \"{name}\" isn't open, so nothing is drawn. Open it or pick another View." : resolved.Duplicate ? $"More than one viewport is named \"{name}\". Drawing in one of them." : null);
                if (view is null) OverlayManager.Detach(doc, InstanceGuid);
            }
            else SetNotice("view", GH_RuntimeMessageLevel.Warning, null);
            if (doc is not null) _lastPublish = pending with { DocumentSerial = doc.RuntimeSerialNumber, ViewId = view?.MainViewport.Id };
            if (doc is not null && view is not null)
            {
                lock (_publishLock)
                {
                    _originals = pending.Cards;
                    _rhinoSuspended = false;
                    OverlayManager.SetWithLabels(doc, view, InstanceGuid, _originals, pending.Links, _selectedTheme, pending.Scope, pending.BrushEnabled, pending.Size, NickName, Visibility.Shown, pending.Labels);
                    _lastPublish = pending with { DocumentSerial = doc.RuntimeSerialNumber, ViewId = view.MainViewport.Id };
                }
            }
            else if (doc is null)
            {
                // Headless Rhino document disposal can precede its close notification.
                // Treat an unavailable captured document exactly like the close callback.
                OnBoundDocumentClosed(InstanceGuid);
                OverlayManager.Remove(InstanceGuid);
            }
        }
        catch (Exception e) { SetNotice("publish", GH_RuntimeMessageLevel.Error, e.Message); RhinoApp.WriteLine($"Conduit+ Overlay: {e.Message}"); }
    }
}
