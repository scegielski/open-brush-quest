// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const string kOlliePosePreference = "Skater.OlliePoseClip.v1";
        private const string kPushPosePreference = "Skater.PushPoseClip.v1";
        private const string kIdlePosePreference = "Skater.IdlePoseClip.v1";
        private const string kBacksideAirPosePreference = "Skater.BacksideAirPoseClip.v1";
        private const string kRockToFakiePosePreference = "Skater.RockToFakiePoseClip.v1";
        private const string kTailTapPosePreference = "Skater.TailTapPoseClip.v1";
        private const float kPreviewCopingRadius = 0.03f;
        private const float kPreviewLeadStep = 0.10f;
        private const int kMaximumPreviewLeadSteps = 20;
        private const float kPreviewRollSpeed = 1.8f;
        private const float kPreviewRampRadius = 0.95f;
        private const float kPreviewRampHalfWidth = 0.65f;
        private const float kPreviewApproachRun = 0.52f;
        private const float kPreviewReentryRun = 0.42f;
        private const float kPreviewAirLaunchRun = 0.23f;
        private const string kPreviewLeadIn = "Skater.AnimationLeadIn";
        private const string kPreviewLeadOut = "Skater.AnimationLeadOut";
        private const string kPreviewLoop = "Skater.AnimationLoop";
        private static readonly SkaterAnimation[] kAnimationOrder =
        {
            SkaterAnimation.Ollie, SkaterAnimation.Push, SkaterAnimation.Idle, SkaterAnimation.BacksideAir,
            SkaterAnimation.RockToFakie, SkaterAnimation.TailTap,
        };
        internal const float IdleCycleSeconds = 2.6f;
        private const string kAnimationHandleSizePreference = "Skater.AnimationHandleSize";
        internal const int MinAnimationHandleSize = 50;
        internal const int MaxAnimationHandleSize = 200;
        internal int AnimationHandleSizePercent { get; private set; } = 100;

        internal void StepAnimationHandleSize(int direction)
        {
            if (!AnimationControlsAvailable)
                return;
            AnimationHandleSizePercent = Mathf.Clamp(AnimationHandleSizePercent + direction * 10,
                MinAnimationHandleSize, MaxAnimationHandleSize);
            PlayerPrefs.SetInt(kAnimationHandleSizePreference, AnimationHandleSizePercent);
            PlayerPrefs.Save();
        }
        private static readonly string[] kSkaterPoseTargetNames =
            { "Front hand", "Back hand", "Front foot", "Back foot", "Head", "Torso", "Pelvis", "Board",
                "Front elbow", "Back elbow", "Front knee", "Back knee" };

        private SkaterPoseClip m_OlliePoseClip;
        private SkaterPoseClip m_PushPoseClip;
        private SkaterPoseClip m_IdlePoseClip;
        private SkaterPoseClip m_BacksideAirPoseClip;
        private SkaterPoseClip m_RockToFakiePoseClip;
        private SkaterPoseClip m_TailTapPoseClip;
        private SkaterAnimation m_SelectedAnimation;
        private float m_PosePushProgress;
        private bool m_PoseSwitchPush;
        private bool m_IdlePoseAvailable;
        private bool m_EditingAnimation;
        private bool m_AnimationEditorPlay;
        private bool m_AnimationPlaybackPaused;
        private bool m_AnimationLoop;
        private Vector2Int m_AnimationLeadSteps = new(4, 4);
        private bool m_AnimationEditorRotate;
        private bool m_AnimationEditorStickLatched;
        private bool m_AnimationSelectorLatched;
        private int m_AnimationEditorFrame;
        private float m_AnimationEditorTime;
        private float m_AnimationEditorClock;
        private int m_AnimationTimingRevision;
        private SkaterPoseTarget? m_AnimationEditorGrab;
        private SkaterPoseTarget? m_AnimationEditorHover;
        private SkaterPoseOffset m_AnimationEditorStartOffset;
        private Vector3 m_AnimationEditorStartHand;
        private Quaternion m_AnimationEditorStartRotation;
        private TrTransform m_AnimationStage;
        private bool m_HasAnimationStage;
        private TrTransform m_AnimationStageAtGrip;
        private (Vector3? Left, Vector3? Right) m_AnimationGripStart;
        private bool m_GrippingAnimationStage;
        private GameObject m_AnimationEditorVisuals;
        private Transform m_AnimationCopingReference;
        private Material m_AnimationCopingMaterial;
        private Transform m_AnimationRampReference;
        private Mesh m_AnimationRampMesh;
        private Material m_AnimationRampMaterial;
        private Vector3 m_AnimationRampNormal;
        private float m_AnimationRampRunout;
        private static readonly Vector3 kPreviewAirRampNormal = new Vector3(0f, 0.30f, -0.954f).normalized;
        private Vector3 PreviewRampNormal => PreviewingBacksideAir ? kPreviewAirRampNormal : kPreviewCopingNormal;
        private HeadsetStatusHud m_AnimationEditorTitle;
        private Material m_OllieHandleMaterial;
        private Material m_OllieSelectedMaterial;
        private Material m_AnimationPoleMaterial;
        private Material m_AnimationPoleTetherMaterial;
        private Material m_AnimationPoleLabelMaterial;
        private LineRenderer m_AnimationEditorRay;
        private readonly LineRenderer[] m_OllieHandles = new LineRenderer[(int)SkaterPoseTarget.Count];
        private readonly (LineRenderer Tether, TextMeshPro Label)[] m_AnimationPoleVisuals =
            new (LineRenderer, TextMeshPro)[(int)SkaterPoseTarget.Count];
        private static readonly Color kAnimationPoleColor = new(0.76f, 0.65f, 1f);
        private static readonly Vector3[] kOllieMoveHandle = MakeOllieHandle(4);
        private static readonly Vector3[] kOllieRotateHandle = MakeOllieHandle(28);
        private static readonly Vector3[] kAnimationKneeHandle = MakeOllieHandle(3);
        private static readonly Vector3[] kAnimationElbowHandle = MakeOllieHandle(6);

        private bool PreviewingOllie => m_EditingAnimation && m_SelectedAnimation == SkaterAnimation.Ollie;
        private bool PreviewingCopingStall => m_EditingAnimation &&
            m_SelectedAnimation is SkaterAnimation.RockToFakie or SkaterAnimation.TailTap;
        private CopingMove PreviewCopingMove => m_SelectedAnimation == SkaterAnimation.TailTap
            ? CopingMove.TailStall : CopingMove.RockToFakie;
        private float IdlePhase => m_EditingAnimation ? Mathf.Repeat(m_AnimationEditorTime, 1f)
            : Mathf.Repeat(Time.time / IdleCycleSeconds, 1f);

        private SkaterPoseClip SelectedPoseClip => m_SelectedAnimation switch
        {
            SkaterAnimation.Push => m_PushPoseClip,
            SkaterAnimation.Idle => m_IdlePoseClip,
            SkaterAnimation.BacksideAir => m_BacksideAirPoseClip,
            SkaterAnimation.RockToFakie => m_RockToFakiePoseClip,
            SkaterAnimation.TailTap => m_TailTapPoseClip,
            _ => m_OlliePoseClip,
        };

        internal void LoadAnimationClips(SkaterTool editor = null)
        {
            // Skater mode uses the editor's working clips. Save controls persistence across sessions.
            m_OlliePoseClip = editor?.m_OlliePoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kOlliePosePreference));
            m_PushPoseClip = editor?.m_PushPoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kPushPosePreference), SkaterAnimation.Push);
            m_IdlePoseClip = editor?.m_IdlePoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kIdlePosePreference), SkaterAnimation.Idle);
            m_BacksideAirPoseClip = editor?.m_BacksideAirPoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kBacksideAirPosePreference), SkaterAnimation.BacksideAir);
            m_RockToFakiePoseClip = editor?.m_RockToFakiePoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kRockToFakiePosePreference), SkaterAnimation.RockToFakie);
            m_TailTapPoseClip = editor?.m_TailTapPoseClip ?? SkaterPoseClip.Load(PlayerPrefs.GetString(kTailTapPosePreference), SkaterAnimation.TailTap);
        }

        private SkaterPoseOffset AnimationOffset(SkaterPoseTarget joint)
        {
            if (m_OlliePoseClip == null)
                return SkaterPoseOffset.Identity;
            if (m_EditingAnimation)
            {
                var clip = SelectedPoseClip;
                if (m_AnimationEditorFrame >= 0 && !m_AnimationEditorPlay && !clip.IsBlendKey(m_AnimationEditorFrame))
                    return clip.Get(m_AnimationEditorFrame, joint);
                if (m_SelectedAnimation == SkaterAnimation.RockToFakie)
                    return RockAnimationOffset(clip, m_AnimationEditorClock - clip.Start + clip.RockBlendTiming.x, joint);

                float time = m_AnimationEditorClock;
                if (clip.IsCoreTime(time))
                    return clip.SampleSeconds(time, joint);

                if (m_SelectedAnimation == SkaterAnimation.Idle && clip.BlendKeyExtent == Vector2.zero)
                    return clip.SampleSeconds(PreviewClipSeconds(time), joint);
                return SkaterPoseOffset.Blend(PreviewRollingOffset(joint), clip.SampleBlendPose(time, joint),
                    clip.BlendWeight(time));
            }

            if (m_StallTime > 0f && ActiveStallClip is SkaterPoseClip stall)
            {
                float elapsed = RenderElapsed(m_StallTime);
                if (!UsesRockKeys)
                    return BlendLiveTrick(stall, stall.SampleSeconds(elapsed, joint),
                        elapsed, m_StallDuration, joint);

                return RockAnimationOffset(stall, elapsed, joint);
            }

            var idle = m_IdlePoseAvailable && m_IdlePoseClip != null
                ? m_IdlePoseClip.Sample(IdlePhase, joint) : SkaterPoseOffset.Identity;
            if (m_BacksideAirPoseClip != null && PosingAir && AirPoseSpin == kBacksideAirSpin)
                return BlendLiveTrick(m_BacksideAirPoseClip, m_BacksideAirPoseClip.Sample(AirProgress, joint),
                    RenderElapsed(m_AirTime), m_AirDuration, joint);
            if (m_OllieCharge > 0f && m_OllieTrigger > 0)
            {
                float charge = Mathf.Clamp01(OlliePoseCharge / kOllieMaxCharge);
                float phase = Mathf.Lerp(SkaterPoseClip.OllieTimes[0], 0f, charge);
                float amount = Mathf.InverseLerp(0f, 0.15f, charge);
                float time = m_OlliePoseClip.Start - (1f - amount) * m_OlliePoseClip.BlendTiming.x;
                var pose = m_OlliePoseClip.ApplyBlendCorrection(m_OlliePoseClip.Sample(phase, joint), time, joint);
                return SkaterPoseOffset.Blend(idle, pose, Mathf.SmoothStep(0f, 1f, amount));
            }
            if (m_OllieDirection > 0f && m_OllieTime > 0f)
                return m_OlliePoseClip.Sample(OllieProgress, joint);
            if (m_OllieDirection > 0f && m_OllieLanding > 0f)
            {
                float phase = 1f + 0.25f * OllieLandingProgress;
                float amount = Mathf.InverseLerp(0f, 0.05f, m_OllieLanding);
                float time = m_OlliePoseClip.Duration + (1f - amount) * m_OlliePoseClip.BlendTiming.y;
                var pose = m_OlliePoseClip.ApplyBlendCorrection(m_OlliePoseClip.Sample(phase, joint), time, joint);
                return SkaterPoseOffset.Blend(idle, pose, Mathf.SmoothStep(0f, 1f, amount));
            }
            if (m_PushPoseClip != null && m_PosePushProgress > 0f)
            {
                float rise = Mathf.InverseLerp(0f, 0.11f, m_PosePushProgress);
                float fall = Mathf.InverseLerp(1f, 0.88f, m_PosePushProgress);
                var clip = m_PushPoseClip;
                float time = rise < 1f ? clip.Start - (1f - rise) * clip.BlendTiming.x :
                    clip.Duration + (1f - fall) * clip.BlendTiming.y;
                float weight = Mathf.SmoothStep(0f, 1f, rise) * Mathf.SmoothStep(0f, 1f, fall);
                return SkaterPoseOffset.Blend(idle, SampleRidingPose(clip, m_PosePushProgress, time, joint), weight);
            }
            return idle;
        }

        private SkaterPoseOffset BlendLiveTrick(SkaterPoseClip clip, SkaterPoseOffset pose, float elapsed,
            float duration, SkaterPoseTarget joint)
        {
            var extent = clip.BlendKeyExtent;
            if (extent == Vector2.zero || duration <= 0f)
                return pose;

            var blend = clip.BlendTiming;
            float leadIn = Mathf.Min(blend.x, duration * 0.5f);
            float leadOut = Mathf.Min(blend.y, duration * 0.5f);
            float time;
            if (extent.x > 0f && elapsed < leadIn)
                time = clip.Start - blend.x * (1f - Mathf.Clamp01(elapsed / leadIn));
            else if (extent.y > 0f && elapsed > duration - leadOut)
                time = clip.Duration + blend.y * Mathf.Clamp01((elapsed - (duration - leadOut)) / leadOut);
            else
                return pose;

            return SkaterPoseOffset.Blend(PreviewRollingOffset(joint),
                clip.ApplyBlendCorrection(pose, time, joint), clip.BlendWeight(time));
        }

        private SkaterPoseOffset RockAnimationOffset(SkaterPoseClip clip, float elapsed, SkaterPoseTarget joint)
        {
            float start = clip.Start;
            float duration = clip.Duration - start;
            Vector2 blend = clip.RockBlendTiming;
            float end = blend.x + duration;
            if (elapsed >= blend.x && elapsed <= end)
                return clip.SampleSeconds(start + RockKeySeconds(elapsed, duration, blend.x), joint);

            float weight = RockKeyWeight(elapsed, duration, blend);
            var rolling = PreviewRollingOffset(joint);
            if (weight <= 0f)
                return rolling;

            float time = elapsed < blend.x ? start + (elapsed - blend.x) : clip.Duration + (elapsed - end);
            return SkaterPoseOffset.Blend(rolling, clip.SampleBlendPose(time, joint), weight);
        }

        private SkaterPoseOffset PreviewRollingOffset(SkaterPoseTarget joint)
        {
            float clock = m_EditingAnimation ? m_AnimationEditorClock : Time.time;
            return m_IdlePoseClip?.Sample(Mathf.Repeat(clock / IdleCycleSeconds, 1f), joint)
                ?? SkaterPoseOffset.Identity;
        }

        private SkaterPoseOffset SampleRidingPose(SkaterPoseClip clip, float phase, float blendTime, SkaterPoseTarget target)
        {
            if (!m_PoseSwitchPush)
                return clip.ApplyBlendCorrection(clip.Sample(phase, target), blendTime, target);
            var mirrored = target switch
            {
                SkaterPoseTarget.FrontHand => SkaterPoseTarget.BackHand,
                SkaterPoseTarget.BackHand => SkaterPoseTarget.FrontHand,
                SkaterPoseTarget.FrontFoot => SkaterPoseTarget.BackFoot,
                SkaterPoseTarget.BackFoot => SkaterPoseTarget.FrontFoot,
                SkaterPoseTarget.FrontElbow => SkaterPoseTarget.BackElbow,
                SkaterPoseTarget.BackElbow => SkaterPoseTarget.FrontElbow,
                SkaterPoseTarget.FrontKnee => SkaterPoseTarget.BackKnee,
                SkaterPoseTarget.BackKnee => SkaterPoseTarget.FrontKnee,
                _ => target,
            };
            return clip.ApplyBlendCorrection(clip.Sample(phase, mirrored), blendTime, mirrored).RideSwitch();
        }

        private void InitializeAnimationStage(Vector3 headPosition, Vector3 headForward)
        {
            var scene = App.Instance != null ? App.Scene : null;
            if (scene?.AnimationPlacement?.Skater is TrTransform saved)
            {
                m_AnimationStage = scene.Pose * saved;
                return;
            }
            if (scene == null && m_HasAnimationStage)
                return;

            Vector3 forward = Vector3.ProjectOnPlane(headForward, Vector3.up).normalized;
            if (forward == Vector3.zero)
                forward = Vector3.forward;
            Vector3 origin = headPosition + (2.25f * forward - 0.73f * Vector3.up) * kMeter;
            Quaternion yaw = Quaternion.LookRotation(Vector3.Cross(Vector3.up, forward), Vector3.up);
            m_AnimationStage = TrTransform.TR(origin, yaw);
            m_HasAnimationStage = true;
            scene?.StoreAnimationSkater(m_AnimationStage);
        }

        private void OpenAnimationEditor()
        {
            if (m_Model == null || m_AvatarHips == null ||
                ViewpointScript.m_Instance == null)
                return;

            var head = ViewpointScript.Head;
            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            if (head == null || shader == null)
                return;

            m_EditingAnimation = true;
            m_AnimationEditorPlay = false;
            m_AnimationEditorRotate = false;
            m_AnimationEditorStickLatched = m_AnimationSelectorLatched = false;
            m_AnimationEditorHover = m_AnimationEditorGrab = null;
            MoveToAnimationKey(0);
            m_AnimationGripStart = default;
            m_GrippingAnimationStage = false;
            InitializeAnimationStage(head.position, head.forward);
            m_AnimationEditorVisuals = new GameObject("Skater animation handles");
            m_OllieHandleMaterial = new Material(shader) { color = new Color(0.20f, 0.86f, 1f) };
            m_OllieSelectedMaterial = new Material(shader) { color = new Color(1f, 0.76f, 0.20f) };
            m_OllieHandleMaterial.SetFloat("_Dashed", 0f);
            m_OllieSelectedMaterial.SetFloat("_Dashed", 0f);
            m_AnimationPoleMaterial = new Material(m_OllieHandleMaterial) { color = kAnimationPoleColor };
            m_AnimationPoleTetherMaterial = new Material(m_AnimationPoleMaterial)
                { color = new Color(kAnimationPoleColor.r, kAnimationPoleColor.g, kAnimationPoleColor.b, 0.45f) };
            m_AnimationEditorRay = MakeOllieLine("Pose laser", 0.003f);
            m_AnimationEditorRay.useWorldSpace = true;
            m_AnimationEditorRay.positionCount = 2;
            for (int joint = 0; joint < m_OllieHandles.Length; ++joint)
            {
                var marker = MakeOllieLine(kSkaterPoseTargetNames[joint], 0.005f);
                marker.loop = true;
                marker.useWorldSpace = false;
                m_OllieHandles[joint] = marker;
                if (IsAnimationPole((SkaterPoseTarget)joint))
                {
                    var tether = MakeOllieLine(kSkaterPoseTargetNames[joint] + " tether", 0.0025f);
                    tether.useWorldSpace = true;
                    tether.positionCount = 2;
                    tether.sharedMaterial = m_AnimationPoleTetherMaterial;
                    m_AnimationPoleVisuals[joint] = (tether, CreateAnimationPoleLabel((SkaterPoseTarget)joint));
                }
            }
            SetOllieHandleMode(false);
            CreateAnimationGizmo();
            CreateAnimationSelectionBox();
            CreateAnimationCopingReference();

            m_AnimationEditorTitle = new HeadsetStatusHud(head, gameObject.layer, "Animation target", new Vector3(0f, 0.30f, 1.05f));
            LoadOnionSkinPreferences();
            AnimationHandleSizePercent = Mathf.Clamp(PlayerPrefs.GetInt(kAnimationHandleSizePreference, 100),
                MinAnimationHandleSize, MaxAnimationHandleSize);
            m_AnimationLoop = PlayerPrefs.GetInt(kPreviewLoop, 0) != 0;
            m_AnimationLeadSteps = new Vector2Int(
                Mathf.Clamp(PlayerPrefs.GetInt(kPreviewLeadIn, 4), 0, kMaximumPreviewLeadSteps),
                Mathf.Clamp(PlayerPrefs.GetInt(kPreviewLeadOut, 4), 0, kMaximumPreviewLeadSteps));
        }

        private void CloseAnimationEditor()
        {
            if (!m_EditingAnimation)
                return;

            FinishAnimationDrag();
            CancelAnimationSelectionBox();
            m_EditingAnimation = m_AnimationEditorPlay = false;
            m_AnimationEditorGrab = m_AnimationEditorHover = null;
            m_AnimationEditorTitle?.Dispose();
            DisposeOnionSkins();
            m_AnimationEditorVisuals.SetActive(false);
            Destroy(m_AnimationEditorVisuals);
            m_AnimationCopingReference = null;
            Destroy(m_AnimationCopingMaterial);
            m_AnimationCopingMaterial = null;
            Destroy(m_AnimationRampMesh);
            Destroy(m_AnimationRampMaterial);
            m_AnimationRampReference = null;
            ReleaseAnimationGizmo();
            Destroy(m_OllieHandleMaterial);
            Destroy(m_OllieSelectedMaterial);
            Destroy(m_AnimationPoleMaterial);
            Destroy(m_AnimationPoleTetherMaterial);
            Destroy(m_AnimationPoleLabelMaterial);
            m_AnimationPoleLabelMaterial = null;
        }

        internal (SkaterAnimation Animation, int Frame, bool Playing, bool Rotate, bool Selecting, bool CanEdit, int Revision) AnimationStatus =>
            (m_SelectedAnimation, m_AnimationEditorFrame, m_AnimationEditorPlay, m_AnimationEditorRotate,
                m_SelectingAnimationHandles, AnimationControlsAvailable, m_AnimationTimingRevision);

        internal SkaterPoseClip EditorPoseClip => m_EditingAnimation ? SelectedPoseClip : null;
        internal float AnimationClock => m_AnimationEditorClock;
        internal Vector2 AnimationLeadPadding => Vector2.Max((Vector2)m_AnimationLeadSteps * kPreviewLeadStep,
            SelectedPoseClip?.BlendKeyExtent ?? Vector2.zero);

        internal bool AnimationLoop => m_AnimationLoop;
        private float AnimationPlaybackStart => SelectedPoseClip.Start - AnimationLeadPadding.x;
        private float AnimationPlaybackEnd => SelectedPoseClip.Duration + AnimationLeadPadding.y;

        private bool CanInsertAnimationKey(float seconds) =>
            seconds >= AnimationPlaybackStart && seconds <= AnimationPlaybackEnd && SelectedPoseClip.CanAddTimelineKey(seconds);

        internal bool CanChangeRockBlend(int side, int direction) =>
            AnimationControlsAvailable && !m_AnimationEditorPlay && SelectedPoseClip.CanNudgeRockBlend(side, direction);

        internal void ChangeRockBlend(int side, int direction)
        {
            if (!CanChangeRockBlend(side, direction))
                return;

            var before = CaptureAnimationEdit();
            SelectedPoseClip.NudgeRockBlend(side, direction);
            RecordAnimationEdit(before);
        }

        internal void ToggleAnimationLoop()
        {
            if (!AnimationControlsAvailable)
                return;
            m_AnimationLoop = !m_AnimationLoop;
            PlayerPrefs.SetInt(kPreviewLoop, m_AnimationLoop ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal bool CanChangeAnimationLead(bool leadOut, int direction)
        {
            int axis = leadOut ? 1 : 0;
            int value = m_AnimationLeadSteps[axis] + direction;
            return AnimationControlsAvailable && !m_AnimationEditorPlay && value >= 0 && value <= kMaximumPreviewLeadSteps &&
                (direction > 0 || value * kPreviewLeadStep >= SelectedPoseClip.BlendKeyExtent[axis]);
        }

        internal void ChangeAnimationLead(bool leadOut, int direction)
        {
            if (!CanChangeAnimationLead(leadOut, direction))
                return;
            int axis = leadOut ? 1 : 0;
            m_AnimationLeadSteps[axis] += direction;
            PlayerPrefs.SetInt(leadOut ? kPreviewLeadOut : kPreviewLeadIn, m_AnimationLeadSteps[axis]);
            PlayerPrefs.Save();
            if (m_AnimationEditorFrame < 0)
            {
                SetAnimationClock(Mathf.Clamp(m_AnimationEditorClock, AnimationPlaybackStart, AnimationPlaybackEnd));
            }
        }

        private float PreviewClipSeconds(float seconds)
        {
            var clip = SelectedPoseClip;
            float first = clip.Start;
            if (clip.IsCoreTime(seconds))
                return seconds;
            return m_SelectedAnimation == SkaterAnimation.Idle
                ? first + Mathf.Repeat(seconds - first, clip.Duration - first)
                : Mathf.Clamp(seconds, first, clip.Duration);
        }

        private float PreviewContextKeyWeight => SelectedPoseClip.BlendWeight(m_AnimationEditorClock);

        private bool AnimationControlsAvailable =>
            m_EditingAnimation && !m_AnimationEditorGrab.HasValue && !m_SelectionBoxStart.HasValue && !m_GrippingAnimationStage;

        internal static SkaterAnimation AdjacentAnimation(SkaterAnimation animation, int direction)
        {
            int index = System.Array.IndexOf(kAnimationOrder, animation);
            return kAnimationOrder[(index + direction + kAnimationOrder.Length) % kAnimationOrder.Length];
        }

        internal void StepAnimation(int direction) => ChangeAnimation(AdjacentAnimation(m_SelectedAnimation, direction));

        private void ChangeAnimation(SkaterAnimation animation)
        {
            if (!AnimationControlsAvailable || m_SelectedAnimation == animation)
                return;

            m_SelectedAnimation = animation;
            m_AnimationSelection.Clear();
            m_AnimationHoverAxis = null;
            MoveToAnimationKey(0);
        }

        internal void StepAnimationKey(int direction)
        {
            if (!AnimationControlsAvailable)
                return;
            var clip = SelectedPoseClip;
            int key = m_AnimationEditorFrame;
            if (key < 0)
            {
                key = clip.NearestKey(m_AnimationEditorClock);
                if (direction > 0 && clip.KeySeconds(key) > m_AnimationEditorClock ||
                    direction < 0 && clip.KeySeconds(key) < m_AnimationEditorClock)
                {
                    MoveToAnimationKey(key);
                    return;
                }
            }
            MoveToAnimationKey(Mathf.Clamp(key + direction, 0, clip.KeyCount - 1));
        }

        internal void SeekAnimationTime(float seconds)
        {
            if (!AnimationControlsAvailable)
                return;
            var clip = SelectedPoseClip;
            m_AnimationPlaybackPaused = false;
            int key = clip.NearestKey(seconds);
            if (clip.IsBlendKey(key) != clip.IsCoreTime(seconds) && clip.NearKey(key, seconds))
            {
                if (key != m_AnimationEditorFrame || m_AnimationEditorPlay)
                    MoveToAnimationKey(key);
                return;
            }
            m_AnimationEditorPlay = false;
            m_AnimationEditorFrame = -1;
            SetAnimationClock(seconds);
            m_AnimationEditorHover = null;
        }

        private void SetAnimationClock(float seconds)
        {
            m_AnimationEditorClock = seconds;
            m_AnimationEditorTime = SelectedPoseClip.PreviewPhase(PreviewClipSeconds(seconds));
        }

        private void MoveToAnimationKey(int key)
        {
            m_AnimationEditorPlay = m_AnimationPlaybackPaused = false;
            m_AnimationEditorFrame = key;
            m_AnimationEditorClock = SelectedPoseClip.KeySeconds(key);
            m_AnimationEditorTime = SelectedPoseClip.KeyPhase(key);
            m_AnimationEditorHover = null;
        }

        internal void NudgeAnimationKey(int direction)
        {
            if (!CanEditAnimationKey || !SelectedPoseClip.CanNudge(m_AnimationEditorFrame, direction))
                return;
            var before = CaptureAnimationEdit();
            SelectedPoseClip.Nudge(m_AnimationEditorFrame, direction);
            CommitAnimationEdit(before, m_AnimationEditorFrame);
        }

        private float AnimationInsertionTime
        {
            get
            {
                var clip = SelectedPoseClip;
                if (m_AnimationEditorFrame < 0)
                    return m_AnimationEditorClock;
                if (m_AnimationEditorFrame + 1 < clip.KeyCount)
                    return clip.InsertionTime(m_AnimationEditorFrame);
                return Mathf.Lerp(clip.KeySeconds(m_AnimationEditorFrame),
                    Mathf.Min(AnimationPlaybackEnd, clip.Duration + clip.BlendTiming.y), 0.5f);
            }
        }

        internal bool CanAddAnimationKey => AnimationControlsAvailable && !m_AnimationEditorPlay &&
            CanInsertAnimationKey(AnimationInsertionTime);

        internal void AddAnimationKey()
        {
            if (!CanAddAnimationKey)
                return;
            var before = CaptureAnimationEdit();
            int frame = SelectedPoseClip.AddTimelineKey(AnimationInsertionTime);
            CommitAnimationEdit(before, frame);
        }

        internal void DeleteAnimationKey()
        {
            if (!CanEditAnimationKey || !SelectedPoseClip.CanDeleteKey(m_AnimationEditorFrame))
                return;
            var before = CaptureAnimationEdit();
            SelectedPoseClip.DeleteKey(m_AnimationEditorFrame);
            CommitAnimationEdit(before, Mathf.Min(m_AnimationEditorFrame, SelectedPoseClip.KeyCount - 1));
        }

        internal void SetAnimationRotate(bool rotate)
        {
            if (!AnimationControlsAvailable)
                return;
            m_SelectingAnimationHandles = false;
            if (m_AnimationEditorRotate != rotate)
                SetOllieHandleMode(rotate);
        }

        internal void ToggleAnimationPlayback()
        {
            if (!AnimationControlsAvailable)
                return;
            if (m_AnimationEditorPlay)
            {
                m_AnimationEditorPlay = false;
                m_AnimationPlaybackPaused = true;
                return;
            }

            if (!m_AnimationPlaybackPaused)
                SetAnimationClock(AnimationPlaybackStart);
            m_AnimationPlaybackPaused = false;
            m_AnimationEditorFrame = -1;
            m_AnimationEditorPlay = true;
            m_AnimationEditorHover = null;
        }

        private void AdvanceAnimationPlayback(float delta)
        {
            float start = AnimationPlaybackStart;
            float end = AnimationPlaybackEnd;
            float next = m_AnimationEditorClock + delta;
            if (next >= end)
            {
                if (m_AnimationLoop && end > start)
                    next = start + Mathf.Repeat(next - start, end - start);
                else
                {
                    next = end;
                    m_AnimationEditorPlay = false;
                }
            }
            SetAnimationClock(next);
        }

        internal void RequestAnimationExit() => m_RequestExit = true;

        private static bool AnimationHandAimsAtPanel()
        {
            var hand = InputManager.m_Instance.WandOnRight
                ? InputManager.ControllerName.Brush : InputManager.ControllerName.Wand;
            return SketchControlsScript.m_Instance?.IsControllerPointingAtPanel(hand) == true;
        }

        internal void SaveAnimation()
        {
            if (!AnimationEditActions.Save)
                return;
            string preference = m_SelectedAnimation switch
            {
                SkaterAnimation.Push => kPushPosePreference,
                SkaterAnimation.Idle => kIdlePosePreference,
                SkaterAnimation.BacksideAir => kBacksideAirPosePreference,
                SkaterAnimation.RockToFakie => kRockToFakiePosePreference,
                SkaterAnimation.TailTap => kTailTapPosePreference,
                _ => kOlliePosePreference,
            };
            PlayerPrefs.SetString(preference, JsonUtility.ToJson(SelectedPoseClip));
            PlayerPrefs.Save();
            CurrentAnimationHistory.SavedRevision = CurrentAnimationHistory.Revision;
        }

        private LineRenderer MakeOllieLine(string name, float widthMeters)
        {
            var lineObject = new GameObject(name) { layer = gameObject.layer };
            lineObject.transform.SetParent(m_AnimationEditorVisuals.transform, false);
            var line = lineObject.AddComponent<LineRenderer>();
            line.widthMultiplier = widthMeters * kMeter;
            line.sharedMaterial = m_OllieHandleMaterial;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.allowOcclusionWhenDynamic = false;
            return line;
        }

        private TextMeshPro CreateAnimationPoleLabel(SkaterPoseTarget target)
        {
            string name = kSkaterPoseTargetNames[(int)target];
            var labelObject = new GameObject(name + " label") { layer = gameObject.layer };
            var label = labelObject.AddComponent<TextMeshPro>();
            var rect = label.rectTransform;
            rect.SetParent(m_AnimationEditorVisuals.transform, false);
            rect.sizeDelta = new Vector2(0.7f, 0.7f);
            bool front = IsFrontAnimationPole(target);
            rect.pivot = new Vector2(front ? 1f : 0f, 0.5f);
            label.alignment = front ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
            label.color = kAnimationPoleColor;
            label.fontSize = 1.35f;
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.text = front ? "L" : "R";

            if (m_AnimationPoleLabelMaterial == null)
            {
                var overlay = Resources.Load<Material>("Brushes/Basic/Transition/TransitionOverlayText");
                if (overlay != null && label.fontSharedMaterial != null)
                {
                    m_AnimationPoleLabelMaterial = new Material(label.fontSharedMaterial)
                        { shader = overlay.shader, renderQueue = (int)RenderQueue.Overlay + 2 };
                    m_AnimationPoleLabelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
                    m_AnimationPoleLabelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.14f);
                }
            }
            if (m_AnimationPoleLabelMaterial != null)
                label.fontSharedMaterial = m_AnimationPoleLabelMaterial;
            label.renderer.shadowCastingMode = ShadowCastingMode.Off;
            label.renderer.receiveShadows = false;
            label.renderer.allowOcclusionWhenDynamic = false;
            return label;
        }

        private static Vector3[] MakeOllieHandle(int points)
        {
            var shape = new Vector3[points];
            for (int i = 0; i < points; ++i)
            {
                float angle = 2f * Mathf.PI * i / points;
                shape[i] = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0f) * (0.066f * kMeter);
            }
            return shape;
        }

        private void SetOllieHandleMode(bool rotate)
        {
            m_AnimationEditorRotate = rotate;
            for (int i = 0; i < m_OllieHandles.Length; ++i)
            {
                var target = (SkaterPoseTarget)i;
                var shape = target switch
                {
                    SkaterPoseTarget.FrontKnee or SkaterPoseTarget.BackKnee => kAnimationKneeHandle,
                    SkaterPoseTarget.FrontElbow or SkaterPoseTarget.BackElbow => kAnimationElbowHandle,
                    _ => RotatesOllieTarget(target) ? kOllieRotateHandle : kOllieMoveHandle,
                };
                m_OllieHandles[i].positionCount = shape.Length;
                m_OllieHandles[i].SetPositions(shape);
            }
        }

        private static bool IsAnimationPole(SkaterPoseTarget target) =>
            target is SkaterPoseTarget.FrontElbow or SkaterPoseTarget.BackElbow or
                SkaterPoseTarget.FrontKnee or SkaterPoseTarget.BackKnee;

        private static bool IsFrontAnimationPole(SkaterPoseTarget target) =>
            target is SkaterPoseTarget.FrontElbow or SkaterPoseTarget.FrontKnee;

        private bool RotatesOllieTarget(SkaterPoseTarget joint) => m_AnimationEditorRotate && !IsAnimationPole(joint);

        private DrivenLimb AnimationPoleLimb(SkaterPoseTarget target) => target switch
        {
            SkaterPoseTarget.FrontElbow => m_AvatarFrontArm,
            SkaterPoseTarget.BackElbow => m_AvatarBackArm,
            SkaterPoseTarget.FrontKnee => m_AvatarFrontLeg,
            SkaterPoseTarget.BackKnee => m_AvatarBackLeg,
            _ => null,
        };

        private Vector3 AnimationTargetPosition(SkaterPoseTarget joint) =>
            AnimationPoleLimb(joint)?.PolePosition ?? AnimationTargetTransform(joint).position;

        private Transform AnimationTargetTransform(SkaterPoseTarget joint) => joint switch
        {
            SkaterPoseTarget.FrontHand => m_AvatarFrontArm.End,
            SkaterPoseTarget.BackHand => m_AvatarBackArm.End,
            SkaterPoseTarget.FrontFoot => m_AvatarFrontLeg.End,
            SkaterPoseTarget.BackFoot => m_AvatarBackLeg.End,
            SkaterPoseTarget.Head => m_AvatarHead,
            SkaterPoseTarget.Torso => m_AvatarChest,
            SkaterPoseTarget.Pelvis => m_AvatarHips,
            _ => m_BoardVisuals,
        };

        private Vector3 AnimationHandleOffsetMotion(SkaterPoseTarget joint, Vector3 worldMotion) =>
            AnimationTargetSpace(joint).InverseTransformVector(
                AnimationPoleLimb(joint)?.PoleOffsetMotion(worldMotion) ?? worldMotion);

        private Transform AnimationTargetSpace(SkaterPoseTarget joint) =>
            joint is SkaterPoseTarget.FrontFoot or SkaterPoseTarget.BackFoot ? m_BoardVisuals : m_Model;

        private bool UpdateAnimationStageGrip(Transform leftHand, Transform rightHand)
        {
            if (PanelManager.m_Instance?.IsAnimationPanelBeingGrabbed == true)
            {
                m_AnimationGripStart = default;
                m_GrippingAnimationStage = false;
                return true;
            }

            var left = LeftController;
            var right = RightController;
            var hands = (Left: left.IsTrackedObjectValid && left.GetControllerGrip() ? (Vector3?)leftHand.position : null,
                Right: right.IsTrackedObjectValid && right.GetControllerGrip() ? (Vector3?)rightHand.position : null);
            m_GrippingAnimationStage = hands.Left.HasValue || hands.Right.HasValue;
            if (!m_GrippingAnimationStage)
            {
                m_AnimationGripStart = default;
                return false;
            }

            const float minimumDistance = 0.08f * kMeter;
            bool changedHands = hands.Left.HasValue != m_AnimationGripStart.Left.HasValue ||
                hands.Right.HasValue != m_AnimationGripStart.Right.HasValue;
            bool gainedSeparation = hands.Left.HasValue && hands.Right.HasValue &&
                m_AnimationGripStart.Left.HasValue && m_AnimationGripStart.Right.HasValue &&
                Vector3.Distance(m_AnimationGripStart.Left.Value, m_AnimationGripStart.Right.Value) < minimumDistance &&
                Vector3.Distance(hands.Left.Value, hands.Right.Value) >= minimumDistance;
            if (changedHands || gainedSeparation)
            {
                m_AnimationStageAtGrip = m_AnimationStage;
                m_AnimationGripStart = hands;
            }
            else
            {
                var placement = AdjustAnimationStage(m_AnimationStageAtGrip, m_AnimationGripStart, hands, m_AnimationStage.rotation);
                if (placement != m_AnimationStage)
                {
                    m_AnimationStage = placement;
                    App.Scene.StoreAnimationSkater(placement);
                }
            }
            return true;
        }

        internal static TrTransform AdjustAnimationStage(TrTransform start,
            (Vector3? Left, Vector3? Right) before, (Vector3? Left, Vector3? Right) now, Quaternion currentYaw)
        {
            if (before.Left.HasValue && before.Right.HasValue && now.Left.HasValue && now.Right.HasValue)
            {
                Vector3 originalSpan = before.Right.Value - before.Left.Value;
                Vector3 span = now.Right.Value - now.Left.Value;
                Vector3 originalMidpoint = (before.Left.Value + before.Right.Value) * 0.5f;
                Vector3 midpoint = (now.Left.Value + now.Right.Value) * 0.5f;
                const float minSpan = 0.08f * kMeter;
                float scale = originalSpan.magnitude >= minSpan
                    ? Mathf.Clamp(start.scale * span.magnitude / originalSpan.magnitude, 0.25f, 2.5f) : start.scale;

                Vector3 originalHorizontal = Vector3.ProjectOnPlane(originalSpan, Vector3.up);
                Vector3 horizontal = Vector3.ProjectOnPlane(span, Vector3.up);
                Quaternion yaw = originalHorizontal.sqrMagnitude >= minSpan * minSpan &&
                    horizontal.sqrMagnitude >= minSpan * minSpan
                    ? Quaternion.AngleAxis(Vector3.SignedAngle(originalHorizontal, horizontal, Vector3.up), Vector3.up) * start.rotation
                    : currentYaw;
                Quaternion turn = yaw * Quaternion.Inverse(start.rotation);
                return TrTransform.TRS(midpoint + turn * (start.translation - originalMidpoint) * (scale / start.scale), yaw, scale);
            }

            if (now.Left.HasValue && before.Left.HasValue)
                start.translation += now.Left.Value - before.Left.Value;
            else if (now.Right.HasValue && before.Right.HasValue)
                start.translation += now.Right.Value - before.Right.Value;
            return start;
        }

        private void UpdateAnimationEditorInput(bool trigger, bool triggerDown, bool previewPressed, bool modePressed,
            bool close)
        {
            if (close)
            {
                RequestAnimationExit();
                return;
            }

            var input = InputManager.m_Instance;
            Transform brush = input.GetBrushControllerAttachPoint();
            Transform wand = input.GetWandControllerAttachPoint();
            Transform leftHand = input.WandOnRight ? brush : wand;
            Transform rightHand = input.WandOnRight ? wand : brush;
            var left = LeftController;
            if (UpdateAnimationStageGrip(leftHand, rightHand))
            {
                FinishAnimationDrag();
                CancelAnimationSelectionBox();
                m_AnimationEditorHover = null;
                return;
            }
            bool pointingAtPanel = !IsManipulatingRotation && AnimationHandAimsAtPanel();
            if (!left.IsTrackedObjectValid || pointingAtPanel)
                CancelAnimationSelectionBox();
            if (!left.IsTrackedObjectValid || !trigger || pointingAtPanel)
                FinishAnimationDrag();

            if (m_SelectionBoxStart.HasValue)
            {
                UpdateAnimationSelectionBox(new Ray(leftHand.position, leftHand.forward), trigger);
                return;
            }

            float horizontal = ReadStick(XRNode.LeftHand, left).x;
            if (Mathf.Abs(horizontal) < 0.30f)
                m_AnimationEditorStickLatched = false;
            float selector = ReadStick(XRNode.RightHand, RightController).x;
            if (Mathf.Abs(selector) < 0.30f)
                m_AnimationSelectorLatched = false;
            if (!m_AnimationEditorGrab.HasValue)
            {
                if (!m_AnimationSelectorLatched && Mathf.Abs(selector) > 0.65f)
                {
                    m_AnimationSelectorLatched = true;
                    StepAnimation(selector > 0f ? 1 : -1);
                }
                if (!m_AnimationEditorStickLatched && Mathf.Abs(horizontal) > 0.65f)
                {
                    m_AnimationEditorStickLatched = true;
                    StepAnimationKey(horizontal > 0f ? 1 : -1);
                }
                if (previewPressed)
                    ToggleAnimationPlayback();
                if (modePressed)
                    SetAnimationRotate(!m_AnimationEditorRotate);
            }

            if (m_AnimationEditorPlay)
            {
                AdvanceAnimationPlayback(Time.unscaledDeltaTime);
                return;
            }

            if (m_AnimationEditorFrame < 0 || !left.IsTrackedObjectValid || pointingAtPanel)
                return;

            if (m_AnimationEditorGrab is SkaterPoseTarget grabbed)
            {
                if (m_AnimationSelection.Count > 1)
                {
                    ApplyAnimationGroupDrag(leftHand);
                    return;
                }

                Transform space = AnimationTargetSpace(grabbed);
                var next = m_AnimationEditorStartOffset;
                if (m_AnimationGrabAxis is int axis)
                    next = ApplyAnimationGizmo(grabbed, axis, leftHand);
                else if (RotatesOllieTarget(grabbed))
                {
                    Quaternion delta = AnimationDragRotation(leftHand);
                    next.Rotation = Quaternion.Inverse(space.rotation) * delta * space.rotation * next.Rotation;
                }
                else
                {
                    next.Position += AnimationHandleOffsetMotion(grabbed, leftHand.position - m_AnimationEditorStartHand);
                    next.Position = Vector3.ClampMagnitude(next.Position, 1.25f);
                }
                if (grabbed == SkaterPoseTarget.Board && m_AnimationBoardPivot is int truck && RotatesOllieTarget(grabbed))
                {
                    float weight = PreviewContextKeyWeight;
                    Quaternion rolling = weight < 1f ? PreviewRollingOffset(grabbed).Rotation : Quaternion.identity;
                    next = RotateBoardAroundTruck(m_AnimationEditorStartOffset, next.Rotation, truck, weight, rolling);
                }

                var old = SelectedPoseClip.Get(m_AnimationEditorFrame, grabbed);
                if (next.Position != old.Position || next.Rotation != old.Rotation)
                {
                    SelectedPoseClip.Set(m_AnimationEditorFrame, grabbed, next);
                }
                return;
            }

            if (!triggerDown)
                return;

            if (m_SelectingAnimationHandles)
            {
                BeginAnimationSelectionBox(new Ray(leftHand.position, leftHand.forward));
                return;
            }

            var hovered = m_AnimationHoverTruck.HasValue ? SkaterPoseTarget.Board :
                IsAnimationGizmoHovered && m_AnimationSelection.Count > 0 ? m_AnimationSelection[0] : m_AnimationEditorHover;
            if (hovered is SkaterPoseTarget target)
            {
                if (m_AnimationHoverTruck.HasValue || !m_AnimationSelection.Contains(target))
                {
                    m_AnimationSelection.Clear();
                    m_AnimationSelection.Add(target);
                }
                if (m_AnimationHoverTruck.HasValue || !IsAnimationGizmoHovered)
                    m_AnimationBoardPivot = m_AnimationHoverTruck;
                m_AnimationEditorGrab = target;
                m_AnimationEditorStartHand = leftHand.position;
                m_AnimationEditorStartRotation = leftHand.rotation;
                m_AnimationEditorStartOffset = SelectedPoseClip.Get(m_AnimationEditorFrame, target);
                m_AnimationDragStart = CaptureAnimationEdit();
                BeginAnimationGizmoDrag(new Ray(leftHand.position, leftHand.forward));
                if (m_AnimationSelection.Count > 1)
                    BeginAnimationGroupDrag();
            }
        }

        private void CreateAnimationCopingReference()
        {
            var coping = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            coping.name = "Animation coping reference";
            coping.layer = gameObject.layer;
            coping.transform.SetParent(m_AnimationEditorVisuals.transform, false);
            var collider = coping.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            var renderer = coping.GetComponent<MeshRenderer>();
            var shader = Resources.Load<Shader>("SkaterAvatar/PunkSkaterSurface");
            m_AnimationCopingMaterial = shader != null ? new Material(shader) :
                new Material(Resources.Load<Material>("SkaterSurface"));
            m_AnimationCopingMaterial.color = new Color(0.78f, 0.81f, 0.86f, 1f);
            m_AnimationCopingMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            renderer.sharedMaterial = m_AnimationCopingMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            coping.SetActive(false);
            m_AnimationCopingReference = coping.transform;

            var ramp = new GameObject("Animation transition reference", typeof(MeshFilter), typeof(MeshRenderer))
                { layer = gameObject.layer };
            ramp.transform.SetParent(m_AnimationEditorVisuals.transform, false);
            m_AnimationRampMesh = new Mesh { name = "Preview transition section" };
            ramp.GetComponent<MeshFilter>().sharedMesh = m_AnimationRampMesh;
            m_AnimationRampMaterial = new Material(m_AnimationCopingMaterial) { color = new Color(0.36f, 0.34f, 0.32f, 1f) };
            var rampRenderer = ramp.GetComponent<MeshRenderer>();
            rampRenderer.sharedMaterial = m_AnimationRampMaterial;
            rampRenderer.shadowCastingMode = ShadowCastingMode.Off;
            rampRenderer.receiveShadows = false;
            ramp.SetActive(false);
            m_AnimationRampReference = ramp.transform;
            m_AnimationRampNormal = Vector3.zero;
        }

        internal static Vector3 AnimationRampProfile(float lipAngle, float downhillAngle, float radius) =>
            radius * new Vector3(0f, Mathf.Cos(lipAngle) - Mathf.Cos(downhillAngle),
                Mathf.Sin(downhillAngle) - Mathf.Sin(lipAngle));

        internal static Pose PreviewRampRidePose(Vector3 lipNormal, float run, bool noseUphill)
        {
            float lipAngle = Vector3.Angle(Vector3.up, lipNormal) * Mathf.Deg2Rad;
            float arcLength = lipAngle * kPreviewRampRadius;
            float angle = Mathf.Max(0f, lipAngle - run / kPreviewRampRadius);
            Vector3 up = new(0f, Mathf.Cos(angle), -Mathf.Sin(angle));
            Vector3 facing = Vector3.Cross(Vector3.right, up);
            Vector3 position = AnimationRampProfile(lipAngle, angle, kPreviewRampRadius);
            position += Vector3.back * Mathf.Max(0f, run - arcLength);

            // The board spans a chord of the curved face. The axle midpoint sits inside the wheel-center arc.
            float axleRadius = kPreviewRampRadius - kBoardWheelRadius;
            float chordRadius = Mathf.Sqrt(axleRadius * axleRadius - kTruckAxleOffset * kTruckAxleOffset);
            position += up * (kPreviewRampRadius - chordRadius - kWheelAxleHeight);
            var pose = new Pose(position, Quaternion.LookRotation(noseUphill ? facing : -facing, up));
            return FitPreviewRampBoard(pose, SkaterPoseOffset.Identity, lipNormal, settle: 1f);
        }

        internal static float PreviewRampWheelHeight(float z, Vector3 lipNormal)
        {
            float centerY = kPreviewRampRadius * lipNormal.y;
            float centerZ = kPreviewRampRadius * lipNormal.z;
            if (z <= centerZ)
                return centerY - kPreviewRampRadius + kBoardWheelRadius;
            float wheelRadius = kPreviewRampRadius - kBoardWheelRadius;
            if (z <= kBoardWheelRadius * lipNormal.z)
            {
                float along = z - centerZ;
                return centerY - Mathf.Sqrt(Mathf.Max(0f, wheelRadius * wheelRadius - along * along));
            }

            // At the lip, a wheel rolls around the edge of the face.
            return z < kBoardWheelRadius
                ? Mathf.Sqrt(Mathf.Max(0f, kBoardWheelRadius * kBoardWheelRadius - z * z))
                : float.NegativeInfinity;
        }

        internal static Pose FitPreviewRampBoard(Pose pose, SkaterPoseOffset board, Vector3 lipNormal, float settle = 0f)
        {
            Vector3 center = pose.position + pose.rotation * board.Position;
            Quaternion rotation = pose.rotation * board.Rotation;
            float lift = float.NegativeInfinity;
            for (int truck = 0; truck < 2; ++truck)
            {
                Vector3 axle = center + rotation * TruckAxlePosition(truck);
                Vector3 side = rotation * (Vector3.right * kBoardWheelOffset);
                CheckWheel(axle - side);
                CheckWheel(axle + side);
            }

            if (float.IsFinite(lift))
                pose.position.y += lift > 0f ? lift : lift * settle;
            return pose;

            void CheckWheel(Vector3 wheel)
            {
                if (Mathf.Abs(wheel.x) <= kPreviewRampHalfWidth)
                    lift = Mathf.Max(lift, PreviewRampWheelHeight(wheel.z, lipNormal) - wheel.y);
            }
        }

        private void ShapeAnimationRampReference(Vector3 normal, float runout)
        {
            // The last row adds flat ground beyond the curved section.
            const int rows = 30;
            var vertices = new Vector3[rows * 2];
            var uv = new Vector2[vertices.Length];
            var indices = new int[(rows - 1) * 6];
            float angle = Vector3.Angle(Vector3.up, normal) * Mathf.Deg2Rad;
            for (int row = 0; row < rows; ++row)
            {
                float fraction = Mathf.Min(1f, row / (float)(rows - 2));
                int left = row * 2;
                Vector3 profile = AnimationRampProfile(angle, angle * (1f - fraction), kPreviewRampRadius);
                if (row == rows - 1)
                    profile += Vector3.back * runout;
                vertices[left] = profile - Vector3.right * kPreviewRampHalfWidth;
                vertices[left + 1] = profile + Vector3.right * kPreviewRampHalfWidth;
                float length = row == rows - 1 ? angle * kPreviewRampRadius + runout : angle * kPreviewRampRadius * fraction;
                uv[left] = new Vector2(0f, length);
                uv[left + 1] = new Vector2(1f, length);

                if (row == rows - 1)
                    continue;
                int triangle = row * 6;
                indices[triangle] = left;
                indices[triangle + 1] = left + 1;
                indices[triangle + 2] = left + 2;
                indices[triangle + 3] = left + 1;
                indices[triangle + 4] = left + 3;
                indices[triangle + 5] = left + 2;
            }
            m_AnimationRampMesh.vertices = vertices;
            m_AnimationRampMesh.uv = uv;
            m_AnimationRampMesh.triangles = indices;
            m_AnimationRampMesh.RecalculateNormals();
            m_AnimationRampNormal = normal;
            m_AnimationRampRunout = runout;
        }

        private void UpdateAnimationCopingReference()
        {
            if (m_AnimationCopingReference == null)
                return;
            bool visible = PreviewingCopingStall || PreviewingBacksideAir;
            if (m_AnimationCopingReference.gameObject.activeSelf != visible)
            {
                m_AnimationCopingReference.gameObject.SetActive(visible);
                m_AnimationRampReference.gameObject.SetActive(visible);
            }
            if (!visible)
                return;

            Vector3 rampNormal = PreviewRampNormal;
            Vector2 context = AnimationLeadPadding;
            float arcLength = Vector3.Angle(Vector3.up, rampNormal) * Mathf.Deg2Rad * kPreviewRampRadius;
            float runout = Mathf.Max(0.25f, kPreviewApproachRun + kPreviewRollSpeed * Mathf.Max(context.x, context.y) +
                kTruckAxleOffset - arcLength);
            if (rampNormal != m_AnimationRampNormal || !Mathf.Approximately(runout, m_AnimationRampRunout))
                ShapeAnimationRampReference(rampNormal, runout);
            m_AnimationRampReference.SetPositionAndRotation(m_AnimationStage.translation, m_AnimationStage.rotation);
            m_AnimationRampReference.localScale = Vector3.one * (m_AnimationStage.scale * kMeter);

            // The top of the tube is the fixed contact point while the timeline is scrubbed.
            m_AnimationCopingReference.SetPositionAndRotation(
                m_AnimationStage * (Vector3.down * (kPreviewCopingRadius * kMeter)),
                m_AnimationStage.rotation * Quaternion.Euler(0f, 0f, 90f));
            m_AnimationCopingReference.localScale = new Vector3(2f * kPreviewCopingRadius, 0.65f, 2f * kPreviewCopingRadius) *
                (m_AnimationStage.scale * kMeter);
        }

        private Pose PreviewRampTrickPose()
        {
            var clip = SelectedPoseClip;
            float time = m_AnimationEditorClock;
            Vector3 normal = PreviewRampNormal;
            if (m_SelectedAnimation == SkaterAnimation.RockToFakie)
                return PreviewLiveRock(clip, time - clip.Start + clip.RockBlendTiming.x);

            bool air = PreviewingBacksideAir;
            if (time < clip.Start)
            {
                float run = (air ? kPreviewAirLaunchRun : kPreviewApproachRun) + kPreviewRollSpeed * (clip.Start - time);
                return PreviewRampRidePose(normal, run, noseUphill: air);
            }
            if (time > clip.Duration)
                return PreviewRampRidePose(normal, kPreviewReentryRun + kPreviewRollSpeed * (time - clip.Duration), noseUphill: false);

            if (!air)
                return PreviewCopingStallPose(CopingMove.TailStall, m_AnimationEditorTime);

            float phase = AirProgress;
            var takeoff = PreviewRampRidePose(normal, kPreviewAirLaunchRun, noseUphill: true);
            var reentry = PreviewRampRidePose(normal, kPreviewReentryRun, noseUphill: false);
            float arc = 4f * phase * (1f - phase);
            Vector3 position = Vector3.Lerp(takeoff.position, reentry.position, phase) + new Vector3(0f, 0.76f, 0.14f) * arc;
            var rotation = AirBoardRotation(phase, takeoff.rotation * Vector3.up, takeoff.rotation, AirPoseSpin, AirPoseIntensityValue);
            float land = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.78f, 1f, phase));
            return new Pose(position, Quaternion.Slerp(rotation, reentry.rotation, land));
        }

        private (Vector3 Position, Quaternion Rotation) AnimationPreviewTransform()
        {
            if (PreviewingCopingStall || PreviewingBacksideAir)
            {
                var pose = FitPreviewRampBoard(PreviewRampTrickPose(), AnimationOffset(SkaterPoseTarget.Board),
                    PreviewRampNormal, settle: 1f - PreviewContextKeyWeight);
                return (m_AnimationStage * (pose.position * kMeter), m_AnimationStage.rotation * pose.rotation);
            }

            float push = m_SelectedAnimation == SkaterAnimation.Push ? m_AnimationEditorTime : 0f;
            float ollie = PreviewingOllie ? OllieProgress : 0f;
            float arc = 4f * ollie * (1f - ollie);
            Vector3 travel = new(0f, 0.44f * arc, 0.38f * ollie + 0.58f * push);
            Quaternion rotation = Quaternion.Euler(OlliePitch(ollie, 1f), 0f, 0f);
            float time = m_AnimationEditorClock;
            var clip = SelectedPoseClip;
            if (!clip.IsCoreTime(time))
            {
                float extension = time < clip.Start ? time - clip.Start : time - clip.Duration;
                travel += Vector3.forward * (kPreviewRollSpeed * extension);
                rotation = Quaternion.Slerp(Quaternion.identity, rotation, PreviewContextKeyWeight);
            }

            return (m_AnimationStage * (travel * kMeter), m_AnimationStage.rotation * rotation);
        }

        private void PoseAnimationPreview()
        {
            var pose = AnimationPreviewTransform();
            m_Model.localScale = Vector3.one * (m_AnimationStage.scale * kMeter);
            m_Model.SetPositionAndRotation(pose.Position, pose.Rotation);
            PoseRider(m_SelectedAnimation == SkaterAnimation.Push ? m_AnimationEditorTime : 0f);
            if (PreviewingCopingStall || PreviewingBacksideAir)
            {
                float time = m_AnimationEditorClock - SelectedPoseClip.Start;
                float direction = PreviewingBacksideAir ? 1f : PreviewCopingMove == CopingMove.RockToFakie ? 1f : -1f;
                if (PreviewingCopingStall)
                    time = (SelectedPoseClip.Duration - SelectedPoseClip.Start) * 0.5f -
                        Mathf.Abs(time - (SelectedPoseClip.Duration - SelectedPoseClip.Start) * 0.5f);
                m_WheelAngle = AdvanceWheelAngle(0f, direction * kPreviewRollSpeed, time);
            }
            UpdateSkateboardTrucks(0f);
            UpdateAnimationCopingReference();
        }

        private void UpdateAnimationEditorPreview()
        {
            UpdateOnionSkins();
            PoseAnimationPreview();
            UpdateSkeletonOverlay();

            var input = InputManager.m_Instance;
            Transform leftHand = input.WandOnRight ? input.GetBrushControllerAttachPoint() : input.GetWandControllerAttachPoint();
            var ray = new Ray(leftHand.position, leftHand.forward);
            var left = LeftController;
            bool showHandles = !m_AnimationEditorPlay && m_AnimationEditorFrame >= 0;
            bool aim = showHandles && !m_GrippingAnimationStage && left.IsTrackedObjectValid &&
                (IsManipulatingRotation || !AnimationHandAimsAtPanel());
            m_AnimationEditorRay.enabled = aim;
            SkaterPoseTarget? oldHover = m_AnimationEditorHover;
            int? oldAxis = m_AnimationHoverAxis;
            bool oldTrackball = m_AnimationHoverTrackball;
            int? oldTruck = m_AnimationHoverTruck;
            m_AnimationEditorHover = m_AnimationEditorGrab;
            float reach = 4.5f * kMeter;
            float best = float.PositiveInfinity;
            Transform head = ViewpointScript.Head;
            Camera camera = App.VrSdk.GetVrCamera();
            DrawAnimationSelectionBox(camera);
            Rect selectionBox = m_SelectionBoxDragging ? SelectionRectangle(m_SelectionBoxStart.Value, m_SelectionBoxEnd) : default;
            float handleScale = AnimationGizmoScale * (AnimationHandleSizePercent * 0.01f);
            UpdateAnimationGizmo(ray, showHandles, aim, handleScale, reach, head);
            if (m_AnimationHoverTruck.HasValue)
                m_AnimationEditorHover = SkaterPoseTarget.Board;
            else if (IsAnimationGizmoHovered)
                m_AnimationEditorHover = m_AnimationSelection[0];
            for (int i = 0; i < m_OllieHandles.Length; ++i)
            {
                var joint = (SkaterPoseTarget)i;
                var marker = m_OllieHandles[i];
                marker.enabled = showHandles;
                var (tether, label) = m_AnimationPoleVisuals[i];
                if (tether != null)
                {
                    tether.enabled = showHandles;
                    label.enabled = showHandles;
                }
                if (!showHandles)
                    continue;
                Vector3 target = AnimationTargetPosition(joint);
                marker.transform.SetPositionAndRotation(target, head.rotation);
                marker.transform.localScale = Vector3.one * handleScale;
                marker.widthMultiplier = 0.005f * kMeter * handleScale;
                if (tether != null)
                {
                    tether.SetPosition(0, AnimationPoleLimb(joint).Bend.position);
                    tether.SetPosition(1, target);
                    float labelSide = IsFrontAnimationPole(joint) ? -1f : 1f;
                    Vector3 labelOffset = (head.right * (labelSide * 0.076f) + head.up * 0.014f) *
                        (handleScale * kMeter);
                    label.transform.SetPositionAndRotation(target + labelOffset, head.rotation);
                }
                if (!aim || m_SelectionBoxDragging || m_AnimationEditorGrab.HasValue || IsAnimationGizmoHovered)
                    continue;
                float depth = Vector3.Dot(target - ray.origin, ray.direction);
                if (depth <= 0f || depth > reach)
                    continue;
                float distance = (ray.GetPoint(depth) - target).sqrMagnitude;
                float radius = handleScale * (0.074f * kMeter + 0.009f * depth);
                if (distance >= radius * radius || distance >= best)
                    continue;
                m_AnimationEditorHover = (SkaterPoseTarget)i;
                best = distance;
            }

            if (aim)
            {
                m_AnimationEditorRay.sharedMaterial = m_AnimationEditorHover.HasValue ? m_OllieSelectedMaterial : m_OllieHandleMaterial;
                m_AnimationEditorRay.SetPosition(0, ray.origin);
                m_AnimationEditorRay.SetPosition(1, AnimationLaserEnd(ray, reach));
            }
            if (aim && m_AnimationEditorHover.HasValue && !m_AnimationEditorGrab.HasValue &&
                (m_AnimationEditorHover != oldHover || oldAxis != m_AnimationHoverAxis ||
                    oldTrackball != m_AnimationHoverTrackball || oldTruck != m_AnimationHoverTruck) &&
                left is UnityXRControllerInfo controller)
                controller.SendHapticImpulse(0.38f, 0.035f);
            for (int i = 0; i < m_OllieHandles.Length; ++i)
            {
                var label = m_AnimationPoleVisuals[i].Label;
                var joint = (SkaterPoseTarget)i;
                bool highlighted = m_SelectionBoxDragging ? InsideSelectionBox(camera, selectionBox, joint)
                    : m_AnimationEditorHover == joint || m_AnimationSelection.Contains(joint);
                m_OllieHandles[i].sharedMaterial = highlighted ? m_OllieSelectedMaterial
                    : label != null ? m_AnimationPoleMaterial : m_OllieHandleMaterial;
                if (label != null)
                {
                    Color color = highlighted ? m_OllieSelectedMaterial.color : kAnimationPoleColor;
                    if (label.color != color)
                        label.color = color;
                }
            }

            string axisLabel = (m_AnimationGrabAxis ?? m_AnimationHoverAxis) is int selectedAxis
                ? $" {kAnimationAxisNames[selectedAxis]}" : "";
            if (m_AnimationDragRing)
                axisLabel += $" {m_AnimationDragAngle:0}°";
            string hoverLabel = "";
            if (showHandles)
            {
                if (m_SelectingAnimationHandles)
                    hoverLabel = $"{m_AnimationSelection.Count} selected";
                else if (m_AnimationSelection.Count > 1)
                    hoverLabel = $"{m_AnimationSelection.Count} selected  ·  {(m_AnimationEditorRotate ? "Rotate" : "Move")}{axisLabel}";
                else if (m_AnimationHoverTruck is int truck)
                    hoverLabel = truck == 0 ? "Rear truck" : "Front truck";
                else if ((m_AnimationEditorHover ?? AnimationGizmoTarget) is SkaterPoseTarget selected && !IsAnimationPole(selected))
                    hoverLabel = $"{kSkaterPoseTargetNames[(int)selected]}  ·  {(RotatesOllieTarget(selected) ? "Rotate" : "Move")}{axisLabel}";
            }
            m_AnimationEditorTitle.UpdateStatus(hoverLabel);
        }
    }
}
