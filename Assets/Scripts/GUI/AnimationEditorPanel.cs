// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;

namespace TiltBrush
{
    public sealed class AnimationEditorPanel : BasePanel
    {
        [SerializeField] private TextActionButton m_Animation;
        [SerializeField] private TextActionButton m_PreviousAnimation;
        [SerializeField] private TextActionButton m_NextAnimation;
        [SerializeField] private TextActionButton m_Character;
        [SerializeField] private TextActionButton m_PreviousCharacter;
        [SerializeField] private TextActionButton m_NextCharacter;
        [SerializeField] private TextActionButton m_LowerCharacterHeight;
        [SerializeField] private TextMeshPro m_CharacterHeight;
        [SerializeField] private TextActionButton m_RaiseCharacterHeight;
        [SerializeField] private TextActionButton m_SmallerTargets;
        [SerializeField] private TextActionButton m_LargerTargets;
        [SerializeField] private TextActionButton m_Previous;
        [SerializeField] private TextActionButton m_Next;
        [SerializeField] private TextActionButton m_Select;
        [SerializeField] private TextActionButton m_Move;
        [SerializeField] private TextActionButton m_Rotate;
        [SerializeField] private TextActionButton m_Play;
        [SerializeField] private TextActionButton m_Loop;
        [SerializeField] private TextActionButton m_LessLeadIn;
        [SerializeField] private TextActionButton m_MoreLeadIn;
        [SerializeField] private TextActionButton m_LessLeadOut;
        [SerializeField] private TextActionButton m_MoreLeadOut;
        [SerializeField] private TextActionButton m_LessBlendIn;
        [SerializeField] private TextActionButton m_MoreBlendIn;
        [SerializeField] private TextActionButton m_LessBlendOut;
        [SerializeField] private TextActionButton m_MoreBlendOut;
        [SerializeField] private TextActionButton m_Save;
        [SerializeField] private TextActionButton m_Undo;
        [SerializeField] private TextActionButton m_Redo;
        [SerializeField] private TextActionButton m_Copy;
        [SerializeField] private TextActionButton m_Paste;
        [SerializeField] private TextActionButton m_Onion;
        [SerializeField] private TextActionButton m_LowerOpacity;
        [SerializeField] private TextActionButton m_RaiseOpacity;
        [SerializeField] private TextActionButton m_Add;
        [SerializeField] private TextActionButton m_Delete;
        [SerializeField] private TextActionButton m_NudgeEarlier;
        [SerializeField] private TextActionButton m_NudgeLater;
        [SerializeField] private TextMeshPro m_Keyframe;
        [SerializeField] private Transform m_Title;

        private const float kControllerReach = 1.5f * App.METERS_TO_UNITS;
        private const float kMinimumWidth = 6.10f;
        private const float kMinimumHeight = 4.36f;
        private const float kTimelineOffset = 2.41f;
        private static readonly Vector2 kDefaultDimensions = new(7.84f, 4.56f);
        private const float kMaximumWidth = 15.68f;
        private const float kMaximumHeight = 5.60f;

        private (SkaterAnimation Animation, int Frame, bool Playing, bool Rotate, bool Selecting, bool CanEdit, int Revision)? m_LastStatus;
        private (bool Enabled, int Opacity) m_LastOnion;
        private (bool Undo, bool Redo, bool Copy, bool Paste, bool Save) m_LastEditActions;
        private int m_LastCentisecond = -1;
        private int m_LastCharacterIndex = -1;
        private int m_LastCharacterHeight = -1;
        private int m_LastHandleSize = -1;
        private TextMeshPro m_HandleSize;
        private bool m_LastCanAdd;
        private bool m_LastLoop;
        private AnimationTimeline m_Timeline;
        private AnimationTransportIcons m_TransportIcons;
        private TextMeshPro m_LeadInLabel;
        private TextMeshPro m_LeadOutLabel;
        private TextMeshPro m_BlendInLabel;
        private TextMeshPro m_BlendOutLabel;
        private TextMeshPro m_FirstKeyLabel;
        private TextMeshPro m_LastKeyLabel;
        private Vector2 m_LastLeadPadding = -Vector2.one;

