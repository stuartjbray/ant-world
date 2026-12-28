using AntWorld.Core;
using static AntWorld.Shared.SettingFields;

namespace AntWorld.Viewer;

/// <summary>
/// Side panel for tweaking settings while the simulation runs. "Colonies" holds per-colony settings (the colour
/// toggles choose which colonies an edit applies to); "World" holds everything else. Each tab is a stack of
/// collapsible sections. Save / Load remember all values in a JSON file.
/// Temporary WinForms UI: every edit goes through AntSimulation.UpdateColonySettings / UpdateSettings, so a Unity
/// version only needs to rebuild the controls.
/// </summary>
internal sealed class ColonySettingsPanel : Panel
{
    private static readonly string SavePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AntWorld", "settings.json");

    /// <summary>The control showing one field: a NumericUpDown, or a CheckBox for bools.</summary>
    private sealed class Editor(Field field, Control input, Label? mixed)
    {
        public Field Field { get; } = field;
        public Control Input { get; } = input;
        public Label? Mixed { get; } = mixed;

        public float Value
        {
            get => Input is CheckBox box ? (box.Checked ? 1f : 0f) : (float)((NumericUpDown)Input).Value;
            set
            {
                if (Input is CheckBox box) box.Checked = value >= 0.5f;
                else ((NumericUpDown)Input).Value = Math.Clamp((decimal)value, Field.Min, Field.Max);
            }
        }
    }

    private readonly AntSimulation _simulation;
    private readonly CheckBox[] _colonyToggles;
    private readonly List<Editor> _colonyEditors = [];
    private readonly List<Editor> _worldEditors = [];
    private readonly Label _message;
    private readonly ToolTip _tip = new();
    private bool _refreshing;

    public const int PanelWidth = 300;

    public ColonySettingsPanel(AntSimulation simulation)
    {
        _simulation = simulation;
        Width = PanelWidth;
        Padding = new Padding(4);

        // ---- Colonies tab: colony toggles + sections.
        var toggleRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        _colonyToggles = simulation.Colonies.Select(c =>
        {
            var color = ColorTranslator.FromHtml(c.ColorHex);
            var toggle = new CheckBox
            {
                Appearance = Appearance.Button,
                Text = c.Name[..1],
                Checked = true,
                Width = 36,
                Height = 28,
                TextAlign = ContentAlignment.MiddleCenter,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Tag = color,
            };
            toggle.FlatAppearance.BorderColor = color;
            toggle.FlatAppearance.BorderSize = 2;
            toggle.CheckedChanged += (_, _) => { StyleToggle(toggle); RefreshValues(); };
            StyleToggle(toggle);
            _tip.SetToolTip(toggle, $"Edit {c.Name}");
            return toggle;
        }).ToArray();
        var allButton = new Button { Text = "All", Width = 44, Height = 28 };
        allButton.Click += (_, _) =>
        {
            bool select = !_colonyToggles.All(t => t.Checked);
            foreach (var t in _colonyToggles) t.Checked = select;
        };
        toggleRow.Controls.AddRange(_colonyToggles);
        toggleRow.Controls.Add(allButton);

        var colonyPage = new TabPage("Colonies") { UseVisualStyleBackColor = true };
        colonyPage.Controls.Add(BuildSections(ColonyFields, _colonyEditors, withMixed: true, OnColonyValueChanged));
        colonyPage.Controls.Add(toggleRow);

        var worldPage = new TabPage("World") { UseVisualStyleBackColor = true };
        worldPage.Controls.Add(BuildSections(WorldFields, _worldEditors, withMixed: false, OnWorldValueChanged));

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.AddRange([colonyPage, worldPage]);

        // ---- Save / load.
        var fileRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56 };
        var saveButton = new Button { Text = "Save", Width = 70, Height = 26 };
        var loadButton = new Button { Text = "Load", Width = 70, Height = 26 };
        saveButton.Click += (_, _) => Save();
        loadButton.Click += (_, _) => Load();
        _tip.SetToolTip(saveButton, $"Remember all colony and world settings in {SavePath}");
        _tip.SetToolTip(loadButton, "Apply the remembered settings");
        _message = new Label { AutoSize = false, Width = PanelWidth - 20, Height = 20, ForeColor = Color.DimGray };
        fileRow.Controls.AddRange([saveButton, loadButton, _message]);

        Controls.Add(tabs);
        Controls.Add(fileRow);

