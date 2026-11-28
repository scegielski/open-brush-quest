// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TiltBrush
{
    public sealed class TestSlabBrush
    {
        private const string kMainScene = "Assets/Scenes/Main.unity";
        private const string kDescriptor = "Assets/Resources/Brushes/Basic/Transition/Slab.asset";
        private const float kInch = TransitionBrush.UnitsPerInch;
        private readonly List<Mesh> m_Meshes = new();
        private Scene m_Scene;
        private bool m_OpenedScene;
        private App m_PreviousApp;
        private Config m_PreviousConfig;
        private GameObject m_Parent;

        [SetUp]
        public void SetUp()
        {
            m_Scene = SceneManager.GetSceneByPath(kMainScene);
            m_OpenedScene = !m_Scene.isLoaded;
            if (m_OpenedScene)
                m_Scene = EditorSceneManager.OpenScene(kMainScene, OpenSceneMode.Additive);
            m_PreviousApp = App.Instance;
            m_PreviousConfig = Config.m_SingletonState;
            App.Instance = m_Scene.GetRootGameObjects().Select(root => root.GetComponent<App>()).First(app => app != null);
            m_Parent = new GameObject("Slab test canvas");
            Config.m_SingletonState = m_Parent.AddComponent<Config>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_Parent);
            foreach (Mesh mesh in m_Meshes)
                Object.DestroyImmediate(mesh);
            m_Meshes.Clear();
            App.Instance = m_PreviousApp;
            Config.m_SingletonState = m_PreviousConfig;
            if (m_OpenedScene)
                EditorSceneManager.CloseScene(m_Scene, removeScene: true);
        }

        [Test]
        public void SlabOnSelectionCanvasUsesItsConcreteShaderWithSelectionEnabled()
        {
            var descriptor = AssetDatabase.LoadAssetAtPath<BrushDescriptor>(kDescriptor);
            var selectedCanvas = App.Scene.SelectionCanvas.transform;
            LogAssert.Expect(LogType.Error,
                "Instantiating mesh due to calling MeshFilter.mesh during edit mode. This will leak meshes. Please use MeshFilter.sharedMesh instead.");
            var brush = (SlabBrush)BaseBrushScript.Create(selectedCanvas, TrTransform.identity,
                descriptor, Color.gray, 1f);
            m_Meshes.Add(brush.GetComponent<MeshFilter>().sharedMesh);
            try
            {
                var selected = brush.GetComponent<MeshRenderer>().sharedMaterial;
                Assert.That(selected.shader, Is.SameAs(descriptor.Material.shader));
                Assert.That(selected.IsKeywordEnabled("SELECTION_ON"), Is.True);
                Assert.That(descriptor.Material.IsKeywordEnabled("SELECTION_ON"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(brush.gameObject);
            }
        }

        [Test]
        public void OpenGridKeepsBothSpacingsAndUsesPartialEndCells()
        {
            var brush = Draw(Dimensions(width: 10, grid: 4), new[] { Vector3.zero, Vector3.forward * 13 });
            Assert.That(brush.Rows, Is.EqualTo(5));
            Assert.That(brush.Columns, Is.EqualTo(4));
            var along = new[] { 0, 4, 8, 12, 13 };
            var across = new[] { -5, -1, 3, 5 };
            for (int row = 0; row < along.Length; row++)
            {
                for (int column = 0; column < across.Length; column++)
                {
                    Vector3 vertex = brush.GetVertex(row * brush.Columns + column) / kInch;
                    Assert.That(vertex.x, Is.EqualTo(across[column]).Within(0.0001f));
                    Assert.That(vertex.z, Is.EqualTo(along[row]).Within(0.0001f));
                }
            }
            Mesh mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.vertexCount, Is.EqualTo(20));
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo(72));
        }

        [Test]
        public void StationsFollowAccumulatedCurveDistance()
        {
            var brush = Draw(Dimensions(width: 4, grid: 2),
                new[] { Vector3.zero, new Vector3(0, 0, 3), new Vector3(4, 0, 3) });
            var centers = new[] { Vector3.zero, new Vector3(0, 0, 2), new Vector3(1, 0, 3),
                new Vector3(3, 0, 3), new Vector3(4, 0, 3) };
            Assert.That(brush.Rows, Is.EqualTo(centers.Length));
            for (int row = 0; row < centers.Length; row++)
            {
                Vector3 actual = brush.GetVertex(row * brush.Columns + 1);
                Assert.That(Vector3.Distance(actual, centers[row] * kInch), Is.LessThan(0.0001f));
            }
        }

        [Test]
        public void ClosedGridSculptsItsTextureSeamAsOneRow()
        {
            var brush = Draw(Dimensions(width: 2, grid: 4), new[] { Vector3.zero, new Vector3(0, 0, 4),
                new Vector3(4, 0, 4), new Vector3(4, 0, 0), Vector3.zero }, closed: true);
            Assert.That(brush.Rows, Is.EqualTo(4));
            Assert.That(brush.VertexCount, Is.EqualTo(8));
            var heights = new float[brush.VertexCount];
            heights[0] = 0.04f;
            brush.ApplySculptHeights(heights);

            var vertices = brush.GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(vertices.Length, Is.EqualTo(10));
            Assert.That(vertices[0].y, Is.EqualTo(0.04f).Within(0.0001f));
            Assert.That(vertices[brush.VertexCount], Is.EqualTo(vertices[0]));
            Assert.That(vertices[brush.VertexCount + 1], Is.EqualTo(vertices[1]));
        }

        [Test]
        public void SculptOnlyChangesHeightAndResamplesWhenGridChanges()
        {
            var path = new[] { Vector3.zero, Vector3.forward * 8 };
            var brush = Draw(Dimensions(width: 8, grid: 4), path);
            var heights = new float[brush.VertexCount];
            var positions = new Vector3[brush.VertexCount];
            for (int i = 0; i < brush.VertexCount; i++)
            {
                heights[i] = 0.01f * i;
                positions[i] = brush.GetVertex(i);
            }
            brush.ApplySculptHeights(heights);
            var sculpted = brush.GetComponent<MeshFilter>().sharedMesh.vertices;
            for (int i = 0; i < sculpted.Length; i++)
            {
                Assert.That(sculpted[i].x, Is.EqualTo(positions[i].x));
                Assert.That(sculpted[i].y, Is.EqualTo(positions[i].y + heights[i]).Within(0.0001f));
                Assert.That(sculpted[i].z, Is.EqualTo(positions[i].z));
            }

            var ray = new Ray(new Vector3(0, 1, 4 * kInch), Vector3.down);
            Assert.That(brush.Raycast(ray, 2, out Vector3 hit), Is.True);
            Assert.That(hit.y, Is.EqualTo(heights[4]).Within(0.0001f));

            var saved = new SlabSculptData { Rows = brush.Rows, Columns = brush.Columns,
                Heights = brush.CopySculptHeights() };
            var denser = Draw(Dimensions(width: 8, grid: 2), path, saved: saved);
            Assert.That(denser.Rows, Is.EqualTo(5));
            Assert.That(denser.Columns, Is.EqualTo(5));
            Assert.That(denser.GetVertex(6).y, Is.EqualTo(0.02f).Within(0.0001f));
            Assert.That(denser.GetVertex(24).y, Is.EqualTo(0.08f).Within(0.0001f));
        }

        private static SlabDimensions Dimensions(int width, int grid) =>
            new() { WidthHalfInches = width * 2, GridHalfInches = grid * 2 };

        [Test]
        public void SelectedSlabCanBeGrabbedAtItsTransformedSurface()
        {
            var brush = Draw(Dimensions(width: 8, grid: 4), new[] { Vector3.zero, Vector3.forward * 8 });
            brush.ApplySculptHeights(Enumerable.Repeat(1f, brush.VertexCount).ToArray());
            m_Parent.transform.position = new Vector3(7f, 4f, 9f);
            var stroke = new Stroke { m_Object = brush.gameObject };
            var manager = m_Parent.AddComponent<SelectionManager>();
            var selected = new HashSet<Stroke> { stroke };
            typeof(SelectionManager).GetField("m_SelectedStrokes", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, selected);
            Vector3 center = brush.transform.TransformPoint(brush.GetVertex(4));

            Assert.That(manager.IntersectsSelectedSlabs(center, 0.1f), Is.True);
            Assert.That(manager.IntersectsSelectedSlabs(center - Vector3.up, 0.1f), Is.False);
            selected.Clear();
            Assert.That(manager.IntersectsSelectedSlabs(center, 0.1f), Is.False);
        }

        [Test]
        public void ResetClearsOffsetsAndUndoRestoresTheSculpt()
        {
            const float baseHeightInches = 24;
            var brush = Draw(Dimensions(width: 8, grid: 4),
                new[] { Vector3.up * baseHeightInches,
                    Vector3.up * baseHeightInches + Vector3.forward * 8 });
            var heights = new float[brush.VertexCount];
            heights[4] = 0.1f;
            brush.ApplySculptHeights(heights);
            var stroke = new Stroke
            {
                m_Object = brush.gameObject,
                m_SlabSculpt = new SlabSculptData
                {
                    Rows = brush.Rows,
                    Columns = brush.Columns,
                    Heights = heights,
                },
            };
            var reset = new ModifySlabSculptCommand(stroke, null);

            reset.Redo();

            Assert.That(stroke.m_SlabSculpt, Is.Null);
            Assert.That(brush.GetVertex(4).y, Is.EqualTo(baseHeightInches * kInch).Within(0.0001f));

            reset.Undo();

            Assert.That(stroke.m_SlabSculpt.Heights[4], Is.EqualTo(0.1f));
            Assert.That(brush.GetVertex(4).y, Is.EqualTo(baseHeightInches * kInch + 0.1f).Within(0.0001f));
        }

        private SlabBrush Draw(SlabDimensions dimensions, Vector3[] path, bool closed = false,
            SlabSculptData saved = null)
        {
            var descriptor = AssetDatabase.LoadAssetAtPath<BrushDescriptor>(kDescriptor);
            Assert.That(descriptor, Is.Not.Null);
            LogAssert.Expect(LogType.Error,
                "Instantiating mesh due to calling MeshFilter.mesh during edit mode. This will leak meshes. Please use MeshFilter.sharedMesh instead.");
            var brush = (SlabBrush)BaseBrushScript.Create(m_Parent.transform,
                TrTransform.T(path[0] * kInch), descriptor, Color.gray, 1f);
            m_Meshes.Add(brush.GetComponent<MeshFilter>().sharedMesh);
            brush.PreviewClosedSweep = closed;
            brush.SetStrokeData(new StrokeData { m_SlabDimensions = dimensions, m_SlabSculpt = saved });

            for (int i = 1; i < path.Length; i++)
                brush.UpdatePosition_LS(TrTransform.T(path[i] * kInch), 1f);
            brush.ApplyChangesToVisuals();
            brush.FinalizeSolitaryBrush();
            return brush;
        }
    }
}
