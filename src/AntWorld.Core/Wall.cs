using System;
using System.Collections.Generic;

namespace AntWorld.Core
{
    /// <summary>
    /// A thin, wiggly, impassable wall: a polyline of <see cref="Points"/> with a given <see cref="Thickness"/>.
    /// Draw it as a line strip (Unity: LineRenderer with these points and width = Thickness).
    /// </summary>
    public sealed class Wall
    {
        private readonly Vec2[] _points;
        private readonly float _minX, _minY, _maxX, _maxY;

        internal Wall(int id, IReadOnlyList<Vec2> points, float thickness)
        {
            if (points.Count < 2) throw new ArgumentException("A wall needs at least two points.", nameof(points));

            Id = id;
            Thickness = thickness;
            _points = new Vec2[points.Count];
            _minX = _minY = float.MaxValue;
            _maxX = _maxY = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                _points[i] = p;
                _minX = MathF.Min(_minX, p.X);
                _minY = MathF.Min(_minY, p.Y);
                _maxX = MathF.Max(_maxX, p.X);
                _maxY = MathF.Max(_maxY, p.Y);
            }
        }

        public int Id { get; }

        /// <summary>Centre line of the wall, in grid units.</summary>
        public IReadOnlyList<Vec2> Points => _points;

        /// <summary>Full thickness of the wall, in grid units.</summary>
        public float Thickness { get; }

        /// <summary>
        /// The closest point on the wall's centre line to <paramref name="p"/>, if that is within
        /// <paramref name="maxDistance"/>; otherwise false.
        /// </summary>
        internal bool TryGetClosestPoint(Vec2 p, float maxDistance, out Vec2 closest, out float distanceSquared)
        {
            closest = default;
            distanceSquared = float.MaxValue;

            // Cheap bounding-box reject first.
            if (p.X < _minX - maxDistance || p.X > _maxX + maxDistance ||
                p.Y < _minY - maxDistance || p.Y > _maxY + maxDistance)
                return false;

            float limitSq = maxDistance * maxDistance;
            for (int i = 0; i < _points.Length - 1; i++)
            {
                var c = ClosestPointOnSegment(p, _points[i], _points[i + 1]);
                float dSq = Vec2.DistanceSquared(p, c);
                if (dSq < distanceSquared)
                {
                    distanceSquared = dSq;
                    closest = c;
                }
            }
            return distanceSquared <= limitSq;
        }

        internal bool IsWithin(Vec2 p, float distance) => TryGetClosestPoint(p, distance, out _, out _);

        private static Vec2 ClosestPointOnSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            var ab = b - a;
            float lengthSq = ab.LengthSquared;
            if (lengthSq < 1e-12f) return a;
            float t = ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lengthSq;
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            return a + ab * t;
        }
    }
}
