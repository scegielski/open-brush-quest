// Copyright 2020 The Tilt Brush Authors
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenBrush.Multiplayer;
using UnityEngine;
using UnityEngine.Serialization;

namespace TiltBrush
{

    // TODO: Allow light count to be reduced.  Having to deal with inactive
    // lights is a burden for the rest of the codebase, and can be error prone
    // (e.g. component enabled vs. game object active).
    public class SceneScript : MonoBehaviour
    {

        public delegate void PoseChangedEventHandler(TrTransform prev, TrTransform current);
        public event PoseChangedEventHandler PoseChanged;

        public delegate void ActiveCanvasChangedEventHandler(CanvasScript prev, CanvasScript current);
        public event ActiveCanvasChangedEventHandler ActiveCanvasChanged;

        public delegate void LayerCanvasesUpdateEventHandler();
        public event LayerCanvasesUpdateEventHandler LayerCanvasesUpdate;

        [SerializeField] private CanvasScript m_MainCanvas;
        [SerializeField] private CanvasScript m_SelectionCanvas;
        [SerializeField] private Transform m_CanvasTransformPrefab;

        private bool m_bInitialized;
        private Light[] m_Lights;
        private HashSet<int> m_DeletedLayers;

        private CanvasScript m_ActiveCanvas;
        private List<CanvasScript> m_LayerCanvases;
        private int m_SavedFloorHeightHalfInches;
        private int m_SavedConstructionPlaneOffsetHalfInches;
        private int m_SavedSceneScaleTenths = DefaultSceneScaleTenths;
        private TrTransform? m_SavedSkaterStartPose;
        private bool m_SavedSkaterStartDropIn;
        private AnimationEditorPlacement m_AnimationPlacement;
        private AnimationEditorPlacement m_SavedAnimationPlacement;
        private BowlFloorCutout m_BowlFloor;

        internal BowlFloorCutout BowlFloor => m_BowlFloor ??= new BowlFloorCutout(this);

        internal const int DefaultSceneScaleTenths = 10;
        internal const int MinSceneScaleTenths = 1;
        internal const int MaxSceneScaleTenths = 20;
        internal int FloorHeightHalfInches { get; private set; }
        internal float FloorHeightCanvasUnits => FloorHeightHalfInches * (0.5f * TransitionBrush.UnitsPerInch);
        internal bool HasFloorHeightEdits => FloorHeightHalfInches != m_SavedFloorHeightHalfInches;
        internal int ConstructionPlaneOffsetHalfInches { get; private set; }
        internal const float BuildPlaneUnitsPerStep = 0.5f * TransitionBrush.UnitsPerInch;
        internal float ConstructionPlaneCanvasUnits => FloorHeightCanvasUnits +
            ConstructionPlaneOffsetHalfInches * BuildPlaneUnitsPerStep;
        internal int DisplayedBuildPlaneOffsetHalfInches =>
            SketchControlsScript.m_Instance?.BuildPlaneDragOffsetHalfInches ?? ConstructionPlaneOffsetHalfInches;
        internal float ConstructionBaseFor(StrokeData stroke) =>
            stroke?.m_Construction.HasBase == true
                ? FloorHeightCanvasUnits + stroke.m_Construction.BaseOffsetHalfInches * (0.5f * TransitionBrush.UnitsPerInch)
                : ConstructionPlaneCanvasUnits;
        internal bool HasConstructionPlaneEdits => ConstructionPlaneOffsetHalfInches != m_SavedConstructionPlaneOffsetHalfInches;
        internal int SceneScaleTenths { get; private set; } = DefaultSceneScaleTenths;
        internal bool HasSceneScaleEdits => SceneScaleTenths != m_SavedSceneScaleTenths;

        // Scene space keeps the start aligned with the sketch when calibration or scale changes.
        internal TrTransform? SkaterStartPose { get; private set; }
        internal bool SkaterStartDropIn { get; private set; }
        internal bool HasSkaterStartEdits => SkaterStartPose != m_SavedSkaterStartPose ||
            SkaterStartDropIn != m_SavedSkaterStartDropIn;

