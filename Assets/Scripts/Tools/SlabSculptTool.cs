// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using OpenBrush.Multiplayer;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    public sealed partial class SlabSculptTool : BaseTool
    {
        private const float kUnitsPerInch = 0.0254f * App.METERS_TO_UNITS;
        private const float kReach = 64f * App.METERS_TO_UNITS;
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

        private const float kDefaultRadiusInches = 18f;
        private const float kMaxRadiusInches = 50f * 12f;
        private static float s_RadiusInches = kDefaultRadiusInches;
        private static int s_StrengthPercent = 25;
        private static int s_SoftnessPercent = 75;
        private static int s_OpacityPercent = 100;

        internal static float RadiusInches
        {
            get => s_RadiusInches;
            set => s_RadiusInches = Mathf.Clamp(value, 1f, kMaxRadiusInches);
        }

        internal static void StepRadius(int direction)
        {
            // Half-inch steps control small details, while larger brushes are still quick to set.
            float radius = RadiusInches;
            float fineLimit = 24f;
            float mediumLimit = 120f;
            float step = (direction > 0 ? radius < fineLimit : radius <= fineLimit) ? 0.5f :
                (direction > 0 ? radius < mediumLimit : radius <= mediumLimit) ? 6f : 12f;
            float ticks = radius / step;
            RadiusInches = direction > 0 ? (Mathf.Floor(ticks) + 1f) * step : (Mathf.Ceil(ticks) - 1f) * step;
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

        internal static void StepSoftness(int direction) => SoftnessPercent += 5 * direction;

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
        private StickRepeat m_RadiusStick;
        private StickRepeat m_SoftnessStick;

        internal struct StickRepeat
        {
            private int m_Direction;
            private float m_NextStep;

            internal int TakeStep(Vector2 stick, float now)
            {
                float vertical = Mathf.Abs(stick.y);
                float threshold = m_Direction == 0 ? 0.58f : 0.42f;
                if (vertical < threshold || vertical <= Mathf.Abs(stick.x) * 1.2f)
                {
                    m_Direction = 0;
                    return 0;
                }

                int direction = stick.y > 0f ? 1 : -1;
                if (direction != m_Direction)
                {
                    m_Direction = direction;
                    m_NextStep = now + 0.35f;
                    return direction;
                }
                if (now < m_NextStep)
                    return 0;

                m_NextStep = now + 0.125f;
                return direction;
            }
        }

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
                InterruptGesture(pressed);
                return;
            }

            UpdateSculptSettings(input);
            Transform controller = input.GetBrushControllerAttachPoint();
            var ray = new Ray(controller.position, controller.forward);
            bool hit = TryHitSlab(ray, out Stroke stroke, out SlabBrush slab, out var surface);
            UpdateCursor(ray, hit ? slab : null, surface.Position);

            if (hit && pressed && !m_EatInput && !m_WaitingForRelease &&
                !input.UIActivationConsumed && !MultiplayerManager.m_Instance.IsViewOnly)
            {
                if (m_Slab == null)
                    StartGesture(stroke, slab);
                Paint(surface, Time.unscaledDeltaTime);
            }
        }

        private void UpdateSculptSettings(InputManager input)
        {
            // Keep the controls on the same physical hands when the drawing hand is swapped.
            var left = input.WandOnRight ? InputManager.Brush : InputManager.Wand;
            var right = input.WandOnRight ? InputManager.Wand : InputManager.Brush;
            float now = Time.unscaledTime;
            int radiusStep = m_RadiusStick.TakeStep(left.IsTrackedObjectValid ? left.GetThumbStickValue() : Vector2.zero, now);
            if (radiusStep != 0)
                StepRadius(radiusStep);
            int softnessStep = m_SoftnessStick.TakeStep(right.IsTrackedObjectValid ? right.GetThumbStickValue() : Vector2.zero, now);
            if (softnessStep != 0)
                StepSoftness(softnessStep);
        }

        private void LateUpdate()
        {
            // Read trigger release even when a panel or widget has focus. The
            // next press can start a fresh gesture as soon as the panel is clear.
            if (m_LastToolUpdateFrame == Time.frameCount)
                return;
            var input = InputManager.m_Instance;
            InterruptGesture(input == null || input.GetCommand(InputManager.SketchCommands.Activate));
        }

        private void OnDisable() => InterruptGesture();

        protected override void OnDestroy()
        {
            DestroySculptWireframe();
            Destroy(m_CursorMaterial);
            base.OnDestroy();
        }

        private bool TryHitSlab(Ray ray, out Stroke stroke, out SlabBrush slab, out SlabBrush.SculptSurfaceHit hit)
        {
            using var sample = kRaycast.Auto();
            stroke = null;
            slab = null;
            hit = default;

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
                if (!m_Slab.Raycast(ray, kReach, out hit))
                    return false;
                stroke = m_Stroke;
                slab = m_Slab;
                return true;
            }

            float reach = kReach;
            foreach (Stroke candidate in SketchMemoryScript.m_Instance.GetMemoryList)
            {
                GameObject target = candidate.m_Object;
                if (target == null || !target.activeInHierarchy || !target.TryGetComponent(out SlabBrush brush) ||
                    !brush.Raycast(ray, reach, out var surface))
                    continue;
                reach = Vector3.Distance(ray.origin, surface.Position);
                stroke = candidate;
                slab = brush;
                hit = surface;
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

        private void Paint(SlabBrush.SculptSurfaceHit surface, float elapsed)
        {
            using var sample = kPaint.Auto();
            float strength = StrengthPercent * 0.01f;
            float opacity = OpacityPercent * 0.01f;
            if (strength == 0f || opacity == 0f || elapsed <= 0f)
                return;

            Vector3 center = m_Slab.transform.InverseTransformPoint(surface.Position);
            float radius = RadiusInches * kUnitsPerInch;
            float radiusSquared = radius * radius;
            float radiusScale = RadiusInches / kDefaultRadiusInches;
            float softness = SoftnessPercent * 0.01f;
            bool reachedVertex = false;
            bool changed = false;
            for (int i = 0; i < m_Heights.Length; ++i)
            {
                float distanceSquared = (m_Slab.GetVertex(i) - center).sqrMagnitude;
                if (distanceSquared >= radiusSquared)
                    continue;
                float influence = EvaluateFalloff(Mathf.Sqrt(distanceSquared) / radius, softness);
                if (influence > 0f)
                {
                    reachedVertex = true;
                    ApplyInfluence(i, influence);
                }
            }

            // A small brush can land between vertices on a coarse grid. Share
            // its effect among the corners of the actual surface it hit.
            if (!reachedVertex)
            {
                for (int corner = 0; corner < 3; ++corner)
                    ApplyInfluence(surface.Vertices[corner], surface.Weights[corner]);
            }

            if (changed)
            {
                m_Slab.ApplySculptHeights(m_Heights);
                m_Changed = true;
            }

            void ApplyInfluence(int vertex, float influence)
            {
                m_PeakInfluence[vertex] = Mathf.Max(m_PeakInfluence[vertex], influence);
                float amount = EvaluateIncrement(elapsed, strength, opacity, influence,
                    m_PeakInfluence[vertex], m_PassDepth[vertex], radiusScale);
                if (amount <= 0f)
                    return;
                float current = m_Slab.ClampSculptOffset(vertex, m_Heights[vertex]);
                float next = m_Slab.ClampSculptOffset(vertex, current + m_Direction * amount);
                float applied = Mathf.Abs(next - current);
                if (applied == 0f)
                    return;
                m_PassDepth[vertex] += applied;
                m_Heights[vertex] = next;
                changed = true;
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
            float influence, float peakInfluence, float applied, float radiusScale = 1f)
        {
            // Keep fine control at low strength and amplify both rate and pass depth at higher settings.
            float boost = Mathf.Lerp(1f, 5f, Mathf.InverseLerp(0.25f, 1f, strength));
            float depth = kUnitsPerInch * radiusScale * opacity * boost;
            float ceiling = depth * peakInfluence;
            float request = depth * 2f * strength * influence * Mathf.Min(elapsed, 0.05f);
            return Mathf.Min(request, Mathf.Max(0f, ceiling - applied));
        }

        private void InterruptGesture(bool waitForRelease = true)
        {
            FinishGesture();
            HideSculptWireframe();
            m_WaitingForRelease = waitForRelease;
            m_RadiusStick = m_SoftnessStick = default;
            if (!waitForRelease)
                m_EatInput = false;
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
            UpdateSculptWireframe(slab);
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
