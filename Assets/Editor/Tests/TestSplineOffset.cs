// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TiltBrush
{
    public class TestSplineOffset
    {
        [Test]
        public void TranslationCarriesTheAuthoredCurveAndConstructionPlanes()
        {
            var position = new Vector3(2f, 3f, 4f);
            var rotation = Quaternion.Euler(0f, 45f, 0f);
            var inclinedBase = new Plane(new Vector3(0.3f, 1f, -0.2f).normalized, position);
            var stroke = new StrokeData
            {
                m_ControlPoints = new[]
                {
                    new PointerManager.ControlPoint { m_Pos = position, m_Orient = rotation, m_Pressure = 0.7f },
                    new PointerManager.ControlPoint { m_Pos = position + Vector3.right, m_Orient = rotation }
                },
                m_SplineControlPoints = new[] { TrTransform.TRS(position, rotation, 1.23f) },
                m_Construction = new ConstructionStrokeSettings
                {
                    TranslationOffsetHalfInches = new Vector3Int(2, 0, -2),
                    SurfaceBase = inclinedBase,
                    SampleSurfaceBases = new[] { inclinedBase, default(Plane) },
                    KnotSurfaceBases = new[] { inclinedBase },
                }
            };
            var steps = new Vector3Int(12, -48, 7);
            var translation = (Vector3)steps * (0.5f * TransitionBrush.UnitsPerInch);
            var (points, knots, construction) = FreePaintTool.TranslateSplineData(stroke, steps, 6);

            Assert.That(points[0].m_Pos, Is.EqualTo(position + translation));
            Assert.That(points[0].m_Orient, Is.EqualTo(rotation));
            Assert.That(points[0].m_Pressure, Is.EqualTo(0.7f));
            Assert.That(knots[0].translation, Is.EqualTo(position + translation));
            Assert.That(knots[0].rotation, Is.EqualTo(rotation));
            Assert.That(knots[0].scale, Is.EqualTo(1.23f));
            Assert.That(construction.TranslationOffsetHalfInches, Is.EqualTo(new Vector3Int(14, -48, 5)));
            Assert.That(construction.HasBase, Is.True);
            Assert.That(construction.BaseOffsetHalfInches, Is.EqualTo(-42));
            Assert.That(construction.SurfaceBase.GetDistanceToPoint(position + translation), Is.Zero.Within(1e-5f));
            Assert.That(construction.SampleSurfaceBases[0], Is.EqualTo(construction.SurfaceBase));
            Assert.That(construction.SampleSurfaceBases[1], Is.EqualTo(default(Plane)));
            Assert.That(construction.KnotSurfaceBases[0], Is.EqualTo(construction.SurfaceBase));
            Assert.That(stroke.m_ControlPoints[0].m_Pos, Is.EqualTo(position));
            Assert.That(stroke.m_Construction.HasBase, Is.False);
            Assert.That(stroke.m_Construction.SampleSurfaceBases[0], Is.EqualTo(inclinedBase));
        }

        [Test]
        public void OffsetFollowsSceneAxesWhenTheCanvasIsRotatedAndScaled()
        {
            var stroke = new StrokeData
            {
                m_ControlPoints = new[] { new PointerManager.ControlPoint { m_Orient = Quaternion.identity } },
                m_Construction = new ConstructionStrokeSettings { HasBase = true }
            };
            var canvasFromScene = TrTransform.TRS(new Vector3(2f, 3f, 4f),
                Quaternion.Euler(0f, 90f, 0f), 0.25f);
            var steps = new Vector3Int(2, -2, 0);
            for (int i = 0; i < 8; i++)
            {
                var (points, _, construction) = FreePaintTool.TranslateSplineData(stroke, steps, null, canvasFromScene);
                stroke.m_ControlPoints = points;
                stroke.m_Construction = construction;
            }
            var expected = new Vector3(0f, -2f, -2f) * TransitionBrush.UnitsPerInch;
            Assert.That(Vector3.Distance(stroke.m_ControlPoints[0].m_Pos, expected), Is.LessThan(1e-5f));
            Assert.That(stroke.m_Construction.BaseOffsetHalfInches, Is.EqualTo(-4));
            Assert.That(stroke.m_Construction.TranslationOffsetHalfInches, Is.EqualTo(steps * 8));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TranslationOffsetRoundTripsWithBothSketchFormats(bool embedBrushGuids)
        {
            var stroke = new StrokeData
            {
                m_BrushGuid = Guid.NewGuid(),
                m_Color = Color.gray,
                m_BrushSize = 1f,
                m_BrushScale = 1f,
                m_ControlPoints = new[]
                {
                    new PointerManager.ControlPoint { m_Pos = new Vector3(2f, -4f, 3f), m_Orient = Quaternion.identity },
                    new PointerManager.ControlPoint { m_Pos = new Vector3(2f, -4f, 5f), m_Orient = Quaternion.identity },
                },
                m_Construction = new ConstructionStrokeSettings
                {
                    HasBase = true, BaseOffsetHalfInches = -93,
                    TranslationOffsetHalfInches = new Vector3Int(23, -96, -7),
                },
            };
            var snapshots = new[] { new SketchWriter.AdjustedMemoryBrushStroke { strokeData = stroke } };
            using var bytes = new MemoryStream();
            var groups = new GroupIdMapping();
            List<Guid> brushes = null;
            if (embedBrushGuids)
                SketchWriter.WriteMemory(bytes, snapshots, groups);
            else
                SketchWriter.WriteMemory(bytes, snapshots, groups, out brushes);
            bytes.Position = 0;

            const string scenePath = "Assets/Scenes/Main.unity";
            var scene = SceneManager.GetSceneByPath(scenePath);
            bool openedScene = !scene.isLoaded;
            if (openedScene)
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            var previousApp = App.Instance;
            try
            {
                App.Instance = scene.GetRootGameObjects().Select(root => root.GetComponent<App>()).First(app => app != null);
                var loaded = embedBrushGuids
                    ? SketchWriter.GetStrokes(bytes, allowFastPath: true)
                    : SketchWriter.GetStrokes(bytes, brushes.ToArray(), allowFastPath: true, targetLayer: 0, timestampOffset: 0);
                Assert.That(loaded.Count, Is.EqualTo(1));
                Assert.That(loaded[0].m_Construction, Is.EqualTo(stroke.m_Construction));
                Assert.That(loaded[0].m_ControlPoints[0].m_Pos, Is.EqualTo(stroke.m_ControlPoints[0].m_Pos));
            }
            finally
            {
                App.Instance = previousApp;
                if (openedScene)
                    EditorSceneManager.CloseScene(scene, removeScene: true);
            }
        }

        [Test]
        public void CurveEditHasAnOffsetButton()
        {
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SplinePanel.prefab")
                .GetComponent<SplinePanel>();
            Assert.That(panel, Is.Not.Null);
            var button = new SerializedObject(panel).FindProperty("m_OffsetButton").objectReferenceValue as TextActionButton;
            Assert.That(button, Is.Not.Null);
            Assert.That(button.m_ButtonLabel, Is.EqualTo("Offset"));
        }
    }
}
