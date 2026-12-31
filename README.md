<img src="assets/icon.svg" width="64" height="64" alt="Conduit+">

# Conduit+

Conduit+ displays result cards over Rhino viewports and on the Grasshopper canvas: metrics,
signed utilisation bars, scrollable tables, line charts, scatter plots, notes and legends. A shared C# painter
draws each dirty card into a GDI+ bitmap; a DisplayConduit composites the cached
cards. Clean cards reuse their textures. Updates, hover and scrolling run
synchronously on Rhino's UI thread.

Licensed under MIT. Features include Auto, Paper, Night, Smoke and Blueprint themes,
deterministic viewport slots in input order, active-viewport following and keyed geometry highlighting.
Right-click a pinned card, Canvas Card or Overlay and choose **Copy card as image** to paste
a sharp 2× picture of it into slides or documents (transparent PNG, with an opaque fallback).
A docked Inspector is future work.

## Quick start

1. Open [hello.gh](examples/hello.gh), or start with plain lists from your analysis.
2. Feed values and names into **Bar**. Set **Threshold**, enable **Inputs → Good when**
   and right-click the **G** input to choose Below, Above or Within.
3. Feed types into **Colour Categories** (Programme style); send its colours to native
   **Custom Preview** with your geometry, and its **Legend** to the display.
   Wire matching names into Colour Categories **Keys** to enable legend selection.
4. Wire geometry into Link **Geometry**, the same names into Link **Keys**, and Link into Overlay **Links**.
   Send cards into Overlay **Cards**; Bar and Table use their names as keys by default.
   Enable **Inputs → Scope** on each display and connect the same **Scope** to share the selection.
5. Send Metric + Bar + Table cards into one **Canvas Card** to keep the review on the canvas.

## Requirements

- Windows and Rhino **8.20+**, running **.NET 8** (use Rhino's `SetDotNetRuntime`
  command if necessary). Grasshopper ships with Rhino.
- **macOS (preview):** Rhino 8.20+ for Mac has a separate `rh8_20-mac` Yak package.
  It is published as a beta that is built and unit-tested on Windows but not yet
  run on a Mac, so expect problems and please report them; see
  [docs/macos.md](docs/macos.md) for the parity table and the on-Mac checklist.
  On Mac, Command-click replaces Ctrl-click and Control-click is the secondary click.
- Development: **.NET SDK 9 or 10**, the .NET 8 Windows Desktop runtime and
  **PowerShell 7** for release packaging.
  No JavaScript toolchain is needed.
- Rhino is needed for interactive use, the RhinoCore benchmark and Yak packaging.
  Building and unit testing use public RhinoCommon/Grasshopper NuGet packages
  and do **not** require Rhino to be installed.

## Build and test

From the repository root in PowerShell:

```powershell
dotnet restore ConduitPlus.sln
dotnet build ConduitPlus.sln -c Release --no-restore
dotnet test ConduitPlus.sln -c Release --no-build
```

Warnings are errors through `Directory.Build.props`. There is no cloud CI. A
pre-commit hook runs the build and tests locally whenever a commit touches code
(`.cs`, `.csproj`, `.props`, `.targets`, `.sln`); docs-only commits skip it.
Enable it once per clone:

```powershell
git config core.hooksPath .githooks
```

To force a run on a commit with no code changes, set `CONDUITPLUS_HOOK_FORCE=1`.
The host API version is pinned centrally to Rhino 8.20; NuGet labels that API
build `8.20.25147.11001-rc`.

## Install

Build a local Yak package with an installed Rhino 8:

```powershell
./tools/Pack-Yak.ps1                  # package the current version
./tools/Pack-Yak.ps1 -Version 0.2.0   # or bump, commit "Release 0.2.0", then package
./tools/Pack-Yak.ps1 -Platform mac    # separate macOS candidate (rh8_20-mac), see docs/macos.md
```

This runs the Release build and tests, stages the three plugin assemblies,
manifest, licence, install notes and icon, then verifies Yak's Windows archive.
`Directory.Build.props` is the single version source. The candidate, SHA-256 and
validation record are written to `artifacts/yak/`. Use `-AllowDirty` for local
uncommitted trials or `-StageOnly` to stage without Rhino/Yak. The default
requires a clean working tree. See [the release workflow](docs/releasing.md).
It never publishes a package; `tools/Publish-Yak.ps1` does that after testing. Install the resulting `.yak` by dropping it onto Rhino,
then restart Rhino and open Grasshopper. When a release is published, it can
also be installed through Rhino's `PackageManager` using `conduit-plus`; tick
**Include pre-releases** to see beta versions. Yak is the only supported install
path, including during development.

Component icons and the C+ logo are drawn in code by
`src/ConduitPlus.Grasshopper/ConduitIcons.cs`, in the same dark-tile style as
Panel+ and HopperFormat. After changing the logo, run `./tools/Generate-Icons.ps1`
to regenerate `assets/icon.png` (the Yak icon), and keep `assets/icon.svg` (used
by T3 Code and this README) in step. Add `-Sheet <file.png>` to also write a
review sheet with every component icon.

## Examples

Start with [hello.gh](examples/hello.gh): six native room faces, plain lists,
programme colours and a linked area check. [showcase.gh](examples/showcase.gh)
reviews a room schedule using matching programme/area plans, a worst-first minimum
check and a separate ±2 m² allowance study on the canvas. Its structure and
massing reference stacks demonstrate the remaining card kinds. These are
illustrative studies, not regulatory or engineering checks.

Regenerate the review images with `./tools/examples/Review-Examples.ps1`.

Open [examples/structural-dashboard.gh](examples/structural-dashboard.gh) in
Grasshopper with Conduit+ loaded. Change the **Span** and **Load** sliders, click
a utilisation bar or truss member, and sort or scroll the member table. Use a large
perspective viewport. The example uses four bays to fit nine cards at 200% DPI.

**Demo Truss** (Examples) defaults to eight bays and generates deterministic,
illustrative results with fictitious capacities, stiffness and member areas.
These numbers are **not structural analysis or design verification**.

Two architectural definitions use metre-based schematic geometry and deliberately
include failures. Their limits are fictitious, not regulatory checks:

- [Room area check](examples/room-areas.gh): **Demo Rooms** generates 16 rooms and
  a circulation hall, colored by type. At scale 1: schematic GIA **320 m²**,
  net/gross **87.5%**, circulation **12.5%**, **8 failures**. GIA includes the hall
  and omits wall thickness; net excludes the hall. Change **Plan scale**: geometry
  scales in XY while type minima remain fixed. The signed bar shows area minus
  minimum in m², with deficits in Bad red. The table includes actual and required
  areas, delta and status; the legend identifies types.
- [Massing / zoning](examples/massing.gh): **Demo Massing** generates six blocks
  colored by Residential, Office and Retail use, plus a 100 × 80 m site boundary.
  Default whole-floorplate GFA is **14,976 m²** against **16,000 m²** allowed,
  FAR **1.872** against **2.0**, and two blocks exceed the **30 m** height limit.
  Change **Extra floors**; the height bar shows height/limit ratios (1.0 is the
  limit), with raw heights, limits, floor counts and GFA in the sortable table.
  A second bar totals GFA by use.

[Showcase](examples/showcase.gh) uses every component: a nine-card room dashboard on the
viewport (linked geometry, Scope shared with a Canvas Card), every card kind as a Canvas Card from
the truss demo, and a massing strip. The Colour Palette + Key Legend reference stays on the
canvas in group 4; Colour Categories supplies the viewport programme legend.
Use a Top view of a metre-unit document. Regenerate it with
`./tools/examples/Build-Examples.ps1 -Example Showcase`, which also writes review screenshots
(viewport, single cards and the GH canvas) and a readable definition dump under `-Output`.

