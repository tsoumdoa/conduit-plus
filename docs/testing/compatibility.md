# Coexistence with other plug-ins

Windowless checks for pinned cards beside other canvas plug-ins, and for captures made
outside Conduit+. They use a real Grasshopper canvas and viewport, and stand-ins for the
other plug-ins. Close Rhino first, and run one at a time.

```powershell
dotnet build tools/examples/ConduitPlus.Examples -c Debug
$checks = 'tools/examples/ConduitPlus.Examples/bin/Debug/net8.0-windows/ConduitPlus.Examples.dll'
dotnet $checks --widget-checks                # hover, input, other widgets, tabs, teardown
dotnet $checks --external-capture 1280x720    # a plain ViewCapture; add other sizes as needed
```

Each prints its result before RhinoCore shuts down; the shutdown itself can stall, and then
that process can be stopped. `CONDUITPLUS_RESULTS` sets where capture PNGs go.

## What Conduit+ promises

- Cards yield clicks and hover to any other visible canvas widget that contains the point.
  A widget that asks Conduit+ back does not recurse, and one that throws does not withdraw
  the cards.
- Hover ends when the pointer leaves a card or another tool starts a canvas interaction.
- Switching tabs or closing a document withdraws its cards, hover and mouse capture. Closing
  one canvas leaves the others alone.
- A ViewCapture of any size contains whole cards in their own corners, scaled together.
  Labels are only in Conduit+ captures and PDFs.