        internal AnimationEditorPlacement? AnimationPlacement =>
            m_AnimationPlacement.Panel.HasValue || m_AnimationPlacement.Skater.HasValue ? m_AnimationPlacement : null;
        internal bool HasAnimationPlacementEdits =>
            m_AnimationPlacement.Panel != m_SavedAnimationPlacement.Panel ||
            m_AnimationPlacement.PanelWidth != m_SavedAnimationPlacement.PanelWidth ||
            m_AnimationPlacement.PanelHeight != m_SavedAnimationPlacement.PanelHeight ||
            m_AnimationPlacement.Skater != m_SavedAnimationPlacement.Skater;

        internal void StoreAnimationPanel(TrTransform worldPose, Vector2 dimensions)
        {
            m_AnimationPlacement.Panel = Pose.inverse * worldPose;
            m_AnimationPlacement.PanelWidth = dimensions.x;
            m_AnimationPlacement.PanelHeight = dimensions.y;
        }

        internal void StoreAnimationSkater(TrTransform worldPose) =>
            m_AnimationPlacement.Skater = Pose.inverse * worldPose;

        internal void RestoreAnimationPlacement(AnimationEditorPlacement? saved)
        {
            var placement = saved.GetValueOrDefault();
            placement.Panel = NormalizeAnimationPlacement(placement.Panel);
            placement.Skater = NormalizeAnimationPlacement(placement.Skater);
            if (!placement.Panel.HasValue || !float.IsFinite(placement.PanelWidth) ||
                !float.IsFinite(placement.PanelHeight) || placement.PanelWidth <= 0f || placement.PanelHeight <= 0f)
                placement.PanelWidth = placement.PanelHeight = 0f;

            m_AnimationPlacement = placement;
            MarkAnimationPlacementSaved(placement);
        }

        internal void MarkAnimationPlacementSaved(AnimationEditorPlacement? saved) =>
            m_SavedAnimationPlacement = saved.GetValueOrDefault();

        private static TrTransform? NormalizeAnimationPlacement(TrTransform? saved)
        {
            if (saved is not TrTransform value || !value.IsFinite() || value.scale <= 0f ||
                Quaternion.Dot(value.rotation, value.rotation) < 1e-6f)
                return null;
            return TrTransform.TRS(value.translation, value.rotation.normalized, value.scale);
        }

        internal bool CanEditFloorHeight => App.Instance != null && App.Instance.IsInStateThatAllowsPainting() &&
            SketchControlsScript.m_Instance?.IsViewOnly != true &&
            MultiplayerManager.m_Instance?.State != ConnectionState.IN_ROOM &&
            PointerManager.m_Instance?.IsMainPointerCreatingStroke() != true;

