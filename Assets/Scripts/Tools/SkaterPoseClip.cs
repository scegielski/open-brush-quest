// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using UnityEngine;

namespace TiltBrush
{
    internal enum SkaterAnimation { Ollie, Push, Idle, BacksideAir, RockToFakie, TailTap }
    internal enum SkaterPoseTarget
    {
        FrontHand, BackHand, FrontFoot, BackFoot, Head, Torso, Pelvis, Board, FrontElbow, BackElbow,
        FrontKnee, BackKnee, Count
    }

    [Serializable]
    internal struct SkaterPoseOffset
    {
        public Vector3 Position;
        public Quaternion Rotation;

        internal static SkaterPoseOffset Identity => new() { Rotation = Quaternion.identity };

        internal static SkaterPoseOffset Blend(SkaterPoseOffset from, SkaterPoseOffset to, float t) => new()
        {
            Position = Vector3.Lerp(from.Position, to.Position, t),
            Rotation = Quaternion.Slerp(from.Rotation, to.Rotation, t),
        };

        internal static SkaterPoseOffset Interpolate(SkaterPoseOffset from, SkaterPoseOffset to,
            SkaterPoseVelocity start, SkaterPoseVelocity end, float seconds, float t)
        {
            float oneMinusT = 1f - t;
            float weight = t * t * (3f - 2f * t);
            Vector3 position = Vector3.LerpUnclamped(from.Position, to.Position, weight) +
                seconds * (start.Linear * (t * oneMinusT * oneMinusT) - end.Linear * (t * t * oneMinusT));

            if (start.Angular == Vector3.zero && end.Angular == Vector3.zero)
                return new SkaterPoseOffset { Position = position, Rotation = Quaternion.Slerp(from.Rotation, to.Rotation, weight) };

            // Spherical Bézier handles give both adjacent spans the same angular velocity at a key.
            Quaternion first = from.Rotation * RotationFromVector(start.Angular * (seconds / 3f));
            Quaternion second = to.Rotation * RotationFromVector(end.Angular * (-seconds / 3f));
            Quaternion a = Quaternion.Slerp(from.Rotation, first, t);
            Quaternion b = Quaternion.Slerp(first, second, t);
            Quaternion c = Quaternion.Slerp(second, to.Rotation, t);
            return new SkaterPoseOffset
            {
                Position = position,
                Rotation = Quaternion.Slerp(Quaternion.Slerp(a, b, t), Quaternion.Slerp(b, c, t), t),
            };
        }

        internal SkaterPoseOffset Extend(SkaterPoseVelocity velocity, float seconds) => new()
        {
            Position = Position + velocity.Linear * seconds,
            Rotation = Rotation * RotationFromVector(velocity.Angular * seconds),
        };

        private static Quaternion RotationFromVector(Vector3 radians) =>
            Quaternion.AngleAxis(radians.magnitude * Mathf.Rad2Deg, radians);

        internal SkaterPoseOffset RideSwitch() => new()
        {
            Position = new Vector3(Position.x, Position.y, -Position.z),
            Rotation = new Quaternion(-Rotation.x, -Rotation.y, Rotation.z, Rotation.w),
        };
    }

    internal readonly struct SkaterPoseVelocity
    {
        public readonly Vector3 Linear;
        public readonly Vector3 Angular;

        public SkaterPoseVelocity(Vector3 linear, Vector3 angular = default)
        {
            Linear = linear;
            Angular = angular;
        }

        public static SkaterPoseVelocity operator *(SkaterPoseVelocity velocity, float scale) =>
            new(velocity.Linear * scale, velocity.Angular * scale);
    }

