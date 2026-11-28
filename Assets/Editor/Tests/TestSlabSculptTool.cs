// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;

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
            Assert.That(pass, Is.EqualTo(0.2f * kInch).Within(1e-6f));
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, 1f, 0.4f, 0.5f, 0.5f, pass),
                Is.Zero.Within(1e-6f));
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, 1f, 0.4f, 0.8f, 0.8f, pass),
                Is.GreaterThan(0f));
        }

        [TestCase(0f, 1f)]
        [TestCase(1f, 0f)]
        public void ZeroStrengthOrOpacityDoesNotPaint(float strength, float opacity)
        {
            Assert.That(SlabSculptTool.EvaluateIncrement(0.01f, strength, opacity, 1f, 1f, 0f), Is.Zero);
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