        private static SkaterTool Editor =>
            SketchSurfacePanel.m_Instance?.ActiveTool is SkaterTool { IsAnimationTool: true } tool ? tool : null;

        protected override void Awake()
        {
            base.Awake();
            var timeline = new GameObject("Animation timeline") { layer = m_Keyframe.gameObject.layer };
            timeline.transform.SetParent(m_Keyframe.transform.parent, false);
            timeline.transform.localPosition = new Vector3(0f, 0.25f, -0.145f);
            timeline.AddComponent<BoxCollider>().size = new Vector3(1.64f, 0.16f, 0.06f);
            m_Timeline = timeline.AddComponent<AnimationTimeline>();
            m_Timeline.Seek = time => Editor?.SeekAnimationTime(time);
            m_HandleSize = MakeLabel("IK Size");
            m_LeadInLabel = MakeLabel("Lead In");
            m_LeadOutLabel = MakeLabel("Lead Out");
            m_BlendInLabel = MakeLabel("Physics to key");
            m_BlendInLabel.color = AnimationTimeline.BlendInColor;
            m_BlendOutLabel = MakeLabel("Key to physics");
            m_BlendOutLabel.color = AnimationTimeline.BlendOutColor;
            m_FirstKeyLabel = MakeLabel("First Key");
            m_FirstKeyLabel.text = "Key 1";
            m_FirstKeyLabel.fontSize *= 0.8f;
            m_FirstKeyLabel.color = new Color(0.42f, 0.94f, 1f);
            m_LastKeyLabel = Instantiate(m_FirstKeyLabel, m_FirstKeyLabel.transform.parent, false);
            m_LastKeyLabel.name = "Last Key";
            m_TransportIcons = timeline.AddComponent<AnimationTransportIcons>();
            m_TransportIcons.Initialize(m_Previous, m_Play, m_Next, m_Loop,
                m_Add, m_Delete, m_NudgeEarlier, m_NudgeLater, m_Copy, m_Paste, m_Select, m_Move, m_Rotate);
            LayoutWindow();
        }

        private TextMeshPro MakeLabel(string label)
        {
            var text = Instantiate(m_CharacterHeight, m_CharacterHeight.transform.parent, false);
            text.name = label;
            return text;
        }

        internal Vector2 WindowDimensions => ((BoxCollider)m_MeshCollider).size;

        internal bool RaycastController(Ray ray, out RaycastHit hit)
        {
            hit = default;
            // A floating window can be approached from either side, but only its face has controls.
            return Vector3.Dot(transform.forward, ray.direction) > 0f &&
                m_MeshCollider.Raycast(ray, out hit, kControllerReach);
        }

        internal bool CanGripFrom(Transform controller) =>
            (m_Collider.enabled && (m_Collider.ClosestPoint(controller.position) - controller.position).sqrMagnitude <=
                (0.10f * App.METERS_TO_UNITS) * (0.10f * App.METERS_TO_UNITS)) ||
            RaycastController(new Ray(controller.position, controller.forward), out _);

        internal void RestoreWindowDimensions(Vector2 dimensions)
        {
            if (dimensions.x <= 0f || dimensions.y <= 0f)
                dimensions = kDefaultDimensions;
            ResizeWindow(GrabWidget.Axis.X, dimensions.x / WindowDimensions.x);
            ResizeWindow(GrabWidget.Axis.Y, dimensions.y / WindowDimensions.y);
        }

        internal void StorePlacement(float scale) => App.Scene.StoreAnimationPanel(
            TrTransform.TRS(transform.position, transform.rotation, scale), WindowDimensions);

        internal Vector2 GetDimensionRange(GrabWidget.Axis axis) => axis == GrabWidget.Axis.X
            ? new Vector2(kMinimumWidth, kMaximumWidth)
            : new Vector2(kMinimumHeight, kMaximumHeight);

