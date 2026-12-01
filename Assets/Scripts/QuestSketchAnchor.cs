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
        internal const string RoomOriginPreference = "QuestRoomCalibrationAnchor";
        private const double kTrackingReadyTimeout = 5.0;

        private static Guid? s_Id;
        private static bool s_Localized;
        private static Task<Guid?> s_Saving;
        private static CancellationTokenSource s_SaveCancellation;
        private static CancellationTokenSource s_LocateCancellation;

        private static Guid? s_RoomId;
        private static bool s_RoomLocalized;
        private static TrTransform? s_RoomPoseToSave;
        private static Task<Guid?> s_RoomSaving;
        private static CancellationTokenSource s_RoomSaveCancellation;
        private static CancellationTokenSource s_RoomLocateCancellation;
        private static XRInputSubsystem s_Input;

        private static bool Active => App.Instance != null && App.Config?.QuestBoundaryless == true &&
            Application.platform == RuntimePlatform.Android;

        internal static bool IsLocating => s_Id.HasValue ? s_LocateCancellation != null :
            s_RoomLocateCancellation != null;
        internal static Guid? CurrentId => s_Id ?? (s_RoomLocalized ? s_RoomId : null);

        internal static Guid? ReadRoomOrigin() =>
            Guid.TryParse(PlayerPrefs.GetString(RoomOriginPreference), out var id) && id != Guid.Empty ? id : null;

        internal static void StoreRoomOrigin(Guid id)
        {
            if (id == Guid.Empty)
                return;
            PlayerPrefs.SetString(RoomOriginPreference, id.ToString("D"));
            PlayerPrefs.Save();
        }

        internal static void Initialize()
        {
            if (!Active)
                return;

            s_Input = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRInputSubsystem>();
            if (s_Input != null)
                s_Input.trackingOriginUpdated += OnTrackingOriginUpdated;

            s_RoomId = ReadRoomOrigin();
            LocateRoomOrigin();
        }

        internal static void Shutdown()
        {
            if (s_Input != null)
                s_Input.trackingOriginUpdated -= OnTrackingOriginUpdated;
            s_Input = null;
            ResetSketchAnchor();
            Cancel(ref s_RoomLocateCancellation);
            Cancel(ref s_RoomSaveCancellation);
            s_RoomId = null;
            s_RoomLocalized = false;
            s_RoomPoseToSave = null;
            s_RoomSaving = null;
        }

        internal static void Clear()
        {
            ResetSketchAnchor();
            if (Active)
            {
                SketchControlsScript.m_Instance?.ResetSketchCalibrationAnchor();
                LocateRoomOrigin();
            }
        }

        private static void ResetSketchAnchor()
        {
            s_Id = null;
            s_Localized = false;
            Cancel(ref s_SaveCancellation);
            s_Saving = null;
            Cancel(ref s_LocateCancellation);
        }

        private static void Cancel(ref CancellationTokenSource pending)
        {
            var cancellation = pending;
            pending = null;
            cancellation?.Cancel();
        }

        internal static void StartManualCalibration()
        {
            Cancel(ref s_LocateCancellation);
            Cancel(ref s_RoomLocateCancellation);
            if (s_RoomPoseToSave.HasValue)
                Cancel(ref s_RoomSaveCancellation);
        }

        internal static bool FinishManualCalibration(bool poseChanged)
        {
            bool alreadyAligned = Active
                ? (s_Id.HasValue ? s_Localized && s_RoomId.HasValue : s_RoomLocalized)
                : !s_Id.HasValue || s_Localized;
            if (!poseChanged && alreadyAligned)
            {
                LocateRoomOrigin();
                return false;
            }

            ResetSketchAnchor();
            if (Active)
            {
                Cancel(ref s_RoomLocateCancellation);
                Cancel(ref s_RoomSaveCancellation);
                s_RoomLocalized = false;
                s_RoomPoseToSave = App.Scene.Pose;
                SaveRoomOriginAsync().AsAsyncVoid();
            }
            return true;
        }

        internal static Task<Guid?> SaveAsync(CancellationToken token = default)
        {
            // Preserve a sketch's explicit ID even when it cannot be located in this room.
            if (CurrentId.HasValue || !Active || SketchControlsScript.m_Instance?.IsWorldCalibrationLocked != true)
                return Task.FromResult(CurrentId);

            if (s_RoomPoseToSave.HasValue)
                return SaveRoomOriginAsync();

            if (s_Saving?.IsCompleted == false)
                return s_Saving;

            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, Application.exitCancellationToken);
            s_SaveCancellation = cancellation;
            s_Saving = SaveAtPoseAsync(App.Scene.Pose, roomOrigin: false, cancellation);
            return s_Saving;
        }

        private static Task<Guid?> SaveRoomOriginAsync()
        {
            if (s_RoomSaveCancellation != null)
                return s_RoomSaving;

            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Application.exitCancellationToken);
            s_RoomSaveCancellation = cancellation;
            s_RoomSaving = SaveAtPoseAsync(s_RoomPoseToSave.Value, roomOrigin: true, cancellation);
            return s_RoomSaving;
        }

        private static async Task<Guid?> SaveAtPoseAsync(TrTransform roomPose, bool roomOrigin,
            CancellationTokenSource cancellation)
        {
            bool IsCurrentSave() => (roomOrigin ? s_RoomSaveCancellation : s_SaveCancellation) == cancellation;
            try
            {
                Transform tracking = await WaitForTrackingAsync(cancellation.Token);
                Guid? saved = tracking == null ? null :
                    await QuestSpatialAnchors.SaveAsync(ToTrackingPose(tracking, roomPose), cancellation.Token);
                if (cancellation.IsCancellationRequested || !IsCurrentSave())
                    return null;

                if (saved is Guid id && id != Guid.Empty)
                {
                    if (roomOrigin)
                    {
                        StoreRoomOrigin(id);
                        s_RoomId = id;
                        s_RoomLocalized = true;
                        s_RoomPoseToSave = null;
                        Report("Room origin saved.");
                    }
                    else
                    {
                        s_Id = id;
                        s_Localized = true;
                    }
                    return id;
                }
                ReportSaveFailure(roomOrigin);
            }
            catch (OperationCanceledException)
            {
                // A newer calibration, sketch load or tracking-space change superseded the save.
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[Sketch anchor] Save failed: {error}");
                if (IsCurrentSave())
                    ReportSaveFailure(roomOrigin);
            }
            finally
            {
                if (IsCurrentSave())
                {
                    if (roomOrigin)
                        s_RoomSaveCancellation = null;
                    else
                        s_SaveCancellation = null;
                }
                cancellation.Dispose();
            }
            return null;
        }

        internal static Task RestoreAsync(Guid? anchorId, CancellationToken token = default)
        {
            ResetSketchAnchor();
            s_Id = anchorId == Guid.Empty ? null : anchorId;
            if (!Active)
                return Task.CompletedTask;
            if (s_Id is Guid id)
                return LocateAsync(id, roomOrigin: false, token);
            SketchControlsScript.m_Instance?.ResetSketchCalibrationAnchor();
            LocateRoomOrigin();
            return Task.CompletedTask;
        }

        private static void LocateRoomOrigin()
        {
            if (Active && s_RoomId is Guid id && !s_RoomLocalized &&
                !s_RoomPoseToSave.HasValue && s_RoomLocateCancellation == null)
                LocateAsync(id, roomOrigin: true).AsAsyncVoid();
        }

        private static Task LocateAsync(Guid id, bool roomOrigin, CancellationToken token = default)
        {
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, Application.exitCancellationToken);
            if (roomOrigin)
            {
                Cancel(ref s_RoomLocateCancellation);
                s_RoomLocateCancellation = cancellation;
            }
            else
            {
                Cancel(ref s_LocateCancellation);
                s_LocateCancellation = cancellation;
                s_Localized = false;
            }
            return LocateAndApplyAsync(id, roomOrigin, cancellation);
        }

        private static async Task LocateAndApplyAsync(Guid id, bool roomOrigin, CancellationTokenSource cancellation)
        {
            bool IsCurrentLocate() => (roomOrigin ? s_RoomLocateCancellation : s_LocateCancellation) == cancellation;
            try
            {
                // Let Unity switch reference spaces before resolving tracking-space coordinates.
                await Awaitable.NextFrameAsync(cancellation.Token);
                Transform tracking = await WaitForTrackingAsync(cancellation.Token);
                Pose? pose = tracking == null ? null : await QuestSpatialAnchors.LocateAsync(id, cancellation.Token);
                if (cancellation.IsCancellationRequested || !IsCurrentLocate())
                    return;

                if (pose.HasValue && TryGetTrackingToRoom(out tracking) &&
                    SketchControlsScript.m_Instance is { } controls)
                {
                    var roomPose = ToRoomPose(tracking, pose.Value);
                    if (roomOrigin)
                    {
                        // Localizing the room preference must not move an explicitly anchored sketch.
                        s_RoomLocalized = controls.ApplyRoomCalibrationAnchor(roomPose, applyToSketch: !s_Id.HasValue);
                        if (s_RoomLocalized)
                            return;
                    }
                    else if (controls.ApplySketchCalibrationAnchor(roomPose))
                    {
                        s_Localized = true;
                        return;
                    }
                }
                ReportLocateFailure(roomOrigin);
            }
            catch (OperationCanceledException)
            {
                // A newer load or manual calibration superseded this request.
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[Sketch anchor] Locate failed: {error}");
                if (IsCurrentLocate())
                    ReportLocateFailure(roomOrigin);
            }
            finally
            {
                if (IsCurrentLocate())
                {
                    if (roomOrigin)
                        s_RoomLocateCancellation = null;
                    else
                        s_LocateCancellation = null;
                }
                cancellation.Dispose();
            }
        }

        private static async Task<Transform> WaitForTrackingAsync(CancellationToken token)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + kTrackingReadyTimeout;
            do
            {
                token.ThrowIfCancellationRequested();
                if (QuestSpatialAnchors.IsReadyForAnchorRequest && TryGetTrackingToRoom(out var tracking))
                    return tracking;
                await Awaitable.NextFrameAsync(token);
            } while (Time.realtimeSinceStartupAsDouble < deadline);
            return null;
        }

        private static void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            Cancel(ref s_SaveCancellation);
            s_Saving = null;
            Cancel(ref s_RoomSaveCancellation);
            Cancel(ref s_RoomLocateCancellation);
            s_RoomLocalized = false;
            if (SketchControlsScript.m_Instance is not { GridCalibrationActive: false })
                return;
            LocateRoomOrigin();
            if (s_Id is Guid id)
                LocateAsync(id, roomOrigin: false).AsAsyncVoid();
        }

        private static void ReportSaveFailure(bool roomOrigin) =>
            Report(roomOrigin ? "Room origin could not be saved. Use Calibrate to retry." :
                "Physical anchor could not be saved. Save again to retry.");

        private static void ReportLocateFailure(bool roomOrigin)
        {
            if (!roomOrigin)
                Report("Physical anchor not found. Use Calibrate to align this sketch.");
            else if (!s_Id.HasValue)
                Report("Saved room origin not found. Use Calibrate to align this room.");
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
