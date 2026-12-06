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
        public IEnumerator SkaterFallsThroughBowlOpeningWhileSurroundingFloorSupportsTheBoard()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                Vector3 center = new Vector3(4f, 0f, 0f) * course.Meter;
                float halfWidth = 1f * course.Meter;
                var cutout = BowlFloorMesh.Create(center, 5f * course.Meter, new[]
                {
                    new[]
                    {
                        new Vector2(center.x - halfWidth, -halfWidth),
                        new Vector2(center.x + halfWidth, -halfWidth),
                        new Vector2(center.x + halfWidth, halfWidth),
                        new Vector2(center.x - halfWidth, halfWidth),
                    },
                });
                course.Set("m_Simulation", course.Body.transform.parent.gameObject);
                course.Invoke("AddBowlCollisionFloor", cutout, TrTransform.T(center));
                Object.Destroy(cutout);
                Physics.SyncTransforms();

                Vector3 outside = center + Vector3.right * (2f * course.Meter);
                course.Body.position = outside + Vector3.up * (0.3f * course.Meter);
                course.Invoke("Drop");
                course.Step(20);
                Assert.That(course.Body.position.y, Is.GreaterThan(0f));
                Assert.That((bool)course.Invoke("IsOverBowlOpening", outside), Is.False);

                course.Body.isKinematic = true;
                course.Body.position = center - Vector3.up * (0.05f * course.Meter);
                course.Invoke("Drop");
                Assert.That(course.Body.position.y, Is.LessThan(0f), "Releasing inside the opening must not clamp to grade.");
                course.Step(25);
                Assert.That(course.Body.position.y, Is.LessThan(-0.30f * course.Meter));
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(0f));
                Object.Destroy((Mesh)course.Get("m_BowlCollisionMesh"));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator CopingStartWaitsForPushThenDropsDownTheTransition()
        {
            yield return new EnterPlayMode();
            using (var course = new Course(0.55f, sceneScale: 0.5f))
            {
                course.AddRail(ledge: false);
                Vector3 lip = new Vector3(0f, 1.2f, 0.3f) * course.Meter;
                course.Set("m_SpawnDropInAnchor", lip);
                Physics.SyncTransforms();
                Assert.That(course.Invoke("TrySpawnDropIn"), Is.True);

                var anchor = TrTransform.TR(lip, Quaternion.LookRotation(Vector3.right));
                Vector3 board = SkaterTool.DropInPerchPose(anchor, course.Meter).translation;
                Assert.That(Vector3.Distance(course.Body.position, board), Is.LessThan(0.0001f));
                Assert.That(course.Get("m_DropInReady"), Is.True);
                Assert.That(course.Body.isKinematic, Is.True);
                Assert.That(course.Body.detectCollisions, Is.False);
                course.Step(3);
                Assert.That(Vector3.Distance(course.Body.position, board), Is.LessThan(0.0001f));

                course.Set("m_RequestedPush", true);
                course.Step(20);
                Assert.That(course.Get("m_DropInReady"), Is.False);
                Assert.That(course.Body.isKinematic, Is.False);
                Assert.That(course.Body.detectCollisions, Is.True);
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(0f));
                Assert.That(course.Body.linearVelocity.x, Is.GreaterThan(0f));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ReleasingTheSkaterKeepsThePreviewedTailAnchor()
        {
            yield return new EnterPlayMode();
            using (var course = new Course(0.55f, sceneScale: 0.5f))
            {
                var rail = (SkaterTool.CopingRail)course.AddRail(ledge: false);
                Vector3 target = new Vector3(0f, 1.2f, -0.35f) * course.Meter;
                Quaternion heldRotation = Quaternion.LookRotation(Vector3.right) * Quaternion.Euler(-9f, 0f, 0f);
                Vector3 heldCenter = SkaterTool.DropInBoardCenter(target + Vector3.up * (0.08f * course.Meter),
                    heldRotation, course.Meter);
                Assert.That(SkaterTool.TryResolveDropInPerch(new[] { rail }, heldCenter, course.Meter, out _, out var anchor), Is.True);
                Assert.That(Vector3.Distance(anchor.translation, target), Is.LessThan(0.0001f));

                var expected = SkaterTool.DropInPerchPose(anchor, course.Meter);
                var model = new GameObject("Carried board").transform;
                model.SetParent(course.Body.transform, false);
                model.localPosition = Vector3.forward * course.Meter * 0.32f;
                course.Set("m_Model", model);
                course.Body.isKinematic = true;
                course.Body.position = heldCenter;
                course.Set("m_CarryRotation", Quaternion.LookRotation(Vector3.forward));
                course.Invoke("Drop");
                Assert.That(course.Get("m_DropInReady"), Is.True);
                Assert.That(Vector3.Distance(course.Body.position, expected.translation), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance((Vector3)course.Get("m_DropInLip"), target), Is.LessThan(0.0001f));
                course.Step(3);
                Assert.That(model.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(Vector3.Distance(model.position, expected.translation), Is.LessThan(0.0001f));
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void ASlopedCopingKeepsTheAlongLipPositionUnderTheHeldTail()
        {
            var rail = new SkaterTool.CopingRail(new[] { Vector3.zero, new Vector3(0f, 1f, 2f) })
                { FaceDirections = new[] { Vector3.right, Vector3.right } };
            var anchorUnderTail = new Vector3(0f, 0.3f, 0.6f);
            var anchorPose = TrTransform.TR(anchorUnderTail, Quaternion.LookRotation(Vector3.right));
            var held = SkaterTool.DropInPerchPose(anchorPose, 1f).translation + Vector3.up * 0.12f;
            Assert.That(SkaterTool.TryResolveDropInPerch(new[] { rail }, held, 1f, out _, out var anchor), Is.True);
            Assert.That(Vector3.Distance(anchor.translation, anchorUnderTail), Is.LessThan(0.0001f));

            held += Vector3.right * 0.30f;
            Assert.That(SkaterTool.TryResolveDropInPerch(new[] { rail }, held, 1f, out _, out _), Is.False,
                "A board clear of the lip should drop onto the nearby surface.");
        }

        [UnityTest]
        public IEnumerator DropInClearsTheWallForAllCardinalDirections()
        {
            yield return new EnterPlayMode();
            foreach (float angle in new[] { 0f, 90f, 180f, 270f })
            {
                using var course = new Course(slopeRun: 0f, sceneScale: 0.5f);
                course.Ramp.transform.rotation = Quaternion.AngleAxis(angle, Vector3.up);
                var rail = (SkaterTool.CopingRail)course.AddRail(ledge: false);
                Vector3 lip = course.Ramp.transform.TransformPoint(0f, 1.2f, 0f);
                Vector3 inward = course.Ramp.transform.right;
                Physics.SyncTransforms();
                course.Set("m_SpawnDropInAnchor", lip);
                Assert.That(course.Invoke("TrySpawnDropIn"), Is.True);
                Assert.That(Vector3.Dot((Vector3)course.Get("m_DropInNormal"), inward), Is.GreaterThan(0.99f));
                course.Invoke("StartDropIn");
                course.Invoke("AdvanceDropIn", 0.14f);
                course.PhysicsScene.Simulate(Time.fixedDeltaTime);

                // Once on the wall, both truck axles stay on the bowl side of its plane.
                Quaternion rotation = (Quaternion)course.Invoke("DropInRotation", course.Get("m_DropInTime"));
                Vector3 frontAxle = course.Body.position + rotation * (SkaterTool.TruckAxlePosition(1) * course.Meter);
                Assert.That(Vector3.Dot(frontAxle - lip, inward), Is.GreaterThanOrEqualTo(0.026f * course.Meter),
                    $"The front wheels crossed the wall at {angle} degrees.");
                course.Invoke("AdvanceDropIn", 0.25f);
                Assert.That(Vector3.Dot(course.Body.position - lip, inward),
                    Is.GreaterThanOrEqualTo(0.089f * course.Meter));
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(0f));
                Assert.That(rail.Surface, Is.SameAs(course.Ramp));
            }
            yield return new ExitPlayMode();
        }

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

        [UnityTest]
        public IEnumerator RepeatedCopingHangSendsAvatarIntoRagdollAndRespawns()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                course.AddRail(ledge: false);
                course.Body.position = new Vector3(0.19f, 1.105f, 0f) * course.Meter;
                course.Invoke("CreateModel", course.Body.transform);
                var avatar = (GameObject)course.Get("m_AvatarInstance");
                Assert.That(avatar, Is.Not.Null);
                Vector3 start = new Vector3(-0.8f, 1.29f, -1f) * course.Meter;
                course.Set("m_Spawn", start);
                course.Set("m_SpawnHeading", Vector3.left);
                yield return null;
                Physics.SyncTransforms();
                for (int i = 0; i < 20; ++i)
                {
                    course.Body.AddForce(Physics.gravity * course.Meter, ForceMode.Acceleration);
                    course.PhysicsScene.Simulate(Time.fixedDeltaTime);
                }
                Assert.That(course.Body.linearVelocity.magnitude, Is.LessThan(0.04f * course.Meter));

                course.Set("m_RimRecoveryCooldown", 0.85f);
                course.Step(Mathf.CeilToInt(0.29f / Time.fixedDeltaTime));

                var slam = (GameObject)course.Get("m_SlamRoot");
                Assert.That(slam, Is.Not.Null, "A repeated jam should bail without retrying the same recovery.");
                Assert.That(slam.scene, Is.EqualTo(course.Body.gameObject.scene));
                Assert.That(slam.GetComponentsInChildren<CharacterJoint>().Length, Is.GreaterThanOrEqualTo(10));
                var hips = (Transform)course.Get("m_AvatarHips");
                var hipsBody = slam.transform.Find(hips.name + " physics").GetComponent<Rigidbody>();
                Assert.That(hipsBody.gameObject.scene, Is.EqualTo(course.Body.gameObject.scene));
                Assert.That(course.Body.GetComponent<SphereCollider>().enabled, Is.False);
                var hipsStart = hipsBody.position;
                course.Step(Mathf.CeilToInt(0.30f / Time.fixedDeltaTime));
                course.Invoke("UpdateSlamPose");
                Assert.That(Vector3.Distance(hipsBody.position, hipsStart), Is.GreaterThan(0.06f * course.Meter));
                Assert.That(Vector3.Distance(hips.position, hipsBody.transform.position), Is.LessThan(0.001f));

                course.Set("m_SlamTime", 2.6f);
                course.Step();
                Assert.That(course.Get("m_SlamRoot"), Is.Null);
                Assert.That(course.Body.GetComponent<SphereCollider>().enabled, Is.True);
                Assert.That(course.Body.constraints, Is.EqualTo(RigidbodyConstraints.FreezeRotation));
                Assert.That(Vector3.Distance(course.Body.position, start), Is.LessThan(0.001f));
                Assert.That(course.Get("m_Heading"), Is.EqualTo(Vector3.left));
                Assert.That(avatar.transform.parent, Is.SameAs(course.Get("m_Model")));
                course.Invoke("ReleaseSkaterXRay");
                course.Invoke("ReleaseSkaterModel");
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SlashKeepsTheRiderInTheBowlEvenAfterLosingSpeed()
        {
            yield return new EnterPlayMode();
            using (var course = new Course(0.55f))
            {
                var rail = course.AddRail(ledge: false);
                course.Body.position = new Vector3(0.10f, 1.25f, 0f) * course.Meter;
                Physics.SyncTransforms();
                course.Invoke("BeginGrind", SkaterTool.CopingMove.SlashGrind, rail, 2f * course.Meter,
                    Vector3.forward, Vector3.forward * (0.18f * course.Meter), Vector3.right, false);
                course.Step(Mathf.CeilToInt(0.30f / Time.fixedDeltaTime));
                Assert.That(course.Get("m_GrindRail"), Is.SameAs(rail));
                var rotation = (Quaternion)course.Invoke("GrindRotation");
                Assert.That(Vector3.Dot(rotation * Vector3.up, Vector3.right), Is.GreaterThan(0.4f));
                Assert.That(course.Body.position.x, Is.GreaterThan(0.06f * course.Meter));

                course.Step(Mathf.CeilToInt(0.20f / Time.fixedDeltaTime));
                Assert.That(course.Get("m_GrindRail"), Is.Null);
                Assert.That(course.Body.linearVelocity.y, Is.LessThan(0f));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SlowShallowAndMediumHeadOnEntriesStallAndReenterInTheExpectedStance()
        {
            yield return new EnterPlayMode();
            using (var course = new Course(0.55f))
            {
                course.AddRail(ledge: false);
                Vector3 lip = Vector3.up * (1.2f * course.Meter);
                Physics.SyncTransforms();
                var probe = new Ray(new Vector3(0.3f, 1.1f, 0f) * course.Meter, Vector3.left);
                Assert.That(course.Ramp.Raycast(probe, out var hit, course.Meter), Is.True);
                Vector3 downhill = SkaterTool.DropInForward(Vector3.right, hit.normal);
                var approaches = new[] { (Fakie: false, HeadOn: false), (Fakie: true, HeadOn: false),
                    (Fakie: false, HeadOn: true), (Fakie: true, HeadOn: true) };
                foreach (var (approachFakie, headOn) in approaches)
                {
                    course.Set("m_Heading", approachFakie ? Vector3.right : Vector3.left);
                    course.Set("m_RidingFakie", approachFakie);
                    course.Set("m_AirCooldown", 0f);
                    course.Set("m_GrindCooldown", 0f);
                    course.Set("m_RampApproachTime", 0.3f);
                    course.Set("m_RampApproachSurface", course.Ramp);
                    course.Set("m_RampApproachUp", hit.normal);
                    course.Set("m_RampApproachVelocity", Vector3.left * course.Meter);
                    course.Body.position = lip + Vector3.right * (0.12f * course.Meter);
                    Vector3 surfaceTravel = headOn
                        ? -downhill * 2.4f : -downhill * 0.45f + Vector3.forward * 0.95f;
                    Vector3 velocity = (surfaceTravel + hit.normal * (headOn ? 0f : 1.35f)) * course.Meter;
                    course.Body.linearVelocity = velocity;
                    Physics.SyncTransforms();

                    Assert.That(course.Invoke("UpdateRampTricks", true, hit, velocity, Time.fixedDeltaTime), Is.True);
                    var move = approachFakie ? SkaterTool.CopingMove.TailStall : SkaterTool.CopingMove.RockToFakie;
                    Assert.That(course.Get("m_StallMove"), Is.EqualTo(move));
                    Assert.That((float)course.Get("m_CopingEntrySpeed"), Is.EqualTo(surfaceTravel.magnitude).Within(0.001f));
                    float entryAngle = (float)course.Get("m_CopingEntryAngle");
                    if (headOn)
                        Assert.That(entryAngle, Is.EqualTo(90f).Within(0.01f));
                    else
                        Assert.That(entryAngle, Is.LessThan(45f));
                    object[] pose = { 0.45f, Vector3.zero, Quaternion.identity };
                    course.Invoke("EvaluateStallPose", pose);
                    var holdRotation = (Quaternion)pose[2];
                    var holdPosition = (Vector3)pose[1];
                    Assert.That(Vector3.Dot(holdRotation * Vector3.forward, Vector3.right),
                        approachFakie ? Is.GreaterThan(0.3f) : Is.LessThan(-0.9f));
                    if (approachFakie)
                        Assert.That(Vector3.Distance(holdPosition, SkaterTool.DropInBoardCenter(
                            (Vector3)course.Get("m_StallLip"), holdRotation, course.Meter)),
                            Is.LessThan(0.001f));

                    course.Invoke("AdvanceCopingStall", 1f);
                    Assert.That(course.Body.isKinematic, Is.False);
                    Assert.That(course.Get("m_RidingFakie"), Is.EqualTo(!approachFakie));
                    Assert.That(course.Get("m_Heading"), Is.EqualTo(approachFakie ? Vector3.right : Vector3.left));
                    Assert.That(course.Body.linearVelocity.x, Is.GreaterThan(0f));
                    Assert.That(course.Body.linearVelocity.y, Is.LessThan(0f));
                }
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MirroredTransitionsKeepTheLeadingEndThroughCopingStalls()
        {
            yield return new EnterPlayMode();
            foreach (bool mirrored in new[] { false, true })
            {
                using var course = new Course(0.55f);
                Quaternion yaw = Quaternion.AngleAxis(mirrored ? 180f : 0f, Vector3.up);
                course.Ramp.transform.rotation = yaw;
                var rail = course.AddRail(ledge: false);
                Vector3 inward = yaw * Vector3.right;
                if (mirrored)
                    rail.GetType().GetField("FaceDirections").SetValue(rail, new[] { -inward, -inward });
                var board = new GameObject("Test board pose").transform;
                board.SetParent(course.Body.transform, false);
                course.Set("m_Model", board);
                Physics.SyncTransforms();
                var probe = new Ray(yaw * new Vector3(0.30f, 1.1f, 0f) * course.Meter, -inward);
                Assert.That(course.Ramp.Raycast(probe, out var hit, course.Meter), Is.True);
                Vector3 downhill = SkaterTool.DropInForward(inward, hit.normal);
                Vector3 lip = Vector3.up * (1.2f * course.Meter);

                foreach (bool fakie in new[] { false, true })
                {
                    Vector3 noseSide = fakie ? inward : -inward;
                    board.rotation = Quaternion.LookRotation(fakie ? downhill : -downhill, hit.normal);
                    course.Set("m_Heading", noseSide);
                    course.Set("m_RidingFakie", !fakie);
                    course.Set("m_GrindCooldown", 0f);
                    course.Set("m_AirCooldown", 0f);
                    course.Set("m_RampApproachTime", 0.3f);
                    course.Set("m_RampApproachSurface", course.Ramp);
                    course.Set("m_RampApproachUp", hit.normal);
                    course.Set("m_RampApproachVelocity", -downhill * course.Meter);
                    Vector3 velocity = -downhill * (2.4f * course.Meter);
                    course.Body.position = lip + inward * (0.12f * course.Meter);
                    course.Body.linearVelocity = velocity;

                    Assert.That(course.Invoke("UpdateRampTricks", true, hit, velocity, Time.fixedDeltaTime), Is.True);
                    Assert.That(course.Get("m_StallMove"), Is.EqualTo(fakie
                        ? SkaterTool.CopingMove.TailStall : SkaterTool.CopingMove.RockToFakie));
                    Assert.That(course.Get("m_RidingFakie"), Is.EqualTo(fakie));
                    foreach (float progress in new[] { 0f, 0.14f, 0.28f, 0.60f, 0.85f, 1f })
                    {
                        object[] pose = { progress, Vector3.zero, Quaternion.identity };
                        course.Invoke("EvaluateStallPose", pose);
                        var rotation = (Quaternion)pose[2];
                        Assert.That(Vector3.Dot(rotation * Vector3.forward, noseSide), Is.GreaterThan(0.15f),
                            $"The board swapped ends at {progress:P0} of the stall (mirrored: {mirrored}, fakie: {fakie}).");
                    }

                    course.Invoke("AdvanceCopingStall", 1f);
                    Assert.That(Vector3.Dot((Vector3)course.Get("m_Heading"), noseSide), Is.GreaterThan(0.95f));
                    Assert.That(Vector3.Dot(course.Body.linearVelocity, downhill), Is.GreaterThan(0f));
                }
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator StanceArrowStaysOnTheDeckWithoutGroundSupport()
        {
            yield return new EnterPlayMode();
            using (var course = new Course())
            {
                var head = new GameObject("Test headset").transform;
                head.SetParent(course.Body.transform.parent, false);
                var deck = new GameObject("Test deck").transform;
                deck.SetParent(course.Body.transform, false);
                course.Set("m_BoardVisuals", deck);
                course.Invoke("CreateSkaterLocator", head);
                course.Invoke("CreatePushDirectionArrow");

                var arrow = (MeshRenderer)course.Get("m_PushDirectionArrow");
                Assert.That(arrow.enabled, Is.True);
                Assert.That(arrow.transform.parent, Is.SameAs(deck));
                Assert.That(arrow.transform.localPosition.z, Is.GreaterThan(0f));
                Material regular = arrow.sharedMaterial;
                course.Set("m_RidingFakie", true);
                course.Invoke("UpdatePushDirectionArrow");
                Assert.That(arrow.enabled, Is.True);
                Assert.That(arrow.transform.localPosition.z, Is.LessThan(0f));
                Assert.That(arrow.sharedMaterial, Is.Not.SameAs(regular));
                course.Invoke("ReleaseSkaterLocator");
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SteepRunoutBelowTheLipKeepsTheBoardHeading()
        {
            yield return new EnterPlayMode();
            using (var course = new Course(0.55f))
            {
                course.AddRail(ledge: false);
                Physics.SyncTransforms();
                Vector3 probe = new Vector3(0.30f, 0.65f, 0f) * course.Meter;
                Assert.That(course.Ramp.Raycast(new Ray(probe, Vector3.left), out var hit, course.Meter), Is.True);
                Vector3 downhill = SkaterTool.DropInForward(Vector3.right, hit.normal);

                foreach (bool approachFakie in new[] { false, true })
                {
                    Vector3 heading = approachFakie ? Vector3.right : Vector3.left;
                    course.Set("m_Heading", heading);
                    course.Set("m_RidingFakie", approachFakie);
                    course.Set("m_AirCooldown", 0f);
                    course.Set("m_GrindCooldown", 0.3f);
                    course.Set("m_RampApproachTime", 0.3f);
                    course.Set("m_KickTurnReady", 0.3f);
                    course.Set("m_RampApproachSurface", course.Ramp);
                    course.Set("m_RampApproachVelocity", -downhill * course.Meter);
                    course.Body.position = hit.point + hit.normal * (0.09f * course.Meter);
                    course.Body.linearVelocity = -downhill * (0.10f * course.Meter);

                    Assert.That(course.Invoke("UpdateRampTricks", true, hit, course.Body.linearVelocity, Time.fixedDeltaTime),
                        Is.True);
                    Assert.That(course.Get("m_KickTurnTime"), Is.EqualTo(0f));
                    Assert.That(course.Get("m_Heading"), Is.EqualTo(heading));
                    Assert.That(course.Get("m_RidingFakie"), Is.EqualTo(!approachFakie));
                    Assert.That(Vector3.Dot(course.Body.linearVelocity, downhill), Is.EqualTo(0f).Within(0.001f));
                }
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void SidewaysWheelGripFallsOnSteepDescendingSlides()
        {
            Vector3 normal = new Vector3(0.99f, 0.14f, 0f).normalized;
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, normal).normalized;
            Assert.That(SkaterTool.SidewaysSteeringGrip(Vector3.up, Vector3.right, Vector3.forward), Is.EqualTo(1f));
            Assert.That(SkaterTool.SidewaysSteeringGrip(normal, downhill, downhill), Is.EqualTo(1f));
            Assert.That(SkaterTool.SidewaysSteeringGrip(normal, downhill, Vector3.forward), Is.LessThan(0.3f));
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
                var points = new[]
                {
                    m_Ramp.transform.TransformPoint(0f, 1.2f, -2f),
                    m_Ramp.transform.TransformPoint(0f, 1.2f, 2f),
                };
                var rail = System.Activator.CreateInstance(type, new object[] { points });
                type.GetField("HasDeck").SetValue(rail, true);
                type.GetField("IsObstacle").SetValue(rail, ledge);
                type.GetField("Surface").SetValue(rail, m_Ramp);
                ((IList)Get("m_CopingRails")).Add(rail);
                if (!ledge)
                {
                    type.GetField("FaceDirections").SetValue(rail, new[] { m_Ramp.transform.right, m_Ramp.transform.right });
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
