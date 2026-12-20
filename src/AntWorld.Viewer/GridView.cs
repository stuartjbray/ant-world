using System.Drawing.Drawing2D;
using AntWorld.Core;

namespace AntWorld.Viewer;

/// <summary>
/// Draws the world: walls, nests with their stored sugar (fading to black as it decays), loose sugar,
/// and ants (coloured by colony, with a heading line). This is the part Unity will replace.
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
    private readonly Pen _scufflePen = new(Color.FromArgb(255, 220, 80), 1.5f);
    private readonly SolidBrush[] _sugarBrushes;
    private readonly Font _labelFont = new("Segoe UI", 9f, FontStyle.Bold);
    private readonly ColonyPaint[] _colonyPaint;

    private sealed record ColonyPaint(SolidBrush Ant, Pen Heading, SolidBrush NestFill, Pen NestRing, string Label) : IDisposable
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

        _colonyPaint = simulation.Colonies.Select(c =>
        {
            var color = ColorTranslator.FromHtml(c.ColorHex);
            return new ColonyPaint(
                new SolidBrush(color),
                new Pen(color, 1.5f),
                new SolidBrush(Color.FromArgb(70, color)),
                new Pen(color, 2f),
                DescribeColony(c));
        }).ToArray();
    }

    /// <summary>"Red - thieves" etc., built from the colony's personality settings.</summary>
    private static string DescribeColony(Colony colony)
    {
        var traits = new List<string>();
        if (colony.ThieveryMultiplier > 1f) traits.Add("thieves");
        if (colony.SpeedMultiplier > 1f) traits.Add("fast");
        if (colony.SenseMultiplier > 1f) traits.Add("keen senses");
        if (colony.Aggression > 0f || colony.PushMultiplier > 1f) traits.Add("aggressive");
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

        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Colony names and traits, in the corner nearest each nest.
        foreach (var colony in _simulation.Colonies)
        {
            var paint = _colonyPaint[colony.Id];
            var size = g.MeasureString(paint.Label, _labelFont);
            float x = colony.NestPosition.X < gridW / 2f ? originX + 6 : originX + gridW * scale - size.Width - 6;
            float y = colony.NestPosition.Y > gridH / 2f ? originY + 4 : originY + gridH * scale - size.Height - 4;
            g.DrawString(paint.Label, _labelFont, paint.Ant, x, y);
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
        foreach (var ant in _simulation.Ants)
        {
            var paint = _colonyPaint[ant.Colony.Id];
            var p = ToScreen(ant.Position);
            var dir = ant.Direction;
            var tip = new PointF(p.X + dir.X * headingLength, p.Y - dir.Y * headingLength);

            g.DrawLine(paint.Heading, p, tip);
            g.FillEllipse(paint.Ant, p.X - antRadius, p.Y - antRadius, antRadius * 2, antRadius * 2);

            if (ant.CarriedSugar is { } carried)
            {
                float cx = p.X + dir.X * carryOffset, cy = p.Y - dir.Y * carryOffset;
                g.FillRectangle(SugarBrush(carried), cx - cube / 2, cy - cube / 2, cube, cube);
            }

            if (ant.IsScuffling)
            {
                const float ring = antRadius + 2.5f;
                g.DrawEllipse(_scufflePen, p.X - ring, p.Y - ring, ring * 2, ring * 2);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gridPen.Dispose();
            _borderPen.Dispose();
            _groundBrush.Dispose();
            _scufflePen.Dispose();
            _labelFont.Dispose();
            foreach (var brush in _sugarBrushes) brush.Dispose();
            foreach (var paint in _colonyPaint) paint.Dispose();
        }
        base.Dispose(disposing);
    }
}
