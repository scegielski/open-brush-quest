// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal static class RampSplineTopology
    {
        internal static int FindCutSample(PointerManager.ControlPoint[] points, Vector3 hit, bool closed)
        {
            int last = points.Length - 1;
            if (last < 2)
                return -1;
            // Pick the station across the ramp section, including when the laser hits the deck or toe.
            int nearest = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < (closed ? last : points.Length); ++i)
            {
                Vector3 delta = points[i].m_Pos - hit;
                delta.y *= 0.25f;
                if (delta.sqrMagnitude < best)
                {
                    best = delta.sqrMagnitude;
                    nearest = i;
                }
            }
            return !closed && (nearest == 0 || nearest == last) ? -1 : nearest;
        }

        internal static T[] OpenLoop<T>(T[] points, int cut)
        {
            if (points == null)
                return null;
            var result = new T[points.Length];
            int uniqueCount = points.Length - 1;
            for (int i = 0; i <= uniqueCount; ++i)
                result[i] = points[(cut + i) % uniqueCount];
            return result;
        }

        internal static Plane[] GetSampleSurfaceBases(StrokeData stroke)
        {
            var surfaces = stroke.m_Construction.SampleSurfaceBases;
            return surfaces?.Length == stroke.m_ControlPoints.Length ? surfaces : null;
        }

        internal static PointerManager.ControlPoint[] JoinPaths(PointerManager.ControlPoint[] a,
            PointerManager.ControlPoint[] b, out bool reversed) =>
            JoinPaths(a, b, null, null, out reversed, out _);

        internal static PointerManager.ControlPoint[] JoinPaths(Stroke first, Stroke second,
            out bool reversed, out Plane[] surfaceBases)
        {
            var aSurfaces = GetSampleSurfaceBases(first);
            var bSurfaces = GetSampleSurfaceBases(second);
            if (aSurfaces != null || bSurfaces != null)
            {
                float targetFloor = ConstructionFloor(first);
                aSurfaces = ResolveJoinSurfaces(first, aSurfaces, targetFloor);
                bSurfaces = ResolveJoinSurfaces(second, bSurfaces, targetFloor);
            }
            return JoinPaths(first.m_ControlPoints, second.m_ControlPoints, aSurfaces, bSurfaces,
                out reversed, out surfaceBases);
        }

        private static Plane[] ResolveJoinSurfaces(Stroke stroke, Plane[] surfaces, float targetFloor)
        {
            float floor = ConstructionFloor(stroke);
            Plane fallback = surfaces == null && stroke.m_Construction.HasSurfaceBase
                ? stroke.m_Construction.SurfaceBase
                : Mathf.Approximately(floor, targetFloor) ? default : new Plane(Vector3.up, -floor);
            if (fallback.normal == Vector3.zero)
                return surfaces;

            // The joined stroke has one fallback floor. Preserve any different base from the other stroke.
            var result = surfaces == null ? new Plane[stroke.m_ControlPoints.Length] : (Plane[])surfaces.Clone();
            for (int i = 0; i < result.Length; ++i)
            {
                if (result[i].normal == Vector3.zero)
                    result[i] = fallback;
            }
            return result;
        }

        private static PointerManager.ControlPoint[] JoinPaths(PointerManager.ControlPoint[] a,
            PointerManager.ControlPoint[] b, Plane[] aSurfaces, Plane[] bSurfaces, out bool reversed,
            out Plane[] surfaceBases)
        {
            int aEnd = a.Length - 1;
            int bEnd = b.Length - 1;
            float best = float.PositiveInfinity;
            bool prepend = false;
            reversed = false;
            for (int i = 0; i < 4; ++i)
            {
                bool atStart = i < 2;
                bool otherAtEnd = i % 2 == 1;
                float distance = (a[atStart ? 0 : aEnd].m_Pos - b[otherAtEnd ? bEnd : 0].m_Pos).sqrMagnitude;
                if (distance >= best)
                    continue;
                best = distance;
                prepend = atStart;
                reversed = atStart != otherAtEnd;
            }

            bool reversedOrder = reversed;
            var path = new List<PointerManager.ControlPoint>(a.Length + b.Length);
            var surfaces = aSurfaces != null || bSurfaces != null ? new List<Plane>(path.Capacity) : null;
            if (prepend)
                AddB();
            for (int i = 0; i <= aEnd; ++i)
                AddPoint(a[i], aSurfaces?[i] ?? default);
            if (!prepend)
                AddB();
            surfaceBases = surfaces?.ToArray();
            return path.ToArray();

            void AddB()
            {
                for (int i = 0; i <= bEnd; ++i)
                {
                    int index = reversedOrder ? bEnd - i : i;
                    AddPoint(b[index], bSurfaces?[index] ?? default);
                }
            }

            void AddPoint(PointerManager.ControlPoint point, Plane surface)
            {
                if (path.Count != 0 && (path[path.Count - 1].m_Pos - point.m_Pos).sqrMagnitude <= 0.000001f)
                    return;
                path.Add(point);
                surfaces?.Add(surface);
            }
        }

        private static float ConstructionFloor(Stroke stroke) =>
            App.Instance != null ? App.Scene.ConstructionBaseFor(stroke) : 0f;

        internal static Plane InterpolateSurfaceBase(Plane a, Plane b, Vector3 aPosition, Vector3 bPosition,
            float t, float floorHeight)
        {
            if (t <= 0f)
                return a;
            if (t >= 1f)
                return b;

            bool aMissing = a.normal == Vector3.zero;
            bool bMissing = b.normal == Vector3.zero;
            if (aMissing && bMissing)
                return default;

            Vector3 support = Vector3.Lerp(Support(a, aPosition, aMissing), Support(b, bPosition, bMissing), t);
            Vector3 normal = Vector3.Slerp(aMissing ? Vector3.up : a.normal,
                bMissing ? Vector3.up : b.normal, t);
            return new Plane(normal, support);

            Vector3 Support(Plane surface, Vector3 position, bool missing)
            {
                if (missing)
                    return new Vector3(position.x, floorHeight, position.z);
                if (Mathf.Abs(surface.normal.y) < 1e-5f)
                    return surface.ClosestPointOnPlane(position);
                return position - Vector3.up * (surface.GetDistanceToPoint(position) / surface.normal.y);
            }
        }

        internal static SlabBrush FindAnchoredSlab(Vector3 knot, Plane anchor, IReadOnlyList<SlabBrush> slabs,
            TrTransform roomFromCanvas)
        {
            if (anchor.normal.y <= 0.1f)
                return null;

            // Match the saved support so a different deck above or below it cannot take over.
            const float tolerance = 0.125f * TransitionBrush.UnitsPerInch;
            knot.y -= anchor.GetDistanceToPoint(knot) / anchor.normal.y;
            var up = roomFromCanvas.rotation * Vector3.up;
            var ray = new Ray(roomFromCanvas * (knot + Vector3.up * tolerance), -up);
            var canvasFromRoom = roomFromCanvas.inverse;
            float range = 2f * tolerance * roomFromCanvas.scale;
            float best = tolerance;
            SlabBrush match = null;
            foreach (var slab in slabs)
            {
                if (!slab.Raycast(ray, range, out var hit) ||
                    Vector3.Dot(slab.SurfaceNormal(hit), up) < 0.1f)
                    continue;

                float error = Mathf.Abs((canvasFromRoom * hit.Position).y - knot.y);
                if (error <= best)
                {
                    best = error;
                    match = slab;
                }
            }
            return match;
        }

        internal static bool TryGetSlabSurface(SlabBrush slab, TrTransform roomFromCanvas,
            Vector3 position, bool align, out Plane surface)
        {
            surface = default;
            var up = roomFromCanvas.rotation * Vector3.up;
            if (!slab.ProjectOntoTop(roomFromCanvas * position, up, out var hit) ||
                Vector3.Dot(slab.SurfaceNormal(hit), up) < 0.1f)
                return false;

            var canvasFromRoom = roomFromCanvas.inverse;
            Vector3 normal = align ? canvasFromRoom.rotation * slab.SurfaceNormal(hit, smooth: true) : Vector3.up;
            if (normal.y < 0.1f)
                normal = Vector3.up;
            surface = new Plane(normal, canvasFromRoom * hit.Position);
            return true;
        }

        internal static void FollowSlabSpans(IReadOnlyList<TrTransform> knots, IReadOnlyList<Plane> knotBases,
            IReadOnlyList<PointerManager.ControlPoint> samples, Plane[] sampleBases, IReadOnlyList<SlabBrush> slabs,
            List<SlabBrush> knotSlabs, TrTransform roomFromCanvas, bool closed, bool orientToGeometry, float floorHeight,
            Func<int, Plane, Vector3> ridingToe = null)
        {
            knotSlabs.Clear();
            if (slabs.Count == 0 || knots.Count < 2 || samples.Count != SplineCurve.GetSampleCount(knots.Count, closed))
                return;

            bool align = orientToGeometry;
            for (int i = 0; i < knots.Count; i++)
            {
                var plane = knotBases[i];
                var slab = FindAnchoredSlab(knots[i].translation, plane, slabs, roomFromCanvas);
                knotSlabs.Add(slab);
                align |= slab != null && plane.normal != Vector3.up;
            }

            int stride = SplineCurve.SamplesPerSegment;
            int spanCount = closed ? knots.Count : knots.Count - 1;
            // The rendered toe and the authored anchor are distinct. Fit the shared endpoints
            // first so neither span joins a rim-height station to a toe-height station.
            for (int i = 0; i < knots.Count; i++)
            {
                var slab = knotSlabs[i];
                if (slab == null)
                    continue;
                bool followsPrevious = (closed || i > 0) && slab == knotSlabs[(i + knots.Count - 1) % knots.Count];
                bool followsNext = (closed || i < spanCount) && slab == knotSlabs[(i + 1) % knots.Count];
                if ((followsPrevious || followsNext) && TryFitSlabBase(slab, i * stride, out var surface))
                    sampleBases[i * stride] = surface;
            }
            if (closed)
                sampleBases[^1] = sampleBases[0];

            for (int span = 0; span < spanCount; span++)
            {
                int start = span * stride;
                int end = start + stride;
                var slab = knotSlabs[span];
                bool followsSlab = slab != null && slab == knotSlabs[(span + 1) % knots.Count];
                for (int i = start + 1; i < end; i++)
                {
                    float blend = Mathf.SmoothStep(0f, 1f, (i - start) / (float)stride);
                    Vector3 rim = samples[i].m_Pos;
                    sampleBases[i] = InterpolateSurfaceBase(sampleBases[start], sampleBases[end],
                        rim, rim, blend, floorHeight);
                    if (followsSlab && TryFitSlabBase(slab, i, out var surface))
                        sampleBases[i] = surface;
                }
            }
            knotSlabs.Clear();

            bool TryFitSlabBase(SlabBrush slab, int index, out Plane surface)
            {
                Vector3 rim = samples[index].m_Pos;
                if (!TryGetSlabSurface(slab, roomFromCanvas, rim, align, out surface))
                {
                    if (ridingToe == null)
                        return false;
                    // The rim can bow beyond the slab even though the riding toe is still on it.
                    Vector3 toe = ridingToe(index, sampleBases[index]);
                    if (!TryGetSlabSurface(slab, roomFromCanvas, toe, align, out surface))
                        return false;
                }

                // As height changes the toe moves. Use the slab at the seam when it is on top,
                // and fall back to the support below the rim when the toe is beyond the edge.
                for (int pass = 0; ridingToe != null && pass < 2; pass++)
                {
                    Vector3 toe = ridingToe(index, surface);
                    if (!TryGetSlabSurface(slab, roomFromCanvas, toe, align, out var atToe))
                        break;
                    surface = atToe;
                }
                return true;
            }
        }

        private const float kRailSlabSnapDistance = 6f * TransitionBrush.UnitsPerInch;

        private static bool TryHitRailSlab(IReadOnlyList<SlabBrush> slabs, Ray ray, Vector3 up, float reach,
            out SlabBrush slab, out SlabBrush.SculptSurfaceHit hit)
        {
            slab = null;
            hit = default;
            foreach (var candidate in slabs)
            {
                if (!candidate.Raycast(ray, reach, out var surface))
                    continue;
                Vector3 normal = candidate.SurfaceNormal(surface);
                if (Vector3.Dot(normal, up) < 0.1f || Vector3.Dot(normal, -ray.direction) <= 0f)
                    continue;
                hit = surface;
                slab = candidate;
                reach = Vector3.Distance(ray.origin, surface.Position);
            }
            return slab != null;
        }

        internal static Vector3 SnapRailPlacement(Vector3 point, TrTransform roomFromCanvas,
            IReadOnlyList<SlabBrush> slabs, bool snapToSlab, bool anchorToGeometry, Ray? placementRay, float reach,
            int radiusHalfInches)
        {
            var canvasFromRoom = roomFromCanvas.inverse;
            var up = roomFromCanvas.rotation * Vector3.up;
            float clearance = (Mathf.Clamp(radiusHalfInches == 0 ? 2 : radiusHalfInches, 1, 24) + 2f)
                * TransitionBrush.UnitsPerInch;
            float railHeight = Mathf.Max(12f * TransitionBrush.UnitsPerInch, clearance);
            Vector3 worldPoint = roomFromCanvas * point;
            if (snapToSlab)
            {
                float nearest = kRailSlabSnapDistance * roomFromCanvas.scale;
                Vector3 contact = worldPoint;
                bool snapped = false;
                foreach (var slab in slabs)
                {
                    if (!slab.TryClosestPointOnTop(worldPoint, nearest, out var found))
                        continue;
                    nearest = Vector3.Distance(worldPoint, found);
                    contact = found;
                    snapped = true;
                }
                if (snapped)
                    return canvasFromRoom * contact + Vector3.up * railHeight;
            }

            if (!anchorToGeometry)
                return point;

            // Include the slab just above the cursor. The tube needs clearance when someone
            // draws against the slab face or when a snap/grid step puts the cursor inside it.
            var down = new Ray(worldPoint + up * (kRailSlabSnapDistance * roomFromCanvas.scale), -up);
            if (TryHitRailSlab(slabs, down, up, reach, out _, out var below))
            {
                float slabHeight = (canvasFromRoom * below.Position).y;
                if (point.y < slabHeight + clearance)
                    point.y = slabHeight + railHeight;
            }
            else if (placementRay is Ray aimed && TryHitRailSlab(slabs, aimed, up, reach, out _, out var onSlab))
            {
                // The spline cursor has an adjustable laser depth, which can stop short of
                // a slab the user is pointing at. In that case the laser supplies the footing.
                point = canvasFromRoom * onSlab.Position + Vector3.up * railHeight;
            }
            return point;
        }

        internal static Plane RailSlabSurface(IReadOnlyList<SlabBrush> slabs, TrTransform roomFromCanvas,
            Vector3 position, bool orient, float reach, out SlabBrush slab)
        {
            Vector3 up = roomFromCanvas.rotation * Vector3.up;
            var ray = new Ray(roomFromCanvas * position + up * (kRailSlabSnapDistance * roomFromCanvas.scale), -up);
            if (!TryHitRailSlab(slabs, ray, up, reach, out slab, out var hit))
                return default;
            var canvasFromRoom = roomFromCanvas.inverse;
            Vector3 normal = orient ? canvasFromRoom.rotation * slab.SurfaceNormal(hit, smooth: true) : Vector3.up;
            if (normal.y < 0.1f)
                normal = Vector3.up;
            return new Plane(normal, canvasFromRoom * hit.Position);
        }

        internal static bool FollowRailSlabSurfaces(IReadOnlyList<TrTransform> knots, List<Plane> knotBases,
            IReadOnlyList<PointerManager.ControlPoint> samples, Plane[] sampleBases, IReadOnlyList<SlabBrush> slabs,
            List<SlabBrush> knotSlabs, TrTransform roomFromCanvas, bool closed, bool orient, float reach)
        {
            bool hasSurface = false;
            knotSlabs.Clear();
            for (int i = 0; i < knots.Count; i++)
            {
                var plane = knotBases[i];
                // Keep an explicit non-slab surface unless the edited point now anchors to a slab.
                var slab = FindAnchoredSlab(knots[i].translation, plane, slabs, roomFromCanvas);
                bool hadSlab = slab != null;
                var surface = SurfaceBelow(knots[i].translation, out slab);
                if (slab != null || hadSlab)
                    knotBases[i] = surface;
                knotSlabs.Add(slab);
                hasSurface |= ConstructionStrokeSettings.IsSurfaceBase(knotBases[i]);
            }

            int stride = SplineCurve.SamplesPerSegment;
            int last = knots.Count - 1;
            for (int i = 0; i < samples.Count; i++)
            {
                var surface = SurfaceBelow(samples[i].m_Pos, out var slab);
                if (slab != null)
                {
                    sampleBases[i] = surface;
                    hasSurface = true;
                }
                else
                {
                    int from = closed ? (i / stride) % (last + 1) : Mathf.Min(i / stride, last);
                    int to = closed ? (from + 1) % (last + 1) : Mathf.Min(from + 1, last);
                    // At a slab edge a discrete post falls back to the build plane.
                    if (knotSlabs[from] != null || (i % stride != 0 && knotSlabs[to] != null))
                        sampleBases[i] = default;
                }
            }
            knotSlabs.Clear();
            return hasSurface;

            Plane SurfaceBelow(Vector3 position, out SlabBrush slab)
            {
                return RailSlabSurface(slabs, roomFromCanvas, position, orient, reach, out slab);
            }
        }

        internal static Stroke BuildPiece(Stroke source, PointerManager.ControlPoint[] path, bool closed,
            Plane[] surfaceBases = null)
        {
            // Fit the edited hull to the baked samples. Retain the sampled shape at cut time
            // and reconstruct editable controls on the usual saved spline stride.
            int stride = SplineCurve.SamplesPerSegment;
            int segments = Mathf.Clamp(Mathf.RoundToInt((path.Length - 1f) / stride),
                closed ? 3 : 1, SplineCurve.MaxKnots - (closed ? 0 : 1));
            var controls = new TrTransform[segments + (closed ? 0 : 1)];
            var samples = new PointerManager.ControlPoint[segments * stride + 1];
            var bases = surfaceBases?.Length == path.Length ? new Plane[samples.Length] : null;
            float floor = bases != null ? ConstructionFloor(source) : 0f;
            bool variableDeck = (source.m_Flags & SketchMemoryScript.StrokeFlags.TransitionVariableDeck) != 0;
            for (int i = 0; i < samples.Length; ++i)
            {
                float index = i * (path.Length - 1f) / (samples.Length - 1);
                int lo = Mathf.FloorToInt(index);
                int hi = Mathf.Min(lo + 1, path.Length - 1);
                float t = index - lo;
                var point = path[lo];
                point.m_Pos = Vector3.Lerp(path[lo].m_Pos, path[hi].m_Pos, t);
                point.m_Orient = Quaternion.Slerp(path[lo].m_Orient, path[hi].m_Orient, t);
                point.m_Pressure = Mathf.Lerp(path[lo].m_Pressure, path[hi].m_Pressure, t);
                samples[i] = point;
                if (bases != null)
                    bases[i] = InterpolateSurfaceBase(surfaceBases[lo], surfaceBases[hi],
                        path[lo].m_Pos, path[hi].m_Pos, t, floor);
                if (i % stride != 0 || i / stride >= controls.Length)
                    continue;
                controls[i / stride] = TrTransform.TRS(point.m_Pos, point.m_Orient,
                    variableDeck ? TransitionBrush.DecodeDeckDepth(point.m_Pressure) /
                        TransitionBrush.DefaultDeckDepthInches : 1f);
            }

            var construction = source.m_Construction;
            construction.SampleSurfaceBases = bases;
            // The new controls are fitted from a different set of stations.
            construction.KnotSurfaceBases = null;
            if (bases != null)
                construction.SurfaceBase = default;

            return new Stroke(source)
            {
                m_Type = Stroke.Type.NotCreated,
                m_Construction = construction,
                m_IntendedCanvas = source.Canvas,
                m_ControlPoints = samples,
                m_ControlPointsToDrop = new bool[samples.Length],
                m_OverrideColors = null,
                m_SplineKnotCount = controls.Length,
                m_SplineControlPoints = controls,
            };
        }
    }
}
