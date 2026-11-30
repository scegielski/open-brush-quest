// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;
using UnityEngine.XR;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private Vector3 m_DesiredTravel;
        private float m_SteeringStrength;
        private bool m_SlideHeld;
        private bool m_Sliding;
        private float m_SlidePose;
        private float m_SlideSpeed;
        private float m_SlideSign = 1f;
        private Vector2 m_GrindStick;
        private Vector3 m_GrindStickWorld;
        private Vector2 m_SlashControl;

        internal static Vector3 ViewRelativeTravel(Vector2 stick, Quaternion view)
        {
            Vector3 right = Vector3.ProjectOnPlane(view * Vector3.right, Vector3.up).normalized;
            Vector3 forward = Vector3.ProjectOnPlane(view * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f)
                forward = Vector3.Cross(right, Vector3.up);
            forward.Normalize();
            right = Vector3.Cross(Vector3.up, forward);
            return (forward * stick.y + right * stick.x).normalized;
        }

        private float SteeringAngle(Vector3 travelHeading) =>
            Vector3.SignedAngle(travelHeading, m_DesiredTravel, Vector3.up);

        internal static float RollingBoardBank(float lean, float speedMeters, bool fakie) =>
            (fakie ? 1f : -1f) * lean * Mathf.Lerp(0f, 23f, Mathf.InverseLerp(0.25f, 4.2f, speedMeters));

        private void ReadSteering()
        {
            Vector2 stick = ReadStick(XRNode.LeftHand, LeftController);
            m_GrindStick = Vector2.ClampMagnitude(ReadStick(XRNode.RightHand, RightController), 1f);
            Quaternion view = ViewpointScript.Head.rotation;
            m_GrindStickWorld = ViewRelativeTravel(m_GrindStick, view) * m_GrindStick.magnitude;
            m_SteeringStrength = StickAxis(stick.magnitude);
            m_DesiredTravel = m_SteeringStrength > 0f
                ? ViewRelativeTravel(stick, view)
                : Vector3.zero;
            RefreshSteering(m_RidingFakie ? -m_Heading : m_Heading);
        }

        private void RefreshSteering(Vector3 travelHeading)
        {
            m_Steering = Mathf.Clamp(SteeringAngle(travelHeading) / 48f, -1f, 1f) * m_SteeringStrength;
        }

        private bool ApplyPowerslide(Vector3 normal, Vector3 velocity, bool wasSliding, float dt)
        {
            Vector3 travel = Vector3.ProjectOnPlane(velocity, normal);
            float speed = travel.magnitude / RideMeter;
            if (!m_SlideHeld)
                return false;

            m_Sliding = true;
            m_PushTime = 0f;
            if (speed > 0.09f)
            {
                m_Heading = Vector3.ProjectOnPlane(travel, Vector3.up).normalized * (m_RidingFakie ? -1f : 1f);
                if (!wasSliding)
                    m_SlideSign = m_Steering < -0.08f ? -1f : 1f;
            }
            m_SlideSpeed = Mathf.MoveTowards(speed, 0f, (1.20f + 0.64f * speed) * dt);
            if (m_SlideSpeed <= 0.025f)
                m_SlideSpeed = 0f;
            m_Body.AddForce(-Vector3.ProjectOnPlane(Physics.gravity * RideMeter, normal), ForceMode.Acceleration);
            m_Body.AddForce(travel.normalized * ((m_SlideSpeed - speed) * RideMeter), ForceMode.VelocityChange);
            return true;
        }
    }
}