Use a metre-unit Rhino document. Open one definition at a time in a large
viewport (Top for rooms, Perspective for massing), then Zoom Extents. Click inside a room face or a block roof/side:
its keyed row/bar selects, and the table reveals an off-screen selected row even
when sorted. Click a row/bar to highlight the matching geometry with a neutral white wash
and cased accent x-ray outlines; Ctrl-click to remove a member or use **Clear** to deselect. Wheel-scroll the room
table and select **Hall / R17** from the model or bar to test reveal. Select **Bedroom** in the room-type legend
or **Residential** in the GFA-by-use
bar/legend to select every member of that category. The **Rooms below minimum**
and **Blocks above 30 m** Metric bodies select their current failures. Membership
updates with the geometry; the displayed Metric value remains supplied data.

Regenerate and reopen/solve all definitions without installing the plugin:

```powershell
./tools/examples/Build-Examples.ps1
```

Use `-Example Hello`, `-Example Showcase`, `-Example Rooms`, `-Example Massing` or `-Example Structural` to regenerate
just one definition; `-VerifyOnly` reopens the existing file. Add `-Exports -Safe`
for 1× PNG region, layout and architectural selected-face checks (Safe skips
PDF); `-Exports` also attempts the experimental PDF. For group-state PNGs, use
`-Example Rooms -Exports -Safe -State GroupSelected -Scale 1`; substitute
`Massing`, `GroupPartial` or `GroupHover` as needed.
Run each state separately: this RhinoCore host can fail natively on a second
full-scene capture. The checks also exercise real GH empty-branch validation,
private Canvas group selection, one event per action and dynamic membership.
Compact fixtures remain structural-only. See [UX findings](docs/ux-notes.md)
for fixed and open issues.

Rhino 8 is required. Each definition runs in a fresh RhinoCore host. The tool
loads this checkout's assemblies directly and does
not install or update any Grasshopper libraries. Export checks, commands and
recorded limitations: [capture/PDF verification](docs/verification/capture-pdf.md).

## Overlay: card order, position and visibility

Cards appear in the order they arrive in Overlay's Cards input, and each card's Slot input picks its side.
When several wires feed Cards, Grasshopper orders them by when they were connected, so a Merge component in
front of Overlay makes the order explicit. Cards can't be dragged in the viewport.

With **View** unset, Overlay follows the active standard model viewport without a GH solve,
keeping selection. Right-click → **Follow active viewport** to turn this off (on by default,
including older definitions). Turning it on moves immediately; turning it off keeps the current
view until the next data solve. Setting View by wire or right-click overrides and disables the toggle.
Switching to a layout or another Rhino document does not move the cards.

Titles scale with the viewport, support six positions, and hide last. A bottom-left
Title stays at the normal margin even when Rhino shows the XYZ icon. The two may
overlap. Other cards still clear the icon.

### Styling a Title

New Titles show **T** (Title), **S** (Subtitle), **D** (Description) and **P**
(Position). Right-click **Title → Inputs** to show or hide individual ports,
including **B** (Background), **C** (Colour), **F** (Fill) and **Y** (Style).
Existing definitions keep their visible ports. Hover over a port for its full name.

Right-click **Title → Style inputs** to add a specific override. For example,
connect a slider to **Description → Line height** (**H**) and another to
**Description gap** (**G**) to control the space above the paragraph. If more
than one block has a line height input, the labels include the block initial,
such as **SH** for Subtitle and **DH** for Description.

Use **Inputs → Hide unwired inputs** to keep only connected ports on the canvas.
Hidden values still apply. **Show all inputs** restores the standard ports and
any style inputs you have added. On **Title Style**, both commands are under
**Style inputs**. Disconnect a wire before hiding its port. Visibility changes
support Undo and are saved with the definition.

Right-click **Title → Appearance → Presets** to try **Paper**, **Ink**, **Print** or
**Plain**. The Appearance menu also sets individual properties without adding wires.
Changes update the viewport directly. Use Grasshopper Undo to go back, or reset a
property, a block or the whole appearance from its menu.

| Control | Effect |
| --- | --- |
| Font, weight, italic, ink and size | Set each block independently. A block's ink overrides the shared **Colour** input. Automatic ink takes the background into account. |
| Line height | Distance between successive baselines within a block. Leave blank to scale with size. A value too small for the font is raised to fit it. |
| Subtitle gap and description gap | Extra space before the indicated block. Empty blocks leave no gap. With no subtitle, the description gap follows the title. |
| Letter spacing (tracking) | Adjust Latin lettering. Tightening is limited to 10% of the font size. Lines with complex scripts or combining marks keep their natural spacing to preserve shaping. |
| Fill and opacity | Set a background even in Plain mode. Zero opacity removes the background. Text stays opaque. Reset Fill to restore Plain or Card. |
| Padding and alignment | Inset the text from the box edge. Auto alignment follows Position. Left, Centre and Right override it without moving the box. |

Sizes and distances use logical pixels before viewport scaling. The original defaults
are 26/32, 14/20 and 12/18 for size/line height, with gaps of 2 and 4. Explicit
line breaks, wrapping and the existing limits of two, two and four lines still apply.
The viewport can shorten blocks further when space runs out.

For a quick colour change, enable **Inputs → Fill** and connect a **Colour Swatch**. Its alpha sets
background opacity. A direct Fill overrides any style fill.

For several titles, add **Title Style** from **Conduit+ → Cards**. Enable
**Inputs → Style** on each Title and connect the shared output. Right-click
**Title Style → Style inputs → Title → Size** and wire a number slider to **Z**
to change all their heading sizes together. A setting exposed
on an individual Title overrides that shared value when supplied. Each Title keeps
its own text and position. Disconnect Style to restore local settings.

### Overlay layout and visibility

Layout: cards scale with the viewport (1600 × 900 is 1×), wrap into columns that keep the middle clear for the model, and shrink down to 0.625×. When they still do not fit, the last-wired cards hide, with a "+N cards" chip in the viewport and a warning on Overlay. Click the chip to list the hidden cards; Escape or another click closes the list. Clicking a hidden card in the list shows it over the model until you click it again or press Escape. Size scales one Overlay.

Overlay follows the component's standard GH **Preview** and **Enabled** controls.
Preview off (Hidden) or Enabled off (Locked) hides its cards and linked-geometry
highlight wires, cancels interaction and removes its layout space. Hidden cards are
excluded from **ConduitPlusCapture** and **ConduitPlusPdf**. Preview changes only
redraw; showing restores the cards with their sort, scroll and selection state.
Hidden but enabled displays still contribute Scope membership and update Selection;
disabled displays retain the existing frozen Scope behavior until re-enabled.
The Preview menu, Hide/Show Selected, preview shortcuts and native undo/redo all apply.
Hidden is saved in the definition; older files without that flag open visible.
GH's document-wide preview mode (off or selected only) does not control these cards.

Connect Geometry and Keys to a **Link**, wire it to Overlay, then turn on
**Show Link keys** in Overlay's menu. For styled labels, wire **Labels** to
Overlay's **Labels** input. **Labels** takes either a **Link** with optional
**Text** overrides, or **Points** and **Text** with optional **Keys**. Use
**Short text**, **Colours** and **Priority** to set the compact name, swatch
and placement order. A styled specification takes precedence over automatic
labels for the same Link. See [room-areas.gh](examples/room-areas.gh) for
swatches driven by Colour Scale.
To keep labels in the Rhino file, right-click **Labels** and choose **Bake…**.
Each label becomes a Text Dot with its full text and swatch colour, named by its
key. Baked dots are static: no layout, occlusion, hover or selection.

Labels avoid cards and nearby labels, falling back to short text, dots or
suppression. Filled Rhino geometry and shaded Grasshopper preview can hide
anchors. Selected hidden labels appear faded where they fit. Hover a dot to
expand it. Click a keyed label to select its member using the card selection
modifiers, including across displays wired to the same Scope. Use
**Clear selection** in Overlay's menu to clear it.

