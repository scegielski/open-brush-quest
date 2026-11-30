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

        private bool UpdateRideContact(float dt, out RaycastHit contact)
        {
            Vector3 position = m_Body.position;
            float reach = WheelRadius + 0.035f * RideMeter;
            bool grounded = TryGround(position, 0.49f * RideMeter, out contact) &&
                contact.distance * contact.normal.y <= reach;
            if (m_VertDropSurface != null)
            {
                // A downward ground ray can see the curve below before the skater leaves the wall.
                if (m_VertDropSurface.Raycast(new Ray(position, -m_RideNormal), out var vert,
                        reach + 0.14f * RideMeter) && Vector3.Dot(vert.normal, m_RideNormal) > 0.2f)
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
                        m_Heading = Vector3.ProjectOnPlane(contact.normal, Vector3.up).normalized;
                    m_VertDropSurface = null;
                }
            }
            if (m_VertDropSurface == null && m_RideSupport != null && m_RideNormal.y < 0.86f &&
                (!grounded || !IsDeckContact(contact.normal, contact.textureCoord2.x)) &&
                m_RideSupport.Raycast(new Ray(position, -m_RideNormal), out var wall, reach) &&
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

        internal static Vector3 RideForward(Vector3 heading, Vector3 up)
        {
            Vector3 along = Vector3.ProjectOnPlane(heading, up);
            if (along.sqrMagnitude < 0.00001f && heading.sqrMagnitude > 0.01f)
                along = Vector3.ProjectOnPlane(-Mathf.Sign(Vector3.Dot(heading, up)) * Vector3.up, up);
            return along.normalized;
        }

        private void OrientRiderCollision(Quaternion rotation)
        {
            if (m_RiderBox != null)
                m_RiderBox.transform.rotation = rotation;
        }

        private bool HasRiderClearance(Vector3 board, Quaternion rotation)
        {
            int count = m_SkatePhysics.OverlapBox(board + rotation * (kRiderBoxCenter * RideMeter),
                kRiderBoxHalfSize * RideMeter, m_ClearanceHits, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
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
