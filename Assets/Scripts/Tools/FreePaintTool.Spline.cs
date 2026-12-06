// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using OpenBrush.Multiplayer;
using Unity.Profiling;
using UnityEngine;

namespace TiltBrush
{
    public partial class FreePaintTool
    {
        internal enum SplineAction
        {
            MoveAndRotate, Append, Insert, Delete, DeckDepth, ToggleLoop, NewSpline, SelectCurve, Draw, CutRamp, JoinRamps
        }

        internal enum TransitionSettingsKind { Ramp, SteelCoping, PoolCoping, PoolTile }

        internal struct TransitionSettings
        {
            internal TransitionSettingsKind Kind;
            internal int RadiusHalfInches;
            internal int DepthHalfInches;
            internal int SteelDiameterHalfInches;
            internal bool MixedDeckDepth;
            internal bool IsSelection;
            internal bool AutoOrient;
            internal TransitionBrush.SurfaceOptions Options;
            internal TransitionFinishSettings Finish;

            internal int TileRows
            {
                readonly get => TransitionBrush.TileRowsForPercent(Finish.TileRepeatPercent);
                set => Finish.TileRepeatPercent = TransitionBrush.TilePercentForRows(value);
            }
        }

        private const string kTransitionFinishPreference = "TransitionFinishOptions";
        private static TransitionFinishSettings? s_NewTransitionFinish;

        internal static TransitionFinishSettings NewTransitionFinish =>
            s_NewTransitionFinish ??= LoadTransitionFinish();

        private static TransitionFinishSettings LoadTransitionFinish()
        {
            string json = PlayerPrefs.GetString(kTransitionFinishPreference);
            if (string.IsNullOrEmpty(json))
                return default;
            try
            {
                return JsonUtility.FromJson<TransitionFinishSettings>(json);
            }
            catch (System.ArgumentException)
            {
                return default;
            }
        }

        private const float kSplineHandleSize = 0.065f;
        private const float kSplinePickRadius = 0.095f;
        private const float kSplineInsertRadius = 0.25f;
        private const float kSplineHandleGrabRadius = 0.16f;
        private const float kSplineHullWidth = 0.009f;
        private const float kSplineMinimumSpacing = 0.011f;
        private const float kSplineSelectReach = 12f * App.METERS_TO_UNITS;
        private const float kSplineSelectRayWidth = 0.0045f * App.METERS_TO_UNITS;
        private static readonly Color kSplineSelectRayColor = new(0.08f, 0.86f, 1f);
        private static readonly Color kSplineSelectHitColor = new(1f, 0.8f, 0.15f);
        private static readonly ProfilerMarker kRebuildDraftSplinePreview =
            new("FreePaintTool.RebuildDraftSplinePreview");

        // For Transition, scale holds the deck depth relative to the default depth (1).
        private readonly List<TrTransform> m_SplineKnots = new();
        private readonly List<TrTransform> m_SplineSamples = new();
        private readonly List<PointerManager.ControlPoint> m_SplineStrokePoints = new();
        private readonly List<Transform> m_SplineHandles = new();
        private readonly List<Plane> m_SplineKnotSurfaces = new();
        private Plane[] m_SplineSampleSurfaces;
        private bool m_PlacingTransitionKnot;
        private bool SplineIsRail => ObstacleBrush.ShapeFor(SplineBrush) == ObstacleBrush.Shape.Rail;
        private bool SplineUsesSurfaceBases => TransitionBrush.IsTransition(SplineBrush) || SplineIsRail;
        private readonly List<SlabBrush> m_AnchorSlabs = new();
        private readonly List<SlabBrush> m_KnotAnchorSlabs = new();
        private SlabBrush m_GrabbedKnotSlab;
        private bool m_GrabbedKnotAlignToSlab;
        private int m_SlabPointSnapFrame = -1;
        private Vector3 m_SlabPointSnapInput;
        private Vector3 m_SlabPointSnapResult;
        private readonly SplineStrokePicker m_SplineStrokePicker = new();
        private readonly Stack<(TrTransform[] Knots, bool Closed, bool AutoOrient, Plane[] KnotSurfaces)> m_SplineDraftUndo = new();
        private readonly Stack<(TrTransform[] Knots, bool Closed, bool AutoOrient, Plane[] KnotSurfaces)> m_SplineDraftRedo = new();
        private CanvasScript m_SplineCanvas;
        private SketchMemoryScript m_SplineMemory;
        private GameObject m_SplinePreview;
        private LineRenderer m_SplineHull;
        private Transform m_SplineInsertPreview;
        private int m_SplineInsertTarget = -1;
        private bool m_SplineInsertDrag;
        private LineRenderer m_SplineSelectRay;
        private Material m_SplineSelectRayMaterial;
        private Material m_SplineHullMaterial;
        private bool m_SplinePreviewDirty;
        private BaseBrushScript m_DraftSplinePreviewBrush;
        private BrushDescriptor m_DraftSplineDescriptor;
        private float m_DraftSplineSize;
        private float m_DraftSplineDeckDepth;
        private float m_DraftSplineBaseHeight;
        private float m_DraftSplineStartingDeckDepth;
        private TransitionBrush.SurfaceOptions? m_DraftSplineSurfaceOptions;
        private bool m_TransitionSettingsOpenedForPlacement;
        private TrTransform? m_TransitionSettingsPlacement;
        private Color m_DraftSplineColor;
        private int m_DraftSplineQuarterTurns;
        private SlabDimensions? m_NewSlabDimensions;
        private bool m_SlabDraftExceedsBudget;
        private Material m_SplineMaterial;
        private Material m_SplineSelectedMaterial;
        private Stroke m_RampJoinFirst;

        private bool UsesSplinePicking => m_SplineAction is SplineAction.SelectCurve or
            SplineAction.CutRamp or SplineAction.JoinRamps;

        private int m_DraggedSplineKnot = -1;
        private int m_HoveredSplineKnot = -1;
        private Vector3 m_SplineDragOffset;
        private Vector3 m_SplineMoveAtGrab;
        private bool m_SplineMoveStarted;
        private Quaternion m_SplineControllerAtGrab;
        private Quaternion m_SplineKnotAtGrab;
        private float? m_SplineRayDragDepth;
        private float m_SplineDrawRayMeters = 0.45f;
        private float m_DeckDepthAtGrab;
        private Vector3 m_DeckControllerAtGrab;
        private Vector3 m_DeckDragUp;
        private (TrTransform[] Knots, bool Closed, bool AutoOrient, Plane[] KnotSurfaces)? m_SplineDraftBeforeEdit;
        private bool m_SplineClosed;
        private bool m_DraftSplineAutoOrient;
        private bool m_DraftBrushPassthrough;
        private Stroke m_EditableSpline;
        private StrokeData m_SplineHeadingEditData;
        private BrushDescriptor m_SplineEditBrush;
        private bool m_EditingTransitionSpline;
        private PointerManager.ControlPoint[] m_LastAppliedSplinePoints;
        private TrTransform[] m_LastAppliedSplineControls;
        private BaseBrushScript m_SavedSplinePreviewBrush;
        private SplineAction m_SplineAction = SplineAction.Draw;
        private int m_SplineTopologyIndex = -1;
        private float m_SplineInsertionT;

        internal bool UsesSplinePreview => InputManager.m_Instance.AllowVrControllers &&
            App.VrSdk.GetControllerDof() == VrSdk.DoF.Six &&
            ApiManager.Instance.ForcePainting == ApiManager.ForcePaintingMode.None;
        internal bool OwnsSplineDraftHistory => UsesSplinePreview && m_SplineCanvas == App.ActiveCanvas &&
            m_EditableSpline == null &&
            (m_SplineKnots.Count > 0 || m_SplineDraftUndo.Count > 0 || m_SplineDraftRedo.Count > 0);
        internal bool CanUndoSplineDraft => m_DraggedSplineKnot < 0 && m_SplineDraftUndo.Count > 0;
        internal bool CanRedoSplineDraft => m_DraggedSplineKnot < 0 && m_SplineDraftRedo.Count > 0;
        private StrokeData SplineEditData => m_SplineHeadingEditData ?? m_EditableSpline;
        private BrushDescriptor SplineBrush => m_EditableSpline != null ? m_SplineEditBrush :
            m_DraftSplineDescriptor ?? PointerManager.m_Instance.MainPointer.CurrentBrush;
        internal Stroke TransitionSettingsStroke => m_EditableSpline;
        internal BrushDescriptor TransitionSettingsBrush => SplineBrush;
        private int DraftSplineQuarterTurns => m_DraftSplineDescriptor != null ?
            m_DraftSplineQuarterTurns : TransitionBrush.PreferredQuarterTurns;
        private float DraftSplineRadiusInches => m_DraftSplineDescriptor != null ?
            m_DraftSplineSize / TransitionBrush.UnitsPerInch : TransitionBrush.RadiusInches;
        private float DraftSplineDeckDepth => m_DraftSplineDescriptor != null ?
            m_DraftSplineDeckDepth : TransitionBrush.DeckDepthInches;
        private bool SplineTracksTransitionHeading => m_EditableSpline != null
            ? m_EditingTransitionSpline && TransitionBrush.HasControllerHeading(SplineEditData)
            : TransitionBrush.IsTransition(SplineBrush);
        private bool SplineUsesHeadingOffsets => m_EditingTransitionSpline &&
            TransitionBrush.HasHeadingOffsets(SplineEditData);
        private TransitionBrush.SurfaceOptions SplineSurfaceOptions => m_EditableSpline != null
            ? TransitionBrush.OptionsFor(SplineBrush, SplineEditData)
            : m_DraftSplineSurfaceOptions ?? TransitionBrush.OptionsFor(SplineBrush);
        private TransitionFinishSettings SplineFinish => m_EditableSpline != null
            ? m_EditableSpline.m_TransitionFinish : NewTransitionFinish;
        private bool SplineHasDeck => SplineSurfaceOptions.Deck;
        private bool SplineAutoOrientEnabled => m_EditableSpline == null ? m_DraftSplineAutoOrient :
            SplineCurve.AutoOrients(SplineEditData);
        private bool CanEditSelectedSplineKnots => m_EditableSpline == null || SplineCurve.IsEditable(m_EditableSpline);
        private bool IsDeckDepthAction => m_SplineAction == SplineAction.DeckDepth;

        private bool UpdateSplineDrawingMode()
        {
            var sketchControls = SketchControlsScript.m_Instance;
            bool canDraw = m_AllowDrawing && !m_EatInput && !m_ToolHidden &&
                App.Instance.IsInStateThatAllowsPainting() && sketchControls.IsFreepaintToolReady() &&
                !MultiplayerManager.m_Instance.IsViewOnly;

            // Temporarily suspend the draft while another input mode owns the pointer.
            if (!UsesSplinePreview)
            {
                ExitModularCoping();
                SetSplinePreviewVisible(false);
                HideTransitionSettingsPanel();
                if (ModularCopingBrush.IsModular(SplineBrush))
                {
                    m_PaintingActive = false;
                    PointerManager.m_Instance.EnableLine(false);
                    return true;
                }
                return false;
            }

            ClearSplineOnCanvasChange();

            m_PaintingActive = false;
            PointerManager.m_Instance.EnableLine(false);
            if (m_BimanualTape)
                EndBimanualTape();
            bool modularCoping = UsesModularCoping;
            if (modularCoping)
            {
                HideTransitionSettingsPanel();
                if (m_SplineAction == SplineAction.Draw && m_EditableSpline == null)
                {
                    SetSplinePreviewVisible(false);
                    UpdateModularCopingPlacement(canDraw);
                    return true;
                }
                CancelModularCopingPlacement();
                UpdateModularCopingPanel(canDraw);
            }
            else
                ExitModularCoping();
            if (!canDraw || App.ActiveCanvas == null)
            {
                PauseSplineInput();
                return true;
            }

            if (m_SplineCanvas == null)
                BeginSplineDraft();
            RefreshEditableSpline();
            if (!m_brushTrigger)
                ReleaseSplineKnot();
            if (!modularCoping)
                UpdateTransitionSettingsPanel(!m_brushTrigger);

            SetSplinePreviewVisible(true);
            if (UpdateSplinePanelShortcut())
                return true;

            if (UsesSplinePicking)
            {
                UpdateSplineSelection();
                return true;
            }
            if (modularCoping)
                return true;

            var worldFromCanvas = m_SplineCanvas.Pose;
            (Vector3 worldPosition, Quaternion worldRotation) = GetPointerPosition();
            var cursor = worldFromCanvas.inverse * TrTransform.TR(worldPosition, worldRotation);
            int highlighted = UpdateSplineEditRay(ref cursor, worldFromCanvas);
            var pointerPose = worldFromCanvas *
                (m_DraggedSplineKnot >= 0 ? m_SplineKnots[m_DraggedSplineKnot] : SnapSplineKnot(cursor));
            PointerManager.m_Instance.SetPointerTransform(InputManager.ControllerName.Brush,
                pointerPose.translation, pointerPose.rotation);
            UpdateSplineBrushPreview();

            for (int i = 0; i < m_SplineHandles.Count; i++)
            {
                bool selected = i == highlighted;
                m_SplineHandles[i].localScale = Vector3.one *
                    (kSplineHandleSize * (selected ? 1.5f : 1f) / worldFromCanvas.scale);
                m_SplineHandles[i].GetComponent<Renderer>().sharedMaterial =
                    selected ? m_SplineSelectedMaterial : m_SplineMaterial;
            }
            return true;
        }

        private void BeginSplineDraft()
        {
            m_SplineCanvas = App.ActiveCanvas;
            m_SplineMemory = SketchMemoryScript.m_Instance;
            m_SplineMemory.SketchClearing += OnSplineSketchClearing;
        }

        private void ClearSplineOnCanvasChange()
        {
            if (m_SplineCanvas == null || m_SplineCanvas == App.ActiveCanvas)
                return;

            CancelModularCopingPlacement();
            bool hadDraft = m_EditableSpline == null && m_SplineKnots.Count > 0;
            if (m_EditableSpline != null)
                ReleaseSplineKnot();
            ClearSplineDraft();
            if (hadDraft)
                ShowSplineHint("Spline canceled: drawing layer changed");
        }

        internal void StartDrawing()
        {
            EatInput();
            if (!UsesSplinePreview || App.ActiveCanvas == null ||
                BrushCatalog.IsSkaterStartBrush(PointerManager.m_Instance.MainPointer.CurrentBrush))
                return;

            ClearSplineOnCanvasChange();
            if (m_SplineCanvas == null && !UsesModularCoping)
                BeginSplineDraft();
            ChooseSplineAction(SplineAction.Draw);
        }

        internal bool TryFinishSplineForBrushChange(BrushDescriptor paletteBrush = null)
        {
            if (App.Instance == null || !App.Instance.IsInStateThatAllowsPainting() || !UsesSplinePreview)
                return true;

            bool fromPalette = paletteBrush != null;
            if (m_SplineCanvas != null && m_SplineCanvas == App.ActiveCanvas)
            {
                if (m_EditableSpline != null || OwnsSplineDraftHistory)
                    return TryFinishSplineAndStartAnother(keepTransitionSettings: false, nextAction: SplineAction.Draw);
                m_DraftSplineSurfaceOptions = null;
                if (fromPalette)
                {
                    m_DraftBrushPassthrough = false;
                    PauseSplineInput();
                }
            }

            if (fromPalette)
                EatInput();
            m_SplineAction = SplineAction.Draw;
            return true;
        }

        internal bool TryFinishSplineForStrokeTool()
        {
            if (m_SplineCanvas == null || m_SplineCanvas != App.ActiveCanvas || !UsesSplinePreview ||
                !App.Instance.IsInStateThatAllowsPainting())
                return true;

            bool finishesDraft = m_EditableSpline == null && m_SplineKnots.Count >= 2;
            return TryFinishSplineAndStartAnother(keepTransitionSettings: true,
                nextAction: finishesDraft || m_SplineAction == SplineAction.Draw
                    ? SplineAction.Draw : SplineAction.MoveAndRotate,
                completeDraftOnly: true);
        }

        private bool TryFinishSplineAndStartAnother(bool keepTransitionSettings, SplineAction nextAction,
            bool completeDraftOnly = false)
        {
            RefreshEditableSpline();
            PauseSplineInput();
            EatInput();
            bool hasCompleteDraft = m_EditableSpline == null && m_SplineKnots.Count >= 2;
            if (hasCompleteDraft && !CommitSpline())
            {
                ShowSplineHint(m_SlabDraftExceedsBudget
                    ? "Increase slab grid spacing or shorten the curve"
                    : "Separate overlapping points before finishing");
                return false;
            }
            if (completeDraftOnly && !hasCompleteDraft)
            {
                m_SplineAction = nextAction;
                return true;
            }

            var options = keepTransitionSettings ? m_DraftSplineSurfaceOptions : null;
            ClearSplineDraft();
            BeginSplineDraft();
            m_DraftSplineSurfaceOptions = options;
            m_SplineAction = nextAction;
            return true;
        }

