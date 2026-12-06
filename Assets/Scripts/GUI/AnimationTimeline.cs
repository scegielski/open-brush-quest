// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed class AnimationTimeline : UIComponent
    {
        private float m_TrackWidth = 1.52f;
        private Material m_TrackMaterial;
        private Material m_LeadInMaterial;
        private Material m_LeadOutMaterial;
        private Material m_BlendInMaterial;
        private Material m_BlendOutMaterial;
        private Material m_KeyMaterial;
        private Material m_FirstKeyMaterial;
        private Material m_PlayheadMaterial;
        private Mesh m_Quad;
        private Renderer m_Track;
        private Renderer m_LeadIn;
        private Renderer m_LeadOut;
        private Renderer m_BlendIn;
        private Renderer m_BlendOut;
        private Renderer m_BlendInStart;
        private Renderer m_BlendInEnd;
        private Renderer m_BlendOutStart;
        private Renderer m_BlendOutEnd;
        private Renderer m_Playhead;
        private readonly List<Renderer> m_Ticks = new();
        private SkaterPoseClip m_Clip;
        private int m_Revision;
        private float m_Time;
        private Vector2 m_LeadPadding;

        internal static readonly Color BlendInColor = new(0.75f, 0.60f, 1f);
        internal static readonly Color BlendOutColor = new(1f, 0.60f, 0.37f);

        internal Action<float> Seek { get; set; }

        protected override void Awake()
        {
            m_Collider = GetComponent<BoxCollider>();
            RegisterComponent();

            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            m_TrackMaterial = MakeMaterial(shader, new Color(0.43f, 0.55f, 0.66f));
            m_LeadInMaterial = MakeMaterial(shader, new Color(0.49f, 0.34f, 0.76f));
            m_LeadOutMaterial = MakeMaterial(shader, new Color(0.70f, 0.39f, 0.24f));
            m_BlendInMaterial = MakeMaterial(shader, BlendInColor);
            m_BlendOutMaterial = MakeMaterial(shader, BlendOutColor);
            m_KeyMaterial = MakeMaterial(shader, new Color(0.71f, 0.88f, 0.97f));
            m_FirstKeyMaterial = MakeMaterial(shader, new Color(0.42f, 0.94f, 1f));
            m_PlayheadMaterial = MakeMaterial(shader, new Color(1f, 0.75f, 0.24f));
            // Fixed-size local geometry follows the panel's uniform scale while axis resize only changes positions.
            m_Quad = new Mesh { name = "Animation timeline marker" };
            m_Quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
                new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) };
            m_Quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            m_Quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m_Quad.RecalculateBounds();
            m_Track = MakeMark("Clip track", m_TrackMaterial, 0);
            m_LeadIn = MakeMark("Lead-in track", m_LeadInMaterial, 0);
            m_LeadOut = MakeMark("Lead-out track", m_LeadOutMaterial, 0);
            m_BlendIn = MakeMark("Physics to key blend", m_BlendInMaterial, 0);
            m_BlendOut = MakeMark("Key to physics blend", m_BlendOutMaterial, 0);
            m_BlendInStart = MakeMark("Blend in start", m_BlendInMaterial, 1);
            m_BlendInEnd = MakeMark("Blend in end", m_BlendInMaterial, 1);
            m_BlendOutStart = MakeMark("Blend out start", m_BlendOutMaterial, 1);
            m_BlendOutEnd = MakeMark("Blend out end", m_BlendOutMaterial, 1);
            m_Playhead = MakeMark("Playhead", m_PlayheadMaterial, 3);
            m_Playhead.enabled = false;
            LayoutTrack();
        }

        internal float FirstKeyX => m_Clip == null ? 0f : TimelineX(m_Clip.Start);
        internal float LastKeyX => m_Clip == null ? 0f : TimelineX(m_Clip.KeySeconds(m_Clip.LastCoreKey));

        private bool IsEndpoint(int index) => index == m_Clip.FirstCoreKey || index == m_Clip.LastCoreKey;

        internal void SetTrackWidth(float width)
        {
            if (Mathf.Approximately(m_TrackWidth, width))
                return;

            m_TrackWidth = width;
            LayoutTrack();
            LayoutTicks();
            LayoutPlayhead();
        }

        internal void UpdatePosition(SkaterPoseClip clip, int revision, float seconds, int selected, Vector2 leadPadding)
        {
            if (m_Clip != clip || m_Revision != revision || m_LeadPadding != leadPadding)
            {
                m_Clip = clip;
                m_Revision = revision;
                m_LeadPadding = leadPadding;
                LayoutTrack();
                while (m_Ticks.Count < clip.KeyCount)
                    m_Ticks.Add(MakeMark("Keyframe tick", m_KeyMaterial, 2));
                LayoutTicks();
            }

            for (int i = 0; i < clip.KeyCount; ++i)
            {
                var material = i == selected ? m_PlayheadMaterial : IsEndpoint(i) ? m_FirstKeyMaterial : m_KeyMaterial;
                if (m_Ticks[i].sharedMaterial != material)
                    m_Ticks[i].sharedMaterial = material;
            }
            m_Time = seconds;
            LayoutPlayhead();
        }

        private void LayoutTrack()
        {
            var collider = (BoxCollider)m_Collider;
            Vector3 size = collider.size;
            size.x = m_TrackWidth + 0.12f;
            collider.size = size;
            if (m_Clip == null)
            {
                SetMark(m_Track, 0f, m_TrackWidth, 0.025f);
                m_LeadIn.enabled = m_LeadOut.enabled = m_BlendIn.enabled = m_BlendOut.enabled = false;
                m_BlendInStart.enabled = m_BlendInEnd.enabled = m_BlendOutStart.enabled = m_BlendOutEnd.enabled = false;
                return;
            }

            float first = m_Clip.Start;
            float end = m_Clip.Duration;
            LayoutSegment(m_Track, first, end);
            Vector2 blend = m_Clip.BlendTiming;
            Vector2 visibleBlend = Vector2.Min(blend, m_LeadPadding);
            LayoutSegment(m_LeadIn, first - m_LeadPadding.x, first - visibleBlend.x);
            LayoutSegment(m_BlendIn, first - visibleBlend.x, first, 0.055f);
            LayoutSegment(m_BlendOut, end, end + visibleBlend.y, 0.055f);
            LayoutSegment(m_LeadOut, end + visibleBlend.y, end + m_LeadPadding.y);

            // A preview can trim a blend. Mark the real boundary only when its time is visible.
            LayoutBlendBoundary(m_BlendInStart, first - blend.x, visibleBlend.x > 0f && blend.x <= m_LeadPadding.x);
            LayoutBlendBoundary(m_BlendInEnd, first, visibleBlend.x > 0f);
            LayoutBlendBoundary(m_BlendOutStart, end, visibleBlend.y > 0f);
            LayoutBlendBoundary(m_BlendOutEnd, end + blend.y, visibleBlend.y > 0f && blend.y <= m_LeadPadding.y);
        }

        private void LayoutBlendBoundary(Renderer mark, float time, bool visible)
        {
            mark.enabled = visible;
            if (visible)
                SetMark(mark, TimelineX(time), 0.036f, 0.190f);
        }

        private void LayoutSegment(Renderer mark, float first, float last, float height = 0.025f)
        {
            mark.enabled = last > first;
            if (!mark.enabled)
                return;
            float start = TimelineX(first);
            float end = TimelineX(last);
            SetMark(mark, (start + end) * 0.5f, end - start, height);
        }

        private void LayoutTicks()
        {
            if (m_Clip == null)
                return;
            for (int i = 0; i < m_Ticks.Count; ++i)
            {
                m_Ticks[i].enabled = i < m_Clip.KeyCount;
                if (i < m_Clip.KeyCount)
                    SetMark(m_Ticks[i], TimelineX(m_Clip.KeySeconds(i)), IsEndpoint(i) ? 0.041f : 0.024f,
                        IsEndpoint(i) ? 0.143f : 0.096f);
            }
        }

        private void LayoutPlayhead()
        {
            if (m_Clip == null)
                return;
            m_Playhead.enabled = true;
            SetMark(m_Playhead, TimelineX(m_Time), 0.028f, 0.161f);
        }

        private float TimelineX(float seconds) =>
            (TimeFraction(seconds, m_Clip.Duration, m_LeadPadding, m_Clip.Start) - 0.5f) * m_TrackWidth;

        internal static float TimeFraction(float seconds, float end, Vector2 leadPadding, float first = 0f) =>
            Mathf.InverseLerp(first - leadPadding.x, end + leadPadding.y, seconds);

        internal static float TimeAtFraction(float fraction, float end, Vector2 leadPadding, float first = 0f) =>
            Mathf.Lerp(first - leadPadding.x, end + leadPadding.y, fraction);

        internal static float SeekFraction(float localX, float trackWidth) =>
            Mathf.Clamp01(localX / trackWidth + 0.5f);

        public override void ButtonPressed(RaycastHit hit) => ButtonHeld(hit);

        public override void ButtonHeld(RaycastHit hit)
        {
            if (m_Clip == null)
                return;
            float x = transform.InverseTransformPoint(hit.point).x;
            Seek?.Invoke(TimeAtFraction(SeekFraction(x, m_TrackWidth), m_Clip.Duration, m_LeadPadding, m_Clip.Start));
        }

        private static Material MakeMaterial(Shader shader, Color color)
        {
            var material = new Material(shader) { color = color };
            material.SetFloat("_Dashed", 0f);
            return material;
        }

        private Renderer MakeMark(string label, Material material, int order)
        {
            var mark = new GameObject(label) { layer = gameObject.layer };
            mark.transform.SetParent(transform, false);
            mark.AddComponent<MeshFilter>().sharedMesh = m_Quad;
            var renderer = mark.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private static void SetMark(Renderer mark, float x, float width, float height)
        {
            mark.transform.localPosition = new Vector3(x, 0f, 0f);
            mark.transform.localScale = new Vector3(width, height, 1f);
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            Destroy(m_Quad);
            Destroy(m_TrackMaterial);
            Destroy(m_LeadInMaterial);
            Destroy(m_LeadOutMaterial);
            Destroy(m_BlendInMaterial);
            Destroy(m_BlendOutMaterial);
            Destroy(m_KeyMaterial);
            Destroy(m_FirstKeyMaterial);
            Destroy(m_PlayheadMaterial);
        }
    }
}
