// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const int kDefaultTileRepeat = 60;
        private const float kTileContactAllowanceMeters = 0.055f;
        private readonly Dictionary<Collider, byte[]> m_TileTriangles = new();
        private Collider m_LastTileSurface;
        private (Collider Surface, int Repeat, Vector2Int Coordinate) m_FrontTile, m_BackTile;
        private float m_TileClickCooldown;
        private bool m_TileClickPending;
        private AudioClip m_TileClick;
        private AudioSource m_TileAudio;

        private void RegisterTileMesh(MeshCollider collider)
        {
            if (m_TileTriangles.ContainsKey(collider))
                return;
            Mesh mesh = collider.sharedMesh;
            if (!mesh.isReadable)
                return;
            var regions = new List<Vector4>(mesh.vertexCount);
            mesh.GetUVs(1, regions);
            if (regions.Count != mesh.vertexCount)
                return;
            int[] triangles = mesh.triangles;
            var repeats = new byte[triangles.Length / 3];
            for (int i = 0; i < repeats.Length; ++i)
                repeats[i] = TileRepeatForRegion(regions[triangles[i * 3]]);
            m_TileTriangles.Add(collider, repeats);
        }

        internal static byte TileRepeatForRegion(Vector4 region)
        {
            if (region.x > 0.5f || region.y >= 0.5f || region.z > 0f)
                return 0;
            return region.z < 0f ? (byte)Mathf.Clamp(Mathf.RoundToInt(-region.z), 1, 240) : (byte)kDefaultTileRepeat;
        }

        private void UpdateTileRoll(bool grounded, RaycastHit hit, Vector3 velocity, float dt)
        {
            m_TileClickCooldown = Mathf.Max(0f, m_TileClickCooldown - dt);
            Vector3 normal = grounded ? hit.normal : m_RideNormal;
            Vector3 center = grounded && normal.y < 0.97f ? hit.point
                : m_Body.position - Vector3.up * (0.05f * RideMeter);
            Vector3 axle = RideForward(m_Heading, normal) * (kTruckAxleOffset * RideMeter);
            bool front = ProbeTruck(center + axle, velocity, dt, ref m_FrontTile);
            bool back = ProbeTruck(center - axle, velocity, dt, ref m_BackTile);

            if (!front && !back && grounded && TryReadTile(hit, out int repeat, out var tile))
                front = RememberTile(hit.collider, repeat, tile, ref m_FrontTile);

            m_LastTileSurface = m_FrontTile.Surface != null ? m_FrontTile.Surface : m_BackTile.Surface;
            if (!front && !back)
            {
                m_TileClickPending = false;
                return;
            }

            float speed = Vector3.ProjectOnPlane(velocity, normal).magnitude / RideMeter;
            if (m_TileClickPending && speed > 0.12f && m_TileClickCooldown <= 0f)
            {
                if (m_TileAudio != null && m_TileClick != null)
                    m_TileAudio.PlayOneShot(m_TileClick, 0.62f);
                SendSkateHaptic(0.42f, 0.024f);
                m_TileClickPending = false;
                m_TileClickCooldown = 0.035f;
            }
        }

        private bool ProbeTruck(Vector3 wheel, Vector3 velocity, float dt,
            ref (Collider Surface, int Repeat, Vector2Int Coordinate) last)
        {
            if (!TryProbeCopingTile(wheel, velocity, dt, out var surface, out int repeat, out var tile))
            {
                last = default;
                return false;
            }
            return RememberTile(surface, repeat, tile, ref last);
        }

        private bool RememberTile(Collider surface, int repeat, Vector2 tile,
            ref (Collider Surface, int Repeat, Vector2Int Coordinate) last)
        {
            var current = (surface, repeat, Vector2Int.FloorToInt(tile));
            m_TileClickPending |= current != last;
            last = current;
            return true;
        }

        private bool TryReadTile(RaycastHit hit, out int repeat, out Vector2 tile)
        {
            repeat = 0;
            tile = default;
            if (hit.collider == null || !m_TileTriangles.TryGetValue(hit.collider, out var repeats) ||
                (uint)hit.triangleIndex >= (uint)repeats.Length || repeats[hit.triangleIndex] == 0)
                return false;
            Vector2 uv = hit.textureCoord;
            float end = (TransitionBrush.TileBandWidth +
                kTileContactAllowanceMeters * App.METERS_TO_UNITS) / TransitionBrush.kConcreteRepeat;
            if (uv.y < 0f || uv.y > end)
                return false;
            uv.y = Mathf.Min(uv.y, 3f / kDefaultTileRepeat - 0.0001f);
            repeat = repeats[hit.triangleIndex];
            tile = uv * repeat;
            return true;
        }

        private bool TryProbeCopingTile(Vector3 wheel, Vector3 velocity, float dt, out Collider surface, out int repeat, out Vector2 tile)
        {
            surface = null;
            repeat = 0;
            tile = default;
            Vector3 previous = wheel - velocity * dt;
            float rimReach = 0.46f * RideMeter;
            foreach (var lip in m_RampLips)
            {
                if (lip.Surface == null || (lip.TileRows <= 0 && !m_TileTriangles.ContainsKey(lip.Surface)) ||
                    (lip.Bounds.SqrDistance(wheel) >= rimReach * rimReach &&
                    lip.Bounds.SqrDistance(previous) >= rimReach * rimReach))
                    continue;
                float closest = lip.NearestDistance(wheel);
                Vector3 rim = lip.Sample(closest, out _);
                Vector3 inward = lip.Inward(closest);
                if (inward == Vector3.zero)
                    continue;
                float reach = 0.48f * RideMeter;
                Vector3 probe = wheel + inward * (0.14f * RideMeter);
                // A vertical ground ray can skip the face beneath the rim on a near-vertical wall.
                if ((lip.Surface.Raycast(new Ray(probe, -inward), out var hit, reach) && TryReadTile(hit, out repeat, out tile)) ||
                    (lip.Surface.Raycast(new Ray(probe, -inward + Vector3.down * 0.28f), out hit, reach) &&
                     TryReadTile(hit, out repeat, out tile)))
                {
                    surface = hit.collider;
                    return true;
                }
                if (lip.TileRows > 0 && TrySweptTileBand(wheel, previous, rim, inward, RideMeter, out float depth, lip.TileStartBelowLip))
                {
                    float tileSize = 0.15f * RideMeter / lip.TileRows;
                    tile = new Vector2(closest / tileSize, depth / tileSize);
                    repeat = lip.TileRows * 20;
                    surface = lip.Surface;
                    return true;
                }
            }
            return false;
        }

        internal static bool TrySweptTileBand(Vector3 wheel, Vector3 previous, Vector3 rim, Vector3 inward,
            float meter, out float depth, float startBelowLip = 0f)
        {
            float band = 0.15f * meter;
            float current = rim.y - wheel.y - startBelowLip;
            float before = rim.y - previous.y - startBelowLip;
            depth = Mathf.Clamp(current, 0f, band * 0.999f);
            if (Mathf.Min(current, before) > band + kTileContactAllowanceMeters * meter ||
                Mathf.Max(current, before) < -0.025f * meter)
                return false;
            float delta = current - before;
            Vector3 closest = Mathf.Abs(delta) < 0.0001f ? wheel : Vector3.Lerp(previous, wheel, (depth - before) / delta);
            float offset = Vector3.Dot(closest - rim, inward);
            return offset >= -0.045f * meter && offset <= 0.36f * meter;
        }
    }
}
