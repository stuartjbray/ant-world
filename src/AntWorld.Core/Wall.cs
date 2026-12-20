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
        internal bool TryGetClosestPoint(Vec2 p, float maxDistance, out Vec2 closest, out float distanceSquared) =>
            TryGetClosestPoint(p, maxDistance, out closest, out distanceSquared, out _);

        /// <summary>As above; <paramref name="atEnd"/> is true when the closest point is one of the wall's two ends.</summary>
        internal bool TryGetClosestPoint(Vec2 p, float maxDistance, out Vec2 closest, out float distanceSquared, out bool atEnd)
        {
            atEnd = false;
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
            if (distanceSquared <= limitSq)
            {
                atEnd = Vec2.DistanceSquared(closest, _points[0]) < 1e-8f ||
                        Vec2.DistanceSquared(closest, _points[_points.Length - 1]) < 1e-8f;
                return true;
            }
            return false;
        }

        /// <summary>True if the straight line from a to b crosses this wall (its centre line).</summary>
        internal bool Blocks(Vec2 a, Vec2 b)
        {
            if (MathF.Max(a.X, b.X) < _minX || MathF.Min(a.X, b.X) > _maxX ||
                MathF.Max(a.Y, b.Y) < _minY || MathF.Min(a.Y, b.Y) > _maxY)
                return false;
            for (int i = 0; i < _points.Length - 1; i++)
                if (SegmentsCross(a, b, _points[i], _points[i + 1]))
                    return true;
            return false;
        }

        private static bool SegmentsCross(Vec2 p1, Vec2 p2, Vec2 q1, Vec2 q2)
        {
            float d1 = Cross(q2 - q1, p1 - q1), d2 = Cross(q2 - q1, p2 - q1);
            if ((d1 > 0f) == (d2 > 0f)) return false;
            float d3 = Cross(p2 - p1, q1 - p1), d4 = Cross(p2 - p1, q2 - p1);
            return (d3 > 0f) != (d4 > 0f);
        }

        private static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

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
