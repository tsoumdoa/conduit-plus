# Coexistence with other plug-ins

Windowless checks for pinned cards beside other canvas plug-ins, and for captures made
outside Conduit+. They use a real Grasshopper canvas and viewport, and stand-ins for the
other plug-ins. Close Rhino first, and run one at a time.

```powershell
dotnet build tools/examples/ConduitPlus.Examples -c Debug
$checks = 'tools/examples/ConduitPlus.Examples/bin/Debug/net8.0-windows/ConduitPlus.Examples.dll'
dotnet $checks --widget-checks                # hover, input, other widgets, tabs, teardown
dotnet $checks --external-capture 1280x720    # a capture without ConduitPlusCapture; try other sizes
dotnet $checks --external-capture 1280x720 --resized    # the same, straight after the view changes size
foreach ($order in 'first','last') {
    $env:CONDUITPLUS_TEST_WASH = $order    # simulate DittoHopper isolation before and after Conduit+
    dotnet $checks --external-capture 1900x1800
}
Remove-Item Env:CONDUITPLUS_TEST_WASH
```

Each prints its result before RhinoCore shuts down; the shutdown itself can stall, and then
that process can be stopped. `CONDUITPLUS_RESULTS` sets where capture PNGs go.

`ViewCapture { Width, Height }`, which HopperCode uses, returns nothing for a view without a
window. The check captures through `ViewCaptureSettings` instead, which draws the same
conduits. Check the first kind by hand in Rhino.

## What Conduit+ promises

- Cards yield clicks and hover to any other visible canvas widget that contains the point.
  A widget that asks Conduit+ back does not recurse, and one that throws does not withdraw
  the cards.
- A right-click on a card belongs to it until the button is released, when its menu opens.
  Nothing under the card sees it, even if a solve or tab switch cancels the menu.
  A right press during a left drag cancels the original gesture and consumes both releases
  without opening a menu, even when the pointer has moved over a different display.
- Hover ends when the pointer leaves a card or another tool starts a canvas interaction.
- Switching tabs or closing a document withdraws its cards, hover and mouse capture. Closing
  one canvas leaves the others alone.
- A ViewCapture within the card raster budget contains whole cards in their own corners, scaled together.
  Labels are only in Conduit+ captures and PDFs.
