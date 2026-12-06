// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private bool m_PumpHeld;
        private float m_PumpCharge;
        private float m_AutoPumpCooldown;
        private float m_PumpPose;
        private bool m_DropInReady;
        private float m_DropInTime;
        private Vector3 m_DropInLip;
        private Vector3 m_DropInNormal;
        private Collider m_DropInSurface;
        private const float kDropInDuration = 0.32f;
        // The deck underside about three inches in from the previous tail-tip anchor.
        private static readonly Vector3 kDropInTailContact = new(0f, 0.0134f, -0.320f);

        internal static float PumpWindowBoost(Vector3 rampUp, Vector3 velocity, float steering)
        {
            Vector3 along = Vector3.ProjectOnPlane(velocity, rampUp);
            float speedFactor = Mathf.InverseLerp(0.30f, 2.2f, along.magnitude);
            float bank = 1f - rampUp.y;
            if (bank < 0.009f || velocity.y > 0.60f)
                return 0f;

            float descending = Mathf.InverseLerp(0.08f, 1.35f, -along.y);
            float corner = Mathf.InverseLerp(0.12f, 0.60f, Mathf.Abs(steering)) *
                Mathf.InverseLerp(0.028f, 0.23f, bank);
            return speedFactor * Mathf.Max(descending, 0.85f * corner) * 2.65f;
        }

        private void UpdatePump(bool onTransition, Vector3 normal, Vector3 velocity, bool activeInput, float dt)
        {
            m_AutoPumpCooldown = Mathf.Max(0f, m_AutoPumpCooldown - dt);
            if (!onTransition || !activeInput || m_AirTime > 0f || m_KickTurnTime > 0f)
            {
                m_PumpHeld = false;
                m_PumpCharge = 0f;
                return;
            }

            bool held = m_RightPushHeld;
            bool released = !held && (m_PumpHeld || m_RequestedPush);
            float gain = PumpWindowBoost(normal, velocity / RideMeter, m_Steering);
            bool automatic = held && ShouldAutoPump(gain, m_PumpCharge, m_AutoPumpCooldown);
            if (automatic)
                m_AutoPumpCooldown = 0.48f;
            m_PumpHeld = held && m_AutoPumpCooldown <= 0.30f;
            if (m_PumpHeld)
                m_PumpCharge = Mathf.Min(0.40f, m_PumpCharge + dt);
            if (!released && !automatic)
                return;

            float charge = Mathf.Lerp(0.50f, 1f, Mathf.InverseLerp(0.02f, 0.24f, m_PumpCharge));
            m_PumpCharge = 0f;
            m_PumpPose = Mathf.Max(m_PumpPose, 0.35f);
            Vector3 travel = Vector3.ProjectOnPlane(velocity, normal);
            if (travel.sqrMagnitude > 0.0225f * RideMeter * RideMeter)
            {
                m_Body.AddForce(travel.normalized * (charge * Mathf.Max(0.85f, gain) * RideMeter), ForceMode.VelocityChange);
                PlayRideSound(m_PumpSound, 0.68f);
            }
        }

        internal static bool ShouldAutoPump(float gain, float charge, float cooldown) =>
            gain >= 0.32f && charge >= 0.085f && cooldown <= 0f;

        private void ResetPump()
        {
            m_PumpHeld = false;
            m_PumpCharge = m_PumpPose = m_AutoPumpCooldown = 0f;
        }

        private static bool TryFindDropInAnchor(CopingRail lip, Vector3 position, float perchMeter,
            ref float best, out TrTransform anchor)
        {
            anchor = default;
            float boundsReach = Mathf.Sqrt(best) + perchMeter * kDropInTailContact.magnitude;
            if (lip.FaceDirections == null || lip.Bounds.SqrDistance(position) > boundsReach * boundsReach)
                return false;

            bool found = false;
            for (int i = 1; i < lip.Points.Length; ++i)
            {
                Vector3 segment = lip.Points[i] - lip.Points[i - 1];
                if (segment.sqrMagnitude < 0.0001f)
                    continue;
                Vector3 acrossFloor = Vector3.ProjectOnPlane(segment, Vector3.up);
                Vector3 along = acrossFloor.sqrMagnitude > 0.0001f ? acrossFloor : segment;
                float t = Mathf.Clamp01(Vector3.Dot(position - lip.Points[i - 1], along) / along.sqrMagnitude);
                if (perchMeter > 0f && TryDropInFacing(lip, i, t, out var heading))
                {
                    Vector3 tail = DropInPerchRotation(heading) * (kDropInTailContact * perchMeter);
                    t = Mathf.Clamp01(Vector3.Dot(position + tail - lip.Points[i - 1], along) / along.sqrMagnitude);
                }
                Vector3 candidate = lip.Points[i - 1] + segment * t;
                if (!TryDropInFacing(lip, i, t, out var rotation))
                    continue;
                var pose = TrTransform.TR(candidate, rotation);
                float squaredDistance = (DropInPerchPose(pose, perchMeter).translation - position).sqrMagnitude;
                if (squaredDistance >= best)
                    continue;
                best = squaredDistance;
                anchor = pose;
                found = true;
            }
            return found;
        }

        private static bool TryDropInFacing(CopingRail lip, int segmentEnd, float fraction, out Quaternion facing)
        {
            Vector3 inward = Vector3.ProjectOnPlane(
                Vector3.Lerp(lip.FaceDirections[segmentEnd - 1], lip.FaceDirections[segmentEnd], fraction), Vector3.up);
            if (inward.sqrMagnitude < 0.0001f)
            {
                facing = default;
                return false;
            }
            facing = Quaternion.LookRotation(inward);
            return true;
        }

        internal static void CollectSkaterStartCoping(List<CopingRail> rails)
        {
            rails.Clear();
            foreach (var stroke in SketchMemoryScript.m_Instance.GetMemoryList)
            {
                var canvas = stroke.Canvas;
                if (!stroke.IsGeometryEnabled || canvas?.gameObject.activeInHierarchy != true)
                    continue;

                var brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                if (!TransitionBrush.IsTransition(brush) ||
                    TransitionBrush.OptionsFor(brush, stroke).Coping == TransitionBrush.CopingKind.None)
                    continue;

                var lip = MakeTransitionLip(stroke, canvas.transform);
                if (lip != null)
                    rails.Add(lip);
            }
        }

        internal static bool TryResolveDropInPerch(IReadOnlyList<CopingRail> rails, Vector3 boardCenter, float meter,
            out CopingRail selected, out TrTransform anchor)
        {
            // Resolve against the inward-facing board pose. The held board can point down
            // the coping, so using its current tail can shift placement by half a deck.
            return TryFindCopingNear(rails, boardCenter, 0.20f * meter, out selected, out anchor, meter) ||
                TryFindCopingNear(rails, boardCenter, 0.12f * meter, out selected, out anchor);
        }

        private static bool TryFindCopingNear(IReadOnlyList<CopingRail> rails, Vector3 position, float reach,
            out CopingRail selected, out TrTransform anchor, float perchMeter = 0f)
        {
            selected = null;
            anchor = default;
            float best = reach * reach;
            foreach (var lip in rails)
            {
                if (TryFindDropInAnchor(lip, position, perchMeter, ref best, out var candidate))
                {
                    selected = lip;
                    anchor = candidate;
                }
            }
            return selected != null;
        }

        private void SetDropInPerch(CopingRail selected, TrTransform anchor)
        {
            m_Heading = anchor.rotation * Vector3.forward;
            m_DropInReady = true;
            m_DropInLip = anchor.translation;
            m_DropInSurface = selected.Surface;
            m_DropInNormal = FindDropInNormal(selected.Surface, m_DropInLip, m_Heading);
            m_RidingFakie = false;
            m_FakiePose = 0f;
            if (!m_Body.isKinematic)
            {
                m_Body.linearVelocity = m_Body.angularVelocity = Vector3.zero;
                m_Body.isKinematic = true;
            }
            m_Body.detectCollisions = false;
            m_Body.interpolation = RigidbodyInterpolation.None;
            var perch = DropInPerchPose(anchor, RideMeter);
            m_Body.position = perch.translation;
            // Carry has no physics steps. Update the parent now and discard the temporary
            // preview offset before the next simulation sync moves the parent.
            m_Body.transform.position = perch.translation;
            if (m_Model != null)
            {
                m_Model.localPosition = Vector3.zero;
                m_Model.rotation = perch.rotation;
            }
            m_RequestedPush = false;
            m_RollingSpeed = 0f;
            PlayRideSound(m_TailTap ?? m_TailDrop, 0.70f);
        }

        internal static Vector3 DropInBoardCenter(Vector3 coping, Quaternion board, float meter) =>
            coping - board * (kDropInTailContact * meter);

        private Vector3 FindDropInNormal(Collider surface, Vector3 lip, Vector3 inward)
        {
            if (surface != null)
            {
                Vector3 wallProbe = lip + (inward * 0.26f + Vector3.down * 0.14f) * RideMeter;
                if (surface.Raycast(new Ray(wallProbe, -inward), out var wall, 0.50f * RideMeter) &&
                    wall.normal.y >= -0.015f && wall.normal.y < 0.85f && Vector3.Dot(wall.normal, inward) > 0.25f)
                    return wall.normal;
                for (int i = 1; i <= 3; ++i)
                {
                    Vector3 probe = lip + (inward * (0.17f * i) + Vector3.up * 0.32f) * RideMeter;
                    if (surface.Raycast(new Ray(probe, Vector3.down), out var hit, 3.5f * RideMeter) &&
                        hit.normal.y > 0.12f && hit.normal.y < 0.97f &&
                        Vector3.Dot(hit.normal, inward) > 0.12f)
                        return hit.normal;
                }
            }
            return (Vector3.up * 0.55f + inward * 0.83f).normalized;
        }

        internal static Vector3 DropInForward(Vector3 inward, Vector3 surfaceNormal)
        {
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, surfaceNormal);
            return downhill.sqrMagnitude > 0.0001f ? downhill.normalized : RideForward(inward, surfaceNormal);
        }

        private static Quaternion DropInPerchRotation(Quaternion heading) =>
            heading * Quaternion.Euler(-9f, 0f, 0f);

        private Quaternion DropInPerchRotation() => DropInPerchRotation(Quaternion.LookRotation(m_Heading));

        internal static TrTransform DropInPerchPose(TrTransform anchor, float meter)
        {
            Quaternion rotation = DropInPerchRotation(anchor.rotation);
            return TrTransform.TR(DropInBoardCenter(anchor.translation, rotation, meter), rotation);
        }

        private void StartDropIn()
        {
            m_DropInReady = false;
            m_DropInTime = 0.001f;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            m_PumpPose = 0.55f;
        }

        private Quaternion DropInRotation(float elapsed)
        {
            var landing = Quaternion.LookRotation(DropInForward(m_Heading, m_DropInNormal), m_DropInNormal);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / kDropInDuration));
            return Quaternion.Slerp(DropInPerchRotation(), landing, blend);
        }

        private void AdvanceDropIn(float dt)
        {
            m_DropInTime += dt;
            Quaternion rotation = DropInRotation(m_DropInTime);
            OrientRiderCollision(rotation);
            Vector3 position = DropInBoardCenter(m_DropInLip, rotation, RideMeter);
            position = ClearDropInWheels(position, rotation, m_DropInSurface, m_DropInNormal, RideMeter);
            if (m_DropInTime < kDropInDuration)
            {
                m_Body.MovePosition(position);
                return;
            }

            m_Body.position = ClearDropInContact(position, m_DropInSurface, m_DropInNormal, WheelRadius, RideMeter);
            m_Body.isKinematic = false;
            m_Body.detectCollisions = true;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            Vector3 down = DropInForward(m_Heading, m_DropInNormal);
            m_Body.linearVelocity = down * (2.1f * RideMeter);
            SetDropFace(m_DropInSurface, m_DropInNormal);
            m_AirCooldown = m_GrindCooldown = 0.3f;
            m_DropInTime = 0f;
            m_DropInSurface = null;
        }

        private static Vector3 ClearDropInContact(Vector3 point, Collider surface, Vector3 normal, float radius, float meter)
        {
            float reach = 0.4f * meter;
            if (surface == null ||
                !surface.Raycast(new Ray(point + normal * reach, -normal), out var hit, 2f * reach))
                return point;
            float alignment = Vector3.Dot(hit.normal, normal);
            if (alignment < 0.35f)
                return point;
            float clearance = Vector3.Dot(point - hit.point, hit.normal);
            return point + normal * (Mathf.Max(0f, radius - clearance) / alignment);
        }

        internal static Vector3 ClearDropInWheels(Vector3 position, Quaternion rotation, Collider surface,
            Vector3 normal, float meter)
        {
            float correction = 0f;
            for (int axle = 0; axle < 2; ++axle)
            {
                Vector3 center = TruckAxlePosition(axle);
                for (int side = -1; side <= 1; side += 2)
                {
                    center.x = side * kBoardWheelOffset;
                    Vector3 wheel = position + rotation * (center * meter);
                    Vector3 cleared = ClearDropInContact(wheel, surface, normal, kBoardWheelRadius * meter, meter);
                    correction = Mathf.Max(correction, Vector3.Dot(cleared - wheel, normal));
                }
            }
            return position + normal * correction;
        }
    }
}
