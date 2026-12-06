// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kGizmoAxisLength = 0.24f;
        private const float kGizmoRingRadius = 0.18f;
        private const float kGizmoPickRadius = 0.024f;
        private const float kAxisOffsetLimit = 1.25f;
        private const int kRotationSectorSegments = 48;
        private static readonly Vector3[] kTruckPivotPath = MakeOllieHandle(4);
        private static readonly Vector3[] kAnimationAxes = { Vector3.right, Vector3.up, Vector3.forward };
        private static readonly string[] kAnimationAxisNames = { "X", "Y", "Z" };
        private static readonly Color[] kAnimationAxisColors =
        {
            new(1f, 0.27f, 0.24f), new(0.38f, 0.90f, 0.28f), new(0.31f, 0.66f, 1f),
        };
        private static readonly Vector3[][] kAnimationAxisArrows = BuildGizmoPaths(rings: false);
        private static readonly Vector3[][] kAnimationAxisRings = BuildGizmoPaths(rings: true);

        private readonly LineRenderer[] m_AnimationAxes = new LineRenderer[3];
        private readonly Material[] m_AnimationAxisMaterials = new Material[3];
        private int? m_AnimationHoverAxis;
        private int? m_AnimationGrabAxis;
        private Vector3 m_AnimationAxisHit;
        private Vector3 m_AnimationDragWorldAxis;
        private Vector3 m_AnimationDragPivot;
        private Vector3 m_AnimationDragRadial;
        private Vector3 m_AnimationRingStart;
        private Quaternion m_AnimationDragGizmoRotation;
        private float m_AnimationDragGizmoScale;
        private Vector3 m_AnimationDragPlaneNormal;
        private Vector3 m_AnimationDragPlaneStart;
        private Vector3 m_AnimationEdgeTangent;
        private bool m_AnimationDragRing;
        private bool m_AnimationRingUsesPlane;
        private bool m_AnimationHoverTrackball;
        private bool m_AnimationDragTrackball;
        private Quaternion m_AnimationTrackballTurn;
        private float m_AnimationDragAngle;
        private Mesh m_AnimationRingSector;
        private MeshRenderer m_AnimationRingSectorRenderer;
        private Material m_AnimationRingSectorMaterial;
        private readonly Vector3[] m_AnimationRingSectorVertices = new Vector3[kRotationSectorSegments + 2];
        private float m_AnimationSectorAngle = float.NaN;
        private readonly LineRenderer[] m_AnimationTruckHandles = new LineRenderer[2];
        private int? m_AnimationHoverTruck;
        private int? m_AnimationBoardPivot;

        private bool IsManipulatingRotation => m_AnimationDragRing || m_AnimationDragTrackball;
        private bool IsAnimationGizmoHovered => m_AnimationHoverAxis.HasValue || m_AnimationHoverTrackball || m_AnimationHoverTruck.HasValue;
        private float AnimationGizmoScale => Mathf.Clamp(m_AnimationStage.scale, 0.30f, 1.30f);

        private static Vector3[][] BuildGizmoPaths(bool rings)
        {
            var paths = new Vector3[3][];
            for (int axis = 0; axis < paths.Length; ++axis)
            {
                Vector3 normal = kAnimationAxes[axis];
                Vector3 side = kAnimationAxes[(axis + 1) % 3];
                Vector3 binormal = Vector3.Cross(normal, side);
                if (rings)
                {
                    const int segments = 40;
                    var circle = new Vector3[segments + 1];
                    for (int i = 0; i <= segments; ++i)
                    {
                        float angle = i * (2f * Mathf.PI / segments);
                        circle[i] = (side * Mathf.Cos(angle) + binormal * Mathf.Sin(angle)) * (kGizmoRingRadius * kMeter);
                    }
                    paths[axis] = circle;
                }
                else
                {
                    Vector3 tip = normal * (kGizmoAxisLength * kMeter);
                    Vector3 shoulder = tip - normal * (0.052f * kMeter);
                    float arrowRadius = 0.027f * kMeter;
                    paths[axis] = new[]
                    {
                        normal * (0.066f * kMeter), tip,
                        shoulder + side * arrowRadius, tip, shoulder - side * arrowRadius, tip,
                        shoulder + binormal * arrowRadius, tip, shoulder - binormal * arrowRadius,
                    };
                }
            }
            return paths;
        }

        private void CreateAnimationGizmo()
        {
            for (int axis = 0; axis < m_AnimationAxes.Length; ++axis)
            {
                m_AnimationAxes[axis] = MakeOllieLine(kAnimationAxisNames[axis] + " axis", 0.0055f);
                m_AnimationAxes[axis].useWorldSpace = false;
                m_AnimationAxes[axis].enabled = false;
                m_AnimationAxisMaterials[axis] = new Material(m_OllieHandleMaterial)
                {
                    color = kAnimationAxisColors[axis],
                };
            }
            var sector = new GameObject("Rotation angle", typeof(MeshFilter), typeof(MeshRenderer)) { layer = gameObject.layer };
            sector.transform.SetParent(m_AnimationEditorVisuals.transform, false);
            m_AnimationRingSector = new Mesh { name = "Rotation sector" };
            m_AnimationRingSector.MarkDynamic();
            m_AnimationRingSector.vertices = m_AnimationRingSectorVertices;
            var indices = new int[kRotationSectorSegments * 3];
            for (int i = 0; i < kRotationSectorSegments; ++i)
            {
                indices[3 * i + 1] = i + 1;
                indices[3 * i + 2] = i + 2;
            }
            m_AnimationRingSector.triangles = indices;
            sector.GetComponent<MeshFilter>().sharedMesh = m_AnimationRingSector;
            m_AnimationRingSectorMaterial = new Material(m_OllieHandleMaterial);
            m_AnimationRingSectorRenderer = sector.GetComponent<MeshRenderer>();
            m_AnimationRingSectorRenderer.sharedMaterial = m_AnimationRingSectorMaterial;
            m_AnimationRingSectorRenderer.shadowCastingMode = ShadowCastingMode.Off;
            m_AnimationRingSectorRenderer.receiveShadows = false;
            m_AnimationRingSectorRenderer.allowOcclusionWhenDynamic = false;
            m_AnimationRingSectorRenderer.sortingOrder = -1;
            m_AnimationRingSectorRenderer.enabled = false;
            m_AnimationSectorAngle = float.NaN;

            for (int i = 0; i < m_AnimationTruckHandles.Length; ++i)
            {
                var marker = MakeOllieLine(i == 0 ? "Rear truck pivot" : "Front truck pivot", 0.0045f);
                marker.useWorldSpace = false;
                marker.loop = true;
                marker.positionCount = kTruckPivotPath.Length;
                marker.SetPositions(kTruckPivotPath);
                marker.enabled = false;
                m_AnimationTruckHandles[i] = marker;
            }
            m_AnimationSelection.Clear();
            m_SelectingAnimationHandles = false;
            m_AnimationBoardPivot = null;
        }

        private void ReleaseAnimationGizmo()
        {
            for (int axis = 0; axis < m_AnimationAxes.Length; ++axis)
            {
                Destroy(m_AnimationAxisMaterials[axis]);
                m_AnimationAxisMaterials[axis] = null;
                m_AnimationAxes[axis] = null;
            }
            m_AnimationSelection.Clear();
            m_SelectingAnimationHandles = false;
            m_AnimationHoverAxis = m_AnimationHoverTruck = m_AnimationBoardPivot = null;
            m_AnimationHoverTrackball = false;
            Destroy(m_AnimationRingSector);
            Destroy(m_AnimationRingSectorMaterial);
        }

        private void UpdateAnimationGizmo(Ray ray, bool show, bool aim, float handleScale, float maxReach, Transform head)
        {
            m_AnimationHoverAxis = null;
            m_AnimationHoverTrackball = false;
            UpdateAnimationTruckHandles(ray, show, aim, handleScale, maxReach, head.rotation);
            bool visible = show && m_AnimationSelection.Count > 0 && !m_GrippingAnimationStage;
            UpdateAnimationRingSector(visible);
            if (!visible)
            {
                foreach (var line in m_AnimationAxes)
                    line.enabled = false;
                return;
            }

            Vector3 center = IsManipulatingRotation ? m_AnimationDragPivot : AnimationSelectionCenter();
            Quaternion rotation = IsManipulatingRotation ? m_AnimationDragGizmoRotation : AnimationGizmoRotation();
            float scale = IsManipulatingRotation ? m_AnimationDragGizmoScale : AnimationGizmoScale;
            bool rotates = AnimationGizmoRotates();
            var paths = rotates ? kAnimationAxisRings : kAnimationAxisArrows;
            float size = scale * kMeter;
            bool canPick = aim && !m_SelectingAnimationHandles && !m_AnimationEditorGrab.HasValue &&
                !m_AnimationHoverTruck.HasValue;
            float best = (kGizmoPickRadius * size) * (kGizmoPickRadius * size);
            for (int axis = 0; axis < paths.Length; ++axis)
            {
                var line = m_AnimationAxes[axis];
                line.enabled = true;
                line.transform.SetPositionAndRotation(center, rotation);
                line.transform.localScale = Vector3.one * scale;
                line.widthMultiplier = 0.0055f * size;
                var path = paths[axis];
                if (line.positionCount != path.Length)
                {
                    line.positionCount = path.Length;
                    line.SetPositions(path);
                }
                if (!canPick)
                    continue;

                for (int i = 1; i < path.Length; ++i)
                {
                    Vector3 start = center + rotation * (path[i - 1] * scale);
                    Vector3 end = center + rotation * (path[i] * scale);
                    if (!TryGizmoSegmentHit(ray, start, end, maxReach, out var point, out float distance) ||
                        distance >= best)
                        continue;
                    best = distance;
                    m_AnimationHoverAxis = axis;
                    m_AnimationAxisHit = point;
                }
            }
            float radius = kGizmoRingRadius * size;
            if (canPick && rotates && !m_AnimationHoverAxis.HasValue &&
                TryAnimationPlanePoint(ray, center, (head.position - center).normalized, maxReach, out var surface) &&
                (surface - center).sqrMagnitude <= radius * radius)
            {
                m_AnimationHoverTrackball = true;
                m_AnimationAxisHit = surface;
            }

            int? highlighted = m_AnimationGrabAxis ?? m_AnimationHoverAxis;
            for (int axis = 0; axis < m_AnimationAxes.Length; ++axis)
                m_AnimationAxes[axis].sharedMaterial = highlighted == axis
                    ? m_OllieSelectedMaterial : m_AnimationAxisMaterials[axis];
        }

        private void UpdateAnimationTruckHandles(Ray ray, bool show, bool aim, float scale, float reach, Quaternion facing)
        {
            m_AnimationHoverTruck = null;
            bool visible = show && m_AnimationEditorRotate && !m_SelectingAnimationHandles && !m_GrippingAnimationStage;
            float pickRadius = 0.058f * kMeter * scale;
            float best = pickRadius * pickRadius;
            for (int i = 0; i < m_AnimationTruckHandles.Length; ++i)
            {
                var marker = m_AnimationTruckHandles[i];
                marker.enabled = visible;
                if (!visible)
                    continue;
                Vector3 point = m_BoardTrucks[i].position;
                marker.transform.SetPositionAndRotation(point, facing);
                marker.transform.localScale = Vector3.one * (scale * 0.65f);
                marker.widthMultiplier = 0.0045f * kMeter * scale;
                if (aim && !m_AnimationEditorGrab.HasValue &&
                    TryGizmoSegmentHit(ray, point, point, reach, out _, out float distance) && distance < best)
                {
                    m_AnimationHoverTruck = i;
                    m_AnimationAxisHit = point;
                    best = distance;
                }
            }
            int? highlighted = m_AnimationHoverTruck ?? (AnimationGizmoTarget == SkaterPoseTarget.Board ? m_AnimationBoardPivot : null);
            for (int i = 0; i < m_AnimationTruckHandles.Length; ++i)
                m_AnimationTruckHandles[i].sharedMaterial = highlighted == i ? m_OllieSelectedMaterial : m_OllieHandleMaterial;
        }

        private void UpdateAnimationRingSector(bool visible)
        {
            float angle = Mathf.Clamp(m_AnimationDragAngle, -360f, 360f);
            var renderer = m_AnimationRingSectorRenderer;
            renderer.enabled = visible && m_AnimationDragRing && Mathf.Abs(angle) > 0.1f;
            if (!renderer.enabled || Mathf.Approximately(m_AnimationSectorAngle, angle))
                return;

            m_AnimationSectorAngle = angle;
            for (int i = 0; i <= kRotationSectorSegments; ++i)
            {
                float radians = angle * (Mathf.Deg2Rad * i / kRotationSectorSegments);
                m_AnimationRingSectorVertices[i + 1] = new Vector3(-Mathf.Sin(radians), Mathf.Cos(radians), 0f);
            }
            m_AnimationRingSector.vertices = m_AnimationRingSectorVertices;
            m_AnimationRingSector.RecalculateBounds();
        }

        private static bool TryGizmoSegmentHit(Ray ray, Vector3 start, Vector3 end, float reach,
            out Vector3 point, out float squaredDistance)
        {
            Vector3 startOffset = Vector3.ProjectOnPlane(start - ray.origin, ray.direction);
            Vector3 span = Vector3.ProjectOnPlane(end - start, ray.direction);
            float t = span.sqrMagnitude > 0.000001f
                ? Mathf.Clamp01(-Vector3.Dot(startOffset, span) / span.sqrMagnitude) : 0f;
            point = Vector3.Lerp(start, end, t);
            float depth = Vector3.Dot(point - ray.origin, ray.direction);
            squaredDistance = (point - ray.GetPoint(depth)).sqrMagnitude;
            return depth > 0f && depth <= reach;
        }

        private void BeginAnimationGizmoDrag(Ray ray)
        {
            m_AnimationDragPivot = AnimationSelectionCenter();
            m_AnimationDragGizmoRotation = AnimationGizmoRotation();
            m_AnimationDragGizmoScale = AnimationGizmoScale;
            m_AnimationDragPlaneNormal = (ViewpointScript.Head.position - m_AnimationDragPivot).normalized;
            m_AnimationGrabAxis = m_AnimationHoverAxis;
            m_AnimationDragAngle = 0f;
            bool rotates = AnimationGizmoRotates();
            m_AnimationDragTrackball = rotates && (m_AnimationHoverTrackball || m_AnimationHoverTruck.HasValue) &&
                TryAnimationPlanePoint(ray, m_AnimationDragPivot, m_AnimationDragPlaneNormal, 8f * kMeter, out m_AnimationDragPlaneStart);
            m_AnimationTrackballTurn = Quaternion.identity;
            if (m_AnimationDragTrackball)
                m_AnimationDragRadial = AnimationTrackballVector(m_AnimationDragPlaneStart - m_AnimationDragPivot,
                    AnimationRotationRadius, m_AnimationDragPlaneNormal);

            m_AnimationDragRing = rotates && m_AnimationGrabAxis.HasValue;
            if (m_AnimationGrabAxis is not int axis)
                return;

            m_AnimationDragWorldAxis = m_AnimationDragGizmoRotation * kAnimationAxes[axis];
            if (!m_AnimationDragRing)
                return;

            m_AnimationRingStart = Vector3.ProjectOnPlane(m_AnimationAxisHit - m_AnimationDragPivot, m_AnimationDragWorldAxis).normalized;
            m_AnimationRingUsesPlane = TryRingDirection(ray, m_AnimationDragPivot, m_AnimationDragWorldAxis, out m_AnimationDragRadial);
            if (!m_AnimationRingUsesPlane)
            {
                TryAnimationPlanePoint(ray, m_AnimationDragPivot, m_AnimationDragPlaneNormal, 8f * kMeter, out m_AnimationDragPlaneStart);
                m_AnimationEdgeTangent = Vector3.ProjectOnPlane(Vector3.Cross(m_AnimationDragWorldAxis, m_AnimationRingStart),
                    m_AnimationDragPlaneNormal).normalized;
                if (m_AnimationEdgeTangent == Vector3.zero)
                    m_AnimationEdgeTangent = Vector3.Cross(m_AnimationDragWorldAxis, m_AnimationDragPlaneNormal).normalized;
            }

            var color = kAnimationAxisColors[axis];
            color.a = 0.35f;
            m_AnimationRingSectorMaterial.color = color;
            m_AnimationRingSectorRenderer.transform.SetPositionAndRotation(m_AnimationDragPivot,
                Quaternion.LookRotation(m_AnimationDragWorldAxis, m_AnimationRingStart));
            m_AnimationRingSectorRenderer.transform.localScale = Vector3.one * AnimationRotationRadius;
        }

        private float AnimationRotationRadius => kGizmoRingRadius * kMeter * m_AnimationDragGizmoScale;

        private static bool TryAnimationPlanePoint(Ray ray, Vector3 center, Vector3 normal, float reach, out Vector3 point)
        {
            point = center;
            var plane = new Plane(normal, center);
            if (!plane.Raycast(ray, out float distance) || distance > reach)
                return false;
            point = ray.GetPoint(distance);
            return true;
        }

        internal static Vector3 AnimationTrackballVector(Vector3 offset, float radius, Vector3 normal)
        {
            Vector3 planar = Vector3.ProjectOnPlane(offset, normal) / radius;
            return planar.sqrMagnitude >= 1f ? planar.normalized :
                planar + normal * Mathf.Sqrt(1f - planar.sqrMagnitude);
        }

        internal static Vector3 AnimationRingCursor(Vector3 pivot, Vector3 start, Vector3 axis, float radius, float angle) =>
            pivot + Quaternion.AngleAxis(angle, axis) * start * radius;

        private Quaternion AnimationDragRotation(Transform hand)
        {
            if (m_AnimationDragRing)
                return Quaternion.AngleAxis(AnimationDragAngle(hand), m_AnimationDragWorldAxis);
            if (!m_AnimationDragTrackball)
                return hand.rotation * Quaternion.Inverse(m_AnimationEditorStartRotation);

            if (TryAnimationPlanePoint(new Ray(hand.position, hand.forward), m_AnimationDragPivot,
                m_AnimationDragPlaneNormal, 8f * kMeter, out var point))
            {
                Vector3 next = AnimationTrackballVector(point - m_AnimationDragPivot, AnimationRotationRadius,
                    m_AnimationDragPlaneNormal);
                m_AnimationTrackballTurn = (Quaternion.FromToRotation(m_AnimationDragRadial, next) * m_AnimationTrackballTurn).normalized;
                m_AnimationDragRadial = next;
            }
            return m_AnimationTrackballTurn;
        }

        private Vector3 AnimationLaserEnd(Ray ray, float reach)
        {
            if (m_AnimationDragRing)
                return AnimationRingCursor(m_AnimationDragPivot, m_AnimationRingStart, m_AnimationDragWorldAxis,
                    AnimationRotationRadius, m_AnimationDragAngle);
            if (m_AnimationDragTrackball)
                return m_AnimationDragPivot + m_AnimationDragRadial * AnimationRotationRadius;
            if (IsAnimationGizmoHovered)
                return m_AnimationAxisHit;
            return m_AnimationEditorHover is SkaterPoseTarget hit ? AnimationTargetPosition(hit) : ray.GetPoint(reach);
        }

        internal static SkaterPoseOffset RotateBoardAroundTruck(SkaterPoseOffset start, Quaternion rotation, int truck,
            float weight = 1f, Quaternion rollingRotation = default)
        {
            Vector3 axle = TruckAxlePosition(truck);
            Quaternion before = start.Rotation;
            Quaternion after = rotation;
            if (weight < 1f)
            {
                before = Quaternion.Slerp(rollingRotation, before, weight);
                after = Quaternion.Slerp(rollingRotation, after, weight);
            }
            return new SkaterPoseOffset
            {
                Rotation = rotation,
                Position = start.Position + (before * axle - after * axle) / Mathf.Max(0.0001f, weight),
            };
        }

        private static bool TryRingDirection(Ray ray, Vector3 pivot, Vector3 axis, out Vector3 radial)
        {
            radial = Vector3.zero;
            float denominator = Vector3.Dot(ray.direction, axis);
            if (Mathf.Abs(denominator) < 0.10f)
                return false;
            float depth = Vector3.Dot(pivot - ray.origin, axis) / denominator;
            if (depth <= 0f || depth > 8f * kMeter)
                return false;
            Vector3 offset = ray.GetPoint(depth) - pivot;
            if (offset.sqrMagnitude < 0.0001f)
                return false;
            radial = offset.normalized;
            return true;
        }

        private SkaterPoseOffset ApplyAnimationGizmo(SkaterPoseTarget joint, int axis, Transform hand)
        {
            var next = m_AnimationEditorStartOffset;
            Vector3 localAxis = kAnimationAxes[axis];
            if (RotatesOllieTarget(joint))
            {
                next.Rotation = Quaternion.AngleAxis(AnimationDragAngle(hand), localAxis) * next.Rotation;
            }
            else
            {
                Vector3 motion = Vector3.Project(hand.position - m_AnimationEditorStartHand, m_AnimationDragWorldAxis);
                Vector3 offset = AnimationHandleOffsetMotion(joint, motion);
                next.Position = ApplySingleAxisOffset(next.Position, offset, axis);
            }
            return next;
        }

        private float AnimationDragAngle(Transform hand)
        {
            var ray = new Ray(hand.position, hand.forward);
            if (m_AnimationRingUsesPlane)
            {
                if (TryRingDirection(ray, m_AnimationDragPivot, m_AnimationDragWorldAxis, out var radial))
                {
                    m_AnimationDragAngle += Vector3.SignedAngle(m_AnimationDragRadial, radial, m_AnimationDragWorldAxis);
                    m_AnimationDragRadial = radial;
                }
            }
            else if (TryAnimationPlanePoint(ray, m_AnimationDragPivot, m_AnimationDragPlaneNormal, 8f * kMeter, out var point))
            {
                m_AnimationDragAngle = Vector3.Dot(point - m_AnimationDragPlaneStart, m_AnimationEdgeTangent) *
                    (Mathf.Rad2Deg / AnimationRotationRadius);
            }
            return m_AnimationDragAngle;
        }

        internal static Vector3 ApplySingleAxisOffset(Vector3 position, Vector3 offset, int axis)
        {
            float otherSquared = position.sqrMagnitude - position[axis] * position[axis];
            float limit = Mathf.Sqrt(Mathf.Max(0f, kAxisOffsetLimit * kAxisOffsetLimit - otherSquared));
            position[axis] = Mathf.Clamp(position[axis] + offset[axis], -limit, limit);
            return position;
        }
    }
}
