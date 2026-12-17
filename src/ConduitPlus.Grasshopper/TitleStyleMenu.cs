using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;
using ConduitPlus.Core;

namespace ConduitPlus.Grasshopper;

internal static class TitleStyleMenu
{
    public static void Append(ToolStripDropDown menu, TitleStyle style, Action<TitleStyle> apply,
        IReadOnlySet<string> locked, Func<TitleStyle, TitleLayout>? resolveLayout = null)
    {
        var editor = new Editor(style, apply, locked, resolveLayout);
        menu.Items.Add(editor.Build());
    }

    private sealed class Editor(TitleStyle style, Action<TitleStyle> apply, IReadOnlySet<string> locked,
        Func<TitleStyle, TitleLayout>? resolveLayout)
    {
        private static readonly Color[] Swatches =
        [
            Color.White, Color.FromArgb(23, 25, 30), Color.FromArgb(98, 104, 117),
            Color.FromArgb(16, 43, 54), Color.FromArgb(156, 230, 215),
            Color.FromArgb(255, 251, 240), Color.FromArgb(159, 60, 28)
        ];
        private static readonly Lazy<string[]> InstalledFonts = new(() =>
        {
            using var fonts = new InstalledFontCollection();
            return fonts.Families.Select(face => face.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        });
        private readonly List<Setting> _settings = [];
        private TitleStyle _style = style;
        private TitleLayout? _layout;

        private sealed record Setting(string Key, Func<TitleStyle, TitleStyle, TitleStyle> Copy);

        public ToolStripMenuItem Build()
        {
            var root = new ToolStripMenuItem("Appearance");
            var presets = AddSubmenu(root, "Presets");
            foreach (string name in new[] { "Paper", "Ink", "Print", "Plain" })
            {
                TitleStyle preset = Preset(name);
                var sample = Item(name, () => Replace(preset));
                sample.Image = PresetSample(preset);
                sample.ImageScaling = ToolStripItemImageScaling.None;
                sample.Disposed += (_, _) => sample.Image?.Dispose();
                presets.DropDownItems.Add(sample);
            }
            root.DropDownItems.Add(new ToolStripSeparator());

            Block(root, "Title", 0, 26, s => s.Title, (s, b) => s with { Title = b });
            Block(root, "Subtitle", 1, 14, s => s.Subtitle, (s, b) => s with { Subtitle = b });
            Block(root, "Description", 2, 12, s => s.Description, (s, b) => s with { Description = b });

            var background = AddSubmenu(root, "Background and spacing");
            Colour(background, "Fill", "Fill", s => s.Fill, (s, value) => s with { Fill = value }, fill: true);
            Number(background, "Fill", "Opacity", s => s.Fill is null ? null : Alpha(s.Fill) * 100d / 255,
                (s, value) => s with { Fill = s.Fill is null ? null :
                    value is null or 100 ? s.Fill[..7] : s.Fill[..7] + ((int)Math.Round(value.Value * 255 / 100)).ToString("X2") },
                () => "100%", 0, 100, 5, suffix: "%", active: () => _style.Fill is not null,
                register: false, resetBySetting: true);
            Number(background, "Padding", "Padding", s => s.Padding, (s, v) => s with { Padding = v }, () => $"{Layout().Padding:0.##} px", 0, 200, 1);
            Number(background, "SubtitleGap", "Subtitle gap", s => s.SubtitleGap, (s, v) => s with { SubtitleGap = v }, () => "2 px", 0, 512, 1);
            Number(background, "DescriptionGap", "Description gap", s => s.DescriptionGap, (s, v) => s with { DescriptionGap = v }, () => "4 px", 0, 512, 1);
            Choice(background, "Alignment", "Alignment", s => s.Alignment, (s, v) => s with { Alignment = v });
            ResetSection(background, "Reset background and spacing", setting => !setting.Key.Contains('.'));
            root.DropDownItems.Add(new ToolStripSeparator());
            root.DropDownItems.Add(Item("Reset appearance", () => Replace(new TitleStyle()),
                () => _settings.Any(setting => !locked.Contains(setting.Key))));
            if (_settings.All(setting => locked.Contains(setting.Key)))
                presets.Enabled = false;
            return root;
        }

        private void Block(ToolStripMenuItem root, string name, int index, int defaultSize,
            Func<TitleStyle, TitleTextStyle> get, Func<TitleStyle, TitleTextStyle, TitleStyle> set)
        {
            var group = AddSubmenu(root, name);
            string Key(string property) => name + "." + property;
            FontFamily(group, Key("Font"), s => get(s).Font, (s, v) => set(s, get(s) with { Font = v }));
            Choice(group, Key("Weight"), "Weight", s => get(s).Weight, (s, v) => set(s, get(s) with { Weight = v }),
                index == 0 ? "Semibold" : "Regular");
            Options(group, Key("Italic"), "Italic", s => get(s).Italic, (s, v) => set(s, get(s) with { Italic = v }),
                new (string, bool?)[] { ("On", true), ("Off", false) }, "Off");
            Colour(group, Key("Colour"), "Ink", s => get(s).Colour, (s, v) => set(s, get(s) with { Colour = v }));
            Number(group, Key("Size"), "Size", s => get(s).Size, (s, v) => set(s, get(s) with { Size = v }),
                () => $"{defaultSize} px", 1, 256, 1);
            Number(group, Key("LineHeight"), "Line height", s => get(s).LineHeight, (s, v) => set(s, get(s) with { LineHeight = v }),
                () => $"{Layout().Blocks[index].LineHeight:0.##} px", 1, 512, 1);
            Number(group, Key("Tracking"), "Letter spacing", s => get(s).Tracking, (s, v) => set(s, get(s) with { Tracking = v }),
                () => "0 px", -32, 32, .25);
            var warning = new ToolStripLabel();
            group.DropDownItems.Add(warning);
            group.DropDownOpening += (_, _) =>
            {
                var block = Layout().Blocks[index];
                var notes = new List<string>();
                if (get(_style).LineHeight is double height && height < block.LineHeight)
                    notes.Add($"Minimum line height is {block.MinimumLineHeight:0.##} px");
                if (block.LowContrast)
                    notes.Add("Low ink contrast");
                warning.Text = string.Join(" · ", notes);
                warning.Visible = notes.Count > 0;
            };
            ResetSection(group, $"Reset {name.ToLowerInvariant()}", setting => setting.Key.StartsWith(name + ".", StringComparison.Ordinal));
        }

        private void Number(ToolStripMenuItem group, string key, string label, Func<TitleStyle, double?> get,
            Func<TitleStyle, double?, TitleStyle> set, Func<string> auto, double min, double max, double step,
            string suffix = " px", Func<bool>? active = null, bool register = true, bool resetBySetting = false)
        {
            if (register) Bind(key, get, set);
            bool CanEdit() => !locked.Contains(key) && (active?.Invoke() ?? true);
            string Format(double? value) => value.HasValue ? value.Value.ToString("0.##") + suffix : $"Auto ({auto()})";
            var item = ValueSubmenu(group, key, label, () => Format(get(_style)), CanEdit);
            if (locked.Contains(key)) return;
            var entry = new ToolStripTextBox { AccessibleName = label, ToolTipText = $"Enter {min} to {max}, then press Enter." };
            item.DropDownItems.Add(entry);
            double Effective()
            {
                if (get(_style) is double value) return value;
                string hint = auto().TrimEnd(' ', 'p', 'x', '%');
                return double.TryParse(hint, out double number) ? number : min;
            }
            void Refresh()
            {
                entry.Text = get(_style)?.ToString("0.##") ?? "";
                entry.BackColor = SystemColors.Window;
                entry.ToolTipText = $"Enter {min} to {max}, then press Enter.";
                item.Text = label + "   " + Format(get(_style));
            }
            item.DropDownOpening += (_, _) => Refresh();
            void Step(double delta)
            {
                Change(key, set(_style, Math.Clamp(Effective() + delta, min, max)));
                Refresh();
            }
            item.DropDownItems.Add(Item($"Increase by {step}", () => Step(step)));
            item.DropDownItems.Add(Item($"Decrease by {step}", () => Step(-step)));
            item.DropDownItems.Add(Item(resetBySetting ? "Reset opacity" : "Auto", () => Change(key, set(_style, null))));
            OnEnter(entry, text =>
            {
                if (text.Length == 0)
                    Change(key, set(_style, null));
                else if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) &&
                    double.IsFinite(value) && value >= min && value <= max)
                    Change(key, set(_style, value));
                else
                    return false;
                Refresh();
                return true;
            }, $"Enter a number from {min} to {max}.");
        }

