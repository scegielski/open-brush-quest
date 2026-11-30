// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private Mesh m_LocatorMesh;
        private Material m_LocatorMaterial;
        private Material m_SwitchArrowMaterial;
        private MeshRenderer m_Locator;
        private MeshRenderer m_PushDirectionArrow;

        private void CreateSkaterLocator(Transform head)
        {
            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            if (shader == null)
                return;
            var arrow = new GameObject("Offscreen skater arrow") { layer = gameObject.layer };
            arrow.transform.SetParent(head, false);
            m_LocatorMesh = new Mesh { name = "Skater direction arrow" };
            m_LocatorMesh.vertices = new[]
            {
                new Vector3(-0.46f, -0.15f), new Vector3(0.03f, -0.15f),
                new Vector3(0.03f, 0.15f), new Vector3(-0.46f, 0.15f),
                new Vector3(0.01f, -0.33f), new Vector3(0.52f, 0f), new Vector3(0.01f, 0.33f)
            };
            m_LocatorMesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6 };
            arrow.AddComponent<MeshFilter>().sharedMesh = m_LocatorMesh;
            m_Locator = arrow.AddComponent<MeshRenderer>();
            m_Locator.shadowCastingMode = ShadowCastingMode.Off;
            m_Locator.receiveShadows = false;
            m_Locator.allowOcclusionWhenDynamic = false;
            m_LocatorMaterial = new Material(shader) { color = new Color(1f, 0.78f, 0.20f) };
            m_LocatorMaterial.SetFloat("_Dashed", 0f);
            m_Locator.sharedMaterial = m_LocatorMaterial;
            m_Locator.enabled = false;
        }

        internal static Vector2 SkaterArrowDirection(Vector3 headSpace)
        {
            if (headSpace.z < 0f)
                return Vector2.right * (headSpace.x < 0f ? -1f : 1f);
            Vector2 direction = new Vector2(headSpace.x, headSpace.y).normalized;
            return direction == Vector2.zero ? Vector2.down : direction;
        }

        private static bool InViewport(Vector3 point) =>
            point.z > 0f && point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f;

        private void UpdateSkaterLocator()
        {
            if (m_Locator == null)
                return;
            Camera camera = App.VrSdk.GetVrCamera();
            Transform head = m_Locator.transform.parent;
            Vector3 center = m_Model.position + Vector3.up * (0.62f * RideMeter);
            Vector3 local = head.InverseTransformPoint(center);
            bool visible = local.z > 0f && (camera.stereoEnabled
                ? InViewport(camera.WorldToViewportPoint(center, Camera.MonoOrStereoscopicEye.Left)) ||
                  InViewport(camera.WorldToViewportPoint(center, Camera.MonoOrStereoscopicEye.Right))
                : InViewport(camera.WorldToViewportPoint(center)));
            m_Locator.enabled = !visible && !m_GrabHand.HasValue;
            if (!m_Locator.enabled)
                return;

            Vector2 direction = SkaterArrowDirection(local);
            float edge = 1f / Mathf.Max(Mathf.Abs(direction.x) / 0.57f, Mathf.Abs(direction.y) / 0.40f);
            float headScale = head.lossyScale.x;
            m_Locator.transform.localPosition = new Vector3(direction.x * edge, direction.y * edge, 0.95f) *
                (kMeter / headScale);
            m_Locator.transform.localScale = Vector3.one * (0.11f * kMeter / headScale);
            m_Locator.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
        }

        private void CreatePushDirectionArrow()
        {
            if (m_LocatorMesh == null)
                return;

            var arrow = new GameObject("Standstill push direction") { layer = gameObject.layer };
            arrow.transform.SetParent(m_Model, false);
            arrow.transform.localScale = Vector3.one * 0.21f;
            arrow.AddComponent<MeshFilter>().sharedMesh = m_LocatorMesh;
            m_SwitchArrowMaterial = new Material(m_LocatorMaterial) { color = new Color(0.25f, 1f, 0.38f) };
            m_PushDirectionArrow = arrow.AddComponent<MeshRenderer>();
            m_PushDirectionArrow.sharedMaterial = m_LocatorMaterial;
            m_PushDirectionArrow.shadowCastingMode = ShadowCastingMode.Off;
            m_PushDirectionArrow.receiveShadows = false;
            m_PushDirectionArrow.enabled = false;
        }

        private void UpdatePushDirectionArrow()
        {
            if (m_PushDirectionArrow == null)
                return;

            bool fakie = m_PushTime > 0f ? m_PushSwitch : m_RidingFakie;
            m_PushDirectionArrow.enabled = m_RideSupport != null && !m_GrabHand.HasValue && !m_ShowXRayOverlay &&
                !m_Locator.enabled && !m_Sliding && m_GrindRail == null &&
                (fakie || m_Body.linearVelocity.sqrMagnitude < Mathf.Pow(kPushSteerAtRest * RideMeter, 2f));
            if (!m_PushDirectionArrow.enabled)
                return;

            m_PushDirectionArrow.sharedMaterial = fakie ? m_SwitchArrowMaterial : m_LocatorMaterial;
            float direction = fakie ? -1f : 1f;
            m_PushDirectionArrow.transform.SetLocalPositionAndRotation(new Vector3(0f, 0.053f, 0.245f * direction),
                Quaternion.LookRotation(Vector3.up, Vector3.right * direction));
        }


        private void ReleaseSkaterLocator()
        {
            if (m_PushDirectionArrow != null)
            {
                m_PushDirectionArrow.enabled = false;
                Destroy(m_PushDirectionArrow.gameObject);
            }
            m_PushDirectionArrow = null;
            if (m_Locator != null)
            {
                m_Locator.enabled = false;
                Destroy(m_Locator.gameObject);
            }
            if (m_LocatorMesh != null)
                Destroy(m_LocatorMesh);
            if (m_LocatorMaterial != null)
                Destroy(m_LocatorMaterial);
            if (m_SwitchArrowMaterial != null)
                Destroy(m_SwitchArrowMaterial);
            m_Locator = null;
        }
    }
}
