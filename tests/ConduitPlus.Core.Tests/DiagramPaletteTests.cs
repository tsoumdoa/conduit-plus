using System.Text.Json;
using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class DiagramPaletteTests
{
    private static IEnumerable<ColourPalette> CategoricalPalettes => Palettes.All.Where(p => p.Kind == PaletteKind.Categorical);

    private static readonly Dictionary<string, int> LeadBase = new()
    {
        ["Programme"] = 12, ["Primary"] = 10, ["Pop"] = 11, ["Pastel"] = 10, ["Earth"] = 12, ["Accent"] = 8, ["Cool"] = 9,
    };

    [Fact]
    public void CuratedLeadBasesAreApprovedPrefixesCategoricalAndRegisteredAfterStatus()
    {
        var snapshot = JsonSerializer.Deserialize<Dictionary<string, string[]>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "diagram-palettes", "palettes.json")))!;
        Assert.Equal(snapshot.Keys, Palettes.Styles.Select(p => p.Name));
        Assert.Equal(Palettes.Styles, Palettes.All.Skip(7).Take(Palettes.Styles.Length));
        Assert.Equal("Status", Palettes.All[6].Name);
        Assert.Equal(Palettes.All.Length, Palettes.All.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(8, Palettes.All[0].Colours.Length);
        foreach (var p in Palettes.Styles)
        {
            Assert.Equal(PaletteKind.Categorical, p.Kind);
            // The approved lead order is kept; the old fixed extensions are now generated in OKLCH.
            Assert.Equal(snapshot[p.Name].Take(LeadBase[p.Name]), p.Colours);
            Assert.Equal(p.Colours.Length, p.Colours.Distinct().Count());
            Assert.Equal(p.Colours, DiagramPalette.Create(p.Name.ToLowerInvariant(), p.Colours.Length).Colours);
            Assert.Equal(p.Colours, p.Take(p.Colours.Length));
        }
    }

    [Fact]
    public void EveryPrefixIsStableAndDeterministicPastTheCuratedBase()
    {
        foreach (var p in Palettes.Styles.Append(Palettes.All[0]))
        for (var n = 1; n <= p.Colours.Length * 3; n++)
        {
            Assert.Equal(p.Take(n), p.Take(n));
            Assert.Equal(p.Take(n), p.Take(n + 1).Take(n));
            Assert.Equal(n, p.Take(n).Distinct().Count());
            Assert.Equal(DiagramPalette.Create(p.Name, n).Colours, DiagramPalette.Create(p.Name, n).Colours);
            for (var k = 0; k + n <= p.Colours.Length * 3; k++)
                Assert.Equal(p.Take(n, k), p.Take(n + k).Skip(k));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(25)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void ShiftSlicesOrWrapsWithoutDuplicatesOrOverflow(int shift)
    {
        foreach (var p in Palettes.Styles)
        {
            foreach (var count in new[] { p.Colours.Length, 40 })
            {
                var colours = p.Take(count, shift);
                Assert.Equal(count, colours.Distinct().Count());
                if (shift >= 0 && (long)shift + count <= 256)
                    Assert.Equal(p.Take(shift + count).Skip(shift), colours);
                else
                {
                    // Outside 0–256 the first max(curated, Count) colours rotate.
                    var span = p.Take(count);
                    for (var i = 0; i < count; i++)
                        Assert.Equal(span[(int)((((long)shift + i) % count + count) % count)], colours[i]);
                }
            }
        }
    }

    [Fact]
    public void LongRunsNeverRepeatAndOnlyRemarkPastTwentyFour()
    {
        foreach (var p in Palettes.Styles.Append(Palettes.All[0]))
        {
            Assert.Empty(DiagramPalette.Create(p.Name, p.Colours.Length, -7).Messages);
            var result = DiagramPalette.Create(p.Name, p.Colours.Length + 5, 3);
            Assert.Equal(result.Colours.Length, result.Colours.Distinct().Count());
            Assert.Empty(result.Messages);
            Assert.Empty(DiagramPalette.Create(p.Name, 24).Messages);
            var long_ = DiagramPalette.Create(p.Name, 25);
            Assert.Equal(25, long_.Colours.Distinct().Count());
            var remark = Assert.Single(long_.Messages);
            Assert.Equal(ColourMessageLevel.Remark, remark.Level);
            Assert.Equal("25 colours: colours beyond 24 are harder to distinguish at a glance.", remark.Text);
        }
        var spread = DiagramPalette.Create("Pastel", 20, orderMode: PaletteOrderMode.Spread);
        Assert.Equal(Palettes.Styles[3].Take(20, mode: PaletteOrderMode.Spread), spread.Colours);
        Assert.Empty(spread.Messages);
        foreach (var p in CategoricalPalettes)
        {
            var wrappedSpread = p.Take(20, 237, PaletteOrderMode.Spread);
            var baseSpread = p.Take(20, mode: PaletteOrderMode.Spread);
            Assert.Equal(20, wrappedSpread.Distinct().Count());
            Assert.Equal(Enumerable.Range(0, 20).Select(i => baseSpread[(237 + i) % 20]), wrappedSpread);
        }
    }

    [Fact]
    public void CustomSeedColoursAndNamedListsResolveLikeTheStyleInput()
    {
        Assert.Equal(DiagramPalette.Create("Pastel", 3).Colours, DiagramPalette.CreateFromPalette(["Pastel"], 3).Colours);
        Assert.Equal(DiagramPalette.Create("Programme", 3).Colours, DiagramPalette.CreateFromPalette(Array.Empty<string>(), 3).Colours);
        Assert.Equal(DiagramPalette.Create("Programme", 3).Colours, DiagramPalette.CreateFromPalette(null, 3).Colours);
        var reversed = DiagramPalette.CreateFromPalette(["Earth reversed"], 3).Colours;
        Assert.Equal(Palettes.Styles[4].Colours.Reverse().Take(3), reversed);
        var custom = DiagramPalette.CreateFromPalette(["#112233", "#445566"], 5);
        Assert.Equal(["#112233", "#445566"], custom.Colours.Take(2));
        Assert.Equal(5, custom.Colours.Distinct().Count());
        Assert.Equal("Custom palette has 2 colours; 3 more generated to match.", Assert.Single(custom.Messages).Text);
        Assert.Empty(DiagramPalette.CreateFromPalette(["#112233", "#445566", "#778899"], 3).Messages);
        Assert.Equal(["#445566", "#112233"], DiagramPalette.CreateFromPalette(["#112233", "#445566"], 2, -1).Colours);
        var unknown = DiagramPalette.CreateFromPalette(["Nope"], 3);
        Assert.Equal(Palettes.Styles[0].Take(3), unknown.Colours);
        Assert.Equal("Unknown style 'Nope'; using Programme. Right-click Style for the list.", Assert.Single(unknown.Messages).Text);
        Assert.Throws<ArgumentException>(() => DiagramPalette.CreateFromPalette(["#112233"], 3));
        Assert.Throws<ArgumentException>(() => DiagramPalette.CreateFromPalette(["#112233"], 0));
        Assert.Throws<ArgumentException>(() => DiagramPalette.Create("#112233", 0));
        Assert.Throws<ArgumentException>(() => DiagramPalette.CreateFromPalette(["#112233", "oops"], 3));
        Assert.Contains("Style takes one palette name, or 2–256 seed colours",
            Assert.Throws<ArgumentException>(() => DiagramPalette.CreateFromPalette(["Programme", "Pop"], 8)).Message);
        Assert.Contains("Style takes one palette name, or 2–256 seed colours",
            Assert.Throws<ArgumentException>(() => DiagramPalette.CreateFromPalette(["Programme", "Pop"], 0)).Message);
    }

    [Fact]
    public void DefaultsUnknownStyleInvalidCountAndOrderedSampling()
    {
        Assert.Equal(Palettes.Styles[0].Take(8), DiagramPalette.Create(null, 8).Colours);
        var unknown = DiagramPalette.Create("Bold", 8);
        Assert.Equal(Palettes.Styles[0].Take(8), unknown.Colours);
        Assert.Equal("Unknown style 'Bold'; using Programme. Right-click Style for the list.", Assert.Single(unknown.Messages).Text);
        foreach (var p in Palettes.All.Where(p => p.Kind != PaletteKind.Categorical))
        {
            Assert.Equal(p.Take(5), p.Take(5, int.MinValue));
            Assert.Equal(p.ColourAt(.5), Assert.Single(p.Take(1)));
            Assert.Equal(Enumerable.Range(0, 5).Select(i => p.ColourAt(i / 4d)), p.Take(5));
        }
        Assert.Equal("Blue is a scale: sampled evenly; Shift is ignored.", Assert.Single(DiagramPalette.Create("Blue", 5, 3).Messages).Text);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(257)]
    [InlineData(int.MaxValue)]
    public void CountIsValidatedBeforeAllocation(int count)
    {
        Assert.Equal("Count must be 0–256.", Assert.Throws<ArgumentException>(() => DiagramPalette.Create("Programme", count)).Message);
        foreach (var p in Palettes.All)
            Assert.Equal("Count must be 0–256.", Assert.Throws<ArgumentException>(() => p.Take(count)).Message);
    }

    [Fact]
    public void ZeroIsEmptyWithoutMessagesAndMaximumCountSamplesOrStaysDistinct()
    {
        foreach (var p in Palettes.All)
        {
            Assert.Empty(p.Take(0));
            var empty = DiagramPalette.Create(p.Name, 0);
            Assert.Empty(empty.Colours); Assert.Empty(empty.Messages);
            var maximum = p.Take(256, int.MaxValue);
            Assert.Equal(256, maximum.Length);
            Assert.Equal(maximum, DiagramPalette.Create(p.Name, 256, int.MaxValue).Colours);
            if (p.Kind == PaletteKind.Categorical)
            {
                Assert.Equal(256, maximum.Distinct().Count());
                Assert.Equal(p.Take(256)[255], maximum[0]);
                Assert.Equal(p.Take(255), maximum[1..]);
            }
            else { Assert.Equal(p.Colours[0], maximum[0]); Assert.Equal(p.Colours[^1], maximum[^1]); }
        }
        Assert.Empty(DiagramPalette.Create("unknown", 0).Messages);
    }

    [Fact]
    public void CategoriesPastTwentyFourRemarkInsteadOfRepeating()
    {
        foreach (var p in Palettes.Styles)
        {
            var names = Enumerable.Range(1, 25).Select(i => $"C{i}").ToArray();
            var result = ColourCategories.Create(names, palette: [p.Name]);
            Assert.Equal(25, result.CategoryColours.Distinct().Count());
            var message = Assert.Single(result.Messages);
            Assert.Equal(ColourMessageLevel.Remark, message.Level);
            Assert.Equal("25 categories: colours beyond 24 are harder to distinguish at a glance.", message.Text);
        }
    }

    [Fact]
    public void EveryStyleColourIsDistinctFromNoDataGrey()
    {
        foreach (var p in Palettes.Styles)
        foreach (var colour in p.Colours)
            Assert.True(MinimumDistance([colour, Palettes.Missing]) >= 5, $"{p.Name} {colour} is too close to No data");
    }

    [Fact]
    public void ProgrammeIsTheCategoriesDefaultAndSupportsTwentyItemLegendRows()
    {
        var names = Enumerable.Range(1, 20).Select(i => $"Use {i}").ToArray();
        var result = ColourCategories.Create(names, palette: ["Programme"]);
        Assert.Equal(20, result.Colours.Distinct().Count());
        Assert.Empty(result.Messages); Assert.Empty(result.Legend.ValueLabels);
        Assert.Equal(result.Colours, result.Legend.Colors);
        Assert.Empty(ColourCategories.Create(names, names, ["Programme"]).Legend.ValueLabels);
        var nine = ColourCategories.Create(names.Take(9).ToArray());
        Assert.Equal(Palettes.Styles[0].Take(9), nine.Colours);
        Assert.Empty(nine.Messages);
        Assert.Equal(["2", "1"], ColourCategories.Create(["A", "A", "B"]).Legend.ValueLabels);
        Assert.Empty(ColourCategories.Create(["A", "A", "B"], ["a", "a", "b"]).Legend.ValueLabels);
        Assert.Equal(["1", "0"], ColourCategories.Create(["A", "A"], ["a", "a"], order: ["A", "B"]).Legend.ValueLabels);
        Assert.Equal(["1", "0"], ColourCategories.Create(["A"], order: ["A", "B"]).Legend.ValueLabels);
        Assert.Empty(ColourCategories.Create(["A", "A"], showCounts: false).Legend.ValueLabels);
    }

    [Theory]
    [InlineData("Programme", 12, 13.3, 9.8, 6.0)]
    [InlineData("Primary", 10, 17.8, 12.0, 6.4)]
    [InlineData("Pop", 11, 18.3, 7.8, 5.0)]
    [InlineData("Pastel", 10, 7.5, 5.9, 5.1)]
    [InlineData("Earth", 12, 11.2, 5.7, 5.7)]
    [InlineData("Accent", 8, 11.6, 7.9, 5.5)]
    [InlineData("Cool", 9, 11.8, 9.7, 5.1)]
    public void PerceptualDistinctnessMatchesTheApprovedReport(string name, int baseCount, double six, double basis, double all)
    {
        var p = Palettes.Styles.Single(p => p.Name == name);
        Assert.InRange(MinimumDistance(p.Take(6)), six - .051, six + .051);
        Assert.InRange(MinimumDistance(p.Take(baseCount)), basis - .051, basis + .051);
        Assert.Equal(baseCount, p.Colours.Length);
        Assert.True(MinimumDistance(p.Take(6)) >= (name == "Pastel" ? 7 : 11));
        Assert.True(MinimumDistance(p.Take(baseCount)) >= 5.5);
        // The generated extension to 24 is at least as tell-apart as the old fixed 16/24-colour tables.
        Assert.True(MinimumDistance(p.Take(24)) >= all - .051, $"{name}: {MinimumDistance(p.Take(24)):F2}");
    }

    // Independent OKLab reference (not OkColor) so the runtime maths is checked against the report.
    private static double MinimumDistance(string[] colours)
    {
        static (double L, double A, double B) Lab(string hex)
        {
            static double Linear(byte c) => c / 255d <= .04045 ? c / 255d / 12.92 : Math.Pow((c / 255d + .055) / 1.055, 2.4);
            var c = ColorRgba.Parse(hex); var r = Linear(c.R); var g = Linear(c.G); var b = Linear(c.B);
            var l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
            var m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
            var s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
            return (.2104542553 * l + .7936177850 * m - .0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
                .0259040371 * l + .7827717662 * m - .8086757660 * s);
        }
        var lab = colours.Select(Lab).ToArray(); var minimum = double.MaxValue;
        for (var i = 0; i < lab.Length; i++)
        for (var j = 0; j < i; j++)
            minimum = Math.Min(minimum, 100 * Math.Sqrt(Math.Pow(lab[i].L - lab[j].L, 2) + Math.Pow(lab[i].A - lab[j].A, 2) + Math.Pow(lab[i].B - lab[j].B, 2)));
        return minimum;
    }
}
