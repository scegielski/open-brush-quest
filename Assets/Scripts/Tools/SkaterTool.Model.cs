// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kTruckAxleOffset = 0.222f;
        private const float kWheelAxleHeight = -0.063f;
        private const float kTruckGrindHeight = 0.076f;
        private const float kBoardSlideContactHeight = -0.0085f;
        private const float kDeckVisualHeightShift = 0.069f;
        private const float kBoardWheelRadius = 0.027f;
        private const float kBoardWheelOffset = 0.095f;
        private static readonly Vector3 kRearTruckContact = new(0f, -kTruckGrindHeight, -kTruckAxleOffset);
        private readonly Transform[] m_BoardTrucks = new Transform[2];
        private readonly List<(Transform Wheel, Quaternion RestRotation)> m_BoardWheels = new();
        private Material m_BoardMaterial;
        private Dictionary<Material, Material> m_StartPreviewMaterials;
        private Transform m_BoardVisuals;
        private float m_WheelAngle;

        internal static GameObject LoadSkateboardModel() => Resources.Load<GameObject>("SkaterAvatar/Skateboard");

        private void CreateSkateboard(Color grip)
        {
            m_BoardVisuals = new GameObject("Skateboard").transform;
            m_BoardVisuals.SetParent(m_Model, false);
            for (int i = 0; i < m_BoardTrucks.Length; ++i)
            {
                var truck = new GameObject(i == 0 ? "Tail truck" : "Nose truck").transform;
                truck.SetParent(m_BoardVisuals, false);
                truck.localPosition = TruckAxlePosition(i);
                m_BoardTrucks[i] = truck;
            }

            var model = LoadSkateboardModel();
            var shader = Resources.Load<Shader>("SkaterAvatar/PunkSkaterSurface");
            if (model == null || shader == null)
            {
                Shape("Deck", PrimitiveType.Cube, Vector3.zero, new Vector3(0.21f, 0.014f, 0.81f), grip)
                    .SetParent(m_BoardVisuals, false);
                foreach (float axle in new[] { -kTruckAxleOffset, kTruckAxleOffset })
                foreach (float side in new[] { -1f, 1f })
                {
                    var wheel = Shape("Wheel", PrimitiveType.Cylinder, new Vector3(side * kBoardWheelOffset, kWheelAxleHeight, axle),
                        new Vector3(2f * kBoardWheelRadius, 0.0155f, 2f * kBoardWheelRadius), Color.white);
                    wheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    AttachWheel(wheel);
                }
                return;
            }

            var board = Instantiate(model, m_BoardVisuals, false);
            board.name = "Deck geometry";
            var parts = board.GetComponentsInChildren<Transform>();
            var nose = Array.Find(parts, part => part.name.EndsWith("Nose_Reference", StringComparison.Ordinal));
            if (nose != null)
            {
                Vector3 forward = Vector3.ProjectOnPlane(
                    m_Model.InverseTransformVector(nose.position - board.transform.position), Vector3.up);
                if (forward.sqrMagnitude > 0.000001f)
                {
                    float yaw = Vector3.SignedAngle(forward, Vector3.forward, Vector3.up);
                    board.transform.localRotation = Quaternion.AngleAxis(yaw, Vector3.up) * board.transform.localRotation;
                    board.transform.localScale *= 0.38f / forward.magnitude;
                }
            }

            m_BoardMaterial = new Material(shader) { name = "Skateboard colors" };
            m_BoardMaterial.SetFloat("_VertexColors", 1f);
            foreach (var renderer in board.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.sharedMaterial = m_BoardMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
                if (renderer.name.StartsWith("Wheel_", StringComparison.Ordinal))
                    AttachWheel(renderer.transform);
                else if (renderer.name.StartsWith("Truck_", StringComparison.Ordinal))
                    renderer.transform.SetParent(m_BoardTrucks[renderer.name == "Truck_Nose" ? 1 : 0], true);
            }
        }

        internal static Vector3 TruckAxlePosition(int index) =>
            new(0f, kWheelAxleHeight, index == 0 ? -kTruckAxleOffset : kTruckAxleOffset);

        private void AttachWheel(Transform wheel)
        {
            int axle = m_Model.InverseTransformPoint(wheel.position).z >= 0f ? 1 : 0;
            wheel.SetParent(m_BoardTrucks[axle], true);
            m_BoardWheels.Add((wheel, wheel.localRotation));
        }

        internal static Quaternion TruckRotation(float deckBank, bool nose)
        {
            float steering = Mathf.Clamp(-deckBank * 0.57f, -16f, 16f) * (nose ? 1f : -1f);
            return Quaternion.AngleAxis(-deckBank, Vector3.forward) * Quaternion.AngleAxis(steering, Vector3.up);
        }

        private void UpdateSkateboardTrucks(float deckBank)
        {
            Quaternion unbank = Quaternion.AngleAxis(-deckBank, Vector3.forward);
            for (int i = 0; i < m_BoardTrucks.Length; ++i)
                m_BoardTrucks[i].SetLocalPositionAndRotation(unbank * TruckAxlePosition(i), TruckRotation(deckBank, i == 1));

            if (!m_EditingAnimation && !m_GrabHand.HasValue && (m_RollingSpeed > 0f || m_SlideSpeed > 0f))
            {
                float speedMeters = Vector3.Dot(m_Body.linearVelocity, m_Model.forward) / RideMeter;
                m_WheelAngle = AdvanceWheelAngle(m_WheelAngle, speedMeters, Time.deltaTime);
            }
            Quaternion spin = Quaternion.AngleAxis(m_WheelAngle, Vector3.right);
            foreach (var wheel in m_BoardWheels)
                wheel.Wheel.localRotation = spin * wheel.RestRotation;
        }

        internal static float AdvanceWheelAngle(float angle, float speedMeters, float dt) =>
            Mathf.Repeat(angle + speedMeters * dt * Mathf.Rad2Deg / kBoardWheelRadius, 360f);

        internal static SkaterTool CreateStartPreview(Transform parent)
        {
            // Keep the rig builder inactive so the preview never runs the skating tool.
            var owner = new GameObject("Skater start rig");
            owner.SetActive(false);
            owner.transform.SetParent(parent, false);
            var preview = owner.AddComponent<SkaterTool>();
            preview.BuildSkaterModel(parent, placementPreview: true);
            preview.m_Model.name = "Skater start";
            preview.ConfigureStartPreviewGraphics(parent.gameObject.layer);
            preview.m_Model.gameObject.SetActive(false);
            return preview;
        }

        internal void SetStartPreviewParent(Transform parent)
        {
            if (m_Model.parent != parent)
                m_Model.SetParent(parent, worldPositionStays: true);
        }

        internal const float SkaterStartRideHeight = 0.10f;

        internal static TrTransform SkaterStartBoardPose(TrTransform surface, float meter)
        {
            surface.translation += surface.rotation * Vector3.up * (SkaterStartRideHeight * meter);
            return surface;
        }

        internal void ShowStartPreview(TrTransform? pose, float sceneScale, bool dropIn = false)
        {
            if (pose is not TrTransform placement)
            {
                m_Model.gameObject.SetActive(false);
                return;
            }

            m_SceneScale = sceneScale;
            placement = dropIn ? DropInPerchPose(placement, RideMeter) : SkaterStartBoardPose(placement, RideMeter);
            m_Model.SetPositionAndRotation(placement.translation, placement.rotation);
            m_Model.localScale = Vector3.one * (RideMeter / m_Model.parent.lossyScale.x);
            m_Model.gameObject.SetActive(true);
        }

        private void ConfigureStartPreviewGraphics(int layer)
        {
            var shader = Resources.Load<Shader>("SkaterAvatar/SkaterPlacementPreview");
            m_StartPreviewMaterials = new Dictionary<Material, Material>();
            foreach (var renderer in m_Model.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled)
                    continue;

                renderer.gameObject.layer = layer;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.allowOcclusionWhenDynamic = false;
                if (renderer is SkinnedMeshRenderer skin)
                    skin.updateWhenOffscreen = true;
                if (shader == null)
                    continue;

                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; ++i)
                {
                    var source = materials[i];
                    if (source == null)
                        continue;

                    if (!m_StartPreviewMaterials.TryGetValue(source, out var xray))
                    {
                        xray = new Material(shader) { name = "Skater placement X-ray" };
                        if (source.HasProperty("_Cutoff") && source.GetFloat("_Cutoff") > 0f &&
                            source.HasProperty("_MainTex"))
                        {
                            xray.SetFloat("_Cutoff", source.GetFloat("_Cutoff"));
                            xray.SetTexture("_MainTex", source.GetTexture("_MainTex"));
                            xray.SetTextureOffset("_MainTex", source.GetTextureOffset("_MainTex"));
                            xray.SetTextureScale("_MainTex", source.GetTextureScale("_MainTex"));
                        }
                        m_StartPreviewMaterials.Add(source, xray);
                    }
                    materials[i] = xray;
                }
                renderer.sharedMaterials = materials;
            }
        }

        internal void DestroyStartPreview()
        {
            if (m_Model != null)
            {
                m_Model.gameObject.SetActive(false);
                Destroy(m_Model.gameObject);
            }
            if (m_StartPreviewMaterials != null)
            {
                foreach (var material in m_StartPreviewMaterials.Values)
                    Destroy(material);
                m_StartPreviewMaterials.Clear();
            }
            ReleaseSkaterModel();
            Destroy(gameObject);
        }

        private void ReleaseSkaterModel()
        {
            ReleasePunkAvatar();
            m_AirRamps.Clear();
            m_BoardWheels.Clear();
            m_WheelAngle = 0f;
            if (m_BoardMaterial != null)
                Destroy(m_BoardMaterial);
        }
    }
}
