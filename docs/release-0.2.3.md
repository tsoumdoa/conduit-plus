## Scatter plots

Use **Conduit+ → Cards → Scatter** to compare two numeric lists in a Rhino viewport or on the Grasshopper canvas. Each point pairs X and Y at the same list position. Set axis captions, colours and point diameters through the component’s Inputs menu.

Hover to read both coordinates. Supply the same keys to Scatter and Link to highlight corresponding geometry when you select a point. When points overlap, the last one drawn takes priority.

## Other improvements since 0.2.1

- Faster key lookups for linked geometry and less copying for canvas tables.
- Lower memory overhead for label occlusion checks.
- The pinned card widget stays idle when no Canvas Overlay is present.

## Compatibility

Requires Rhino 8.20 or newer with .NET 8. Choose the Windows or Mac package and restart Rhino after installation. Interactive testing of Scatter in Rhino is pending.
