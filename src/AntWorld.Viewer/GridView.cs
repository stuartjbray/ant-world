using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AntWorld.Core;

namespace AntWorld.Viewer;

/// <summary>
/// Draws the world: pheromone trails (tinted by colony), walls, nests (sized by population) with their stored sugar (fading to black as it decays), loose sugar,
/// and ants (coloured by colony, with a heading line and, once hurt, a health bar; dead ants fade out).
/// This is the part Unity will replace.
/// </summary>
internal sealed class GridView : Control
{
    private const int GridLineSpacing = 50; // grid units between guide lines
    private const int SugarShades = 32;     // freshness is drawn in this many grey levels

    private readonly AntSimulation _simulation;
    private readonly Pen _gridPen = new(Color.FromArgb(36, 36, 42));
    private readonly Pen _borderPen = new(Color.FromArgb(90, 90, 100));
    private readonly SolidBrush _groundBrush = new(Color.FromArgb(26, 26, 30));
    private readonly Color _wallColor = Color.FromArgb(150, 140, 125);
    private static readonly Color SparkColor = Color.FromArgb(255, 220, 80);
    private readonly Pen _effectPen = new(SparkColor, 1.5f); // colour set per use (fading alpha)

    // Fight sparks: a burst of yellow lines where each scuffle starts, fading out. Viewer-only effect.
    private const float SparkLifetime = 0.6f; // seconds (simulation time)
    private const int SparkLines = 7;
    private readonly record struct Spark(Vec2 Where, float Born, float Spin); // Where: world position
    private readonly List<Spark> _sparks = [];
    private bool[] _wasScuffling = [];

    private readonly int[] _antColors; // premultiplied ARGB per colony
    private Bitmap? _antLayer;
    private int[] _antPixels = [];
    private int _layerWidth, _layerHeight;
    private static readonly float[] DiscCoverage = MakeDisc(3f); // 7x7 antialiased disc, radius 3
    private readonly GraphicsPath _guardRings = new();
    private readonly List<RectangleF> _healthBacks = [];
    private readonly List<RectangleF> _healthFills = [];
    private float _lastTime;
    private readonly SolidBrush _healthBackBrush = new(Color.FromArgb(160, 60, 20, 20));
    private readonly SolidBrush _healthBrush = new(Color.FromArgb(120, 220, 90));
    private readonly SolidBrush[] _sugarBrushes;
    private readonly Font _labelFont = new("Segoe UI", 9f, FontStyle.Bold);
    private readonly ColonyPaint[] _colonyPaint;
    private Bitmap? _trailBitmap;
    private Bitmap? _trailScreen;
    private (float, float, float) _trailKey;
    private float _trailTime;
    private int _trailFrames;
    private const int TrailRedrawFrames = 4;
    private int[] _trailPixels = [];

    private const float TrailFullStrength = 0.25f; // pheromone level drawn at full opacity
    private const int TrailMaxAlpha = 110;

    private sealed record ColonyPaint(SolidBrush Ant, Pen Heading, SolidBrush NestFill, Pen NestRing) : IDisposable
    {
        public void Dispose()
        {
            Ant.Dispose();
            Heading.Dispose();
            NestFill.Dispose();
            NestRing.Dispose();
        }
    }

    public GridView(AntSimulation simulation)
    {
        _simulation = simulation;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(18, 18, 22);

        // White (fresh) down to black (decayed).
        _sugarBrushes = Enumerable.Range(0, SugarShades)
            .Select(i => new SolidBrush(Color.FromArgb(255 * i / (SugarShades - 1), 255 * i / (SugarShades - 1), 255 * i / (SugarShades - 1))))
            .ToArray();

        _antColors = simulation.Colonies.Select(c => ColorTranslator.FromHtml(c.ColorHex).ToArgb()).ToArray();
        _colonyPaint = simulation.Colonies.Select(c =>
        {
            var color = ColorTranslator.FromHtml(c.ColorHex);
            return new ColonyPaint(
                new SolidBrush(color),
                new Pen(color, 1.5f),
                new SolidBrush(Color.FromArgb(70, color)),
                new Pen(color, 2f));
        }).ToArray();
    }

