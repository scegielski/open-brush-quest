// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using OpenBrush.Multiplayer;
using TMPro;
using UnityEngine;
using CopingKind = TiltBrush.TransitionBrush.CopingKind;
using SettingsKind = TiltBrush.FreePaintTool.TransitionSettingsKind;

namespace TiltBrush
{
    public class TransitionSettingsPanel : BasePanel
    {
        private enum Content { Empty, Brush, Transition, SteelCoping, PoolCoping, PoolTile, Icing, DuctTape, Slab, Obstacle, Rail, Stairs }

        [SerializeField] private TextMeshPro m_ContextLabel;
        [SerializeField] private TextMeshPro m_PrimaryLabel;
        [SerializeField] private TextMeshPro m_PrimaryValue;
        [SerializeField] private TextMeshPro m_DepthLabel;
        [SerializeField] private TextMeshPro m_DeckDepthValue;
        [SerializeField] private TextMeshPro m_TileRowsValue;
        [SerializeField] private Transform m_PrimaryControls;
        [SerializeField] private Transform m_DepthControls;
        [SerializeField] private Transform m_RampControls;
        [SerializeField] private Transform m_TileRowsControls;
        [SerializeField] private Transform m_TileColorControls;
        [SerializeField] private SpriteRenderer m_TileColorSwatch;
        [SerializeField] private GameObject m_TileColorPopup;
        [SerializeField] private TextActionButton m_MaterialsButton;
        [SerializeField] private TextActionButton m_AutoOrientButton;
        [SerializeField] private TextActionButton m_PassthroughButton;
        [SerializeField] private TextActionButton m_FloorCutoutButton;
        [SerializeField] private TextActionButton[] m_CopingOptions;
        [SerializeField] private TextActionButton[] m_TileOptions;
        [SerializeField] private TextActionButton[] m_DeckOptions;
        [SerializeField] private GameObject m_SlabEdges;
        [SerializeField] private TextActionButton[] m_SlabEdgeButtons;

        private FreePaintTool.TransitionSettings? m_DisplayedSettings;
        private (bool Available, bool Enabled)? m_DisplayedPassthrough;
        private bool? m_DisplayedFloorCutout;
        private (BrushDescriptor Brush, bool Selected)? m_DisplayedBrush;
        private (Content Content, bool MaterialsPage, CopingKind Coping, bool Tile, bool FloorCutout)? m_Layout;
        private float m_DisplayedMeasuredSize = float.NaN;
        private (int Width, int Grid, int Edges, bool Selected)? m_DisplayedSlab;
        private (int Width, int Detail, bool Selected)? m_DisplayedObstacle;
        private TextMeshPro[] m_SlabEdgeLabels;
        private static readonly string[] SlabEdgeNames = { "Left", "Right", "Start", "End" };
        private bool m_MaterialsPage;
        private TextMeshPro m_AutoOrientLabel;

        private static FreePaintTool ActiveTool =>
            SketchSurfacePanel.m_Instance?.ActiveTool as FreePaintTool;

        private static FreePaintTool SlabSettingsTool
        {
            get
            {
                var surface = SketchSurfacePanel.m_Instance;
                return surface?.ActiveTool switch
                {
                    FreePaintTool brush => brush,
                    EraserTool => surface.GetToolOfType(BaseTool.ToolType.FreePaintTool) as FreePaintTool,
                    _ => null,
                };
            }
        }

        public override void InitPanel()
        {
            if (PanelManager.m_Instance.IsMobileManagedDock(Type))
                m_PanelDescriptionPrefab = null;

            base.InitPanel();
            m_AutoOrientLabel = m_AutoOrientButton.GetComponentInChildren<TextMeshPro>(true);
            m_SlabEdgeLabels = System.Array.ConvertAll(m_SlabEdgeButtons, button => button.GetComponentInChildren<TextMeshPro>(true));
            UpdateReadouts();
        }

