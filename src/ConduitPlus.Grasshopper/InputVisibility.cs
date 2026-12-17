using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Attributes;

namespace ConduitPlus.Grasshopper;

internal sealed class InputVisibility
{
    private const string ArchiveKey = "HiddenInputs";
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    private GH_Component? _component;

    public InputVisibility(params string[] hiddenInputs) => _hidden.UnionWith(hiddenInputs);

    private static bool CanToggle(IGH_Param parameter) => parameter.Optional && parameter.SourceCount == 0;

    public bool IsVisible(IGH_Param parameter) => !CanToggle(parameter) || !_hidden.Contains(parameter.Name);

    public void SetVisible(IGH_Param parameter, bool visible)
    {
        if (!CanToggle(parameter) || IsVisible(parameter) == visible) return;
        ApplyVisibility(parameter.Name, visible);
        RefreshLayout();
    }

    public void AppendMenu(GH_Component component, ToolStripDropDown target, int fixedCount)
    {
        var parameters = component.Params.Input.Take(fixedCount).Where(parameter => parameter.Optional).ToArray();
        foreach (var parameter in parameters)
        {
            var item = new ToolStripMenuItem(parameter.Name)
            {
                Checked = IsVisible(parameter),
                Enabled = CanToggle(parameter),
                ToolTipText = IsVisible(parameter)
                    ? "Hide this input on the canvas. Its stored values still apply."
                    : "Show this input on the canvas."
            };
            item.Click += (_, _) => ChangeVisibility([parameter], !IsVisible(parameter), $"Toggle {parameter.Name} input");
            target.Items.Add(item);
        }

        if (parameters.Length > 0) target.Items.Add(new ToolStripSeparator());
        AddBulkToggle("Hide unwired inputs", false);
        AddBulkToggle("Show all inputs", true);

        void AddBulkToggle(string label, bool visible)
        {
            var item = new ToolStripMenuItem(label)
            {
                Enabled = component.Params.Input.Any(input => CanToggle(input) && IsVisible(input) != visible),
                ToolTipText = visible
                    ? "Show all registered inputs on the canvas."
                    : "Hide unwired inputs on the canvas. Their stored values still apply."
            };
            item.Click += (_, _) => ChangeVisibility(component.Params.Input, visible, label);
            target.Items.Add(item);
        }

        void ChangeVisibility(IEnumerable<IGH_Param> inputs, bool visible, string undoName)
        {
            var changed = inputs.Where(input => CanToggle(input) && IsVisible(input) != visible).ToArray();
            if (changed.Length == 0) return;
            component.RecordUndoEvent(undoName);
            foreach (var input in changed) ApplyVisibility(input.Name, visible);
            component.OnObjectChanged(GH_ObjectEventType.Options);
            RefreshLayout();
        }
    }

    private void ApplyVisibility(string name, bool visible)
    {
        if (visible) _hidden.Remove(name);
        else _hidden.Add(name);
    }

    public IGH_Attributes CreateAttributes(GH_Component component) => new ComponentAttributes(component, this);

    private void Attach(GH_Component component)
    {
        if (_component == component) return;
        if (_component is not null) _component.Params.ParameterSourcesChanged -= SourcesChanged;
        _component = component;
        component.Params.ParameterSourcesChanged += SourcesChanged;
    }

    private void SourcesChanged(object sender, GH_ParamServerEventArgs e)
    {
        if (_hidden.Contains(e.Parameter.Name)) RefreshLayout();
    }

    private void RefreshLayout()
    {
        if (_component is not { } component) return;
        component.Attributes?.ExpireLayout();
        if (component.OnPingDocument() is { } document && Instances.ActiveCanvas is { } canvas &&
            canvas.Document == document)
            canvas.Invalidate();
    }

