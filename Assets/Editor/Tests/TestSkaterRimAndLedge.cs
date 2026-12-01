// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TiltBrush
{
    public class TestSkaterRimAndLedge
    {
        private const BindingFlags kInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const float kMeter = App.METERS_TO_UNITS;

        [UnityTest]
        public IEnumerator SkaterFallsBackIntoBowlWhenTorsoIsCaughtOnRim()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                course.AddRail(ledge: false);
                course.Body.position = new Vector3(0.19f, 1.105f, 0f) * kMeter;
                Physics.SyncTransforms();

                // Reproduce the resting contact after the air state has ended: the box
                // is wider than the wheel sphere, and its bottom rests on the deck shoulder.
                for (int i = 0; i < 20; ++i)
                {
                    course.Body.AddForce(Physics.gravity * kMeter, ForceMode.Acceleration);
                    course.PhysicsScene.Simulate(Time.fixedDeltaTime);
                }
                float caughtHeight = course.Body.position.y;
                Assert.That(caughtHeight / kMeter, Is.InRange(1.06f, 1.12f));
                Assert.That(course.Body.linearVelocity.magnitude, Is.LessThan(0.04f * kMeter));
                Assert.That(course.Invoke("UpdateRideContact", Time.fixedDeltaTime, default(RaycastHit)), Is.False);

                course.Step(25);
                Assert.That(course.Body.position.y, Is.LessThan(caughtHeight - 0.18f * kMeter));
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(-0.5f * kMeter));
                Assert.That(course.Body.isKinematic, Is.False);

                // An ordinary wheel-supported landing on the deck stays where it landed.
                course.Body.position = new Vector3(-0.4f, 1.29f, 0f) * kMeter;
                course.Body.linearVelocity = Vector3.zero;
                Physics.SyncTransforms();
                course.Step(25);
                Assert.That(course.Body.position.x / kMeter, Is.EqualTo(-0.4f).Within(0.03f));
                Assert.That(course.Body.position.y / kMeter, Is.EqualTo(1.29f).Within(0.03f));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SkaterRecoversWhenWheelsSettleAtTheCopingDeckSeam()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                course.AddRail(ledge: false);
                course.Body.position = new Vector3(-0.025f, 1.29f, 0f) * kMeter;
                Physics.SyncTransforms();

                // The wheel reads as supported by the deck even while it straddles the lip.
                var contact = new object[] { Time.fixedDeltaTime, default(RaycastHit) };
                Assert.That(course.Invoke("UpdateRideContact", contact), Is.True);
                var hit = (RaycastHit)contact[1];
                Assert.That(SkaterTool.IsDeckContact(hit.normal, hit.textureCoord2.x), Is.True);

                course.Step(25);

                Assert.That(course.Body.position.y, Is.LessThan(1.08f * kMeter));
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(-0.5f * kMeter));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SkaterRecoversWhenTorsoCatchesAnOpenCopingEnd()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                course.AddRail(ledge: false);
                course.Body.position = new Vector3(0.19f, 1.105f, 2.12f) * kMeter;
                Physics.SyncTransforms();
                for (int i = 0; i < 20; ++i)
                {
                    course.Body.AddForce(Physics.gravity * kMeter, ForceMode.Acceleration);
                    course.PhysicsScene.Simulate(Time.fixedDeltaTime);
                }

                float caughtHeight = course.Body.position.y;
                Assert.That(caughtHeight / kMeter, Is.InRange(1.06f, 1.12f));
                Assert.That(course.Body.linearVelocity.magnitude, Is.LessThan(0.04f * kMeter));

                course.Step(25);

                Assert.That(course.Body.position.y, Is.LessThan(caughtHeight - 0.18f * kMeter));
                Assert.That(course.Body.position.z, Is.LessThan(2f * kMeter),
                    "Recovery should place the board over the riding face inside the open end.");
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator LedgeRequiresMatchingDeckSupport()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                object rail = course.AddRail(ledge: true);
                var hasDeck = rail.GetType().GetField("HasDeck");
                hasDeck.SetValue(rail, false);
                Vector3 entry = new Vector3(-0.12f, 1.29f, 0f) * kMeter;
                Vector3 travel = new Vector3(0.30f, 0f, 2f) * kMeter;
                course.Body.position = entry;
                course.Body.linearVelocity = travel;
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Body.isKinematic, Is.False);

                hasDeck.SetValue(rail, true);
                course.Body.position = entry;
                course.Body.linearVelocity = travel;
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Body.isKinematic, Is.True);
                Assert.That(course.Get("m_GrindMove"), Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
                Assert.That(course.Get("m_GrindRollOn"), Is.True);
                course.Step(10);
                Assert.That(course.Body.position.z, Is.GreaterThan(entry.z + 0.15f * kMeter));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator StandaloneRailCatchesRollOnsAndDescendingOllies()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                object rail = course.AddStandaloneRail(1.2f);
                course.Body.position = new Vector3(-0.31f, 1.29f, -1f) * course.Meter;
                course.Body.linearVelocity = new Vector3(0.61f, 0f, 0.43f) * course.Meter;
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Get("m_GrindRail"), Is.SameAs(rail));
                Assert.That(course.Get("m_GrindMove"), Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
                Assert.That(course.Get("m_GrindRollOn"), Is.True);
            }

            using (var course = new Course())
            {
                const float height = 1.45f;
                object rail = course.AddStandaloneRail(height);
                course.Body.position = new Vector3(-0.075f, 1.29f, -1f) * course.Meter;
                course.Body.linearVelocity = new Vector3(0.22f, 0f, 1.8f) * course.Meter;
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Get("m_GrindRail"), Is.Null, "Rolling below the rail must not pull the board up.");

                course.Body.position = new Vector3(0.03f, height + 0.145f, -0.5f) * course.Meter;
                course.Body.linearVelocity = new Vector3(0f, 0.15f, 0.65f) * course.Meter;
                course.Set("m_OllieTime", 0.08f);
                course.Set("m_OllieDuration", 0.25f);
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Get("m_GrindRail"), Is.Null, "A rising ollie should clear the rail.");

                course.Body.position = new Vector3(-0.19f, height + 0.185f, -0.5f) * course.Meter;
                course.Body.linearVelocity = new Vector3(0.49f, -0.25f, 0.35f) * course.Meter;
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Get("m_GrindRail"), Is.SameAs(rail));
                Assert.That(course.Get("m_GrindMove"), Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
                Assert.That(course.Get("m_OllieTime"), Is.EqualTo(0f));
            }

            using (var course = new Course())
            {
                const float height = 1.45f;
                object rail = course.AddStandaloneRail(height);
                course.Body.position = new Vector3(0f, height + 0.15f, -2.36f) * course.Meter;
                course.Body.linearVelocity = new Vector3(0f, -0.25f, 0.65f) * course.Meter;
                course.Set("m_OllieTime", 0.09f);
                course.Set("m_OllieDuration", 0.30f);
                Physics.SyncTransforms();
                course.Step();
                Assert.That(course.Get("m_GrindRail"), Is.SameAs(rail),
                    "The front truck can reach a rail before the center of the board.");
                Assert.That(course.Get("m_GrindDistance"), Is.EqualTo(0f).Within(0.001f));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FastDepartureFromSteepSlabKeepsTakeoffOrientationUntilLanding()
        {
            yield return new EnterPlayMode();
            const float slopeRun = 0.22f;
            using (var course = new Course(slopeRun, sceneScale: 0.1f))
            {
                course.AddLandingFloor(-0.70f);
                Vector3 normal = new Vector3(1f, slopeRun / 1.2f, 0f).normalized;
                const float startHeight = 1.05f;
                Vector3 start = new(slopeRun * (1f - startHeight / 1.2f), startHeight, 1.85f);
                course.Body.position = (start + normal * 0.093f) * course.Meter;
                course.Body.linearVelocity = Vector3.forward * (8f * course.Meter);
                course.Set("m_RideSupport", course.Ramp);
                course.Set("m_RideNormal", normal);
                Quaternion takeoff = Quaternion.LookRotation(Vector3.forward, normal);
                var boardModel = new GameObject("Visible board").transform;
                boardModel.SetParent(course.Body.transform, false);
                boardModel.rotation = takeoff;
                course.Set("m_Model", boardModel);
                Physics.SyncTransforms();

                course.Step();
                Assert.That(course.Get("m_LastRideWasGrounded"), Is.True);
                course.Step(16);

                Assert.That(course.Body.position.z, Is.GreaterThan(2f * course.Meter));
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(-1f * course.Meter),
                    "Departure must still fall naturally under gravity.");
                Assert.That(course.Get("m_RideContactGrace"), Is.EqualTo(0f));
                Assert.That(course.Get("m_RideNormal"), Is.EqualTo(Vector3.up));
                Assert.That(Quaternion.Angle(takeoff, (Quaternion)course.Get("m_NaturalAirRotation")),
                    Is.LessThan(0.01f));
                var bodyCollider = (BoxCollider)course.Get("m_RiderBox");
                Assert.That(Vector3.Angle(Vector3.up, bodyCollider.transform.up), Is.LessThan(0.01f),
                    "The held visual pose must not put the body collider below the wheels.");

                course.Step(24);
                Assert.That(course.Get("m_LastRideWasGrounded"), Is.True);
                Assert.That(course.Get("m_NaturalAirRotation"), Is.Null);
                Assert.That(Vector3.Angle(Vector3.up, bodyCollider.transform.up), Is.LessThan(0.01f));
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void RideOnLedgeRejectsRaisedEdgesAndMovingAway()
        {
            Vector3 edge = Vector3.right * 0.1f;
            Vector3 tangent = Vector3.forward;
            Vector3 towardEdge = tangent + Vector3.right * 0.3f;
            Vector3 awayFromEdge = tangent - Vector3.right * 0.3f;
            Assert.That(SkaterTool.CanRollOnLedge(-edge, edge, towardEdge, tangent, 1f), Is.True);
            Assert.That(SkaterTool.CanRollOnLedge(-edge, edge, awayFromEdge, tangent, 1f), Is.False);
            Assert.That(SkaterTool.CanRollOnLedge(-edge - Vector3.up * 0.15f, edge, towardEdge, tangent, 1f), Is.False);
            Assert.That(SkaterTool.CanRollOnLedge(-edge, edge, Vector3.right, tangent, 1f), Is.False);
        }

        private sealed class Course : System.IDisposable
        {
            private readonly SimulationMode m_PreviousMode = Physics.simulationMode;
            private readonly Scene m_Scene = SkaterTool.CreatePhysicsScene();
            private readonly PhysicsMaterial m_Material = new() { frictionCombine = PhysicsMaterialCombine.Minimum };
            private readonly SkaterTool m_Tool;
            private readonly Mesh m_Mesh;
            private readonly MeshCollider m_Ramp;
            internal readonly Rigidbody Body;
            internal PhysicsScene PhysicsScene => m_Scene.GetPhysicsScene();
            internal Collider Ramp => m_Ramp;
            internal readonly float Meter;

            internal Course(float slopeRun = 0f, float sceneScale = 1f)
            {
                Physics.simulationMode = SimulationMode.Script;
                var root = new GameObject("Skater rim and ledge tests");
                SceneManager.MoveGameObjectToScene(root, m_Scene);
                var toolObject = new GameObject("Manually stepped skater");
                toolObject.transform.SetParent(root.transform, false);
                toolObject.SetActive(false);
                m_Tool = toolObject.AddComponent<SkaterTool>();
                Set("m_SkatePhysics", PhysicsScene);
                Meter = kMeter * sceneScale;
                Set("m_SceneScale", sceneScale);
                Set("m_Heading", Vector3.forward);
                Set("m_WheelMaterial", m_Material);

                var board = new GameObject("Board", typeof(SphereCollider), typeof(Rigidbody));
                board.transform.SetParent(root.transform, false);
                var sphere = board.GetComponent<SphereCollider>();
                sphere.radius = 0.09f * Meter;
                sphere.material = m_Material;
                Body = board.GetComponent<Rigidbody>();
                Body.useGravity = false;
                Body.constraints = RigidbodyConstraints.FreezeRotation;
                Set("m_Body", Body);
                Invoke("CreateRiderCollision", board.transform);

                var ramp = new GameObject("Rim and deck", typeof(MeshCollider));
                ramp.transform.SetParent(root.transform, false);
                ramp.transform.localScale = Vector3.one * Meter;
                const float height = 1.2f;
                m_Mesh = new Mesh
                {
                    vertices = new[]
                    {
                        new Vector3(-2f, height, -2f), new Vector3(-2f, height, 2f),
                        new Vector3(0f, height, -2f), new Vector3(0f, height, 2f),
                        new Vector3(slopeRun, 0f, -2f), new Vector3(slopeRun, 0f, 2f),
                    },
                    triangles = new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 },
                    uv2 = new[] { Vector2.right, Vector2.right, Vector2.right, Vector2.right,
                        Vector2.right, Vector2.right },
                };
                m_Ramp = ramp.GetComponent<MeshCollider>();
                m_Ramp.sharedMesh = m_Mesh;
                m_Ramp.material = m_Material;
                ((List<Collider>)Get("m_Track")).Add(m_Ramp);
            }

            internal void AddLandingFloor(float height)
            {
                var floor = new GameObject("Landing floor", typeof(BoxCollider));
                floor.transform.SetParent(m_Ramp.transform.parent, false);
                floor.transform.position = new Vector3(0f, height - 0.10f, 5f) * Meter;
                var collider = floor.GetComponent<BoxCollider>();
                collider.size = new Vector3(4f, 0.20f, 16f) * Meter;
                collider.sharedMaterial = m_Material;
                ((List<Collider>)Get("m_Track")).Add(collider);
            }

            internal object AddRail(bool ledge)
            {
                var type = typeof(SkaterTool).GetNestedType("CopingRail", BindingFlags.NonPublic);
                var points = new[] { new Vector3(0f, 1.2f, -2f) * Meter, new Vector3(0f, 1.2f, 2f) * Meter };
                var rail = System.Activator.CreateInstance(type, new object[] { points });
                type.GetField("HasDeck").SetValue(rail, true);
                type.GetField("IsObstacle").SetValue(rail, ledge);
                type.GetField("Surface").SetValue(rail, m_Ramp);
                ((IList)Get("m_CopingRails")).Add(rail);
                if (!ledge)
                {
                    type.GetField("FaceDirections").SetValue(rail, new[] { Vector3.right, Vector3.right });
                    ((HashSet<Collider>)Get("m_AirRamps")).Add(m_Ramp);
                    ((IList)Get("m_RampLips")).Add(rail);
                }
                return rail;
            }

            internal object AddStandaloneRail(float height)
            {
                var tube = new GameObject("Standalone rail collider", typeof(BoxCollider));
                tube.transform.SetParent(m_Ramp.transform.parent, false);
                tube.transform.position = new Vector3(0f, height - 0.025f, 0f) * Meter;
                var collider = tube.GetComponent<BoxCollider>();
                collider.size = new Vector3(0.05f, 0.05f, 4f) * Meter;
                collider.sharedMaterial = m_Material;
                ((List<Collider>)Get("m_Track")).Add(collider);

                var type = typeof(SkaterTool).GetNestedType("CopingRail", BindingFlags.NonPublic);
                var points = new[] { new Vector3(0f, height, -2f) * Meter, new Vector3(0f, height, 2f) * Meter };
                var rail = System.Activator.CreateInstance(type, new object[] { points });
                type.GetField("IsObstacle").SetValue(rail, true);
                type.GetField("IsStandaloneRail").SetValue(rail, true);
                type.GetField("Steel").SetValue(rail, true);
                type.GetField("Surface").SetValue(rail, collider);
                ((IList)Get("m_CopingRails")).Add(rail);
                return rail;
            }

            internal void Step(int count = 1)
            {
                for (int i = 0; i < count; ++i)
                    Invoke("FixedUpdate");
            }

            internal object Get(string field) => typeof(SkaterTool).GetField(field, kInstance).GetValue(m_Tool);
            internal object Invoke(string method, params object[] args) =>
                typeof(SkaterTool).GetMethod(method, kInstance).Invoke(m_Tool, args);

            internal void Set(string field, object value) =>
                typeof(SkaterTool).GetField(field, kInstance).SetValue(m_Tool, value);

            public void Dispose()
            {
                Physics.simulationMode = m_PreviousMode;
                SceneManager.UnloadSceneAsync(m_Scene);
                Object.Destroy(m_Mesh);
            }
        }
    }
}