    [Serializable]
    internal sealed class SkaterPoseClip
    {
        internal static readonly float[] OllieTimes = { -0.24f, -0.08f, 0.10f, 0.29f, 0.49f, 0.79f, 1f, 1.09f, 1.25f };
        private static readonly string[] kOllieNames =
            { "Ready", "Crouch", "Pop", "Foot slide", "Tuck", "Level out", "Touchdown", "Absorb", "Recover" };
        private static readonly float[] kPushTimes = { 0f, 0.13f, 0.30f, 0.40f, 0.56f, 0.68f, 0.85f, 1f };
        private static readonly string[] kPushNames =
            { "Ready", "Lift", "Reach", "Plant", "Drive", "Toe off", "Return", "Recover" };
        private static readonly float[] kIdleTimes = { 0f, 0.25f, 0.50f, 0.75f };
        private static readonly string[] kIdleNames = { "Stance", "Weight shift", "Settle", "Return" };

        private static readonly float[] kBacksideAirTimes = { 0f, 0.16f, 0.32f, 0.51f, 0.68f, 0.82f, 1f };
        private static readonly string[] kBacksideAirNames =
            { "Takeoff", "Coping tap", "Grab", "Apex", "Release", "Reentry", "Touchdown" };

        private static readonly float[] kCopingStallTimes = { 0f, 0.13f, SkaterTool.CopingContactPhase, 0.42f, 0.55f, 0.78f, 1f };
        private static readonly string[] kRockToFakieNames =
            { "Approach", "Rock", "Deck contact", "Hold", "Lift off", "Roll back", "Fakie reentry" };
        private static readonly string[] kTailTapNames =
            { "Approach", "Raise nose", "Tail contact", "Hold", "Release", "Roll down", "Regular reentry" };

        internal static string Name(SkaterAnimation animation) => animation switch
        {
            SkaterAnimation.BacksideAir => "Backside Air",
            SkaterAnimation.RockToFakie => "Rock to Fakie",
            SkaterAnimation.TailTap => "Tail Tap",
            _ => animation.ToString(),
        };

        internal static float[] Times(SkaterAnimation animation) => animation switch
        {
            SkaterAnimation.Push => kPushTimes,
            SkaterAnimation.Idle => kIdleTimes,
            SkaterAnimation.BacksideAir => kBacksideAirTimes,
            SkaterAnimation.RockToFakie or SkaterAnimation.TailTap => kCopingStallTimes,
            _ => OllieTimes,
        };

        internal static string KeyName(SkaterAnimation animation, int frame) => animation switch
        {
            SkaterAnimation.Push => kPushNames[frame],
            SkaterAnimation.Idle => kIdleNames[frame],
            SkaterAnimation.BacksideAir => kBacksideAirNames[frame],
            SkaterAnimation.RockToFakie => kRockToFakieNames[frame],
            SkaterAnimation.TailTap => kTailTapNames[frame],
            _ => kOllieNames[frame],
        };

        private static float EndPhase(SkaterAnimation animation) =>
            animation == SkaterAnimation.Idle ? 1f : Times(animation)[^1];

        internal static float PreviewDuration(SkaterAnimation animation) => animation switch
        {
            SkaterAnimation.Push => 0.95f,
            SkaterAnimation.Idle => SkaterTool.IdleCycleSeconds,
            SkaterAnimation.BacksideAir => 1.25f,
            SkaterAnimation.RockToFakie => SkaterTool.RockToFakieSeconds,
            SkaterAnimation.TailTap => SkaterTool.TailTapSeconds,
            _ => 1.35f,
        };

        private const float kKeySpacing = 0.01f;
        internal const float KeyNudge = 0.05f;
        private const float kMinimumDuration = 0.10f;
        private const int kDefaultRockBlendSteps = 6;
        private const int kMaxRockBlendSteps = 50;
        private const float kRockBlendStep = 0.02f;
        private const float kAppendKeySpacing = 0.10f;
        private const int TargetCount = (int)SkaterPoseTarget.Count;
        private const int OriginalOllieTargetCount = (int)SkaterPoseTarget.FrontElbow;
        private const int PreKneeTargetCount = (int)SkaterPoseTarget.FrontKnee;

        [Serializable]
        private struct KeyTiming
        {
            // Blend keys store seconds relative to the adjoining edge of the main clip.
            public float Seconds;
            public int BlendSide;
            public float Phase;
            public int Label;
            public Vector3 RockPosition;
            public Quaternion RockRotation;
        }