        RefreshValues();
    }

    /// <summary>A scrolling stack of sections; clicking a section's header collapses or expands it.</summary>
    private Control BuildSections(Field[] fields, List<Editor> editors, bool withMixed, Action<Editor> onChanged)
    {
        const int innerWidth = PanelWidth - 40;
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };

        foreach (var section in fields.GroupBy(f => f.Section))
        {
            var header = new Button
            {
                Text = "▾  " + section.Key,
                TextAlign = ContentAlignment.MiddleLeft,
                Width = innerWidth,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Margin = new Padding(0, 4, 0, 0),
            };
            var body = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Width = innerWidth, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            foreach (var field in section)
            {
                string tip = field.Note.Length > 0 ? $"{field.Name}. {field.Note}" : field.Name;
                var label = new Label
                {
                    Text = field.Note.Length > 0 ? field.Label + " *" : field.Label,
                    AutoSize = true,
                    Margin = new Padding(0, 6, 0, 0),
                };
                Control input = field.IsBool
                    ? new CheckBox { AutoSize = true, Margin = new Padding(0, 4, 0, 0) }
                    : new NumericUpDown
                    {
                        Minimum = field.Min,
                        Maximum = field.Max,
                        Increment = field.Step,
                        DecimalPlaces = field.Decimals,
                        Width = 76,
                    };
                var mixed = withMixed
                    ? new Label { Text = "mixed", AutoSize = true, ForeColor = Color.DarkOrange, Margin = new Padding(0, 6, 0, 0), Visible = false }
                    : null;
                var editor = new Editor(field, input, mixed);
                if (input is CheckBox box) box.CheckedChanged += (_, _) => { if (!_refreshing) onChanged(editor); };
                else ((NumericUpDown)input).ValueChanged += (_, _) => { if (!_refreshing) onChanged(editor); };
                _tip.SetToolTip(label, tip);
                _tip.SetToolTip(input, tip);
                editors.Add(editor);
                body.Controls.Add(label);
                body.Controls.Add(input);
                body.Controls.Add(mixed ?? new Label { Width = 1 });
            }

            string title = section.Key;
            header.Click += (_, _) =>
            {
                body.Visible = !body.Visible;
                header.Text = (body.Visible ? "▾  " : "▸  ") + title;
            };
            stack.Controls.Add(header);
            stack.Controls.Add(body);
        }

        var note = new Label { Text = "* applies on Restart, or restarts now (see tooltip)", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 8, 0, 0) };
        stack.Controls.Add(note);
        return stack;
    }

    private static void StyleToggle(CheckBox toggle)
    {
        var color = (Color)toggle.Tag!;
        toggle.BackColor = toggle.Checked ? color : SystemColors.Control;
        toggle.ForeColor = toggle.Checked ? Color.White : color;
        toggle.FlatAppearance.CheckedBackColor = color;
    }

    private IEnumerable<int> SelectedColonies() =>
        _colonyToggles.Select((t, i) => (t, i)).Where(x => x.t.Checked).Select(x => x.i);

    /// <summary>
    /// Shows the current values: for colonies, the first selected one's, flagging settings where the selection
    /// differs.
    /// </summary>
    public void RefreshValues()
    {
        _refreshing = true;
        var selected = SelectedColonies().Select(i => _simulation.Settings.Colonies[i]).ToList();
        foreach (var editor in _colonyEditors)
        {
            editor.Input.Enabled = selected.Count > 0;
            if (selected.Count == 0) { editor.Mixed!.Visible = false; continue; }
            float value = editor.Field.Get(selected[0]);
            editor.Value = value;
            editor.Mixed!.Visible = selected.Any(c => MathF.Abs(editor.Field.Get(c) - value) > 1e-4f);
        }
        foreach (var editor in _worldEditors)
            editor.Value = editor.Field.Get(_simulation.Settings);
        _refreshing = false;
    }

    private void OnColonyValueChanged(Editor editor)
    {
        try
        {
            foreach (int i in SelectedColonies())
            {
                var settings = _simulation.Settings.Colonies[i].Clone();
                editor.Field.Set(settings, editor.Value);
                _simulation.UpdateColonySettings(i, settings);
            }
            editor.Mixed!.Visible = false;
            _message.Text = "";
        }
        catch (ArgumentException ex)
        {
            Reject(ex);
        }
    }

    private void OnWorldValueChanged(Editor editor)
    {
        try
        {
            var settings = _simulation.Settings.Clone();
            editor.Field.Set(settings, editor.Value);
            _simulation.UpdateSettings(settings);
            _message.Text = editor.Field.Note == OnRestart ? "Applies on Restart." : "";
        }
        catch (ArgumentException ex)
        {
            Reject(ex);
        }
    }

    /// <summary>An invalid value (e.g. min above max): say why and put the controls back.</summary>
    private void Reject(ArgumentException ex)
    {
        _message.ForeColor = Color.Firebrick;
        _message.Text = ex.Message.Split(" (Parameter")[0];
        BeginInvoke(() => { RefreshValues(); _message.ForeColor = Color.DimGray; });
    }

    // ------------------------------------------------------------------ save / load

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
            File.WriteAllText(SavePath, ToJson(_simulation));
            _message.Text = "Saved.";
        }
        catch (Exception ex)
        {
            _message.Text = "Save failed: " + ex.Message;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(SavePath)) { _message.Text = "Nothing saved yet."; return; }
            int loaded = ApplyJson(File.ReadAllText(SavePath), _simulation);
            RefreshValues();
            _message.Text = $"Loaded world + {loaded} colonies.";
        }
        catch (Exception ex)
        {
            RefreshValues();
            _message.Text = "Load failed: " + ex.Message.Split(" (Parameter")[0];
        }
    }
}
