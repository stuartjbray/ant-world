using System.Diagnostics;
using AntWorld.Core;

namespace AntWorld.Viewer;

/// <summary>
/// Window with Play / Stop / Restart controls and the grid view.
/// The frame loop here is what a Unity MonoBehaviour.Update would do.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly AntSimulation _simulation = new(new SimulationSettings());
    private readonly GridView _gridView;
    private readonly Button _playButton;
    private readonly Button _stopButton;
    private readonly Button _restartButton;
    private readonly Label _statusLabel;
    private readonly TrackBar _speedSlider;
    private readonly Label _speedLabel;
    private readonly ColonySettingsPanel _settingsPanel;
    private readonly CheckBox _settingsToggle;
    private readonly System.Windows.Forms.Timer _frameTimer;
    private readonly Stopwatch _clock = new();
    private TimeSpan _lastFrame;

    private const int ToolbarHeight = 44;

    /// <summary>Simulation speed multipliers the slider steps through.</summary>
    private static readonly float[] Speeds = [0.1f, 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 5f, 10f];
    private const int DefaultSpeedIndex = 4; // 1x

    private float SpeedMultiplier => Speeds[_speedSlider.Value];

    public MainForm()
    {
        Text = "Ant World (preview viewer)";
        // 1 pixel per grid unit (800 x 500 at the default world size) plus the toolbar.
        ClientSize = new Size(_simulation.Settings.GridWidth, _simulation.Settings.GridHeight + ToolbarHeight);
        MinimumSize = new Size(400, 450);
        StartPosition = FormStartPosition.CenterScreen;

        _playButton = MakeButton("Play", (_, _) => _simulation.Play());
        _stopButton = MakeButton("Stop", (_, _) => _simulation.Stop());
        _restartButton = MakeButton("Restart", (_, _) => _simulation.Restart());
        _settingsToggle = new CheckBox { Text = "Settings", Appearance = Appearance.Button, AutoSize = true, Height = 28 };
        _statusLabel = new Label { AutoSize = true, Margin = new Padding(12, 10, 0, 0) };

        var speedCaption = new Label { Text = "Speed", AutoSize = true, Margin = new Padding(16, 10, 0, 0) };
        _speedSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = Speeds.Length - 1,
            Value = DefaultSpeedIndex,
            SmallChange = 1,
            LargeChange = 1,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Width = 150,
            Height = 28,
            Margin = new Padding(4, 4, 0, 0),
        };
        _speedLabel = new Label { AutoSize = false, Width = 44, Margin = new Padding(0, 10, 0, 0) };
        _speedSlider.ValueChanged += (_, _) => RefreshUi();
        speedCaption.DoubleClick += (_, _) => _speedSlider.Value = DefaultSpeedIndex; // double-click "Speed" to reset

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = ToolbarHeight,
            Padding = new Padding(6),
            WrapContents = false,
        };
        toolbar.Controls.AddRange([_playButton, _stopButton, _restartButton, _settingsToggle, speedCaption, _speedSlider, _speedLabel, _statusLabel]);

        _gridView = new GridView(_simulation) { Dock = DockStyle.Fill };

        _settingsPanel = new ColonySettingsPanel(_simulation) { Dock = DockStyle.Right, Visible = false };
        _settingsToggle.CheckedChanged += (_, _) =>
        {
            // Collapsible: widen the window so the world keeps its size.
            _settingsPanel.Visible = _settingsToggle.Checked;
            Width += _settingsToggle.Checked ? ColonySettingsPanel.PanelWidth : -ColonySettingsPanel.PanelWidth;
        };

        Controls.Add(_gridView);
        Controls.Add(_settingsPanel);
        Controls.Add(toolbar);

        _frameTimer = new System.Windows.Forms.Timer { Interval = 16 }; // ~60 fps
        _frameTimer.Tick += OnFrame;

        _simulation.Play();
        _clock.Start();
        _frameTimer.Start();
        RefreshUi();
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var button = new Button { Text = text, Width = 80, Height = 28 };
        button.Click += onClick;
        return button;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        float deltaTime = (float)(now - _lastFrame).TotalSeconds;
        _lastFrame = now;

        // Cap the real-time step so dragging/minimising the window doesn't cause a huge jump,
        // then scale by the speed slider (like Unity's Time.timeScale).
        _simulation.Update(Math.Min(deltaTime, 0.1f) * SpeedMultiplier);

        _gridView.Invalidate();
        RefreshUi();
    }

    private void RefreshUi()
    {
        _playButton.Enabled = !_simulation.IsRunning;
        _stopButton.Enabled = _simulation.IsRunning;
        _speedLabel.Text = $"{SpeedMultiplier:0.##}x";
        _statusLabel.Text =
            $"{(_simulation.IsRunning ? "Running" : "Stopped")}  |  " +
            $"t = {_simulation.ElapsedTime:0.0}s  |  " +
            $"{_simulation.GroundSugarCount} sugar on ground  |  " +
            $"ants: {string.Join("  ", _simulation.Colonies.Select(c => c.IsExtinct ? $"{c.Name} extinct" : $"{c.Name} {c.LivingAntCount}"))}";
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _frameTimer.Stop();
        _frameTimer.Dispose();
        base.OnFormClosed(e);
    }
}
