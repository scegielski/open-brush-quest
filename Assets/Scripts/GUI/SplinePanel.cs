// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using UnityEngine;

namespace TiltBrush
{
    public class SplinePanel : BasePanel
    {
        // Listed in SplineAction order so the prefab and the button states use the same actions.
        [SerializeField] private ActionButton[] m_Actions;
        [SerializeField] private Texture2D m_LoopOpenIcon;
        [SerializeField] private Texture2D m_LoopClosedIcon;

        [SerializeField] private GameObject m_SculptControls;
        [SerializeField] private SculptSettingRow m_SculptRadiusRow;
        [SerializeField] private TextActionButton m_RaiseButton;
        [SerializeField] private TextActionButton m_LowerButton;

        private (bool Available, bool Selected)[] m_ButtonStates;
        private bool m_ShowingSculpt;
        private SculptSettingRow m_SculptSoftnessRow;
        private (float Radius, int Softness)? m_DisplayedSculptSettings;
        private bool m_LoopClosed;

        private static FreePaintTool ActiveTool =>
            SketchSurfacePanel.m_Instance?.ActiveTool as FreePaintTool;

        public override void InitPanel()
        {
            base.InitPanel();
            m_ButtonStates = new (bool, bool)[m_Actions.Length];
            foreach (var action in m_Actions)
            {
                action.KeepSelectedIconLight();
                action.SetButtonAvailable(false);
            }

            AddSculptSetting("Strength", 1, () => $"{SlabSculptTool.StrengthPercent}%",
                step => SlabSculptTool.StrengthPercent += 5 * step);
            m_SculptSoftnessRow = AddSculptSetting("Softness", 2, () => $"{SlabSculptTool.SoftnessPercent}%",
                SlabSculptTool.StepSoftness);
            AddSculptSetting("Opacity", 3, () => $"{SlabSculptTool.OpacityPercent}%",
                step => SlabSculptTool.OpacityPercent += 5 * step);
            m_SculptRadiusRow.Bind("Radius", () => TransitionBrush.FormatFeetAndInches(SlabSculptTool.RadiusInches),
                SlabSculptTool.StepRadius);
            m_RaiseButton.AddClickListener(() => SetSculptDirection(false));
            m_LowerButton.AddClickListener(() => SetSculptDirection(true));
        }

        private SculptSettingRow AddSculptSetting(string label, int rowIndex, Func<string> value, Action<int> step)
        {
            var row = Instantiate(m_SculptRadiusRow, m_SculptControls.transform);
            row.transform.localPosition = m_SculptRadiusRow.transform.localPosition - Vector3.up * (0.43f * rowIndex);
            row.Bind(label, value, step);
            return row;
        }

        private void SetSculptDirection(bool lower)
        {
            SlabSculptTool.Lower = lower;
            m_RaiseButton.SetButtonSelected(!lower);
            m_LowerButton.SetButtonSelected(lower);
        }

        private void Update()
        {
            BaseUpdate();
            if (m_ButtonStates == null)
                return;

            bool sculpt = SketchSurfacePanel.m_Instance?.ActiveTool is SlabSculptTool;
            if (sculpt != m_ShowingSculpt)
            {
                m_ShowingSculpt = sculpt;
                foreach (var action in m_Actions)
                    action.gameObject.SetActive(!sculpt);

                m_SculptControls.SetActive(sculpt);
                if (sculpt)
                    SetSculptDirection(SlabSculptTool.Lower);
                m_PanelDescription = sculpt ? "Sculpt Slab" : "Curve Edit";
                if (m_PanelDescriptionTextMeshPro != null)
                    m_PanelDescriptionTextMeshPro.text = PanelDescription;
            }
            if (sculpt)
            {
                var values = (SlabSculptTool.RadiusInches, SlabSculptTool.SoftnessPercent);
                if (m_DisplayedSculptSettings != values)
                {
                    m_SculptRadiusRow.RefreshValue();
                    m_SculptSoftnessRow.RefreshValue();
                    m_DisplayedSculptSettings = values;
                }
                return;
            }

            var tool = ActiveTool;
            for (int i = 0; i < m_Actions.Length; i++)
            {
                var action = (FreePaintTool.SplineAction)i;
                bool available = tool != null && tool.IsSplineActionAvailable(action);
                var state = (Available: available,
                    Selected: available && tool.IsSplineActionSelected(action));
                if (state == m_ButtonStates[i])
                    continue;
                if (state.Available != m_ButtonStates[i].Available)
                    m_Actions[i].SetButtonAvailable(state.Available);
                m_Actions[i].SetButtonSelected(state.Selected);
                m_ButtonStates[i] = state;
            }

            bool closed = tool != null && tool.SplineLoopIsClosed;
            if (closed != m_LoopClosed)
            {
                var loopButton = m_Actions[(int)FreePaintTool.SplineAction.ToggleLoop];
                loopButton.SetButtonTexture(closed ? m_LoopClosedIcon : m_LoopOpenIcon);
                m_LoopClosed = closed;
            }
        }

        public void ChooseAction(int action)
        {
            ActiveTool?.ChooseSplineAction((FreePaintTool.SplineAction)action);
        }
    }
}
