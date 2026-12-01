// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace TiltBrush
{
    public class TestSkaterOnionSkin
    {
        [TestCase(0.55f)]
        [TestCase(1.7f)]
        public void GhostGeometryMatchesTheLiveSkaterAndBoardAtPreviewScale(float stageScale)
        {
            var stage = new GameObject("Preview stage");
            var model = new GameObject("Rider and board");
            var restMesh = new Mesh();
            Mesh bakedMesh = null;
            Material ghostMaterial = null;
            try
            {
                stage.transform.SetPositionAndRotation(new Vector3(3f, -0.4f, 1f),
                    Quaternion.Euler(0f, 31f, 0f));
                stage.transform.localScale = Vector3.one * stageScale;
                model.transform.SetPositionAndRotation(stage.transform.TransformPoint(new Vector3(1f, 0.7f, -0.2f)),
                    stage.transform.rotation * Quaternion.Euler(17f, -12f, 9f));
                model.transform.localScale = Vector3.one * (stageScale * App.METERS_TO_UNITS);

                var skinObject = new GameObject("Rider");
                skinObject.transform.SetParent(model.transform, false);
                skinObject.transform.localPosition = new Vector3(0.1f, 0.2f, -0.15f);
                skinObject.transform.localScale = Vector3.one * 0.72f;
                var bone = new GameObject("Bone").transform;
                bone.SetParent(skinObject.transform, false);
                bone.localPosition = Vector3.up * 0.4f;
                Matrix4x4 bindPose = bone.worldToLocalMatrix * skinObject.transform.localToWorldMatrix;

                var points = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward };
                var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                restMesh.vertices = points;
                restMesh.triangles = new[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 };
                restMesh.bindposes = new[] { bindPose };
                restMesh.boneWeights = new[] { weight, weight, weight, weight };
                restMesh.RecalculateNormals();

                var skin = skinObject.AddComponent<SkinnedMeshRenderer>();
                skin.rootBone = bone;
                skin.bones = new[] { bone };
                skin.sharedMesh = restMesh;
                bone.localPosition += new Vector3(0.08f, 0.15f, 0.02f);
                bone.localRotation = Quaternion.Euler(12f, -23f, 29f);

                var board = new GameObject("Board");
                board.transform.SetParent(model.transform, false);
                board.transform.SetLocalPositionAndRotation(Vector3.down * 0.3f, Quaternion.Euler(0f, 8f, 0f));
                board.transform.localScale = new Vector3(0.5f, 0.3f, 0.8f);
                board.AddComponent<MeshFilter>().sharedMesh = restMesh;
                var boardRenderer = board.AddComponent<MeshRenderer>();

                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var onionType = typeof(SkaterTool).GetNestedType("OnionPose", BindingFlags.NonPublic);
                var shader = Resources.Load<Shader>("SkaterAvatar/SkaterOnionSkin");
                Assert.That(shader, Is.Not.Null);
                var onion = System.Activator.CreateInstance(onionType, instance, null,
                    new object[] { stage.transform, "Ghost", shader, Color.blue }, null);
                ghostMaterial = (Material)onionType.GetField("Material", instance).GetValue(onion);
                var addPart = onionType.GetMethod("AddPart", instance);
                addPart.Invoke(onion, new object[] { skin, restMesh });
                var ghost = stage.transform.Find("Ghost");
                var riderGhost = ghost.Find("Rider").GetComponent<MeshFilter>();
                bakedMesh = riderGhost.sharedMesh;
                addPart.Invoke(onion, new object[] { boardRenderer, restMesh });
                var boardGhost = ghost.Find("Board").GetComponent<MeshFilter>();

                onionType.GetMethod("Capture", instance).Invoke(onion, new object[] { model.transform });

                Assert.That(bakedMesh.vertexCount, Is.EqualTo(points.Length));
                Assert.That(boardGhost.sharedMesh, Is.SameAs(restMesh));
                Vector3[] ghostVertices = bakedMesh.vertices;
                Matrix4x4 boneToWorld = bone.localToWorldMatrix * bindPose;
                for (int i = 0; i < points.Length; ++i)
                {
                    Vector3 expectedRider = boneToWorld.MultiplyPoint3x4(points[i]);
                    Vector3 actualRider = riderGhost.transform.TransformPoint(ghostVertices[i]);
                    Assert.That(Vector3.Distance(actualRider, expectedRider), Is.LessThan(0.001f),
                        $"Rider vertex {i} at preview scale {stageScale}");
                    Vector3 expectedBoard = board.transform.TransformPoint(points[i]);
                    Vector3 actualBoard = boardGhost.transform.TransformPoint(points[i]);
                    Assert.That(Vector3.Distance(actualBoard, expectedBoard), Is.LessThan(0.001f),
                        $"Board vertex {i} at preview scale {stageScale}");
                }
            }
            finally
            {
                Object.DestroyImmediate(stage);
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(ghostMaterial);
                Object.DestroyImmediate(bakedMesh);
                Object.DestroyImmediate(restMesh);
            }
        }
    }
}