        private void PlaceSplineKnot(TrTransform cursor)
        {
            if (m_SplineKnots.Count == SplineCurve.MaxKnots)
            {
                ShowSplineHint("Spline point limit reached");
                return;
            }
            if (m_DraftSplineDescriptor == null)
            {
                var pointer = PointerManager.m_Instance.MainPointer;
                m_DraftSplineDescriptor = pointer.CurrentBrush;
                m_DraftSplineSize = TransitionBrush.IsTransition(m_DraftSplineDescriptor)
                    ? TransitionBrush.RadiusInches * TransitionBrush.UnitsPerInch : pointer.BrushSizeAbsolute;
                m_DraftSplineDeckDepth = TransitionBrush.DeckDepthInches;
                m_DraftSplineStartingDeckDepth = m_DraftSplineDeckDepth;
                UpdateDraftSplineAppearance(pointer);
            }
            Quaternion controllerRotation = cursor.rotation;
            cursor = SnapSplineKnot(cursor);
            if (TransitionBrush.IsTransition(SplineBrush))
                cursor.scale = m_DraftSplineStartingDeckDepth / TransitionBrush.DefaultDeckDepthInches;
            if (SplineTracksTransitionHeading)
                cursor.rotation = SnapTransitionAngle(TransitionBrush.HorizontalOrientation(controllerRotation), m_SplineCanvas);

            BeginSplineKnotEdit();
            m_PlacingTransitionKnot = TransitionBrush.IsTransition(SplineBrush);
            m_DraggedSplineKnot = m_SplineKnots.Count;
            m_SplineTopologyIndex = m_DraggedSplineKnot;
            m_SplineDragOffset = Vector3.zero;
            AddSplineKnot(cursor, surface: SplineUsesSurfaceBases
                ? FindConstructionSurfaceBase(m_SplineCanvas, cursor.translation) : default);
            m_NextTransitionSurfaceQuery = 0f;
            SampleSpline();
            InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.035f);
        }

        private void AddSplineKnot(TrTransform cursor, int index = -1, Plane surface = default)
        {
            if (index < 0)
                index = m_SplineKnots.Count;
            m_SplineKnots.Insert(index, cursor);
            m_SplineKnotSurfaces.Insert(index, surface);
            var handle = CreateSplineMarker("Spline control point");
            handle.localPosition = cursor.translation;
            m_SplineHandles.Insert(index, handle);
        }

        private Transform CreateSplineMarker(string name)
        {
            var handle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            handle.name = name;
            var collider = handle.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            handle.transform.SetParent(m_SplinePreview.transform, false);
            handle.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return handle.transform;
        }

        private int FindHoveredSplineKnot(Vector3 position, float radius, bool endpointsOnly = false)
        {
            if (m_DraggedSplineKnot >= 0)
                return m_DraggedSplineKnot;

            int nearest = -1;
            float closest = radius * radius;
            for (int i = 0; i < m_SplineKnots.Count; i++)
            {
                if (endpointsOnly && i != 0 && i != m_SplineKnots.Count - 1)
                    continue;
                float distance = (m_SplineKnots[i].translation - position).sqrMagnitude;
                if (distance < closest)
                {
                    nearest = i;
                    closest = distance;
                }
            }

            // Give a previously hovered handle a slightly larger exit radius.
            const float exitRadiusFactor = 1.15f;
            float exitRadius = radius * exitRadiusFactor;
            if (nearest < 0 && m_HoveredSplineKnot >= 0 &&
                (!endpointsOnly || m_HoveredSplineKnot == 0 || m_HoveredSplineKnot == m_SplineKnots.Count - 1) &&
                (m_SplineKnots[m_HoveredSplineKnot].translation - position).sqrMagnitude < exitRadius * exitRadius)
                nearest = m_HoveredSplineKnot;

            return SetHoveredSplineKnot(nearest);
        }

        private int SetHoveredSplineKnot(int nearest)
        {
            if (nearest != m_HoveredSplineKnot && nearest >= 0 &&
                InputManager.Brush is UnityXRControllerInfo brushController)
                brushController.SendHapticImpulse(0.55f, 0.06f);
            m_HoveredSplineKnot = nearest;
            return nearest;
        }

        private int UpdateSplineEditRay(ref TrTransform cursor, TrTransform worldFromCanvas)
        {
            if (SketchControlsScript.m_Instance.IsBrushPointingAtPanel())
            {
                PauseSplineInput();
                return -1;
            }

            Transform controller = InputManager.m_Instance.GetBrushControllerAttachPoint();
            var worldRay = new Ray(controller.position, controller.forward);
            var canvasFromWorld = worldFromCanvas.inverse;
            var ray = new Ray(canvasFromWorld * worldRay.origin, canvasFromWorld.rotation * worldRay.direction);
            float reach = kSplineSelectReach / worldFromCanvas.scale;
            float handleRadius = kSplineHandleGrabRadius / worldFromCanvas.scale;
            float? dragDepth = m_SplineRayDragDepth;
            int hit = m_DraggedSplineKnot;
            if (m_SplineAction == SplineAction.Draw)
            {
                float stick = InputManager.Brush.GetThumbStickValue().y;
                float speed = Mathf.InverseLerp(0.30f, 1f, Mathf.Abs(stick)) * Mathf.Sign(stick);
                m_SplineDrawRayMeters = Mathf.Clamp(m_SplineDrawRayMeters + speed * (1.8f * Time.deltaTime), 0.08f, 7f);
                cursor.translation = ray.GetPoint(m_SplineDrawRayMeters * App.METERS_TO_UNITS / worldFromCanvas.scale);
            }
            else if (hit < 0 && m_SplineAction != SplineAction.Insert)
            {
                bool endpointsOnly = m_SplineAction == SplineAction.Append;
                hit = FindSplineHandleOnRay(ray, m_SplineKnots, handleRadius, reach, out float depth, endpointsOnly);
                if (hit >= 0)
                {
                    SetHoveredSplineKnot(hit);
                    dragDepth = depth;
                }
                else
                    hit = FindHoveredSplineKnot(cursor.translation, handleRadius, endpointsOnly);
            }

            if (dragDepth.HasValue)
                cursor.translation = ray.GetPoint(dragDepth.Value);

            int highlighted = m_SplineAction == SplineAction.Insert
                ? UpdateSplineInsertion(cursor, ray, reach)
                : UpdateSplineActionAtCursor(cursor, kSplinePickRadius / worldFromCanvas.scale, hit);
            if (m_DraggedSplineKnot >= 0 && m_brushTriggerDown && m_SplineAction != SplineAction.Insert)
                m_SplineRayDragDepth = dragDepth;
            MoveSplineKnot(cursor, cursor.rotation);

            bool hasTarget = highlighted >= 0 && highlighted < m_SplineKnots.Count;
            Vector3 end = worldRay.GetPoint(kSplineSelectReach);
            if (hasTarget)
                end = worldFromCanvas * m_SplineKnots[highlighted].translation;
            else if (m_SplineInsertTarget >= 0)
            {
                hasTarget = true;
                end = worldFromCanvas * m_SplineInsertPreview.localPosition;
            }
            else if (m_SplineAction == SplineAction.Draw)
                end = worldFromCanvas * SnapSplineKnot(cursor).translation;
            UpdateSplineSelectionRay(worldRay.origin, end, hasTarget);
            return highlighted;
        }

        internal static int FindSplineHandleOnRay(Ray ray, IReadOnlyList<TrTransform> knots, float radius, float reach,
            out float depth, bool endpointsOnly = false)
        {
            int hit = -1;
            depth = reach;
            for (int i = 0; i < knots.Count; ++i)
            {
                if (endpointsOnly && i != 0 && i != knots.Count - 1)
                    continue;
                Vector3 offset = knots[i].translation - ray.origin;
                float t = Vector3.Dot(offset, ray.direction);
                float tolerance = radius + 0.012f * t;
                if (t <= 0f || t > depth || (offset - ray.direction * t).sqrMagnitude > tolerance * tolerance)
                    continue;
                hit = i;
                depth = t;
            }
            return hit;
        }

        private int UpdateSplineActionAtCursor(TrTransform cursor, float radius, int nearest)
        {
            if (!m_brushTriggerDown)
                return nearest;

            switch (m_SplineAction)
            {
                case SplineAction.MoveAndRotate when nearest >= 0:
                    BeginSplineKnotEdit();
                    m_DraggedSplineKnot = nearest;
                    m_SplineDragOffset = m_SplineKnots[nearest].translation - cursor.translation;
                    m_SplineMoveAtGrab = cursor.translation;
                    m_SplineMoveStarted = false;
                    var anchor = m_SplineKnotSurfaces[nearest];
                    m_GrabbedKnotSlab = null;
                    if (ConstructionStrokeSettings.IsSurfaceBase(anchor))
                    {
                        CollectAnchorSlabs();
                        m_GrabbedKnotSlab = RampSplineTopology.FindAnchoredSlab(m_SplineKnots[nearest].translation,
                            anchor, m_AnchorSlabs, m_SplineCanvas.Pose);
                        m_GrabbedKnotAlignToSlab = SnapSettingsPanel.OrientToGeometry || anchor.normal != Vector3.up;
                    }
                    StartSplineRotation(cursor.rotation, m_SplineKnots[nearest].rotation);
                    break;
                case SplineAction.MoveAndRotate:
                    if (!OwnsSplineDraftHistory)
                    {
                        var hit = FindSavedSpline(cursor.translation, radius);
                        if (hit != null && hit != m_EditableSpline)
                            OpenSavedSpline(hit);
                    }
                    return -1;
                case SplineAction.Draw when m_EditableSpline == null && !m_SplineClosed:
                    PlaceSplineKnot(cursor);
                    return m_DraggedSplineKnot;
                case SplineAction.DeckDepth when nearest >= 0 && SplineHasDeck:
                    BeginSplineKnotEdit();
                    m_DraggedSplineKnot = nearest;
                    m_DeckDepthAtGrab = KnotDeckDepthInches(nearest);
                    m_DeckControllerAtGrab = cursor.translation;
                    m_DeckDragUp = Quaternion.Inverse(m_SplineCanvas.Pose.rotation) * Vector3.up;
                    break;
                case SplineAction.Append:
                    if (m_SplineClosed)
                        ShowSplineHint("Open the loop before appending");
                    else if (nearest >= 0)
                        InsertSplineKnot(cursor, nearest == 0 ? 0 : m_SplineKnots.Count, m_SplineKnots[nearest].translation);
                    else
                        ShowSplineHint("Grab either end and drag to append");
                    return m_DraggedSplineKnot;
                case SplineAction.Delete when nearest >= 0:
                    int minimumKnots = MinimumSplineKnots;
                    if (m_SplineKnots.Count <= minimumKnots)
                    {
                        ShowSplineHint(m_SplineClosed ? "A loop needs at least three points" : "A spline needs at least two points");
                        break;
                    }
                    if (TryGetAdjacentSplineKnot(nearest, -1, out var before) &&
                        TryGetAdjacentSplineKnot(nearest, 1, out var after) &&
                        (before - after).sqrMagnitude < 0.0000000001f)
                    {
                        ShowSplineHint("Separate the neighboring points before deleting");
                        break;
                    }
                    BeginSplineKnotEdit();
                    m_SplineTopologyIndex = nearest;
                    RemoveSplineKnot(nearest);
                    SampleSpline();
                    if (m_EditableSpline != null)
                        ApplySavedSplineEdit();
                    else
                        RecordSplineDraftEdit();
                    m_SplineTopologyIndex = -1;
                    if (m_SplineKnots.Count == 0)
                        m_SplineAction = SplineAction.Draw;
                    return -1;
            }
            return nearest;
        }

        private int MinimumSplineKnots => m_SplineClosed ? 3 : m_EditableSpline == null ? 0 : 2;

        private void BeginSplineKnotEdit()
        {
            if (m_EditableSpline == null)
                m_SplineDraftBeforeEdit = (m_SplineKnots.ToArray(), m_SplineClosed, m_DraftSplineAutoOrient, m_SplineKnotSurfaces.ToArray());
        }

