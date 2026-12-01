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
        [SerializeField] private TextActionButton m_Previous;
        [SerializeField] private TextActionButton m_Next;
        [SerializeField] private TextActionButton m_Move;
        [SerializeField] private TextActionButton m_Rotate;
        [SerializeField] private TextActionButton m_Preview;
        [SerializeField] private TextActionButton m_Done;
        [SerializeField] private TextActionButton m_Onion;
        [SerializeField] private TextActionButton m_LowerOpacity;
        [SerializeField] private TextActionButton m_RaiseOpacity;
        [SerializeField] private TextActionButton m_Add;
        [SerializeField] private TextActionButton m_Delete;
        [SerializeField] private TextActionButton m_NudgeEarlier;
        [SerializeField] private TextActionButton m_NudgeLater;
        [SerializeField] private TextMeshPro m_Keyframe;
        [SerializeField] private Transform m_Title;

        private const float kNarrowWidth = 1.96f;
        private const float kWideWidth = 4.10f;
        private const float kMaximumWidth = 6.40f;
        private const float kMaximumHeight = 5.60f;
        private const float kControlsOffset = 2.20f;
        private const float kMinimumRowGap = 0.32f;
        private const float kBottomMargin = 0.31f;
        private const int kControlGroups = 6;

        private (SkaterAnimation Animation, int Frame, bool Playing, bool Rotate, bool CanEdit, int Revision)? m_LastStatus;
        private (bool Enabled, int Opacity) m_LastOnion;
        private int m_LastCentisecond = -1;
        private int m_LastCharacterIndex = -1;
        private int m_LastCharacterHeight = -1;
        private bool m_LastCanAdd;
        private AnimationTimeline m_Timeline;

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
            LayoutWindow();
        }

        internal Vector2 WindowDimensions => ((BoxCollider)m_MeshCollider).size;

        internal Vector2 GetDimensionRange(GrabWidget.Axis axis)
        {
            var size = WindowDimensions;
            if (axis == GrabWidget.Axis.X)
            {
                // Keep the current height when shrinking width. A short window still needs two columns.
                float minWidth = size.y + 0.001f < MinimumHeight(1) ? kWideWidth : kNarrowWidth;
                return new Vector2(minWidth, kMaximumWidth);
            }
            return new Vector2(MinimumHeight(ColumnCount(size.x)), kMaximumHeight);
        }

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

        private static int ColumnCount(float width) => width >= kWideWidth ? 2 : 1;

        private static float MinimumHeight(int columns) =>
            kControlsOffset + ((kControlGroups / columns) - 1) * kMinimumRowGap + kBottomMargin;

        private void LayoutWindow()
        {
            Vector2 size = WindowDimensions;
            float top = size.y * 0.5f;
            Place(m_Title, 0f, top - 0.40f);
            LayoutStrip(m_PreviousAnimation, m_Animation, m_NextAnimation, 0f, top - 0.78f);
            LayoutStrip(m_PreviousCharacter, m_Character, m_NextCharacter, 0f, top - 1.10f);
            Place(m_LowerCharacterHeight.transform, -0.76f, top - 1.42f);
            Place(m_CharacterHeight.transform, 0f, top - 1.42f);
            Place(m_RaiseCharacterHeight.transform, 0.76f, top - 1.42f);
            Place(m_Keyframe.transform, 0f, top - 1.71f);
            if (m_Timeline != null)
            {
                Place(m_Timeline.transform, 0f, top - 1.94f);
                m_Timeline.SetTrackWidth(size.x - 0.44f);
            }

            int columns = ColumnCount(size.x);
            int rows = kControlGroups / columns;
            float rowGap = Mathf.Clamp((size.y - kControlsOffset - kBottomMargin) / (rows - 1),
                kMinimumRowGap, 0.53f);
            Vector2 GroupPosition(int group)
            {
                float x = columns == 2 ? ((group % 2 == 0 ? -1f : 1f) * size.x * 0.25f) : 0f;
                return new Vector2(x, top - kControlsOffset - (group / columns) * rowGap);
            }

            LayoutPair(m_Previous, m_Next, GroupPosition(0));
            LayoutPair(m_Move, m_Rotate, GroupPosition(1));
            LayoutPair(m_Add, m_Delete, GroupPosition(2));
            LayoutPair(m_NudgeEarlier, m_NudgeLater, GroupPosition(3));
            Vector2 onion = GroupPosition(4);
            LayoutStrip(m_LowerOpacity, m_Onion, m_RaiseOpacity, onion.x, onion.y);
            LayoutPair(m_Preview, m_Done, GroupPosition(5));
        }

        private static void LayoutPair(TextActionButton left, TextActionButton right, Vector2 position)
        {
            Place(left.transform, position.x - 0.44f, position.y);
            Place(right.transform, position.x + 0.44f, position.y);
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
            var clip = editor?.EditorPoseClip;
            bool active = clip != null;
            bool hasKey = active && status.Frame >= 0;
            float seconds = editor?.AnimationClock ?? 0f;
            int centisecond = Mathf.RoundToInt(seconds * 100f);
            m_Timeline.gameObject.SetActive(active);
            if (active && (status != m_LastStatus || centisecond != m_LastCentisecond))
            {
                m_Timeline.UpdatePosition(clip, status.Revision, seconds, status.Playing ? -1 : status.Frame);
                string key = hasKey && !status.Playing ? $"{status.Frame + 1}/{clip.KeyCount} {clip.KeyLabel(status.Frame)}  ·  " : "";
                m_Keyframe.text = $"{key}{seconds:0.00} / {clip.Duration:0.00} s";
            }
            if (!active)
                m_Keyframe.text = "";

            m_LastCentisecond = centisecond;
            bool canAdd = active && status.CanEdit && !status.Playing &&
                clip.CanAddKey(hasKey ? clip.InsertionTime(status.Frame) : seconds);
            int characterIndex = SkaterTool.CharacterIndex;
            int characterHeight = SkaterTool.CharacterHeightPercent;
            if (status == m_LastStatus && onion == m_LastOnion && canAdd == m_LastCanAdd &&
                characterIndex == m_LastCharacterIndex && characterHeight == m_LastCharacterHeight)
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
            UpdateButton(m_Previous, active && status.CanEdit && seconds > clip.KeySeconds(0));
            UpdateButton(m_Next, active && status.CanEdit && seconds < clip.KeySeconds(clip.KeyCount - 1));
            UpdateButton(m_Move, editKeys, !status.Rotate);
            UpdateButton(m_Rotate, editKeys, status.Rotate);
            UpdateButton(m_Preview, status.CanEdit, status.Playing);
            UpdateButton(m_Done, editor != null);
            UpdateButton(m_Onion, status.CanEdit, onion.Enabled);
            UpdateButton(m_LowerOpacity, status.CanEdit && onion.Opacity > 10);
            UpdateButton(m_RaiseOpacity, status.CanEdit && onion.Opacity < 90);
            UpdateButton(m_Add, canAdd);
            UpdateButton(m_Delete, editKeys && clip.KeyCount > 1);
            UpdateButton(m_NudgeEarlier, editKeys && clip.CanNudge(status.Frame, -1));
            UpdateButton(m_NudgeLater, editKeys && clip.CanNudge(status.Frame, 1));
            SetLabel(m_Animation, SkaterPoseClip.Name(status.Animation));
            SetLabel(m_Character, SkaterTool.CharacterName);
            m_CharacterHeight.text = $"Height {characterHeight * 0.01f:0.00}x";
            SetLabel(m_Preview, status.Playing ? "Stop" : "Preview");
            SetLabel(m_Onion, onion.Opacity > 0 ? $"Onion {onion.Opacity}%" : "Onion");

            m_LastStatus = status;
            m_LastOnion = onion;
            m_LastCanAdd = canAdd;
            m_LastCharacterIndex = characterIndex;
            m_LastCharacterHeight = characterHeight;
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
        public void PreviousKey() => Editor?.StepAnimationKey(-1);
        public void NextKey() => Editor?.StepAnimationKey(1);
        public void Move() => Editor?.SetAnimationRotate(false);
        public void Rotate() => Editor?.SetAnimationRotate(true);
        public void Preview() => Editor?.ToggleAnimationPreview();
        public void Done() => Editor?.RequestAnimationExit();
        public void ToggleOnion() => Editor?.ToggleOnionSkin();
        public void LowerOpacity() => Editor?.ChangeOnionOpacity(-5);
        public void RaiseOpacity() => Editor?.ChangeOnionOpacity(5);
        public void AddKey() => Editor?.AddAnimationKey();
        public void DeleteKey() => Editor?.DeleteAnimationKey();
        public void NudgeEarlier() => Editor?.NudgeAnimationKey(-1);
        public void NudgeLater() => Editor?.NudgeAnimationKey(1);
    }
}
