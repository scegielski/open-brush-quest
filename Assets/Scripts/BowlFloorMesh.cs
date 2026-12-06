using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal static class BowlFloorMesh
    {
        private const double kCoordinateTolerance = 1e-7;

        private readonly struct Edge
        {
            private readonly Vector2 m_Left;
            private readonly Vector2 m_Right;
            public readonly int Outline;

            public Edge(Vector2 a, Vector2 b, int outline)
            {
                (m_Left, m_Right) = a.x <= b.x ? (a, b) : (b, a);
                Outline = outline;
            }

            public double MinX => m_Left.x;
            public double MaxX => m_Right.x;
            public float MinZ => Mathf.Min(m_Left.y, m_Right.y);
            public float MaxZ => Mathf.Max(m_Left.y, m_Right.y);

            public double ZAt(double x) =>
                m_Left.y + (x - MinX) / (MaxX - MinX) * ((double)m_Right.y - m_Left.y);
        }

        // Openings are in world XZ. The completed surface is local to center and faces up.
        internal static Mesh Create(Vector3 center, float halfExtent, IReadOnlyList<Vector2[]> openings)
        {
            var edges = new List<Edge>
            {
                new(new Vector2(-halfExtent, -halfExtent), new Vector2(halfExtent, -halfExtent), 0),
                new(new Vector2(-halfExtent, halfExtent), new Vector2(halfExtent, halfExtent), 0)
            };
            var origin = new Vector2(center.x, center.z);
            for (int i = 0; i < openings.Count; ++i)
                AddOpening(edges, openings[i], origin, halfExtent, i + 1);

            edges.Sort((a, b) => a.MinX.CompareTo(b.MinX));
            var cuts = CollectSlabBoundaries(edges, halfExtent);
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var active = new List<Edge>();
            var crossings = new List<(Edge Edge, double Z)>();
            var insideOpening = new bool[openings.Count + 1];
            int nextEdge = 0;
            double left = cuts[0];
            for (int i = 1; i < cuts.Count; ++i)
            {
                double right = cuts[i];
                if (right - left <= kCoordinateTolerance)
                    continue;

                // No edges start, end, or cross in this strip, so the order at its middle
                // also describes every open interval between its sides.
                double middle = (left + right) * 0.5;
                while (nextEdge < edges.Count && edges[nextEdge].MinX < middle)
                    active.Add(edges[nextEdge++]);
                RemoveExpired(active, middle);
                crossings.Clear();
                foreach (var edge in active)
                    crossings.Add((edge, edge.ZAt(middle)));
                crossings.Sort((a, b) => a.Z.CompareTo(b.Z));
                AddSolidSpans(crossings, insideOpening, left, right, vertices, triangles);
                left = right;
            }

            var mesh = new Mesh { name = "Calibrated floor with bowl cutouts" };
            if (vertices.Count > ushort.MaxValue)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        private static void AddOpening(List<Edge> edges, Vector2[] opening, Vector2 origin, float extent, int id)
        {
            if (opening == null || opening.Length < 3)
                return;
            foreach (var point in opening)
            {
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y))
                    return;
            }

            Vector2 previous = opening[^1] - origin;
            foreach (var point in opening)
            {
                Vector2 current = point - origin;
                var edge = new Edge(previous, current, id);
                // Vertical segments have no crossings inside a strip. Adjacent edges
                // contribute their X coordinates at the matching strip boundary.
                if (edge.MinX < edge.MaxX && edge.MinX < extent && edge.MaxX > -extent)
                    edges.Add(edge);
                previous = current;
            }
        }

        private static List<double> CollectSlabBoundaries(List<Edge> edges, float extent)
        {
            var cuts = new List<double>(2 * edges.Count);
            var active = new List<Edge>();
            foreach (var edge in edges)
            {
                double left = Math.Max(-extent, edge.MinX);
                double right = Math.Min(extent, edge.MaxX);
                cuts.Add(left);
                cuts.Add(right);
                RemoveExpired(active, left);
                foreach (var other in active)
                {
                    if (edge.MaxZ < other.MinZ || edge.MinZ > other.MaxZ)
                        continue;

                    double overlapEnd = Math.Min(right, other.MaxX);
                    double first = edge.ZAt(left) - other.ZAt(left);
                    double last = edge.ZAt(overlapEnd) - other.ZAt(overlapEnd);
                    if (first < 0 && last > 0 || first > 0 && last < 0)
                        cuts.Add(left + (overlapEnd - left) * first / (first - last));
                }
                active.Add(edge);
            }
            cuts.Sort();
            return cuts;
        }

        private static void RemoveExpired(List<Edge> active, double x)
        {
            for (int i = active.Count - 1; i >= 0; --i)
            {
                if (active[i].MaxX > x)
                    continue;
                active[i] = active[^1];
                active.RemoveAt(active.Count - 1);
            }
        }

        private static void AddSolidSpans(List<(Edge Edge, double Z)> crossings, bool[] insideOpening,
            double left, double right, List<Vector3> vertices, List<int> triangles)
        {
            Array.Clear(insideOpening, 0, insideOpening.Length);
            int openingsInside = 0;
            Edge lower = default;
            for (int i = 0; i < crossings.Count;)
            {
                bool wasSolid = insideOpening[0] && openingsInside == 0;
                (Edge boundary, double z) = crossings[i];
                do
                {
                    int outline = crossings[i++].Edge.Outline;
                    insideOpening[outline] = !insideOpening[outline];
                    if (outline != 0)
                        openingsInside += insideOpening[outline] ? 1 : -1;
                }
                while (i < crossings.Count && crossings[i].Z - z <= kCoordinateTolerance);

                // Each opening uses parity, but overlapping openings are subtracted as a union.
                bool isSolid = insideOpening[0] && openingsInside == 0;
                if (!wasSolid && isSolid)
                    lower = boundary;
                else if (wasSolid && !isSolid)
                    AddSpan(lower, boundary, left, right, vertices, triangles);
            }
        }

        private static void AddSpan(Edge lower, Edge upper, double left, double right,
            List<Vector3> vertices, List<int> triangles)
        {
            float x0 = (float)left;
            float x1 = (float)right;
            float lowerLeft = (float)lower.ZAt(left);
            float upperLeft = (float)upper.ZAt(left);
            float lowerRight = (float)lower.ZAt(right);
            float upperRight = (float)upper.ZAt(right);
            if (x0 >= x1 || lowerLeft >= upperLeft && lowerRight >= upperRight)
                return;

            int start = vertices.Count;
            vertices.Add(new Vector3(x0, 0f, lowerLeft));
            vertices.Add(new Vector3(x0, 0f, upperLeft));
            vertices.Add(new Vector3(x1, 0f, upperRight));
            vertices.Add(new Vector3(x1, 0f, lowerRight));
            if (lowerLeft < upperLeft)
            {
                triangles.Add(start);
                triangles.Add(start + 1);
                triangles.Add(start + 2);
            }
            if (lowerRight < upperRight)
            {
                triangles.Add(start);
                triangles.Add(start + 2);
                triangles.Add(start + 3);
            }
        }
    }
}
