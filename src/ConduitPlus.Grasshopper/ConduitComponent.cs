using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper.Kernel;

namespace ConduitPlus.Grasshopper;

public abstract class ConduitComponent(string name, string nickname, string description, string category,
    string subcategory, params string[] hiddenInputs) : GH_Component(name, nickname, description, category, subcategory)
{
    internal InputVisibility InputVisibility { get; } = new(hiddenInputs);
    private protected virtual int InputMenuCount => Params.Input.Count;

    public override void CreateAttributes() => m_attributes = InputVisibility.CreateAttributes(this);

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        var count = InputMenuCount;
        if (!Params.Input.Take(count).Any(parameter => parameter.Optional)) return;
        var inputs = new ToolStripMenuItem("Inputs");
        menu.Items.Add(inputs);
        InputVisibility.AppendMenu(this, inputs.DropDown, count);
    }

    public override bool Write(GH_IWriter writer)
    {
        InputVisibility.Write(writer);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        var result = base.Read(reader);
        var archivedVisibility = InputVisibility.Read(reader);
        if (result && !archivedVisibility)
        {
            CompactPortNames.Upgrade(this);
            Attributes?.ExpireLayout();
        }
        return result;
    }
}