        internal void StepFloorHeight(int halfInchSteps)
        {
            long requested = (long)FloorHeightHalfInches + halfInchSteps;
            int height = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, requested));
            if (height != FloorHeightHalfInches && CanEditFloorHeight)
            {
                SketchMemoryScript.m_Instance.PerformAndRecordCommand(new BuildHeightCommand(this, height, construction: false));
            }
        }

        // Call when loading or clearing a sketch, before any strokes regenerate from memory.
        internal void RestoreFloorHeight(int halfInches)
        {
            FloorHeightHalfInches = halfInches;
            MarkFloorHeightSaved(halfInches);
        }

        internal void MarkFloorHeightSaved(int halfInches) => m_SavedFloorHeightHalfInches = halfInches;

        internal void StepConstructionPlane(int halfInchSteps)
        {
            long requested = (long)ConstructionPlaneOffsetHalfInches + halfInchSteps;
            SetConstructionPlane((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, requested)));
        }

        internal void SetConstructionPlane(int height)
        {
            if (height != ConstructionPlaneOffsetHalfInches && CanEditFloorHeight)
                SketchMemoryScript.m_Instance.PerformAndRecordCommand(new BuildHeightCommand(this, height, construction: true));
        }

        internal void RestoreConstructionPlane(int halfInches)
        {
            ConstructionPlaneOffsetHalfInches = halfInches;
            MarkConstructionPlaneSaved(halfInches);
        }

        internal void MarkConstructionPlaneSaved(int halfInches) => m_SavedConstructionPlaneOffsetHalfInches = halfInches;

        internal bool CanEditSceneScale =>
            CanEditFloorHeight && SketchControlsScript.m_Instance is { IsWorldCalibrationLocked: true, GridCalibrationActive: false };

        internal void StepSceneScale(int tenths)
        {
            int scale = (int)Math.Max(MinSceneScaleTenths,
                Math.Min(MaxSceneScaleTenths, (long)SceneScaleTenths + tenths));
            if (scale != SceneScaleTenths && CanEditSceneScale)
                SketchMemoryScript.m_Instance.PerformAndRecordCommand(new SceneScaleCommand(this, scale));
        }

        internal void RestoreSceneScale(int tenths)
        {
            SceneScaleTenths = SceneScaleFromMetadata(tenths);
            MarkSceneScaleSaved(SceneScaleTenths);
        }

        internal static int SceneScaleFromMetadata(int tenths) => tenths == 0 ? DefaultSceneScaleTenths :
            Mathf.Clamp(tenths, MinSceneScaleTenths, MaxSceneScaleTenths);

        internal void MarkSceneScaleSaved(int tenths) => m_SavedSceneScaleTenths = tenths;

        private void ChangeSceneScale(int tenths)
        {
            SceneScaleTenths = tenths;
            var pose = Pose;
            pose.scale = tenths / 10f;
            Pose = pose;
        }

        private sealed class SceneScaleCommand : BaseCommand
        {
            private readonly SceneScript m_Scene;
            private readonly int m_Before;
            private readonly int m_After;

            public SceneScaleCommand(SceneScript scene, int scale)
            {
                m_Scene = scene;
                m_Before = scene.SceneScaleTenths;
                m_After = scale;
            }

            public override bool NeedsSave => true;
            protected override void OnRedo() => m_Scene.ChangeSceneScale(m_After);
            protected override void OnUndo() => m_Scene.ChangeSceneScale(m_Before);
        }

        internal void SetSkaterStartPose(TrTransform? pose, bool dropIn = false)
        {
            if (!CanEditFloorHeight)
                return;

            TrTransform? start = NormalizeSkaterStartPose(pose);
            dropIn &= start.HasValue;
            if ((pose.HasValue && !start.HasValue) || (SkaterStartPose == start && SkaterStartDropIn == dropIn))
                return;

            SketchMemoryScript.m_Instance.PerformAndRecordCommand(new SkaterStartCommand(this, start, dropIn));
        }

        internal void RestoreSkaterStartPose(TrTransform? pose, bool dropIn = false)
        {
            SkaterStartPose = NormalizeSkaterStartPose(pose);
            SkaterStartDropIn = SkaterStartPose.HasValue && dropIn;
            MarkSkaterStartPoseSaved(SkaterStartPose, SkaterStartDropIn);
        }

        internal void MarkSkaterStartPoseSaved(TrTransform? pose, bool dropIn)
        {
            m_SavedSkaterStartPose = pose;
            m_SavedSkaterStartDropIn = pose.HasValue && dropIn;
        }

        private static TrTransform? NormalizeSkaterStartPose(TrTransform? pose)
        {
            if (!pose.HasValue || !pose.Value.IsFinite())
                return null;

            TrTransform start = pose.Value;
            float lengthSquared = Quaternion.Dot(start.rotation, start.rotation);
            if (!float.IsFinite(lengthSquared) || lengthSquared < 1e-6f)
                return null;

            return TrTransform.TR(start.translation,
                TransitionBrush.HorizontalOrientation(start.rotation.normalized));
        }

        private sealed class SkaterStartCommand : BaseCommand
        {
            private readonly SceneScript m_Scene;
            private readonly (TrTransform? Pose, bool DropIn) m_Before;
            private readonly (TrTransform? Pose, bool DropIn) m_After;

            public SkaterStartCommand(SceneScript scene, TrTransform? pose, bool dropIn)
            {
                m_Scene = scene;
                m_Before = (scene.SkaterStartPose, scene.SkaterStartDropIn);
                m_After = (pose, dropIn);
            }

            public override bool NeedsSave => true;
            protected override void OnRedo() => (m_Scene.SkaterStartPose, m_Scene.SkaterStartDropIn) = m_After;
            protected override void OnUndo() => (m_Scene.SkaterStartPose, m_Scene.SkaterStartDropIn) = m_Before;
        }

        private void ChangeBuildHeight(int halfInches, bool construction)
        {
            if (construction)
            {
                // Old sketches did not store a base per stroke. Capture what they currently use before moving the plane.
                foreach (var stroke in SketchMemoryScript.m_Instance.GetMemoryList)
                {
                    if (stroke.m_Construction.HasBase)
                        continue;
                    BrushDescriptor brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                    if (!TransitionBrush.IsTransition(brush) && !ObstacleBrush.UsesConstructionPlane(brush) &&
                        !SlabBrush.IsSlab(brush))
                        continue;
                    stroke.m_Construction.HasBase = true;
                    stroke.m_Construction.BaseOffsetHalfInches = ConstructionPlaneOffsetHalfInches;
                    stroke.InvalidateCopy();
                }
                ConstructionPlaneOffsetHalfInches = halfInches;
                return;
            }
            FloorHeightHalfInches = halfInches;

            bool geometryChanged = false;
            foreach (var stroke in SketchMemoryScript.m_Instance.GetMemoryList)
            {
                if (stroke.m_Type == Stroke.Type.NotCreated)
                    continue;
                BrushDescriptor brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                bool solidSlab = SlabBrush.IsSlab(brush) &&
                    (stroke.m_Construction.SolidSlab || stroke.m_SlabDimensions.ThicknessHalfInches > 0);
                if (!TransitionBrush.IsTransition(brush) && !ObstacleBrush.UsesConstructionPlane(brush) && !solidSlab)
                    continue;

                stroke.RebuildGeometryPreservingVisibility();
                geometryChanged = true;
            }

            if (geometryChanged && SelectionManager.m_Instance.HasSelection)
                SelectionManager.m_Instance.UpdateSelectionWidget();
        }

        private sealed class BuildHeightCommand : BaseCommand
        {
            private readonly SceneScript m_Scene;
            private readonly int m_Before;
            private readonly int m_After;
            private readonly bool m_Construction;

            public BuildHeightCommand(SceneScript scene, int height, bool construction)
            {
                m_Scene = scene;
                m_Construction = construction;
                m_Before = construction ? scene.ConstructionPlaneOffsetHalfInches : scene.FloorHeightHalfInches;
                m_After = height;
            }

            public override bool NeedsSave => true;
            protected override void OnRedo() => m_Scene.ChangeBuildHeight(m_After, m_Construction);
            protected override void OnUndo() => m_Scene.ChangeBuildHeight(m_Before, m_Construction);
        }

        /// Helper for getting and setting transforms on Transform components.
        /// Transform natively allows you to access parent-relative ("local")
        /// and root-relative ("global") views of position, rotation, and scale.
        ///
        /// This helper gives you a scene-relative view of the transform.
        /// The syntax is a slight abuse of C#:
        ///
        ///   TrTranform xf_SS = App.Scene.AsScene[gameobj.transform];
        ///   App.Scene.AsScene[gameobj.transform] = xf_SS;
        ///
        /// Safe to use during Awake()
        ///
        // Constructed in Awake; runtime-only helper.
        [NonSerialized] public TransformExtensions.RelativeAccessor AsScene;

        [NonSerialized]
        public bool disableTiltProtection;

        /// The global pose of this scene. All scene modifications must go through this.
        /// On assignment, range of local scale is limited (log10) to +/-4.
        /// Emits SceneScript.PoseChanged, CanvasScript.PoseChanged.
        public TrTransform Pose
        {
            get
            {
                return Coords.AsGlobal[transform];
            }
            set
            {
                var prevScene = Coords.AsGlobal[transform];
                value = SanitizePose(value);

                Coords.AsGlobal[transform] = value;

                // hasChanged is used in development builds to detect unsanctioned
                // changes to the transform. Set to false so we don't trip the detection!
                transform.hasChanged = false;
                if (PoseChanged != null)
                {
                    PoseChanged(prevScene, value);
                }
                using (var canvases = AllCanvases.GetEnumerator())
                {
                    while (canvases.MoveNext())
                    {
                        canvases.Current.OnScenePoseChanged(prevScene, value);
                    }
                }
            }
        }

        public TrTransform SanitizePose(TrTransform pose)
        {
            pose = SketchControlsScript.MakeValidScenePose(pose,
                SceneSettings.m_Instance.HardBoundsRadiusMeters_SS);

            // Clamp scale, and prevent tilt. These are last-ditch sanity checks
            // and are not the proper way to impose UX constraints.
            pose.scale = Mathf.Clamp(Mathf.Abs(pose.scale), 1e-4f, 1e4f);
            if (!disableTiltProtection)
            {
                var restoreUp = Quaternion.FromToRotation(
                    pose.rotation * Vector3.up, Vector3.up);
                pose = TrTransform.R(restoreUp) * pose;
            }
            return pose;
        }

        /// Safe to use any time after initialization
        public CanvasScript ActiveCanvas
        {
            get
            {
                Debug.Assert(m_bInitialized);
                return m_ActiveCanvas;
            }
            set
            {
                Debug.Assert(m_bInitialized);
                if (value != m_ActiveCanvas)
                {
                    var prev = m_ActiveCanvas;
                    m_ActiveCanvas = value;
                    if (ActiveCanvasChanged != null)
                    {
                        ActiveCanvasChanged?.Invoke(prev, m_ActiveCanvas);
                        // This will be incredibly irritating, but until we have some other feedback...
                        // TODO:Mikesky - replace this popup (console?)
                        // OutputWindowScript.m_Instance.CreateInfoCardAtController(
                        //     InputManager.ControllerName.Brush,
                        //     string.Format("Canvas is now {0}", ActiveCanvas.gameObject.name),
                        //     fPopScalar: 0.5f, false);
                    }
                }
            }
        }

        /// The initial start-up canvas; guaranteed to always exist
        public CanvasScript MainCanvas { get { return m_MainCanvas; } }
        public CanvasScript SelectionCanvas { get { return m_SelectionCanvas; } }
        public Transform CanvasTransformPrefab { get { return m_CanvasTransformPrefab; } }

        public IEnumerable<CanvasScript> AllCanvases
        {
            get
            {
                yield return MainCanvas;
                if (SelectionCanvas != null)
                {
                    yield return SelectionCanvas;
                }

                if (m_LayerCanvases != null)
                {
                    for (int i = 0; i < m_LayerCanvases.Count; ++i)
                    {
                        yield return m_LayerCanvases[i];
                    }
                }
            }
        }

        // Same as AllCanvases except it ignores the selection canvas and excludes "deleted" layers
        public IEnumerable<CanvasScript> LayerCanvases
        {
            get
            {
                yield return MainCanvas;

                if (m_LayerCanvases != null)
                {
                    for (int i = 0; i < m_LayerCanvases.Count; ++i)
                    {
                        if (m_DeletedLayers.Contains(i)) continue;
                        yield return m_LayerCanvases[i];
                    }
                }
            }
        }

        public void ResetLayers(bool notify = false)
        {

            if (m_LayerCanvases != null)
            {
                foreach (var canvas in m_LayerCanvases.ToArray())
                {
                    DestroyLayer(canvas);
                }
            }
            m_LayerCanvases = new List<CanvasScript>();
            m_DeletedLayers = new HashSet<int>();
            m_ActiveCanvas = MainCanvas;
            if (notify) App.Scene.LayerCanvasesUpdate?.Invoke();
        }


        // Init unless already initialized. Safe to call zero or multiple times.
        public void Init()
        {
            if (m_bInitialized) return;
            m_bInitialized = true;
            ResetLayers();
            AsScene = new TransformExtensions.RelativeAccessor(transform);
            m_ActiveCanvas = m_MainCanvas;
            foreach (var c in AllCanvases)
            {
                c.Init();
            }
        }

        void Awake()
        {
            Init();
            m_Lights = new Light[(int)LightMode.NumLights];
            for (int i = 0; i < m_Lights.Length; ++i)
            {
                GameObject go = new GameObject(string.Format("SceneLight {0}", i));
                Transform t = go.transform;
                t.parent = App.Instance.m_EnvironmentTransform;
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one;
                Light newLight = go.AddComponent<Light>();
                m_Lights[i] = newLight;
            }

            var mainLight = m_Lights[(int)LightMode.Shadow];
            mainLight.type = LightType.Directional;
            mainLight.shadows = LightShadows.Hard;
            RenderSettings.sun = mainLight;
            m_Lights[(int)LightMode.Shadow].renderMode = LightRenderMode.ForcePixel;
            m_Lights[(int)LightMode.NoShadow].shadows = LightShadows.None;
            m_Lights[(int)LightMode.NoShadow].renderMode = LightRenderMode.ForceVertex;
        }

        private void LateUpdate() => BowlFloor.Refresh();

        private void OnDestroy() => m_BowlFloor?.Release();

        public CanvasScript AddLayerNow()
        {
            var go = new GameObject(string.Format("Layer {0}", LayerCanvases.Count()));
            go.transform.parent = transform;
            Coords.AsLocal[go.transform] = TrTransform.identity;
            go.transform.hasChanged = false;

            // Rather misleadingly the Unity layer "MainCanvas" is actually used for all non-selection canvases
            // Otherwise GPU intersection filters them out
            HierarchyUtils.RecursivelySetLayer(go.transform, App.Scene.MainCanvas.gameObject.layer);

            var layer = go.AddComponent<CanvasScript>();
            m_LayerCanvases.Add(layer);

            App.Scene.LayerCanvasesUpdate?.Invoke();
            return layer;
        }

        // Destructive delete - no undo possible
        public void DestroyLayer(CanvasScript layer)
        {
            if (layer == MainCanvas) return;
            m_LayerCanvases.Remove(layer);
            foreach (Batch b in layer.BatchManager.AllBatches())
                b.Destroy();
            Destroy(layer.gameObject);
        }

        public bool IsLayerDeleted(CanvasScript layer)
        {
            var layerIndex = GetIndexOfCanvas(layer) - 1;
            return IsLayerDeleted(layerIndex);
        }

        public int GetIndexOfCanvas(CanvasScript canvas)
        {
            int index = m_LayerCanvases.IndexOf(canvas);
            return index + 1;
        }

        public bool IsLayerDeleted(int layerIndex)
        {
            return m_DeletedLayers.Contains(layerIndex);
        }

        public int GetNumLights()
        {
            return m_Lights.Length;
        }

        public Light GetLight(int index)
        {
            return m_Lights[index];
        }

        public void ToggleLayerVisibility(int canvasIndex)
        {
            ToggleLayerVisibility(GetCanvasByLayerIndex(canvasIndex));
        }

        public void ToggleLayerVisibility(CanvasScript canvas)
        {
            if (canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
            else canvas.gameObject.SetActive(true);
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public void ShowLayer(int canvasIndex) { ShowLayer(GetCanvasByLayerIndex(canvasIndex)); }
        public void ShowLayer(CanvasScript canvas)
        {
            canvas.gameObject.SetActive(true);
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public void HideLayer(int canvasIndex) { HideLayer(GetCanvasByLayerIndex(canvasIndex)); }
        public void HideLayer(CanvasScript canvas)
        {
            canvas.gameObject.SetActive(false);
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public CanvasScript GetOrCreateLayer(int layerIndex)
        {
            // Layers are numbered 0=Main then 1, 2, 3
            if (layerIndex == 0)
                return App.Scene.MainCanvas;

            for (var i = m_LayerCanvases.Count; i < layerIndex; ++i)
                AddLayerNow();

            // Subtract one to use it as index into m_LayerCanvases, which only stores extra layers
            return m_LayerCanvases[layerIndex - 1];
        }

        public void ClearLayerContents(CanvasScript canvas)
        {
            SketchMemoryScript.m_Instance.PerformAndRecordCommand(new ClearLayerCommand(canvas));
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public bool IsLayerVisible(CanvasScript layer)
        {
            return layer.gameObject.activeSelf;
        }

        public void MarkLayerAsDeleted(CanvasScript layer)
        {
            if (layer == MainCanvas) return;
            m_DeletedLayers.Add(GetIndexOfCanvas(layer) - 1);
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public void RenameLayer(CanvasScript layer, string newName)
        {
            if (layer == MainCanvas) return;
            layer.gameObject.name = newName;
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        /// <summary>
        /// Translates the provided strokes so that the center of their
        /// bounding box is positioned at the given world space location.
        /// </summary>
        /// <param name="strokes">Collection of strokes to move.</param>
        /// <param name="worldPosition">Target world-space position for the centroid.</param>
        /// <returns>The world-space translation applied to the strokes.</returns>
        public Vector3 MoveStrokesCentroidTo(IEnumerable<Stroke> strokes, Vector3 worldPosition)
        {
            if (strokes == null) { throw new ArgumentNullException(nameof(strokes)); }

            var strokeList = strokes as IList<Stroke> ?? strokes.ToList();
            if (strokeList.Count == 0) { return Vector3.zero; }

            CanvasScript canvas = strokeList[0].Canvas;
            Bounds bounds = new Bounds();
            bool initialized = false;

            foreach (var stroke in strokeList)
            {
                Bounds strokeBounds;

                if (stroke.m_BatchSubset != null)
                {
                    // Convert canvas-local bounds to world space
                    Bounds localBounds = stroke.m_BatchSubset.m_Bounds;
                    Vector3 worldMin = canvas.transform.TransformPoint(localBounds.min);
                    Vector3 worldMax = canvas.transform.TransformPoint(localBounds.max);
                    strokeBounds = new Bounds((worldMin + worldMax) * 0.5f, worldMax - worldMin);
                }
                else if (stroke.m_Object != null)
                {
                    var renderer = stroke.m_Object.GetComponent<Renderer>();
                    if (renderer == null) { continue; }
                    strokeBounds = renderer.bounds; // Already in world space
                }
                else
                {
                    continue;
                }

                if (!initialized)
                {
                    bounds = strokeBounds;
                    initialized = true;
                }
                else
                {
                    bounds.Encapsulate(strokeBounds);
                }
            }

            if (!initialized) { return Vector3.zero; }

            Vector3 currentCenter = bounds.center; // Already in world space
            Vector3 worldOffset = worldPosition - currentCenter;

            if (worldOffset == Vector3.zero) { return Vector3.zero; }

            // Convert world-space offset to canvas-local space for Recreate
            Vector3 localOffset = canvas.transform.InverseTransformVector(worldOffset);

            // Apply translation by recreating strokes with local-space offset transform
            foreach (var stroke in strokeList)
            {
                stroke.Recreate(TrTransform.T(localOffset));
            }
            return worldOffset;
        }

        public void MarkLayerAsNotDeleted(CanvasScript layer)
        {
            m_DeletedLayers.Remove(GetIndexOfCanvas(layer) - 1);
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public void BroadcastCanvasUpdate()
        {
            App.Scene.LayerCanvasesUpdate?.Invoke();
        }

        public CanvasScript GetCanvasByLayerIndex(int layerIndex)
        {
            return LayerCanvases.ToArray()[layerIndex];
        }

        public LayerMetadata[] LayerCanvasesSerialized()
        {
            var layers = LayerCanvases.ToArray();
            var meta = new LayerMetadata[layers.Length];
            for (var i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                meta[i] = new LayerMetadata
                {
                    Visible = layer.gameObject.activeSelf,
                    Name = layer.name,
                    Transform = layer.LocalPose
                };
            }
            return meta;
        }
    }

} // namespace TiltBrush
