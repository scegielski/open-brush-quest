// Copyright 2022 The Tilt Brush Authors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//      http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.


using TMPro;
using UnityEngine;

namespace TiltBrush
{

    public enum SnapSettingsPanelToggleType
    {
        LockSnapTranslateX,
        LockSnapTranslateY,
        LockSnapTranslateZ,
        LockSnapAngleX,
        LockSnapAngleY,
        LockSnapAngleZ,
        SnapToGuides,
        StraightEdgeEndpointSnap
    }

    public class SnapSettingsPanel : BasePanel
    {
        private const string kShowHeightPreference = "ShowDrawingHeight";
        private const string kShowGridPreference = "ShowFloorGrid";
        private const string kShowOriginPreference = "ShowCalibrationOrigin";
        private static bool? s_ShowGrid;
        private static bool? s_ShowOrigin;
        private const string kShowConstructionPlanePreference = "ShowConstructionPlane";
        private static bool? s_ShowConstructionPlane;
        private const string kAnchorToGeometryPreference = "BuildPlaneAnchorToGeometry";
        private const string kOrientToGeometryPreference = "BuildPlaneOrientToGeometry";
        private static bool? s_AnchorToGeometry;
        private static bool? s_OrientToGeometry;
        private const string kSnapToSlabPreference = "BuildPlaneSnapPointsToSlab";
        private static bool? s_SnapToSlab;

        [SerializeField] private TextActionButton m_CalibrationButton;
        [SerializeField] private TextActionButton m_ResetGridOriginButton;
        [SerializeField] private TextMeshPro m_CalibrationHint;
        [SerializeField] private TextMeshPro m_BuildPlaneHeightValue;
        [SerializeField] private TextActionButton m_SetBuildPlaneButton;
        [SerializeField] private ActionButton[] m_BuildPlaneHeightButtons;
        [SerializeField] private TextActionButton m_ShowHeightButton;
        [SerializeField] private TextActionButton m_ShowGridButton;
        [SerializeField] private TextActionButton m_ShowOriginButton;
        [SerializeField] private TextActionButton m_ShowConstructionPlaneButton;
        [SerializeField] private TextActionButton m_AnchorToGeometryButton;
        [SerializeField] private TextActionButton m_OrientToGeometryButton;
        [SerializeField] private TextActionButton m_SnapToSlabButton;
        [SerializeField] private TextMeshPro m_SceneScaleValue;
        [SerializeField] private ActionButton m_SceneScaleDecrease;
        [SerializeField] private ActionButton m_SceneScaleIncrease;

        private TextMeshPro m_CalibrationLabel;
        private TextMeshPro m_ShowHeightLabel;
        private (bool Available, bool Active)? m_CalibrationState;
        private int? m_DisplayedBuildPlaneHeight;
        private bool? m_BuildPlaneHeightAvailable;
        private (bool Available, bool Active)? m_BuildPlanePlacementState;
        private bool? m_DisplayedShowHeight;
        private (int Tenths, bool Available)? m_DisplayedSceneScale;

        public static bool ShowHeight => PlayerPrefs.GetInt(kShowHeightPreference, 1) != 0;
        public static bool ShowGrid => s_ShowGrid ??= PlayerPrefs.GetInt(kShowGridPreference, 0) != 0;
        internal static bool ShowOrigin => s_ShowOrigin ??= PlayerPrefs.GetInt(kShowOriginPreference, 0) != 0;
        internal static bool ShowConstructionPlane =>
            s_ShowConstructionPlane ??= PlayerPrefs.GetInt(kShowConstructionPlanePreference, 0) != 0;
        internal static bool AnchorToGeometry =>
            s_AnchorToGeometry ??= PlayerPrefs.GetInt(kAnchorToGeometryPreference, 0) != 0;
        internal static bool OrientToGeometry =>
            s_OrientToGeometry ??= PlayerPrefs.GetInt(kOrientToGeometryPreference, 0) != 0;
        internal static bool SnapToSlab =>
            s_SnapToSlab ??= PlayerPrefs.GetInt(kSnapToSlabPreference, 0) != 0;

        public override void InitPanel()
        {
            base.InitPanel();
            if (m_CalibrationButton != null)
                m_CalibrationLabel = m_CalibrationButton.GetComponentInChildren<TextMeshPro>();
            if (m_ShowHeightButton != null)
                m_ShowHeightLabel = m_ShowHeightButton.GetComponentInChildren<TextMeshPro>();
            m_ShowGridButton?.SetButtonSelected(ShowGrid);
            m_ShowOriginButton?.SetButtonSelected(ShowOrigin);
            UpdateConstructionPlaneToggle();
            m_AnchorToGeometryButton?.SetButtonSelected(AnchorToGeometry);
            m_OrientToGeometryButton?.SetButtonSelected(OrientToGeometry);
            m_SnapToSlabButton?.SetButtonSelected(SnapToSlab);
            RefreshReadouts();
        }

        private void Update()
        {
            BaseUpdate();
            RefreshReadouts();
        }

