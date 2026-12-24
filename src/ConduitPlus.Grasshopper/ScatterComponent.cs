using ConduitPlus.Core;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Types;

namespace ConduitPlus.Grasshopper;

public sealed class ScatterComponent() : CardComponent("Scatter", "Scatter", "Plot paired numeric coordinates with linked points",
    "Slot", "Colours", "Sizes", "X axis", "Y axis")
{
    public override Guid ComponentGuid => new("596ebf73-a135-4809-8701-8be74224273f");
    protected override ComponentIcon IconKind => ComponentIcon.Scatter;

    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        p.AddNumberParameter("X", "X", "Numeric X coordinates, paired with Y by list position", GH_ParamAccess.list);
        p.AddNumberParameter("Y", "Y", "Numeric Y coordinates, one per X coordinate", GH_ParamAccess.list);
        p.AddTextParameter("Labels", "L", "Optional tooltip labels, one per pair; default 1…n", GH_ParamAccess.list);
        p.AddTextParameter("Keys", "K", "Unique stable member keys; defaults to labels", GH_ParamAccess.list);
        p.AddTextParameter("Title", "T", "Chart title", GH_ParamAccess.item, "Scatter");
        p.AddParameter(new Param_TextOption(), "Slot", "S", "Right-click to choose a position, or wire tl, tr, bl, br, lc or rc", GH_ParamAccess.item);
        p.AddColourParameter("Colours", "C", "One colour or one per pair; defaults to the theme accent. Alpha is ignored", GH_ParamAccess.list);
        p.AddNumberParameter("Sizes", "D", "One diameter or one per pair, 2–24 CSS pixels; default 6", GH_ParamAccess.list);
        p.AddTextParameter("X axis", "H", "Optional horizontal axis caption", GH_ParamAccess.item);
        p.AddTextParameter("Y axis", "V", "Optional vertical axis caption", GH_ParamAccess.item);
        foreach (var i in new[] { 2, 3, 5, 6, 7, 8, 9 }) p[i].Optional = true;
    }

    protected override void SolveInstance(IGH_DataAccess da)
    {
        var xs = new List<GH_Number>();
        var ys = new List<GH_Number>();
        if (!da.GetDataList(0, xs) || !da.GetDataList(1, ys)) return;

        var labels = new List<string>();
        var keys = new List<string>();
        var sizes = new List<GH_Number>();
        da.GetDataList(2, labels);
        da.GetDataList(3, keys);
        da.GetDataList(7, sizes);
        string title = "Scatter", xAxis = "", yAxis = "";
        da.GetData(4, ref title);
        da.GetData(8, ref xAxis);
        da.GetData(9, ref yAxis);

        try
        {
            if (xs.Count != ys.Count) throw new ArgumentException($"X and Y need equal lengths. X has {xs.Count} values and Y has {ys.Count}.");
            if (HasInput(2) && labels.Count != xs.Count || HasInput(3) && keys.Count != xs.Count)
                throw new ArgumentException("Labels and Keys each need one entry per X/Y pair when supplied.");
            if (labels.Count == 0) labels.AddRange(InputKeys.Numbered(xs.Count));
            var card = new CardSpec
            {
                Id = CardId(da), Kind = CardKind.Scatter, Title = title, WiredSlot = ReadSlot(da, 5), Width = 340,
                XValues = xs.Select(Coordinate).ToArray(), Values = ys.Select(Coordinate).ToArray(),
                Labels = labels.ToArray(), Keys = ReadKeys(labels, keys), Colors = ReadColours(da, 6),
                PointSizes = sizes.Count == 0 ? null : sizes.Select(n => n?.Value ?? double.NaN).ToArray(),
                XAxis = string.IsNullOrWhiteSpace(xAxis) ? null : xAxis,
                YAxis = string.IsNullOrWhiteSpace(yAxis) ? null : yAxis
            };
            Output(da, card);
            var missing = xs.Count - Scatter.PointIndices(card).Count();
            if (missing > 0)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"{missing} X/Y pairs with missing coordinates omitted.");
        }
        catch (ArgumentException e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message); }
    }

    private static double? Coordinate(GH_Number? item) =>
        item is null || double.IsNaN(item.Value) ? null : item.Value;
}
