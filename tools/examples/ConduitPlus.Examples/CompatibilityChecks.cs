using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ConduitPlus.CanvasWidgets;
using ConduitPlus.Core;
using ConduitPlus.Rendering;
using ConduitPlus.Rhino;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Widgets;
using Grasshopper.Kernel;
using Rhino;
using Rhino.Display;

/// <summary>Coexistence with other plug-ins: canvas widgets and input around pinned cards, and captures made by
/// other tools. Uses a real GH_Canvas and Win32 mouse messages, without loading any other plug-in.</summary>
internal static class CompatibilityChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const int MouseMove = 0x200, RightDown = 0x204, RightUp = 0x205;

    internal static void Widgets()
    {
        var failures = new List<string>(); var passed = 0;
        void Check(bool condition, string message) { if (condition) passed++; else failures.Add(message); }

        GH_Document.EnableSolutions = true;
        using var service = WidgetService.Start();
        using var first = new GH_Document(); using var second = new GH_Document();
        var canvas = new GH_Canvas { Size = new(2400, 1600) }; _ = canvas.Handle;
        canvas.Document = first;
        var display = new Display(first); CanvasOverlayHost.Publish(display);
        var widget = canvas.Widgets.Single(w => w.Name == "Conduit+ cards");
        System.Collections.IList Cards() => (System.Collections.IList)Field(widget, "_cards")!;
        void Pump() { for (var i = 0; i < 40; i++) { Application.DoEvents(); Thread.Sleep(2); } }
        // Check straight after sending: Windows knows the real pointer is elsewhere and posts a leave message.
        void Send(int message, Point p) => SendMessage(canvas.Handle, message, message == RightDown ? 2 : 0, (p.Y << 16) | p.X);
        void Move(Point p) => Send(MouseMove, p);
        ContextMenuStrip? Menu() => widget.GetType().GetField("_menu", Members)?.GetValue(widget) as ContextMenuStrip;
        string? Hovered() => display.State.Current.HoverKey;
        bool Contains(Point p) => widget.Contains(p, canvas.Viewport.UnprojectPoint(p));
        Pump();
        Check(Cards().Count == 1, "One card is published on the canvas.");
        if (Cards().Count == 0) throw new InvalidOperationException("No pinned card. " + display.Notices());
        var body = (Rect2)Property(Property(Cards()[0]!, "Transform")!, "Body")!;
        var unit = canvas.DeviceDpi / 96d;
        var hit = CardMeasure.Hits(display.State.Specs[0], Theme.Paper).First(h => h.Key == "B");
        Point row = new((int)(body.X + (hit.X + hit.W / 2) * unit), (int)(body.Y + (hit.Y + hit.H / 2) * unit)), empty = new(1200, 1400);

        Move(row); Check(Hovered() == "B", "Moving over a row hovers it.");
        Move(row); Move(empty); Check(Hovered() is null, "Leaving a card for the canvas ends its hover.");

        Move(row); canvas.ActiveInteraction = new Busy(canvas);
        Move(row); Check(Hovered() is null, "Another tool's canvas interaction ends the hover.");
        canvas.ActiveInteraction = null;

        // A right-click belongs to the card from press to release, whatever lies under it.
        var slider = new Grasshopper.Kernel.Special.GH_NumberSlider(); var under = new Under(slider); slider.Attributes = under;
        first.AddObject(slider, false); under.Bounds = new(canvas.Viewport.UnprojectPoint(new PointF(row.X - 40, row.Y - 40)), new(80 / canvas.Viewport.Zoom, 80 / canvas.Viewport.Zoom)); Pump();
        Check(ReferenceEquals(first.FindAttribute(canvas.Viewport.UnprojectPoint(row), false), under), "The probe object lies under the card.");
        Send(RightDown, row); Move(row); Send(RightUp, row);
        // Windows closes the menu at once here, because this process is never in front. Ask the widget which one it opened.
        var menu = Menu(); CloseMenus();
        Check(menu?.Items[0].Text == "Copy card as image", "A right-click opens the card's menu.");
        Check(under.Releases == 0 && canvas.ActiveWidget is null, "The object under a card never sees the right-click's release.");
        Send(RightDown, row); Send(RightUp, empty);
        Check(ReferenceEquals(menu, Menu()) && canvas.ActiveWidget is null, "Releasing off the card opens no menu.");
        Send(RightDown, row); canvas.Document = second; Pump(); Send(RightUp, row);
        Check(ReferenceEquals(menu, Menu()) && canvas.ActiveWidget is null, "Switching tabs drops a pending right-click.");
        CloseMenus(); canvas.Document = first; Pump(); first.RemoveObject(slider, false); Pump();

        // Panel+ open menus and Draw rely on both halves of this.
        var peer = new Peer(); canvas.Widgets.Add(peer);
        Check(!Contains(row), "Cards yield to any other visible widget that contains the point.");
        peer.Test = (p, c) => !widget.Contains(p, c);
        Check(!Contains(row), "A peer that asks back does not recurse.");
        peer.Visible = false; Check(Contains(row), "A hidden widget does not block cards.");
        peer.Visible = true; peer.Test = (_, _) => throw new InvalidOperationException("peer failure");
        var survived = Contains(row);
        Check(survived && widget.Visible && Cards().Count == 1, "A failing peer widget does not withdraw the cards. " + display.Notices());
        canvas.Widgets.Remove(peer);

        if (widget.Visible)
        {
            Move(row); canvas.Document = second; Pump();
            Check(Cards().Count == 0 && Hovered() is null && canvas.ActiveWidget is null && !canvas.Capture, "Switching tabs withdraws cards, hover and capture.");
            canvas.Document = null; CanvasOverlayHost.Publish(display); Pump();
            Check(widget.Visible, "A canvas without a document keeps the widget healthy. " + display.Notices());
            canvas.Document = first; Pump();
            Check(Cards().Count == 1, "Returning to the tab shows the cards again.");
            first.Context = GH_DocumentContext.Close; Pump();
            Check(Cards().Count == 0, "Closing the document withdraws its cards.");
            first.Context = GH_DocumentContext.Loaded; Pump();
        }
        // One canvas closing must leave the other canvas's cards alone.
        using var other = new GH_Canvas { Size = new(2400, 1600) }; _ = other.Handle; Pump();
        var widgets = (System.Collections.IDictionary)Field(service, "_widgets")!;
        Check(widgets.Count == 2, "Each canvas has one widget.");
        canvas.Document = null; canvas.Dispose();
        Check(widgets.Count == 1 && !other.Widgets.Single(w => w.Name == "Conduit+ cards").Equals(widget) && Field(widget, "_canvas") is null, $"A disposed canvas releases only its own widget; {widgets.Count} left, canvas released: {Field(widget, "_canvas") is null}.");
        service.Dispose();
        Check(widgets.Count == 0 && !Subscribed(typeof(CanvasOverlayHost), "Changed", service) && !Subscribed(typeof(GH_Canvas), "WidgetListCreated", service) &&
            !Subscribed(typeof(Grasshopper.Instances), "CanvasCreated", service), "Shutdown releases every static subscription.");
        Check(!other.Widgets.Single(w => w.Name == "Conduit+ cards").Visible, "The widget left behind after shutdown is inert.");
        CanvasOverlayHost.Remove(display);
        foreach (var failure in failures) Console.WriteLine("FAIL: " + failure);
        Console.WriteLine($"Widget compatibility: {passed} passed, {failures.Count} failed.");
        if (failures.Count > 0) throw new InvalidOperationException("Widget compatibility checks failed.");
    }

    /// <summary>A ViewCapture made the way HopperCode (or any script) makes one, without ConduitPlusCapture.</summary>
    internal static void ExternalCapture(RhinoDoc doc, RhinoView view, string size)
    {
        var parts = size.Split('x').Select(int.Parse).ToArray();
        var theme = Theme.Paper with { Surface = "#FF00FF", Shadow = false };
        CardSpec Card(string id, Slot slot) => new() { Id = id, Kind = CardKind.Text, Text = id, Width = 300, WiredSlot = slot };
        OverlayManager.Set(doc, view, Guid.NewGuid(), [Card("a", Slot.Tl), Card("b", Slot.Br)], theme: theme);
        var probe = new Probe { Enabled = true };
        var source = view.MainViewport.Size;
        // The ViewCapture instance other tools use returns nothing for a view without a window; this draws the same conduits.
        using var settings = new ViewCaptureSettings(view, new Size(parts[0], parts[1]), 96) { RasterMode = true };
        using var image = ViewCapture.CaptureToBitmap(settings)
            ?? throw new InvalidOperationException("No bitmap.");
        probe.Enabled = false;
        Console.WriteLine($"View {source.Width}x{source.Height}, capture {image.Width}x{image.Height}. {probe.Seen}");
        image.Save(Path.Combine(Environment.GetEnvironmentVariable("CONDUITPLUS_RESULTS") ?? ".", $"external-{size}.png"), ImageFormat.Png);
        var columns = new List<int>(); var rows = new List<int>();
        for (var y = 0; y < image.Height; y += 2)
            for (var x = 0; x < image.Width; x += 2)
                if (image.GetPixel(x, y) is { R: 255, G: 0, B: 255 }) { columns.Add(x); rows.Add(y); }
        if (columns.Count == 0) throw new InvalidOperationException("The capture has no cards.");
        // The same margin on every side means both corner cards are whole and anchored to the picture.
        int left = columns.Min(), right = image.Width - 1 - columns.Max(), top = rows.Min(), bottom = image.Height - 1 - rows.Max();
        Console.WriteLine($"Card margins: left {left}, right {right}, top {top}, bottom {bottom}.");
        if (left < 2 || Math.Abs(left - right) > 6 || top < 2 || bottom < 2)
            throw new InvalidOperationException("Cards are cropped or not anchored to the captured picture.");
        Console.WriteLine("External capture passed.");
    }

    private sealed class Probe : DisplayConduit
    {
        internal string Seen = "";
        protected override void DrawForeground(DrawEventArgs e)
        {
            if (!e.Display.IsInViewCapture) return;
            e.Viewport.GetScreenPort(out var l, out var r, out var b, out var t, out _, out _);
            Seen += $"[port {l},{t}..{r},{b}; Viewport.Size {e.Viewport.Size}; bounds {e.Viewport.Bounds}; frame buffer {e.Display.FrameBuffer?.Size.ToString() ?? "-"}]";
        }
    }

    private sealed class Display(GH_Document document) : ICanvasOverlayDisplay
    {
        private readonly Dictionary<string, string> _notices = [];
        public Guid OwnerId { get; } = Guid.NewGuid();
        public object? Document => document;
        public CanvasCardState State { get; } = Create();
        public Theme Theme => Theme.Paper;
        public bool Disabled => false;
        public bool CardsVisible => true;
        public bool BrushEnabled => true;
        public void SetNotice(string kind, string? message, bool error = false) { if (message is null) _notices.Remove(kind); else _notices[kind] = message; }
        internal string Notices() => string.Join("; ", _notices.Values);
        private static CanvasCardState Create()
        {
            var state = new CanvasCardState("canvas-pinned", retainSlots: true);
            state.ReplaceCards([new CardSpec { Id = "bar", Kind = CardKind.Bar, Title = "Bars", Values = [1, 2, 3], Labels = ["A", "B", "C"], Keys = ["A", "B", "C"], Width = 300 }]);
            return state;
        }
    }
    private sealed class Under(Grasshopper.Kernel.Special.GH_NumberSlider owner) : Grasshopper.Kernel.GH_Attributes<Grasshopper.Kernel.Special.GH_NumberSlider>(owner)
    {
        internal int Releases;
        protected override void Layout() { }
        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel) { }
        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e) { Releases++; return GH_ObjectResponse.Handled; }
    }
    private static void CloseMenus()
    {
        foreach (var menu in ((System.Collections.IEnumerable)typeof(ToolStripManager).GetProperty("ToolStrips", Members)!.GetValue(null)!).OfType<ToolStripDropDown>().Where(m => m.Visible).ToArray()) menu.Close();
    }
    private sealed class Peer : GH_Widget
    {
        internal Func<Point, PointF, bool> Test = (_, _) => true;
        public override string Name => "Peer";
        public override string Description => "Stands in for another plug-in's widget";
        public override Bitmap Icon_24x24 => null!;
        public override bool Visible { get; set; } = true;
        public override void Render(GH_Canvas canvas) { }
        public override bool Contains(Point control, PointF canvas) => Test(control, canvas);
    }
    private sealed class Busy(GH_Canvas canvas) : Grasshopper.GUI.Canvas.Interaction.GH_AbstractInteraction(canvas, new GH_CanvasMouseEvent(canvas.Viewport, new MouseEventArgs(MouseButtons.None, 0, 0, 0, 0)));

    private static object? Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target);
    private static object? Property(object target, string name) => target.GetType().GetProperty(name, Members)!.GetValue(target);
    private static bool Subscribed(Type type, string name, object target) =>
        ((type.GetField(name, Members) ?? type.GetField(name + "Event", Members))?.GetValue(null) as Delegate)?.GetInvocationList().Any(d => ReferenceEquals(d.Target, target)) == true;
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
