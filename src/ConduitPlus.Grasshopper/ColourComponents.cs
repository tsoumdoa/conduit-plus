using System.Drawing;
using System.Windows.Forms;
using ConduitPlus.Core;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

namespace ConduitPlus.Grasshopper;

/// <summary>Host conversion only: all mapping, validation and card construction live in Core.</summary>
public abstract class ColourComponent(string name, string nickname, string description, params string[] hiddenInputs)
    : ConduitComponent(name, nickname, description, "Conduit+", "Colour", hiddenInputs)
{
    protected const string CategoriesPaletteDescription = "Right-click to choose (default Programme), or set 2–256 of your own colours; more are generated to match if there are more categories";
    protected const string ScalePaletteDescription = "Right-click to choose (default Teal), or set 2–256 colours as evenly spaced stops; append ' reversed' to a name";
    private Bitmap? _icon;
    protected abstract ComponentIcon IconKind { get; }
    protected override Bitmap Icon => _icon ??= ConduitIcons.Create(IconKind);
    public override IEnumerable<string> Keywords => ["color", "palette", "gradient"];
    protected string CardId => InstanceGuid.ToString("N");
    protected static void PaletteInput(GH_InputParamManager p, bool categories)
    {
        static string OrderedGroup(string name) => name switch
        {
            "Viridis" or "Magma" or "Cividis" or "Greys" or "Greens" => "Perceptual",
            "Red–Yellow–Green" or "Brown–Teal" or "Orange–Purple" or "Spectral" => "Diverging",
            "Daylight" or "Solar" or "Comfort" or "Wind" => "Analysis-style",
            _ => "Ordered"
        };
        var options = Palettes.All.Where(s => categories || s.Kind != PaletteKind.Categorical)
            .OrderBy(s => s.Kind == PaletteKind.Categorical ? Palettes.Styles.Contains(s) ? 1 : 0 : 2)
            .SelectMany(s => s.Kind == PaletteKind.Categorical
                ? new[] { new InputOption(s.Name, s.Name, Palettes.Styles.Contains(s) ? "Diagram styles" : "Categorical") }
                : new[] { new InputOption(s.Name, s.Name, OrderedGroup(s.Name)), new InputOption(s.Name + " reversed", s.Name + " reversed", OrderedGroup(s.Name)) }).ToArray();
        var index = p.AddParameter(new Param_TextOption { Options = options, SwatchProvider = PaletteSwatches.For }, "Palette", "P", categories
            ? CategoriesPaletteDescription : ScalePaletteDescription, GH_ParamAccess.tree);
        p[index].Optional = true;
    }
    protected static string[] ReadPalette(IGH_DataAccess da, int index) =>
        Palettes.NormalizeInput(ReadTextTree(da, index));
    protected static string[] ReadTextTree(IGH_DataAccess da, int index)
    {
        da.GetDataTree(index, out GH_Structure<GH_String> tree);
        return tree?.Branches.SelectMany(b => b.Select(v => v?.Value ?? "")).ToArray() ?? [];
    }
    protected bool SingleIteration(IGH_DataAccess da, string name, string controls)
    {
        // GH otherwise inserts null placeholders for unassigned later iterations.
        da.DisableGapLogic();
        if (da.Iteration == 0) return true;
        AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"{name} makes one legend, so it needs a single {controls}.");
        return false;
    }
    protected Slot? ReadSlot(IGH_DataAccess da, int index)
    {
        string text = "";
        if (!da.GetData(index, ref text) || string.IsNullOrWhiteSpace(text)) return null;
        if (InputOptions.Slots.Any(o => o.Matches(text)) && Enum.TryParse<Slot>(text, true, out var slot)) return slot;
        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Unknown slot '{text}'; use tl, tr, bl, br, lc or rc.");
        return null;
    }
    protected static Color Colour(string hex)
    { var c = ColorRgba.Parse(hex); return Color.FromArgb(c.R, c.G, c.B); }
    protected static GH_Structure<GH_Colour> ColourTree<T>(GH_Structure<T> source, IReadOnlyList<string> colours) where T : IGH_Goo
    {
        var output = new GH_Structure<GH_Colour>(); var index = 0;
        for (var branch = 0; branch < source.PathCount; branch++)
        {
            var path = source.Paths[branch]; output.EnsurePath(path);
            foreach (var unused in source.Branches[branch]) output.Append(new GH_Colour(Colour(colours[index++])), path);
        }
        return output;
    }
    protected void Messages(IEnumerable<ColourMessage> messages)
    {
        foreach (var message in messages) AddRuntimeMessage(message.Level == ColourMessageLevel.Warning
            ? GH_RuntimeMessageLevel.Warning : GH_RuntimeMessageLevel.Remark, message.Text);
    }
}

