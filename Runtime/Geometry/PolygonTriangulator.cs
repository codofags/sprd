using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Unity-facing adapter over the engine-independent Core.Geometry polygon triangulator.</summary>
    public static class PolygonTriangulator
    {
        public static bool TryTriangulate(Profile2D profile, out List<int> triangles, out string error,
            float epsilon = 0f)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            return TryTriangulate(profile.Points, profile.IsCounterClockwise, out triangles, out error, epsilon);
        }

        public static bool TryTriangulate(IReadOnlyList<Vector2> points, bool counterClockwise,
            out List<int> triangles, out string error, float epsilon = 0f)
        {
            triangles = new List<int>();
            if (points == null) { error = "Triangulation input is null."; return false; }
            KernelVector2[] converted = new KernelVector2[points.Count];
            for (int i = 0; i < points.Count; i++) converted[i] = new KernelVector2(points[i].x, points[i].y);
            return SimplePolygonTriangulator.TryTriangulate(converted, counterClockwise,
                out triangles, out error, epsilon);
        }

        public static bool TryTriangulate(IReadOnlyList<KernelVector2> points, bool counterClockwise,
            out List<int> triangles, out string error, float epsilon = 0f)
        {
            return SimplePolygonTriangulator.TryTriangulate(points, counterClockwise, out triangles, out error, epsilon);
        }
    }
}
