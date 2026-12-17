using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using ConduitPlus.Core;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;

namespace ConduitPlus.Grasshopper;

internal static class TitleStyleArchive
{
    private const string Key = "TitleStyle";

    public static TitleStyle Read(GH_IReader reader)
    {
        string json = "";
        if (!reader.TryGetString(Key, ref json)) return new TitleStyle();
        try
        {
            var style = JsonSerializer.Deserialize<TitleStyle>(json);
            if (style is not null)
            {
                style.Validate();
                return style;
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { }
        return new TitleStyle();
    }

    public static void Write(GH_IWriter writer, TitleStyle style) =>
        writer.SetString(Key, JsonSerializer.Serialize(style));

    public static string Fill(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";
}

internal static class TitleStyleInputs
{
    private const string InputsKey = "StyleInputs";
    private const string CompactNickNamesKey = "CompactStyleNickNames";

    private sealed record Setting(string Key, string Name, char NickName, Func<IGH_Param> Create,
        Func<TitleStyle, IGH_DataAccess, int, TitleStyle> Read,
        Func<TitleStyle, TitleStyle, TitleStyle> Restore);

    private static readonly Setting[] Settings =
    [
        .. TextSettings("Title", s => s.Title, (s, v) => s with { Title = v }),
        .. TextSettings("Subtitle", s => s.Subtitle, (s, v) => s with { Subtitle = v }),
        .. TextSettings("Description", s => s.Description, (s, v) => s with { Description = v }),
        Number("SubtitleGap", "Subtitle gap", 'G', s => s.SubtitleGap, (s, v) => s with { SubtitleGap = v }),
        Number("DescriptionGap", "Description gap", 'G', s => s.DescriptionGap, (s, v) => s with { DescriptionGap = v }),
        Number("Padding", "Padding", 'U', s => s.Padding, (s, v) => s with { Padding = v }),
        SettingFor<string, Color, Param_Colour>("Fill", "Fill", 'F', s => s.Fill, (s, v) => s with { Fill = v }, TitleStyleArchive.Fill),
        SettingFor<TitleAlignment?, string, Param_TextOption>("Alignment", "Alignment", 'A', s => s.Alignment,
            (s, v) => s with { Alignment = v }, ParseOption<TitleAlignment>, OptionParameter<TitleAlignment>)
    ];

    public static TitleStyle Apply(GH_Component component, IGH_DataAccess da, int start, TitleStyle style)
    {
        for (var i = start; i < component.Params.Input.Count; i++)
            style = FindSetting(component.Params.Input[i]).Read(style, da, i);
        return style;
    }

    public static IReadOnlySet<string> AllKeys { get; } = Settings.Select(s => s.Key).ToHashSet();

    public static HashSet<string> DrivenKeys(GH_Component component, int start) =>
        component.Params.Input.Skip(start)
            .Where(p => p.VolatileData.AllData(true).Any(value => value is { IsValid: true }))
            .Select(p => FindSetting(p).Key).ToHashSet();

    public static TitleStyle RestoreLocked(TitleStyle style, TitleStyle local, IReadOnlySet<string> locked)
    {
        foreach (var setting in Settings.Where(s => locked.Contains(s.Key)))
            style = setting.Restore(style, local);
        return style;
    }

    public static void AppendInputMenu(GH_Component component, ToolStripDropDown menu, int start, bool includeFill,
        TitleInputVisibility visibility)
    {
        var inputs = new ToolStripMenuItem("Style inputs");
        menu.Items.Add(inputs);
        foreach (var group in Settings.Where(s => s.Key.Contains('.')).GroupBy(s => s.Key.Split('.')[0]))
        {
            var row = new ToolStripMenuItem(group.Key);
            inputs.DropDownItems.Add(row);
            foreach (var setting in group) AddToggle(row.DropDown, setting, setting.Name[(group.Key.Length + 1)..]);
        }
        foreach (var setting in Settings.Where(s => !s.Key.Contains('.') && (includeFill || s.Key != "Fill")))
            AddToggle(inputs.DropDown, setting, setting.Name);
        if (start == 0)
        {
            inputs.DropDownItems.Add(new ToolStripSeparator());
            visibility.AppendMenu(component, inputs.DropDown, 0);
        }

        void AddToggle(ToolStripDropDown target, Setting setting, string label)
        {
            var parameter = component.Params.Input.Skip(start).FirstOrDefault(p => p.Name == setting.Name);
            var visible = parameter is not null && visibility.IsVisible(parameter);
            var item = new ToolStripMenuItem(char.ToUpperInvariant(label[0]) + label[1..])
            {
                Checked = visible,
                Enabled = parameter is null || parameter.SourceCount == 0
            };
            item.Click += (_, _) =>
            {
                component.RecordUndoEvent($"Toggle {setting.Name} input");
                SetInputExposed(component, start, setting.Key, !visible, visibility);
                component.ExpireSolution(true);
            };
            target.Items.Add(item);
        }
    }

    public static void SetInputExposed(GH_Component component, int start, string key, bool exposed,
        TitleInputVisibility visibility)
    {
        var setting = Settings.First(s => s.Key == key);
        if (component.Params.Input.Take(start).Any(p => p.Name == setting.Name)) return;
        var parameter = component.Params.Input.Skip(start).FirstOrDefault(p => p.Name == setting.Name);
        if (exposed && parameter is null)
        {
            var previous = DefaultNickNames(component.Params.Input.Skip(start));
            parameter = setting.Create();
            component.Params.RegisterInputParam(parameter);
            foreach (var (input, nickName) in DefaultNickNames(component.Params.Input.Skip(start)))
                if (input == parameter || (previous.TryGetValue(input, out var oldNickName) && input.NickName == oldNickName))
                    input.NickName = nickName;
        }
        else if (parameter is not null && (exposed || parameter.SourceCount == 0))
            visibility.SetVisible(parameter, exposed);
        component.Params.OnParametersChanged();
    }

    public static void Write(GH_Component component, int start, GH_IWriter writer)
    {
        writer.SetString(InputsKey, string.Join(",", component.Params.Input.Skip(start).Select(p => FindSetting(p).Key)));
        writer.SetBoolean(CompactNickNamesKey, true);
    }

    public static bool Read(GH_Component component, int start, GH_IReader reader, bool includeFill)
    {
        string manifest = "";
        reader.TryGetString(InputsKey, ref manifest);
        var keys = manifest.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct()
            .Where(key => includeFill || key != "Fill");
        var desired = keys.Select(key => Settings.FirstOrDefault(s => s.Key == key)).OfType<Setting>().ToArray();
        var names = desired.Select(s => s.Name).ToHashSet();
        var parameters = component.Params.Input;
        var changed = false;
        foreach (var parameter in parameters.Skip(start).Where(p => !names.Contains(p.Name)).ToArray())
            changed |= component.Params.UnregisterInputParameter(parameter, false);
        for (var i = 0; i < desired.Length; i++)
        {
            var setting = desired[i];
            if (parameters.Skip(start).All(p => p.Name != setting.Name))
                changed |= component.Params.RegisterInputParam(setting.Create(), start + i);
        }
        return changed;
    }

    public static bool HasLegacyNickNames(GH_IReader reader) => !reader.ItemExists(CompactNickNamesKey);

    public static void UpgradeLegacyNickNames(GH_Component component, int start)
    {
        foreach (var (input, nickName) in DefaultNickNames(component.Params.Input.Skip(start)))
            if (input.NickName == input.Name)
                input.NickName = nickName;
    }

    private static Dictionary<IGH_Param, string> DefaultNickNames(IEnumerable<IGH_Param> parameters) =>
        parameters.Select(p => (Parameter: p, Setting: FindSetting(p)))
            .GroupBy(input => input.Setting.NickName)
            .SelectMany(group => group.Select(input => (input.Parameter, NickName: group.Count() == 1
                ? group.Key.ToString() : $"{input.Setting.Key[0]}{group.Key}")))
            .ToDictionary(input => input.Parameter, input => input.NickName);

    private static Setting FindSetting(IGH_Param parameter) => Settings.First(s => s.Name == parameter.Name);

    private static Setting Number(string key, string name, char nickName, Func<TitleStyle, double?> get,
        Func<TitleStyle, double?, TitleStyle> set) =>
        SettingFor<double?, double, Param_Number>(key, name, nickName, get, set, v => v);

    private static Setting SettingFor<T, TInput, TParam>(string key, string name, char nickName, Func<TitleStyle, T?> get,
        Func<TitleStyle, T?, TitleStyle> set, Func<TInput, T?> convert, Func<TParam>? create = null) where TParam : IGH_Param, new() =>
        new(key, name, nickName, () =>
        {
            var parameter = create is null ? new TParam() : create();
            parameter.Name = name;
            parameter.NickName = nickName.ToString();
            parameter.Description = $"Override {name.ToLowerInvariant()}";
            parameter.Access = GH_ParamAccess.item;
            parameter.Optional = true;
            return parameter;
        }, (style, da, index) =>
        {
            TInput value = default!;
            return da.GetData(index, ref value) ? set(style, convert(value)) : style;
        }, (shown, local) => set(shown, get(local)));

    private static IEnumerable<Setting> TextSettings(string row, Func<TitleStyle, TitleTextStyle> getRow,
        Func<TitleStyle, TitleTextStyle, TitleStyle> setRow)
    {
        yield return TextField<string, string, Param_String>("Font", 'N', s => s.Font, (s, v) => s with { Font = v }, v => v);
        yield return TextField<string, Color, Param_Colour>("Colour", 'K', s => s.Colour, (s, v) => s with { Colour = v },
            v => $"#{v.R:X2}{v.G:X2}{v.B:X2}");
        yield return TextField<TitleWeight?, string, Param_TextOption>("Weight", 'W', s => s.Weight, (s, v) => s with { Weight = v }, ParseOption<TitleWeight>, create: OptionParameter<TitleWeight>);
        yield return TextField<bool?, bool, Param_Boolean>("Italic", 'I', s => s.Italic, (s, v) => s with { Italic = v }, v => v);
        yield return NumericField("Size", "size", 'Z', s => s.Size, (s, v) => s with { Size = v });
        yield return NumericField("LineHeight", "line height", 'H', s => s.LineHeight, (s, v) => s with { LineHeight = v });
        yield return NumericField("Tracking", "tracking", 'R', s => s.Tracking, (s, v) => s with { Tracking = v });

        Setting NumericField(string key, string label, char nickName, Func<TitleTextStyle, double?> get, Func<TitleTextStyle, double?, TitleTextStyle> set) =>
            TextField<double?, double, Param_Number>(key, nickName, get, set, v => v, label);

        Setting TextField<T, TInput, TParam>(string key, char nickName, Func<TitleTextStyle, T?> get,
            Func<TitleTextStyle, T?, TitleTextStyle> set, Func<TInput, T?> convert, string? label = null, Func<TParam>? create = null)
            where TParam : IGH_Param, new() =>
            SettingFor<T, TInput, TParam>($"{row}.{key}", $"{row} {label ?? key.ToLowerInvariant()}", nickName,
                s => get(getRow(s)), (s, v) => setRow(s, set(getRow(s), v)), convert, create);
    }

    private static Param_TextOption OptionParameter<T>() where T : struct, Enum =>
        new() { Options = [new("Inherit", null), .. Enum.GetNames<T>().Select(name => new InputOption(name, name))] };

    private static T? ParseOption<T>(string input) where T : struct, Enum =>
        Enum.TryParse<T>(input, true, out var option) && Enum.IsDefined(option)
            ? option
            : throw new ArgumentException($"Use {string.Join(", ", Enum.GetNames<T>())} for {typeof(T).Name}.");
}

public sealed class TitleStyleComponent : GH_Component
{
    private readonly TitleInputVisibility _visibility = new();
    private TitleStyle _style = new();
    private TitleStyle? _firstResult;
    private Bitmap? _icon;

    public TitleStyleComponent() : base("Title Style", "Title Style", "Reusable appearance for Conduit+ Title cards", "Conduit+", "Cards") { }

    public override Guid ComponentGuid => new("87de6218-37c9-4d55-8079-fc25cd78c582");
    protected override Bitmap Icon => _icon ??= ConduitIcons.Create(ComponentIcon.TitleStyle);
    public override void CreateAttributes() => m_attributes = _visibility.CreateAttributes(this);

    protected override void RegisterInputParams(GH_InputParamManager p) { }
    protected override void RegisterOutputParams(GH_OutputParamManager p) =>
        p.AddGenericParameter("Style", "S", "Connect to one or more Title Style inputs", GH_ParamAccess.item);

    protected override void BeforeSolveInstance()
    {
        base.BeforeSolveInstance();
        _firstResult = null;
    }

    protected override void SolveInstance(IGH_DataAccess da)
    {
        try
        {
            var style = TitleStyleInputs.Apply(this, da, 0, _style);
            style.Validate();
            _firstResult ??= style;
            da.SetData(0, new GH_ObjectWrapper(style));
        }
        catch (ArgumentException e)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, e.Message);
        }
    }

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        var locked = TitleStyleInputs.DrivenKeys(this, 0);
        TitleStyleMenu.Append(menu, _firstResult ?? _style,
            style => ApplyLocalStyle(TitleStyleInputs.RestoreLocked(style, _style, locked)), locked);
        TitleStyleInputs.AppendInputMenu(this, menu, 0, includeFill: true, _visibility);
    }

    internal void SetInputExposed(string key, bool exposed) =>
        TitleStyleInputs.SetInputExposed(this, 0, key, exposed, _visibility);

    internal void ApplyLocalStyle(TitleStyle style)
    {
        if (style == _style) return;
        RecordUndoEvent("Set title appearance");
        _style = style;
        ExpireSolution(true);
    }

    public override bool Write(GH_IWriter writer)
    {
        TitleStyleArchive.Write(writer, _style);
        TitleStyleInputs.Write(this, 0, writer);
        _visibility.Write(writer);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        _style = TitleStyleArchive.Read(reader);
        var parametersChanged = TitleStyleInputs.Read(this, 0, reader, includeFill: true);
        _visibility.Read(reader);
        var result = base.Read(reader);
        if (result && TitleStyleInputs.HasLegacyNickNames(reader))
            TitleStyleInputs.UpgradeLegacyNickNames(this, 0);
        if (parametersChanged) Params.OnParametersChanged();
        else Attributes?.ExpireLayout();
        return result;
    }
}
