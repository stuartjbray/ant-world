using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AntWorld.Core;

namespace AntWorld.Web;

/// <summary>
/// Runs the simulation once per browser frame and sends what to draw to renderer.js.
/// Calls between C# and JavaScript are slow, so each frame is packed into one array and sent in one call.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed class SimulationRunner
{
    /// <summary>Longest time per frame spent simulating, so a slow device or high speed can't freeze the page.</summary>
    private const double BudgetMilliseconds = 12;

    private const int TrailRedrawFrames = 6;      // trails change slowly
    private const float TrailFullStrength = 0.25f; // pheromone level drawn at full opacity
    private const int TrailMaxAlpha = 110;
    private const float SparkLifetime = 0.6f;      // seconds (simulation time)

    private readonly record struct Spark(Vec2 Where, float Born, float Spin);

    private readonly List<Spark> _sparks = [];
    private bool[] _wasScuffling = [];
    private float _lastTime;
    private float[] _frame = new float[8192];
    private int _length;
    private byte[] _trailPixels = [];
    private int _trailFrames = TrailRedrawFrames;
    private readonly (byte R, byte G, byte B)[] _colors;
    private Wall? _shownWall;
    private int _shownWallCount = -1;
    private double _askedSeconds, _simulatedSeconds;

    public AntSimulation Simulation { get; } = new(new SimulationSettings());

    public float Speed { get; set; } = 1f;

    /// <summary>The speed actually reached lately; below <see cref="Speed"/> when the device can't keep up.</summary>
    public float ActualSpeed { get; private set; } = 1f;

    /// <summary>Raised a few times a second, for refreshing text on the page.</summary>
    public event Action? StatsChanged;

    private double _sinceStats;

    public SimulationRunner()
    {
        _colors = Simulation.Colonies.Select(c =>
        {
            int rgb = Convert.ToInt32(c.ColorHex[1..], 16);
            return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }).ToArray();
    }

    public async Task StartAsync(string canvasId)
    {
        await Renderer.LoadAsync();
        SendColonies();
        Simulation.Play();
        Renderer.Start(canvasId, OnFrame);
    }

    /// <summary>Sends the nest labels. Call again when colony settings change.</summary>
    public void SendColonies() => Renderer.SetColonies(
        Simulation.Colonies.Select(Describe).ToArray(),
        Simulation.Colonies.Select(c => c.ColorHex).ToArray());

    /// <summary>"Red - thieves" etc., built from the colony's personality settings.</summary>
    private static string Describe(Colony colony)
    {
        var traits = new List<string>();
        if (colony.ThieveryMultiplier > 1f) traits.Add("thieves");
        if (colony.SpeedMultiplier > 1f) traits.Add("fast");
        if (colony.SenseMultiplier > 1f) traits.Add("keen senses");
        if (colony.Aggression > 0.5f || colony.PushMultiplier > 1f) traits.Add("aggressive");
        if (colony.PheromoneStrength != 1f) traits.Add($"scent x{colony.PheromoneStrength:0.##}");
        return traits.Count == 0 ? colony.Name : $"{colony.Name} - {string.Join(", ", traits)}";
    }

    private void OnFrame(double milliseconds)
    {
        // Browsers pause frames in hidden tabs; the cap stops a huge jump on return.
        double elapsed = Math.Min(milliseconds / 1000, 0.1);
        Advance(elapsed * Speed, elapsed);
        TrackSparks();
        SendWallsIfChanged();
        if (++_trailFrames >= TrailRedrawFrames)
        {
            _trailFrames = 0;
            SendTrails();
        }
        PackFrame();
        Renderer.Draw(MemoryMarshal.AsBytes(_frame.AsSpan(0, _length)));

        _sinceStats += elapsed;
        if (_sinceStats >= 0.25)
        {
            _sinceStats = 0;
            StatsChanged?.Invoke();
        }
    }

    private void Advance(double seconds, double realSeconds)
    {
        if (!Simulation.IsRunning) return;

        long start = Stopwatch.GetTimestamp();
        double step = Simulation.Settings.FixedTimeStep;
        double left = seconds;
        while (left > 0)
        {
            double slice = Math.Min(left, step);
            Simulation.Update((float)slice);
            left -= slice;
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > BudgetMilliseconds) break; // drop the rest
        }

        _askedSeconds += realSeconds;
        _simulatedSeconds += seconds - Math.Max(0, left);
        if (_askedSeconds >= 1)
        {
            ActualSpeed = (float)(_simulatedSeconds / _askedSeconds);
            _askedSeconds = _simulatedSeconds = 0;
        }
    }

    // ------------------------------------------------------------------ packing (renderer.js unpacks in the same order)

    private void Add(float value)
    {
        if (_length == _frame.Length) Array.Resize(ref _frame, _frame.Length * 2);
        _frame[_length++] = value;
    }

    private void PackFrame()
    {
        _length = 0;
        var settings = Simulation.Settings;
        Add(settings.GridWidth);
        Add(settings.GridHeight);
        Add(settings.SugarCubeSize);

        Add(Simulation.Colonies.Count);
        foreach (var colony in Simulation.Colonies)
        {
            Add(colony.NestPosition.X);
            Add(colony.NestPosition.Y);
            Add(colony.NestRadius);
        }

        int countAt = _length, count = 0;
        Add(0);
        foreach (var sugar in Simulation.Sugar)
        {
            if (sugar.IsDecayed || sugar.IsCarried) continue;
            Add(sugar.Position.X);
            Add(sugar.Position.Y);
            Add(sugar.Freshness);
            count++;
        }
        _frame[countAt] = count;

        countAt = _length;
        count = 0;
        Add(0);
        foreach (var ant in Simulation.Ants)
        {
            if (ant.IsGone) continue;
            var direction = ant.Direction;
            Add(ant.Position.X);
            Add(ant.Position.Y);
            Add(direction.X);
            Add(direction.Y);
            Add(ant.Colony.Id);
            Add(ant.IsAlive ? Math.Clamp(ant.Health / settings.AntMaxHealth, 0f, 1f) : -1f); // -1 = dead
            Add(ant.Visibility);
            Add(ant.IsGuard ? 1f : 0f);
            Add(ant.CarriedSugar?.Freshness ?? -1f); // -1 = carrying nothing
            count++;
        }
        _frame[countAt] = count;

        Add(_sparks.Count);
        foreach (var spark in _sparks)
        {
            Add(spark.Where.X);
            Add(spark.Where.Y);
            Add((Simulation.ElapsedTime - spark.Born) / SparkLifetime); // 0..1
            Add(spark.Spin);
        }
    }

    /// <summary>A burst of sparks starts wherever a new scuffle does.</summary>
    private void TrackSparks()
    {
        float now = Simulation.ElapsedTime;
        if (now < _lastTime) _sparks.Clear(); // restarted
        _lastTime = now;

        var ants = Simulation.Ants;
        if (_wasScuffling.Length < ants.Count) Array.Resize(ref _wasScuffling, ants.Count);
        foreach (var ant in ants)
        {
            bool scuffling = ant.IsAlive && ant.IsScuffling;
            if (scuffling && !_wasScuffling[ant.Id] && ant.ScuffleOpponent is { } other && ant.Id < other.Id)
                _sparks.Add(new Spark((ant.Position + other.Position) * 0.5f, now, ant.Id * 0.7f));
            _wasScuffling[ant.Id] = scuffling;
        }
        _sparks.RemoveAll(s => now - s.Born > SparkLifetime);
    }

    /// <summary>Walls only change on a restart, which replaces every wall object.</summary>
    private void SendWallsIfChanged()
    {
        var walls = Simulation.Walls;
        var first = walls.Count > 0 ? walls[0] : null;
        if (first == _shownWall && walls.Count == _shownWallCount) return;
        _shownWall = first;
        _shownWallCount = walls.Count;

        var data = new List<float>();
        foreach (var wall in walls)
        {
            data.Add(wall.Thickness);
            data.Add(wall.Points.Count);
            foreach (var p in wall.Points)
            {
                data.Add(p.X);
                data.Add(p.Y);
            }
        }
        Renderer.SetWalls(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(data)));
        _trailFrames = TrailRedrawFrames; // the old trails went with the old walls
    }

    /// <summary>All colonies' trails in one small image, colours mixed by strength.</summary>
    private void SendTrails()
    {
        var colonies = Simulation.Colonies;
        if (colonies.Count == 0) return;
        var maps = colonies.Select(c => c.Pheromones).ToArray();
        int w = maps[0].Width, h = maps[0].Height;
        if (_trailPixels.Length != w * h * 4) _trailPixels = new byte[w * h * 4];
        Array.Clear(_trailPixels);

        for (int y = 0; y < h; y++)
        {
            int i = (h - 1 - y) * w * 4; // image rows go down, world +Y goes up
            for (int x = 0; x < w; x++, i += 4)
            {
                float r = 0, g = 0, b = 0, weight = 0;
                for (int c = 0; c < maps.Length; c++)
                {
                    float v = maps[c][x, y];
                    if (v <= 0f) continue;
                    float a = MathF.Min(1f, v / TrailFullStrength);
                    r += _colors[c].R * a;
                    g += _colors[c].G * a;
                    b += _colors[c].B * a;
                    weight += a;
                }
                if (weight <= 0f) continue;
                _trailPixels[i] = (byte)(r / weight);
                _trailPixels[i + 1] = (byte)(g / weight);
                _trailPixels[i + 2] = (byte)(b / weight);
                _trailPixels[i + 3] = (byte)(MathF.Min(1f, weight) * TrailMaxAlpha);
            }
        }
        Renderer.SetTrails(_trailPixels, w, h, maps[0].CellSize);
    }
}
