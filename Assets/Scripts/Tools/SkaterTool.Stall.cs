// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        internal const float TailTapSeconds = 0.44f;
        internal const float RockToFakieSeconds = 0.66f;
        internal const float CopingContactPhase = 0.28f;
        private const float kCopingReleasePhase = 0.55f;
        internal const float RockHandoffSeconds = 0.12f;
        private const float kCopingExitSpeed = 1.8f;
        private static readonly Vector3 kPreviewCopingInward = Vector3.back;
        private static readonly Vector3 kPreviewCopingNormal = new Vector3(0f, 0.45f, -0.893f).normalized;
        private float m_StallTime;
        private float m_StallDuration;
        private bool m_StallMadeContact;
        private CopingMove m_StallMove;
        private Vector3 m_StallLip;
        private Vector3 m_StallInward;
        private Vector3 m_StallNormal;
        private Collider m_StallSurface;
        private Vector3 m_StallEntrance;
        private Vector3 m_StallEntranceVelocity;
        private Vector3 m_StallExit;
        private Quaternion m_StallStart;
        private Quaternion m_StallHold;
        private Vector2 m_StallRampPitch;
        private Vector3 m_StallApproachFit;
        private Vector3 m_StallReentryFit;

        private void BeginTransitionCopingStall(Vector3 lip, Vector3 tangent, Vector3 inward, Collider surface,
            Vector3 faceNormal)
        {
            // A coping spline can run in either order. Use the ridden face to pick the bowl side.
            Vector3 across = Vector3.Cross(Vector3.up, tangent).normalized;
            float surfaceSide = Vector3.Dot(faceNormal, across);
            if (Mathf.Abs(surfaceSide) >= 0.15f)
                inward = Mathf.Sign(surfaceSide) * across;

            // Use the visible board to decide which end is leading, even after a near-vertical slowdown.
            Vector3 nose = m_Model != null ? m_Model.forward : RideForward(m_Heading, faceNormal);
            float facingDownhill = Vector3.Dot(nose, DropInForward(inward, faceNormal));
            if (Mathf.Abs(facingDownhill) < 0.12f)
                facingDownhill = Vector3.Dot(nose, inward);
            if (Mathf.Abs(facingDownhill) >= 0.12f)
                m_RidingFakie = facingDownhill > 0f;

            BeginCopingStall(m_RidingFakie ? CopingMove.TailStall : CopingMove.RockToFakie,
                lip, tangent, inward, surface, faceNormal);
        }

        private void BeginCopingStall(CopingMove move, Vector3 lip, Vector3 tangent, Vector3 inward, Collider surface,
            Vector3 entranceNormal = default)
        {
            m_StallMove = move;
            m_StallTime = 0.001f;
            m_StallDuration = ActiveStallClip?.Duration ?? (move == CopingMove.RockToFakie ? RockToFakieSeconds : TailTapSeconds);
            if (UsesRockKeys)
            {
                Vector2 blend = m_RockToFakiePoseClip.RockBlendTiming;
                m_StallDuration += blend.x + blend.y - m_RockToFakiePoseClip.Start;
            }
            m_StallMadeContact = false;
            m_StallLip = lip;
            m_StallInward = inward;
            m_StallSurface = surface;
            m_StallEntrance = m_Body.position;
            m_StallEntranceVelocity = m_Body.linearVelocity;
            m_StallStart = m_Model != null ? m_Model.rotation : Quaternion.LookRotation(m_Heading, m_RideNormal);
            if (move == CopingMove.AxleStall)
            {
                Vector3 along = Vector3.ProjectOnPlane(tangent, Vector3.up).normalized;
                m_StallHold = Quaternion.LookRotation(Vector3.Dot(along, m_Body.linearVelocity) < 0f ? -along : along);
                m_StallNormal = FindDropInNormal(surface, lip, inward);
                m_StallExit = lip + (inward * 0.27f + Vector3.up * 0.09f) * RideMeter;
                Vector3 probe = m_StallExit + Vector3.up * (0.28f * RideMeter);
                if (surface != null && surface.Raycast(new Ray(probe, Vector3.down), out var hit, 0.85f * RideMeter) &&
                    Vector3.Dot(hit.normal, inward) > 0.12f)
                {
                    m_StallExit.y = hit.point.y + WheelRadius / Mathf.Max(0.4f, hit.normal.y);
                    m_StallNormal = hit.normal;
                }
            }
            else
            {
                m_StallHold = CopingHoldRotation(move, inward);
                m_StallExit = FindCopingExitPosition(surface, lip, inward, out m_StallNormal);
            }

            m_StallRampPitch = Vector2.zero;
            m_StallApproachFit = m_StallReentryFit = Vector3.zero;
            if (UsesRockKeys)
            {
                var coping = new Pose(lip, Quaternion.LookRotation(-inward, Vector3.up));
                Quaternion fromWorld = Quaternion.Inverse(coping.rotation);
                if (entranceNormal == Vector3.zero)
                    entranceNormal = m_RideNormal;
                m_StallRampPitch = new Vector2(RockRampPitch(fromWorld * entranceNormal), RockRampPitch(fromWorld * m_StallNormal));
                m_StallApproachFit = FitRockWheels(coping, m_RockToFakiePoseClip.Start, m_StallEntrance, entranceNormal);
                m_StallReentryFit = FitRockWheels(coping, m_RockToFakiePoseClip.Duration, m_StallExit, m_StallNormal);
            }

            m_Body.linearVelocity = Vector3.zero;
            m_Body.isKinematic = true;
            m_PushTime = m_RollingSpeed = 0f;
            m_RampApproachTime = m_KickTurnReady = 0f;
            if (move == CopingMove.AxleStall)
                PlayRideSound(m_TailScrape, 0.56f);
        }

        private bool StallExitsFakie => m_StallMove == CopingMove.RockToFakie;

        private Quaternion StallExitRotation()
        {
            Vector3 downhill = DropInForward(m_StallInward, m_StallNormal);
            return Quaternion.LookRotation(StallExitsFakie ? -downhill : downhill, m_StallNormal);
        }

        private static Quaternion CopingHoldRotation(CopingMove move, Vector3 inward) => move == CopingMove.TailStall
            ? Quaternion.LookRotation(inward) * Quaternion.Euler(-65f, 0f, 0f)
            : Quaternion.LookRotation(-inward) * Quaternion.Euler(-23f, 0f, 0f);

        private static Pose CopingStallPose(CopingMove move, float phase, Vector3 lip, Pose entrance,
            Quaternion hold, Pose reentry, float meter)
        {
            float entry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, CopingContactPhase, phase));
            float exit = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kCopingReleasePhase, 1f, phase));
            var rotation = Quaternion.Slerp(Quaternion.Slerp(entrance.rotation, hold, entry), reentry.rotation, exit);
            Vector3 contact = move switch
            {
                CopingMove.TailStall => DropInBoardCenter(lip, rotation, meter),
                CopingMove.RockToFakie => lip - rotation * (Vector3.up * (kBoardSlideContactHeight * meter)),
                _ => lip + Vector3.up * (0.09f * meter),
            };
            return new Pose(Vector3.Lerp(Vector3.Lerp(entrance.position, contact, entry), reentry.position, exit), rotation);
        }

        internal static Pose PreviewCopingStallPose(CopingMove move, float phase)
        {
            Vector3 inward = kPreviewCopingInward;
            Vector3 normal = kPreviewCopingNormal;
            Vector3 downhill = DropInForward(inward, normal);
            var facing = Quaternion.LookRotation(-downhill, normal);
            var entrance = move == CopingMove.TailStall
                ? PreviewRampRidePose(normal, kPreviewApproachRun, noseUphill: false)
                : new Pose(inward * 0.27f + Vector3.down * 0.30f, facing);
            var reentry = move == CopingMove.TailStall
                ? PreviewRampRidePose(normal, kPreviewReentryRun, noseUphill: false)
                : new Pose(inward * 0.14f + Vector3.down * 0.13f, facing);
            return CopingStallPose(move, phase, Vector3.zero, entrance, CopingHoldRotation(move, inward), reentry, 1f);
        }

        private SkaterPoseClip ActiveStallClip => m_StallMove switch
        {
            CopingMove.RockToFakie => m_RockToFakiePoseClip,
            CopingMove.TailStall => m_TailTapPoseClip,
            _ => null,
        };

        private bool UsesRockKeys => m_StallMove == CopingMove.RockToFakie && m_RockToFakiePoseClip != null;

        private static float RockKeySeconds(float elapsed, float duration, float blendIn) =>
            elapsed >= blendIn + duration ? duration : Mathf.Max(0f, elapsed - blendIn);

        private static float RockExitWeight(float elapsed, float duration, Vector2 blend) =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((elapsed - blend.x - duration) / blend.y));

        private static float RockKeyWeight(float elapsed, float duration, Vector2 blend) =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / blend.x)) *
            (1f - RockExitWeight(elapsed, duration, blend));

        private Vector3 CopingExitVelocity() =>
            DropInForward(m_StallInward, m_StallNormal) * (kCopingExitSpeed * RideMeter);

        private Pose EvaluateRockStallPose(float elapsed)
        {
            var coping = new Pose(m_StallLip, Quaternion.LookRotation(-m_StallInward, Vector3.up));
            return SampleRockHandoff(m_RockToFakiePoseClip, elapsed, coping, RideMeter,
                new Pose(m_StallEntrance, m_StallStart), m_StallEntranceVelocity,
                new Pose(m_StallExit, StallExitRotation()), CopingExitVelocity(), m_StallRampPitch,
                m_StallApproachFit, m_StallReentryFit);
        }

        private static Pose PreviewLiveRock(SkaterPoseClip clip, float seconds)
        {
            float end = clip.Duration - clip.Start + clip.RockBlendTiming.x + clip.RockBlendTiming.y;
            if (seconds <= 0f)
                return PreviewRampRidePose(kPreviewCopingNormal, kPreviewApproachRun - seconds * kPreviewRollSpeed, noseUphill: true);
            if (seconds >= end)
                return PreviewRampRidePose(kPreviewCopingNormal, kPreviewReentryRun + (seconds - end) * kPreviewRollSpeed, noseUphill: true);

            var entry = PreviewRampRidePose(kPreviewCopingNormal, kPreviewApproachRun, noseUphill: true);
            var exit = PreviewRampRidePose(kPreviewCopingNormal, kPreviewReentryRun, noseUphill: true);
            var rampPitch = new Vector2(RockRampPitch(entry.rotation * Vector3.up), RockRampPitch(exit.rotation * Vector3.up));
            var entryMotion = PreviewRockRollMotion(kPreviewApproachRun, -kPreviewRollSpeed);
            var exitMotion = PreviewRockRollMotion(kPreviewReentryRun, kPreviewRollSpeed);
            return SampleRockHandoff(clip, seconds, new Pose(Vector3.zero, Quaternion.identity), 1f,
                entry, entryMotion.Linear, exit, exitMotion.Linear, rampPitch,
                entryAngular: entryMotion.Angular, exitAngular: exitMotion.Angular);
        }

        private static SkaterPoseVelocity PreviewRockRollMotion(float run, float speed)
        {
            const float sample = 0.002f;
            var before = PreviewRampRidePose(kPreviewCopingNormal, run - sample, noseUphill: true);
            var after = PreviewRampRidePose(kPreviewCopingNormal, run + sample, noseUphill: true);
            Quaternion turn = (Quaternion.Inverse(before.rotation) * after.rotation).normalized.Log();
            float rate = speed / (2f * sample);
            return new SkaterPoseVelocity((after.position - before.position) * rate,
                new Vector3(turn.x, turn.y, turn.z) * (2f * rate));
        }

        internal static float RockRampPitch(Vector3 localNormal)
        {
            Vector3 faceNormal = Vector3.ProjectOnPlane(localNormal, Vector3.right);
            if (faceNormal.sqrMagnitude < 0.01f)
                return 0f;
            return Vector3.SignedAngle(kPreviewCopingNormal, faceNormal, Vector3.right);
        }

        private Vector3 FitRockWheels(Pose coping, float time, Vector3 rideCenter, Vector3 normal)
        {
            var clip = m_RockToFakiePoseClip;
            var sample = clip.SampleRockRoot(time);
            var board = clip.SampleSeconds(time, SkaterPoseTarget.Board);
            Quaternion rampFrame = coping.rotation * RockRampRotation(clip, time, m_StallRampPitch);
            Quaternion rootRotation = rampFrame * sample.rotation;
            Quaternion boardRotation = rootRotation * board.Rotation;
            Vector3 boardCenter = coping.position + (rampFrame * sample.position + rootRotation * board.Position) * RideMeter;
            Vector3 rear = boardCenter + boardRotation * (TruckAxlePosition(0) * RideMeter);
            Vector3 front = boardCenter + boardRotation * (TruckAxlePosition(1) * RideMeter);
            float axleClearance = Mathf.Min(Vector3.Dot(rear - rideCenter, normal), Vector3.Dot(front - rideCenter, normal));
            float correction = kBoardWheelRadius * RideMeter - WheelRadius - axleClearance;
            return normal * Mathf.Clamp(correction, -0.18f * RideMeter, 0.18f * RideMeter);
        }

        private static Vector2 RockRampWeights(SkaterPoseClip clip, float time)
        {
            float start = clip.Start;
            float end = clip.Duration;
            if (end - start <= 0.0001f)
                return Vector2.right;

            float contact = clip.RockContactSeconds ?? (start + end) * 0.5f;
            float margin = (end - start) * 0.08f;
            return time < contact
                ? new Vector2(Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(start, Mathf.Max(start, contact - margin), time)), 0f)
                : new Vector2(0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Min(end, contact + margin), end, time)));
        }

        internal static Quaternion RockRampRotation(SkaterPoseClip clip, float time, Vector2 rampPitch) =>
            Quaternion.AngleAxis(Vector2.Dot(RockRampWeights(clip, time), rampPitch), Vector3.right);

        private static Pose SampleRockHandoff(SkaterPoseClip clip, float elapsed, Pose coping, float meter,
            Pose entry, Vector3 entryVelocity, Pose exit, Vector3 exitVelocity, Vector2 rampPitch = default,
            Vector3 approachFit = default, Vector3 reentryFit = default,
            Vector3 entryAngular = default, Vector3 exitAngular = default)
        {
            float start = clip.Start;
            float duration = clip.Duration - start;
            Vector2 timing = clip.RockBlendTiming;
            float sampleTime = start + RockKeySeconds(elapsed, duration, timing.x);
            var sample = clip.SampleRockRoot(sampleTime);
            Vector2 rampWeight = RockRampWeights(clip, sampleTime);
            Quaternion rampFrame = coping.rotation * Quaternion.AngleAxis(Vector2.Dot(rampWeight, rampPitch), Vector3.right);
            Vector3 fit = rampWeight.x * approachFit + rampWeight.y * reentryFit;
            var key = new Pose(coping.position + rampFrame * (sample.position * meter) + fit,
                rampFrame * sample.rotation);
            bool blendingOut = elapsed > timing.x + duration;
            if (elapsed >= timing.x && !blendingOut)
                return key;
            var tangent = clip.RockBoundaryVelocity(blendingOut);
            var keyVelocity = new SkaterPoseVelocity(rampFrame * (tangent.Linear * meter), tangent.Angular);
            var blended = EvaluateRockHandoff(elapsed, duration, key, entry, entryVelocity, exit, exitVelocity,
                timing, keyVelocity, entryAngular, exitAngular);
            float weight = RockKeyWeight(elapsed, duration, timing);
            if (weight <= 0f || (blendingOut ? clip.BlendKeyExtent.y : clip.BlendKeyExtent.x) <= 0f)
                return blended;

            float time = blendingOut ? clip.Duration + (elapsed - timing.x - duration) : start + (elapsed - timing.x);
            var baseline = clip.BlendBasePose(time, null);
            var edited = clip.SampleBlendPose(time, null);
            Vector3 position = blended.position + rampFrame * ((edited.Position - baseline.Position) * (meter * weight));
            Quaternion delta = rampFrame * edited.Rotation * Quaternion.Inverse(baseline.Rotation) *
                Quaternion.Inverse(rampFrame);
            return new Pose(position, Quaternion.Slerp(Quaternion.identity, delta, weight) * blended.rotation);
        }

        internal static Pose EvaluateRockHandoff(float elapsed, float duration, Pose key, Pose entry,
            Vector3 entryVelocity, Pose exit, Vector3 exitVelocity, Vector2 timing, SkaterPoseVelocity keyVelocity = default,
            Vector3 entryAngular = default, Vector3 exitAngular = default)
        {
            if (elapsed <= 0f)
                return new Pose(entry.position + entryVelocity * elapsed, entry.rotation);
            float after = elapsed - timing.x - duration;
            if (after >= timing.y)
                return new Pose(exit.position + exitVelocity * (after - timing.y), exit.rotation);

            static SkaterPoseOffset Offset(Pose pose) => new() { Position = pose.position, Rotation = pose.rotation };

            SkaterPoseOffset sample;
            if (elapsed < timing.x)
                sample = SkaterPoseOffset.Interpolate(Offset(entry), Offset(key), new SkaterPoseVelocity(entryVelocity, entryAngular),
                    keyVelocity, timing.x, elapsed / timing.x);
            else if (after > 0f)
                sample = SkaterPoseOffset.Interpolate(Offset(key), Offset(exit), keyVelocity,
                    new SkaterPoseVelocity(exitVelocity, exitAngular), timing.y, after / timing.y);
            else
                return key;

            return new Pose(sample.Position, sample.Rotation);
        }

        private float StallPhase(float seconds) =>
            ActiveStallClip?.PreviewPhase(seconds) ?? Mathf.Clamp01(seconds / m_StallDuration);

        private float StallProgress => StallPhase(RenderElapsed(m_StallTime));

        private void EvaluateStallPose(float progress, out Vector3 position, out Quaternion rotation)
        {
            var pose = CopingStallPose(m_StallMove, progress, m_StallLip, new Pose(m_StallEntrance, m_StallStart),
                m_StallHold, new Pose(m_StallExit, StallExitRotation()), RideMeter);
            position = pose.position;
            rotation = pose.rotation;
        }

        private Quaternion StallRotation()
        {
            if (UsesRockKeys)
                return EvaluateRockStallPose(RenderElapsed(m_StallTime)).rotation;

            EvaluateStallPose(StallProgress, out _, out var rotation);
            return rotation;
        }

        private void AdvanceCopingStall(float dt)
        {
            m_StallTime += dt;
            float phase = StallPhase(m_StallTime);
            bool reachesContact = UsesRockKeys
                ? m_RockToFakiePoseClip.RockContactSeconds is float contact && m_StallTime >= m_RockToFakiePoseClip.RockBlendTiming.x + contact - m_RockToFakiePoseClip.Start
                : phase >= CopingContactPhase;
            if (!m_StallMadeContact && reachesContact)
            {
                m_StallMadeContact = true;
                if (m_StallMove == CopingMove.TailStall)
                    PlayRideSound(m_TailTap ?? m_TailDrop ?? m_TailScrape, 0.75f);
                else if (m_StallMove == CopingMove.RockToFakie)
                    PlayRideSound(m_TailDrop ?? m_TailScrape, 0.62f);
            }
            if (m_StallTime < m_StallDuration)
            {
                if (UsesRockKeys)
                    m_Body.MovePosition(EvaluateRockStallPose(m_StallTime).position);
                else
                {
                    EvaluateStallPose(phase, out var position, out _);
                    m_Body.MovePosition(position);
                }
                return;
            }

            m_Body.isKinematic = false;
            m_Body.position = m_StallExit;
            m_RidingFakie = StallExitsFakie;
            if (m_StallMove != CopingMove.AxleStall)
                m_FakiePose = m_RidingFakie ? 1f : 0f;
            m_Heading = m_RidingFakie ? -m_StallInward : m_StallInward;
            m_Body.linearVelocity = CopingExitVelocity();
            if (m_StallMove != CopingMove.AxleStall)
                SetDropFace(m_StallSurface, m_StallNormal);
            OrientRiderCollision(StallExitRotation());
            ClearCopingStall();
            m_GrindCooldown = m_AirCooldown = 0.40f;
            if (m_StallMove != CopingMove.RockToFakie)
                m_LandingCrouch = 0.22f;
            PlayRideSound(m_OllieLand, 0.35f);
        }

        private void ClearCopingStall()
        {
            m_StallTime = 0f;
            m_StallSurface = null;
        }
    }
}
