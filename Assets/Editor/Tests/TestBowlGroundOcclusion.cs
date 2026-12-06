// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TiltBrush
{
    public class TestBowlGroundOcclusion
    {
        [Test]
        public void GroundMaskHidesBuriedGeometryWithoutReplacingCameraFeed()
        {
            var shader = Resources.Load<Shader>("SkaterAvatar/BowlGroundOcclusion");
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            Assert.That(shader.renderQueue, Is.LessThan((int)RenderQueue.Geometry));
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("The ground occlusion render check requires a graphics device.");

            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(unlit, Is.Not.Null);
            var ground = new Material(shader);
            var concrete = new Material(unlit) { color = Color.red };
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f),
                    new Vector3(1f, 0f, 1f), new Vector3(-1f, 0f, 1f)
                },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            var maskObject = CreateSurface("Outside the bowl", ground);
            var concreteObject = CreateSurface("Concrete surface", concrete);
            var cameraObject = new GameObject("Ground mask test camera");
            var oldTarget = RenderTexture.active;
            var target = RenderTexture.GetTemporary(32, 32, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            try
            {
                maskObject.transform.localScale = new Vector3(0.5f, 1f, 1f);
                maskObject.transform.localPosition = new Vector3(-0.5f, 0f, 0f);
                concreteObject.transform.localPosition = Vector3.down;
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 1f;
                camera.aspect = 1f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.cullingMask = 1 << maskObject.layer;
                camera.transform.SetPositionAndRotation(Vector3.up * 3f,
                    Quaternion.LookRotation(Vector3.down, Vector3.forward));
                ReadCamera();
                Assert.That(pixels.GetPixel(8, 16).a, Is.LessThan(0.02f), "Passthrough outside the bowl.");
                Assert.That(pixels.GetPixel(24, 16).r, Is.GreaterThan(0.9f), "Buried surface visible through the opening.");

                concreteObject.transform.localPosition = Vector3.up;
                ReadCamera();
                Assert.That(pixels.GetPixel(8, 16).r, Is.GreaterThan(0.9f), "Above-ground surface remains visible.");

                void ReadCamera()
                {
                    RenderPipeline.SubmitRenderRequest(camera,
                        new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 32, 32), 0, 0);
                }
            }
            finally
            {
                RenderTexture.active = oldTarget;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(concreteObject);
                Object.DestroyImmediate(maskObject);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(concrete);
                Object.DestroyImmediate(ground);
            }

            GameObject CreateSurface(string name, Material material)
            {
                var surface = new GameObject(name) { layer = 30 };
                surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = surface.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                return surface;
            }
        }
    }
}