public sealed class ColourScaleComponent : ColourComponent
{
    private const string ColoursOutputDescription = "One colour per value, preserving paths and empty branches; to Custom Preview or Bar Colours";
    private const string ValuesDescription = "Numbers to colour. One scale spans all branches unless a control has one value per branch (see Scale scope). Null/NaN/infinity are missing";
    private const string MinDescription = "Value at the first colour; one value, or one per Values branch. Unset follows the Range menu";
    private const string MaxDescription = "Value at the last colour; one value, or one per Values branch. Unset follows the Range menu";
    private const string MidDescription = "Value at the middle colour; defaults to centre, or zero for diverging/Status ranges spanning zero. One value, or one per branch";
    private const string LegendDescription = "Gradient Legend for Overlay or Canvas Card; one per branch when scales are per branch";
    private ColourRangeMode _rangeMode;
    private int _clipPercent = 2;
    private ColourScaleScope _scope;

    public override bool Write(GH_IWriter writer)
    {
        writer.SetInt32(ColourRangeSettings.ModeKey, (int)_rangeMode);
        writer.SetInt32(ColourRangeSettings.ClipKey, _clipPercent);
        writer.SetInt32(ColourRangeSettings.ScopeKey, (int)_scope);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        (_rangeMode, _clipPercent) = ColourRangeSettings.FromArchive(
            reader.ItemExists(ColourRangeSettings.ModeKey) ? reader.GetInt32(ColourRangeSettings.ModeKey) : null,
            reader.ItemExists(ColourRangeSettings.ClipKey) ? reader.GetInt32(ColourRangeSettings.ClipKey) : null);
        _scope = ColourRangeSettings.ScopeFromArchive(
            reader.ItemExists(ColourRangeSettings.ScopeKey) ? reader.GetInt32(ColourRangeSettings.ScopeKey) : null);
        var result = AppendedInputs.Read(this, reader, () => base.Read(reader));
        // Files from before per-branch scales archived item/list access; keep their DataMapping.
        for (var i = 2; i <= 12; i++) Params.Input[i].Access = GH_ParamAccess.tree;
        Params.Input[5].Optional = true;
        Params.Input[6].Optional = true;
        Params.Output[1].Access = GH_ParamAccess.tree;
        Params.Input[0].Description = ValuesDescription;
        Params.Input[1].Description = ScalePaletteDescription;
        Params.Input[2].Description = MinDescription;
        Params.Input[3].Description = MaxDescription;
        Params.Input[4].Description = MidDescription;
        Params.Output[0].Description = ColoursOutputDescription;
        Params.Output[1].Description = LegendDescription;
        return result;
    }

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendSeparator(menu);
        var range = Menu_AppendItem(menu, "Range").DropDown;
        void AddMode(string label, ColourRangeMode mode)
        {
            Menu_AppendItem(range, label, (_, _) =>
            {
                if (_rangeMode == mode) return;
                RecordUndoEvent("Range mode");
                _rangeMode = mode;
                ExpireSolution(true);
            }, true, _rangeMode == mode);
        }
        AddMode("Auto (rounded)", ColourRangeMode.Auto);
        AddMode("Exact data min/max", ColourRangeMode.ExactData);
        AddMode("Clip outliers", ColourRangeMode.ClipOutliers);
        var clip = Menu_AppendItem(range, "Clip at");
        clip.Enabled = _rangeMode == ColourRangeMode.ClipOutliers;
        foreach (var percent in new[] { 1, 2, 5 })
        {
            Menu_AppendItem(clip.DropDown, $"{percent}%", (_, _) =>
            {
                if (_clipPercent == percent) return;
                RecordUndoEvent("Clip at");
                _clipPercent = percent;
                ExpireSolution(true);
            }, true, _clipPercent == percent);
        }
        var scope = Menu_AppendItem(menu, "Scale scope").DropDown;
        void AddScope(string label, ColourScaleScope value) => Menu_AppendItem(scope, label, (_, _) =>
        {
            if (_scope == value) return;
            RecordUndoEvent("Scale scope");
            _scope = value;
            ExpireSolution(true);
        }, true, _scope == value);
        AddScope("Auto", ColourScaleScope.Auto);
        AddScope("Per branch", ColourScaleScope.PerBranch);
        AddScope("Shared across tree", ColourScaleScope.Shared);
    }

    public ColourScaleComponent() : base("Colour Scale", "ColScale", "Numbers to model colours and a matching gradient Legend",
        "Unit", "Slot", "Below", "Above", "Thresholds", "Threshold colours", "Threshold sides") { }
    public override Guid ComponentGuid => new("a7447cd8-1554-460c-b806-bc6f3caeee57");
    protected override ComponentIcon IconKind => ComponentIcon.ColourScale;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddNumberParameter("Values", "V", ValuesDescription, GH_ParamAccess.tree); p[0].Optional = true;
        PaletteInput(p, false);
        p.AddNumberParameter("Min", "I", MinDescription, GH_ParamAccess.tree); p[2].Optional = true;
        p.AddNumberParameter("Max", "X", MaxDescription, GH_ParamAccess.tree); p[3].Optional = true;
        p.AddNumberParameter("Mid", "M", MidDescription, GH_ParamAccess.tree); p[4].Optional = true;
        p.AddTextParameter("Unit", "U", "Legend unit; one, or one per branch", GH_ParamAccess.tree, ""); p[5].Optional = true;
        p.AddTextParameter("Title", "T", "Legend title; one (suffixed with each branch path when per branch), or one per branch", GH_ParamAccess.tree, "Legend"); p[6].Optional = true;
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position; one, or one per branch", GH_ParamAccess.tree); p[7].Optional = true;
        p.AddColourParameter("Below", "B", "Colour for values below Min; unset uses the first colour. One, or one per branch", GH_ParamAccess.tree); p[8].Optional = true;
        p.AddColourParameter("Above", "A", "Colour for values above Max; unset uses the last colour. One, or one per branch", GH_ParamAccess.tree); p[9].Optional = true;
        p.AddNumberParameter("Thresholds", "H", "Threshold values; one list for all branches, or one branch per Values branch", GH_ParamAccess.tree);
        p.AddColourParameter("Threshold colours", "F", "One colour or one per threshold", GH_ParamAccess.tree);
        p.AddParameter(new Param_TextOption { Options = [new("Above", "Above"), new("Below", "Below")] },
            "Threshold sides", "D", "Above (≥) or Below (≤); defaults to Above", GH_ParamAccess.tree);
        for (var i = 10; i <= 12; i++) p[i].Optional = true;
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p)
    {
        p.AddColourParameter("Colours", "C", ColoursOutputDescription, GH_ParamAccess.tree);
        p.AddGenericParameter("Legend", "L", LegendDescription, GH_ParamAccess.tree);
    }
    private static ScaleBranch<TOut>[] Tree<TGoo, TOut>(IGH_DataAccess da, int index, Func<TGoo?, TOut> convert) where TGoo : class, IGH_Goo
    {
        da.GetDataTree(index, out GH_Structure<TGoo> tree);
        if (tree is null) return [];
        return tree.Paths.Select((path, i) => new ScaleBranch<TOut>(path.ToString(), tree.Branches[i].Select(v => convert(v)).ToArray())).ToArray();
    }
    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    protected override void SolveInstance(IGH_DataAccess da)
    {
        da.DisableGapLogic();
        var unknownSlots = new List<string>();
        Slot? ParseSlot(GH_String? text)
        {
            if (string.IsNullOrWhiteSpace(text?.Value)) return null;
            if (InputOptions.Slots.Any(o => o.Matches(text.Value)) && Enum.TryParse<Slot>(text.Value, true, out var slot)) return slot;
            unknownSlots.Add(text.Value);
            return null;
        }
        bool Supplied(int index) => Params.Input[index].SourceCount > 0 || Params.Input[index].VolatileData.PathCount > 0;
        static double? Number(GH_Number? v) => v is null ? null : v.Value;
        static string? OptionalColour(GH_Colour? c) => c is null || !c.IsValid ? null : Hex(c.Value);
        var values = Tree<GH_Number, double?>(da, 0, Number);
        try
        {
            var result = ColourScaleTree.Create(new ColourScaleTreeRequest
            {
                Values = values,
                Palette = Tree<GH_String, string>(da, 1, v => v?.Value ?? ""),
                Min = Tree<GH_Number, double?>(da, 2, Number),
                Max = Tree<GH_Number, double?>(da, 3, Number),
                Mid = Tree<GH_Number, double?>(da, 4, Number),
                Unit = Tree<GH_String, string?>(da, 5, v => v?.Value),
                Title = Tree<GH_String, string?>(da, 6, v => v?.Value),
                Slot = Tree<GH_String, Slot?>(da, 7, ParseSlot),
                Below = Tree<GH_Colour, string?>(da, 8, OptionalColour),
                Above = Tree<GH_Colour, string?>(da, 9, OptionalColour),
                Thresholds = Tree<GH_Number, double>(da, 10, v => v?.Value ?? double.NaN),
                ThresholdColours = Tree<GH_Colour, string>(da, 11, c => OptionalColour(c) ?? ""),
                ThresholdSides = Tree<GH_String, string>(da, 12, v => v?.Value ?? ""),
                ThresholdColoursSupplied = Supplied(11),
                ThresholdSidesSupplied = Supplied(12),
                CardId = CardId,
                RangeMode = _rangeMode,
                ClipPercent = _clipPercent,
                Scope = _scope,
            });
            var colours = new GH_Structure<GH_Colour>();
            foreach (var branch in result.ColourBranches)
            {
                var path = Path(branch.Path); colours.EnsurePath(path);
                colours.AppendRange(branch.Colours.Select(c => new GH_Colour(Colour(c))), path);
            }
            var legends = new GH_Structure<GH_ObjectWrapper>();
            foreach (var legend in result.Legends) legends.Append(new GH_ObjectWrapper(legend.Legend), Path(legend.Path));
            da.SetDataTree(0, colours); da.SetDataTree(1, legends); Messages(result.Messages);
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
        foreach (var text in unknownSlots.Distinct())
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Unknown slot '{text}'; use tl, tr, bl, br, lc or rc.");
    }
    private static GH_Path Path(string text)
    {
        var path = new GH_Path();
        return path.FromString(text) ? path : new GH_Path(0);
    }
}

