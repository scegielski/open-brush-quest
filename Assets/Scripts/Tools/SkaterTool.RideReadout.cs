// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private HeadsetStatusHud m_RideReadout;
        private float m_RideReadoutNextUpdate;
        private Vector3? m_PreviousReadoutPosition;
        private string m_RideReadoutTrick;
        private string m_LastRideTrick;
        private float m_LastRideTrickUntil;
        private float m_CopingEntryUntil;
        private float m_CopingEntrySpeed;
        private float m_CopingEntryAngle;

        private void CreateRideReadout(Transform head)
        {
            m_RideReadout = new HeadsetStatusHud(head, gameObject.layer, "Skater speed and trick", Vector3.zero);
            var label = m_RideReadout.Label;
            label.richText = true;
            label.enableAutoSizing = false;
            label.fontSize = 2.6f;
            label.alignment = TextAlignmentOptions.Bottom;
            label.rectTransform.pivot = new Vector2(0.5f, 0f);
            label.rectTransform.sizeDelta = new Vector2(9f, 3f);
        }

        private void ReleaseRideReadout()
        {
            m_RideReadout?.Dispose();
            m_RideReadout = null;
            ClearRideReadoutHistory();
        }

        private void ClearRideReadoutHistory()
        {
            m_LastRideTrick = m_RideReadoutTrick = null;
            m_CopingEntryUntil = m_LastRideTrickUntil = m_RideReadoutNextUpdate = 0f;
            m_PreviousReadoutPosition = null;
        }

        private void RememberRideTrick(string trick)
        {
            m_LastRideTrick = trick;
            m_LastRideTrickUntil = Time.unscaledTime + 0.9f;
        }

        private void RecordCopingEntry(float speed, Vector3 travel, Vector3 tangent)
        {
            m_CopingEntrySpeed = speed;
            m_CopingEntryAngle = CopingApproachAngle(travel, tangent);
            m_CopingEntryUntil = Time.unscaledTime + 1.8f;
            m_RideReadoutNextUpdate = 0f;
        }

        private void UpdateRideReadout()
        {
            if (m_RideReadout?.Label == null)
                return;

            var label = m_RideReadout.Label;
            var head = label.transform.parent;
            Vector3 board = m_Model.position;
            Vector3 riderHead = m_AvatarHead != null ? m_AvatarHead.position :
                m_Chest.TransformPoint(0f, 0.76f, 0f);
            Vector3 position = riderHead + Vector3.up * (0.22f * RideMeter + 0.08f * kMeter);
            label.transform.SetPositionAndRotation(position, head.rotation);
            float scale = Mathf.Clamp(Vector3.Distance(head.position, position) / (1.6f * kMeter), 0.38f, 3f);
            label.transform.localScale = Vector3.one * (scale / head.lossyScale.x);

            float dt = Time.unscaledDeltaTime;
            float scriptedSpeed = m_PreviousReadoutPosition.HasValue && dt > 0f
                ? Vector3.Distance(board, m_PreviousReadoutPosition.Value) / dt : 0f;
            m_PreviousReadoutPosition = board;
            float now = Time.unscaledTime;
            string activeTrick = CurrentRideTrick();
            if (activeTrick != null)
                RememberRideTrick(activeTrick);
            string trick = now < m_LastRideTrickUntil ? m_LastRideTrick : null;
            if (now < m_RideReadoutNextUpdate && trick == m_RideReadoutTrick)
                return;

            m_RideReadoutNextUpdate = now + 0.08f;
            m_RideReadoutTrick = trick;
            float speed = m_GrindRail != null ? Mathf.Abs(m_GrindVelocity) : !m_Body.isKinematic
                ? ReadoutTravel().magnitude : m_GrabHand.HasValue || m_DropInReady ? 0f : scriptedSpeed;
            string status = ColorSpeed(speed / RideMeter);
            if (now < m_CopingEntryUntil)
            {
                status += "\nEntry " + ColorSpeed(m_CopingEntrySpeed);
                if (!float.IsNaN(m_CopingEntryAngle))
                    status += $"  {m_CopingEntryAngle:F1}°";
            }
            else if (TryGetLiveCopingAngle(out float angle))
                status += $"  {angle:F1}°";

            if (trick != null)
                status = $"<b>{trick}</b>\n{status}";
            m_RideReadout.UpdateStatus(status);
        }

        private Vector3 ReadoutTravel() => m_LastRideWasGrounded
            ? Vector3.ProjectOnPlane(m_Body.linearVelocity, m_RideNormal) : m_Body.linearVelocity;

        private bool TryGetLiveCopingAngle(out float angle)
        {
            angle = float.NaN;
            bool climbing = m_RampApproachTime > 0f && m_RampApproachSurface != null;
            Collider surface = climbing ? m_RampApproachSurface : m_RecentDeckTime > 0f ? m_RecentDeckSurface : null;
            if (surface == null)
                return false;

            Vector3 position = m_Body.position;
            Vector3 travel = climbing ? CopingApproachTravel(ReadoutTravel()) : ReadoutTravel();
            float reach = 2f * RideMeter;
            float best = reach * reach;
            foreach (var lip in m_RampLips)
            {
                if (lip.Surface != surface || lip.Bounds.SqrDistance(position) >= best)
                    continue;
                Vector3 near = lip.Sample(lip.NearestDistance(position), out var tangent);
                float distance = (near - position).sqrMagnitude;
                if (distance >= best)
                    continue;
                best = distance;
                angle = CopingApproachAngle(travel, tangent);
            }
            return !float.IsNaN(angle);
        }

        private static string ColorSpeed(float metersPerSecond)
        {
            string color = GetCopingSpeed(metersPerSecond) switch
            {
                CopingSpeed.Slow => "#FF5555",
                CopingSpeed.Medium => "#FFDD4D",
                _ => "#68FF75",
            };
            return $"<color={color}>{metersPerSecond:F2} m/s</color>";
        }

        private string CurrentRideTrick()
        {
            if (m_SlamRoot != null)
                return "Slam";
            if (m_StallTime > 0f)
                return m_StallMove switch
                {
                    CopingMove.RockToFakie => "Rock to fakie",
                    CopingMove.TailStall => "Tail tap",
                    _ => "Axle stall",
                };
            if (m_GrindRail != null)
                return m_GrindMove switch
                {
                    CopingMove.Boardslide => "Boardslide",
                    CopingMove.SlashGrind => SmithAmount(m_SlashControl) >= 0.35f ? "Smith grind" : "Slash grind",
                    CopingMove.FiftyFifty => m_FiveOPitch >= 5f ? "5-0" : "50-50",
                    _ => "Grind",
                };
            if (m_AirTime > 0f)
                return m_AirSpinSign == kBacksideAirSpin ? "Backside air" : "Frontside air";
            if (m_OllieTime > 0f)
                return m_OllieDirection < 0f ? "Nollie" : "Ollie";
            if (m_KickTurnTime > 0f)
                return "Kickturn";
            if (m_SlideTurning || (m_Sliding && m_SlideTurnUsed))
                return "180 slide";
            if (m_Sliding)
                return "Powerslide";
            if (m_DropInTime > 0f)
                return "Drop-in";
            if (m_DeckTransferTime > 0f)
                return "Deck transfer";
            return null;
        }
    }
}
