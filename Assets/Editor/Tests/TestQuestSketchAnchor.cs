// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using NUnit.Framework;
using UnityEngine;

namespace TiltBrush
{
    public class TestQuestSketchAnchor
    {
        [Test]
        public void AnchorPoseUsesTrackingMetersAndKeepsTheCalibratedYaw()
        {
            var origin = new GameObject("XR rig origin");
            var offset = new GameObject("Camera floor offset");
            try
            {
                origin.transform.SetPositionAndRotation(new Vector3(2f, 3f, 4f), Quaternion.Euler(0f, 35f, 0f));
                origin.transform.localScale = Vector3.one * App.METERS_TO_UNITS;
                offset.transform.SetParent(origin.transform, false);
                offset.transform.localPosition = Vector3.up * 0.7f;
                var expected = new Pose(new Vector3(1.2f, -0.4f, -0.7f), Quaternion.Euler(0f, -65f, 0f));

                Vector3 roomPosition = offset.transform.TransformPoint(expected.position);
                Quaternion roomRotation = offset.transform.rotation * expected.rotation;
                var calibration = TrTransform.TRS(roomPosition, roomRotation, 0.1f);
                Pose trackingPose = QuestSketchAnchor.ToTrackingPose(offset.transform, calibration);
                Assert.That(Vector3.Distance(trackingPose.position, expected.position), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(trackingPose.rotation, expected.rotation), Is.LessThan(0.05f));

                Pose restored = QuestSketchAnchor.ToRoomPose(offset.transform, trackingPose);
                Assert.That(Vector3.Distance(restored.position, calibration.translation), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(restored.rotation, calibration.rotation), Is.LessThan(0.05f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(origin);
            }
        }

        [Test]
        public void RoomOriginPreferenceSurvivesSketchChangesAndAnAppRestart()
        {
            string key = QuestSketchAnchor.RoomOriginPreference;
            bool hadPreference = PlayerPrefs.HasKey(key);
            string previous = PlayerPrefs.GetString(key);
            var roomId = Guid.NewGuid();
            var sketchId = Guid.NewGuid();
            try
            {
                PlayerPrefs.SetString(key, "invalid");
                Assert.That(QuestSketchAnchor.ReadRoomOrigin(), Is.Null);
                QuestSketchAnchor.StoreRoomOrigin(roomId);
                QuestSketchAnchor.RestoreAsync(sketchId).GetAwaiter().GetResult();
                Assert.That(QuestSketchAnchor.CurrentId, Is.EqualTo(sketchId));
                Assert.That(QuestSketchAnchor.ReadRoomOrigin(), Is.EqualTo(roomId));
                QuestSketchAnchor.Clear();
                Assert.That(QuestSketchAnchor.CurrentId, Is.Null);
                QuestSketchAnchor.StoreRoomOrigin(Guid.Empty);
                QuestSketchAnchor.Shutdown();
                Assert.That(QuestSketchAnchor.ReadRoomOrigin(), Is.EqualTo(roomId));
            }
            finally
            {
                QuestSketchAnchor.Shutdown();
                if (hadPreference)
                    PlayerPrefs.SetString(key, previous);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void AnUnlocalizedAnchorIsPreservedUntilTheUserRecalibrates()
        {
            var id = Guid.NewGuid();
            try
            {
                Assert.That(QuestSketchAnchor.RestoreAsync(id).IsCompleted, Is.True);
                Assert.That(QuestSketchAnchor.CurrentId, Is.EqualTo(id));
                Assert.That(QuestSketchAnchor.SaveAsync().Result, Is.EqualTo(id));
                Assert.That(QuestSketchAnchor.FinishManualCalibration(poseChanged: false), Is.True);
                Assert.That(QuestSketchAnchor.CurrentId, Is.Null);
            }
            finally
            {
                QuestSketchAnchor.Clear();
            }
        }
    }
}
