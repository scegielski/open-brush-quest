// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private float GrindHeight => 0.025f * RideMeter;
        private float GrindRange => 0.23f * RideMeter;
        private float MinGrindSpeed => 0.85f * RideMeter;

        private sealed class CopingRail
        {
            public readonly Vector3[] Points;
            public readonly float[] Distances;
            public readonly Bounds Bounds;
            public readonly bool Closed;
            public float Length => Distances[Distances.Length - 1];

            public CopingRail(Vector3[] points)
            {
                Points = points;
                Distances = new float[points.Length];
                var bounds = new Bounds(points[0], Vector3.zero);
                for (int i = 1; i < points.Length; ++i)
                {
                    Distances[i] = Distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
                    bounds.Encapsulate(points[i]);
                }

                Bounds = bounds;
                Closed = points.Length > 3 && (points[0] - points[points.Length - 1]).sqrMagnitude < 0.0001f;
            }

            public Vector3 Sample(float distance, out Vector3 tangent)
            {
                int found = System.Array.BinarySearch(Distances, distance);
                int index = Mathf.Clamp(found >= 0 ? found : ~found, 1, Points.Length - 1);
                Vector3 a = Points[index - 1];
                Vector3 b = Points[index];
                tangent = (b - a).normalized;
                return Vector3.Lerp(a, b, Mathf.InverseLerp(Distances[index - 1], Distances[index], distance));
            }
        }

        private readonly List<CopingRail> m_CopingRails = new();
        private CopingRail m_GrindRail;
        private float m_GrindDistance;
        private float m_GrindVelocity;
        private float m_GrindCooldown;
        private float m_RollingSpeed;
        private AudioSource m_RollAudio;
        private AudioSource m_GrindAudio;
        private AudioClip m_RollClip;
        private AudioClip m_GrindClip;

        private void AddCopingRail(Stroke stroke, BrushDescriptor brush, Transform canvas, bool modular)
        {
            var samples = stroke.m_ControlPoints;
            if (samples == null || samples.Length < (modular ? 1 : 2))
                return;

            Vector3[] positions;
            if (modular)
            {
                positions = ModularCopingBrush.GetGrindPath(stroke);
                for (int i = 0; i < positions.Length; ++i)
                    positions[i] = canvas.TransformPoint(positions[i]);
            }
            else
            {
                bool standaloneSteel = TransitionBrush.IsStandaloneSteelCoping(brush);
                if (!standaloneSteel && !TransitionBrush.IsStandalonePoolCoping(brush) &&
                    TransitionBrush.OptionsFor(brush, stroke).Coping == TransitionBrush.CopingKind.None)
                    return;

                var points = new List<Vector3>(samples.Length);
                float steelRadius = standaloneSteel ? TransitionBrush.SteelDiameterInchesFor(stroke) *
                    0.5f * TransitionBrush.UnitsPerInch * stroke.m_BrushScale : 0f;
                foreach (var sample in samples)
                {
                    var point = canvas.TransformPoint(sample.m_Pos + Vector3.up * steelRadius);
                    if (points.Count == 0 || (point - points[points.Count - 1]).sqrMagnitude > 0.000001f)
                        points.Add(point);
                }
                if (points.Count < 2)
                    return;
                positions = points.ToArray();
            }

            m_CopingRails.Add(new CopingRail(positions));
        }

        private bool FindRail(Vector3 position, Vector3 velocity, CopingRail excluded,
            out CopingRail bestRail, out float bestDistance, out float bestVelocity)
        {
            bestRail = null;
            bestDistance = bestVelocity = 0f;
            float bestScore = GrindRange * GrindRange;
            foreach (var rail in m_CopingRails)
            {
                if (rail == excluded || rail.Bounds.SqrDistance(position) > bestScore)
                    continue;
                for (int i = 1; i < rail.Points.Length; ++i)
                {
                    Vector3 start = rail.Points[i - 1];
                    Vector3 segment = rail.Points[i] - start;
                    float length = rail.Distances[i] - rail.Distances[i - 1];
                    if (length < 0.0001f)
                        continue;
                    Vector3 direction = segment / length;
                    float alongSpeed = Vector3.Dot(velocity, direction);
                    if (Mathf.Abs(alongSpeed) < MinGrindSpeed ||
                        Mathf.Abs(alongSpeed) < velocity.magnitude * 0.60f)
                        continue;
                    float along = Mathf.Clamp(Vector3.Dot(position - start, direction), 0f, length);
                    Vector3 offset = position - (start + direction * along);
                    float score = offset.sqrMagnitude;
                    if (offset.y < -0.08f * RideMeter || score >= bestScore)
                        continue;

                    bestScore = score;
                    bestRail = rail;
                    bestDistance = rail.Distances[i - 1] + along;
                    bestVelocity = alongSpeed;
                }
            }
            return bestRail != null;
        }

        private bool TryStartGrind(Vector3 velocity)
        {
            if (Mathf.Abs(m_Steering) > 0.8f || velocity.sqrMagnitude < MinGrindSpeed * MinGrindSpeed ||
                !FindRail(m_Body.position - Vector3.up * GrindHeight, velocity, null,
                    out m_GrindRail, out m_GrindDistance, out m_GrindVelocity))
                return false;
            m_Body.isKinematic = true;
            m_PushTime = 0f;
            AdvanceGrind(0f);
            return true;
        }

        private void AdvanceGrind(float dt)
        {
            Vector3 position = m_GrindRail.Sample(m_GrindDistance, out var tangent);
            m_GrindVelocity += Vector3.Dot(Physics.gravity * RideMeter, tangent) * dt;
            m_GrindVelocity = Mathf.MoveTowards(m_GrindVelocity, 0f, 0.65f * RideMeter * dt);
            float next = m_GrindDistance + m_GrindVelocity * dt;
            if (m_GrindRail.Closed && m_GrindRail.Length > 0f)
                next = Mathf.Repeat(next, m_GrindRail.Length);
            if (next < 0f || next > m_GrindRail.Length)
            {
                position = m_GrindRail.Sample(Mathf.Clamp(next, 0f, m_GrindRail.Length), out tangent);
                if (!FindRail(position, tangent * m_GrindVelocity, m_GrindRail,
                    out var nextRail, out next, out var nextVelocity))
                {
                    ExitGrind(position, tangent, 0f);
                    return;
                }
                m_GrindRail = nextRail;
                m_GrindVelocity = nextVelocity;
            }

            if (Mathf.Abs(m_Steering) > 0.8f || Mathf.Abs(m_GrindVelocity) < 0.35f * RideMeter)
            {
                ExitGrind(position, tangent, m_Steering);
                return;
            }

            m_GrindDistance = next;
            position = m_GrindRail.Sample(next, out tangent);
            m_Body.MovePosition(position + Vector3.up * GrindHeight);
            m_Heading = Vector3.ProjectOnPlane(tangent * Mathf.Sign(m_GrindVelocity), Vector3.up).normalized;
            m_RollingSpeed = 0f;
        }

        private void ExitGrind(Vector3 position, Vector3 tangent, float steer)
        {
            var forward = tangent * Mathf.Sign(m_GrindVelocity);
            var lateral = Vector3.Cross(Vector3.up, forward).normalized;
            m_Body.isKinematic = false;
            m_Body.position = position + Vector3.up * (WheelRadius + 0.055f * RideMeter);
            m_Body.linearVelocity = tangent * m_GrindVelocity + lateral * (steer * 1.25f * RideMeter) +
                Vector3.up * (Mathf.Abs(steer) * 0.65f * RideMeter);
            m_GrindRail = null;
            m_GrindCooldown = 0.3f;
        }

        private void CreateRideAudio(GameObject parent)
        {
            m_RollClip = CreateContactClip(scrape: false);
            m_GrindClip = CreateContactClip(scrape: true);
            m_RollAudio = CreateLoop(parent, m_RollClip);
            m_GrindAudio = CreateLoop(parent, m_GrindClip);
        }

        private AudioSource CreateLoop(GameObject parent, AudioClip clip)
        {
            var source = parent.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.minDistance = RideMeter;
            source.maxDistance = 18f * RideMeter;
            source.volume = 0f;
            return source;
        }

        private static AudioClip CreateContactClip(bool scrape)
        {
            const int sampleRate = 22050;
            var samples = new float[sampleRate];
            var random = new System.Random(scrape ? 45 : 91);
            float smoothedNoise = 0f;
            for (int i = 0; i < samples.Length; ++i)
            {
                float noise = (float)random.NextDouble() * 2f - 1f;
                smoothedNoise = Mathf.Lerp(smoothedNoise, noise, scrape ? 0.12f : 0.055f);
                float t = i / (float)sampleRate;
                float pulse = 0.8f + 0.2f * Mathf.Sin(t * 2f * Mathf.PI * (scrape ? 41f : 53f));
                float fade = Mathf.Clamp01(Mathf.Min(i, samples.Length - 1 - i) / 100f);
                samples[i] = (smoothedNoise * (scrape ? 0.35f : 0.9f) + noise * (scrape ? 0.34f : 0.05f)) *
                    pulse * fade;
            }
            var clip = AudioClip.Create(scrape ? "Skate coping grind" : "Skate wheel roll",
                sampleRate, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void UpdateRideAudio()
        {
            if (m_RollAudio == null)
                return;
            float roll = m_GrindRail == null ? m_RollingSpeed / RideMeter : 0f;
            float grind = m_GrindRail != null ? Mathf.Abs(m_GrindVelocity) / RideMeter : 0f;
            UpdateLoop(m_RollAudio, roll, 0.48f);
            UpdateLoop(m_GrindAudio, grind, 0.32f);
        }

        private static void UpdateLoop(AudioSource source, float speed, float volume)
        {
            float target = Mathf.InverseLerp(0.2f, 7f, speed) * volume;
            source.volume = Mathf.MoveTowards(source.volume, target, 4f * Time.deltaTime);
            source.pitch = Mathf.Lerp(0.7f, 1.65f, Mathf.Clamp01(speed / 9f));
            if (target > 0f && !source.isPlaying)
                source.Play();
            if (source.volume == 0f && source.isPlaying)
                source.Stop();
        }

        private void ReleaseRideEffects()
        {
            m_CopingRails.Clear();
            m_GrindRail = null;
            m_GrindCooldown = m_RollingSpeed = 0f;
            if (m_RollClip != null)
                Destroy(m_RollClip);
            if (m_GrindClip != null)
                Destroy(m_GrindClip);
        }
    }
}
