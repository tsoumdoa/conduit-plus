using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class PaletteGeneratorTests
{
    private static IEnumerable<ColourPalette> CategoricalPalettes => Palettes.All.Where(p => p.Kind == PaletteKind.Categorical);
    private static readonly OkLab Missing = OkColor.ToOkLab(Palettes.Missing);

    internal static double MinimumDistance(IReadOnlyList<string> colours)
    {
        var lab = colours.Select(OkColor.ToOkLab).ToArray(); var minimum = double.MaxValue;
        for (var i = 0; i < lab.Length; i++)
        for (var j = 0; j < i; j++)
            minimum = Math.Min(minimum, OkColor.Distance(lab[i], lab[j]));
        return minimum;
    }

    [Fact]
    public void ProgrammeStaysTellApartWhenItGrows()
    {
        var programme = Palettes.Styles[0];
        Assert.True(MinimumDistance(programme.Take(8)) >= 10.0);
        Assert.True(MinimumDistance(programme.Take(36)) >= 7.0);
        Assert.True(MinimumDistance(programme.Take(36, mode: PaletteOrderMode.Spread)) >= 7.0);
    }

    [Fact]
    public void EveryCategoricalPaletteGivesTwoHundredFiftySixDistinctColoursAwayFromNoData()
    {
        foreach (var p in CategoricalPalettes)
        foreach (var mode in new[] { PaletteOrderMode.Stable, PaletteOrderMode.Spread })
        {
            var colours = p.Take(256, mode: mode);
            Assert.Equal(256, colours.Distinct(StringComparer.Ordinal).Count());
            Assert.All(colours, c => Assert.Matches("^#[0-9A-F]{6}$", c));
            Assert.All(colours.Skip(p.Colours.Length), c => Assert.True(OkColor.Distance(OkColor.ToOkLab(c), Missing) >= PaletteGenerator.MissingGuard, $"{p.Name} {c}"));
            Assert.Equal(p.Colours.Take(mode == PaletteOrderMode.Stable ? p.Colours.Length : 2), colours.Take(mode == PaletteOrderMode.Stable ? p.Colours.Length : 2));
        }
    }

    [Fact]
    public void StableSequencesArePrefixStableAndShiftIsASlice()
    {
        foreach (var p in CategoricalPalettes)
        {
            var full = p.Take(256);
            for (var n = 1; n <= 256; n++) Assert.Equal(full[..n], p.Take(n));
            for (var n = 1; n <= 256; n += 5)
            for (var k = 0; n + k <= 256; k += 3)
                Assert.Equal(p.Take(n + k).Skip(k), p.Take(n, k));
        }
        var programme = Palettes.Styles[0];
        for (var n = 1; n <= 256; n++)
        for (var k = 0; n + k <= 256; k++)
            Assert.Equal(programme.Take(n + k)[k..], programme.Take(n, k));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-300)]
    [InlineData(250)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void ShiftsOutsideTheSequenceWrapWithoutDuplicatesOrOverflow(int shift)
    {
        foreach (var p in CategoricalPalettes)
        foreach (var count in new[] { 1, 3, p.Colours.Length, 20, 255, 256 })
        {
            var colours = p.Take(count, shift);
            Assert.Equal(count, colours.Length);
            Assert.Equal(count, colours.Distinct().Count());
            if (shift >= 0 && (long)shift + count <= 256) { Assert.Equal(p.Take(count + shift)[shift..], colours); continue; }
            var span = Math.Max(p.Colours.Length, count);
            var sequence = p.Take(span);
            var start = (int)(((long)shift % span + span) % span);
            Assert.Equal(Enumerable.Range(0, count).Select(i => sequence[(start + i) % span]), colours);
        }
    }

    [Fact]
    public void SpreadKeepsCuratedPrefixThenRebalancesFromTheFirstTwoLeadColours()
    {
        foreach (var p in Palettes.Styles)
        {
            for (var n = 1; n <= p.Colours.Length; n++) Assert.Equal(p.Take(n), p.Take(n, mode: PaletteOrderMode.Spread));
            var spread = p.Take(30, mode: PaletteOrderMode.Spread);
            Assert.Equal(p.Colours.Take(2), spread.Take(2));
            Assert.Equal(spread, p.Take(30, mode: PaletteOrderMode.Spread));
            Assert.Equal(30, spread.Distinct().Count());
        }
        var programme = Palettes.Styles[0];
        // Just past the curated base, rebalancing beats appending to it (Programme N=16: about 11.7 vs 9.8).
        Assert.True(MinimumDistance(programme.Take(16, mode: PaletteOrderMode.Spread)) > MinimumDistance(programme.Take(16)) + 1);
    }

    [Fact]
    public void GeneratedColoursStayInsideEachStylesEnvelope()
    {
        foreach (var p in Palettes.Styles.Append(Palettes.All[0]))
        {
            var profile = PaletteGenerator.ProfileFor(p.Name)!;
            foreach (var colour in p.Take(256).Skip(p.Colours.Length))
            {
                var lch = OkColor.ToOklch(ColorRgba.Parse(colour));
                Assert.InRange(lch.L, profile.MinL - .01, profile.MaxL + .01);
                Assert.True(lch.C <= profile.MaxC + .01, $"{p.Name} {colour} C {lch.C}");
                if (profile.HueArcs is { } arcs && lch.C >= .02)
                    Assert.True(arcs.Any(a => lch.H >= a.Start - 4 && lch.H <= a.End + 4), $"{p.Name} {colour} H {lch.H}");
                if (!profile.IncludeGreyRamp) Assert.True(lch.C >= profile.MinActualC - .01, $"{p.Name} {colour} C {lch.C}");
            }
        }
    }

    [Fact]
    public void AccentGrowsOnlyWithGreysAndReds()
    {
        var generated = Palettes.Styles.Single(p => p.Name == "Accent").Take(64).Skip(8).Select(c => OkColor.ToOklch(ColorRgba.Parse(c))).ToArray();
        Assert.Contains(generated, c => c.C < .005);
        Assert.Contains(generated, c => c.C > .08);
        Assert.All(generated, c => Assert.True(c.C < .02 || c.H is >= 10 and <= 42, $"C {c.C} H {c.H}"));
    }

    [Fact]
    public void ProfilesMatchTheStyleTable()
    {
        Assert.Equal(new StyleProfile(.44, .83, .06, .125, .72, .045, null, .4), PaletteGenerator.ProfileFor("programme"));
        Assert.Same(PaletteGenerator.Earth, PaletteGenerator.ProfileFor("Earth reversed"));
        Assert.Equal(1.5, PaletteGenerator.ProfileFor("Categorical")!.CvdWeight);
        Assert.True(PaletteGenerator.Accent.IncludeGreyRamp);
        Assert.Null(PaletteGenerator.ProfileFor("Custom"));
        foreach (var p in CategoricalPalettes) Assert.NotNull(PaletteGenerator.ProfileFor(p.Name));
    }

    [Fact]
    public void AutoProfileFollowsCustomSeeds()
    {
        var muted = PaletteGenerator.AutoProfile(["#6B8E9F", "#A3B18A", "#C9A66B", "#8C6A5D"]);
        var lch = new[] { "#6B8E9F", "#A3B18A", "#C9A66B", "#8C6A5D" }.Select(h => OkColor.ToOklch(ColorRgba.Parse(h))).ToArray();
        Assert.Equal(Math.Max(.38, lch.Min(c => c.L) - .1), muted.MinL, 9);
        Assert.Equal(Math.Min(.86, lch.Max(c => c.L) + .1), muted.MaxL, 9);
        Assert.InRange(muted.MaxC, .08, .14);
        Assert.True(muted.MinC >= .04 && muted.MinC < muted.MaxC);
        Assert.Equal(.72, muted.RelativeGamutCap);
        var vivid = PaletteGenerator.AutoProfile(["#FF0000", "#00C000", "#0040FF", "#FF00FF"]);
        Assert.True(vivid.MaxC > .14 && vivid.MaxC <= .24);
        var dark = PaletteGenerator.AutoProfile(["#111111", "#202020"]);
        Assert.True(dark.MaxL > dark.MinL);
        var duplicate = PaletteGenerator.AutoProfile(["#557799", "#557799"]);
        Assert.True(duplicate.MaxL > duplicate.MinL && duplicate.MaxC > duplicate.MinC);
        var singleHue = PaletteGenerator.AutoProfile(["#B04030", "#D06050"]);
        Assert.InRange(singleHue.MinL, .38, .86);
        Assert.True(singleHue.MaxL - singleHue.MinL >= .12);
        var light = PaletteGenerator.AutoProfile(["#FAFAFA", "#FFFFFF"]);
        Assert.Equal(.86, light.MaxL, 9);
        Assert.True(light.MinL <= light.MaxL - .12 + 1e-9);
    }

    [Fact]
    public void CustomPalettesExtendFromTheirSeedsDeterministicallyAcrossThreads()
    {
        var seeds = new[] { "#6B8E9F", "#A3B18A", "#C9A66B" };
        var custom = Palettes.Resolve(seeds, "Programme", []);
        var expected = custom.Take(40);
        Assert.Equal(seeds, expected.Take(3));
        Assert.Equal(40, expected.Distinct().Count());
        Assert.Equal(expected[..25], PaletteGenerator.Generate(seeds, PaletteGenerator.AutoProfile(seeds), 25));
        var results = new string[16][];
        Parallel.For(0, results.Length, i => results[i] = Palettes.Resolve(seeds, "Programme", []).Take(40));
        Assert.All(results, r => Assert.Equal(expected, r));
        Assert.All(Enumerable.Range(0, 8).AsParallel().Select(_ => Palettes.Styles[3].Take(100)), r => Assert.Equal(Palettes.Styles[3].Take(100), r));
    }

    [Fact]
    public void NarrowEnvelopesFallBackRatherThanRepeat()
    {
        var narrow = new StyleProfile(.6, .61, 0, .01, 1, 0, [(40, 41)], 0);
        var colours = PaletteGenerator.Generate(["#808080", "#000000"], narrow, 256);
        Assert.Equal(256, colours.Distinct().Count());
        Assert.Equal(["#808080", "#000000"], colours.Take(2));
    }

    [Fact]
    public void ColourCategoriesAssignModes()
    {
        string[] items = ["pear", "Apple", "fig", "apple", "", "Banana", "pear"];
        var first = ColourCategories.Create(items);
        Assert.Equal(["pear", "Apple", "fig", "apple", "Banana", "No data"], first.Categories);
        Assert.Equal(Palettes.Styles[0].Take(5).Append(Palettes.Missing), first.CategoryColours);

        var alphabetical = ColourCategories.Create(items, assignMode: CategoryAssignMode.Alphabetical);
        Assert.Equal(["Apple", "apple", "Banana", "fig", "pear", "No data"], alphabetical.Categories);
        Assert.Equal(Palettes.Styles[0].Take(5).Append(Palettes.Missing), alphabetical.CategoryColours);
        var natural = ColourCategories.Create(["Level 10", "Level 2", "Level 1", "Level 20"], assignMode: CategoryAssignMode.Alphabetical);
        Assert.Equal(["Level 1", "Level 2", "Level 10", "Level 20"], natural.Categories);
        // Wired Order always wins.
        Assert.Equal(["fig", "pear", "Apple", "apple", "Banana", "No data"],
            ColourCategories.Create(items, order: ["fig", "pear"], assignMode: CategoryAssignMode.Alphabetical).Categories);

        var names = Enumerable.Range(0, 20).Select(i => $"Use {i}").ToArray();
        var hashed = ColourCategories.Create(names, assignMode: CategoryAssignMode.StableHash);
        Assert.Equal(names, hashed.Categories);
        Assert.Equal(20, hashed.CategoryColours.Distinct().Count());
        var pool = Palettes.Styles[0].Take(ColourPalette.MaximumCount);
        Assert.All(hashed.CategoryColours, c => Assert.Contains(c, pool));
        // Filtering across the 12-category boundary still keeps surviving categories' colours.
        var before = hashed.Categories.Zip(hashed.CategoryColours).ToDictionary(x => x.First, x => x.Second);
        foreach (var keepCount in new[] { 10, 5 })
        {
            var filtered = ColourCategories.Create(names.Where((_, i) => i % (20 / keepCount) == 0).ToArray(), assignMode: CategoryAssignMode.StableHash);
            var kept = filtered.Categories.Zip(filtered.CategoryColours).Count(x => before[x.First] == x.Second);
            Assert.True(kept >= filtered.Categories.Length - 1, $"{kept} of {filtered.Categories.Length} kept");
            Assert.Equal(filtered.Categories.Length, filtered.CategoryColours.Distinct().Count());
        }
        // Same names in any data order hash to the same colours.
        var shuffled = ColourCategories.Create(names.AsEnumerable().Reverse().ToArray(), assignMode: CategoryAssignMode.StableHash);
        Assert.Equal(before, shuffled.Categories.Zip(shuffled.CategoryColours).ToDictionary(x => x.First, x => x.Second));
        var customHashed = ColourCategories.Create(["Alpha", "Beta", "Gamma"], palette: ["#112233", "#445566"], assignMode: CategoryAssignMode.StableHash);
        Assert.Equal(3, customHashed.CategoryColours.Distinct().Count());
        Assert.Contains(customHashed.Messages, m => m.Level == ColourMessageLevel.Remark && m.Text.StartsWith("Custom palette has 2 colours;", StringComparison.Ordinal));
        Assert.Equal(1u * 2166136261u, ColourCategories.Fnv1a(""));
        Assert.Equal(0xE40C292Cu, ColourCategories.Fnv1a("a"));
    }

    [Fact]
    public void DuplicateSeedsStillProduceDistinctStableColours()
    {
        var pair = Palettes.Resolve(["#FF0000", "#FF0000"], "Programme", []);
        Assert.Equal(2, pair.Take(2).Distinct().Count());
        Assert.Equal("#FF0000", pair.Take(2)[0]);
        Assert.Equal(5, pair.Take(5).Distinct().Count());
        var triple = Palettes.Resolve(["#FF0000", "#FF0000", "#0000FF"], "Programme", []);
        var three = triple.Take(3);
        Assert.Equal(3, three.Distinct().Count());
        Assert.Equal(["#FF0000", "#0000FF"], three.Take(2));
    }

    [Fact]
    public void GeneratedSequencesMatchGoldenHexSnapshots()
    {
        var programme = Palettes.Styles[0];
        string[] programmeStable40 =
        [
            "#F5C63C", "#3D7FC4", "#E2553F", "#6DB36A", "#8750A8", "#F0903A", "#2E4A75", "#8A929B", "#45B6C8", "#E98AB2",
            "#A9C43E", "#A9714A", "#8A2F34", "#306C3C", "#BFC2F0", "#6FDEB8", "#9D99E6", "#508E58", "#EDB5A6", "#AB5476",
            "#357082", "#B873B3", "#805A2D", "#773C6F", "#AE954A", "#CC8578", "#B4BD8D", "#79719B", "#3D5EA3", "#69D4EA",
            "#428B8F", "#4D9ACE", "#F0AADA", "#50A794", "#2B5E5C", "#7C5872", "#A14A45", "#7B7537", "#D199E2", "#EEAF69"
        ];
        string[] programmeSpread40 =
        [
            "#F5C63C", "#3D7FC4", "#8A2F34", "#EC9EDD", "#988B43", "#6EDBD1", "#2E683C", "#AA5D90", "#57478D", "#E2553F",
            "#5DAFE7", "#EB9773", "#56B396", "#9A5E3D", "#AE86CB", "#448979", "#A9BA60", "#31697E", "#B1C2EF", "#BA8288",
            "#7C5872", "#684E25", "#7762AE", "#657935", "#F0B1B2", "#4C9BAC", "#E188AA", "#B3D09A", "#C29B4F", "#BA714B",
            "#AAA4E9", "#6D91D6", "#75BFC8", "#803864", "#757BA3", "#4EA266", "#2E4A75", "#CAB485", "#9571C0", "#2B599F"
        ];
        string[] earthStable20 =
        [
            "#B85C38", "#D2A24C", "#8A9A6B", "#5E7480", "#D8C3A5", "#4E342A", "#8C3B2A", "#3F5E5A", "#86A3B8", "#C99A8E",
            "#5F6B3A", "#A39E93", "#76D4E7", "#224266", "#8AC795", "#264A20", "#9E7A75", "#5B8CBE", "#8C5D58", "#54895B"
        ];
        string[] accentStable20 =
        [
            "#E8372C", "#111111", "#8C8C8C", "#D2D2D2", "#4A4A4A", "#F3A59E", "#ECECEC", "#6B6B6B", "#9D293B", "#540E0B",
            "#D67979", "#B0594A", "#292929", "#6F2A30", "#B2A5A2", "#7B4B40", "#340603", "#4C2F29", "#AA7574", "#F48669"
        ];
        Assert.Equal(programmeStable40, programme.Take(40));
        Assert.Equal(programmeSpread40, programme.Take(40, mode: PaletteOrderMode.Spread));
        Assert.Equal(earthStable20, Palettes.Styles[4].Take(20));
        Assert.Equal(accentStable20, Palettes.Styles[5].Take(20));
    }

    [Fact]
    public void ColourCategoriesNeverRepeatAndOnlyRemarkWhenExtending()
    {
        var names = Enumerable.Range(1, 30).Select(i => $"C{i}").ToArray();
        foreach (var p in Palettes.Styles.Append(Palettes.All[0]))
        {
            var result = ColourCategories.Create(names, palette: [p.Name]);
            Assert.Equal(30, result.CategoryColours.Distinct().Count());
            var message = Assert.Single(result.Messages);
            Assert.Equal(ColourMessageLevel.Remark, message.Level);
            Assert.Equal("30 categories: colours beyond 24 are harder to distinguish at a glance.", message.Text);
            Assert.Empty(ColourCategories.Create(names.Take(24).ToArray(), palette: [p.Name]).Messages);
        }
        var custom = ColourCategories.Create(names.Take(5).ToArray(), palette: ["#112233", "#445566", "#778899"]);
        Assert.Equal(5, custom.CategoryColours.Distinct().Count());
        Assert.Equal(["#112233", "#445566", "#778899"], custom.CategoryColours.Take(3));
        Assert.Equal("Custom palette has 3 colours; 2 more generated to match.", Assert.Single(custom.Messages).Text);
        var many = ColourCategories.Create(Enumerable.Range(0, 300).Select(i => $"N{i}").ToArray());
        Assert.Equal(256, many.CategoryColours.Distinct().Count());
        Assert.Equal(ColourMessageLevel.Warning, Assert.Single(many.Messages).Level);
    }
}
