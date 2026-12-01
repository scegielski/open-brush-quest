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
        private static readonly Vector3 kRearTruckContact = new(0f, -kTruckGrindHeight, -kTruckAxleOffset);
        private readonly Transform[] m_BoardTrucks = new Transform[2];
        private readonly List<(Transform Wheel, Quaternion RestRotation)> m_BoardWheels = new();
        private Material m_BoardMaterial;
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
                    var wheel = Shape("Wheel", PrimitiveType.Cylinder, new Vector3(side * 0.095f, kWheelAxleHeight, axle),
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

        private static Vector3 TruckAxlePosition(int index) =>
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
