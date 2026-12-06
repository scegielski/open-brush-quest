// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using TMPro;
using UnityEngine;

namespace TiltBrush
{
    public class SplinePanel : BasePanel
    {
        // Listed in SplineAction order so the prefab and the button states use the same actions.
        [SerializeField] private ActionButton[] m_Actions;
        [SerializeField] private Texture2D m_LoopOpenIcon;
        [SerializeField] private Texture2D m_LoopClosedIcon;
        [SerializeField] private TextActionButton m_OffsetButton;

        [SerializeField] private GameObject m_SculptControls;
        [SerializeField] private SculptSettingRow m_SculptRadiusRow;
        [SerializeField] private TextActionButton m_RaiseButton;
        [SerializeField] private TextActionButton m_LowerButton;

        private (bool Available, bool Selected)[] m_ButtonStates;
        private bool m_ShowingSculpt;
        private SculptSettingRow m_SculptSoftnessRow;
        private (float Radius, int Softness)? m_DisplayedSculptSettings;
        private bool m_LoopClosed;
        private GameObject m_OffsetControls;
        private TextMeshPro m_OffsetButtonLabel;
        private readonly SculptSettingRow[] m_OffsetRows = new SculptSettingRow[3];
        private Vector3Int? m_DisplayedOffset;
        private bool? m_OffsetAvailable;
        private bool m_ShowingOffset;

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
            CreateOffsetControls();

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

        private void CreateOffsetControls()
        {
            m_OffsetControls = new GameObject("Curve translation");
            m_OffsetControls.transform.SetParent(m_OffsetButton.transform.parent, false);
            m_OffsetControls.SetActive(false);
            string[] axes = { "X Offset", "Y Offset", "Z Offset" };
            for (int i = 0; i < m_OffsetRows.Length; i++)
            {
                int axis = i;
                var row = Instantiate(m_SculptRadiusRow, m_OffsetControls.transform);
                row.transform.localPosition = Vector3.up * (0.78f - 0.52f * i);
                row.Bind(axes[i], () => ReadOffset(axis), step => ActiveTool?.StepSplineOffset(axis, step));
                m_OffsetRows[i] = row;
            }

            m_OffsetButtonLabel = m_OffsetButton.GetComponentInChildren<TextMeshPro>();
            m_OffsetButton.AddClickListener(() => SetOffsetControlsVisible(!m_ShowingOffset));
        }

        private void SetOffsetControlsVisible(bool visible)
        {
            m_ShowingOffset = visible;
            m_OffsetControls.SetActive(visible);
            foreach (var action in m_Actions)
                action.gameObject.SetActive(!visible);
            m_OffsetButtonLabel.text = visible ? "Back" : m_OffsetButton.m_ButtonLabel;
            m_DisplayedOffset = null;
        }

        private static string ReadOffset(int axis)
        {
            Vector3Int offset = default;
            ActiveTool?.TryGetSplineOffset(out offset);
            int halfInches = offset[axis];
            return (halfInches > 0 ? "+" : "") + TransitionBrush.FormatFeetAndInches(halfInches * 0.5f);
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

            var tool = ActiveTool;
            bool sculpt = SketchSurfacePanel.m_Instance?.ActiveTool is SlabSculptTool;
            Vector3Int offset = default;
            bool offsetAvailable = tool?.TryGetSplineOffset(out offset) == true;
            if (!offsetAvailable && m_ShowingOffset)
                SetOffsetControlsVisible(false);
            if (m_OffsetAvailable != offsetAvailable)
            {
                m_OffsetAvailable = offsetAvailable;
                m_OffsetButton.SetButtonAvailable(offsetAvailable);
            }
            if (sculpt != m_ShowingSculpt)
            {
                m_ShowingSculpt = sculpt;
                foreach (var action in m_Actions)
                    action.gameObject.SetActive(!sculpt);

                m_SculptControls.SetActive(sculpt);
                m_OffsetButton.gameObject.SetActive(!sculpt);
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

            if (m_ShowingOffset)
            {
                if (m_DisplayedOffset != offset)
                {
                    foreach (var row in m_OffsetRows)
                        row.RefreshValue();
                    m_DisplayedOffset = offset;
                }
                return;
            }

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
