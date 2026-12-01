// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenXR.Extensions;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.NativeTypes;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
#endif

namespace TiltBrush
{
#if UNITY_EDITOR
    [OpenXRFeature(UiName = "Open Brush: Quest Spatial Anchors",
        BuildTargetGroups = new[] { BuildTargetGroup.Android },
        Company = "Open Brush",
        Desc = "Create, save, and locate persistent Quest anchors.",
        OpenxrExtensionStrings = Extensions,
        Version = "1.0.0",
        FeatureId = FeatureId)]
#endif
    public sealed partial class QuestSpatialAnchors : FeatureBase<QuestSpatialAnchors>
    {
        public const string FeatureId = "org.openbrush.openxr.questspatialanchors";
        private const string kSpatialEntity = "XR_FB_spatial_entity";
        private const string kSpatialPersistence = "XR_META_spatial_entity_persistence";
        private const string kSpatialDiscovery = "XR_META_spatial_entity_discovery";
        private const string Extensions = kSpatialEntity + " " + kSpatialPersistence + " " + kSpatialDiscovery;
        private const int kLocatable = 0;
        private const int kStorable = 1;
        private const double kSaveTimeout = 8;
        private const double kLocateTimeout = 10;

        // Native poll and frame callbacks can run on a different thread.
        private static readonly ConcurrentQueue<AnchorEvent> sm_Events = new();
        private static long sm_DisplayTime;
        private static QuestSpatialAnchors sm_Active;

        private readonly Dictionary<(XrStructureType, ulong), Request> m_Pending = new();
        private bool m_Running;
        private int m_SessionGeneration;

        private sealed class Request
        {
            public Guid Id;
            public ulong Space;
            public XrResult Result;
            public bool Complete;
            public bool Abandoned;
        }

        private struct AnchorEvent
        {
            public XrStructureType Type;
            public ulong RequestId;
            public XrResult Result;
            public ulong Space;
            public Guid Id;
        }

        /// True when the native feature is ready for an anchor request.
        internal static bool IsAvailable => sm_Active != null && sm_Active.m_Running;

        internal static bool IsReadyForAnchorRequest => IsAvailable &&
            Interlocked.Read(ref sm_DisplayTime) > 0 && GetCurrentAppSpace() != 0;

        /// Saves a Unity tracking-space pose, expressed in meters, as a local Quest anchor.
        internal static async Task<Guid?> SaveAsync(Pose trackingPose, CancellationToken token = default)
        {
            await Awaitable.MainThreadAsync();
            return IsAvailable ? await sm_Active.SaveAnchor(trackingPose, token) : null;
        }

        /// Returns the physical anchor's pose in Unity's current tracking space, in meters.
        internal static async Task<Pose?> LocateAsync(Guid id, CancellationToken token = default)
        {
            await Awaitable.MainThreadAsync();
            return IsAvailable && id != Guid.Empty ? await sm_Active.LocateAnchor(id, token) : null;
        }

        protected override bool CheckRequiredExtensions() =>
            OpenXRRuntime.IsExtensionEnabled(kSpatialEntity) &&
            OpenXRRuntime.IsExtensionEnabled(kSpatialPersistence) &&
            OpenXRRuntime.IsExtensionEnabled(kSpatialDiscovery);

        protected override bool OnInstanceCreate(ulong instance)
        {
            if (!base.OnInstanceCreate(instance))
                return false;

            sm_Active = this;
            Application.onBeforeRender += ProcessEvents;
            return true;
        }

        protected override void OnSessionBegin(ulong session)
        {
            m_SessionGeneration++;
            Interlocked.Exchange(ref sm_DisplayTime, 0);
            m_Running = true;
        }

        protected override void OnSessionEnd(ulong session)
        {
            m_Running = false;
            Interlocked.Exchange(ref sm_DisplayTime, 0);
        }

        protected override void OnSessionLossPending(ulong session) => OnSessionEnd(session);

        protected override void OnSessionDestroy(ulong session)
        {
            OnSessionEnd(session);
            m_Pending.Clear();
            ClearEvents();
            base.OnSessionDestroy(session);
        }

        protected override void OnInstanceDestroy(ulong instance)
        {
            Application.onBeforeRender -= ProcessEvents;
            sm_Active = null;
            m_Running = false;
            m_Pending.Clear();
            ClearEvents();
            base.OnInstanceDestroy(instance);
        }

        private static void ClearEvents()
        {
            while (sm_Events.TryDequeue(out _))
            {
            }
        }

        private bool CanWait(int generation, double deadline, CancellationToken token) =>
            m_Running && generation == m_SessionGeneration &&
            !token.IsCancellationRequested && Time.realtimeSinceStartupAsDouble < deadline;

