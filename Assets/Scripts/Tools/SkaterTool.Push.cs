// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kPushStepSeconds = 0.18f;
        private const float kPushRecoverySeconds = 0.18f;
        private const float kPlantStart = 0.40f;
        private const float kPlantEnd = 0.68f;
        private const float kPushPlantHeight = -0.064f;
        private const float kPushPlantAhead = 0.30f;
        private const float kPushPlantWidth = 0.175f;
        private const float kPushSteerAtRest = 0.35f;
        private static readonly Vector3 kFrontFoot = new(0f, 0.105f - kDeckVisualHeightShift, 0.22f);
        private static readonly Vector3 kBackFoot = new(0f, 0.105f - kDeckVisualHeightShift, -0.22f);

        private Vector3 m_PushGroundShoe;
        private Vector3 m_PushReleaseInBoard;
        private float m_PushContactSeconds;
        private bool m_PushSwitch;
        private bool m_RidingFakie;
        private float m_FakiePose;

        private float PushCycleSeconds => kPushStepSeconds + m_PushContactSeconds + kPushRecoverySeconds;
        private bool PushStepping => m_PushTime > m_PushContactSeconds + kPushRecoverySeconds;
        private bool PushRequested => m_RequestedPush || m_RightPushHeld;

        internal static float PushContactSeconds(float speedMeters) =>
            Mathf.Clamp(0.43f / (speedMeters + 1.05f), 0.04f, 0.22f);

        internal static float PushPhase(float elapsed, float contactSeconds)
        {
            if (elapsed < kPushStepSeconds)
                return kPlantStart * Mathf.Clamp01(elapsed / kPushStepSeconds);

            elapsed -= kPushStepSeconds;
            if (elapsed < contactSeconds)
                return Mathf.Lerp(kPlantStart, kPlantEnd, elapsed / contactSeconds);

            return Mathf.Lerp(kPlantEnd, 1f, (elapsed - contactSeconds) / kPushRecoverySeconds);
        }

        internal static Vector3 PushHeadingAtRest(Vector3 heading, Vector3 desiredTravel, bool fakie) =>
            desiredTravel == Vector3.zero ? heading : fakie ? -desiredTravel : desiredTravel;

        private void AdvancePush(bool activeInput, Vector3 forward, Vector3 travel, RaycastHit ground, float dt)
        {
            float speedMeters = travel.magnitude / RideMeter;
            if (activeInput && PushRequested && m_PushTime <= 0f && speedMeters < 13f)
            {
                m_PushSwitch = m_RidingFakie;
                m_PushContactSeconds = PushContactSeconds(speedMeters);
                m_PushTime = PushCycleSeconds;
            }
            if (m_PushTime <= 0f)
                return;

            float before = PushPhase(PushCycleSeconds - m_PushTime, m_PushContactSeconds);
            m_PushTime = Mathf.Max(0f, m_PushTime - dt);
            float after = PushPhase(PushCycleSeconds - m_PushTime, m_PushContactSeconds);
            Vector3 pushForward = m_PushSwitch ? -forward : forward;
            var boardRotation = Quaternion.LookRotation(forward, ground.normal);
            if (before < kPlantStart && after >= kPlantStart)
            {
                Vector3 side = boardRotation * Vector3.right;
                Vector3 sole = m_Body.position +
                    (side * kPushPlantWidth + pushForward * kPushPlantAhead) * RideMeter;
                Vector3 probe = sole + ground.normal * (0.30f * RideMeter);
                if (TryGround(probe, 0.65f * RideMeter, out var step))
                    m_PushGroundShoe = step.point + step.normal * (0.028f * RideMeter);
                else
                    m_PushGroundShoe = sole - ground.normal *
                        (Vector3.Dot(sole - ground.point, ground.normal) - 0.028f * RideMeter);
            }
            if (before < kPlantEnd && after >= kPlantEnd)
                m_PushReleaseInBoard = Quaternion.Inverse(boardRotation) *
                    (m_PushGroundShoe - m_Body.position) / RideMeter;

            float thrust = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantStart, kPlantEnd, after)) -
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantStart, kPlantEnd, before));
            float speed = Mathf.Min(thrust * 1.4f * RideMeter, Mathf.Max(0f, 13f * RideMeter - travel.magnitude));
            if (speed > 0f)
                m_Body.AddForce(pushForward * speed, ForceMode.VelocityChange);
        }

        internal static Vector3 PushFootPosition(float progress, bool switchPush, Vector3? contactOrRelease = null)
        {
            Vector3 onBoard = switchPush ? kFrontFoot : kBackFoot;
            Vector3 forward = switchPush ? Vector3.back : Vector3.forward;
            // When riding tail-first, the rider's left is the board's original right.
            Vector3 side = Vector3.right;
            var plant = side * kPushPlantWidth + Vector3.up * kPushPlantHeight + forward * kPushPlantAhead;
            var toeOff = plant - forward * 0.54f;
            if (progress < kPlantStart)
            {
                // All four points advance in travel order. The shoe clears the deck as it
                // moves forward, then reaches down beside the leading truck.
                var lift = onBoard + forward * 0.13f + Vector3.up * 0.20f + side * 0.04f;
                var reach = plant - forward * 0.11f + Vector3.up * 0.25f;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, kPlantStart, progress));
                Vector3 middle = Vector3.Lerp(lift, reach, t);
                Vector3 enter = Vector3.Lerp(Vector3.Lerp(onBoard, lift, t), middle, t);
                Vector3 exit = Vector3.Lerp(middle, Vector3.Lerp(reach, plant, t), t);
                return Vector3.Lerp(enter, exit, t);
            }
            // Steering can bring the board toward a planted shoe. Keep that shoe outside its deck edge.
            var grounded = contactOrRelease ?? Vector3.Lerp(plant, toeOff, Mathf.InverseLerp(kPlantStart, kPlantEnd, progress));
            grounded += side * Mathf.Max(0f, 0.145f - Vector3.Dot(grounded, side));
            if (progress < kPlantEnd)
                return grounded;

            var release = grounded;
            var lifted = new Vector3(0f, 0.15f, onBoard.z) + side * 0.12f;
            if (progress < 0.84f)
                return BlendPushFoot(release, lifted, kPlantEnd, 0.84f, progress);
            return BlendPushFoot(lifted, onBoard, 0.84f, 1f, progress);
        }


        private static Vector3 BlendPushFoot(Vector3 from, Vector3 to, float start, float end, float phase) =>
            Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, phase)));

        internal static float PushFootAlignment(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, kPlantStart, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantEnd, 1f, progress)));

        private static float PushHeelLift(float phase) =>
            32f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, kPlantEnd, phase)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantEnd, 0.87f, phase)));
    }
}
