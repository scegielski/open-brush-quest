// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    public partial class FreePaintTool
    {
        private readonly SplineStrokePicker m_SkaterStartPicker = new();
        private readonly List<SkaterTool.CopingRail> m_SkaterStartCoping = new();
        private bool m_SkaterStartSelected;
        private bool m_SkaterStartBrushGrip;
        private bool m_SkaterStartWandGrip;
        private bool m_SkaterStartDropOnGripRelease;
        private InputManager.ControllerName m_SkaterStartCarryHand;
        private Transform m_SkaterStartCarryController;
        private TrTransform m_SkaterStartCarryOffset;
        private int m_SkaterStartQuarterTurns;
        private SkaterTool m_SkaterStartAvatar;
        private int m_SkaterStartCharacter;
        private int m_SkaterStartCharacterHeight;

        private bool CanPlaceSkaterStart()
        {
            var controls = SketchControlsScript.m_Instance;
            return !m_EatInput && m_AllowDrawing && !m_ToolHidden && App.Scene.CanEditFloorHeight &&
                controls.IsFreepaintToolReady() && !controls.IsBrushPointingAtPanel();
        }

        private bool IsSkaterStartBrushSelected() =>
            BrushCatalog.IsSkaterStartBrush(PointerManager.m_Instance.MainPointer.CurrentBrush);

        private bool UpdateSkaterStartPlacement()
        {
            if (!IsSkaterStartBrushSelected())
                return false;

            m_PaintingActive = false;
            PointerManager.m_Instance.EnableLine(false);
            ExitModularCoping();
            SetSplinePreviewVisible(false);
            HideTransitionSettingsPanel();
            if (m_BimanualTape)
                EndBimanualTape();

            if (!UsesSplinePreview || !InputManager.Brush.IsTrackedObjectValid)
                return true;

            SelectSkaterStartBrush();
            if (!m_brushTrigger && !m_wandTrigger && InputManager.Brush.GetVrInputDown(VrInput.Thumbstick) &&
                CanPlaceSkaterStart() && StepSkaterStartRotation())
            {
                InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.055f);
            }
            if (m_brushTriggerDown && CanPlaceSkaterStart())
            {
                if (m_SkaterStartCarryController == null)
                    CarryNewSkaterStart();
                else
                    PlaceSkaterStart();
            }
            return true;
        }

        internal static TrTransform RotateSkaterStart(TrTransform pose, int quarterTurns)
        {
            pose.rotation *= Quaternion.Euler(0f, (quarterTurns & 3) * 90f, 0f);
            return pose;
        }

        private bool StepSkaterStartRotation()
        {
            if (m_SkaterStartCarryController != null)
                m_SkaterStartQuarterTurns = (m_SkaterStartQuarterTurns + 1) & 3;
            else if (!App.Scene.SkaterStartDropIn && App.Scene.SkaterStartPose is TrTransform saved)
                App.Scene.SetSkaterStartPose(RotateSkaterStart(saved, 1));
            else
                return false;
            return true;
        }

        private void SelectSkaterStartBrush()
        {
            if (m_SkaterStartSelected)
                return;
            m_SkaterStartSelected = true;
            m_SkaterStartBrushGrip = InputManager.Brush.GetControllerGrip();
            m_SkaterStartWandGrip = InputManager.Wand.GetControllerGrip();
            if (!App.Scene.SkaterStartPose.HasValue)
                CarryNewSkaterStart();
        }

        private void CarryNewSkaterStart()
        {
            Transform brush = InputManager.m_Instance.GetBrushControllerAttachPoint();
            Vector3 up = App.Scene.Pose.rotation * Vector3.up;
            var forward = Vector3.ProjectOnPlane(brush.forward, up).normalized;
            if (forward == Vector3.zero)
                forward = App.Scene.Pose.rotation * Vector3.forward;
            float sceneScale = App.Scene.SceneScaleTenths / 10f;
            float reach = Mathf.Lerp(0.20f, 0.45f, Mathf.Clamp01(sceneScale));
            Vector3 contact = brush.position + (forward * reach - up * (0.65f * sceneScale)) * App.METERS_TO_UNITS;
            CarrySkaterStart(InputManager.ControllerName.Brush, brush,
                TrTransform.TR(contact, Quaternion.LookRotation(forward, up)), dropOnGripRelease: false);
        }

        private void CarrySkaterStart(InputManager.ControllerName hand, Transform controller,
            TrTransform roomPose, bool dropOnGripRelease)
        {
            m_SkaterStartCarryHand = hand;
            m_SkaterStartCarryController = controller;
            m_SkaterStartCarryOffset = TrTransform.TR(controller.position, controller.rotation).inverse * roomPose;
            m_SkaterStartQuarterTurns = 0;
            m_SkaterStartDropOnGripRelease = dropOnGripRelease;
            SkaterTool.CollectSkaterStartCoping(m_SkaterStartCoping);
        }

        private TrTransform HeldSkaterStartPose => TrTransform.TR(m_SkaterStartCarryController.position,
            m_SkaterStartCarryController.rotation) * m_SkaterStartCarryOffset;

        private bool TryResolveHeldSkaterStart(TrTransform marker, float meter, out TrTransform anchor)
        {
            var board = SkaterTool.SkaterStartBoardPose(marker, meter);
            return SkaterTool.TryResolveDropInPerch(m_SkaterStartCoping, board.translation, meter, out _, out anchor);
        }

        private void PlaceSkaterStart()
        {
            TrTransform roomPose = HeldSkaterStartPose;
            TrTransform roomFromScene = App.Scene.Pose;
            var sceneFromRoom = roomFromScene.inverse;
            float meter = App.METERS_TO_UNITS * App.Scene.SceneScaleTenths / 10f;
            if (TryResolveHeldSkaterStart(RotateSkaterStart(roomPose, m_SkaterStartQuarterTurns), meter, out var anchor))
                App.Scene.SetSkaterStartPose(sceneFromRoom * anchor, dropIn: true);
            else
            {
                var up = roomFromScene.rotation * Vector3.up;
                var probe = new Ray(roomPose.translation + up * (0.1f * App.METERS_TO_UNITS), -up);
                Vector3 contact = FindSkaterStartPosition(probe, roomFromScene);
                Quaternion heading = TransitionBrush.HorizontalOrientation(sceneFromRoom.rotation * roomPose.rotation);
                heading = SnapBrushAngle(heading, roomFromScene.rotation);
                App.Scene.SetSkaterStartPose(RotateSkaterStart(TrTransform.TR(contact, heading), m_SkaterStartQuarterTurns));
            }
            m_SkaterStartCarryController = null;
            m_SkaterStartDropOnGripRelease = false;
            m_SkaterStartCoping.Clear();
            InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.055f);
        }

        private Vector3 FindSkaterStartPosition(Ray ray, TrTransform roomFromScene)
        {
            var sceneFromRoom = roomFromScene.inverse;
            float floorHeight = App.Scene.FloorHeightCanvasUnits;
            Vector3 up = roomFromScene.rotation * Vector3.up;
            var floor = new Plane(up, roomFromScene * (floorHeight * Vector3.up));
            bool hitsFloor = floor.Raycast(ray, out float distance) && distance < kSplineSelectReach;
            float depth = hitsFloor ? distance : kSplineSelectReach;
            Stroke surface = null;
            Vector3 contactNormal = Vector3.zero;

            // This pass only searches drawable skate surfaces, including sculpted slab tops.
            m_SkaterStartPicker.BeginQuery();
            foreach (var stroke in SketchMemoryScript.m_Instance.GetMemoryList)
            {
                if (!stroke.IsGeometryEnabled || stroke.Canvas?.gameObject.activeInHierarchy != true)
                    continue;

                var brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                if (!TransitionBrush.IsTransition(brush) && !SlabBrush.IsSlab(brush) &&
                    ObstacleBrush.ShapeFor(brush) == ObstacleBrush.Shape.None)
                    continue;

                float hitDepth = depth;
                if (m_SkaterStartPicker.TryHitConstructionSurface(stroke, ray, ref hitDepth, out var normal) &&
                    Vector3.Dot(normal, up) >= 0.25f)
                {
                    depth = hitDepth;
                    surface = stroke;
                    contactNormal = sceneFromRoom.rotation * normal;
                }
            }

            Vector3 position = sceneFromRoom * (surface != null || hitsFloor ? ray.GetPoint(depth) : ray.origin);
            if (surface == null)
                position.y = floorHeight;

            var selection = SelectionManager.m_Instance;
            float spacing = selection?.SnappingGridSize ?? 0f;
            if (spacing <= 0f)
                return position;

            Vector3 snapped = RoundGridPosition(position, spacing,
                selection.m_EnableSnapTranslationX, false, selection.m_EnableSnapTranslationZ);
            if (surface == null || position == snapped)
                return snapped;

            // Check the same stroke at the rounded coordinates so coarse snaps cannot leave the board floating.
            snapped.y -= Vector3.Dot(contactNormal, snapped - position) / contactNormal.y;
            float clearance = 0.25f * spacing * roomFromScene.scale;
            var snapRay = new Ray(roomFromScene * snapped + up * clearance, -up);
            float snapDepth = 2f * clearance;
            if (!m_SkaterStartPicker.TryHitConstructionSurface(surface, snapRay, ref snapDepth, out var snapNormal) ||
                Vector3.Dot(snapNormal, up) < 0.25f)
                return position;

            return sceneFromRoom * snapRay.GetPoint(snapDepth);
        }

        private void UpdateSkaterStartGrips()
        {
            var input = InputManager.m_Instance;
            bool brushGrip = InputManager.Brush.IsTrackedObjectValid && InputManager.Brush.GetControllerGrip();
            bool wandGrip = InputManager.Wand.IsTrackedObjectValid && InputManager.Wand.GetControllerGrip();
            bool brushPressed = brushGrip && !m_SkaterStartBrushGrip;
            bool wandPressed = wandGrip && !m_SkaterStartWandGrip;
            m_SkaterStartBrushGrip = brushGrip;
            m_SkaterStartWandGrip = wandGrip;

            if (m_SkaterStartCarryController != null)
            {
                bool isBrush = m_SkaterStartCarryHand == InputManager.ControllerName.Brush;
                bool pressed = isBrush ? brushPressed : wandPressed;
                bool held = isBrush ? brushGrip : wandGrip;
                if (pressed && CanPlaceSkaterStart())
                    m_SkaterStartDropOnGripRelease = true;
                if (m_SkaterStartDropOnGripRelease && !held)
                {
                    if ((isBrush || InputManager.Wand.IsTrackedObjectValid) && CanPlaceSkaterStart())
                        PlaceSkaterStart();
                    else
                        m_SkaterStartCarryController = null;
                }
                return;
            }

            if ((!brushPressed && !wandPressed) || !CanPlaceSkaterStart() ||
                App.Scene.SkaterStartPose is not TrTransform saved)
                return;
            var roomPose = App.Scene.Pose * saved;
            float meter = App.METERS_TO_UNITS * App.Scene.SceneScaleTenths / 10f;
            if (brushPressed && TryGrabStart(InputManager.ControllerName.Brush, input.GetBrushControllerAttachPoint()))
                return;
            if (wandPressed)
                TryGrabStart(InputManager.ControllerName.Wand, input.GetWandControllerAttachPoint());

            bool TryGrabStart(InputManager.ControllerName hand, Transform controller)
            {
                bool perched = App.Scene.SkaterStartDropIn;
                var board = perched ? SkaterTool.DropInPerchPose(roomPose, meter) : SkaterTool.SkaterStartBoardPose(roomPose, meter);
                if (!SkaterTool.IsNearRider(controller.position, board.translation, meter))
                    return false;
                var marker = roomPose;
                if (perched)
                {
                    marker = board;
                    marker.translation -= board.rotation * Vector3.up * (SkaterTool.SkaterStartRideHeight * meter);
                }
                CarrySkaterStart(hand, controller, marker, dropOnGripRelease: true);
                return true;
            }
        }

        internal void UpdateSkaterStartVisual(Transform sceneHost, bool drawing, bool visible)
        {
            if (!visible || App.Instance == null || !App.Instance.IsInStateThatAllowsPainting())
            {
                ClearSkaterStartCarry();
                HideSkaterStartAvatar();
                return;
            }

            bool selected = drawing && InputManager.Brush.IsTrackedObjectValid && UsesSplinePreview &&
                IsSkaterStartBrushSelected();
            if (selected)
            {
                SelectSkaterStartBrush();
                UpdateSkaterStartGrips();
            }
            else
                ClearSkaterStartCarry();

            var controller = m_SkaterStartCarryController;
            TrTransform? roomPose = null;
            float sceneScale = App.Scene.SceneScaleTenths / 10f;
            bool dropIn = App.Scene.SkaterStartDropIn;
            if (controller != null)
            {
                var held = RotateSkaterStart(HeldSkaterStartPose, m_SkaterStartQuarterTurns);
                dropIn = TryResolveHeldSkaterStart(held, App.METERS_TO_UNITS * sceneScale, out var anchor);
                roomPose = dropIn ? anchor : held;
            }
            else if (App.Scene.SkaterStartPose is TrTransform saved)
                roomPose = App.Scene.Pose * saved;
            if (!roomPose.HasValue)
            {
                HideSkaterStartAvatar();
                return;
            }

            int character = SkaterTool.CharacterIndex;
            int height = SkaterTool.CharacterHeightPercent;
            if (m_SkaterStartAvatar == null || character != m_SkaterStartCharacter ||
                height != m_SkaterStartCharacterHeight)
            {
                ReleaseSkaterStartAvatar();
                m_SkaterStartAvatar = SkaterTool.CreateStartPreview(sceneHost);
                m_SkaterStartCharacter = character;
                m_SkaterStartCharacterHeight = height;
            }
            // The controller hierarchy applies the late XR pose even when the tool's input
            // update is skipped, for example on the frame a carousel brush is chosen.
            m_SkaterStartAvatar.SetStartPreviewParent(controller != null ? controller : sceneHost);
            m_SkaterStartAvatar.ShowStartPreview(roomPose, sceneScale, dropIn);
        }

        private void ClearSkaterStartCarry()
        {
            m_SkaterStartSelected = false;
            m_SkaterStartCoping.Clear();
            m_SkaterStartCarryController = null;
            m_SkaterStartDropOnGripRelease = false;
        }

        internal void HideSkaterStartAvatar()
        {
            if (m_SkaterStartAvatar != null)
                m_SkaterStartAvatar.ShowStartPreview(null, 0f);
        }

        private void ReleaseSkaterStartAvatar()
        {
            if (m_SkaterStartAvatar != null)
                m_SkaterStartAvatar.DestroyStartPreview();
            m_SkaterStartAvatar = null;
        }
    }
}
