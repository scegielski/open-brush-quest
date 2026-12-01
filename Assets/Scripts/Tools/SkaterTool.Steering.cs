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
        private const float kSlideTurnSeconds = 0.34f;
        private const float kSlideTurnSweep = 65f;
        private Vector2 m_SlideStick;
        private Vector2 m_PreviousSlideStick;
        private float m_SlideStickSweep;
        private bool m_SlideTurning;
        private bool m_SlideTurnUsed;
        private float m_SlideTurnTime;
        private float m_SlideTurnFrom;
        private float m_SlideTurnTo;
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

        internal static float BoardLocalLean(float lean, bool fakie) => fakie ? -lean : lean;

        internal static float RollingTurnDemand(float steeringAngle, float stickStrength) =>
            Mathf.Clamp(steeringAngle / 24f, -1f, 1f) * stickStrength;

        internal static float RollingBoardBank(float turn, float speedMeters, bool fakie) =>
            -BoardLocalLean(turn, fakie) * 32f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.56f, speedMeters));

        internal static float UpdateRollingBoardBank(float current, float target, float dt)
        {
            // Hold the carve through the last part of a turn, but respond quickly when it reverses.
            float rate = Mathf.Abs(target) < Mathf.Abs(current) && current * target >= 0f ? 4.2f : 16f;
            return Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));
        }

        private void ReadSteering()
        {
            Vector2 stick = ReadStick(XRNode.LeftHand, LeftController);
            m_SlideStick = stick;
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

        internal static float SlideStickSweep(Vector2 previous, Vector2 current, float accumulated)
        {
            if (previous.sqrMagnitude < 0.25f || current.sqrMagnitude < 0.25f)
                return 0f;

            float delta = -Vector2.SignedAngle(previous, current);
            return Mathf.Abs(delta) > 135f ? 0f : accumulated + delta;
        }

        private float SlideYaw => m_SlideTurning
            ? Mathf.SmoothStep(m_SlideTurnFrom, m_SlideTurnTo, m_SlideTurnTime / kSlideTurnSeconds)
            : m_SlideTurnUsed ? 0f : 74f * m_SlidePose * m_SlideSign;

        private void ResetSlideTurn()
        {
            if (m_SlideTurnUsed)
                m_SlidePose = 0f;
            m_PreviousSlideStick = Vector2.zero;
            m_SlideStickSweep = 0f;
            m_SlideTurning = m_SlideTurnUsed = false;
        }

        private bool ApplyPowerslide(Vector3 normal, Vector3 velocity, bool wasSliding, float dt)
        {
            if (!m_SlideHeld && !m_SlideTurning)
                return false;

            Vector3 travel = Vector3.ProjectOnPlane(velocity, normal);
            float speed = travel.magnitude / RideMeter;
            m_Sliding = true;
            m_PushTime = 0f;
            if (!m_SlideTurning && speed > 0.09f)
            {
                m_Heading = Vector3.ProjectOnPlane(travel, Vector3.up).normalized * (m_RidingFakie ? -1f : 1f);
                if (!wasSliding)
                    m_SlideSign = m_Steering < -0.08f ? -1f : 1f;
            }
            if (!wasSliding)
                m_PreviousSlideStick = Vector2.zero;
            if (m_SlideHeld && !m_SlideTurnUsed)
            {
                m_SlideStickSweep = SlideStickSweep(m_PreviousSlideStick, m_SlideStick, m_SlideStickSweep);
                m_PreviousSlideStick = m_SlideStick;
                if (speed >= 0.55f && Mathf.Abs(m_SlideStickSweep) >= kSlideTurnSweep)
                {
                    m_SlideTurnFrom = SlideYaw;
                    m_SlideTurnTo = 180f * Mathf.Sign(m_SlideStickSweep);
                    m_SlideTurnTime = 0f;
                    m_SlideTurning = m_SlideTurnUsed = true;
                }
            }

            // Save the direction of travel through the rotation. The board swaps ends as
            // the trick lands, so neither the stick nor the spin reverses linear momentum.
            bool turning = m_SlideTurning;
            if (turning)
            {
                m_SlideTurnTime += dt;
                if (m_SlideTurnTime >= kSlideTurnSeconds)
                {
                    m_Heading = -m_Heading;
                    m_RidingFakie = !m_RidingFakie;
                    m_SlideTurning = false;
                    m_SlidePose = 0f;
                }
            }

            float braking = turning ? 0.68f + 0.25f * speed : 1.20f + 0.64f * speed;
            m_SlideSpeed = Mathf.MoveTowards(speed, 0f, braking * dt);
            if (m_SlideSpeed <= 0.025f)
                m_SlideSpeed = 0f;
            m_Body.AddForce(-Vector3.ProjectOnPlane(Physics.gravity * RideMeter, normal), ForceMode.Acceleration);
            m_Body.AddForce(travel.normalized * ((m_SlideSpeed - speed) * RideMeter), ForceMode.VelocityChange);
            return true;
        }
    }
}