        internal Vector2 ResizeWindow(GrabWidget.Axis axis, float factor)
        {
            Vector2 previous = WindowDimensions;
            Vector2 size = previous;
            Vector2 range = GetDimensionRange(axis);
            int dimension = (int)axis;
            size[dimension] = Mathf.Clamp(size[dimension] * factor, range.x, range.y);
            if (size == previous)
                return Vector2.one;

            Vector2 change = size - previous;
            var rayCollider = (BoxCollider)m_MeshCollider;
            var gripCollider = (BoxCollider)m_Collider;
            Vector3 delta = new Vector3(change.x, change.y, 0f);
            rayCollider.size = new Vector3(size.x, size.y, rayCollider.size.z);
            gripCollider.size += delta;
            m_ReticleBounds += delta;

            Vector2 ratio = new Vector2(size.x / previous.x, size.y / previous.y);
            m_Border.transform.localScale = Vector3.Scale(m_Border.transform.localScale,
                new Vector3(ratio.x, ratio.y, 1f));
            LayoutWindow();
            return ratio;
        }

        private void LayoutWindow()
        {
            Vector2 size = WindowDimensions;
            float halfWidth = size.x * 0.5f;
            float top = size.y * 0.5f;
            float left = -halfWidth + 1.12f;
            float right = halfWidth - 1.12f;
            Place(m_Title, 0f, top - 0.39f);
            LayoutStrip(m_PreviousCharacter, m_Character, m_NextCharacter, 0f, top - 0.75f);
            float heightRow = top - 1.10f;
            Place(m_LowerCharacterHeight.transform, -1.74f, heightRow);
            Place(m_CharacterHeight.transform, -0.98f, heightRow);
            Place(m_RaiseCharacterHeight.transform, -0.22f, heightRow);
            Place(m_SmallerTargets.transform, 0.22f, heightRow);
            Place(m_LargerTargets.transform, 1.74f, heightRow);
            if (m_HandleSize != null)
                Place(m_HandleSize.transform, 0.98f, heightRow);
            LayoutStrip(m_PreviousAnimation, m_Animation, m_NextAnimation, 0f, top - 1.45f);

            float blendRow = top - 1.80f;
            float leadRow = top - 2.15f;
            Place(m_Keyframe.transform, 0f, leadRow);
            Place(m_LessLeadIn.transform, left - 0.76f, leadRow);
            Place(m_MoreLeadIn.transform, left + 0.76f, leadRow);
            Place(m_LessLeadOut.transform, right - 0.76f, leadRow);
            Place(m_MoreLeadOut.transform, right + 0.76f, leadRow);
            if (m_LeadInLabel != null)
            {
                Place(m_LeadInLabel.transform, left, leadRow);
                Place(m_LeadOutLabel.transform, right, leadRow);
                Place(m_BlendInLabel.transform, left, blendRow);
                Place(m_BlendOutLabel.transform, right, blendRow);
            }
            Place(m_LessBlendIn.transform, left - 0.76f, blendRow);
            Place(m_MoreBlendIn.transform, left + 0.76f, blendRow);
            Place(m_LessBlendOut.transform, right - 0.76f, blendRow);
            Place(m_MoreBlendOut.transform, right + 0.76f, blendRow);
            if (m_Timeline != null)
            {
                Place(m_Timeline.transform, 0f, top - kTimelineOffset);
                m_Timeline.SetTrackWidth(size.x - 0.44f);
                LayoutKeyLabels();
            }

            float transport = top - 2.85f;
            Place(m_Previous.transform, -2.25f, transport);
            Place(m_Play.transform, -1.75f, transport);
            Place(m_Next.transform, -1.25f, transport);
            Place(m_Loop.transform, -0.75f, transport);
            Place(m_Add.transform, -0.25f, transport);
            Place(m_Delete.transform, 0.25f, transport);
            Place(m_NudgeEarlier.transform, 0.75f, transport);
            Place(m_NudgeLater.transform, 1.25f, transport);
            Place(m_Copy.transform, 1.75f, transport);
            Place(m_Paste.transform, 2.25f, transport);

            float edit = top - 3.25f;
            Place(m_Select.transform, -1.49f, edit);
            Place(m_Move.transform, -0.87f, edit);
            Place(m_Rotate.transform, -0.25f, edit);
            Place(m_Undo.transform, 0.51f, edit);
            Place(m_Redo.transform, 1.43f, edit);
            LayoutStrip(m_LowerOpacity, m_Onion, m_RaiseOpacity, 0f, top - 3.64f);
            Place(m_Save.transform, 0f, top - 4.03f);
        }

