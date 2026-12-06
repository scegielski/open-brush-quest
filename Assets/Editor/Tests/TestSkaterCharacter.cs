// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace TiltBrush
{
    public class TestSkaterCharacter
    {
        private const string kPreference = "Skater.Character";
        private const BindingFlags kInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void AnimationStageKeepsGripPlacementWhenEditorReopens()
        {
            var root = new GameObject("Animation stage test");
            root.SetActive(false);
            try
            {
                var tool = root.AddComponent<SkaterTool>();
                var initialize = typeof(SkaterTool).GetMethod("InitializeAnimationStage", kInstance);
                var stage = typeof(SkaterTool).GetField("m_AnimationStage", kInstance);
                initialize.Invoke(tool, new object[] { Vector3.zero, Vector3.forward });
                var initial = (TrTransform)stage.GetValue(tool);
                var adjusted = SkaterTool.AdjustAnimationStage(initial,
                    (Vector3.left * 2f, Vector3.right * 2f),
                    (new Vector3(3f, 1f, -3f), new Vector3(3f, 1f, 3f)),
                    initial.rotation);
                stage.SetValue(tool, adjusted);

                initialize.Invoke(tool, new object[] { Vector3.one * 4f, Vector3.left });
                var reopened = (TrTransform)stage.GetValue(tool);
                Assert.That(reopened.translation, Is.EqualTo(adjusted.translation));
                Assert.That(reopened.rotation, Is.EqualTo(adjusted.rotation));
                Assert.That(reopened.scale, Is.EqualTo(adjusted.scale));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SkaterStartQuarterTurnsKeepTheBoardPosition()
        {
            var start = TrTransform.TRS(new Vector3(2f, 3f, 4f), Quaternion.Euler(20f, 35f, -10f), 0.5f);
            var up = start.rotation * Vector3.up;
            for (int turns = 1; turns <= 4; turns++)
            {
                var turned = FreePaintTool.RotateSkaterStart(start, turns);
                var expected = Quaternion.AngleAxis(turns * 90f, up) * (start.rotation * Vector3.forward);
                Assert.That(turned.translation, Is.EqualTo(start.translation));
                Assert.That(turned.scale, Is.EqualTo(start.scale));
                Assert.That(Vector3.Angle(turned.rotation * Vector3.forward, expected), Is.LessThan(0.05f));
                Assert.That(Vector3.Angle(turned.rotation * Vector3.up, up), Is.LessThan(0.05f));
            }
        }

        [UnityTest]
        public IEnumerator StartPreviewShowsOnFirstUseAndStaysAtItsPlacedPose()
        {
            yield return new EnterPlayMode();

            var scene = new GameObject("Placement scene");
            var hand = new GameObject("Tracked hand");
            var preview = SkaterTool.CreateStartPreview(scene.transform);
            try
            {
                var carry = TrTransform.TR(new Vector3(1f, 2f, 3f), Quaternion.Euler(18f, 43f, -12f));
                var model = scene.transform.Find("Skater start");
                preview.SetStartPreviewParent(hand.transform);
                preview.ShowStartPreview(carry, 0.5f);
                Assert.That(model.gameObject.activeInHierarchy, Is.True);
                Assert.That(model.GetComponentInChildren<SkinnedMeshRenderer>().updateWhenOffscreen, Is.True);
                foreach (var renderer in model.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled)
                        continue;
                    foreach (var material in renderer.sharedMaterials)
                        Assert.That(material.shader.name, Is.EqualTo("OpenBrush/Skater/PlacementPreview"));
                }

                Vector3 handOffset = model.localPosition;
                Quaternion handRotation = model.localRotation;
                hand.transform.SetPositionAndRotation(new Vector3(4f, 5f, 6f), Quaternion.Euler(-25f, 20f, 40f));
                Assert.That(Vector3.Distance(model.position, hand.transform.TransformPoint(handOffset)), Is.LessThan(1e-5f));
                Assert.That(Quaternion.Angle(model.rotation, hand.transform.rotation * handRotation), Is.LessThan(0.1f));

                var placed = TrTransform.TR(new Vector3(8f, 2f, 1f), Quaternion.Euler(0f, 90f, 0f));
                preview.SetStartPreviewParent(scene.transform);
                preview.ShowStartPreview(placed, 0.5f);
                Vector3 placedPosition = model.position;
                hand.transform.position += Vector3.one;
                Assert.That(model.gameObject.activeInHierarchy, Is.True);
                Assert.That(model.parent, Is.EqualTo(scene.transform));
                Assert.That(model.position, Is.EqualTo(placedPosition));
            }
            finally
            {
                preview.DestroyStartPreview();
                Object.Destroy(scene);
                Object.Destroy(hand);
            }

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AnimationHandlesMoveAndRotateTogetherAroundTheirCentroid()
        {
            yield return new EnterPlayMode();
            var root = new GameObject("Animation selection test");
            root.SetActive(false);
            var hand = new GameObject("Left controller");
            var tool = root.AddComponent<SkaterTool>();
            var type = typeof(SkaterTool);
            try
            {
                type.GetMethod("CreateModel", kInstance).Invoke(tool, new object[] { root.transform });
                type.GetField("m_OlliePoseClip", kInstance).SetValue(tool, new SkaterPoseClip());
                type.GetField("m_EditingAnimation", kInstance).SetValue(tool, true);
                type.GetField("m_AnimationStage", kInstance).SetValue(tool, TrTransform.identity);
                var pose = type.GetMethod("PoseAnimationPreview", kInstance);
                pose.Invoke(tool, null);

                var targets = new[] { SkaterPoseTarget.Pelvis, SkaterPoseTarget.Torso };
                var toggle = type.GetMethod("ToggleAnimationHandle", kInstance);
                var center = type.GetMethod("AnimationSelectionCenter", kInstance);
                var position = type.GetMethod("AnimationTargetPosition", kInstance);
                Vector3 Position(SkaterPoseTarget target) =>
                    (Vector3)position.Invoke(tool, new object[] { target });
                Vector3 pivot = (Position(targets[0]) + Position(targets[1])) * 0.5f;

                tool.SelectAnimationHandles();
                Assert.That(tool.AnimationStatus.Selecting, Is.True);
                foreach (var target in targets)
                    toggle.Invoke(tool, new object[] { target });
                Assert.That((Vector3)center.Invoke(tool, null), Is.EqualTo(pivot));

                var capture = type.GetMethod("CaptureAnimationEdit", kInstance);
                var start = type.GetField("m_AnimationDragStart", kInstance);
                var arm = type.GetMethod("BeginAnimationGroupDrag", kInstance);
                var apply = type.GetMethod("ApplyAnimationGroupDrag", kInstance);
                var finish = type.GetMethod("FinishAnimationDrag", kInstance);
                type.GetField("m_AnimationDragPivot", kInstance).SetValue(tool, pivot);
                type.GetField("m_AnimationEditorStartRotation", kInstance).SetValue(tool, Quaternion.identity);

                void Begin()
                {
                    start.SetValue(tool, capture.Invoke(tool, null));
                    arm.Invoke(tool, null);
                }

                tool.SetAnimationRotate(false);
                Assert.That(tool.AnimationStatus.Selecting, Is.False);
                Vector3 originalTorso = Position(targets[1]);
                var translation = new Vector3(0.35f, 0f, 0.4f);
                Begin();
                hand.transform.position = translation;
                apply.Invoke(tool, new object[] { hand.transform });
                finish.Invoke(tool, null);
                pose.Invoke(tool, null);
                Assert.That(Vector3.Distance((Vector3)center.Invoke(tool, null), pivot + translation), Is.LessThan(0.005f));
                Assert.That(Vector3.Distance(Position(targets[1]), originalTorso + translation), Is.LessThan(0.005f));
                tool.UndoAnimationEdit();
                pose.Invoke(tool, null);
                Assert.That(tool.AnimationEditActions.Undo, Is.False);
                Assert.That(Vector3.Distance((Vector3)center.Invoke(tool, null), pivot), Is.LessThan(0.005f));

                type.GetField("m_AnimationEditorRotate", kInstance).SetValue(tool, true);
                Quaternion rotation = Quaternion.AngleAxis(20f, Vector3.forward);
                Begin();
                hand.transform.rotation = rotation;
                apply.Invoke(tool, new object[] { hand.transform });
                finish.Invoke(tool, null);
                pose.Invoke(tool, null);
                Assert.That(Vector3.Distance(Position(targets[1]), pivot + rotation * (originalTorso - pivot)), Is.LessThan(0.005f));
                Assert.That(Vector3.Distance((Vector3)center.Invoke(tool, null), pivot), Is.LessThan(0.005f));

                toggle.Invoke(tool, new object[] { targets[1] });
                Assert.That((Vector3)center.Invoke(tool, null), Is.EqualTo(Position(targets[0])));
            }
            finally
            {
                type.GetMethod("ReleaseSkaterModel", kInstance).Invoke(tool, null);
                Object.Destroy(root);
                Object.Destroy(hand);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FakieTurnsTheHeadWhileKeepingTheRegularFootStance()
        {
            yield return new EnterPlayMode();
            var root = new GameObject("Stance test");
            root.SetActive(false);
            var tool = root.AddComponent<SkaterTool>();
            var type = typeof(SkaterTool);
            try
            {
                type.GetMethod("CreateModel", kInstance).Invoke(tool, new object[] { root.transform });
                var head = (Transform)type.GetField("m_AvatarHead", kInstance).GetValue(tool);
                Assert.That(head, Is.Not.Null);
                var front = type.GetField("m_AvatarFrontLeg", kInstance).GetValue(tool);
                var back = type.GetField("m_AvatarBackLeg", kInstance).GetValue(tool);
                var end = front.GetType().GetField("m_End", kInstance);
                var frontFoot = (Transform)end.GetValue(front);
                var backFoot = (Transform)end.GetValue(back);
                var pose = type.GetMethod("PoseRider", kInstance);
                pose.Invoke(tool, new object[] { 0f });
                var headRegular = head.rotation;
                var frontRegular = frontFoot.rotation;
                var backRegular = backFoot.rotation;
                var frontShoe = (Transform)type.GetField("m_FrontShoe", kInstance).GetValue(tool);
                var backShoe = (Transform)type.GetField("m_PushShoe", kInstance).GetValue(tool);
                var frontPosition = frontShoe.localPosition;
                var backPosition = backShoe.localPosition;

                type.GetField("m_RidingFakie", kInstance).SetValue(tool, true);
                type.GetField("m_FakiePose", kInstance).SetValue(tool, 1f);
                pose.Invoke(tool, new object[] { 0f });
                Assert.That(Quaternion.Angle(head.rotation, headRegular), Is.GreaterThan(150f));
                Assert.That(Quaternion.Angle(frontFoot.rotation, frontRegular), Is.LessThan(0.1f));
                Assert.That(Quaternion.Angle(backFoot.rotation, backRegular), Is.LessThan(0.1f));
                Assert.That(frontShoe.localPosition, Is.EqualTo(frontPosition));
                Assert.That(backShoe.localPosition, Is.EqualTo(backPosition));
            }
            finally
            {
                type.GetMethod("ReleaseSkaterXRay", kInstance).Invoke(tool, null);
                type.GetMethod("ReleaseSkaterModel", kInstance).Invoke(tool, null);
                Object.Destroy(root);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AnimationCopingRendersAsOpaqueGeometry()
        {
            yield return new EnterPlayMode();
            var editor = new GameObject("Coping reference test");
            editor.SetActive(false);
            var stage = new GameObject("Reference visuals");
            var tool = editor.AddComponent<SkaterTool>();
            var type = typeof(SkaterTool);
            try
            {
                type.GetField("m_AnimationEditorVisuals", kInstance).SetValue(tool, stage);
                type.GetField("m_AnimationStage", kInstance).SetValue(tool, TrTransform.identity);
                type.GetField("m_EditingAnimation", kInstance).SetValue(tool, true);
                type.GetField("m_SelectedAnimation", kInstance).SetValue(tool, SkaterAnimation.TailTap);
                type.GetMethod("CreateAnimationCopingReference", kInstance).Invoke(tool, null);
                type.GetMethod("UpdateAnimationCopingReference", kInstance).Invoke(tool, null);

                var renderer = stage.GetComponentInChildren<MeshRenderer>();
                Assert.That(renderer, Is.Not.Null);
                var material = renderer.sharedMaterial;
                Assert.That(material.GetTag("RenderType", false), Is.EqualTo("Opaque"));
                Assert.That(material.renderQueue, Is.EqualTo((int)UnityEngine.Rendering.RenderQueue.Geometry));
                Assert.That(material.color.a, Is.EqualTo(1f));
                Assert.That(material.GetFloat("_SkaterZWrite"), Is.EqualTo(1f));
            }
            finally
            {
                Object.Destroy((Material)type.GetField("m_AnimationCopingMaterial", kInstance).GetValue(tool));
                Object.Destroy(stage);
                Object.Destroy(editor);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AnimationCharacterChoiceCarriesIntoTheNextSkater()
        {
            yield return new EnterPlayMode();

            bool hadPreference = PlayerPrefs.HasKey(kPreference);
            int oldPreference = PlayerPrefs.GetInt(kPreference);
            var heights = new (string Key, bool Present, int Value)[SkaterTool.CharacterCount];
            for (int i = 0; i < heights.Length; ++i)
            {
                string key = SkaterTool.CharacterHeightPreference(i);
                heights[i] = (key, PlayerPrefs.HasKey(key), PlayerPrefs.GetInt(key));
                PlayerPrefs.DeleteKey(key);
            }
            var tools = new GameObject("Character selector tools");
            tools.SetActive(false);
            var editor = tools.AddComponent<SkaterTool>();
            editor.m_Type = BaseTool.ToolType.AnimationEditor;
            var skater = tools.AddComponent<SkaterTool>();
            var preview = new GameObject("Animation preview");
            var gameplay = new GameObject("Gameplay model");
            var type = typeof(SkaterTool);
            try
            {
                PlayerPrefs.SetInt(kPreference, 0);
                var createModel = type.GetMethod("CreateModel", kInstance);
                createModel.Invoke(editor, new object[] { preview.transform });
                var pose = new SkaterPoseClip();
                type.GetField("m_OlliePoseClip", kInstance).SetValue(editor, pose);
                type.GetField("m_EditingAnimation", kInstance).SetValue(editor, true);
                type.GetField("m_AnimationStage", kInstance).SetValue(editor, TrTransform.identity);
                type.GetField("m_AnimationEditorFrame", kInstance).SetValue(editor, 2);

                type.GetMethod("PoseAnimationPreview", kInstance).Invoke(editor, null);
                var avatarField = type.GetField("m_AvatarInstance", kInstance);
                var punk = (GameObject)avatarField.GetValue(editor);
                var board = (Transform)type.GetField("m_BoardVisuals", kInstance).GetValue(editor);
                var originalBoard = (board.localPosition, board.localRotation, board.localScale);
                Vector3 originalPunkScale = punk.transform.localScale;
                Assert.That(SkaterTool.CharacterHeightPercent, Is.EqualTo(100));
                editor.StepCharacterHeight(1);
                Assert.That(SkaterTool.CharacterHeightPercent, Is.EqualTo(105));
                Assert.That(Vector3.Distance(punk.transform.localScale, originalPunkScale * 1.05f), Is.LessThan(1e-6f));
                Assert.That((board.localPosition, board.localRotation, board.localScale), Is.EqualTo(originalBoard));

                foreach (string expected in new[] { "Heavy metal", "Emo", "Stylized punk", "Punk" })
                {
                    editor.StepCharacter(1);
                    Assert.That(SkaterTool.CharacterName, Is.EqualTo(expected));
                    var instance = (GameObject)avatarField.GetValue(editor);
                    Assert.That(instance.GetComponentInChildren<SkinnedMeshRenderer>(), Is.Not.Null);
                    Assert.That(instance.name, Is.EqualTo(expected + " skater"));
                    Assert.That(SkaterTool.CharacterHeightPercent, Is.EqualTo(expected == "Punk" ? 105 : 100));
                    if (expected == "Heavy metal")
                        editor.StepCharacterHeight(-1);
                }
                Assert.That(PlayerPrefs.GetInt(SkaterTool.CharacterHeightPreference(1)), Is.EqualTo(95));
                editor.StepCharacter(-1);
                Assert.That(SkaterTool.CharacterIndex, Is.EqualTo(SkaterTool.CharacterCount - 1));
                Assert.That(editor.AnimationStatus.Frame, Is.EqualTo(2));
                Assert.That(editor.EditorPoseClip, Is.SameAs(pose));
                editor.StepCharacterHeight(1);
                Assert.That(SkaterTool.CharacterHeightPercent, Is.EqualTo(105));
                var stylizedPreview = (GameObject)avatarField.GetValue(editor);

                createModel.Invoke(skater, new object[] { gameplay.transform });
                var rider = (GameObject)avatarField.GetValue(skater);
                Assert.That(rider.name, Is.EqualTo("Stylized punk skater"));
                Assert.That(rider.GetComponentInChildren<SkinnedMeshRenderer>(), Is.Not.Null);
                Assert.That(Vector3.Distance(rider.transform.localScale, stylizedPreview.transform.localScale),
                    Is.LessThan(1e-5f));
            }
            finally
            {
                type.GetMethod("ReleaseSkaterXRay", kInstance).Invoke(skater, null);
                type.GetMethod("ReleaseSkaterModel", kInstance).Invoke(skater, null);
                type.GetMethod("ReleaseSkaterModel", kInstance).Invoke(editor, null);
                Object.Destroy(gameplay);
                Object.Destroy(preview);
                Object.Destroy(tools);
                if (hadPreference)
                    PlayerPrefs.SetInt(kPreference, oldPreference);
                else
                    PlayerPrefs.DeleteKey(kPreference);
                foreach (var (key, present, value) in heights)
                {
                    if (present)
                        PlayerPrefs.SetInt(key, value);
                    else
                        PlayerPrefs.DeleteKey(key);
                }
                PlayerPrefs.Save();
            }

            yield return new ExitPlayMode();
        }
    }
}