        private async Task<Guid?> SaveAnchor(Pose pose, CancellationToken token)
        {
            int generation = m_SessionGeneration;
            var session = XrSession;
            double deadline = Time.realtimeSinceStartupAsDouble + kSaveTimeout;
            ulong baseSpace = GetCurrentAppSpace();
            long time = Interlocked.Read(ref sm_DisplayTime);
            if (!CanWait(generation, deadline, token) || baseSpace == 0 || time <= 0)
                return null;

            XrResult result = CreateSpace(session, baseSpace, time, pose, out ulong requestId);
            if (result != XrResult.Success)
                return Failed<Guid>("create", result);
            Request created = await WaitForRequest(XrStructureType.EventDataSpatialAnchorCreateCompleteFB,
                requestId, Guid.Empty, session, generation, deadline, token);
            if (created == null)
                return null;

            try
            {
                if (created.Result != XrResult.Success || created.Space == 0 || created.Id == Guid.Empty)
                    return Failed<Guid>("create result", created.Result);

                // The input pose was captured against this app space. A switch to an
                // incompatible space is resolved by the caller on the next save.
                if (GetCurrentAppSpace() != baseSpace ||
                    !await EnableComponent(created.Space, kStorable, generation, deadline, token) ||
                    GetCurrentAppSpace() != baseSpace)
                    return null;

                result = SaveSpace(session, created.Space, out requestId);
                if (result != XrResult.Success)
                    return Failed<Guid>("save", result);
                var saved = await WaitForRequest(XrStructureType.EventDataSpacesSaveResultMeta,
                    requestId, created.Id, session, generation, deadline, token);
                return saved == null ? null : saved.Result == XrResult.Success ? created.Id
                    : Failed<Guid>("save result", saved.Result);
            }
            finally
            {
                ReleaseSpace(session, created.Space);
            }
        }

        private async Task<Pose?> LocateAnchor(Guid id, CancellationToken token)
        {
            int generation = m_SessionGeneration;
            var session = XrSession;
            double deadline = Time.realtimeSinceStartupAsDouble + kLocateTimeout;
            if (!CanWait(generation, deadline, token))
                return null;

            while (CanWait(generation, deadline, token))
            {
                XrResult result = DiscoverSpace(session, id, out ulong requestId);
                if (result != XrResult.Success)
                    return Failed<Pose>("discover", result);
                Request discovered = await WaitForRequest(XrStructureType.EventDataSpaceDiscoveryCompleteMeta,
                    requestId, id, session, generation, deadline, token);
                if (discovered == null)
                    return null;

                try
                {
                    if (discovered.Result != XrResult.Success)
                        return Failed<Pose>("discover result", discovered.Result);
                    if (discovered.Space != 0)
                        return await LocateDiscoveredSpace(discovered.Space, generation, deadline, token);
                }
                finally
                {
                    ReleaseSpace(session, discovered.Space);
                }

                // Quest may need a moment to recognize the room before discovery returns its anchor.
                try { await Task.Delay(500, token); }
                catch (OperationCanceledException) { return null; }
            }
            return null;
        }

        private async Task<Pose?> LocateDiscoveredSpace(ulong space, int generation, double deadline,
            CancellationToken token)
        {
            if (!await EnableComponent(space, kLocatable, generation, deadline, token))
                return null;
            while (CanWait(generation, deadline, token))
            {
                if (TryLocateSpace(space, GetCurrentAppSpace(), Interlocked.Read(ref sm_DisplayTime), out var pose))
                    return pose;
                await Awaitable.NextFrameAsync();
            }
            return null;
        }

        private async Task<bool> EnableComponent(ulong space, int component, int generation, double deadline,
            CancellationToken token)
        {
            while (CanWait(generation, deadline, token))
            {
                XrResult result = GetComponentStatus(space, component, out bool enabled, out bool changing);
                if (result != XrResult.Success)
                {
                    Failed<bool>("read component status", result);
                    return false;
                }
                if (enabled && !changing)
                    return true;
                if (!changing)
                {
                    result = SetComponentEnabled(space, component, deadline - Time.realtimeSinceStartupAsDouble);
                    if (result != XrResult.Success && result != XrResult.SpaceComponentStatusAlreadySetFB &&
                        result != XrResult.SpaceComponentStatusPendingFB)
                    {
                        Failed<bool>("enable component", result);
                        return false;
                    }
                }
                await Awaitable.NextFrameAsync();
            }
            return false;
        }

        private async Task<Request> WaitForRequest(XrStructureType completion, ulong requestId, Guid id, ulong session,
            int generation, double deadline, CancellationToken token)
        {
            var request = new Request { Id = id };
            m_Pending.Add((completion, requestId), request);
            while (!request.Complete && CanWait(generation, deadline, token))
            {
                ProcessEvents();
                if (!request.Complete)
                    await Awaitable.NextFrameAsync();
            }
            if (request.Complete && CanWait(generation, deadline, token))
                return request;

            // The runtime can finish after the caller gives up. Keep the request registered
            // until that event arrives so a newly created native space is released.
            request.Abandoned = true;
            ReleaseSpace(session, request.Space);
            request.Space = 0;
            return null;
        }

        private void ProcessEvents()
        {
            while (sm_Events.TryDequeue(out var data))
            {
                if (data.Type == XrStructureType.EventDataSpaceDiscoveryResultsAvailableMeta)
                {
                    if (m_Pending.TryGetValue((XrStructureType.EventDataSpaceDiscoveryCompleteMeta, data.RequestId),
                        out Request discovery))
                        ReceiveDiscoveryResults(discovery, data.RequestId);
                    continue;
                }

                if (!m_Pending.Remove((data.Type, data.RequestId), out Request request))
                    continue;

                if (data.Type == XrStructureType.EventDataSpatialAnchorCreateCompleteFB)
                {
                    if (request.Abandoned)
                        ReleaseSpace(XrSession, data.Space);
                    else
                    {
                        request.Space = data.Space;
                        request.Id = data.Id;
                    }
                }
                request.Result = data.Result;
                request.Complete = true;
            }
        }

        private static T? Failed<T>(string operation, XrResult result) where T : struct
        {
            Debug.LogWarning($"[Spatial anchor] Quest {operation} failed ({result})");
            return null;
        }
    }
}
