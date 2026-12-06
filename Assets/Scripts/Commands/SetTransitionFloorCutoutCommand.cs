// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using StrokeFlags = TiltBrush.SketchMemoryScript.StrokeFlags;

namespace TiltBrush
{
    internal sealed class SetTransitionFloorCutoutCommand : BaseCommand
    {
        private readonly Stroke m_Stroke;
        private readonly bool m_Previous;
        private readonly bool m_Enabled;

        internal SetTransitionFloorCutoutCommand(Stroke stroke, bool enabled)
        {
            m_Stroke = stroke;
            m_Previous = (stroke.m_Flags & StrokeFlags.TransitionFloorCutout) != 0;
            m_Enabled = enabled;
        }

        public override bool NeedsSave => true;

        protected override void OnRedo() => Apply(m_Enabled);

        protected override void OnUndo() => Apply(m_Previous);

        private void Apply(bool enabled)
        {
            SketchMemoryScript.SetFlag(ref m_Stroke.m_Flags, StrokeFlags.TransitionFloorCutout, enabled);
            m_Stroke.InvalidateCopy();
        }
    }
}
