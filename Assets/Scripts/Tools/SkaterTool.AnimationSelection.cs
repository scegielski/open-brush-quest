// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kSelectionDragThreshold = 0.012f;
        private const float kSelectionDisplayDepth = 1.2f * kMeter;
        private readonly List<SkaterPoseTarget> m_AnimationSelection = new();
        private LineRenderer m_AnimationSelectionBox;
        private Vector2? m_SelectionBoxStart;
        private Vector2 m_SelectionBoxEnd;
        private float m_SelectionBoxAimDepth;
        private bool m_SelectionBoxDragging;
        private SkaterPoseTarget? m_SelectionBoxPressedHandle;
        private readonly Vector3[] m_GroupStartPositions = new Vector3[(int)SkaterPoseTarget.Count];
        private readonly Quaternion[] m_GroupStartRotations = new Quaternion[(int)SkaterPoseTarget.Count];
        private bool m_SelectingAnimationHandles;
        private Vector3 m_GroupLastMotion;
        private Quaternion m_GroupLastTurn;

        private SkaterPoseTarget? AnimationGizmoTarget =>
            m_AnimationSelection.Count == 1 ? m_AnimationSelection[0] : null;

        internal void SelectAnimationHandles()
        {
            if (!CanEditAnimationKey)
                return;
            m_SelectingAnimationHandles = true;
            m_AnimationHoverAxis = m_AnimationHoverTruck = m_AnimationBoardPivot = null;
            m_AnimationHoverTrackball = false;
        }

        private void ToggleAnimationHandle(SkaterPoseTarget? target)
        {
            if (target is not SkaterPoseTarget joint)
                m_AnimationSelection.Clear();
            else if (!m_AnimationSelection.Remove(joint))
                m_AnimationSelection.Add(joint);
        }

        private void CreateAnimationSelectionBox()
        {
            m_AnimationSelectionBox = MakeOllieLine("Animation selection box", 0.003f);
            m_AnimationSelectionBox.sharedMaterial = m_OllieSelectedMaterial;
            m_AnimationSelectionBox.useWorldSpace = true;
            m_AnimationSelectionBox.loop = true;
            m_AnimationSelectionBox.positionCount = 4;
            m_AnimationSelectionBox.enabled = false;
        }

        private void BeginAnimationSelectionBox(Ray ray)
        {
            var camera = App.VrSdk.GetVrCamera();
            var hovered = m_AnimationEditorHover;
            Vector3 reference = AnimationTargetPosition(hovered ?? SkaterPoseTarget.Pelvis);
            m_SelectionBoxAimDepth = Mathf.Max(kMeter, camera.WorldToViewportPoint(reference).z);
            if (!TryProjectSelectionAim(camera, ray, m_SelectionBoxAimDepth, out Vector2 start))
                return;

            m_SelectionBoxStart = m_SelectionBoxEnd = start;
            m_SelectionBoxPressedHandle = hovered;
        }

        private void UpdateAnimationSelectionBox(Ray ray, bool trigger)
        {
            var camera = App.VrSdk.GetVrCamera();
            if (TryProjectSelectionAim(camera, ray, m_SelectionBoxAimDepth, out Vector2 end))
                m_SelectionBoxEnd = end;
            Vector2 start = m_SelectionBoxStart.Value;
            m_SelectionBoxDragging |= (m_SelectionBoxEnd - start).sqrMagnitude >=
                kSelectionDragThreshold * kSelectionDragThreshold;
            if (trigger)
                return;

            if (m_SelectionBoxDragging)
            {
                Rect box = SelectionRectangle(start, m_SelectionBoxEnd);
                m_AnimationSelection.Clear();
                for (int i = 0; i < (int)SkaterPoseTarget.Count; ++i)
                {
                    var joint = (SkaterPoseTarget)i;
                    if (InsideSelectionBox(camera, box, joint))
                        m_AnimationSelection.Add(joint);
                }
            }
            else
                ToggleAnimationHandle(m_SelectionBoxPressedHandle);
            CancelAnimationSelectionBox();
        }

        private void CancelAnimationSelectionBox()
        {
            m_SelectionBoxStart = null;
            m_SelectionBoxPressedHandle = null;
            m_SelectionBoxDragging = false;
            if (m_AnimationSelectionBox != null)
                m_AnimationSelectionBox.enabled = false;
        }

        private void DrawAnimationSelectionBox(Camera camera)
        {
            m_AnimationSelectionBox.enabled = m_SelectionBoxDragging;
            if (!m_SelectionBoxDragging)
                return;

            Rect box = SelectionRectangle(m_SelectionBoxStart.Value, m_SelectionBoxEnd);
            m_AnimationSelectionBox.SetPosition(0, camera.ViewportToWorldPoint(new Vector3(box.xMin, box.yMin, kSelectionDisplayDepth)));
            m_AnimationSelectionBox.SetPosition(1, camera.ViewportToWorldPoint(new Vector3(box.xMax, box.yMin, kSelectionDisplayDepth)));
            m_AnimationSelectionBox.SetPosition(2, camera.ViewportToWorldPoint(new Vector3(box.xMax, box.yMax, kSelectionDisplayDepth)));
            m_AnimationSelectionBox.SetPosition(3, camera.ViewportToWorldPoint(new Vector3(box.xMin, box.yMax, kSelectionDisplayDepth)));
        }

        private bool InsideSelectionBox(Camera camera, Rect box, SkaterPoseTarget joint) =>
            SelectionRectangleContains(box, camera.WorldToViewportPoint(AnimationTargetPosition(joint)));

        internal static Rect SelectionRectangle(Vector2 start, Vector2 end) =>
            Rect.MinMaxRect(Mathf.Min(start.x, end.x), Mathf.Min(start.y, end.y),
                Mathf.Max(start.x, end.x), Mathf.Max(start.y, end.y));

        internal static bool SelectionRectangleContains(Rect box, Vector3 point) =>
            point.z > 0f && box.Contains(new Vector2(point.x, point.y));

        internal static bool TryProjectSelectionAim(Camera camera, Ray ray, float depth, out Vector2 point)
        {
            point = default;
            Transform view = camera.transform;
            var plane = new Plane(view.forward, view.position + view.forward * depth);
            if (!plane.Raycast(ray, out float distance))
                return false;

            Vector3 projected = camera.WorldToViewportPoint(ray.GetPoint(distance));
            point = new Vector2(Mathf.Clamp01(projected.x), Mathf.Clamp01(projected.y));
            return true;
        }

        private Vector3 AnimationSelectionCenter()
        {
            if (m_AnimationEditorRotate && AnimationGizmoTarget == SkaterPoseTarget.Board && m_AnimationBoardPivot is int truck)
                return m_BoardTrucks[truck].position;
            Vector3 total = Vector3.zero;
            foreach (var joint in m_AnimationSelection)
                total += AnimationTargetPosition(joint);
            return total / m_AnimationSelection.Count;
        }

        private Quaternion AnimationGizmoRotation() => AnimationGizmoTarget is SkaterPoseTarget joint
            ? AnimationTargetSpace(joint).rotation : m_Model.rotation;

        private bool AnimationGizmoRotates() => AnimationGizmoTarget is SkaterPoseTarget joint
            ? RotatesOllieTarget(joint) : m_AnimationEditorRotate;

        private void BeginAnimationGroupDrag()
        {
            foreach (var joint in m_AnimationSelection)
            {
                m_GroupStartPositions[(int)joint] = AnimationTargetPosition(joint);
                if (!IsAnimationPole(joint))
                    m_GroupStartRotations[(int)joint] = AnimationTargetTransform(joint).rotation;
            }
            m_GroupLastMotion = Vector3.zero;
            m_GroupLastTurn = Quaternion.identity;
        }

        private void ApplyAnimationGroupDrag(Transform hand)
        {
            Vector3 motion = Vector3.zero;
            Quaternion turn = Quaternion.identity;
            if (m_AnimationEditorRotate)
                turn = AnimationDragRotation(hand);
            else
            {
                motion = hand.position - m_AnimationEditorStartHand;
                if (m_AnimationGrabAxis.HasValue)
                    motion = Vector3.Project(motion, m_AnimationDragWorldAxis);
            }

            if (motion == m_GroupLastMotion && turn == m_GroupLastTurn)
                return;
            m_GroupLastMotion = motion;
            m_GroupLastTurn = turn;

            var baseline = m_AnimationDragStart.Value.Clip;
            foreach (var joint in m_AnimationSelection)
                SelectedPoseClip.Set(m_AnimationEditorFrame, joint, baseline.Get(m_AnimationEditorFrame, joint));
            if (motion == Vector3.zero && turn == Quaternion.identity)
                return;

            // Changes to the board, pelvis and torso also move the IK targets. Solve parents
            // first so that selecting a parent and one of its targets moves the target only once.
            bool poseDirty = true;
            for (int layer = 0; layer <= 3; ++layer)
            {
                bool layerEdited = false;
                foreach (var joint in m_AnimationSelection)
                {
                    if (AnimationTargetLayer(joint) != layer)
                        continue;
                    if (poseDirty)
                        PoseAnimationPreview();
                    poseDirty = false;
                    layerEdited = true;

                    var offset = baseline.Get(m_AnimationEditorFrame, joint);
                    Vector3 desired = m_AnimationDragPivot + motion +
                        turn * (m_GroupStartPositions[(int)joint] - m_AnimationDragPivot);
                    Vector3 correction = desired - AnimationTargetPosition(joint);
                    offset.Position = Vector3.ClampMagnitude(offset.Position +
                        AnimationHandleOffsetMotion(joint, correction), kAxisOffsetLimit);
                    if (m_AnimationEditorRotate && !IsAnimationPole(joint))
                    {
                        Quaternion space = AnimationTargetSpace(joint).rotation;
                        Quaternion desiredRotation = turn * m_GroupStartRotations[(int)joint];
                        Quaternion rotationCorrection = desiredRotation *
                            Quaternion.Inverse(AnimationTargetTransform(joint).rotation);
                        offset.Rotation = Quaternion.Inverse(space) * rotationCorrection * space * offset.Rotation;
                    }
                    SelectedPoseClip.Set(m_AnimationEditorFrame, joint, offset);
                }
                poseDirty |= layerEdited;
            }
        }

        private static int AnimationTargetLayer(SkaterPoseTarget joint) => joint switch
        {
            SkaterPoseTarget.Board or SkaterPoseTarget.Pelvis => 0,
            SkaterPoseTarget.Torso => 1,
            SkaterPoseTarget.FrontElbow or SkaterPoseTarget.BackElbow or
                SkaterPoseTarget.FrontKnee or SkaterPoseTarget.BackKnee => 3,
            _ => 2,
        };
    }
}
