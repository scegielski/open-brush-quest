// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const string kOnionEnabledPreference = "Skater.Animation.OnionSkin";
        private const string kOnionOpacityPreference = "Skater.Animation.OnionOpacity";
        private const int kMinOnionOpacity = 10;
        private const int kMaxOnionOpacity = 90;

        private sealed class OnionPose
        {
            internal readonly Transform Root;
            internal readonly Material Material;
            internal readonly List<(Transform Source, Transform Snapshot, SkinnedMeshRenderer Skin, Mesh Mesh)> Parts = new();

            internal OnionPose(Transform stage, string name, Shader shader, Color tint)
            {
                Root = new GameObject(name) { layer = stage.gameObject.layer }.transform;
                Root.SetParent(stage, false);
                Material = new Material(shader) { color = tint };
            }

            internal void AddPart(Renderer source, Mesh sharedMesh)
            {
                var skin = source as SkinnedMeshRenderer;
                var mesh = skin != null ? new Mesh { name = source.name + " onion pose" } : sharedMesh;
                var part = new GameObject(source.name) { layer = Root.gameObject.layer };
                part.transform.SetParent(Root, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = part.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                var materials = new Material[sharedMesh.subMeshCount];
                System.Array.Fill(materials, Material);
                renderer.sharedMaterials = materials;
                Parts.Add((source.transform, part.transform, skin, mesh));
            }

            internal void Capture(Transform model)
            {
                Transform stage = Root.parent;
                Root.localPosition = stage.InverseTransformPoint(model.position);
                Root.localRotation = Quaternion.Inverse(stage.rotation) * model.rotation;
                Root.localScale = Vector3.one * kMeter;
                Quaternion inverse = Quaternion.Inverse(model.rotation);
                float modelScale = model.lossyScale.x;
                foreach (var part in Parts)
                {
                    if (part.Skin != null)
                    {
                        // The snapshot transform applies renderer scale when it draws the baked mesh.
                        part.Skin.BakeMesh(part.Mesh, useScale: true);
                    }
                    part.Snapshot.SetLocalPositionAndRotation(model.InverseTransformPoint(part.Source.position),
                        inverse * part.Source.rotation);
                    part.Snapshot.localScale = part.Source.lossyScale / modelScale;
                }
            }

            internal void SetOpacity(float opacity)
            {
                Color tint = Material.color;
                tint.a = opacity;
                Material.color = tint;
            }

            internal void Dispose()
            {
                foreach (var part in Parts)
                {
                    if (part.Skin != null)
                        Destroy(part.Mesh);
                }
                Destroy(Material);
            }
        }

        private bool m_OnionSkinEnabled;
        private int m_OnionOpacity;
        private Transform m_OnionStage;
        private OnionPose m_PreviousOnionPose;
        private OnionPose m_NextOnionPose;
        private (SkaterAnimation Clip, int Previous, int Next)? m_OnionSource;

        internal (bool Enabled, int Opacity) OnionSkinStatus => (m_OnionSkinEnabled, m_OnionOpacity);

        private void LoadOnionSkinPreferences()
        {
            m_OnionSkinEnabled = PlayerPrefs.GetInt(kOnionEnabledPreference, 0) != 0;
            m_OnionOpacity = Mathf.Clamp(PlayerPrefs.GetInt(kOnionOpacityPreference, 30), kMinOnionOpacity, kMaxOnionOpacity);
        }

        internal void ToggleOnionSkin()
        {
            if (!AnimationControlsAvailable)
                return;
            m_OnionSkinEnabled = !m_OnionSkinEnabled;
            PlayerPrefs.SetInt(kOnionEnabledPreference, m_OnionSkinEnabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal void ChangeOnionOpacity(int change)
        {
            if (!AnimationControlsAvailable)
                return;
            m_OnionOpacity = Mathf.Clamp(m_OnionOpacity + change, kMinOnionOpacity, kMaxOnionOpacity);
            PlayerPrefs.SetInt(kOnionOpacityPreference, m_OnionOpacity);
            PlayerPrefs.Save();
            m_PreviousOnionPose?.SetOpacity(m_OnionOpacity * 0.01f);
            m_NextOnionPose?.SetOpacity(m_OnionOpacity * 0.01f);
        }

        private void CreateOnionSkins(Shader shader)
        {
            m_OnionStage = new GameObject("Onion skin poses") { layer = gameObject.layer }.transform;
            m_OnionStage.SetParent(m_AnimationEditorVisuals.transform, false);
            m_PreviousOnionPose = new OnionPose(m_OnionStage, "Previous pose", shader, new Color(0.22f, 0.69f, 1f));
            m_NextOnionPose = new OnionPose(m_OnionStage, "Next pose", shader, new Color(1f, 0.61f, 0.24f));
            m_PreviousOnionPose.SetOpacity(m_OnionOpacity * 0.01f);
            m_NextOnionPose.SetOpacity(m_OnionOpacity * 0.01f);
            foreach (var renderer in m_Model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!renderer.enabled || renderer.sharedMesh == null)
                    continue;
                m_PreviousOnionPose.AddPart(renderer, renderer.sharedMesh);
                m_NextOnionPose.AddPart(renderer, renderer.sharedMesh);
            }
            foreach (var renderer in m_BoardVisuals.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || !renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null)
                    continue;
                m_PreviousOnionPose.AddPart(renderer, filter.sharedMesh);
                m_NextOnionPose.AddPart(renderer, filter.sharedMesh);
            }
        }

        private void UpdateOnionSkins()
        {
            bool visible = m_OnionSkinEnabled && !m_AnimationEditorPlay;
            if (!visible)
            {
                if (m_OnionStage != null)
                    m_OnionStage.gameObject.SetActive(false);
                return;
            }
            if (m_OnionStage == null)
            {
                var shader = Resources.Load<Shader>("SkaterAvatar/SkaterOnionSkin");
                if (shader == null)
                    return;
                CreateOnionSkins(shader);
            }

            m_OnionStage.SetPositionAndRotation(m_AnimationStage.translation, m_AnimationStage.rotation);
            m_OnionStage.localScale = Vector3.one * m_AnimationStage.scale;
            m_OnionStage.gameObject.SetActive(true);
            int current = m_AnimationEditorFrame;
            int previous = current - 1;
            int next = current + 1;
            if (current < 0)
            {
                var clip = SelectedPoseClip;
                int nearest = clip.NearestKey(m_AnimationEditorClock);
                previous = m_AnimationEditorClock >= clip.KeySeconds(nearest) ? nearest : nearest - 1;
                next = previous + 1;
            }

            var key = (m_SelectedAnimation, previous, next);
            if (m_OnionSource == key)
                return;

            float currentTime = m_AnimationEditorTime;
            float currentClock = m_AnimationEditorClock;
            CaptureOnionKey(m_PreviousOnionPose, previous);
            CaptureOnionKey(m_NextOnionPose, next);
            m_AnimationEditorFrame = current;
            m_AnimationEditorTime = currentTime;
            m_AnimationEditorClock = currentClock;
            m_OnionSource = key;
        }

        private void CaptureOnionKey(OnionPose onion, int key)
        {
            bool available = key >= 0 && key < SelectedPoseClip.KeyCount;
            onion.Root.gameObject.SetActive(available);
            if (!available)
                return;

            m_AnimationEditorFrame = key;
            m_AnimationEditorClock = SelectedPoseClip.KeySeconds(key);
            m_AnimationEditorTime = SelectedPoseClip.KeyPhase(key);
            PoseAnimationPreview();
            onion.Capture(m_Model);
        }

        private void DisposeOnionSkins()
        {
            m_PreviousOnionPose?.Dispose();
            m_NextOnionPose?.Dispose();
            m_PreviousOnionPose = m_NextOnionPose = null;
            if (m_OnionStage != null)
            {
                m_OnionStage.gameObject.SetActive(false);
                Destroy(m_OnionStage.gameObject);
            }
            m_OnionStage = null;
            m_OnionSource = null;
        }
    }
}
