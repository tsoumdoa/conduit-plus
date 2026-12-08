using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class ColourScaleTreeTests
{
    private static readonly string Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e").ToString("N");

    private static ScaleBranch<T> B<T>(string path, params T[] items) => new(path, items);
    private static ScaleBranch<T>[] Flat<T>(params T[] items) => [new("{0}", items)];
    private static ScaleBranch<double?>[] Two(params double?[] second) =>
        [B<double?>("{0}", 1, 2, 3), B("{1}", second.Length == 0 ? [10, 20, 30] : second)];
    private static ColourScaleTreeRequest Request(ScaleBranch<double?>[]? values = null) =>
        new() { Values = values ?? Two(), CardId = Id };
    private static string[] Texts(ColourScaleTreeResult r, ColourMessageLevel level) =>
        r.Messages.Where(m => m.Level == level).Select(m => m.Text).ToArray();

    [Fact]
    public void BranchIdentityGroupsWithItsComponent()
    {
        var a = CardIdentity.ForBranch(Id, "{0;1}");
        Assert.Equal(Id + ":{0;1}", a);
        Assert.Equal(Id, CardIdentity.Source(a));
        Assert.Equal(Id, CardIdentity.Source(CardIdentity.ForBranch(Id, "{3}")));
        Assert.Equal(Id, CardIdentity.Source(Id + ":4"));
        Assert.Equal("plain:{0}", CardIdentity.Source("plain:{0}"));
        Assert.Equal(Id + ":{", CardIdentity.Source(Id + ":{"));
        Assert.Equal(Id + ":{0", CardIdentity.Source(Id + ":{0"));
        CardSpec Legend(string id) => new() { Id = id, Kind = CardKind.Legend, Title = "L", Min = 0, Max = 1 };
        var cards = new[] { Legend(CardIdentity.ForBranch(Id, "{0}")), Legend("other"), Legend(CardIdentity.ForBranch(Id, "{1}")) };
        Assert.Equal([Slot.Tl, Slot.Tr, Slot.Tl], SlotLayout.ResolveAll(cards));
    }

    [Fact]
    public void ScopeArchiveDefaultsToAuto()
    {
        Assert.Equal("ScaleScope", ColourRangeSettings.ScopeKey);
        Assert.Equal(ColourScaleScope.Auto, ColourRangeSettings.ScopeFromArchive(null));
        Assert.Equal(ColourScaleScope.Auto, ColourRangeSettings.ScopeFromArchive(7));
        Assert.Equal(ColourScaleScope.Auto, ColourRangeSettings.ScopeFromArchive(-1));
        Assert.Equal(ColourScaleScope.PerBranch, ColourRangeSettings.ScopeFromArchive(1));
        Assert.Equal(ColourScaleScope.Shared, ColourRangeSettings.ScopeFromArchive(2));
    }

    [Fact]
    public void AutoWithSingleControlsKeepsOneSharedScale()
    {
        var values = new[] { B<double?>("{2;3}", 1, 9), B<double?>("{7}"), B("{8}", (double?)null) };
        var r = ColourScaleTree.Create(Request(values) with { Title = Flat<string?>("Area"), Min = Flat<double?>(0) });
        Assert.False(r.IsPerBranch);
        var legend = Assert.Single(r.Legends);
        Assert.Equal("{0}", legend.Path);
        Assert.Equal(Id, legend.Legend.Id);
        Assert.Equal("Area", legend.Legend.Title);
        Assert.Equal(["{2;3}", "{7}", "{8}"], r.ColourBranches.Select(b => b.Path));
        Assert.Equal([2, 0, 1], r.ColourBranches.Select(b => b.Colours.Length));
        var direct = ColourScale.Create([1, 9, null], min: 0, title: "Area", id: Id);
        Assert.Equal(direct.Colours, r.ColourBranches.SelectMany(b => b.Colours));
        Assert.Equal(direct.Messages, r.Messages);
        Assert.DoesNotContain(r.Messages, m => m.Text.StartsWith("Per-branch"));
    }

    [Fact]
    public void SharedWithoutValuesOrBoundsWarns()
    {
        var r = ColourScaleTree.Create(new() { CardId = Id });
        Assert.Empty(r.Legends);
        Assert.Equal(["Connect Values (or set Min and Max)."], Texts(r, ColourMessageLevel.Warning));
        var empty = ColourScaleTree.Create(Request([B<double?>("{0}")]));
        Assert.Equal(["{0}"], empty.ColourBranches.Select(b => b.Path));
        Assert.Equal(["Connect Values (or set Min and Max)."], Texts(empty, ColourMessageLevel.Warning));
        var bounded = ColourScaleTree.Create(new() { CardId = Id, Min = Flat<double?>(0), Max = Flat<double?>(5) });
        Assert.Equal((0d, 5d), (bounded.Legends.Single().Legend.Min, bounded.Legends.Single().Legend.Max));
        Assert.Empty(bounded.ColourBranches);
    }

    [Fact]
    public void PerBranchScopeComputesIndependentAutomaticBounds()
    {
        var r = ColourScaleTree.Create(Request() with { Scope = ColourScaleScope.PerBranch, RangeMode = ColourRangeMode.ExactData });
        Assert.True(r.IsPerBranch);
        Assert.Equal([(1d, 3d), (10d, 30d)], r.Legends.Select(l => (l.Legend.Min!.Value, l.Legend.Max!.Value)));
        Assert.Equal([CardIdentity.ForBranch(Id, "{0}"), CardIdentity.ForBranch(Id, "{1}")], r.Legends.Select(l => l.Legend.Id));
        Assert.Equal(["Legend {0}", "Legend {1}"], r.Legends.Select(l => l.Legend.Title));
        Assert.Equal(r.ColourBranches[0].Colours, r.ColourBranches[1].Colours);
        Assert.DoesNotContain(r.Messages, m => m.Text.StartsWith("Per-branch"));
    }

    [Fact]
    public void FlatMinMaxListMatchesBranchesByIndexAndSwitchesAuto()
    {
        var r = ColourScaleTree.Create(Request() with { Min = Flat<double?>(0, null), Max = Flat<double?>(5, 40), Title = Flat<string?>("Area") });
        Assert.True(r.IsPerBranch);
        Assert.Equal([0d, 10d], r.Legends.Select(l => l.Legend.Min!.Value));
        Assert.Equal([5d, 40d], r.Legends.Select(l => l.Legend.Max!.Value));
        Assert.Equal(["Area {0}", "Area {1}"], r.Legends.Select(l => l.Legend.Title));
        Assert.Contains("Per-branch scales (2 branches).", Texts(r, ColourMessageLevel.Remark));
        var mismatch = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with { Min = Flat<double?>(0, 1, 2) }));
        Assert.Contains("Min has 3 values but there are 2 branches", mismatch.Message);
    }

    [Fact]
    public void SingleValueBranchesBroadcast()
    {
        var r = ColourScaleTree.Create(Request() with { Min = [B<double?>("{5;5}", -10)], Unit = Flat<string?>("m") });
        Assert.False(r.IsPerBranch);
        Assert.Equal(-10, r.Legends.Single().Legend.Min);
        Assert.Equal("m", r.Legends.Single().Legend.Unit);
    }

    [Fact]
    public void TreeControlsMatchExactPathsSparselyOrByOrder()
    {
        var values = new[] { B<double?>("{0;0}", 1, 2), B<double?>("{0;1}", 3, 4), B<double?>("{0;2}", 5, 6) };
        var sparse = ColourScaleTree.Create(Request(values) with
        {
            Max = [B<double?>("{0;2}", 100), B<double?>("{0;0}", 50), B<double?>("{9}")],
            Title = [B<string?>("{0;0}", "Ground"), B<string?>("{0;1}", "First"), B<string?>("{0;2}")],
            RangeMode = ColourRangeMode.ExactData,
        });
        Assert.Equal([50d, 4d, 100d], sparse.Legends.Select(l => l.Legend.Max!.Value));
        Assert.Equal(["Ground", "First", "Legend {0;2}"], sparse.Legends.Select(l => l.Legend.Title));
        var ordered = ColourScaleTree.Create(Request(values) with
        {
            Max = [B<double?>("{1}", 10), B<double?>("{2}", 20), B<double?>("{3}", 30)],
        });
        Assert.Equal([10d, 20d, 30d], ordered.Legends.Select(l => l.Legend.Max!.Value));
        var unmatched = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request(values) with
            { Max = [B<double?>("{0;0}", 10), B<double?>("{4}", 20)] }));
        Assert.Contains("Max branch {4} matches no Values branch", unmatched.Message);
        var count = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request(values) with
            { Max = [B<double?>("{1}", 10), B<double?>("{2}", 20)] }));
        Assert.Contains("Max has 2 branches but there are 3 Values branches", count.Message);
        var crowded = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request(values) with
            { Mid = [B<double?>("{0;0}", 1, 2), B<double?>("{0;1}", 3)] }));
        Assert.Contains("Mid branch {0;0} has 2 values", crowded.Message);
    }

    [Fact]
    public void SharedScopeRejectsMultiValueControls()
    {
        var e = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with
            { Scope = ColourScaleScope.Shared, Title = Flat<string?>("A", "B") }));
        Assert.Contains("Title has several values", e.Message);
        Assert.Contains("Per branch or Auto", e.Message);
        var palette = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with
            { Scope = ColourScaleScope.Shared, Palette = Flat("Viridis", "Heat") }));
        Assert.Contains("Palette has several values", palette.Message);
        // Thresholds and grafted or multi-branch colour stops still flatten into the single scale.
        var shared = ColourScaleTree.Create(Request() with
        {
            Scope = ColourScaleScope.Shared,
            Palette = [B("{0}", "#000000"), B("{1}", "#FFFFFF")],
            Thresholds = [B("{0}", 25d), B("{1}", 5d)],
            ThresholdColours = Flat("#FF0000"),
            ThresholdColoursSupplied = true,
        });
        Assert.False(shared.IsPerBranch);
        var legend = shared.Legends.Single().Legend;
        Assert.Equal(2, legend.Thresholds!.Entries.Length);
        Assert.Equal("#000000", legend.Colors![0]);

        var multiColourShared = ColourScaleTree.Create(Request() with
        {
            Scope = ColourScaleScope.Shared,
            Palette = [B("{0}", "#000000", "#808080"), B("{1}", "#FFFFFF")],
        });
        Assert.False(multiColourShared.IsPerBranch);
        Assert.Equal(["#000000", "#808080", "#FFFFFF"], multiColourShared.Legends.Single().Legend.Colors);

        var namedTreeShared = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with
            { Scope = ColourScaleScope.Shared, Palette = [B("{0}", "Viridis"), B("{1}", "Heat")] }));
        Assert.Contains("Palette has several values", namedTreeShared.Message);
    }

    [Fact]
    public void PaletteBroadcastsCustomStopsAndGraftedSingleColours()
    {
        var stops = ColourScaleTree.Create(Request() with { Palette = Flat("#000000", "White") });
        Assert.False(stops.IsPerBranch);
        Assert.Equal(["#000000", "#FFFFFF"], [stops.Legends[0].Legend.Colors![0], stops.Legends[0].Legend.Colors![^1]]);
        var grafted = ColourScaleTree.Create(Request() with { Palette = [B("{0}", "#000000"), B("{1}", "255,255,255"), B<string>("{2}")] });
        Assert.False(grafted.IsPerBranch);
        Assert.Equal("#FFFFFF", grafted.Legends.Single().Legend.Colors![^1]);
        // Single-branch Values + multi-branch colour stops also flatten in Auto for backwards compatibility.
        var singleValuesMultiStops = ColourScaleTree.Create(Request([B<double?>("{0}", 1, 2, 3)]) with
            { Palette = [B("{0}", "#000000", "#808080"), B("{1}", "#FFFFFF")] });
        Assert.False(singleValuesMultiStops.IsPerBranch);
        Assert.Equal(["#000000", "#808080", "#FFFFFF"], singleValuesMultiStops.Legends.Single().Legend.Colors);
        // Grafted Red/Blue stays a 2-stop custom palette in Auto, Shared, and PerBranch.
        foreach (var mode in new[] { ColourScaleScope.Auto, ColourScaleScope.Shared, ColourScaleScope.PerBranch })
        {
            var redBlue = ColourScaleTree.Create(Request() with { Scope = mode, Palette = [B("{0}", "Red"), B("{1}", "Blue")] });
            Assert.Equal(mode == ColourScaleScope.PerBranch, redBlue.IsPerBranch);
            Assert.All(redBlue.Legends, l => Assert.Equal(["#FF0000", "#0000FF"], [l.Legend.Colors![0], l.Legend.Colors![^1]]));
        }
        // Names that are also CSS colours stay stops in Auto (flat or grafted) unless Scale scope is Per branch.
        var css = ColourScaleTree.Create(Request() with { Palette = Flat("Teal", "Blue") });
        Assert.False(css.IsPerBranch);
        Assert.Equal("#0000FF", css.Legends.Single().Legend.Colors![^1]);
        var graftedCssAuto = ColourScaleTree.Create(Request() with { Palette = [B("{0}", "Teal"), B("{1}", "Blue")] });
        Assert.False(graftedCssAuto.IsPerBranch);
        Assert.Equal(["#008080", "#0000FF"], [graftedCssAuto.Legends.Single().Legend.Colors![0], graftedCssAuto.Legends.Single().Legend.Colors![^1]]);
        var graftedCssPer = ColourScaleTree.Create(Request() with { Scope = ColourScaleScope.PerBranch, Palette = [B("{0}", "Teal"), B("{1}", "Blue")] });
        Assert.Equal("#C8EEE8", graftedCssPer.Legends[0].Legend.Colors![0]);
        Assert.Equal("#CFE8FE", graftedCssPer.Legends[1].Legend.Colors![0]);
    }

    [Fact]
    public void FlatPaletteNamesBecomeOnePalettePerBranch()
    {
        var r = ColourScaleTree.Create(Request() with { Palette = Flat("Viridis", "Heat reversed") });
        Assert.True(r.IsPerBranch);
        Assert.Equal("#440154", r.Legends[0].Legend.Colors![0]);
        Assert.Equal("#831826", r.Legends[1].Legend.Colors![0]);
        var css = ColourScaleTree.Create(Request() with { Palette = Flat("Teal", "Blue"), Scope = ColourScaleScope.PerBranch });
        Assert.Equal("#C8EEE8", css.Legends[0].Legend.Colors![0]);
        Assert.Equal("#CFE8FE", css.Legends[1].Legend.Colors![0]);
        Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with { Palette = Flat("Viridis", "Heat", "Magma") }));
    }

    [Fact]
    public void PaletteTreesGiveEachBranchItsOwnPalette()
    {
        var r = ColourScaleTree.Create(Request() with { Palette = [B("{0}", "#000000", "#FFFFFF"), B("{1}", "Blue", "Red")] });
        Assert.True(r.IsPerBranch);
        Assert.Equal(["#000000", "#FFFFFF"], [r.Legends[0].Legend.Colors![0], r.Legends[0].Legend.Colors![^1]]);
        Assert.Equal(["#0000FF", "#FF0000"], [r.Legends[1].Legend.Colors![0], r.Legends[1].Legend.Colors![^1]]);
        var names = ColourScaleTree.Create(Request() with { Palette = [B("{1}", "Viridis"), B<string>("{0}")] });
        Assert.Equal("#C8EEE8", names.Legends[0].Legend.Colors![0]);
        Assert.Equal("#440154", names.Legends[1].Legend.Colors![0]);
    }

    [Fact]
    public void ThresholdsBroadcastOrMatchPerBranch()
    {
        var broadcast = ColourScaleTree.Create(Request() with
        {
            Scope = ColourScaleScope.PerBranch,
            Thresholds = Flat(2d, 20d), ThresholdColours = Flat("#FF0000"), ThresholdColoursSupplied = true,
        });
        Assert.All(broadcast.Legends, l => Assert.Equal(2, l.Legend.Thresholds!.Entries.Length));
        var per = ColourScaleTree.Create(Request() with
        {
            Thresholds = [B("{0}", 2d), B("{1}", 15d, 25d)],
            ThresholdColours = [B("{0}", "#FF0000"), B("{1}", "#00FF00")], ThresholdColoursSupplied = true,
            ThresholdSides = Flat("Below"), ThresholdSidesSupplied = true,
        });
        Assert.True(per.IsPerBranch);
        Assert.Equal([2d], per.Legends[0].Legend.Thresholds!.Entries.Select(e => e.Value));
        Assert.Equal([25d, 15d], per.Legends[1].Legend.Thresholds!.Entries.Select(e => e.Value));
        Assert.All(per.Legends.SelectMany(l => l.Legend.Thresholds!.Entries), e => Assert.Equal(ThresholdSide.Below, e.Side));
        Assert.Equal("#00FF00", per.ColourBranches[1].Colours[0]);
        // A sparse threshold branch gets no thresholds and no "colours without thresholds" warning.
        var sparse = ColourScaleTree.Create(Request() with
        {
            Thresholds = [B("{1}", 15d), B<double>("{5}")],
            ThresholdColours = [B("{1}", "#00FF00")], ThresholdColoursSupplied = true,
        });
        Assert.Empty(sparse.Legends[0].Legend.Thresholds!.Entries);
        Assert.Empty(Texts(sparse, ColourMessageLevel.Warning));
    }

    [Fact]
    public void EmptyAndAllMissingBranches()
    {
        var values = new[] { B<double?>("{0}", 1, 2), B<double?>("{1}"), B<double?>("{2}", null, double.NaN) };
        var r = ColourScaleTree.Create(Request(values) with { Scope = ColourScaleScope.PerBranch });
        Assert.Equal(["{0}", "{1}", "{2}"], r.ColourBranches.Select(b => b.Path));
        Assert.Empty(r.ColourBranches[1].Colours);
        Assert.Equal([Palettes.Missing, Palettes.Missing], r.ColourBranches[2].Colours);
        Assert.Equal(["{0}"], r.Legends.Select(l => l.Path));
        Assert.Contains("Branch {1} is empty and has no Min/Max; omitted from Legend.", Texts(r, ColourMessageLevel.Remark));
        Assert.Contains("Branch {2} has no finite values and no Min/Max; shown in grey and omitted from Legend.", Texts(r, ColourMessageLevel.Warning));
        var bounded = ColourScaleTree.Create(Request(values) with { Scope = ColourScaleScope.PerBranch, Min = Flat<double?>(0), Max = Flat<double?>(10) });
        Assert.Equal(["{0}", "{1}", "{2}"], bounded.Legends.Select(l => l.Path));
        Assert.Empty(bounded.ColourBranches[1].Colours);
        Assert.Equal([Palettes.Missing, Palettes.Missing], bounded.ColourBranches[2].Colours);

        var allEmpty = ColourScaleTree.Create(Request([B<double?>("{0}"), B<double?>("{1}")]) with { Scope = ColourScaleScope.PerBranch });
        Assert.Empty(allEmpty.Legends);
        Assert.Contains("Connect Values (or set Min and Max).", Texts(allEmpty, ColourMessageLevel.Warning));
    }

    [Fact]
    public void UnwiredValuesMakeStandaloneLegendsFromMultiValueBounds()
    {
        var r = ColourScaleTree.Create(new() { CardId = Id, Min = Flat<double?>(0, 10, 0), Max = Flat<double?>(1, 20, null), Title = Flat<string?>("Heat") });
        Assert.True(r.IsPerBranch);
        Assert.Empty(r.ColourBranches);
        Assert.Equal(["{0}", "{1}"], r.Legends.Select(l => l.Path));
        Assert.Equal(["Heat {0}", "Heat {1}"], r.Legends.Select(l => l.Legend.Title));
        Assert.Contains("Branch {2} has no Min/Max pair; omitted from Legend.", Texts(r, ColourMessageLevel.Remark));
        var minOnly = ColourScaleTree.Create(new() { CardId = Id, Min = Flat<double?>(0, 10) });
        Assert.Empty(minOnly.Legends);
        Assert.Contains("Connect Values (or set Min and Max).", Texts(minOnly, ColourMessageLevel.Warning));
        Assert.Contains("Branch {0} has no Min/Max pair; omitted from Legend.", Texts(minOnly, ColourMessageLevel.Remark));
        var tree = ColourScaleTree.Create(new() { CardId = Id, Min = Flat<double?>(0), Max = [B<double?>("{4}", 5), B<double?>("{6}", 9)] });
        Assert.Equal(["{4}", "{6}"], tree.Legends.Select(l => l.Path));
        var titlesOnly = ColourScaleTree.Create(new() { CardId = Id, Title = Flat<string?>("A", "B") });
        Assert.Empty(titlesOnly.Legends);
        Assert.Equal(["Connect Values (or set Min and Max)."], Texts(titlesOnly, ColourMessageLevel.Warning));
        var single = ColourScaleTree.Create(new() { CardId = Id, Scope = ColourScaleScope.PerBranch, Min = Flat<double?>(0), Max = Flat<double?>(1) });
        Assert.Equal(Id, single.Legends.Single().Legend.Id);
    }

    [Fact]
    public void BranchDiagnosticsArePrefixed()
    {
        var r = ColourScaleTree.Create(Request(Two(10, null, 30)) with { Scope = ColourScaleScope.PerBranch });
        Assert.Contains("{1}: 1 missing value shown in grey (#B4B7BD).", Texts(r, ColourMessageLevel.Remark));
        var e = Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request() with { Min = Flat<double?>(0, 50), Max = Flat<double?>(5, 40) }));
        Assert.Equal("{1}: Min (50) must be less than Max (40).", e.Message);
        var one = ColourScaleTree.Create(Request([B<double?>("{3}", 1, null)]) with { Scope = ColourScaleScope.PerBranch, Title = Flat<string?>("Solo") });
        Assert.Equal("Solo", one.Legends.Single().Legend.Title);
        Assert.Equal(Id, one.Legends.Single().Legend.Id);
        Assert.Contains("1 missing value shown in grey (#B4B7BD).", Texts(one, ColourMessageLevel.Remark));
        var blankBroadcast = ColourScaleTree.Create(Request() with { Scope = ColourScaleScope.PerBranch, Title = Flat<string?>("") });
        Assert.Equal(["{0}", "{1}"], blankBroadcast.Legends.Select(l => l.Legend.Title));
        var explicitBlank = ColourScaleTree.Create(Request() with { Title = Flat<string?>("A", "") });
        Assert.Equal(["A", ""], explicitBlank.Legends.Select(l => l.Legend.Title));
        Assert.Throws<ArgumentException>(() => ColourScaleTree.Create(Request([B<double?>("{3}", 5, 6)]) with
            { Scope = ColourScaleScope.PerBranch, Min = Flat<double?>(9), Max = Flat<double?>(1) }));
    }

    [Fact]
    public void PerBranchSlotsAndColoursFollowTheirBranch()
    {
        var r = ColourScaleTree.Create(Request() with
        {
            Slot = Flat<Slot?>(Slot.Br, null), Above = Flat<string?>(null, "#FF00FF"), Max = Flat<double?>(2, 25),
        });
        Assert.Equal([Slot.Br, (Slot?)null], r.Legends.Select(l => l.Legend.WiredSlot));
        Assert.Equal("#FF00FF", r.ColourBranches[1].Colours[2]);
        Assert.Null(r.Legends[0].Legend.AboveColor);
        Assert.Equal(Slot.Br, SlotLayout.ResolveAll(r.Legends.Select(l => l.Legend).ToArray())[0]);
    }
}
