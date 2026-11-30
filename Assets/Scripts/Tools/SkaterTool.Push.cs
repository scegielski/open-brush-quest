// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kPushDuration = 0.56f;
        private const float kPlantStart = 0.43f;
        private const float kPlantEnd = 0.68f;
        private static readonly Vector3 kFrontFoot = new(0f, 0.105f - kDeckVisualHeightShift, 0.22f);
        private static readonly Vector3 kBackFoot = new(0f, 0.105f - kDeckVisualHeightShift, -0.22f);
        private bool m_PushFakie;
        private Vector3 m_PushTravelHeading;
        private bool m_RidingFakie;
        private float m_FakiePose;

        internal static Vector3 PushTravelDirection(Vector3 forward, Vector3 travel) =>
            travel.sqrMagnitude > 0.01f ? travel.normalized : forward;

        private void AdvancePush(bool activeInput, Vector3 forward, Vector3 travel, float dt)
        {
            if (activeInput && (m_RequestedPush || m_RightPushHeld) && m_PushTime <= 0f && travel.magnitude < 13f * RideMeter)
            {
                m_PushFakie = RidingFakie(travel, forward, RideMeter, m_RidingFakie);
                m_PushTime = kPushDuration;
            }
            if (m_PushTime <= 0f)
                return;
            m_PushTravelHeading = PushTravelDirection(m_PushFakie ? -forward : forward, travel);

            float before = 1f - m_PushTime / kPushDuration;
            m_PushTime = Mathf.Max(0f, m_PushTime - dt);
            float after = 1f - m_PushTime / kPushDuration;
            float thrust = Mathf.InverseLerp(kPlantStart, kPlantEnd, after) -
                Mathf.InverseLerp(kPlantStart, kPlantEnd, before);
            float speed = Mathf.Min(thrust * 1.4f * RideMeter, Mathf.Max(0f, 13f * RideMeter - travel.magnitude));
            if (speed > 0f)
                m_Body.AddForce(m_PushTravelHeading * speed,
                    ForceMode.VelocityChange);
        }

        internal static Vector3 PushFootPosition(float progress, bool fakie, Vector3 travelInBoard = default,
            Vector3 hipsInBoard = default)
        {
            Vector3 onBoard = fakie ? kFrontFoot : kBackFoot;
            Vector3 forward = PushPoseDirection(fakie, travelInBoard);
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            Vector3 legSide = fakie ? Vector3.left : Vector3.right;
            if (Vector3.Dot(side, legSide) < 0f)
                side = -side;

            // Use the rider's hips as the stride origin and the board only for returning the shoe.
            Vector3 hips = Vector3.ProjectOnPlane(hipsInBoard, Vector3.up);
            var lift = onBoard + Vector3.up * 0.23f + side * 0.09f;
            var raised = hips + side * 0.19f + Vector3.up * 0.245f + forward * 0.33f;
            var plant = hips + side * 0.19f - Vector3.up * 0.062f + forward * 0.39f;
            var followThrough = hips + side * 0.19f - Vector3.up * 0.062f + forward * 0.28f;
            var lifted = hips + side * 0.19f + Vector3.up * 0.23f + forward * 0.28f;
            var overBoard = onBoard + Vector3.up * 0.18f;
            if (progress < 0.08f)
                return Vector3.Lerp(onBoard, lift, Mathf.SmoothStep(0f, 1f, progress / 0.08f));
            if (progress < 0.22f)
                return Vector3.Lerp(lift, raised, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.22f, progress)));
            if (progress < kPlantStart)
                return Vector3.Lerp(raised, plant, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.22f, kPlantStart, progress)));
            if (progress < kPlantEnd)
                return Vector3.Lerp(plant, followThrough, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.49f, kPlantEnd, progress)));
            if (progress < 0.78f)
                return Vector3.Lerp(followThrough, lifted, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantEnd, 0.78f, progress)));
            if (progress < 0.92f)
                return Vector3.Lerp(lifted, overBoard, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.78f, 0.92f, progress)));
            return Vector3.Lerp(overBoard, onBoard, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.92f, 1f, progress)));
        }

        internal static Vector3 PushPoseDirection(bool fakie, Vector3 travelInBoard)
        {
            Vector3 forward = fakie ? Vector3.back : Vector3.forward;
            Vector3 travel = Vector3.ProjectOnPlane(travelInBoard, Vector3.up).normalized;
            return travel == Vector3.zero ? forward : travel;
        }

        internal static float PushFootAlignment(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, kPlantStart, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kPlantEnd, 1f, progress)));
    }
}
