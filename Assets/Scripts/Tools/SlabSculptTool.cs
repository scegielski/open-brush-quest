// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using OpenBrush.Multiplayer;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    public sealed class SlabSculptTool : BaseTool
    {
        private const float kUnitsPerInch = 0.0254f * App.METERS_TO_UNITS;
        private const float kReach = 12f * App.METERS_TO_UNITS;
        private const float kCursorWidth = 0.0025f * App.METERS_TO_UNITS;
        private const int kRingSegments = 48;
        private static readonly Vector3[] kUnitRing = CreateUnitRing();
        private static readonly int kColor = Shader.PropertyToID("_Color");
        private static readonly int kDashed = Shader.PropertyToID("_Dashed");
        private static readonly Color kAimColor = new(0.18f, 0.72f, 0.95f, 0.65f);
        private static readonly Color kRaiseColor = new(0.28f, 0.93f, 0.79f);
        private static readonly Color kLowerColor = new(0.98f, 0.63f, 0.32f);
        private static readonly ProfilerMarker kRaycast = new("SlabSculptTool.Raycast");
        private static readonly ProfilerMarker kPaint = new("SlabSculptTool.Paint");

        private static float s_RadiusInches = 18f;
        private static int s_StrengthPercent = 25;
        private static int s_SoftnessPercent = 75;
        private static int s_OpacityPercent = 100;

        internal static float RadiusInches
        {
            get => s_RadiusInches;
            set => s_RadiusInches = Mathf.Clamp(value, 1f, 120f);
        }

        internal static int StrengthPercent
        {
            get => s_StrengthPercent;
            set => s_StrengthPercent = Mathf.Clamp(value, 0, 100);
        }

        internal static int SoftnessPercent
        {
            get => s_SoftnessPercent;
            set => s_SoftnessPercent = Mathf.Clamp(value, 0, 100);
        }

        internal static int OpacityPercent
        {
            get => s_OpacityPercent;
            set => s_OpacityPercent = Mathf.Clamp(value, 0, 100);
        }

        internal static bool Lower { get; set; }

        private Material m_CursorMaterial;
        private LineRenderer m_Ray;
        private LineRenderer m_OuterRing;
        private LineRenderer m_InnerRing;
        private readonly Vector3[] m_RingPositions = new Vector3[kRingSegments];

        private Stroke m_Stroke;
        private SlabBrush m_Slab;
        private float m_Direction;
        private float[] m_Heights;
        private float[] m_PassDepth;
        private float[] m_PeakInfluence;
        private bool m_Changed;
        private bool m_WaitingForRelease;
        private int m_LastToolUpdateFrame = -1;

        public override bool CanAdjustSize() => false;

        public override bool LockPointerToSketchSurface() => false;

        public override void EnableTool(bool enable)
        {
            base.EnableTool(enable);
            HideTool(!enable);
            m_WaitingForRelease = enable;
        }

        public override void HideTool(bool hide)
        {
            base.HideTool(hide);
            if (hide)
                InterruptGesture();
        }

        public override void UpdateTool()
        {
            base.UpdateTool();
            m_LastToolUpdateFrame = Time.frameCount;
            var input = InputManager.m_Instance;
            bool pressed = input.GetCommand(InputManager.SketchCommands.Activate);
            if (!pressed)
            {
                FinishGesture();
                m_WaitingForRelease = false;
            }

            var controls = SketchControlsScript.m_Instance;
            if (m_ToolHidden || !m_AllowDrawing || m_RequestExit || !input.AllowVrControllers ||
                !InputManager.Brush.IsTrackedObjectValid || input.ControllersAreSwapping() ||
                controls.IsBrushPointingAtPanel() || controls.IsPinCushionShowing() ||
                !App.Instance.IsInStateThatAllowsPainting())
            {
                InterruptGesture();
                return;
            }

            Transform controller = input.GetBrushControllerAttachPoint();
            var ray = new Ray(controller.position, controller.forward);
            bool hit = TryHitSlab(ray, out Stroke stroke, out SlabBrush slab, out Vector3 position);
            UpdateCursor(ray, hit ? slab : null, position);

            if (hit && pressed && !m_EatInput && !m_WaitingForRelease &&
                !input.UIActivationConsumed && !MultiplayerManager.m_Instance.IsViewOnly)
            {
                if (m_Slab == null)
                    StartGesture(stroke, slab);
                Paint(slab.transform.InverseTransformPoint(position), Time.unscaledDeltaTime);
            }
        }

        private void LateUpdate()
        {
            // SketchControls skips tool updates while a panel or widget has focus.
            if (m_LastToolUpdateFrame != Time.frameCount)
                InterruptGesture();
        }

        private void OnDisable() => InterruptGesture();

        protected override void OnDestroy()
        {
            Destroy(m_CursorMaterial);
            base.OnDestroy();
        }

        private bool TryHitSlab(Ray ray, out Stroke stroke, out SlabBrush slab, out Vector3 hit)
        {
            using var sample = kRaycast.Auto();
            stroke = null;
            slab = null;
            hit = ray.GetPoint(kReach);

            // A single hold sticks with the first slab it touches, even across a gap or fold.
            if (m_Stroke != null)
            {
                if (m_Slab == null || m_Stroke.m_Object != m_Slab.gameObject ||
                    !m_Slab.gameObject.activeInHierarchy || m_Stroke.m_NodeByTime.List == null)
                {
                    m_WaitingForRelease = true;
                    FinishGesture();
                    return false;
                }
                if (!m_Slab.Raycast(ray, kReach, out Vector3 position))
                    return false;
                stroke = m_Stroke;
                slab = m_Slab;
                hit = position;
                return true;
            }

            float reach = kReach;
            foreach (Stroke candidate in SketchMemoryScript.m_Instance.GetMemoryList)
            {
                GameObject target = candidate.m_Object;
                if (target == null || !target.activeInHierarchy || !target.TryGetComponent(out SlabBrush brush) ||
                    !brush.Raycast(ray, reach, out Vector3 position))
                    continue;
                reach = Vector3.Distance(ray.origin, position);
                stroke = candidate;
                slab = brush;
                hit = position;
            }
            return slab != null;
        }

        private void StartGesture(Stroke stroke, SlabBrush slab)
        {
            m_Stroke = stroke;
            m_Slab = slab;
            m_Direction = Lower ? -1f : 1f;
            m_Heights = slab.CopySculptHeights();
            m_PassDepth = new float[m_Heights.Length];
            m_PeakInfluence = new float[m_Heights.Length];
            m_Changed = false;
        }

        private void Paint(Vector3 center, float elapsed)
        {
            using var sample = kPaint.Auto();
            float strength = StrengthPercent * 0.01f;
            float opacity = OpacityPercent * 0.01f;
            if (strength == 0f || opacity == 0f || elapsed <= 0f)
                return;

            float radius = RadiusInches * kUnitsPerInch;
            float radiusSquared = radius * radius;
            float softness = SoftnessPercent * 0.01f;
            bool changed = false;
            for (int i = 0; i < m_Heights.Length; ++i)
            {
                float distanceSquared = (m_Slab.GetVertex(i) - center).sqrMagnitude;
                if (distanceSquared >= radiusSquared)
                    continue;
                float influence = EvaluateFalloff(Mathf.Sqrt(distanceSquared) / radius, softness);
                m_PeakInfluence[i] = Mathf.Max(m_PeakInfluence[i], influence);
                float amount = EvaluateIncrement(elapsed, strength, opacity, influence,
                    m_PeakInfluence[i], m_PassDepth[i]);
                if (amount <= 0f)
                    continue;
                m_PassDepth[i] += amount;
                m_Heights[i] += m_Direction * amount;
                changed = true;
            }

            if (changed)
            {
                m_Slab.ApplySculptHeights(m_Heights);
                m_Changed = true;
            }
        }

        internal static float EvaluateFalloff(float distanceFraction, float softness)
        {
            if (distanceFraction >= 1f)
                return 0f;
            float innerRadius = 1f - softness;
            if (distanceFraction <= innerRadius)
                return 1f;
            float fade = (1f - distanceFraction) / softness;
            return fade * fade * (3f - 2f * fade);
        }

        internal static float EvaluateIncrement(float elapsed, float strength, float opacity,
            float influence, float peakInfluence, float applied)
        {
            // At full strength a pass can build up to one inch in half a second.
            // Opacity limits the depth of each pass, while a fresh pass starts from the current surface.
            float ceiling = kUnitsPerInch * opacity * peakInfluence;
            float request = kUnitsPerInch * 2f * strength * opacity * influence * Mathf.Min(elapsed, 0.05f);
            return Mathf.Min(request, Mathf.Max(0f, ceiling - applied));
        }

        private void InterruptGesture()
        {
            FinishGesture();
            m_WaitingForRelease = true;
            if (m_Ray != null)
            {
                m_Ray.enabled = false;
                m_OuterRing.enabled = false;
                m_InnerRing.enabled = false;
            }
        }

        private void FinishGesture()
        {
            if (m_Stroke == null)
                return;

            Stroke stroke = m_Stroke;
            SlabBrush slab = m_Slab;
            float[] heights = m_Heights;
            bool changed = m_Changed;
            m_Stroke = null;
            m_Slab = null;
            m_Heights = null;
            m_PassDepth = null;
            m_PeakInfluence = null;
            m_Changed = false;

            if (!changed || slab == null || stroke.m_Object != slab.gameObject ||
                stroke.m_NodeByTime.List == null || SketchMemoryScript.m_Instance == null ||
                SketchSurfacePanel.m_Instance == null || App.Instance == null)
                return;

            var after = new SlabSculptData
            {
                Rows = slab.Rows,
                Columns = slab.Columns,
                Heights = heights
            };
            SketchMemoryScript.m_Instance.PerformAndRecordCommand(new ModifySlabSculptCommand(stroke, after));
        }

        private void UpdateCursor(Ray ray, SlabBrush slab, Vector3 hit)
        {
            if (m_Ray == null)
            {
                Shader shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
                m_CursorMaterial = new Material(shader);
                m_CursorMaterial.SetFloat(kDashed, 0f);
                m_Ray = CreateCursorLine("Sculpt ray", 2, false);
                m_OuterRing = CreateCursorLine("Sculpt radius", kRingSegments, true);
                m_InnerRing = CreateCursorLine("Sculpt falloff", kRingSegments, true);
            }

            bool hasHit = slab != null;
            m_CursorMaterial.SetColor(kColor, hasHit ? Lower ? kLowerColor : kRaiseColor : kAimColor);
            float rayLength = hasHit ? Vector3.Distance(ray.origin, hit) : App.METERS_TO_UNITS * 2f;
            m_Ray.SetPosition(0, ray.origin);
            m_Ray.SetPosition(1, ray.GetPoint(rayLength));
            m_Ray.enabled = true;
            m_OuterRing.enabled = hasHit;
            m_InnerRing.enabled = hasHit && SoftnessPercent > 0 && SoftnessPercent < 100;
            if (!hasHit)
                return;

            Vector3 center = slab.transform.InverseTransformPoint(hit);
            float radius = RadiusInches * kUnitsPerInch;
            DrawRing(m_OuterRing, slab.transform, center, radius);
            if (m_InnerRing.enabled)
                DrawRing(m_InnerRing, slab.transform, center, radius * (1f - SoftnessPercent * 0.01f));
        }

        private LineRenderer CreateCursorLine(string label, int pointCount, bool loop)
        {
            var lineObject = new GameObject(label) { layer = gameObject.layer };
            lineObject.transform.SetParent(transform, false);
            var line = lineObject.AddComponent<LineRenderer>();
            line.positionCount = pointCount;
            line.loop = loop;
            line.useWorldSpace = true;
            line.widthMultiplier = kCursorWidth;
            line.sharedMaterial = m_CursorMaterial;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.allowOcclusionWhenDynamic = false;
            return line;
        }

        private void DrawRing(LineRenderer line, Transform slabTransform, Vector3 center, float radius)
        {
            Matrix4x4 localToWorld = slabTransform.localToWorldMatrix;
            for (int i = 0; i < kRingSegments; ++i)
                m_RingPositions[i] = localToWorld.MultiplyPoint3x4(center + kUnitRing[i] * radius);
            line.SetPositions(m_RingPositions);
        }

        private static Vector3[] CreateUnitRing()
        {
            var positions = new Vector3[kRingSegments];
            for (int i = 0; i < positions.Length; ++i)
            {
                float angle = i * (2f * Mathf.PI / positions.Length);
                positions[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            }
            return positions;
        }
    }
}