    /// <summary>"Red - thieves" etc., built from the colony's personality settings.</summary>
    private static string DescribeColony(Colony colony)
    {
        var traits = new List<string>();
        if (colony.ThieveryMultiplier > 1f) traits.Add("thieves");
        if (colony.SpeedMultiplier > 1f) traits.Add("fast");
        if (colony.SenseMultiplier > 1f) traits.Add("keen senses");
        if (colony.Aggression > 0.5f || colony.PushMultiplier > 1f) traits.Add("aggressive");
        if (colony.PheromoneStrength != 1f) traits.Add($"scent x{colony.PheromoneStrength:0.##}");
        return traits.Count == 0 ? colony.Name : $"{colony.Name} - {string.Join(", ", traits)}";
    }

    private SolidBrush SugarBrush(Sugar sugar) =>
        _sugarBrushes[(int)MathF.Round(Math.Clamp(sugar.Freshness, 0f, 1f) * (SugarShades - 1))];

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;

        int gridW = _simulation.Settings.GridWidth;
        int gridH = _simulation.Settings.GridHeight;

        // Fit the world into the control, keeping its aspect ratio (exactly 1px per unit at the default size).
        float scale = Math.Max(0.01f, Math.Min((float)ClientSize.Width / gridW, (float)ClientSize.Height / gridH));
        float originX = (ClientSize.Width - gridW * scale) / 2f;
        float originY = (ClientSize.Height - gridH * scale) / 2f;

        // Grid units -> screen pixels. Y is flipped so +Y is up, matching Unity.
        PointF ToScreen(Vec2 p) => new(originX + p.X * scale, originY + (gridH - p.Y) * scale);

        // Ground and guide lines.
        g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(_groundBrush, originX, originY, gridW * scale, gridH * scale);
        for (int x = GridLineSpacing; x < gridW; x += GridLineSpacing)
            g.DrawLine(_gridPen, originX + x * scale, originY, originX + x * scale, originY + gridH * scale);
        for (int y = GridLineSpacing; y < gridH; y += GridLineSpacing)
            g.DrawLine(_gridPen, originX, originY + y * scale, originX + gridW * scale, originY + y * scale);
        g.DrawRectangle(_borderPen, originX, originY, gridW * scale - 1, gridH * scale - 1);

        DrawTrails(g, originX, originY, scale);

        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Colony names and traits, just above each nest (below it if the nest is near the top edge).
        foreach (var colony in _simulation.Colonies)
        {
            var paint = _colonyPaint[colony.Id];
            string label = DescribeColony(colony);
            var size = g.MeasureString(label, _labelFont);
            var nest = ToScreen(colony.NestPosition);
            float gap = colony.NestRadius * scale + 14;
            float x = Math.Clamp(nest.X - size.Width / 2, originX + 2, originX + gridW * scale - size.Width - 2);
            float y = nest.Y - gap - size.Height;
            if (y < originY + 2) y = nest.Y + gap;
            g.DrawString(label, _labelFont, paint.Ant, x, y);
        }