        private void LayoutKeyLabels()
        {
            float y = m_Timeline.transform.localPosition.y - 0.17f;
            float extent = WindowDimensions.x * 0.5f - 0.35f;
            float first = Mathf.Clamp(m_Timeline.FirstKeyX, -extent, extent);
            float last = Mathf.Clamp(m_Timeline.LastKeyX, -extent, extent);
            if (m_LastKeyLabel.gameObject.activeSelf && last - first < 0.52f)
            {
                first = Mathf.Clamp((first + last - 0.52f) * 0.5f, -extent, extent - 0.52f);
                last = first + 0.52f;
            }
            Place(m_FirstKeyLabel.transform, first, y);
            Place(m_LastKeyLabel.transform, last, y);
        }


        private static void LayoutStrip(TextActionButton left, TextActionButton center, TextActionButton right,
            float x, float y)
        {
            Place(left.transform, x - 0.76f, y);
            Place(center.transform, x, y);
            Place(right.transform, x + 0.76f, y);
        }

        private static void Place(Transform item, float x, float y)
        {
            item.localPosition = new Vector3(x, y, item.localPosition.z);
        }

        private void Update()
        {
            BaseUpdate();
            var editor = Editor;
            var status = editor?.AnimationStatus ?? default;
            var onion = editor?.OnionSkinStatus ?? default;
            var editActions = editor?.AnimationEditActions ?? default;
            var clip = editor?.EditorPoseClip;
            bool active = clip != null;
            bool hasKey = active && status.Frame >= 0;
            float seconds = editor?.AnimationClock ?? 0f;
            var leadPadding = editor?.AnimationLeadPadding ?? Vector2.zero;
            bool paddingChanged = leadPadding != m_LastLeadPadding;
            bool loop = editor?.AnimationLoop == true;
            int centisecond = Mathf.RoundToInt(seconds * 100f);
            m_Timeline.gameObject.SetActive(active);
            m_FirstKeyLabel.gameObject.SetActive(active);
            m_LastKeyLabel.gameObject.SetActive(active && clip.CoreKeyCount > 1);
            if (active && (status != m_LastStatus || centisecond != m_LastCentisecond || paddingChanged))
            {
                m_Timeline.UpdatePosition(clip, status.Revision, seconds, status.Playing ? -1 : status.Frame, leadPadding);
                LayoutKeyLabels();
                string key = hasKey && !status.Playing ? $"Key {status.Frame + 1} / {clip.KeyCount}" : TimelinePhase(clip, seconds);
                string range = clip.IsCoreTime(seconds) ? $"{seconds:0.00} / {clip.Duration:0.00} s" :
                    $"{seconds:0.00} s  ·  {clip.BlendWeight(seconds):0%}";
                m_Keyframe.text = string.IsNullOrEmpty(key) ? range : $"{key}  ·  {range}";
            }
            if (!active)
                m_Keyframe.text = "";

            m_LastCentisecond = centisecond;
            bool canAdd = active && editor.CanAddAnimationKey;
            int characterIndex = SkaterTool.CharacterIndex;
            int characterHeight = SkaterTool.CharacterHeightPercent;
            int handleSize = editor?.AnimationHandleSizePercent ?? 100;
            if (status == m_LastStatus && onion == m_LastOnion && editActions == m_LastEditActions && canAdd == m_LastCanAdd &&
                characterIndex == m_LastCharacterIndex && characterHeight == m_LastCharacterHeight &&
                handleSize == m_LastHandleSize && !paddingChanged && loop == m_LastLoop)
                return;

            bool editKeys = status.CanEdit && !status.Playing && hasKey;
            UpdateButton(m_Animation, status.CanEdit, true);
            UpdateButton(m_PreviousAnimation, status.CanEdit);
            UpdateButton(m_NextAnimation, status.CanEdit);
            bool canSwitchCharacter = active && status.CanEdit && SkaterTool.CharacterCount > 1;
            UpdateButton(m_Character, canSwitchCharacter, true);
            UpdateButton(m_PreviousCharacter, canSwitchCharacter);
            UpdateButton(m_NextCharacter, canSwitchCharacter);
            UpdateButton(m_LowerCharacterHeight, active && status.CanEdit &&
                characterHeight > SkaterTool.MinCharacterHeightPercent);
            UpdateButton(m_RaiseCharacterHeight, active && status.CanEdit &&
                characterHeight < SkaterTool.MaxCharacterHeightPercent);
            UpdateButton(m_SmallerTargets, active && status.CanEdit && handleSize > SkaterTool.MinAnimationHandleSize);
            UpdateButton(m_LargerTargets, active && status.CanEdit && handleSize < SkaterTool.MaxAnimationHandleSize);
            UpdateButton(m_Previous, active && status.CanEdit && seconds > clip.KeySeconds(0));
            UpdateButton(m_Next, active && status.CanEdit && seconds < clip.KeySeconds(clip.KeyCount - 1));
            UpdateButton(m_Select, editKeys, status.Selecting);
            UpdateButton(m_Move, editKeys, !status.Selecting && !status.Rotate);
            UpdateButton(m_Rotate, editKeys, !status.Selecting && status.Rotate);
            UpdateButton(m_Play, status.CanEdit, status.Playing);
            UpdateButton(m_LessLeadIn, editor?.CanChangeAnimationLead(leadOut: false, -1) == true);
            UpdateButton(m_MoreLeadIn, editor?.CanChangeAnimationLead(leadOut: false, 1) == true);
            UpdateButton(m_LessLeadOut, editor?.CanChangeAnimationLead(leadOut: true, -1) == true);
            UpdateButton(m_MoreLeadOut, editor?.CanChangeAnimationLead(leadOut: true, 1) == true);
            bool rock = active && status.Animation == SkaterAnimation.RockToFakie;
            m_BlendInLabel.gameObject.SetActive(rock);
            m_BlendOutLabel.gameObject.SetActive(rock);
            SetBlendButton(m_LessBlendIn, 0, -1);
            SetBlendButton(m_MoreBlendIn, 0, 1);
            SetBlendButton(m_LessBlendOut, 1, -1);
            SetBlendButton(m_MoreBlendOut, 1, 1);

            void SetBlendButton(TextActionButton button, int side, int direction)
            {
                button.gameObject.SetActive(rock);
                UpdateButton(button, rock && editor.CanChangeRockBlend(side, direction));
            }

            if (rock)
            {
                m_BlendInLabel.text = $"Blend In {clip.RockBlendTiming.x:0.00} s";
                m_BlendOutLabel.text = $"Blend Out {clip.RockBlendTiming.y:0.00} s";
            }
            if (active)
            {
                m_FirstKeyLabel.text = $"Key {clip.FirstCoreKey + 1}";
                m_LastKeyLabel.text = $"Key {clip.LastCoreKey + 1}";
            }

            UpdateButton(m_Loop, status.CanEdit, loop);
            UpdateButton(m_Save, editActions.Save);
            UpdateButton(m_Undo, editActions.Undo);
            UpdateButton(m_Redo, editActions.Redo);
            UpdateButton(m_Copy, editActions.Copy);
            UpdateButton(m_Paste, editActions.Paste);
            SetLabel(m_Save, editActions.Save ? "Save *" : "Save");
            UpdateButton(m_Onion, status.CanEdit, onion.Enabled);
            UpdateButton(m_LowerOpacity, status.CanEdit && onion.Opacity > 10);
            UpdateButton(m_RaiseOpacity, status.CanEdit && onion.Opacity < 90);
            UpdateButton(m_Add, canAdd);
            UpdateButton(m_Delete, editKeys && clip.CanDeleteKey(status.Frame));
            UpdateButton(m_NudgeEarlier, editKeys && clip.CanNudge(status.Frame, -1));
            UpdateButton(m_NudgeLater, editKeys && clip.CanNudge(status.Frame, 1));
            SetLabel(m_Animation, SkaterPoseClip.Name(status.Animation));
            SetLabel(m_Character, SkaterTool.CharacterName);
            m_CharacterHeight.text = $"Height {characterHeight * 0.01f:0.00}x";
            m_HandleSize.text = $"IK Size {handleSize}%";
            m_LeadInLabel.text = $"Lead In {leadPadding.x:0.0} s";
            m_LeadOutLabel.text = $"Lead Out {leadPadding.y:0.0} s";
            m_TransportIcons.Refresh(status.Playing);
            SetLabel(m_Onion, onion.Opacity > 0 ? $"Onion {onion.Opacity}%" : "Onion");

            m_LastStatus = status;
            m_LastOnion = onion;
            m_LastEditActions = editActions;
            m_LastCanAdd = canAdd;
            m_LastLoop = loop;
            m_LastLeadPadding = leadPadding;
            m_LastCharacterIndex = characterIndex;
            m_LastCharacterHeight = characterHeight;
            m_LastHandleSize = handleSize;
        }