    public bool Read(GH_IReader reader)
    {
        _hidden.Clear();
        string names = "";
        var found = reader.TryGetString(ArchiveKey, ref names);
        if (found)
            _hidden.UnionWith(names.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        RefreshLayout();
        return reader.ItemExists(ArchiveKey);
    }

    public void Write(GH_IWriter writer) =>
        writer.SetString(ArchiveKey, string.Join("\n", _hidden.Order(StringComparer.Ordinal)));

    private sealed class InputAttributes(IGH_Param parameter, IGH_Attributes parent, InputVisibility visibility)
        : GH_LinkedParamAttributes(parameter, parent)
    {
        private bool Visible => visibility.IsVisible(Owner);
        public GH_StateTagList? Tags { get; set; }

        public override bool HasInputGrip => Visible && base.HasInputGrip;
        public override bool TooltipEnabled => Visible && base.TooltipEnabled;
        public override bool IsPickRegion(PointF point) => Visible && base.IsPickRegion(point);
        public override bool IsPickRegion(RectangleF box, GH_PickBox method) =>
            Visible && base.IsPickRegion(box, method);

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            if (!Visible) return;
            Tags?.TooltipSetup(point, e);
            if (!e.Valid) base.SetupTooltip(point, e);
        }
    }

    internal class ComponentAttributes : GH_ComponentAttributes
    {
        private readonly InputVisibility _visibility;
        private IGH_Param[] _visibleInputs = [];

        public ComponentAttributes(GH_Component component, InputVisibility visibility) : base(component)
        {
            _visibility = visibility;
            visibility.Attach(component);
        }

        private void EnsureInputAttributes()
        {
            foreach (var parameter in Owner.Params.Input)
            {
                if (parameter.Attributes is InputAttributes attributes) attributes.Parent = this;
                else parameter.Attributes = new InputAttributes(parameter, this, _visibility);
            }
        }

        public override void AppendToAttributeTree(List<IGH_Attributes> attributes)
        {
            // Grasshopper uses this tree to find parameters by ID and assign new IDs on paste.
            EnsureInputAttributes();
            base.AppendToAttributeTree(attributes);
        }

        protected override void Layout()
        {
            Pivot = GH_Convert.ToPoint(Pivot);
            UpdateVisibleInputs();
            m_innerBounds = _visibleInputs.Length == Owner.Params.Input.Count
                ? LayoutComponentBox(Owner)
                : LayoutCompactComponentBox();
            LayoutParameters(m_innerBounds);
            Bounds = BoundsWithParameters(m_innerBounds);
        }

        protected void UpdateVisibleInputs()
        {
            EnsureInputAttributes();
            _visibleInputs = Owner.Params.Input.Where(_visibility.IsVisible).ToArray();
            foreach (var parameter in Owner.Params.Input)
            {
                if (_visibility.IsVisible(parameter)) continue;
                ((InputAttributes)parameter.Attributes).Tags = null;
                parameter.Attributes.Bounds = RectangleF.Empty;
                parameter.Attributes.Pivot = Pivot;
            }
        }

        private RectangleF LayoutCompactComponentBox()
        {
            var height = Math.Max(24, 20 * Math.Max(_visibleInputs.Length, Owner.Params.Output.Count));
            if (!IsIconMode(Owner.IconDisplayMode))
                height = Math.Max(height, GH_Convert.ToSize(GH_FontServer.MeasureString(
                    Owner.NickName, GH_FontServer.LargeAdjusted)).Width + 6);
            return GH_Convert.ToRectangle(new RectangleF(Pivot.X - 12, Pivot.Y - height / 2f, 24, height));
        }

        protected void LayoutParameters(RectangleF componentBox)
        {
            LayoutVisibleInputs(componentBox);
            LayoutOutputParams(Owner, componentBox);
        }