PNG capture and vector PDF include settled labels for visible Overlays,
retain selection and omit hover. **Copy card as image** remains card-only.

Rhino's ViewCapture and other plug-ins or scripts (HopperCode, for example) capture the
view at any size. Cards are then scaled together to fit the picture and keep their corners.
These captures include cards and selected-member highlights, but not labels, hover,
tooltips, the overflow chip or an enlarged card; use Conduit+ capture for labels.

Only visible cards are rendered at capture resolution. If their 32-bit bitmaps, including
shadows, would exceed 256 MiB for one overlay, Conduit+ reports the problem in Rhino.
An external capture omits that overlay's cards and ConduitPlusCapture refuses the PNG.
Reduce the resolution and retry. Rhino's image and GPU textures use additional memory.

## Canvas Overlay

Use **Conduit+ → Display → Canvas Overlay** for cards that stay fixed in the Grasshopper
window while the definition pans and zooms underneath. Wire Cards as a tree; valid cards
keep their input order within each Slot stack. Theme input/menu precedence matches Overlay.
The component capsule remains in the definition for wiring and diagnostics; moving it does
not move the dashboard. The same card can also feed Canvas Card or a Rhino Overlay.

Click keyed rows/bars/groups to select, Shift to add, Ctrl to remove, Ctrl+Shift to toggle;
Clear clears the whole domain. Table headers sort, scrollbars scroll tables and Bars, and
hover shows local GH tooltips. **The wheel always zooms GH**, including over a card.
Card bodies consume ordinary left clicks; gaps and shadows pass through. Wire one Scope
to Canvas Overlay and Overlay to share selection with linked model geometry; Selection
returns the sorted member union, including cards hidden by overflow. Unwired displays
keep private selection. Hover, sort, scroll, theme and visibility changes do not solve.

Choose **Conduit+ cards** in GH's Widgets menu to hide/show the dashboard, or right-click
the component → **Show pinned cards** to recover that global, canvas-session toggle.
Each Canvas Overlay also follows GH's standard **Preview** and **Enabled** controls:
Preview off (Hidden) or Enabled off (Locked) hides that component's cards, tooltips
and hit regions, cancels gestures and lets the remaining cards re-layout. Both the
widget toggle and per-component state must allow display. Preview changes only
redraw the canvas and preserve sort, scroll and selection; native undo/redo works.
Hidden but enabled components still participate in Scope and update Selection;
disabled components keep frozen Scope membership. Hidden persists in saved files,
with older files defaulting to visible. GH's global preview mode is independent.
Disabled documents retain their last frame without a Disabled label or card actions;
a global solver pause still permits local actions, with Selection output pending until
solving resumes. Tab switching retains managed view/selection state without requiring a solve.
Canvas Card keeps its existing component-body visibility behavior.

This first slice uses 12 DIP margins, 8 DIP gaps and left/right rails with a 35% central
keep-clear area. Card sizes follow device DPI only. Extra/oversized cards hide with a
replaceable component Remark; enlarge the window or reduce authored widths/rows to reveal
them. Full inward wrapping, the overflow chip/list and collapse control are deferred.
Compass and scrollbar bounds are excluded; Markov and unknown widgets win residual hit
conflicts, but their full painted areas are not yet reserved. Profiler coexists with the cards.
GH definition image export excludes Canvas Overlay; an OS window screenshot includes it.

The widget API is excluded from GH's documented support surface. Load/render/input failure
withdraws the HUD and its hit regions and reports a component error; Canvas Card and Rhino
Overlay remain available. Live API acceptance checks are recorded in
[the Canvas Overlay check sheet](docs/testing/canvas-overlay-live.md).

## Grasshopper components

All components are in the **Conduit+** category. Connect one or more card outputs
to **Overlay**, **Canvas Card**, or **Canvas Overlay**.

### Show or hide optional inputs

Right-click a component and open **Inputs**. Check the ports you want to wire.
For example, **Bar → Inputs → Scale** shows **R**, and **Overlay → Inputs → Size**
shows **Z**. Hover over a letter for the full name and description.

- **Hide unwired inputs** leaves required and connected inputs visible. Hiding
  an input keeps its stored value active. To clear it, show the port and use
  its normal Grasshopper controls.
- **Show all inputs** restores the registered ports. Outputs stay visible.
  Components with no optional inputs have no visibility menu.
