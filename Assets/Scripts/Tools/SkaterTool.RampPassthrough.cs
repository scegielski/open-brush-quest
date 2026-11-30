// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private readonly HashSet<MeshRenderer> m_TrackRenderers = new();
        private readonly Dictionary<MeshRenderer, List<BatchSubset>> m_PassthroughRamps = new();
        private readonly Dictionary<MeshRenderer, Material[]> m_ReplacedRampMaterials = new();
        private readonly List<(MeshRenderer Source, bool WasHidden, GameObject Copy, Mesh Mesh)> m_SplitRampRenderers = new();
        private Material m_RampPassthroughMaterial;
        private GameObject m_SkaterPassthroughLayer;

        internal static bool RampPassthroughActive { get; private set; }

        private void RememberTrackRenderer(GameObject source, Stroke stroke, bool isTransition)
        {
            if (!source.TryGetComponent<MeshRenderer>(out var renderer))
                return;
            m_TrackRenderers.Add(renderer);
            if (!isTransition || (stroke.m_Flags & SketchMemoryScript.StrokeFlags.TransitionPassthroughInSkater) == 0)
                return;
            if (!m_PassthroughRamps.TryGetValue(renderer, out var subsets))
            {
                subsets = new List<BatchSubset>();
                m_PassthroughRamps.Add(renderer, subsets);
            }
            if (stroke.m_BatchSubset != null)
                subsets.Add(stroke.m_BatchSubset);
        }

        private void ApplyRampPassthrough()
        {
            if (m_PassthroughRamps.Count == 0 || App.VrSdk == null ||
                App.VrSdk.PassthroughMode == PassthroughMode.None)
                return;

            var shader = Resources.Load<Shader>("SkaterAvatar/RampPassthrough");
            if (shader == null)
                return;

            var scene = SceneSettings.m_Instance;
            if (scene.CurrentEnvironment?.isPassthrough != true && scene.GetDesiredPreset()?.isPassthrough != true)
            {
                var layer = Resources.Load<GameObject>("EnvironmentPrefabs/Passthrough");
                if (layer == null)
                    return;
                m_SkaterPassthroughLayer = Instantiate(layer, m_Simulation.transform);
                m_SkaterPassthroughLayer.name = "Skater ramp passthrough layer";
            }

            RampPassthroughActive = true;
            m_RampPassthroughMaterial = new Material(shader) { name = "Skater ramp passthrough" };
            foreach (var (renderer, marked) in m_PassthroughRamps)
                MaskRampRenderer(renderer, marked);
        }

        private void MaskRampRenderer(MeshRenderer renderer, List<BatchSubset> marked)
        {
            Material[] original = renderer.sharedMaterials;
            if (original.Length == 0)
                return;

            if (marked.Count > 0 && renderer.TryGetComponent<Batch>(out var batch) &&
                batch.m_Groups.Exists(subset => subset.m_Active && !marked.Contains(subset)))
            {
                var sourceMesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                if (sourceMesh == null || !sourceMesh.isReadable || sourceMesh.subMeshCount != 1 || original.Length != 1)
                    return;

                var (opaque, passthrough) = SplitRampIndices(sourceMesh.GetTriangles(0), marked);
                var maskMesh = Instantiate(sourceMesh);
                maskMesh.name = "Split transition render mesh";
                maskMesh.subMeshCount = 2;
                maskMesh.SetTriangles(opaque, 0, false);
                maskMesh.SetTriangles(passthrough, 1, false);

                var copy = new GameObject("Transition passthrough render mesh") { layer = renderer.gameObject.layer };
                copy.transform.SetParent(renderer.transform, false);
                copy.AddComponent<MeshFilter>().sharedMesh = maskMesh;
                var splitRenderer = copy.AddComponent<MeshRenderer>();
                splitRenderer.sharedMaterials = new[] { original[0], m_RampPassthroughMaterial };
                splitRenderer.shadowCastingMode = renderer.shadowCastingMode;
                splitRenderer.receiveShadows = renderer.receiveShadows;
                m_SplitRampRenderers.Add((renderer, renderer.forceRenderingOff, copy, maskMesh));
                renderer.forceRenderingOff = true;
                m_TrackRenderers.Add(splitRenderer);
                return;
            }

            var mask = new Material[original.Length];
            Array.Fill(mask, m_RampPassthroughMaterial);
            m_ReplacedRampMaterials.Add(renderer, original);
            renderer.sharedMaterials = mask;
        }

        internal static (List<int> Opaque, List<int> Passthrough) SplitRampIndices(int[] original, List<BatchSubset> marked)
        {
            marked.Sort((a, b) => a.m_iTriIndex.CompareTo(b.m_iTriIndex));
            var opaque = new List<int>(original.Length);
            var passthrough = new List<int>();
            int start = 0;
            foreach (var subset in marked)
            {
                int end = subset.m_iTriIndex;
                for (int i = start; i < end; ++i)
                    opaque.Add(original[i]);
                start = end + subset.m_nTriIndex;
                for (int i = end; i < start; ++i)
                    passthrough.Add(original[i]);
            }
            for (int i = start; i < original.Length; ++i)
                opaque.Add(original[i]);
            return (opaque, passthrough);
        }

        private void RestoreRampMaterials()
        {
            RampPassthroughActive = false;
            foreach (var (renderer, original) in m_ReplacedRampMaterials)
            {
                if (renderer != null)
                    renderer.sharedMaterials = original;
            }
            foreach (var (source, wasHidden, copy, mesh) in m_SplitRampRenderers)
            {
                if (source != null)
                    source.forceRenderingOff = wasHidden;
                copy.SetActive(false);
                Destroy(copy);
                Destroy(mesh);
            }
            if (m_RampPassthroughMaterial != null)
                Destroy(m_RampPassthroughMaterial);
            if (m_SkaterPassthroughLayer != null)
                Destroy(m_SkaterPassthroughLayer);
            m_RampPassthroughMaterial = null;
            m_SkaterPassthroughLayer = null;
            m_TrackRenderers.Clear();
            m_PassthroughRamps.Clear();
            m_ReplacedRampMaterials.Clear();
            m_SplitRampRenderers.Clear();
        }
    }
}
