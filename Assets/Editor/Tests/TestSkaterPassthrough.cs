// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace TiltBrush
{
    public class TestSkaterPassthrough
    {
        private const BindingFlags kInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator MarkedNonRideBrushesPassThroughWithoutChangingOpaqueSiblingsOrColliders()
        {
            yield return new EnterPlayMode();
            var owner = new GameObject("Passthrough test");
            owner.SetActive(false);
            var skater = owner.AddComponent<SkaterTool>();
            var strokes = new GameObject("Passthrough test strokes");
            var shader = Resources.Load<Shader>("SkaterAvatar/RampPassthrough");
            var mask = new Material(shader);
            var original = new Material(shader);
            var overlay = new Material(shader);
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.right + Vector3.up, Vector3.up },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };

            void Call(string name, params object[] args) => typeof(SkaterTool).GetMethod(name, kInstance).Invoke(skater, args);
            T Get<T>(string name) => (T)typeof(SkaterTool).GetField(name, kInstance).GetValue(skater);
            MeshRenderer CreateRenderer(GameObject parent, params Material[] materials)
            {
                var source = new GameObject("Stroke mesh", typeof(MeshFilter), typeof(MeshRenderer));
                source.transform.SetParent(parent.transform, false);
                source.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = source.GetComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                return renderer;
            }

            typeof(SkaterTool).GetField("m_RampPassthroughMaterial", kInstance).SetValue(skater, mask);
            try
            {
                const SketchMemoryScript.StrokeFlags passthrough = SketchMemoryScript.StrokeFlags.TransitionPassthroughInSkater;
                var solitary = new GameObject("Solitary stroke with child geometry");
                solitary.transform.SetParent(strokes.transform, false);
                var solitaryRenderer = CreateRenderer(solitary, original);
                var unaffectedRenderer = CreateRenderer(strokes, original);
                Call("RememberStrokeRenderers", solitary, new Stroke { m_Flags = passthrough }, false);
                Call("RememberStrokeRenderers", unaffectedRenderer.gameObject, new Stroke(), false);

                var batchRenderer = CreateRenderer(strokes, original, overlay);
                var batch = batchRenderer.gameObject.AddComponent<Batch>();
                var collision = batchRenderer.gameObject.AddComponent<MeshCollider>();
                collision.sharedMesh = mesh;
                var plain = new BatchSubset { m_ParentBatch = batch, m_iTriIndex = 0, m_nTriIndex = 3, m_Active = true };
                var marked = new BatchSubset { m_ParentBatch = batch, m_iTriIndex = 3, m_nTriIndex = 3, m_Active = true };
                batch.m_Groups = new List<BatchSubset> { plain, marked };
                Call("RememberStrokeRenderers", batchRenderer.gameObject, new Stroke { m_BatchSubset = plain }, false);
                Call("RememberStrokeRenderers", batchRenderer.gameObject,
                    new Stroke { m_BatchSubset = marked, m_Flags = passthrough }, false);

                var registrations = Get<Dictionary<MeshRenderer, List<BatchSubset>>>("m_PassthroughRamps");
                Assert.That(registrations.Keys, Is.EquivalentTo(new[] { solitaryRenderer, batchRenderer }));
                foreach (var (renderer, subsets) in registrations)
                    Call("MaskRampRenderer", renderer, subsets);

                Assert.That(solitaryRenderer.sharedMaterial, Is.SameAs(mask));
                Assert.That(unaffectedRenderer.sharedMaterial, Is.SameAs(original));
                Assert.That(batchRenderer.forceRenderingOff, Is.True);
                Assert.That(collision.sharedMesh, Is.SameAs(mesh));
                var split = batchRenderer.GetComponentsInChildren<MeshRenderer>().Single(renderer => renderer != batchRenderer);
                var splitMesh = split.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(splitMesh.GetTriangles(0), Is.EqualTo(new[] { 0, 2, 3 }));
                Assert.That(splitMesh.GetTriangles(1), Is.EqualTo(new[] { 0, 1, 2 }));
                Assert.That(split.sharedMaterials, Is.EqualTo(new[] { mask, original, overlay }));

                Call("PrepareSkaterOcclusion");
                var occluders = Get<List<(Renderer Renderer, int Slot, bool Passthrough)>>("m_XRayTrack");
                Assert.That(occluders, Is.EquivalentTo(new[]
                {
                    ((Renderer)solitaryRenderer, 0, true), ((Renderer)split, 0, true), ((Renderer)split, 1, false)
                }));
                Call("RestoreRampMaterials");
                Assert.That(solitaryRenderer.sharedMaterial, Is.SameAs(original));
                Assert.That(batchRenderer.forceRenderingOff, Is.False);
                Assert.That(batchRenderer.sharedMaterials, Is.EqualTo(new[] { original, overlay }));
            }
            finally
            {
                Call("RestoreRampMaterials");
                Object.Destroy(owner);
                Object.Destroy(strokes);
                Object.Destroy(mesh);
                Object.Destroy(original);
                Object.Destroy(overlay);
            }
            yield return new ExitPlayMode();
        }
    }
}