        [SerializeField] private SkaterPoseOffset[] m_Offsets;
        [SerializeField] private KeyTiming[] m_Keys;
        [SerializeField] private bool m_HasRockRootKeys;
        [SerializeField] private Vector2Int m_RockBlendSteps;
        [NonSerialized] private SkaterAnimation m_Animation;

        internal SkaterPoseClip(SkaterAnimation animation = SkaterAnimation.Ollie)
        {
            m_Animation = animation;
            m_Keys = DefaultKeys(animation);
            BakeRockRootKeys();
            m_Offsets = new SkaterPoseOffset[KeyCount * TargetCount];
            Array.Fill(m_Offsets, SkaterPoseOffset.Identity);
        }

        internal SkaterPoseClip Clone()
        {
            var copy = (SkaterPoseClip)MemberwiseClone();
            copy.m_Keys = (KeyTiming[])m_Keys.Clone();
            copy.m_Offsets = (SkaterPoseOffset[])m_Offsets.Clone();
            return copy;
        }

        internal SkaterPoseOffset[] CopyKeyPose(int frame)
        {
            var offsets = new SkaterPoseOffset[TargetCount];
            Array.Copy(m_Offsets, frame * TargetCount, offsets, 0, TargetCount);
            return offsets;
        }

        internal bool PasteKeyPose(int frame, SkaterPoseOffset[] offsets)
        {
            int start = frame * TargetCount;
            for (int i = 0; i < TargetCount; i++)
            {
                if (m_Offsets[start + i].Position == offsets[i].Position &&
                    m_Offsets[start + i].Rotation == offsets[i].Rotation)
                    continue;
                Array.Copy(offsets, 0, m_Offsets, start, TargetCount);
                return true;
            }
            return false;
        }

        private static KeyTiming[] DefaultKeys(SkaterAnimation animation)
        {
            float[] phases = Times(animation);
            float duration = PreviewDuration(animation);
            var keys = new KeyTiming[phases.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] = new KeyTiming
                {
                    Seconds = duration * Mathf.InverseLerp(phases[0], EndPhase(animation), phases[i]),
                    Phase = phases[i],
                    Label = i,
                };
            }
            return keys;
        }

        private void BakeRockRootKeys()
        {
            if (m_Animation != SkaterAnimation.RockToFakie || m_HasRockRootKeys)
                return;

            foreach (ref var key in m_Keys.AsSpan())
            {
                var pose = SkaterTool.PreviewCopingStallPose(SkaterTool.CopingMove.RockToFakie, key.Phase);
                key.RockPosition = pose.position;
                key.RockRotation = pose.rotation;
            }
            m_HasRockRootKeys = true;
        }

        internal Pose SampleRockRoot(float seconds)
        {
            var sample = RockRootOffset(seconds);
            return new Pose(sample.Position, sample.Rotation);
        }

        private SkaterPoseOffset RockRootOffset(float seconds)
        {
            var (from, to, fraction) = SpanAt(seconds);
            return SampleRockSpan(from, to, fraction, null);
        }

        internal SkaterPoseOffset BlendBasePose(float time, SkaterPoseTarget? target)
        {
            bool before = time < Start;
            float edge = before ? Start : Duration;
            var pose = target.HasValue ? SampleSeconds(edge, target.Value) : RockRootOffset(edge);
            return m_Animation == SkaterAnimation.RockToFakie
                ? pose.Extend(RockBoundaryVelocity(!before, target), time - edge) : pose;
        }

        internal SkaterPoseOffset ApplyBlendCorrection(SkaterPoseOffset pose, float time, SkaterPoseTarget target)
        {
            if (IsCoreTime(time) || (time < Start ? BlendKeyExtent.x : BlendKeyExtent.y) <= 0f)
                return pose;

            var baseline = BlendBasePose(time, target);
            var edited = SampleBlendPose(time, target);
            pose.Position += edited.Position - baseline.Position;
            pose.Rotation = edited.Rotation * Quaternion.Inverse(baseline.Rotation) * pose.Rotation;
            return pose;
        }

