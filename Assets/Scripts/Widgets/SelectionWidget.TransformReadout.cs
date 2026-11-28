// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    public partial class SelectionWidget
    {
        private TrTransform? m_TransformReadoutOrigin;
        private TextMeshPro m_TransformReadout;
        private Material m_TransformReadoutMaterial;
        private (Vector3Int TranslationHalfInches, Vector3Int RotationDegrees)? m_DisplayedTransform;

        private void BeginTransformReadout()
        {
            if (SketchSurfacePanel.m_Instance.ActiveToolType is
                BaseTool.ToolType.Selection or BaseTool.ToolType.SelectionTool)
                m_TransformReadoutOrigin = TransformReadoutPose();
        }

        private TrTransform TransformReadoutPose() => VoxRegionGrabActive
            ? App.Scene.Pose.inverse * m_VoxRegionGrabWidget.VoxRegionAppliedGrabPose_GS
            : App.Scene.AsScene[transform];

        internal static (Vector3Int TranslationHalfInches, Vector3Int RotationDegrees) TransformReadoutValues(
            TrTransform origin, TrTransform current)
        {
            // Compare the pivot positions. A rotation about a distant pivot changes the
            // translation component of current * origin.inverse even without moving the pivot.
            Vector3 displacement = current.translation - origin.translation;
            var translation = Vector3Int.RoundToInt(displacement * (2f / TransitionBrush.UnitsPerInch));
            Vector3 euler = (current.rotation * Quaternion.Inverse(origin.rotation)).eulerAngles;
            var rotation = Vector3Int.RoundToInt(new Vector3(Mathf.DeltaAngle(0f, euler.x),
                Mathf.DeltaAngle(0f, euler.y), Mathf.DeltaAngle(0f, euler.z)));
            return (translation, rotation);
        }

        private void UpdateTransformReadout()
        {
            if (!m_UserInteracting || m_TransformReadoutOrigin is not TrTransform origin)
                return;
            if (m_Pinned ||
                m_InteractingController is not (InputManager.ControllerName.Brush or InputManager.ControllerName.Wand))
            {
                if (m_TransformReadout != null)
                    m_TransformReadout.renderer.enabled = false;
                return;
            }

            var viewer = ViewpointScript.Head;
            Vector3 hand = InputManager.m_Instance.GetControllerPosition(m_InteractingController);
            if (m_TransformReadout == null)
                CreateTransformReadout();

            var values = TransformReadoutValues(origin, TransformReadoutPose());
            if (m_DisplayedTransform != values)
            {
                var (translation, rotation) = values;
                m_TransformReadout.SetText(
                    $"X  {TransitionBrush.FormatFeetAndInches(translation.x * 0.5f)}    {rotation.x:+0;-0;0}°\n" +
                    $"Y  {TransitionBrush.FormatFeetAndInches(translation.y * 0.5f)}    {rotation.y:+0;-0;0}°\n" +
                    $"Z  {TransitionBrush.FormatFeetAndInches(translation.z * 0.5f)}    {rotation.z:+0;-0;0}°");
                m_DisplayedTransform = values;
            }

            Vector3 position = hand + (viewer.up * 0.13f + viewer.forward * 0.06f) * App.METERS_TO_UNITS;
            float depth = Vector3.Dot(position - viewer.position, viewer.forward);
            const float minimumDepthMeters = 0.3f;
            position += viewer.forward * Mathf.Max(0f, minimumDepthMeters * App.METERS_TO_UNITS - depth);
            m_TransformReadout.transform.SetPositionAndRotation(position,
                Quaternion.LookRotation(position - viewer.position, viewer.up));
            m_TransformReadout.renderer.enabled = true;
        }

        private void CreateTransformReadout()
        {
            // Keep the label out of the selection bounds transform, which uses nonuniform scale.
            var label = new GameObject("Selection transform offsets") { layer = gameObject.layer };
            m_TransformReadout = label.AddComponent<TextMeshPro>();
            m_TransformReadout.alignment = TextAlignmentOptions.Center;
            m_TransformReadout.fontSize = 3.2f;
            m_TransformReadout.textWrappingMode = TextWrappingModes.NoWrap;

            var overlay = Resources.Load<Material>("Brushes/Basic/Transition/TransitionOverlayText");
            m_TransformReadoutMaterial = new Material(m_TransformReadout.fontSharedMaterial)
            {
                shader = overlay.shader,
                renderQueue = (int)RenderQueue.Overlay + 1,
            };
            m_TransformReadoutMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            m_TransformReadoutMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.12f);
            m_TransformReadout.fontSharedMaterial = m_TransformReadoutMaterial;
            var renderer = m_TransformReadout.renderer;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.allowOcclusionWhenDynamic = false;
        }

        private void HideTransformReadout()
        {
            m_TransformReadoutOrigin = null;
            if (m_TransformReadout != null)
                m_TransformReadout.renderer.enabled = false;
        }

        private void OnDisable() => HideTransformReadout();

        protected override void OnDestroy()
        {
            if (m_TransformReadout != null)
                Destroy(m_TransformReadout.gameObject);
            Destroy(m_TransformReadoutMaterial);
            base.OnDestroy();
        }
    }
}