        private void LayoutVisibleInputs(RectangleF componentBox)
        {
            if (_visibleInputs.Length == 0) return;
            var columnWidth = Math.Max(12, 6 + _visibleInputs.Max(parameter =>
                GH_FontServer.StringWidth(parameter.NickName, GH_FontServer.StandardAdjusted)));
            var cellHeight = componentBox.Height / _visibleInputs.Length;
            var x = componentBox.Left - columnWidth;
            var left = float.MaxValue;
            for (var i = 0; i < _visibleInputs.Length; i++)
            {
                var parameter = _visibleInputs[i];
                var attributes = (InputAttributes)parameter.Attributes;
                var y = componentBox.Top + i * cellHeight;
                var labelBounds = GH_Convert.ToRectangle(new RectangleF(x, y, columnWidth - 3, cellHeight));
                var tags = parameter.StateTags;
                attributes.Tags = tags.Count > 0 ? tags : null;
                attributes.Pivot = new PointF(x + columnWidth / 2f, y + cellHeight / 2f);
                attributes.Bounds = labelBounds;
                if (attributes.Tags is not null)
                {
                    tags.Layout(labelBounds, GH_StateTagLayoutDirection.Left);
                    if (!tags.BoundingBox.IsEmpty)
                        attributes.Bounds = RectangleF.Union(labelBounds, tags.BoundingBox);
                }
                left = Math.Min(left, attributes.Bounds.Left);
            }
            foreach (var parameter in _visibleInputs)
            {
                var bounds = parameter.Attributes.Bounds;
                parameter.Attributes.Bounds = RectangleF.FromLTRB(left, bounds.Top, bounds.Right, bounds.Bottom);
            }
        }

        protected RectangleF BoundsWithParameters(RectangleF bounds)
        {
            foreach (var parameter in _visibleInputs.Concat(Owner.Params.Output))
                bounds = RectangleF.Union(bounds, parameter.Attributes.Bounds);
            bounds.Inflate(2, 2);
            return bounds;
        }

        protected void AddVisibleGrips(GH_Capsule capsule)
        {
            foreach (var parameter in _visibleInputs)
                capsule.AddInputGrip(parameter.Attributes.InputGrip.Y);
            foreach (var parameter in Owner.Params.Output)
                capsule.AddOutputGrip(parameter.Attributes.OutputGrip.Y);
        }

        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel)
        {
            if (channel != GH_CanvasChannel.Objects)
            {
                base.Render(canvas, graphics, channel);
                return;
            }

            var palette = GH_CapsuleRenderEngine.GetImpliedPalette(Owner);
            if (palette == GH_Palette.Normal && !Owner.IsPreviewCapable) palette = GH_Palette.Hidden;
            var style = GH_CapsuleRenderEngine.GetImpliedStyle(palette, Selected, Owner.Locked, Owner.Hidden);
            var bounds = Bounds;
            var onScreen = canvas.Viewport.IsVisible(ref bounds, 10);
            var allInputsVisible = _visibleInputs.Length == Owner.Params.Input.Count;
            if (onScreen && !allInputsVisible)
            {
                // Native capsules draw grips before the body covers their inner halves.
                using var grips = GH_Capsule.CreateCapsule(Bounds, palette);
                AddVisibleGrips(grips);
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                if (style.Fill.A < byte.MaxValue) grips.RenderEngine.RenderGrips_Alternative(graphics);
                else grips.RenderEngine.RenderGrips(graphics);
            }

            RenderComponentCapsule(canvas, graphics, drawComponentBaseBox: true, drawComponentNameBox: true,
                drawJaggedEdges: true, drawParameterGrips: allInputsVisible, drawParameterNames: false,
                drawZuiElements: allInputsVisible);
            if (onScreen) RenderVisibleParameters(canvas, graphics, style);
        }

        protected void RenderVisibleParameters(GH_Canvas canvas, Graphics graphics, GH_PaletteStyle style)
        {
            if (GH_Canvas.ZoomFadeLow < 5) return;
            // Native rendering skips zero-width inputs and handles output labels and tags.
            RenderComponentParameters(canvas, graphics, Owner, style);
            foreach (var input in _visibleInputs)
                ((InputAttributes)input.Attributes).Tags?.RenderStateTags(graphics);
        }
    }
}
