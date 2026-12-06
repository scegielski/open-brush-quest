// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TiltBrush
{
    internal sealed class BowlFloorCutout
    {
        internal const float HalfExtentMeters = 80f;
        private const float kRefreshInterval = 0.15f;

        private readonly SceneScript m_Scene;
        private readonly List<(PointerManager.ControlPoint[] Samples, TrTransform Pose)> m_Displayed = new();
        private readonly List<(PointerManager.ControlPoint[] Samples, TrTransform Pose)> m_Current = new();
        private SketchMemoryScript m_Memory;
        private int m_LastStrokeCount = -1;
        private bool m_HasCutout;
        private bool m_OutlinesDirty;
        private float m_BaseExtent;
        private float m_NextRefresh;
        private MeshFilter m_Filter;
        private MeshRenderer m_Renderer;
        private Material m_Material;

        internal BowlFloorCutout(SceneScript scene) => m_Scene = scene;

        internal MeshRenderer Renderer => m_Renderer != null && m_Renderer.enabled ? m_Renderer : null;
        internal Mesh Mesh => m_Filter != null ? m_Filter.sharedMesh : null;
        internal Transform Transform => m_Filter != null ? m_Filter.transform : null;

        internal void Refresh(bool immediate = false)
        {
            var memory = SketchMemoryScript.m_Instance;
            var brushes = BrushCatalog.m_Instance;
            if (memory == null || brushes == null)
                return;
            if (m_Memory != memory)
            {
                Unsubscribe();
                m_Memory = memory;
                m_Memory.OperationStackChanged += Invalidate;
                m_Memory.NetworkOperationStackChanged += Invalidate;
                Invalidate();
            }
            if (!immediate && (Time.unscaledTime < m_NextRefresh ||
                (!m_HasCutout && memory.StrokeCount == m_LastStrokeCount)))
                return;

            m_NextRefresh = Time.unscaledTime + kRefreshInterval;
            m_LastStrokeCount = memory.StrokeCount;
            m_HasCutout = false;
            m_Current.Clear();
            foreach (var stroke in memory.GetMemoryList)
            {
                if (!TransitionBrush.HasFloorCutout(stroke) ||
                    !TransitionBrush.IsTransition(brushes.GetBrush(stroke.m_BrushGuid)))
                    continue;
                m_HasCutout = true;
                if (!stroke.IsGeometryEnabled)
                    continue;
                var canvas = stroke.Canvas;
                if (canvas != null && canvas.gameObject.activeInHierarchy)
                    m_Current.Add((stroke.m_ControlPoints, m_Scene.AsScene[canvas.transform]));
            }

            float baseExtent = m_Current.Count > 0
                ? HalfExtentMeters * App.METERS_TO_UNITS / m_Scene.Pose.scale : 0f;
            if ((m_OutlinesDirty && m_Current.Count > 0) || m_BaseExtent != baseExtent || !SameOutlines())
            {
                m_BaseExtent = baseExtent;
                Rebuild();
            }
            m_OutlinesDirty = false;
            if (Transform != null)
            {
                // The calibrated floor keeps the same elevation as in Skater Mode.
                var toScene = m_Scene.AsScene[m_Scene.ActiveCanvas.transform];
                float height = (toScene * (Vector3.up * m_Scene.FloorHeightCanvasUnits)).y;
                Transform.localPosition = Vector3.up * height;
            }
        }

        private void Invalidate()
        {
            m_LastStrokeCount = -1;
            m_NextRefresh = 0f;
            // Some commands write in-place to the original control point array.
            m_OutlinesDirty = true;
        }

        private void Unsubscribe()
        {
            if (m_Memory == null)
                return;
            m_Memory.OperationStackChanged -= Invalidate;
            m_Memory.NetworkOperationStackChanged -= Invalidate;
        }

        private bool SameOutlines()
        {
            if (m_Current.Count != m_Displayed.Count)
                return false;
            for (int i = 0; i < m_Current.Count; i++)
                if (m_Current[i] != m_Displayed[i])
                    return false;
            return true;
        }

        private void Rebuild()
        {
            m_Displayed.Clear();
            m_Displayed.AddRange(m_Current);
            var openings = new List<Vector2[]>(m_Current.Count);
            float extent = 0f;
            foreach (var (samples, pose) in m_Current)
            {
                var contour = BuildContour(samples, pose);
                if (contour.Length < 3)
                    continue;
                openings.Add(contour);
                foreach (var point in contour)
                    extent = Mathf.Max(extent, Mathf.Abs(point.x), Mathf.Abs(point.y));
            }

            var oldMesh = Mesh;
            if (openings.Count > 0)
            {
                if (m_Filter == null)
                    CreateGroundObject();
                float margin = 4f * App.METERS_TO_UNITS;
                float halfExtent = Mathf.Max(m_BaseExtent, extent + margin);
                m_Filter.sharedMesh = BowlFloorMesh.Create(Vector3.zero, halfExtent, openings);
                m_Renderer.enabled = m_Material != null;
            }
            else if (m_Filter != null)
            {
                m_Filter.sharedMesh = null;
                m_Renderer.enabled = false;
            }
            DestroyRuntimeObject(oldMesh);
        }

        // The baked rim can sit well inside the authored control hull.
        internal static Vector2[] BuildContour(PointerManager.ControlPoint[] samples, TrTransform toScene)
        {
            if (samples == null || samples.Length < 4)
                return Array.Empty<Vector2>();

            var rim = new List<Vector2>(samples.Length - 1);
            float tolerance = 0.001f * App.METERS_TO_UNITS;
            float toleranceSquared = tolerance * tolerance;
            // Ignore the seam sample, which repeats the beginning of a closed spline.
            for (int i = 0; i < samples.Length - 1; i++)
            {
                Vector3 position = toScene * samples[i].m_Pos;
                if (!float.IsFinite(position.x) || !float.IsFinite(position.z))
                    return Array.Empty<Vector2>();
                var point = new Vector2(position.x, position.z);
                if (rim.Count == 0 || (rim[^1] - point).sqrMagnitude > toleranceSquared)
                    rim.Add(point);
            }
            if (rim.Count > 1 && (rim[^1] - rim[0]).sqrMagnitude <= toleranceSquared)
                rim.RemoveAt(rim.Count - 1);
            if (rim.Count < 4)
                return rim.ToArray();

            // Simplify both arcs independently since the full loop starts and ends at the same point.
            int opposite = rim.Count / 2;
            rim.Add(rim[0]);
            var simplified = new List<Vector2> { rim[0] };
            var arcs = new Stack<(int First, int Last)>();
            arcs.Push((opposite, rim.Count - 1));
            arcs.Push((0, opposite));
            while (arcs.TryPop(out var arc))
            {
                float maxError = toleranceSquared;
                int split = -1;
                Vector2 chord = rim[arc.Last] - rim[arc.First];
                float lengthSquared = chord.sqrMagnitude;
                for (int i = arc.First + 1; i < arc.Last; i++)
                {
                    Vector2 delta = rim[i] - rim[arc.First];
                    float along = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(delta, chord) / lengthSquared) : 0f;
                    float error = (delta - chord * along).sqrMagnitude;
                    if (error > maxError)
                    {
                        maxError = error;
                        split = i;
                    }
                }
                if (split < 0)
                {
                    simplified.Add(rim[arc.Last]);
                    continue;
                }
                arcs.Push((split, arc.Last));
                arcs.Push((arc.First, split));
            }
            simplified.RemoveAt(simplified.Count - 1);
            return simplified.ToArray();
        }

        private void CreateGroundObject()
        {
            var ground = new GameObject("Bowl ground occlusion") { layer = m_Scene.MainCanvas.gameObject.layer };
            ground.transform.SetParent(m_Scene.transform, false);
            m_Filter = ground.AddComponent<MeshFilter>();
            m_Renderer = ground.AddComponent<MeshRenderer>();
            m_Renderer.shadowCastingMode = ShadowCastingMode.Off;
            m_Renderer.receiveShadows = false;
            m_Renderer.allowOcclusionWhenDynamic = false;
            var shader = Resources.Load<Shader>("SkaterAvatar/BowlGroundOcclusion");
            if (shader != null)
                m_Material = new Material(shader) { name = "Bowl ground depth mask" };
            m_Renderer.sharedMaterial = m_Material;
        }

        internal void Release()
        {
            Unsubscribe();
            DestroyRuntimeObject(Mesh);
            DestroyRuntimeObject(m_Material);
            if (m_Filter != null)
                DestroyRuntimeObject(m_Filter.gameObject);
        }

        private static void DestroyRuntimeObject(Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(target);
            else
                Object.DestroyImmediate(target);
        }
    }
}
