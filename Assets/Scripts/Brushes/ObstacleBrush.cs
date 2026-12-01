// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    public sealed class ObstacleBrush : GeometryBrush
    {
        internal enum Shape { None, Bank, Rail, Stairs, SteelLedge, PoolLedge }

        internal const int WidthStepHalfInches = 12;
        private const float Inch = TransitionBrush.UnitsPerInch;
        private const int MaxStations = 300;
        private const int TubeSides = 24;
        private static readonly Vector4 Concrete = new(1f, 0f, 0f, 0f);
        private static readonly Vector4 Pool = Vector4.zero;
        private static readonly Vector4 Steel = new(0f, 0f, 1f, 0f);
        private readonly List<Knot> m_Stations = new();
        private readonly List<float> m_Distances = new();
        private readonly List<Plane> m_StationSurfaceBases = new();
        private Shape m_Shape;

        internal int PreviewWidthHalfInches { private get; set; }
        internal bool? PreviewClosed { private get; set; }
        internal ConstructionStrokeSettings? PreviewConstruction { private get; set; }
        internal IReadOnlyList<PointerManager.ControlPoint> PreviewSourcePoints { private get; set; }

        public ObstacleBrush() : base(bCanBatch: true, upperBoundVertsPerKnot: 0,
            bDoubleSided: false, bSmoothPositions: false) { }

        internal static Shape ShapeFor(BrushDescriptor brush) => brush?.m_DurableName switch
        {
            "Bank" => Shape.Bank,
            "Rail" => Shape.Rail,
            "Stairs" => Shape.Stairs,
            "Steel Ledge" => Shape.SteelLedge,
            "Pool Ledge" => Shape.PoolLedge,
            _ => Shape.None,
        };

        internal static bool HasGrindEdge(Shape shape) => shape is Shape.Rail or Shape.SteelLedge or Shape.PoolLedge;

        internal static bool UsesConstructionPlane(BrushDescriptor brush) =>
            ShapeFor(brush) is Shape.Bank or Shape.Rail or Shape.SteelLedge or Shape.PoolLedge;

        internal static int WidthHalfInches(Shape shape, int stored) => Mathf.Clamp(stored == 0
            ? shape == Shape.Rail ? 48 : shape == Shape.Stairs ? 120 : 96
            : stored, WidthStepHalfInches, SlabBrush.MaxWidthHalfInches);

        public override GeometryPool.VertexLayout GetVertexLayout(BrushDescriptor desc) => new()
        {
            bUseNormals = true,
            bUseColors = true,
            bUseTangents = true,
            uv0Size = 2,
            uv0Semantic = GeometryPool.Semantic.XyIsUv,
            uv1Size = 4,
            uv1Semantic = GeometryPool.Semantic.XyIsUv
        };

        protected override void InitBrush(BrushDescriptor desc, TrTransform localPointerXf)
        {
            base.InitBrush(desc, localPointerXf);
            m_Shape = ShapeFor(desc);
            m_geometry.Layout = GetVertexLayout(desc);
        }

        protected override bool ForceAllKnots => true;
        public override float GetSpawnInterval(float pressure01) => 1e-5f;
        public override bool IsOutOfVerts() => false;
        public override bool ShouldCurrentLineEnd() => false;

        protected override void ControlPointsChanged(int firstChanged)
        {
            m_geometry.NumVerts = 0;
            m_geometry.m_Tris.SetCount(0);
            bool closed = PreviewClosed ?? (m_StrokeData != null && SplineCurve.IsClosed(m_StrokeData));
            var construction = PreviewConstruction ?? m_StrokeData?.m_Construction ?? default;
            if (m_PreviewMode || !CollectStations(ref closed, construction.SampleSurfaceBases))
                return;

            float inch = Inch * POINTER_TO_LOCAL;
            float width = 0.5f * inch * WidthHalfInches(m_Shape,
                PreviewWidthHalfInches != 0 ? PreviewWidthHalfInches : m_StrokeData?.m_SlabDimensions.WidthHalfInches ?? 0);
            if (!float.IsFinite(inch) || inch <= 0f)
                return;

            float floor = App.Instance != null ? App.Scene.ConstructionBaseFor(m_StrokeData) : 0f;
            if (m_Shape == Shape.Rail)
            {
                float radius = Mathf.Clamp(construction.RailRadiusHalfInches == 0 ? 2 :
                    construction.RailRadiusHalfInches, 1, 24) * (0.5f * inch);
                Sweep(TubeProfile(radius), Steel, closed, floor, radius, width);
                BuildRailSupports(floor, inch, radius, width, closed);
                return;
            }

            if (m_Shape == Shape.Stairs)
            {
                BuildStairs(inch, width, closed, construction.StairTreads);
                return;
            }
            Sweep(null, Concrete, closed, floor, inch, width);
            if (m_Shape == Shape.SteelLedge)
            {
                Sweep(TubeProfile(inch), Steel, closed, floor, inch, width);
            }
            else if (m_Shape == Shape.PoolLedge)
            {
                float copingDepth = Mathf.Min(width, 9f * inch);
                var profile = new Vector2[]
                {
                    new(inch, 0f),
                    new(copingDepth, 0f),
                    new(copingDepth, -2f * inch),
                    new(-0.65f * inch, -2f * inch),
                    new(-0.85f * inch, -1.25f * inch),
                    new(-0.45f * inch, -0.45f * inch),
                    Vector2.zero,
                };
                Sweep(profile, Pool, closed, floor, inch, width);
            }
        }

        private void AddStation(Knot knot, Plane surface)
        {
            float distance = 0f;
            if (m_Stations.Count > 0)
            {
                distance = Vector3.Distance(m_Stations[^1].point.m_Pos, knot.point.m_Pos);
                if (distance <= 1e-5f || !float.IsFinite(distance))
                    return;
                distance += m_Distances[^1];
            }
            m_Stations.Add(knot);
            m_Distances.Add(distance);
            m_StationSurfaceBases.Add(surface);
        }

        private bool CollectStations(ref bool closed, Plane[] sampleSurfaces)
        {
            m_Stations.Clear();
            m_Distances.Clear();
            m_StationSurfaceBases.Clear();
            var source = PreviewSourcePoints ?? m_StrokeData?.m_ControlPoints;
            bool hasSurfaces = m_Shape == Shape.Rail && sampleSurfaces != null && sampleSurfaces.Length == source?.Count;
            int last = m_knots.Count - 1;
            int stride = Mathf.Max(1, Mathf.CeilToInt(last / (MaxStations - 2f)));
            int sourceIndex = 0;
            for (int i = 0; i <= last; i += stride)
                AddStation(m_knots[i], SurfaceFor(m_knots[i]));
            if (last > 0 && last % stride != 0)
                AddStation(m_knots[last], SurfaceFor(m_knots[last]));
            closed = closed && m_Stations.Count >= 3;
            if (closed)
                AddStation(m_Stations[0], m_StationSurfaceBases[0]);
            return m_Stations.Count >= 2;

            Plane SurfaceFor(Knot knot)
            {
                if (!hasSurfaces)
                    return default;
                // Preview and playback can have different numbers of duplicate or skipped knots.
                int matched = sourceIndex;
                while (matched < source.Count && !source[matched].m_Pos.Equals(knot.point.m_Pos))
                    matched++;
                if (matched == source.Count)
                    return default;
                sourceIndex = matched;
                return sampleSurfaces[sourceIndex];
            }
        }

        private Vector3 PathDirection(int station, bool closed)
        {
            int previous = station > 0 ? station - 1 : closed ? m_Stations.Count - 2 : 0;
            int next = station < m_Stations.Count - 1 ? station + 1 : closed ? 1 : station;
            Vector3 direction = m_Stations[next].point.m_Pos - m_Stations[previous].point.m_Pos;
            Vector3 planar = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            if (planar == Vector3.zero)
                planar = Vector3.ProjectOnPlane(m_Stations[station].point.m_Orient * Vector3.forward, Vector3.up).normalized;
            return planar == Vector3.zero ? Vector3.forward : planar;
        }

        private static Vector2[] TubeProfile(float inch)
        {
            var profile = new Vector2[TubeSides];
            for (int i = 0; i < profile.Length; ++i)
            {
                float angle = i * (2f * Mathf.PI / profile.Length);
                profile[i] = inch * new Vector2(Mathf.Sin(angle), Mathf.Cos(angle) - 1f);
            }
            return profile;
        }

        private void FillBodyProfile(Vector2[] profile, float bottom, float inch, float width)
        {
            if (m_Shape == Shape.Bank)
            {
                float halfWidth = width * 0.5f;
                profile[0] = new Vector2(-halfWidth, 0f);
                profile[1] = new Vector2(halfWidth, 0f);
                profile[2] = new Vector2(halfWidth, bottom);
                profile[3] = new Vector2(-halfWidth, bottom);
                return;
            }
            float top = m_Shape == Shape.PoolLedge ? -0.04f * inch : 0f;
            profile[0] = new Vector2(0f, top);
            profile[1] = new Vector2(width, top);
            profile[2] = new Vector2(width, Mathf.Min(bottom, top - 0.5f * inch));
            profile[3] = new Vector2(0f, profile[2].y);
        }

        private void Sweep(Vector2[] fixedProfile, Vector4 material, bool closed, float floor,
            float inch, float width)
        {
            bool tube = material == Steel;
            int count = fixedProfile?.Length ?? 4;
            var profile = fixedProfile ?? new Vector2[count];
            var previous = new Vector3[count];
            var row = new Vector3[count];
            var previousNormals = tube ? new Vector3[count] : null;
            var normals = tube ? new Vector3[count] : null;
            for (int i = 0; i < m_Stations.Count; ++i)
            {
                var station = m_Stations[i];
                Vector3 center = station.point.m_Pos;
                Vector3 forward = PathDirection(i, closed);
                Vector3 side = Vector3.Cross(Vector3.up, forward);
                Vector3 up = tube ? TubeUp(i, closed, side) : Vector3.up;
                Color32 color = station.color;
                if (fixedProfile == null)
                    FillBodyProfile(profile, Mathf.Min(-0.5f * inch, floor - center.y), inch, width);
                for (int j = 0; j < count; ++j)
                {
                    row[j] = center + side * profile[j].x + up * profile[j].y;
                    if (tube)
                        normals[j] = (side * profile[j].x + up * (profile[j].y + inch)).normalized;
                }

                if (i > 0)
                {
                    for (int j = 0; j < count; ++j)
                    {
                        int next = (j + 1) % count;
                        float v = material == Pool ? -0.01f : 0f;
                        float endV = v + Vector3.Distance(row[j], row[next]) / TransitionBrush.kConcreteRepeat;
                        if (material == Pool)
                            endV = Mathf.Min(v, endV - 0.05f);
                        Quad(previous[j], row[j], row[next], previous[next], material, color,
                            m_Distances[i - 1] / TransitionBrush.kConcreteRepeat,
                            m_Distances[i] / TransitionBrush.kConcreteRepeat, v, endV,
                            previousNormals?[j] ?? default, normals?[j] ?? default,
                            normals?[next] ?? default, previousNormals?[next] ?? default);
                    }
                }
                if (!closed && (i == 0 || i == m_Stations.Count - 1))
                    Cap(row, material, color, i == 0);
                (previous, row) = (row, previous);
                (previousNormals, normals) = (normals, previousNormals);
            }
        }

        private Vector3 TubeUp(int station, bool closed, Vector3 side)
        {
            int previous = station > 0 ? station - 1 : closed ? m_Stations.Count - 2 : 0;
            int next = station < m_Stations.Count - 1 ? station + 1 : closed ? 1 : station;
            Vector3 tangent = m_Stations[next].point.m_Pos - m_Stations[previous].point.m_Pos;
            Vector3 up = Vector3.Cross(tangent, side).normalized;
            return up == Vector3.zero ? Vector3.up : up;
        }

        private void Cap(Vector3[] row, Vector4 material, Color32 color, bool start)
        {
            for (int i = 1; i < row.Length - 1; ++i)
            {
                Vector3 b = row[start ? i : i + 1];
                Vector3 c = row[start ? i + 1 : i];
                Vector3 normal = Vector3.Cross(b - row[0], c - row[0]);
                if (normal.sqrMagnitude <= 1e-12f)
                    continue;
                int v = m_geometry.NumVerts;
                m_geometry.NumVerts += 3;
                float band = material == Pool ? -0.03f : 0f;
                Vertex(v, row[0], normal.normalized, (b - row[0]).normalized, color, material, 0f, band);
                Vertex(v + 1, b, normal.normalized, (b - row[0]).normalized, color, material, 0.1f, band);
                Vertex(v + 2, c, normal.normalized, (b - row[0]).normalized, color, material, 0.1f, band + 0.01f);
                Triangle(v, v + 1, v + 2);
            }
        }

        private void BuildStairs(float inch, float width, bool closed, int treads)
        {
            // Either drawing direction works. Endpoint heights fix the top and bottom treads.
            if (m_Stations[0].point.m_Pos.y < m_Stations[^1].point.m_Pos.y)
                m_Stations.Reverse();
            Vector3 start = m_Stations[0].point.m_Pos;
            Vector3 end = m_Stations[^1].point.m_Pos;
            float rise = start.y - end.y;
            int risers = closed || rise <= 1e-5f ? 0 : treads > 0
                ? Mathf.Clamp(treads - 1, 1, 39) : Mathf.Clamp(Mathf.CeilToInt(rise / (7f * inch) - 1e-5f), 1, 20);
            float underside = end.y - 2f * inch;

            // Space the treads by horizontal distance, including bends in the spline.
            m_Distances[0] = 0f;
            for (int i = 1; i < m_Stations.Count; ++i)
            {
                Vector3 delta = m_Stations[i].point.m_Pos - m_Stations[i - 1].point.m_Pos;
                m_Distances[i] = m_Distances[i - 1] + new Vector2(delta.x, delta.z).magnitude;
            }
            float length = m_Distances[^1];
            if (length <= 1e-5f)
                return;

            float run = length / (risers + 1);
            int tread = 0;
            float height = start.y;
            float addedDistance = 0f;
            Vector3 center = start;
            float halfWidth = 0.5f * width;
            Vector3 side = Vector3.Cross(Vector3.up, PathDirection(0, closed)) * halfWidth;
            if (!closed)
                StairEnd(start, side, height, underside, m_Stations[0].color, start: true);

            for (int i = 1; i < m_Stations.Count; ++i)
            {
                Vector3 from = m_Stations[i - 1].point.m_Pos;
                var station = m_Stations[i];
                Vector3 target = station.point.m_Pos;
                Vector3 targetSide = Vector3.Cross(Vector3.up, PathDirection(i, closed)) * halfWidth;
                Vector3 fromSide = side;
                float segmentEnd = m_Distances[i];
                float nextRiser = (tread + 1) * run;
                while (tread < risers && nextRiser <= segmentEnd)
                {
                    float t = Mathf.InverseLerp(m_Distances[i - 1], segmentEnd, nextRiser);
                    Vector3 riserCenter = Vector3.Lerp(from, target, t);
                    Vector3 riserSide = Vector3.Slerp(fromSide, targetSide, t);
                    StairTread(center, side, riserCenter, riserSide, height, underside, station.color, addedDistance, nextRiser);
                    float nextHeight = Mathf.Lerp(start.y, end.y, ++tread / (float)risers);
                    StairEnd(riserCenter, riserSide, height, nextHeight, station.color, start: false);
                    (center, side, height, addedDistance) = (riserCenter, riserSide, nextHeight, nextRiser);
                    nextRiser = (tread + 1) * run;
                }
                StairTread(center, side, target, targetSide, height, underside, station.color, addedDistance, segmentEnd);
                (center, side, addedDistance) = (target, targetSide, segmentEnd);
            }
            if (!closed)
                StairEnd(center, side, height, underside, m_Stations[^1].color, start: false);
        }

        private void StairTread(Vector3 from, Vector3 fromSide, Vector3 to, Vector3 toSide, float height,
            float underside, Color32 color, float distance, float nextDistance)
        {
            if (nextDistance - distance <= 1e-5f)
                return;
            from.y = to.y = height;
            Vector3 a = from - fromSide;
            Vector3 b = to - toSide;
            Vector3 c = to + toSide;
            Vector3 d = from + fromSide;
            Vector3 down = Vector3.up * (underside - height);
            float repeat = TransitionBrush.kConcreteRepeat;
            float u0 = distance / repeat;
            float u1 = nextDistance / repeat;
            float v = fromSide.magnitude * 2f / repeat;
            float depth = -down.y / repeat;
            Quad(a, b, c, d, Concrete, color, u0, u1, 0f, v);
            Quad(d + down, c + down, b + down, a + down, Concrete, color, u0, u1, 0f, v);
            Quad(a + down, b + down, b, a, Concrete, color, u0, u1, 0f, depth);
            Quad(d, c, c + down, d + down, Concrete, color, u0, u1, 0f, depth);
        }

        private void StairEnd(Vector3 center, Vector3 side, float top, float bottom, Color32 color, bool start)
        {
            center.y = top;
            Vector3 across = start ? side : -side;
            Vector3 a = center - across;
            Vector3 b = center + across;
            Vector3 down = Vector3.up * (bottom - top);
            float repeat = TransitionBrush.kConcreteRepeat;
            Quad(a, b, b + down, a + down, Concrete, color, 0f, side.magnitude * 2f / repeat, 0f, -down.y / repeat);
        }

        private void BuildRailSupports(float floor, float inch, float radius, float width, bool closed)
        {
            float length = m_Distances[^1];
            float inset = closed ? 0f : Mathf.Min(12f * inch, 0.25f * length);
            float span = length - 2f * inset;
            int gaps = Mathf.Clamp(Mathf.CeilToInt(span / (48f * inch)), 1, 96);
            int next = 1;
            for (int i = 0; i <= gaps; ++i)
            {
                if (closed && i == gaps)
                    break;
                float distance = inset + span * i / gaps;
                while (next < m_Stations.Count - 1 && m_Distances[next] < distance)
                    ++next;
                var station = m_Stations[next];
                float t = Mathf.InverseLerp(m_Distances[next - 1], m_Distances[next], distance);
                Vector3 fromSide = Vector3.Cross(Vector3.up, PathDirection(next - 1, closed));
                Vector3 toSide = Vector3.Cross(Vector3.up, PathDirection(next, closed));
                Vector3 side = Vector3.Slerp(fromSide, toSide, t);
                Vector3 forward = Vector3.Cross(side, Vector3.up);
                Vector3 fromUp = TubeUp(next - 1, closed, fromSide);
                Vector3 toUp = TubeUp(next, closed, toSide);
                Vector3 fromBottom = m_Stations[next - 1].point.m_Pos - fromUp * (2f * radius);
                Vector3 toBottom = station.point.m_Pos - toUp * (2f * radius);
                Vector3 tubeBottom = Vector3.Lerp(fromBottom, toBottom, t);
                Plane surface = RailFootSurface(m_StationSurfaceBases[next - 1], m_StationSurfaceBases[next],
                    tubeBottom, t, floor);
                Vector3 foot = tubeBottom - Vector3.up * (surface.GetDistanceToPoint(tubeBottom) / surface.normal.y);
                Vector3 plateUp = surface.normal;
                Vector3 plateForward = Vector3.ProjectOnPlane(forward, plateUp).normalized;
                Vector3 plateSide = Vector3.Cross(plateUp, plateForward);
                Vector3 postBase = foot + plateUp * (0.7f * inch);
                if (tubeBottom.y <= postBase.y)
                    continue;
                RailPost(postBase, tubeBottom, plateSide, plateForward, side, forward,
                    Vector3.Slerp(fromUp, toUp, t), inch, radius, station.color);
                Vector3 halfThickness = plateUp * (0.35f * inch);
                Box(foot + halfThickness, plateSide * (width * 0.5f), plateForward * (1.5f * inch),
                    halfThickness, station.color);
            }
        }

        private static Plane RailFootSurface(Plane from, Plane to, Vector3 tubeBottom, float t, float floor)
        {
            bool fromSupported = from.normal.y >= 0.1f;
            bool toSupported = to.normal.y >= 0.1f;
            if (fromSupported && toSupported)
                return RampSplineTopology.InterpolateSurfaceBase(from, to, tubeBottom, tubeBottom, t, floor);

            // A post at a slab edge uses the nearer station's support instead of hanging halfway between them.
            var nearest = t < 0.5f ? from : to;
            return nearest.normal.y >= 0.1f ? nearest : new Plane(Vector3.up, -floor);
        }

        private void RailPost(Vector3 bottom, Vector3 top, Vector3 baseX, Vector3 baseZ, Vector3 x, Vector3 z,
            Vector3 tubeUp, float inch, float radius, Color32 color)
        {
            // The foot plate caps the wide end and the narrow saddle ends at the tube's underside.
            const int sides = 12;
            float rise = Mathf.Max(0.25f, tubeUp.y);
            float slope = -Vector3.Dot(tubeUp, z) / rise;
            Vector3 Saddle(Vector3 radial)
            {
                Vector3 offset = radial * Mathf.Min(0.65f * inch, 0.48f * radius);
                float across = Vector3.Dot(offset, x);
                float curve = radius - Mathf.Sqrt(radius * radius - across * across);
                return top + offset + Vector3.up * (curve / rise + slope * Vector3.Dot(offset, z));
            }
            for (int i = 0; i < sides; ++i)
            {
                float a = i * (2f * Mathf.PI / sides);
                float b = (i + 1) * (2f * Mathf.PI / sides);
                var ra = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                var rb = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                Vector3 da = x * ra.x + z * ra.y;
                Vector3 db = x * rb.x + z * rb.y;
                Vector3 ba = baseX * ra.x + baseZ * ra.y;
                Vector3 bb = baseX * rb.x + baseZ * rb.y;
                Quad(bottom + bb * (1.1f * inch), bottom + ba * (1.1f * inch),
                    Saddle(da), Saddle(db), Steel, color, na: bb, nb: ba, nc: da, nd: db);
            }
        }

        private void Box(Vector3 center, Vector3 x, Vector3 z, Vector3 y, Color32 color)
        {
            Vector3 a = center - x - z;
            Vector3 b = center - x + z;
            Vector3 c = center + x + z;
            Vector3 d = center + x - z;
            Quad(a + y, b + y, c + y, d + y, Steel, color);
            Quad(d - y, c - y, b - y, a - y, Steel, color);
            Quad(a - y, b - y, b + y, a + y, Steel, color);
            Quad(b - y, c - y, c + y, b + y, Steel, color);
            Quad(c - y, d - y, d + y, c + y, Steel, color);
            Quad(d - y, a - y, a + y, d + y, Steel, color);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 material, Color32 color,
            float u0 = 0f, float u1 = 0.1f, float v0 = 0f, float v1 = 0.1f,
            Vector3 na = default, Vector3 nb = default, Vector3 nc = default, Vector3 nd = default)
        {
            Vector3 cross = Vector3.Cross(b - a, c - a);
            if (cross.sqrMagnitude <= 1e-12f)
                return;
            Vector3 normal = cross.normalized;
            Vector3 tangent = (b - a).normalized;
            int v = m_geometry.NumVerts;
            m_geometry.NumVerts += 4;
            Vertex(v, a, na == Vector3.zero ? normal : na, tangent, color, material, u0, v0);
            Vertex(v + 1, b, nb == Vector3.zero ? normal : nb, tangent, color, material, u1, v0);
            Vertex(v + 2, c, nc == Vector3.zero ? normal : nc, tangent, color, material, u1, v1);
            Vertex(v + 3, d, nd == Vector3.zero ? normal : nd, tangent, color, material, u0, v1);
            Triangle(v, v + 1, v + 2);
            Triangle(v, v + 2, v + 3);
        }

        private void Vertex(int index, Vector3 p, Vector3 normal, Vector3 tangent, Color32 color, Vector4 material,
            float u, float v)
        {
            SetVert(0, index, p, normal, color, 1f);
            SetUv0(0, index, new Vector2(u, v));
            SetUv1(0, index, material);
            m_geometry.m_Tangents[index] = new Vector4(tangent.x, tangent.y, tangent.z, 1f);
        }

        private void Triangle(int a, int b, int c)
        {
            int first = m_geometry.m_Tris.Count;
            m_geometry.m_Tris.SetCount(first + 3);
            SetTri(first / 3, 0, 0, a, b, c);
        }
    }
}