        // Walls.
        foreach (var wall in _simulation.Walls)
        {
            using var pen = new Pen(_wallColor, Math.Max(1f, wall.Thickness * scale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            g.DrawLines(pen, wall.Points.Select(ToScreen).ToArray());
        }

        // Nests.
        foreach (var colony in _simulation.Colonies)
        {
            var paint = _colonyPaint[colony.Id];
            var c = ToScreen(colony.NestPosition);
            float r = colony.NestRadius * scale;
            g.FillEllipse(paint.NestFill, c.X - r, c.Y - r, r * 2, r * 2);
            g.DrawEllipse(paint.NestRing, c.X - r, c.Y - r, r * 2, r * 2);
        }

        // Sugar on the ground and stored at nests (carried cubes are drawn with their ant).
        float cube = _simulation.Settings.SugarCubeSize * scale;
        g.SmoothingMode = SmoothingMode.None;
        foreach (var sugar in _simulation.Sugar)
        {
            if (sugar.IsDecayed || sugar.IsCarried) continue;
            var p = ToScreen(sugar.Position);
            g.FillRectangle(SugarBrush(sugar), p.X - cube / 2, p.Y - cube / 2, cube, cube);
        }

        // Ants.
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const float antRadius = 3f;
        const float headingLength = 7f;
        const float carryOffset = 5f;
        // Ant bodies and heading lines go into a pixel buffer drawn with one DrawImage call: GDI+ is slow at
        // thousands of tiny shapes. Guard rings and health bars (few) are collected and drawn after.
        BeginAntLayer();
        _guardRings.Reset();
        _healthBacks.Clear();
        _healthFills.Clear();
        foreach (var ant in _simulation.Ants)
        {
            if (ant.IsGone) continue;

            var p = ToScreen(ant.Position);

            if (!ant.IsAlive)
            {
                // A dead ant: a yellow X, fading out.
                const float arm = 3.5f;
                _effectPen.Color = Color.FromArgb((int)(Math.Clamp(ant.Visibility, 0f, 1f) * 255), SparkColor);
                g.DrawLine(_effectPen, p.X - arm, p.Y - arm, p.X + arm, p.Y + arm);
                g.DrawLine(_effectPen, p.X - arm, p.Y + arm, p.X + arm, p.Y - arm);
                continue;
            }

            int color = _antColors[ant.Colony.Id];
            var dir = ant.Direction;
            PlotLine(p.X, p.Y, p.X + dir.X * headingLength, p.Y - dir.Y * headingLength, color);
            StampDisc(p.X, p.Y, color);
            if (ant.IsGuard)
                _guardRings.AddEllipse(p.X - antRadius - 1, p.Y - antRadius - 1, antRadius * 2 + 2, antRadius * 2 + 2);

            float health = ant.Health / _simulation.Settings.AntMaxHealth;
            if (health < 1f)
            {
                const float barWidth = 8f, barHeight = 2f, barGap = 6f;
                float bx = p.X - barWidth / 2, by = p.Y - barGap - barHeight;
                _healthBacks.Add(new RectangleF(bx, by, barWidth, barHeight));
                _healthFills.Add(new RectangleF(bx, by, barWidth * Math.Clamp(health, 0f, 1f), barHeight));
            }
        }
        EndAntLayer(g);

        g.DrawPath(Pens.White, _guardRings);

        g.SmoothingMode = SmoothingMode.None;
        if (_healthBacks.Count > 0)
        {
            g.FillRectangles(_healthBackBrush, _healthBacks.ToArray());
            g.FillRectangles(_healthBrush, _healthFills.ToArray());
        }

        // Carried sugar on top.
        foreach (var ant in _simulation.Ants)
        {
            if (!ant.IsAlive || ant.CarriedSugar is not { } carried) continue;
            var p = ToScreen(ant.Position);
            var dir = ant.Direction;
            float cx = p.X + dir.X * carryOffset, cy = p.Y - dir.Y * carryOffset;
            g.FillRectangle(SugarBrush(carried), cx - cube / 2, cy - cube / 2, cube, cube);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;

        DrawSparks(g, scale, ToScreen);
    }

    private static float[] MakeDisc(float radius)
    {
        const int size = 7, half = size / 2;
        var mask = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // 4x4 supersampling of each pixel.
                int inside = 0;
                for (int sy = 0; sy < 4; sy++)
                    for (int sx = 0; sx < 4; sx++)
                    {
                        float dx = x - half + (sx + 0.5f) / 4f - 0.5f, dy = y - half + (sy + 0.5f) / 4f - 0.5f;
                        if (dx * dx + dy * dy <= radius * radius) inside++;
                    }
                mask[y * size + x] = inside / 16f;
            }
        return mask;
    }

    private void BeginAntLayer()
    {
        int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
        if (_antLayer == null || _layerWidth != w || _layerHeight != h)
        {
            _antLayer?.Dispose();
            _antLayer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _antPixels = new int[w * h];
            _layerWidth = w;
            _layerHeight = h;
        }
        else
        {
            Array.Clear(_antPixels);
        }
    }

    private void EndAntLayer(Graphics g)
    {
        var data = _antLayer!.LockBits(new Rectangle(0, 0, _layerWidth, _layerHeight), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(_antPixels, 0, data.Scan0, _antPixels.Length);
        _antLayer.UnlockBits(data);
        var oldInterpolation = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImageUnscaled(_antLayer, 0, 0);
        g.InterpolationMode = oldInterpolation;
    }

    /// <summary>Blends a colour (ARGB, opaque) into the ant layer at the given coverage 0..1.</summary>
    private void Plot(int x, int y, int color, float coverage)
    {
        if ((uint)x >= (uint)_layerWidth || (uint)y >= (uint)_layerHeight || coverage <= 0f) return;
        int i = y * _layerWidth + x;
        int dst = _antPixels[i];
        float keep = 1f - coverage;
        int a = (int)(255 * coverage + ((dst >> 24) & 0xFF) * keep);
        int r = (int)(((color >> 16) & 0xFF) * coverage + ((dst >> 16) & 0xFF) * keep);
        int gr = (int)(((color >> 8) & 0xFF) * coverage + ((dst >> 8) & 0xFF) * keep);
        int b = (int)((color & 0xFF) * coverage + (dst & 0xFF) * keep);
        _antPixels[i] = (a << 24) | (r << 16) | (gr << 8) | b;
    }

    private void StampDisc(float cx, float cy, int color)
    {
        int x0 = (int)MathF.Round(cx) - 3, y0 = (int)MathF.Round(cy) - 3;
        for (int y = 0; y < 7; y++)
            for (int x = 0; x < 7; x++)
                Plot(x0 + x, y0 + y, color, DiscCoverage[y * 7 + x]);
    }

    /// <summary>A roughly 1.5 px line: full pixels along it plus half-covered neighbours.</summary>
    private void PlotLine(float x0, float y0, float x1, float y1, int color)
    {
        float dx = x1 - x0, dy = y1 - y0;
        int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy))));
        bool steep = MathF.Abs(dy) > MathF.Abs(dx);
        for (int k = 0; k <= steps; k++)
        {
            float t = k / (float)steps;
            float x = x0 + dx * t, y = y0 + dy * t;
            int px = (int)MathF.Round(x), py = (int)MathF.Round(y);
            Plot(px, py, color, 1f);
            if (steep) Plot(x > px ? px + 1 : px - 1, py, color, 0.5f);
            else Plot(px, y > py ? py + 1 : py - 1, color, 0.5f);
        }
    }

    /// <summary>Starts a spark burst for each new scuffle, then draws the bursts, growing and fading.</summary>
    private void DrawSparks(Graphics g, float scale, Func<Vec2, PointF> toScreen)
    {
        float now = _simulation.ElapsedTime;
        if (now < _lastTime) _sparks.Clear(); // restarted
        _lastTime = now;

        var ants = _simulation.Ants;
        if (_wasScuffling.Length < ants.Count) Array.Resize(ref _wasScuffling, ants.Count);
        foreach (var ant in ants)
        {
            bool scuffling = ant.IsAlive && ant.IsScuffling;
            if (scuffling && !_wasScuffling[ant.Id] && ant.ScuffleOpponent is { } other && ant.Id < other.Id)
            {
                var mid = (ant.Position + other.Position) * 0.5f;
                _sparks.Add(new Spark(mid, now, ant.Id * 0.7f));
            }
            _wasScuffling[ant.Id] = scuffling;
        }

        _sparks.RemoveAll(s => now - s.Born > SparkLifetime);
        foreach (var spark in _sparks)
        {
            float age = (now - spark.Born) / SparkLifetime; // 0..1
            var where = toScreen(spark.Where);
            _effectPen.Color = Color.FromArgb((int)((1f - age) * 255), SparkColor);
            float inner = (2f + 6f * age) * scale;
            float outer = inner + (5f * (1f - age) + 1f) * scale;
            for (int k = 0; k < SparkLines; k++)
            {
                float angle = spark.Spin + k * MathF.Tau / SparkLines + (k % 2) * 0.3f;
                float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
                g.DrawLine(_effectPen,
                    where.X + cos * inner, where.Y + sin * inner,
                    where.X + cos * outer, where.Y + sin * outer);
            }
        }
    }

    /// <summary>
    /// Renders all colonies' pheromone maps into one small bitmap (one pixel per cell, colours mixed by strength)
    /// and stretches it over the world.
    /// </summary>
    private void DrawTrails(Graphics g, float originX, float originY, float scale)
    {
        var colonies = _simulation.Colonies;
        if (colonies.Count == 0) return;

        // Mixing and stretching the trail maps is costly and trails change slowly, so the screen-sized result is
        // cached and only rebuilt every few frames (or when the window or world changes).
        int sw = Math.Max(1, ClientSize.Width), sh = Math.Max(1, ClientSize.Height);
        var key = (originX, originY, scale);
        bool stale = _trailScreen == null || _trailScreen.Width != sw || _trailScreen.Height != sh ||
                     _trailKey != key || _simulation.ElapsedTime < _trailTime || ++_trailFrames >= TrailRedrawFrames;
        if (stale)
        {
            if (_trailScreen == null || _trailScreen.Width != sw || _trailScreen.Height != sh)
            {
                _trailScreen?.Dispose();
                _trailScreen = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
            }
            _trailKey = key;
            _trailTime = _simulation.ElapsedTime;
            _trailFrames = 0;
            using var tg = Graphics.FromImage(_trailScreen);
            tg.Clear(Color.Transparent);
            RenderTrails(tg, originX, originY, scale);
        }
        g.DrawImageUnscaled(_trailScreen!, 0, 0);
    }

    private void RenderTrails(Graphics g, float originX, float originY, float scale)
    {
        var colonies = _simulation.Colonies;
        var first = colonies[0].Pheromones;
        int w = first.Width, h = first.Height;

        if (_trailBitmap == null || _trailBitmap.Width != w || _trailBitmap.Height != h)
        {
            _trailBitmap?.Dispose();
            _trailBitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            _trailPixels = new int[w * h];
        }

        var colors = colonies.Select(c => _colonyPaint[c.Id].Ant.Color).ToArray();
        bool any = false;
        for (int y = 0; y < h; y++)
        {
            int row = (h - 1 - y) * w; // bitmap rows go down, world +Y goes up
            for (int x = 0; x < w; x++)
            {
                float r = 0, gr = 0, b = 0, weight = 0;
                for (int c = 0; c < colonies.Count; c++)
                {
                    float v = colonies[c].Pheromones[x, y];
                    if (v <= 0f) continue;
                    float a = MathF.Min(1f, v / TrailFullStrength);
                    r += colors[c].R * a; gr += colors[c].G * a; b += colors[c].B * a;
                    weight += a;
                }
                if (weight <= 0f)
                {
                    _trailPixels[row + x] = 0;
                    continue;
                }
                any = true;
                int alpha = (int)(MathF.Min(1f, weight) * TrailMaxAlpha);
                _trailPixels[row + x] = (alpha << 24) | ((int)(r / weight) << 16) | ((int)(gr / weight) << 8) | (int)(b / weight);
            }
        }
        if (!any) return;

        var data = _trailBitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(_trailPixels, 0, data.Scan0, _trailPixels.Length);
        _trailBitmap.UnlockBits(data);

        var oldInterpolation = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float cell = first.CellSize * scale;
        g.DrawImage(_trailBitmap, originX, originY + (_simulation.Settings.GridHeight - h * first.CellSize) * scale, w * cell, h * cell);
        g.InterpolationMode = oldInterpolation;
        g.PixelOffsetMode = oldOffset;
    }

    private static Color Blend(Color a, Color b) =>
        Color.FromArgb((a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gridPen.Dispose();
            _borderPen.Dispose();
            _groundBrush.Dispose();
            _effectPen.Dispose();
            _guardRings.Dispose();
            _antLayer?.Dispose();
            _healthBackBrush.Dispose();
            _healthBrush.Dispose();
            _trailBitmap?.Dispose();
            _trailScreen?.Dispose();
            _labelFont.Dispose();
            foreach (var brush in _sugarBrushes) brush.Dispose();
            foreach (var paint in _colonyPaint) paint.Dispose();
        }
        base.Dispose(disposing);
    }
}
