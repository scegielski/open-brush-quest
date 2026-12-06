// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private static readonly Vector3 kRiderBoxCenter = new(0.025f, 0.76f, 0f);
        private static readonly Vector3 kRiderBoxHalfSize = new(0.24f, 0.65f, 0.30f);
        private readonly Collider[] m_ClearanceHits = new Collider[24];
        private BoxCollider m_RiderBox;
        private Collider m_RideSupport;
        private const float kVertDropContactGrace = 0.12f;
        private Collider m_VertDropSurface;
        private float m_VertDropGrace;
        private Vector3 m_RideNormal = Vector3.up;
        private float m_RideContactGrace;
        private float m_UnsupportedLandingTime;
        private float m_RimHangTime;
        private float m_RimRecoveryCooldown;
        private bool m_LastRideWasGrounded;
        private Quaternion? m_NaturalAirRotation;

        private void CreateRiderCollision(Transform board)
        {
            var collision = new GameObject("Skater body clearance");
            collision.transform.SetParent(board, false);
            m_RiderBox = collision.AddComponent<BoxCollider>();
            m_RiderBox.center = kRiderBoxCenter * RideMeter;
            m_RiderBox.size = kRiderBoxHalfSize * (2f * RideMeter);
            m_RiderBox.sharedMaterial = m_WheelMaterial;
        }

        private void SetDropFace(Collider surface, Vector3 normal)
        {
            m_RideSupport = surface;
            m_VertDropSurface = normal.y < 0.65f ? surface : null;
            m_VertDropGrace = kVertDropContactGrace;
            m_RideNormal = normal;
            m_RideContactGrace = 0.15f;
        }

        private bool TryRampFaceBelowLip(CopingRail rim, float distance, out RaycastHit face)
        {
            float meter = RideMeter;
            // Keep the probe inside the riding surface at the open ends of the sweep.
            float endInset = Mathf.Min(0.05f * meter, rim.Length * 0.5f);
            distance = Mathf.Clamp(distance, endInset, rim.Length - endInset);
            Vector3 lip = rim.Sample(distance, out _);
            Vector3 inward = rim.Inward(distance);
            for (int i = 0; i < 3; i++)
            {
                Vector3 origin = lip + (inward * 0.46f - Vector3.up * (0.13f + i * 0.11f)) * meter;
                if (rim.Surface.Raycast(new Ray(origin, -inward), out face, 0.58f * meter) &&
                    face.normal.y >= -0.02f && face.normal.y < 0.95f && Vector3.Dot(face.normal, inward) > 0.25f)
                    return true;
            }
            face = default;
            return false;
        }

        private bool UpdateRideContact(float dt, out RaycastHit contact)
        {
            Vector3 position = m_Body.position;
            float reach = WheelRadius + 0.035f * RideMeter;
            bool grounded = TryGround(position, 0.49f * RideMeter, out contact) &&
                contact.distance * contact.normal.y <= reach;
            if (m_VertDropSurface != null)
            {
                // A downward ground ray can see the curve below before the skater leaves the wall.
                if (TryRideSurface(m_VertDropSurface, new Ray(position, -m_RideNormal),
                        reach + 0.14f * RideMeter, out var vert) && Vector3.Dot(vert.normal, m_RideNormal) > 0.2f)
                {
                    grounded = true;
                    contact = vert;
                    m_VertDropGrace = kVertDropContactGrace;
                }
                else if (!grounded)
                {
                    m_VertDropGrace -= dt;
                    if (m_VertDropGrace > 0f)
                        return false;

                    // The wall is gone, including when its bounds still enclose an open end.
                    m_RideSupport = null;
                    m_RideNormal = Vector3.up;
                    m_RideContactGrace = 0f;
                }

                if (!grounded || contact.collider != m_VertDropSurface || contact.normal.y >= 0.65f)
                {
                    if (grounded && contact.collider == m_VertDropSurface && contact.normal.y < 0.98f)
                        m_Heading = Vector3.ProjectOnPlane(contact.normal, Vector3.up).normalized * (m_RidingFakie ? -1f : 1f);
                    m_VertDropSurface = null;
                }
            }
            if (m_VertDropSurface == null && m_RideSupport != null && m_RideNormal.y < 0.86f &&
                (!grounded || !IsDeckContact(contact.normal, contact.textureCoord2.x)) &&
                TryRideSurface(m_RideSupport, new Ray(position, -m_RideNormal), reach, out var wall) &&
                Vector3.Dot(wall.normal, m_RideNormal) > 0.20f &&
                (!grounded || wall.distance <= contact.distance * contact.normal.y + 0.018f * RideMeter))
            {
                grounded = true;
                contact = wall;
            }

            if (grounded)
            {
                m_RideSupport = contact.collider;
                m_RideNormal = contact.normal;
                m_RideContactGrace = 0.15f;
            }
            else
            {
                m_RideContactGrace = Mathf.Max(0f, m_RideContactGrace - dt);
                if (m_RideContactGrace <= 0f)
                {
                    m_RideSupport = null;
                    m_RideNormal = Vector3.up;
                }
            }
            return grounded;
        }

        private void UpdateNaturalAirRotation(bool grounded, Vector3 normal, Vector3 velocity)
        {
            bool scriptedTrick = m_AirTime > 0f || m_OllieTime > 0f || m_KickTurnTime > 0f;
            if (scriptedTrick || (grounded && Vector3.Dot(velocity, normal) <= 0.12f * RideMeter))
                m_NaturalAirRotation = null;
            else if (!grounded && m_LastRideWasGrounded && !m_NaturalAirRotation.HasValue && m_Model != null)
                m_NaturalAirRotation = m_Model.rotation;
            m_LastRideWasGrounded = grounded && !scriptedTrick;
        }

        private void ClearNaturalAirRotation()
        {
            m_LastRideWasGrounded = false;
            m_NaturalAirRotation = null;
        }

        private bool RecoverRimHang(bool grounded, RaycastHit contact, Vector3 velocity, float dt)
        {
            float meter = RideMeter;
            float slowSpeed = 0.22f * meter;
            if (m_RiderBox == null || m_RampLips.Count == 0 || velocity.sqrMagnitude > slowSpeed * slowSpeed ||
                (grounded && !m_AirRamps.Contains(contact.collider)))
            {
                m_RimHangTime = 0f;
                return false;
            }

            // At the edge of a deck the wider rider collider can rest on the coping even
            // when the wheel sphere has no support. Find that contact before moving the board.
            Vector3 position = m_Body.position;
            var rider = m_RiderBox.transform;
            float best = 0.55f * 0.55f * meter * meter;
            Vector3 landingInward = Vector3.zero;
            RaycastHit landing = default;
            bool blocked = false;
            int overlaps = -1;
            foreach (var rim in m_RampLips)
            {
                if (rim.Surface == null || (grounded && contact.collider != rim.Surface) ||
                    rim.Bounds.SqrDistance(position) >= best)
                    continue;
                float distance = rim.NearestDistance(position);
                Vector3 lip = rim.Sample(distance, out _);
                Vector3 inward = rim.Inward(distance);
                Vector3 offset = position - lip;
                float inset = Vector3.Dot(offset, inward);
                if (inward == Vector3.zero || offset.sqrMagnitude >= best ||
                    Mathf.Abs(inset) > 0.30f * meter || offset.y > 0.36f * meter || offset.y < -0.40f * meter ||
                    IsClearOfCopingOnDeck(grounded, contact, inset))
                    continue;

                // Expand the query slightly to include resting contacts separated by the solver's contact offset.
                if (overlaps < 0)
                {
                    overlaps = m_SkatePhysics.OverlapBox(rider.TransformPoint(m_RiderBox.center),
                        m_RiderBox.size * 0.5f + Vector3.one * (0.025f * meter), m_ClearanceHits, rider.rotation,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                }
                bool torsoContact = false;
                for (int i = 0; i < overlaps; ++i)
                    torsoContact |= m_ClearanceHits[i] == rim.Surface;

                // A wheel can also settle directly on a rounded coping, with no usable deck in front.
                bool wheelOnCoping = grounded && contact.collider == rim.Surface && contact.normal.y > 0.4f &&
                    Mathf.Abs(contact.point.y - lip.y) <= 0.07f * meter;
                if (!torsoContact && !wheelOnCoping)
                    continue;
                blocked = true;

                if (!TryRampFaceBelowLip(rim, distance, out var face))
                    continue;
                best = offset.sqrMagnitude;
                landing = face;
                landingInward = inward;
            }
            m_RimHangTime = blocked ? m_RimHangTime + dt : 0f;
            if (m_RimHangTime < 0.24f)
                return false;
            m_RimHangTime = 0f;

            if (landingInward == Vector3.zero || m_RimRecoveryCooldown > 0f)
                return StartSlam(velocity);
            m_RimRecoveryCooldown = 0.85f;

            Vector3 normal = landing.normal;
            Vector3 downhill = DropInForward(landingInward, normal);
            m_Body.position = landing.point + normal * (WheelRadius + 0.012f * meter);
            m_Body.linearVelocity = downhill * (1.05f * meter);
            m_Heading = landingInward;
            m_RidingFakie = false;
            ResetAir();
            ResetOllie();
            m_RecentDeckTime = m_UnsupportedLandingTime = 0f;
            m_GrindCooldown = Mathf.Max(m_GrindCooldown, 0.38f);
            m_LandingCrouch = 0.32f;
            ClearNaturalAirRotation();
            SetDropFace(landing.collider, normal);
            OrientRiderCollision(Quaternion.LookRotation(downhill, normal));
            return true;
        }

        private bool IsClearOfCopingOnDeck(bool grounded, RaycastHit contact, float inset) =>
            grounded && inset < -WheelRadius && IsDeckContact(contact.normal, contact.textureCoord2.x);

        private void UpdateLandingSound(bool grounded, Vector3 normal, Vector3 velocity, float dt)
        {
            // Ignore a frame or two without wheel support when crossing mesh seams.
            if (!grounded)
            {
                m_UnsupportedLandingTime += dt;
                return;
            }

            if (Vector3.Dot(velocity, normal) > 0.35f * RideMeter)
                return;

            if (m_UnsupportedLandingTime >= 0.055f)
                PlayRideSound(m_OllieLand, m_AirTime > 0f ? 0.7f : 0.62f);
            m_UnsupportedLandingTime = 0f;
        }

        internal static Vector3 RideForward(Vector3 heading, Vector3 up)
        {
            Vector3 along = Vector3.ProjectOnPlane(heading, up);
            if (along.sqrMagnitude < 0.00001f && heading.sqrMagnitude > 0.01f)
                along = Vector3.ProjectOnPlane(-Mathf.Sign(Vector3.Dot(heading, up)) * Vector3.up, up);
            return along.normalized;
        }

        private Vector3 RideFacing(Vector3 up)
        {
            if (m_VertDropSurface == null)
                return RideForward(m_Heading, up);
            float stance = m_RidingFakie ? -1f : 1f;
            return DropInForward(stance * m_Heading, up) * stance;
        }

        private void OrientRiderCollision(Quaternion rotation)
        {
            if (m_RiderBox != null)
                m_RiderBox.transform.rotation = rotation;
        }

        private bool HasRiderClearance(Vector3 board, Quaternion rotation, float tolerance = 0f)
        {
            int count = m_SkatePhysics.OverlapBox(board + rotation * (kRiderBoxCenter * RideMeter),
                kRiderBoxHalfSize * RideMeter + Vector3.one * tolerance, m_ClearanceHits, rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; ++i)
            {
                if (m_Track.Contains(m_ClearanceHits[i]))
                    return false;
            }
            return count < m_ClearanceHits.Length;
        }

        internal static bool IsDeckContact(Vector3 normal, float surfaceType) => normal.y >= 0.95f && surfaceType > 0.5f;
    }
}