        private void RefreshReadouts()
        {
            if (m_CalibrationLabel != null)
                UpdateCalibrationControls();
            if (m_BuildPlaneHeightValue != null)
                UpdateBuildPlaneHeight();
            if (m_SetBuildPlaneButton != null)
                UpdateBuildPlanePlacementButton();
            if (m_ShowHeightLabel != null)
                UpdateShowHeight();
            if (m_SceneScaleValue != null)
                UpdateSceneScale();
        }

        public void ToggleShowGrid()
        {
            bool visible = !ShowGrid;
            s_ShowGrid = visible;
            PlayerPrefs.SetInt(kShowGridPreference, visible ? 1 : 0);
            PlayerPrefs.Save();
            m_ShowGridButton.SetButtonSelected(visible);
            SelectionManager.m_Instance?.UpdateSnapGridVisualization();
        }

        public void ToggleShowOrigin()
        {
            bool visible = !ShowOrigin;
            s_ShowOrigin = visible;
            PlayerPrefs.SetInt(kShowOriginPreference, visible ? 1 : 0);
            PlayerPrefs.Save();
            m_ShowOriginButton?.SetButtonSelected(visible);
        }

        public void ToggleShowConstructionPlane()
        {
            bool show = !ShowConstructionPlane;
            s_ShowConstructionPlane = show;
            PlayerPrefs.SetInt(kShowConstructionPlanePreference, show ? 1 : 0);
            PlayerPrefs.Save();
            UpdateConstructionPlaneToggle();
            SelectionManager.m_Instance?.UpdateSnapGridVisualization();
        }

        public void ToggleAnchorToGeometry()
        {
            bool value = !AnchorToGeometry;
            s_AnchorToGeometry = value;
            PlayerPrefs.SetInt(kAnchorToGeometryPreference, value ? 1 : 0);
            PlayerPrefs.Save();
            m_AnchorToGeometryButton.SetButtonSelected(value);
            RefreshRailDraftSupport();
        }

        public void ToggleOrientToGeometry()
        {
            bool value = !OrientToGeometry;
            s_OrientToGeometry = value;
            PlayerPrefs.SetInt(kOrientToGeometryPreference, value ? 1 : 0);
            PlayerPrefs.Save();
            m_OrientToGeometryButton.SetButtonSelected(value);
            RefreshRailDraftSupport();
        }

        public void ToggleSnapToSlab()
        {
            bool value = !SnapToSlab;
            s_SnapToSlab = value;
            PlayerPrefs.SetInt(kSnapToSlabPreference, value ? 1 : 0);
            PlayerPrefs.Save();
            m_SnapToSlabButton.SetButtonSelected(value);
            RefreshRailDraftSupport();
        }

        private static void RefreshRailDraftSupport()
        {
            if (SketchSurfacePanel.m_Instance?.ActiveTool is FreePaintTool drawing)
                drawing.RefreshRailDraftSupport();
        }

        private void UpdateConstructionPlaneToggle()
        {
            if (m_ShowConstructionPlaneButton == null)
                return;
            bool show = ShowConstructionPlane;
            m_ShowConstructionPlaneButton.SetButtonSelected(show);
            string label = show ? "Drawing Grid On" : "Drawing Grid Off";
            m_ShowConstructionPlaneButton.m_ButtonLabel = label;
            m_ShowConstructionPlaneButton.GetComponentInChildren<TextMeshPro>(true).text = label;
        }

        public void ToggleShowHeight()
        {
            PlayerPrefs.SetInt(kShowHeightPreference, ShowHeight ? 0 : 1);
            PlayerPrefs.Save();
            UpdateShowHeight();
        }

        private void UpdateShowHeight()
        {
            bool showHeight = ShowHeight;
            if (m_DisplayedShowHeight == showHeight)
                return;

            m_ShowHeightButton.SetButtonSelected(showHeight);
            m_ShowHeightLabel.text = showHeight ? "Height On" : "Height Off";
            m_DisplayedShowHeight = showHeight;
        }

        public void ToggleGridCalibration()
        {
            var controls = SketchControlsScript.m_Instance;
            if (controls == null)
                return;

            controls.SetGridCalibration(!controls.GridCalibrationActive);
            UpdateCalibrationControls();
        }

        public void ResetGridOriginToController()
        {
            SketchControlsScript.m_Instance?.ResetGridOriginToController();
        }

        public override void OnWidgetHide()
        {
            base.OnWidgetHide();
            var controls = SketchControlsScript.m_Instance;
            if (Type == PanelType.SceneSettings)
                controls?.SetGridCalibration(false);
            else if (Type == PanelType.ConstructionPlane)
                controls?.SetBuildPlanePlacement(false);
        }

        public void ToggleBuildPlanePlacement()
        {
            var controls = SketchControlsScript.m_Instance;
            if (controls == null)
                return;

            controls.SetBuildPlanePlacement(!controls.BuildPlanePlacementActive);
            UpdateBuildPlanePlacementButton();
        }

