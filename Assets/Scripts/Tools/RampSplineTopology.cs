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

        internal static PointerManager.ControlPoint[] OpenLoop(PointerManager.ControlPoint[] points, int cut)
        {
            var result = new PointerManager.ControlPoint[points.Length];
            int uniqueCount = points.Length - 1;
            for (int i = 0; i <= uniqueCount; ++i)
                result[i] = points[(cut + i) % uniqueCount];
            return result;
        }

        internal static PointerManager.ControlPoint[] JoinPaths(PointerManager.ControlPoint[] a,
            PointerManager.ControlPoint[] b, out bool reversed)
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
            if (prepend)
                AddB();
            for (int i = 0; i <= aEnd; ++i)
                AddPoint(a[i]);
            if (!prepend)
                AddB();
            return path.ToArray();

            void AddB()
            {
                for (int i = 0; i <= bEnd; ++i)
                    AddPoint(b[reversedOrder ? bEnd - i : i]);
            }

            void AddPoint(PointerManager.ControlPoint point)
            {
                if (path.Count == 0 || (path[path.Count - 1].m_Pos - point.m_Pos).sqrMagnitude > 0.000001f)
                    path.Add(point);
            }
        }

        internal static Stroke BuildPiece(Stroke source, PointerManager.ControlPoint[] path, bool closed)
        {
            // Fit the edited hull to the baked samples. Retain the sampled shape at cut time
            // and reconstruct editable controls on the usual saved spline stride.
            int stride = SplineCurve.SamplesPerSegment;
            int segments = Mathf.Clamp(Mathf.RoundToInt((path.Length - 1f) / stride),
                closed ? 3 : 1, SplineCurve.MaxKnots - (closed ? 0 : 1));
            var controls = new TrTransform[segments + (closed ? 0 : 1)];
            var samples = new PointerManager.ControlPoint[segments * stride + 1];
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
                if (i % stride != 0 || i / stride >= controls.Length)
                    continue;
                controls[i / stride] = TrTransform.TRS(point.m_Pos, point.m_Orient,
                    variableDeck ? TransitionBrush.DecodeDeckDepth(point.m_Pressure) /
                        TransitionBrush.DefaultDeckDepthInches : 1f);
            }

            return new Stroke(source)
            {
                m_Type = Stroke.Type.NotCreated,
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
