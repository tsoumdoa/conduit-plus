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

internal sealed class TitleInputVisibility
{
    private const string ArchiveKey = "HiddenInputs";
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    private GH_Component? _component;

    public TitleInputVisibility(bool compactTitle = false)
    {
        if (compactTitle) _hidden.UnionWith(["Background", "Colour", "Fill", "Style"]);
    }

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
        foreach (var parameter in component.Params.Input.Take(fixedCount))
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

        if (fixedCount > 0) target.Items.Add(new ToolStripSeparator());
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

    public IGH_Attributes CreateAttributes(GH_Component component)
    {
        _component = component;
        component.Params.ParameterSourcesChanged -= SourcesChanged;
        component.Params.ParameterSourcesChanged += SourcesChanged;
        return new ComponentAttributes(component, this);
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

    public void Read(GH_IReader reader)
    {
        _hidden.Clear();
        string names = "";
        if (reader.TryGetString(ArchiveKey, ref names))
            _hidden.UnionWith(names.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        RefreshLayout();
    }

    public void Write(GH_IWriter writer) =>
        writer.SetString(ArchiveKey, string.Join("\n", _hidden.Order(StringComparer.Ordinal)));

    private sealed class InputAttributes(IGH_Param parameter, IGH_Attributes parent, TitleInputVisibility visibility)
        : GH_LinkedParamAttributes(parameter, parent)
    {
        private bool Visible => visibility.IsVisible(Owner);
        public GH_StateTagList? CompactTags { get; set; }

        public override bool HasInputGrip => Visible && base.HasInputGrip;
        public override bool IsPickRegion(PointF point) => Visible && base.IsPickRegion(point);
        public override bool IsPickRegion(RectangleF box, GH_PickBox method) =>
            Visible && base.IsPickRegion(box, method);

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            if (!Visible) return;
            if (CompactTags is null)
            {
                base.SetupTooltip(point, e);
                return;
            }

            CompactTags.TooltipSetup(point, e);
            if (e.Valid) return;
            e.Title = Owner.Name == Owner.NickName ? Owner.Name : $"{Owner.Name} ({Owner.NickName})";
            e.Text = Owner.Description;
            e.Description = Owner.InstanceDescription;
            e.Icon = Owner.Icon_24x24;
        }
    }

    private sealed class ComponentAttributes(GH_Component component, TitleInputVisibility visibility)
        : GH_ComponentAttributes(component)
    {
        private IGH_Param[] _visibleInputs = [];
        private GH_StateTagList[] _outputTags = [];

        private void EnsureInputAttributes()
        {
            foreach (var parameter in Owner.Params.Input)
            {
                if (parameter.Attributes is InputAttributes attributes) attributes.Parent = this;
                else parameter.Attributes = new InputAttributes(parameter, this, visibility);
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
            EnsureInputAttributes();
            _visibleInputs = Owner.Params.Input.Where(visibility.IsVisible).ToArray();
            foreach (var parameter in Owner.Params.Input)
                ((InputAttributes)parameter.Attributes).CompactTags = null;

            if (_visibleInputs.Length == Owner.Params.Input.Count)
            {
                _outputTags = [];
                base.Layout();
                return;
            }

            Pivot = GH_Convert.ToPoint(Pivot);
            var height = Math.Max(24, 20 * Math.Max(_visibleInputs.Length, Owner.Params.Output.Count));
            if (!IsIconMode(Owner.IconDisplayMode))
                height = Math.Max(height, GH_Convert.ToSize(GH_FontServer.MeasureString(
                    Owner.NickName, GH_FontServer.LargeAdjusted)).Width + 6);
            m_innerBounds = GH_Convert.ToRectangle(new RectangleF(Pivot.X - 12, Pivot.Y - height / 2f, 24, height));

            foreach (var parameter in Owner.Params.Input.Where(input => !visibility.IsVisible(input)))
            {
                parameter.Attributes.Bounds = RectangleF.Empty;
                parameter.Attributes.Pivot = Pivot;
            }

            LayoutVisibleInputs();
            LayoutOutputParams(Owner, m_innerBounds);
            LayoutOutputTags();
            var bounds = m_innerBounds;
            foreach (var parameter in _visibleInputs.Concat(Owner.Params.Output))
                bounds = RectangleF.Union(bounds, parameter.Attributes.Bounds);
            bounds.Inflate(2, 2);
            Bounds = bounds;
        }

        private static int ColumnWidth(IEnumerable<IGH_Param> parameters) => Math.Max(12, 6 + parameters
            .Select(parameter => GH_FontServer.StringWidth(parameter.NickName, GH_FontServer.StandardAdjusted))
            .DefaultIfEmpty(0).Max());

        private void LayoutVisibleInputs()
        {
            if (_visibleInputs.Length == 0) return;
            var columnWidth = ColumnWidth(_visibleInputs);
            var cellHeight = m_innerBounds.Height / _visibleInputs.Length;
            var x = m_innerBounds.Left - columnWidth;
            var left = x;
            for (var i = 0; i < _visibleInputs.Length; i++)
            {
                var parameter = _visibleInputs[i];
                var attributes = (InputAttributes)parameter.Attributes;
                var y = m_innerBounds.Top + i * cellHeight;
                var labelBounds = GH_Convert.ToRectangle(new RectangleF(x, y, columnWidth - 3, cellHeight));
                var tags = parameter.StateTags;
                tags.Layout(labelBounds, GH_StateTagLayoutDirection.Left);
                attributes.CompactTags = tags;
                attributes.Pivot = new PointF(x + columnWidth / 2f, y + cellHeight / 2f);
                attributes.Bounds = tags.Count == 0 ? labelBounds : RectangleF.Union(labelBounds, tags.BoundingBox);
                left = Math.Min(left, attributes.Bounds.Left);
            }
            foreach (var parameter in _visibleInputs)
            {
                var bounds = parameter.Attributes.Bounds;
                parameter.Attributes.Bounds = RectangleF.FromLTRB(left, bounds.Top, bounds.Right, bounds.Bottom);
            }
        }

        private void LayoutOutputTags()
        {
            var outputWidth = ColumnWidth(Owner.Params.Output);
            _outputTags = Owner.Params.Output.Select(output =>
            {
                var bounds = output.Attributes.Bounds;
                bounds.Width = outputWidth;
                var tags = output.StateTags;
                tags.Layout(GH_Convert.ToRectangle(bounds), GH_StateTagLayoutDirection.Right);
                return tags;
            }).ToArray();
        }

        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel)
        {
            if (_visibleInputs.Length == Owner.Params.Input.Count)
            {
                base.Render(canvas, graphics, channel);
                return;
            }

            if (channel == GH_CanvasChannel.Wires)
            {
                foreach (var parameter in _visibleInputs)
                    parameter.Attributes.RenderToCanvas(canvas, channel);
                return;
            }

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
            if (onScreen)
            {
                // Native capsules draw grips before the body covers their inner halves.
                using var grips = GH_Capsule.CreateCapsule(Bounds, palette);
                foreach (var parameter in _visibleInputs)
                    grips.AddInputGrip(parameter.Attributes.InputGrip.Y);
                foreach (var parameter in Owner.Params.Output)
                    grips.AddOutputGrip(parameter.Attributes.OutputGrip.Y);
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                if (style.Fill.A < byte.MaxValue) grips.RenderEngine.RenderGrips_Alternative(graphics);
                else grips.RenderEngine.RenderGrips(graphics);
            }

            RenderComponentCapsule(canvas, graphics, drawComponentBaseBox: true, drawComponentNameBox: true,
                drawJaggedEdges: true, drawParameterGrips: false, drawParameterNames: false, drawZuiElements: false);
            if (onScreen) RenderLabels(canvas, graphics, style);
        }

        private void RenderLabels(GH_Canvas canvas, Graphics graphics, GH_PaletteStyle style)
        {
            var alpha = GH_Canvas.ZoomFadeLow;
            if (alpha < 5) return;
            canvas.SetSmartTextRenderingHint();
            using var brush = new SolidBrush(Color.FromArgb(alpha, style.Text));
            foreach (var input in _visibleInputs)
            {
                graphics.DrawString(input.NickName, GH_FontServer.StandardAdjusted, brush,
                    input.Attributes.Bounds, GH_TextRenderingConstants.FarCenter);
                ((InputAttributes)input.Attributes).CompactTags?.RenderStateTags(graphics);
            }

            for (var i = 0; i < Owner.Params.Output.Count; i++)
            {
                var output = Owner.Params.Output[i];
                graphics.DrawString(output.NickName, GH_FontServer.StandardAdjusted, brush,
                    output.Attributes.Bounds, GH_TextRenderingConstants.NearCenter);
                _outputTags[i].RenderStateTags(graphics);
            }
        }
    }
}