        internal SkaterPoseOffset SampleBlendPose(float time, SkaterPoseTarget? target)
        {
            var pose = BlendBasePose(time, target);
            bool before = time < Start;
            int first = before ? 0 : LastCoreKey + 1;
            int end = before ? FirstCoreKey : KeyCount;
            if (first == end)
                return pose;

            int next = first;
            while (next < end && KeySeconds(next) < time)
                ++next;

            // Interpolate corrections over the existing handoff so adding an unedited key preserves the motion.
            SkaterPoseOffset Correction(int frame, float seconds)
            {
                if (frame < first || frame >= end)
                    return SkaterPoseOffset.Identity;

                var baseline = BlendBasePose(seconds, target);
                var edit = RockPose(frame, target);
                return new SkaterPoseOffset
                {
                    Position = edit.Position - baseline.Position,
                    Rotation = edit.Rotation * Quaternion.Inverse(baseline.Rotation),
                };
            }

            float previousTime = next > first ? KeySeconds(next - 1) : before ? Start - BlendTiming.x : Duration;
            float nextTime = next < end ? KeySeconds(next) : before ? Start : Duration + BlendTiming.y;
            float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(previousTime, nextTime, time));
            var correction = SkaterPoseOffset.Blend(Correction(next - 1, previousTime), Correction(next, nextTime), weight);
            pose.Position += correction.Position;
            pose.Rotation = correction.Rotation * pose.Rotation;
            return pose;
        }

        private SkaterPoseOffset RockPose(int frame, SkaterPoseTarget? target) => target.HasValue
            ? Get(frame, target.Value)
            : new SkaterPoseOffset { Position = m_Keys[frame].RockPosition, Rotation = m_Keys[frame].RockRotation };

        private SkaterPoseOffset SampleRockSpan(int from, int to, float t, SkaterPoseTarget? target)
        {
            var first = RockPose(from, target);
            if (t <= 0f || from == to)
                return first;

            var last = RockPose(to, target);
            if (t >= 1f)
                return last;

            return SkaterPoseOffset.Interpolate(first, last, RockVelocity(from, target),
                RockVelocity(to, target), KeySeconds(to) - KeySeconds(from), t);
        }

        internal SkaterPoseVelocity RockBoundaryVelocity(bool atEnd, SkaterPoseTarget? target = null)
        {
            // Very short clips can hold their last key until the minimum clip duration.
            int last = LastCoreKey;
            return atEnd && Duration > KeySeconds(last) ? default : RockVelocity(atEnd ? last : FirstCoreKey, target);
        }

        private SkaterPoseVelocity RockVelocity(int frame, SkaterPoseTarget? target)
        {
            if (CoreKeyCount == 1 || (frame == LastCoreKey && Duration > KeySeconds(frame)))
                return default;

            var pose = RockPose(frame, target);
            bool hasPrevious = frame > FirstCoreKey;
            bool hasNext = frame < LastCoreKey;
            float before = hasPrevious ? KeySeconds(frame) - KeySeconds(frame - 1) : 0f;
            float after = hasNext ? KeySeconds(frame + 1) - KeySeconds(frame) : 0f;
            var incoming = hasPrevious ? SlopeFrom(pose, RockPose(frame - 1, target), -before) : default;
            var outgoing = hasNext ? SlopeFrom(pose, RockPose(frame + 1, target), after) : default;
            if (!hasPrevious)
                return outgoing * Mathf.Min(1f, after / RockBlendTiming.x);
            if (!hasNext)
                return incoming * Mathf.Min(1f, before / RockBlendTiming.y);

            return new SkaterPoseVelocity(
                MonotoneSlope(incoming.Linear, outgoing.Linear, before, after),
                MonotoneSlope(incoming.Angular, outgoing.Angular, before, after));
        }

        private static SkaterPoseVelocity SlopeFrom(SkaterPoseOffset pose, SkaterPoseOffset neighbor, float seconds)
        {
            Quaternion relative = Quaternion.Inverse(pose.Rotation) * neighbor.Rotation;
            Quaternion log = (relative.w < 0f ? relative.Negated() : relative).normalized.Log();
            Vector3 rotation = 2f * new Vector3(log.x, log.y, log.z);
            return new SkaterPoseVelocity((neighbor.Position - pose.Position) / seconds, rotation / seconds);
        }

        private static Vector3 MonotoneSlope(Vector3 before, Vector3 after, float beforeTime, float afterTime)
        {
            // A weighted harmonic mean limits overshoot and keeps a deliberate reversal at a contact key.
            float beforeWeight = 2f * afterTime + beforeTime;
            float afterWeight = afterTime + 2f * beforeTime;
            float Axis(float a, float b) => a * b <= 0f ? 0f :
                (beforeWeight + afterWeight) / (beforeWeight / a + afterWeight / b);
            return new Vector3(Axis(before.x, after.x), Axis(before.y, after.y), Axis(before.z, after.z));
        }

        internal Pose RockRootKey(int frame) => new(m_Keys[frame].RockPosition, m_Keys[frame].RockRotation);

        internal bool SetRockRoot(int frame, Pose pose)
        {
            ref var key = ref m_Keys[frame];
            if (key.RockPosition == pose.position && key.RockRotation == pose.rotation)
                return false;
            key.RockPosition = pose.position;
            key.RockRotation = pose.rotation;
            return true;
        }

        internal float? RockContactSeconds
        {
            get
            {
                if (CoreKeyCount < 2)
                    return null;
                foreach (var key in m_Keys)
                {
                    if (key.Label == 2)
                        return key.Seconds;
                }
                return null;
            }
        }

        private int RockBlendSteps(int side)
        {
            int steps = m_RockBlendSteps[side];
            return steps == 0 ? kDefaultRockBlendSteps : Mathf.Clamp(steps, 1, kMaxRockBlendSteps);
        }

        internal Vector2 RockBlendTiming => m_Animation == SkaterAnimation.RockToFakie
            ? new Vector2(RockBlendSteps(0), RockBlendSteps(1)) * kRockBlendStep : Vector2.zero;

        internal bool CanNudgeRockBlend(int side, int direction)
        {
            int steps = RockBlendSteps(side) + direction;
            float keyExtent = side == 0 ? BlendKeyExtent.x : BlendKeyExtent.y;
            return m_Animation == SkaterAnimation.RockToFakie && steps >= 1 && steps <= kMaxRockBlendSteps &&
                steps * kRockBlendStep > keyExtent;
        }

        internal void NudgeRockBlend(int side, int direction)
        {
            if (CanNudgeRockBlend(side, direction))
                m_RockBlendSteps[side] = RockBlendSteps(side) + direction;
        }

        internal Vector2 BlendTiming => m_Animation == SkaterAnimation.RockToFakie ? RockBlendTiming :
            Vector2.one * SkaterTool.RockHandoffSeconds;

        internal int KeyCount => m_Keys.Length;
        internal int FirstCoreKey
        {
            get
            {
                int i = 0;
                while (i < KeyCount && m_Keys[i].BlendSide < 0)
                    ++i;
                return i;
            }
        }
        internal int LastCoreKey
        {
            get
            {
                int i = KeyCount - 1;
                while (i >= 0 && m_Keys[i].BlendSide > 0)
                    --i;
                return i;
            }
        }
        internal int CoreKeyCount => LastCoreKey - FirstCoreKey + 1;
        internal float Start => m_Keys[FirstCoreKey].Seconds;
        internal Vector2 BlendKeyExtent => new(
            m_Keys[0].BlendSide < 0 ? -m_Keys[0].Seconds : 0f,
            m_Keys[^1].BlendSide > 0 ? m_Keys[^1].Seconds : 0f);
        internal float Duration
        {
            get
            {
                int last = LastCoreKey;
                float end = m_Keys[last].Seconds;
                if (m_Animation == SkaterAnimation.Idle)
                    return Mathf.Max(PreviewDuration(m_Animation), end + kKeySpacing);
                if (m_Animation == SkaterAnimation.TailTap && m_Keys[last].Phase < 1f)
                    return Mathf.Max(PreviewDuration(m_Animation), end);
                return Mathf.Max(kMinimumDuration, end);
            }
        }
        internal float KeySeconds(int frame)
        {
            var key = m_Keys[frame];
            float boundary = key.BlendSide < 0 ? Start : key.BlendSide > 0 ? Duration : 0f;
            return boundary + key.Seconds;
        }

        internal bool IsBlendKey(int frame) => m_Keys[frame].BlendSide != 0;
        internal bool IsCoreTime(float seconds) => seconds >= Start && seconds <= Duration;

        internal float BlendWeight(float time)
        {
            float outside = Mathf.Max(Start - time, time - Duration);
            float duration = time < Start ? BlendTiming.x : BlendTiming.y;
            return Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(outside / duration));
        }
        internal float KeyPhase(int frame) => m_Animation is SkaterAnimation.RockToFakie or SkaterAnimation.TailTap
            ? TimelinePosition(KeySeconds(frame)) : m_Keys[frame].Phase;
        internal string KeyLabel(int frame) => m_Keys[frame].Label < 0 ? "Key" : KeyName(m_Animation, m_Keys[frame].Label);
        internal float TimelinePosition(float seconds) => Mathf.InverseLerp(0f, Duration, seconds);

        internal int NearestKey(float seconds)
        {
            for (int i = 1; i < KeyCount; i++)
            {
                if (seconds < (KeySeconds(i - 1) + KeySeconds(i)) * 0.5f)
                    return i - 1;
            }
            return KeyCount - 1;
        }

        internal bool NearKey(int frame, float seconds)
        {
            float time = KeySeconds(frame);
            float before = frame > 0 ? time - KeySeconds(frame - 1) : float.PositiveInfinity;
            float after = frame + 1 < KeyCount ? KeySeconds(frame + 1) - time : float.PositiveInfinity;
            float radius = Mathf.Min(0.025f * Duration, 0.25f * Mathf.Min(before, after));
            return Mathf.Abs(time - seconds) <= radius;
        }

        internal SkaterPoseOffset Get(int frame, SkaterPoseTarget target) => m_Offsets[frame * TargetCount + (int)target];

        internal void Set(int frame, SkaterPoseTarget target, SkaterPoseOffset offset) =>
            m_Offsets[frame * TargetCount + (int)target] = offset;

        private (int From, int To, float Fraction) SpanAt(float seconds)
        {
            int first = FirstCoreKey;
            int last = LastCoreKey;
            if (seconds <= KeySeconds(first))
                return (first, first, 0f);
            for (int next = first + 1; next <= last; next++)
            {
                if (seconds <= KeySeconds(next))
                    return (next - 1, next, Mathf.InverseLerp(KeySeconds(next - 1), KeySeconds(next), seconds));
            }
            return m_Animation == SkaterAnimation.Idle
                ? (last, first, Mathf.InverseLerp(KeySeconds(last), Duration, seconds))
                : (last, last, 0f);
        }

        internal float PreviewPhase(float seconds)
        {
            if (m_Animation is SkaterAnimation.RockToFakie or SkaterAnimation.TailTap)
                return TimelinePosition(seconds);

            var (from, to, fraction) = SpanAt(seconds);
            float loopPhase = EndPhase(m_Animation);
            if (m_Animation == SkaterAnimation.Idle && seconds > KeySeconds(LastCoreKey))
                return Mathf.Lerp(KeyPhase(from), loopPhase, fraction);
            return Mathf.Lerp(KeyPhase(from), KeyPhase(to), fraction);
        }

        internal SkaterPoseOffset Sample(float phase, SkaterPoseTarget target) =>
            SampleSeconds(Duration * Mathf.InverseLerp(Times(m_Animation)[0], EndPhase(m_Animation), phase), target);

        internal SkaterPoseOffset SampleSeconds(float seconds, SkaterPoseTarget target)
        {
            var (from, to, fraction) = SpanAt(seconds);
            if (m_Animation == SkaterAnimation.RockToFakie)
                return SampleRockSpan(from, to, fraction, target);

            return SkaterPoseOffset.Blend(Get(from, target), Get(to, target), Mathf.SmoothStep(0f, 1f, fraction));
        }

        internal bool CanNudge(int frame, int direction)
        {
            float time = KeySeconds(frame) + KeyNudge * direction;
            int side = m_Keys[frame].BlendSide;
            if (side != 0)
                return IsBlendTime(time, side) && HasKeySpacing(frame, time, 0, KeyCount - 1);

            return time >= -0.00001f && HasKeySpacing(frame, time, FirstCoreKey, LastCoreKey);
        }

        internal bool Nudge(int frame, int direction)
        {
            if (!CanNudge(frame, direction))
                return false;
            m_Keys[frame].Seconds += KeyNudge * direction;
            if (!IsBlendKey(frame))
                m_Keys[frame].Seconds = Mathf.Max(0f, m_Keys[frame].Seconds);
            return true;
        }

        internal float InsertionTime(int frame) => frame + 1 < KeyCount
            ? (KeySeconds(frame) + KeySeconds(frame + 1)) * 0.5f
            : KeySeconds(frame) + kAppendKeySpacing;

        private bool HasKeySpacing(int frame, float time, int first, int last) =>
            (frame <= first || time - KeySeconds(frame - 1) >= kKeySpacing) &&
            (frame >= last || KeySeconds(frame + 1) - time >= kKeySpacing);

        private bool IsBlendTime(float time, int side) => side < 0
            ? time > Start - BlendTiming.x && time <= Start - kKeySpacing
            : time < Duration + BlendTiming.y && time >= Duration + kKeySpacing;

        private int InsertionIndex(float seconds, int side)
        {
            if (!float.IsFinite(seconds) || (side == 0 ? seconds < 0f : !IsBlendTime(seconds, side)))
                return -1;

            int first = side == 0 ? FirstCoreKey : 0;
            int end = side == 0 ? LastCoreKey + 1 : KeyCount;
            int frame = first;
            while (frame < end && KeySeconds(frame) < seconds)
                frame++;
            if ((frame > first && seconds - KeySeconds(frame - 1) < kKeySpacing) ||
                (frame < end && KeySeconds(frame) - seconds < kKeySpacing))
                return -1;
            return frame;
        }

        internal bool CanAddKey(float seconds) => InsertionIndex(seconds, 0) >= 0;
        private int SideAt(float seconds) => seconds < Start ? -1 : seconds > Duration ? 1 : 0;
        internal bool CanAddTimelineKey(float seconds) => InsertionIndex(seconds, SideAt(seconds)) >= 0;
        internal int AddTimelineKey(float seconds) => AddKey(seconds, SideAt(seconds));

        internal int AddKey(float seconds) => AddKey(seconds, 0);

        private int AddKey(float seconds, int side)
        {
            int frame = InsertionIndex(seconds, side);
            if (frame < 0)
                return -1;

            var keys = new KeyTiming[KeyCount + 1];
            var offsets = new SkaterPoseOffset[m_Offsets.Length + TargetCount];
            Array.Copy(m_Keys, keys, frame);
            Array.Copy(m_Keys, frame, keys, frame + 1, KeyCount - frame);
            Array.Copy(m_Offsets, offsets, frame * TargetCount);
            Array.Copy(m_Offsets, frame * TargetCount, offsets, (frame + 1) * TargetCount, (KeyCount - frame) * TargetCount);
            float time = side < 0 ? seconds - Start : side > 0 ? seconds - Duration : seconds;
            keys[frame] = new KeyTiming { Seconds = time, BlendSide = side, Phase = PreviewPhase(seconds), Label = -1 };
            if (m_Animation == SkaterAnimation.RockToFakie)
            {
                var root = side == 0 ? RockRootOffset(seconds) : SampleBlendPose(seconds, null);
                keys[frame].RockPosition = root.Position;
                keys[frame].RockRotation = root.Rotation;
            }
            for (int target = 0; target < TargetCount; target++)
            {
                var joint = (SkaterPoseTarget)target;
                offsets[frame * TargetCount + target] = side == 0
                    ? SampleSeconds(seconds, joint) : SampleBlendPose(seconds, joint);
            }
            m_Keys = keys;
            m_Offsets = offsets;
            return frame;
        }

        internal bool CanDeleteKey(int frame) => IsBlendKey(frame) || CoreKeyCount > 1;

        internal bool DeleteKey(int frame)
        {
            if (!CanDeleteKey(frame))
                return false;
            Array.Copy(m_Keys, frame + 1, m_Keys, frame, KeyCount - frame - 1);
            Array.Copy(m_Offsets, (frame + 1) * TargetCount, m_Offsets, frame * TargetCount,
                (KeyCount - frame - 1) * TargetCount);
            Array.Resize(ref m_Offsets, m_Offsets.Length - TargetCount);
            Array.Resize(ref m_Keys, KeyCount - 1);
            return true;
        }

        internal static SkaterPoseClip Load(string json, SkaterAnimation animation = SkaterAnimation.Ollie)
        {
            if (string.IsNullOrEmpty(json))
                return new SkaterPoseClip(animation);
            try
            {
                var clip = JsonUtility.FromJson<SkaterPoseClip>(json);
                if (clip == null)
                    return new SkaterPoseClip(animation);
                bool legacy = clip.m_Keys == null || clip.m_Keys.Length == 0;
                if (legacy)
                    clip.m_Keys = DefaultKeys(animation);
                int frames = clip.KeyCount;
                int length = clip.m_Offsets?.Length ?? 0;
                if (legacy && (length == frames * PreKneeTargetCount ||
                    (animation == SkaterAnimation.Ollie && length == frames * OriginalOllieTargetCount)))
                {
                    // Expand each key separately so previously saved targets keep their positions.
                    int storedTargets = length / frames;
                    var expanded = new SkaterPoseClip(animation);
                    for (int frame = 0; frame < frames; ++frame)
                        Array.Copy(clip.m_Offsets, frame * storedTargets, expanded.m_Offsets,
                            frame * TargetCount, storedTargets);
                    clip = expanded;
                }
                if (clip.m_Offsets?.Length != frames * TargetCount)
                    return new SkaterPoseClip(animation);

                clip.m_Animation = animation;
                if (clip.CoreKeyCount < 1)
                    return new SkaterPoseClip(animation);
                float[] phases = Times(animation);
                int previousSide = -1;
                for (int frame = 0; frame < frames; frame++)
                {
                    var timing = clip.m_Keys[frame];
                    if (!float.IsFinite(timing.Seconds) || timing.BlendSide < previousSide || timing.BlendSide > 1 ||
                        (timing.BlendSide == 0 ? timing.Seconds < 0f :
                            !clip.IsBlendTime(clip.KeySeconds(frame), timing.BlendSide)) ||
                        !float.IsFinite(timing.Phase) || timing.Phase < phases[0] ||
                        timing.Phase > EndPhase(animation) ||
                        (frame > 0 && clip.KeySeconds(frame) <= clip.KeySeconds(frame - 1)) ||
                        timing.Label < -1 || timing.Label >= phases.Length)
                        return new SkaterPoseClip(animation);
                    previousSide = timing.BlendSide;
                }

                clip.BakeRockRootKeys();
                for (int i = 0; i < clip.m_Offsets.Length; ++i)
                {
                    var offset = clip.m_Offsets[i];
                    if (!float.IsFinite(offset.Position.sqrMagnitude) || !float.IsFinite(Quaternion.Dot(offset.Rotation, offset.Rotation)))
                        offset = SkaterPoseOffset.Identity;
                    offset.Rotation = Quaternion.Normalize(offset.Rotation);
                    clip.m_Offsets[i] = offset;
                }
                return clip;
            }
            catch (ArgumentException)
            {
                return new SkaterPoseClip(animation);
            }
        }
    }
}
