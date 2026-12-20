using System;

namespace AntWorld.Core
{
    /// <summary>
    /// One colony's pheromone trail strength over the world, on a grid of square cells.
    /// Ants carrying sugar lay it; searching ants of the same colony follow it; it evaporates over time.
    /// Read-only from outside: a view can draw it as a texture (cell (x, y) covers
    /// [x, x+1) x [y, y+1) times <see cref="CellSize"/>, with +Y up).
    /// </summary>
    public sealed class PheromoneMap
    {
        private readonly float[] _cells;

        internal PheromoneMap(float worldWidth, float worldHeight, float cellSize)
        {
            CellSize = cellSize;
            Width = Math.Max(1, (int)MathF.Ceiling(worldWidth / cellSize));
            Height = Math.Max(1, (int)MathF.Ceiling(worldHeight / cellSize));
            _cells = new float[Width * Height];
        }

        /// <summary>Number of cells across.</summary>
        public int Width { get; }

        /// <summary>Number of cells up.</summary>
        public int Height { get; }

        /// <summary>Edge length of a cell in grid units.</summary>
        public float CellSize { get; }

        /// <summary>Strength in cell (x, y); 0 = none. y = 0 is the bottom row.</summary>
        public float this[int x, int y] => _cells[y * Width + x];

        /// <summary>Strength at a world position (0 outside the world).</summary>
        public float Sample(Vec2 position)
        {
            int x = (int)MathF.Floor(position.X / CellSize);
            int y = (int)MathF.Floor(position.Y / CellSize);
            if (x < 0 || y < 0 || x >= Width || y >= Height) return 0f;
            return _cells[y * Width + x];
        }

        /// <summary>The strongest cell in the 3x3 patch around a world position (0 outside the world).</summary>
        public float SampleNearby(Vec2 position)
        {
            int cx = (int)MathF.Floor(position.X / CellSize);
            int cy = (int)MathF.Floor(position.Y / CellSize);
            float best = 0f;
            for (int y = Math.Max(0, cy - 1); y <= Math.Min(Height - 1, cy + 1); y++)
                for (int x = Math.Max(0, cx - 1); x <= Math.Min(Width - 1, cx + 1); x++)
                    best = MathF.Max(best, _cells[y * Width + x]);
            return best;
        }

        internal void Deposit(Vec2 position, float amount, float max)
        {
            int x = Math.Clamp((int)MathF.Floor(position.X / CellSize), 0, Width - 1);
            int y = Math.Clamp((int)MathF.Floor(position.Y / CellSize), 0, Height - 1);
            int i = y * Width + x;
            _cells[i] = MathF.Min(max, _cells[i] + amount);
        }

        /// <summary>Multiplies every cell by <paramref name="factor"/>; cells below <paramref name="floor"/> become 0.</summary>
        internal void Evaporate(float factor, float floor)
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                float v = _cells[i];
                if (v == 0f) continue;
                v *= factor;
                _cells[i] = v < floor ? 0f : v;
            }
        }

        internal void Clear() => Array.Clear(_cells, 0, _cells.Length);
    }
}
