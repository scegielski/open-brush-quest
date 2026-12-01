// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace TiltBrush
{
    internal static class QuestSketchAnchor
    {
        private static Guid? s_Id;
        private static bool s_Localized;
        private static Task<Guid?> s_Saving;
        private static CancellationTokenSource s_SaveCancellation;
        private static CancellationTokenSource s_LocateCancellation;
        private static XRInputSubsystem s_Input;

        private static bool Active => App.Instance != null && App.Config?.QuestBoundaryless == true &&
            Application.platform == RuntimePlatform.Android;

        internal static bool IsLocating => s_LocateCancellation != null;
        internal static Guid? CurrentId => s_Id;

        internal static void Initialize()
        {
            if (!Active)
                return;

            s_Input = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRInputSubsystem>();
            if (s_Input != null)
                s_Input.trackingOriginUpdated += OnTrackingOriginUpdated;
        }

        internal static void Shutdown()
        {
            if (s_Input != null)
                s_Input.trackingOriginUpdated -= OnTrackingOriginUpdated;
            s_Input = null;
            ResetAnchor();
        }

        internal static void Clear()
        {
            ResetAnchor();
            if (Active)
                SketchControlsScript.m_Instance?.ResetSketchCalibrationAnchor();
        }

        private static void ResetAnchor()
        {
            s_Id = null;
            s_Localized = false;
            s_SaveCancellation?.Cancel();
            s_SaveCancellation = null;
            s_Saving = null;
            CancelLocate();
        }

        private static void CancelLocate()
        {
            s_LocateCancellation?.Cancel();
            s_LocateCancellation = null;
        }

        internal static void StartManualCalibration() => CancelLocate();

        internal static bool FinishManualCalibration(bool poseChanged)
        {
            // Confirming manual alignment replaces a saved anchor that could not be located here.
            if (!poseChanged && (!s_Id.HasValue || s_Localized))
                return false;

            ResetAnchor();
            return true;
        }

        internal static Task<Guid?> SaveAsync(CancellationToken token = default)
        {
            // Preserve a loaded ID even if the physical location is currently unavailable.
            if (s_Id.HasValue || !Active || !QuestSpatialAnchors.IsAvailable || !TryGetTrackingToRoom(out var tracking) ||
                SketchControlsScript.m_Instance?.IsWorldCalibrationLocked != true)
                return Task.FromResult(s_Id);

            if (s_Saving?.IsCompleted == false)
                return s_Saving;

            var pose = ToTrackingPose(tracking, App.Scene.Pose);
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, Application.exitCancellationToken);
            s_SaveCancellation = cancellation;
            s_Saving = SaveAtPoseAsync(pose, cancellation);
            return s_Saving;
        }

        private static async Task<Guid?> SaveAtPoseAsync(Pose pose, CancellationTokenSource cancellation)
        {
            try
            {
                Guid? saved = await QuestSpatialAnchors.SaveAsync(pose, cancellation.Token);
                if (cancellation.IsCancellationRequested || s_SaveCancellation != cancellation)
                    return null;

                if (saved is Guid id && id != Guid.Empty)
                {
                    s_Id = id;
                    s_Localized = true;
                    return id;
                }
                Report("Physical anchor could not be saved. Save again to retry.");
            }
            catch (OperationCanceledException)
            {
                // The current sketch changed before the anchor finished saving.
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[Sketch anchor] Save failed: {error}");
                if (s_SaveCancellation == cancellation)
                    Report("Physical anchor could not be saved. Save again to retry.");
            }
            finally
            {
                if (s_SaveCancellation == cancellation)
                    s_SaveCancellation = null;
                cancellation.Dispose();
            }
            return null;
        }

        internal static Task RestoreAsync(Guid? anchorId, CancellationToken token = default)
        {
            ResetAnchor();
            s_Id = anchorId == Guid.Empty ? null : anchorId;
            return LocateAsync(token);
        }

        private static Task LocateAsync(CancellationToken token = default)
        {
            if (!Active || !s_Id.HasValue)
                return Task.CompletedTask;
            if (!QuestSpatialAnchors.IsAvailable)
            {
                Report("Physical anchor unavailable. Use Calibrate to align this sketch.");
                return Task.CompletedTask;
            }

            CancelLocate();
            s_Localized = false;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, Application.exitCancellationToken);
            s_LocateCancellation = cancellation;
            return LocateAndApplyAsync(s_Id.Value, cancellation);
        }

        private static async Task LocateAndApplyAsync(Guid id, CancellationTokenSource cancellation)
        {
            try
            {
                // Let Unity switch reference spaces before locating in the new coordinate frame.
                await Awaitable.NextFrameAsync(cancellation.Token);
                Pose? pose = await QuestSpatialAnchors.LocateAsync(id, cancellation.Token);
                if (cancellation.IsCancellationRequested || s_LocateCancellation != cancellation)
                    return;

                if (pose.HasValue && TryGetTrackingToRoom(out var tracking) &&
                    SketchControlsScript.m_Instance is { } controls &&
                    controls.ApplySketchCalibrationAnchor(ToRoomPose(tracking, pose.Value)))
                {
                    s_Localized = true;
                }
                else
                    Report("Physical anchor not found. Use Calibrate to align this sketch.");
            }
            catch (OperationCanceledException)
            {
                // A newer load or manual calibration superseded this request.
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[Sketch anchor] Locate failed: {error}");
                if (s_LocateCancellation == cancellation)
                    Report("Physical anchor not found. Use Calibrate to align this sketch.");
            }
            finally
            {
                if (s_LocateCancellation == cancellation)
                    s_LocateCancellation = null;
                cancellation.Dispose();
            }
        }

        private static void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            s_SaveCancellation?.Cancel();
            if (s_Id.HasValue && SketchControlsScript.m_Instance?.GridCalibrationActive == false)
                LocateAsync().AsAsyncVoid();
        }

        private static bool TryGetTrackingToRoom(out Transform tracking)
        {
            var camera = App.VrSdk?.GetVrCamera();
            var origin = camera != null ? camera.GetComponentInParent<XROrigin>() : null;
            tracking = origin?.CameraFloorOffsetObject?.transform;
            return tracking != null;
        }

        // The XR rig already scales tracking meters into Open Brush room units.
        internal static Pose ToTrackingPose(Transform tracking, TrTransform roomPose) =>
            new(tracking.InverseTransformPoint(roomPose.translation),
                Quaternion.Inverse(tracking.rotation) * roomPose.rotation);

        internal static Pose ToRoomPose(Transform tracking, Pose trackingPose) =>
            new(tracking.TransformPoint(trackingPose.position), tracking.rotation * trackingPose.rotation);

        private static void Report(string message)
        {
            if (InputManager.m_Instance != null)
                OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                    InputManager.ControllerName.Brush, message, alsoConsole: true);
        }
    }
}
