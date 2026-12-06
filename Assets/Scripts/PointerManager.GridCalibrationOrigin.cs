// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    public partial class PointerManager
    {
        private const float kCalibrationAxisHalfLength = 6f * 0.0254f * App.METERS_TO_UNITS;
        private const float kCalibrationAxisWidth = 0.006f * App.METERS_TO_UNITS;
        private const float kCalibrationAxisLabelDistance = 0.030f * App.METERS_TO_UNITS;
        private const float kLocatorDepth = 0.9f * App.METERS_TO_UNITS;
        private const int kLocatorRingSegments = 24;
        private static readonly Color[] sm_CalibrationAxisColors =
        {
            Color.red, Color.green, new Color(0.15f, 0.4f, 1f)
        };

        private GameObject m_CalibrationOrigin;
        private Material m_CalibrationOriginMaterial;
        private Material m_CalibrationLabelMaterial;
        private LineRenderer[] m_CalibrationOriginAxes;
        private TextMeshPro[] m_CalibrationAxisLabels;
        private LineRenderer m_CalibrationLocator;

        private void UpdateGridCalibrationOrigin()
        {
            bool calibrating = SketchControlsScript.m_Instance != null && SketchControlsScript.m_Instance.GridCalibrationActive;
            if ((!calibrating && !SnapSettingsPanel.ShowOrigin) || App.Instance == null || App.Scene == null ||
                ViewpointScript.m_Instance == null)
            {
                if (m_CalibrationOrigin != null && m_CalibrationOrigin.activeSelf)
                    m_CalibrationOrigin.SetActive(false);
                return;
            }

            if (m_CalibrationOrigin == null)
                CreateGridCalibrationOrigin();

            TrTransform pose = App.Scene.Pose;
            var head = ViewpointScript.Head;
            for (int axis = 0; axis < m_CalibrationOriginAxes.Length; axis++)
            {
                Vector3 direction = Vector3.zero;
                direction[axis] = 1f;
                Vector3 offset = pose.rotation * direction;
                m_CalibrationOriginAxes[axis].SetPosition(0, pose.translation - offset * kCalibrationAxisHalfLength);
                m_CalibrationOriginAxes[axis].SetPosition(1, pose.translation + offset * kCalibrationAxisHalfLength);
                if (head != null)
                {
                    Vector3 labelOffset = offset * (kCalibrationAxisHalfLength + kCalibrationAxisLabelDistance);
                    m_CalibrationAxisLabels[2 * axis].transform.SetPositionAndRotation(
                        pose.translation + labelOffset, head.rotation);
                    m_CalibrationAxisLabels[2 * axis + 1].transform.SetPositionAndRotation(
                        pose.translation - labelOffset, head.rotation);
                }
            }
            m_CalibrationLocator.enabled = calibrating && head != null;
            if (m_CalibrationLocator.enabled)
                UpdateCalibrationLocator(pose.translation);
            if (!m_CalibrationOrigin.activeSelf)
                m_CalibrationOrigin.SetActive(true);
        }

        private void CreateGridCalibrationOrigin()
        {
            m_CalibrationOrigin = new GameObject("Grid calibration origin");
            m_CalibrationOrigin.transform.SetParent(transform, false);
            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            m_CalibrationOriginMaterial = new Material(shader);
            m_CalibrationOriginMaterial.SetFloat("_Dashed", 0f);

            string[] names = { "X", "Y", "Z" };
            m_CalibrationOriginAxes = new LineRenderer[names.Length];
            m_CalibrationAxisLabels = new TextMeshPro[2 * names.Length];
            for (int axis = 0; axis < names.Length; axis++)
            {
                Color color = sm_CalibrationAxisColors[axis];
                m_CalibrationOriginAxes[axis] = CreateCalibrationLine(names[axis] + " axis", color, 2);
                m_CalibrationAxisLabels[2 * axis] = CreateCalibrationAxisLabel("+" + names[axis], color);
                m_CalibrationAxisLabels[2 * axis + 1] = CreateCalibrationAxisLabel("-" + names[axis], color);
            }
            m_CalibrationLocator = CreateCalibrationLine("Origin locator", new Color(1f, 0.78f, 0.26f), 3);
        }

        private TextMeshPro CreateCalibrationAxisLabel(string text, Color color)
        {
            var obj = new GameObject(text) { layer = gameObject.layer };
            obj.transform.SetParent(m_CalibrationOrigin.transform, false);
            var label = obj.AddComponent<TextMeshPro>();
            label.text = text;
            label.color = color;
            label.fontSize = 1.8f;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            if (m_CalibrationLabelMaterial == null)
            {
                var overlay = Resources.Load<Material>("Brushes/Basic/Transition/TransitionOverlayText");
                m_CalibrationLabelMaterial = new Material(label.fontSharedMaterial) { shader = overlay.shader };
                m_CalibrationLabelMaterial.renderQueue = (int)RenderQueue.Overlay + 1;
                m_CalibrationLabelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
                m_CalibrationLabelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.14f);
            }
            label.fontSharedMaterial = m_CalibrationLabelMaterial;
            label.renderer.shadowCastingMode = ShadowCastingMode.Off;
            label.renderer.receiveShadows = false;
            label.renderer.allowOcclusionWhenDynamic = false;
            return label;
        }

        private LineRenderer CreateCalibrationLine(string label, Color color, int points)
        {
            var obj = new GameObject(label) { layer = gameObject.layer };
            obj.transform.SetParent(m_CalibrationOrigin.transform, false);
            var line = obj.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = points;
            line.widthMultiplier = kCalibrationAxisWidth;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.allowOcclusionWhenDynamic = false;
            line.sharedMaterial = m_CalibrationOriginMaterial;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", color);
            line.SetPropertyBlock(properties);
            return line;
        }

        internal static bool TryGetCalibrationArrowDirection(Vector3 localOrigin, out Vector2 direction)
        {
            if (localOrigin.z > 0.20f * App.METERS_TO_UNITS &&
                Mathf.Abs(localOrigin.x) <= localOrigin.z * 0.49f &&
                Mathf.Abs(localOrigin.y) <= localOrigin.z * 0.40f)
            {
                direction = default;
                return false;
            }

            // When the target is behind, turn around before trying to look up or down.
            if (localOrigin.z < 0f && -localOrigin.z >= Mathf.Abs(localOrigin.y))
            {
                direction = localOrigin.x > 0f ? Vector2.right : Vector2.left;
                return true;
            }

            direction = new Vector2(localOrigin.x, localOrigin.y);
            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.left;
            return true;
        }

        private void UpdateCalibrationLocator(Vector3 origin)
        {
            var head = ViewpointScript.Head;
            if (head == null)
                return;

            Vector3 localOrigin = Quaternion.Inverse(head.rotation) * (origin - head.position);
            if (TryGetCalibrationArrowDirection(localOrigin, out var direction))
            {
                Vector2 across = new Vector2(-direction.y, direction.x);
                Vector2 tip = direction * (0.36f * kLocatorDepth);
                Vector2 basePoint = tip - direction * (0.095f * kLocatorDepth);
                m_CalibrationLocator.loop = false;
                m_CalibrationLocator.positionCount = 3;
                m_CalibrationLocator.widthMultiplier = 2f * kCalibrationAxisWidth;
                SetLocatorPoint(0, basePoint + across * (0.050f * kLocatorDepth), kLocatorDepth);
                SetLocatorPoint(1, tip, kLocatorDepth);
                SetLocatorPoint(2, basePoint - across * (0.050f * kLocatorDepth), kLocatorDepth);
                return;
            }

            // A halo at the true origin keeps the axes findable even across a large scene.
            float radius = Mathf.Max(0.085f * App.METERS_TO_UNITS, localOrigin.z * 0.027f);
            m_CalibrationLocator.loop = true;
            m_CalibrationLocator.positionCount = kLocatorRingSegments;
            m_CalibrationLocator.widthMultiplier = Mathf.Max(kCalibrationAxisWidth, radius * 0.09f);
            for (int i = 0; i < kLocatorRingSegments; ++i)
            {
                float angle = 2f * Mathf.PI * i / kLocatorRingSegments;
                var offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                SetLocatorPoint(i, (Vector2)localOrigin + offset, localOrigin.z);
            }

            void SetLocatorPoint(int index, Vector2 point, float depth) =>
                m_CalibrationLocator.SetPosition(index, head.position + head.rotation * new Vector3(point.x, point.y, depth));
        }
    }
}
