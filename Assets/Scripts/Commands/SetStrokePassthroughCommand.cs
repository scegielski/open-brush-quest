// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using StrokeFlags = TiltBrush.SketchMemoryScript.StrokeFlags;

namespace TiltBrush
{
    internal sealed class SetStrokePassthroughCommand : BaseCommand
    {
        private const StrokeFlags kPassthrough = StrokeFlags.TransitionPassthroughInSkater;
        private readonly Stroke m_Stroke;
        private readonly bool m_Previous;
        private readonly bool m_Enabled;

        internal SetStrokePassthroughCommand(Stroke stroke, bool enabled)
        {
            m_Stroke = stroke;
            m_Previous = IsEnabled(stroke);
            m_Enabled = enabled;
        }

        internal static bool IsEnabled(StrokeData stroke) => (stroke.m_Flags & kPassthrough) != 0;

        internal static StrokeFlags WithFlag(StrokeFlags flags, bool enabled) =>
            enabled ? flags | kPassthrough : flags & ~kPassthrough;

        public override bool NeedsSave => true;

        protected override void OnRedo() => Apply(m_Enabled);

        protected override void OnUndo() => Apply(m_Previous);

        private void Apply(bool enabled)
        {
            m_Stroke.m_Flags = WithFlag(m_Stroke.m_Flags, enabled);
            m_Stroke.InvalidateCopy();
        }
    }
}