        public void StepPrimaryDimension(int direction)
        {
            var slabTool = SlabSettingsTool;
            if (slabTool != null && slabTool.TryGetSlabSettings(out _, out _))
            {
                slabTool.StepSlabDimensions(direction, 0);
                UpdateReadouts();
                return;
            }

            var tool = ActiveTool;
            if (tool == null)
                return;

            if (tool.TryGetObstacleWidth(out _, out _, out _))
            {
                tool.StepObstacleWidth(direction);
                UpdateReadouts();
                return;
            }

            if (tool.TryGetTransitionSettings(out var settings))
            {
                bool materialsPage = m_MaterialsPage && CanShowMaterialsPage(settings);
                if (settings.Kind == SettingsKind.SteelCoping)
                    settings.SteelDiameterHalfInches += direction * 2;
                else if (materialsPage && settings.Options.Coping == CopingKind.Steel)
                    settings.SteelDiameterHalfInches += direction;
                else if (materialsPage && settings.Options.Coping == CopingKind.Pool)
                    settings.Finish.PoolRadiusHalfInches += direction;
                else if (settings.Kind == SettingsKind.PoolTile || materialsPage)
                    settings.TileRows += direction;
                else
                    settings.RadiusHalfInches += direction;
                tool.SetTransitionSettings(settings);
            }
            else
                tool.StepMeasuredBrushSize(direction);
            UpdateReadouts();
        }

        public void ToggleMaterialsPage()
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || !CanShowMaterialsPage(settings))
                return;

