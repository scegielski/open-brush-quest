// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using UnityEngine;

namespace TiltBrush
{
    public partial class FreePaintTool
    {
        private const int kSplineOffsetStepHalfInches = 2;

        internal bool TryGetSplineOffset(out Vector3Int offset)
        {
            if (m_EditableSpline == null || !SplineCurve.IsEditable(m_EditableSpline) ||
                !TryGetBrushPassthrough(out _, out _))
            {
                offset = default;
                return false;
            }

            offset = m_EditableSpline.m_Construction.TranslationOffsetHalfInches;
            return true;
        }

        internal void StepSplineOffset(int axis, int direction)
        {
            RefreshEditableSpline();
            if (!TryGetSplineOffset(out _) || axis is < 0 or > 2 || direction == 0)
                return;

            PauseSplineInput();
            EatInput();
            var stroke = m_EditableSpline;
            bool usesBuildPlane = TransitionBrush.IsTransition(m_SplineEditBrush) ||
                ObstacleBrush.UsesConstructionPlane(m_SplineEditBrush) || SlabBrush.IsSlab(m_SplineEditBrush);
            var steps = Vector3Int.zero;
            steps[axis] = Math.Sign(direction) * kSplineOffsetStepHalfInches;
            var (points, knots, construction) = TranslateSplineData(stroke, steps,
                usesBuildPlane ? App.Scene.ConstructionPlaneOffsetHalfInches : null,
                App.Scene.AsScene[m_SplineCanvas.transform].inverse);
            m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke, points, stroke.m_Flags,
                stroke.m_BrushSize, knots, construction: construction, preserveCapturedBase: false));
            LoadSavedSplineKnots();
        }

        internal static (PointerManager.ControlPoint[], TrTransform[], ConstructionStrokeSettings) TranslateSplineData(
            StrokeData stroke, Vector3Int steps, int? uncapturedBuildPlane, TrTransform? canvasFromScene = null)
        {
            var frame = canvasFromScene ?? TrTransform.identity;
            Vector3 translation = frame.MultiplyVector(steps) * (0.5f * TransitionBrush.UnitsPerInch);
            var delta = TrTransform.T(translation);
            var points = Array.ConvertAll(stroke.m_ControlPoints, point =>
            {
                point.m_Pos += translation;
                return point;
            });
            var knots = stroke.m_SplineControlPoints == null ? null : Array.ConvertAll(stroke.m_SplineControlPoints, knot =>
            {
                knot.translation += translation;
                return knot;
            });
            var construction = stroke.m_Construction;
            var previousOffset = construction.TranslationOffsetHalfInches;
            construction.TranslationOffsetHalfInches += steps;
            if (!Mathf.Approximately(translation.y, 0f) && (construction.HasBase || uncapturedBuildPlane.HasValue))
            {
                int baseOffset = construction.HasBase ? construction.BaseOffsetHalfInches : uncapturedBuildPlane.Value;
                // The fallback horizontal build plane is serialized to half an inch. Round
                // the total before taking the difference so repeated scene-space steps do not drift.
                int previousHeight = Mathf.RoundToInt(frame.MultiplyVector(previousOffset).y);
                int currentHeight = Mathf.RoundToInt(frame.MultiplyVector(construction.TranslationOffsetHalfInches).y);
                construction.BaseOffsetHalfInches = baseOffset + currentHeight - previousHeight;
                construction.HasBase = true;
            }

            construction.SurfaceBase = TranslatePlane(construction.SurfaceBase);
            if (construction.SampleSurfaceBases != null)
                construction.SampleSurfaceBases = Array.ConvertAll(construction.SampleSurfaceBases, TranslatePlane);
            if (construction.KnotSurfaceBases != null)
                construction.KnotSurfaceBases = Array.ConvertAll(construction.KnotSurfaceBases, TranslatePlane);

            return (points, knots, construction);

            Plane TranslatePlane(Plane plane) =>
                ConstructionStrokeSettings.IsSurfaceBase(plane) ? delta * plane : default;
        }
    }
}
