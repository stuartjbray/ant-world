using System;
using System.Collections.Generic;

namespace AntWorld.Core
{
    /// <summary>
    /// Buckets items by position so "what's near here?" only looks at nearby cells instead of every item.
    /// Rebuilt from scratch each tick (Clear + Add); allocation-free once the buckets have grown.
    /// </summary>
    internal sealed class SpatialGrid<T>
    {
        private readonly float _cellSize;
        private readonly int _columns;
        private readonly int _rows;
        private readonly List<T>[] _cells;

        public SpatialGrid(float width, float height, float cellSize)
        {
            _cellSize = cellSize;
            _columns = Math.Max(1, (int)MathF.Ceiling(width / cellSize));
            _rows = Math.Max(1, (int)MathF.Ceiling(height / cellSize));
            _cells = new List<T>[_columns * _rows];
            for (int i = 0; i < _cells.Length; i++)
                _cells[i] = new List<T>();
        }

        public void Clear()
        {
            foreach (var cell in _cells)
                cell.Clear();
        }

        public void Add(T item, Vec2 position) => _cells[Index(Column(position.X), Row(position.Y))].Add(item);

        /// <summary>Fills <paramref name="results"/> with every item in the cells overlapping the circle (callers check exact distance).</summary>
        public void Query(Vec2 center, float radius, List<T> results)
        {
            results.Clear();
            int c0 = Column(center.X - radius), c1 = Column(center.X + radius);
            int r0 = Row(center.Y - radius), r1 = Row(center.Y + radius);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    results.AddRange(_cells[Index(c, r)]);
        }

        private int Column(float x) => Math.Min(_columns - 1, Math.Max(0, (int)(x / _cellSize)));
        private int Row(float y) => Math.Min(_rows - 1, Math.Max(0, (int)(y / _cellSize)));
        private int Index(int column, int row) => row * _columns + column;
    }
}
