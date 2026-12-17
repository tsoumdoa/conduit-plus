using Grasshopper.Kernel;

namespace ConduitPlus.Grasshopper;

internal static class CompactPortNames
{
    internal static void Upgrade(GH_Component component)
    {
        foreach (var parameter in component.Params.Input)
        {
            var nickname = (component, parameter.Name, parameter.NickName) switch
            {
                (BarComponent or LineComponent, "Threshold", "Th") => "H",
                (BarComponent, "Good when", "Gw") => "G",
                (BarComponent or DistributionComponent, "Scale", "Sc") => "R",
                (LegendComponent or ColourScaleComponent, "Min", "Mn") => "I",
                (LegendComponent or ColourScaleComponent, "Max", "Mx") => "X",
                (TableComponent, "Columns", "Co") => "O",
                (OverlayComponent, "Labels", "Lb") => "B",
                (DistributionComponent or ColourScaleComponent, "Thresholds", "Th") => "H",
                (DistributionComponent or ColourScaleComponent, "Threshold colours", "TC") => "F",
                (DistributionComponent or ColourScaleComponent, "Threshold sides", "TS") => "D",
                (DistributionComponent, "Show as", "As") => "A",
                (ColourScaleComponent, "Mid", "Md") => "M",
                (ColourScaleComponent, "Below", "Bl") => "B",
                (ColourScaleComponent, "Above", "Ab") => "A",
                (ColourCategoriesComponent, "Categories", "Ca") => "C",
                (ColourPaletteComponent, "Shift", "Sh") => "H",
                _ => null
            };
            if (nickname is not null) parameter.NickName = nickname;
        }

        foreach (var parameter in component.Params.Output)
        {
            var nickname = (component, parameter.Name, parameter.NickName) switch
            {
                (ColourCategoriesComponent, "Categories", "Ca") => "A",
                (ColourCategoriesComponent, "Category colours", "CC") => "F",
                (ColourCategoriesComponent, "Group keys", "GK") => "K",
                (DemoRoomsComponent, "GIA", "GIA") => "I",
                (DemoRoomsComponent, "Status colours" or "Status colors", "SC") => "S",
                (DemoRoomsComponent, "Required areas", "RA") => "M",
                (DemoMassingComponent, "GFA", "GFA") => "G",
                (DemoMassingComponent, "FAR", "FAR") => "FR",
                (DemoMassingComponent, "Use colours" or "Use colors", "UC") => "C",
                (DemoMassingComponent, "Height limits", "HL") => "L",
                (DemoMassingComponent, "Use members", "UM") => "M",
                (DemoMassingComponent, "Height failure members", "HF") => "FM",
                (DemoTrussComponent, "Max utilisation", "MU") => "X",
                (DemoTrussComponent, "Stations", "X") => "S",
                _ => null
            };
            if (nickname is not null) parameter.NickName = nickname;
        }
    }
}
