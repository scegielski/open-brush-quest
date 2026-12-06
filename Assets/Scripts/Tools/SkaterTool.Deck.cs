// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kDeckTransferDuration = 0.16f;
        private float m_DeckTransferTime;
        private Vector3 m_DeckTransferStart;
        private Vector3 m_DeckTransferEnd;
        private Vector3 m_DeckTransferVelocity;
        private Quaternion m_DeckTransferStartRotation;
        private Collider m_RecentDeckSurface;
        private float m_RecentDeckTime;
        private bool m_DeckCopingHeard;

        internal static bool AimsForDeck(Vector3 velocity, Vector3 stick, Vector3 outward) =>
            Vector3.Dot(Vector3.ProjectOnPlane(velocity, Vector3.up).normalized, outward) > 0.45f &&
            Vector3.Dot(stick, outward) > 0.62f;

        internal static bool CanRollOnGrind(Vector3 velocity, Vector3 tangent, Vector3 inward, float meter)
        {
            Vector3 travel = Vector3.ProjectOnPlane(velocity, Vector3.up);
            return Vector3.Dot(travel, inward) >= -0.12f * meter &&
                Mathf.Abs(Vector3.Dot(travel, tangent.normalized)) >= 0.42f * meter &&
                Mathf.Abs(Vector3.Dot(travel.normalized, tangent.normalized)) >= 0.38f;
        }

        private bool UpdateDeckCoping(bool onDeck, Collider surface, Vector3 velocity, float dt)
        {
            if (onDeck)
            {
                m_RecentDeckSurface = surface;
                m_RecentDeckTime = 0.23f;
            }
            else
                m_RecentDeckTime = Mathf.Max(0f, m_RecentDeckTime - dt);
            if (m_RecentDeckTime <= 0f || m_RecentDeckSurface == null)
            {
                m_DeckCopingHeard = false;
                return false;
            }
            return TryRollOntoCoping(m_RecentDeckSurface, velocity, dt);
        }

        private bool TryRollOntoCoping(Collider deck, Vector3 velocity, float dt)
        {
            Vector3 travel = Vector3.ProjectOnPlane(velocity, Vector3.up);
            if (m_KickTurnTime > 0f || m_AirTime > 0f || m_OllieCharge > 0f || travel.magnitude < 0.18f * RideMeter)
                return false;
            Vector3 board = m_Body.position + velocity * Mathf.Min(dt, 0.024f) - Vector3.up * WheelRadius;
            Vector3 leadingTruck = board + travel.normalized * (kTruckAxleOffset * 0.76f * RideMeter);
            float reach = 0.25f * RideMeter;
            CopingRail closest = null;
            Vector3 closestTangent = default;
            Vector3 closestInward = default;
            float best = reach * reach;
            foreach (var rail in m_CopingRails)
            {
                if (rail.Surface != deck || !rail.HasDeck ||
                    (rail.Bounds.SqrDistance(board) >= best && rail.Bounds.SqrDistance(leadingTruck) >= best))
                    continue;
                float sample = rail.NearestDistance(leadingTruck);
                Vector3 coping = rail.Sample(sample, out var tangent);
                Vector3 inward = rail.Inward(sample);
                float separation = Mathf.Min((coping - board).sqrMagnitude, (coping - leadingTruck).sqrMagnitude);
                if (separation >= best || inward == Vector3.zero ||
                    Mathf.Abs(coping.y - board.y) > 0.18f * RideMeter ||
                    Vector3.Dot(travel, inward) < -0.12f * RideMeter)
                    continue;
                best = separation;
                closest = rail;
                closestTangent = tangent;
                closestInward = inward;
            }
            if (closest == null)
            {
                m_DeckCopingHeard = false;
                return false;
            }
            bool canGrind = m_GrindCooldown <= 0f && CanRollOnGrind(velocity, closestTangent, closestInward, RideMeter);
            if (!canGrind)
            {
                if (!m_DeckCopingHeard)
                    PlayRideSound(closest.Steel ? m_SteelAudio?.clip : m_GrindAudio?.clip, 0.85f);
                m_DeckCopingHeard = true;
                return false;
            }
            float boardDistance = closest.NearestDistance(board);
            closest.Sample(boardDistance, out var boardTangent);
            RecordCopingEntry(velocity.magnitude / RideMeter, velocity, boardTangent);
            BeginGrind(CopingMove.FiftyFifty, closest, boardDistance, boardTangent, velocity, closestInward,
                rollOn: true);
            m_RecentDeckTime = 0f;
            m_DeckCopingHeard = true;
            return true;
        }

        private bool TryRideOnObstacle(RaycastHit support, Vector3 velocity, float dt)
        {
            if (m_GrindCooldown > 0f || m_AirTime > 0f || m_OllieTime > 0f || m_KickTurnTime > 0f ||
                m_OllieCharge > 0f || support.normal.y < 0.64f || Vector3.Dot(velocity, support.normal) > 0.35f * RideMeter)
                return false;

            float meter = RideMeter;
            Vector3 travel = Vector3.ProjectOnPlane(velocity, support.normal);
            if (travel.sqrMagnitude < kRailGrindMinAlongSpeed * kRailGrindMinAlongSpeed * meter * meter)
                return false;
            Vector3 board = m_Body.position - support.normal * GrindHeight;
            Vector3 leadingTruck = board + travel.normalized * (kTruckAxleOffset * meter) +
                travel * Mathf.Min(dt, 0.024f);
            CopingRail closest = null;
            float closestDistance = 0f;
            float ledgeReachSquared = Mathf.Pow(0.18f * meter, 2f);
            float best = Mathf.Pow(kRailGrindReach * meter, 2f);
            foreach (var rail in m_CopingRails)
            {
                if (!rail.IsObstacle ||
                    (!rail.IsStandaloneRail && (!rail.HasDeck || rail.Surface != support.collider)) ||
                    rail.Bounds.SqrDistance(leadingTruck) >= best)
                    continue;

                float sample = rail.NearestDistance(leadingTruck);
                Vector3 point = rail.Sample(sample, out var tangent);
                Vector3 truckOffset = leadingTruck - point;
                if (truckOffset.sqrMagnitude >= best || !rail.IsStandaloneRail && truckOffset.sqrMagnitude >= ledgeReachSquared ||
                    !CanRollOnLedge(truckOffset, point - board, travel, tangent, meter, rail.IsStandaloneRail))
                    continue;

                float boardSample = rail.NearestDistance(board);
                if (!rail.Closed && !HasGrindRailAhead(boardSample, rail.Length,
                        Vector3.Dot(travel, tangent), (rail.IsStandaloneRail ? 0.12f : 0.23f) * meter))
                    continue;

                closest = rail;
                closestDistance = boardSample;
                best = truckOffset.sqrMagnitude;
            }
            if (closest == null)
                return false;

            closest.Sample(closestDistance, out var boardTangent);
            BeginGrind(CopingMove.FiftyFifty, closest, closestDistance, boardTangent, velocity, Vector3.zero,
                rollOn: true);
            return true;
        }

        internal static bool CanRollOnLedge(Vector3 truckOffset, Vector3 boardToEdge, Vector3 travel,
            Vector3 tangent, float meter, bool standaloneRail = false)
        {
            Vector3 planarTravel = Vector3.ProjectOnPlane(travel, Vector3.up);
            Vector3 along = Vector3.ProjectOnPlane(tangent, Vector3.up).normalized;
            Vector3 towardEdge = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(boardToEdge, Vector3.up), along).normalized;
            float lateralReach = (standaloneRail ? 0.18f : 0.15f) * meter;
            bool canApproach = standaloneRail ? CanApproachRail(travel, tangent, meter) :
                Mathf.Abs(Vector3.Dot(travel, tangent)) >= 0.50f * meter && IsShallowCopingApproach(planarTravel, along);
            float minHeight = (standaloneRail ? kRailGrindLowestTruck : -0.095f) * meter;
            float maxHeight = (standaloneRail ? 0.12f : 0.095f) * meter;
            return truckOffset.y >= minHeight && truckOffset.y <= maxHeight &&
                Vector3.ProjectOnPlane(truckOffset, Vector3.up).sqrMagnitude <= lateralReach * lateralReach &&
                canApproach && Vector3.Dot(planarTravel, towardEdge) >= -0.12f * meter;
        }

        private bool TryRideOntoDeck(Vector3 velocity, float dt)
        {
            if (m_RampApproachTime <= 0f || m_SteeringStrength < 0.35f || Time.frameCount - m_InputFrame > 1 ||
                m_FiftyFiftyRequest > 0f || velocity.magnitude < 1.6f * RideMeter || velocity.y < -0.12f * RideMeter)
                return false;

            Vector3 position = m_Body.position;
            Vector3 probe = position + velocity * Mathf.Min(dt, 0.024f);
            float reach = 0.31f * RideMeter;
            foreach (var rim in m_RampLips)
            {
                if (!rim.HasDeck || rim.Surface == null || rim.Surface != m_RampApproachSurface ||
                    rim.Bounds.SqrDistance(probe) > reach * reach)
                    continue;
                float along = rim.NearestDistance(probe);
                Vector3 lip = rim.Sample(along, out _);
                Vector3 outward = -rim.Inward(along);
                Vector3 approach = Vector3.ProjectOnPlane(velocity, Vector3.up).magnitude > 0.25f * RideMeter
                    ? velocity : m_RampApproachVelocity;
                if ((probe - lip).sqrMagnitude > reach * reach || probe.y < lip.y - 0.07f * RideMeter ||
                    !AimsForDeck(approach, m_DesiredTravel, outward))
                    continue;

                Vector3 rayStart = lip + (0.22f * outward + 0.52f * Vector3.up) * RideMeter;
                if (!rim.Surface.Raycast(new Ray(rayStart, Vector3.down), out var deck, 0.79f * RideMeter) ||
                    !IsDeckContact(deck.normal, deck.textureCoord2.x))
                    continue;
                Vector3 end = deck.point + deck.normal * (WheelRadius + 0.016f * RideMeter);
                Vector3 direction = Vector3.ProjectOnPlane(approach.normalized + outward, deck.normal).normalized;
                Vector3 facing = m_RidingFakie ? -direction : direction;
                var endRotation = Quaternion.LookRotation(facing, Vector3.up);
                var startRotation = Quaternion.LookRotation(RideForward(m_Heading, m_RampApproachUp), m_RampApproachUp);
                Vector3 middle = Vector3.Lerp(position, end, 0.5f) + Vector3.up * (0.075f * RideMeter);
                if (!HasRiderClearance(end, endRotation) || !HasRiderClearance(middle, Quaternion.Slerp(startRotation, endRotation, 0.5f)))
                    continue;

                m_DeckTransferStart = position;
                m_DeckTransferEnd = end;
                m_DeckTransferStartRotation = startRotation;
                m_DeckTransferVelocity = direction * Mathf.Max(0.90f * RideMeter, velocity.magnitude * 0.78f);
                m_Heading = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
                m_DeckTransferTime = 0.001f;
                m_Body.linearVelocity = Vector3.zero;
                m_Body.isKinematic = true;
                m_RollingSpeed = m_PushTime = m_RampApproachTime = m_KickTurnReady = 0f;
                m_LastTileSurface = null;
                return true;
            }
            return false;
        }

        private Quaternion DeckTransferRotation() => Quaternion.Slerp(m_DeckTransferStartRotation,
            Quaternion.LookRotation(m_Heading, Vector3.up), Mathf.Clamp01(RenderElapsed(m_DeckTransferTime) / kDeckTransferDuration));

        private void AdvanceDeckTransfer(float dt)
        {
            m_DeckTransferTime += dt;
            float progress = Mathf.Clamp01(m_DeckTransferTime / kDeckTransferDuration);
            Vector3 position = Vector3.Lerp(m_DeckTransferStart, m_DeckTransferEnd, progress) +
                Vector3.up * (Mathf.Sin(progress * Mathf.PI) * 0.075f * RideMeter);
            OrientRiderCollision(DeckTransferRotation());
            if (progress < 1f)
            {
                m_Body.MovePosition(position);
                return;
            }
            m_Body.position = m_DeckTransferEnd;
            m_Body.isKinematic = false;
            m_Body.linearVelocity = m_DeckTransferVelocity;
            m_RideNormal = Vector3.up;
            m_DeckTransferTime = 0f;
            m_UnsupportedLandingTime = 0f;
            PlayRideSound(m_OllieLand, 0.58f);
            m_AirCooldown = m_GrindCooldown = 0.30f;
        }
    }
}
