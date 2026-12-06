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
        [TestCase(44f, 1.2f, (int)SkaterTool.CopingMove.RockToFakie, false)]
        [TestCase(45f, 1.4f, (int)SkaterTool.CopingMove.RockToFakie, false)]
        [TestCase(46f, 1.2f, (int)SkaterTool.CopingMove.RockToFakie, false)]
        [TestCase(44f, 1.4f, (int)SkaterTool.CopingMove.TailStall, true)]
        [TestCase(45f, 1.4f, (int)SkaterTool.CopingMove.TailStall, true)]
        [TestCase(46f, 1.2f, (int)SkaterTool.CopingMove.TailStall, true)]
        [TestCase(45f, 3f, (int)SkaterTool.CopingMove.SlashGrind, false)]
        [TestCase(46f, 3f, (int)SkaterTool.CopingMove.Boardslide, false)]
        [TestCase(74f, 3f, (int)SkaterTool.CopingMove.Boardslide, false)]
        [TestCase(76f, 3f, (int)SkaterTool.CopingMove.RockToFakie, false)]
        [TestCase(90f, 2.4f, (int)SkaterTool.CopingMove.RockToFakie, false)]
        [TestCase(90f, 2.4f, (int)SkaterTool.CopingMove.TailStall, true)]
        [TestCase(45f, 3.2f, (int)SkaterTool.CopingMove.SlashGrind, false)]
        [TestCase(46f, 3.2f, (int)SkaterTool.CopingMove.Air, false)]
        [TestCase(90f, 5f, (int)SkaterTool.CopingMove.Air, false)]
        [TestCase(160f, 5f, (int)SkaterTool.CopingMove.SlashGrind, false)]
        public void SkaterChoosesTheCopingTrickBySpeedAndApproach(float angle, float speed, int expected, bool fakie)
        {
            Vector3 travel = Quaternion.AngleAxis(angle, Vector3.up) * Vector3.forward;
            Assert.That(SkaterTool.SelectCopingMove(travel + Vector3.up, Vector3.forward, speed, fakie: fakie),
                Is.EqualTo((SkaterTool.CopingMove)expected));
        }

        [TestCase(1.4f, (int)SkaterTool.CopingSpeed.Slow)]
        [TestCase(1.401f, (int)SkaterTool.CopingSpeed.Medium)]
        [TestCase(3.199f, (int)SkaterTool.CopingSpeed.Medium)]
        [TestCase(3.2f, (int)SkaterTool.CopingSpeed.Fast)]
        public void CopingSpeedUsesTheTrickSelectionThresholds(float speed, int tier)
        {
            Assert.That(SkaterTool.GetCopingSpeed(speed), Is.EqualTo((SkaterTool.CopingSpeed)tier));
        }

        [Test]
        public void CopingAngleUsesPlanarTravelAndTrickSpeedIncludesMotionAlongTheClimb()
        {
            var travel = new Vector3(1.2f, 1.2f, 0f);
            Assert.That(SkaterTool.CopingApproachAngle(travel, Vector3.forward), Is.EqualTo(90f).Within(0.01f));
            Assert.That(SkaterTool.CopingApproachAngle(travel, -Vector3.forward), Is.EqualTo(90f).Within(0.01f));
            Assert.That(SkaterTool.GetCopingSpeed(travel.magnitude), Is.EqualTo(SkaterTool.CopingSpeed.Medium));
            Assert.That(SkaterTool.SelectCopingMove(travel, Vector3.forward, travel.magnitude),
                Is.EqualTo(SkaterTool.CopingMove.RockToFakie));
            Assert.That(SkaterTool.SelectCopingMove(travel, Vector3.forward, travel.magnitude, standalone: true),
                Is.EqualTo(SkaterTool.CopingMove.Boardslide));
        }

        [Test]
        public void SkaterCanRequestAFiftyFiftyAtTheCoping()
        {
            Assert.That(SkaterTool.SelectCopingMove(Vector3.forward, Vector3.forward, 2.4f, true),
                Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
            Assert.That(SkaterTool.SelectCopingMove(Vector3.right, Vector3.forward, 2.4f, true),
                Is.EqualTo(SkaterTool.CopingMove.RockToFakie));
            Assert.That(SkaterTool.SelectCopingMove(Vector3.forward, Vector3.forward, 0.2f, true),
                Is.EqualTo(SkaterTool.CopingMove.RockToFakie));
            Assert.That(SkaterTool.SelectCopingMove(Vector3.forward, Vector3.forward, 0.2f, standalone: true),
                Is.EqualTo(SkaterTool.CopingMove.AxleStall));
        }

        [TestCase(74f, false)]
        [TestCase(75f, false)]
        [TestCase(76f, true)]
        public void SteepApproachRollsBackAboveSeventyFiveDegrees(float angle, bool rollsBack)
        {
            Vector3 travel = Quaternion.AngleAxis(-angle, Vector3.up) * Vector3.forward;
            Assert.That(SkaterTool.ShouldRollBackBelowLip(new Vector3(0.6f, 0.8f, 0f), travel), Is.EqualTo(rollsBack));
        }

        [Test]
        public void KickTurnWaitsForTheTopOfTheClimb()
        {
            var ramp = new Vector3(-0.6f, 0.8f, 0f);
            var uphill = new Vector3(0.8f, 0.6f, 0f);
            Assert.That(SkaterTool.CanKickTurnBelowLip(ramp, uphill * 0.2f), Is.True);
            Assert.That(SkaterTool.CanKickTurnBelowLip(ramp, uphill * 2f), Is.False);
            Assert.That(SkaterTool.CanKickTurnBelowLip(ramp, -uphill * 2f), Is.False);
            Assert.That(SkaterTool.CanKickTurnBelowLip(Vector3.up, Vector3.zero), Is.False);
        }

        [TestCase("PunkSkater")]
        [TestCase("MetalSkater")]
        [TestCase("EmoSkater")]
        [TestCase("StylizedPunkSkater")]
        public void SkaterAvatarImportsAsASkinnedModel(string name)
        {
            var avatar = Resources.Load<GameObject>("SkaterAvatar/" + name);
            Assert.That(avatar, Is.Not.Null);
            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(renderers, Has.Length.AtLeast(name == "StylizedPunkSkater" ? 1 : 2));
            var bones = avatar.GetComponentsInChildren<Transform>();
            foreach (string requiredBone in new[] { "Hips", "Spine2", "Head", "LeftFoot", "RightFoot",
                "LeftForeArm", "RightForeArm" })
                Assert.That(System.Array.Exists(bones, bone => bone.name.EndsWith(requiredBone)), Is.True, requiredBone);
            if (name == "PunkSkater")
            {
                Assert.That(Resources.Load<Texture2D>("SkaterAvatar/Skin"), Is.Not.Null);
                var skin = System.Array.Find(avatar.GetComponentsInChildren<SkinnedMeshRenderer>(),
                    renderer => renderer.name == "Teen Skater Body");
                Assert.That(skin, Is.Not.Null);
                Assert.That(skin.sharedMaterial.name, Does.Contain("Teen Skater Body"));
            }
            if (name == "StylizedPunkSkater")
            {
                Assert.That(Resources.Load<Texture2D>("SkaterAvatar/StylizedPunkAlbedo"), Is.Not.Null);
                Assert.That(renderers[0].sharedMaterial.name, Does.Contain("StylizedPunkAlbedo"));
                Assert.That(renderers[0].bones, Has.Length.AtLeast(50));
                Assert.That(renderers[0].sharedMesh.vertexCount, Is.GreaterThan(5000));
            }
            if (name is "MetalSkater" or "EmoSkater")
                Assert.That(Resources.Load<Texture2D>("SkaterAvatar/" + name + "Hair"), Is.Not.Null);
            var shader = Resources.Load<Shader>("SkaterAvatar/PunkSkaterSurface");
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            foreach (string texture in new[] { "Skin", "Eyes", "Brows", "Lashes", "Teeth" })
                Assert.That(Resources.Load<Texture2D>("SkaterAvatar/" + texture), Is.Not.Null);
        }

        [Test]
        public void SkaterStickDirectionsFollowHeadYawEvenWhenLookingDown()
        {
            var view = Quaternion.Euler(90f, 90f, 0f);
            Assert.That(Vector3.Dot(SkaterTool.ViewRelativeTravel(Vector2.up, view), Vector3.right), Is.GreaterThan(0.99f));
            Assert.That(Vector3.Dot(SkaterTool.ViewRelativeTravel(Vector2.down, view), Vector3.left), Is.GreaterThan(0.99f));
            Assert.That(Vector3.Dot(SkaterTool.ViewRelativeTravel(Vector2.left, view), Vector3.forward), Is.GreaterThan(0.99f));
            Assert.That(Vector3.Dot(SkaterTool.ViewRelativeTravel(Vector2.right, view), Vector3.back), Is.GreaterThan(0.99f));
            Assert.That(SkaterTool.ViewRelativeTravel(Vector2.zero, view), Is.EqualTo(Vector3.zero));
            Assert.That(SkaterTool.GrindExitAngle(Vector3.forward, Vector3.right, 1f), Is.GreaterThan(70f));
        }

        [Test]
        public void SkaterSteeringRedirectsWithoutLosingSpeed()
        {
            var velocity = new Vector3(4f, 0f, 8f);
            var redirected = SkaterTool.RedirectRollingVelocity(velocity, Vector3.forward, 0.02f);
            Assert.That(redirected.magnitude, Is.EqualTo(velocity.magnitude).Within(0.0001f));
            Assert.That(Vector3.Angle(redirected, Vector3.forward),
                Is.LessThan(Vector3.Angle(velocity, Vector3.forward)));
        }

        [Test]
        public void SkaterDropInUsesTheAuthoredRampFaceAlongTheStroke()
        {
            var stroke = new StrokeData
            {
                m_Flags = SketchMemoryScript.StrokeFlags.TransitionControllerHeading |
                    TransitionBrush.FlagsForQuarterTurns(2),
                m_ControlPoints = new[]
                {
                    new PointerManager.ControlPoint { m_Pos = Vector3.zero, m_Orient = Quaternion.identity },
                    new PointerManager.ControlPoint { m_Pos = Vector3.forward, m_Orient = Quaternion.Euler(0, 90, 0) },
                }
            };
            Assert.That(Vector3.Dot(TransitionBrush.RideFaceDirection(stroke, 0, false), Vector3.left),
                Is.GreaterThan(0.999f));
            Assert.That(Vector3.Dot(TransitionBrush.RideFaceDirection(stroke, 1, false), Vector3.forward),
                Is.GreaterThan(0.999f));
        }

        [Test]
        public void SkaterPumpRewardsDownhillAndBankedTurns()
        {
            var ramp = new Vector3(-0.6f, 0.8f, 0f);
            var uphill = new Vector3(3.2f, 2.4f, 0f);
            Assert.That(SkaterTool.PumpWindowBoost(ramp, uphill, 0f), Is.Zero);
            Assert.That(SkaterTool.PumpWindowBoost(ramp, -uphill, 0f), Is.GreaterThan(1f));
            Assert.That(SkaterTool.PumpWindowBoost(ramp, Vector3.forward * 4f, 0.8f), Is.GreaterThan(0.5f));
            Assert.That(SkaterTool.PumpWindowBoost(Vector3.up, Vector3.forward * 4f, 0.8f), Is.Zero);
        }

        [Test]
        public void SkaterAirRequiresAnUphillRampApproachAndCompletesTheSpinEarly()
        {
            var ramp = new Vector3(-0.8f, 0.6f, 0f);
            var climb = new Vector3(3f, 4f, 0f);
            Assert.That(SkaterTool.IsClimbingRamp(ramp, climb), Is.True);
            Assert.That(SkaterTool.IsClimbingRamp(ramp, climb * 0.5f), Is.True);
            Assert.That(SkaterTool.IsClimbingRamp(ramp, new Vector3(0f, 2f, 5f)), Is.False);
            Assert.That(SkaterTool.IsClimbingRamp(ramp, -climb), Is.False);
            Assert.That(SkaterTool.IsClimbingRamp(Vector3.up, climb), Is.False);
            Assert.That(SkaterTool.AirSpinDegrees(0f), Is.EqualTo(0f));
            Assert.That(SkaterTool.AirSpinDegrees(0.48f), Is.InRange(70f, 110f));
            Assert.That(SkaterTool.AirSpinDegrees(0.8f), Is.EqualTo(180f));
        }

        [Test]
        public void SkaterUsesSteeringDirectionAndExaggeratesHigherAirs()
        {
            Assert.That(SkaterTool.AirTurnDirection(0.6f, -1f), Is.EqualTo(1f));
            Assert.That(SkaterTool.AirTurnDirection(-0.6f, 1f), Is.EqualTo(-1f));
            Assert.That(SkaterTool.AirTurnDirection(0f, 1f), Is.EqualTo(1f));
            Assert.That(SkaterTool.AirPoseIntensity(2f), Is.GreaterThan(SkaterTool.AirPoseIntensity(0.6f)));
            Assert.That(SkaterTool.AirGrabTarget(-1f).x, Is.LessThan(0f));
            Assert.That(SkaterTool.AirGrabTarget(1f).x, Is.GreaterThan(0f));
        }

        [Test]
        public void GripSlideSweepRecognizesBothDirectionsAndRejectsNeutralOrOppositeFlicks()
        {
            Assert.That(SkaterTool.SlideStickSweep(Vector2.up, Vector2.right, 0f), Is.EqualTo(90f));
            Assert.That(SkaterTool.SlideStickSweep(Vector2.up, Vector2.left, 0f), Is.EqualTo(-90f));
            Assert.That(SkaterTool.SlideStickSweep(Vector2.up, Vector2.down, 50f), Is.Zero);
            Assert.That(SkaterTool.SlideStickSweep(Vector2.up, Vector2.zero, 50f), Is.Zero);
            Assert.That(SkaterTool.SlideStickSweep(Vector2.up, Vector2.up, 0f), Is.Zero);
        }


        [Test]
        public void SkaterPushLiftsThenPlantsTheCorrectFoot()
        {
            var forward = Vector3.forward;
            Assert.That(SkaterTool.PushHeadingAtRest(forward, Vector3.zero, true), Is.EqualTo(forward));
            Assert.That(SkaterTool.PushHeadingAtRest(forward, Vector3.left, false), Is.EqualTo(Vector3.left));
            Assert.That(SkaterTool.PushHeadingAtRest(forward, Vector3.left, true), Is.EqualTo(Vector3.right));
            Assert.That(SkaterTool.RidingFakie(Vector3.back * 4f, forward, 10f, false), Is.True);
            Assert.That(SkaterTool.RidingFakie(forward * 4f, forward, 10f, true), Is.False);
            Assert.That(SkaterTool.RidingFakie(Vector3.zero, forward, 10f, true), Is.True);

            foreach (bool switchPush in new[] { false, true })
            {
                Vector3 travel = switchPush ? Vector3.back : Vector3.forward;
                Vector3 riderRight = Vector3.Cross(Vector3.up, travel);
                Vector3 pushSide = switchPush ? -riderRight : riderRight;
                var start = SkaterTool.PushFootPosition(0f, switchPush);
                var plant = SkaterTool.PushFootPosition(0.40f, switchPush);
                var toeOff = SkaterTool.PushFootPosition(0.68f, switchPush);
                Assert.That(SkaterTool.PushFootPosition(0.22f, switchPush).y, Is.GreaterThan(start.y));
                Assert.That(Vector3.Dot(plant, travel), Is.GreaterThan(0.20f));
                Assert.That(Vector3.Dot(plant, pushSide), Is.GreaterThan(0.15f));
                Assert.That(plant.y, Is.LessThan(0f));
                float previousReach = Vector3.Dot(start, travel);
                for (int frame = 1; frame <= 16; frame++)
                {
                    Vector3 shoe = SkaterTool.PushFootPosition(0.40f * frame / 16f, switchPush);
                    float reach = Vector3.Dot(shoe, travel);
                    Assert.That(reach, Is.GreaterThan(previousReach));
                    Assert.That(Vector3.Dot(shoe, pushSide), Is.GreaterThan(0f));
                    previousReach = reach;
                }
                var crossedContact = -pushSide * 0.2f + travel * 0.2f;
                var safeContact = SkaterTool.PushFootPosition(0.5f, switchPush, crossedContact);
                Assert.That(Vector3.Dot(safeContact, pushSide), Is.AtLeast(0.14f));
                Assert.That(Vector3.Dot(toeOff, travel), Is.LessThan(-0.20f));
                Assert.That(SkaterTool.PushFootPosition(0.84f, switchPush).y, Is.GreaterThan(start.y));
                Assert.That(SkaterTool.PushFootPosition(1f, switchPush), Is.EqualTo(start));
            }


            Assert.That(SkaterTool.PushFootAlignment(0f), Is.Zero);
            Assert.That(SkaterTool.PushFootAlignment(0.55f), Is.EqualTo(1f));
            Assert.That(SkaterTool.PushFootAlignment(1f), Is.Zero);
            float slowContact = SkaterTool.PushContactSeconds(0f);
            Assert.That(SkaterTool.PushContactSeconds(8f), Is.LessThan(slowContact * 0.3f));
            Assert.That(SkaterTool.PushPhase(0.18f, slowContact), Is.EqualTo(0.40f).Within(0.001f));
            Assert.That(SkaterTool.PushPhase(0.18f + slowContact, slowContact), Is.EqualTo(0.68f).Within(0.001f));
        }


        [Test]
        public void SkaterSlashLeansInAndBoardslideClearsTheDeckSideWheel()
        {
            Vector3 inward = Vector3.left;
            Quaternion slash = SkaterTool.SlashGrindRotation(Vector3.forward, inward);
            Assert.That(Vector3.Dot(slash * Vector3.forward, inward), Is.GreaterThan(0.45f));
            Assert.That(Vector3.Dot(slash * Vector3.up, inward), Is.GreaterThan(0.5f));
            Vector3 truck = Vector3.one;
            Vector3 center = SkaterTool.SlashGrindBoardCenter(truck, slash, 1f);
            Assert.That(Vector3.Dot(center - truck, inward), Is.GreaterThan(0.14f));
            Assert.That(Vector3.Distance(center + slash * new Vector3(0f, -0.076f, -0.222f), truck), Is.LessThan(0.001f));

            Quaternion slide = SkaterTool.BoardslideRotation(inward);
            Vector3 outsideWheelFromDeck = new(0f, -0.09f + 0.0085f, -0.222f);
            Assert.That((slide * outsideWheelFromDeck).y, Is.GreaterThan(0.02f));
        }

        [Test]
        public void BoardBanksIntoTurnsAndItsWheelsSpinInBothDirections()
        {
            Assert.That(SkaterTool.BoardLocalLean(1f, false), Is.EqualTo(1f));
            Assert.That(SkaterTool.BoardLocalLean(1f, true), Is.EqualTo(-1f));
            Assert.That(SkaterTool.RollingBoardBank(1f, 4f, false), Is.LessThan(-12f));
            Assert.That(SkaterTool.RollingBoardBank(1f, 4f, true), Is.GreaterThan(12f));
            Assert.That(SkaterTool.RollingBoardBank(1f, 0f, false), Is.Zero);
            Assert.That(SkaterTool.AdvanceWheelAngle(90f, 1f, 0.01f), Is.GreaterThan(90f));
            Assert.That(SkaterTool.AdvanceWheelAngle(90f, -1f, 0.01f), Is.LessThan(90f));
            Assert.That(SkaterTool.AdvanceWheelAngle(90f, 0f, 1f), Is.EqualTo(90f));
        }

        [Test]
        public void BoardBanksAtCruisingSpeedAndEasesOutOfTheTurn()
        {
            float turn = SkaterTool.RollingTurnDemand(24f, 1f);
            float bank = SkaterTool.RollingBoardBank(turn, 0.55f, false);
            Assert.That(bank, Is.LessThan(-30f));
            Assert.That(SkaterTool.RollingBoardBank(turn, 0.55f, true), Is.EqualTo(-bank));
            Assert.That(SkaterTool.UpdateRollingBoardBank(bank, 0f, 0.10f), Is.LessThan(-18f));
            Assert.That(SkaterTool.UpdateRollingBoardBank(bank, -bank, 0.10f), Is.GreaterThan(0f));
        }

        [Test]
        public void TriggerHandsAlwaysChooseTheSameEndOfTheBoard()
        {
            Assert.That(SkaterTool.OllieTriggerDirection(true, false), Is.EqualTo(1));
            Assert.That(SkaterTool.OllieTriggerDirection(false, true), Is.EqualTo(-1));
            Assert.That(SkaterTool.OllieTriggerDirection(false, false), Is.Zero);
        }

        [Test]
        public void LocatorPointsTowardTheOffscreenSkater()
        {
            Assert.That(SkaterTool.SkaterArrowDirection(new Vector3(-2f, 0f, 1f)), Is.EqualTo(Vector2.left));
            Assert.That(SkaterTool.SkaterArrowDirection(new Vector3(0f, 2f, 1f)), Is.EqualTo(Vector2.up));
            Assert.That(SkaterTool.SkaterArrowDirection(new Vector3(1f, 0f, -2f)), Is.EqualTo(Vector2.right));
        }

        [Test]
        public void CrossingTheWholeTileBandInOneTickStillRegistersAClick()
        {
            Assert.That(SkaterTool.TrySweptTileBand(new Vector3(0.1f, 0.1f, 0f),
                new Vector3(0.1f, -0.24f, 0f), Vector3.zero, Vector3.right, 1f, out _), Is.True);
            Assert.That(SkaterTool.TrySweptTileBand(new Vector3(0.8f, 0.1f, 0f),
                new Vector3(0.8f, -0.24f, 0f), Vector3.zero, Vector3.right, 1f, out _), Is.False);
        }

        [Test]
        public void TileContactIncludesTheLowerEdgeBelowRaisedCoping()
        {
            var stroke = new StrokeData { m_BrushScale = 1f };
            float lipDrop = TransitionBrush.TileStartBelowCoping(stroke, TransitionBrush.CopingKind.Pool) /
                App.METERS_TO_UNITS;
            Assert.That(lipDrop, Is.GreaterThan(0.05f));
            Vector3 edge = new Vector3(0.20f, -lipDrop - 0.18f, 0f);
            Assert.That(SkaterTool.TrySweptTileBand(edge, edge, Vector3.zero, Vector3.right, 1f, out _, lipDrop), Is.True);
            Vector3 below = edge + Vector3.down * 0.08f;
            Assert.That(SkaterTool.TrySweptTileBand(below, below, Vector3.zero, Vector3.right, 1f, out _, lipDrop), Is.False);
        }

        [Test]
        public void DeckAndVertContactsHaveDistinctBehavior()
        {
            Assert.That(SkaterTool.IsDeckContact(Vector3.up, 1f), Is.True);
            Assert.That(SkaterTool.IsDeckContact(Vector3.up, 0f), Is.False);
            Assert.That(SkaterTool.RideForward(Vector3.right, Vector3.right), Is.EqualTo(Vector3.down));
            Assert.That(SkaterTool.AimsForDeck(Vector3.right + Vector3.up, Vector3.right, Vector3.right), Is.True);
            Assert.That(SkaterTool.AimsForDeck(Vector3.right + Vector3.up, Vector3.left, Vector3.right), Is.False);
            Assert.That(SkaterTool.CanRollOnGrind(new Vector3(-6f, 0f, 20f), Vector3.forward, Vector3.left, 10f), Is.True);
            Assert.That(SkaterTool.CanRollOnGrind(Vector3.left * 20f, Vector3.forward, Vector3.left, 10f), Is.False);
            var wall = new Vector3(0.8f, 0.6f, 0f);
            Assert.That(SkaterTool.CanRecoverSideways(wall, Vector3.forward, Vector3.forward), Is.True);
            Assert.That(SkaterTool.CanRecoverSideways(wall, Vector3.forward, Vector3.forward * 2f), Is.False);
            Assert.That(SkaterTool.CanRecoverSideways(wall, Vector3.right, Vector3.zero), Is.False);
            var perch = Quaternion.Euler(-9f, 45f, 0f);
            Vector3 coping = new Vector3(2f, 3f, 4f);
            Vector3 board = SkaterTool.DropInBoardCenter(coping, perch, 1f);
            Assert.That(Vector3.Distance(board + perch * new Vector3(0f, 0.0134f, -0.320f), coping), Is.LessThan(0.001f));

            Vector3 original = coping - perch * new Vector3(0f, 0.039f, -0.393f);
            float setbackInches = Vector3.Dot(original - board, Quaternion.Euler(0f, 45f, 0f) * Vector3.forward) / 0.0254f;
            Assert.That(setbackInches, Is.EqualTo(3f).Within(0.1f));
        }

        [Test]
        public void DropInAimsDownTheFaceEvenWhenTheCopingHeadingIsSkewed()
        {
            Vector3 wall = new Vector3(0.999f, 0.044f, 0f).normalized;
            Vector3 direction = SkaterTool.DropInForward(new Vector3(0.96f, 0f, 0.28f), wall);
            Assert.That(Vector3.Dot(direction, wall), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(direction.y, Is.LessThan(-0.99f));
            Assert.That(direction.z, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(SkaterTool.DropInForward(Vector3.forward, Vector3.up), Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void SlashGrindsLastLongerAtHigherSpeedAlongTheCoping()
        {
            Assert.That(SkaterTool.SlashGrindDuration(0.9f), Is.InRange(0.4f, 0.5f));
            Assert.That(SkaterTool.SlashGrindDuration(3f), Is.GreaterThan(SkaterTool.SlashGrindDuration(1f)));
            Assert.That(SkaterTool.SlashGrindDuration(-6f), Is.EqualTo(SkaterTool.SlashGrindDuration(6f)));
            Assert.That(SkaterTool.SlashGrindDuration(7f), Is.GreaterThan(1.5f));
        }

        [Test]
        public void FiftyFiftyStickCanLiftTheNoseWithoutMovingTheRearTruck()
        {
            Assert.That(SkaterTool.FiveOPitchForStick(Vector3.zero, Vector3.forward), Is.Zero);
            Vector3[] headings = { Vector3.forward, Vector3.left, Vector3.right, Vector3.back };
            foreach (Vector3 heading in headings)
            {
                Assert.That(SkaterTool.FiveOPitchForStick(heading, heading), Is.Zero);
                Assert.That(SkaterTool.FiveOPitchForStick(Vector3.Cross(heading, Vector3.up), heading), Is.Zero);
                float pitch = SkaterTool.FiveOPitchForStick(-heading, heading);
                Assert.That(pitch, Is.GreaterThan(20f));
                var facing = Quaternion.LookRotation(heading);
                var tail = new Vector3(0f, -0.076f, -0.222f);
                Vector3 pivot = SkaterTool.FiveOTailPivot(heading, pitch, 1f);
                Vector3 rotated = facing * Quaternion.Euler(-pitch, 0f, 0f) * tail;
                Assert.That(Vector3.Distance(pivot + rotated, facing * tail), Is.LessThan(0.0001f));
            }
        }

        [Test]
        public void RampPassthroughKeepsOpaqueStrokesInTheSameMesh()
        {
            var triangles = Enumerable.Range(0, 12).ToArray();
            var marked = new System.Collections.Generic.List<BatchSubset>
            {
                new() { m_iTriIndex = 9, m_nTriIndex = 3 },
                new() { m_iTriIndex = 3, m_nTriIndex = 3 },
            };
            var (opaque, passthrough) = SkaterTool.SplitRampIndices(triangles, marked);
            Assert.That(opaque, Is.EqualTo(new[] { 0, 1, 2, 6, 7, 8 }));
            Assert.That(passthrough, Is.EqualTo(new[] { 3, 4, 5, 9, 10, 11 }));
        }

        [TestCase(0, false)]
        [TestCase(1, true)]
        public void TransitionSettingsShowsPassthroughForEveryBrushPage(int coping, bool tile)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/TransitionSettingsPanel.prefab");
            var parent = new GameObject("Inactive panel test root");
            parent.SetActive(false);
            try
            {
                var panel = Object.Instantiate(prefab, parent.transform).GetComponent<TransitionSettingsPanel>();
                var serialized = new SerializedObject(panel);
                var button = (TextActionButton)serialized.FindProperty("m_PassthroughButton").objectReferenceValue;
                var cutout = (TextActionButton)serialized.FindProperty("m_FloorCutoutButton").objectReferenceValue;
                var materials = (TextActionButton)serialized.FindProperty("m_MaterialsButton").objectReferenceValue;
                var autoOrient = (TextActionButton)serialized.FindProperty("m_AutoOrientButton").objectReferenceValue;
                var rampControls = (Transform)serialized.FindProperty("m_RampControls").objectReferenceValue;
                var content = typeof(TransitionSettingsPanel).GetNestedType("Content", BindingFlags.NonPublic);
                const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
                var applyLayout = typeof(TransitionSettingsPanel).GetMethod("ApplyLayout", instance);
                var materialsPage = typeof(TransitionSettingsPanel).GetField("m_MaterialsPage", instance);
                var displayedCutout = typeof(TransitionSettingsPanel).GetField("m_DisplayedFloorCutout", instance);

                void Layout(string name, int kind = 0, bool glazed = false) =>
                    applyLayout.Invoke(panel, new[] { System.Enum.Parse(content, name), (TransitionBrush.CopingKind)kind, (object)glazed });

                Assert.That(button.transform.IsChildOf(rampControls), Is.False);
                Layout("Transition", coping, tile);
                Assert.That(button.gameObject.activeSelf, Is.True);
                Assert.That(cutout.gameObject.activeSelf, Is.False);
                Assert.That(autoOrient.transform.localPosition.x, Is.LessThan(button.transform.localPosition.x));

                displayedCutout.SetValue(panel, false);
                Layout("Transition", coping, tile);
                Assert.That(cutout.gameObject.activeSelf, Is.True);
                Assert.That(cutout.transform.localPosition.x, Is.GreaterThan(button.transform.localPosition.x));

                if (coping != 0 || tile)
                {
                    Assert.That(materials.transform.localPosition.x, Is.GreaterThan(cutout.transform.localPosition.x));
                    Assert.That(materials.transform.localPosition.x, Is.GreaterThan(button.transform.localPosition.x));
                    materialsPage.SetValue(panel, true);
                    Layout("Transition", coping, tile);
                    Assert.That(button.gameObject.activeSelf, Is.True);
                    Assert.That(cutout.gameObject.activeSelf, Is.False);
                    Assert.That(rampControls.gameObject.activeSelf, Is.False);
                    Assert.That(button.transform.localPosition.x, Is.LessThan(materials.transform.localPosition.x));
                    materialsPage.SetValue(panel, false);
                }

                foreach (string name in new[] { "Brush", "Slab", "Icing", "DuctTape", "SteelCoping", "PoolCoping",
                    "PoolTile", "Obstacle", "Rail", "Stairs" })
                {
                    Layout(name);
                    Assert.That(button.gameObject.activeSelf, Is.True, name);
                    Assert.That(cutout.gameObject.activeSelf, Is.False, name);
                    Assert.That(button.transform.localPosition.x, Is.Zero, name);
                }

                Layout("Empty");
                Assert.That(button.gameObject.activeSelf, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }


        [Test]
        public void RampPassthroughHasASerializedEditButtonAndOcclusionShaders()
        {
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/TransitionSettingsPanel.prefab")
                .GetComponent<TransitionSettingsPanel>();
            var button = (TextActionButton)new SerializedObject(panel).FindProperty("m_PassthroughButton").objectReferenceValue;
            Assert.That(button.m_ButtonLabel, Is.EqualTo("Passthrough"));
            var action = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(action.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo("ToggleRampPassthrough"));

            var cutout = (TextActionButton)new SerializedObject(panel).FindProperty("m_FloorCutoutButton").objectReferenceValue;
            Assert.That(cutout.m_ButtonLabel, Is.EqualTo("Floor Cutout"));
            var cutoutAction = new SerializedObject(cutout).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                .GetArrayElementAtIndex(0);
            Assert.That(cutoutAction.FindPropertyRelative("m_MethodName").stringValue,
                Is.EqualTo(nameof(TransitionSettingsPanel.ToggleFloorCutout)));
            Assert.That(cutoutAction.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));

            var modularPanel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/ModularCopingPanel.prefab")
                .GetComponent<ModularCopingPanel>();
            var modularButton = (TextActionButton)new SerializedObject(modularPanel)
                .FindProperty("m_PassthroughButton").objectReferenceValue;
            Assert.That(modularButton.m_ButtonLabel, Is.EqualTo("Passthrough"));
            var modularAction = new SerializedObject(modularButton).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                .GetArrayElementAtIndex(0);
            Assert.That(modularAction.FindPropertyRelative("m_MethodName").stringValue,
                Is.EqualTo(nameof(ModularCopingPanel.TogglePassthrough)));
            Assert.That(modularAction.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(modularPanel));

            var maskShader = Resources.Load<Shader>("SkaterAvatar/SkaterOcclusion");
            var rampShader = Resources.Load<Shader>("SkaterAvatar/RampPassthrough");
            Assert.That(maskShader, Is.Not.Null);
            Assert.That(rampShader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(maskShader), Is.False);
            Assert.That(ShaderUtil.ShaderHasError(rampShader), Is.False);
        }

        [Test]
        public void HeldPumpWaitsForSpeedChargeAndCooldown()
        {
            Assert.That(SkaterTool.ShouldAutoPump(1f, 0.14f, 0f), Is.True);
            Assert.That(SkaterTool.ShouldAutoPump(0.1f, 0.2f, 0f), Is.False);
            Assert.That(SkaterTool.ShouldAutoPump(1f, 0.02f, 0f), Is.False);
            Assert.That(SkaterTool.ShouldAutoPump(1f, 0.14f, 0.2f), Is.False);
        }

        [Test]
        public void SkaterOcclusionMaskShowsOnlyThePortionBehindAnOpaqueRamp()
        {
            var shader = Resources.Load<Shader>("SkaterAvatar/SkaterOcclusion");
            var composite = Resources.Load<Shader>("SkaterAvatar/PunkSkaterSurface");
            Assert.That(shader, Is.Not.Null);
            Assert.That(composite, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(composite), Is.False);

            var oldTarget = RenderTexture.active;
            var target = new RenderTexture(32, 32, 24, RenderTextureFormat.ARGB32);
            var result = new RenderTexture(32, 32, 0, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            var material = new Material(shader);
            var overlay = new Material(composite);
            var quad = new Mesh
            {
                vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
                    new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            try
            {
                using var commands = new UnityEngine.Rendering.CommandBuffer();
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(UnityEngine.Rendering.RTClearFlags.All, Color.clear);
                var projection = Matrix4x4.Ortho(-1f, 1f, -1f, 1f, 0.1f, 8f);
                material.EnableKeyword("SKATER_EXPLICIT_EYE");
                commands.SetGlobalMatrix("_SkaterMaskEyeMatrix", GL.GetGPUProjectionMatrix(projection, true));
                commands.DrawMesh(quad, Place(0f, -3f, 1.4f), material, 0, 0);
                commands.DrawMesh(quad, Place(-0.45f, -2f, 0.78f), material, 0, 1);
                commands.DrawMesh(quad, Place(0.34f, -4f, 0.60f), material, 0, 1);
                commands.DrawMesh(quad, Place(-0.20f, -1f, 0.16f), material, 0, 2);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 32, 32), 0, 0);
                string row = string.Concat(pixels.GetPixels().Skip(16 * 32).Take(32).Select(color => color.r > 0.5f ? '1' : '0'));
                Assert.That(pixels.GetPixel(8, 16).r, Is.GreaterThan(0.95f), "Opaque ramp in front of rider, mask row " + row);
                Assert.That(pixels.GetPixel(21, 16).r, Is.LessThan(0.05f), "Visible rider");
                Assert.That(pixels.GetPixel(12, 16).r, Is.LessThan(0.05f), "Passthrough ramp in front of rider");
                Assert.That(pixels.GetPixel(3, 16).r, Is.LessThan(0.05f), "Opaque ramp outside rider silhouette");

                overlay.EnableKeyword("SKATER_XRAY");
                overlay.SetFloat("_SkaterZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                overlay.SetTexture("_SkaterLeftMask", target);
                overlay.SetMatrix("_SkaterLeftMaskVP", GL.GetGPUProjectionMatrix(projection, true));
                commands.Clear();
                commands.SetRenderTarget(result);
                commands.ClearRenderTarget(UnityEngine.Rendering.RTClearFlags.Color, Color.clear);
                commands.SetViewProjectionMatrices(Matrix4x4.identity, projection);
                commands.DrawMesh(quad, Place(0f, -3f, 1.4f), overlay);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = result;
                pixels.ReadPixels(new Rect(0, 0, 32, 32), 0, 0);
                Assert.That(pixels.GetPixel(8, 16).b, Is.GreaterThan(0.3f), "Blue X-ray overlay behind opaque ramp");
                Assert.That(pixels.GetPixel(21, 16).a, Is.LessThan(0.05f), "Visible rider has no overlay");
                Assert.That(pixels.GetPixel(12, 16).a, Is.LessThan(0.05f), "Passthrough hides the overlay");
            }
            finally
            {
                RenderTexture.active = oldTarget;
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(result);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(overlay);
                Object.DestroyImmediate(quad);
            }

            static Matrix4x4 Place(float x, float z, float width) => Matrix4x4.TRS(
                new Vector3(x, 0f, z), Quaternion.identity, new Vector3(width, 1f, 1f));
        }

        [Test]
        public void TileClickHasAFullLevelTransient()
        {
            AudioClip clip = SkaterTool.LoadSound("tile_roll_temp");
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.length, Is.EqualTo(0.1f).Within(0.001f));
            var samples = new float[clip.samples * clip.channels];
            Assert.That(clip.GetData(samples, 0), Is.True);
            Assert.That(samples.Max(sample => Mathf.Abs(sample)), Is.GreaterThan(0.85f));
        }

        [Test]
        public void RightStickStraightensTheSlashOrTipsItsNoseDown()
        {
            var straight = SkaterTool.SlashGrindRotation(Vector3.forward, Vector3.left, Vector2.up);
            var smith = SkaterTool.SlashGrindRotation(Vector3.forward, Vector3.left, Vector2.down);
            Assert.That(Vector3.Dot(straight * Vector3.forward, Vector3.forward), Is.GreaterThan(0.999f));
            Assert.That((smith * Vector3.forward).y, Is.LessThan(-0.35f));
            Assert.That(SkaterTool.SmithAmount(Vector2.left), Is.EqualTo(1f));
        }

        [Test]
        public void TruckHangersStayLevelAndSteerInOppositeDirections()
        {
            const float bank = 22f;
            var roll = Quaternion.AngleAxis(bank, Vector3.forward);
            var nose = roll * SkaterTool.TruckRotation(bank, true);
            var tail = roll * SkaterTool.TruckRotation(bank, false);
            Assert.That(Vector3.Angle(nose * Vector3.up, Vector3.up), Is.LessThan(0.01f));
            Assert.That(Vector3.Angle(tail * Vector3.up, Vector3.up), Is.LessThan(0.01f));
            Assert.That((nose * Vector3.forward).x, Is.LessThan(-0.15f));
            Assert.That((tail * Vector3.forward).x, Is.GreaterThan(0.15f));
            var parts = SkaterTool.LoadSkateboardModel().GetComponentsInChildren<MeshFilter>();
            Assert.That(parts.Select(part => part.name), Does.Contain("Truck_Nose"));
            Assert.That(parts.Select(part => part.name), Does.Contain("Truck_Tail"));
            Assert.That(parts.Select(part => part.name), Does.Contain("Board deck"));
        }

        [Test]
        public void HoldingTheTriggerLongerChargesAHigherOllie()
        {
            Assert.That(SkaterTool.OllieHeightMeters(0f), Is.GreaterThan(0f));
            Assert.That(SkaterTool.OllieHeightMeters(0.6f), Is.GreaterThan(SkaterTool.OllieHeightMeters(0.2f)));
            Assert.That(SkaterTool.OllieHeightMeters(0f), Is.EqualTo(0.06f).Within(0.001f));
            Assert.That(SkaterTool.OllieHeightMeters(2f), Is.EqualTo(1.55f).Within(0.001f));
            Assert.That(SkaterTool.OllieHeightMeters(2f), Is.EqualTo(SkaterTool.OllieHeightMeters(0.70f)));
            Assert.That(SkaterTool.OllieChargePitch(0.6f), Is.GreaterThan(SkaterTool.OllieChargePitch(0.2f)));
            Assert.That(SkaterTool.OllieFootOffset(0.12f, false, 1f).z, Is.LessThan(0f));
            Assert.That(SkaterTool.OllieFootOffset(0.35f, true, 1f).z, Is.GreaterThan(0f));
            Assert.That(SkaterTool.OllieFootOffset(0.35f, true, -1f).z, Is.LessThan(0f));
            Assert.That(SkaterTool.OllieFootOffset(1f, true, 1f), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void AnimationPanelWiresPlaybackAndEditingControls()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/AnimationEditorPanel.prefab");
            Assert.That(prefab, Is.Not.Null);
            var panel = prefab.GetComponent<AnimationEditorPanel>();
            Assert.That(panel.Type, Is.EqualTo(BasePanel.PanelType.AnimationEditor));
            var data = new SerializedObject(panel);
            var content = prefab.transform.Find("Mesh");
            Assert.That(data.FindProperty("m_CharacterHeight").objectReferenceValue,
                Is.SameAs(content.Find("Character Height").GetComponent<TMPro.TextMeshPro>()));
            Assert.That(data.FindProperty("m_LowerCharacterHeight").objectReferenceValue,
                Is.SameAs(content.Find("Lower Character Height").GetComponent<TextActionButton>()));
            Assert.That(data.FindProperty("m_RaiseCharacterHeight").objectReferenceValue,
                Is.SameAs(content.Find("Raise Character Height").GetComponent<TextActionButton>()));
            Assert.That(prefab.GetComponentsInChildren<TMPro.TextMeshPro>(true)
                .Any(label => label.text.Contains("Grip moves preview")), Is.False);
            var expected = new System.Collections.Generic.Dictionary<string, string>
            {
                ["Previous Animation"] = nameof(AnimationEditorPanel.PreviousAnimation),
                ["Current Animation"] = nameof(AnimationEditorPanel.NextAnimation),
                ["Next Animation"] = nameof(AnimationEditorPanel.NextAnimation),
                ["Previous Character"] = nameof(AnimationEditorPanel.PreviousCharacter),
                ["Current Character"] = nameof(AnimationEditorPanel.NextCharacter),
                ["Next Character"] = nameof(AnimationEditorPanel.NextCharacter),
                ["Lower Character Height"] = nameof(AnimationEditorPanel.LowerCharacterHeight),
                ["Raise Character Height"] = nameof(AnimationEditorPanel.RaiseCharacterHeight),
                ["Smaller Targets"] = nameof(AnimationEditorPanel.SmallerTargets),
                ["Larger Targets"] = nameof(AnimationEditorPanel.LargerTargets),
                ["Onion Skin"] = nameof(AnimationEditorPanel.ToggleOnion),
                ["Lower Opacity"] = nameof(AnimationEditorPanel.LowerOpacity),
                ["Raise Opacity"] = nameof(AnimationEditorPanel.RaiseOpacity),
                ["Add Key"] = nameof(AnimationEditorPanel.AddKey),
                ["Delete Key"] = nameof(AnimationEditorPanel.DeleteKey),
                ["< 0.05s"] = nameof(AnimationEditorPanel.NudgeEarlier),
                ["0.05s >"] = nameof(AnimationEditorPanel.NudgeLater),
                ["Prev Key"] = nameof(AnimationEditorPanel.PreviousKey),
                ["Next Key"] = nameof(AnimationEditorPanel.NextKey),
                ["Select"] = nameof(AnimationEditorPanel.SelectHandles),
                ["Move"] = nameof(AnimationEditorPanel.Move),
                ["Rotate"] = nameof(AnimationEditorPanel.Rotate),
                ["Play"] = nameof(AnimationEditorPanel.Play),
                ["Less Lead In"] = nameof(AnimationEditorPanel.LessLeadIn),
                ["More Lead In"] = nameof(AnimationEditorPanel.MoreLeadIn),
                ["Less Lead Out"] = nameof(AnimationEditorPanel.LessLeadOut),
                ["More Lead Out"] = nameof(AnimationEditorPanel.MoreLeadOut),
                ["Less Blend In"] = nameof(AnimationEditorPanel.LessBlendIn),
                ["More Blend In"] = nameof(AnimationEditorPanel.MoreBlendIn),
                ["Less Blend Out"] = nameof(AnimationEditorPanel.LessBlendOut),
                ["More Blend Out"] = nameof(AnimationEditorPanel.MoreBlendOut),
                ["Save"] = nameof(AnimationEditorPanel.Save),
                ["Undo"] = nameof(AnimationEditorPanel.Undo),
                ["Redo"] = nameof(AnimationEditorPanel.Redo),
                ["Copy Key"] = nameof(AnimationEditorPanel.CopyKey),
                ["Paste Key"] = nameof(AnimationEditorPanel.PasteKey),
                ["Loop"] = nameof(AnimationEditorPanel.Loop)
            };
            var buttons = prefab.GetComponentsInChildren<TextActionButton>(true);
            Assert.That(buttons.Length, Is.EqualTo(expected.Count));
            foreach (var button in buttons)
            {
                var call = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                    .GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(expected[button.gameObject.name]));
            }
        }

        [Test]
        public void OllieKeyframesInterpolateAndRoundTripAllJoints()
        {
            var clip = new SkaterPoseClip();
            for (int i = 0; i < (int)SkaterPoseTarget.Count; i++)
                clip.Set(3, (SkaterPoseTarget)i, new SkaterPoseOffset
                    { Position = Vector3.up * (i + 1), Rotation = Quaternion.AngleAxis(10f + i, Vector3.forward) });

            var roundTrip = SkaterPoseClip.Load(JsonUtility.ToJson(clip));
            for (int i = 0; i < (int)SkaterPoseTarget.Count; i++)
            {
                var joint = (SkaterPoseTarget)i;
                Assert.That(roundTrip.Get(3, joint).Position, Is.EqualTo(Vector3.up * (i + 1)));
                float middle = (SkaterPoseClip.OllieTimes[2] + SkaterPoseClip.OllieTimes[3]) * 0.5f;
                var sample = roundTrip.Sample(middle, joint);
                Assert.That(sample.Position.y, Is.EqualTo((i + 1) * 0.5f).Within(0.0001f));
                Assert.That(Quaternion.Angle(sample.Rotation, Quaternion.identity), Is.EqualTo((10f + i) * 0.5f).Within(0.001f));
                Assert.That(roundTrip.Get(4, joint).Position, Is.EqualTo(Vector3.zero));
            }
        }

        [Test]
        public void OllieElbowTargetsPreserveLegacyKeyframeEdits()
        {
            const int legacyJointCount = 8;
            var oldOffsets = Enumerable.Range(1, legacyJointCount * SkaterPoseClip.OllieTimes.Length)
                .Select(i => JsonUtility.ToJson(new SkaterPoseOffset
                    { Position = Vector3.right * i, Rotation = Quaternion.Euler(0f, i, 0f) }));
            var clip = SkaterPoseClip.Load("{\"m_Offsets\":[" + string.Join(",", oldOffsets) + "]}");
            for (int frame = 0; frame < SkaterPoseClip.OllieTimes.Length; ++frame)
            {
                Assert.That(clip.Get(frame, SkaterPoseTarget.FrontHand).Position.x,
                    Is.EqualTo(frame * legacyJointCount + 1));
                Assert.That(clip.Get(frame, SkaterPoseTarget.Board).Position.x,
                    Is.EqualTo((frame + 1) * legacyJointCount));
                Assert.That(clip.Get(frame, SkaterPoseTarget.FrontElbow).Position, Is.EqualTo(Vector3.zero));
                Assert.That(clip.Get(frame, SkaterPoseTarget.BackElbow).Rotation, Is.EqualTo(Quaternion.identity));
            }
        }

        [Test]
        public void AnimationBlendKeysAreEditableAndKeepTheMainClipBoundaries()
        {
            var target = new GameObject("Animation lead test");
            target.SetActive(false);
            try
            {
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SkaterTool);
                var editor = target.AddComponent<SkaterTool>();
                type.GetField("m_EditingAnimation", instance).SetValue(editor, true);
                type.GetField("m_AnimationLeadSteps", instance).SetValue(editor, new Vector2Int(3, 7));
                var selected = type.GetField("m_SelectedAnimation", instance);
                foreach (SkaterAnimation animation in System.Enum.GetValues(typeof(SkaterAnimation)))
                {
                    var clip = new SkaterPoseClip(animation);
                    type.GetField("m_" + animation + "PoseClip", instance).SetValue(editor, clip);
                    selected.SetValue(editor, animation);
                    var padding = editor.AnimationLeadPadding;
                    editor.SeekAnimationTime(0f);
                    editor.CopyAnimationKey();
                    editor.ToggleAnimationPlayback();
                    Assert.That(editor.AnimationClock, Is.EqualTo(-padding.x));
                    Assert.That(editor.AnimationStatus.Playing, Is.True);
                    editor.ToggleAnimationPlayback();
                    int count = clip.KeyCount;
                    foreach (float outside in new[] { -padding.x * 0.5f, clip.Duration + padding.y * 0.5f })
                    {
                        float fraction = AnimationTimeline.TimeFraction(outside, clip.Duration, padding);
                        float time = AnimationTimeline.TimeAtFraction(fraction, clip.Duration, padding);
                        Assert.That(time, Is.EqualTo(outside).Within(0.0001f));
                        editor.SeekAnimationTime(time);
                        Assert.That(editor.AnimationClock, Is.EqualTo(time));
                        Assert.That(editor.AnimationStatus.Frame, Is.EqualTo(-1));
                        Assert.That(editor.CanAddAnimationKey, Is.False);
                        Assert.That(editor.AnimationEditActions.Paste, Is.False);
                        editor.AddAnimationKey();
                        editor.PasteAnimationKey();
                        Assert.That(clip.KeyCount, Is.EqualTo(count));
                    }
                    editor.StepAnimationKey(-1);
                    Assert.That(editor.AnimationStatus.Frame, Is.EqualTo(count - 1));

                    float start = clip.Start;
                    float end = clip.Duration;
                    float blendIn = start - 0.5f * clip.BlendTiming.x;
                    float blendOut = end + 0.5f * clip.BlendTiming.y;
                    editor.SeekAnimationTime(blendIn);
                    Assert.That(editor.CanAddAnimationKey, Is.True, animation.ToString());
                    editor.AddAnimationKey();
                    Assert.That(clip.IsBlendKey(editor.AnimationStatus.Frame), Is.True);
                    Assert.That(clip.BlendWeight(blendIn), Is.EqualTo(0.5f).Within(0.001f));
                    editor.SeekAnimationTime(blendOut);
                    Assert.That(editor.AnimationEditActions.Paste, Is.True, animation.ToString());
                    editor.PasteAnimationKey();
                    Assert.That(clip.KeyCount, Is.EqualTo(count + 2));
                    Assert.That(clip.Start, Is.EqualTo(start));
                    Assert.That(clip.Duration, Is.EqualTo(end));
                    Assert.That(clip.CoreKeyCount, Is.EqualTo(count));
                    Assert.That(clip.KeySeconds(0), Is.EqualTo(blendIn).Within(0.0001f));
                    Assert.That(clip.KeySeconds(clip.KeyCount - 1), Is.EqualTo(blendOut).Within(0.0001f));

                    var reopened = SkaterPoseClip.Load(JsonUtility.ToJson(clip), animation);
                    Assert.That(reopened.KeyCount, Is.EqualTo(clip.KeyCount), animation.ToString());
                    Assert.That(reopened.KeySeconds(0), Is.EqualTo(blendIn).Within(0.0001f));
                    Assert.That(reopened.KeySeconds(reopened.KeyCount - 1), Is.EqualTo(blendOut).Within(0.0001f));
                    Assert.That(reopened.Duration, Is.EqualTo(end));
                }
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void AnimationPlaybackUsesFirstKeyBoundaryAndLoopsAcrossLeadRegions()
        {
            var owner = new GameObject("Animation playback test");
            owner.SetActive(false);
            try
            {
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SkaterTool);
                var editor = owner.AddComponent<SkaterTool>();
                var clip = new SkaterPoseClip(SkaterAnimation.RockToFakie);
                Assert.That(clip.Nudge(0, 1), Is.True);
                float first = clip.KeySeconds(0);
                var padding = new Vector2(0.3f, 0.5f);
                float start = first - padding.x;
                float end = clip.Duration + padding.y;
                type.GetField("m_SelectedAnimation", instance).SetValue(editor, SkaterAnimation.RockToFakie);
                type.GetField("m_RockToFakiePoseClip", instance).SetValue(editor, clip);
                type.GetField("m_EditingAnimation", instance).SetValue(editor, true);
                type.GetField("m_AnimationLeadSteps", instance).SetValue(editor, new Vector2Int(3, 5));
                var advance = type.GetMethod("AdvanceAnimationPlayback", instance);
                void Advance(float dt) => advance.Invoke(editor, new object[] { dt });

                editor.SeekAnimationTime(clip.Duration * 0.5f);
                editor.ToggleAnimationPlayback();
                Assert.That(editor.AnimationClock, Is.EqualTo(start).Within(0.0001f));
                float firstTick = AnimationTimeline.TimeFraction(first, clip.Duration, padding, first);
                Assert.That(firstTick, Is.EqualTo(padding.x / (end - start)).Within(0.0001f));
                Assert.That(AnimationTimeline.TimeAtFraction(firstTick, clip.Duration, padding, first),
                    Is.EqualTo(first).Within(0.0001f));
                Advance(padding.x);
                Assert.That(editor.AnimationClock, Is.EqualTo(first).Within(0.0001f));
                Assert.That(editor.AnimationStatus.Playing, Is.True);
                Advance(0.01f);
                Assert.That(editor.AnimationClock, Is.EqualTo(first + 0.01f).Within(0.0001f));

                editor.ToggleAnimationPlayback();
                float paused = editor.AnimationClock;
                editor.ToggleAnimationPlayback();
                Assert.That(editor.AnimationClock, Is.EqualTo(paused));
                type.GetField("m_AnimationLoop", instance).SetValue(editor, true);
                Advance(end - paused + 0.04f);
                Assert.That(editor.AnimationClock, Is.EqualTo(start + 0.04f).Within(0.0001f));
                Assert.That(editor.AnimationStatus.Playing, Is.True);

                editor.SeekAnimationTime(first - 0.005f);
                Assert.That(editor.AnimationStatus.Frame, Is.EqualTo(-1));
                Assert.That(editor.CanAddAnimationKey, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [UnityTest]
        public IEnumerator AnimationTimelineShowsKeyTicksAndColoredBlendBoundaries()
        {
            yield return new EnterPlayMode();
            var owner = new GameObject("Animation timeline test", typeof(BoxCollider));
            try
            {
                var timeline = owner.AddComponent<AnimationTimeline>();
                var clip = new SkaterPoseClip(SkaterAnimation.RockToFakie);
                Vector2 blend = clip.BlendTiming;
                int leadKey = clip.AddTimelineKey(clip.Start - 0.5f * blend.x);
                int exitKey = clip.AddTimelineKey(clip.Duration + 0.5f * blend.y);
                var padding = new Vector2(0.4f, 0.5f);
                const float width = 7f;
                timeline.SetTrackWidth(width);
                timeline.UpdatePosition(clip, 1, clip.Start, -1, padding);

                float X(float time) =>
                    (AnimationTimeline.TimeFraction(time, clip.Duration, padding, clip.Start) - 0.5f) * width;
                Renderer Marker(string name) => owner.transform.Find(name).GetComponent<Renderer>();
                void CheckBoundary(string name, float time, Color color)
                {
                    var marker = Marker(name);
                    Assert.That(marker.enabled, Is.True);
                    Assert.That(marker.sharedMaterial.color, Is.EqualTo(color));
                    Assert.That(marker.transform.localPosition.x, Is.EqualTo(X(time)).Within(0.0001f));
                }
                CheckBoundary("Blend in start", clip.Start - blend.x, AnimationTimeline.BlendInColor);
                CheckBoundary("Blend in end", clip.Start, AnimationTimeline.BlendInColor);
                CheckBoundary("Blend out start", clip.Duration, AnimationTimeline.BlendOutColor);
                CheckBoundary("Blend out end", clip.Duration + blend.y, AnimationTimeline.BlendOutColor);

                var keys = owner.GetComponentsInChildren<Renderer>()
                    .Where(renderer => renderer.name == "Keyframe tick").ToArray();
                var regularKey = keys[clip.FirstCoreKey + 1];
                foreach (int key in new[] { leadKey, exitKey })
                {
                    Assert.That(keys[key].enabled, Is.True);
                    Assert.That(keys[key].sharedMaterial, Is.SameAs(regularKey.sharedMaterial));
                    Assert.That(keys[key].transform.localScale, Is.EqualTo(regularKey.transform.localScale));
                    Assert.That(keys[key].transform.localPosition.x, Is.EqualTo(X(clip.KeySeconds(key))).Within(0.0001f));
                }

                timeline.UpdatePosition(clip, 1, clip.Start, -1, blend * 0.75f);
                Assert.That(Marker("Blend in start").enabled, Is.False);
                Assert.That(Marker("Blend out end").enabled, Is.False);
                Assert.That(Marker("Blend in end").enabled, Is.True);
                Assert.That(Marker("Blend out start").enabled, Is.True);
            }
            finally
            {
                Object.Destroy(owner);
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void AnimationTimelineUsesClipTimingAndSelectsNearestKeys()
        {
            foreach (var animation in (SkaterAnimation[])System.Enum.GetValues(typeof(SkaterAnimation)))
            {
                var clip = new SkaterPoseClip(animation);
                for (int key = 0; key < clip.KeyCount; key++)
                {
                    float seconds = clip.KeySeconds(key);
                    Assert.That(clip.NearestKey(seconds), Is.EqualTo(key));
                    Assert.That(clip.NearKey(key, seconds), Is.True);
                    Assert.That(clip.PreviewPhase(seconds), Is.EqualTo(clip.KeyPhase(key)).Within(0.0001f));
                }
                Assert.That(clip.NearestKey(-1f), Is.Zero);
                Assert.That(clip.NearestKey(clip.Duration + 1f), Is.EqualTo(clip.KeyCount - 1));
            }
            var idle = new SkaterPoseClip(SkaterAnimation.Idle);
            Assert.That(idle.TimelinePosition(idle.KeySeconds(idle.KeyCount - 1)), Is.EqualTo(0.75f));
            Assert.That(SkaterTool.AdjacentAnimation(SkaterAnimation.Ollie, -1), Is.EqualTo(SkaterAnimation.TailTap));
            Assert.That(SkaterTool.AdjacentAnimation(SkaterAnimation.BacksideAir, 1), Is.EqualTo(SkaterAnimation.RockToFakie));
            Assert.That(SkaterTool.AdjacentAnimation(SkaterAnimation.RockToFakie, 1), Is.EqualTo(SkaterAnimation.TailTap));
            Assert.That(SkaterTool.AdjacentAnimation(SkaterAnimation.TailTap, 1), Is.EqualTo(SkaterAnimation.Ollie));
        }

        [Test]
        public void AnimationKeyClipboardAndHistoryOnlyOverwriteOnSave()
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            const string preference = "Skater.TailTapPoseClip.v1";
            bool hadPreference = PlayerPrefs.HasKey(preference);
            string previous = PlayerPrefs.GetString(preference);
            var owner = new GameObject("Animation history test");
            owner.SetActive(false);
            try
            {
                var tool = owner.AddComponent<SkaterTool>();
                var type = typeof(SkaterTool);
                var clip = new SkaterPoseClip(SkaterAnimation.TailTap);
                var joint = SkaterPoseTarget.BackFoot;
                var edit = new SkaterPoseOffset
                {
                    Position = new Vector3(0.14f, 0.025f, 0f),
                    Rotation = Quaternion.Euler(8f, 20f, -4f),
                };
                clip.Set(0, joint, edit);
                type.GetField("m_TailTapPoseClip", instance).SetValue(tool, clip);
                type.GetField("m_SelectedAnimation", instance).SetValue(tool, SkaterAnimation.TailTap);
                type.GetField("m_EditingAnimation", instance).SetValue(tool, true);
                PlayerPrefs.SetString(preference, JsonUtility.ToJson(clip));

                tool.CopyAnimationKey();
                tool.StepAnimationKey(1);
                float time = clip.KeySeconds(1);
                tool.PasteAnimationKey();
                Assert.That(tool.EditorPoseClip.Get(1, joint).Position, Is.EqualTo(edit.Position));
                Assert.That(tool.EditorPoseClip.Get(1, joint).Rotation, Is.EqualTo(edit.Rotation));
                Assert.That(tool.EditorPoseClip.KeySeconds(1), Is.EqualTo(time));
                Assert.That(tool.AnimationEditActions.Save, Is.True);
                Assert.That(SkaterPoseClip.Load(PlayerPrefs.GetString(preference), SkaterAnimation.TailTap)
                    .Get(1, joint).Position, Is.EqualTo(Vector3.zero));

                tool.UndoAnimationEdit();
                Assert.That(tool.EditorPoseClip.Get(1, joint).Position, Is.EqualTo(Vector3.zero));
                Assert.That(tool.AnimationEditActions.Save, Is.False);
                tool.RedoAnimationEdit();
                Assert.That(tool.EditorPoseClip.Get(1, joint).Position, Is.EqualTo(edit.Position));

                tool.SaveAnimation();
                Assert.That(tool.AnimationEditActions.Save, Is.False);
                var saved = SkaterPoseClip.Load(PlayerPrefs.GetString(preference), SkaterAnimation.TailTap);
                Assert.That(saved.Get(1, joint).Position, Is.EqualTo(edit.Position));
                Assert.That(saved.KeySeconds(1), Is.EqualTo(time));

                tool.UndoAnimationEdit();
                Assert.That(tool.AnimationEditActions.Save, Is.True);
                int count = tool.EditorPoseClip.KeyCount;
                tool.AddAnimationKey();
                Assert.That(tool.EditorPoseClip.KeyCount, Is.EqualTo(count + 1));
                Assert.That(tool.AnimationEditActions.Redo, Is.False);
                tool.UndoAnimationEdit();
                Assert.That(tool.EditorPoseClip.KeyCount, Is.EqualTo(count));
            }
            finally
            {
                if (hadPreference)
                    PlayerPrefs.SetString(preference, previous);
                else
                    PlayerPrefs.DeleteKey(preference);
                PlayerPrefs.Save();
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void AnimationRingCursorAndTrackballFollowTheDragGeometry()
        {
            var center = new Vector3(4f, 2f, 7f);
            Vector3 axis = new Vector3(0.25f, 0.8f, -0.35f).normalized;
            Vector3 start = Vector3.Cross(Vector3.forward, axis).normalized;
            const float radius = 2f;
            var cursor = SkaterTool.AnimationRingCursor(center, start, axis, radius, -124f) - center;
            Assert.That(cursor.magnitude, Is.EqualTo(radius).Within(0.0001f));
            Assert.That(Vector3.Dot(cursor, axis), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(Vector3.SignedAngle(start, cursor, axis), Is.EqualTo(-124f).Within(0.001f));

            var surface = SkaterTool.AnimationTrackballVector(new Vector3(0.8f, 0.6f), radius, Vector3.forward);
            Assert.That(surface.magnitude, Is.EqualTo(1f).Within(0.0001f));
            var turn = Quaternion.FromToRotation(Vector3.forward, surface);
            Assert.That(Mathf.Abs(turn.x), Is.GreaterThan(0.1f));
            Assert.That(Mathf.Abs(turn.y), Is.GreaterThan(0.1f));
            Assert.That(SkaterTool.AnimationTrackballVector(Vector3.right * 5f, radius, Vector3.forward),
                Is.EqualTo(Vector3.right));
        }

        [TestCase(0, 1f)]
        [TestCase(1, 1f)]
        [TestCase(0, 0.5f)]
        [TestCase(1, 0.5f)]
        public void AnimationTruckPivotStaysFixedInTheDisplayedPose(int truck, float weight)
        {
            var rolling = new SkaterPoseOffset { Position = Vector3.back * 0.14f, Rotation = Quaternion.Euler(3f, -9f, 4f) };
            var start = new SkaterPoseOffset { Position = new Vector3(1f, 0.7f, -0.1f), Rotation = Quaternion.Euler(-11f, 9f, 37f) };
            var changed = SkaterTool.RotateBoardAroundTruck(start, Quaternion.Euler(40f, -15f, 5f), truck, weight, rolling.Rotation);
            var axle = SkaterTool.TruckAxlePosition(truck);
            Vector3 Position(SkaterPoseOffset pose)
            {
                var shown = SkaterPoseOffset.Blend(rolling, pose, weight);
                return shown.Position + shown.Rotation * axle;
            }
            Assert.That(Vector3.Distance(Position(start), Position(changed)), Is.LessThan(0.0001f));
        }

        [Test]
        public void RockRampPitchFollowsTheFaceAndPreservesCopingContact()
        {
            var clip = new SkaterPoseClip(SkaterAnimation.RockToFakie);
            Vector3 referenceNormal = new Vector3(0f, 0.45f, -0.893f).normalized;
            Vector3 shallow = Quaternion.AngleAxis(28f, Vector3.right) * referenceNormal;
            Vector3 steep = Quaternion.AngleAxis(-22f, Vector3.right) * referenceNormal;
            var pitch = new Vector2(SkaterTool.RockRampPitch(shallow), SkaterTool.RockRampPitch(steep));
            Assert.That(Vector3.Angle(SkaterTool.RockRampRotation(clip, clip.Start, pitch) * referenceNormal, shallow),
                Is.LessThan(0.05f));
            Assert.That(Vector3.Angle(SkaterTool.RockRampRotation(clip, clip.Duration, pitch) * referenceNormal, steep),
                Is.LessThan(0.05f));
            Assert.That(SkaterTool.RockRampRotation(clip, clip.RockContactSeconds.Value, pitch), Is.EqualTo(Quaternion.identity));
            const float lipAngle = 1.1f;
            var lip = SkaterTool.AnimationRampProfile(lipAngle, lipAngle, 0.95f);
            var below = SkaterTool.AnimationRampProfile(lipAngle, lipAngle - 0.01f, 0.95f);
            Assert.That(lip, Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Angle(lip - below, new Vector3(0f, Mathf.Sin(lipAngle), Mathf.Cos(lipAngle))),
                Is.LessThan(0.5f));
        }

        [Test]
        public void AnimationGizmoClampsOnlyTheSelectedAxis()
        {
            var start = new Vector3(-0.2f, 0.6f, 0.7f);
            var end = SkaterTool.ApplySingleAxisOffset(start, new Vector3(5f, 0.4f, -0.6f), 0);
            Assert.That(end.x, Is.GreaterThan(start.x));
            Assert.That(end.y, Is.EqualTo(start.y));
            Assert.That(end.z, Is.EqualTo(start.z));
            Assert.That(end.magnitude, Is.LessThanOrEqualTo(1.25001f));
        }

        [Test]
        public void AnimationKeyTimingAndInsertedPosesSurviveSaveAndDelete()
        {
            var roll = new SkaterPoseClip(SkaterAnimation.Push);
            var joint = SkaterPoseTarget.FrontFoot;
            var edit = new SkaterPoseOffset { Position = Vector3.up, Rotation = Quaternion.identity };
            roll.Set(1, joint, edit);
            int originalCount = roll.KeyCount;
            float oldTime = roll.KeySeconds(1);
            float oldPhase = roll.KeyPhase(1);
            Assert.That(roll.Nudge(1, 1), Is.True);
            Assert.That(roll.KeySeconds(1), Is.EqualTo(oldTime + 0.05f).Within(0.0001f));
            Assert.That(roll.KeyPhase(1), Is.EqualTo(oldPhase));
            var crowded = roll.Clone();
            Assert.That(crowded.Nudge(1, 1), Is.True);
            Assert.That(crowded.Nudge(1, 1), Is.True);
            Assert.That(crowded.Nudge(1, 1), Is.False, "The key cannot cross its neighbor");

            float time = roll.InsertionTime(1);
            var atInsertion = roll.SampleSeconds(time, joint);
            int key = roll.AddKey(time);
            Assert.That(key, Is.EqualTo(2));
            Assert.That(roll.Get(key, joint).Position, Is.EqualTo(atInsertion.Position));
            Assert.That(roll.AddKey(time), Is.EqualTo(-1));
            var restored = SkaterPoseClip.Load(JsonUtility.ToJson(roll), SkaterAnimation.Push);
            Assert.That(restored.KeyCount, Is.EqualTo(originalCount + 1));
            Assert.That(restored.KeySeconds(1), Is.EqualTo(oldTime + 0.05f).Within(0.0001f));
            Assert.That(restored.KeySeconds(key), Is.EqualTo(time).Within(0.0001f));
            Assert.That(restored.Get(key, joint).Position, Is.EqualTo(atInsertion.Position));
            Assert.That(restored.DeleteKey(key), Is.True);
            Assert.That(restored.KeyCount, Is.EqualTo(originalCount));
            Assert.That(restored.Get(1, joint).Position, Is.EqualTo(edit.Position));
            Assert.That(restored.KeyLabel(2), Is.EqualTo("Reach"));
        }

        [Test]
        public void BacksideAirEditsRoundTripAndApplyDuringTheBacksideTrick()
        {
            var clip = new SkaterPoseClip(SkaterAnimation.BacksideAir);
            const int apex = 3;
            var edit = new SkaterPoseOffset { Position = Vector3.up * 0.25f, Rotation = Quaternion.identity };
            clip.Set(apex, SkaterPoseTarget.FrontHand, edit);
            var saved = SkaterPoseClip.Load(JsonUtility.ToJson(clip), SkaterAnimation.BacksideAir);
            float phase = SkaterPoseClip.Times(SkaterAnimation.BacksideAir)[apex];
            Assert.That(saved.Sample(phase, SkaterPoseTarget.FrontHand).Position, Is.EqualTo(edit.Position));
            Assert.That(SkaterPoseClip.KeyName(SkaterAnimation.BacksideAir, apex), Is.EqualTo("Apex"));

            var owner = new GameObject("Backside air test");
            owner.SetActive(false);
            try
            {
                var tool = owner.AddComponent<SkaterTool>();
                var type = typeof(SkaterTool);
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                type.GetField("m_OlliePoseClip", instance).SetValue(tool, new SkaterPoseClip());
                type.GetField("m_BacksideAirPoseClip", instance).SetValue(tool, saved);
                type.GetField("m_AirDuration", instance).SetValue(tool, 1f);
                type.GetField("m_AirTime", instance).SetValue(tool, phase);
                var spin = type.GetField("m_AirSpinSign", instance);
                var offset = type.GetMethod("AnimationOffset", instance);
                var args = new object[] { SkaterPoseTarget.FrontHand };
                spin.SetValue(tool, -1f);
                Assert.That(((SkaterPoseOffset)offset.Invoke(tool, args)).Position, Is.EqualTo(edit.Position));
                spin.SetValue(tool, 1f);
                Assert.That(((SkaterPoseOffset)offset.Invoke(tool, args)).Position, Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void AnimationSelectionRectangleUsesProjectedHandleCenters()
        {
            var view = new GameObject("Animation selection camera");
            try
            {
                var camera = view.AddComponent<Camera>();
                Vector2 first = new(0.72f, 0.82f);
                Vector2 last = new(0.33f, 0.25f);
                Rect box = SkaterTool.SelectionRectangle(first, last);
                Vector3 aim = camera.ViewportToWorldPoint(new Vector3(first.x, first.y, 10f));
                Vector3 controller = new(0.6f, -0.4f, 0.5f);
                Assert.That(SkaterTool.TryProjectSelectionAim(camera, new Ray(controller, aim - controller),
                    10f, out var projected), Is.True);
                Assert.That(Vector2.Distance(projected, first), Is.LessThan(0.0001f));
                Assert.That(SkaterTool.SelectionRectangleContains(box, new Vector3(0.5f, 0.5f, 7f)), Is.True);
                Assert.That(SkaterTool.SelectionRectangleContains(box, new Vector3(0.5f, 0.5f, 23f)), Is.True);
                Assert.That(SkaterTool.SelectionRectangleContains(box, new Vector3(0.5f, 0.5f, -2f)), Is.False);
                Assert.That(SkaterTool.SelectionRectangleContains(box, new Vector3(0.8f, 0.5f, 7f)), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(view);
            }
        }

        [Test]
        public void RockKeysCarryMotionThroughAnUnevenlySpacedPose()
        {
            var clip = new SkaterPoseClip(SkaterAnimation.RockToFakie);
            while (clip.KeyCount > 3)
                clip.DeleteKey(clip.KeyCount - 1);

            for (int i = 0; i < clip.KeyCount; i++)
            {
                float seconds = clip.KeySeconds(i);
                var position = Vector3.forward * seconds;
                var rotation = Quaternion.Euler(0f, seconds * 90f, 0f);
                // An equivalent quaternion with the opposite sign must not change the rotation path.
                if (i == 1)
                    rotation = rotation.Negated();
                clip.SetRockRoot(i, new Pose(position, rotation));
                clip.Set(i, SkaterPoseTarget.Board, new SkaterPoseOffset { Position = position, Rotation = rotation });
            }

            float time = clip.KeySeconds(1);
            const float dt = 0.0005f;
            var key = clip.SampleRockRoot(time);
            Assert.That(key.position, Is.EqualTo(Vector3.forward * time));
            foreach (float direction in new[] { -1f, 1f })
            {
                float step = direction * dt;
                var root = clip.SampleRockRoot(time + step);
                var board = clip.SampleSeconds(time + step, SkaterPoseTarget.Board);
                Assert.That(board.Position, Is.EqualTo(root.position));
                Assert.That(Quaternion.Angle(board.Rotation, root.rotation), Is.LessThan(0.01f));
                Assert.That((root.position.z - key.position.z) / step, Is.EqualTo(1f).Within(0.03f));
                var turn = Quaternion.Inverse(key.rotation) * root.rotation;
                float yaw = Mathf.DeltaAngle(0f, turn.eulerAngles.y);
                Assert.That(yaw / step, Is.EqualTo(90f).Within(2f));
            }
        }

        [Test]
        public void RockBlendKeysContributeAtTheirPartialPoseWeight()
        {
            var clip = new SkaterPoseClip(SkaterAnimation.RockToFakie);
            var preview = typeof(SkaterTool).GetMethod("PreviewLiveRock", BindingFlags.Static | BindingFlags.NonPublic);
            float lead = clip.RockBlendTiming.x;
            float time = clip.Start - 0.5f * lead;
            Pose At() => (Pose)preview.Invoke(null, new object[] { clip, lead + time - clip.Start });
            var original = At();
            int key = clip.AddTimelineKey(time);
            Assert.That(key, Is.EqualTo(0));
            Assert.That(Vector3.Distance(At().position, original.position), Is.LessThan(0.0001f));
            var authored = clip.RockRootKey(key);
            var correction = new Vector3(0.04f, 0.12f, -0.03f);
            clip.SetRockRoot(key, new Pose(authored.position + correction, authored.rotation));
            // The half-weight correction is rotated into the approach slope.
            Assert.That(Vector3.Distance(At().position, original.position), Is.EqualTo(0.5f * correction.magnitude).Within(0.0001f));
        }

        [TestCase((int)SkaterAnimation.RockToFakie)]
        [TestCase((int)SkaterAnimation.TailTap)]
        [TestCase((int)SkaterAnimation.BacksideAir)]
        public void PreviewSkaterRidesTheFaceAndRunoutOutsideTheTrick(int animationIndex)
        {
            var animation = (SkaterAnimation)animationIndex;
            var owner = new GameObject("Ramp preview test");
            owner.SetActive(false);
            try
            {
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SkaterTool);
                var tool = owner.AddComponent<SkaterTool>();
                var clip = new SkaterPoseClip(animation);
                type.GetField("m_SelectedAnimation", instance).SetValue(tool, animation);
                type.GetField("m_OlliePoseClip", instance).SetValue(tool, new SkaterPoseClip());
                type.GetField("m_" + animation + "PoseClip", instance).SetValue(tool, clip);
                type.GetField("m_EditingAnimation", instance).SetValue(tool, true);
                type.GetField("m_AnimationStage", instance).SetValue(tool, TrTransform.identity);
                var clock = type.GetField("m_AnimationEditorClock", instance);
                var transform = type.GetMethod("AnimationPreviewTransform", instance);
                Vector3 normal = (Vector3)type.GetProperty("PreviewRampNormal", instance).GetValue(tool);

                Pose At(float seconds)
                {
                    clock.SetValue(tool, seconds);
                    var (position, rotation) = ((Vector3, Quaternion))transform.Invoke(tool, null);
                    return new Pose(position / App.METERS_TO_UNITS, rotation);
                }

                foreach (float time in new[] { clip.Start - 1.2f, clip.Start - 0.28f, clip.Start - 0.15f,
                    clip.Duration + 0.15f, clip.Duration + 0.28f, clip.Duration + 1.2f })
                {
                    var pose = At(time);
                    float minimum = float.PositiveInfinity;
                    for (int truck = 0; truck < 2; ++truck)
                    {
                        Vector3 axle = pose.position + pose.rotation * SkaterTool.TruckAxlePosition(truck);
                        minimum = Mathf.Min(minimum, axle.y - SkaterTool.PreviewRampWheelHeight(axle.z, normal));
                    }
                    Assert.That(minimum, Is.EqualTo(0f).Within(0.0001f), $"Wheel contact at {time:0.00}s");
                }

                var flat = At(clip.Start - 1.2f);
                var approach = At(clip.Start - 0.15f);
                Assert.That(approach.position.y, Is.GreaterThan(flat.position.y));
                Assert.That(approach.position.z, Is.GreaterThan(flat.position.z));
                Assert.That((flat.rotation * Vector3.up).y, Is.EqualTo(1f).Within(0.0001f));
                Assert.That((approach.rotation * Vector3.up).y, Is.LessThan(0.99f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PreviewRampClearsAPenetratingBoardAndKeepsAirborneKeys()
        {
            Vector3 normal = new Vector3(0f, 0.45f, -0.893f).normalized;
            var rolling = SkaterTool.PreviewRampRidePose(normal, 0.48f, noseUphill: true);
            var sunk = new Pose(rolling.position - Vector3.up * 0.12f, rolling.rotation);
            var cleared = SkaterTool.FitPreviewRampBoard(sunk, SkaterPoseOffset.Identity, normal);
            Assert.That(Vector3.Distance(cleared.position, rolling.position), Is.LessThan(0.0001f));
            var airborne = new Pose(rolling.position + Vector3.up * 0.5f, rolling.rotation);
            Assert.That(SkaterTool.FitPreviewRampBoard(airborne, SkaterPoseOffset.Identity, normal), Is.EqualTo(airborne));
        }

        [Test]
        public void RockHandoffMatchesTheRidingVelocityAtEachBoundary()
        {
            var entry = new Pose(new Vector3(0f, 2f, -1f), Quaternion.identity);
            var key = new Pose(new Vector3(0f, 2.1f, -0.9f), Quaternion.identity);
            var exit = new Pose(new Vector3(0f, 2f, -1.15f), Quaternion.identity);
            Vector3 uphill = new Vector3(0f, 1.3f, 0.75f);
            Vector3 downhill = new Vector3(0f, -1.65f, -0.85f);
            const float seconds = 0.4f;
            const float dt = 0.0005f;
            var timing = new Vector2(0.20f, 0.28f);
            float end = seconds + timing.x + timing.y;

            var keyVelocity = new SkaterPoseVelocity(new Vector3(0f, 0.35f, 0.45f), Vector3.up);
            Pose Sample(float t) =>
                SkaterTool.EvaluateRockHandoff(t, seconds, key, entry, uphill, exit, downhill, timing, keyVelocity);
            Vector3 Position(float t) => Sample(t).position;

            Assert.That(Vector3.Distance(Position(0f), entry.position), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(Position(timing.x), key.position), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(Position(end), exit.position), Is.LessThan(0.0001f));
            float beforeKey = timing.x - dt;
            float afterKey = timing.x + seconds + dt;
            Assert.That(Vector3.Distance((key.position - Position(beforeKey)) / dt, keyVelocity.Linear), Is.LessThan(0.04f));
            Assert.That(Vector3.Distance((Position(afterKey) - key.position) / dt, keyVelocity.Linear), Is.LessThan(0.04f));
            float beforeYaw = Mathf.DeltaAngle(Sample(beforeKey).rotation.eulerAngles.y, 0f);
            float afterYaw = Mathf.DeltaAngle(0f, Sample(afterKey).rotation.eulerAngles.y);
            Assert.That(beforeYaw / dt, Is.EqualTo(Mathf.Rad2Deg).Within(1f));
            Assert.That(afterYaw / dt, Is.EqualTo(Mathf.Rad2Deg).Within(1f));
            Assert.That(Vector3.Distance((Position(dt) - Position(0f)) / dt, uphill), Is.LessThan(0.04f));
            Assert.That(Vector3.Distance((Position(end) - Position(end - dt)) / dt, downhill), Is.LessThan(0.04f));
            Assert.That(Vector3.Distance(Position(-0.2f), entry.position - uphill * 0.2f), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(Position(end + 0.2f), exit.position + downhill * 0.2f), Is.LessThan(0.0001f));
        }

        [Test]
        public void RockToFakieWithOneKeyHoldsItsPoseAndOmitsCopingContact()
        {
            var animation = SkaterAnimation.RockToFakie;
            var clip = new SkaterPoseClip(animation);
            while (clip.KeyCount > 1)
                Assert.That(clip.DeleteKey(clip.KeyCount - 1), Is.True);

            // A legacy clip with the Approach key has no baked root fields.
            string legacy = System.Text.RegularExpressions.Regex.Replace(JsonUtility.ToJson(clip),
                @",""m_HasRockRootKeys"":true", "");
            clip = SkaterPoseClip.Load(legacy, animation);
            Assert.That(clip.RockContactSeconds, Is.Null);
            Assert.That(clip.RockBlendTiming.x, Is.EqualTo(0.12f).Within(0.0001f));
            Assert.That(clip.RockBlendTiming.y, Is.EqualTo(0.12f).Within(0.0001f));
            clip.NudgeRockBlend(0, 1);
            clip.NudgeRockBlend(1, -1);
            clip = SkaterPoseClip.Load(JsonUtility.ToJson(clip), animation);
            var blend = clip.RockBlendTiming;
            Assert.That(blend.x, Is.EqualTo(0.14f).Within(0.0001f));
            Assert.That(blend.y, Is.EqualTo(0.10f).Within(0.0001f));
            var first = clip.SampleRockRoot(0f);
            Assert.That(first, Is.EqualTo(SkaterTool.PreviewCopingStallPose(SkaterTool.CopingMove.RockToFakie, 0f)));
            Assert.That(clip.SampleRockRoot(clip.Duration), Is.EqualTo(first));
            float secondTime = clip.Duration;
            int key = clip.AddKey(secondTime);
            Assert.That(clip.SampleRockRoot(secondTime), Is.EqualTo(first));
            Assert.That(clip.RockContactSeconds, Is.Null);
            var joint = SkaterPoseTarget.Board;
            var authored = new SkaterPoseOffset { Position = Vector3.up * 0.12f, Rotation = Quaternion.Euler(10f, 0f, 0f) };
            clip.Set(key, joint, authored);

            var owner = new GameObject("Rock to Fakie test");
            owner.SetActive(false);
            try
            {
                var editor = owner.AddComponent<SkaterTool>();
                var rider = owner.AddComponent<SkaterTool>();
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SkaterTool);
                type.GetField("m_RockToFakiePoseClip", instance).SetValue(editor, clip);
                rider.LoadAnimationClips(editor);
                type.GetField("m_StallMove", instance).SetValue(rider, SkaterTool.CopingMove.RockToFakie);
                var entrance = new Vector3(1f, 2f, 3f);
                var reentry = new Vector3(4f, 5f, 6f);
                type.GetField("m_StallInward", instance).SetValue(rider, Vector3.back);
                type.GetField("m_StallNormal", instance).SetValue(rider, Vector3.up);
                type.GetField("m_StallStart", instance).SetValue(rider, Quaternion.identity);
                type.GetField("m_StallEntrance", instance).SetValue(rider, entrance);
                type.GetField("m_StallExit", instance).SetValue(rider, reentry);
                var evaluate = type.GetMethod("EvaluateRockStallPose", instance);
                Pose At(float seconds) => (Pose)evaluate.Invoke(rider, new object[] { seconds });
                Assert.That(At(0f).position, Is.EqualTo(entrance));
                var firstKey = At(blend.x);
                var lastKey = At(blend.x + secondTime);
                Assert.That(Vector3.Distance(firstKey.position, lastKey.position), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(At(blend.x + clip.Duration + blend.y).position,
                    reentry), Is.LessThan(0.0001f));

                type.GetField("m_StallTime", instance).SetValue(rider, blend.x + secondTime);
                var offset = (SkaterPoseOffset)type.GetMethod("AnimationOffset", instance).Invoke(rider, new object[] { joint });
                Assert.That(offset.Position, Is.EqualTo(authored.Position));
                Assert.That(Quaternion.Angle(offset.Rotation, authored.Rotation), Is.LessThan(0.05f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CopingClipEditsApplyAtTheRecordedContactKey(bool tail)
        {
            var animation = tail ? SkaterAnimation.TailTap : SkaterAnimation.RockToFakie;
            var move = tail ? SkaterTool.CopingMove.TailStall : SkaterTool.CopingMove.RockToFakie;
            string field = tail ? "m_TailTapPoseClip" : "m_RockToFakiePoseClip";
            var clip = new SkaterPoseClip(animation);
            const int contact = 2;
            Assert.That(clip.KeyPhase(contact), Is.EqualTo(SkaterTool.CopingContactPhase));
            var joint = SkaterPoseTarget.Board;
            var edit = new SkaterPoseOffset { Position = new Vector3(0.01f, 0.02f, 0.03f), Rotation = Quaternion.identity };
            clip.Set(contact, joint, edit);
            var saved = SkaterPoseClip.Load(JsonUtility.ToJson(clip), animation);
            var owner = new GameObject("Coping clip test");
            owner.SetActive(false);
            try
            {
                var tool = owner.AddComponent<SkaterTool>();
                var type = typeof(SkaterTool);
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                type.GetField("m_OlliePoseClip", instance).SetValue(tool, new SkaterPoseClip());
                type.GetField(field, instance).SetValue(tool, saved);
                type.GetField("m_StallMove", instance).SetValue(tool, move);
                type.GetField("m_StallTime", instance).SetValue(tool,
                    saved.KeySeconds(contact) + (tail ? 0f : SkaterTool.RockHandoffSeconds));
                var offset = (SkaterPoseOffset)type.GetMethod("AnimationOffset", instance).Invoke(tool, new object[] { joint });
                Assert.That(Vector3.Distance(offset.Position, edit.Position), Is.LessThan(0.001f));
                var pose = tail ? SkaterTool.PreviewCopingStallPose(move, SkaterTool.CopingContactPhase)
                    : saved.SampleRockRoot(saved.RockContactSeconds.Value);
                if (tail)
                    Assert.That(Vector3.Distance(SkaterTool.DropInBoardCenter(Vector3.zero, pose.rotation, 1f), pose.position),
                        Is.LessThan(0.001f));
                else
                    Assert.That(pose.position.magnitude, Is.LessThan(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void KneeTargetsPreserveSavedKeyframeEdits()
        {
            const int oldTargetCount = 10;
            foreach (var animation in new[] { SkaterAnimation.Ollie, SkaterAnimation.Push, SkaterAnimation.Idle })
            {
                int frames = SkaterPoseClip.Times(animation).Length;
                var oldOffsets = Enumerable.Range(1, oldTargetCount * frames)
                    .Select(i => JsonUtility.ToJson(new SkaterPoseOffset
                        { Position = Vector3.right * i, Rotation = Quaternion.Euler(0f, i, 0f) }));
                var clip = SkaterPoseClip.Load("{\"m_Offsets\":[" + string.Join(",", oldOffsets) + "]}", animation);
                for (int frame = 0; frame < frames; ++frame)
                {
                    Assert.That(clip.Get(frame, SkaterPoseTarget.FrontHand).Position.x,
                        Is.EqualTo(frame * oldTargetCount + 1), animation.ToString());
                    Assert.That(clip.Get(frame, SkaterPoseTarget.BackElbow).Position.x,
                        Is.EqualTo((frame + 1) * oldTargetCount), animation.ToString());
                    Assert.That(clip.Get(frame, SkaterPoseTarget.FrontKnee).Position, Is.EqualTo(Vector3.zero));
                    Assert.That(clip.Get(frame, SkaterPoseTarget.BackKnee).Rotation, Is.EqualTo(Quaternion.identity));
                }
            }
        }

        [Test]
        public void AnimationPreviewGripMovesAndScalesAroundTheHandMidpoint()
        {
            float meter = App.METERS_TO_UNITS;
            var start = TrTransform.TR(Vector3.up * (0.5f * meter), Quaternion.identity);
            var moved = SkaterTool.AdjustAnimationStage(start, (Vector3.zero, null), (Vector3.up * meter, null), start.rotation);
            Assert.That(moved.translation, Is.EqualTo(Vector3.up * (1.5f * meter)));
            Assert.That(moved.rotation, Is.EqualTo(start.rotation));
            Assert.That(moved.scale, Is.EqualTo(start.scale));

            Vector3 center = new Vector3(1f, 1f, 1f) * meter;
            var scaled = SkaterTool.AdjustAnimationStage(start,
                (Vector3.left * (0.2f * meter), Vector3.right * (0.2f * meter)),
                (center + Vector3.back * (0.4f * meter), center + Vector3.forward * (0.4f * meter)), start.rotation);
            Assert.That(scaled.scale, Is.EqualTo(2f).Within(0.001f));
            Assert.That(Vector3.Angle(scaled.rotation * Vector3.right, Vector3.forward), Is.LessThan(0.01f));
            Assert.That(Vector3.Angle(scaled.rotation * Vector3.up, Vector3.up), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(scaled.translation, center + Vector3.up * meter), Is.LessThan(0.001f));
        }

        [Test]
        public void IdleLoopsAndPushKeepsItsOwnKeyframes()
        {
            var idle = new SkaterPoseClip(SkaterAnimation.Idle);
            var shift = new SkaterPoseOffset { Position = Vector3.right * 0.2f, Rotation = Quaternion.identity };
            idle.Set(3, SkaterPoseTarget.Pelvis, shift);
            Assert.That(idle.Sample(0.875f, SkaterPoseTarget.Pelvis).Position.x, Is.EqualTo(0.10f).Within(0.0001f));
            Assert.That(idle.Sample(1f, SkaterPoseTarget.Pelvis).Position, Is.EqualTo(idle.Get(0, SkaterPoseTarget.Pelvis).Position));

            var push = new SkaterPoseClip(SkaterAnimation.Push);
            push.Set(3, SkaterPoseTarget.Pelvis, shift);
            var restored = SkaterPoseClip.Load(JsonUtility.ToJson(push), SkaterAnimation.Push);
            Assert.That(restored.Sample(0.40f, SkaterPoseTarget.Pelvis).Position, Is.EqualTo(shift.Position));
            Assert.That(idle.Get(3, SkaterPoseTarget.Pelvis).Position, Is.EqualTo(shift.Position));
            Assert.That(idle.Sample(0.40f, SkaterPoseTarget.Pelvis).Position, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void RiderCounterRollLetsTheBoardBankUnderTheTorso()
        {
            var board = Quaternion.AngleAxis(25f, Vector3.forward);
            var hips = board * SkaterTool.RiderBankCounterRoll(25f);
            Assert.That(Vector3.Angle(board * Vector3.up, Vector3.up), Is.EqualTo(25f).Within(0.01f));
            Assert.That(Vector3.Angle(hips * Vector3.up, Vector3.up), Is.EqualTo(4.5f).Within(0.01f));
        }

        [Test]
        public void OllieRollsTheLeadingShoeOnEdgeThenReturnsToItsSole()
        {
            float roll = SkaterTool.OllieShoeRoll(0.22f, 1f);
            Assert.That(roll, Is.GreaterThan(65f));
            Assert.That(SkaterTool.OllieShoeRoll(0.22f, -1f), Is.EqualTo(-roll));
            Assert.That(SkaterTool.RolledShoeLift(roll), Is.GreaterThan(0.01f));
            Assert.That(SkaterTool.OllieShoeRoll(0.70f, 1f), Is.Zero);
            Assert.That(SkaterTool.RolledShoeLift(0f), Is.Zero);
        }

        [Test]
        public void TransitionOlliesPopAwayFromTheSurfaceAndSteerFaster()
        {
            Vector3 normal = new Vector3(0.8f, 0.6f, 0f);
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.right * 6f, normal);
            Vector3 launch = SkaterTool.OllieLaunchVelocity(downhill, normal, 2f, true);
            Assert.That(Vector3.Dot(launch, normal), Is.GreaterThan(0f));
            Assert.That(launch.y, Is.GreaterThan(0f));
            Assert.That(Vector3.Dot(launch, downhill), Is.GreaterThan(0f));
            Vector3 vertical = SkaterTool.OllieLaunchVelocity(Vector3.up * 3f, Vector3.right, 2f, true);
            Assert.That(vertical.x, Is.InRange(0f, 0.10f));
            Assert.That(vertical.y, Is.EqualTo(5f).Within(0.001f));
            Vector3 flat = SkaterTool.SteerOllie(Vector3.forward, Vector3.right, 1f, 1f, false, 0.02f);
            Vector3 transition = SkaterTool.SteerOllie(Vector3.forward, Vector3.right, 1f, 1f, true, 0.02f);
            Assert.That(Vector3.Angle(flat, Vector3.right), Is.LessThan(90f));
            Assert.That(Vector3.Angle(transition, Vector3.right), Is.LessThan(Vector3.Angle(flat, Vector3.right)));
            Assert.That(SkaterTool.SteerOllie(Vector3.forward, Vector3.right, 1f, 0f, true, 0.02f),
                Is.EqualTo(Vector3.forward));
        }

        [TestCase("slow_rolling")]
        [TestCase("wheel_spin")]
        [TestCase("grind_steel")]
        [TestCase("grind_pool")]
        [TestCase("tail_scrape")]
        [TestCase("tail_drop")]
        [TestCase("wheel_slide1")]
        [TestCase("wheel_slide2")]
        [TestCase("wheel_slide3")]
        [TestCase("tile_roll_temp")]
        [TestCase("board_slide")]
        [TestCase("ollie")]
        [TestCase("ollie_land")]
        public void SkaterSoundExportsAreAvailable(string name)
        {
            var clip = SkaterTool.LoadSound(name);
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.samples, Is.GreaterThan(0));
        }

        [Test]
        public void TileClicksUseTheRenderedRepeatAndIgnoreUntexturedSurfaces()
        {
            Assert.That(SkaterTool.TileRepeatForRegion(Vector4.zero), Is.EqualTo(60));
            Assert.That(SkaterTool.TileRepeatForRegion(new Vector4(0f, 0f, -100f, 0f)), Is.EqualTo(100));
            Assert.That(SkaterTool.TileRepeatForRegion(new Vector4(0f, 1f, 0f, 0f)), Is.Zero);
            Assert.That(SkaterTool.TileRepeatForRegion(new Vector4(1f, 0f, 0f, 0f)), Is.Zero);
            Assert.That(SkaterTool.TileRepeatForRegion(new Vector4(0f, 0f, 1f, 0f)), Is.Zero);
        }

        [Test]
        public void SkaterSpinsInThePlaneOfTheRampLip()
        {
            var rampUp = new Vector3(-0.8f, 0.6f, 0f);
            var takeoff = SkaterTool.RampAirRotation(Vector3.right, rampUp, 0f);
            var midair = SkaterTool.RampAirRotation(Vector3.right, rampUp, 90f);
            var landing = SkaterTool.RampAirRotation(Vector3.right, rampUp, 180f);
            Assert.That(Vector3.Dot(takeoff * Vector3.forward, Vector3.up), Is.GreaterThan(0.7f));
            Assert.That(Vector3.Dot(midair * Vector3.up, rampUp), Is.GreaterThan(0.999f));
            Assert.That(Vector3.Dot(landing * Vector3.forward, takeoff * Vector3.back), Is.GreaterThan(0.999f));
        }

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
            var frictionless = new PhysicsMaterial { staticFriction = 0f, dynamicFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum };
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
                ground.sharedMaterial = frictionless;
                var board = new GameObject("Board", typeof(SphereCollider), typeof(Rigidbody));
                board.transform.SetParent(root.transform, false);
                board.transform.position = Vector3.up * (0.09f * App.METERS_TO_UNITS);
                board.GetComponent<SphereCollider>().radius = board.transform.position.y;
                board.GetComponent<SphereCollider>().sharedMaterial = frictionless;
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

                var step = type.GetMethod("FixedUpdate", instance);
                var plantedShoe = type.GetField("m_PushGroundShoe", instance);
                Vector3 firstPlant = Vector3.zero;
                Vector3 boardAtPlant = Vector3.zero;
                for (int frame = 0; frame < 30; ++frame)
                {
                    step.Invoke(tool, null);
                    Vector3 plant = (Vector3)plantedShoe.GetValue(tool);
                    if (plant == Vector3.zero)
                        continue;
                    if (firstPlant == Vector3.zero)
                    {
                        firstPlant = plant;
                        boardAtPlant = body.position;
                        Assert.That(plant.z - boardAtPlant.z, Is.GreaterThan(0.17f * App.METERS_TO_UNITS));
                        Assert.That(plant.y, Is.EqualTo(0.028f * App.METERS_TO_UNITS).Within(0.01f));
                    }
                    Assert.That(plant, Is.EqualTo(firstPlant));
                }

                Assert.That(firstPlant, Is.Not.EqualTo(Vector3.zero));
                Assert.That(body.position.z - boardAtPlant.z, Is.GreaterThan(0.15f * App.METERS_TO_UNITS));


                Assert.That(skateScene.GetPhysicsScene(), Is.Not.EqualTo(Physics.defaultPhysicsScene));
                Assert.That(body.linearVelocity.z, Is.GreaterThan(0f));
                Assert.That(body.position.z, Is.GreaterThan(0f));
                Assert.That(Physics.simulationMode, Is.EqualTo(SimulationMode.Script));

                body.linearVelocity = Vector3.back * 20f;
                type.GetField("m_RequestedPush", instance).SetValue(tool, true);
                Vector3 switchPlant = firstPlant;
                for (int frame = 0; frame < 30; ++frame)
                {
                    step.Invoke(tool, null);
                    var plant = (Vector3)plantedShoe.GetValue(tool);
                    if (plant != switchPlant)
                    {
                        Assert.That(board.transform.position.z - plant.z, Is.GreaterThan(0.20f * App.METERS_TO_UNITS));
                        Assert.That(plant.x - board.transform.position.x, Is.GreaterThan(0.15f * App.METERS_TO_UNITS));
                        switchPlant = plant;
                    }
                }
                Assert.That(switchPlant, Is.Not.EqualTo(firstPlant));
                Assert.That(body.linearVelocity.z, Is.LessThan(-20f));
                Assert.That((bool)type.GetField("m_RidingFakie", instance).GetValue(tool), Is.True);
                Assert.That((bool)type.GetField("m_PushSwitch", instance).GetValue(tool), Is.True);


                body.linearVelocity = Vector3.zero;
                type.GetField("m_DesiredTravel", instance).SetValue(tool, Vector3.left);
                type.GetField("m_SteeringStrength", instance).SetValue(tool, 1f);
                type.GetField("m_RequestedPush", instance).SetValue(tool, true);
                for (int frame = 0; frame < 30; ++frame)
                    step.Invoke(tool, null);
                Assert.That(body.linearVelocity.x, Is.LessThan(-0.8f * App.METERS_TO_UNITS));
                Assert.That((bool)type.GetField("m_RidingFakie", instance).GetValue(tool), Is.False);
                Assert.That((bool)type.GetField("m_PushSwitch", instance).GetValue(tool), Is.False);
                Assert.That(body.linearVelocity.z, Is.EqualTo(0f).Within(0.01f * App.METERS_TO_UNITS));
                type.GetField("m_DesiredTravel", instance).SetValue(tool, Vector3.zero);
                type.GetField("m_SteeringStrength", instance).SetValue(tool, 0f);
                type.GetField("m_Heading", instance).SetValue(tool, Vector3.forward);

                body.linearVelocity = Vector3.forward * 20f;
                type.GetField("m_SlideHeld", instance).SetValue(tool, true);
                type.GetField("m_SlideStick", instance).SetValue(tool, Vector2.up);
                step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_SlideTurning", instance).GetValue(tool), Is.False);

                type.GetField("m_SlideStick", instance).SetValue(tool, Vector2.right);
                step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_SlideTurning", instance).GetValue(tool), Is.True);
                Assert.That((float)type.GetField("m_SlideTurnTo", instance).GetValue(tool), Is.EqualTo(180f));
                type.GetField("m_SlideHeld", instance).SetValue(tool, false);
                for (int frame = 0; frame < 24; ++frame)
                    step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_SlideTurning", instance).GetValue(tool), Is.False);
                Assert.That((bool)type.GetField("m_RidingFakie", instance).GetValue(tool), Is.True);
                Assert.That(((Vector3)type.GetField("m_Heading", instance).GetValue(tool)).z, Is.LessThan(-0.95f));
                Assert.That(body.linearVelocity.z, Is.GreaterThan(10f));

                type.GetField("m_Heading", instance).SetValue(tool, Vector3.forward);
                type.GetField("m_SlideStick", instance).SetValue(tool, Vector2.zero);
                body.linearVelocity = Vector3.forward * 20f;
                type.GetField("m_SlideHeld", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_Sliding", instance).GetValue(tool), Is.True);
                Assert.That(body.linearVelocity.z, Is.InRange(0f, 19.99f));
                for (int frame = 0; frame < 120; ++frame)
                    step.Invoke(tool, null);
                Assert.That(Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).magnitude, Is.LessThan(0.01f));
                type.GetField("m_SlideHeld", instance).SetValue(tool, false);

                body.linearVelocity = Vector3.forward * 20f;
                var ramps = (System.Collections.Generic.HashSet<Collider>)type.GetField("m_AirRamps", instance).GetValue(tool);
                ramps.Add(ground);
                type.GetField("m_RightPushHeld", instance).SetValue(tool, true);
                type.GetField("m_RequestedPush", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_PushTime", instance).GetValue(tool), Is.Zero);
                type.GetField("m_RightPushHeld", instance).SetValue(tool, false);
                step.Invoke(tool, null);
                Assert.That(body.linearVelocity.z, Is.GreaterThan(20f), "A/X should pump on transition geometry");
                body.linearVelocity = Vector3.forward * 25f;
                type.GetField("m_Heading", instance).SetValue(tool, Vector3.forward);
                ramps.Clear();

                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, true);
                type.GetField("m_OlliePressed", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_OllieTime", instance).GetValue(tool), Is.Zero);
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, false);
                type.GetField("m_OllieReleased", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That(body.linearVelocity.y, Is.GreaterThan(0f));
                Assert.That(body.linearVelocity.z, Is.GreaterThan(20f));
                type.GetField("m_DesiredTravel", instance).SetValue(tool, Vector3.right);
                type.GetField("m_SteeringStrength", instance).SetValue(tool, 1f);
                step.Invoke(tool, null);
                Assert.That(((Vector3)type.GetField("m_Heading", instance).GetValue(tool)).x, Is.GreaterThan(0f));
                type.GetField("m_DesiredTravel", instance).SetValue(tool, Vector3.zero);
                type.GetField("m_SteeringStrength", instance).SetValue(tool, 0f);
                type.GetMethod("ResetOllie", instance).Invoke(tool, null);

                var rampObject = new GameObject("Transition", typeof(BoxCollider));
                rampObject.transform.SetParent(root.transform, false);
                rampObject.transform.SetPositionAndRotation(new Vector3(15f, 3f, 0f), Quaternion.Euler(0f, 0f, -34f));
                var ramp = rampObject.GetComponent<BoxCollider>();
                ramp.size = new Vector3(8f, 0.4f, 8f);
                track.Add(ramp);
                Physics.SyncTransforms();
                Assert.That(ramp.Raycast(new Ray(new Vector3(15f, 10f, 0f), Vector3.down), out var rampHit, 10f), Is.True);
                body.position = rampHit.point + Vector3.up * ((board.GetComponent<SphereCollider>().radius + 0.01f) / rampHit.normal.y);
                body.linearVelocity = Vector3.forward * 12f;
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, true);
                type.GetField("m_OlliePressed", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_OllieCharge", instance).GetValue(tool), Is.GreaterThan(0f));
                // Crossing to the next mesh can briefly interrupt the ground probe while the trigger is held.
                body.position += Vector3.up * (0.30f * App.METERS_TO_UNITS);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_OllieCharge", instance).GetValue(tool), Is.GreaterThan(0f));
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, false);
                type.GetField("m_OllieReleased", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_OllieFromTransition", instance).GetValue(tool), Is.True);
                Assert.That(Vector3.Dot(body.linearVelocity, rampHit.normal), Is.GreaterThan(0f),
                    "A bank-shaped slab should support an ollie without being a Transition brush");
                var unsupported = type.GetField("m_UnsupportedLandingTime", instance);
                var updateLanding = type.GetMethod("UpdateLandingSound", instance);
                updateLanding.Invoke(tool, new object[] { false, Vector3.zero, Vector3.down, 0.08f });
                Assert.That((float)unsupported.GetValue(tool), Is.GreaterThan(0.055f));
                updateLanding.Invoke(tool, new object[] { true, Vector3.up, Vector3.zero, 0.02f });
                Assert.That((float)unsupported.GetValue(tool), Is.Zero);
                ramps.Add(ramp);
                type.GetMethod("ResetOllie", instance).Invoke(tool, null);
                body.position = rampHit.point + Vector3.up * ((board.GetComponent<SphereCollider>().radius + 0.01f) / rampHit.normal.y);
                body.linearVelocity = Vector3.forward * 10f;
                type.GetField("m_SlideHeld", instance).SetValue(tool, true);
                for (int frame = 0; frame < 100; ++frame)
                    step.Invoke(tool, null);
                Assert.That(Vector3.ProjectOnPlane(body.linearVelocity, rampHit.normal).magnitude, Is.LessThan(0.05f));
                type.GetField("m_SlideHeld", instance).SetValue(tool, false);
                ramps.Clear();
                track.Remove(ramp);

                var railClass = type.GetNestedType("CopingRail", BindingFlags.NonPublic);
                var railStart = Vector3.up * 4f;
                var rail = System.Activator.CreateInstance(railClass, new object[] {
                    new[] { railStart, railStart + Vector3.forward * 30f }
                });
                var rails = (IList)type.GetField("m_CopingRails", instance).GetValue(tool);
                rails.Add(rail);
                body.position = railStart + Vector3.up * 0.25f + Vector3.forward;
                body.linearVelocity = Vector3.forward * 30f;
                step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.True, "Reaching the coping should start a grind automatically");
                step.Invoke(tool, null);
                Assert.That(body.position.z, Is.GreaterThan(1f));

                type.GetField("m_Steering", instance).SetValue(tool, 1f);
                for (int frame = 0; frame < 6; ++frame)
                    step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False, "Steering away should release the board");
                Assert.That(body.linearVelocity.z, Is.GreaterThan(0f));

                type.GetField("m_Steering", instance).SetValue(tool, 0f);
                ((IList)type.GetField("m_RampLips", instance).GetValue(tool)).Add(rail);
                railClass.GetField("FaceDirections").SetValue(rail, new[] { Vector3.left, Vector3.left });
                type.GetField("m_GrindCooldown", instance).SetValue(tool, 0f);
                type.GetField("m_RampApproachTime", instance).SetValue(tool, 0.24f);
                type.GetField("m_RampApproachUp", instance).SetValue(tool, new Vector3(-0.8f, 0.6f, 0f));
                type.GetField("m_RampApproachVelocity", instance).SetValue(tool, Vector3.forward * 30f);
                body.position = railStart + Vector3.up * 0.1f + Vector3.forward * 3f;
                body.linearVelocity = Vector3.forward * 30f;
                step.Invoke(tool, null);
                Assert.That(type.GetField("m_GrindMove", instance).GetValue(tool), Is.EqualTo(SkaterTool.CopingMove.SlashGrind));
                Assert.That(body.position.x, Is.EqualTo(0f).Within(0.001f));
                for (int frame = 0; frame < 4; ++frame)
                    step.Invoke(tool, null);
                Assert.That(body.position.x, Is.LessThan(0f));
                type.GetField("m_FiftyFiftyRequest", instance).SetValue(tool, 0.2f);
                step.Invoke(tool, null);
                Assert.That(type.GetField("m_GrindMove", instance).GetValue(tool), Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, true);
                type.GetField("m_OlliePressed", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_OllieCharge", instance).GetValue(tool), Is.GreaterThan(0f));
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, false);
                type.GetField("m_OllieReleased", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False);
                Assert.That(body.linearVelocity.y, Is.GreaterThan(0f));
                Assert.That(body.linearVelocity.z, Is.GreaterThan(0f));
                type.GetMethod("ResetOllie", instance).Invoke(tool, null);

                type.GetField("m_GrindCooldown", instance).SetValue(tool, 0f);
                type.GetField("m_RampApproachTime", instance).SetValue(tool, 0.24f);
                type.GetField("m_RampApproachUp", instance).SetValue(tool, new Vector3(-0.8f, 0.6f, 0f));
                type.GetField("m_RampApproachVelocity", instance).SetValue(tool, new Vector3(30f, 40f, 0f));
                body.position = railStart + Vector3.down * 2f + Vector3.forward * 3f;
                body.linearVelocity = new Vector3(30f, 40f, 0f);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_AirTime", instance).GetValue(tool), Is.Zero);
                body.position = railStart + Vector3.up * 0.1f + Vector3.forward * 3f;
                body.linearVelocity = new Vector3(30f, 40f, 0f);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_AirTime", instance).GetValue(tool), Is.GreaterThan(0f));
                Assert.That(body.isKinematic, Is.False);
                Assert.That((float)type.GetField("m_AirGrab", instance).GetValue(tool), Is.Zero);
                type.GetField("m_GrabTriggerHeld", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_AirGrab", instance).GetValue(tool), Is.GreaterThan(0f));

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
                controller.rotation = Quaternion.Euler(35f, 0f, 24f);
                type.GetMethod("Carry", instance).Invoke(tool, new object[] { controller });
                var carriedRotation = (Quaternion)type.GetField("m_CarryRotation", instance).GetValue(tool);
                Assert.That(Vector3.Angle(carriedRotation * Vector3.up, Vector3.up), Is.GreaterThan(30f));
                controller.rotation = Quaternion.identity;
                type.GetMethod("Carry", instance).Invoke(tool, new object[] { controller });
                type.GetMethod("Drop", instance).Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False);
                Assert.That(body.detectCollisions, Is.True);
                Assert.That(body.position.x, Is.EqualTo(carriedPosition.x).Within(0.001f));
                Assert.That(body.position.y, Is.EqualTo(0.05f * App.METERS_TO_UNITS).Within(0.001f));
                Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));

                var tileObject = new GameObject("Vertical tile", typeof(MeshCollider));
                tileObject.transform.SetParent(root.transform, false);
                var tileMesh = new Mesh
                {
                    vertices = new[] { new Vector3(0, 3, 0), new Vector3(0, 1.5f, 0),
                        new Vector3(0, 3, 5), new Vector3(0, 1.5f, 5) },
                    triangles = new[] { 0, 2, 1, 1, 2, 3 },
                    uv = new[] { Vector2.zero, new Vector2(0, 0.05f),
                        new Vector2(0.17f, 0), new Vector2(0.17f, 0.05f) }
                };
                tileMesh.SetUVs(1, new Vector4[4]);
                var tileCollider = tileObject.GetComponent<MeshCollider>();
                tileCollider.sharedMesh = tileMesh;
                type.GetMethod("RegisterTileMesh", instance).Invoke(tool, new object[] { tileCollider });
                var tileLip = System.Activator.CreateInstance(railClass, new object[] {
                    new[] { new Vector3(0, 3, 0), new Vector3(0, 3, 5) }
                });
                railClass.GetField("FaceDirections").SetValue(tileLip, new[] { Vector3.right, Vector3.right });
                railClass.GetField("Surface").SetValue(tileLip, tileCollider);
                ((IList)type.GetField("m_RampLips", instance).GetValue(tool)).Add(tileLip);
                body.position = new Vector3(0.5f, 2.35f, 2f);
                Physics.SyncTransforms();
                type.GetMethod("UpdateTileRoll", instance).Invoke(tool, new object[] {
                    false, default(RaycastHit), Vector3.forward * 10f, Time.fixedDeltaTime
                });
                Assert.That((float)type.GetField("m_TileClickCooldown", instance).GetValue(tool), Is.GreaterThan(0f),
                    "The wall tile should trigger a click even when a downward ray misses it");
                var vertSurface = type.GetField("m_VertDropSurface", instance);
                vertSurface.SetValue(tool, tileCollider);
                type.GetField("m_VertDropGrace", instance).SetValue(tool, 0.12f);
                type.GetField("m_RideNormal", instance).SetValue(tool, Vector3.right);
                body.position = new Vector3(0.5f, 2.35f, 5.5f);
                var updateContact = type.GetMethod("UpdateRideContact", instance);
                for (int frame = 0; frame < 8; ++frame)
                    updateContact.Invoke(tool, new object[] { Time.fixedDeltaTime, default(RaycastHit) });
                Assert.That(vertSurface.GetValue(tool), Is.Null, "Leaving the side of the wall releases the drop-in pose");
                Assert.That(type.GetField("m_RideNormal", instance).GetValue(tool), Is.EqualTo(Vector3.up));
                float rideMeter = (float)type.GetProperty("RideMeter", instance).GetValue(tool);
                Vector3 landingLip = new Vector3(0f, 3f, 2f);
                track.Add(tileCollider);
                ramps.Add(tileCollider);
                var boardContact = board.GetComponent<SphereCollider>();
                float previousRadius = boardContact.radius;
                boardContact.radius = 0.09f * rideMeter;
                foreach (bool ollie in new[] { false, true })
                {
                    var airTime = type.GetField(ollie ? "m_OllieTime" : "m_AirTime", instance);
                    var duration = type.GetField(ollie ? "m_OllieDuration" : "m_AirDuration", instance);
                    var surface = type.GetField(ollie ? "m_OllieLandingSurface" : "m_RampApproachSurface", instance);
                    airTime.SetValue(tool, 0.39f);
                    duration.SetValue(tool, 0.40f);
                    surface.SetValue(tool, tileCollider);
                    body.position = landingLip + new Vector3(0.06f, 0.11f, 0f) * rideMeter;
                    body.linearVelocity = new Vector3(-0.25f, 0f, 0.60f) * rideMeter;
                    step.Invoke(tool, null);
                    Assert.That((float)airTime.GetValue(tool), Is.Zero);
                    Assert.That(body.position.y, Is.LessThan(landingLip.y - 0.10f * rideMeter),
                        "A coping landing should clear the lip before resuming normal riding");
                    Assert.That(body.position.x, Is.EqualTo(0.102f * rideMeter).Within(0.015f * rideMeter));
                    Assert.That(body.linearVelocity.y, Is.LessThan(-0.9f * rideMeter));
                    Assert.That(body.linearVelocity.z, Is.GreaterThan(0.45f * rideMeter));
                    Assert.That(body.linearVelocity.x, Is.EqualTo(0f).Within(0.025f * rideMeter));
                    float recoveredHeight = body.position.y;
                    for (int frame = 0; frame < 5; ++frame)
                        step.Invoke(tool, null);
                    Assert.That(body.position.y, Is.LessThan(recoveredHeight - 0.09f * rideMeter));
                    Assert.That(body.isKinematic, Is.False);
                }

                body.position = new Vector3(0.06f * rideMeter, landingLip.y + 0.11f * rideMeter, 5.25f);
                body.linearVelocity = Vector3.zero;
                var recover = type.GetMethod("TryRecoverCopingLanding", instance);
                Assert.That((bool)recover.Invoke(tool, new object[] { tileCollider, false, default(RaycastHit) }), Is.False,
                    "Missing the open end of the ramp should leave the skater in free fall");
                boardContact.radius = previousRadius;
                vertSurface.SetValue(tool, null);
                type.GetField("m_RideSupport", instance).SetValue(tool, null);
                type.GetField("m_RideNormal", instance).SetValue(tool, Vector3.up);
                track.Remove(tileCollider);
                ramps.Remove(tileCollider);
                Object.Destroy(tileMesh);

                type.GetMethod("CreateModel", instance).Invoke(tool, new object[] { board.transform });
                Assert.That(type.GetField("m_AvatarHips", instance).GetValue(tool), Is.Not.Null);
                var avatar = board.transform.Find("Skater and board/Punk skater");
                Assert.That(avatar, Is.Not.Null);
                Assert.That(avatar.GetComponentsInChildren<SkinnedMeshRenderer>(), Is.Not.Empty);
                var skateboard = board.transform.Find("Skater and board/Skateboard");
                Assert.That(skateboard, Is.Not.Null);
                var riderRenderers = (ICollection)type.GetField("m_XRayRider", instance).GetValue(tool);
                Assert.That(riderRenderers.Count, Is.GreaterThan(0));
                var overlay = avatar.GetComponentsInChildren<SkinnedMeshRenderer>()
                    .First(renderer => renderer.name == "Skater X-ray");
                Assert.That(overlay.enabled, Is.False);
                Assert.That(overlay.sharedMaterial.IsKeywordEnabled("SKATER_XRAY"), Is.True);
                var noseTruck = skateboard.Find("Nose truck");
                var tailTruck = skateboard.Find("Tail truck");
                Assert.That(noseTruck.Find("Truck_Nose"), Is.Not.Null);
                Assert.That(tailTruck.Find("Truck_Tail"), Is.Not.Null);
                var wheels = noseTruck.GetComponentsInChildren<MeshFilter>()
                    .Concat(tailTruck.GetComponentsInChildren<MeshFilter>())
                    .Where(filter => filter.name.StartsWith("Wheel_")).ToArray();
                Assert.That(wheels, Has.Length.EqualTo(4));
                foreach (var wheel in wheels)
                {
                    Assert.That(wheel.sharedMesh.colors32.Distinct().Count(), Is.GreaterThanOrEqualTo(2));
                    Assert.That(skateboard.parent.InverseTransformPoint(wheel.transform.position).y,
                        Is.EqualTo(-0.063f).Within(0.003f));
                }
                var skeleton = board.transform.Find("Skater and board/Skater skeleton overlay");
                Assert.That(skeleton, Is.Not.Null);
                Assert.That(skeleton.GetComponent<MeshRenderer>().enabled, Is.False);
                var hudButtons = type.GetMethod("UpdateSkaterHudButtons", instance);
                hudButtons.Invoke(tool, new object[] { false, true, 1f });
                hudButtons.Invoke(tool, new object[] { true, true, 1.08f });
                hudButtons.Invoke(tool, new object[] { false, false, 1.3f });
                Assert.That((bool)type.GetField("m_ShowTimingHud", instance).GetValue(tool), Is.False);
                Assert.That((bool)type.GetField("m_ShowSkeleton", instance).GetValue(tool), Is.False);
                type.GetField("m_ShowSkeleton", instance).SetValue(tool, true);
                type.GetMethod("UpdateSkeletonOverlay", instance).Invoke(tool, null);
                Assert.That(skeleton.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(60));

                var model = skateboard.parent;
                var bones = avatar.GetComponentsInChildren<Transform>();
                var rightFoot = bones.First(bone => bone.name.EndsWith("RightFoot"));
                var leftFoot = bones.First(bone => bone.name.EndsWith("LeftFoot"));
                var pose = type.GetMethod("PoseRider", instance);
                var head = bones.First(bone => bone.name.EndsWith("Head"));
                var faceInBoard = (Vector3)type.GetField("m_AvatarFaceInBoard", instance).GetValue(tool);
                var headBind = (Quaternion)type.GetField("m_HeadBind", instance).GetValue(tool);
                Vector3 faceInHead = Quaternion.Inverse(headBind) * faceInBoard;

                var pelvis = (Transform)type.GetField("m_Pelvis", instance).GetValue(tool);
                foreach (bool switchPush in new[] { false, true })
                {
                    float sign = switchPush ? -1f : 1f;
                    var pushingFoot = switchPush ? leftFoot : rightFoot;
                    var supportFoot = switchPush ? rightFoot : leftFoot;
                    type.GetField("m_RidingFakie", instance).SetValue(tool, switchPush);
                    type.GetField("m_PushSwitch", instance).SetValue(tool, switchPush);
                    type.GetField("m_FakiePose", instance).SetValue(tool, switchPush ? 1f : 0f);
                    pose.Invoke(tool, new object[] { 0f });
                    Assert.That(Vector3.Dot(head.rotation * faceInHead, model.forward * sign), Is.GreaterThan(0.95f));
                    Assert.That(pelvis.localPosition.z * sign, Is.LessThan(-0.04f));
                    float footAtRest = model.InverseTransformPoint(pushingFoot.position).z * sign;
                    pose.Invoke(tool, new object[] { 0.13f });
                    Assert.That(model.InverseTransformPoint(pushingFoot.position).z * sign, Is.GreaterThan(footAtRest + 0.02f));
                    pose.Invoke(tool, new object[] { 0.41f });
                    var plantedFoot = model.InverseTransformPoint(pushingFoot.position);
                    Assert.That(plantedFoot.z * sign, Is.GreaterThan(0.10f));
                    Assert.That(plantedFoot.x, Is.GreaterThan(0.10f));
                    Assert.That(model.InverseTransformPoint(supportFoot.position).z * sign, Is.GreaterThan(0.12f));
                    pose.Invoke(tool, new object[] { 0.67f });
                    Assert.That(model.InverseTransformPoint(pushingFoot.position).z * sign, Is.LessThan(-0.10f));
                    Assert.That(model.InverseTransformPoint(supportFoot.position).z * sign, Is.GreaterThan(0.12f));
                }


                var clip = new SkaterPoseClip();
                type.GetField("m_OlliePoseClip", instance).SetValue(tool, clip);
                var editing = type.GetField("m_EditingAnimation", instance);
                editing.SetValue(tool, true);
                try
                {
                    const int frame = 4;
                    type.GetField("m_AnimationEditorFrame", instance).SetValue(tool, frame);
                    type.GetField("m_AnimationEditorTime", instance).SetValue(tool, SkaterPoseClip.OllieTimes[frame]);
                    pose.Invoke(tool, new object[] { 0f });
                    var targetPosition = type.GetMethod("AnimationTargetPosition", instance);
                    var offsetMotion = type.GetMethod("AnimationHandleOffsetMotion", instance);
                    float previewScale = model.lossyScale.x;
                    foreach (bool front in new[] { true, false })
                    {
                        string side = front ? "Left" : "Right";
                        var shoulder = bones.First(bone => bone.name.EndsWith(side + "Arm"));
                        var elbow = bones.First(bone => bone.name.EndsWith(side + "ForeArm"));
                        var hand = bones.First(bone => bone.name.EndsWith(side + "Hand"));
                        Vector3 startElbow = model.InverseTransformPoint(elbow.position);
                        Vector3 startHand = model.InverseTransformPoint(hand.position);
                        Vector3 axis = Vector3.Cross(hand.position - shoulder.position,
                            elbow.position - shoulder.position).normalized;
                        var joint = front ? SkaterPoseTarget.FrontElbow : SkaterPoseTarget.BackElbow;
                        Vector3 poleBefore = (Vector3)targetPosition.Invoke(tool, new object[] { joint });
                        Assert.That(Vector3.Distance(poleBefore, elbow.position), Is.GreaterThan(0.02f * previewScale));
                        Vector3 drag = (axis * 0.75f + (hand.position - shoulder.position).normalized * 0.09f) * previewScale;
                        Vector3 offset = (Vector3)offsetMotion.Invoke(tool, new object[] { joint, drag });
                        clip.Set(frame, joint, new SkaterPoseOffset { Position = offset, Rotation = Quaternion.identity });
                        pose.Invoke(tool, new object[] { 0f });
                        Vector3 poleAfter = (Vector3)targetPosition.Invoke(tool, new object[] { joint });
                        Assert.That(Vector3.Distance(poleAfter, poleBefore + drag), Is.LessThan(0.001f * previewScale));
                        Assert.That(Vector3.Distance(model.InverseTransformPoint(elbow.position), startElbow),
                            Is.GreaterThan(0.025f), side);
                        Assert.That(Vector3.Distance(model.InverseTransformPoint(hand.position), startHand),
                            Is.LessThan(0.001f), side);
                    }
                    foreach (bool front in new[] { true, false })
                    {
                        string side = front ? "Left" : "Right";
                        var hip = bones.First(bone => bone.name.EndsWith(side + "UpLeg"));
                        var knee = bones.First(bone => bone.name.EndsWith(side + "Leg"));
                        var ankle = bones.First(bone => bone.name.EndsWith(side + "Foot"));
                        Vector3 startKnee = model.InverseTransformPoint(knee.position);
                        Vector3 startAnkle = model.InverseTransformPoint(ankle.position);
                        Vector3 axis = Vector3.Cross(ankle.position - hip.position,
                            knee.position - hip.position).normalized;
                        var joint = front ? SkaterPoseTarget.FrontKnee : SkaterPoseTarget.BackKnee;
                        Vector3 poleBefore = (Vector3)targetPosition.Invoke(tool, new object[] { joint });
                        Assert.That(Vector3.Distance(poleBefore, knee.position), Is.GreaterThan(0.02f * previewScale));
                        Vector3 drag = (axis * 0.75f + (ankle.position - hip.position).normalized * 0.09f) * previewScale;
                        Vector3 offset = (Vector3)offsetMotion.Invoke(tool, new object[] { joint, drag });
                        clip.Set(frame, joint, new SkaterPoseOffset { Position = offset, Rotation = Quaternion.identity });
                        pose.Invoke(tool, new object[] { 0f });
                        Vector3 poleAfter = (Vector3)targetPosition.Invoke(tool, new object[] { joint });
                        Assert.That(Vector3.Distance(poleAfter, poleBefore + drag), Is.LessThan(0.001f * previewScale));
                        Assert.That(Vector3.Distance(model.InverseTransformPoint(knee.position), startKnee),
                            Is.GreaterThan(0.025f), side);
                        Assert.That(Vector3.Distance(model.InverseTransformPoint(ankle.position), startAnkle),
                            Is.LessThan(0.001f), side);
                    }
                    float originalAnkle = model.InverseTransformPoint(leftFoot.position).y;
                    Vector3 originalHead = head.position;
                    var boardEdit = new SkaterPoseOffset
                        { Position = Vector3.up * 0.07f, Rotation = Quaternion.Euler(0f, 0f, 12f) };
                    clip.Set(frame, SkaterPoseTarget.Board, boardEdit);
                    clip.Set(frame, SkaterPoseTarget.Head, new SkaterPoseOffset
                        { Position = Vector3.up * 0.04f, Rotation = Quaternion.identity });
                    pose.Invoke(tool, new object[] { 0f });
                    Assert.That(skateboard.localPosition, Is.EqualTo(boardEdit.Position));
                    Assert.That(Quaternion.Angle(skateboard.localRotation, boardEdit.Rotation), Is.LessThan(0.01f));
                    Assert.That(model.InverseTransformPoint(leftFoot.position).y, Is.GreaterThan(originalAnkle + 0.025f),
                        "The feet should follow the board through IK");
                    Assert.That(Vector3.Distance(head.position, originalHead + model.TransformVector(Vector3.up * 0.04f)),
                        Is.LessThan(0.001f));

                    var selected = type.GetField("m_SelectedAnimation", instance);
                    var pushClip = new SkaterPoseClip(SkaterAnimation.Push);
                    var idleClip = new SkaterPoseClip(SkaterAnimation.Idle);
                    var stance = new SkaterPoseOffset { Position = Vector3.up * 0.05f, Rotation = Quaternion.identity };
                    pushClip.Set(0, SkaterPoseTarget.Board, stance);
                    idleClip.Set(0, SkaterPoseTarget.Board, SkaterPoseOffset.Identity);
                    type.GetField("m_PushPoseClip", instance).SetValue(tool, pushClip);
                    type.GetField("m_IdlePoseClip", instance).SetValue(tool, idleClip);
                    type.GetField("m_AnimationEditorFrame", instance).SetValue(tool, 0);
                    type.GetField("m_AnimationEditorTime", instance).SetValue(tool, 0f);
                    selected.SetValue(tool, SkaterAnimation.Push);
                    pose.Invoke(tool, new object[] { 0f });
                    Assert.That(skateboard.localPosition, Is.EqualTo(stance.Position));
                    selected.SetValue(tool, SkaterAnimation.Idle);
                    pose.Invoke(tool, new object[] { 0f });
                    Assert.That(skateboard.localPosition, Is.EqualTo(Vector3.zero));

                    var onionVisuals = new GameObject("Onion test");
                    onionVisuals.transform.SetParent(root.transform, false);
                    type.GetField("m_AnimationEditorVisuals", instance).SetValue(tool, onionVisuals);
                    type.GetField("m_OnionSkinEnabled", instance).SetValue(tool, true);
                    type.GetField("m_OnionOpacity", instance).SetValue(tool, 35);
                    type.GetField("m_AnimationStage", instance).SetValue(tool, TrTransform.identity);
                    Vector3 positionBefore = model.position;
                    Quaternion rotationBefore = model.rotation;
                    Vector3 scaleBefore = model.localScale;
                    try
                    {
                        var updateOnion = type.GetMethod("UpdateOnionSkins", instance);
                        var editFrame = type.GetField("m_AnimationEditorFrame", instance);
                        editFrame.SetValue(tool, 1);
                        updateOnion.Invoke(tool, null);
                        Transform onion = onionVisuals.transform.Find("Onion skin poses");
                        var previous = onion.Find("Previous pose");
                        var next = onion.Find("Next pose");
                        foreach (var ghost in new[] { previous, next })
                        {
                            Assert.That(ghost.gameObject.activeSelf, Is.True);
                            Assert.That(ghost.GetComponentsInChildren<MeshFilter>()
                                .Any(filter => filter.sharedMesh.vertexCount > 500), Is.True);
                            Assert.That(ghost.GetComponentInChildren<MeshRenderer>().sharedMaterial.color.a,
                                Is.EqualTo(0.35f).Within(0.001f));
                        }
                        Assert.That(editFrame.GetValue(tool), Is.EqualTo(1));
                        editFrame.SetValue(tool, 0);
                        updateOnion.Invoke(tool, null);
                        Assert.That(previous.gameObject.activeSelf, Is.False);
                        Assert.That(next.gameObject.activeSelf, Is.True);
                    }
                    finally
                    {
                        type.GetMethod("DisposeOnionSkins", instance).Invoke(tool, null);
                        type.GetField("m_AnimationEditorVisuals", instance).SetValue(tool, null);
                        model.SetPositionAndRotation(positionBefore, rotationBefore);
                        model.localScale = scaleBefore;
                        Object.Destroy(onionVisuals);
                    }
                }
                finally
                {
                    editing.SetValue(tool, false);
                    pose.Invoke(tool, new object[] { 0f });
                }

                body.constraints = RigidbodyConstraints.FreezeRotation;
                board.GetComponent<SphereCollider>().radius = 0.045f * App.METERS_TO_UNITS;
                type.GetMethod("CreateRiderCollision", instance).Invoke(tool, new object[] { board.transform });
                var overhead = new GameObject("Low deck lip", typeof(BoxCollider));
                overhead.transform.SetParent(root.transform, false);
                overhead.transform.position = new Vector3(0f, 2.6f, 24f);
                var beam = overhead.GetComponent<BoxCollider>();
                beam.size = new Vector3(8f, 1f, 1f);
                track.Add(beam);
                Physics.SyncTransforms();
                var occluded = type.GetMethod("HasTrackBetween", instance);
                Assert.That((bool)occluded.Invoke(tool, new object[] {
                    new Vector3(0f, 2.6f, 22f), new Vector3(0f, 2.6f, 26f)
                }), Is.True);
                Assert.That((bool)occluded.Invoke(tool, new object[] {
                    new Vector3(0f, 2.6f, 22f), new Vector3(0f, 2.6f, 23f)
                }), Is.False);
                body.position = new Vector3(0f, 0.47f, 20f);
                body.linearVelocity = Vector3.forward * 18f;
                Physics.SyncTransforms();
                Assert.That((bool)type.GetMethod("HasRiderClearance", instance).Invoke(tool,
                    new object[] { new Vector3(0f, 0.47f, 24f), Quaternion.identity, 0f }), Is.False);
                for (int frame = 0; frame < 20; ++frame)
                    step.Invoke(tool, null);
                Assert.That(body.position.z, Is.LessThan(23.2f), "The torso should hit the beam before the board enters beneath it");

                var deckObject = new GameObject("Deck surface", typeof(MeshCollider));
                deckObject.transform.SetParent(root.transform, false);
                var deckMesh = new Mesh
                {
                    vertices = new[] { new Vector3(20.35f, 3f, 30f), new Vector3(25f, 3f, 30f),
                        new Vector3(20.35f, 3f, 40f), new Vector3(25f, 3f, 40f) },
                    triangles = new[] { 0, 2, 1, 1, 2, 3 }
                };
                var deckTag = new Vector4(1f, 0f, 0f, 0f);
                deckMesh.SetUVs(1, new[] { deckTag, deckTag, deckTag, deckTag });
                var deck = deckObject.GetComponent<MeshCollider>();
                deck.sharedMesh = deckMesh;
                track.Add(deck);
                ramps.Add(deck);
                var deckRim = System.Activator.CreateInstance(railClass, new object[] {
                    new[] { new Vector3(20f, 3f, 30f), new Vector3(20f, 3f, 40f) }
                });
                railClass.GetField("Surface").SetValue(deckRim, deck);
                railClass.GetField("HasDeck").SetValue(deckRim, true);
                railClass.GetField("FaceDirections").SetValue(deckRim, new[] { Vector3.left, Vector3.left });
                ((IList)type.GetField("m_RampLips", instance).GetValue(tool)).Add(deckRim);
                rails.Add(deckRim);
                type.GetField("m_RampApproachSurface", instance).SetValue(tool, deck);
                type.GetField("m_RampApproachTime", instance).SetValue(tool, 0.25f);
                type.GetField("m_RampApproachUp", instance).SetValue(tool, new Vector3(-0.8f, 0.6f, 0f));
                type.GetField("m_SteeringStrength", instance).SetValue(tool, 1f);
                type.GetField("m_DesiredTravel", instance).SetValue(tool, Vector3.right);
                type.GetField("m_Heading", instance).SetValue(tool, Vector3.right);
                type.GetField("m_RidingFakie", instance).SetValue(tool, false);
                body.position = new Vector3(19.75f, 3.3f, 34f);
                body.linearVelocity = new Vector3(14f, 3f, 0f);
                Physics.SyncTransforms();
                Assert.That((bool)type.GetMethod("TryRideOntoDeck", instance).Invoke(tool,
                    new object[] { body.linearVelocity, Time.fixedDeltaTime }), Is.True);
                for (int frame = 0; frame < 9; ++frame)
                    step.Invoke(tool, null);
                Assert.That(body.isKinematic, Is.False);
                Assert.That(body.position.x, Is.GreaterThan(20.7f));
                type.GetField("m_RequestedPush", instance).SetValue(tool, true);
                step.Invoke(tool, null);
                Assert.That((float)type.GetField("m_PushTime", instance).GetValue(tool), Is.GreaterThan(0f));
                type.GetField("m_GrindCooldown", instance).SetValue(tool, 0f);
                body.position = new Vector3(20.45f, 3.46f, 34f);
                type.GetField("m_RidingFakie", instance).SetValue(tool, true);
                type.GetField("m_Heading", instance).SetValue(tool, Vector3.back);
                body.linearVelocity = new Vector3(-2.5f, 0f, 11f);
                Assert.That((bool)type.GetMethod("TryRollOntoCoping", instance).Invoke(tool,
                    new object[] { deck, body.linearVelocity, Time.fixedDeltaTime }), Is.True);
                Assert.That(body.isKinematic, Is.True);
                Assert.That(type.GetField("m_GrindMove", instance).GetValue(tool), Is.EqualTo(SkaterTool.CopingMove.FiftyFifty));
                Assert.That(type.GetField("m_GrindRollOn", instance).GetValue(tool), Is.EqualTo(true));
                Vector3 rollOnStart = (Vector3)type.GetField("m_RollOnStart", instance).GetValue(tool);
                Vector3 rollOnRailStart = (Vector3)type.GetField("m_RollOnRailStart", instance).GetValue(tool);
                var entry = type.GetMethod("RollOnGrindPosition", instance);
                var entryStart = (Vector3)entry.Invoke(tool, new object[] { rollOnRailStart });
                Assert.That(Vector3.Distance(entryStart, rollOnStart), Is.LessThan(0.001f));
                for (int frame = 0; frame < 10; ++frame)
                    step.Invoke(tool, null);
                Assert.That((bool)type.GetField("m_RidingFakie", instance).GetValue(tool), Is.True);
                Assert.That(((Vector3)type.GetField("m_Heading", instance).GetValue(tool)).z, Is.LessThan(-0.9f));
                Object.Destroy(deckMesh);
            }
            finally
            {
                Physics.simulationMode = previousMode;
                SceneManager.UnloadSceneAsync(skateScene);
                Object.Destroy(frictionless);
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void SceneSettingsOwnsGridAndHeightTogglesInSeparateRows()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SceneSettingsPanel.prefab");
            var panel = prefab.GetComponent<SnapSettingsPanel>();
            var fields = new SerializedObject(panel);
            var grid = (TextActionButton)fields.FindProperty("m_ShowGridButton").objectReferenceValue;
            var origin = (TextActionButton)fields.FindProperty("m_ShowOriginButton").objectReferenceValue;
            var height = (TextActionButton)fields.FindProperty("m_ShowHeightButton").objectReferenceValue;

            Assert.That(grid, Is.Not.Null);
            Assert.That(origin, Is.Not.Null);
            Assert.That(height, Is.Not.Null);
            Assert.That(grid.m_ButtonLabel, Is.EqualTo("Show Grid"));
            Assert.That(origin.m_ButtonLabel, Is.EqualTo("Show Origin"));
            Assert.That(height.m_ButtonLabel, Is.EqualTo("Height On"));
            Assert.That(grid.transform.localPosition.x, Is.EqualTo(height.transform.localPosition.x));
            Assert.That(origin.transform.localPosition.x, Is.EqualTo(grid.transform.localPosition.x));
            Assert.That(grid.transform.localPosition.y, Is.GreaterThan(origin.transform.localPosition.y));
            Assert.That(origin.transform.localPosition.y, Is.GreaterThan(height.transform.localPosition.y));
            foreach (var (button, method) in new[] { (grid, nameof(SnapSettingsPanel.ToggleShowGrid)),
                (origin, nameof(SnapSettingsPanel.ToggleShowOrigin)), (height, nameof(SnapSettingsPanel.ToggleShowHeight)) })
            {
                var call = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(method));
            }

            var snapPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SnapSettingsPanel.prefab");
            var snapFields = new SerializedObject(snapPrefab.GetComponent<SnapSettingsPanel>());
            Assert.That(snapFields.FindProperty("m_ShowGridButton").objectReferenceValue, Is.Null);
            Assert.That(snapFields.FindProperty("m_ShowOriginButton").objectReferenceValue, Is.Null);
            Assert.That(snapFields.FindProperty("m_ShowHeightButton").objectReferenceValue, Is.Null);
            Assert.That(snapPrefab.transform.Find("Mesh/Decrease Floor Height"), Is.Null);
            Assert.That(snapPrefab.transform.Find("Mesh/Increase Floor Height"), Is.Null);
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
                    "CameraPanel", "CameraPathPanel", "LayersPanel", "GuideToolsPanel" })
                    Assert.That(registered.Keys, Does.Not.Contain(retired));
                foreach (string retained in new[] { "LightsPanel", "SnapSettingsPanel",
                    "SplinePanel", "TransitionSettingsPanel", "ModularCopingPanel", "BrushesPanel_Mobile",
                    "SketchbookPanel_Mobile" })
                    Assert.That(registered.Keys, Does.Contain(retained));
                foreach (string dock in new[] { "SnapSettingsPanel", "LightsPanel" })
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

        [Test]
        public void AnimationEditorWindowIsMovableAndStaysOffTheCarousel()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/AnimationEditorPanel.prefab");
            var panelConfig = new SerializedObject(prefab.GetComponent<BasePanel>());
            var widgetConfig = new SerializedObject(prefab.GetComponent<PanelWidget>());
            Assert.That(panelConfig.FindProperty("m_BeginFixed").boolValue, Is.False);
            Assert.That(panelConfig.FindProperty("m_CanBeFixedToWand").boolValue, Is.False);
            Assert.That(widgetConfig.FindProperty("m_AllowTwoHandGrab").boolValue, Is.True);
            Assert.That(widgetConfig.FindProperty("m_AllowHideWithToss").boolValue, Is.False);
            Assert.That(widgetConfig.FindProperty("m_DisableDrift").boolValue, Is.True);

            var instance = Object.Instantiate(prefab);
            try
            {
                var panel = instance.GetComponent<BasePanel>();
                panel.m_Fixed = false;
                var position = new Vector3(3f, 4f, 5f);
                instance.transform.position = position;
                PanelManager.AlignMobileCarouselPanel(panel);
                Assert.That(panel.m_Fixed, Is.False);
                Assert.That(instance.transform.position, Is.EqualTo(position));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void AnimationEditorWindowAcquiresAControllerHitBeyondCarouselReach()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/AnimationEditorPanel.prefab");
            var instance = Object.Instantiate(prefab);
            try
            {
                var panel = instance.GetComponent<AnimationEditorPanel>();
                panel.ResizeWindow(GrabWidget.Axis.X, 3f);
                instance.transform.SetPositionAndRotation(new Vector3(10f, 0f, 8f), Quaternion.identity);
                Physics.SyncTransforms();

                var edge = instance.transform.TransformPoint(new Vector3(-panel.WindowDimensions.x * 0.45f, 0f, 0f));
                var controller = new Vector3(edge.x, edge.y, 0f);
                var ray = new Ray(controller, Vector3.forward);
                Assert.That(panel.RaycastController(ray, out var hit), Is.True);
                Assert.That(hit.distance, Is.GreaterThan(4f));

                // Reacquire straight from empty space without touching a fixed panel.
                var miss = new Ray(controller + Vector3.up * 10f, Vector3.forward);
                Assert.That(panel.RaycastController(miss, out _), Is.False);
                Assert.That(panel.RaycastController(ray, out _), Is.True);
                Assert.That(panel.RaycastController(new Ray(edge + Vector3.forward, Vector3.back), out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void AnimationEditorWindowReflowsWithoutStretchingControls()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/AnimationEditorPanel.prefab");
            var instance = Object.Instantiate(prefab);
            try
            {
                var panel = instance.GetComponent<AnimationEditorPanel>();
                var pane = instance.transform.Find("Mesh");
                var previous = pane.Find("Prev Key");
                var move = pane.Find("Move");
                var animation = pane.Find("Current Animation");
                var character = pane.Find("Current Character");
                var characterHeight = pane.Find("Character Height");
                var lowerHeight = pane.Find("Lower Character Height");
                var raiseHeight = pane.Find("Raise Character Height");
                var keyframe = pane.Find("Keyframe");
                var originalCharacterScale = character.localScale;
                var originalHeightScales = (characterHeight.localScale, lowerHeight.localScale, raiseHeight.localScale);
                var originalSize = panel.WindowDimensions;
                var originalGripSize = ((BoxCollider)panel.GetCollider()).size;
                var originalButtonScale = previous.localScale;
                var originalBorder = pane.Find("Border").localScale;

                Assert.That(originalSize.x, Is.EqualTo(4f * 1.96f).Within(0.001f));
                panel.ResizeWindow(GrabWidget.Axis.X, 1.5f);

                Assert.That(panel.WindowDimensions.x, Is.EqualTo(originalSize.x * 1.5f).Within(0.001f));
                Assert.That(panel.WindowDimensions.y, Is.EqualTo(originalSize.y));
                Assert.That(previous.localScale, Is.EqualTo(originalButtonScale));
                Assert.That(instance.transform.localScale, Is.EqualTo(prefab.transform.localScale));
                Assert.That(previous.localPosition.y, Is.GreaterThan(move.localPosition.y));
                Assert.That(previous.localPosition.y, Is.EqualTo(pane.Find("Play").localPosition.y));
                Assert.That(previous.localPosition.y, Is.EqualTo(pane.Find("0.05s >").localPosition.y));
                Assert.That(previous.localPosition.x, Is.LessThan(pane.Find("Play").localPosition.x));
                foreach (string name in new[] { "Loop", "Add Key", "Delete Key", "Copy Key", "Paste Key", "< 0.05s" })
                    Assert.That(pane.Find(name).localPosition.y, Is.EqualTo(previous.localPosition.y));
                foreach (string name in new[] { "Select", "Rotate", "Undo", "Redo" })
                    Assert.That(pane.Find(name).localPosition.y, Is.EqualTo(move.localPosition.y));
                Assert.That(pane.Find("Onion Skin").localPosition.y, Is.LessThan(move.localPosition.y));
                Assert.That(pane.Find("Onion Skin").localPosition.x, Is.EqualTo(0f));
                Assert.That(pane.Find("Save").localPosition.y, Is.LessThan(pane.Find("Onion Skin").localPosition.y));
                Assert.That(pane.Find("Done"), Is.Null);
                var leadIn = pane.Find("Less Lead In").localPosition;
                var leadOut = pane.Find("More Lead Out").localPosition;
                Assert.That(leadIn.y, Is.GreaterThan(previous.localPosition.y));
                Assert.That(leadIn.y, Is.EqualTo(leadOut.y));
                Assert.That(leadIn.x, Is.LessThan(previous.localPosition.x));
                Assert.That(leadOut.x, Is.GreaterThan(pane.Find("Paste Key").localPosition.x));
                Assert.That(character.localScale, Is.EqualTo(originalCharacterScale));
                Assert.That(character.localPosition.y, Is.GreaterThan(characterHeight.localPosition.y));
                Assert.That(characterHeight.localPosition.y, Is.GreaterThan(animation.localPosition.y));
                Assert.That(character.localPosition.x, Is.EqualTo(0f));
                Assert.That(characterHeight.localPosition.x, Is.LessThan(0f));
                Assert.That(pane.Find("Smaller Targets").localPosition.x, Is.GreaterThan(0f));
                Assert.That(pane.Find("Larger Targets").localPosition.y, Is.EqualTo(characterHeight.localPosition.y));
                Assert.That(animation.localPosition.x, Is.EqualTo(0f));
                Assert.That(animation.localPosition.y, Is.GreaterThan(keyframe.localPosition.y));
                Assert.That(lowerHeight.localPosition.y, Is.EqualTo(characterHeight.localPosition.y));
                Assert.That(raiseHeight.localPosition.y, Is.EqualTo(characterHeight.localPosition.y));
                Assert.That((characterHeight.localScale, lowerHeight.localScale, raiseHeight.localScale),
                    Is.EqualTo(originalHeightScales));
                Assert.That(pane.Find("Previous Character").localPosition.y, Is.EqualTo(character.localPosition.y));
                Assert.That(pane.Find("Next Character").localPosition.y, Is.EqualTo(character.localPosition.y));
                Assert.That(pane.Find("Border").localScale.x, Is.EqualTo(originalBorder.x * 1.5f).Within(0.001f));
                Assert.That(((BoxCollider)panel.GetCollider()).size.x, Is.EqualTo(
                    originalGripSize.x + panel.WindowDimensions.x - originalSize.x).Within(0.001f));

                float wideWidth = panel.WindowDimensions.x;
                panel.ResizeWindow(GrabWidget.Axis.Y, 0.20f);
                float compactHeight = panel.WindowDimensions.y;
                Assert.That(compactHeight, Is.LessThan(originalSize.y));
                Assert.That(panel.WindowDimensions.x, Is.EqualTo(wideWidth));

                panel.ResizeWindow(GrabWidget.Axis.X, 0.20f);
                Assert.That(panel.WindowDimensions.y, Is.EqualTo(compactHeight));
                Assert.That(panel.WindowDimensions.x, Is.EqualTo(6.10f).Within(0.001f),
                    "The grip stops where the single editing row still fits");

                panel.ResizeWindow(GrabWidget.Axis.Y, 1.70f);
                panel.ResizeWindow(GrabWidget.Axis.X, 0.20f);
                Assert.That(panel.WindowDimensions.x, Is.EqualTo(6.10f).Within(0.001f));
                Assert.That(previous.localPosition.y, Is.GreaterThan(move.localPosition.y));
                Assert.That(previous.localScale, Is.EqualTo(originalButtonScale));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void AnimationEditorWindowCanBeGrippedByContactOrByAiming()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/AnimationEditorPanel.prefab");
            var instance = Object.Instantiate(prefab);
            var hand = new GameObject("Controller");
            try
            {
                var panel = instance.GetComponent<AnimationEditorPanel>();
                Physics.SyncTransforms();
                Vector3 forward = panel.transform.forward;
                hand.transform.SetPositionAndRotation(panel.GetCollider().bounds.center, Quaternion.LookRotation(-forward));
                Assert.That(panel.CanGripFrom(hand.transform), Is.True);

                hand.transform.position = panel.transform.position - forward * (0.65f * App.METERS_TO_UNITS);
                Assert.That(panel.CanGripFrom(hand.transform), Is.False);
                hand.transform.rotation = Quaternion.LookRotation(forward);
                Assert.That(panel.CanGripFrom(hand.transform), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(hand);
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void AnimationEditorWindowAxisGesturePreservesUniformScaling()
        {
            Assert.That(PanelWidget.ChooseWindowResizeAxis(Vector3.right, true), Is.EqualTo(GrabWidget.Axis.Invalid));
            Assert.That(PanelWidget.ChooseWindowResizeAxis(Vector3.right, false), Is.EqualTo(GrabWidget.Axis.X));
            Assert.That(PanelWidget.ChooseWindowResizeAxis(Vector3.down, false), Is.EqualTo(GrabWidget.Axis.Y));
            Assert.That(PanelWidget.ChooseWindowResizeAxis(new Vector3(1f, 1f, 0f), false),
                Is.EqualTo(GrabWidget.Axis.Invalid));
            Assert.That(PanelWidget.ChooseWindowResizeAxis(Vector3.forward, false), Is.EqualTo(GrabWidget.Axis.Invalid));

            Assert.That(AnimationTimeline.SeekFraction(0.38f, 1.52f), Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(AnimationTimeline.SeekFraction(0.95f, 3.80f), Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(AnimationTimeline.SeekFraction(2f, 3.80f), Is.EqualTo(1f));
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
                timing.UpdateReadout(2.5f, float.NaN, 72, 70);
                Assert.That(text.text, Does.StartWith("70 FPS\n"));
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
                "SnapSettings",
                "Lights", "Button_Sculpt", "Button_Skater",
            };
            const float columnSpacing = 0.36f;
            const float rowSpacing = 0.44f;
            var iconParent = buttons.Single(button => button.name == "Button_Eraser").transform.parent;
            var scene = buttons.Single(button => button.name == "Button_SceneSettings");
            Assert.That(scene.transform.localPosition.y, Is.LessThan(-0.22f));
            var sceneCall = new SerializedObject(scene).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(sceneCall.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(RampToolsPanel.OpenSceneSettings)));
            var buildPlane = buttons.Single(button => button.name == "Button_BuildPlane");
            Assert.That(buildPlane.transform.localPosition.y, Is.EqualTo(scene.transform.localPosition.y));
            var planeCall = new SerializedObject(buildPlane).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(planeCall.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(RampToolsPanel.OpenBuildPlane)));
            var animation = buttons.Single(button => button.name == "Button_Animation");
            Assert.That(animation.transform.localPosition.y, Is.EqualTo(scene.transform.localPosition.y));
            Assert.That(animation.transform.localPosition.x, Is.GreaterThan(buildPlane.transform.localPosition.x));
            var gridButtons = buttons.Where(button => button.transform.parent == iconParent &&
                button != scene && button != buildPlane && button != animation).ToArray();
            Assert.That(gridButtons.Select(button => button.name), Is.EqualTo(grid));
            for (int slot = 0; slot < grid.Length; ++slot)
            {
                string name = grid[slot];
                var button = gridButtons[slot];
                Assert.That(button.gameObject.activeSelf, Is.True, name);
                int row = slot / 4;
                int columns = row == 0 ? 4 : 3;
                float x = columnSpacing * (slot % 4 - (columns - 1) * 0.5f);
                var expected = new Vector3(x, rowSpacing * (0.5f - row), 0.05f);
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
        [TestCase("ToolsPanel", "Sculpt", "ToolSlabSculpt", 0f, -0.22f, nameof(RampToolsPanel.StartSculpting))]
        [TestCase("AdvancedToolsPanel", "Sculpt", "ToolSlabSculpt", 0f, -0.22f, nameof(RampToolsPanel.StartSculpting))]
        [TestCase("ToolsPanel", "Skater", "ToolSkater", 0.36f, -0.22f, nameof(RampToolsPanel.StartSkating))]
        [TestCase("AdvancedToolsPanel", "Skater", "ToolSkater", 0.36f, -0.22f, nameof(RampToolsPanel.StartSkating))]
        [TestCase("ToolsPanel", "Animation", "PlayIcon", 0.54f, -0.65f, nameof(RampToolsPanel.StartAnimationEditing))]
        [TestCase("AdvancedToolsPanel", "Animation", "PlayIcon", 0.54f, -0.65f, nameof(RampToolsPanel.StartAnimationEditing))]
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
                "ControllerPadSplineCreate", "Cut Ramp", "Join Ramps"
            };
            Assert.That(actions.arraySize, Is.EqualTo(icons.Length));
            for (int i = 0; i < icons.Length; ++i)
            {
                var button = actions.GetArrayElementAtIndex(i).objectReferenceValue;
                Assert.That(button, Is.TypeOf<ActionButton>(), icons[i]);
                var fields = new SerializedObject(button);
                var iconPath = icons[i] switch
                {
                    "Cut Ramp" => "Assets/Resources/Brushes/Basic/Spikes/buttonimage.png",
                    "Join Ramps" => "Assets/Resources/Icons/JoinStrokes.png",
                    _ => $"Assets/Textures/{icons[i]}.png",
                };
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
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
                var axes = axisTypes.Select(type => toggles.Single(button => button.m_ButtonType == type).transform).ToArray();
                var centers = axes.Select(axis => panel.transform.InverseTransformPoint(axis.position)).ToArray();
                Assert.That(centers[0].x - start.x, Is.GreaterThan((selector.lossyScale.x + axes[0].lossyScale.x) / 2f));
                float spacing = centers[1].x - centers[0].x;
                for (int i = 0; i < axes.Length; i++)
                {
                    Assert.That(centers[i].y, Is.EqualTo(start.y).Within(0.03f));
                    Assert.That(centers[i].z, Is.EqualTo(centers[0].z).Within(0.001f));
                    Assert.That(axes[i].lossyScale, Is.EqualTo(axes[0].lossyScale)
                        .Using(UnityEngine.TestTools.Utils.Vector3ComparerWithEqualsOperator.Instance));
                    if (i == 0)
                        continue;
                    float gap = centers[i].x - centers[i - 1].x;
                    Assert.That(gap, Is.EqualTo(spacing).Within(0.01f));
                    Assert.That(gap, Is.GreaterThan(axes[i].lossyScale.x));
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
        public void SceneSettingsWiresOriginResetBelowCalibration()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SceneSettingsPanel.prefab");
            var panel = prefab.GetComponent<SnapSettingsPanel>();
            var properties = new SerializedObject(panel);
            var calibrate = (TextActionButton)properties.FindProperty("m_CalibrationButton").objectReferenceValue;
            var reset = (TextActionButton)properties.FindProperty("m_ResetGridOriginButton").objectReferenceValue;
            var hint = (TMPro.TextMeshPro)properties.FindProperty("m_CalibrationHint").objectReferenceValue;

            Assert.That(reset, Is.Not.Null);
            Assert.That(reset.m_ButtonLabel, Is.EqualTo("Reset Origin to Controller"));
            Assert.That(reset.transform.localPosition.y, Is.LessThan(calibrate.transform.localPosition.y));
            Assert.That(hint.transform.localPosition.y, Is.LessThan(reset.transform.localPosition.y));
            var call = new SerializedObject(reset).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
            Assert.That(call.FindPropertyRelative("m_MethodName").stringValue,
                Is.EqualTo(nameof(SnapSettingsPanel.ResetGridOriginToController)));
        }

        [Test]
        public void SceneScaleArrowsStepByOneTenth()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/SceneSettingsPanel.prefab");
            var panel = prefab.GetComponent<SnapSettingsPanel>();
            var properties = new SerializedObject(panel);
            var value = (TMPro.TextMeshPro)properties.FindProperty("m_SceneScaleValue").objectReferenceValue;
            var label = prefab.transform.Find("Mesh/Scene Scale Label");
            var hint = (TMPro.TextMeshPro)properties.FindProperty("m_CalibrationHint").objectReferenceValue;
            Assert.That(value.text, Is.EqualTo("1.0x"));
            Assert.That(label.localPosition.y, Is.GreaterThan(value.transform.localPosition.y));
            Assert.That(hint.text, Is.Empty);
            foreach (var (field, direction) in new[] { ("m_SceneScaleDecrease", -1), ("m_SceneScaleIncrease", 1) })
            {
                var button = (ActionButton)properties.FindProperty(field).objectReferenceValue;
                Assert.That(button, Is.Not.Null);
                Assert.That(button.transform.localPosition.y, Is.EqualTo(value.transform.localPosition.y).Within(0.001f));
                Assert.That((button.transform.localPosition.x - value.transform.localPosition.x) * direction, Is.GreaterThan(0f));
                var call = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(panel));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(SnapSettingsPanel.StepSceneScale)));
                Assert.That(call.FindPropertyRelative("m_Arguments.m_IntArgument").intValue, Is.EqualTo(direction));
            }
        }

        [Test]
        public void RampBrushPickerOrdersConstructionBrushesAndHidesLegacyBrushes()
        {
            const string root = "Assets/Resources/Brushes/Basic/";
            string[] ordered = { "Transition", "Slab", "Stairs", "Rail", "ModularCoping", "SkaterStart" };
            for (int i = 0; i < ordered.Length; ++i)
            {
                var brush = AssetDatabase.LoadAssetAtPath<BrushDescriptor>($"{root}Transition/{ordered[i]}.asset");
                Assert.That(brush, Is.Not.Null, ordered[i]);
                Assert.That(BrushCatalog.RampBrushOrder(brush), Is.EqualTo(i), ordered[i]);
            }
            foreach (var path in new[] { "Transition/SteelCoping", "DuctTape/DuctTape", "Icing/Icing" })
            {
                var brush = AssetDatabase.LoadAssetAtPath<BrushDescriptor>($"{root}{path}.asset");
                Assert.That(brush, Is.Not.Null, path);
                Assert.That(BrushCatalog.RampBrushOrder(brush), Is.EqualTo(-1), path);
            }
        }

        [Test]
        public void SkaterStartBrushIsInTheManifestAndIconAtlas()
        {
            var brush = AssetDatabase.LoadAssetAtPath<BrushDescriptor>(
                "Assets/Resources/Brushes/Basic/Transition/SkaterStart.asset");
            Assert.That(BrushCatalog.IsSkaterStartBrush(brush), Is.True);
            var manifest = AssetDatabase.LoadAssetAtPath<TiltBrushManifest>("Assets/Manifest.asset");
            Assert.That(manifest.Brushes, Does.Contain(brush));
            Assert.That(brush.m_ButtonTexture, Is.Not.Null);
            var atlas = Resources.Load<IconTextureAtlasCatalog>("AtlasCatalog");
            Assert.That(Enumerable.Range(0, atlas.Length).Any(i => atlas[i].m_texture == brush.m_ButtonTexture));
        }

        [Test]
        public void BuildPlaneDragConvertsVerticalTravelToHalfInches()
        {
            const float step = SceneScript.BuildPlaneUnitsPerStep;
            Assert.That(SketchControlsScript.BuildPlaneOffsetAfterDrag(13, 9f, 9f + 17.25f * step), Is.EqualTo(30));
            Assert.That(SketchControlsScript.BuildPlaneOffsetAfterDrag(13, 9f, 9f - 16.25f * step), Is.EqualTo(-3));
            Assert.That(SketchControlsScript.BuildPlaneOffsetAfterDrag(-3, 9f, 9f + 0.4f * step), Is.EqualTo(-3));
            Assert.That(SketchControlsScript.BuildPlaneOffsetAfterDrag(3, 9f, float.NaN), Is.EqualTo(3));
        }

        [Test]
        public void SlabEdgesAndBuildPlaneHaveIndependentControls()
        {
            var settings = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/TransitionSettingsPanel.prefab")
                .GetComponent<TransitionSettingsPanel>();
            var buttons = new SerializedObject(settings).FindProperty("m_SlabEdgeButtons");
            Assert.That(buttons.arraySize, Is.EqualTo(4));
            for (int edge = 0; edge < buttons.arraySize; ++edge)
            {
                var button = buttons.GetArrayElementAtIndex(edge).objectReferenceValue;
                var call = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
                Assert.That(call.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(settings));
                Assert.That(call.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(TransitionSettingsPanel.CycleSlabEdge)));
                Assert.That(call.FindPropertyRelative("m_Arguments.m_IntArgument").intValue, Is.EqualTo(edge));
            }

            var plane = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Panels/ConstructionPlanePanel.prefab")
                .GetComponent<SnapSettingsPanel>();
            var toggle = new SerializedObject(plane).FindProperty("m_ShowConstructionPlaneButton").objectReferenceValue;
            var action = new SerializedObject(toggle).FindProperty("m_Action.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(0);
            Assert.That(action.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(nameof(SnapSettingsPanel.ToggleShowConstructionPlane)));
            var placement = (TextActionButton)new SerializedObject(plane).FindProperty("m_SetBuildPlaneButton").objectReferenceValue;
            Assert.That(placement.m_ButtonLabel, Is.EqualTo("Set Build Plane"));
            var placementMethod = new SerializedObject(placement).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                .GetArrayElementAtIndex(0).FindPropertyRelative("m_MethodName").stringValue;
            Assert.That(placementMethod, Is.EqualTo(nameof(SnapSettingsPanel.ToggleBuildPlanePlacement)));
            foreach (var (field, label, method) in new[]
            {
                ("m_AnchorToGeometryButton", "Anchor to Geometry", nameof(SnapSettingsPanel.ToggleAnchorToGeometry)),
                ("m_OrientToGeometryButton", "Orient to Geometry", nameof(SnapSettingsPanel.ToggleOrientToGeometry)),
                ("m_SnapToSlabButton", "Snap Points to Slab", nameof(SnapSettingsPanel.ToggleSnapToSlab))
            })
            {
                var button = (TextActionButton)new SerializedObject(plane).FindProperty(field).objectReferenceValue;
                Assert.That(button.m_ButtonLabel, Is.EqualTo(label));
                var buttonAction = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                    .GetArrayElementAtIndex(0);
                Assert.That(buttonAction.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(plane));
                Assert.That(buttonAction.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(method));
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

            var lightingPanel = lighting.GetComponent<LightsPanel>();
            var serializedLighting = new SerializedObject(lightingPanel);
            CheckShadowControl("m_MainLightShadowsButton", nameof(LightsPanel.ToggleMainLightShadows));
            CheckShadowControl("m_ShadowMapResolutionButton", nameof(LightsPanel.CycleShadowMapResolution));

            void CheckShadowControl(string field, string action)
            {
                var button = (TextActionButton)serializedLighting.FindProperty(field).objectReferenceValue;
                Assert.That(button, Is.Not.Null);
                var buttonAction = new SerializedObject(button).FindProperty("m_Action.m_PersistentCalls.m_Calls")
                    .GetArrayElementAtIndex(0);
                Assert.That(buttonAction.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(lightingPanel));
                Assert.That(buttonAction.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo(action));
            }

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