        private void Colour(ToolStripMenuItem group, string key, string label, Func<TitleStyle, string?> get,
            Func<TitleStyle, string?, TitleStyle> set, bool fill = false)
        {
            Bind(key, get, set);
            var item = ValueSubmenu(group, key, label, () => get(_style) ?? "Auto");
            if (locked.Contains(key)) return;
            var entry = new ToolStripTextBox
            {
                AccessibleName = $"{label} hexadecimal colour",
                ToolTipText = fill ? "Enter #RRGGBB or #RRGGBBAA, then press Enter." : "Enter #RRGGBB, then press Enter."
            };
            item.DropDownOpening += (_, _) =>
            {
                entry.Text = get(_style) ?? "";
                entry.BackColor = SystemColors.Window;
            };
            item.DropDownItems.Add(entry);
            OnEnter(entry, text =>
            {
                if (text.Length == 0) Change(key, set(_style, null));
                else
                {
                    if (!text.StartsWith('#')) text = "#" + text;
                    if (!(text.Length == 7 || fill && text.Length == 9) || !text.Skip(1).All(Uri.IsHexDigit)) return false;
                    Change(key, set(_style, text.ToUpperInvariant()));
                }
                item.Text = label + "   " + (get(_style) ?? "Auto");
                return true;
            }, fill ? "Use #RRGGBB or #RRGGBBAA." : "Use #RRGGBB.");
            foreach (Color colour in Swatches)
            {
                string hex = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
                var swatch = Item(hex, () => Change(key, set(_style, hex)));
                swatch.Image = Swatch(colour);
                swatch.Disposed += (_, _) => swatch.Image?.Dispose();
                item.DropDownItems.Add(swatch);
            }
            item.DropDownItems.Add(Item("Auto", () => Change(key, set(_style, null))));
        }

