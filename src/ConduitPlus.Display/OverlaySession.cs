using ConduitPlus.Core;
using Rhino;
using Rhino.Display;
using Rhino.Geometry;
using Rhino.Input.Custom;
using System.Drawing;

namespace ConduitPlus.Rhino;


internal sealed partial class OverlaySession : IDisposable
{
    internal Size2 ViewSize => new(View.MainViewport.Size.Width, View.MainViewport.Size.Height);
    public Guid Owner { get; }
    public RhinoDoc Document { get; }
    public RhinoView View { get; }
    public CardSpec[] Cards { get; private set; } = [];
    internal string Label { get; set; } = "Overlay";
    internal double Size { get; set; } = 1;
    public Theme Theme { get; private set; } = Theme.Paper;
    private Theme _themeSelection = Theme.Paper;
    internal double Unit { get; private set; }
    internal void PrepareUnit(double unit) { Unit = unit; if (_raster.Scale != unit) _raster.Prepare(Cards, Theme, unit); }
    /// <summary>Compact forms chosen by the view's layout. View state like scroll, re-applied to every incoming spec.</summary>
    private readonly Dictionary<string, CardForm> _forms = new(StringComparer.Ordinal);
    /// <summary>Cards as authored: the layout always measures these, never the compact forms it chose.</summary>
    internal CardSpec[] AuthoredCards => Cards.Select(c => c.Form == CardForm.None ? c : c with { Form = CardForm.None }).ToArray();
    /// <summary>Apply a settled layout: scale and compact forms. Re-presents cards only when a form changed.</summary>
    internal void ApplyLayout(double unit, IReadOnlyDictionary<string, CardForm> forms)
    {
        Unit = unit;
        var next = forms.Where(p => p.Value != CardForm.None).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (next.Count != _forms.Count || next.Any(p => !_forms.TryGetValue(p.Key, out var f) || f != p.Value))
        {
            _forms.Clear();
            foreach (var p in next) _forms[p.Key] = p.Value;
            Update(Cards, preserveGesture: true);
        }
        else if (OverlayManager.HasPendingInteraction(this)) Update(Cards, preserveGesture: true);
        else if (_raster.Scale != unit) _raster.Prepare(Cards, Theme, unit);
    }
    public double CaptureMultiplier { get; set; } = 1;
    public long FrameCount { get; private set; }
    public bool Visible { get => _conduit.Enabled; set => _conduit.Enabled = value; }
    public object RasterCaptureState => new { scale = _raster.Scale, renders = _raster.RenderCount, cards = _raster.Prepared.Values.Select(p => new { id = p.Capture.Spec.Id, rev = p.Capture.Spec.Rev, width = p.Capture.Bitmap.Width, height = p.Capture.Bitmap.Height }).ToArray() };
    private readonly CardStore _store = new();
    private readonly SessionConduit _conduit;
    private readonly RasterCardRenderer _raster = new();
    private bool _disposed;
    internal bool IsDisposed => _disposed;
    private Link[] _links = [];
    internal bool HasLinks => _links.Length > 0;
    private BoundingBox _linkBounds = BoundingBox.Empty;
    private BrushSnapshot _brush = new([], null);
    private IReadOnlySet<string> _selectedMembers = new HashSet<string>(StringComparer.Ordinal);
    private IReadOnlySet<string> _hoveredMembers = new HashSet<string>(StringComparer.Ordinal);
    private bool _rasterHasCaptureState;
    /// <summary>Per-card scroll position. View state, so it is re-applied to every incoming spec (GH solves send 0).</summary>
    private readonly Dictionary<string, int> _scroll = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int? Column, bool Descending)> _sort = new(StringComparer.Ordinal);
    private (string Card, string Key)? _headerHover;
    private readonly Dictionary<string, (CardSpec From, long Started)> _distributionTransitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DistributionMode Default, DistributionMode Choice)> _distributionChoices = new(StringComparer.Ordinal);
    internal const string ScrollbarKey = "\u0001scrollbar";
    public OverlaySession(RhinoDoc doc, RhinoView view, Guid owner)
    { OverlayManager.Start(); Document = doc; View = view; Owner = owner; Unit = UiContext.Dpi(view); _conduit = new(this) { Enabled = true }; _tooltipTimer.Tick += (_, _) => TickTooltip(); }

    public void Update(CardSpec[] specs, bool preserveGesture = false, Theme? theme = null)
    {
        UiContext.Ensure();
        ObjectDisposedException.ThrowIf(_disposed, this);
        OverlayManager.InteractionUpdated(this);
        if (theme is not null) _themeSelection = theme;
        var previousTheme = Theme;
        var resolved = ResolveTheme();
        if (Theme != resolved)
        {
            OverlayManager.CancelGesture(this);
            if (_disposed) return; // Scope callbacks can remove a session while cancelling its gesture.
            HideTooltip();
            Theme = resolved;
        }
        specs = OverlayManager.Project(this, specs);
        var domain = OverlayManager.DomainSnapshot(this);
        _brush = OverlayManager.Snapshot(this);
        specs = ApplyViewState(specs, domain is null ? _brush.SelectedKeys.ToHashSet(StringComparer.Ordinal) : domain.SelectedMemberKeys);
        if (domain is not null)
        { _selectedMembers = domain.SelectedMemberKeys; _hoveredMembers = domain.ModelHoveredKeys; }
        var dirty = _store.Update(specs, Theme);
        var next = _store.Snapshot;
        if (!preserveGesture && (dirty.Count > 0 || !Cards.Select(c => c.Id).SequenceEqual(next.Select(c => c.Id)))) OverlayManager.CancelGesture(this);
        if (_disposed) return;
        _raster.Prepare(next, Theme, Unit, force: _rasterHasCaptureState);
        _rasterHasCaptureState = false;
        if (DistributionMotion.Enabled)
        {
            foreach (var previous in Cards.Where(c => c.Kind == CardKind.Distribution))
            {
                var current = next.FirstOrDefault(c => c.Id == previous.Id && c.Kind == CardKind.Distribution);
                if (current is null) _distributionTransitions.Remove(previous.Id);
                else if (Distribution.Geometry(previous, previousTheme).Mode != Distribution.Geometry(current, Theme).Mode)
                    _distributionTransitions[previous.Id] = (BrushPresentation.WithoutHover(previous), Environment.TickCount64);
            }
        }
        else _distributionTransitions.Clear();
        Cards = next;
        var live = next.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _scroll.Keys.Where(id => !live.Contains(id)).ToArray()) _scroll.Remove(id);
        foreach (var id in _sort.Keys.Where(id => !live.Contains(id)).ToArray()) _sort.Remove(id);
        foreach (var id in _distributionTransitions.Keys.Where(id => !live.Contains(id)).ToArray()) _distributionTransitions.Remove(id);
        foreach (var id in _distributionChoices.Keys.Where(id => !live.Contains(id)).ToArray()) _distributionChoices.Remove(id);
        foreach (var id in _forms.Keys.Where(id => !live.Contains(id)).ToArray()) _forms.Remove(id);
        SyncTooltip();
    }

    internal void RefreshTheme()
    {
        if (_disposed || Theme == ResolveTheme()) return;
        Update(Cards);
        OverlayManager.Settle(Document, View);
    }

    internal void ResolveDrawTheme()
    {
        if (Theme != ResolveTheme()) Update(Cards, preserveGesture: true);
    }

    private Theme ResolveTheme() => RhinoTheme.ForViewport(_themeSelection, View.MainViewport, Document);

    private CardSpec[] ApplyViewState(CardSpec[] specs, IReadOnlySet<string> selectedMembers) => specs.Select(c =>
    {
        // Form first: it changes how many rows a Table, Bar or categorical Legend shows, which bounds the scroll offset below.
        var form = _forms.GetValueOrDefault(c.Id, CardForm.None);
        if (c.Form != form) c = c with { Form = form };
        if (TableScroll.IsScrollableKind(c) && _scroll.TryGetValue(c.Id, out var offset)) c = c with { ScrollOffset = Math.Clamp(offset, 0, TableScroll.MaxOffset(c)) };
        if (_sort.TryGetValue(c.Id, out var sort))
        {
            if (c.Kind != CardKind.Table || sort.Column is { } col && (col < 0 || col >= c.Headers.Length))
            { _sort.Remove(c.Id); c = c with { SortColumn = null, SortDescending = false }; }
            else c = c with { SortColumn = sort.Column, SortDescending = sort.Descending };
        }
        if (c.DistributionChoice is not null) c = c with { DistributionChoice = null };
        if (_distributionChoices.TryGetValue(c.Id, out var choice))
        {
            if (c.Kind != CardKind.Distribution || choice.Default != (c.Distribution?.Default ?? DistributionMode.Dots)) _distributionChoices.Remove(c.Id);
            else c = c with { DistributionChoice = choice.Choice };
        }
        if (_headerHover is { } header && header.Card == c.Id)
        {
            if (c.Kind == CardKind.Distribution || c.Kind == CardKind.Table && TableSort.Column(header.Key) is { } col && col < c.Headers.Length) c = c with { HoverKey = header.Key };
            else _headerHover = null;
        }
        // Reveal only newly selected keys: hover, solves and manual scrolling must not snap back.
        if (TableScroll.IsScrollableKind(c) && BrushPresentation.FirstNewRow(c, _selectedMembers, selectedMembers) is { } added)
        {
            var revealed = TableScroll.Reveal(c, added);
            _scroll[c.Id] = revealed;
            c = c with { ScrollOffset = revealed };
        }
        return c;
    }).ToArray();

    public CardSpec? Card(string id) => Cards.FirstOrDefault(c => c.Id == id);
    internal void ChooseDistribution(CardSpec card, DistributionMode mode)
    {
        if (card.Distribution?.Wired is not null || Distribution.Geometry(card, Theme).Forced) return;
        _distributionChoices[card.Id] = (card.Distribution?.Default ?? DistributionMode.Dots, mode);
        _headerHover = null;
        HideTooltip();
        UpdateInteraction();
    }

    internal void Sort(string id, int column)
    {
        if (Card(id) is not { Kind: CardKind.Table } c || column < 0 || column >= c.Headers.Length) return;
        var next = TableSort.Cycle(c, column);
        _sort[id] = (next.SortColumn, next.SortDescending);
        HideTooltip();
        UpdateInteraction();
    }

    /// <summary>Viewport client pixels → card-local CSS pixels for the card's current layout.</summary>
    public Point2? Local(string cardId, double x, double y)
    {
        var size = View.MainViewport.Size; var dpi = Unit;
        var layout = OverlayManager.Placements(this).FirstOrDefault(l => l.Id == cardId);
        return layout is null ? null : new Point2((x - layout.X) / dpi, (y - layout.Y) / dpi);
    }

    public void ScrollBy(string cardId, int rows) { if (Card(cardId) is { } c) ScrollTo(cardId, TableScroll.Offset(c) + rows); }
    public void ScrollTo(string cardId, int offset)
    {
        if (Card(cardId) is not { } c || !TableScroll.CanScroll(c)) return;
        offset = Math.Clamp(offset, 0, TableScroll.MaxOffset(c));
        if (_scroll.TryGetValue(cardId, out var old) && old == offset) return;
        _scroll[cardId] = offset;
        UpdateInteraction(); // re-render just this card: its ScrollOffset changes the revision
    }

    public (string CardId, string Key)? Hit(double x, double y)
    {
        if (!Visible) return null;
        if (OverlayManager.CoveredByShown(this, x, y) || OverlayManager.CoveredByLater(this, x, y)) return null;
        var size = View.MainViewport.Size;
        foreach (var layout in OverlayManager.Placements(this).AsEnumerable().Reverse())
        {
            if (Cards.Any(c => c.Id == layout.Id && c.Kind == CardKind.Title)) continue;
            if (!new Rect2(layout.X, layout.Y, layout.W, layout.H).Contains(x, y)) continue;
            var dpi = Unit;
            var spec = Card(layout.Id)!;
            if (TableScroll.Bar(spec, Theme) is { } bar)
            {
                // Generous horizontal target: the bar is 6 px wide but easy to grab within the card's right padding.
                var lx = (x - layout.X) / dpi; var ly = (y - layout.Y) / dpi;
                if (lx >= bar.Track.X - 4 && lx <= TableScroll.CardWidth(spec, Theme) && ly >= bar.Track.Y && ly <= bar.Track.Y + bar.Track.Height) return (layout.Id, ScrollbarKey);
            }
            var prepared = _raster.Prepared;
            var hits = prepared.TryGetValue(layout.Id, out var p) && p.Capture.Spec.Rev == spec.Rev
                ? p.Capture.Layout.HitRegions : CardMeasure.Hits(spec, Theme);
            var hit = (spec.Kind is CardKind.Distribution or CardKind.Scatter ? Enumerable.Reverse(hits) : hits).FirstOrDefault(h => h.Contains((x - layout.X) / Unit, (y - layout.Y) / Unit));
            return (layout.Id, hit?.Key ?? "");
        }
        return null;
    }
    public void SetHover(string? card, string? key)
    {
        if (_disposed) return;
        _cardHover = card is not null && !string.IsNullOrEmpty(key) && (!CardMeasure.IsReserved(key) || key.StartsWith(LegendCardPainter.ThresholdKey, StringComparison.Ordinal) || Distribution.Choice(key).HasValue || key == Distribution.QuartilesKey || key.StartsWith(Distribution.BinPrefix, StringComparison.Ordinal)) ? (card, key) : null;
        var header = card is not null && key is not null && (TableSort.Column(key).HasValue || key.StartsWith(Distribution.BinPrefix, StringComparison.Ordinal)) ? (card, key) : ((string, string)?)null;
        var changed = _headerHover != header; _headerHover = header;
        OverlayManager.Hover(this, string.IsNullOrEmpty(key) || CardMeasure.IsReserved(key) ? null : key, card: card);
        if (changed) UpdateInteraction();
        SyncTooltip();
    }
    internal void ClearCardHover()
    {
        if (_disposed) return;
        _cardHover = null;
        if (_headerHover is null) return;
        _headerHover = null; UpdateInteraction();
    }
    public void Select(string card, string key, BrushSelectMode mode = BrushSelectMode.Replace) => OverlayManager.Select(this, card, key, mode);
    internal void RefreshInteraction() => UpdateInteraction();
    internal void SetLinks(Link[] links)
    {
        _links = links; _linkBounds = BoundingBox.Empty;
        foreach (var link in links) _linkBounds.Union(link.Bounds);
    }
    internal void Pick(PickContext context, Transform screen, Point2 cursor, ref PickCandidate? best)
    {
        foreach (var link in _links) link.Pick(context, screen, cursor, Owner, ref best);
    }
    private void UpdateInteraction()
    {
        if (_disposed) return;
        OverlayManager.RequestInteraction(this);
    }
    internal void ApplyInteraction()
    {
        if (_disposed) return;
        try { Update(Cards, true); }
        catch (Exception e) { RhinoApp.WriteLine($"Conduit+ interaction: {e.Message}"); }
    }
    internal void Draw(DrawEventArgs e, bool highlights = true) => DrawCards(e, false, highlights);
    internal void DrawCaptureHighlights(DisplayPipeline display) => DrawHighlights(display, false);
    internal void DrawFloating(DrawEventArgs e) => DrawCards(e, true);
    private void DrawCards(DrawEventArgs e, bool floatingOnly, bool highlights = true)
    {
        if (_disposed || !Visible || e.RhinoDoc.RuntimeSerialNumber != Document.RuntimeSerialNumber || e.Viewport.Id != View.MainViewport.Id) return;
        // Direct ViewCapture/PDF can run before the next UI tick. Consume already committed interaction
        // state synchronously, without pumping input or redrawing, before preparing capture-scale pixels.
        if (e.Display.IsInViewCapture && OverlayManager.HasPendingInteraction(this)) Update(Cards, preserveGesture: true);
        // Display-mode background edits need not raise Rhino's UI appearance event.
        if (!e.Display.IsInViewCapture) ResolveDrawTheme();
        if (!floatingOnly && highlights) DrawHighlights(e.Display, !e.Display.IsInViewCapture);
        var (multiplier, target) = e.Display.IsInViewCapture ? CaptureFit(e.Viewport) : (1, null);
        var scale = Unit * multiplier;
        var layouts = OverlayManager.Placements(this, !e.Display.IsInViewCapture, target).Where(l => floatingOnly ? l.Id == OverlayManager.ShownId(this) : l.Id != OverlayManager.ShownId(this)).Select(l => l with { X = l.X * multiplier, Y = l.Y * multiplier, W = l.W * multiplier, H = l.H * multiplier });
        // Synchronous GDI+ work only. A target-scale ViewCapture paints fresh pixels here,
        // including direct captures; the next screen draw lazily restores screen resolution.
        if (_raster.Scale != scale || e.Display.IsInViewCapture || _rasterHasCaptureState)
        {
            // Never let an exception escape a display conduit (e.g. GDI+ out of memory for a very large capture):
            // keep drawing the existing bitmaps, scaled as they are, and report the failure.
            try
            {
                // Transparent captures retain title ink prepared for the source view.
                var rasterTheme = e.Display.IsInViewCapture ? ResolveTheme() : Theme;
                var cards = Cards;
                if (e.Display.IsInViewCapture)
                {
                    // Hidden overflow can dwarf the view. Never rasterize it at export resolution.
                    var visible = layouts.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
                    cards = Cards.Where(c => visible.Contains(c.Id)).Select(BrushPresentation.WithoutHover).ToArray();
                    CaptureRasterBudget.Check(cards.Select(c => CardMeasure.Measure(c, rasterTheme)), scale, Rendering.RasterDrawing.Margin(rasterTheme, scale));
                }
                _raster.Prepare(cards, rasterTheme, scale, force: e.Display.IsInViewCapture || _rasterHasCaptureState);
                _rasterHasCaptureState = e.Display.IsInViewCapture;
            }
            catch (Exception ex) when (ex is OutOfMemoryException or ArgumentException or System.Runtime.InteropServices.ExternalException or OverflowException)
            {
                RhinoApp.WriteLine($"Conduit+ raster at {scale:0.##}× failed. {ex.Message}");
                // A capture must never fall back to pixels containing transient hover.
                if (e.Display.IsInViewCapture) return;
            }
        }
        foreach (var layout in layouts)
        {
            if (_raster.Prepared.TryGetValue(layout.Id, out var p))
            {
                if (!e.Display.IsInViewCapture && _distributionTransitions.TryGetValue(layout.Id, out var transition))
                {
                    var progress = (Environment.TickCount64 - transition.Started) / 450d;
                    if (progress < 1)
                    {
                        using var bitmap = DistributionMotion.Blend(transition.From, p.Capture, Theme, progress);
                        using var display = new DisplayBitmap(bitmap);
                        e.Display.DrawBitmap(display, (int)Math.Round(layout.X) - p.Capture.Margin, (int)Math.Round(layout.Y) - p.Capture.Margin);
                        OverlayManager.RequestInteractionRedraw(this);
                        continue;
                    }
                    _distributionTransitions.Remove(layout.Id);
                }
                e.Display.DrawBitmap(p.Display, (int)Math.Round(layout.X) - p.Capture.Margin, (int)Math.Round(layout.Y) - p.Capture.Margin);
            }
        }
        if (!e.Display.IsInViewCapture && OverlayManager.ShownId(this) is { } shownId && layouts.FirstOrDefault(l => l.Id == shownId) is { } shownLayout)
            e.Display.Draw2dRectangle(new System.Drawing.Rectangle((int)shownLayout.X, (int)shownLayout.Y, (int)shownLayout.W, (int)shownLayout.H), ConduitPlus.Rendering.GdiCanvas.ParseColor(Theme.Accent), 2, System.Drawing.Color.Transparent);
        FrameCount++;
    }
    /// <summary>Other plug-ins and scripts capture at any size. Rhino's viewport Size stays the view's own during a
    /// ViewCapture, while its screen port is the picture's.</summary>
    private (double Scale, Size2? Viewport) CaptureFit(RhinoViewport viewport)
    {
        if (CaptureMultiplier != 1 || !viewport.GetScreenPort(out var left, out var right, out var bottom, out var top, out _, out _)) return (CaptureMultiplier, null);
        return ViewportLayout.FitPicture(OverlayManager.FrameSize(this), new(Math.Abs(right - left), Math.Abs(bottom - top)));
    }
    private void DrawHighlights(DisplayPipeline display, bool includeHover)
    {
        if (_links.Length == 0) return;
        var muted = ConduitPlus.Rendering.GdiCanvas.ParseColor(Theme.Muted);
        foreach (var link in _links.Where(l => l.ShowBase))
            foreach (var key in link.LinkedKeys)
                if (!_selectedMembers.Contains(key) && !(includeHover && _hoveredMembers.Contains(key)))
                    link.Draw(display, key, muted, 2, false, false);
        if ((!includeHover || _hoveredMembers.Count == 0) && _selectedMembers.Count == 0) return;
        var color = ConduitPlus.Rendering.GdiCanvas.ParseColor(Theme.Accent);
        var casingColor = ConduitPlus.Rendering.GdiCanvas.ParseColor(GeometryHighlight.Casing(Theme.Accent));
        display.PushDepthTesting(false);
        try
        {
            display.PushDepthWriting(false);
            try
            {
                // Composite the selected neutral wash before any outlined wires. Hover never fills faces.
                foreach (var key in _selectedMembers)
                    foreach (var link in _links) link.DrawFaces(display, key);
                var hovered = includeHover ? _hoveredMembers.Where(k => !_selectedMembers.Contains(k)).ToArray() : [];
                // All casings precede all accents, including across touching keys and Links.
                foreach (var casing in new[] { true, false })
                {
                    var ink = casing ? casingColor : color;
                    foreach (var key in hovered)
                        foreach (var link in _links) link.Draw(display, key, ink, casing ? GeometryHighlight.Hover.CasingWidth : GeometryHighlight.Hover.AccentWidth, false, false);
                    foreach (var key in _selectedMembers)
                        foreach (var link in _links) link.Draw(display, key, ink, casing ? GeometryHighlight.Selected.CasingWidth : GeometryHighlight.Selected.AccentWidth, true, false);
                }
            }
            finally { display.PopDepthWriting(); }
        }
        finally { display.PopDepthTesting(); }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _conduit.Enabled = false;
        OverlayManager.ForgetInteraction(this);
        HideTooltip(); _tooltipTimer.Dispose();
        SetLabels([]);
        _raster.Dispose();
    }
    private sealed class SessionConduit(OverlaySession session) : DisplayConduit
    {
        protected override void DrawForeground(DrawEventArgs e) => OverlayManager.DrawForeground(session, e);
        protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
        {
            if (!session._disposed && session.Visible && e.RhinoDoc.RuntimeSerialNumber == session.Document.RuntimeSerialNumber && e.Viewport.Id == session.View.MainViewport.Id && session._linkBounds.IsValid)
                e.IncludeBoundingBox(session._linkBounds);
        }
    }
}
