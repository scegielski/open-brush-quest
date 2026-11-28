// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

namespace TiltBrush
{
    internal sealed class ModifySlabSculptCommand : BaseCommand
    {
        private readonly Stroke m_Stroke;
        private readonly SlabSculptData m_Before;
        private readonly SlabSculptData m_After;

        internal ModifySlabSculptCommand(Stroke stroke, SlabSculptData after)
        {
            m_Stroke = stroke;
            m_Before = stroke.m_SlabSculpt;
            m_After = after;
        }

        public override bool NeedsSave => true;

        protected override void OnUndo() => Apply(m_Before);

        protected override void OnRedo() => Apply(m_After);

        private void Apply(SlabSculptData sculpt)
        {
            m_Stroke.m_SlabSculpt = sculpt;
            m_Stroke.InvalidateCopy();
            if (m_Stroke.m_Object != null && m_Stroke.m_Object.TryGetComponent(out SlabBrush slab))
                slab.ApplyStoredSculptHeights(sculpt);
        }
    }
}
