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
        private static readonly SkaterAnimation[] kAnimationOrder =
            { SkaterAnimation.Ollie, SkaterAnimation.Push, SkaterAnimation.Idle, SkaterAnimation.BacksideAir };
        internal const float IdleCycleSeconds = 2.6f;
        private static readonly string[] kSkaterPoseTargetNames =
            { "Front hand", "Back hand", "Front foot", "Back foot", "Head", "Torso", "Pelvis", "Board",
                "Front elbow", "Back elbow", "Front knee", "Back knee" };

        private SkaterPoseClip m_OlliePoseClip;
        private SkaterPoseClip m_PushPoseClip;
        private SkaterPoseClip m_IdlePoseClip;
        private SkaterPoseClip m_BacksideAirPoseClip;
        private SkaterAnimation m_SelectedAnimation;
        private float m_PosePushProgress;
        private bool m_PoseSwitch;
        private bool m_IdlePoseAvailable;
        private bool m_EditingAnimation;
        private bool m_AnimationEditorPlay;
        private bool m_AnimationEditorRotate;
        private bool m_AnimationEditorStickLatched;
        private bool m_AnimationSelectorLatched;
        private bool m_AnimationEditorDirty;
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
        private TrTransform m_AnimationStageAtGrip;
        private (Vector3? Left, Vector3? Right) m_AnimationGripStart;
        private bool m_GrippingAnimationStage;
        private GameObject m_AnimationEditorVisuals;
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
        private float IdlePhase => m_EditingAnimation ? Mathf.Repeat(m_AnimationEditorTime, 1f)
            : Mathf.Repeat(Time.time / IdleCycleSeconds, 1f);

        private SkaterPoseClip SelectedPoseClip => m_SelectedAnimation switch
        {
            SkaterAnimation.Push => m_PushPoseClip,
            SkaterAnimation.Idle => m_IdlePoseClip,
            SkaterAnimation.BacksideAir => m_BacksideAirPoseClip,
            _ => m_OlliePoseClip,
        };

        private void LoadAnimationClips()
        {
            m_OlliePoseClip = SkaterPoseClip.Load(PlayerPrefs.GetString(kOlliePosePreference));
            m_PushPoseClip = SkaterPoseClip.Load(PlayerPrefs.GetString(kPushPosePreference), SkaterAnimation.Push);
            m_IdlePoseClip = SkaterPoseClip.Load(PlayerPrefs.GetString(kIdlePosePreference), SkaterAnimation.Idle);
            m_BacksideAirPoseClip = SkaterPoseClip.Load(PlayerPrefs.GetString(kBacksideAirPosePreference), SkaterAnimation.BacksideAir);
        }

        private SkaterPoseOffset AnimationOffset(SkaterPoseTarget joint)
        {
            if (m_OlliePoseClip == null)
                return SkaterPoseOffset.Identity;
            if (m_EditingAnimation)
                return m_AnimationEditorPlay || m_AnimationEditorFrame < 0
                    ? SelectedPoseClip.SampleSeconds(m_AnimationEditorClock, joint)
                    : SelectedPoseClip.Get(m_AnimationEditorFrame, joint);

            var idle = m_IdlePoseAvailable && m_IdlePoseClip != null
                ? SampleRidingPose(m_IdlePoseClip, IdlePhase, joint) : SkaterPoseOffset.Identity;
            if (m_BacksideAirPoseClip != null && PosingAir && AirPoseSpin == kBacksideAirSpin)
                return m_BacksideAirPoseClip.Sample(AirProgress, joint);
            if (m_OllieCharge > 0f && m_OllieTrigger > 0)
            {
                float charge = Mathf.Clamp01(OlliePoseCharge / kOllieMaxCharge);
                float phase = Mathf.Lerp(SkaterPoseClip.OllieTimes[0], 0f, charge);
                return SkaterPoseOffset.Blend(idle, m_OlliePoseClip.Sample(phase, joint),
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.15f, charge)));
            }
            if (m_OllieDirection > 0f && m_OllieTime > 0f)
                return m_OlliePoseClip.Sample(OllieProgress, joint);
            if (m_OllieDirection > 0f && m_OllieLanding > 0f)
            {
                float phase = 1f + 0.25f * OllieLandingProgress;
                return SkaterPoseOffset.Blend(idle, m_OlliePoseClip.Sample(phase, joint),
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.05f, m_OllieLanding)));
            }
            if (m_PushPoseClip != null && m_PosePushProgress > 0f)
            {
                float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.11f, m_PosePushProgress))
                    * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 0.88f, m_PosePushProgress));
                return SkaterPoseOffset.Blend(idle, SampleRidingPose(m_PushPoseClip, m_PosePushProgress, joint), weight);
            }
            return idle;
        }

        private SkaterPoseOffset SampleRidingPose(SkaterPoseClip clip, float phase, SkaterPoseTarget target)
        {
            if (!m_PoseSwitch)
                return clip.Sample(phase, target);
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
            return clip.Sample(phase, mirrored).RideSwitch();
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
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (forward == Vector3.zero)
                forward = Vector3.forward;
            Vector3 origin = head.position + (2.25f * forward - 0.73f * Vector3.up) * kMeter;
            Quaternion yaw = Quaternion.LookRotation(Vector3.Cross(Vector3.up, forward), Vector3.up);
            m_AnimationStage = TrTransform.TR(origin, yaw);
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

            m_AnimationEditorTitle = new HeadsetStatusHud(head, gameObject.layer, "Animation target", new Vector3(0f, 0.30f, 1.05f));
            LoadOnionSkinPreferences();
        }

        private void CloseAnimationEditor()
        {
            if (!m_EditingAnimation)
                return;

            SaveAnimationKeyframe();
            m_EditingAnimation = m_AnimationEditorPlay = false;
            m_AnimationEditorGrab = m_AnimationEditorHover = null;
            m_AnimationEditorTitle?.Dispose();
            DisposeOnionSkins();
            m_AnimationEditorVisuals.SetActive(false);
            Destroy(m_AnimationEditorVisuals);
            Destroy(m_OllieHandleMaterial);
            Destroy(m_OllieSelectedMaterial);
            Destroy(m_AnimationPoleMaterial);
            Destroy(m_AnimationPoleTetherMaterial);
            Destroy(m_AnimationPoleLabelMaterial);
            m_AnimationPoleLabelMaterial = null;
        }

        internal (SkaterAnimation Animation, int Frame, bool Playing, bool Rotate, bool CanEdit, int Revision) AnimationStatus =>
            (m_SelectedAnimation, m_AnimationEditorFrame, m_AnimationEditorPlay, m_AnimationEditorRotate,
                AnimationControlsAvailable, m_AnimationTimingRevision);

        internal SkaterPoseClip EditorPoseClip => m_EditingAnimation ? SelectedPoseClip : null;
        internal float AnimationClock => m_AnimationEditorClock;

        private bool AnimationControlsAvailable =>
            m_EditingAnimation && !m_AnimationEditorGrab.HasValue && !m_GrippingAnimationStage;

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

            SaveAnimationKeyframe();
            m_SelectedAnimation = animation;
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

        internal void SeekAnimationTime(float normalizedTime)
        {
            if (!AnimationControlsAvailable)
                return;
            var clip = SelectedPoseClip;
            float seconds = clip.Duration * normalizedTime;
            int key = clip.NearestKey(seconds);
            if (clip.NearKey(key, seconds))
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
            m_AnimationEditorTime = SelectedPoseClip.PreviewPhase(seconds);
        }

        private void MoveToAnimationKey(int key)
        {
            m_AnimationEditorPlay = false;
            m_AnimationEditorFrame = key;
            m_AnimationEditorClock = SelectedPoseClip.KeySeconds(key);
            m_AnimationEditorTime = SelectedPoseClip.KeyPhase(key);
            m_AnimationEditorHover = null;
        }

        internal void NudgeAnimationKey(int direction)
        {
            if (!AnimationControlsAvailable || m_AnimationEditorPlay || m_AnimationEditorFrame < 0 ||
                !SelectedPoseClip.Nudge(m_AnimationEditorFrame, direction))
                return;
            SaveAnimationTiming(m_AnimationEditorFrame);
        }

        internal void AddAnimationKey()
        {
            if (!AnimationControlsAvailable || m_AnimationEditorPlay)
                return;
            float seconds = m_AnimationEditorFrame < 0 ? m_AnimationEditorClock
                : SelectedPoseClip.InsertionTime(m_AnimationEditorFrame);
            int frame = SelectedPoseClip.AddKey(seconds);
            if (frame >= 0)
                SaveAnimationTiming(frame);
        }

        internal void DeleteAnimationKey()
        {
            if (!AnimationControlsAvailable || m_AnimationEditorPlay || m_AnimationEditorFrame < 0 ||
                !SelectedPoseClip.DeleteKey(m_AnimationEditorFrame))
                return;
            SaveAnimationTiming(Mathf.Min(m_AnimationEditorFrame, SelectedPoseClip.KeyCount - 1));
        }

        private void SaveAnimationTiming(int frame)
        {
            m_AnimationTimingRevision++;
            m_OnionSource = null;
            m_AnimationEditorDirty = true;
            SaveAnimationKeyframe();
            MoveToAnimationKey(frame);
        }

        internal void SetAnimationRotate(bool rotate)
        {
            if (AnimationControlsAvailable && m_AnimationEditorRotate != rotate)
                SetOllieHandleMode(rotate);
        }

        internal void ToggleAnimationPreview()
        {
            if (!AnimationControlsAvailable)
                return;

            if (m_AnimationEditorPlay)
            {
                MoveToAnimationKey(m_AnimationEditorFrame >= 0 ? m_AnimationEditorFrame : SelectedPoseClip.NearestKey(m_AnimationEditorClock));
                return;
            }

            m_AnimationEditorPlay = true;
            SetAnimationClock(0f);
            m_AnimationEditorHover = null;
        }

        internal void RequestAnimationExit() => m_RequestExit = true;

        private static bool AnimationHandAimsAtPanel()
        {
            var hand = InputManager.m_Instance.WandOnRight
                ? InputManager.ControllerName.Brush : InputManager.ControllerName.Wand;
            return SketchControlsScript.m_Instance?.IsControllerPointingAtPanel(hand) == true;
        }

        private void SaveAnimationKeyframe()
        {
            if (!m_AnimationEditorDirty)
                return;
            string preference = m_SelectedAnimation switch
            {
                SkaterAnimation.Push => kPushPosePreference,
                SkaterAnimation.Idle => kIdlePosePreference,
                SkaterAnimation.BacksideAir => kBacksideAirPosePreference,
                _ => kOlliePosePreference,
            };
            PlayerPrefs.SetString(preference, JsonUtility.ToJson(SelectedPoseClip));
            PlayerPrefs.Save();
            m_AnimationEditorDirty = false;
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
            rect.sizeDelta = new Vector2(3.5f, 0.7f);
            bool front = IsFrontAnimationPole(target);
            rect.pivot = new Vector2(front ? 1f : 0f, 0.5f);
            label.alignment = front ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
            label.color = kAnimationPoleColor;
            label.fontSize = 1.35f;
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.text = name;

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
            AnimationPoleLimb(joint)?.PolePosition ?? (joint switch
        {
            SkaterPoseTarget.FrontHand => m_AvatarFrontArm.End,
            SkaterPoseTarget.BackHand => m_AvatarBackArm.End,
            SkaterPoseTarget.FrontFoot => m_AvatarFrontLeg.End,
            SkaterPoseTarget.BackFoot => m_AvatarBackLeg.End,
            SkaterPoseTarget.Head => m_AvatarHead,
            SkaterPoseTarget.Torso => m_AvatarChest,
            SkaterPoseTarget.Pelvis => m_AvatarHips,
            _ => m_BoardVisuals,
        }).position;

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
                return false;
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
                m_AnimationStage = AdjustAnimationStage(m_AnimationStageAtGrip, m_AnimationGripStart, hands, m_AnimationStage.rotation);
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
                m_AnimationEditorGrab = null;
                m_AnimationEditorHover = null;
                SaveAnimationKeyframe();
                return;
            }
            bool pointingAtPanel = AnimationHandAimsAtPanel();
            if (!left.IsTrackedObjectValid || !trigger || pointingAtPanel)
            {
                m_AnimationEditorGrab = null;
                SaveAnimationKeyframe();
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
                    ToggleAnimationPreview();
                if (modePressed)
                    SetAnimationRotate(!m_AnimationEditorRotate);
            }

            if (m_AnimationEditorPlay)
            {
                float seconds = m_AnimationEditorClock + Time.unscaledDeltaTime;
                if (seconds < SelectedPoseClip.Duration)
                {
                    SetAnimationClock(seconds);
                    return;
                }
                MoveToAnimationKey(m_AnimationEditorFrame >= 0 ? m_AnimationEditorFrame : SelectedPoseClip.KeyCount - 1);
            }

            if (m_AnimationEditorFrame < 0 || !left.IsTrackedObjectValid || pointingAtPanel)
                return;

            if (m_AnimationEditorGrab is SkaterPoseTarget grabbed)
            {
                Transform space = AnimationTargetSpace(grabbed);
                var next = m_AnimationEditorStartOffset;
                if (RotatesOllieTarget(grabbed))
                {
                    Quaternion delta = leftHand.rotation * Quaternion.Inverse(m_AnimationEditorStartRotation);
                    next.Rotation = Quaternion.Inverse(space.rotation) * delta * space.rotation * next.Rotation;
                }
                else
                {
                    next.Position += AnimationHandleOffsetMotion(grabbed, leftHand.position - m_AnimationEditorStartHand);
                    next.Position = Vector3.ClampMagnitude(next.Position, 1.25f);
                }
                var old = SelectedPoseClip.Get(m_AnimationEditorFrame, grabbed);
                if (next.Position != old.Position || next.Rotation != old.Rotation)
                {
                    SelectedPoseClip.Set(m_AnimationEditorFrame, grabbed, next);
                    m_AnimationEditorDirty = true;
                }
                return;
            }

            if (triggerDown && m_AnimationEditorHover is SkaterPoseTarget target)
            {
                m_AnimationEditorGrab = target;
                m_AnimationEditorStartHand = leftHand.position;
                m_AnimationEditorStartRotation = leftHand.rotation;
                m_AnimationEditorStartOffset = SelectedPoseClip.Get(m_AnimationEditorFrame, target);
            }
        }

        private (Vector3 Position, Quaternion Rotation) AnimationPreviewTransform()
        {
            float push = m_SelectedAnimation == SkaterAnimation.Push ? m_AnimationEditorTime : 0f;
            float ollie = PreviewingOllie ? OllieProgress : 0f;
            float arc = 4f * ollie * (1f - ollie);
            Vector3 travel = new(0f, 0.44f * arc, 0.38f * ollie + 0.58f * push);
            Quaternion rotation = Quaternion.Euler(OlliePitch(ollie, 1f), 0f, 0f);
            if (PreviewingBacksideAir)
            {
                float phase = AirProgress;
                Vector3 rampUp = new Vector3(0f, 0.30f, -0.954f).normalized;
                Quaternion takeoff = RampAirRotation(Vector3.forward, rampUp, 0f);
                rotation = AirBoardRotation(phase, rampUp, takeoff, AirPoseSpin, AirPoseIntensityValue);
                travel = new Vector3(0f, 0.76f * (4f * phase * (1f - phase)), -0.09f * phase);
            }

            return (m_AnimationStage * (travel * kMeter), m_AnimationStage.rotation * rotation);
        }

        private void PoseAnimationPreview()
        {
            var pose = AnimationPreviewTransform();
            m_Model.localScale = Vector3.one * (m_AnimationStage.scale * kMeter);
            m_Model.SetPositionAndRotation(pose.Position, pose.Rotation);
            PoseRider(m_SelectedAnimation == SkaterAnimation.Push ? m_AnimationEditorTime : 0f);
            UpdateSkateboardTrucks(0f);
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
                !AnimationHandAimsAtPanel();
            m_AnimationEditorRay.enabled = aim;
            SkaterPoseTarget? oldHover = m_AnimationEditorHover;
            m_AnimationEditorHover = m_AnimationEditorGrab;
            float reach = 4.5f * kMeter;
            float best = float.PositiveInfinity;
            Transform head = ViewpointScript.Head;
            float handleScale = Mathf.Clamp(m_AnimationStage.scale, 0.30f, 1.30f);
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
                if (tether != null)
                {
                    tether.SetPosition(0, AnimationPoleLimb(joint).Bend.position);
                    tether.SetPosition(1, target);
                    float labelSide = IsFrontAnimationPole(joint) ? -1f : 1f;
                    Vector3 labelOffset = (head.right * (labelSide * 0.090f) + head.up * 0.025f) *
                        (handleScale * kMeter);
                    label.transform.SetPositionAndRotation(target + labelOffset, head.rotation);
                }
                if (!aim || m_AnimationEditorGrab.HasValue)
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
                m_AnimationEditorRay.SetPosition(1, m_AnimationEditorHover is SkaterPoseTarget hit
                    ? AnimationTargetPosition(hit) : ray.GetPoint(reach));
            }
            if (aim && m_AnimationEditorHover.HasValue && m_AnimationEditorHover != oldHover &&
                left is UnityXRControllerInfo controller)
                controller.SendHapticImpulse(0.38f, 0.035f);
            for (int i = 0; i < m_OllieHandles.Length; ++i)
            {
                var label = m_AnimationPoleVisuals[i].Label;
                bool highlighted = m_AnimationEditorHover == (SkaterPoseTarget)i;
                m_OllieHandles[i].sharedMaterial = highlighted ? m_OllieSelectedMaterial
                    : label != null ? m_AnimationPoleMaterial : m_OllieHandleMaterial;
                if (label != null)
                {
                    Color color = highlighted ? m_OllieSelectedMaterial.color : kAnimationPoleColor;
                    if (label.color != color)
                        label.color = color;
                }
            }

            string hoverLabel = m_AnimationEditorHover is SkaterPoseTarget selected
                ? $"{kSkaterPoseTargetNames[(int)selected]}  ·  {(RotatesOllieTarget(selected) ? "Rotate" : "Move")}" : "";
            m_AnimationEditorTitle.UpdateStatus(hoverLabel);
        }
    }
}
