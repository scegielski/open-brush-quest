// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private bool m_ShowSkeleton;
        private bool m_SkeletonButtonHeld;
        private (Transform Parent, Transform Child)[] m_BoneLinks;
        private Vector3[] m_BoneVertices;
        private Mesh m_BoneMesh;
        private MeshRenderer m_BoneRenderer;
        private Material m_BoneMaterial;

        private void CreateSkeletonOverlay(Transform[] bones)
        {
            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            if (shader == null)
                return;
            string[] names =
            {
                "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head",
                "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand", "RightShoulder", "RightArm", "RightForeArm", "RightHand",
                "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase"
            };
            var displayed = new HashSet<Transform>();
            foreach (string name in names)
            {
                var bone = FindRigBone(bones, name);
                if (bone != null)
                    displayed.Add(bone);
            }
            var links = new List<(Transform Parent, Transform Child)>();
            foreach (var bone in displayed)
            {
                var parent = bone.parent;
                while (parent != null && !displayed.Contains(parent))
                    parent = parent.parent;
                if (parent != null)
                    links.Add((parent, bone));
            }
            if (links.Count == 0)
                return;

            m_BoneLinks = links.ToArray();
            m_BoneVertices = new Vector3[links.Count * 4];
            var indices = new int[links.Count * 6];
            for (int i = 0; i < links.Count; ++i)
            {
                int v = i * 4;
                int t = i * 6;
                indices[t] = v;
                indices[t + 1] = v + 1;
                indices[t + 2] = v + 2;
                indices[t + 3] = v + 2;
                indices[t + 4] = v + 1;
                indices[t + 5] = v + 3;
            }
            var overlay = new GameObject("Skater skeleton overlay");
            overlay.transform.SetParent(m_Model, false);
            m_BoneMesh = new Mesh { name = "Skater skeleton" };
            m_BoneMesh.MarkDynamic();
            m_BoneMesh.vertices = m_BoneVertices;
            m_BoneMesh.triangles = indices;
            overlay.AddComponent<MeshFilter>().sharedMesh = m_BoneMesh;
            m_BoneRenderer = overlay.AddComponent<MeshRenderer>();
            m_BoneMaterial = new Material(shader) { color = new Color(0.25f, 1f, 0.84f) };
            m_BoneMaterial.SetFloat("_Dashed", 0f);
            m_BoneRenderer.sharedMaterial = m_BoneMaterial;
            m_BoneRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_BoneRenderer.receiveShadows = false;
            m_BoneRenderer.enabled = m_ShowSkeleton && !RampPassthroughActive;
        }

        private void UpdateSkeletonOverlay()
        {
            if (m_BoneRenderer == null)
                return;
            m_BoneRenderer.enabled = m_ShowSkeleton && !RampPassthroughActive;
            if (m_EditingAnimation)
                m_BoneRenderer.enabled = true;
            if (!m_BoneRenderer.enabled)
                return;

            Matrix4x4 toModel = m_Model.worldToLocalMatrix;
            var head = ViewpointScript.m_Instance != null ? ViewpointScript.Head : null;
            Vector3 eye = head != null ? toModel.MultiplyPoint3x4(head.position) : Vector3.forward * 3f;
            for (int i = 0; i < m_BoneLinks.Length; ++i)
            {
                var link = m_BoneLinks[i];
                Vector3 a = toModel.MultiplyPoint3x4(link.Parent.position);
                Vector3 b = toModel.MultiplyPoint3x4(link.Child.position);
                Vector3 across = Vector3.Cross(b - a, eye - (a + b) * 0.5f).normalized * 0.006f;
                int vertex = i * 4;
                m_BoneVertices[vertex] = a - across;
                m_BoneVertices[vertex + 1] = a + across;
                m_BoneVertices[vertex + 2] = b - across;
                m_BoneVertices[vertex + 3] = b + across;
            }
            m_BoneMesh.SetVertices(m_BoneVertices);
            m_BoneMesh.RecalculateBounds();
        }

        private void ReleaseSkeletonOverlay()
        {
            if (m_BoneMesh != null)
                Destroy(m_BoneMesh);
            if (m_BoneMaterial != null)
                Destroy(m_BoneMaterial);
            m_BoneRenderer = null;
        }
    }
}
