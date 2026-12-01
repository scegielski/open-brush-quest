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
        private int m_PreviousBasePlane;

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
            m_PreviousBasePlane = App.Scene.ConstructionPlaneOffsetHalfInches;
            App.Scene.RestoreConstructionPlane(0);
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
            App.Scene.RestoreConstructionPlane(m_PreviousBasePlane);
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
            Assert.That(brush.Raycast(ray, 2, out var hit), Is.True);
            Assert.That(hit.Position.y, Is.EqualTo(heights[4]).Within(0.0001f));
            var stroke = new Stroke { m_Type = Stroke.Type.BrushStroke, m_Object = brush.gameObject };
            float depth = 2f;
            Assert.That(new SplineStrokePicker().TryHitConstructionSurface(stroke, ray, ref depth, out var normal), Is.True);
            Assert.That(Vector3.Distance(ray.GetPoint(depth), hit.Position), Is.LessThan(0.0001f));
            Assert.That(normal.y, Is.GreaterThan(0.9f));
            Assert.That(Mathf.Abs(normal.z), Is.GreaterThan(0.005f));

            var saved = new SlabSculptData { Rows = brush.Rows, Columns = brush.Columns,
                Heights = brush.CopySculptHeights() };
            var denser = Draw(Dimensions(width: 8, grid: 2), path, saved: saved);
            Assert.That(denser.Rows, Is.EqualTo(5));
            Assert.That(denser.Columns, Is.EqualTo(5));
            Assert.That(denser.GetVertex(6).y, Is.EqualTo(0.02f).Within(0.0001f));
            Assert.That(denser.GetVertex(24).y, Is.EqualTo(0.08f).Within(0.0001f));
        }

        [Test]
        public void PointSnappingFindsTheClosestTopEvenAtTheSlabEdge()
        {
            var brush = Draw(Dimensions(width: 8, grid: 4), new[] { Vector3.zero, Vector3.forward * 8 });
            Vector3 cursor = new Vector3(5f, 2f, 4f) * kInch;
            Vector3 edge = new Vector3(4f, 0f, 4f) * kInch;
            Assert.That(brush.TryClosestPointOnTop(cursor, 2f * kInch, out _), Is.False);
            Assert.That(brush.TryClosestPointOnTop(cursor, 3f * kInch, out var point), Is.True);
            Assert.That(Vector3.Distance(point, edge), Is.LessThan(1e-4f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnchoredRampSpanFollowsSculptedSlabAtTheRidingToe(bool bothKnotsAnchored)
        {
            var slab = Draw(Dimensions(width: 16, grid: 4), new[] { Vector3.zero, Vector3.forward * 16 });
            var heights = slab.CopySculptHeights();
            // Raise the middle of the slab more at the riding toe than under the coping.
            for (int column = 0; column < slab.Columns; column++)
                heights[2 * slab.Columns + column] = column * kInch;
            slab.ApplySculptHeights(heights);

            var start = new Vector3(0f, 16f, 1f) * kInch;
            var end = new Vector3(0f, 16f, 15f) * kInch;
            var knots = new[] { TrTransform.T(start), TrTransform.T((start + end) / 2f), TrTransform.T(end) };
            var floor = new Plane(Vector3.up, Vector3.zero);
            var rimMidpoint = new Plane(Vector3.up, Vector3.up * (2f * kInch));
            var knotBases = new[] { floor, bothKnotsAnchored ? rimMidpoint : default, floor };
            var points = new List<PointerManager.ControlPoint>();
            int stride = SplineCurve.SamplesPerSegment;
            for (int i = 0; i <= 2 * stride; i++)
                points.Add(new PointerManager.ControlPoint { m_Pos = Vector3.Lerp(start, end, i / (2f * stride)) });
            var bases = Enumerable.Repeat(floor, points.Count).ToArray();
            bases[stride] = knotBases[1];

            RampSplineTopology.FollowSlabSpans(knots, knotBases, points, bases, new[] { slab },
                new List<SlabBrush>(), TrTransform.identity, closed: false, orientToGeometry: false, floorHeight: 0f,
                (index, plane) => points[index].m_Pos + Vector3.right * (4f * kInch));
            Assert.That(-bases[stride].distance,
                Is.EqualTo((bothKnotsAnchored ? 3f : 0f) * kInch).Within(0.0001f));
            foreach (int adjacent in new[] { stride - 1, stride + 1 })
                Assert.That(Mathf.Abs(bases[adjacent].distance - bases[stride].distance),
                    Is.LessThan(0.25f * kInch));
            Assert.That(knotBases[1], Is.EqualTo(bothKnotsAnchored ? rimMidpoint : default(Plane)));
            Assert.That(bases[0], Is.EqualTo(floor));
            Assert.That(bases[^1], Is.EqualTo(floor));
        }

        [Test]
        public void MovingAnAnchoredKnotResamplesTheSameSlabAtANewHeight()
        {
            var slab = Draw(Dimensions(width: 8, grid: 4), new[] { Vector3.zero, Vector3.forward * 16 });
            var heights = slab.CopySculptHeights();
            for (int row = 0; row < slab.Rows; row++)
                for (int column = 0; column < slab.Columns; column++)
                    heights[row * slab.Columns + column] = row * 3f * kInch;
            slab.ApplySculptHeights(heights);

            var knot = new Vector3(0f, 5f, 1f) * kInch;
            var anchor = new Plane(Vector3.up, Vector3.up * (0.75f * kInch));
            var boundSlab = RampSplineTopology.FindAnchoredSlab(knot, anchor, new[] { slab }, TrTransform.identity);
            Assert.That(boundSlab, Is.SameAs(slab));

            var moved = new Vector3(0f, 5f, 13f) * kInch;
            Assert.That(RampSplineTopology.TryGetSlabSurface(boundSlab, TrTransform.identity, moved, false,
                out var resampled), Is.True);
            Assert.That(-resampled.distance, Is.EqualTo(9.75f * kInch).Within(0.0001f));
            Assert.That(RampSplineTopology.FindAnchoredSlab(moved, resampled, new[] { slab }, TrTransform.identity),
                Is.SameAs(slab));
            Assert.That(RampSplineTopology.TryGetSlabSurface(boundSlab, TrTransform.identity,
                moved + Vector3.right * (6f * kInch), false, out _), Is.False);
        }

        [Test]
        public void SmallSculptBrushAffectsCoarseCellAtOneTenthScale()
        {
            var slab = Draw(Dimensions(width: 144, grid: 48), new[] { Vector3.zero, Vector3.forward * 144 });
            m_Parent.transform.localScale = Vector3.one * 0.1f;
            Vector3 center = slab.transform.TransformPoint(new Vector3(7f, 0f, 24f) * kInch);
            var ray = new Ray(center + Vector3.up, Vector3.down);
            Assert.That(slab.Raycast(ray, 2, out var hit), Is.True);
            Assert.That(Vector3.Distance(hit.Position, center), Is.LessThan(0.0001f));
            for (int i = 0; i < slab.VertexCount; ++i)
                Assert.That(Vector3.Distance(slab.GetVertex(i), slab.transform.InverseTransformPoint(center)),
                    Is.GreaterThan(18f * kInch));

            var tool = m_Parent.AddComponent<SlabSculptTool>();
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var previous = (SlabSculptTool.RadiusInches, SlabSculptTool.StrengthPercent,
                SlabSculptTool.OpacityPercent, SlabSculptTool.Lower);
            try
            {
                SlabSculptTool.RadiusInches = 18f;
                SlabSculptTool.StrengthPercent = SlabSculptTool.OpacityPercent = 100;
                SlabSculptTool.Lower = false;
                var stroke = new Stroke { m_Object = slab.gameObject };
                typeof(SlabSculptTool).GetMethod("StartGesture", instance).Invoke(tool, new object[] { stroke, slab });
                typeof(SlabSculptTool).GetMethod("Paint", instance).Invoke(tool, new object[] { hit, 0.03f });

                var offsets = slab.CopySculptHeights();
                for (int i = 0; i < offsets.Length; ++i)
                {
                    var vertices = hit.Vertices;
                    if (i == vertices.x || i == vertices.y || i == vertices.z)
                        Assert.That(offsets[i], Is.GreaterThan(0f));
                    else
                        Assert.That(offsets[i], Is.Zero);
                }
            }
            finally
            {
                (SlabSculptTool.RadiusInches, SlabSculptTool.StrengthPercent,
                    SlabSculptTool.OpacityPercent, SlabSculptTool.Lower) = previous;
            }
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

        [TestCase("Bank", false, false)]
        [TestCase("Rail", true, false)]
        [TestCase("SteelLedge", true, false)]
        [TestCase("PoolLedge", false, true)]
        public void ObstacleBrushesSweepCollisionSurfacesWithTheStoredWidth(string name, bool steel, bool pool)
        {
            float floor = App.Scene.FloorHeightCanvasUnits;
            var start = Vector3.up * (floor + 24f * kInch);
            Mesh mesh = DrawObstacle(name, 72, start, start + Vector3.forward * (96f * kInch));
            Assert.That(mesh.GetIndexCount(0), Is.GreaterThan(0));
            Assert.That(mesh.bounds.min.y, Is.EqualTo(floor).Within(0.0001f));
            Assert.That(mesh.bounds.max.y, Is.EqualTo(start.y).Within(0.0001f));
            Assert.That(mesh.bounds.max.x, Is.EqualTo((name is "Rail" or "Bank" ? 18f : 36f) * kInch).Within(0.0001f));
            Assert.That(mesh.normals.Any(normal => Vector3.Dot(normal, Vector3.back) > 0.99f), Is.True);
            var regions = new List<Vector4>();
            mesh.GetUVs(1, regions);
            Assert.That(regions.Any(region => region.z > 0.5f), Is.EqualTo(steel));
            Assert.That(mesh.uv.Any(uv => uv.y < 0f), Is.EqualTo(pool));
        }

        [TestCase(48, false)]
        [TestCase(72, true)]
        public void StairWidthSpansTheTreadsAndTheEndPointSetsTheLanding(int width, bool reverse)
        {
            float floor = App.Scene.FloorHeightCanvasUnits;
            Vector3 top = Vector3.up * (floor + 45f * kInch);
            Vector3 landing = new Vector3(0, floor + 24f * kInch, 88f * kInch);
            Mesh mesh = reverse ? DrawObstacle("Stairs", width, landing, top) : DrawObstacle("Stairs", width, top, landing);
            Assert.That(mesh.bounds.size.x / kInch, Is.EqualTo(0.5f * width).Within(0.001f));
            Assert.That(mesh.bounds.size.z / kInch, Is.EqualTo(88f).Within(0.001f));
            Assert.That(mesh.bounds.min.y, Is.GreaterThan(floor));
            var treadVertices = mesh.vertices.Zip(mesh.normals, (vertex, normal) => (vertex, normal))
                .Where(item => item.normal.y > 0.99f).Select(item => item.vertex).ToArray();
            for (int tread = 0; tread < 4; ++tread)
            {
                float height = top.y - tread * 7f * kInch;
                var vertices = treadVertices.Where(vertex => Mathf.Abs(vertex.y - height) < 0.0001f).ToArray();
                Assert.That(vertices.Min(vertex => vertex.z) / kInch, Is.EqualTo(22f * tread).Within(0.001f));
                Assert.That(vertices.Max(vertex => vertex.z) / kInch, Is.EqualTo(22f * (tread + 1)).Within(0.001f));
            }
        }

        [Test]
        public void StairTreadsFollowBendsInTheSpline()
        {
            float floor = App.Scene.FloorHeightCanvasUnits;
            var top = new Vector3(0f, floor + 24f * kInch, 0f);
            var bend = new Vector3(0f, floor + 12f * kInch, 32f * kInch);
            var landing = new Vector3(32f * kInch, floor, 32f * kInch);
            Mesh mesh = DrawObstacle("Stairs", 24, top, bend, landing);
            var treadVertices = mesh.vertices.Zip(mesh.normals, (vertex, normal) => (vertex, normal))
                .Where(item => item.normal.y > 0.99f).Select(item => item.vertex).ToArray();
            Assert.That(treadVertices.Any(vertex => Mathf.Abs(vertex.x - landing.x) < 0.0001f &&
                Mathf.Abs(vertex.y - floor) < 0.0001f &&
                Mathf.Abs(vertex.z - (landing.z + 6f * kInch)) < 0.0001f), Is.True);
            Assert.That(treadVertices.Any(vertex => Mathf.Abs(vertex.z - bend.z) < 6f * kInch &&
                vertex.x < 6f * kInch), Is.True);
        }

        private Mesh DrawObstacle(string name, int width, params Vector3[] path) =>
            DrawObstacle(name, width, default, path);

        private Mesh DrawObstacle(string name, int width, ConstructionStrokeSettings construction, params Vector3[] path)
        {
            var descriptor = AssetDatabase.LoadAssetAtPath<BrushDescriptor>(
                $"Assets/Resources/Brushes/Basic/Transition/{name}.asset");
            Assert.That(descriptor, Is.Not.Null);
            LogAssert.Expect(LogType.Error,
                "Instantiating mesh due to calling MeshFilter.mesh during edit mode. This will leak meshes. Please use MeshFilter.sharedMesh instead.");
            var brush = (ObstacleBrush)BaseBrushScript.Create(m_Parent.transform, TrTransform.T(path[0]),
                descriptor, Color.gray, 1f);
            brush.SetStrokeData(new StrokeData
            {
                m_SlabDimensions = new SlabDimensions { WidthHalfInches = width },
                m_Construction = construction,
                m_ControlPoints = construction.SampleSurfaceBases != null
                    ? path.Select(position => new PointerManager.ControlPoint { m_Pos = position }).ToArray() : null
            });
            for (int i = 1; i < path.Length; ++i)
                brush.UpdatePosition_LS(TrTransform.T(path[i]), 1f);
            brush.ApplyChangesToVisuals();
            var mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            m_Meshes.Add(mesh);
            brush.FinalizeSolitaryBrush();
            return mesh;
        }

        [Test]
        public void GrindCatchRequiresADescendingBoardOverTheEdge()
        {
            Assert.That(SkaterTool.CanLandOnGrindEdge(new Vector3(0.09f, 0.09f, 0f), -0.05f, 1f), Is.True);
            Assert.That(SkaterTool.CanLandOnGrindEdge(new Vector3(0.09f, 0.09f, 0f), 0f, 1f), Is.False);
            Assert.That(SkaterTool.CanLandOnGrindEdge(new Vector3(0f, 0.04f, 0f), 0.01f, 1f), Is.False);
            Assert.That(SkaterTool.CanLandOnGrindEdge(new Vector3(0.15f, 0.02f, 0f), -0.01f, 1f), Is.False);
            Assert.That(SkaterTool.CanLandOnGrindEdge(new Vector3(0f, -0.05f, 0f), -0.01f, 1f), Is.False);
        }

        [Test]
        public void SolidSlabStaysOnTheConstructionPlaneAsTheSurfaceIsSculpted()
        {
            App.Scene.RestoreConstructionPlane(24);
            float plane = App.Scene.ConstructionPlaneCanvasUnits;
            Assert.That(plane - App.Scene.FloorHeightCanvasUnits, Is.EqualTo(12f * kInch).Within(0.0001f));
            var dimensions = Dimensions(width: 8, grid: 4);
            dimensions.ThicknessHalfInches = 8;
            var brush = Draw(dimensions, new[] { Vector3.zero, Vector3.forward * 8f });
            var mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.bounds.min.y, Is.EqualTo(plane).Within(0.0001f));
            Assert.That(mesh.bounds.max.y, Is.EqualTo(plane + 4f * kInch).Within(0.0001f));
            Assert.That(mesh.normals.Any(normal => normal == Vector3.down), Is.True);
            Assert.That(mesh.normals.Any(normal => normal == Vector3.back), Is.True);
            int count = mesh.vertexCount;
            var offsets = new float[brush.VertexCount];
            offsets[0] = 2f * kInch;
            brush.ApplySculptHeights(offsets);
            Assert.That(mesh.vertexCount, Is.EqualTo(count));
            Assert.That(mesh.bounds.min.y, Is.EqualTo(plane).Within(0.0001f));
            Assert.That(mesh.bounds.max.y, Is.EqualTo(plane + 6f * kInch).Within(0.0001f));
        }

        [Test]
        public void HundredFootSlabKeepsItsSixInchSculptGridWithCoping()
        {
            var dimensions = Dimensions(width: 100 * 12, grid: 6);
            var construction = new ConstructionStrokeSettings { HasBase = true, SolidSlab = true };
            for (int edge = 0; edge < 4; ++edge)
                construction.SetSlabEdge(edge, TransitionBrush.CopingKind.Steel);
            var start = Vector3.up * 24f;
            var end = start + Vector3.forward * (100 * 12);
            var points = new[]
            {
                new PointerManager.ControlPoint { m_Pos = start * kInch },
                new PointerManager.ControlPoint { m_Pos = end * kInch },
            };
            Assert.That(SlabBrush.ExceedsBudget(points, dimensions, 1f, false, construction), Is.False);
            Assert.That(SlabBrush.ExceedsBudget(points, Dimensions(100 * 12, 1), 1f, false, construction), Is.True);

            var brush = Draw(dimensions, new[] { start, end }, construction: construction);
            Assert.That(brush.Rows, Is.EqualTo(201));
            Assert.That(brush.Columns, Is.EqualTo(201));
            var mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.bounds.size.x / kInch, Is.GreaterThanOrEqualTo(100 * 12));
            Assert.That(mesh.vertexCount, Is.LessThanOrEqualTo(SlabSculptData.MaxVertices));

            int center = brush.Rows / 2 * brush.Columns + brush.Columns / 2;
            float height = brush.GetVertex(center).y;
            var offsets = new float[brush.VertexCount];
            offsets[center] = kInch;
            brush.ApplySculptHeights(offsets);
            Assert.That(brush.GetVertex(center).y - height, Is.EqualTo(kInch).Within(0.0001f));
            Assert.That(brush.CopingPath(3, out _).Length, Is.EqualTo(brush.Columns));
        }

        [Test]
        public void SkaterCanFollowTheSlabTopButNotItsCollisionWalls()
        {
            var brush = Draw(Dimensions(width: 16, grid: 4),
                new[] { Vector3.up * 20f, new Vector3(0f, 32f, 24f) },
                construction: new ConstructionStrokeSettings { HasBase = true, SolidSlab = true });
            var mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            var collider = brush.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            Physics.SyncTransforms();

            var owner = new GameObject("Slab support test");
            owner.transform.SetParent(m_Parent.transform);
            owner.SetActive(false);
            var skater = owner.AddComponent<SkaterTool>();
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var supports = (Dictionary<Collider, SlabBrush>)typeof(SkaterTool)
                .GetField("m_SlabSupports", instance).GetValue(skater);
            supports.Add(collider, brush);
            var trySurface = typeof(SkaterTool).GetMethod("TryRideSurface", instance);

            bool CanRide(Vector3 localOrigin, Vector3 localDirection)
            {
                var ray = new Ray(brush.transform.TransformPoint(localOrigin),
                    brush.transform.TransformDirection(localDirection));
                float reach = mesh.bounds.size.magnitude + kInch;
                Assert.That(collider.Raycast(ray, out _, reach), Is.True);
                object[] parameters = { collider, ray, reach, default(RaycastHit) };
                return (bool)trySurface.Invoke(skater, parameters);
            }

            Bounds bounds = mesh.bounds;
            float z = Mathf.Lerp(bounds.min.z, bounds.max.z, 0.42f);
            float y = bounds.min.y + bounds.size.y * 0.24f;
            Assert.That(CanRide(new Vector3(kInch, bounds.max.y + kInch, z), Vector3.down), Is.True);
            Assert.That(CanRide(new Vector3(bounds.max.x + kInch, y, z), Vector3.left), Is.False);
            Assert.That(CanRide(new Vector3(kInch, bounds.min.y - kInch, z), Vector3.up), Is.False);
        }

        [Test]
        public void RailUsesSmoothNormalsAndSetsItsFeetBackFromTheEnds()
        {
            float floor = App.Scene.FloorHeightCanvasUnits;
            Vector3 start = Vector3.up * (floor + 24f * kInch);
            Mesh mesh = DrawObstacle("Rail", 48, start, start + Vector3.forward * (96f * kInch));
            var feet = mesh.vertices.Where(vertex => Mathf.Abs(vertex.y - floor) < 0.0001f).ToArray();
            Assert.That(feet.Min(vertex => vertex.z) / kInch, Is.EqualTo(10.5f).Within(0.001f));
            Assert.That(feet.Max(vertex => vertex.z) / kInch, Is.EqualTo(85.5f).Within(0.001f));
            var railNormals = mesh.vertices.Zip(mesh.normals, (vertex, normal) => (vertex, normal))
                .Where(item => Mathf.Abs(item.vertex.z) < 0.0001f && Mathf.Abs(item.normal.z) < 0.0001f)
                .Select(item => item.normal).Distinct();
            Assert.That(railNormals.Count(), Is.GreaterThanOrEqualTo(24));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RailFeetFollowSlabInMiddleOfSpanAndUseBuildPlaneBeyondItsEdges(bool orient)
        {
            float floor = App.Scene.FloorHeightCanvasUnits;
            var slab = Draw(Dimensions(width: 36, grid: 6),
                new[] { new Vector3(0f, floor / kInch + 16f, 24f), new Vector3(0f, floor / kInch + 28f, 72f) });
            var start = new Vector3(0f, floor + 50f * kInch, 0f);
            var end = start + Vector3.forward * (96f * kInch);
            var knots = new[] { TrTransform.T(start), TrTransform.T(end) };
            var knotBases = new List<Plane> { default, default };
            int count = SplineCurve.GetSampleCount(knots.Length, closed: false);
            var samples = Enumerable.Range(0, count).Select(i => new PointerManager.ControlPoint
                { m_Pos = Vector3.Lerp(start, end, i / (float)(count - 1)) }).ToArray();
            var surfaces = new Plane[samples.Length];
            Assert.That(RampSplineTopology.FollowRailSlabSurfaces(knots, knotBases, samples, surfaces, new[] { slab },
                new List<SlabBrush>(), TrTransform.identity, closed: false, orient: orient, reach: 100f * kInch), Is.True);
            Assert.That(surfaces[0].normal, Is.EqualTo(Vector3.zero));
            Assert.That(surfaces[^1].normal, Is.EqualTo(Vector3.zero));
            var middle = surfaces[surfaces.Length / 2];
            Vector3 normal = orient ? new Vector3(0f, 1f, -0.25f).normalized : Vector3.up;
            Assert.That(Vector3.Distance(middle.normal, normal), Is.LessThan(1e-4f));
            Vector3 middleFoot = new(0f, floor + 22f * kInch, 48f * kInch);
            Assert.That(middle.GetDistanceToPoint(middleFoot), Is.Zero.Within(1e-4f));

            var construction = new ConstructionStrokeSettings { SampleSurfaceBases = surfaces };
            Mesh mesh = DrawObstacle("Rail", 48, construction, samples.Select(point => point.m_Pos).ToArray());
            Assert.That(mesh.bounds.max.y, Is.EqualTo(start.y).Within(1e-4f));
            var footVertices = mesh.vertices.Zip(mesh.normals, (vertex, direction) => (vertex, direction)).ToArray();
            var middlePlateBottom = footVertices.Where(item =>
                Mathf.Abs(item.vertex.z - middleFoot.z) < 2f * kInch &&
                // The tube underside also faces down when the plate is horizontal.
                Mathf.Abs(item.vertex.x) > 6f * kInch &&
                Vector3.Distance(item.direction, -normal) < 1e-4f).ToArray();
            Assert.That(middlePlateBottom.Length, Is.EqualTo(4));
            Assert.That(middlePlateBottom.All(item => Mathf.Abs(middle.GetDistanceToPoint(item.vertex)) < 1e-4f), Is.True);
            Assert.That(footVertices.Count(item => Mathf.Abs(item.vertex.y - floor) < 1e-4f &&
                item.direction == Vector3.down), Is.EqualTo(8));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AuthoringRailAgainstSlabLeavesRoomForPosts(bool snapPoints)
        {
            const float slabHeight = 20f;
            var slab = Draw(Dimensions(width: 36, grid: 6),
                new[] { new Vector3(0f, slabHeight, 12f), new Vector3(0f, slabHeight, 72f) });
            var slabs = new[] { slab };
            var contact = new Vector3(0f, slabHeight, 26f) * kInch;
            var rayOrigin = new Vector3(0f, 50f, -25f) * kInch;
            var pointingAtSlab = new Ray(rayOrigin, contact - rayOrigin);
            // The controller's draw depth can end before the slab, or slightly inside it.
            Vector3 start = RampSplineTopology.SnapRailPlacement(pointingAtSlab.GetPoint(12f * kInch),
                TrTransform.identity, slabs, snapPoints, anchorToGeometry: true, pointingAtSlab, 100f * kInch, 2);
            var end = contact + new Vector3(0f, -0.5f, 35f) * kInch;
            end = RampSplineTopology.SnapRailPlacement(end, TrTransform.identity, slabs, snapPoints,
                anchorToGeometry: true, placementRay: null, 100f * kInch, 2);
            Assert.That(Vector3.Distance(start, contact + Vector3.up * (12f * kInch)), Is.LessThan(1e-4f));
            Assert.That(end.y, Is.EqualTo(start.y).Within(1e-4f));
            var heightReference = RampSplineTopology.RailSlabSurface(slabs, TrTransform.identity, start,
                orient: false, 100f * kInch, out var heightSlab);
            Assert.That(heightSlab, Is.SameAs(slab));
            Assert.That(heightReference.GetDistanceToPoint(start) / kInch, Is.EqualTo(12f).Within(0.001f));
            Vector3 raised = start + Vector3.up * (12f * kInch);
            Assert.That(RampSplineTopology.SnapRailPlacement(raised, TrTransform.identity, slabs, snapPoints,
                anchorToGeometry: true, placementRay: null, 100f * kInch, 2), Is.EqualTo(raised));

            var knots = new[] { TrTransform.T(start), TrTransform.T(end) };
            var knotBases = new List<Plane> { default, default };
            int count = SplineCurve.GetSampleCount(knots.Length, closed: false);
            var samples = Enumerable.Range(0, count).Select(i => new PointerManager.ControlPoint
                { m_Pos = Vector3.Lerp(start, end, i / (float)(count - 1)) }).ToArray();
            var surfaces = new Plane[samples.Length];
            Assert.That(RampSplineTopology.FollowRailSlabSurfaces(knots, knotBases, samples, surfaces, slabs,
                new List<SlabBrush>(), TrTransform.identity, closed: false, orient: true, reach: 100f * kInch), Is.True);

            var construction = new ConstructionStrokeSettings { SampleSurfaceBases = surfaces };
            Mesh mesh = DrawObstacle("Rail", 48, construction, samples.Select(point => point.m_Pos).ToArray());
            Assert.That(mesh.bounds.min.y, Is.EqualTo(slabHeight * kInch).Within(1e-4f));
            Assert.That(mesh.bounds.max.y, Is.EqualTo(start.y).Within(1e-4f));
        }

        [Test]
        public void SlabKeepsItsBaseAndBuildsIndependentGrindableEdges()
        {
            App.Scene.RestoreConstructionPlane(24);
            float floor = App.Scene.FloorHeightCanvasUnits;
            var construction = new ConstructionStrokeSettings { HasBase = true, SolidSlab = true, BaseOffsetHalfInches = 4 };
            construction.SetSlabEdge(0, TransitionBrush.CopingKind.Steel);
            construction.SetSlabEdge(2, TransitionBrush.CopingKind.Pool);
            var brush = Draw(Dimensions(width: 16, grid: 4),
                new[] { Vector3.up * 20f, new Vector3(0f, 20f, 24f) }, construction: construction);
            Assert.That(App.Scene.ConstructionBaseFor(null), Is.EqualTo(floor + 12f * kInch).Within(0.0001f));
            var mesh = brush.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.bounds.min.y, Is.EqualTo(floor + 2f * kInch).Within(0.0001f));
            Assert.That(brush.CopingPath(0, out bool steel).Length, Is.GreaterThan(1));
            Assert.That(steel, Is.True);
            Assert.That(brush.CopingPath(2, out bool poolIsSteel).Length, Is.GreaterThan(1));
            Assert.That(poolIsSteel, Is.False);
            Assert.That(brush.CopingPath(1, out _), Is.Empty);
            Assert.That(brush.CopingPath(3, out _), Is.Empty);
            Assert.That(mesh.uv.Any(uv => uv.y < 0f), Is.True);
        }

        private SlabBrush Draw(SlabDimensions dimensions, Vector3[] path, bool closed = false,
            SlabSculptData saved = null, ConstructionStrokeSettings construction = default)
        {
            var descriptor = AssetDatabase.LoadAssetAtPath<BrushDescriptor>(kDescriptor);
            Assert.That(descriptor, Is.Not.Null);
            LogAssert.Expect(LogType.Error,
                "Instantiating mesh due to calling MeshFilter.mesh during edit mode. This will leak meshes. Please use MeshFilter.sharedMesh instead.");
            var brush = (SlabBrush)BaseBrushScript.Create(m_Parent.transform,
                TrTransform.T(path[0] * kInch), descriptor, Color.gray, 1f);
            m_Meshes.Add(brush.GetComponent<MeshFilter>().sharedMesh);
            brush.PreviewClosedSweep = closed;
            brush.SetStrokeData(new StrokeData { m_SlabDimensions = dimensions, m_SlabSculpt = saved, m_Construction = construction });

            for (int i = 1; i < path.Length; i++)
                brush.UpdatePosition_LS(TrTransform.T(path[i] * kInch), 1f);
            brush.ApplyChangesToVisuals();
            brush.FinalizeSolitaryBrush();
            return brush;
        }
    }
}