        private void UpdateBuildPlanePlacementButton()
        {
            var controls = SketchControlsScript.m_Instance;
            bool active = controls?.BuildPlanePlacementActive == true;
            bool available = active || controls?.CanPositionBuildPlane == true;
            if (m_BuildPlanePlacementState == (available, active))
                return;

            m_SetBuildPlaneButton.SetButtonAvailable(available);
            m_SetBuildPlaneButton.SetButtonSelected(active);
            m_SetBuildPlaneButton.GetComponentInChildren<TextMeshPro>(true).text = active ? "Finish" : "Set Build Plane";
            m_BuildPlanePlacementState = (available, active);
        }

        public void StepBuildPlaneHeight(int halfInchSteps)
        {
            if (App.Instance == null || App.Scene == null)
                return;
            App.Scene.StepConstructionPlane(halfInchSteps);
            UpdateBuildPlaneHeight();
        }

        public void StepSceneScale(int tenths)
        {
            if (App.Instance != null)
                App.Scene?.StepSceneScale(tenths);
            UpdateSceneScale();
        }

        private void UpdateSceneScale()
        {
            var scene = App.Instance != null ? App.Scene : null;
            int tenths = scene?.SceneScaleTenths ?? SceneScript.DefaultSceneScaleTenths;
            bool available = scene?.CanEditSceneScale == true;
            var state = (tenths, available);
            if (m_DisplayedSceneScale == state)
                return;

            m_SceneScaleValue.SetText("{0:1}x", tenths / 10f);
            m_SceneScaleDecrease.SetButtonAvailable(available && tenths > SceneScript.MinSceneScaleTenths);
            m_SceneScaleIncrease.SetButtonAvailable(available && tenths < SceneScript.MaxSceneScaleTenths);
            m_DisplayedSceneScale = state;
        }

        private void UpdateBuildPlaneHeight()
        {
            var scene = App.Instance != null ? App.Scene : null;
            bool available = scene != null && scene.CanEditFloorHeight;
            if (m_BuildPlaneHeightAvailable != available)
            {
                foreach (var button in m_BuildPlaneHeightButtons)
                    button.SetButtonAvailable(available);
                m_BuildPlaneHeightAvailable = available;
            }

            int height = scene?.DisplayedBuildPlaneOffsetHalfInches ?? 0;
            if (m_DisplayedBuildPlaneHeight != height)
            {
                long magnitude = System.Math.Abs((long)height);
                string sign = height < 0 ? "-" : height > 0 ? "+" : "";
                string fraction = magnitude % 2 != 0 ? ".5" : "";
                m_BuildPlaneHeightValue.text = $"{sign}{magnitude / 24} ft {magnitude % 24 / 2}{fraction} in";
                m_DisplayedBuildPlaneHeight = height;
            }
        }

        private void UpdateCalibrationControls()
        {
            var controls = SketchControlsScript.m_Instance;
            bool active = controls != null && controls.GridCalibrationActive;
            bool available = active || (controls != null && controls.CanCalibrateGrid);
            var state = (Available: available, Active: active);
            if (m_CalibrationState == state)
                return;

            if (m_CalibrationState?.Available != available)
            {
                m_CalibrationButton.SetButtonAvailable(available);
                m_ResetGridOriginButton?.SetButtonAvailable(available);
            }
            m_CalibrationButton.SetButtonSelected(active);
            m_CalibrationLabel.text = active ? "Finish" : "Calibrate";
            m_CalibrationHint.text = active ? "Follow the arrow to the origin\nOne grip moves. Two rotate." : "";
            m_CalibrationState = state;
        }

        public void HandleToggle(SnapSettingsPanelToggleButton btn)
        {
            switch (btn.m_ButtonType)
            {
                case SnapSettingsPanelToggleType.LockSnapTranslateX:
                    SelectionManager.m_Instance.m_EnableSnapTranslationX = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.LockSnapTranslateY:
                    SelectionManager.m_Instance.m_EnableSnapTranslationY = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.LockSnapTranslateZ:
                    SelectionManager.m_Instance.m_EnableSnapTranslationZ = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.LockSnapAngleX:
                    SelectionManager.m_Instance.m_EnableSnapRotationX = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.LockSnapAngleY:
                    SelectionManager.m_Instance.m_EnableSnapRotationY = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.LockSnapAngleZ:
                    SelectionManager.m_Instance.m_EnableSnapRotationZ = btn.ToggleState;
                    break;
                case SnapSettingsPanelToggleType.StraightEdgeEndpointSnap:
                    PointerManager.m_Instance.StraightEdgeGuide.EndpointSnappingEnabled =
                        btn.ToggleState;
                    break;
            }
        }

        public void HandleSnapSelectionToGrid()
        {
            TransformItems.SnapSelectionToGrid();
        }

        public void HandleToggleSnapToGuides()
        {
            WidgetManager.m_Instance.m_EnableSnapToGuides = !WidgetManager.m_Instance.m_EnableSnapToGuides;
        }

        public void HandleSnapSelectedRotationAngles()
        {
            TransformItems.SnapSelectedRotationAngles();
        }
    }
} // namespace TiltBrush