        private static string TimelinePhase(SkaterPoseClip clip, float seconds)
        {
            float first = clip.Start;
            float end = clip.Duration;
            if (seconds < first)
                return seconds >= first - clip.BlendTiming.x ? "Blend In" : "Lead In";
            if (seconds > end)
                return seconds <= end + clip.BlendTiming.y ? "Blend Out" : "Lead Out";
            return "";
        }

        private static void SetLabel(TextActionButton button, string label) =>
            button.GetComponentInChildren<TextMeshPro>(true).text = label;

        private static void UpdateButton(TextActionButton button, bool available, bool selected = false)
        {
            button.SetButtonAvailable(available);
            button.SetButtonSelected(available && selected);
        }

        public void PreviousAnimation() => Editor?.StepAnimation(-1);
        public void NextAnimation() => Editor?.StepAnimation(1);
        public void PreviousCharacter() => Editor?.StepCharacter(-1);
        public void NextCharacter() => Editor?.StepCharacter(1);
        public void LowerCharacterHeight() => Editor?.StepCharacterHeight(-1);
        public void RaiseCharacterHeight() => Editor?.StepCharacterHeight(1);
        public void SmallerTargets() => Editor?.StepAnimationHandleSize(-1);
        public void LargerTargets() => Editor?.StepAnimationHandleSize(1);
        public void PreviousKey() => Editor?.StepAnimationKey(-1);
        public void NextKey() => Editor?.StepAnimationKey(1);
        public void SelectHandles() => Editor?.SelectAnimationHandles();
        public void Move() => Editor?.SetAnimationRotate(false);
        public void Rotate() => Editor?.SetAnimationRotate(true);
        public void Play() => Editor?.ToggleAnimationPlayback();
        public void LessLeadIn() => Editor?.ChangeAnimationLead(leadOut: false, -1);
        public void MoreLeadIn() => Editor?.ChangeAnimationLead(leadOut: false, 1);
        public void LessLeadOut() => Editor?.ChangeAnimationLead(leadOut: true, -1);
        public void MoreLeadOut() => Editor?.ChangeAnimationLead(leadOut: true, 1);
        public void LessBlendIn() => Editor?.ChangeRockBlend(0, -1);
        public void MoreBlendIn() => Editor?.ChangeRockBlend(0, 1);
        public void LessBlendOut() => Editor?.ChangeRockBlend(1, -1);
        public void MoreBlendOut() => Editor?.ChangeRockBlend(1, 1);
        public void Loop() => Editor?.ToggleAnimationLoop();
        public void Save() => Editor?.SaveAnimation();
        public void Undo() => Editor?.UndoAnimationEdit();
        public void Redo() => Editor?.RedoAnimationEdit();
        public void CopyKey() => Editor?.CopyAnimationKey();
        public void PasteKey() => Editor?.PasteAnimationKey();
        public void ToggleOnion() => Editor?.ToggleOnionSkin();
        public void LowerOpacity() => Editor?.ChangeOnionOpacity(-5);
        public void RaiseOpacity() => Editor?.ChangeOnionOpacity(5);
        public void AddKey() => Editor?.AddAnimationKey();
        public void DeleteKey() => Editor?.DeleteAnimationKey();
        public void NudgeEarlier() => Editor?.NudgeAnimationKey(-1);
        public void NudgeLater() => Editor?.NudgeAnimationKey(1);
    }
}