            m_MaterialsPage = !m_MaterialsPage;
            UpdateReadouts();
        }

        public void StepTileRows(int direction)
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || !HasTile(settings))
                return;

            settings.TileRows += direction;
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void PickTileColor()
        {
            var tool = ActiveTool;
            if (PanelPopUp != null || tool == null || !tool.TryGetTransitionSettings(out var settings) || !HasTile(settings))
                return;

            var stroke = tool.TransitionSettingsStroke;
            var brush = tool.TransitionSettingsBrush;
            var popup = CreatePopUp(m_TileColorPopup, Vector3.zero, explicitPosition: false,
                transition: true, sDelayedText: "Tile Color").GetComponent<DraftColorPickerPopUpWindow>();
            popup.ColorPicker.UpdatesActiveTool = false;
            popup.BindColor(ReadColor, ApplyColor);

            bool TryReadTileSettings(out FreePaintTool.TransitionSettings current)
            {
                current = default;
                return tool == ActiveTool && tool.TransitionSettingsStroke == stroke &&
                    tool.TransitionSettingsBrush == brush && tool.TryGetTransitionSettings(out current) && HasTile(current);
            }

            Color? ReadColor()
            {
                if (!TryReadTileSettings(out var current))
                    return null;
                if (current.Finish.TileColor.a != 0)
                    return (Color)current.Finish.TileColor;
                // Start with the default pale-blue glaze tinted by the stroke's base color.
                var tint = stroke != null ? stroke.m_Color : App.BrushColor.CurrentColor;
                return new Color(Mathf.Clamp01(0.62f * (0.25f + 1.5f * tint.r)),
                    Mathf.Clamp01(0.78f * (0.25f + 1.5f * tint.g)),
                    Mathf.Clamp01(0.88f * (0.25f + 1.5f * tint.b)));
            }

            void ApplyColor(Color color)
            {
                if (!TryReadTileSettings(out var current))
                    return;
                color.a = 1f;
                current.Finish.TileColor = color;
                tool.SetTransitionSettings(current);
                UpdateReadouts();
            }
        }

        public void ResetTileColor()
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || !HasTile(settings))
                return;
            settings.Finish.TileColor = default;
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void StepDeckDepth(int direction)
        {
            var slabTool = SlabSettingsTool;
            if (slabTool != null && slabTool.TryGetSlabSettings(out _, out _))
            {
                slabTool.StepSlabDimensions(0, direction);
                UpdateReadouts();
                return;
            }

            var tool = ActiveTool;
            if (tool != null && tool.TryGetObstacleWidth(out _, out _, out _))
            {
                tool.StepObstacleDetail(direction);
                UpdateReadouts();
                return;
            }
            if (m_MaterialsPage && tool != null && tool.TryGetTransitionSettings(out var settings) &&
                settings.Options.Coping == CopingKind.Pool)
            {
                settings.Finish.PoolDepthHalfInches += direction;
                tool.SetTransitionSettings(settings);
            }
            else
            {
                tool?.StepTransitionDeckDepth(direction);
            }
            UpdateReadouts();
        }

        public void SetCoping(int selection)
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || settings.Kind != SettingsKind.Ramp)
                return;

            settings.Options = new TransitionBrush.SurfaceOptions(
                (TransitionBrush.CopingKind)selection, settings.Options.Tile, settings.Options.Deck);
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void SetTile(int enabled)
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || settings.Kind != SettingsKind.Ramp)
                return;

            settings.Options = new TransitionBrush.SurfaceOptions(
                settings.Options.Coping, enabled != 0, settings.Options.Deck);
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void SetDeck(int enabled)
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || settings.Kind != SettingsKind.Ramp)
                return;

            settings.Options = new TransitionBrush.SurfaceOptions(
                settings.Options.Coping, settings.Options.Tile, enabled != 0);
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void ToggleAutoOrient()
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetTransitionSettings(out var settings) || settings.Kind != SettingsKind.Ramp)
                return;

            settings.AutoOrient = !settings.AutoOrient;
            tool.SetTransitionSettings(settings);
            UpdateReadouts();
        }

        public void ToggleRampPassthrough()
        {
            var tool = ActiveTool;
            if (tool == null || !tool.TryGetBrushPassthrough(out bool enabled, out _))
                return;

            tool.SetBrushPassthrough(!enabled);
            UpdateReadouts();
        }

        public void ToggleFloorCutout()
        {
            ActiveTool?.ToggleTransitionFloorCutout();
            UpdateReadouts();
        }

        public void CycleSlabEdge(int edge)
        {
            if (MultiplayerManager.m_Instance.IsViewOnly)
                return;
            SlabSettingsTool?.CycleSlabEdge(edge);
            UpdateReadouts();
        }

        private void Update()
        {
            BaseUpdate();
            UpdateReadouts();
        }

        private void UpdateReadouts()
        {
            var tool = ActiveTool;
            bool enabled = false;
            bool passthroughSelection = false;
            bool hasPassthrough = tool != null && tool.TryGetBrushPassthrough(out enabled, out passthroughSelection);
            var passthrough = (Available: hasPassthrough, Enabled: enabled && hasPassthrough);
            if (m_DisplayedPassthrough != passthrough)
            {
                if (m_DisplayedPassthrough?.Available != hasPassthrough)
                    m_PassthroughButton.SetButtonAvailable(hasPassthrough);
                m_PassthroughButton.SetButtonSelected(passthrough.Enabled);
                m_DisplayedPassthrough = passthrough;
            }

            bool? floorCutout = tool != null && tool.TryGetTransitionFloorCutout(out bool cutoutEnabled)
                ? cutoutEnabled : null;
            bool cutoutChanged = m_DisplayedFloorCutout != floorCutout;
            m_DisplayedFloorCutout = floorCutout;

            var slabTool = SlabSettingsTool;
            if (slabTool != null && slabTool.TryGetSlabSettings(out var slab, out bool selected))
            {
                m_DisplayedSettings = null;
                m_MaterialsPage = false;
                var construction = slabTool.GetConstructionSettings();
                var values = (slab.WidthHalfInches, slab.GridHalfInches, construction.SlabEdgeCoping, selected);
                if (ApplyLayout(Content.Slab) || m_DisplayedSlab != values)
                {
                    m_ContextLabel.text = selected ? "Selected Slab" : "Slab";
                    m_PrimaryValue.text = TransitionBrush.FormatFeetAndInches(slab.WidthHalfInches * 0.5f);
                    m_DeckDepthValue.text = TransitionBrush.FormatFeetAndInches(slab.GridHalfInches * 0.5f);
                    for (int edge = 0; edge < m_SlabEdgeButtons.Length; ++edge)
                    {
                        var kind = construction.GetSlabEdge(edge);
                        m_SlabEdgeLabels[edge].text = $"{SlabEdgeNames[edge]}: {kind}";
                        m_SlabEdgeButtons[edge].SetButtonSelected(kind != CopingKind.None);
                    }
                    m_DisplayedSlab = values;
                }
                return;
            }

            if (tool != null && tool.TryGetObstacleWidth(out var brush, out int width, out bool obstacleSelected))
            {
                m_DisplayedSettings = null;
                m_MaterialsPage = false;
                Content shape = ObstacleBrush.ShapeFor(brush) switch
                {
                    ObstacleBrush.Shape.Rail => Content.Rail,
                    ObstacleBrush.Shape.Stairs => Content.Stairs,
                    _ => Content.Obstacle,
                };
                var construction = tool.GetConstructionSettings();
                int detail = shape == Content.Rail ? construction.RailRadiusHalfInches : construction.StairTreads;
                var values = (width, detail, obstacleSelected);
                if (ApplyLayout(shape) || m_DisplayedObstacle != values)
                {
                    m_PrimaryValue.text = TransitionBrush.FormatFeetAndInches(width * 0.5f);
                    m_DeckDepthValue.text = shape == Content.Rail ? FormatInches(detail == 0 ? 1f : detail * 0.5f) :
                        detail > 0 ? detail.ToString() : "Auto";
                    m_DisplayedObstacle = values;
                }
                string name = brush.m_DurableName;
                m_ContextLabel.text = obstacleSelected ? "Selected " + name : name;
                return;
            }

            if (tool == null || !tool.TryGetTransitionSettings(out var settings))
            {
                m_DisplayedSettings = null;
                m_MaterialsPage = false;
                if (tool != null && tool.TryGetMeasuredBrushSize(out var dimension, out float inches, out bool isSelection))
                {
                    bool icing = dimension == FreePaintTool.MeasuredBrushDimension.IcingRadius;
                    if (ApplyLayout(icing ? Content.Icing : Content.DuctTape) || inches != m_DisplayedMeasuredSize)
                        m_PrimaryValue.text = FormatInches(inches);
                    m_DisplayedMeasuredSize = inches;
                    m_ContextLabel.text = icing ? (isSelection ? "Selected Icing" : "Icing")
                        : (isSelection ? "Selected Duct Tape" : "Duct Tape");
                }
                else if (hasPassthrough)
                {
                    var brushContext = (Brush: tool.TransitionSettingsBrush, Selected: passthroughSelection);
                    if (ApplyLayout(Content.Brush) || m_DisplayedBrush != brushContext)
                    {
                        string displayName = brushContext.Brush != null ? brushContext.Brush.m_DurableName : "Brush";
                        m_ContextLabel.text = brushContext.Selected ? "Selected " + displayName : displayName;
                        m_DisplayedBrush = brushContext;
                    }
                }
                else if (ApplyLayout(Content.Empty))
                    m_ContextLabel.text = "Select a brush or curve";
                return;
            }

            var content = settings.Kind switch
            {
                SettingsKind.SteelCoping => Content.SteelCoping,
                SettingsKind.PoolCoping => Content.PoolCoping,
                SettingsKind.PoolTile => Content.PoolTile,
                _ => Content.Transition,
            };
            bool ramp = content == Content.Transition;
            if (!CanShowMaterialsPage(settings))
                m_MaterialsPage = false;
            bool tile = HasTile(settings);
            bool layoutChanged = ApplyLayout(content, settings.Options.Coping, tile);
            if (m_FloorCutoutButton.gameObject.activeSelf && (layoutChanged || cutoutChanged))
                m_FloorCutoutButton.SetButtonSelected(floorCutout == true);

            var previous = m_DisplayedSettings;
            if (layoutChanged || previous?.IsSelection != settings.IsSelection)
                m_ContextLabel.text = content switch
                {
                    Content.PoolCoping => settings.IsSelection ? "Selected Pool Coping" : "Pool Coping",
                    Content.SteelCoping => settings.IsSelection ? "Selected Steel Coping" : "Steel Coping",
                    Content.PoolTile => settings.IsSelection ? "Selected Pool Tile" : "Pool Tile",
                    Content.Transition when m_MaterialsPage => "Transition Materials",
                    _ => settings.IsSelection ? "Selected Transition" : "New Transition",
                };
            if (layoutChanged || previous?.RadiusHalfInches != settings.RadiusHalfInches ||
                previous?.SteelDiameterHalfInches != settings.SteelDiameterHalfInches ||
                previous?.Finish.PoolRadiusHalfInches != settings.Finish.PoolRadiusHalfInches ||
                previous?.TileRows != settings.TileRows)
            {
                UpdatePrimaryValue(content, settings);
            }
            if (layoutChanged || previous?.DepthHalfInches != settings.DepthHalfInches ||
                previous?.MixedDeckDepth != settings.MixedDeckDepth ||
                previous?.Finish.PoolDepthHalfInches != settings.Finish.PoolDepthHalfInches)
            {
                m_DeckDepthValue.text = m_MaterialsPage ? FormatInches(settings.Finish.PoolDepthHalfInches * 0.5f)
                    : content == Content.PoolCoping ? FormatInches(settings.DepthHalfInches * 0.5f)
                    : settings.MixedDeckDepth ? "Mixed"
                    : TransitionBrush.FormatFeetAndInches(settings.DepthHalfInches * 0.5f);
            }
            if (tile && (layoutChanged || previous?.TileRows != settings.TileRows))
                m_TileRowsValue.SetText("{0:0}", settings.TileRows);
            var tileColor = settings.Finish.TileColor;
            if (tile && (layoutChanged || !tileColor.Equals(previous?.Finish.TileColor ?? default)))
            {
                m_TileColorSwatch.enabled = tileColor.a != 0;
                m_TileColorSwatch.color = tileColor;
            }
            if (ramp && !m_MaterialsPage)
            {
                if (layoutChanged || previous?.Options.Coping != settings.Options.Coping)
                    SelectOption(m_CopingOptions, (int)settings.Options.Coping);
                if (layoutChanged || previous?.Options.Tile != settings.Options.Tile)
                    SelectOption(m_TileOptions, settings.Options.Tile ? 1 : 0);
                if (layoutChanged || previous?.Options.Deck != settings.Options.Deck)
                    SelectOption(m_DeckOptions, settings.Options.Deck ? 1 : 0);
                if (layoutChanged || previous?.AutoOrient != settings.AutoOrient)
                {
                    string autoOrientLabel = settings.AutoOrient ? "Auto Orient: On" : "Auto Orient: Off";
                    m_AutoOrientButton.m_ButtonLabel = autoOrientLabel;
                    m_AutoOrientLabel.text = autoOrientLabel;
                    m_AutoOrientButton.SetButtonSelected(settings.AutoOrient);
                }
            }

            m_DisplayedSettings = settings;
        }

        private static string FormatInches(float inches) => $"{inches:0.###} in";

        private static bool HasTile(FreePaintTool.TransitionSettings settings) =>
            settings.Kind == SettingsKind.PoolTile || (settings.Kind == SettingsKind.Ramp && settings.Options.Tile);

        private static bool CanShowMaterialsPage(FreePaintTool.TransitionSettings settings) =>
            settings.Kind == SettingsKind.Ramp && (settings.Options.Coping != CopingKind.None || settings.Options.Tile);

        private void UpdatePrimaryValue(Content content, FreePaintTool.TransitionSettings settings)
        {
            float radius = settings.RadiusHalfInches * 0.5f;
            if (m_MaterialsPage)
            {
                m_PrimaryValue.text = settings.Options.Coping switch
                {
                    CopingKind.Pool => FormatInches(settings.Finish.PoolRadiusHalfInches * 0.5f),
                    CopingKind.Steel => TransitionBrush.FormatFeetAndInches(settings.SteelDiameterHalfInches * 0.5f),
                    _ => settings.TileRows.ToString(),
                };
                return;
            }
            m_PrimaryValue.text = content switch
            {
                Content.SteelCoping => FormatInches(settings.SteelDiameterHalfInches * 0.25f),
                Content.PoolCoping => FormatInches(radius),
                Content.PoolTile => settings.TileRows.ToString(),
                _ => TransitionBrush.FormatFeetAndInches(radius),
            };
        }

        private bool ApplyLayout(Content content, CopingKind coping = CopingKind.None, bool tile = false)
        {
            bool showCutout = content == Content.Transition && !m_MaterialsPage && m_DisplayedFloorCutout.HasValue;
            var layout = (content, m_MaterialsPage, coping, tile, showCutout);
            if (m_Layout == layout)
                return false;
            m_Layout = layout;

            bool ramp = content == Content.Transition;
            bool mainRamp = ramp && !m_MaterialsPage;
            bool pool = content == Content.PoolCoping || (m_MaterialsPage && coping == CopingKind.Pool);
            bool tileSettings = tile && (m_MaterialsPage || content == Content.PoolTile);
            bool tileOnly = content == Content.PoolTile || (tileSettings && coping == CopingKind.None);
            bool slab = content == Content.Slab;
            bool obstacleDetail = content is Content.Rail or Content.Stairs;
            m_DepthControls.localPosition = Vector3.up * (pool || slab || obstacleDetail ? 0.465f : 0f);
            m_TileColorControls.localPosition = Vector3.up * (tileOnly ? 0.93f : 0f);
            m_PrimaryLabel.text = content is Content.DuctTape or Content.Slab or Content.Obstacle or Content.Rail or Content.Stairs ? "Width" : tileOnly ? "Tile Rows"
                : m_MaterialsPage && coping == CopingKind.Steel ? "Diameter"
                : m_MaterialsPage && pool ? "Lip Radius" : "Radius";
            m_DepthLabel.text = content switch
            {
                Content.Slab => "Grid Size",
                Content.Rail => "Radius",
                Content.Stairs => "Steps",
                _ => m_MaterialsPage && pool ? "Coping Depth" : pool ? "Depth" : "Deck Depth",
            };
            m_PrimaryControls.gameObject.SetActive(content is not (Content.Empty or Content.Brush));
            m_DepthControls.gameObject.SetActive(mainRamp || pool || slab || obstacleDetail);
            m_RampControls.gameObject.SetActive(mainRamp);
            m_SlabEdges.SetActive(slab);
            m_TileRowsControls.gameObject.SetActive(tileSettings && !tileOnly);
            m_TileColorControls.gameObject.SetActive(tileSettings);

            bool hasMaterials = ramp && (coping != CopingKind.None || tile);
            m_FloorCutoutButton.gameObject.SetActive(showCutout);
            if (showCutout)
            {
                // The selected loop adds one button to the footer.
                float spacing = hasMaterials ? 0.88f : 1.05f;
                float first = hasMaterials ? -1.5f * spacing : -spacing;
                float width = hasMaterials ? 0.90f : 0.96f;
                PlaceFooterButton(m_AutoOrientButton, first, width);
                PlaceFooterButton(m_PassthroughButton, first + spacing, width);
                PlaceFooterButton(m_FloorCutoutButton, first + 2f * spacing, width);
                PlaceFooterButton(m_MaterialsButton, first + 3f * spacing, width);
            }
            else
            {
                bool compact = mainRamp && hasMaterials;
                float buttonOffset = compact ? 1.05f : 0.86f;
                float buttonWidth = compact ? 0.96f : 1.45f;
                PlaceFooterButton(m_AutoOrientButton, -buttonOffset, buttonWidth);
                PlaceFooterButton(m_PassthroughButton,
                    compact ? 0f : mainRamp ? buttonOffset : hasMaterials ? -buttonOffset : 0f, buttonWidth);
                PlaceFooterButton(m_MaterialsButton, buttonOffset, buttonWidth);
            }
            m_PassthroughButton.gameObject.SetActive(content != Content.Empty);
            string materialsButtonLabel = m_MaterialsPage ? "Back" : "Materials";
            m_MaterialsButton.m_ButtonLabel = materialsButtonLabel;
            m_MaterialsButton.GetComponentInChildren<TextMeshPro>(true).text = materialsButtonLabel;
            m_MaterialsButton.gameObject.SetActive(hasMaterials);
            return true;
        }

        private static void PlaceFooterButton(TextActionButton button, float x, float width)
        {
            var position = button.transform.localPosition;
            position.x = x;
            button.transform.localPosition = position;
            button.SetLayoutWidth(width);
        }

        private static void SelectOption(TextActionButton[] buttons, int selected)
        {
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].SetButtonSelected(i == selected);
        }
    }
}
