using Grasshopper.Kernel;

namespace ConduitPlus.Grasshopper;

/// <summary>Standard GH preview controls for displays with no geometry outputs.</summary>
public abstract class PreviewDisplayComponent(string name, string nickname, string description, params string[] hiddenInputs)
    : ConduitComponent(name, nickname, description, "Conduit+", "Display", hiddenInputs), IGH_PreviewObject
{
    public override bool IsPreviewCapable => true;

    // GH 8.20's non-overridable Hidden setter stores the flag but emits no event. In particular,
    // GH_HiddenAction (native undo/redo) sets IGH_PreviewObject.Hidden without ObjectChanged.
    // Reimplement that interface property while retaining GH's storage, archive and shading.
    public new bool Hidden
    {
        get => base.Hidden;
        set
        {
            if (base.Hidden == value) return;
            base.Hidden = value;
            NotifyPreview();
        }
    }

    // Backstop for any path that sets Hidden through a GH_Component-typed reference (the
    // sealed base setter) but still expires preview, as GH's own preview commands do.
    private bool? _notifiedHidden;
    public override void ExpirePreview(bool redraw)
    {
        base.ExpirePreview(redraw);
        if (_notifiedHidden is { } seen && seen != base.Hidden) NotifyPreview();
    }
    private void NotifyPreview()
    {
        _notifiedHidden = base.Hidden;
        OnObjectChanged(GH_ObjectEventType.Preview);
    }
    public override void AddedToDocument(GH_Document document) { _notifiedHidden = base.Hidden; base.AddedToDocument(document); }
}