- **Title** and **Title Style** also have **Style inputs** for adding individual
  style settings. See [Styling a Title](#styling-a-title).

New components start with common inputs visible. Grasshopper saves your choices
with each component and supports Undo and Redo. Older definitions open with
their ports visible, with existing Title visibility settings preserved. Only
the previous default labels are shortened. Custom nicknames and wires are kept.

### Component reference

| Component | Inputs and behavior |
|---|---|
| Metric | Value, title, unit, optional slot and appended Decimals (0–12); unwired precision preserves digits, numeric text uses a true minus (−), nonnumeric text is unchanged, missing values display an em dash. Appended optional Key targets a member; Members (exactly one text-tree branch) turns it into a group and requires a single Value; appended optional **Colour** (C, index 7) adds an accent strip at the card's left edge. A Value list makes one card per item using native GH matching for Title/Unit/Key. |
| Bar | Numeric values, optional labels (default 1…n) and stable keys (default labels; repeated labels use 1…n with a Remark), title (default “Bar”), optional threshold and slot. Unset Threshold uses the neutral theme data colour with no marker; a set threshold enables good/bad colouring for Below/Above; Within bars are neutral, only the part beyond the tolerance is red (Below/Above accept zero for deltas; Within needs a positive tolerance). Optional **Colours** (one colour for every bar, or one per bar) override **Scale** and Threshold status. Members supplies one branch per entry and requires explicit Keys. Old files retain generated M01… keys and stored threshold/title values. Appended inputs: **Good when** (G, index 8), right-click Below / Above / Within (unset Below; ≤ / ≥ threshold, or −Threshold ≤ value ≤ Threshold; equality is good); **Sort** (O, index 9), Original / Worst first / Best first; **Visible rows** (N, index 10), default 12, 0 = all, otherwise 1–200; **Scale** (R, index 11), taking a Legend output from Colour Scale to colour each bar by its value. Worst is highest for Below, lowest for Above, or largest \|value\| for Within, including without a threshold. Sort is stable, missing values last in sorted modes, and keys, colours, labels and group memberships stay together. Values share one number of decimals: what the most precise value needs at two places (up to six so small values keep two significant digits). Every value shows that many, so decimal points line up. The measured right-aligned column uses a true minus (−); integer-only data has no decimals. |
| Distribution | Keyed values as stacked dots or a histogram, with optional Colour Scale fills, thresholds, and quartiles. |
| Scatter | Paired X and Y values as selectable points, with optional labels, keys, colours, sizes and axis captions. |
| Line | Ordered values (NaN leaves a gap), optional labels (1…n) and keys (default labels), title (default “Line”), optional threshold and slot, plus appended optional **Colour** (C, index 6) to tint the line and its derived area fill (unset uses the theme accent). A positive threshold, typed or wired, shows a band. Repeated labels with no Keys use 1…n with a Remark. |
| Title | Title (default “Title”), optional Subtitle and multiline Description. Supply at least one text field. Position tl/tc/tr/bl/bc/br, Plain/Card background, shared text Colour, optional Fill and Style. See [Styling a Title](#styling-a-title). |
| Title Style | Reusable appearance for Title. Right-click **Appearance** to set a value or **Style inputs** to expose individual inputs for wires. |
| Text | Optional title, text with explicit newlines and word wrapping, width (default 280) and slot; capped at 30 lines with an ellipsis. |
| Legend | **Colours** and labels for categorical swatches; set both Min and Max (typed or wired) for a gradient with nice ticks and optional unit. Optional categorical keys enable brushing and selection; appended Members defines one group per entry (requires explicit Keys); appended **Visible rows** (N, index 9, default 16, 0 = all, 1–200) scrolls larger categorical legends. Gradient mode rejects Members and does not scroll. One bound warns and keeps swatches when labels match; otherwise supply matching labels or both bounds. |
| Key Legend | Required Keys (display labels) and **Colours**, optional text Values, title, slot, and appended **Visible rows** (N, index 5, default 16, 0 = all, 1–200) for scrolling legends. A simple display-only colour key with no selection or linked geometry. |
| Colour Scale | Colour: Values tree, Palette (Teal; right-click shows swatch previews), optional Min/Max/Mid, Unit, Title, Slot and optional Below/Above colours and thresholds → Colours tree and a finished OKLab gradient Legend tree. One scale spans every branch unless a control has one value per branch (or **Scale scope** is Per branch), which gives each branch its own scale and legend; outputs keep the input paths. |
| Colour Palette | Colour: Style (Programme, or 2–256 custom seed colours; right-click shows swatch previews), Count (8), Shift (0) → Colours and #RRGGBB Hex lists. Right-click **Order** chooses **Stable prefix** (default; growing Count keeps the first colours) or **Even spread**; never repeats via dynamic OKLCH extension up to 256. |
| Colour Categories | Colour: Categories tree, optional member Keys, Palette (Programme, or 2–256 custom seed colours), Order, Title and Slot → Colours tree, Legend, distinct Categories, Category colours, Group keys and Members for a grouped Bar. Order pins colours across filtering; right-click **Show counts** defaults on and **Assign by** chooses First appearance, Alphabetical (natural numeric), or Stable name (fixed 256-colour pool). |
| Table | Headers (H); optional Rows (R), one text-tree branch per row; Keys (K), default first-column values when unique and valid, otherwise 1…n with a remark; Title (T, default “Table”); Slot (S); Visible rows (N, default 8); Width (W, default 380 CSS px); appended Columns (O, index 7), one text-tree branch per column; appended Decimals (D, index 8), optional 0–12 numeric display precision; appended **Colours** (C, index 9, flattened) for per-row left swatches (null or transparent omits a swatch). Set exactly one of Rows or Columns. |
| Link | Geometry tree and optional Keys list: defaults to 1…n per branch, or per item for a single branch. Explicit keys match branch count (preferred), otherwise flattened item count. Repeated keys combine geometry. |
| Scope | Optional Name is a display label only; wire its typed token to Canvas Card and Overlay to share selection and hover within this GH document. |
| Overlay | Cards, optional Links, Theme, Scope, View and Size inputs; Selection and Events outputs. Empty items warn and are skipped; foreign items and duplicate card IDs report their index, while valid siblings still draw. Publication failures appear as runtime errors. With Links wired, zero key overlap warns with examples; individual unmatched cards get Remarks when others match. Auto theme by default for new components. **Size** (right-click 0.75–1.5×) scales all of that Overlay's cards. **View** defaults to Active viewport, which follows the bound document's active view on data solves while interaction solves stay in the bound view. Right-click View to pick an open standard viewport, or wire its name (trimmed, case-insensitive). The Overlay stays on that viewport if Rhino renames it, for example after `_SetView`; the name is looked up again when the file is reopened. A name that isn't open draws nothing and warns, then reconnects when that viewport appears. |
| Canvas Overlay | Cards (tree), optional Theme and Scope → Selection. Pins cards at a fixed screen size inside the Grasshopper window; uses each card's Slot. See the Canvas Overlay section for preview layout limits. |
| Canvas Card | Cards in input tree order, up to 12 unique cards in a left-aligned stack; empty items warn, duplicates show once. Each card keeps its width, sort, scrollbar and GH hover tooltips. One shared selection/Clear domain; optional Scope input and Selection union output. Right-click → Theme. |
| Demo Rooms | Examples: Plan scale → 17 keyed planar room faces, names/types, areas/minima/deltas, schedule, GIA/net/circulation metrics and status/type colours (Programme style). |
| Demo Massing | Examples: Extra floors → six keyed breps, site boundary, floors/heights/limits/GFA/uses, schedule, zoning summaries and use colours (Programme style). |
| Demo Truss | Examples: Span, Bays, Depth and Load → keyed members, illustrative utilisation/deflection/mass, table rows and summaries. |

Card components are under **Cards**; Link, Scope, Overlay, Canvas Card and Canvas Overlay are under **Display**.
Colour Scale, Colour Categories and Colour Palette are under **Colour**.
Choose **Overlay → Theme → Auto / Paper / Night / Smoke / Blueprint** in the right-click menu.
New Overlay and Canvas Card components default to **Auto**: Paper for Rhino's light
UI, Night for its dark UI. Auto follows Rhino settings changes without a solve.
Existing saved choices are retained; older files with no saved theme stay Paper.
The selection (including Auto) is saved in the `.gh` file and supports Undo/Redo. A **Theme** input
value, wired or picked from its right-click list, overrides the menu (case-insensitive); unknown names
warn and use Paper. Pick **Use component menu** on the input to hand control back to the menu.
PNG captures and vector PDF exports use each Overlay's active theme. Paper and Night
are opaque light/dark counterparts with the same geometry and no border or shadow.
Smoke has a translucent dark surface and rounded corners; Blueprint has a translucent navy surface,
square corners and a thin blue border.

Component and plugin GUIDs are stable. Legend colors are stored as `#RRGGBB`
strings; Grasshopper color inputs are converted automatically (alpha is ignored).

Connect **Link** to **Overlay → Links**, and give the cards and linked geometry
the same keys. With no label/key wires, new Bar and Line cards use 1…n and
Link generates matching keys. Table keys default to the raw first-column values
for both Rows and Columns when nonempty, nonreserved and unique; otherwise they
fall back to 1…n with a remark. Set explicit Keys to override them. Keys are case-sensitive. Link supports points,
lines, polylines, curves, breps, surfaces, meshes and extrusions; it duplicates
geometry and caches its wires and shared pick/highlight meshes when solved.

Right-click a card's **Slot** input to pick Automatic or a viewport position,
Overlay's **Theme** input to pick a theme, or Metric's **Decimals** input to pick
0–6 (clear its value for automatic formatting; 7–12 can be typed or wired). A
connected wire always takes priority. Unknown Slot text warns; use tl, tr, bl, br, lc or rc.
Card and Link outputs have readable one-line summaries in Panels. Metric lists,
including grafted lists, show one card per value.
If Values has many
one-item branches, Bar/Line warns to flatten it for one chart.

Have separate column lists? Entwine them into **Columns**, one branch per list.
Table Columns follows tree path order: branch count must match Headers and every
column must have the same number of items. Rows must each match Headers; ragged
trees produce errors and are never padded. Connected inputs and persistent trees,
including empty branches, count as supplied. Explicit Keys must match the row count.
Column widths fit the headers, a bounded sample of content and each column's longest display string within Width; long cells are
ellipsized. Header sorting uses those same column boundaries. Wholly numeric columns
align right; mixed or empty columns align left. With Decimals unset, wholly numeric columns
containing a value with more than four source decimal places (including exponent) trim float noise:
all cells in that column use the fewest places ≥ 2 retaining at least two significant digits
in every nonzero value, capped at six places. Other columns keep their text exactly.
For example, `0.125, 2.857` and `0.0012, 0.0034` stay unchanged;
`48.74153519689177, 3.2` becomes `48.74, 3.20`, and `0.00123456789, 0.5`
becomes `0.0012, 0.5000` for consistent precision within the column. The six-place cap
can lose significant digits for values smaller than `0.00001`; set Decimals explicitly to show more.
Set Decimals to format finite invariant numeric cells only (0–12 places), with a true
minus (−), halves rounded away from zero, and rounded negative zero retaining the requested places (for example, 0.00).
Numeric text accepts an optional sign, digits, optional dot fraction and optional exponent;
commas, grouping separators, percentages and units remain text. Keys and sorting retain raw values.

Slot codes are `tl`, `tr`, `bl`, `br`, `lc`, `rc`. Set Slot by wire or right-click; otherwise each component’s first card takes the next automatic slot (cycling through six). Later solve iterations share that slot. Cards from each component stay together in input order within each slot.

## Scatter

Wire two equal-length number lists to **X** and **Y**. Scatter pairs the first X
with the first Y, and so on. Each axis scales independently. Connect **Card** to
**Overlay** or **Canvas Card**.

For example, compare floor area and annual energy use for three rooms.

| Labels | X (m²) | Y (kWh) | Keys |
|---|---:|---:|---|
| Studio | 32 | 2400 | R01 |
| Office | 18 | 1700 | R02 |
| Kitchen | 24 | 3100 | R03 |

Use one list per column. Set **X axis** to “Area (m²)” and **Y axis** to
“Energy (kWh)”. Right-click Scatter and open **Inputs** to show hidden inputs.
**Colours** and **Sizes** each accept one value for all points or one per pair.
Sizes are point diameters in pixels.

For linked selection, send the same **Keys** to **Link** alongside the room
geometry in the same order. Connect Link to the Overlay's **Links** input.
Click the highest point to highlight the kitchen, or select the linked kitchen
in Rhino to find its point. To share selection with a separate Canvas Card,
wire the same [Scope](#shared-selection-scope) to both displays.

## Distribution

Wire **Values** and optional **Labels** and **Keys**. Connect **Card** to Overlay or Canvas Card. Use the card header to switch between Dots and Histogram or set **Show as** to fix the mode. Large or dense samples automatically use a histogram. **Bin width** defaults to Auto.

Connect **Colour Scale → Legend** for value-based colours or wire one **Colours** entry per value. Threshold inputs replace the scale's thresholds. The component menu controls the quartile strip and threshold annotations.

Hover a dot for its value or a bar for its range and count. Click a bar to select its members together. Shared keys connect the selection to Scope and linked geometry.

## Colour helpers

**Conduit+ → Colour → Colour Scale**

1. Wire numbers to **Values**.
2. Right-click **Palette** to choose a sequential, diverging or Status palette, or wire your own colours.
3. Connect **Colours** to Custom Preview and **Legend** to Overlay (or Canvas Card).

Maps numbers to colours and a finished ordinary Legend. Colours can also feed
Bar → Colours. Values retain their tree paths, item counts and empty branches; one range spans the whole tree
unless you ask for a scale per branch (below). Set either bound by typing or wiring;
set both for a legend with no Values. Out-of-range values use the end colours unless
you set **Below** and/or **Above**. Each supplied colour adds an outward triangular
cap to that end of the legend. Values equal to Min/Max still use the gradient endpoints.
Missing/null/NaN/infinite values keep their positions as grey `#B4B7BD` and report
a remark. Constant finite data gets a single-colour legend at that value.

Right-click **Colour Scale → Range** to choose how unset Min and Max are found.
**Auto (rounded)** uses the outer nice ticks of the finite data (3.2–37 becomes 0–40) and is the default. **Exact data min/max** uses
finite data extrema. **Clip outliers** uses the selected **Clip at** percentile
at each end (1%, 2% by default, or 5%). Explicit bounds still set their own ends.
The range settings are saved with the component and support Undo.

**Per-branch scales.** Right-click **Colour Scale → Scale scope** (saved, with Undo):

- **Auto** (default) shares one scale until any control other than Values has one value
  per Values branch, e.g. a Min/Max list from **Bounds → Deconstruct Domain**, a list of
  Titles, or a grafted Palette/Thresholds tree. Each branch then gets its own bounds,
  colours and legend, and a quiet remark says so.
- **Per branch** always gives each Values branch its own scale, so the Range menu finds
  separate bounds per branch even with nothing else wired.
- **Shared across tree** always makes one scale; **Thresholds** trees and colour-only **Palette** trees flatten into it, while multi-value scalar controls or multiple named palettes error.

A control with one value applies to every branch. A flat list matches branches in order and
must have one entry per branch (a null entry uses the default). A tree matches by path where
paths agree (missing branches use the default; an unmatched non-empty path is an error), and
otherwise by order when the branch counts agree. Each control branch holds one value;
Palette, Thresholds, Threshold colours and Threshold sides branches hold that branch's list.
Grafted single colours (`{0}` #000, `{1}` #FFF) and colour-only trees wired to a single-branch
Values input still make one custom palette, and a flat list of palette names (Viridis, Heat)
gives one palette per branch; names that are also colours (Teal, Blue) stay colour stops unless
Scale scope is Per branch. Files saved before per-branch scales keep Flatten on **Thresholds**,
**Threshold colours** and **Threshold sides** (right-click those inputs to clear Flatten if you
want per-branch thresholds).

Per-branch legends come out on **Legend** at their branch paths and share one automatic slot. A
single Title gets the branch path appended (`Legend {0;1}`); a Title per branch is used as is.
An empty branch gets a legend only when it has both Min and Max; a branch with no finite values
and no bounds is grey and left out of the Legend output. With Values unwired, a list of Min/Max
pairs makes one standalone legend per pair. Messages from a branch start with its path, and an
error on any branch stops the whole solve so no partial outputs appear.

| Colour Scale input | Nick | Access | Default / meaning |
|---|---|---|---|
| Values | V | Number tree, optional | Numbers to colour; one scale across branches unless scales are per branch. |
| Palette | P | Text tree, optional | Teal; right-click a name (with swatch previews), or wire 2–256 colours (`#RRGGBB`, `#RRGGBBAA`, `R,G,B`, `A,R,G,B`, or named colours; 3-digit `#RGB` is not accepted). A list of names or a tree of palettes gives one per branch. |
| Min | I | Number tree, optional | Value at the first colour; one, or one per branch. The Range menu supplies the default. |
| Max | X | Number tree, optional | Value at the last colour; one, or one per branch. The Range menu supplies the default. |
| Mid | M | Number tree, optional | Centre, except diverging/Status ranges spanning zero use 0. Must be strictly between Min and Max. One, or one per branch. |
| Unit | U | Text tree, optional | Empty; shown on the legend. One, or one per branch. |
| Title | T | Text tree, optional | Legend; suffixed with the branch path when per branch. One, or one per branch. |
| Slot | S | Text option tree, optional | Automatic. One, or one per branch. |
| Below | B | Colour tree, optional | Colour for values below Min; unset uses the first colour. Alpha is ignored. One, or one per branch. |
| Above | A | Colour tree, optional | Colour for values above Max; unset uses the last colour. Alpha is ignored. One, or one per branch. |
| Thresholds | H | Number tree, optional | Cutoffs for stepped colours; one list for all, or one branch per Values branch. |
| Threshold colours | F | Colour tree, optional | One colour for all cutoffs or one for each (per branch when grafted). |
| Threshold sides | D | Text tree, optional | Right-click Above or Below. Leave empty for Above, or supply one side for all cutoffs or one per cutoff (per branch when grafted). |

Outputs: **Colours (C)** colour tree, **Legend (L)** card tree (one legend at `{0}`, or one per
branch path). Mid is the value at the
palette's middle colour; each side of it is linear, and automatic bounds grow to include
it. The legend is drawn from the same mapping as the model colours, so the two always
agree. Give one Title, Unit, Slot, Min, Max, Mid, Below and Above for one legend, or one per branch for a legend each.

Thresholds recolour values at or beyond each cutoff, including values outside the scale.
The highest matching Above cutoff wins, followed by the lowest matching Below cutoff.
The legend shows the winning colour bands, the number of values each threshold catches,
and carets for off-scale cutoffs. Hover a threshold label for its full value.

**Utilisation recipe:** Status, Min 0, Max 1.2, Mid 1. For stepped warnings, set
Thresholds to 0.9 and 1.0 with amber and red Threshold colours.

**Colour Categories**

1. Wire text to **Categories**, and optionally member **Keys** and a complete **Order**.
2. Right-click **Palette** to choose (default **Programme**, with swatch previews), or wire 2–256 of your own colours (extended automatically in OKLCH if there are more categories).
3. Connect **Colours** to Custom Preview and **Legend** to Overlay (or Canvas Card).

Maps text to swatches. Wire the complete category list to
**Order** to pin each category's colour and row even when filtering removes its
items. Absent categories keep a zero-count row and, when keyed, an empty Members
branch. Unlisted categories append with a warning. Without Order, right-click **Assign by** (saved with Undo) chooses **First appearance** (default), **Alphabetical** (natural numeric order, e.g. Level 2 before Level 10), or **Stable name** (hashes each category name into a fixed 256-colour pool so surviving categories keep their colours when others are filtered out). Category names are case-sensitive; blank values become **No data**,
always last and grey. Ordered palettes sample first to last category (Status with
two categories is Good/Bad; with three it adds Warning). Categorical styles and
custom seed palettes extend deterministically in OKLCH up to 256 distinct
colours without repeating (emitting a quiet remark past 24 categories or when
extending custom seeds; only past 256 categories do colours repeat with a warning).

| Colour Categories input | Nick | Access | Default / meaning |
|---|---|---|---|
| Categories | C | Text tree | One category per item. Order alone can supply empty rows. |
| Keys | K | Text tree, optional | One member key per item in path order, as on Link; enables selectable legend groups. |
| Palette | P | Text tree, flattened, optional | Programme; right-click a name (with swatch previews), or wire 2–256 colours. |
| Order | O | Text tree, flattened, optional | First appearance; a complete, unique list pins colours. |
| Title | T | Text | Legend; group keys are generated as `Title:Category@xxxxxxxx` (the first 8 hex digits of the component InstanceGuid). |
| Slot | S | Text option, optional | Automatic. |

| Colour Categories output | Nick | Access | Connect to |
|---|---|---|---|
| Colours | C | Colour tree | Custom Preview or per-item Bar Colours; same paths/items as Categories. |
| Legend | L | Card | Overlay or Canvas Card. |
| Categories | A | Text list | Grouped Bar Labels, in legend order. |
| Category colours | F | Colour list | Grouped Bar Colours. |
| Group keys | K | Text list | Grouped Bar Keys; empty without Keys. |
| Members | M | Text tree | Grouped Bar Members; one `{i}` branch per row including empty groups; empty without Keys. |

Generated group keys are stable across solves and reopening the document. Separate
components (including copies) get their own namespace, even with the same Title.
Feed grouped numeric totals in Categories output order into Bar Values. Link
still receives geometry and the original member keys. Blank/reserved keys, a key
in different categories, and generated group tokens colliding with member keys
are errors. Repeated keys within one category are deduplicated. Right-click
**Show counts** (on by default, saved with Undo) to show/hide unique member counts;
without Keys, counts are item counts. The count column hides automatically when every
category has exactly one member (or one item without Keys); zero-count rows and counts above one retain it.

Both Palette inputs accept case-insensitive names, an ASCII hyphen in the diverging
names, and typed ` reversed` after a name (the menu offers reversal for ordered palettes).
Colour Scale warns and uses Teal for any named category palette, including diagram styles.
Wired colour lists are opaque RGB (alpha is ignored; `#RRGGBB`, `#RRGGBBAA`, `R,G,B`,
`A,R,G,B` and named colours are accepted, while 3-digit `#RGB` is not), with evenly spaced
stops interpolated in OKLab on Colour Scale and discrete swatches (auto-extended in OKLCH
when needed) on Colour Categories. The RGB values stay identical in Paper, Night, Smoke and Blueprint.
To use a GH Gradient, wire its sampled colours and set the same Min/Max explicitly.

| Palette | Colours, low-to-high or category order |
|---|---|
| Categorical | `#2466C3 #9A9606 #B54303 #15A2B6 #8E7DEC #93518E #E36586 #2E7A50` |
| Blue | `#CFE8FE #8CC0F2 #5196DF #296CBA #184687` |
| Teal | `#C8EEE8 #7BCBC6 #31A5A5 #017B80 #095258` |
| Heat | `#EFE6B1 #E3B25A #D37812 #B4410D #831826` |
| Blue–Red | `#0B4C92 #6D9BD5 #DFDEDA #CF7F79 #862726` |
| Purple–Green | `#633481 #AB87C7 #DFDEDA #69AA77 #015E28` |
| Status | `#209993 #EBC75E #C83846` (Good, Warning, Bad) |

The Palette input menu also includes these ordered groups:

- **Perceptual** — Viridis, Magma, Cividis, Greys, Greens.
- **Diverging** — Red–Yellow–Green, Brown–Teal, Orange–Purple, Spectral.
- **Analysis-style** — Daylight, Solar, Comfort, Wind.

**Diagram styles / Colour Palette (`ColPal`)**

1. Wire a list of names (for example Housing, Office, Retail, Landscape) to **Colour Categories → Categories**.
2. Right-click **Palette** and choose **Programme**, **Primary**, **Pop**, **Pastel**, **Earth**, **Accent** or **Cool**.
3. Wire **Legend** to **Overlay**. One name gets one swatch; a column of identical counts is hidden automatically.

For colours by index, use **Colour Palette**: **Style (S)** defaults to Programme (accepting
a single palette name with swatch previews, or 2–256 custom seed colours — use separate
components if you need multiple named styles), **Count (N)** to 8 (0–256; zero gives empty outputs)
and optional **Shift (H)** to 0; outputs are **Colours (C)** and **Hex (H)** lists. Wire Colours to
**Key Legend → Colours** and set Count to your label list length. Right-click **Order** chooses
**Stable prefix** (default: the first colours never change when Count grows) or **Even spread**
(rebalances all N colours together past the first two lead colours). Each style holds its
8–12 curated lead colours and generates further distinct colours on demand in OKLCH up to 256
without repeating or emitting overflow warnings (quiet remarks appear past 24 colours or when
extending custom seeds). Positive Shift steps continuously up to 256; negative or longer shifts
wrap cleanly. A typed scale name such as Teal samples evenly in OKLab and ignores Shift.

Programme is confident mid-tone programme coding (now Colour Categories' default); Primary is bold with black;
Pop is bright and loud; Pastel is pale; Earth uses muted material tones; Accent
pairs greys with red; Cool uses blues and greens with coral. **Categorical** remains available in
the menu when colour-blind separation is the top priority. Approved lead tables and measured distances are in
[docs/diagram-palettes](docs/diagram-palettes/). Colours stay identical
on all four themes, with the inset swatch outline on Legend, Labels and Distribution preserving pale and dark edges.
Accent and Cool include near-black swatches that rely on outlines on Night; Accent
is best for a handful of categories.

## Cards on the Grasshopper canvas

Place **Conduit+ → Display → Canvas Card** and connect the Card output from any
Metric, Bar, Table, Line, Scatter, Distribution, Title, Text, Legend or Key Legend to **Cards**. One card
looks and behaves as before. Several cards form a left-aligned column in input tree
order, with an 8 px gap and each card's own width. Empty items are skipped with a
warning; duplicate card IDs show once with a warning. Up to 12 unique valid cards
are shown; a warning reports any remainder. Unconnected input shows a placeholder;
invalid items report errors while valid siblings still display. Use another Canvas
Card for the rest, or Grasshopper's normal layout and groups to arrange columns.
Give cards the same Width for a flush column.

Drag/select the component by its **Canvas Card** title strip, margins or inactive
body areas. Plain left-click on a keyed Metric body, row/bar/sample/swatch replaces
member/group selection; Shift adds, Ctrl removes, and Ctrl+Shift toggles; **Clear** removes it. Table column headers cycle ascending, descending
and original order. Drag the scrollbar thumb or click the track to page; the
**mouse wheel always zooms Grasshopper**. Clicks commit on release within four
screen pixels. Escape or lost capture cancels a scrollbar drag. GH tooltips show
the hovered item's details. Alt clicks, modified clicks outside actionable keyed regions,
and middle-button navigation retain their normal GH behavior.

Each unscoped Canvas Card stack has one private, transient selection domain;
its Selection output is the union of selected member keys across the stack.
A wired Scope shares that domain with its other participants. Sort and scroll
state belong to each card ID, survive reordering/data updates (with keys pruned
and offsets clamped), and reset when that card is removed or replaced. This
interaction state is not saved in the `.gh`. Committed selection
updates the appended Selection output through one coalesced solution; hover,
sorting and scrolling only repaint. Card width/visible rows come from the source;
Slot has no canvas meaning. There is no canvas resize control in this version.

Right-click **Canvas Card → Theme: Auto/Paper/Night/Smoke/Blueprint** to save a theme
choice for the whole stack with Undo/Redo. It uses the same presets and Auto policy as Overlay.
Invalid saved names fall back to Paper with a warning.

Preview off/Hidden do not hide the canvas card. A locked component or disabled
document keeps its last image with a Disabled title and no card interaction.
Zoom initially scales cached pixels, then regenerates visible cards after about
120 ms at the settled target density. The shared UI scheduler paints one card per
tick. Screen caches are bounded to 64 MiB per document, with at most 16 MiB and
4096 pixels per dimension per bitmap; dense/large dashboards reduce raster density
uniformly and evict least-recently-visible frames, so extreme cards can look soft.
Panning normally reuses pixels.

GH image export synchronously renders disposable bitmaps at the export target's
scale, preserving committed selection/sort/scroll and omitting hover. It does not
replace the screen cache or provide vector text. `ConduitPlusCapture` and
`ConduitPlusPdf` remain viewport commands. Pinned API checks and the pending live
Rhino checklist are in [Canvas Card verification](docs/verification/canvas-cards.md).

## Shared selection Scope

Wire the same **Scope** output into **Canvas Card → Scope** and **Overlay → Scope**.
The room-area example includes a canvas room table sharing selection with its
viewport dashboard. Click a canvas row, a viewport row/bar/group or a model face:
all participants immediately project the same member selection. Each display keeps
its own theme, layout, sorting, scrolling and geometry Links. Tooltips stay with
the pointer's host. Unwired displays remain independent, even with identical cards,
keys or Scope names.

Each Scope input requires exactly one live token across its whole tree, from the
same GH document. Invalid, empty wired, multiple or foreign tokens show an error
and disable brush interaction until corrected. **Selection** is the sorted unique
member set for the whole domain, including keys absent from that display. Scoped
Overlay **Events** mirror the same last 32 actions, including Canvas actions with
`sourceSurface: "canvas"` (viewport cards use `"card"`, geometry uses `"model"`).

Selection is transient: tab switching retains it without a solve; closing the GH
document, deleting Scope or removing its last participant releases it. Locked
displays cannot originate actions and reproject the latest state on unlock. A
closed Rhino document suspends its Overlay contribution; only a later normal data
solve can bind that Overlay again. Other scope participants survive.

User selection/Clear schedules one coalesced output solution. Data reconciliation
can request one output refresh; a further feedback prune warns and awaits an
external solve. Direct recursive GH wires are rejected by Grasshopper; the host
verification uses a harness-only snapshot parameter to break evaluation recursion
and exercise this refresh bound. See [scope verification](docs/verification/selection-scope.md)
for lifecycle evidence, feedback details and 1× PNGs.

```powershell
./tools/examples/Build-Examples.ps1 -Example Rooms -VerifyOnly -Safe -Exports -State Scope -Output artifacts/screenshots-scope
```

## Commands

| Command | Behavior |
|---|---|
| `ConduitPlusDemo` | Shows metrics, bars, a table, a line chart, legends and a design note, with linked frame members M01–M20 visible on hover/selection. |
| `ConduitPlusCapture` | Saves a transparent PNG at 1×, 2× or 4×, re-rendering all visible sessions at the target scale inside the drawing callback. Interactive filenames are `<view>-<yyyyMMdd-HHmmss>-<n>x.png`; automated fixtures retain `raster-<n>x.png`. |
| `ConduitPlusPdf` | **Experimental** viewport PDF with searchable Conduit+ cards and labels. Press Enter to export with the viewport default, or set Model to Shaded (raster model with vector overlays) or Vector (pure vector). See [verification and limitations](docs/verification/capture-pdf.md). |
| `ConduitPlusBench` | Measures Raster metric-update, compact-bar hover and model-pick latency, checks cache lifecycle and runs per-card raster benchmarks. |

Command output defaults to `Documents\ConduitPlus` (captures in `captures/`).
Set `CONDUITPLUS_RESULTS` to override it. Benchmark results are not written to
the repository by default. PNG and PDF commands cancel without writing files or
inserting demo cards when the active view has no visible Conduit+ cards. Click
the viewport showing your cards and run the command again.

## Group members

Bar and categorical Legend accept an optional **Members** text tree. Branch i,
in GH path order, contains the member keys for entry i. Supply exactly one branch
per entry, preserving empty branches, and explicit **Keys**; an unwired Members
input retains individual selection. A wired empty tree with entries is an error.
Metric accepts an optional **Key** and **Members** with exactly one branch:
Key alone selects a member; Key plus Members selects a group. Members without
Key is an error. Titles and Clear retain priority over Metric body clicks.

Keys are ordinal and case-sensitive. Group keys must not also be individual or
member keys; nesting is unsupported. Repeated group definitions must have equal
member sets. Conflicts warn on the display and disable affected group targets.
An empty group stays inert and reports “0 members.”

Plain-click a member or group to **Replace** the selection with its members.
**Shift** adds, **Ctrl** removes, and **Ctrl+Shift** toggles those members.
Repeating a plain click keeps that selection. **Clear** empties the domain.
Escape cancels gestures or closes overflow UI; it does not clear selection. Selection outputs are
sorted unique member keys, never group tokens. Partial groups show a half-height accent
tick in the card's left padding; full groups and selected rows get a full tick and
selection fill. Row hover outlines effective members and related groups; only
the direct row target gets a light fill. Metric hover uses a soft fill. Line hover
uses a neutral band on the direct sample and hollow points on hovered members;
selected samples use a 1 px accent rule and filled 8 px square with a surface ring. Missing samples have no point.
Category colors stay visible. Member tooltips list containing labels (five plus
a remainder); group tooltips report selected/hovered member counts. PNG, GH image
and PDF card exports omit hover and retain selection. Displays stay independent
unless explicitly connected to the same Scope.

## Visible changes for saved files

- Plain Title's automatic colour now follows the host background, including gradient
  colours and Rendered-mode render backgrounds. Mixed backgrounds get a subtle glyph
  halo when neither black nor white reaches 3:1 throughout. An explicit Colour still wins.
- Mesh highlights use boundaries and feature edges instead of every triangulation edge;
  each smooth closed component retains all-edge feedback. Picking is unchanged.
- Selection uses padding ticks, distinct Paper fill, cased model outlines and a neutral
  white wash. Hover has no model face fill; Line hover uses hollow points and soft bands.
  Keyed Metric values, legend content and Table columns keep their original alignment.

## Scrolling and interaction

- Hover a bar/table row or linked viewport geometry to brush every card with the
  same key and draw linked geometry with a thin cased accent outline, without face fill.
  Plain click replaces selection; Shift adds, Ctrl removes, and Ctrl+Shift toggles.
  Selected geometry gets a thicker accent x-ray outline with contrasting black/white
  casing and a neutral 20% white wash, also in captures. Mesh outlines use naked and feature edges (30° creases),
  falling back to all edges per smooth closed component; picking still uses every edge. Only real point geometry
  draws point dots. Alt does not change viewport selection mode. Plain empty viewport
  clicks clear selection on release within four pixels; drags and Shift/Ctrl clicks retain it. **Clear** in a keyed card's header clears that
  owner's selection, or the whole domain when scoped. Linked model clicks emit a `click` event with card id `model`.
  Cards take priority; other model clicks pass through to Rhino. Model picking
  pauses during Rhino commands and uses a six-pixel tolerance with hover near 30 Hz.
- Overlay outputs selected member keys and the last 32 click/clear events as JSON.
  Events retain owner/cardId/key/kind and add targetKind, affectedKeys, selectedKeys
  and sourceSurface. One group action emits one event.
  Unwired selection and hover belong to the document/owner; scoped brush state
  belongs to the explicit GH-document Scope. Both survive following another view; removed keys are pruned against individual card/Link keys and valid group
  members. Selection is
  transient (no undo or `.gh` persistence). Hover never triggers a GH solve.
- Over a scrollable table, the mouse wheel moves three rows per notch and is
  consumed before Rhino can zoom. Elsewhere, Rhino receives the wheel normally.
- Drag the scrollbar thumb or click its track to page. Scroll and hover state
  survive incoming Grasshopper solves; table offsets clamp as data changes.
- Click a table column header to cycle ascending, descending and original order.
  A group action reveals only the first newly selected row in current display order.
  Sorting is stable and numeric-aware; empty cells stay last. The triangle marks
  the sorted column. Sort and scroll survive solves; selection follows row keys.
- Hold hover over a keyed bar, line sample, table row, legend swatch or linked
  geometry for 250 ms to see its details near the cursor. Tooltips follow DPI,
  stay inside the viewport and reuse one texture while moving. They hide during
  drags and Rhino commands and are omitted from captures.
- Each document/view/owner session owns its cache. Following another view,
  closing a view/document, removing an Overlay or shutting down the plugin
  releases its conduit and textures.
- DPI changes and capture scale changes regenerate textures synchronously. A
  failed screen-scale render retains existing textures; the next screen draw
  restores screen resolution. Full-scene 2×/4× captures and mixed-monitor
  behavior still need normal Rhino validation.

## RhinoCore benchmark

```powershell
./tools/bench/Run-Bench.ps1
./tools/bench/Run-Bench.ps1 -Mode Capture -Scale 2
./tools/bench/Run-Bench.ps1 -Mode Capture -Scale 4 -Compact
```

The wrapper builds Release, launches a hidden RhinoCore safe-mode host and writes
JSON samples, a text report and logs under `%TEMP%\ConduitPlus\bench-<timestamp>`.
Use `-Output` to change the destination. Update and hover latency include revision
work, GDI+ paint and display-texture creation; they exclude redraw, GPU completion
and physical mouse latency. The per-card benchmark measures allocation and paint
at 2×. These measurements do not establish interactive orbit performance.

Model picking uses cached proxies for 2,000 line members and 200 brep boxes over
a 40×30 cursor grid (three passes); `samples-pick.json` records p50/p95, hit counts
and whether the ≤ 5 ms p95 target was met. Its timing includes pick-context setup,
clipping and bbox filtering, and excludes Link construction and card rendering.

The wrapper bounds workload duration. If safe-mode RhinoCore shutdown stalls
after successful workload and overlay/view cleanup, it stops only its own child
process and reports that separately. `-Mode Pdf` is available for experimental
export checks and may time out in this host.

## Layout

- `src/ConduitPlus.Core`: card specs, store/revisions, layout, scrolling, ticks,
  `ICanvas2D` and `CardPainter`.
- `src/ConduitPlus.Display`: shared DLL with owner sessions, input/wheel hook,
  GDI canvas, raster cache and PDF adapters. Starts on first use and stops when Rhino closes.
- `src/ConduitPlus.Rhino`: load-on-demand RHP with plugin identity and commands.
  Both the RHP and GHA reference Display and Core; the GHA never references the RHP.
  Build outputs copy Display.dll and Core.dll alongside each host; Yak includes each DLL once.
- `src/ConduitPlus.Grasshopper`: card and Overlay components.
- `tests/ConduitPlus.Core.Tests`: pure Core and Windows GDI alpha/clip/painter tests.
- `tools/bench`: RhinoCore host and bounded benchmark entry point.
- `packaging`: Yak manifest; `tools/Pack-Yak.ps1` bumps and builds the local package, `tools/Publish-Yak.ps1` publishes it.

The renderer feasibility history remains in `docs/spike/`; removed renderer code
is recoverable at tag `spike-renderer-feasibility`. `docs/PLAN.md` and
`docs/IDEAS.md` retain the original planning context.
See [how charts are drawn](docs/design/rendering.md) for diagrams of the current
raster pipeline, the former HTML/JS path and maintainability options.

## Behaviour changes

- Canvas Card now accepts a stack of up to 12 unique cards in tree order, with one shared selection domain. Cards keep their own widths, sort, scroll and raster density.
- Bar now shows 12 rows by default, including saved files whose archive predates Visible rows. Use 0 for all rows. Remaining rows scroll with the wheel over the viewport card or its scrollbar; Canvas Card uses the scrollbar (the canvas wheel still zooms). A newly selected row is revealed; manual scrolling and hover do not snap back. Scale always uses all values. Bar and Table share a row-range/scroll footer.
- Bar Good when defaults to Below; Above makes values at or above the threshold good. Within: good when −Threshold ≤ value ≤ Threshold. For example, use Within with Threshold = 5 mm for deviations within ±5 mm: −5 and +5 are good, −7 and +9 are bad. For a non-zero target, wire value − target into Values. Within shows one faint tolerance corridor and a centre hairline: bars are neutral, only the part beyond the tolerance is red; a missing or nonpositive tolerance warns and uses plain bars. Equality is good in every mode. No threshold means neutral data bars; explicit Colors still override status. Within sorts Worst first by largest |value| and Best first by smallest |value|. Sorting changes display order only, preserving selection, hover and group identity by key.
- Bar values share the maximum decimal places needed after rounding to two places, extending up to six places for two significant digits if any nonzero value would round to zero. Rounding uses lossless round-trip text and half-away-from-zero, with trailing zeros to align decimal points and the true minus (−); integer-only data has no decimals. Metric numeric text uses the same minus and retains requested decimals for rounded negative zero.

- Table accepts either Rows or appended Columns; Rows is optional, including in restored files. Both inputs error; neither warns. Existing input indices, GUIDs and stored values are retained.
- Table row keys now default to raw first-column values instead of branch paths, for Rows as well as Columns. Repeated, empty or reserved defaults fall back to 1…n with a remark; explicit Keys still override them.
- Table columns now fit their content within Width and wholly numeric columns align right. Optional Decimals changes numeric display only; unset trims float noise only in numeric columns with more than four source decimal places, using a shared column precision of 2–6 places to retain two significant digits where the cap permits. Sorting/keys keep raw values. Table and Metric round numeric halves away from zero.
- Table numbers containing thousands separators (such as `1,250`) now sort as text; use ungrouped invariant numbers for numeric sorting. To supply separate lists to Columns, Entwine the lists so each column has its own branch.
- Typed/internalised Line Threshold and Legend Min/Max now apply. A single Legend bound warns and keeps matching swatches.
- Overlay publishes valid siblings despite empty, foreign or duplicate inputs; Canvas Card explains upstream errors. Linked-key mismatch diagnostics expand groups and use case-sensitive matching.
- Lists into Metric create distinct cards with native GH data matching; grouped Metric requires one Value. Branched Bar/Line inputs warn when flattening would make one chart.
- Repeated labels without explicit Keys use 1…n; repeated supplied Keys error. Link Keys are optional, with numbered defaults.
- New Bar/Line/Table titles are neutral; fresh Title starts with “Title”. New Bars generate 1…n labels and have no threshold. Saved persistent values and legacy M01… defaults are retained.
- Unknown Slot text warns. Card and Link outputs display readable summaries.
- PNG/PDF exports no longer insert demo cards into empty views; interactive PNG names include the view and timestamp.
