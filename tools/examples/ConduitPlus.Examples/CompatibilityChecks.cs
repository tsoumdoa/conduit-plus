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
    private const int MouseMove = 0x200, LeftUp = 0x202, RightDown = 0x204, RightUp = 0x205;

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
        // Hovering schedules a rebuild. Finish it, so only the leave can end the hover.
        CanvasOverlayHost.Invalidate(); Pump(); Move(row); var hovered = Hovered() == "B";
        var repainted = false; void Repainted(object? sender, InvalidateEventArgs e) => repainted = true;
        canvas.Invalidated += Repainted; Move(empty); canvas.Invalidated -= Repainted;
        Check(hovered && Hovered() is null && repainted, "Leaving a card for the canvas ends its hover and repaints it.");

        Move(row); canvas.ActiveInteraction = new Busy(canvas);
        Move(row); Check(Hovered() is null, "Another tool's canvas interaction ends the hover.");
        canvas.ActiveInteraction = null;

        CanvasOverlayHost.Invalidate(); Pump(); Move(row); hovered = Hovered() == "B";
        SendMessage(canvas.Handle, MouseMove, 1, (row.Y << 16) | row.X); // The left button is down, dragging something else.
        Check(hovered && Hovered() is null, "Dragging across a card ends its hover.");

        // A right-click belongs to the card from press to release, whatever lies under it.
        var slider = new Grasshopper.Kernel.Special.GH_NumberSlider(); var under = new Under(slider); slider.Attributes = under;
        first.AddObject(slider, false); under.Bounds = new(canvas.Viewport.UnprojectPoint(new PointF(row.X - 40, row.Y - 40)), new(80 / canvas.Viewport.Zoom, 80 / canvas.Viewport.Zoom)); Pump();
        Check(ReferenceEquals(first.FindAttribute(canvas.Viewport.UnprojectPoint(row), false), under), "The probe object lies under the card.");
        Send(RightDown, row); Move(row); Send(RightUp, row);
        // Windows closes the menu at once here, because this process is never in front. Ask the widget which one it opened.
        var menu = Menu(); Menu()?.Close();
        Check(menu?.Items[0].Text == "Copy card as image", "A right-click opens the card's menu.");
        Check(under.Releases == 0 && canvas.ActiveWidget is null, "The object under a card never sees the right-click's release.");
        Send(RightDown, row); Send(RightUp, empty);
        Check(ReferenceEquals(menu, Menu()) && canvas.ActiveWidget is null, "Releasing off the card opens no menu.");
        // A solve republishes the display while the button is down.
        Send(RightDown, row); CanvasOverlayHost.Publish(display); widget.GetType().GetMethod("Changed", Members)!.Invoke(widget, [true]); Send(RightUp, row);
        Check(under.Releases == 0 && ReferenceEquals(menu, Menu()) && canvas.ActiveWidget is null, "A solve during a right-click cancels the menu but keeps the release."); Pump();
        Send(RightDown, row); Send(LeftUp, row); Send(RightUp, row);
        Check(under.Releases == 0 && canvas.ActiveWidget is null, "Another button's release does not end a right-click."); Menu()?.Close(); Pump();
        // SendMessage does not set the physical left button. Seed the same accepted press as a
        // real drag, then dispatch the second button and both releases through the canvas.
        var otherDisplay = new Display(first);
        CanvasOverlayHost.Publish(otherDisplay); Pump();
        var controller = (CardInteractionController)Field(widget, "_interaction")!;
        foreach (var rightFirst in new[] { true, false })
        {
            var frame = (CardInteractionFrame)widget.GetType().GetMethod("Frame", Members)!.Invoke(widget, [display])!;
            var origin = frame.Cards.Single().Bounds;
            var destination = ((CardInteractionFrame)widget.GetType().GetMethod("Frame", Members)!.Invoke(widget, [otherDisplay])!).Cards.Single().Bounds;
            Point target = new((int)((destination.X + 10) * unit), (int)((destination.Y + 10) * unit));
            var press = controller.Down(frame, new(origin.X + 10, origin.Y + 10), new(), CardModifiers.None, consumeBody: true);
            Check(press.Response == CardResponse.Capture, "The first display owns the drag.");
            widget.GetType().GetField("_gestureOwner", Members)!.SetValue(widget, display);
            widget.GetType().GetField("_gestureFrame", Members)!.SetValue(widget, frame);
            canvas.ActiveWidget = widget; canvas.Capture = true;
            var previousMenu = Menu();
            Send(RightDown, target);
            Check(!controller.Active && controller.OwnsRelease && ReferenceEquals(Field(widget, "_gestureOwner"), display),
                "A second press cancels against the original display, even over another card.");
            Send(rightFirst ? RightUp : LeftUp, target);
            Check(canvas.ActiveWidget == widget, "The first release does not give up the second button.");
            Send(rightFirst ? LeftUp : RightUp, target);
            Check(canvas.ActiveWidget is null && !controller.OwnsRelease && ReferenceEquals(previousMenu, Menu()),
                "A chord consumes both releases without opening a menu.");
        }
        CanvasOverlayHost.Remove(otherDisplay); Pump();
        Send(RightDown, row); canvas.Document = second; Send(RightUp, row);
        Check(Menu() is null && canvas.ActiveWidget is null, "Switching tabs drops a pending right-click and the old document's menu.");
        Menu()?.Close(); canvas.Document = first; Pump(); first.RemoveObject(slider, false); Pump();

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

        var broken = new BrokenFixed(); canvas.Widgets.Add(broken); CanvasOverlayHost.Invalidate(); Pump();
        Check(widget.Visible && Cards().Count == 1 && display.Notices().Length == 0, "A failing docked widget does not withdraw the cards. " + display.Notices());
        canvas.Widgets.Remove(broken); Pump();

        if (widget.Visible)
        {
            Move(row); canvas.Document = second; Pump();
            Check(Cards().Count == 0 && Hovered() is null && canvas.ActiveWidget is null && !canvas.Capture, "Switching tabs withdraws cards, hover and capture.");
            // A component in no document reports the same null document as an empty canvas.
            var orphan = new Orphan(display); canvas.Document = null; CanvasOverlayHost.Publish(orphan); Pump();
            CanvasOverlayHost.Remove(orphan);
            Check(widget.Visible && Cards().Count == 0, "A canvas without a document keeps the widget healthy. " + display.Notices());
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
    internal static void ExternalCapture(RhinoDoc doc, RhinoView view, string size, bool resized)
    {
        var parts = size.Split('x').Select(int.Parse).ToArray();
        var theme = Theme.Paper with { Surface = "#FF00FF", Shadow = false };
        CardSpec Card(string id, Slot slot) => new() { Id = id, Kind = CardKind.Text, Text = id, Width = 300, WiredSlot = slot };
        var wash = new Wash();
        var order = Environment.GetEnvironmentVariable("CONDUITPLUS_TEST_WASH");
        if (order == "first") wash.Enabled = true;
        OverlayManager.Set(doc, view, Guid.NewGuid(), [Card("a", Slot.Tl), Card("b", Slot.Br)], theme: theme);
        if (order == "last") wash.Enabled = true;
        var session = ((Array)typeof(OverlayManager).GetMethod("InView", Members)!.Invoke(null, [doc, view])!).GetValue(0)!;
        var placed = (CardLayout[])typeof(OverlayManager).GetMethod("Placements", Members)!.Invoke(null, [session, false, null])!;
        if (!placed.Select(c => c.Id).Order().SequenceEqual(["a", "b"])) throw new InvalidOperationException("The view did not place both cards.");
        var source = view.MainViewport.Size;
        // A capture right after a resize uses the layout that has not settled yet.
        if (resized) view.MainViewport.Size = new(640, 360);
        var probe = new Probe { Enabled = true };
        // The ViewCapture instance other tools use returns nothing for a view without a window. This draws the same conduits;
        // raster mode would leave foreground bitmaps out here.
        using var settings = new ViewCaptureSettings(view, new Size(parts[0], parts[1]), 96);
        using var image = ViewCapture.CaptureToBitmap(settings)
            ?? throw new InvalidOperationException("No bitmap.");
        probe.Enabled = false; wash.Enabled = false;
        Console.WriteLine($"View {source.Width}x{source.Height}, capture {image.Width}x{image.Height}. {probe.Seen}");
        var folder = Environment.GetEnvironmentVariable("CONDUITPLUS_RESULTS") ?? "."; Directory.CreateDirectory(folder);
        image.Save(Path.Combine(folder, $"external-{size}{(resized ? "-resized" : "")}.png"), ImageFormat.Png);
        // Rhino's own picture size reached the conduits, at the size asked for.
        if (image.Width != parts[0] || image.Height != parts[1] || !probe.Seen.EndsWith($"port {parts[0]}x{parts[1]}"))
            throw new InvalidOperationException("The capture or its screen port has another size.");
        if (order is "first" or "last" && !wash.Drawn)
            throw new InvalidOperationException("The isolation wash never ran.");
        var scale = Math.Min((double)parts[0] / source.Width, (double)parts[1] / source.Height);
        foreach (var card in placed)
        {
            var end = card.Id == "b";
            var x = end ? image.Width - (source.Width - card.X) * scale : card.X * scale; var y = end ? image.Height - (source.Height - card.Y) * scale : card.Y * scale;
            var found = Magenta(image, end);
            Console.WriteLine($"Card {card.Id}: expected {x:0},{y:0} {card.W * scale:0}x{card.H * scale:0}, drawn {found}.");
            if (Math.Abs(found.Left - x) > 5 || Math.Abs(found.Top - y) > 5 || Math.Abs(found.Right - x - card.W * scale) > 5 || Math.Abs(found.Bottom - y - card.H * scale) > 5)
                throw new InvalidOperationException($"Card {card.Id} is cropped, missing, resized or away from its corner.");
        }
        Console.WriteLine("External capture passed.");
    }

    private static Rectangle Magenta(Bitmap image, bool end)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var y = end ? image.Height / 2 : 0; y < (end ? image.Height : image.Height / 2); y++)
            for (var x = end ? image.Width / 2 : 0; x < (end ? image.Width : image.Width / 2); x++)
                if (image.GetPixel(x, y) is { R: 255, G: 0, B: 255 }) { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y); }
        return right < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    // Stand-in for DittoHopper isolation. Exercise both orders without installing a second plug-in.
    private sealed class Wash : DisplayConduit
    {
        public bool Drawn;
        protected override void PostDrawObjects(DrawEventArgs e)
        {
            Drawn = true;
            e.Display.PushDepthWriting(false);
            try
            {
                e.Display.PushDepthTesting(false);
                try { e.Display.Draw2dRectangle(e.Viewport.Bounds, Color.Transparent, 0, Color.FromArgb(205, Color.Gray)); }
                finally { e.Display.PopDepthTesting(); }
            }
            finally { e.Display.PopDepthWriting(); }
        }
    }
    private sealed class Probe : DisplayConduit
    {
        internal string Seen = "";
        protected override void DrawForeground(DrawEventArgs e)
        {
            if (!e.Display.IsInViewCapture) return;
            e.Viewport.GetScreenPort(out var l, out var r, out var b, out var t, out _, out _);
            Seen += $"; port {Math.Abs(r - l)}x{Math.Abs(b - t)}";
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
    private sealed class Orphan(ICanvasOverlayDisplay inner) : Grasshopper.Kernel.Special.GH_NumberSlider, ICanvasOverlayDisplay
    {
        public Guid OwnerId { get; } = Guid.NewGuid();
        public object? Document => null;
        public CanvasCardState State => inner.State;
        public Theme Theme => inner.Theme;
        public bool Disabled => false;
        public bool CardsVisible => true;
        public bool BrushEnabled => true;
        public void SetNotice(string kind, string? message, bool error = false) => inner.SetNotice(kind, message, error);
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
    private sealed class BrokenFixed : GH_CanvasWidget_FixedObject
    {
        public override string Name => "Broken";
        public override string Description => "A docked widget that fails";
        public override Bitmap Icon_24x24 => null!;
        public override bool Visible { get => true; set { } }
        public override Size Size => throw new InvalidOperationException("docked failure");
        public override SizeF Ratio { get => new(1, 1); set { } }
        public override int Padding => 0;
        public override bool Contains(Point control, PointF canvas) => false;
        protected override void Render_Internal(GH_Canvas canvas, Point controlAnchor, PointF canvasAnchor, Rectangle controlFrame, RectangleF canvasFrame) { }
    }
    private sealed class Busy(GH_Canvas canvas) : Grasshopper.GUI.Canvas.Interaction.GH_AbstractInteraction(canvas, new GH_CanvasMouseEvent(canvas.Viewport, new MouseEventArgs(MouseButtons.None, 0, 0, 0, 0)));

    private static object? Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target);
    private static object? Property(object target, string name) => target.GetType().GetProperty(name, Members)!.GetValue(target);
    private static bool Subscribed(Type type, string name, object target) =>
        ((type.GetField(name, Members) ?? type.GetField(name + "Event", Members))?.GetValue(null) as Delegate)?.GetInvocationList().Any(d => ReferenceEquals(d.Target, target)) == true;
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
