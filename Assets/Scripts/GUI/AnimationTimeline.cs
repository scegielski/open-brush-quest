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
        private Material m_KeyMaterial;
        private Material m_PlayheadMaterial;
        private Mesh m_Quad;
        private Renderer m_Track;
        private Renderer m_Playhead;
        private readonly List<Renderer> m_Ticks = new();
        private SkaterPoseClip m_Clip;
        private int m_Revision;
        private float m_Time;

        internal Action<float> Seek { get; set; }

        protected override void Awake()
        {
            m_Collider = GetComponent<BoxCollider>();
            RegisterComponent();

            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            m_TrackMaterial = MakeMaterial(shader, new Color(0.43f, 0.55f, 0.66f));
            m_KeyMaterial = MakeMaterial(shader, new Color(0.71f, 0.88f, 0.97f));
            m_PlayheadMaterial = MakeMaterial(shader, new Color(1f, 0.75f, 0.24f));
            // Fixed-size local geometry follows the panel's uniform scale while axis resize only changes positions.
            m_Quad = new Mesh { name = "Animation timeline marker" };
            m_Quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
                new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) };
            m_Quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            m_Quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m_Quad.RecalculateBounds();
            m_Track = MakeMark("Track", m_TrackMaterial, 0);
            m_Playhead = MakeMark("Playhead", m_PlayheadMaterial, 2);
            m_Playhead.enabled = false;
            LayoutTrack();
        }

        internal void SetTrackWidth(float width)
        {
            if (Mathf.Approximately(m_TrackWidth, width))
                return;

            m_TrackWidth = width;
            LayoutTrack();
            LayoutTicks();
            LayoutPlayhead();
        }

        internal void UpdatePosition(SkaterPoseClip clip, int revision, float seconds, int selected)
        {
            if (m_Clip != clip || m_Revision != revision)
            {
                m_Clip = clip;
                m_Revision = revision;
                while (m_Ticks.Count < clip.KeyCount)
                    m_Ticks.Add(MakeMark("Keyframe tick", m_KeyMaterial, 1));
                LayoutTicks();
            }

            for (int i = 0; i < clip.KeyCount; ++i)
            {
                var material = i == selected ? m_PlayheadMaterial : m_KeyMaterial;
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
            SetMark(m_Track, 0f, m_TrackWidth, 0.014f);
        }

        private void LayoutTicks()
        {
            if (m_Clip == null)
                return;
            for (int i = 0; i < m_Ticks.Count; ++i)
            {
                m_Ticks[i].enabled = i < m_Clip.KeyCount;
                if (i < m_Clip.KeyCount)
                    SetMark(m_Ticks[i], TimelineX(m_Clip.KeySeconds(i)), 0.024f, 0.096f);
            }
        }

        private void LayoutPlayhead()
        {
            if (m_Clip == null)
                return;
            m_Playhead.enabled = true;
            SetMark(m_Playhead, TimelineX(m_Time), 0.028f, 0.161f);
        }

        private float TimelineX(float seconds) => (m_Clip.TimelinePosition(seconds) - 0.5f) * m_TrackWidth;

        internal static float SeekFraction(float localX, float trackWidth) =>
            Mathf.Clamp01(localX / trackWidth + 0.5f);

        public override void ButtonPressed(RaycastHit hit) => ButtonHeld(hit);

        public override void ButtonHeld(RaycastHit hit)
        {
            float x = transform.InverseTransformPoint(hit.point).x;
            Seek?.Invoke(SeekFraction(x, m_TrackWidth));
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
            Destroy(m_KeyMaterial);
            Destroy(m_PlayheadMaterial);
        }
    }
}
