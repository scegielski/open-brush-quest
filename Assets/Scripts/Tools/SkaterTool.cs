// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace TiltBrush
{
    internal sealed partial class SkaterTool : BaseTool
    {
        private const float kMeter = App.METERS_TO_UNITS;

        private readonly List<Collider> m_Track = new();
        private readonly Dictionary<Collider, SlabBrush> m_SlabSupports = new();
        private Bounds? m_ShadowTrackBounds;
        private float m_SceneScale = 1f;
        private float RideMeter => kMeter * m_SceneScale;
        private float WheelRadius => 0.09f * RideMeter;
        private XRNode? m_GrabHand;
        private Transform m_GrabController;
        private Vector3 m_GrabOffset;
        private Quaternion m_GrabRotationOffset;
        private Quaternion m_CarryRotation;
        private bool m_LeftGripHeld;
        private bool m_RightGripHeld;
        private float m_FloorY;
        private MeshCollider m_BowlCollisionFloor;
        private Mesh m_BowlCollisionMesh;
        private static int s_PhysicsSceneId;
        private Scene m_SkateScene;
        private PhysicsScene m_SkatePhysics;
        private int m_InterpolationResetFrame = -1;
        private float m_RenderPoseDelay;
        private GameObject m_Simulation;
        private Rigidbody m_Body;
        private Transform m_Model;
        private HeadsetStatusHud m_TimingHud;
        private bool m_ShowTimingHud = true;
        private bool m_BothSticksHeld;
        private float m_PendingSkeletonClick;
        private Transform m_FrontLeg;
        private Transform m_FrontShin;
        private Transform m_FrontShoe;
        private Transform m_PushLeg;
        private Transform m_PushShin;
        private Transform m_PushShoe;
        private Transform m_Pelvis;
        private Transform m_Chest;
        private (Transform Upper, Transform Forearm, Transform Hand) m_FrontArm;
        private (Transform Upper, Transform Forearm, Transform Hand) m_BackArm;
        private PhysicsMaterial m_WheelMaterial;
        private Vector3 m_Spawn;
        private Vector3? m_SpawnDropInAnchor;
        private Vector3 m_Heading;
        private float m_Steering;
        private Vector2 m_Lean;
        private Vector2 m_LeanTarget;
        private float m_RollingBankTarget;
        private float m_RollingBank;
        private float m_RiderDeckBank;
        private float m_PushTime;
        private bool m_RequestedPush;
        private bool m_RightPushHeld;
        private bool m_GrabTriggerHeld;
        private bool m_LeftTriggerHeld;
        private bool m_ExitHeld;
        private int m_InputFrame = -2;

        public override bool CanAdjustSize() => false;
        public override bool LockPointerToSketchSurface() => false;
        internal bool IsAnimationTool => m_Type == ToolType.AnimationEditor;
        public override bool HidePanels() => !IsAnimationTool;
        public override bool AllowsWidgetManipulation() => !IsAnimationTool;
        public override bool BlockPinCushion() => true;
        public override bool AllowDefaultToolToggle() => false;
        public override bool AllowWorldTransformation() => false;

        public override void EnableTool(bool enable)
        {
            base.EnableTool(enable);
            if (!enable)
                return;

            ReadButtons(out m_RightPushHeld, out m_ExitHeld, out m_GrabTriggerHeld,
                out m_LeftTriggerHeld, out m_FiftyFiftyHeld, out bool leftStick, out m_SkeletonButtonHeld);
            m_BothSticksHeld = leftStick && m_SkeletonButtonHeld;
            if (!IsAnimationTool)
                LoadAnimationClips(SketchSurfacePanel.m_Instance?.GetToolOfType(ToolType.AnimationEditor) as SkaterTool);
            else if (m_OlliePoseClip == null)
                LoadAnimationClips();
            if (IsAnimationTool)
            {
                m_Simulation = new GameObject("Animation preview");
                CreateModel(m_Simulation.transform);
                OpenAnimationEditor();
                m_RequestExit = !m_EditingAnimation;
                return;
            }

            m_PendingSkeletonClick = 0f;
            StartCoroutine(SpawnAfterSplineCommit());
        }

        private IEnumerator SpawnAfterSplineCommit()
        {
            // A spline committed by the tool switch uploads its batch mesh in LateUpdate.
            yield return null;
            StartSimulation();
        }

        private void OnDisable()
        {
            if (IsAnimationTool)
            {
                CloseAnimationEditor();
                if (m_Simulation != null)
                {
                    ReleaseSkaterModel();
                    m_Simulation.SetActive(false);
                    Destroy(m_Simulation);
                    if (PanelManager.m_Instance != null && !PanelManager.m_Instance.IsMobileManagedDock(BasePanel.PanelType.AnimationEditor))
                        PanelManager.m_Instance.HidePanel(BasePanel.PanelType.AnimationEditor);
                }
                m_Simulation = null;
                m_Model = null;
                return;
            }

            RestoreRampMaterials();
            ReleaseRideEffects();
            m_TimingHud?.Dispose();
            m_TimingHud = null;
            ReleaseRideReadout();
            ReleaseSkaterLocator();
            EndSlam();
            ClearCopingStall();
            ReleaseSkaterXRay();
            ReleaseSkaterModel();
            ResetAir();
            ResetOllie();
            if (m_SkateScene.IsValid() && m_SkateScene.isLoaded)
            {
                if (m_Simulation != null)
                    m_Simulation.SetActive(false);
                SceneManager.UnloadSceneAsync(m_SkateScene);
            }
            if (m_BowlCollisionMesh != null)
                Destroy(m_BowlCollisionMesh);
            m_BowlCollisionMesh = null;
            m_BowlCollisionFloor = null;
            if (m_WheelMaterial != null)
                Destroy(m_WheelMaterial);
            m_Simulation = null;
            m_SkateScene = default;
            m_SkatePhysics = default;
            m_InterpolationResetFrame = -1;
            m_Body = null;
            m_Track.Clear();
            m_SlabSupports.Clear();
            m_ShadowTrackBounds = null;
            UrpPostProcessingController.Instance?.ResetSkaterShadowRange();
            m_PushTime = 0f;
            m_RequestedPush = false;
            m_FiftyFiftyRequest = 0f;
            m_RidingFakie = false;
            m_FakiePose = 0f;
            m_InputFrame = -2;
            m_Lean = m_LeanTarget = Vector2.zero;
            m_RollingBankTarget = m_RollingBank = m_RiderDeckBank = 0f;
            m_Steering = 0f;
            m_SteeringStrength = m_SlidePose = 0f;
            m_SlideHeld = m_Sliding = false;
            ResetSlideTurn();
            m_TurnIntent = m_TurnIntentTime = 0f;
            m_GrabHand = null;
            m_GrabController = null;
            m_RideSupport = m_VertDropSurface = null;
            m_RecentDeckSurface = null;
            m_RecentDeckTime = 0f;
            m_DeckCopingHeard = false;
            m_RideNormal = Vector3.up;
            m_RideContactGrace = m_RimHangTime = m_DeckTransferTime = 0f;
            m_RimRecoveryCooldown = m_SlamRecovery = m_TorsoHang = m_SidewaysSlide = 0f;
            m_VelocityBeforeContact = Vector3.zero;
            ClearNaturalAirRotation();
            m_GrindStick = m_SlashControl = Vector2.zero;
            m_GrindStickWorld = Vector3.zero;
            m_LeftGripHeld = m_RightGripHeld = false;
            ResetPump();
            m_DropInReady = false;
            m_DropInTime = 0f;
            m_DropInSurface = null;
        }

        public override void UpdateTool()
        {
            base.UpdateTool();
            ReadButtons(out bool rightPush, out bool exit, out bool trick, out bool nollie, out bool fiftyFifty,
                out bool leftStick, out bool rightStick);
            bool push = rightPush && !m_RightPushHeld;
            bool exitPressed = exit && !m_ExitHeld;
            if (IsAnimationTool)
            {
                if (m_EditingAnimation)
                    UpdateAnimationEditorInput(nollie, nollie && !m_LeftTriggerHeld, push,
                        fiftyFifty && !m_FiftyFiftyHeld, exitPressed);
                m_RightPushHeld = rightPush;
                m_ExitHeld = exit;
                m_LeftTriggerHeld = nollie;
                m_FiftyFiftyHeld = fiftyFifty;
                return;
            }
            QueueOllieTriggers(trick, nollie);
            if (fiftyFifty && !m_FiftyFiftyHeld)
                m_FiftyFiftyRequest = 0.28f;
            m_FiftyFiftyHeld = fiftyFifty;
            UpdateSkaterHudButtons(leftStick, rightStick, Time.unscaledTime);
            m_RightPushHeld = rightPush;
            m_ExitHeld = exit;
            m_GrabTriggerHeld = trick;
            m_LeftTriggerHeld = nollie;
            if (exitPressed)
            {
                SketchControlsScript.m_Instance.RequestPanelsVisibility(true);
                m_RequestExit = true;
                return;
            }

            m_InputFrame = Time.frameCount;
            if (m_SlamRoot != null)
                return;
            UpdateGrab();
            ReadSteering();
            float speed = m_Body != null && !m_Body.isKinematic ? m_Body.linearVelocity.magnitude / RideMeter : 0f;
            float turn = m_Steering;
            float lean = Mathf.Lerp(0.38f, 1f, Mathf.InverseLerp(0.4f, 4f, speed));
            m_LeanTarget = new Vector2(turn * lean, Mathf.Abs(turn) * (0.16f * lean));
            m_RequestedPush |= push;
        }

        private static ControllerInfo LeftController =>
            InputManager.m_Instance.WandOnRight ? InputManager.Brush : InputManager.Wand;

        private static ControllerInfo RightController =>
            InputManager.m_Instance.WandOnRight ? InputManager.Wand : InputManager.Brush;

        private static void ReadButtons(out bool rightPush, out bool exit, out bool trick, out bool nollie,
            out bool fiftyFifty, out bool leftStick, out bool rightStick)
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            // Read physical buttons independently of the selected drawing hand.
            rightPush = IsPressed(right, CommonUsages.primaryButton) || RightController.GetVrInput(VrInput.Button01);
            exit = IsPressed(left, CommonUsages.secondaryButton) || LeftController.GetVrInput(VrInput.Button02);
            fiftyFifty = IsPressed(right, CommonUsages.secondaryButton) || RightController.GetVrInput(VrInput.Button02);
            leftStick = IsPressed(left, CommonUsages.primary2DAxisClick) || LeftController.GetVrInput(VrInput.Thumbstick);
            rightStick = IsPressed(right, CommonUsages.primary2DAxisClick) || RightController.GetVrInput(VrInput.Thumbstick);
            trick = IsPressed(right, CommonUsages.triggerButton) ||
                (right.TryGetFeatureValue(CommonUsages.trigger, out float pull) && pull > 0.55f) ||
                RightController.GetVrInput(VrInput.Trigger);
            nollie = IsPressed(left, CommonUsages.triggerButton) ||
                (left.TryGetFeatureValue(CommonUsages.trigger, out float leftPull) && leftPull > 0.55f) ||
                LeftController.GetVrInput(VrInput.Trigger);
        }

        private void UpdateSkaterHudButtons(bool left, bool right, float now)
        {
            bool both = left && right;
            if (both)
            {
                m_PendingSkeletonClick = 0f;
                if (!m_BothSticksHeld)
                {
                    m_ShowTimingHud = !m_ShowTimingHud;
                    if (m_TimingHud != null)
                        m_TimingHud.Label.gameObject.SetActive(m_ShowTimingHud);
                }
            }
            else if (right && !m_SkeletonButtonHeld)
                m_PendingSkeletonClick = now + 0.16f;

            if (m_PendingSkeletonClick > 0f && now >= m_PendingSkeletonClick)
            {
                m_ShowSkeleton = !m_ShowSkeleton;
                m_PendingSkeletonClick = 0f;
            }
            m_BothSticksHeld = both;
            m_SkeletonButtonHeld = right;
        }

        private static bool IsPressed(InputDevice device, InputFeatureUsage<bool> button) =>
            device.TryGetFeatureValue(button, out bool pressed) && pressed;

        private static Vector2 ReadStick(XRNode hand, ControllerInfo controller)
        {
            var device = InputDevices.GetDeviceAtXRNode(hand);
            return device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick)
                ? stick : controller.GetThumbStickValue();
        }

        private static float StickAxis(float value) =>
            Mathf.InverseLerp(0.16f, 1f, Mathf.Abs(value)) * Mathf.Sign(value);

        private void UpdateGrab()
        {
            var left = LeftController;
            var right = RightController;
            bool leftGrip = left.IsTrackedObjectValid && left.GetControllerGrip();
            bool rightGrip = right.IsTrackedObjectValid && right.GetControllerGrip();
            if (m_Body != null)
            {
                var input = InputManager.m_Instance;
                Transform brush = input.GetBrushControllerAttachPoint();
                Transform wand = input.GetWandControllerAttachPoint();
                Transform leftHand = input.WandOnRight ? brush : wand;
                Transform rightHand = input.WandOnRight ? wand : brush;
                if (m_GrabHand.HasValue)
                {
                    bool held = m_GrabHand == XRNode.LeftHand ? leftGrip : rightGrip;
                    if (!held)
                    {
                        Carry(m_GrabController);
                        Drop();
                    }
                }
                else if (leftGrip && !m_LeftGripHeld && CanGrab(leftHand.position))
                {
                    PickUp(XRNode.LeftHand, leftHand);
                }
                else if (rightGrip && !m_RightGripHeld && CanGrab(rightHand.position))
                {
                    PickUp(XRNode.RightHand, rightHand);
                }
            }

            m_LeftGripHeld = leftGrip;
            m_RightGripHeld = rightGrip;
            m_SlideHeld = !m_GrabHand.HasValue && !m_DropInReady && m_DropInTime <= 0f && (leftGrip || rightGrip);
        }

        internal static bool IsNearRider(Vector3 hand, Vector3 board, float meter)
        {
            // Include the board and the full height of the rider, with a small room-space grip tolerance.
            float height = Mathf.Clamp(hand.y - board.y, 0f, 1.45f * meter);
            Vector3 closest = board + Vector3.up * height;
            float radius = 0.31f * meter + 0.07f * kMeter;
            return (hand - closest).sqrMagnitude <= radius * radius;
        }

        private Vector3 VisibleBoardPosition => m_Model != null ? m_Model.position : m_Body.position;

        private bool CanGrab(Vector3 hand) => IsNearRider(hand, VisibleBoardPosition, RideMeter);

        private void PickUp(XRNode hand, Transform controller)
        {
            ClearRideReadoutHistory();
            ClearCopingStall();
            ResetAir();
            ResetOllie();
            ResetPump();
            m_DeckTransferTime = m_RideContactGrace = m_RimHangTime = 0f;
            m_TorsoHang = m_SidewaysSlide = 0f;
            m_VelocityBeforeContact = Vector3.zero;
            ClearNaturalAirRotation();
            m_RideSupport = m_VertDropSurface = null;
            m_RideNormal = Vector3.up;
            m_DropInReady = false;
            m_DropInTime = 0f;
            m_DropInSurface = null;
            Quaternion handInverse = Quaternion.Inverse(controller.rotation);
            m_CarryRotation = m_Model != null ? m_Model.rotation : Quaternion.LookRotation(m_Heading);
            Vector3 visiblePosition = VisibleBoardPosition;
            m_GrabOffset = handInverse * (visiblePosition - controller.position);
            m_GrabRotationOffset = handInverse * m_CarryRotation;
            m_GrabHand = hand;
            m_GrabController = controller;
            m_GrindRail = null;
            m_GrindCooldown = 0.3f;
            m_PushTime = m_RollingSpeed = 0f;
            m_RollingBankTarget = m_RollingBank = 0f;
            m_RequestedPush = false;
            m_Body.detectCollisions = false;
            m_Body.isKinematic = true;
            m_Body.interpolation = RigidbodyInterpolation.None;
            m_Body.position = visiblePosition;
        }

        private void Carry(Transform controller)
        {
            m_Body.position = controller.position + controller.rotation * m_GrabOffset;
            m_CarryRotation = controller.rotation * m_GrabRotationOffset;
            Vector3 heading = Vector3.ProjectOnPlane(m_CarryRotation * Vector3.forward, Vector3.up);
            if (heading.sqrMagnitude >= 0.02f)
                m_Heading = heading.normalized;
        }

        private void Drop()
        {
            Vector3 position = m_Body.position;
            m_GrabHand = null;
            m_GrabController = null;
            if (m_Model != null)
                m_Model.localPosition = Vector3.zero;
            m_RidingFakie = false;
            ResetPump();
            if (TryResolveDropInPerch(m_CopingRails, position, RideMeter,
                out var rail, out var anchor))
            {
                SetDropInPerch(rail, anchor);
                return;
            }
            const float surfacePadding = 0.01f;
            float minimumY = IsOverBowlOpening(position) ? float.NegativeInfinity :
                m_FloorY + (0.09f + surfacePadding) * RideMeter;
            Vector3 probe = position + Vector3.up * (0.35f * RideMeter);
            if (TryGround(probe, 0.6f * RideMeter, out var surface))
                minimumY = Mathf.Max(minimumY, surface.point.y + WheelRadius /
                    Mathf.Max(0.4f, surface.normal.y) + surfacePadding * RideMeter);
            position.y = Mathf.Max(position.y, minimumY);

            m_Body.position = position;
            m_Body.isKinematic = false;
            m_Body.detectCollisions = true;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            m_Body.linearVelocity = Vector3.zero;
            m_Body.angularVelocity = Vector3.zero;
            m_RequestedPush = false;
            m_GrindCooldown = 0.3f;
        }

        private void StartSimulation()
        {
            m_SceneScale = App.Scene.SceneScaleTenths / 10f;
            m_SkateScene = CreatePhysicsScene();
            m_SkatePhysics = m_SkateScene.GetPhysicsScene();
            m_Simulation = new GameObject("Skater simulation");
            SceneManager.MoveGameObjectToScene(m_Simulation, m_SkateScene);
            m_WheelMaterial = new PhysicsMaterial("Skate wheel contact")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum
            };
            var head = ViewpointScript.Head;
            m_TimingHud = new HeadsetStatusHud(head, gameObject.layer, "Skater Frame Timing",
                new Vector3(0f, 0.25f, 0.95f));
            CarouselFrameTiming.AttachToSkaterHud(m_TimingHud.Label);
            m_TimingHud.Label.gameObject.SetActive(m_ShowTimingHud);
            CreateSkaterLocator(head);
            CreateRideReadout(head);
            TrTransform? startPose = App.Scene.SkaterStartPose;
            if (startPose.HasValue)
                startPose = App.Scene.Pose * startPose.Value;
            Vector3 forward = startPose.HasValue ? startPose.Value.rotation * Vector3.forward : head.forward;
            m_Heading = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            if (m_Heading == Vector3.zero)
                m_Heading = Vector3.forward;
            m_SpawnHeading = m_Heading;
            m_SpawnDropInAnchor = App.Scene.SkaterStartDropIn ? startPose?.translation : null;
            m_Spawn = startPose?.translation ?? (head.position + m_Heading * (2f * kMeter));
            m_FloorY = App.ActiveCanvas.transform.TransformPoint(
                0f, App.Scene.FloorHeightCanvasUnits, 0f).y;
            AddTrack(m_FloorY);
            ApplyRampPassthrough();
            PrepareSkaterOcclusion();
            // A placed start already gives the contact height. Probe close to it so stacked track
            // surfaces cannot change the selected start, and retain the original headset fallback.
            Vector3 groundProbe = m_Spawn;
            groundProbe.y = startPose.HasValue
                ? m_Spawn.y + 0.03f * RideMeter
                : Mathf.Max(head.position.y, m_FloorY) + 0.35f * RideMeter;
            float reach = startPose.HasValue ? 0.06f * RideMeter : groundProbe.y - m_FloorY + RideMeter;
            Physics.SyncTransforms();
            m_Spawn.y = (TryGround(groundProbe, reach, out var start)
                ? start.point.y : startPose?.translation.y ?? m_FloorY) + WheelRadius + 0.01f * RideMeter;

            var bodyObject = new GameObject("Skateboard physics");
            bodyObject.transform.SetParent(m_Simulation.transform);
            bodyObject.transform.position = m_Spawn;
            var contact = bodyObject.AddComponent<SphereCollider>();
            contact.radius = WheelRadius;
            contact.sharedMaterial = m_WheelMaterial;
            m_Body = bodyObject.AddComponent<Rigidbody>();
            m_Body.useGravity = false;
            m_Body.constraints = RigidbodyConstraints.FreezeRotation;
            m_Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            CreateRiderCollision(bodyObject.transform);
            CreateModel(bodyObject.transform);
            CreatePushDirectionArrow();
            CreateRideAudio(bodyObject);
            m_Model.rotation = Quaternion.LookRotation(m_Heading);
            TrySpawnDropIn();
        }

        private bool TrySpawnDropIn()
        {
            if (m_SpawnDropInAnchor is not Vector3 position ||
                !TryFindCopingNear(m_CopingRails, position, 0.12f * RideMeter, out var rail, out var anchor))
                return false;

            SetDropInPerch(rail, anchor);
            return true;
        }

        internal static Scene CreatePhysicsScene() =>
            SceneManager.CreateScene($"Skater physics {++s_PhysicsSceneId}",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));

        private void AddTrack(float floorY)
        {
            var cutout = App.Scene.BowlFloor;
            cutout.Refresh(immediate: true);
            if (cutout.Mesh is Mesh floorMesh && floorMesh.vertexCount > 0)
                AddBowlCollisionFloor(floorMesh, TrTransform.FromTransform(cutout.Transform));
            else
                AddFlatFloor(floorY);

            var colliders = new Dictionary<MeshFilter, MeshCollider>();
            foreach (var canvas in App.Scene.AllCanvases)
            {
                if (!canvas.gameObject.activeInHierarchy)
                    continue;
                foreach (var stroke in SketchMemoryScript.m_Instance.GetAllActiveStrokes(canvas))
                {
                    var source = stroke.m_BatchSubset?.m_ParentBatch?.gameObject ?? stroke.m_Object;
                    if (source == null || !source.activeInHierarchy)
                        continue;

                    var brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                    bool transition = TransitionBrush.IsTransition(brush);
                    bool modular = ModularCopingBrush.IsModular(brush);
                    bool standaloneCoping = TransitionBrush.IsStandalonePoolCoping(brush) ||
                        TransitionBrush.IsStandaloneSteelCoping(brush);
                    bool rideSurface = transition || SlabBrush.IsSlab(brush) || modular || standaloneCoping ||
                        ObstacleBrush.ShapeFor(brush) != ObstacleBrush.Shape.None;
                    RememberStrokeRenderers(source, stroke, rideSurface);
                    if (!rideSurface || !source.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                        continue;

                    if (!colliders.TryGetValue(filter, out var collider))
                    {
                        var proxy = new GameObject("Skate surface collision");
                        proxy.transform.SetParent(m_Simulation.transform);
                        proxy.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation);
                        proxy.transform.localScale = filter.transform.lossyScale;
                        collider = proxy.AddComponent<MeshCollider>();
                        collider.sharedMesh = filter.sharedMesh;
                        colliders.Add(filter, collider);
                        m_Track.Add(collider);
                    }
                    IncludeShadowTrackBounds(stroke.m_BatchSubset?.m_Bounds ?? filter.sharedMesh.bounds, filter.transform);
                    AddCopingRail(stroke, brush, canvas.transform, modular, collider);
                    if (source.TryGetComponent<SlabBrush>(out var slab))
                    {
                        m_SlabSupports.Add(collider, slab);
                        for (int edge = 0; edge < 4; ++edge)
                        {
                            var path = slab.CopingPath(edge, out bool steel);
                            if (path.Length > 1)
                                m_CopingRails.Add(new CopingRail(path)
                                {
                                    IsObstacle = true, HasDeck = true, Steel = steel, Surface = collider,
                                });
                        }
                    }
                    if (transition)
                    {
                        m_AirRamps.Add(collider);
                        if (TransitionBrush.OptionsFor(brush, stroke).Tile)
                            RegisterTileMesh(collider);
                    }
                }
            }
        }

        private void AddFlatFloor(float floorY)
        {
            var floorObject = new GameObject("Calibrated floor collision");
            floorObject.transform.SetParent(m_Simulation.transform);
            floorObject.transform.position = new Vector3(m_Spawn.x, floorY - 0.1f * kMeter, m_Spawn.z);
            float width = 2f * BowlFloorCutout.HalfExtentMeters;
            var floor = floorObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(width, 0.2f, width) * kMeter;
            m_Track.Add(floor);
        }

        private void AddBowlCollisionFloor(Mesh floorMesh, TrTransform pose)
        {
            var floorObject = new GameObject("Calibrated floor collision with bowl openings");
            floorObject.transform.SetParent(m_Simulation.transform, false);
            floorObject.transform.SetPositionAndRotation(pose.translation, pose.rotation);
            floorObject.transform.localScale = Vector3.one * pose.scale;
            // The editing view can regenerate its mesh independently of this physics session.
            m_BowlCollisionMesh = Instantiate(floorMesh);
            m_BowlCollisionFloor = floorObject.AddComponent<MeshCollider>();
            m_BowlCollisionFloor.sharedMesh = m_BowlCollisionMesh;
            m_Track.Add(m_BowlCollisionFloor);
        }

        private bool IsOverBowlOpening(Vector3 position)
        {
            if (m_BowlCollisionFloor == null)
                return false;
            var bounds = m_BowlCollisionFloor.bounds;
            var floorPoint = new Vector3(position.x, bounds.center.y, position.z);
            return bounds.Contains(floorPoint) &&
                !m_BowlCollisionFloor.Raycast(new Ray(floorPoint + Vector3.up * kMeter, Vector3.down), out _, 2f * kMeter);
        }

        private void IncludeShadowTrackBounds(Bounds localBounds, Transform meshTransform)
        {
            Vector3 min = localBounds.min;
            Vector3 max = localBounds.max;
            var localToWorld = meshTransform.localToWorldMatrix;
            Bounds worldBounds = m_ShadowTrackBounds ??
                new Bounds(localToWorld.MultiplyPoint3x4(localBounds.center), Vector3.zero);
            for (int i = 0; i < 8; ++i)
            {
                var corner = new Vector3((i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
                worldBounds.Encapsulate(localToWorld.MultiplyPoint3x4(corner));
            }
            m_ShadowTrackBounds = worldBounds;
        }

        private bool TryRideSurface(Collider surface, Ray ray, float reach, out RaycastHit hit) =>
            surface.Raycast(ray, out hit, reach) &&
            (!m_SlabSupports.TryGetValue(surface, out var slab) || slab.CanRideTriangle(hit.triangleIndex));

        private bool TryGround(Vector3 center, float reach, out RaycastHit ground)
        {
            ground = default;
            bool found = false;
            var ray = new Ray(center, Vector3.down);
            foreach (var surface in m_Track)
            {
                if (TryRideSurface(surface, ray, reach, out var hit) && hit.normal.y > 0.15f)
                {
                    ground = hit;
                    reach = hit.distance;
                    found = true;
                }
            }
            return found;
        }

        private void FixedUpdate()
        {
            if (m_Body == null || m_EditingAnimation)
                return;
            float dt = Time.fixedDeltaTime;
            m_AirCooldown = Mathf.Max(0f, m_AirCooldown - dt);
            m_FiftyFiftyRequest = Mathf.Max(0f, m_FiftyFiftyRequest - dt);
            bool wasSliding = m_Sliding;
            m_Sliding = false;
            m_SlideSpeed = 0f;
            m_RollingBankTarget = 0f;
            m_OllieLanding = Mathf.Max(0f, m_OllieLanding - dt);
            if (m_GrabHand.HasValue || m_DropInReady || m_DropInTime > 0f || m_DeckTransferTime > 0f ||
                m_StallTime > 0f || m_GrindRail != null)
                ClearNaturalAirRotation();
            if (m_GrabHand.HasValue || m_DropInReady || m_DropInTime > 0f || m_StallTime > 0f)
            {
                ResetOllie();
                m_UnsupportedLandingTime = 0f;
                ResetSlideTurn();
                m_PumpHeld = false;
                m_PumpCharge = 0f;
            }
            if (m_GrabHand.HasValue)
            {
                m_RequestedPush = false;
                return;
            }
            // Restore the physics transforms before the first step of this frame.
            // Unity does this automatically only for the default physics scene.
            if (m_InterpolationResetFrame != Time.frameCount)
            {
                m_SkatePhysics.ResetInterpolationPoses();
                m_InterpolationResetFrame = Time.frameCount;
            }
            if (m_SlamRoot != null)
            {
                AdvanceSlam(dt);
                return;
            }
            m_RimRecoveryCooldown = Mathf.Max(0f, m_RimRecoveryCooldown - dt);
            m_SlamRecovery = Mathf.Max(0f, m_SlamRecovery - dt);

            if (m_DropInReady)
            {
                if (m_RequestedPush)
                    StartDropIn();
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            if (m_DropInTime > 0f)
            {
                AdvanceDropIn(dt);
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            if (m_DeckTransferTime > 0f)
            {
                AdvanceDeckTransfer(dt);
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            m_GrindCooldown = Mathf.Max(0f, m_GrindCooldown - dt);
            if (m_StallTime > 0f)
            {
                AdvanceCopingStall(dt);
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            if (m_GrindRail != null)
            {
                if (!TryOllieFromGrind(dt))
                    AdvanceGrind(dt);
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }

            m_Body.AddForce(Physics.gravity * RideMeter, ForceMode.Acceleration);
            if (m_Body.position.y < m_Spawn.y - 20f * RideMeter)
            {
                ResetAir();
                ResetOllie();
                m_UnsupportedLandingTime = 0f;
                m_RideContactGrace = 0f;
                m_RideSupport = m_VertDropSurface = null;
                m_RideNormal = Vector3.up;
                OrientRiderCollision(Quaternion.LookRotation(m_Heading, Vector3.up));
                ClearNaturalAirRotation();
                m_Body.position = m_Spawn;
                m_Body.linearVelocity = Vector3.zero;
                m_PushTime = 0f;
                if (TrySpawnDropIn())
                    return;
            }

            Vector3 velocity = m_Body.linearVelocity;
            bool grounded = UpdateRideContact(dt, out var hit);
            UpdateNaturalAirRotation(grounded, hit.normal, velocity);
            if (RecoverRimHang(grounded, hit, velocity, dt) || CheckForSlam(grounded, hit, velocity, dt))
            {
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            UpdateLandingSound(grounded, hit.normal, velocity, dt);
            bool onRamp = grounded && m_AirRamps.Contains(hit.collider);
            bool onDeck = onRamp && IsDeckContact(hit.normal, hit.textureCoord2.x);
            bool onTransition = onRamp && !onDeck;
            bool activeInput = Time.frameCount - m_InputFrame <= 1;
            bool canPush = grounded && !onTransition && hit.normal.y >= 0.74f;
            if (!canPush)
                m_PushTime = 0f;
            if (grounded && m_VertDropSurface == null && m_PushTime <= 0f)
            {
                m_RidingFakie = RidingFakie(velocity, m_Heading, RideMeter, m_RidingFakie);
                float standstillSpeed = 0.05f * RideMeter;
                if (!onTransition && Vector3.ProjectOnPlane(velocity, hit.normal).sqrMagnitude <= standstillSpeed * standstillSpeed)
                    m_RidingFakie = false;
            }
            Vector3 bodyForward = RideFacing(m_RideNormal);
            if (bodyForward != Vector3.zero)
                OrientRiderCollision(Quaternion.LookRotation(bodyForward, m_RideNormal));
            if (UpdateOllie(grounded, onTransition, hit, velocity, activeInput, dt))
            {
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            if (grounded && activeInput && m_AirTime <= 0f && m_KickTurnTime <= 0f &&
                ApplyPowerslide(hit.normal, velocity, wasSliding, dt))
            {
                m_LastTileSurface = null;
                m_RollingSpeed = 0f;
                m_PumpHeld = false;
                m_PumpCharge = m_RampApproachTime = m_KickTurnReady = 0f;
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            ResetSlideTurn();
            UpdatePump(onTransition, hit.normal, velocity, activeInput, dt);
            if (m_AirTime <= 0f && m_KickTurnTime <= 0f)
                UpdateTileRoll(grounded, hit, velocity, dt);
            if ((grounded && TryRideOnObstacle(hit, velocity, dt)) ||
                UpdateDeckCoping(onDeck, hit.collider, velocity, dt) || UpdateRampTricks(grounded, hit, velocity, dt) ||
                (grounded && TryTurnDownhill(hit, velocity, dt)))
            {
                // The kinematic handoff starts on the same step as the ride releases the board.
                if (UsesRockKeys && m_StallTime > 0f)
                    AdvanceCopingStall(dt);
                m_RollingSpeed = 0f;
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            m_RollingSpeed = grounded ? Vector3.ProjectOnPlane(velocity, hit.normal).magnitude : 0f;
            if (grounded)
            {
                bool canAimPush = canPush && m_VertDropSurface == null &&
                    m_PushTime <= 0f && m_RollingSpeed < kPushSteerAtRest * RideMeter;

                float turnRate = Mathf.Lerp(160f, 85f, velocity.magnitude / (7f * RideMeter));
                if (activeInput && m_SteeringStrength > 0f && m_VertDropSurface == null && !PushStepping)
                {
                    Vector3 travelHeading = m_RidingFakie ? -m_Heading : m_Heading;
                    float angle = SteeringAngle(travelHeading);
                    m_RollingBankTarget = RollingBoardBank(RollingTurnDemand(angle, m_SteeringStrength),
                        m_RollingSpeed / RideMeter, m_RidingFakie);
                    if (canAimPush)
                        m_Heading = PushHeadingAtRest(m_Heading, m_DesiredTravel, m_RidingFakie);
                    else
                    {
                        float turn = Mathf.Clamp(angle,
                            -turnRate * dt, turnRate * dt) * m_SteeringStrength;
                        m_Heading = Quaternion.AngleAxis(turn, Vector3.up) * m_Heading;
                    }
                }
                Vector3 forward = RideFacing(hit.normal);
                Vector3 tangent = Vector3.ProjectOnPlane(velocity, hit.normal);
                Vector3 steered = canPush && m_PushTime <= 0f &&
                    tangent.magnitude < kPushSteerAtRest * RideMeter && activeInput && m_SteeringStrength > 0f
                    ? (m_RidingFakie ? -forward : forward) * tangent.magnitude
                    : RedirectRollingVelocity(tangent, forward, dt * SidewaysSteeringGrip(hit.normal, tangent, forward));
                m_Body.AddForce(steered - tangent, ForceMode.VelocityChange);
                m_Body.AddForce(-tangent * 0.065f, ForceMode.Acceleration);
                if (canPush)
                    AdvancePush(activeInput, forward, steered, hit, dt);
            }
            m_RequestedPush = false;

            // Open Brush leaves the main physics scene in script mode for Quest rendering performance.
            m_SkatePhysics.Simulate(dt);
        }

        internal static Vector3 RedirectRollingVelocity(Vector3 velocity, Vector3 forward, float dt)
        {
            if (velocity.sqrMagnitude < 0.00001f || forward == Vector3.zero)
                return velocity;
            // Steer the existing speed around a turn without deleting the lateral component.
            Vector3 target = Vector3.Dot(velocity, forward) >= 0f ? forward : -forward;
            return Vector3.RotateTowards(velocity.normalized, target, 8f * dt, 0f) * velocity.magnitude;
        }

        internal static bool RidingFakie(Vector3 velocity, Vector3 heading, float meter, bool previous)
        {
            float forwardSpeed = Vector3.Dot(velocity, heading) / meter;
            return Mathf.Abs(forwardSpeed) >= 0.35f ? forwardSpeed < 0f : previous;
        }

        private void InterpolateSkaterForRender()
        {
            if (m_InterpolationResetFrame >= 0 && !m_GrabHand.HasValue &&
                m_Body.interpolation != RigidbodyInterpolation.None)
                m_SkatePhysics.InterpolateBodies();
        }

        private float RenderElapsed(float elapsed) => Mathf.Max(0f, elapsed - m_RenderPoseDelay);

        private void LateUpdate()
        {
            if (m_Model == null)
                return;
            if (m_EditingAnimation)
            {
                UpdateAnimationEditorPreview();
                return;
            }
            if (m_Body == null)
                return;

            InterpolateSkaterForRender();
            if (m_SlamRoot != null)
            {
                UpdateSlamPose();
                UpdateRideReadout();
                UpdateRideAudio();
                return;
            }
            // Rigidbody interpolation renders between the previous and current fixed states.
            // Sample the procedural pose at the same time without changing the trick timers.
            float sinceStep = (float)(Time.timeAsDouble - Time.fixedTimeAsDouble);
            m_RenderPoseDelay = m_GrabHand.HasValue ? 0f : Mathf.Clamp(Time.fixedDeltaTime - sinceStep, 0f, Time.fixedDeltaTime);
            try
            {
                UpdateRideVisuals();
            }
            finally
            {
                m_RenderPoseDelay = 0f;
            }
        }

        private void UpdateRideVisuals()
        {
            Vector3 up = m_RideNormal;
            if (m_ShadowTrackBounds.HasValue && ViewpointScript.m_Instance != null)
                UrpPostProcessingController.Instance?.FitSkaterShadowRange(
                    m_ShadowTrackBounds.Value, ViewpointScript.Head.position);
            Vector3 forward = RideFacing(up);
            m_SlidePose = Mathf.MoveTowards(m_SlidePose, m_SlideSpeed > 0.08f ? 1f : 0f, 7f * Time.deltaTime);
            m_RollingBank = UpdateRollingBoardBank(m_RollingBank, m_RollingBankTarget, Time.deltaTime);
            float truckBank = 0f;
            if (m_GrabHand.HasValue)
            {
                Carry(m_GrabController);
                var held = TrTransform.TR(m_Body.position, m_CarryRotation);
                if (TryResolveDropInPerch(m_CopingRails, held.translation, RideMeter, out _, out var anchor))
                    held = DropInPerchPose(anchor, RideMeter);
                m_Model.SetPositionAndRotation(held.translation, held.rotation);
            }
            else if (m_AirTime > 0f)
                m_Model.rotation = AirBoardRotation();
            else if (m_OllieTime > 0f)
                m_Model.rotation = OllieRotation(up);
            else if (m_KickTurnTime > 0f)
                m_Model.rotation = KickTurnRotation();
            else if (m_StallTime > 0f)
                m_Model.rotation = StallRotation();
            else if (m_GrindRail != null && m_Heading != Vector3.zero)
                m_Model.rotation = GrindRotation();
            else if (m_DropInReady)
                m_Model.rotation = DropInPerchRotation();
            else if (m_DropInTime > 0f)
                m_Model.rotation = DropInRotation(RenderElapsed(m_DropInTime));
            else if (m_DeckTransferTime > 0f)
                m_Model.rotation = DeckTransferRotation();
            else if (m_NaturalAirRotation is Quaternion heldRotation)
                m_Model.rotation = heldRotation;
            else if (forward != Vector3.zero)
            {
                float bank = m_RollingBank * (1f - m_SlidePose);
                float swivel = -0.25f * BoardLocalLean(bank, m_RidingFakie);
                m_Model.rotation = Quaternion.Slerp(m_Model.rotation,
                    Quaternion.AngleAxis(SlideYaw + swivel, up) *
                    Quaternion.LookRotation(forward, up) * Quaternion.AngleAxis(bank, Vector3.forward),
                    1f - Mathf.Exp(-(PushStepping ? 36f : 18f) * Time.deltaTime));
                if (m_RideSupport != null)
                {
                    Vector3 surfaceUp = Vector3.ProjectOnPlane(up, m_Model.forward);
                    truckBank = Vector3.SignedAngle(surfaceUp, m_Model.up, m_Model.forward);
                }
            }
            float pushProgress = m_PushTime > 0f
                ? PushPhase(RenderElapsed(PushCycleSeconds - m_PushTime), m_PushContactSeconds) : 0f;
            bool pushing = m_PushTime > 0f;
            m_FakiePose = Mathf.MoveTowards(m_FakiePose, (pushing ? m_PushSwitch : m_RidingFakie) ? 1f : 0f,
                (pushing ? 12f : 5f) * Time.deltaTime);
            m_Lean = Vector2.Lerp(m_Lean, m_LeanTarget, 1f - Mathf.Exp(-10f * Time.deltaTime));
            m_PumpPose = Mathf.MoveTowards(m_PumpPose, m_PumpHeld ? 1f : 0f,
                (m_PumpHeld ? 6f : 9f) * Time.deltaTime);
            m_RiderDeckBank = truckBank;
            PoseRider(pushProgress);
            UpdateSkateboardTrucks(truckBank);
            UpdateSkeletonOverlay();
            UpdateSkaterXRay();
            UpdateSkaterLocator();
            UpdatePushDirectionArrow();
            UpdateRideReadout();
            UpdateRideAudio();
        }

        private void CreateModel(Transform parent) => BuildSkaterModel(parent, placementPreview: false);

        private void BuildSkaterModel(Transform parent, bool placementPreview)
        {
            m_Model = new GameObject("Skater and board").transform;
            m_Model.SetParent(parent, false);
            m_Model.localScale = Vector3.one * RideMeter;
            Color grip = new(0.12f, 0.15f, 0.2f);
            Color pants = new(0.17f, 0.22f, 0.28f);
            Color shirt = new(0.10f, 0.14f, 0.24f);
            Color skin = new(0.89f, 0.64f, 0.46f);
            CreateSkateboard(grip);
            int boardParts = m_Model.childCount;
            m_Pelvis = Shape("Pelvis", PrimitiveType.Sphere, Vector3.zero,
                new Vector3(0.26f, 0.24f, 0.38f), pants);
            m_Chest = new GameObject("Upper body").transform;
            m_Chest.SetParent(m_Model, false);
            UpperBodyShape("Hoodie", PrimitiveType.Capsule, Vector3.up * 0.23f,
                new Vector3(0.29f, 0.25f, 0.42f), shirt);
            UpperBodyShape("Hoodie pocket", PrimitiveType.Sphere, new Vector3(0.118f, 0.14f, 0f),
                new Vector3(0.08f, 0.15f, 0.22f), new Color(0.14f, 0.19f, 0.30f));
            UpperBodyShape("Hood", PrimitiveType.Sphere, new Vector3(0, 0.64f, 0.04f),
                new Vector3(0.27f, 0.31f, 0.28f), shirt);
            UpperBodyShape("Face", PrimitiveType.Sphere, new Vector3(0, 0.62f, 0.14f),
                new Vector3(0.17f, 0.22f, 0.14f), skin);
            UpperBodyShape("Hair under hood", PrimitiveType.Sphere, new Vector3(0, 0.70f, 0.15f),
                new Vector3(0.17f, 0.075f, 0.12f), grip);
            m_FrontArm = CreateArm("Front", shirt, skin);
            m_BackArm = CreateArm("Back", shirt, skin);

            var shoeSize = new Vector3(0.16f, 0.055f, 0.11f);
            m_FrontShoe = Shape("Front shoe", PrimitiveType.Cube, kFrontFoot, shoeSize, grip);
            var frontSole = Shape("Front sole", PrimitiveType.Cube, Vector3.zero, Vector3.one, Color.white);
            frontSole.SetParent(m_FrontShoe, false);
            frontSole.localPosition = Vector3.down * 0.38f;
            frontSole.localScale = new Vector3(1.06f, 0.25f, 1.08f);
            m_PushShoe = Shape("Push shoe", PrimitiveType.Cube, Vector3.zero, shoeSize, grip);
            var sole = Shape("Push sole", PrimitiveType.Cube, Vector3.zero, Vector3.one, Color.white);
            sole.SetParent(m_PushShoe, false);
            sole.localPosition = Vector3.down * 0.38f;
            sole.localScale = new Vector3(1.06f, 0.25f, 1.08f);
            m_FrontLeg = Shape("Front thigh", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_FrontShin = Shape("Front shin", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_PushLeg = Shape("Push thigh", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_PushShin = Shape("Push shin", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_AvatarBoardParts = boardParts;
            m_AvatarFallbackEnd = m_Model.childCount;
            CreateSkaterAvatar(showSkeleton: !placementPreview);
            if (!placementPreview && !IsAnimationTool)
                CreateSkaterXRay();
            PoseRider(0f);
        }

        private void UpperBodyShape(string label, PrimitiveType primitive, Vector3 position, Vector3 scale, Color color)
        {
            Shape(label, primitive, position, scale, color).SetParent(m_Chest, false);
        }

        private (Transform, Transform, Transform) CreateArm(string side, Color sleeve, Color skin) =>
            (Shape(side + " upper arm", PrimitiveType.Capsule, Vector3.zero, Vector3.one, sleeve),
                Shape(side + " forearm", PrimitiveType.Capsule, Vector3.zero, Vector3.one, sleeve),
                Shape(side + " hand", PrimitiveType.Sphere, Vector3.zero, new Vector3(0.075f, 0.13f, 0.055f), skin));

        internal static Quaternion RiderBankCounterRoll(float deckBank) =>
            Quaternion.AngleAxis(-0.82f * Mathf.Clamp(deckBank, -35f, 35f), Vector3.forward);

        private void PoseRider(float pushProgress)
        {
            float airTuck = AirTuck();
            float tuck = Mathf.Max(airTuck, OllieTuck());
            float extension = PosingAir ? tuck * Mathf.Lerp(0.52f, 1.15f, AirPoseIntensityValue) : 0f;
            float charge = OlliePoseCharge;
            float chargeCrouch = charge > 0f ? Mathf.Lerp(0.20f, 0.82f, charge / kOllieMaxCharge) : 0f;
            bool posingStall = m_EditingAnimation ? PreviewingCopingStall : m_StallTime > 0f;
            float pump = m_EditingAnimation ? chargeCrouch :
                m_DropInReady ? 0.55f : m_GrindRail != null ? 0.55f * RollOnGrindBlend :
                Mathf.Max(Mathf.Max(m_PumpPose, m_SlidePose * 0.62f), chargeCrouch);
            bool rockPreview = m_EditingAnimation && m_SelectedAnimation == SkaterAnimation.RockToFakie;
            bool rockHandoff = rockPreview || (!m_EditingAnimation && posingStall && UsesRockKeys);
            float rockStart = rockHandoff ? m_RockToFakiePoseClip.Start : 0f;
            Vector2 rockBlend = rockHandoff ? m_RockToFakiePoseClip.RockBlendTiming : Vector2.zero;
            float rockElapsed = rockPreview ? m_AnimationEditorClock - rockStart + rockBlend.x : RenderElapsed(m_StallTime);
            float rockDuration = rockHandoff ? m_RockToFakiePoseClip.Duration - rockStart : 0f;
            if (posingStall)
                pump = Mathf.Lerp(pump, 0.55f, rockHandoff ? RockKeyWeight(rockElapsed, rockDuration, rockBlend)
                    : m_EditingAnimation ? PreviewContextKeyWeight : 1f);
            pump *= 1f - tuck;
            float stride = Mathf.Sin(Mathf.PI * pushProgress) * (1f - tuck);
            float baseCrouch = 1f - Mathf.Max(tuck, pump);
            float gazeFakie = m_EditingAnimation ? 0f : m_FakiePose;
            bool switchPush = pushProgress > 0f && m_PushSwitch;
            bool poseFakie = !m_EditingAnimation && (pushProgress > 0f ? switchPush : m_RidingFakie);
            var stallMove = m_EditingAnimation ? PreviewCopingMove : m_StallMove;
            if (posingStall && stallMove != CopingMove.AxleStall)
            {
                float phase = m_EditingAnimation ? m_AnimationEditorTime : StallProgress;
                float turn = rockHandoff ? RockExitWeight(rockElapsed, rockDuration, rockBlend)
                    : stallMove == CopingMove.RockToFakie && m_EditingAnimation ? 0f
                    : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.63f, 1f, phase));
                gazeFakie = stallMove == CopingMove.TailStall ? 1f - turn : turn;
                poseFakie = gazeFakie >= 0.5f;
            }

            float stance = Mathf.Lerp(1f, -1f, gazeFakie);
            Vector3 travel = poseFakie ? Vector3.back : Vector3.forward;
            m_PosePushProgress = pushProgress;
            m_PoseSwitchPush = switchPush;
            m_IdlePoseAvailable = m_RideSupport != null && !m_GrabHand.HasValue && m_OllieTime <= 0f &&
                m_AirTime <= 0f && m_GrindRail == null && m_KickTurnTime <= 0f && m_StallTime <= 0f &&
                !m_DropInReady && m_DropInTime <= 0f && m_DeckTransferTime <= 0f && m_SlidePose < 0.10f;
            bool idleMotion = m_EditingAnimation ? m_SelectedAnimation == SkaterAnimation.Idle
                : m_IdlePoseAvailable && pushProgress <= 0f && charge <= 0f && m_OllieLanding <= 0f;
            Vector2 lean = m_EditingAnimation ? Vector2.zero : m_Lean * 0.40f;
            float weightDirection = rockHandoff ? stance : travel.z;
            float leanAcrossDeck = lean.x * weightDirection;
            float alignment = PushFootAlignment(pushProgress);
            float upright = (1f - Mathf.Max(Mathf.Max(tuck, pump), stride)) * (1f - OllieLandingWeight());
            m_Pelvis.localPosition = new Vector3(0.07f + 0.13f * leanAcrossDeck,
                0.77f - kDeckVisualHeightShift - 0.052f * baseCrouch - 0.075f * stride + 0.045f * upright,
                -0.055f * stance + 0.09f * lean.y);
            m_Pelvis.localPosition -= Vector3.forward * (0.064f * upright * weightDirection);
            float rolling = m_EditingAnimation ? 0f : m_RollingSpeed / RideMeter;
            float rollingMotion = Mathf.InverseLerp(0.18f, 1.15f, rolling);
            float idleRide = upright * (idleMotion ? Mathf.Lerp(0.48f, 1f, rollingMotion) : rollingMotion) * (1f - alignment);
            float rideCycle = idleMotion ? IdlePhase * 2f * Mathf.PI : Time.time * 3.3f;
            float sway = Mathf.Sin(rideCycle) * idleRide;
            m_Pelvis.localPosition += new Vector3(0.008f * sway,
                0.012f * Mathf.Cos(rideCycle * 1.18f) * idleRide, 0.006f * sway);
            float weightForward = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.23f, kPlantStart, pushProgress));
            m_Pelvis.localPosition += (travel * (0.18f * weightForward) - Vector3.right * 0.10f) * alignment;
            m_Pelvis.localPosition += new Vector3(-0.10f, -0.36f, -0.04f) * tuck +
                new Vector3(-0.04f, -0.055f, 0.16f) * extension +
                new Vector3(0.045f, -0.29f, 0.02f) * pump +
                travel * (0.055f * OllieLevelOut()) - Vector3.up * (0.09f * OllieLandingWeight());
            m_Pelvis.localRotation = Quaternion.Euler(8f * lean.y,
                -8f * stance - 42f * travel.z * alignment + 1.5f * sway, -14f * leanAcrossDeck);
            m_Chest.localPosition = m_Pelvis.localPosition + Vector3.up * 0.08f;
            m_Chest.localRotation = Quaternion.Euler(22f * lean.y + 14f * tuck + 13f * extension + 14f * pump,
                -19f * stance + AirPoseSpin * (34f * airTuck + 17f * extension),
                -5f * baseCrouch - 24f * leanAcrossDeck - 16f * tuck - 24f * extension);
            m_Chest.localRotation = Quaternion.AngleAxis(-49f * travel.z * alignment, Vector3.up) *
                m_Chest.localRotation * Quaternion.AngleAxis(-11f * alignment, Vector3.forward);
            if (!m_EditingAnimation && m_GrindRail != null && m_GrindMove == CopingMove.SlashGrind)
            {
                Vector3 inward = m_Model.InverseTransformDirection(m_GrindRail.Inward(m_GrindDistance));
                Vector3 shift = Vector3.ProjectOnPlane(inward, Vector3.up).normalized;
                Vector3 leanAxis = Vector3.Cross(Vector3.up, shift);
                float straight = (1f - Mathf.Max(0f, m_SlashControl.y)) * RollOnGrindBlend;
                float smith = SmithAmount(m_SlashControl);
                Vector3 weight = (shift * 0.11f - Vector3.up * 0.035f) * straight - Vector3.forward * (0.085f * smith);
                m_Pelvis.localPosition += weight;
                m_Chest.localPosition += weight;
                m_Pelvis.localRotation = Quaternion.AngleAxis(9f * straight, leanAxis) * m_Pelvis.localRotation;
                m_Chest.localRotation = Quaternion.AngleAxis(17f * straight, leanAxis) * m_Chest.localRotation;
            }

            var bodyRoll = RiderBankCounterRoll(m_EditingAnimation ? 0f : m_RiderDeckBank);
            m_Pelvis.SetLocalPositionAndRotation(bodyRoll * m_Pelvis.localPosition, bodyRoll * m_Pelvis.localRotation);
            m_Chest.SetLocalPositionAndRotation(bodyRoll * m_Chest.localPosition, bodyRoll * m_Chest.localRotation);

            var pelvisEdit = AnimationOffset(SkaterPoseTarget.Pelvis);
            var torsoEdit = AnimationOffset(SkaterPoseTarget.Torso);
            Vector3 chestOffset = m_Chest.localPosition - m_Pelvis.localPosition;
            m_Pelvis.localPosition += pelvisEdit.Position;
            m_Pelvis.localRotation = pelvisEdit.Rotation * m_Pelvis.localRotation;
            m_Chest.localPosition = m_Pelvis.localPosition + pelvisEdit.Rotation * chestOffset + torsoEdit.Position;
            m_Chest.localRotation = torsoEdit.Rotation * pelvisEdit.Rotation * m_Chest.localRotation;
            var boardEdit = AnimationOffset(SkaterPoseTarget.Board);
            m_BoardVisuals.SetLocalPositionAndRotation(boardEdit.Position, boardEdit.Rotation);

            Vector3 frontHip = m_Pelvis.localPosition + m_Pelvis.localRotation * new Vector3(-0.03f, -0.04f, 0.13f);
            Vector3 pushHip = m_Pelvis.localPosition + m_Pelvis.localRotation * new Vector3(0.06f, -0.04f, -0.13f);
            Vector3? contact = null;
            if (!m_EditingAnimation && m_PushTime > 0f && pushProgress >= kPlantStart)
                contact = pushProgress < kPlantEnd ? m_Model.InverseTransformPoint(m_PushGroundShoe) : m_PushReleaseInBoard;
            float heelLift = PushHeelLift(pushProgress);
            var pushFoot = PushFootPosition(pushProgress, switchPush, contact) +
                Vector3.up * (0.07f * Mathf.Sin(heelLift * Mathf.Deg2Rad));
            m_FrontShoe.localPosition = switchPush ? pushFoot : kFrontFoot;
            m_PushShoe.localPosition = switchPush ? kBackFoot : pushFoot;
            m_PushShoe.localPosition -= Vector3.forward * (0.15f * extension);
            float shoeRoll = OllieFrontFootRoll();
            if (PosingOllie)
            {
                bool noseIsFront = OlliePoseDirection > 0f;
                m_FrontShoe.localPosition += OlliePoseStrength * OllieFootOffset(OllieProgress, noseIsFront, OlliePoseDirection);
                m_PushShoe.localPosition += OlliePoseStrength * OllieFootOffset(OllieProgress, !noseIsFront, OlliePoseDirection);
            }
            const float footYaw = -28f;
            float frontAlignment = alignment * (switchPush ? 1f : 0.75f);
            float backAlignment = switchPush ? 0f : alignment;
            var toeTilt = Quaternion.AngleAxis(heelLift, Vector3.Cross(Vector3.up, travel));
            m_FrontShoe.localRotation = (switchPush ? toeTilt : Quaternion.identity) *
                Quaternion.Euler(0f, Mathf.LerpAngle(footYaw, 90f * travel.z, frontAlignment), 0f);
            m_PushShoe.localRotation = (switchPush ? Quaternion.identity : toeTilt) *
                Quaternion.Euler(0f, Mathf.LerpAngle(footYaw, 90f * travel.z, backAlignment), 0f);
            Vector3 kneeDirection = Vector3.Lerp(Vector3.right, travel, alignment * 0.9f);
            Vector3 leadingKnee = kneeDirection;
            if (shoeRoll != 0f)
            {
                Transform shoe = OlliePoseDirection > 0f ? m_FrontShoe : m_PushShoe;
                shoe.localRotation *= Quaternion.AngleAxis(shoeRoll, Vector3.right);
                leadingKnee = (kneeDirection + Vector3.up * (Mathf.Abs(shoeRoll) / 62f)).normalized;
            }
            PoseLeg(m_FrontLeg, m_FrontShin, frontHip, m_FrontShoe.localPosition,
                OlliePoseDirection > 0f ? leadingKnee : kneeDirection);
            PoseLeg(m_PushLeg, m_PushShin, pushHip, m_PushShoe.localPosition,
                OlliePoseDirection < 0f ? leadingKnee : kneeDirection, airTuck * (0.64f + 0.34f * extension));

            float swing = alignment * Mathf.Lerp(-0.13f, 0.14f, Mathf.InverseLerp(0.30f, 0.71f, pushProgress));
            Vector3 armSwing = travel * (switchPush ? -swing : swing);
            Vector3 counterbalance = Vector3.left * (0.13f * leanAcrossDeck * upright);
            armSwing += Vector3.forward * (0.027f * sway * weightDirection) + Vector3.up * (0.012f * sway);
            PoseArm(m_FrontArm, 1f, stride, tuck, extension, armSwing + counterbalance);
            PoseArm(m_BackArm, -1f, stride, tuck, extension, -armSwing + counterbalance);
            PosePunkAvatar(frontAlignment, backAlignment, travel, gazeFakie, heelLift, switchPush, bodyRoll,
                pelvisEdit.Position, torsoEdit);
        }

        private void PoseArm((Transform Upper, Transform Forearm, Transform Hand) arm, float side,
            float stride, float tuck, float extension, Vector3 swing)
        {
            Vector3 shoulder = m_Chest.localPosition + m_Chest.localRotation * new Vector3(0f, 0.38f, side * 0.17f);
            float balance = m_EditingAnimation ? 0f :
                Mathf.Max(stride, Mathf.Max(Mathf.Abs(m_Lean.x) * 0.32f, m_SlidePose * 0.75f));
            Vector3 elbow = shoulder + new Vector3(-0.035f, -0.23f, side * (0.046f + 0.10f * balance));
            Vector3 wrist = elbow + new Vector3(0.073f + 0.055f * balance, -0.20f + 0.07f * stride,
                side * (0.038f + 0.13f * balance));
            elbow += swing * 0.45f;
            wrist += swing;
            float ollieBalance = OllieArmLift();
            float lead = side * OlliePoseDirection;
            elbow += new Vector3(-0.12f, 0.27f + lead * 0.10f, side * 0.21f) * ollieBalance;
            wrist += new Vector3(-0.23f, 0.49f + lead * 0.17f, side * 0.34f) * ollieBalance;
            float landing = OllieLandingWeight();
            elbow += new Vector3(0.055f, 0.035f, side * 0.08f) * landing;
            wrist += new Vector3(0.19f, 0.10f, side * 0.11f) * landing;
            bool leadingHand = side > 0f;
            float grab = AirGrabWeight();
            if (leadingHand)
            {
                Vector3 grip = AirGrabTarget(AirPoseSpin);
                wrist = Vector3.Lerp(wrist, grip, grab);
                elbow = Vector3.Lerp(elbow, (shoulder + wrist) * 0.5f + new Vector3(grip.x, 0.025f, 0.13f), grab);
            }
            else
            {
                wrist += new Vector3(0.14f, 0.25f, -0.16f) * tuck;
                elbow += new Vector3(0.07f, 0.12f, -0.09f) * tuck;
                wrist += new Vector3(0.23f, -0.14f, -0.22f) * extension;
                elbow += new Vector3(0.09f, -0.04f, -0.10f) * extension;
            }
            Segment(arm.Upper, shoulder, elbow, 0.12f);
            Segment(arm.Forearm, elbow, wrist, 0.095f);
            arm.Hand.localRotation = Quaternion.FromToRotation(Vector3.up, wrist - elbow) *
                Quaternion.AngleAxis(leadingHand ? 40f * m_AirSpinSign * grab : 14f * tuck, Vector3.right);
            arm.Hand.localPosition = wrist + (wrist - elbow).normalized * (leadingHand ? 0.045f * (1f - grab) : 0.045f);
        }

        private Transform Shape(string label, PrimitiveType primitive, Vector3 position, Vector3 size, Color color)
        {
            var part = GameObject.CreatePrimitive(primitive);
            part.name = label;
            part.transform.SetParent(m_Model, false);
            part.transform.localPosition = position;
            part.transform.localScale = size;
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = Resources.Load<Material>("SkaterSurface");
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", color);
            renderer.SetPropertyBlock(properties);
            return part.transform;
        }

        private static void PoseLeg(Transform thigh, Transform shin, Vector3 hip, Vector3 foot,
            Vector3 kneeDirection, float straighten = 0f)
        {
            Vector3 axis = foot - hip;
            Vector3 bend = Vector3.ProjectOnPlane(kneeDirection, axis).normalized;
            float kneeOffset = Mathf.Sqrt(Mathf.Max(0f, 0.40f * 0.40f - axis.sqrMagnitude * 0.25f)) *
                Mathf.Lerp(1f, 0.23f, straighten);
            Vector3 knee = (hip + foot) * 0.5f + bend * kneeOffset;
            Segment(thigh, hip, knee, 0.145f);
            Segment(shin, knee, foot, 0.12f);
        }

        private static void Segment(Transform part, Vector3 start, Vector3 end, float width)
        {
            Vector3 axis = end - start;
            part.localPosition = (start + end) * 0.5f;
            part.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
            part.localScale = new Vector3(width, axis.magnitude * 0.5f, width);
        }
    }
}
