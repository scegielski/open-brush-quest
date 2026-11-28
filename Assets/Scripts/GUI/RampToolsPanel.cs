// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using OpenBrush.Multiplayer;
using UnityEngine;

namespace TiltBrush
{
    public sealed class RampToolsPanel : BasePanel
    {
        [SerializeField] private ActionButton m_DrawButton;
        [SerializeField] private ActionButton m_SculptButton;

        private BaseTool m_SelectedTool;

        public override void InitPanel()
        {
            base.InitPanel();
            m_DrawButton.KeepSelectedIconLight();
            m_SculptButton.KeepSelectedIconLight();
            UpdateToolSelection();
        }

        private void Update()
        {
            BaseUpdate();
            UpdateToolSelection();
        }

        private void UpdateToolSelection()
        {
            var tool = SketchSurfacePanel.m_Instance?.ActiveTool;
            if (m_SelectedTool == tool)
                return;

            m_DrawButton.SetButtonSelected(tool is FreePaintTool);
            m_SculptButton.SetButtonSelected(tool is SlabSculptTool);
            m_SelectedTool = tool;
        }

        public void StartSculpting()
        {
            var surface = SketchSurfacePanel.m_Instance;
            if (surface == null || !App.Instance.IsInStateThatAllowsPainting() ||
                MultiplayerManager.m_Instance.IsViewOnly)
                return;

            surface.RequestHideActiveTool(true);
            surface.EnableSpecificTool(BaseTool.ToolType.SlabSculptTool);
            if (surface.ActiveTool is SlabSculptTool)
                PanelManager.m_Instance.RestoreMobileSplineSlot();
            UpdateToolSelection();
        }

        public void StartDrawing()
        {
            ActivateDrawingTool();
            UpdateToolSelection();
        }

        internal static void ActivateDrawingTool()
        {
            var surface = SketchSurfacePanel.m_Instance;
            if (surface == null || !App.Instance.IsInStateThatAllowsPainting() ||
                MultiplayerManager.m_Instance.IsViewOnly)
                return;

            surface.RequestHideActiveTool(true);
            surface.EnableSpecificTool(BaseTool.ToolType.FreePaintTool);
            if (surface.ActiveTool is FreePaintTool brush)
            {
                brush.StartDrawing();
                PanelManager.m_Instance.RestoreMobileSplineSlot();
            }
        }
    }
}
