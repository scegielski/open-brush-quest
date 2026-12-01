// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TiltBrush
{
    public class TestSkaterRenderInterpolation
    {
        [UnityTest]
        public IEnumerator MovingSkaterRendersBetweenPrivatePhysicsSteps()
        {
            yield return new EnterPlayMode();

            const float physicsStep = 1f / 50f;
            const float renderStep = 1f / 72f;
            const int warmupFrames = 8;
            const int measuredFrames = 72;
            const float movementTolerance = 0.0001f;

            var previousMode = Physics.simulationMode;
            float previousFixedStep = Time.fixedDeltaTime;
            float previousCaptureStep = Time.captureDeltaTime;
            Scene scene = SkaterTool.CreatePhysicsScene();
            AsyncOperation unload = null;
            try
            {
                Physics.simulationMode = SimulationMode.Script;
                Time.fixedDeltaTime = physicsStep;
                Time.captureDeltaTime = renderStep;

                var toolObject = new GameObject("Skater interpolation test");
                toolObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(toolObject, scene);
                var tool = toolObject.AddComponent<SkaterTool>();

                var board = new GameObject("Board", typeof(SphereCollider), typeof(Rigidbody));
                SceneManager.MoveGameObjectToScene(board, scene);
                board.GetComponent<SphereCollider>().radius = 0.09f * App.METERS_TO_UNITS;
                var body = board.GetComponent<Rigidbody>();
                body.position = Vector3.up * (4f * App.METERS_TO_UNITS);
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.linearVelocity = Vector3.forward * (2f * App.METERS_TO_UNITS);

                var visual = new GameObject("Rider and board visual").transform;
                visual.SetParent(board.transform, false);

                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var toolType = typeof(SkaterTool);
                toolType.GetField("m_SkatePhysics", instance).SetValue(tool, scene.GetPhysicsScene());
                toolType.GetField("m_Body", instance).SetValue(tool, body);
                toolType.GetField("m_Model", instance).SetValue(tool, visual);
                toolType.GetField("m_Heading", instance).SetValue(tool, Vector3.forward);
                var fixedUpdate = toolType.GetMethod("FixedUpdate", instance);
                var interpolate = toolType.GetMethod("InterpolateSkaterForRender", instance);
                Assert.That(interpolate, Is.Not.Null);

                Physics.SyncTransforms();
                double previousFixedTime = Time.fixedTimeAsDouble;
                float previousRenderPosition = visual.position.z;
                int renderFramesBetweenSteps = 0;
                int repeatedRenderPositions = 0;
                for (int frame = 0; frame < warmupFrames + measuredFrames; ++frame)
                {
                    // Drive the two callbacks explicitly. This keeps the test runnable
                    // in batch mode, where WaitForEndOfFrame is not available.
                    yield return null;
                    double fixedTime = Time.fixedTimeAsDouble;
                    int steps = Mathf.RoundToInt((float)((fixedTime - previousFixedTime) / physicsStep));
                    for (int step = 0; step < steps; ++step)
                        fixedUpdate.Invoke(tool, null);

                    Vector3 physicsPosition = body.position;
                    interpolate.Invoke(tool, null);
                    float renderPosition = visual.position.z;
                    Assert.That(body.position, Is.EqualTo(physicsPosition),
                        "Rendering must leave the authoritative physics pose untouched");

                    if (frame >= warmupFrames && steps == 0)
                    {
                        ++renderFramesBetweenSteps;
                        if (renderPosition - previousRenderPosition <= movementTolerance)
                            ++repeatedRenderPositions;
                    }
                    previousFixedTime = fixedTime;
                    previousRenderPosition = renderPosition;
                }

                Assert.That(renderFramesBetweenSteps, Is.GreaterThanOrEqualTo(20),
                    "The test must exercise render frames between physics steps");
                Assert.That(repeatedRenderPositions, Is.LessThanOrEqualTo(2),
                    "The moving rider should keep moving on render frames between physics steps");
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureStep;
                Time.fixedDeltaTime = previousFixedStep;
                Physics.simulationMode = previousMode;
                unload = SceneManager.UnloadSceneAsync(scene);
            }

            if (unload != null)
                yield return unload;
            yield return new ExitPlayMode();
        }
    }
}
