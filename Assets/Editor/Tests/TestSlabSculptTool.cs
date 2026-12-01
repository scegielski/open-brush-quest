// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;
using UnityEngine;

namespace TiltBrush
{
    public class TestSlabSculptTool
    {
        private const float kInch = 0.0254f * App.METERS_TO_UNITS;

        [TestCase(0f, 1f, 1f)]
        [TestCase(0.5f, 1f, 0.5f)]
        [TestCase(0.5f, 0.5f, 1f)]
        [TestCase(0.875f, 0.5f, 0.15625f)]
        [TestCase(0.999f, 0f, 1f)]
        [TestCase(1f, 0f, 0f)]
        [TestCase(1.01f, 1f, 0f)]
        public void FalloffFadesBetweenTheHardCoreAndTheEdge(float distance, float softness, float expected)
        {
            Assert.That(SlabSculptTool.EvaluateFalloff(distance, softness), Is.EqualTo(expected).Within(1e-6f));
        }

        [Test]
        public void BrushBuildsGraduallyAtTheSameRateAcrossFrameRates()
        {
            float at72Fps = Accumulate(0.5f / 36, 36, 0.25f, 0.5f, 0.8f);
            float at90Fps = Accumulate(0.5f / 45, 45, 0.25f, 0.5f, 0.8f);
            Assert.That(at72Fps, Is.EqualTo(0.1f * kInch).Within(1e-6f));
            Assert.That(at90Fps, Is.EqualTo(at72Fps).Within(1e-6f));
        }

        [Test]
        public void SoftPassesSaturateByOpacityAndPeakInfluence()
        {
            float pass = Accumulate(0.01f, 200, 1f, 0.4f, 0.5f);
            Assert.That(pass, Is.EqualTo(kInch).Within(1e-6f));
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, 1f, 0.4f, 0.5f, 0.5f, pass),
                Is.Zero.Within(1e-6f));
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, 1f, 0.4f, 0.8f, 0.8f, pass),
                Is.GreaterThan(0f));
        }

        [TestCase(0.125f, 0.25f, 1f)]
        [TestCase(0.25f, 0.5f, 1f)]
        [TestCase(0.625f, 3.75f, 3f)]
        [TestCase(1f, 10f, 5f)]
        public void StrengthIncreasesRateAndDepthAboveTheDefault(float strength, float rate, float depth)
        {
            const float elapsed = 0.02f;
            float firstStep = SlabSculptTool.EvaluateIncrement(elapsed, strength, 1f, 1f, 1f, 0f);
            Assert.That(firstStep, Is.EqualTo(rate * elapsed * kInch).Within(1e-6f));

            float pass = Accumulate(elapsed, 300, strength, 1f, 1f);
            Assert.That(pass, Is.EqualTo(depth * kInch).Within(1e-6f));
        }

        [TestCase(0f, 1f)]
        [TestCase(1f, 0f)]
        public void ZeroStrengthOrOpacityDoesNotPaint(float strength, float opacity)
        {
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, strength, opacity, 1f, 1f, 0f), Is.Zero);
        }

        [TestCase(1f, -1, 1f)]
        [TestCase(18f, 1, 18.5f)]
        [TestCase(24f, 1, 30f)]
        [TestCase(30f, -1, 24f)]
        [TestCase(120f, 1, 132f)]
        [TestCase(132f, -1, 120f)]
        [TestCase(588f, 1, 600f)]
        [TestCase(600f, 1, 600f)]
        public void RadiusArrowsRetainFineControlAndReachFiftyFeet(float initial, int direction, float expected)
        {
            float savedRadius = SlabSculptTool.RadiusInches;
            try
            {
                SlabSculptTool.RadiusInches = initial;
                SlabSculptTool.StepRadius(direction);
                Assert.That(SlabSculptTool.RadiusInches, Is.EqualTo(expected));
            }
            finally
            {
                SlabSculptTool.RadiusInches = savedRadius;
            }
        }

        [Test]
        public void LargerRadiusScalesBothSculptRateAndPassDepth()
        {
            const float elapsed = 0.02f;
            const float opacity = 0.5f;
            float increment = SlabSculptTool.EvaluateIncrement(elapsed, 1f, opacity, 1f, 1f, 0f);
            float doubleRadiusIncrement = SlabSculptTool.EvaluateIncrement(elapsed, 1f, opacity, 1f, 1f, 0f, 2f);
            Assert.That(doubleRadiusIncrement, Is.EqualTo(increment * 2f).Within(1e-6f));

            float capped = SlabSculptTool.EvaluateIncrement(elapsed, 1f, opacity, 1f, 1f, 4.995f * kInch, 2f);
            Assert.That(capped, Is.EqualTo(0.005f * kInch).Within(1e-6f));
        }

        [Test]
        public void SculptStickStepsAndRepeatsOnlyForVerticalGestures()
        {
            var stick = new SlabSculptTool.StickRepeat();
            Assert.That(stick.TakeStep(Vector2.right, 0f), Is.Zero);
            Assert.That(stick.TakeStep(new Vector2(0.7f, 0.7f), 0.1f), Is.Zero);
            Assert.That(stick.TakeStep(Vector2.up, 0.2f), Is.EqualTo(1));
            Assert.That(stick.TakeStep(Vector2.up, 0.4f), Is.Zero);
            Assert.That(stick.TakeStep(Vector2.up, 0.6f), Is.EqualTo(1));
            Assert.That(stick.TakeStep(Vector2.up, 0.65f), Is.Zero);
            Assert.That(stick.TakeStep(Vector2.down, 0.7f), Is.EqualTo(-1));
            Assert.That(stick.TakeStep(Vector2.zero, 0.75f), Is.Zero);
            Assert.That(stick.TakeStep(Vector2.down, 0.8f), Is.EqualTo(-1));
        }

        private static float Accumulate(float step, int count, float strength, float opacity, float influence)
        {
            float applied = 0f;
            for (int i = 0; i < count; ++i)
            {
                applied += SlabSculptTool.EvaluateIncrement(step, strength, opacity,
                    influence, influence, applied);
            }
            return applied;
        }
    }
}
