// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    public sealed partial class SlabSculptTool
    {
        private static readonly int kWireColumns = Shader.PropertyToID("_Columns");
        private static readonly int kWireTopVertexCount = Shader.PropertyToID("_TopVertexCount");

        private Material m_WireframeMaterial;
        private MeshFilter m_WireframeFilter;
        private int m_WireframeColumns;
        private int m_WireframeTopVertexCount;

        private void UpdateSculptWireframe(SlabBrush slab)
        {
            if (slab == null || slab.TopRenderVertexCount == 0 ||
                !slab.TryGetComponent<MeshFilter>(out var source) || source.sharedMesh == null)
            {
                HideSculptWireframe();
                return;
            }

            if (m_WireframeFilter == null)
            {
                if (m_WireframeMaterial == null)
                {
                    var shader = Resources.Load<Shader>("Brushes/Basic/Transition/SlabSculptWireframe");
                    if (shader == null)
                        return;
                    m_WireframeMaterial = new Material(shader);
                }
                var overlay = new GameObject("Slab sculpt wireframe");
                m_WireframeFilter = overlay.AddComponent<MeshFilter>();
                var renderer = overlay.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = m_WireframeMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.allowOcclusionWhenDynamic = false;
                m_WireframeTopVertexCount = 0;
            }

            if (m_WireframeFilter.transform.parent != slab.transform)
            {
                m_WireframeFilter.transform.SetParent(slab.transform, false);
                m_WireframeFilter.gameObject.layer = slab.gameObject.layer;
            }
            if (m_WireframeFilter.sharedMesh != source.sharedMesh)
                m_WireframeFilter.sharedMesh = source.sharedMesh;

            if (m_WireframeColumns != slab.Columns || m_WireframeTopVertexCount != slab.TopRenderVertexCount)
            {
                m_WireframeColumns = slab.Columns;
                m_WireframeTopVertexCount = slab.TopRenderVertexCount;
                m_WireframeMaterial.SetInteger(kWireColumns, m_WireframeColumns);
                m_WireframeMaterial.SetInteger(kWireTopVertexCount, m_WireframeTopVertexCount);
            }
            if (!m_WireframeFilter.gameObject.activeSelf)
                m_WireframeFilter.gameObject.SetActive(true);
        }

        private void HideSculptWireframe()
        {
            if (m_WireframeFilter == null || !m_WireframeFilter.gameObject.activeSelf)
                return;
            m_WireframeFilter.gameObject.SetActive(false);
            m_WireframeFilter.transform.SetParent(transform, false);
            m_WireframeFilter.sharedMesh = null;
        }

        private void DestroySculptWireframe()
        {
            if (m_WireframeFilter != null)
                Destroy(m_WireframeFilter.gameObject);
            Destroy(m_WireframeMaterial);
        }
    }
}
