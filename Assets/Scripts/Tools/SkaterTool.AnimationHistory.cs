// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private sealed class AnimationHistory
        {
            public readonly Stack<AnimationEdit> Undo = new();
            public readonly Stack<AnimationEdit> Redo = new();
            public int Revision;
            public int NextRevision;
            public int SavedRevision;
        }

        private readonly struct AnimationEdit
        {
            public readonly SkaterPoseClip Clip;
            public readonly int Frame;
            public readonly float Clock;
            public readonly int Revision;

            public AnimationEdit(SkaterPoseClip clip, int frame, float clock, int revision)
            {
                Clip = clip;
                Frame = frame;
                Clock = clock;
                Revision = revision;
            }
        }

        private readonly Dictionary<SkaterAnimation, AnimationHistory> m_AnimationHistory = new();
        private AnimationEdit? m_AnimationDragStart;
        private SkaterPoseOffset[] m_AnimationClipboard;
        private Pose? m_RockRootClipboard;

        private AnimationHistory CurrentAnimationHistory
        {
            get
            {
                if (!m_AnimationHistory.TryGetValue(m_SelectedAnimation, out var history))
                {
                    history = new AnimationHistory();
                    m_AnimationHistory.Add(m_SelectedAnimation, history);
                }
                return history;
            }
        }

        private bool CanEditAnimationKey =>
            AnimationControlsAvailable && !m_AnimationEditorPlay && m_AnimationEditorFrame >= 0;

        internal (bool Undo, bool Redo, bool Copy, bool Paste, bool Save) AnimationEditActions
        {
            get
            {
                if (!AnimationControlsAvailable || m_AnimationEditorPlay || SelectedPoseClip == null)
                    return default;
                var history = CurrentAnimationHistory;
                bool hasKey = m_AnimationEditorFrame >= 0;
                bool canPaste = m_AnimationClipboard != null && (hasKey ||
                    CanInsertAnimationKey(m_AnimationEditorClock));
                return (history.Undo.Count > 0, history.Redo.Count > 0, hasKey, canPaste,
                    history.Revision != history.SavedRevision);
            }
        }

        private AnimationEdit CaptureAnimationEdit() =>
            new(SelectedPoseClip.Clone(), m_AnimationEditorFrame, m_AnimationEditorClock, CurrentAnimationHistory.Revision);

        private void CommitAnimationEdit(AnimationEdit before, int key)
        {
            RecordAnimationEdit(before);
            MoveToAnimationKey(key);
        }

        private void RecordAnimationEdit(AnimationEdit before)
        {
            var history = CurrentAnimationHistory;
            history.Undo.Push(before);
            history.Redo.Clear();
            history.Revision = ++history.NextRevision;
            RefreshAnimationEdit();
        }

        private void RefreshAnimationEdit()
        {
            m_AnimationTimingRevision++;
            m_OnionSource = null;
        }

        internal void UndoAnimationEdit()
        {
            if (!AnimationEditActions.Undo)
                return;
            var history = CurrentAnimationHistory;
            history.Redo.Push(CaptureAnimationEdit());
            RestoreAnimationEdit(history.Undo.Pop());
        }

        internal void RedoAnimationEdit()
        {
            if (!AnimationEditActions.Redo)
                return;
            var history = CurrentAnimationHistory;
            history.Undo.Push(CaptureAnimationEdit());
            RestoreAnimationEdit(history.Redo.Pop());
        }

        private void RestoreAnimationEdit(AnimationEdit edit)
        {
            switch (m_SelectedAnimation)
            {
                case SkaterAnimation.Push: m_PushPoseClip = edit.Clip; break;
                case SkaterAnimation.Idle: m_IdlePoseClip = edit.Clip; break;
                case SkaterAnimation.BacksideAir: m_BacksideAirPoseClip = edit.Clip; break;
                case SkaterAnimation.RockToFakie: m_RockToFakiePoseClip = edit.Clip; break;
                case SkaterAnimation.TailTap: m_TailTapPoseClip = edit.Clip; break;
                default: m_OlliePoseClip = edit.Clip; break;
            }

            CurrentAnimationHistory.Revision = edit.Revision;
            RefreshAnimationEdit();
            if (edit.Frame >= 0)
                MoveToAnimationKey(edit.Frame);
            else
            {
                m_AnimationEditorFrame = -1;
                m_AnimationPlaybackPaused = false;
                m_AnimationEditorHover = null;
                SetAnimationClock(edit.Clock);
            }
        }

        internal void CopyAnimationKey()
        {
            if (!AnimationEditActions.Copy)
                return;
            m_AnimationClipboard = SelectedPoseClip.CopyKeyPose(m_AnimationEditorFrame);
            m_RockRootClipboard = m_SelectedAnimation == SkaterAnimation.RockToFakie
                ? SelectedPoseClip.RockRootKey(m_AnimationEditorFrame) : null;
        }

        internal void PasteAnimationKey()
        {
            if (!AnimationEditActions.Paste)
                return;
            var before = CaptureAnimationEdit();
            bool inserted = m_AnimationEditorFrame < 0;
            int frame = inserted ? SelectedPoseClip.AddTimelineKey(m_AnimationEditorClock) : m_AnimationEditorFrame;
            bool changed = SelectedPoseClip.PasteKeyPose(frame, m_AnimationClipboard);
            if (m_SelectedAnimation == SkaterAnimation.RockToFakie && m_RockRootClipboard is Pose root)
                changed |= SelectedPoseClip.SetRockRoot(frame, root);
            if (changed || inserted)
                CommitAnimationEdit(before, frame);
        }

        private void FinishAnimationDrag()
        {
            if (m_AnimationDragStart is AnimationEdit before)
            {
                foreach (var target in m_AnimationSelection)
                {
                    var original = before.Clip.Get(before.Frame, target);
                    var current = SelectedPoseClip.Get(before.Frame, target);
                    if (current.Position != original.Position || current.Rotation != original.Rotation)
                    {
                        CommitAnimationEdit(before, before.Frame);
                        break;
                    }
                }
            }

            m_AnimationEditorGrab = null;
            m_AnimationDragStart = null;
            m_AnimationGrabAxis = null;
            m_AnimationDragRing = m_AnimationDragTrackball = false;
        }
    }
}
