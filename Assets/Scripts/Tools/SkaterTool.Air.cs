// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private readonly HashSet<Collider> m_AirRamps = new();
        private readonly List<CopingRail> m_RampLips = new();
        private float m_RampApproachTime;
        private Vector3 m_RampApproachUp;
        private Collider m_RampApproachSurface;
        private Vector3 m_RampApproachVelocity;
        private float m_AirTime;
        private float m_AirDuration;
        private float m_AirCooldown;
        private float m_AirSpinSign;
        private Vector3 m_AirRampUp;
        private Quaternion m_AirStartRotation;
        private Vector3 m_AirLandingHeading;
        private Vector3 m_AirLip;
        private Vector3 m_AirInward;
        private float m_AirTargetInset;
        private float m_LandingCrouch;
        private float m_AirIntensity;
        private float m_AirWheelSpeed;
        private float m_AirGrab;
        private float m_TurnIntent;
        private float m_TurnIntentTime;
        private float m_KickTurnReady;
        private float m_KickTurnTime;
        private float m_KickTurnDegrees;
        private const float kKickTurnDuration = 0.24f;

        private static float UphillAlignment(Vector3 normal, Vector3 velocity)
        {
            Vector3 uphill = -Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            return Vector3.Dot(Vector3.ProjectOnPlane(velocity, Vector3.up).normalized, uphill);
        }

        internal static bool IsClimbingRamp(Vector3 normal, Vector3 velocityInMeters) =>
            normal.y >= -0.02f && normal.y < 0.96f && velocityInMeters.y > 0.16f &&
            (normal.y < 0.18f || UphillAlignment(normal, velocityInMeters) > 0.05f);

        internal static float AirTurnDirection(float steer, float fallback) =>
            Mathf.Abs(steer) > 0.08f ? Mathf.Sign(steer) : fallback;

        internal static float AirPoseIntensity(float heightMeters) =>
            Mathf.SmoothStep(0.48f, 1f, Mathf.InverseLerp(0.28f, 1.35f, heightMeters));

        private bool UpdateRampTricks(bool grounded, RaycastHit ground, Vector3 velocity, float dt)
        {
            m_LandingCrouch = Mathf.MoveTowards(m_LandingCrouch, 0f, 3.8f * dt);
            m_TurnIntentTime = Mathf.Max(0f, m_TurnIntentTime - dt);
            if (Mathf.Abs(m_Steering) > 0.08f && Time.frameCount - m_InputFrame <= 1)
            {
                m_TurnIntent = Mathf.Sign(m_Steering);
                m_TurnIntentTime = 0.65f;
            }
            if (m_KickTurnTime > 0f)
            {
                m_KickTurnTime += dt;
                if (m_KickTurnTime < kKickTurnDuration)
                    return true;

                m_Heading = m_AirLandingHeading;
                if (grounded)
                {
                    Vector3 down = Vector3.ProjectOnPlane(Vector3.down, ground.normal).normalized;
                    float boost = Mathf.Max(0f, 0.8f * RideMeter - Vector3.Dot(velocity, down));
                    m_Body.AddForce(down * boost, ForceMode.VelocityChange);
                }
                ResetAir();
                return false;
            }
            if (m_AirTime > 0f)
            {
                m_AirTime += dt;
                // The first part of the ascent is the wind-up. Keep accepting steering until rotation begins.
                if (AirProgress < 0.18f && Time.frameCount - m_InputFrame <= 1)
                    m_AirSpinSign = AirTurnDirection(m_Steering, m_AirSpinSign);
                bool touchedDown = grounded && velocity.y <= 0.35f * RideMeter && m_AirTime > 0.21f;
                float grabTarget = m_GrabTriggerHeld && !touchedDown && Time.frameCount - m_InputFrame <= 1 ? 1f : 0f;
                m_AirGrab = Mathf.MoveTowards(m_AirGrab, grabTarget, dt * 9f);
                if (touchedDown)
                    m_AirTime += 1.8f * dt;
                bool clearedCoping = AirProgress >= 0.54f && (touchedDown || AirProgress >= 0.88f) &&
                    TryRecoverCopingLanding(m_RampApproachSurface, grounded, ground);
                if (clearedCoping || (touchedDown && AirProgress >= 0.84f) ||
                    m_AirTime > m_AirDuration + 1.6f)
                {
                    if (!clearedCoping)
                        m_Heading = m_AirLandingHeading;
                    ResetAir();
                    m_LandingCrouch = 0.42f;
                    m_GrindCooldown = Mathf.Max(m_GrindCooldown, 0.24f);
                    return clearedCoping;
                }
                if (!touchedDown)
                    HoldAirNearLip();
                return true;
            }

            if (m_AirCooldown > 0f || m_OllieCharge > 0f)
                return false;

            bool onRamp = grounded && m_AirRamps.Contains(ground.collider) && !IsDeckContact(ground.normal, ground.textureCoord2.x);
            Vector3 speed = velocity / RideMeter;
            m_KickTurnReady = Mathf.Max(0f, m_KickTurnReady - dt);
            m_RampApproachTime = Mathf.Max(0f, m_RampApproachTime - dt);
            if (onRamp && IsClimbingRamp(ground.normal, speed))
            {
                bool changedSurface = ground.collider != m_RampApproachSurface || m_RampApproachTime <= 0f;
                m_RampApproachTime = 0.47f;
                m_RampApproachUp = ground.normal;
                m_RampApproachSurface = ground.collider;
                if (changedSurface || Vector3.ProjectOnPlane(speed, Vector3.up).sqrMagnitude >= 0.09f)
                {
                    m_RampApproachVelocity = Vector3.ProjectOnPlane(velocity, ground.normal);
                    m_KickTurnReady = UphillAlignment(ground.normal, speed) > 0.707107f ? 0.47f : 0f;
                }
            }
            if (TryRideOntoDeck(velocity, dt))
                return true;
            Vector3 surfaceTravel = Vector3.ProjectOnPlane(velocity, onRamp ? ground.normal : m_RampApproachUp);
            Vector3 approach = CopingApproachTravel(surfaceTravel);
            if (m_GrindCooldown <= 0f && m_RampApproachTime > 0f && speed.y >= -0.15f &&
                TryGetCopingContact(surfaceTravel, approach, dt, !grounded, out var rail, out float distance, out var inward))
            {
                Vector3 lip = rail.Sample(distance, out var tangent);
                float entrySpeed = surfaceTravel.magnitude / RideMeter;
                var move = SelectCopingMove(approach, tangent, entrySpeed,
                    m_FiftyFiftyRequest > 0f, m_RidingFakie);
                if (move != CopingMove.None)
                    RecordCopingEntry(entrySpeed, approach, tangent);
                switch (move)
                {
                    case CopingMove.Air:
                        BeginRampAir(velocity, dt, lip, inward);
                        return true;
                    case CopingMove.SlashGrind:
                    case CopingMove.FiftyFifty:
                    case CopingMove.Boardslide:
                        BeginGrind(move, rail, distance, tangent, velocity, inward);
                        return true;
                    case CopingMove.RockToFakie:
                    case CopingMove.TailStall:
                        Vector3 faceNormal = onRamp && ground.collider == rail.Surface ? ground.normal : m_RampApproachUp;
                        BeginTransitionCopingStall(lip, tangent, inward, rail.Surface, faceNormal);
                        return true;
                }
            }

            if (onRamp && m_KickTurnReady > 0f && ground.collider == m_RampApproachSurface &&
                IsSlowingAtRampPeak(speed))
            {
                if (ShouldRollBackBelowLip(ground.normal, m_RampApproachVelocity))
                {
                    Vector3 downhill = DropInForward(Vector3.ProjectOnPlane(ground.normal, Vector3.up).normalized,
                        ground.normal);
                    Vector3 tangent = Vector3.ProjectOnPlane(velocity, ground.normal);
                    m_Body.linearVelocity = tangent - downhill * Mathf.Min(0f, Vector3.Dot(tangent, downhill));
                    m_RidingFakie = Vector3.Dot(m_Heading, ground.normal) < 0f;
                    RememberRideTrick(m_RidingFakie ? "Rollback to fakie" : "Rollback to regular");
                    ResetAir();
                    return true;
                }
                if (CanKickTurnBelowLip(ground.normal, speed))
                {
                    BeginKickTurn(ground.normal, dt);
                    return true;
                }
            }
            if (m_GrindCooldown <= 0f && m_RampApproachTime <= 0f && velocity.y <= 0.3f * RideMeter &&
                FindRail(m_Body.position - Vector3.up * GrindHeight, velocity, null,
                    out var standalone, out float railDistance, out _) && standalone.FaceDirections == null)
            {
                Vector3 point = standalone.Sample(railDistance, out var tangent);
                var move = SelectCopingMove(velocity, tangent, speed.magnitude,
                    m_FiftyFiftyRequest > 0f, standalone: true);
                if (move != CopingMove.None)
                    RecordCopingEntry(speed.magnitude, velocity, tangent);
                if (move == CopingMove.AxleStall)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, tangent).normalized;
                    side *= Mathf.Sign(Vector3.Dot(m_Body.position - point, side));
                    BeginCopingStall(move, point, tangent, side, standalone.Surface);
                }
                else
                    BeginGrind(move == CopingMove.SlashGrind ? CopingMove.Grind : move,
                        standalone, railDistance, tangent, velocity, Vector3.zero);
                return true;
            }
            return false;
        }

        internal static bool CanKickTurnBelowLip(Vector3 normal, Vector3 velocityInMeters) =>
            normal.y > 0.14f && normal.y < 0.96f && IsSlowingAtRampPeak(velocityInMeters);

        private static bool IsSlowingAtRampPeak(Vector3 velocityInMeters) =>
            velocityInMeters.y >= -1f && velocityInMeters.y <= 0.18f &&
            velocityInMeters.sqrMagnitude <= 3.3f * 3.3f;

        internal static bool ShouldRollBackBelowLip(Vector3 normal, Vector3 approach) =>
            normal.y >= -0.02f && normal.y < 0.96f && UphillAlignment(normal, approach) > 0.965926f;

        internal static bool CanRecoverSideways(Vector3 normal, Vector3 heading, Vector3 velocityInMeters)
        {
            if (normal.y > 0.88f || normal.y < -0.02f ||
                Vector3.ProjectOnPlane(velocityInMeters, normal).sqrMagnitude > 1.55f * 1.55f)
                return false;
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, normal).normalized;
            return Mathf.Abs(Vector3.Dot(RideForward(heading, normal), downhill)) < 0.46f;
        }

        private Vector3 CopingApproachTravel(Vector3 surfaceTravel)
        {
            float minimum = 0.30f * RideMeter;
            return Vector3.ProjectOnPlane(surfaceTravel, Vector3.up).sqrMagnitude >= minimum * minimum
                ? surfaceTravel : m_RampApproachVelocity;
        }

        private bool TryGetCopingContact(Vector3 velocity, Vector3 approach, float dt, bool leftSurface,
            out CopingRail rail, out float distance, out Vector3 inward)
        {
            rail = null;
            distance = 0f;
            inward = Vector3.zero;
            Vector3 forward = Vector3.ProjectOnPlane(velocity, m_RampApproachUp).normalized;
            Vector3 center = m_Body.position + velocity * Mathf.Min(dt, 0.024f);
            Vector3 axle = center + (m_RampApproachUp * kWheelAxleHeight - forward * kTruckAxleOffset) * RideMeter;
            float speed = velocity.magnitude / RideMeter;
            float reach = (leftSurface ? 0.40f : 0.24f) * RideMeter;
            float best = reach * reach;
            foreach (var lip in m_CopingRails)
            {
                if (lip.Surface != m_RampApproachSurface || lip.FaceDirections == null ||
                    (lip.Bounds.SqrDistance(axle) > best && lip.Bounds.SqrDistance(center) > best))
                    continue;
                for (int i = 1; i < lip.Points.Length; ++i)
                {
                    Vector3 start = lip.Points[i - 1];
                    Vector3 segment = lip.Points[i] - start;
                    float segmentLength = segment.sqrMagnitude;
                    if (segmentLength < 0.0001f)
                        continue;
                    bool air = SelectCopingMove(approach, segment, speed, m_FiftyFiftyRequest > 0f) == CopingMove.Air;
                    Vector3 probe = air && !leftSurface ? axle : center;
                    float along = Mathf.Clamp01(Vector3.Dot(probe - start, segment) / segmentLength);
                    Vector3 contact = start + segment * along;
                    float proximity = (probe - contact).sqrMagnitude;
                    float below = leftSurface ? 0.04f : air ? 0.16f : 0.085f;
                    if (proximity > best || probe.y < contact.y - below * RideMeter)
                        continue;

                    best = proximity;
                    rail = lip;
                    distance = Mathf.Lerp(lip.Distances[i - 1], lip.Distances[i], along);
                    inward = Vector3.ProjectOnPlane(
                        Vector3.Lerp(lip.FaceDirections[i - 1], lip.FaceDirections[i], along), Vector3.up).normalized;
                }
            }
            if (inward == Vector3.zero)
                inward = Vector3.ProjectOnPlane(m_RampApproachUp, Vector3.up).normalized;
            return rail != null && inward != Vector3.zero;
        }

        private void BeginRampAir(Vector3 velocity, float dt, Vector3 lipPoint, Vector3 inward)
        {
            Vector3 sideways = Vector3.Cross(inward, Vector3.up);
            // The wheel tap redirects the outward travel while preserving the climb's upward momentum.
            float riseSpeed = Mathf.Max(3.35f * RideMeter, velocity.y + 0.32f * RideMeter);
            float alongLip = Mathf.Clamp(Vector3.Dot(velocity, sideways) * 0.30f,
                -0.36f * RideMeter, 0.36f * RideMeter);
            m_AirLip = lipPoint;
            m_AirInward = inward;
            m_AirTargetInset = Mathf.Clamp(Vector3.Dot(m_Body.position - lipPoint, inward),
                0.055f * RideMeter, 0.13f * RideMeter);
            m_Body.linearVelocity = Vector3.up * riseSpeed + sideways * alongLip;
            HoldAirNearLip();
            float gravity = Mathf.Abs(Physics.gravity.y) * RideMeter;
            m_AirDuration = riseSpeed * 2f / gravity;
            m_AirIntensity = AirPoseIntensity(riseSpeed * riseSpeed / (2f * gravity * RideMeter));
            m_AirWheelSpeed = velocity.magnitude / RideMeter;
            m_AirTime = dt;
            m_AirSpinSign = m_TurnIntentTime > 0f ? m_TurnIntent : AirTurnDirection(m_Lean.x, -1f);
            m_AirLandingHeading = -m_Heading;
            m_AirRampUp = m_RampApproachUp.normalized;
            m_AirStartRotation = RampAirRotation(m_Heading, m_AirRampUp, 0f);
            m_PushTime = 0f;
            PlayRideSound(m_TailScrape, 0.58f);
            PlayRideSound(m_Ollie, 0.65f);
        }

        private bool TryRecoverCopingLanding(Collider surface, bool grounded, RaycastHit contact)
        {
            float meter = RideMeter;
            Vector3 velocity = m_Body.linearVelocity;
            if (surface == null || (grounded && contact.collider != surface) || velocity.y > 0.35f * meter)
                return false;

            Vector3 position = m_Body.position;
            float best = (0.48f * meter) * (0.48f * meter);
            Vector3 landingInward = default;
            RaycastHit landing = default;
            foreach (var rim in m_RampLips)
            {
                if (rim.Surface != surface || rim.Bounds.SqrDistance(position) >= best)
                    continue;
                float distance = rim.NearestDistance(position);
                Vector3 lip = rim.Sample(distance, out var tangent);
                Vector3 inward = rim.Inward(distance);
                Vector3 offset = position - lip;
                float inset = Vector3.Dot(offset, inward);
                // Let a skater who misses the edge stay airborne. Only the
                // settled-contact recovery can pull them back in at an open end.
                float alongEnd = Vector3.Dot(offset, tangent);
                bool beyondOpenEnd = !rim.Closed && ((distance <= 0f && alongEnd < 0f) ||
                    (distance >= rim.Length && alongEnd > 0f));
                if (inward == Vector3.zero || offset.sqrMagnitude >= best || (!grounded && beyondOpenEnd) ||
                    offset.y < -0.20f * meter || offset.y > 0.36f * meter ||
                    inset < -0.22f * meter || inset > 0.30f * meter ||
                    IsClearOfCopingOnDeck(grounded, contact, inset))
                    continue;

                if (!TryRampFaceBelowLip(rim, distance, out var face))
                    continue;

                best = offset.sqrMagnitude;
                landing = face;
                landingInward = inward;
            }
            if (landingInward == Vector3.zero)
                return false;

            Vector3 normal = landing.normal;
            Vector3 downhill = DropInForward(landingInward, normal);
            Vector3 alongFace = Vector3.ProjectOnPlane(velocity, normal);
            m_Body.position = landing.point + normal * (WheelRadius + 0.012f * meter);
            m_Body.linearVelocity = alongFace + downhill * Mathf.Max(0f, 1.05f * meter - Vector3.Dot(alongFace, downhill));
            m_Heading = landingInward;
            m_RidingFakie = false;
            m_RampApproachTime = m_KickTurnReady = m_RecentDeckTime = 0f;
            m_AirCooldown = Mathf.Max(m_AirCooldown, 0.38f);
            m_GrindCooldown = Mathf.Max(m_GrindCooldown, 0.38f);
            SetDropFace(surface, normal);
            OrientRiderCollision(Quaternion.LookRotation(downhill, normal));
            return true;
        }

        private void HoldAirNearLip()
        {
            m_Body.linearVelocity = AirInsetVelocity(m_Body.linearVelocity, m_Body.position, m_AirLip,
                m_AirInward, m_AirTargetInset, RideMeter);
        }

        private static Vector3 AirInsetVelocity(Vector3 velocity, Vector3 position, Vector3 origin, Vector3 inward,
            float targetInset, float meter)
        {
            float inset = Vector3.Dot(position - origin, inward);
            float correction = Mathf.Clamp((targetInset - inset) * 4.8f, -0.62f * meter, 0.62f * meter);
            return velocity + inward * (correction - Vector3.Dot(velocity, inward));
        }

        private void BeginKickTurn(Vector3 rampUp, float dt, Vector3? target = null)
        {
            m_KickTurnTime = dt;
            m_AirSpinSign = m_TurnIntentTime > 0f ? m_TurnIntent : -1f;
            m_AirRampUp = rampUp;
            m_AirStartRotation = RampAirRotation(m_Heading, rampUp, 0f);
            m_AirLandingHeading = target ?? -m_Heading;
            m_KickTurnDegrees = target.HasValue ? Vector3.SignedAngle(RideForward(m_Heading, rampUp),
                RideForward(target.Value, rampUp), rampUp) : 180f * m_AirSpinSign;
            m_PushTime = 0f;
            PlayRideSound(m_TailScrape, 0.44f);
        }

        private Quaternion KickTurnRotation()
        {
            float p = Mathf.Clamp01(RenderElapsed(m_KickTurnTime) / kKickTurnDuration);
            float yaw = Mathf.SmoothStep(0f, m_KickTurnDegrees, p);
            float raiseNose = -18f * Mathf.Sin(p * Mathf.PI);
            return Quaternion.AngleAxis(yaw, m_AirRampUp) * m_AirStartRotation * Quaternion.Euler(raiseNose, 0f, 0f);
        }

        private const float kBacksideAirSpin = -1f;
        private const float kPreviewAirIntensity = 0.82f;
        private bool PreviewingBacksideAir => m_EditingAnimation && m_SelectedAnimation == SkaterAnimation.BacksideAir;
        private bool PosingAir => m_EditingAnimation ? PreviewingBacksideAir : m_AirTime > 0f;
        private float AirPoseIntensityValue => m_EditingAnimation ? kPreviewAirIntensity : m_AirIntensity;
        private float AirPoseSpin => m_EditingAnimation ? kBacksideAirSpin : m_AirSpinSign;
        private float AirProgress => m_EditingAnimation
            ? (PreviewingBacksideAir ? m_AnimationEditorTime : 0f)
            : (m_AirTime > 0f ? Mathf.Clamp01(RenderElapsed(m_AirTime) / m_AirDuration) : 0f);

        internal static Vector3 AirGrabTarget(float spinSign) =>
            new(spinSign < 0f ? -0.105f : 0.105f, 0.095f - kDeckVisualHeightShift, 0.12f);

        private float AirGrabWeight() => PosingAir ? (m_EditingAnimation ? 1f : m_AirGrab) * AirTuck() : 0f;

        private float AirTuck()
        {
            if (!PosingAir)
                return m_EditingAnimation ? 0f : m_LandingCrouch;
            return AirTuck(AirProgress);
        }

        private static float AirTuck(float p)
        {
            float grab = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.32f, p));
            return grab * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 0.97f, p)));
        }

        internal static float AirSpinDegrees(float progress) =>
            180f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.78f, progress));

        internal static Quaternion RampAirRotation(Vector3 heading, Vector3 rampUp, float spin)
        {
            Vector3 uphillHeading = RideForward(heading, rampUp);
            return Quaternion.AngleAxis(spin, rampUp) * Quaternion.LookRotation(uphillHeading, rampUp);
        }

        private Quaternion AirBoardRotation() =>
            AirBoardRotation(AirProgress, m_AirRampUp, m_AirStartRotation, m_AirSpinSign, m_AirIntensity);

        private static Quaternion AirBoardRotation(float phase, Vector3 rampUp, Quaternion start, float spin, float intensity)
        {
            float tuck = AirTuck(phase);
            float rotation = AirSpinDegrees(phase) * spin;
            Vector3 nearVerticalUp = Vector3.ProjectOnPlane(rampUp, Vector3.up).normalized;
            float layback = tuck * Mathf.Lerp(0.58f, 0.94f, intensity);
            var pressedTilt = Quaternion.FromToRotation(rampUp, Vector3.Slerp(rampUp, nearVerticalUp, layback));
            float wheelTap = Mathf.Sin(Mathf.PI * Mathf.Clamp01(phase / 0.20f));
            return pressedTilt * Quaternion.AngleAxis(rotation, rampUp) * start *
                Quaternion.Euler(-6f * tuck - 13f * wheelTap, 0f, (7f + 12f * intensity) * tuck * spin);
        }

        private void ResetAir()
        {
            m_AirTime = m_RampApproachTime = m_LandingCrouch = 0f;
            m_KickTurnTime = m_KickTurnReady = m_AirIntensity = m_AirWheelSpeed = 0f;
            m_AirGrab = 0f;
            m_RampApproachSurface = null;
            m_AirCooldown = 0.38f;
        }
    }
}