        private void FontFamily(ToolStripMenuItem group, string key, Func<TitleStyle, string?> get,
            Func<TitleStyle, string?, TitleStyle> set)
        {
            Bind(key, get, set);
            var item = ValueSubmenu(group, key, "Font", () => get(_style) ?? "Auto");
            if (locked.Contains(key)) return;
            var picker = new ToolStripComboBox { AccessibleName = "Installed font", AutoSize = false, Width = 200,
                AutoCompleteSource = AutoCompleteSource.ListItems, AutoCompleteMode = AutoCompleteMode.SuggestAppend };
            item.DropDownItems.Add(picker);
            item.DropDownOpening += (_, _) =>
            {
                if (picker.Items.Count == 0)
                    picker.Items.AddRange(InstalledFonts.Value);
                picker.Text = get(_style) ?? "";
            };
            void SelectFont()
            {
                string value = picker.Text.Trim();
                if (value.Any(char.IsControl)) return;
                Change(key, set(_style, value.Length == 0 ? null : value));
                item.Text = "Font   " + (get(_style) ?? "Auto");
            }
            picker.ComboBox.SelectionChangeCommitted += (_, _) => SelectFont();
            picker.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                SelectFont();
            };
            item.DropDownItems.Add(Item("Auto", () => Change(key, set(_style, null))));
        }

        private void Choice<T>(ToolStripMenuItem group, string key, string label, Func<TitleStyle, T?> get,
            Func<TitleStyle, T?, TitleStyle> set, string? auto = null) where T : struct, Enum =>
            Options(group, key, label, get, set, Enum.GetValues<T>().Select(value => (value.ToString(), (T?)value)), auto);

        private void Options<T>(ToolStripMenuItem group, string key, string label, Func<TitleStyle, T?> get,
            Func<TitleStyle, T?, TitleStyle> set, IEnumerable<(string Name, T? Value)> choices, string? auto) where T : struct
        {
            Bind(key, get, set);
            var values = choices.Prepend(("Auto", null)).ToArray();
            var item = ValueSubmenu(group, key, label, () =>
                get(_style) is T value ? values.First(choice => Equals(choice.Value, value)).Name : auto is null ? "Auto" : $"Auto ({auto})");
            if (locked.Contains(key)) return;
            foreach (var (name, value) in values)
            {
                var choice = Item(name, () => Change(key, set(_style, value)));
                item.DropDownOpening += (_, _) => choice.Checked = Equals(get(_style), value);
                item.DropDownItems.Add(choice);
            }
        }

        private ToolStripMenuItem ValueSubmenu(ToolStripMenuItem parent, string key, string name,
            Func<string> value, Func<bool>? active = null)
        {
            var item = AddSubmenu(parent, name);
            parent.DropDownOpening += (_, _) =>
            {
                item.Enabled = !locked.Contains(key) && (active?.Invoke() ?? true);
                item.Text = name + "   " + value() + (locked.Contains(key) ? "  (wired)" : "");
            };
            if (locked.Contains(key))
                item.ToolTipText = "Supplied by a connected input.";
            return item;
        }

        private void Bind<T>(string key, Func<TitleStyle, T> get, Func<TitleStyle, T, TitleStyle> set) =>
            _settings.Add(new Setting(key, (source, destination) => set(destination, get(source))));

        private void Change(string key, TitleStyle next)
        {
            if (!locked.Contains(key))
                Commit(next);
        }

        private void Commit(TitleStyle next)
        {
            if (next == _style) return;
            next.Validate();
            _style = next;
            _layout = null;
            apply(next);
        }

        private void Replace(TitleStyle replacement)
        {
            foreach (var setting in _settings.Where(setting => locked.Contains(setting.Key)))
                replacement = setting.Copy(_style, replacement);
            Commit(replacement);
        }

        private void ResetSection(ToolStripMenuItem group, string label, Func<Setting, bool> contains)
        {
            var settings = _settings.Where(setting => contains(setting) && !locked.Contains(setting.Key)).ToArray();
            group.DropDownItems.Add(new ToolStripSeparator());
            group.DropDownItems.Add(Item(label, () =>
            {
                var next = _style;
                var defaults = new TitleStyle();
                foreach (var setting in settings)
                    next = setting.Copy(defaults, next);
                Commit(next);
            }, () => settings.Length > 0));
        }

        private TitleLayout Layout() => _layout ??= resolveLayout?.Invoke(_style) ??
            TitleMetrics.Layout(new CardSpec { Id = "style-menu", TitleStyle = _style }, Theme.Paper, TextMetrics.Measurer);
    }

    private static ToolStripMenuItem AddSubmenu(ToolStripMenuItem parent, string name)
    {
        var item = new ToolStripMenuItem(name);
        parent.DropDownItems.Add(item);
        return item;
    }

    private static ToolStripMenuItem Item(string text, Action action, Func<bool>? enabled = null)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled?.Invoke() ?? true };
        item.Click += (_, _) => action();
        return item;
    }

    private static void OnEnter(ToolStripTextBox entry, Func<string, bool> commit, string error)
    {
        entry.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            bool valid = commit(entry.Text.Trim());
            entry.BackColor = valid ? SystemColors.Window : Color.MistyRose;
            if (!valid) entry.ToolTipText = error;
        };
    }

    private static int Alpha(string colour) => colour.Length == 9
        ? int.Parse(colour.AsSpan(7), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 255;

    private static Bitmap Swatch(Color colour)
    {
        var bitmap = new Bitmap(16, 16);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(colour);
        graphics.DrawRectangle(SystemPens.ControlDark, 0, 0, 15, 15);
        return bitmap;
    }

    private static Bitmap PresetSample(TitleStyle style)
    {
        var bitmap = new Bitmap(79, 34);
        using var graphics = Graphics.FromImage(bitmap);
        string fill = style.Fill ?? "#FFFFFF";
        graphics.Clear(Alpha(fill) == 0 ? SystemColors.Control : ColorTranslator.FromHtml(fill[..7]));
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Draw("Title", style.Title, 14, 0);
        Draw("Subtitle", style.Subtitle, 8, 20);
        return bitmap;

        void Draw(string text, TitleTextStyle source, float size, float y)
        {
            FontStyle weight = source.Weight == TitleWeight.Regular ? FontStyle.Regular : FontStyle.Bold;
            if (source.Italic == true) weight |= FontStyle.Italic;
            using var font = new Font(source.Font ?? "Segoe UI", size, weight, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(ColorTranslator.FromHtml(source.Colour ?? "#17191E"));
            graphics.DrawString(text, font, ink, 4, y);
        }
    }
    private static TitleStyle Preset(string name) => name switch
    {
        "Ink" => Preset("#102B36F0", 3, 12, 18,
            Type("Segoe UI", TitleWeight.Semibold, 34, 41, "#FFFFFF"),
            Type("Segoe UI", TitleWeight.Semibold, 15, 21, "#9CE6D7"),
            Type("Segoe UI", TitleWeight.Regular, 14, 20, "#E2EFF1")),
        "Print" => Preset("#FFFBF0F7", 1, 15, 20,
            Type("Georgia", TitleWeight.Regular, 37, 44, "#282523"),
            Type("Georgia", TitleWeight.Regular, 18, 24, "#9F3C1C", italic: true),
            Type("Segoe UI", TitleWeight.Regular, 13, 18, "#45423E") with { Tracking = .5 }),
        "Plain" => Preset("#FFFFFF00", 1, 6, 4,
            Type("Arial", TitleWeight.Bold, 28, 34, "#102731"),
            Type("Arial", TitleWeight.Bold, 14, 19, "#934925"),
            Type("Arial", TitleWeight.Regular, 13, 18, "#243A43")),
        _ => Preset("#FFFFFF", 2, 4, 12,
            Type("Segoe UI", TitleWeight.Semibold, 26, 32, "#17191E"),
            Type("Segoe UI", TitleWeight.Regular, 14, 20, "#17191E"),
            Type("Segoe UI", TitleWeight.Regular, 12, 18, "#626875"))
    };

    private static TitleStyle Preset(string fill, double subtitleGap, double descriptionGap, double padding,
        TitleTextStyle title, TitleTextStyle subtitle, TitleTextStyle description) => new()
    {
        Title = title, Subtitle = subtitle, Description = description,
        Fill = fill, SubtitleGap = subtitleGap, DescriptionGap = descriptionGap, Padding = padding
    };

    private static TitleTextStyle Type(string font, TitleWeight weight, double size, double lineHeight, string colour,
        bool italic = false) => new()
    {
        Font = font, Weight = weight, Size = size, LineHeight = lineHeight, Colour = colour, Italic = italic
    };
}
