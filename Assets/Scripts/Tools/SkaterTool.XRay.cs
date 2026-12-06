// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const int kXRayMaskSize = 640;
        private static readonly int kMaskEyeMatrix = Shader.PropertyToID("_SkaterMaskEyeMatrix");
        private static readonly int kLeftMask = Shader.PropertyToID("_SkaterLeftMask");
        private static readonly int kRightMask = Shader.PropertyToID("_SkaterRightMask");
        private static readonly int kLeftMatrix = Shader.PropertyToID("_SkaterLeftMaskVP");
        private static readonly int kRightMatrix = Shader.PropertyToID("_SkaterRightMaskVP");

        private readonly List<(Renderer Renderer, int Slot)> m_XRayRider = new();
        private readonly List<(Renderer Renderer, int Slot, bool Passthrough)> m_XRayTrack = new();
        private readonly List<Renderer> m_XRayOverlays = new();
        private readonly Dictionary<Material, Material> m_XRayMaterials = new();
        private readonly RenderTexture[] m_XRayEyeMasks = new RenderTexture[2];
        private readonly Matrix4x4[] m_XRayEyeMatrices = new Matrix4x4[2];
        private Material m_XRayMaskMaterial;
        private CommandBuffer m_XRayCommands;
        private bool m_ShowXRayOverlay;

        private void CreateSkaterXRay()
        {
            foreach (var renderer in m_Model.GetComponentsInChildren<Renderer>())
            {
                if (renderer.enabled && renderer.sharedMaterial?.shader.name == "OpenBrush/Skater/PunkSurface")
                    AddXRayRider(renderer);
            }
        }

        private void AddXRayRider(Renderer source)
        {
            var materials = source.sharedMaterials;
            var overlay = new GameObject("Skater X-ray") { layer = source.gameObject.layer };
            overlay.transform.SetParent(source.transform, false);
            Renderer copy;
            if (source is SkinnedMeshRenderer skinned)
            {
                var skin = overlay.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = skinned.sharedMesh;
                skin.bones = skinned.bones;
                skin.rootBone = skinned.rootBone;
                skin.localBounds = skinned.localBounds;
                skin.updateWhenOffscreen = true;
                copy = skin;
            }
            else if (source.TryGetComponent<MeshFilter>(out var mesh))
            {
                overlay.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                copy = overlay.AddComponent<MeshRenderer>();
            }
            else
            {
                Destroy(overlay);
                return;
            }

            for (int i = 0; i < materials.Length; ++i)
            {
                m_XRayRider.Add((source, i));
                Material original = materials[i];
                if (!m_XRayMaterials.TryGetValue(original, out var ghost))
                {
                    ghost = new Material(original) { name = "Skater X-ray", renderQueue = (int)RenderQueue.Transparent + 30 };
                    ghost.SetFloat("_SkaterZWrite", 0f);
                    ghost.SetFloat("_SkaterZTest", (float)CompareFunction.Greater);
                    ghost.EnableKeyword("SKATER_XRAY");
                    m_XRayMaterials.Add(original, ghost);
                }
                materials[i] = ghost;
            }
            copy.sharedMaterials = materials;
            copy.allowOcclusionWhenDynamic = false;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            copy.receiveShadows = false;
            copy.enabled = false;
            m_XRayOverlays.Add(copy);
        }

        private void PrepareSkaterOcclusion()
        {
            foreach (var renderer in m_TrackRenderers)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                    !renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null)
                    continue;
                var materials = renderer.sharedMaterials;
                int submeshes = Mathf.Min(materials.Length, filter.sharedMesh.subMeshCount);
                for (int i = 0; i < submeshes; ++i)
                    m_XRayTrack.Add((renderer, i, m_RampPassthroughMaterial != null &&
                        materials[i] == m_RampPassthroughMaterial));
            }
            // Dirt around an opening occludes both the normal skater and the X-ray silhouette.
            if (m_BowlCollisionFloor != null && App.Scene.BowlFloor.Renderer is MeshRenderer ground)
                m_XRayTrack.Add((ground, 0, true));
        }

        private void UpdateSkaterXRay()
        {
            bool visible = m_XRayOverlays.Count > 0 && m_XRayTrack.Count > 0 && !m_GrabHand.HasValue &&
                ViewpointScript.m_Instance != null && IsSkaterObscured(ViewpointScript.Head.position);
            if (visible)
                visible = DrawSkaterXRayMasks(App.VrSdk.GetVrCamera());
            SetSkaterXRayVisible(visible);
        }

        private void SetSkaterXRayVisible(bool visible)
        {
            if (m_ShowXRayOverlay == visible)
                return;
            m_ShowXRayOverlay = visible;
            foreach (var renderer in m_XRayOverlays)
                renderer.enabled = visible;
        }

        private bool DrawSkaterXRayMasks(Camera camera)
        {
            if (camera == null || !EnsureSkaterXRayMasks())
                return false;

            m_XRayCommands.Clear();
            int eyes = camera.stereoEnabled ? 2 : 1;
            for (int eye = 0; eye < eyes; ++eye)
            {
                var whichEye = (Camera.StereoscopicEye)eye;
                Matrix4x4 view = eyes == 2 ? camera.GetStereoViewMatrix(whichEye) : camera.worldToCameraMatrix;
                Matrix4x4 projection = eyes == 2 ? camera.GetStereoProjectionMatrix(whichEye) : camera.projectionMatrix;
                m_XRayEyeMatrices[eye] = GL.GetGPUProjectionMatrix(projection, true) * view;
                m_XRayCommands.SetRenderTarget(m_XRayEyeMasks[eye]);
                m_XRayCommands.ClearRenderTarget(RTClearFlags.All, Color.clear);
                m_XRayCommands.SetGlobalMatrix(kMaskEyeMatrix, m_XRayEyeMatrices[eye]);
                foreach (var (renderer, slot) in m_XRayRider)
                {
                    if (renderer != null)
                        m_XRayCommands.DrawRenderer(renderer, m_XRayMaskMaterial, slot, 0);
                }
                foreach (var (renderer, slot, passthrough) in m_XRayTrack)
                {
                    if (renderer != null)
                        m_XRayCommands.DrawRenderer(renderer, m_XRayMaskMaterial, slot, passthrough ? 2 : 1);
                }
            }
            Graphics.ExecuteCommandBuffer(m_XRayCommands);

            int right = eyes - 1;
            foreach (var material in m_XRayMaterials.Values)
            {
                material.SetTexture(kLeftMask, m_XRayEyeMasks[0]);
                material.SetTexture(kRightMask, m_XRayEyeMasks[right]);
                material.SetMatrix(kLeftMatrix, m_XRayEyeMatrices[0]);
                material.SetMatrix(kRightMatrix, m_XRayEyeMatrices[right]);
            }
            return true;
        }

        private bool EnsureSkaterXRayMasks()
        {
            if (m_XRayCommands != null)
                return true;
            var shader = Resources.Load<Shader>("SkaterAvatar/SkaterOcclusion");
            if (shader == null)
                return false;
            m_XRayMaskMaterial = new Material(shader);
            m_XRayMaskMaterial.EnableKeyword("SKATER_EXPLICIT_EYE");
            var depth = SystemInfo.IsFormatSupported(GraphicsFormat.D24_UNorm_S8_UInt, GraphicsFormatUsage.Render)
                ? GraphicsFormat.D24_UNorm_S8_UInt : GraphicsFormat.D32_SFloat_S8_UInt;
            var descriptor = new RenderTextureDescriptor(kXRayMaskSize, kXRayMaskSize, GraphicsFormat.R8G8B8A8_UNorm, depth);
            for (int eye = 0; eye < m_XRayEyeMasks.Length; ++eye)
            {
                var mask = new RenderTexture(descriptor) { name = $"Skater X-ray eye {eye}", filterMode = FilterMode.Point };
                m_XRayEyeMasks[eye] = mask;
                if (!mask.Create())
                {
                    ReleaseSkaterXRay();
                    return false;
                }
            }
            m_XRayCommands = new CommandBuffer { name = "Skater X-ray eye masks" };
            return true;
        }

        private bool IsSkaterObscured(Vector3 eye)
        {
            return HasTrackBetween(eye, m_Model.TransformPoint(0f, 0f, 0.31f)) ||
                HasTrackBetween(eye, m_Model.TransformPoint(0f, 0f, -0.31f)) ||
                HasTrackBetween(eye, m_Pelvis.position) ||
                HasTrackBetween(eye, m_Chest.TransformPoint(0f, 0.32f, 0f)) ||
                HasTrackBetween(eye, m_AvatarHead != null ? m_AvatarHead.position : m_Chest.TransformPoint(0f, 0.65f, 0f)) ||
                HasTrackBetween(eye, m_FrontArm.Hand.position) ||
                HasTrackBetween(eye, m_BackArm.Hand.position);
        }

        private bool HasTrackBetween(Vector3 eye, Vector3 target)
        {
            Vector3 direction = target - eye;
            float distance = direction.magnitude - 0.018f * RideMeter;
            if (distance <= 0f)
                return false;

            var ray = new Ray(eye, direction);
            foreach (var surface in m_Track)
            {
                if (surface != null && surface.Raycast(ray, out _, distance))
                    return true;
            }
            return false;
        }

        private void ReleaseSkaterXRay()
        {
            SetSkaterXRayVisible(false);
            m_XRayCommands?.Dispose();
            m_XRayCommands = null;
            for (int eye = 0; eye < m_XRayEyeMasks.Length; ++eye)
            {
                if (m_XRayEyeMasks[eye] == null)
                    continue;
                m_XRayEyeMasks[eye].Release();
                Destroy(m_XRayEyeMasks[eye]);
                m_XRayEyeMasks[eye] = null;
            }
            if (m_XRayMaskMaterial != null)
                Destroy(m_XRayMaskMaterial);
            m_XRayMaskMaterial = null;
            foreach (var material in m_XRayMaterials.Values)
                Destroy(material);
            m_XRayMaterials.Clear();
            m_XRayRider.Clear();
            m_XRayTrack.Clear();
            foreach (var overlay in m_XRayOverlays)
                Destroy(overlay.gameObject);
            m_XRayOverlays.Clear();
        }
    }
}
