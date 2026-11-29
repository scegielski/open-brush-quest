// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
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
    public class TestRampBuilderPanels
    {
        [Test]
        public void SkaterGripReachTracksTheScaledRider()
        {
            float meter = App.METERS_TO_UNITS;
            var fullHeight = Vector3.up * (1.45f * meter);
            Assert.That(SkaterTool.IsNearRider(fullHeight, Vector3.zero, meter), Is.True);
            Assert.That(SkaterTool.IsNearRider(fullHeight, Vector3.zero, 0.5f * meter), Is.False);
            Assert.That(SkaterTool.IsNearRider(fullHeight * 0.5f, Vector3.zero, 0.5f * meter), Is.True);
        }

        [TestCase(0f, 0f, 25f, false, 0f, 0f)]
        [TestCase(20f, 0f, 10f, true, 1f, 0f)]
        [TestCase(0f, -10f, 10f, true, 0f, -1f)]
        [TestCase(0f, 0f, -25f, true, -1f, 0f)]
        public void CalibrationLocatorPointsTowardTheOrigin(float x, float y, float z, bool showsArrow,
            float arrowX, float arrowY)
        {
            bool arrow = PointerManager.TryGetCalibrationArrowDirection(new Vector3(x, y, z), out var direction);
            Assert.That(arrow, Is.EqualTo(showsArrow));
            Assert.That(direction, Is.EqualTo(new Vector2(arrowX, arrowY)));
        }

        [UnityTest]
        public IEnumerator SkaterPushMovesTheBoardWithMainPhysicsDisabled()
        {
            yield return new EnterPlayMode();
            var previousMode = Physics.simulationMode;
            Scene skateScene = SkaterTool.CreatePhysicsScene();
            try
            {
                Physics.simulationMode = SimulationMode.Script;
                var root = new GameObject("Skater test");
                SceneManager.MoveGameObjectToScene(root, skateScene);
                var tool = root.AddComponent<SkaterTool>();
                var floor = new GameObject("Floor", typeof(BoxCollider));
                floor.transform.SetParent(root.transform, false);
                floor.transform.position = Vector3.down * 0.5f;
                var ground = floor.GetComponent<BoxCollider>();
                ground.size = new Vector3(100f, 1f, 100f);
                var board = new GameObject("Board", typeof(SphereCollider), typeof(Rigidbody));
                board.transform.SetParent(root.transform, false);
                board.transform.position = Vector3.up * (0.09f * App.METERS_TO_UNITS);
                board.GetComponent<SphereCollider>().radius = board.transform.position.y;
                var body = board.GetComponent<Rigidbody>();
                body.useGravity = false;

                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SkaterTool);
                type.GetField("m_SkatePhysics", instance).SetValue(tool, skateScene.GetPhysicsScene());
                type.GetField("m_Body", instance).SetValue(tool, body);
                type.GetField("m_Heading", instance).SetValue(tool, Vector3.forward);
                type.GetField("m_RequestedPush", instance).SetValue(tool, true);
                type.GetField("m_InputFrame", instance).SetValue(tool, Time.frameCount);
                var track = (System.Collections.Generic.List<Collider>)type.GetField("m_Track", instance).GetValue(tool);
                track.Add(ground);
                Physics.SyncTransforms();

                type.GetMethod("FixedUpdate", instance).Invoke(tool, null);

                Assert.That(skateScene.GetPhysicsScene(), Is.Not.EqualTo(Physics.defaultPhysicsScene));
                Assert.That(body.linearVelocity.z, Is.GreaterThan(0f));
                Assert.That(body.position.z, Is.GreaterThan(0f));
                Assert.That(Physics.simulationMode, Is.EqualTo(SimulationMode.Script));

                var railClass = type.GetNestedType("CopingRail", BindingFlags.NonPublic);
                var railStart = Vector3.up * 4f;
                var rail = System.Activator.CreateInstance(railClass, new object[] {
                    new[] { railStart, railStart + Vector3.forward * 30f }
                });
                var rails = (IList)type.GetField("m_CopingRails", instance).GetValue(tool);
                rails.Add(rail);
                body.position = railStart + Vector3.up * 0.25f + Vector3.forward;
                body.linearVelocity = Vector3.forward * 20f;
                var step = type.GetMethod("FixedUpdate", instance);
                step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.True, "The board should lock onto nearby coping");
                step.Invoke(tool, null);
                Assert.That(body.position.z, Is.GreaterThan(1f));

                type.GetField("m_Steering", instance).SetValue(tool, 1f);
                step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False, "Steering away should release the board");
                Assert.That(body.linearVelocity.z, Is.GreaterThan(0f));

                type.GetField("m_SceneScale", instance).SetValue(tool, 0.5f);
                var controller = new GameObject("Grip controller").transform;
                controller.SetParent(root.transform, false);
                controller.position = body.position + Vector3.up;
                var carriedPosition = body.position + new Vector3(8f, -15f, 2f);
                type.GetMethod("PickUp", instance).Invoke(tool, new object[] { UnityEngine.XR.XRNode.LeftHand, controller });
                Assert.That(body.isKinematic, Is.True);
                Assert.That(body.detectCollisions, Is.False);
                controller.position += new Vector3(8f, -15f, 2f);
                type.GetMethod("Carry", instance).Invoke(tool, new object[] { controller });
                Assert.That(Vector3.Distance(body.position, carriedPosition), Is.LessThan(0.001f));
                type.GetMethod("Drop", instance).Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False);
                Assert.That(body.detectCollisions, Is.True);
                Assert.That(body.position.x, Is.EqualTo(carriedPosition.x).Within(0.001f));
                Assert.That(body.position.y, Is.EqualTo(0.05f * App.METERS_TO_UNITS).Within(0.001f));
                Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Physics.simulationMode = previousMode;
                SceneManager.UnloadSceneAsync(skateScene);
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void SnapSettingsPanelHasIndependentShowGridButton()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SnapSettingsPanel.prefab");
            var panel = prefab.GetComponent<SnapSettingsPanel>();
            var fields = new SerializedObject(panel);
            var grid = (TextActionButton)fields.FindProperty("m_ShowGridButton").objectReferenceValue;
            var height = (TextActionButton)fields.FindProperty("m_ShowHeightButton").objectReferenceValue;
            var calibrate = (TextActionButton)fields.FindProperty("m_CalibrationButton").objectReferenceValue;

            Assert.That(grid.m_ButtonLabel, Is.EqualTo("Show Grid"));
            Assert.That(grid.transform.localPosition.y, Is.EqualTo(height.transform.localPosition.y));
            Assert.That(grid.transform.localPosition.x,
                Is.InRange(calibrate.transform.localPosition.x, height.transform.localPosition.x));
            var call = new SerializedObject(grid).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
            Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(SnapSettingsPanel.ToggleShowGrid)));
        }

        [Test]
        public void SnapDefaultsOffWithOneInchFloorGridSpacing()
        {
            var owner = new GameObject("Snap settings test");
            owner.SetActive(false);
            try
            {
                var selection = owner.AddComponent<SelectionManager>();
                Assert.That(selection.CurrentSnapGridIndex, Is.Zero);
                Assert.That(selection.CurrentSnapAngleIndex, Is.Zero);
                Assert.That(selection.ConfiguredSnappingGridSize, Is.EqualTo(TransitionBrush.UnitsPerInch));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void QuestRegistersOneToolsPanelPerModeAndLeavesRemovedPanelsDisabled()
        {
            const string path = "Assets/Scenes/Main.unity";
            Scene scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

            try
            {
                var manager = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<PanelManager>(true)).Single();
                SerializedProperty map = new SerializedObject(manager).FindProperty("m_PanelMap");
                var registered = Enumerable.Range(0, map.arraySize)
                    .Select(map.GetArrayElementAtIndex)
                    .Where(entry => entry.FindPropertyRelative("m_ModeQuest").boolValue)
                    .Select(entry => (Entry: entry, Prefab:
                        (GameObject)entry.FindPropertyRelative("m_PanelPrefab").objectReferenceValue))
                    .Where(item => item.Prefab != null)
                    .ToDictionary(item => System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(item.Prefab)),
                        item => item.Entry);

                Assert.That(registered.Keys, Does.Contain("ToolsPanel").And.Contain("AdvancedToolsPanel"));
                Assert.That(registered["ToolsPanel"].FindPropertyRelative("m_Basic").boolValue, Is.True);
                Assert.That(registered["ToolsPanel"].FindPropertyRelative("m_Advanced").boolValue, Is.False);
                Assert.That(registered["AdvancedToolsPanel"].FindPropertyRelative("m_Basic").boolValue, Is.False);
                Assert.That(registered["AdvancedToolsPanel"].FindPropertyRelative("m_Advanced").boolValue, Is.True);

                foreach (string retired in new[] { "ExtraPanel", "BackdropPanel", "ReferencePanel", "IcosaPanel",
                    "CameraPanel", "CameraPathPanel", "LayersPanel" })
                    Assert.That(registered.Keys, Does.Not.Contain(retired));
                foreach (string retained in new[] { "LightsPanel", "GuideToolsPanel", "SnapSettingsPanel",
                    "SplinePanel", "TransitionSettingsPanel", "ModularCopingPanel", "BrushesPanel_Mobile",
                    "SketchbookPanel_Mobile" })
                    Assert.That(registered.Keys, Does.Contain(retained));
                foreach (string dock in new[] { "SnapSettingsPanel", "GuideToolsPanel", "LightsPanel" })
                {
                    Assert.That(registered[dock].FindPropertyRelative("m_Basic").boolValue, Is.True, dock);
                    Assert.That(registered[dock].FindPropertyRelative("m_Advanced").boolValue, Is.True, dock);
                }
            }
            finally
            {
                if (opened)
                    EditorSceneManager.CloseScene(scene, removeScene: true);
            }
        }

        [TestCase("ColorPickerPanel", 0f)]
        [TestCase("BrushesPanel_Mobile", 120f)]
        [TestCase("ToolsPanel", 240f)]
        [TestCase("AdvancedToolsPanel", 240f)]
        public void QuestCarouselResetsDockedMainPanelsToTheSameHeight(string prefabName, float expectedAngle)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Panels/{prefabName}.prefab");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                var panel = instance.GetComponent<BasePanel>();
                InitializeWandAttachment(panel);
                panel.m_Fixed = true;
                panel.m_WandAttachYOffset = panel.m_WandAttachYOffset_Target = panel.m_WandAttachYOffset_Stable = 1.4f;
                panel.m_WandAttachAngle = expectedAngle + 120f;

                PanelManager.AlignMobileCarouselPanel(panel);

                Assert.That(panel.m_WandAttachYOffset, Is.Zero);
                Assert.That(panel.m_WandAttachYOffset_Target, Is.Zero);
                Assert.That(panel.m_WandAttachYOffset_Stable, Is.Zero);
                Assert.That(panel.m_WandAttachAngle, Is.EqualTo(expectedAngle));
                panel.m_WandAttachYOffset = 1f;
                panel.ResetPanelToInitialPosition();
                Assert.That(panel.m_WandAttachYOffset, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [TestCase("SplinePanel", "AdvancedToolsPanel")]
        [TestCase("SplinePanel", "ToolsPanel")]
        [TestCase("SnapSettingsPanel", "AdvancedToolsPanel")]
        [TestCase("GuideToolsPanel", "AdvancedToolsPanel")]
        [TestCase("LightsPanel", "AdvancedToolsPanel")]
        [TestCase("TransitionSettingsPanel", "BrushesPanel_Mobile")]
        [TestCase("ModularCopingPanel", "BrushesPanel_Mobile")]
        public void QuestCarouselKeepsClearanceAboveEachFace(string upperName, string lowerName)
        {
            var upperPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Panels/{upperName}.prefab");
            var lowerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Panels/{lowerName}.prefab");
            GameObject upperInstance = Object.Instantiate(upperPrefab);
            GameObject lowerInstance = Object.Instantiate(lowerPrefab);
            try
            {
                var upper = upperInstance.GetComponent<BasePanel>();
                var lower = lowerInstance.GetComponent<BasePanel>();
                foreach (var panel in new[] { upper, lower })
                {
                    InitializeWandAttachment(panel);
                    panel.m_Fixed = true;
                    panel.m_WandAttachAngle = 0f;
                    panel.m_WandAttachYOffset = 0f;
                    PanelManager.AlignMobileCarouselPanel(panel);
                }

                Assert.That(upper.m_WandAttachAngle, Is.EqualTo(lower.m_WandAttachAngle));
                Assert.That(upper.m_WandAttachYOffset_Stable, Is.EqualTo(upper.m_WandAttachYOffset));
                float centerSpacing = upper.m_WandAttachYOffset - lower.m_WandAttachYOffset;
                Assert.That(centerSpacing, Is.GreaterThan(upper.m_WandAttachHalfHeight + lower.m_WandAttachHalfHeight));
                float visibleGap = centerSpacing - HighlightedColliderEdge(upper, above: false) -
                    HighlightedColliderEdge(lower, above: true);
                Assert.That(visibleGap, Is.InRange(0.1f, 0.5f));
            }
            finally
            {
                Object.DestroyImmediate(upperInstance);
                Object.DestroyImmediate(lowerInstance);
            }
        }

        private static void InitializeWandAttachment(BasePanel panel) =>
            panel.SetInitialWandAttachPlacement(panel.m_WandAttachAngle, panel.m_WandAttachYOffset);

        private static float HighlightedColliderEdge(BasePanel panel, bool above)
        {
            var properties = new SerializedObject(panel);
            var collider = (BoxCollider)properties.FindProperty("m_Collider").objectReferenceValue;
            float scale = properties.FindProperty("m_GazeHighlightScaleMultiplier").floatValue;
            return (collider.size.y * 0.5f + (above ? collider.center.y : -collider.center.y)) * scale;
        }

        [Test]
        public void FrameTimingReadoutClearsColorPanelAndShowsAppHeadroom()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/ColorPickerPanel.prefab");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                var timing = instance.GetComponentInChildren<CarouselFrameTiming>(true);
                Assert.That(timing, Is.Not.Null);
                var text = timing.GetComponent<TMPro.TextMeshPro>();
                Assert.That(text, Is.Not.Null);
                Assert.That(text.font, Is.Not.Null);
                Assert.That(text.transform.parent, Is.EqualTo(instance.transform));
                Assert.That(timing.GetComponent<Collider>(), Is.Null);
                Assert.That(text.raycastTarget, Is.False);
                float bottom = text.rectTransform.localPosition.y +
                    text.rectTransform.rect.yMin * text.rectTransform.localScale.y;
                Assert.That(bottom, Is.GreaterThan(HighlightedColliderEdge(
                    instance.GetComponent<BasePanel>(), above: true)));

                timing.UpdateReadout(4.2f, 2.1f, 72f);
                Assert.That(text.text, Is.EqualTo("CPU 4.2 ms   GPU 2.1 ms\nApp headroom ~9.7 ms"));
                timing.UpdateReadout(float.NaN, 12.5f, 90f);
                Assert.That(text.text, Is.EqualTo("GPU 12.5 ms\nGPU margin ~-1.4 ms"));
                timing.UpdateReadout(2.5f, 0f, float.NaN);
                Assert.That(text.text, Is.EqualTo("CPU 2.5 ms\nHeadroom unavailable"));
                timing.UpdateReadout(0f, float.NaN, 72f);
                Assert.That(text.text, Is.EqualTo("Frame timing unavailable"));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [TestCase("ToolsPanel")]
        [TestCase("AdvancedToolsPanel")]
        public void ToolsGridIncludesSculptInOrder(string prefabName)
        {
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Prefabs/Panels/{prefabName}.prefab");
            var buttons = panel.GetComponentsInChildren<BaseButton>(true);
            var grid = new[]
            {
                "Button_Draw", "Button_Selection", "Button_Eraser",
                "SnapSettings", "Guides", "Lights", "Button_Sculpt", "Button_Skater",
            };
            const float columnSpacing = 0.36f;
            const float rowSpacing = 0.44f;
            var iconParent = buttons.Single(button => button.name == "Button_Eraser").transform.parent;
            var gridButtons = buttons.Where(button => button.transform.parent == iconParent).ToArray();
            Assert.That(gridButtons.Select(button => button.name), Is.EqualTo(grid));
            for (int slot = 0; slot < grid.Length; ++slot)
            {
                string name = grid[slot];
                var button = gridButtons[slot];
                Assert.That(button.gameObject.activeSelf, Is.True, name);
                var expected = new Vector3(columnSpacing * (slot % 4 - 1.5f), rowSpacing * (0.5f - slot / 4), 0.05f);
                Assert.That(Vector3.Distance(button.transform.localPosition, expected), Is.LessThan(0.0001f), name);
                var collider = button.GetComponentInChildren<BoxCollider>();
                Assert.That(collider, Is.Not.Null, name);
                var hitSize = Vector3.Scale(collider.size, button.transform.localScale);
                Assert.That(hitSize.x, Is.LessThan(columnSpacing), name);
                Assert.That(hitSize.y, Is.LessThan(rowSpacing), name);
            }
        }

        [TestCase("ToolsPanel", "Draw", "ControllerPadSplineCreate", -0.54f, 0.22f, nameof(RampToolsPanel.StartDrawing))]
        [TestCase("AdvancedToolsPanel", "Draw", "ControllerPadSplineCreate", -0.54f, 0.22f, nameof(RampToolsPanel.StartDrawing))]
        [TestCase("ToolsPanel", "Sculpt", "ToolSlabSculpt", 0.18f, -0.22f, nameof(RampToolsPanel.StartSculpting))]
        [TestCase("AdvancedToolsPanel", "Sculpt", "ToolSlabSculpt", 0.18f, -0.22f, nameof(RampToolsPanel.StartSculpting))]
        [TestCase("ToolsPanel", "Skater", "ToolSkater", 0.54f, -0.22f, nameof(RampToolsPanel.StartSkating))]
        [TestCase("AdvancedToolsPanel", "Skater", "ToolSkater", 0.54f, -0.22f, nameof(RampToolsPanel.StartSkating))]
        public void ToolsActionButtonStartsTool(string prefabName, string action, string image, float x, float y, string method)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Panels/{prefabName}.prefab");
            var panel = prefab.GetComponent<RampToolsPanel>();
            Assert.That(panel, Is.Not.Null);
            var button = prefab.GetComponentsInChildren<ActionButton>(true).Single(item => item.name == $"Button_{action}");
            var eraser = prefab.GetComponentsInChildren<BaseButton>(true).Single(item => item.name == "Button_Eraser");
            Assert.That(new SerializedObject(panel).FindProperty($"m_{action}Button").objectReferenceValue, Is.EqualTo(button));
            Assert.That(button.gameObject.activeSelf, Is.True);
            Assert.That(button.enabled, Is.True);
            Assert.That(button.transform.parent, Is.EqualTo(eraser.transform.parent));
            Assert.That(Vector3.Distance(button.transform.localPosition, new Vector3(x, y, 0.05f)), Is.LessThan(0.0001f));

            var serializedButton = new SerializedObject(button);
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Textures/{image}.png");
            Assert.That(icon, Is.Not.Null);
            Assert.That(serializedButton.FindProperty("m_ButtonTexture").objectReferenceValue, Is.EqualTo(icon));
            var calls = serializedButton.FindProperty("m_Action.m_PersistentCalls.m_Calls");
            Assert.That(calls.arraySize, Is.EqualTo(1));
            var call = calls.GetArrayElementAtIndex(0);
            Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
            Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(method));
            Assert.That(call.FindPropertyRelative("m_CallState").intValue, Is.EqualTo((int)UnityEngine.Events.UnityEventCallState.RuntimeOnly));
        }

        [Test]
        public void SplineActionsUseIconsWithTooltipsAndKeepTheirCallbacks()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SplinePanel.prefab");
            var panel = prefab.GetComponent<SplinePanel>();
            var serialized = new SerializedObject(panel);
            var actions = serialized.FindProperty("m_Actions");
            var icons = new[]
            {
                "SplineEditMoveRotate", "SplineEditAppend", "SplineEditInsert", "SplineEditDelete",
                "SplineEditDeckDepth", "SplineEditLoopOpen", "SplineEditNewSpline", "SplineEditSelectCurve",
                "ControllerPadSplineCreate"
            };
            Assert.That(actions.arraySize, Is.EqualTo(icons.Length));
            for (int i = 0; i < icons.Length; ++i)
            {
                var button = actions.GetArrayElementAtIndex(i).objectReferenceValue;
                Assert.That(button, Is.TypeOf<ActionButton>(), icons[i]);
                var fields = new SerializedObject(button);
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Textures/{icons[i]}.png");
                Assert.That(texture, Is.Not.Null);
                Assert.That(fields.FindProperty("m_ButtonTexture").objectReferenceValue, Is.EqualTo(texture));
                Assert.That(fields.FindProperty("m_DescriptionText").stringValue, Is.Not.Empty);
                Assert.That(fields.FindProperty("m_DescriptionType").intValue, Is.Not.EqualTo(-1));
                var calls = fields.FindProperty("m_Action.m_PersistentCalls.m_Calls");
                Assert.That(calls.arraySize, Is.EqualTo(1));
                var call = calls.GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(SplinePanel.ChooseAction)));
                Assert.That(call.FindPropertyRelative("m_Arguments.m_IntArgument").intValue, Is.EqualTo(i));
            }
            CheckLoopIcon("m_LoopOpenIcon", "SplineEditLoopOpen");
            CheckLoopIcon("m_LoopClosedIcon", "SplineEditLoopClosed");

            void CheckLoopIcon(string field, string icon)
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Textures/{icon}.png");
                Assert.That(texture, Is.Not.Null);
                Assert.That(serialized.FindProperty(field).objectReferenceValue, Is.EqualTo(texture));
            }
        }

        [Test]
        public void SnapGridAndAngleButtonsAlignWithTheirAxisToggles()
        {
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SnapSettingsPanel.prefab");
            var toggles = panel.GetComponentsInChildren<SnapSettingsPanelToggleButton>(true)
                .Where(button => button.name.StartsWith("Lock Snap ", System.StringComparison.Ordinal)).ToArray();
            var positions = new[] { SnapSettingsPanelToggleType.LockSnapTranslateX,
                SnapSettingsPanelToggleType.LockSnapTranslateY, SnapSettingsPanelToggleType.LockSnapTranslateZ };
            var rotations = new[] { SnapSettingsPanelToggleType.LockSnapAngleX,
                SnapSettingsPanelToggleType.LockSnapAngleY, SnapSettingsPanelToggleType.LockSnapAngleZ };

            void CheckRow(string selectorName, SnapSettingsPanelToggleType[] axisTypes)
            {
                var selector = panel.GetComponentsInChildren<Transform>(true).Single(item => item.name == selectorName);
                var start = panel.transform.InverseTransformPoint(selector.position);
                var axisButtons = axisTypes.Select(type => toggles.Single(button => button.m_ButtonType == type)).ToArray();
                var x = axisButtons.Select(button => panel.transform.InverseTransformPoint(button.transform.position).x).ToArray();
                float spacing = x[0] - start.x;
                Assert.That(spacing, Is.GreaterThan(selector.lossyScale.x));
                for (int i = 0; i < axisButtons.Length; i++)
                {
                    var axis = axisButtons[i].transform;
                    var center = panel.transform.InverseTransformPoint(axis.position);
                    Assert.That(center, Is.EqualTo(start + Vector3.right * (spacing * (i + 1)))
                        .Using(UnityEngine.TestTools.Utils.Vector3ComparerWithEqualsOperator.Instance));
                    Assert.That(axis.lossyScale, Is.EqualTo(selector.lossyScale)
                        .Using(UnityEngine.TestTools.Utils.Vector3ComparerWithEqualsOperator.Instance));
                }
            }

            CheckRow("ChangeSnapGrid", positions);
            CheckRow("ChangeSnapAngle", rotations);
        }

        [Test]
        public void BrushSettingsDimensionsAreWiredSeparatelyFromRampOptions()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/TransitionSettingsPanel.prefab");
            Assert.That(prefab, Is.Not.Null);
            var panel = prefab.GetComponent<TransitionSettingsPanel>();
            var serialized = new SerializedObject(panel);
            var depth = (Transform)serialized.FindProperty("m_DepthControls").objectReferenceValue;
            var ramp = (Transform)serialized.FindProperty("m_RampControls").objectReferenceValue;
            var primary = (Transform)serialized.FindProperty("m_PrimaryControls").objectReferenceValue;
            var context = (Component)serialized.FindProperty("m_ContextLabel").objectReferenceValue;
            Assert.That(depth.parent, Is.EqualTo(ramp.parent));
            Assert.That(context.transform.IsChildOf(primary), Is.False);
            CheckDimensionRow(primary, "m_PrimaryLabel", "m_PrimaryValue",
                nameof(TransitionSettingsPanel.StepPrimaryDimension));
            CheckDimensionRow(depth, "m_DepthLabel", "m_DeckDepthValue",
                nameof(TransitionSettingsPanel.StepDeckDepth));
            var rows = (Transform)serialized.FindProperty("m_TileRowsControls").objectReferenceValue;
            CheckButtonActions(rows, 2, nameof(TransitionSettingsPanel.StepTileRows));
            var color = (Transform)serialized.FindProperty("m_TileColorControls").objectReferenceValue;
            var swatch = (SpriteRenderer)serialized.FindProperty("m_TileColorSwatch").objectReferenceValue;
            Assert.That(swatch.transform.IsChildOf(color), Is.True);
            var colorButtons = color.GetComponentsInChildren<ActionButton>(true);
            Assert.That(colorButtons.Length, Is.EqualTo(2));
            CheckButtonAction(colorButtons.Single(button => button.name == "Pick Tile Color"),
                panel, nameof(TransitionSettingsPanel.PickTileColor));
            CheckButtonAction(colorButtons.Single(button => button.name == "Reset Tile Color"),
                panel, nameof(TransitionSettingsPanel.ResetTileColor));

            var popupAsset = (GameObject)serialized.FindProperty("m_TileColorPopup").objectReferenceValue;
            Assert.That(popupAsset, Is.Not.Null);
            var popup = popupAsset.GetComponent<DraftColorPickerPopUpWindow>();
            Assert.That(popup, Is.Not.Null);
            Assert.That(popupAsset.GetComponents<PopUpWindow>(), Has.Length.EqualTo(1));
            var controller = popupAsset.GetComponent<ColorController>();
            Assert.That(controller, Is.Not.Null);
            Assert.That(controller, Is.Not.InstanceOf<BrushColorController>());
            Assert.That(popup.ColorPicker, Is.Not.Null);
            Assert.That(popup.CustomColorPalette, Is.Not.Null);
            var popupButtons = popup.GetComponentsInChildren<TextActionButton>(true);
            CheckButtonAction(popupButtons.Single(button => button.name == "Apply"),
                popup, nameof(DraftColorPickerPopUpWindow.ApplyColor));
            CheckButtonAction(popupButtons.Single(button => button.name == "Cancel"),
                popup, nameof(DraftColorPickerPopUpWindow.CancelColor));
            var materials = (ActionButton)serialized.FindProperty("m_MaterialsButton").objectReferenceValue;
            CheckButtonActions(materials.transform, 1, nameof(TransitionSettingsPanel.ToggleMaterialsPage));
            var autoOrient = (TextActionButton)serialized.FindProperty("m_AutoOrientButton").objectReferenceValue;
            Assert.That(autoOrient.transform.parent, Is.EqualTo(ramp));
            Assert.That(autoOrient.m_ButtonLabel, Is.EqualTo("Auto Orient: Off"));
            CheckButtonAction(autoOrient, panel, nameof(TransitionSettingsPanel.ToggleAutoOrient));

            void CheckDimensionRow(Transform row, string labelField, string valueField, string method)
            {
                foreach (string field in new[] { labelField, valueField })
                {
                    var text = (Component)serialized.FindProperty(field).objectReferenceValue;
                    Assert.That(text.transform.IsChildOf(row), Is.True, field);
                }
                CheckButtonActions(row, 2, method);
            }

            void CheckButtonActions(Transform root, int count, string method)
            {
                var buttons = root.GetComponentsInChildren<ActionButton>(true);
                Assert.That(buttons.Length, Is.EqualTo(count));
                foreach (var button in buttons)
                    CheckButtonAction(button, panel, method);
            }

            static void CheckButtonAction(ActionButton button, MonoBehaviour target, string method)
            {
                var calls = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls");
                var call = calls.GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(target));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(method));
            }
        }

        [Test]
        public void SnapScaleArrowsStepByOneTenth()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SnapSettingsPanel.prefab");
            var panel = prefab.GetComponent<SnapSettingsPanel>();
            var properties = new SerializedObject(panel);
            var value = (TMPro.TextMeshPro)properties.FindProperty("m_SceneScaleValue").objectReferenceValue;
            Assert.That(value.text, Is.EqualTo("1.0x"));
            foreach (var (field, direction) in new[] { ("m_SceneScaleDecrease", -1), ("m_SceneScaleIncrease", 1) })
            {
                var button = (ActionButton)properties.FindProperty(field).objectReferenceValue;
                Assert.That(button, Is.Not.Null);
                var call = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(SnapSettingsPanel.StepSceneScale)));
                Assert.That(call.FindPropertyRelative("m_Arguments.m_IntArgument").intValue, Is.EqualTo(direction));
            }
        }

        [Test]
        public void RoomCaptureIsWiredToLighting()
        {
            GameObject lighting = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/LightsPanel.prefab");
            GameObject backdrop = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/BackdropPanel.prefab");
            Assert.That(lighting, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(backdrop.GetComponentInChildren<RoomCaptureControls>(true), Is.Null);

            var capture = lighting.GetComponentsInChildren<RoomCaptureControls>(true).Single();
            Assert.That(capture.gameObject.activeSelf, Is.True);
            var controls = new SerializedObject(capture);
            foreach (string field in new[] { "m_CaptureButton", "m_ClearCaptureButton", "m_CaptureStatus" })
            {
                var component = controls.FindProperty(field).objectReferenceValue as Component;
                Assert.That(component, Is.Not.Null, field);
                Assert.That(component.transform.IsChildOf(lighting.transform), Is.True, field);
            }
        }
    }
}
