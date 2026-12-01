// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using UnityEngine;

namespace TiltBrush
{
    internal enum SkaterAnimation { Ollie, Push, Idle, BacksideAir }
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

        internal SkaterPoseOffset RideSwitch() => new()
        {
            Position = new Vector3(Position.x, Position.y, -Position.z),
            Rotation = new Quaternion(-Rotation.x, -Rotation.y, Rotation.z, Rotation.w),
        };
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

        internal static string Name(SkaterAnimation animation) =>
            animation == SkaterAnimation.BacksideAir ? "Backside Air" : animation.ToString();

        internal static float[] Times(SkaterAnimation animation) => animation switch
        {
            SkaterAnimation.Push => kPushTimes,
            SkaterAnimation.Idle => kIdleTimes,
            SkaterAnimation.BacksideAir => kBacksideAirTimes,
            _ => OllieTimes,
        };

        internal static string KeyName(SkaterAnimation animation, int frame) => animation switch
        {
            SkaterAnimation.Push => kPushNames[frame],
            SkaterAnimation.Idle => kIdleNames[frame],
            SkaterAnimation.BacksideAir => kBacksideAirNames[frame],
            _ => kOllieNames[frame],
        };

        private static float EndPhase(SkaterAnimation animation) =>
            animation == SkaterAnimation.Idle ? 1f : Times(animation)[^1];

        internal static float PreviewDuration(SkaterAnimation animation) => animation switch
        {
            SkaterAnimation.Push => 0.95f,
            SkaterAnimation.Idle => SkaterTool.IdleCycleSeconds,
            SkaterAnimation.BacksideAir => 1.25f,
            _ => 1.35f,
        };

        private const float kKeySpacing = 0.01f;
        internal const float KeyNudge = 0.10f;
        private const int TargetCount = (int)SkaterPoseTarget.Count;
        private const int OriginalOllieTargetCount = (int)SkaterPoseTarget.FrontElbow;
        private const int PreKneeTargetCount = (int)SkaterPoseTarget.FrontKnee;

        [Serializable]
        private struct KeyTiming
        {
            public float Seconds;
            public float Phase;
            public int Label;
        }

        [SerializeField] private SkaterPoseOffset[] m_Offsets;
        [SerializeField] private KeyTiming[] m_Keys;
        [NonSerialized] private SkaterAnimation m_Animation;

        internal SkaterPoseClip(SkaterAnimation animation = SkaterAnimation.Ollie)
        {
            m_Animation = animation;
            m_Keys = DefaultKeys(animation);
            m_Offsets = new SkaterPoseOffset[KeyCount * TargetCount];
            Array.Fill(m_Offsets, SkaterPoseOffset.Identity);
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

        internal int KeyCount => m_Keys.Length;
        internal float Duration => m_Animation == SkaterAnimation.Idle
            ? Mathf.Max(PreviewDuration(m_Animation), KeySeconds(KeyCount - 1) + kKeySpacing)
            : Mathf.Max(KeyNudge, KeySeconds(KeyCount - 1));
        internal float KeySeconds(int frame) => m_Keys[frame].Seconds;
        internal float KeyPhase(int frame) => m_Keys[frame].Phase;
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
            if (seconds <= KeySeconds(0))
                return (0, 0, 0f);
            for (int next = 1; next < KeyCount; next++)
            {
                if (seconds <= KeySeconds(next))
                    return (next - 1, next, Mathf.InverseLerp(KeySeconds(next - 1), KeySeconds(next), seconds));
            }
            int last = KeyCount - 1;
            return m_Animation == SkaterAnimation.Idle
                ? (last, 0, Mathf.InverseLerp(KeySeconds(last), Duration, seconds))
                : (last, last, 0f);
        }