public sealed class ColourCategoriesComponent : ColourComponent
{
    private const string AssignKey = "AssignMode";
    private const string CategoryColoursDescription = "One colour per category; to Bar Colours";
    private bool _showCounts = true;
    private CategoryAssignMode _assignMode = CategoryAssignMode.FirstAppearance;
    public ColourCategoriesComponent() : base("Colour Categories", "ColCat", "Categories to model colours, a Legend and grouped Bar inputs; wire Order to pin colours",
        "Order", "Slot") { }
    public override Guid ComponentGuid => new("278d5e5a-301f-4c97-b21a-7bea73731c19");
    protected override ComponentIcon IconKind => ComponentIcon.ColourCategories;
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddTextParameter("Categories", "C", "One category per item; blank is No data", GH_ParamAccess.tree); p[0].Optional = true;
        p.AddTextParameter("Keys", "K", "Optional member key per item in path order, as on Link; enables legend selection", GH_ParamAccess.tree); p[1].Optional = true;
        PaletteInput(p, true);
        p.AddTextParameter("Order", "O", "All categories in legend order; absent categories keep their slots and empty groups", GH_ParamAccess.tree); p[3].Optional = true;
        p.AddTextParameter("Title", "T", "Legend title", GH_ParamAccess.item, "Legend");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position", GH_ParamAccess.item); p[5].Optional = true;
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p)
    {
        p.AddColourParameter("Colours", "C", "One colour per item; same tree as Categories", GH_ParamAccess.tree);
        p.AddGenericParameter("Legend", "L", "Categorical Legend for Overlay or Canvas Card", GH_ParamAccess.item);
        p.AddTextParameter("Categories", "A", "Distinct categories in legend order; to Bar Labels", GH_ParamAccess.list);
        p.AddColourParameter("Category colours", "F", CategoryColoursDescription, GH_ParamAccess.list);
        p.AddTextParameter("Group keys", "K", "Selection keys for each category row (generated, unique to this component); to Bar Keys. Empty without Keys", GH_ParamAccess.list);
        p.AddTextParameter("Members", "M", "One branch per category, including empty branches; to Bar Members. Empty without Keys", GH_ParamAccess.tree);
    }
    public override bool Write(GH_IWriter writer)
    {
        writer.SetBoolean("ShowCounts", _showCounts);
        writer.SetInt32(AssignKey, (int)_assignMode);
        return base.Write(writer);
    }
    public override bool Read(GH_IReader reader)
    {
        _showCounts = !reader.ItemExists("ShowCounts") || reader.GetBoolean("ShowCounts");
        _assignMode = reader.ItemExists(AssignKey) && Enum.IsDefined((CategoryAssignMode)reader.GetInt32(AssignKey))
            ? (CategoryAssignMode)reader.GetInt32(AssignKey) : CategoryAssignMode.FirstAppearance;
        var result = base.Read(reader);
        Params.Input[2].Description = CategoriesPaletteDescription;
        Params.Output[3].Description = CategoryColoursDescription;
        return result;
    }
    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendSeparator(menu);
        Menu_AppendItem(menu, "Show counts", (_, _) => { RecordUndoEvent("Show counts"); _showCounts = !_showCounts; ExpireSolution(true); }, true, _showCounts);
        // Only applies without Order: a wired Order always sets rows and colours.
        var assign = Menu_AppendItem(menu, "Assign by").DropDown;
        void AddMode(string label, CategoryAssignMode mode) => Menu_AppendItem(assign, label, (_, _) =>
        {
            if (_assignMode == mode) return;
            RecordUndoEvent("Assign by");
            _assignMode = mode;
            ExpireSolution(true);
        }, true, _assignMode == mode);
        AddMode("First appearance", CategoryAssignMode.FirstAppearance);
        AddMode("Alphabetical", CategoryAssignMode.Alphabetical);
        AddMode("Stable name", CategoryAssignMode.StableHash);
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        if (!SingleIteration(da, "Colour Categories", "Title and Slot")) return;
        da.GetDataTree(0, out GH_Structure<GH_String> tree); tree ??= new();
        da.GetDataTree(1, out GH_Structure<GH_String> keys);
        var hasKeys = Params.Input[1].SourceCount > 0 || Params.Input[1].VolatileData.PathCount > 0;
        var order = ReadTextTree(da, 3);
        if (tree.DataCount == 0 && order.Length == 0)
        { AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Connect Categories (or set Order)."); return; }
        string title = "Legend"; da.GetData(4, ref title);
        try
        {
            var result = ColourCategories.Create(tree.Branches.SelectMany(b => b.Select(v => v?.Value)).ToArray(),
                hasKeys ? keys?.Branches.SelectMany(b => b.Select(v => v?.Value)).ToArray() ?? [] : null,
                ReadPalette(da, 2), order, title, _showCounts, CardId, ReadSlot(da, 5), InstanceGuid.ToString("N")[..8], _assignMode);
            var members = new GH_Structure<GH_String>();
            for (var i = 0; i < result.Members.Length; i++)
            {
                var path = new GH_Path(i); members.EnsurePath(path);
                members.AppendRange(result.Members[i].Select(k => new GH_String(k)), path);
            }
            da.SetDataTree(0, ColourTree(tree, result.Colours)); da.SetData(1, new GH_ObjectWrapper(result.Legend));
            da.SetDataList(2, result.Categories); da.SetDataList(3, result.CategoryColours.Select(Colour));
            da.SetDataList(4, result.GroupKeys); da.SetDataTree(5, members); Messages(result.Messages);
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}

public sealed class ColourPaletteComponent : ColourComponent
{
    private const string OrderKey = "OrderMode";
    private const string StyleDescription = "Right-click to choose a diagram style, or set 2–256 of your own colours to extend; a typed scale name is sampled evenly";
    private const string CountDescription = "How many colours (0–256; zero gives empty outputs)";
    private const string ShiftDescription = "Start further along the style (Shift + Count up to 256); negative or longer shifts wrap";
    private const string ColoursDescription = "N distinct colours; with Order Stable prefix, the first N stay the same when Count grows";
    private PaletteOrderMode _orderMode = PaletteOrderMode.Stable;
    public ColourPaletteComponent() : base("Colour Palette", "ColPal", "Distinct diagram colours that never repeat; by default, growing Count keeps the first colours", "Shift") { }
    public override Guid ComponentGuid => new("907c17a3-fdf5-4d8b-9ab6-10400ae88ed2");
    protected override ComponentIcon IconKind => ComponentIcon.ColourPalette;
    public override IEnumerable<string> Keywords => ["color", "palette", "swatch", "diagram", "scheme"];
    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        var style = new Param_TextOption { Options = Palettes.Styles.Select(s => new InputOption(s.Name, s.Name, "Diagram styles"))
            .Append(new InputOption("Categorical", "Categorical", "Categorical")).ToArray(), SwatchProvider = PaletteSwatches.For };
        // Tree access takes a style name or 2–256 seed colours; files saved with item access are upgraded in Read.
        p.AddParameter(style, "Style", "S", StyleDescription, GH_ParamAccess.tree);
        style.PersistentData.Append(new GH_String("Programme")); p[0].Optional = true;
        p.AddIntegerParameter("Count", "N", CountDescription, GH_ParamAccess.item, 8);
        p.AddIntegerParameter("Shift", "H", ShiftDescription, GH_ParamAccess.item, 0); p[2].Optional = true;
    }
    protected override void RegisterOutputParams(GH_OutputParamManager p)
    {
        p.AddColourParameter("Colours", "C", ColoursDescription, GH_ParamAccess.list);
        p.AddTextParameter("Hex", "H", "The same colours as #RRGGBB text", GH_ParamAccess.list);
    }
    public override bool Write(GH_IWriter writer)
    {
        writer.SetInt32(OrderKey, (int)_orderMode);
        return base.Write(writer);
    }
    public override bool Read(GH_IReader reader)
    {
        _orderMode = reader.ItemExists(OrderKey) && Enum.IsDefined((PaletteOrderMode)reader.GetInt32(OrderKey))
            ? (PaletteOrderMode)reader.GetInt32(OrderKey) : PaletteOrderMode.Stable;
        var read = base.Read(reader);
        // Files from before custom seed colours archived Style with item access.
        Params.Input[0].Access = GH_ParamAccess.tree;
        Params.Input[0].Description = StyleDescription;
        Params.Input[1].Description = CountDescription;
        Params.Input[2].Description = ShiftDescription;
        Params.Output[0].Description = ColoursDescription;
        return read;
    }
    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendSeparator(menu);
        var order = Menu_AppendItem(menu, "Order").DropDown;
        void AddMode(string label, PaletteOrderMode mode) => Menu_AppendItem(order, label, (_, _) =>
        {
            if (_orderMode == mode) return;
            RecordUndoEvent("Order");
            _orderMode = mode;
            ExpireSolution(true);
        }, true, _orderMode == mode);
        AddMode("Stable prefix", PaletteOrderMode.Stable);
        AddMode("Even spread", PaletteOrderMode.Spread);
    }
    protected override void SolveInstance(IGH_DataAccess da)
    {
        int count = 8, shift = 0;
        var style = ReadPalette(da, 0);
        if (!da.GetData(1, ref count)) return;
        da.GetData(2, ref shift);
        try
        {
            var result = DiagramPalette.CreateFromPalette(style, count, shift, _orderMode);
            da.SetDataList(0, result.Colours.Select(Colour)); da.SetDataList(1, result.Colours); Messages(result.Messages);
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }
}
