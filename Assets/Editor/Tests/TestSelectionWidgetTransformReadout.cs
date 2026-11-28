// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;
using UnityEngine;

namespace TiltBrush
{
    public class TestSelectionWidgetTransformReadout
    {
        [Test]
        public void OffsetsAreRelativeToInitialPoseAndAlongSceneAxes()
        {
            var origin = TrTransform.TRS(new Vector3(8f, 2f, 4f), Quaternion.Euler(8f, 35f, 10f), 2f);
            var current = TrTransform.TRS(origin.translation +
                new Vector3(-2.5f, 12f, 0.5f) * TransitionBrush.UnitsPerInch,
                Quaternion.AngleAxis(-20f, Vector3.right) * origin.rotation, 3f);

            var (translation, rotation) = SelectionWidget.TransformReadoutValues(origin, current);

            Assert.That(translation, Is.EqualTo(new Vector3Int(-5, 24, 1)));
            Assert.That(rotation, Is.EqualTo(new Vector3Int(-20, 0, 0)));
        }

        [Test]
        public void RotatingInPlaceKeepsTranslationAtZero()
        {
            var origin = TrTransform.TRS(new Vector3(12f, -2f, 5f), Quaternion.identity, 1f);
            var current = TrTransform.TRS(origin.translation, Quaternion.Euler(0f, 350f, 0f), 1f);

            var (translation, rotation) = SelectionWidget.TransformReadoutValues(origin, current);

            Assert.That(translation, Is.EqualTo(Vector3Int.zero));
            Assert.That(rotation, Is.EqualTo(new Vector3Int(0, -10, 0)));
        }
    }
}
