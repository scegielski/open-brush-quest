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
        private readonly List<(Transform Wheel, Quaternion RestRotation)> m_BoardWheels = new();
        private Material m_BoardMaterial;
        private float m_WheelAngle;

        internal static GameObject LoadSkateboardModel() => Resources.Load<GameObject>("SkaterAvatar/Skateboard");

        private void CreateSkateboard(Color grip)
        {
            var model = LoadSkateboardModel();
            var shader = Resources.Load<Shader>("SkaterAvatar/PunkSkaterSurface");
            if (model == null || shader == null)
            {
                Shape("Deck", PrimitiveType.Cube, Vector3.zero, new Vector3(0.21f, 0.014f, 0.81f), grip);
                foreach (float axle in new[] { -kTruckAxleOffset, kTruckAxleOffset })
                foreach (float side in new[] { -1f, 1f })
                {
                    var wheel = Shape("Wheel", PrimitiveType.Cylinder, new Vector3(side * 0.095f, kWheelAxleHeight, axle),
                        new Vector3(2f * kBoardWheelRadius, 0.0155f, 2f * kBoardWheelRadius), Color.white);
                    wheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    m_BoardWheels.Add((wheel, wheel.localRotation));
                }
                return;
            }

            var board = Instantiate(model, m_Model, false);
            board.name = "Skateboard";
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
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (renderer.name.StartsWith("Wheel_", StringComparison.Ordinal))
                    m_BoardWheels.Add((renderer.transform, Quaternion.Inverse(m_Model.rotation) * renderer.transform.rotation));
            }
        }

        private void UpdateWheelSpin()
        {
            if (m_GrabHand.HasValue || m_RollingSpeed <= 0f && m_SlideSpeed <= 0f)
                return;

            float speedMeters = Vector3.Dot(m_Body.linearVelocity, m_Model.forward) / RideMeter;
            m_WheelAngle = AdvanceWheelAngle(m_WheelAngle, speedMeters, Time.deltaTime);
            Quaternion wheelRotation = m_Model.rotation * Quaternion.AngleAxis(m_WheelAngle, Vector3.right);
            foreach (var wheel in m_BoardWheels)
                wheel.Wheel.rotation = wheelRotation * wheel.RestRotation;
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