        private void InsertSplineKnot(TrTransform cursor, int index, Vector3? previewPoint = null)
        {
            if (m_SplineKnots.Count >= SplineCurve.MaxKnots)
            {
                ShowSplineHint("Spline point limit reached");
                return;
            }
            BeginSplineKnotEdit();
            m_SplineTopologyIndex = index;
            m_DraggedSplineKnot = index;
            TrTransform snapped = SnapSplineKnot(cursor);
            if (previewPoint.HasValue)
                snapped.translation = SnapSplinePointToSlab(previewPoint.Value);
            m_SplineInsertDrag = previewPoint.HasValue;
            m_SplineDragOffset = previewPoint.HasValue ? previewPoint.Value - cursor.translation : Vector3.zero;
            m_SplineMoveAtGrab = cursor.translation;
            m_SplineMoveStarted = false;
            var (heading, scale) = SplineCurve.SampleInsertionSettings(m_SplineKnots, index, m_SplineClosed, m_SplineInsertionT);
            m_PlacingTransitionKnot = TransitionBrush.IsTransition(SplineBrush);
            if (m_PlacingTransitionKnot && m_SplineAction == SplineAction.Insert)
                snapped.rotation = heading;
            else if (SplineTracksTransitionHeading)
                snapped.rotation = SnapTransitionAngle(TransitionBrush.HorizontalOrientation(cursor.rotation), m_SplineCanvas);
            else if (SplineUsesHeadingOffsets)
            {
                snapped.rotation = Quaternion.identity;
                StartSplineRotation(cursor.rotation, snapped.rotation);
            }
            snapped.scale = scale;
            AddSplineKnot(snapped, index, SplineUsesSurfaceBases
                ? FindConstructionSurfaceBase(m_SplineCanvas, snapped.translation) : default);
            m_NextTransitionSurfaceQuery = 0f;
            m_HoveredSplineKnot = index;
            SampleSpline();
            if (m_EditableSpline != null)
                UpdateSavedSplinePreview();
            InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.035f);
        }

        private void RemoveSplineKnot(int index)
        {
            m_SplineHandles[index].gameObject.SetActive(false);
            Destroy(m_SplineHandles[index].gameObject);
            m_SplineHandles.RemoveAt(index);
            m_SplineKnots.RemoveAt(index);
            m_SplineKnotSurfaces.RemoveAt(index);
            m_HoveredSplineKnot = -1;
        }

        private int UpdateSplineInsertion(TrTransform cursor, Ray ray, float reach)
        {
            float scale = m_SplineCanvas.Pose.scale;
            if (m_DraggedSplineKnot >= 0 || m_SplineKnots.Count >= SplineCurve.MaxKnots)
            {
                ClearSplineInsertPreview();
                return m_DraggedSplineKnot;
            }

            float radius = kSplineInsertRadius / scale;
            float spacing = kSplineMinimumSpacing / scale;
            int target = FindSplineInsertion(cursor.translation, m_SplineKnots, m_SplineSamples, m_SplineClosed,
                radius, spacing, out float t, out Vector3 point, ray, reach);
            bool laserTarget = target >= 0;
            if (!laserTarget)
                target = FindSplineInsertion(cursor.translation, m_SplineKnots, m_SplineSamples, m_SplineClosed,
                    radius, spacing, out t, out point);
            if (target < 0)
            {
                ClearSplineInsertPreview();
                return -1;
            }
            if (target != m_SplineInsertTarget && InputManager.Brush is UnityXRControllerInfo controller)
                controller.SendHapticImpulse(0.55f, 0.06f);
            m_SplineInsertTarget = target;
            m_SplineInsertionT = t;
            if (m_brushTriggerDown)
            {
                ClearSplineInsertPreview();
                if (laserTarget)
                {
                    m_SplineRayDragDepth = Mathf.Clamp(Vector3.Dot(point - ray.origin, ray.direction), 0f, reach);
                    cursor.translation = ray.GetPoint(m_SplineRayDragDepth.Value);
                }
                InsertSplineKnot(cursor, target, point);
                return m_DraggedSplineKnot;
            }
            if (m_SplineInsertPreview == null)
            {
                m_SplineInsertPreview = CreateSplineMarker("Spline insertion preview");
                m_SplineInsertPreview.GetComponent<Renderer>().sharedMaterial = m_SplineSelectedMaterial;
            }
            m_SplineInsertPreview.localPosition = SnapSplinePointToSlab(point);
            m_SplineInsertPreview.localScale = Vector3.one * (1.32f * kSplineHandleSize / scale);
            m_SplineInsertPreview.gameObject.SetActive(true);
            return -1;
        }

        private void ClearSplineInsertPreview()
        {
            m_SplineInsertTarget = -1;
            if (m_SplineInsertPreview != null)
                m_SplineInsertPreview.gameObject.SetActive(false);
        }

        internal static int FindSplineInsertion(Vector3 position, IReadOnlyList<TrTransform> knots,
            IReadOnlyList<TrTransform> samples, bool closed, float radius, float spacing,
            out float segmentT, out Vector3 hullPoint, Ray? aimRay = null, float reach = 0f)
        {
            int target = -1;
            float targetT = 0f;
            Vector3 targetPoint = default;
            float closest = radius * radius;
            int stride = SplineCurve.SamplesPerSegment;
            int segments = closed ? knots.Count : knots.Count - 1;
            if (knots.Count >= 2)
            {
                for (int i = 0; i < segments; ++i)
                {
                    SegmentDistance(knots[i].translation, knots[(i + 1) % knots.Count].translation, out float t);
                    Consider(i, t, null);
                }
                if (samples.Count == SplineCurve.GetSampleCount(knots.Count, closed))
                {
                    for (int i = 0; i < samples.Count - 1; ++i)
                    {
                        float distance = SegmentDistance(samples[i].translation, samples[i + 1].translation, out float t);
                        if (distance < closest)
                            Consider(i / stride, (i % stride + t) / stride, distance);
                    }
                }
            }
            segmentT = targetT;
            hullPoint = targetPoint;
            return target;

            void Consider(int segment, float t, float? curveDistance)
            {
                Vector3 start = knots[segment].translation;
                Vector3 end = knots[(segment + 1) % knots.Count].translation;
                float length = Vector3.Distance(start, end);
                // Leave enough room that releasing the inserted point cannot merge it into a neighbor.
                float gap = spacing * 1.01f;
                if (length <= 2f * gap)
                    return;
                t = Mathf.Clamp(t, gap / length, 1f - gap / length);
                Vector3 point = Vector3.Lerp(start, end, t);
                float distance = curveDistance ?? (aimRay.HasValue
                    ? (point - aimRay.Value.GetPoint(Mathf.Clamp(Vector3.Dot(point - aimRay.Value.origin,
                        aimRay.Value.direction), 0f, reach))).sqrMagnitude : (position - point).sqrMagnitude);
                if (distance >= closest)
                    return;
                closest = distance;
                target = segment + 1;
                targetT = t;
                targetPoint = point;
            }

            float SegmentDistance(Vector3 start, Vector3 end, out float t) => aimRay.HasValue
                ? RayToSplineSegmentSquared(aimRay.Value, reach, start, end, out t)
                : DistanceToSplineSegmentSquared(position, start, end, out t);
        }

        private static float RayToSplineSegmentSquared(Ray ray, float reach, Vector3 start, Vector3 end, out float t)
        {
            Vector3 segment = end - start;
            Vector3 offset = start - ray.origin;
            float lengthSquared = segment.sqrMagnitude;
            float along = Vector3.Dot(segment, ray.direction);
            float rayStart = Vector3.Dot(offset, ray.direction);
            float perpendicular = lengthSquared - along * along;
            t = perpendicular > 1e-8f
                ? Mathf.Clamp01((along * rayStart - Vector3.Dot(offset, segment)) / perpendicular)
                : (along < 0f ? 1f : 0f);
            float depth = Mathf.Clamp(rayStart + t * along, 0f, reach);
            Vector3 cursor = ray.GetPoint(depth);
            if (depth <= 0f || depth >= reach)
                return DistanceToSplineSegmentSquared(cursor, start, end, out t);
            return (start + t * segment - cursor).sqrMagnitude;
        }

        private static float DistanceToSplineSegmentSquared(Vector3 position,
            Vector3 start, Vector3 end, out float t)
        {
            Vector3 direction = end - start;
            float lengthSquared = direction.sqrMagnitude;
            t = lengthSquared > 0f
                ? Mathf.Clamp01(Vector3.Dot(position - start, direction) / lengthSquared)
                : 0f;
            return (position - (start + direction * t)).sqrMagnitude;
        }

        private void MoveSplineKnot(TrTransform cursor, Quaternion controllerRotation)
        {
            if (m_DraggedSplineKnot < 0 || m_brushTriggerDown)
                return;

            int index = m_DraggedSplineKnot;
            var knot = m_SplineKnots[index];
            if (IsDeckDepthAction)
            {
                float travel = Vector3.Dot(cursor.translation - m_DeckControllerAtGrab, m_DeckDragUp);
                float unitsPerInch = TransitionBrush.UnitsPerInch * (m_EditableSpline?.m_BrushScale ?? 1f);
                float depth = Mathf.Clamp(Mathf.Round((m_DeckDepthAtGrab + travel / unitsPerInch) * 2f) * 0.5f,
                    0f, TransitionBrush.MaxDeckDepthInches);
                float scale = (depth - DraftDeckOffset) / TransitionBrush.DefaultDeckDepthInches;
                if (Mathf.Approximately(knot.scale, scale))
                    return;
                knot.scale = scale;
                m_SplineKnots[index] = knot;
                SampleSpline();
                if (m_EditableSpline != null)
                    UpdateSavedSplinePreview();
                return;
            }

            bool placing = m_SplineTopologyIndex >= 0;
            bool stabilizeMove = m_SplineInsertDrag || m_SplineRayDragDepth.HasValue ||
                !placing && (m_EditingTransitionSpline || SplineTracksTransitionHeading || SplineIsRail);
            float moveThreshold = 0.001f * App.METERS_TO_UNITS / m_SplineCanvas.Pose.scale;
            float moveThresholdSquared = moveThreshold * moveThreshold;
            if (stabilizeMove && !m_SplineMoveStarted &&
                (cursor.translation - m_SplineMoveAtGrab).sqrMagnitude > moveThresholdSquared)
                m_SplineMoveStarted = true;
            Vector3 moved = knot.translation;
            if (!stabilizeMove || m_SplineMoveStarted)
            {
                cursor = SnapSplineKnot(TrTransform.TR(cursor.translation + m_SplineDragOffset, cursor.rotation),
                    stabilizeMove ? knot.translation : null, moveThreshold);
                moved = cursor.translation;
                if (stabilizeMove && (moved - knot.translation).sqrMagnitude < moveThresholdSquared)
                    moved = knot.translation;
            }
            const float minimumDistanceSquared = 0.0000000001f;
            if (m_EditableSpline != null && IsSplineKnotTooClose(index, moved, minimumDistanceSquared))
                moved = m_SplineKnots[index].translation;

            var headingBefore = m_SplineHeadingEditData;
            Quaternion rotation = knot.rotation;
            if (!(m_PlacingTransitionKnot && m_SplineAction == SplineAction.Insert))
            {
                if (!placing || SplineUsesHeadingOffsets)
                {
                    if (!SplineAutoOrientEnabled || placing)
                        rotation = UpdateSplineGrabRotation(controllerRotation, knot.rotation);
                }
                else
                {
                    rotation = SplineTracksTransitionHeading
                        ? SnapTransitionAngle(TransitionBrush.HorizontalOrientation(controllerRotation), m_SplineCanvas)
                        : cursor.rotation;
                }
            }
            var previous = m_SplineKnotSurfaces[index];
            var surface = previous;
            if (m_PlacingTransitionKnot || SplineIsRail && (placing || moved != knot.translation) &&
                SnapSettingsPanel.AnchorToGeometry)
                surface = PreviewPlacementSurface(m_SplineCanvas, moved);
            else if (moved != knot.translation && m_GrabbedKnotSlab != null)
                RampSplineTopology.TryGetSlabSurface(m_GrabbedKnotSlab, m_SplineCanvas.Pose, moved,
                    m_GrabbedKnotAlignToSlab, out surface);
            bool surfaceChanged = previous.normal != surface.normal || !Mathf.Approximately(previous.distance, surface.distance);
            m_SplineKnotSurfaces[index] = surface;
            if (!surfaceChanged && knot.translation == moved && knot.rotation == rotation && headingBefore == m_SplineHeadingEditData)
                return;

            knot.translation = moved;
            knot.rotation = rotation;
            m_SplineKnots[index] = knot;
            m_SplineHandles[index].localPosition = moved;
            SampleSpline();
            if (m_EditableSpline != null)
                UpdateSavedSplinePreview();
        }

        private float DraftDeckOffset => m_EditableSpline == null
            ? m_DraftSplineDeckDepth - m_DraftSplineStartingDeckDepth : 0f;

        private float DeckDepthFromKnotScale(float scale) => Mathf.Clamp(
            scale * TransitionBrush.DefaultDeckDepthInches + DraftDeckOffset, 0f, TransitionBrush.MaxDeckDepthInches);

        private float KnotDeckDepthInches(int index) => DeckDepthFromKnotScale(m_SplineKnots[index].scale);

        private float SplineDeckPressure(int sample) =>
            TransitionBrush.EncodeDeckDepth(DeckDepthFromKnotScale(
                SplineCurve.SampleDeckScale(m_SplineKnots, sample, m_SplineClosed)));

        private void StartSplineRotation(Quaternion controller, Quaternion knot)
        {
            m_SplineControllerAtGrab = controller;
            m_SplineKnotAtGrab = knot;
        }

        private Quaternion UpdateSplineGrabRotation(Quaternion controller, Quaternion previous)
        {
            if (!m_EditingTransitionSpline && !SplineTracksTransitionHeading)
            {
                if (Quaternion.Angle(m_SplineControllerAtGrab, controller) < 0.5f)
                    return m_SplineKnotAtGrab;
                Quaternion rotated = SplineCurve.RotateGrabbedKnot(m_SplineKnotAtGrab, m_SplineControllerAtGrab, controller);
                return SnapBrushAngle(rotated, m_SplineCanvas.Pose.rotation);
            }

            Quaternion desired = SplineCurve.RotateGrabbedKnotAroundUp(m_SplineKnotAtGrab,
                m_SplineControllerAtGrab, controller, previous);
            if (m_EditingTransitionSpline && !SplineTracksTransitionHeading && !SplineUsesHeadingOffsets)
            {
                if (Quaternion.Angle(desired, previous) < 0.2f)
                    return previous;
                EnableRotationForOlderTransition();
                previous = m_SplineKnotAtGrab;
                desired = SplineCurve.RotateGrabbedKnotAroundUp(m_SplineKnotAtGrab,
                    m_SplineControllerAtGrab, controller, previous);
            }

            var selection = SelectionManager.m_Instance;
            bool angleSnapping = selection != null && selection.CurrentSnapAngleIndex != 0 &&
                selection.m_EnableSnapRotationY;
            Quaternion quantized = desired;
            if (angleSnapping)
            {
                Quaternion basis = SplineUsesHeadingOffsets
                    ? GetSplineTransitionTangent(m_DraggedSplineKnot * SplineCurve.SamplesPerSegment,
                        m_SplineKnotSurfaces[m_DraggedSplineKnot].normal) ?? Quaternion.identity
                    : Quaternion.identity;
                quantized = SnapTransitionAngle(desired * basis, m_SplineCanvas) * Quaternion.Inverse(basis);
            }
            return SplineCurve.StabilizeGrabbedHeading(previous, desired, quantized, angleSnapping);
        }

        private void EnableRotationForOlderTransition()
        {
            Quaternion? fixedOrientation = TransitionBrush.GetSavedOrientation(m_EditableSpline);
            m_SplineKnotAtGrab = fixedOrientation ?? Quaternion.identity;
            for (int i = 0; i < m_SplineKnots.Count; i++)
            {
                var knot = m_SplineKnots[i];
                knot.rotation = m_SplineKnotAtGrab;
                m_SplineKnots[i] = knot;
            }
            var flags = m_EditableSpline.m_Flags & ~SketchMemoryScript.StrokeFlags.TransitionFixedHeading;
            flags |= fixedOrientation.HasValue ? SketchMemoryScript.StrokeFlags.TransitionControllerHeading :
                SketchMemoryScript.StrokeFlags.TransitionHeadingOffsets;
            m_SplineHeadingEditData = new StrokeData(m_EditableSpline) { m_Flags = flags };
        }

        private TrTransform SnapSplineKnot(TrTransform knot, Vector3? previousPosition = null, float snapMargin = 0f)
        {
            TrTransform worldFromCanvas = m_SplineCanvas.Pose;
            TrTransform pose = worldFromCanvas * knot;
            var widgets = WidgetManager.m_Instance;
            bool onGuide = widgets.MagnetizeToStencils(ref pose.translation, ref pose.rotation);
            if (SelectionManager.m_Instance.CurrentSnapGridIndex != 0)
            {
                Vector3 unsnapped = pose.translation;
                pose.translation = SnapToGrid(pose.translation, allowAxisSlide: false);
                // Project onto the same guide so snapping a grid axis cannot lift a point off its surface.
                if (onGuide)
                    widgets.ProjectOntoActiveStencil(ref pose.translation, ref pose.rotation);
                else if (previousPosition is Vector3 previous)
                {
                    var canvasFromWorld = worldFromCanvas.inverse;
                    Vector3 raw = canvasFromWorld * unsnapped;
                    Vector3 snapped = canvasFromWorld * pose.translation;
                    var selection = SelectionManager.m_Instance;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        bool enabled = axis == 0 ? selection.m_EnableSnapTranslationX :
                            axis == 1 ? selection.m_EnableSnapTranslationY : selection.m_EnableSnapTranslationZ;
                        if (enabled &&
                            Mathf.Abs(raw[axis] - previous[axis]) <= Mathf.Abs(raw[axis] - snapped[axis]) + snapMargin)
                            snapped[axis] = previous[axis];
                    }
                    pose.translation = worldFromCanvas * snapped;
                }
            }
            pose.rotation = SnapBrushAngle(pose.rotation, Quaternion.identity);
            var snappedPose = worldFromCanvas.inverse * TrTransform.TR(pose.translation, pose.rotation);
            snappedPose.translation = SnapSplinePointToSlab(snappedPose.translation);
            return snappedPose;
        }

        private Vector3 SnapSplinePointToSlab(Vector3 canvasPoint)
        {
            bool snapToSlab = SnapSettingsPanel.SnapToSlab;
            bool anchorToGeometry = SnapSettingsPanel.AnchorToGeometry;
            if (m_SplineMemory == null || !snapToSlab && (!anchorToGeometry || !SplineIsRail))
                return canvasPoint;

            int frame = Time.frameCount;
            if (m_SlabPointSnapFrame == frame && m_SlabPointSnapInput.Equals(canvasPoint))
                return m_SlabPointSnapResult;

            var canvasToWorld = m_SplineCanvas.Pose;
            if (SplineIsRail)
            {
                CollectAnchorSlabs();
                Ray? placementRay = null;
                if (anchorToGeometry && m_SplineAction == SplineAction.Draw && m_EditableSpline == null)
                {
                    var controller = InputManager.m_Instance.GetBrushControllerAttachPoint();
                    placementRay = new Ray(controller.position, controller.forward);
                }
                m_SlabPointSnapResult = RampSplineTopology.SnapRailPlacement(canvasPoint, canvasToWorld,
                    m_AnchorSlabs, snapToSlab, anchorToGeometry, placementRay, kSplineSelectReach,
                    GetConstructionSettings().RailRadiusHalfInches);
                m_SlabPointSnapFrame = frame;
                m_SlabPointSnapInput = canvasPoint;
                return m_SlabPointSnapResult;
            }

            Vector3 start = canvasToWorld * canvasPoint;
            Vector3 nearest = start;
            // A nearby deck can attract a point, without pulling distant points across the scene.
            float range = 6f * TransitionBrush.UnitsPerInch * canvasToWorld.scale;
            foreach (var stroke in m_SplineMemory.GetMemoryList)
            {
                var target = stroke.m_Object;
                if (stroke == m_EditableSpline || !stroke.IsGeometryEnabled || target == null || !target.activeInHierarchy ||
                    !target.TryGetComponent(out SlabBrush slab) || !slab.TryClosestPointOnTop(start, range, out var hit))
                    continue;
                range = Vector3.Distance(start, hit);
                nearest = hit;
            }
            m_SlabPointSnapFrame = frame;
            m_SlabPointSnapInput = canvasPoint;
            m_SlabPointSnapResult = nearest.Equals(start) ? canvasPoint : canvasToWorld.inverse * nearest;
            return m_SlabPointSnapResult;
        }

        private void ReleaseSplineKnot()
        {
            int released = m_DraggedSplineKnot;
            bool placingAnchoredKnot = m_PlacingTransitionKnot ||
                released >= 0 && m_SplineTopologyIndex >= 0 && SplineIsRail;
            bool refreshOldAnchor = released >= 0 && m_SplineAction == SplineAction.MoveAndRotate &&
                m_SplineMoveStarted && SnapSettingsPanel.AnchorToGeometry && (SplineIsRail ||
                    m_GrabbedKnotSlab == null && ConstructionStrokeSettings.IsSurfaceBase(m_SplineKnotSurfaces[released]));
            m_GrabbedKnotSlab = null;
            m_DraggedSplineKnot = -1;
            m_PlacingTransitionKnot = false;
            m_SplineInsertDrag = false;
            m_SplineRayDragDepth = null;
            if (released < 0)
                return;
            float spacing = kSplineMinimumSpacing / m_SplineCanvas.Pose.scale;
            if (m_SplineTopologyIndex >= 0 &&
                IsSplineKnotTooClose(released, m_SplineKnots[released].translation, spacing * spacing))
            {
                RemoveSplineKnot(released);
                placingAnchoredKnot = false;
                m_SplineTopologyIndex = -1;
                SampleSpline();
                if (m_EditableSpline != null)
                {
                    RestoreSavedSplineGeometry();
                    LoadSavedSplineKnots();
                    return;
                }
            }
            if (placingAnchoredKnot || refreshOldAnchor)
            {
                m_SplineKnotSurfaces[released] = FindConstructionSurfaceBase(m_SplineCanvas, m_SplineKnots[released].translation);
                m_NextTransitionSurfaceQuery = 0f;
                SampleSplineSurfaces();
                m_SplinePreviewDirty = true;
            }
            if (m_EditableSpline != null)
                ApplySavedSplineEdit();
            else
                RecordSplineDraftEdit();
            m_SplineTopologyIndex = -1;
        }

        private bool IsSplineKnotTooClose(int index, Vector3 position, float spacingSquared)
        {
            return (TryGetAdjacentSplineKnot(index, -1, out var before) &&
                    (before - position).sqrMagnitude < spacingSquared) ||
                (TryGetAdjacentSplineKnot(index, 1, out var after) &&
                 (after - position).sqrMagnitude < spacingSquared);
        }

        private bool TryGetAdjacentSplineKnot(int index, int offset, out Vector3 position)
        {
            int count = m_SplineKnots.Count;
            int neighbor = index + offset;
            if (m_SplineClosed)
                neighbor = (neighbor + count) % count;
            if (neighbor < 0 || neighbor >= count)
            {
                position = default;
                return false;
            }
            position = m_SplineKnots[neighbor].translation;
            return true;
        }

        private void RecordSplineDraftEdit()
        {
            var edit = m_SplineDraftBeforeEdit;
            m_SplineDraftBeforeEdit = null;
            m_SplineTopologyIndex = -1;
            if (!edit.HasValue)
                return;
            var before = edit.Value.Knots;
            if (edit.Value.Closed == m_SplineClosed && edit.Value.AutoOrient == m_DraftSplineAutoOrient &&
                before.Length == m_SplineKnots.Count)
            {
                int i = 0;
                while (i < before.Length && before[i].Equals(m_SplineKnots[i]))
                    i++;
                if (i == before.Length && edit.Value.KnotSurfaces.SequenceEqual(m_SplineKnotSurfaces))
                    return;
            }
            m_SplineDraftUndo.Push(edit.Value);
            m_SplineDraftRedo.Clear();
        }

        internal void StepSplineDraft(bool redo)
        {
            if (redo ? !CanRedoSplineDraft : !CanUndoSplineDraft)
                return;
            var history = redo ? m_SplineDraftRedo : m_SplineDraftUndo;
            var opposite = redo ? m_SplineDraftUndo : m_SplineDraftRedo;
            opposite.Push((m_SplineKnots.ToArray(), m_SplineClosed, m_DraftSplineAutoOrient, m_SplineKnotSurfaces.ToArray()));
            ClearSplineHandles();
            var snapshot = history.Pop();
            m_SplineClosed = snapshot.Closed;
            m_DraftSplineAutoOrient = snapshot.AutoOrient;
            for (int i = 0; i < snapshot.Knots.Length; i++)
                AddSplineKnot(snapshot.Knots[i], surface: snapshot.KnotSurfaces[i]);
            SampleSpline();
            UpdateSplineBrushPreview();
            if ((m_SplineAction == SplineAction.SelectCurve && m_SplineKnots.Count > 0) ||
                !IsSplineActionAvailable(m_SplineAction))
                m_SplineAction = SplineAction.MoveAndRotate;
        }

        private void SampleSpline()
        {
            SplineCurve.Sample(m_SplineKnots, m_SplineSamples, m_SplineClosed);
            UpdateSplineHull();
            uint time = (uint)(App.Instance.CurrentSketchTime * 1000);
            m_SplineStrokePoints.Clear();
            foreach (var sample in m_SplineSamples)
            {
                m_SplineStrokePoints.Add(new PointerManager.ControlPoint
                {
                    m_Pos = sample.translation,
                    m_Orient = sample.rotation,
                    m_Pressure = 1,
                    m_TimestampMs = time
                });
            }
            SampleSplineSurfaces();
            m_SplinePreviewDirty = true;
        }

        private void SampleSplineSurfaces()
        {
            bool fitRailToSlabs = SplineIsRail && (SnapSettingsPanel.AnchorToGeometry || SnapSettingsPanel.SnapToSlab);
            bool hasKnotSurfaces = m_SplineKnotSurfaces.Exists(ConstructionStrokeSettings.IsSurfaceBase);
            if (m_SplineStrokePoints.Count == 0 || !hasKnotSurfaces && !fitRailToSlabs)
            {
                m_SplineSampleSurfaces = null;
                return;
            }

            if (m_SplineSampleSurfaces?.Length != m_SplineStrokePoints.Count)
                m_SplineSampleSurfaces = new Plane[m_SplineStrokePoints.Count];
            float floorHeight = App.Scene.ConstructionBaseFor(m_EditableSpline);
            int stride = SplineCurve.SamplesPerSegment;
            int last = m_SplineKnotSurfaces.Count - 1;
            for (int i = 0; i < m_SplineSampleSurfaces.Length; i++)
            {
                int from = m_SplineClosed ? (i / stride) % (last + 1) : Mathf.Min(i / stride, last);
                int to = m_SplineClosed ? (from + 1) % (last + 1) : Mathf.Min(from + 1, last);
                float blend = Mathf.SmoothStep(0f, 1f, (i % stride) / (float)stride);
                Vector3 position = m_SplineStrokePoints[i].m_Pos;
                m_SplineSampleSurfaces[i] = RampSplineTopology.InterpolateSurfaceBase(
                    m_SplineKnotSurfaces[from], m_SplineKnotSurfaces[to], position, position, blend, floorHeight);
            }

            CollectAnchorSlabs();
            if (m_AnchorSlabs.Count == 0)
            {
                if (!hasKnotSurfaces)
                    m_SplineSampleSurfaces = null;
                return;
            }

            if (SplineIsRail)
            {
                if (fitRailToSlabs)
                {
                    bool hasRailSurface = RampSplineTopology.FollowRailSlabSurfaces(m_SplineKnots,
                        m_SplineKnotSurfaces, m_SplineStrokePoints, m_SplineSampleSurfaces, m_AnchorSlabs,
                        m_KnotAnchorSlabs, m_SplineCanvas.Pose, m_SplineClosed, SnapSettingsPanel.OrientToGeometry,
                        kSplineSelectReach);
                    if (!hasRailSurface)
                        m_SplineSampleSurfaces = null;
                }
                else
                {
                    RampSplineTopology.FollowSlabSpans(m_SplineKnots, m_SplineKnotSurfaces, m_SplineStrokePoints,
                        m_SplineSampleSurfaces, m_AnchorSlabs, m_KnotAnchorSlabs, m_SplineCanvas.Pose,
                        m_SplineClosed, orientToGeometry: false, floorHeight);
                }
                return;
            }

            var strokeSettings = SplineEditData;
            float scale = m_EditableSpline?.m_BrushScale ?? 1f;
            float radius = (m_EditableSpline?.m_BrushSize ?? m_DraftSplineSize) * scale;
            float tubeRadius = SplineSurfaceOptions.Coping == TransitionBrush.CopingKind.Steel
                ? (strokeSettings == null ? TransitionBrush.SteelDiameterHalfInches * 0.5f :
                    TransitionBrush.SteelDiameterInchesFor(strokeSettings)) * 0.5f * TransitionBrush.UnitsPerInch * scale
                : 0f;
            bool autoOrient = SplineAutoOrientEnabled;
            bool tracksController = SplineTracksTransitionHeading;
            bool headingOffsets = SplineUsesHeadingOffsets;
            var fixedHeading = TransitionBrush.GetSavedOrientation(strokeSettings);
            int turns = strokeSettings == null ? DraftSplineQuarterTurns :
                TransitionBrush.QuarterTurnsFromFlags(strokeSettings.m_Flags);
            RampSplineTopology.FollowSlabSpans(m_SplineKnots, m_SplineKnotSurfaces, m_SplineStrokePoints,
                m_SplineSampleSurfaces, m_AnchorSlabs, m_KnotAnchorSlabs, m_SplineCanvas.Pose,
                m_SplineClosed, SnapSettingsPanel.OrientToGeometry, floorHeight, FindRidingToe);

            Vector3 FindRidingToe(int index, Plane floor)
            {
                var across = TransitionBrush.RideFaceDirection(m_SplineStrokePoints, index, m_SplineClosed, floor,
                    autoOrient, tracksController, headingOffsets, fixedHeading, turns);
                return TransitionBrush.RidingToe(m_SplineStrokePoints[index].m_Pos, floor, across, radius, tubeRadius);
            }
        }

        internal void RefreshRailDraftSupport()
        {
            if (m_EditableSpline != null || m_SplineCanvas == null || m_SplineKnots.Count == 0 ||
                ObstacleBrush.ShapeFor(m_DraftSplineDescriptor) != ObstacleBrush.Shape.Rail)
                return;

            m_SlabPointSnapFrame = -1;
            bool snapToSlab = SnapSettingsPanel.SnapToSlab;
            bool anchorToGeometry = SnapSettingsPanel.AnchorToGeometry;
            bool moved = false;
            if (anchorToGeometry || snapToSlab)
                CollectAnchorSlabs();

            int radiusHalfInches = GetConstructionSettings().RailRadiusHalfInches;
            var roomFromCanvas = m_SplineCanvas.Pose;
            for (int i = 0; i < m_SplineKnots.Count; i++)
            {
                var knot = m_SplineKnots[i];
                if (!anchorToGeometry && !snapToSlab)
                {
                    m_SplineKnotSurfaces[i] = default;
                    continue;
                }
                var adjusted = RampSplineTopology.SnapRailPlacement(knot.translation, roomFromCanvas,
                    m_AnchorSlabs, snapToSlab, anchorToGeometry, placementRay: null, kSplineSelectReach, radiusHalfInches);
                if (adjusted == knot.translation)
                    continue;
                knot.translation = adjusted;
                m_SplineKnots[i] = knot;
                m_SplineHandles[i].localPosition = adjusted;
                moved = true;
            }
            if (moved)
                SampleSpline();
            else
                SampleSplineSurfaces();
            m_SplinePreviewDirty = true;
        }

        private void CollectAnchorSlabs()
        {
            m_AnchorSlabs.Clear();
            foreach (var stroke in m_SplineMemory.GetMemoryList)
            {
                var obj = stroke.m_Object;
                if (stroke != m_EditableSpline && stroke.IsGeometryEnabled && obj != null &&
                    obj.activeInHierarchy && obj.TryGetComponent(out SlabBrush slab))
                    m_AnchorSlabs.Add(slab);
            }
        }

        private Quaternion SplineSampleOrientation(int sample) => SplineAutoOrientEnabled &&
            !TransitionBrush.IsTransition(SplineBrush)
                ? SplineCurve.GetAutoOrientation(m_SplineSamples, sample, m_SplineClosed)
                : m_SplineStrokePoints[sample].m_Orient;

        private void UpdateSplineBrushPreview()
        {
            if (m_EditableSpline != null)
                return;
            UpdateDraftSplineAppearance(PointerManager.m_Instance.MainPointer);
            if (m_SplineStrokePoints.Count < 2)
            {
                ClearSplineBrushPreview();
                return;
            }

            var descriptor = SplineBrush;
            var color = m_DraftSplineColor;
            float size = m_DraftSplineSize;
            var brush = m_DraftSplinePreviewBrush;
            bool isTransition = TransitionBrush.IsTransition(descriptor);
            bool isPoolCoping = TransitionBrush.IsStandalonePoolCoping(descriptor);
            bool usesSteel = TransitionBrush.IsStandaloneSteelCoping(descriptor) ||
                (isTransition && SplineSurfaceOptions.Coping == TransitionBrush.CopingKind.Steel);
            int steelDiameter = usesSteel ? TransitionBrush.SteelDiameterHalfInches : 0;
            int poolDepth = isPoolCoping ? TransitionBrush.PoolCopingDepthHalfInches : 0;
            int turns = isTransition ? DraftSplineQuarterTurns : 0;
            bool styleChanged = brush == null || brush.Descriptor != descriptor ||
                !brush.MatchesColor(color) || brush.BaseSize_PS != size ||
                (brush is TransitionBrush transition && (transition.QuarterTurns != turns ||
                    (usesSteel && transition.NewStrokeSteelDiameterHalfInches != steelDiameter) ||
                    (isPoolCoping && transition.NewStrokePoolCopingDepthHalfInches != poolDepth)));
            if (!m_SplinePreviewDirty && !styleChanged)
                return;
            m_SplinePreviewDirty = false;
            if (descriptor == null || descriptor.m_BrushPrefab == null)
            {
                ClearSplineBrushPreview();
                return;
            }

            using var sample = kRebuildDraftSplinePreview.Auto();
            var first = m_SplineStrokePoints[0];
            var start = TrTransform.TR(first.m_Pos, SplineSampleOrientation(0));
            if (styleChanged || !brush.AlwaysRebuildPreviewBrush())
            {
                ClearSplineBrushPreview();
                brush = BaseBrushScript.Create(m_SplineCanvas.transform, start, descriptor, color, size);
                if (brush is TransitionBrush newTransition)
                {
                    newTransition.NewStrokeQuarterTurns = turns;
                    newTransition.TrackControllerForNewStroke = isTransition;
                }
                brush.gameObject.name = "Draft spline brush";
                if (brush.TryGetComponent<Renderer>(out var renderer))
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                brush.RandomSeed = 0;
                m_DraftSplinePreviewBrush = brush;
            }
            else
            {
                brush.ResetBrushForPreview(start);
            }
            if (brush is TransitionBrush previewTransition)
            {
                previewTransition.NewStrokeFinish = NewTransitionFinish;
                if (usesSteel)
                    previewTransition.NewStrokeSteelDiameterHalfInches = steelDiameter;
                if (isPoolCoping)
                    previewTransition.NewStrokePoolCopingDepthHalfInches = poolDepth;
                if (isTransition)
                {
                    previewTransition.NewStrokeSurfaceOptions = SplineSurfaceOptions;
                    previewTransition.PreviewSampleSurfaceBases = m_SplineSampleSurfaces;
                    previewTransition.PreviewSourcePoints = m_SplineStrokePoints;
                    previewTransition.NewStrokeAutoOrient = SplineAutoOrientEnabled;
                    previewTransition.PreviewClosedSweep = m_SplineClosed;
                    previewTransition.PreviewStartDeckPressure = SplineDeckPressure(0);
                }
            }
            if (brush is SlabBrush slab)
            {
                slab.PreviewDimensions = NewSlabDimensions;
                slab.PreviewClosedSweep = m_SplineClosed;
                slab.PreviewConstruction = NewConstructionSettings(descriptor);
            }
            if (brush is ObstacleBrush obstacle)
            {
                obstacle.PreviewWidthHalfInches = NewObstacleWidth(descriptor);
                obstacle.PreviewClosed = m_SplineClosed;
                var settings = NewConstructionSettings(descriptor);
                settings.SampleSurfaceBases = m_SplineSampleSurfaces;
                obstacle.PreviewConstruction = settings;
                obstacle.PreviewSourcePoints = m_SplineStrokePoints;
            }
            for (int i = 0; i < m_SplineStrokePoints.Count && !brush.IsOutOfVerts(); i++)
            {
                var point = m_SplineStrokePoints[i];
                brush.UpdatePosition_LS(TrTransform.TR(point.m_Pos, SplineSampleOrientation(i)),
                    isTransition ? SplineDeckPressure(i) : point.m_Pressure);
            }
            brush.ApplyChangesToVisuals();
        }

        private void UpdateDraftTransitionDimensions()
        {
            if (m_EditableSpline != null)
                return;

            bool transition = TransitionBrush.IsTransition(m_DraftSplineDescriptor);
            bool usesBase = transition || ObstacleBrush.UsesConstructionPlane(m_DraftSplineDescriptor) ||
                SlabBrush.IsSlab(m_DraftSplineDescriptor);
            if (!usesBase)
                return;
            float baseHeight = App.Scene.ConstructionPlaneCanvasUnits;
            float radius = TransitionBrush.RadiusInches * TransitionBrush.UnitsPerInch;
            float deckDepth = TransitionBrush.DeckDepthInches;
            bool dimensionsChanged = transition && (!Mathf.Approximately(m_DraftSplineSize, radius) ||
                m_DraftSplineDeckDepth != deckDepth);
            if (!dimensionsChanged && m_DraftSplineBaseHeight == baseHeight)
                return;

            if (transition)
            {
                m_DraftSplineSize = radius;
                m_DraftSplineDeckDepth = deckDepth;
            }
            if (m_DraftSplineBaseHeight != baseHeight)
                SampleSplineSurfaces();
            m_DraftSplineBaseHeight = baseHeight;
            // The draft must rebuild even while the controller is pointing at the settings panel.
            m_SplinePreviewDirty = true;
            UpdateSplineBrushPreview();
        }

        internal enum MeasuredBrushDimension { IcingRadius, TapeWidth }

        internal static MeasuredBrushDimension? GetMeasuredBrushDimension(BrushDescriptor brush) =>
            brush?.m_DurableName switch
            {
                "Icing" => MeasuredBrushDimension.IcingRadius,
                "DuctTape" => MeasuredBrushDimension.TapeWidth,
                _ => null
            };

        internal bool TryGetMeasuredBrushSize(out MeasuredBrushDimension dimension, out float inches, out bool isSelection)
        {
            dimension = default;
            inches = 0f;
            isSelection = false;
            if (m_SplineCanvas == null || m_SplineCanvas != App.ActiveCanvas || !UsesSplinePreview ||
                !App.Instance.IsInStateThatAllowsPainting() ||
                GetMeasuredBrushDimension(SplineBrush) is not MeasuredBrushDimension measuredDimension)
                return false;

            dimension = measuredDimension;
            isSelection = m_EditableSpline != null;
            float size = isSelection ? m_EditableSpline.SizeInLocalSpace :
                PointerManager.m_Instance.MainPointer.BrushSizeAbsolute / m_SplineCanvas.Pose.scale;
            inches = size / BrushSizeUnitsPerInch(dimension);
            return true;
        }

        // Base size is the tube diameter for Icing and the full width for Duct Tape.
        internal static float BrushSizeUnitsPerInch(MeasuredBrushDimension dimension) =>
            TransitionBrush.UnitsPerInch * (dimension == MeasuredBrushDimension.IcingRadius ? 2f : 1f);

        internal void StepMeasuredBrushSize(int steps)
        {
            RefreshEditableSpline();
            if (steps == 0 || !TryGetMeasuredBrushSize(out var dimension, out float inches, out bool isSelection))
                return;

            const float stepInches = 0.125f;
            float ticks = inches / stepInches;
            float rounded = Mathf.Round(ticks);
            if (Mathf.Approximately(ticks, rounded))
                ticks = rounded;
            float targetInches = ((steps > 0 ? Mathf.Floor(ticks) : Mathf.Ceil(ticks)) + steps) * stepInches;
            float canvasScale = m_SplineCanvas.Pose.scale;
            float unitsPerInch = BrushSizeUnitsPerInch(dimension);
            float maximum = PointerScript.kLargestExtendedBrush / unitsPerInch;
            if (!isSelection)
                maximum /= canvasScale;
            if ((steps < 0 && inches <= stepInches) || (steps > 0 && inches >= maximum))
                return;

            float size = Mathf.Clamp(targetInches, stepInches, maximum) * unitsPerInch;
            if (!isSelection)
            {
                PointerManager.m_Instance.SetExtendedSizeForCurrentBrush(size * canvasScale);
                UpdateSplineBrushPreview();
                return;
            }

            PauseSplineInput();
            var stroke = m_EditableSpline;
            var points = (PointerManager.ControlPoint[])stroke.m_ControlPoints.Clone();
            m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke, points,
                stroke.m_Flags, size / stroke.m_BrushScale, stroke.m_SplineControlPoints));
            LoadSavedSplineKnots();
            EatInput();
        }

        private const string kSlabWidthPreference = "SlabWidthHalfInches";
        private const string kSlabGridPreference = "SlabGridHalfInches";

        private SlabDimensions NewSlabDimensions => m_NewSlabDimensions ??= SlabBrush.ClampDimensions(
            new SlabDimensions
            {
                WidthHalfInches = PlayerPrefs.GetInt(kSlabWidthPreference, 0),
                GridHalfInches = PlayerPrefs.GetInt(kSlabGridPreference, 0),
            });

        internal bool TryGetSlabSettings(out SlabDimensions dimensions, out bool isSelection)
        {
            dimensions = default;
            isSelection = false;
            if (m_SplineCanvas == null || m_SplineCanvas != App.ActiveCanvas || !UsesSplinePreview ||
                !App.Instance.IsInStateThatAllowsPainting() || !SlabBrush.IsSlab(SplineBrush))
                return false;

            isSelection = m_EditableSpline != null;
            dimensions = isSelection
                ? SlabBrush.ClampDimensions(m_EditableSpline.m_SlabDimensions)
                : NewSlabDimensions;
            return true;
        }

        internal void StepSlabDimensions(int widthSteps, int gridSteps)
        {
            RefreshEditableSpline();
            if (!TryGetSlabSettings(out var current, out bool isSelection))
                return;

            var dimensions = SlabBrush.ClampDimensions(new SlabDimensions
            {
                WidthHalfInches = Mathf.Max(1, current.WidthHalfInches + widthSteps * ObstacleBrush.WidthStepHalfInches),
                GridHalfInches = Mathf.Max(1, current.GridHalfInches + gridSteps),
                ThicknessHalfInches = current.ThicknessHalfInches,
            });
            if (dimensions.WidthHalfInches == current.WidthHalfInches &&
                dimensions.GridHalfInches == current.GridHalfInches &&
                dimensions.ThicknessHalfInches == current.ThicknessHalfInches)
                return;

            PauseSplineInput();
            EatInput();
            if (isSelection)
            {
                var stroke = m_EditableSpline;
                if (SlabBrush.ExceedsBudget(stroke.m_ControlPoints, dimensions, stroke.m_BrushScale,
                        SplineCurve.IsClosed(stroke), stroke.m_Construction))
                {
                    ShowSplineHint("Increase slab grid spacing or shorten the curve");
                    return;
                }
                m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke,
                    stroke.m_ControlPoints, stroke.m_Flags, stroke.m_BrushSize,
                    stroke.m_SplineControlPoints, slabDimensions: dimensions));
                LoadSavedSplineKnots();
                return;
            }

            m_NewSlabDimensions = dimensions;
            PlayerPrefs.SetInt(kSlabWidthPreference, dimensions.WidthHalfInches);
            PlayerPrefs.SetInt(kSlabGridPreference, dimensions.GridHalfInches);
            m_SplinePreviewDirty = true;
            UpdateSplineBrushPreview();
        }

        private static string ObstacleWidthPreference(BrushDescriptor brush) => "ObstacleWidthHalfInches." + brush.m_DurableName;

        private static int NewObstacleWidth(BrushDescriptor brush) =>
            ObstacleBrush.WidthHalfInches(ObstacleBrush.ShapeFor(brush), PlayerPrefs.GetInt(ObstacleWidthPreference(brush)));

        private static ConstructionStrokeSettings NewConstructionSettings(BrushDescriptor brush)
        {
            bool slab = SlabBrush.IsSlab(brush);
            var shape = ObstacleBrush.ShapeFor(brush);
            return new ConstructionStrokeSettings
            {
                HasBase = slab || TransitionBrush.IsTransition(brush) || ObstacleBrush.UsesConstructionPlane(brush),
                BaseOffsetHalfInches = App.Scene.ConstructionPlaneOffsetHalfInches,
                SolidSlab = slab,
                SlabEdgeCoping = slab ? PlayerPrefs.GetInt("SlabEdgeCoping") : 0,
                RailRadiusHalfInches = shape == ObstacleBrush.Shape.Rail ? PlayerPrefs.GetInt("RailRadiusHalfInches", 2) : 0,
                StairTreads = shape == ObstacleBrush.Shape.Stairs ? PlayerPrefs.GetInt("StairTreads") : 0,
            };
        }

        internal ConstructionStrokeSettings GetConstructionSettings() =>
            m_EditableSpline?.m_Construction ?? NewConstructionSettings(SplineBrush);

        internal void StepObstacleDetail(int direction)
        {
            RefreshEditableSpline();
            if (!TryGetObstacleWidth(out var brush, out _, out bool selected))
                return;
            var settings = GetConstructionSettings();
            switch (ObstacleBrush.ShapeFor(brush))
            {
                case ObstacleBrush.Shape.Rail:
                    settings.RailRadiusHalfInches = Mathf.Clamp(
                        (settings.RailRadiusHalfInches == 0 ? 2 : settings.RailRadiusHalfInches) + direction, 1, 24);
                    break;
                case ObstacleBrush.Shape.Stairs:
                    int steps = settings.StairTreads == 0 ? (direction > 0 ? 2 : 0) : settings.StairTreads + direction;
                    settings.StairTreads = steps < 2 ? 0 : Mathf.Min(steps, 40);
                    break;
                default:
                    return;
            }
            ApplyConstructionSettings(settings, selected);
        }

        internal void CycleSlabEdge(int edge)
        {
            RefreshEditableSpline();
            if (edge < 0 || edge > 3 || !TryGetSlabSettings(out _, out bool selected))
                return;
            var settings = GetConstructionSettings();
            settings.SolidSlab = true;
            settings.SetSlabEdge(edge, (TransitionBrush.CopingKind)(((int)settings.GetSlabEdge(edge) + 1) % 3));
            ApplyConstructionSettings(settings, selected);
        }

        private void ApplyConstructionSettings(ConstructionStrokeSettings settings, bool selected)
        {
            PauseSplineInput();
            EatInput();
            if (selected)
            {
                var stroke = m_EditableSpline;
                if (SlabBrush.IsSlab(SplineBrush) && SlabBrush.ExceedsBudget(stroke.m_ControlPoints,
                        stroke.m_SlabDimensions, stroke.m_BrushScale, SplineCurve.IsClosed(stroke), settings))
                {
                    ShowSplineHint("Increase slab grid spacing or shorten the curve");
                    return;
                }
                m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke,
                    stroke.m_ControlPoints, stroke.m_Flags, stroke.m_BrushSize,
                    stroke.m_SplineControlPoints, construction: settings));
                LoadSavedSplineKnots();
                return;
            }
            if (SlabBrush.IsSlab(SplineBrush))
                PlayerPrefs.SetInt("SlabEdgeCoping", settings.SlabEdgeCoping);
            else if (ObstacleBrush.ShapeFor(SplineBrush) == ObstacleBrush.Shape.Rail)
                PlayerPrefs.SetInt("RailRadiusHalfInches", settings.RailRadiusHalfInches);
            else
                PlayerPrefs.SetInt("StairTreads", settings.StairTreads);
            m_SplinePreviewDirty = true;
            UpdateSplineBrushPreview();
        }

        internal bool TryGetObstacleWidth(out BrushDescriptor brush, out int widthHalfInches, out bool isSelection)
        {
            brush = SplineBrush;
            widthHalfInches = 0;
            isSelection = false;
            var shape = ObstacleBrush.ShapeFor(brush);
            if (shape == ObstacleBrush.Shape.None || m_SplineCanvas == null || m_SplineCanvas != App.ActiveCanvas ||
                !UsesSplinePreview || !App.Instance.IsInStateThatAllowsPainting())
                return false;

            isSelection = m_EditableSpline != null;
            widthHalfInches = isSelection
                ? ObstacleBrush.WidthHalfInches(shape, m_EditableSpline.m_SlabDimensions.WidthHalfInches)
                : NewObstacleWidth(brush);
            return true;
        }

        internal void StepObstacleWidth(int direction)
        {
            RefreshEditableSpline();
            if (!TryGetObstacleWidth(out var brush, out int current, out bool isSelection))
                return;

            int width = ObstacleBrush.WidthHalfInches(ObstacleBrush.ShapeFor(brush),
                Mathf.Max(1, current + direction * ObstacleBrush.WidthStepHalfInches));
            if (width == current)
                return;

            PauseSplineInput();
            EatInput();
            if (isSelection)
            {
                var stroke = m_EditableSpline;
                var dimensions = new SlabDimensions { WidthHalfInches = width };
                m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke,
                    stroke.m_ControlPoints, stroke.m_Flags, stroke.m_BrushSize,
                    stroke.m_SplineControlPoints, slabDimensions: dimensions));
                LoadSavedSplineKnots();
                return;
            }

            PlayerPrefs.SetInt(ObstacleWidthPreference(brush), width);
            m_SplinePreviewDirty = true;
            UpdateSplineBrushPreview();
        }

        internal bool CanResetSelectedSlabHeight =>
            m_EditableSpline?.m_SlabSculpt != null && SlabBrush.IsSlab(m_SplineEditBrush);

        internal void ResetSelectedSlabHeight()
        {
            RefreshEditableSpline();
            if (!CanResetSelectedSlabHeight)
                return;

            PauseSplineInput();
            EatInput();
            m_SplineMemory.PerformAndRecordCommand(new ModifySlabSculptCommand(m_EditableSpline, null));
        }

        private bool CanEditSplineProperties =>
            m_SplineCanvas != null && m_SplineCanvas == App.ActiveCanvas &&
            UsesSplinePreview && App.Instance.IsInStateThatAllowsPainting() && !MultiplayerManager.m_Instance.IsViewOnly;

        internal bool TryGetBrushPassthrough(out bool enabled, out bool isSelection)
        {
            isSelection = m_EditableSpline != null;
            enabled = isSelection ? SetStrokePassthroughCommand.IsEnabled(m_EditableSpline) : m_DraftBrushPassthrough;
            return CanEditSplineProperties && SplineBrush != null && !BrushCatalog.IsSkaterStartBrush(SplineBrush);
        }

        internal void SetBrushPassthrough(bool enabled)
        {
            RefreshEditableSpline();
            if (!TryGetBrushPassthrough(out bool current, out bool isSelection) || enabled == current)
                return;

            PauseSplineInput();
            EatInput();
            if (isSelection)
                m_SplineMemory.PerformAndRecordCommand(new SetStrokePassthroughCommand(m_EditableSpline, enabled));
            else
                m_DraftBrushPassthrough = enabled;
        }

        internal bool TryGetTransitionFloorCutout(out bool enabled)
        {
            var stroke = m_EditableSpline;
            enabled = false;
            if (stroke == null || !TransitionBrush.IsTransition(m_SplineEditBrush) ||
                !SplineCurve.IsClosed(stroke) || !CanEditSplineProperties)
                return false;

            enabled = TransitionBrush.HasFloorCutout(stroke);
            return true;
        }

        internal void ToggleTransitionFloorCutout()
        {
            RefreshEditableSpline();
            if (!TryGetTransitionFloorCutout(out bool enabled))
                return;

            PauseSplineInput();
            EatInput();
            m_SplineMemory.PerformAndRecordCommand(new SetTransitionFloorCutoutCommand(m_EditableSpline, !enabled));
        }

        internal bool TryGetTransitionSettings(out TransitionSettings settings)
        {
            settings = default;
            if (m_SplineCanvas == null || m_SplineCanvas != App.ActiveCanvas || !UsesSplinePreview ||
                !App.Instance.IsInStateThatAllowsPainting())
                return false;

            var brush = SplineBrush;
            settings.IsSelection = m_EditableSpline != null;
            if (TransitionBrush.StyleFor(brush) == TransitionBrush.SweepStyle.PoolTile)
            {
                settings.Kind = TransitionSettingsKind.PoolTile;
                settings.Finish = TransitionBrush.ClampFinish(SplineFinish);
                return true;
            }
            if (TransitionBrush.IsStandalonePoolCoping(brush))
            {
                settings.Kind = TransitionSettingsKind.PoolCoping;
                settings.RadiusHalfInches = settings.IsSelection
                    ? TransitionBrush.PoolCopingRadiusHalfInchesFor(m_EditableSpline) : TransitionBrush.PoolCopingRadiusHalfInches;
                settings.DepthHalfInches = settings.IsSelection
                    ? TransitionBrush.PoolCopingDepthHalfInchesFor(m_EditableSpline) : TransitionBrush.PoolCopingDepthHalfInches;
                return true;
            }
            bool standaloneSteel = TransitionBrush.IsStandaloneSteelCoping(brush);
            if (!standaloneSteel && !TransitionBrush.IsTransition(brush))
                return false;
            settings.Kind = standaloneSteel ? TransitionSettingsKind.SteelCoping : TransitionSettingsKind.Ramp;
            settings.SteelDiameterHalfInches = settings.IsSelection
                ? TransitionBrush.SteelDiameterHalfInchesFor(m_EditableSpline) : TransitionBrush.SteelDiameterHalfInches;
            if (standaloneSteel)
                return true;
            settings.Options = SplineSurfaceOptions;
            settings.Finish = TransitionBrush.ClampFinish(SplineFinish);
            settings.AutoOrient = SplineAutoOrientEnabled;
            if (!settings.IsSelection)
            {
                settings.RadiusHalfInches = TransitionBrush.RadiusHalfInches;
                settings.DepthHalfInches = TransitionBrush.DeckDepthHalfInches;
                return true;
            }

            float scale = m_EditableSpline.m_BrushScale;
            settings.RadiusHalfInches = Mathf.RoundToInt(m_EditableSpline.SizeInLocalSpace * 2f /
                TransitionBrush.UnitsPerInch);
            float deckDepth = SelectedSplineDeckDepthInches;
            settings.DepthHalfInches = Mathf.RoundToInt(deckDepth * scale * 2f);
            if (!TransitionBrush.HasVariableDeck(m_EditableSpline))
                return true;
            var samples = m_EditableSpline.m_ControlPoints;
            int stride = CanEditSelectedSplineKnots ? SplineCurve.SamplesPerSegment : 1;
            for (int i = stride; i < samples.Length; i += stride)
            {
                if (Mathf.Abs(SelectedTransitionDeckDepthAtSample(i) - deckDepth) > 0.0001f)
                {
                    settings.MixedDeckDepth = true;
                    break;
                }
            }
            return true;
        }

        internal void SetTransitionSettings(TransitionSettings settings)
        {
            if (!TryGetTransitionSettings(out var current) || settings.IsSelection != current.IsSelection ||
                settings.Kind != current.Kind)
                return;

            if (current.Kind == TransitionSettingsKind.PoolCoping)
            {
                SetPoolCopingSettings(settings, current);
                return;
            }

            var finish = GetChangedTransitionFinish(settings.Finish, current);
            if (current.Kind == TransitionSettingsKind.PoolTile)
            {
                if (finish.HasValue)
                {
                    if (current.IsSelection)
                        ChangeSelectedTileFinish(finish.Value);
                    else
                        SetDraftTransitionFinish(finish.Value);
                }
                return;
            }

            var options = settings.Options;
            int steelDiameter = TransitionBrush.ClampSteelDiameter(settings.SteelDiameterHalfInches);
            bool standaloneSteel = current.Kind == TransitionSettingsKind.SteelCoping;
            bool steelChanged = (standaloneSteel || options.Coping == TransitionBrush.CopingKind.Steel) &&
                steelDiameter != current.SteelDiameterHalfInches;
            if (standaloneSteel)
            {
                if (!steelChanged)
                    return;
                if (current.IsSelection)
                    ChangeSelectedStandaloneSteelDiameter(steelDiameter);
                else
                    SetDraftSteelDiameter(steelDiameter);
                return;
            }

            bool featuresChanged = options.Coping != current.Options.Coping || options.Tile != current.Options.Tile ||
                options.Deck != current.Options.Deck;
            int radiusHalfInches = Mathf.Clamp(settings.RadiusHalfInches,
                TransitionBrush.MinRadiusInches * 2, TransitionBrush.MaxRadiusInches * 2);
            bool radiusChanged = settings.RadiusHalfInches != current.RadiusHalfInches &&
                radiusHalfInches != current.RadiusHalfInches;
            bool autoOrientChanged = settings.AutoOrient != current.AutoOrient;
            if (!featuresChanged && !radiusChanged && !steelChanged && !finish.HasValue && !autoOrientChanged)
                return;

            if (settings.IsSelection)
            {
                ChangeSelectedTransitionSettings(featuresChanged ? options : null,
                    radiusChanged ? radiusHalfInches : null, deckDepthSteps: 0,
                    steelDiameterHalfInches: steelChanged ? steelDiameter : null, finish: finish,
                    autoOrient: autoOrientChanged ? settings.AutoOrient : null);
                return;
            }

            if (autoOrientChanged)
            {
                PauseSplineInput();
                EatInput();
                BeginSplineKnotEdit();
                m_DraftSplineAutoOrient = settings.AutoOrient;
                RecordSplineDraftEdit();
                m_SplinePreviewDirty = true;
            }
            if (radiusChanged)
            {
                PointerManager.m_Instance.SetTransitionRadiusHalfInches(radiusHalfInches);
                PlayerPrefs.Save();
                UpdateDraftTransitionDimensions();
            }
            if (featuresChanged)
            {
                m_DraftSplineSurfaceOptions = options;
                if (!SplineHasDeck && IsDeckDepthAction)
                    m_SplineAction = SplineAction.MoveAndRotate;
                m_SplinePreviewDirty = true;
            }
            if (featuresChanged || autoOrientChanged)
                UpdateSplineBrushPreview();
            if (steelChanged)
                SetDraftSteelDiameter(steelDiameter);
            if (finish.HasValue)
                SetDraftTransitionFinish(finish.Value);
        }

        private TransitionFinishSettings? GetChangedTransitionFinish(TransitionFinishSettings requested,
            TransitionSettings current)
        {
            // These inputs come from controls with explicit measurements. Zero only means
            // "legacy default" in stored stroke data, not when an arrow steps below the limit.
            requested.PoolRadiusHalfInches = Mathf.Max(TransitionBrush.MinPoolCopingRadiusHalfInches,
                requested.PoolRadiusHalfInches);
            requested.PoolDepthHalfInches = Mathf.Max(TransitionBrush.MinPoolCopingDepthHalfInches,
                requested.PoolDepthHalfInches);
            var normalized = TransitionBrush.ClampFinish(requested);
            var result = SplineFinish;
            bool changed = false;
            if (current.Kind == TransitionSettingsKind.Ramp && current.Options.Coping == TransitionBrush.CopingKind.Pool)
            {
                if (normalized.PoolRadiusHalfInches != current.Finish.PoolRadiusHalfInches)
                {
                    result.PoolRadiusHalfInches = normalized.PoolRadiusHalfInches;
                    changed = true;
                }
                if (normalized.PoolDepthHalfInches != current.Finish.PoolDepthHalfInches)
                {
                    result.PoolDepthHalfInches = normalized.PoolDepthHalfInches;
                    changed = true;
                }
            }
            if (current.Kind == TransitionSettingsKind.PoolTile || current.Options.Tile)
            {
                if (normalized.TileRepeatPercent != current.Finish.TileRepeatPercent)
                {
                    result.TileRepeatPercent = normalized.TileRepeatPercent;
                    changed = true;
                }
                if (!normalized.TileColor.Equals(current.Finish.TileColor))
                {
                    result.TileColor = normalized.TileColor;
                    changed = true;
                }
            }
            return changed ? result : null;
        }

        private void SetDraftTransitionFinish(TransitionFinishSettings value)
        {
            s_NewTransitionFinish = value;
            PlayerPrefs.SetString(kTransitionFinishPreference, JsonUtility.ToJson(value));
            PlayerPrefs.Save();
            m_SplinePreviewDirty = true;
            UpdateSplineBrushPreview();
        }

        private void ChangeSelectedTileFinish(TransitionFinishSettings finish)
        {
            RefreshEditableSpline();
            if (m_EditableSpline == null ||
                TransitionBrush.StyleFor(m_SplineEditBrush) != TransitionBrush.SweepStyle.PoolTile)
                return;

            PauseSplineInput();
            var stroke = m_EditableSpline;
            var points = (PointerManager.ControlPoint[])stroke.m_ControlPoints.Clone();
            m_SplineMemory.PerformAndRecordCommand(new ModifyStrokePointsCommand(stroke, points,
                stroke.m_Flags, stroke.m_BrushSize, stroke.m_SplineControlPoints, finish));
            LoadSavedSplineKnots();
            EatInput();
        }

        private void SetDraftSteelDiameter(int halfInches)
        {
            PointerManager.m_Instance.SetSteelDiameterHalfInches(halfInches);
            PlayerPrefs.Save();
            UpdateSplineBrushPreview();
        }

        private void StepStandaloneSteelDiameter(int steps)
        {
            if (TryGetTransitionSettings(out var current) && current.Kind == TransitionSettingsKind.SteelCoping &&
                current.IsSelection)
            {
                int diameter = TransitionBrush.ClampSteelDiameter(current.SteelDiameterHalfInches + steps);
                if (diameter != current.SteelDiameterHalfInches)
                    ChangeSelectedStandaloneSteelDiameter(diameter);
            }
            else
            {
                PointerManager.m_Instance.SetSteelDiameterHalfInches(TransitionBrush.SteelDiameterHalfInches + steps);
            }
        }

        private void ChangeSelectedStandaloneSteelDiameter(int halfInches)
        {
            RefreshEditableSpline();
            if (m_EditableSpline == null || !TransitionBrush.IsStandaloneSteelCoping(m_SplineEditBrush))
                return;
            PauseSplineInput();
            var stroke = m_EditableSpline;
            var flags = TransitionBrush.FlagsWithSteelDiameter(stroke.m_Flags, halfInches);
            var points = (PointerManager.ControlPoint[])stroke.m_ControlPoints.Clone();
            float size = halfInches * 0.5f * TransitionBrush.UnitsPerInch;
            m_SplineMemory.PerformAndRecordCommand(
                new ModifyStrokePointsCommand(stroke, points, flags, size, stroke.m_SplineControlPoints));
            LoadSavedSplineKnots();
            EatInput();
        }

        internal void StepTransitionDeckDepth(int direction)
        {
            if (direction == 0 || !TryGetTransitionSettings(out var settings) ||
                settings.Kind is TransitionSettingsKind.SteelCoping or TransitionSettingsKind.PoolTile)
                return;
            if (settings.Kind == TransitionSettingsKind.PoolCoping)
            {
                var current = settings;
                settings.DepthHalfInches += direction;
                SetPoolCopingSettings(settings, current);
                return;
            }
            if (settings.IsSelection)
            {
                ChangeSelectedTransitionSettings(null, null, direction);
                return;
            }

            int previous = TransitionBrush.DeckDepthHalfInches;
            TransitionBrush.DeckDepthHalfInches = previous + direction;
            if (TransitionBrush.DeckDepthHalfInches != previous)
            {
                PlayerPrefs.Save();
                UpdateDraftTransitionDimensions();
            }
        }

        private void SetPoolCopingSettings(TransitionSettings settings, TransitionSettings current)
        {
            int radius = settings.RadiusHalfInches == current.RadiusHalfInches ? current.RadiusHalfInches :
                TransitionBrush.ClampPoolCopingRadius(settings.RadiusHalfInches);
            int depth = TransitionBrush.ClampPoolCopingDepth(settings.DepthHalfInches);
            if (radius == current.RadiusHalfInches && depth == current.DepthHalfInches)
                return;

            if (current.IsSelection)
            {
                RefreshEditableSpline();
                if (m_EditableSpline == null || !TransitionBrush.IsStandalonePoolCoping(m_SplineEditBrush))
                    return;
                PauseSplineInput();
                var stroke = m_EditableSpline;
                var flags = TransitionBrush.FlagsWithPoolCopingDimensions(stroke.m_Flags, depth);
                var points = (PointerManager.ControlPoint[])stroke.m_ControlPoints.Clone();
                float size = radius == current.RadiusHalfInches ? TransitionBrush.PoolCopingBaseRadius(stroke) :
                    radius * 0.5f * TransitionBrush.UnitsPerInch / stroke.m_BrushScale;
                m_SplineMemory.PerformAndRecordCommand(
                    new ModifyStrokePointsCommand(stroke, points, flags, size, stroke.m_SplineControlPoints));
                LoadSavedSplineKnots();
                EatInput();
                return;
            }

            TransitionBrush.PoolCopingDepthHalfInches = depth;
            PointerManager.m_Instance.SetPoolCopingRadiusHalfInches(radius);
            PlayerPrefs.Save();
            UpdateSplineBrushPreview();
        }

        private float SelectedSplineDeckDepthInches => SelectedTransitionDeckDepthAtSample(0);

        private float SelectedTransitionDeckDepthAtSample(int index)
        {
            if (TransitionBrush.HasVariableDeck(m_EditableSpline))
                return TransitionBrush.DecodeDeckDepth(m_EditableSpline.m_ControlPoints[index].m_Pressure);

            var preset = TransitionBrush.StyleFor(m_SplineEditBrush);
            return TransitionBrush.HasDeck(preset) ? TransitionBrush.LegacyDeckDepth(preset) :
                TransitionBrush.DefaultDeckDepthInches;
        }

        private void ChangeSelectedTransitionSettings(TransitionBrush.SurfaceOptions? options,
            int? radiusHalfInches, int deckDepthSteps, int? steelDiameterHalfInches = null,
            TransitionFinishSettings? finish = null, bool? autoOrient = null)
        {
            RefreshEditableSpline();
            if (!m_EditingTransitionSpline || m_EditableSpline == null)
                return;

            PauseSplineInput();
            var stroke = m_EditableSpline;
            var flags = stroke.m_Flags;
            bool preserveDepth = !TransitionBrush.HasVariableDeck(stroke) &&
                (options.HasValue || radiusHalfInches.HasValue || steelDiameterHalfInches.HasValue || deckDepthSteps != 0);
            if (options.HasValue)
                flags = TransitionBrush.FlagsWithSurfaceOptions(flags, options.Value);
            if (steelDiameterHalfInches.HasValue)
                flags = TransitionBrush.FlagsWithSteelDiameter(flags, steelDiameterHalfInches.Value);
            if (autoOrient is bool enabled)
                flags = enabled ? flags | SketchMemoryScript.StrokeFlags.SplineAutoOrient :
                    flags & ~SketchMemoryScript.StrokeFlags.SplineAutoOrient;
            var points = (PointerManager.ControlPoint[])stroke.m_ControlPoints.Clone();
            var authoredPoints = stroke.m_SplineControlPoints;
            bool depthChanged = false;
            if (deckDepthSteps != 0 || preserveDepth)
            {
                float inches = deckDepthSteps * 0.5f / stroke.m_BrushScale;
                if (CanEditSelectedSplineKnots)
                {
                    var knots = m_SplineKnots.ToArray();
                    for (int i = 0; i < knots.Length; i++)
                    {
                        float before = SelectedTransitionDeckDepthAtSample(i * SplineCurve.SamplesPerSegment);
                        float after = Mathf.Clamp(before + inches, 0f, TransitionBrush.MaxDeckDepthInches);
                        depthChanged |= !Mathf.Approximately(before, after);
                        knots[i].scale = after / TransitionBrush.DefaultDeckDepthInches;
                    }
                    for (int i = 0; i < points.Length; i++)
                    {
                        float depth = SplineCurve.SampleDeckScale(knots, i, m_SplineClosed) *
                            TransitionBrush.DefaultDeckDepthInches;
                        points[i].m_Pressure = TransitionBrush.EncodeDeckDepth(depth);
                    }
                    if (authoredPoints != null)
                        authoredPoints = knots;
                }
                else
                {
                    for (int i = 0; i < points.Length; i++)
                    {
                        float before = SelectedTransitionDeckDepthAtSample(i);
                        float after = Mathf.Clamp(before + inches, 0f, TransitionBrush.MaxDeckDepthInches);
                        depthChanged |= !Mathf.Approximately(before, after);
                        points[i].m_Pressure = TransitionBrush.EncodeDeckDepth(after);
                    }
                }
            }

            float size = radiusHalfInches.HasValue
                ? radiusHalfInches.Value * 0.5f * TransitionBrush.UnitsPerInch / stroke.m_BrushScale
                : stroke.m_BrushSize;
            if (!depthChanged && Mathf.Approximately(size, stroke.m_BrushSize) && flags == stroke.m_Flags &&
                !finish.HasValue)
                return;
            if (preserveDepth || deckDepthSteps != 0)
                flags |= SketchMemoryScript.StrokeFlags.TransitionVariableDeck;
            m_SplineMemory.PerformAndRecordCommand(
                new ModifyStrokePointsCommand(stroke, points, flags, size, authoredPoints, finish));
            LoadSavedSplineKnots();
            if (!IsSplineActionAvailable(m_SplineAction))
                m_SplineAction = SplineAction.MoveAndRotate;
            EatInput();
        }

        private void ClearSplineBrushPreview()
        {
            if (m_DraftSplinePreviewBrush == null)
                return;
            m_DraftSplinePreviewBrush.gameObject.SetActive(false);
            m_DraftSplinePreviewBrush.DestroyMesh();
            Destroy(m_DraftSplinePreviewBrush.gameObject);
            m_DraftSplinePreviewBrush = null;
        }

        private Stroke FindSavedSpline(Vector3 position, float pickRadius)
        {
            Stroke nearest = null;
            float nearestDistance = float.PositiveInfinity;
            foreach (var stroke in m_SplineMemory.GetMemoryList)
            {
                if (!CanSelectSplineStroke(stroke))
                    continue;

                var descriptor = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                float radius = SplinePickRadius(stroke, descriptor, pickRadius);
                var points = stroke.m_ControlPoints;
                for (int i = 1; i < points.Length; i++)
                {
                    float distance = DistanceToSplineSegmentSquared(position,
                        points[i - 1].m_Pos, points[i].m_Pos, out _);
                    if (distance < radius * radius && distance < nearestDistance)
                    {
                        nearest = stroke;
                        nearestDistance = distance;
                    }
                }
            }
            return nearest;
        }

        private void UpdateSplineSelection()
        {
            if (SketchControlsScript.m_Instance.IsBrushPointingAtPanel())
            {
                PauseSplineInput();
                return;
            }

            Transform controller = InputManager.m_Instance.GetBrushControllerAttachPoint();
            var ray = new Ray(controller.position, controller.forward);
            float depth = kSplineSelectReach;
            Stroke hit = FindSavedSpline(ray, ref depth);
            UpdateSplineSelectionRay(ray.origin, ray.GetPoint(depth), hit != null);
            if (!m_brushTriggerDown)
                return;

            if (hit == null)
            {
                ShowSplineHint("Aim the laser at a saved curve");
                return;
            }
            if (m_EditableSpline == null && m_SplineKnots.Count > 0)
            {
                ShowSplineHint("Finish the current curve before selecting another");
                m_SplineAction = SplineAction.MoveAndRotate;
                m_SplineSelectRay.enabled = false;
                return;
            }

            m_SplineSelectRay.enabled = false;
            if (m_SplineAction == SplineAction.CutRamp)
                CutRamp(hit, m_SplineCanvas.Pose.inverse * ray.GetPoint(depth));
            else if (m_SplineAction == SplineAction.JoinRamps)
                JoinRamp(hit);
            else
                OpenSavedSpline(hit);
        }

        private Stroke FindSavedSpline(Ray ray, ref float depth)
        {
            Stroke hit = null;
            m_SplineStrokePicker.BeginQuery();
            foreach (var stroke in m_SplineMemory.GetMemoryList)
            {
                if (!CanSelectSplineStroke(stroke))
                    continue;
                if (m_SplineAction is SplineAction.CutRamp or SplineAction.JoinRamps &&
                    !CanChangeRampTopology(stroke))
                    continue;
                var preview = stroke == m_EditableSpline && m_SavedSplinePreviewBrush != null
                    ? m_SavedSplinePreviewBrush.gameObject : null;
                if (m_SplineStrokePicker.TryHitStroke(stroke, preview, ray, ref depth))
                    hit = stroke;
            }
            return hit;
        }

        private static bool CanChangeRampTopology(Stroke stroke) =>
            stroke.IsGeometryEnabled && stroke.SymmetryPeerGroup == null && stroke.m_ControlPoints.Length >= 3 &&
            TransitionBrush.IsTransition(BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid));

        private void CutRamp(Stroke stroke, Vector3 position)
        {
            var points = stroke.m_ControlPoints;
            bool closed = SplineCurve.IsClosed(stroke);
            int cut = RampSplineTopology.FindCutSample(points, position, closed);
            if (cut < 0)
            {
                ShowSplineHint("Aim between the ends of the ramp");
                return;
            }

            var bases = RampSplineTopology.GetSampleSurfaceBases(stroke);
            var replacements = closed
                ? new[] { RampSplineTopology.BuildPiece(stroke, RampSplineTopology.OpenLoop(points, cut), false,
                    RampSplineTopology.OpenLoop(bases, cut)) }
                : new[] { RampSplineTopology.BuildPiece(stroke, points[..(cut + 1)], false, bases?[..(cut + 1)]),
                    RampSplineTopology.BuildPiece(stroke, points[cut..], false, bases?[cut..]) };
            ReplaceRamps(new[] { stroke }, replacements);
        }

        private void JoinRamp(Stroke stroke)
        {
            if (SplineCurve.IsClosed(stroke))
            {
                ShowSplineHint("Cut the loop open before joining it");
                return;
            }
            if (m_RampJoinFirst == null || !CanChangeRampTopology(m_RampJoinFirst) ||
                m_RampJoinFirst.Canvas != stroke.Canvas)
            {
                m_RampJoinFirst = stroke;
                ShowSplineHint("Aim at the second ramp and pull the trigger");
                InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.035f);
                return;
            }

            Stroke first = m_RampJoinFirst;
            var points = first.m_ControlPoints;
            Plane[] bases = RampSplineTopology.GetSampleSurfaceBases(first);
            bool close = first == stroke;
            if (close)
            {
                const float maxGap = 0.12f * App.METERS_TO_UNITS;
                if ((points[0].m_Pos - points[^1].m_Pos).sqrMagnitude > maxGap * maxGap)
                {
                    ShowSplineHint("Bring this ramp's ends together to close it");
                    return;
                }
                points = (PointerManager.ControlPoint[])points.Clone();
                points[^1] = points[0];
                if (bases != null)
                {
                    bases = (Plane[])bases.Clone();
                    bases[^1] = bases[0];
                }
            }
            else
            {
                if (first.m_BrushGuid != stroke.m_BrushGuid || first.m_BrushSize != stroke.m_BrushSize ||
                    first.m_BrushScale != stroke.m_BrushScale || first.m_Color != stroke.m_Color ||
                    first.m_Flags != stroke.m_Flags || !first.m_TransitionFinish.Equals(stroke.m_TransitionFinish) ||
                    first.Group != stroke.Group)
                {
                    ShowSplineHint("Join ramps with matching settings and group");
                    return;
                }
                if (bases == null && RampSplineTopology.GetSampleSurfaceBases(stroke) == null &&
                    (first.m_Construction.HasSurfaceBase || stroke.m_Construction.HasSurfaceBase))
                {
                    Plane a = first.m_Construction.SurfaceBase;
                    Plane b = stroke.m_Construction.SurfaceBase;
                    if (Vector3.Dot(a.normal, b.normal) < 0.99999f || Mathf.Abs(a.distance - b.distance) > 0.005f)
                    {
                        ShowSplineHint("Join ramps built on the same surface");
                        return;
                    }
                }
                points = RampSplineTopology.JoinPaths(first, stroke, out bool reversed, out bases);
                if (reversed && SplineCurve.AutoOrients(stroke))
                {
                    ShowSplineHint("These ramp ends face opposite ways");
                    return;
                }
            }

            ReplaceRamps(close ? new[] { first } : new[] { first, stroke },
                new[] { RampSplineTopology.BuildPiece(first, points, close, bases) });
        }

        private void ReplaceRamps(Stroke[] originals, Stroke[] replacements)
        {
            int created = 0;
            foreach (var replacement in replacements)
            {
                replacement.Recreate();
                if (replacement.m_Type == Stroke.Type.NotCreated)
                {
                    for (int i = 0; i < created; ++i)
                        replacements[i].DestroyStroke();
                    ShowSplineHint("Ramp is too short at the cut or join");
                    return;
                }
                ++created;
            }

            var command = new BaseCommand();
            foreach (var replacement in replacements)
            {
                m_SplineMemory.MemoryListAdd(replacement);
                new BrushStrokeCommand(replacement, parent: command);
            }
            foreach (var original in originals)
                new DeleteStrokeCommand(original, parent: command);
            m_SplineMemory.PerformAndRecordCommand(command);
            m_RampJoinFirst = null;
            OpenSavedSpline(replacements[0]);
        }

        private static float SplinePickRadius(Stroke stroke, BrushDescriptor brush, float tolerance)
        {
            if (TransitionBrush.IsStandaloneSteelCoping(brush))
                return tolerance + TransitionBrush.SteelDiameterInchesFor(stroke) * 0.5f *
                    TransitionBrush.UnitsPerInch * stroke.m_BrushScale;
            // The transition's main size is the surface radius, far wider than its coping.
            return TransitionBrush.IsTransition(brush) ? tolerance : tolerance + stroke.SizeInLocalSpace * 0.5f;
        }

        private void UpdateSplineSelectionRay(Vector3 origin, Vector3 end, bool hit)
        {
            if (m_SplineSelectRay == null)
            {
                if (m_SplineSelectRayMaterial == null)
                {
                    m_SplineSelectRayMaterial = new Material(
                        Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine"));
                    m_SplineSelectRayMaterial.SetFloat("_Dashed", 0f);
                }
                var beam = new GameObject("Select spline ray") { layer = gameObject.layer };
                beam.transform.SetParent(m_SplinePreview.transform, false);
                m_SplineSelectRay = beam.AddComponent<LineRenderer>();
                m_SplineSelectRay.useWorldSpace = true;
                m_SplineSelectRay.positionCount = 2;
                m_SplineSelectRay.widthMultiplier = kSplineSelectRayWidth;
                m_SplineSelectRay.numCapVertices = 4;
                m_SplineSelectRay.sharedMaterial = m_SplineSelectRayMaterial;
                m_SplineSelectRay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_SplineSelectRay.receiveShadows = false;
                m_SplineSelectRay.allowOcclusionWhenDynamic = false;
            }
            m_SplineSelectRayMaterial.color = hit ? kSplineSelectHitColor : kSplineSelectRayColor;
            m_SplineSelectRay.SetPosition(0, origin);
            m_SplineSelectRay.SetPosition(1, end);
            m_SplineSelectRay.enabled = true;
        }

        private bool CanSelectSplineStroke(Stroke stroke)
        {
            bool previewVisible = stroke == m_EditableSpline && m_SavedSplinePreviewBrush != null &&
                m_SavedSplinePreviewBrush.gameObject.activeInHierarchy;
            if ((!stroke.IsGeometryEnabled && !previewVisible) || stroke.Canvas != m_SplineCanvas)
                return false;
            return stroke.m_ControlPoints?.Length > 0 && BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid) != null;
        }

        private void OpenSavedSpline(Stroke stroke)
        {
            ClearSplineBrushPreview();
            m_DraftSplineDescriptor = null;
            m_EditableSpline = stroke;
            m_SplineAction = SplineAction.MoveAndRotate;
            LoadSavedSplineKnots();
            if (m_SplineEditBrush != null && !ModularCopingBrush.IsModular(m_SplineEditBrush))
                m_TransitionSettingsOpenedForPlacement = false;
            if (BrushController.m_Instance.SetActiveBrushFromSpline(m_SplineEditBrush))
                m_DraftSplineSurfaceOptions = null;
            InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.035f);
        }

        private void RefreshEditableSpline()
        {
            if (m_EditableSpline == null)
                return;

            if (!CanSelectSplineStroke(m_EditableSpline))
            {
                m_EditableSpline = null;
                m_SplineAction = SplineAction.Draw;
                LoadSavedSplineKnots();
            }
            else if (m_LastAppliedSplinePoints != m_EditableSpline.m_ControlPoints ||
                     m_LastAppliedSplineControls != m_EditableSpline.m_SplineControlPoints ||
                     m_SplineEditBrush == null || m_SplineEditBrush.m_Guid != m_EditableSpline.m_BrushGuid)
            {
                // Undo, redo and other stroke tools can replace the control points.
                LoadSavedSplineKnots();
                if (!IsSplineActionAvailable(m_SplineAction))
                    m_SplineAction = SplineAction.MoveAndRotate;
            }
        }

        private void LoadSavedSplineKnots()
        {
            m_DraggedSplineKnot = -1;
            m_PlacingTransitionKnot = false;
            m_SplineTopologyIndex = -1;
            m_SavedSplinePreviewBrush = null;
            m_SplineHeadingEditData = null;
            m_SplineEditBrush = m_EditableSpline == null ? null :
                BrushCatalog.m_Instance.GetBrush(m_EditableSpline.m_BrushGuid);
            m_EditingTransitionSpline = TransitionBrush.IsTransition(m_SplineEditBrush);
            m_SplineDraftBeforeEdit = null;
            m_SplineDraftUndo.Clear();
            m_SplineDraftRedo.Clear();
            ClearSplineHandles();
            m_SplineSamples.Clear();
            m_SplineStrokePoints.Clear();
            m_SplineSampleSurfaces = m_EditableSpline?.HasSampleSurfaceBases == true
                ? (Plane[])m_EditableSpline.m_Construction.SampleSurfaceBases.Clone() : null;

            m_LastAppliedSplinePoints = m_EditableSpline?.m_ControlPoints;
            m_LastAppliedSplineControls = m_EditableSpline?.m_SplineControlPoints;
            m_SplineClosed = m_EditableSpline != null && CanEditSelectedSplineKnots && SplineCurve.IsClosed(m_EditableSpline);
            if (m_EditableSpline != null && CanEditSelectedSplineKnots)
            {
                for (int i = 0; i < m_EditableSpline.m_SplineKnotCount; i++)
                {
                    var knot = SplineCurve.GetAuthoredPoint(m_EditableSpline, i);
                    if (m_EditingTransitionSpline)
                        knot.scale = SelectedTransitionDeckDepthAtSample(i * SplineCurve.SamplesPerSegment) /
                            TransitionBrush.DefaultDeckDepthInches;
                    else
                        knot.scale = 1f;
                    var construction = m_EditableSpline.m_Construction;
                    Plane surface = m_EditableSpline.HasKnotSurfaceBases ? construction.KnotSurfaceBases[i] :
                        m_SplineSampleSurfaces != null
                            ? m_SplineSampleSurfaces[i * SplineCurve.SamplesPerSegment] : construction.SurfaceBase;
                    AddSplineKnot(knot, surface: surface);
                }

                foreach (var sample in m_LastAppliedSplinePoints)
                    m_SplineSamples.Add(TrTransform.TR(sample.m_Pos, sample.m_Orient));
                m_SplineStrokePoints.AddRange(m_LastAppliedSplinePoints);
            }
            UpdateSplineHull();
            m_SplinePreviewDirty = false;
        }

        private void ClearSplineHandles()
        {
            ClearSplineInsertPreview();
            m_HoveredSplineKnot = -1;
            foreach (var handle in m_SplineHandles)
            {
                handle.gameObject.SetActive(false);
                Destroy(handle.gameObject);
            }
            m_SplineHandles.Clear();
            m_SplineKnots.Clear();
            m_SplineKnotSurfaces.Clear();
            m_GrabbedKnotSlab = null;
        }

        private void UpdateSavedSplinePreview()
        {
            if (!HasValidSplineSamples)
                return;

            var stroke = m_EditableSpline;
            var first = m_SplineStrokePoints[0];
            var start = TrTransform.TRS(first.m_Pos, SplineSampleOrientation(0), stroke.m_BrushScale);
            var brush = m_SavedSplinePreviewBrush;
            bool replace = brush == null || !brush.AlwaysRebuildPreviewBrush();
            if (replace)
            {
                var descriptor = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                if (descriptor == null || descriptor.m_BrushPrefab == null)
                    return;
                brush = BaseBrushScript.Create(m_SplineCanvas.transform, start, descriptor,
                    stroke.m_Color, stroke.m_BrushSize);
                brush.SetIsLoading();
                brush.RandomSeed = stroke.m_Seed;
            }
            else
            {
                brush.ResetBrushForPreview(start);
            }
            brush.SetStrokeData(SplineEditData);
            if (brush is SlabBrush slab)
                slab.PreviewClosedSweep = m_SplineClosed;
            if (brush is ObstacleBrush obstacle)
            {
                obstacle.PreviewClosed = m_SplineClosed;
                var settings = stroke.m_Construction;
                settings.SampleSurfaceBases = m_SplineSampleSurfaces;
                obstacle.PreviewConstruction = settings;
                obstacle.PreviewSourcePoints = m_SplineStrokePoints;
            }
            if (m_EditingTransitionSpline && brush is TransitionBrush transition)
            {
                transition.PreviewStartDeckPressure = SplineDeckPressure(0);
                transition.PreviewClosedSweep = m_SplineClosed;
                transition.PreviewSampleSurfaceBases = m_SplineSampleSurfaces;
                transition.PreviewSourcePoints = m_SplineStrokePoints;
            }

            for (int i = 0; i < m_SplineStrokePoints.Count && !brush.IsOutOfVerts(); i++)
            {
                var point = m_SplineStrokePoints[i];
                int sourceIndex = GetSavedSplineSampleIndex(i);
                brush.UpdatePosition_LS(TrTransform.TRS(point.m_Pos, SplineSampleOrientation(i), stroke.m_BrushScale),
                    m_EditingTransitionSpline ? SplineDeckPressure(i) : m_LastAppliedSplinePoints[sourceIndex].m_Pressure,
                    stroke.GetColor(sourceIndex));
            }
            brush.ApplyChangesToVisuals();

            if (replace)
            {
                // Use solitary geometry during the drag. The committed stroke data stays usable
                // for saving and undo, and only the trigger release re-batches the stroke.
                ReleaseSavedSplinePreview();
                if (stroke.m_Object != null)
                    stroke.m_Object.SetActive(false);
                stroke.Uncreate();
                stroke.m_Type = Stroke.Type.BrushStroke;
                stroke.m_IntendedCanvas = null;
                stroke.m_Object = brush.gameObject;
                brush.Stroke = stroke;
                m_SavedSplinePreviewBrush = brush;
            }
        }

        private void ReleaseSavedSplinePreview()
        {
            if (m_SavedSplinePreviewBrush != null)
            {
                m_SavedSplinePreviewBrush.DestroyMesh();
                m_SavedSplinePreviewBrush = null;
            }
        }

        private void RestoreSavedSplineGeometry()
        {
            if (m_SavedSplinePreviewBrush == null)
                return;
            m_SavedSplinePreviewBrush.gameObject.SetActive(false);
            ReleaseSavedSplinePreview();
            m_EditableSpline.Uncreate();
            m_EditableSpline.Recreate();
        }

        private bool HasValidSplineSamples => m_SplineKnots.Count >= 2 &&
            m_SplineStrokePoints.Count == SplineCurve.GetSampleCount(m_SplineKnots.Count, m_SplineClosed);

        private int GetSavedSplineSampleIndex(int index) =>
            SplineCurve.GetSourceSampleIndex(index, m_EditableSpline.m_SplineKnotCount,
                m_SplineKnots.Count, m_SplineTopologyIndex, m_SplineInsertionT, SplineCurve.IsClosed(m_EditableSpline));

        private void ApplySavedSplineEdit()
        {
            if (!m_SplinePreviewDirty || m_LastAppliedSplinePoints == null)
                return;
            bool exceedsBudget = SlabBrush.IsSlab(m_SplineEditBrush) &&
                SlabBrush.ExceedsBudget(m_SplineStrokePoints, m_EditableSpline.m_SlabDimensions,
                    m_EditableSpline.m_BrushScale, m_SplineClosed, m_EditableSpline.m_Construction);
            if (!HasValidSplineSamples || exceedsBudget)
            {
                RestoreSavedSplineGeometry();
                LoadSavedSplineKnots();
                if (exceedsBudget)
                    ShowSplineHint("Increase slab grid spacing or shorten the curve");
                return;
            }
            var points = new PointerManager.ControlPoint[m_SplineStrokePoints.Count];
            Quaternion? transitionOrientation = TransitionBrush.GetSavedOrientation(SplineEditData);
            var originalColors = m_EditableSpline.m_OverrideColors;
            bool resize = points.Length != m_LastAppliedSplinePoints.Length;
            var colors = resize && originalColors != null ? new List<Color32?>(points.Length) : originalColors;
            for (int i = 0; i < points.Length; i++)
            {
                int sourceIndex = GetSavedSplineSampleIndex(i);
                points[i] = m_LastAppliedSplinePoints[sourceIndex];
                points[i].m_Pos = m_SplineStrokePoints[i].m_Pos;
                points[i].m_Orient = transitionOrientation ?? SplineSampleOrientation(i);
                if (m_EditingTransitionSpline)
                    points[i].m_Pressure = SplineDeckPressure(i);
                if (resize && colors != null)
                    colors.Add(sourceIndex < originalColors.Count ? originalColors[sourceIndex] : null);
            }
            ReleaseSavedSplinePreview();
            if (m_EditableSpline.m_Object != null)
                m_EditableSpline.m_Object.SetActive(false);
            var flags = SplineEditData.m_Flags;
            if (m_EditingTransitionSpline)
                flags |= SketchMemoryScript.StrokeFlags.TransitionVariableDeck;
            ConstructionStrokeSettings? construction = null;
            if (SplineUsesSurfaceBases)
            {
                var settings = m_EditableSpline.m_Construction;
                settings.SurfaceBase = default;
                settings.SampleSurfaceBases = (Plane[])m_SplineSampleSurfaces?.Clone();
                settings.KnotSurfaceBases = m_SplineSampleSurfaces != null ? m_SplineKnotSurfaces.ToArray() : null;
                construction = settings;
            }
            var command = new ModifyStrokePointsCommand(m_EditableSpline, points, m_SplineKnots.ToArray(), colors, flags,
                construction);
            m_SplineMemory.PerformAndRecordCommand(command);
            m_SplineHeadingEditData = null;
            m_LastAppliedSplinePoints = points;
            m_LastAppliedSplineControls = m_EditableSpline.m_SplineControlPoints;
            m_SplinePreviewDirty = false;
        }

        private bool CommitSpline()
        {
            m_SlabDraftExceedsBudget = false;
            if (!HasValidSplineSamples)
                return false;

            var descriptor = SplineBrush;
            if (ObstacleBrush.ShapeFor(descriptor) == ObstacleBrush.Shape.Rail)
            {
                RefreshRailDraftSupport();
                if (!HasValidSplineSamples)
                    return false;
            }
            bool isSlab = SlabBrush.IsSlab(descriptor);
            if (isSlab && SlabBrush.ExceedsBudget(m_SplineStrokePoints, NewSlabDimensions, 1f, m_SplineClosed,
                    NewConstructionSettings(descriptor)))
            {
                m_SlabDraftExceedsBudget = true;
                return false;
            }

            // Stamp the completed curve at commit time so sketch playback stays ordered.
            uint time = (uint)(App.Instance.CurrentSketchTime * 1000);
            var points = m_SplineStrokePoints.ToArray();
            for (int i = 0; i < points.Length; i++)
            {
                points[i].m_TimestampMs = time;
                points[i].m_Orient = SplineSampleOrientation(i);
            }

            UpdateDraftSplineAppearance(PointerManager.m_Instance.MainPointer);
            var flags = SketchMemoryScript.StrokeFlags.None;
            var controls = m_SplineKnots.ToArray();
            if (TransitionBrush.IsTransition(descriptor))
            {
                flags = TransitionBrush.FlagsForQuarterTurns(DraftSplineQuarterTurns) |
                    SketchMemoryScript.StrokeFlags.TransitionControllerHeading |
                    SketchMemoryScript.StrokeFlags.TransitionVariableDeck;
                if (m_DraftSplineSurfaceOptions is TransitionBrush.SurfaceOptions options)
                    flags = TransitionBrush.FlagsWithSurfaceOptions(flags, options);
                for (int i = 0; i < points.Length; i++)
                    points[i].m_Pressure = SplineDeckPressure(i);
                for (int i = 0; i < controls.Length; i++)
                    controls[i].scale = KnotDeckDepthInches(i) / TransitionBrush.DefaultDeckDepthInches;
            }
            flags = SetStrokePassthroughCommand.WithFlag(flags, m_DraftBrushPassthrough);
            if (SplineAutoOrientEnabled)
                flags |= SketchMemoryScript.StrokeFlags.SplineAutoOrient;
            if (TransitionBrush.IsStandaloneSteelCoping(descriptor) ||
                (TransitionBrush.IsTransition(descriptor) && SplineSurfaceOptions.Coping == TransitionBrush.CopingKind.Steel))
                flags = TransitionBrush.FlagsWithSteelDiameter(flags, TransitionBrush.SteelDiameterHalfInches);
            if (TransitionBrush.IsStandalonePoolCoping(descriptor))
                flags = TransitionBrush.FlagsWithPoolCopingDimensions(flags, TransitionBrush.PoolCopingDepthHalfInches);
            var construction = NewConstructionSettings(descriptor);
            if (SplineUsesSurfaceBases)
            {
                construction.SampleSurfaceBases = (Plane[])m_SplineSampleSurfaces?.Clone();
                construction.KnotSurfaceBases = m_SplineSampleSurfaces != null ? m_SplineKnotSurfaces.ToArray() : null;
            }
            var stroke = new Stroke
            {
                m_Type = Stroke.Type.NotCreated,
                m_IntendedCanvas = m_SplineCanvas,
                m_BrushGuid = descriptor.m_Guid,
                m_BrushSize = m_DraftSplineSize,
                m_Flags = flags,
                m_TransitionFinish = TransitionBrush.IsTransition(descriptor) ||
                    TransitionBrush.StyleFor(descriptor) == TransitionBrush.SweepStyle.PoolTile
                        ? NewTransitionFinish : default,
                m_SlabDimensions = isSlab ? NewSlabDimensions :
                    ObstacleBrush.ShapeFor(descriptor) != ObstacleBrush.Shape.None
                        ? new SlabDimensions { WidthHalfInches = NewObstacleWidth(descriptor) } : default,
                m_Construction = construction,
                m_BrushScale = 1,
                m_Color = m_DraftSplineColor,
                m_ControlPoints = points,
                m_SplineKnotCount = m_SplineKnots.Count,
                m_SplineControlPoints = controls,
                m_ControlPointsToDrop = new bool[points.Length]
            };
            if (!SplineCurve.IsEditable(stroke))
                return false;
            stroke.Recreate();
            if (stroke.m_Type == Stroke.Type.NotCreated)
                return false;

            m_SplineMemory.MemoryListAdd(stroke);
            m_SplineMemory.PerformAndRecordCommand(new BrushStrokeCommand(stroke));
            return true;
        }

        private void UpdateDraftSplineAppearance(PointerScript pointer)
        {
            // A palette selection is for the next spline once this one has a point.
            if (m_DraftSplineDescriptor == null || pointer.CurrentBrush != m_DraftSplineDescriptor)
                return;
            if (TransitionBrush.IsStandaloneSteelCoping(m_DraftSplineDescriptor))
                m_DraftSplineSize = TransitionBrush.SteelDiameterInches * TransitionBrush.UnitsPerInch;
            else if (TransitionBrush.IsStandalonePoolCoping(m_DraftSplineDescriptor))
                m_DraftSplineSize = TransitionBrush.PoolCopingRadiusHalfInches * 0.5f * TransitionBrush.UnitsPerInch;
            else if (GetMeasuredBrushDimension(m_DraftSplineDescriptor).HasValue)
                m_DraftSplineSize = pointer.BrushSizeAbsolute / m_SplineCanvas.Pose.scale;
            else if (!TransitionBrush.IsTransition(m_DraftSplineDescriptor))
                m_DraftSplineSize = pointer.BrushSizeAbsolute;
            m_DraftSplineColor = App.BrushColor.CurrentColor;
            m_DraftSplineQuarterTurns = TransitionBrush.PreferredQuarterTurns;
        }

        private void SetSplinePreviewVisible(bool visible)
        {
            if (visible && m_SplinePreview == null)
            {
                m_SplinePreview = new GameObject("Spline preview");
                m_SplinePreview.transform.SetParent(m_SplineCanvas.transform, false);
                if (m_SplineMaterial == null)
                {
                    m_SplineMaterial = new Material(m_BimanualGuideLineRenderer.sharedMaterial);
                    m_SplineMaterial.SetColor("_Color", new Color(0.35f, 0.85f, 1f));
                    m_SplineMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                    m_SplineMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
                    m_SplineSelectedMaterial = new Material(m_SplineMaterial);
                    m_SplineSelectedMaterial.SetColor("_Color", new Color(1f, 0.78f, 0.25f));
                    m_SplineHullMaterial = new Material(m_SplineMaterial);
                    m_SplineHullMaterial.SetColor("_Color", new Color(0.06f, 0.42f, 0.54f));
                    m_SplineHullMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                    m_SplineHullMaterial.SetFloat("_ZWrite", 0);
                    m_SplineHullMaterial.renderQueue = m_SplineMaterial.renderQueue - 1;
                }
                m_SplineHull = m_SplinePreview.AddComponent<LineRenderer>();
                m_SplineHull.sharedMaterial = m_SplineHullMaterial;
                m_SplineHull.useWorldSpace = false;
                m_SplineHull.positionCount = 0;
                m_SplineHull.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_SplineHull.receiveShadows = false;
                UpdateSplineHull();
            }
            if (m_SplinePreview != null)
            {
                m_SplinePreview.SetActive(visible);
                if (visible)
                    m_SplineHull.widthMultiplier = kSplineHullWidth / m_SplineCanvas.Pose.scale;
            }
            if (!visible)
            {
                PauseSplineInput();
                ClearSplineBrushPreview();
            }
        }

        private void UpdateSplineHull()
        {
            if (m_SplineHull == null)
                return;

            int count = m_SplineKnots.Count;
            m_SplineHull.loop = m_SplineClosed;
            m_SplineHull.positionCount = count >= 2 ? count : 0;
            for (int i = 0; i < m_SplineHull.positionCount; i++)
                m_SplineHull.SetPosition(i, m_SplineKnots[i].translation);
        }

        private void PauseSplineInput()
        {
            ReleaseSplineKnot();
            ClearSplineInsertPreview();
            m_HoveredSplineKnot = -1;
            m_SplineStrokePicker.BeginQuery();
            if (m_SplineSelectRay != null)
                m_SplineSelectRay.enabled = false;
        }

        private void ClearSplineDraft()
        {
            ClearSplineInsertPreview();
            m_SplineInsertPreview = null;
            m_SplineInsertDrag = false;
            m_SplineRayDragDepth = null;
            ClearSplineBrushPreview();
            m_DraftSplineDescriptor = null;
            m_DraftSplineSurfaceOptions = null;
            m_DraftSplineAutoOrient = false;
            m_SplineSampleSurfaces = null;
            m_PlacingTransitionKnot = false;
            m_NextTransitionSurfaceQuery = 0f;
            m_DraftBrushPassthrough = false;
            RestoreSavedSplineGeometry();
            m_EditableSpline = null;
            m_SplineEditBrush = null;
            m_SplineHeadingEditData = null;
            m_EditingTransitionSpline = false;
            m_LastAppliedSplinePoints = null;
            m_LastAppliedSplineControls = null;
            if (m_SplineMemory != null)
                m_SplineMemory.SketchClearing -= OnSplineSketchClearing;
            m_SplineMemory = null;
            m_SplineAction = SplineAction.Draw;
            m_SplineClosed = false;
            m_SplineCanvas = null;
            m_SplinePreviewDirty = false;
            m_DraggedSplineKnot = -1;
            m_HoveredSplineKnot = -1;
            m_SplineDraftBeforeEdit = null;
            m_SplineTopologyIndex = -1;
            m_SplineDraftUndo.Clear();
            m_SplineDraftRedo.Clear();
            m_SplineKnots.Clear();
            m_SplineKnotSurfaces.Clear();
            m_SplineSamples.Clear();
            m_SplineStrokePoints.Clear();
            m_SplineHandles.Clear();
            if (m_SplinePreview != null)
            {
                m_SplinePreview.SetActive(false);
                Destroy(m_SplinePreview);
                m_SplinePreview = null;
                m_SplineHull = null;
                m_SplineSelectRay = null;
            }
        }

        private void OnSplineSketchClearing()
        {
            // Clearing the sketch removes the preview stroke along with the other geometry.
            CancelModularCopingPlacement();
            ReleaseSavedSplinePreview();
            ClearSplineDraft();
        }

        private bool UpdateSplinePanelShortcut()
        {
            if (m_DraggedSplineKnot >= 0 || m_brushTrigger ||
                !m_brushUndoButtonDown)
                return false;

            if (!PanelManager.m_Instance.TryFocusWandPanel(BasePanel.PanelType.Spline))
                return false;

            PauseSplineInput();
            return true;
        }

        private void UpdateTransitionSettingsPanel(bool canOpen)
        {
            const BasePanel.PanelType panelType = BasePanel.PanelType.TransitionSettings;
            var panels = PanelManager.m_Instance;
            if (panels.IsMobileManagedDock(panelType))
                return;

            if (!TryGetBrushPassthrough(out _, out _))
            {
                HideTransitionSettingsPanel();
                return;
            }

            if (!canOpen || m_TransitionSettingsOpenedForPlacement)
                return;

            if (!panels.StandardActive() || !panels.GazePanelsAreVisible())
                return;

            if (!panels.IsPanelOpen(panelType))
            {
                var panel = panels.GetPanelByType(panelType);
                if (panel == null || !panels.IsPanelAvailable(panel) || panel.WidgetSibling == null)
                    return;

                if (m_TransitionSettingsPlacement is TrTransform placement)
                    SketchControlsScript.m_Instance.OpenPanelOfType(panelType, placement);
                else
                    OpenSplinePanel(panelType, -1.85f, distance: 4.6f, heightOffset: -0.55f);
            }

            m_TransitionSettingsOpenedForPlacement = panels.IsPanelOpen(panelType);
        }

        private void HideTransitionSettingsPanel()
        {
            if (!m_TransitionSettingsOpenedForPlacement)
                return;
            m_TransitionSettingsOpenedForPlacement = false;
            const BasePanel.PanelType panelType = BasePanel.PanelType.TransitionSettings;
            var panels = PanelManager.m_Instance;
            if (panels.IsPanelOpen(panelType) && panels.GetPanelByType(panelType) is BasePanel panel)
            {
                var transform = panel.transform;
                m_TransitionSettingsPlacement = TrTransform.TR(transform.position, transform.rotation);
                panels.HidePanel(panelType);
            }
        }

        private static void OpenSplinePanel(BasePanel.PanelType panelType, float sideOffset,
            float distance = 6.5f, float heightOffset = 0f)
        {
            var head = ViewpointScript.Head;
            Vector3 position = head.position + head.forward * distance + head.right * sideOffset + head.up * heightOffset;
            Quaternion rotation = Quaternion.LookRotation(position - head.position, Vector3.up);
            SketchControlsScript.m_Instance.OpenPanelOfType(panelType, TrTransform.TR(position, rotation));
        }

        internal bool SplineLoopIsClosed => m_SplineClosed;

        internal bool IsSplineActionAvailable(SplineAction action)
        {
            if (!UsesSplinePreview || !App.Instance.IsInStateThatAllowsPainting() ||
                m_SplineCanvas != App.ActiveCanvas || MultiplayerManager.m_Instance.IsViewOnly ||
                BrushCatalog.IsSkaterStartBrush(PointerManager.m_Instance.MainPointer.CurrentBrush))
                return false;

            if (UsesModularCoping)
                return action is SplineAction.Draw or SplineAction.NewSpline or SplineAction.SelectCurve;

            return action switch
            {
                SplineAction.MoveAndRotate or SplineAction.Draw => true,
                SplineAction.Append => m_SplineKnots.Count > 0 && !m_SplineClosed,
                SplineAction.Insert => m_SplineKnots.Count >= 2,
                SplineAction.Delete => m_SplineKnots.Count > MinimumSplineKnots,
                SplineAction.DeckDepth => m_SplineKnots.Count > 0 && SplineHasDeck,
                SplineAction.ToggleLoop => m_SplineClosed || m_SplineKnots.Count >= 3,
                SplineAction.NewSpline => true,
                SplineAction.SelectCurve or SplineAction.CutRamp or SplineAction.JoinRamps => true,
                _ => false,
            };
        }

        internal bool IsSplineActionSelected(SplineAction action) => action switch
        {
            SplineAction.ToggleLoop or SplineAction.NewSpline => false,
            _ => action == m_SplineAction,
        };

        internal void ChooseSplineAction(SplineAction action)
        {
            if (!IsSplineActionAvailable(action))
                return;
            if (action == SplineAction.Draw && (m_EditableSpline != null || m_SplineClosed))
            {
                TryFinishSplineAndStartAnother(keepTransitionSettings: true, nextAction: SplineAction.Draw);
                return;
            }
            m_RampJoinFirst = null;
            if (action is SplineAction.NewSpline or SplineAction.SelectCurve or SplineAction.CutRamp or SplineAction.JoinRamps)
            {
                TryFinishSplineAndStartAnother(keepTransitionSettings: true,
                    nextAction: action == SplineAction.NewSpline ? SplineAction.Draw : action,
                    completeDraftOnly: action != SplineAction.NewSpline);
                return;
            }

            RefreshEditableSpline();
            PauseSplineInput();
            EatInput();
            if (action == SplineAction.ToggleLoop)
            {
                if (ToggleSplineLoop())
                    m_SplineAction = SplineAction.MoveAndRotate;
            }
            else
            {
                m_SplineAction = action;
            }
        }

        private bool ToggleSplineLoop()
        {
            if (!m_SplineClosed)
            {
                if (m_SplineKnots.Count < 3)
                {
                    ShowSplineHint("Place at least three points to close the loop");
                    return false;
                }
                const float minimumDistanceSquared = 0.0000000001f;
                if (!HasValidSplineSamples ||
                    (m_SplineKnots[0].translation - m_SplineKnots[m_SplineKnots.Count - 1].translation)
                    .sqrMagnitude < minimumDistanceSquared)
                {
                    ShowSplineHint("Separate overlapping points before closing the loop");
                    return false;
                }
            }
            BeginSplineKnotEdit();
            m_SplineClosed = !m_SplineClosed;
            if (m_SplineClosed && m_SplineAction == SplineAction.Append)
                m_SplineAction = SplineAction.MoveAndRotate;
            m_HoveredSplineKnot = -1;
            SampleSpline();
            if (m_EditableSpline != null)
                ApplySavedSplineEdit();
            else
            {
                RecordSplineDraftEdit();
                UpdateSplineBrushPreview();
            }
            return true;
        }

        public override void HideTool(bool hide)
        {
            base.HideTool(hide);
            if (hide)
            {
                CancelModularCopingPlacement();
                PauseSplineInput();
            }
        }

        protected override void OnDestroy()
        {
            DestroyModularCopingPreview();
            ReleaseSkaterStartAvatar();
            ClearSplineDraft();
            Destroy(m_SplineMaterial);
            Destroy(m_SplineSelectedMaterial);
            Destroy(m_SplineHullMaterial);
            Destroy(m_SplineSelectRayMaterial);
            if (m_TransitionPreviewLine != null)
                Destroy(m_TransitionPreviewLine.gameObject);
            Destroy(m_TransitionPreviewMaterial);
            if (m_BrushHeightLabel != null)
                Destroy(m_BrushHeightLabel.gameObject);
            Destroy(m_BrushHeightLabelMaterial);
            base.OnDestroy();
        }

        private static void ShowSplineHint(string message)
        {
            OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                InputManager.ControllerName.Brush, message, alsoConsole: false);
        }
    }
}
