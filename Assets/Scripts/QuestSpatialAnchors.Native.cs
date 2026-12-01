// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Runtime.InteropServices;
using System.Threading;
using AOT;
using OpenXR.Extensions;
using UnityEngine;
using UnityEngine.XR.OpenXR.NativeTypes;

namespace TiltBrush
{
    public sealed partial class QuestSpatialAnchors
    {
        // ABI types mirror the Khronos OpenXR headers. Session and space handles are
        // pointer-sized on the Android arm64 target.
        [StructLayout(LayoutKind.Sequential)]
        internal unsafe struct AnchorUuid
        {
            private fixed byte m_Bytes[16];

            internal AnchorUuid(Guid id)
            {
                fixed (byte* bytes = m_Bytes)
                {
                    var span = new Span<byte>(bytes, 16);
                    id.TryWriteBytes(span);
                    SwapGuidByteOrder(span);
                }
            }

            internal Guid ToGuid()
            {
                Span<byte> span = stackalloc byte[16];
                fixed (byte* bytes = m_Bytes)
                    new ReadOnlySpan<byte>(bytes, 16).CopyTo(span);
                SwapGuidByteOrder(span);
                return new Guid(span);
            }

            private static void SwapGuidByteOrder(Span<byte> span)
            {
                // Native UUIDs use RFC 4122 byte order. Guid.TryWriteBytes uses a
                // little-endian representation for the first three fields.
                span.Slice(0, 4).Reverse();
                span.Slice(4, 2).Reverse();
                span.Slice(6, 2).Reverse();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnchorCreateInfo
        {
            public XrStructureType Type;
            public IntPtr Next;
            public ulong Space;
            public XrPosef Pose;
            public long Time;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnchorCreatedEvent
        {
            public XrStructureType Type;
            public IntPtr Next;
            public ulong RequestId;
            public XrResult Result;
            public ulong Space;
            public AnchorUuid Uuid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RequestCompleteEvent
        {
            public XrStructureType Type;
            public IntPtr Next;
            public ulong RequestId;
            public XrResult Result;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RequestEvent
        {
            public XrStructureType Type;
            public IntPtr Next;
            public ulong RequestId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ComponentStatus
        {
            public XrStructureType Type;
            public IntPtr Next;
            public uint Enabled;
            public uint ChangePending;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ComponentStatusSetInfo
        {
            public XrStructureType Type;
            public IntPtr Next;
            public int Component;
            public uint Enabled;
            public long Timeout;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct SpacesSaveInfo
        {
            public XrStructureType Type;
            public IntPtr Next;
            public uint Count;
            public ulong* Spaces;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct DiscoveryInfo
        {
            public XrStructureType Type;
            public IntPtr Next;
            public uint Count;
            public UuidFilter** Filters;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct UuidFilter
        {
            public XrStructureType Type;
            public IntPtr Next;
            public uint Count;
            public AnchorUuid* Uuids;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DiscoveryResult
        {
            public ulong Space;
            public AnchorUuid Uuid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct DiscoveryResults
        {
            public XrStructureType Type;
            public IntPtr Next;
            public uint Capacity;
            public uint Count;
            public DiscoveryResult* Results;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpaceLocation
        {
            public XrStructureType Type;
            public IntPtr Next;
            public XrSpaceLocationFlags Flags;
            public XrPosef Pose;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult CreateAnchorDelegate(ulong session, in AnchorCreateInfo info, out ulong request);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult GetComponentStatusDelegate(ulong space, int component, ref ComponentStatus status);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult SetComponentStatusDelegate(ulong space, in ComponentStatusSetInfo info, out ulong request);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult SaveSpacesDelegate(ulong session, in SpacesSaveInfo info, out ulong request);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult DiscoverSpacesDelegate(ulong session, in DiscoveryInfo info, out ulong request);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult RetrieveResultsDelegate(ulong session, ulong request, ref DiscoveryResults results);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult LocateSpaceDelegate(ulong space, ulong baseSpace, long time, ref SpaceLocation location);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate XrResult DestroySpaceDelegate(ulong space);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate XrResult PollEventDelegate(ulong instance, XrEventDataBuffer* data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate XrResult WaitFrameDelegate(ulong session, XrFrameWaitInfo* info, XrFrameState* state);

        private static CreateAnchorDelegate sm_CreateAnchor;
        private static GetComponentStatusDelegate sm_GetComponentStatus;
        private static SetComponentStatusDelegate sm_SetComponentStatus;
        private static SaveSpacesDelegate sm_SaveSpaces;
        private static DiscoverSpacesDelegate sm_DiscoverSpaces;
        private static RetrieveResultsDelegate sm_RetrieveResults;
        private static LocateSpaceDelegate sm_LocateSpace;
        private static DestroySpaceDelegate sm_DestroySpace;
        private static PollEventDelegate sm_PollEvent;
        private static WaitFrameDelegate sm_WaitFrame;
        private static readonly unsafe PollEventDelegate sm_PollEventHook = OnPollEvent;
        private static readonly unsafe WaitFrameDelegate sm_WaitFrameHook = OnWaitFrame;

        protected override IntPtr HookGetInstanceProcAddr(IntPtr proc)
        {
            OnGetInstanceProcAddr -= Intercept;
            OnGetInstanceProcAddr += Intercept;
            return base.HookGetInstanceProcAddr(proc);
        }

        private static XrResult Intercept(ulong instance, string name, ref IntPtr function)
        {
            if (function != IntPtr.Zero)
            {
                InterceptFunction("xrPollEvent", sm_PollEventHook, ref sm_PollEvent, name, ref function);
                InterceptFunction("xrWaitFrame", sm_WaitFrameHook, ref sm_WaitFrame, name, ref function);
            }
            return XrResult.Success;
        }

        protected override bool HookFunctions()
        {
            try
            {
                HookFunction("xrCreateSpatialAnchorFB", ref sm_CreateAnchor);
                HookFunction("xrGetSpaceComponentStatusFB", ref sm_GetComponentStatus);
                HookFunction("xrSetSpaceComponentStatusFB", ref sm_SetComponentStatus);
                HookFunction("xrSaveSpacesMETA", ref sm_SaveSpaces);
                HookFunction("xrDiscoverSpacesMETA", ref sm_DiscoverSpaces);
                HookFunction("xrRetrieveSpaceDiscoveryResultsMETA", ref sm_RetrieveResults);
                HookFunction("xrLocateSpace", ref sm_LocateSpace);
                HookFunction("xrDestroySpace", ref sm_DestroySpace);
                return true;
            }
            catch (GetInstanceProcAddrException e)
            {
                Debug.LogWarning($"[Spatial anchor] {e.Message}");
                return false;
            }
        }

        protected override void UnhookFunctions()
        {
            sm_CreateAnchor = null;
            sm_GetComponentStatus = null;
            sm_SetComponentStatus = null;
            sm_SaveSpaces = null;
            sm_DiscoverSpaces = null;
            sm_RetrieveResults = null;
            sm_LocateSpace = null;
            sm_DestroySpace = null;
            sm_PollEvent = null;
            sm_WaitFrame = null;
            Interlocked.Exchange(ref sm_DisplayTime, 0);
        }

        [MonoPInvokeCallback(typeof(PollEventDelegate))]
        private static unsafe XrResult OnPollEvent(ulong instance, XrEventDataBuffer* data)
        {
            XrResult result = sm_PollEvent(instance, data);
            if (result != XrResult.Success || data == null || ReferenceEquals(sm_Active, null))
                return result;

            switch (data->type)
            {
                case XrStructureType.EventDataSpatialAnchorCreateCompleteFB:
                    var created = (AnchorCreatedEvent*)data;
                    sm_Events.Enqueue(new AnchorEvent
                    {
                        Type = data->type,
                        RequestId = created->RequestId,
                        Result = created->Result,
                        Space = created->Result == XrResult.Success ? created->Space : 0,
                        Id = created->Result == XrResult.Success ? created->Uuid.ToGuid() : Guid.Empty
                    });
                    break;
                case XrStructureType.EventDataSpaceDiscoveryResultsAvailableMeta:
                    var available = (RequestEvent*)data;
                    sm_Events.Enqueue(new AnchorEvent { Type = data->type, RequestId = available->RequestId });
                    break;
                case XrStructureType.EventDataSpaceDiscoveryCompleteMeta:
                case XrStructureType.EventDataSpacesSaveResultMeta:
                    var completed = (RequestCompleteEvent*)data;
                    sm_Events.Enqueue(new AnchorEvent
                        { Type = data->type, RequestId = completed->RequestId, Result = completed->Result });
                    break;
            }
            return result;
        }

        [MonoPInvokeCallback(typeof(WaitFrameDelegate))]
        private static unsafe XrResult OnWaitFrame(ulong session, XrFrameWaitInfo* info, XrFrameState* state)
        {
            XrResult result = sm_WaitFrame(session, info, state);
            if (result == XrResult.Success && state != null)
                Interlocked.Exchange(ref sm_DisplayTime, state->predictedDisplayTime.value);
            return result;
        }

        private static XrResult CreateSpace(ulong session, ulong baseSpace, long time, Pose pose, out ulong request)
        {
            var info = new AnchorCreateInfo
            {
                Type = XrStructureType.SpatialAnchorCreateInfoFB,
                Space = baseSpace,
                Pose = new XrPosef(pose),
                Time = time
            };
            return sm_CreateAnchor(session, in info, out request);
        }

        private static XrResult GetComponentStatus(ulong space, int component, out bool enabled, out bool changing)
        {
            var status = new ComponentStatus { Type = XrStructureType.SpaceComponentStatusFB };
            XrResult result = sm_GetComponentStatus(space, component, ref status);
            enabled = status.Enabled != 0;
            changing = status.ChangePending != 0;
            return result;
        }

        private static XrResult SetComponentEnabled(ulong space, int component, double seconds)
        {
            var info = new ComponentStatusSetInfo
            {
                Type = XrStructureType.SpaceComponentStatusSetInfoFB,
                Component = component,
                Enabled = 1,
                Timeout = Math.Max(0, (long)(seconds * 1_000_000_000))
            };
            return sm_SetComponentStatus(space, in info, out _);
        }

        private static unsafe XrResult SaveSpace(ulong session, ulong space, out ulong request)
        {
            var info = new SpacesSaveInfo
                { Type = XrStructureType.SpacesSaveInfoMeta, Count = 1, Spaces = &space };
            return sm_SaveSpaces(session, in info, out request);
        }

        private static unsafe XrResult DiscoverSpace(ulong session, Guid id, out ulong request)
        {
            var uuid = new AnchorUuid(id);
            var filter = new UuidFilter
                { Type = XrStructureType.SpaceFilterUUIDMeta, Count = 1, Uuids = &uuid };
            UuidFilter* filterPointer = &filter;
            var info = new DiscoveryInfo
                { Type = XrStructureType.SpaceDiscoveryInfoMeta, Count = 1, Filters = &filterPointer };
            return sm_DiscoverSpaces(session, in info, out request);
        }

        private static unsafe void ReceiveDiscoveryResults(Request request, ulong requestId)
        {
            var results = new DiscoveryResults { Type = XrStructureType.SpaceDiscoveryResultsMeta };
            XrResult result = sm_RetrieveResults(XrSession, requestId, ref results);
            if (result != XrResult.Success || results.Count == 0)
                return;

            // A single UUID filter returns at most one entity per discovery result batch.
            if (results.Count > 1)
            {
                Debug.LogWarning("[Spatial anchor] Quest returned unexpected UUID discovery results");
                return;
            }
            DiscoveryResult discovered = default;
            results.Capacity = 1;
            results.Results = &discovered;
            result = sm_RetrieveResults(XrSession, requestId, ref results);
            if (result != XrResult.Success || results.Count == 0 || discovered.Space == 0)
                return;
            if (!request.Abandoned && request.Space == 0 && discovered.Uuid.ToGuid() == request.Id)
                request.Space = discovered.Space;
            else if (request.Space != discovered.Space)
                ReleaseSpace(XrSession, discovered.Space);
        }

        private static bool TryLocateSpace(ulong space, ulong baseSpace, long time, out Pose pose)
        {
            pose = default;
            if (baseSpace == 0 || time <= 0)
                return false;
            var location = new SpaceLocation { Type = XrStructureType.SpaceLocation };
            const XrSpaceLocationFlags required = XrSpaceLocationFlags.OrientationValid |
                XrSpaceLocationFlags.PositionValid | XrSpaceLocationFlags.OrientationTracked |
                XrSpaceLocationFlags.PositionTracked;
            if (sm_LocateSpace(space, baseSpace, time, ref location) != XrResult.Success ||
                (location.Flags & required) != required)
                return false;

            // The XrPosef constructor applies this same reflection in the opposite direction.
            pose = location.Pose.ToSessionSpacePose();
            pose.position.z = -pose.position.z;
            pose.rotation.x = -pose.rotation.x;
            pose.rotation.y = -pose.rotation.y;
            return true;
        }

        private static void ReleaseSpace(ulong session, ulong space)
        {
            if (space != 0 && session != 0 && XrSession == session)
                sm_DestroySpace?.Invoke(space);
        }
    }
}
