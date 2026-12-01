// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kStallDuration = 0.44f;
        private const float kRockDuration = 0.66f;
        private float m_StallTime;
        private float m_StallDuration;
        private bool m_Rocking;
        private Vector3 m_StallLip;
        private Vector3 m_StallInward;
        private Vector3 m_StallNormal;
        private Collider m_StallSurface;
        private Quaternion m_StallStart;

        private void BeginCopingStall(CopingMove move, Vector3 lip, Vector3 tangent, Vector3 inward, Collider surface)
        {
            m_Rocking = move == CopingMove.RockAndRoll;
            m_StallTime = 0.001f;
            m_StallDuration = m_Rocking ? kRockDuration : kStallDuration;
            m_StallLip = lip;
            m_StallInward = inward;
            m_StallSurface = surface;
            m_StallNormal = FindDropInNormal(surface, lip, inward);
            Vector3 facing = m_Rocking ? -inward : Vector3.ProjectOnPlane(tangent, Vector3.up).normalized;
            if (!m_Rocking && Vector3.Dot(facing, m_Body.linearVelocity) < 0f)
                facing = -facing;
            m_StallStart = Quaternion.LookRotation(facing);
            m_Body.linearVelocity = Vector3.zero;
            m_Body.isKinematic = true;
            m_PushTime = m_RollingSpeed = 0f;
            m_RampApproachTime = m_KickTurnReady = 0f;
            PlayRideSound(m_Rocking ? m_BoardSlideAudio?.clip : m_TailScrape, 0.56f);
        }

        private float StallProgress => Mathf.Clamp01(RenderElapsed(m_StallTime) / m_StallDuration);

        private Quaternion StallRotation()
        {
            float progress = StallProgress;
            float pivot = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(m_Rocking ? 0.48f : 0.52f, 1f, progress));
            var downhill = RampAirRotation(m_StallInward, m_StallNormal, 0f);
            if (!m_Rocking)
                return Quaternion.Slerp(m_StallStart, downhill, pivot);

            float nose = -12f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(progress / 0.6f));
            var spin = Quaternion.AngleAxis(180f * pivot, Vector3.up);
            var turning = spin * m_StallStart * Quaternion.Euler(nose, 0f, 0f);
            return Quaternion.Slerp(turning, downhill, pivot * pivot);
        }

        private void AdvanceCopingStall(float dt)
        {
            m_StallTime += dt;
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, StallProgress));
            Vector3 anchor = m_StallLip + (m_StallInward * (0.27f * settle) + Vector3.up * 0.09f) * RideMeter;
            m_Body.MovePosition(anchor);
            if (m_StallTime < m_StallDuration)
                return;

            Vector3 probe = anchor + Vector3.up * (0.28f * RideMeter);
            if (m_StallSurface != null &&
                m_StallSurface.Raycast(new Ray(probe, Vector3.down), out var hit, 0.85f * RideMeter) &&
                Vector3.Dot(hit.normal, m_StallInward) > 0.12f)
            {
                anchor.y = hit.point.y + WheelRadius / Mathf.Max(0.4f, hit.normal.y);
                m_StallNormal = hit.normal;
            }
            m_Body.isKinematic = false;
            m_Body.position = anchor;
            m_Heading = m_StallInward;
            m_Body.linearVelocity = Vector3.ProjectOnPlane(m_Heading, m_StallNormal).normalized * (1.8f * RideMeter);
            ClearCopingStall();
            m_GrindCooldown = m_AirCooldown = 0.40f;
            m_LandingCrouch = 0.22f;
            PlayRideSound(m_OllieLand, 0.35f);
        }

        private void ClearCopingStall()
        {
            m_StallTime = 0f;
            m_StallSurface = null;
        }
    }
}
