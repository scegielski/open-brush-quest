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

        [UnityTest]
        public IEnumerator AnimationCharacterChoiceCarriesIntoTheNextSkater()
        {
            yield return new EnterPlayMode();

            bool hadPreference = PlayerPrefs.HasKey(kPreference);
            int oldPreference = PlayerPrefs.GetInt(kPreference);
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

                foreach (string expected in new[] { "Heavy metal", "Emo", "Stylized punk", "Punk" })
                {
                    editor.StepCharacter(1);
                    Assert.That(SkaterTool.CharacterName, Is.EqualTo(expected));
                    var instance = (GameObject)type.GetField("m_AvatarInstance", kInstance).GetValue(editor);
                    Assert.That(instance.GetComponentInChildren<SkinnedMeshRenderer>(), Is.Not.Null);
                    Assert.That(instance.name, Is.EqualTo(expected + " skater"));
                }
                editor.StepCharacter(-1);
                Assert.That(SkaterTool.CharacterIndex, Is.EqualTo(SkaterTool.CharacterCount - 1));
                Assert.That(editor.AnimationStatus.Frame, Is.EqualTo(2));
                Assert.That(editor.EditorPoseClip, Is.SameAs(pose));

                createModel.Invoke(skater, new object[] { gameplay.transform });
                var rider = (GameObject)type.GetField("m_AvatarInstance", kInstance).GetValue(skater);
                Assert.That(rider.name, Is.EqualTo("Stylized punk skater"));
                Assert.That(rider.GetComponentInChildren<SkinnedMeshRenderer>(), Is.Not.Null);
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
                PlayerPrefs.Save();
            }

            yield return new ExitPlayMode();
        }
    }
}