        internal float PreviewPhase(float seconds)
        {
            var (from, to, fraction) = SpanAt(seconds);
            float loopPhase = EndPhase(m_Animation);
            if (m_Animation == SkaterAnimation.Idle && seconds > KeySeconds(KeyCount - 1))
                return Mathf.Lerp(KeyPhase(from), loopPhase, fraction);
            return Mathf.Lerp(KeyPhase(from), KeyPhase(to), fraction);
        }

        internal SkaterPoseOffset Sample(float phase, SkaterPoseTarget target) =>
            SampleSeconds(Duration * Mathf.InverseLerp(Times(m_Animation)[0], EndPhase(m_Animation), phase), target);

        internal SkaterPoseOffset SampleSeconds(float seconds, SkaterPoseTarget target)
        {
            var (from, to, fraction) = SpanAt(seconds);
            return SkaterPoseOffset.Blend(Get(from, target), Get(to, target), Mathf.SmoothStep(0f, 1f, fraction));
        }

        internal bool CanNudge(int frame, int direction)
        {
            float time = KeySeconds(frame) + KeyNudge * direction;
            return time >= -0.00001f && (frame == 0 || time - KeySeconds(frame - 1) >= kKeySpacing) &&
                (frame == KeyCount - 1 || KeySeconds(frame + 1) - time >= kKeySpacing);
        }

        internal bool Nudge(int frame, int direction)
        {
            if (!CanNudge(frame, direction))
                return false;
            m_Keys[frame].Seconds = Mathf.Max(0f, KeySeconds(frame) + KeyNudge * direction);
            return true;
        }

        internal float InsertionTime(int frame) => frame + 1 < KeyCount
            ? (KeySeconds(frame) + KeySeconds(frame + 1)) * 0.5f
            : KeySeconds(frame) + KeyNudge;

        private int InsertionIndex(float seconds)
        {
            int frame = 0;
            while (frame < KeyCount && KeySeconds(frame) < seconds)
                frame++;
            if (!float.IsFinite(seconds) || seconds < 0f ||
                (frame > 0 && seconds - KeySeconds(frame - 1) < kKeySpacing) ||
                (frame < KeyCount && KeySeconds(frame) - seconds < kKeySpacing))
                return -1;
            return frame;
        }

        internal bool CanAddKey(float seconds) => InsertionIndex(seconds) >= 0;

        internal int AddKey(float seconds)
        {
            int frame = InsertionIndex(seconds);
            if (frame < 0)
                return -1;

            var keys = new KeyTiming[KeyCount + 1];
            var offsets = new SkaterPoseOffset[m_Offsets.Length + TargetCount];
            Array.Copy(m_Keys, keys, frame);
            Array.Copy(m_Keys, frame, keys, frame + 1, KeyCount - frame);
            Array.Copy(m_Offsets, offsets, frame * TargetCount);
            Array.Copy(m_Offsets, frame * TargetCount, offsets, (frame + 1) * TargetCount, (KeyCount - frame) * TargetCount);
            keys[frame] = new KeyTiming { Seconds = seconds, Phase = PreviewPhase(seconds), Label = -1 };
            for (int target = 0; target < TargetCount; target++)
                offsets[frame * TargetCount + target] = SampleSeconds(seconds, (SkaterPoseTarget)target);
            m_Keys = keys;
            m_Offsets = offsets;
            return frame;
        }

        internal bool DeleteKey(int frame)
        {
            if (KeyCount <= 1)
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

                float[] phases = Times(animation);
                for (int frame = 0; frame < frames; frame++)
                {
                    var timing = clip.m_Keys[frame];
                    if (!float.IsFinite(timing.Seconds) || timing.Seconds < 0f ||
                        !float.IsFinite(timing.Phase) || timing.Phase < phases[0] ||
                        timing.Phase > EndPhase(animation) ||
                        (frame > 0 && timing.Seconds <= clip.KeySeconds(frame - 1)) ||
                        timing.Label < -1 || timing.Label >= phases.Length)
                        return new SkaterPoseClip(animation);
                }

                clip.m_Animation = animation;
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
