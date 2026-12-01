// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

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

        private bool TrySetDropIn(Vector3 position)
        {
            bool found = false;
            Vector3 lipPoint = default;
            Vector3 inward = default;
            Vector3 normal = default;
            Collider surface = null;
            float best = 0.52f * RideMeter;
            best *= best;
            foreach (var lip in m_RampLips)
            {
                if (!m_CopingRails.Contains(lip) || lip.FaceDirections == null || lip.Bounds.SqrDistance(position) > best)
                    continue;
                for (int i = 1; i < lip.Points.Length; ++i)
                {
                    Vector3 segment = lip.Points[i] - lip.Points[i - 1];
                    if (segment.sqrMagnitude < 0.0001f)
                        continue;
                    float t = Mathf.Clamp01(Vector3.Dot(position - lip.Points[i - 1], segment) / segment.sqrMagnitude);
                    Vector3 candidate = lip.Points[i - 1] + segment * t;
                    float sqrDistance = (candidate - position).sqrMagnitude;
                    Vector3 facing = Vector3.Lerp(lip.FaceDirections[i - 1], lip.FaceDirections[i], t);
                    Vector3 side = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
                    if (sqrDistance >= best || side == Vector3.zero)
                        continue;
                    best = sqrDistance;
                    lipPoint = candidate;
                    inward = side;
                    normal = FindDropInNormal(lip.Surface, candidate, side);
                    surface = lip.Surface;
                    found = true;
                }
            }
            if (!found)
                return false;

            m_DropInReady = true;
            m_DropInLip = lipPoint;
            m_DropInSurface = surface;
            m_DropInNormal = normal;
            m_Heading = inward;
            m_RidingFakie = false;
            m_Body.position = DropInBoardCenter(lipPoint, DropInPerchRotation(), RideMeter);
            m_RequestedPush = false;
            m_RollingSpeed = 0f;
            PlayRideSound(m_TailTap ?? m_TailDrop, 0.70f);
            return true;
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

        private Quaternion DropInPerchRotation() =>
            Quaternion.LookRotation(m_Heading, Vector3.up) * Quaternion.Euler(-9f, 0f, 0f);

        private void StartDropIn()
        {
            m_DropInReady = false;
            m_DropInTime = 0.001f;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            m_PumpPose = 0.55f;
        }

        private Quaternion DropInRotation()
        {
            var landing = Quaternion.LookRotation(DropInForward(m_Heading, m_DropInNormal), m_DropInNormal);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(RenderElapsed(m_DropInTime) / kDropInDuration));
            return Quaternion.Slerp(DropInPerchRotation(), landing, blend);
        }

        private void AdvanceDropIn(float dt)
        {
            m_DropInTime += dt;
            Quaternion rotation = DropInRotation();
            OrientRiderCollision(rotation);
            Vector3 position = DropInBoardCenter(m_DropInLip, rotation, RideMeter);
            if (m_DropInTime < kDropInDuration)
            {
                m_Body.MovePosition(position);
                return;
            }

            m_Body.position = position;
            Vector3 rayOrigin = position + Vector3.up * (0.24f * RideMeter);
            if (m_DropInSurface != null && m_DropInNormal.y < 0.65f &&
                m_DropInSurface.Raycast(new Ray(position + m_DropInNormal * (0.32f * RideMeter), -m_DropInNormal),
                    out var steep, 0.62f * RideMeter) && Vector3.Dot(steep.normal, m_DropInNormal) > 0.65f)
            {
                m_Body.position = steep.point + steep.normal * (WheelRadius + 0.008f * RideMeter);
                m_DropInNormal = steep.normal;
            }
            else if (m_DropInSurface != null &&
                m_DropInSurface.Raycast(new Ray(rayOrigin, Vector3.down), out var hit, 0.65f * RideMeter) &&
                Vector3.Dot(hit.normal, m_Heading) > 0.12f)
                m_Body.position = new Vector3(position.x, Mathf.Max(position.y,
                    hit.point.y + WheelRadius / Mathf.Max(0.4f, hit.normal.y)), position.z);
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
    }
}
