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
        private const float kPushDuration = 0.32f;

        private readonly List<Collider> m_Track = new();
        private float m_SceneScale = 1f;
        private float RideMeter => kMeter * m_SceneScale;
        private float WheelRadius => 0.09f * RideMeter;
        private XRNode? m_GrabHand;
        private Vector3 m_GrabOffset;
        private Vector3 m_GrabHeading;
        private bool m_LeftGripHeld;
        private bool m_RightGripHeld;
        private float m_FloorY;
        private static int s_PhysicsSceneId;
        private Scene m_SkateScene;
        private PhysicsScene m_SkatePhysics;
        private GameObject m_Simulation;
        private Rigidbody m_Body;
        private Transform m_Model;
        private Transform m_FrontLeg;
        private Transform m_FrontShin;
        private Transform m_PushLeg;
        private Transform m_PushShin;
        private Transform m_PushShoe;
        private Transform m_Pelvis;
        private Transform m_Chest;
        private (Transform Upper, Transform Forearm, Transform Hand) m_FrontArm;
        private (Transform Upper, Transform Forearm, Transform Hand) m_BackArm;
        private PhysicsMaterial m_WheelMaterial;
        private Vector3 m_Spawn;
        private Vector3 m_Heading;
        private float m_Steering;
        private Vector2 m_Lean;
        private Vector2 m_LeanTarget;
        private float m_PushTime;
        private bool m_RequestedPush;
        private bool m_LeftPushHeld;
        private bool m_RightPushHeld;
        private bool m_ExitHeld;
        private int m_InputFrame = -2;

        public override bool CanAdjustSize() => false;
        public override bool LockPointerToSketchSurface() => false;
        public override bool HidePanels() => true;
        public override bool BlockPinCushion() => true;
        public override bool AllowDefaultToolToggle() => false;
        public override bool AllowWorldTransformation() => false;

        public override void EnableTool(bool enable)
        {
            base.EnableTool(enable);
            if (!enable)
                return;

            ReadButtons(out m_LeftPushHeld, out m_RightPushHeld, out m_ExitHeld);
            StartCoroutine(SpawnAfterSplineCommit());
            OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                InputManager.ControllerName.Brush, "Skater\nDrawing stick steers, other stick leans\nA or X pushes. Grip to pick up.\nY exits",
                alsoConsole: false);
        }

        private IEnumerator SpawnAfterSplineCommit()
        {
            // A spline committed by the tool switch uploads its batch mesh in LateUpdate.
            yield return null;
            StartSimulation();
        }

        private void OnDisable()
        {
            ReleaseRideEffects();
            if (m_SkateScene.IsValid() && m_SkateScene.isLoaded)
            {
                if (m_Simulation != null)
                    m_Simulation.SetActive(false);
                SceneManager.UnloadSceneAsync(m_SkateScene);
            }
            if (m_WheelMaterial != null)
                Destroy(m_WheelMaterial);
            m_Simulation = null;
            m_SkateScene = default;
            m_SkatePhysics = default;
            m_Body = null;
            m_Track.Clear();
            m_PushTime = 0f;
            m_RequestedPush = false;
            m_InputFrame = -2;
            m_Lean = m_LeanTarget = Vector2.zero;
            m_Steering = 0f;
            m_GrabHand = null;
            m_LeftGripHeld = m_RightGripHeld = false;
        }

        public override void UpdateTool()
        {
            base.UpdateTool();
            ReadButtons(out bool leftPush, out bool rightPush, out bool exit);
            bool push = (leftPush && !m_LeftPushHeld) || (rightPush && !m_RightPushHeld);
            bool exitPressed = exit && !m_ExitHeld;
            m_LeftPushHeld = leftPush;
            m_RightPushHeld = rightPush;
            m_ExitHeld = exit;
            if (exitPressed)
            {
                SketchControlsScript.m_Instance.RequestPanelsVisibility(true);
                m_RequestExit = true;
                return;
            }

            m_InputFrame = Time.frameCount;
            UpdateGrab();
            bool wandOnRight = InputManager.m_Instance.WandOnRight;
            m_Steering = StickAxis(ReadStick(wandOnRight ? XRNode.LeftHand : XRNode.RightHand, InputManager.Brush).x);
            Vector2 lean = ReadStick(wandOnRight ? XRNode.RightHand : XRNode.LeftHand, InputManager.Wand);
            m_LeanTarget = new Vector2(StickAxis(lean.x), StickAxis(lean.y));
            m_RequestedPush |= push;
        }

        private static ControllerInfo LeftController =>
            InputManager.m_Instance.WandOnRight ? InputManager.Brush : InputManager.Wand;

        private static ControllerInfo RightController =>
            InputManager.m_Instance.WandOnRight ? InputManager.Wand : InputManager.Brush;

        private static void ReadButtons(out bool leftPush, out bool rightPush, out bool exit)
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            // Read physical buttons independently of the selected drawing hand.
            leftPush = IsPressed(left, CommonUsages.primaryButton) || LeftController.GetVrInput(VrInput.Button01);
            rightPush = IsPressed(right, CommonUsages.primaryButton) || RightController.GetVrInput(VrInput.Button01);
            exit = IsPressed(left, CommonUsages.secondaryButton) || LeftController.GetVrInput(VrInput.Button02);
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
                if (m_GrabHand == XRNode.LeftHand)
                {
                    if (leftGrip) Carry(leftHand);
                    else Drop();
                }
                else if (m_GrabHand == XRNode.RightHand)
                {
                    if (rightGrip) Carry(rightHand);
                    else Drop();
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
        }

        internal static bool IsNearRider(Vector3 hand, Vector3 board, float meter)
        {
            // Include the board and the full height of the rider, with a small room-space grip tolerance.
            float height = Mathf.Clamp(hand.y - board.y, 0f, 1.45f * meter);
            Vector3 closest = board + Vector3.up * height;
            float radius = 0.31f * meter + 0.07f * kMeter;
            return (hand - closest).sqrMagnitude <= radius * radius;
        }

        private bool CanGrab(Vector3 hand) => IsNearRider(hand, m_Body.position, RideMeter);

        private void PickUp(XRNode hand, Transform controller)
        {
            Quaternion yaw = HandYaw(controller);
            m_GrabOffset = Quaternion.Inverse(yaw) * (m_Body.position - controller.position);
            m_GrabHeading = Quaternion.Inverse(yaw) * m_Heading;
            m_GrabHand = hand;
            m_GrindRail = null;
            m_GrindCooldown = 0.3f;
            m_PushTime = m_RollingSpeed = 0f;
            m_RequestedPush = false;
            m_Body.detectCollisions = false;
            m_Body.isKinematic = true;
            m_Body.interpolation = RigidbodyInterpolation.None;
        }

        private void Carry(Transform controller)
        {
            Quaternion yaw = HandYaw(controller);
            m_Body.position = controller.position + yaw * m_GrabOffset;
            m_Heading = yaw * m_GrabHeading;
        }

        private static Quaternion HandYaw(Transform controller)
        {
            Vector3 forward = Vector3.ProjectOnPlane(controller.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.02f)
                forward = Vector3.Cross(controller.right, Vector3.up);
            return Quaternion.LookRotation(forward, Vector3.up);
        }

        private void Drop()
        {
            Vector3 position = m_Body.position;
            const float surfacePadding = 0.01f;
            float minimumY = m_FloorY + (0.09f + surfacePadding) * RideMeter;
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
            m_GrabHand = null;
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
            m_Heading = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (m_Heading == Vector3.zero)
                m_Heading = Vector3.forward;
            m_Spawn = head.position + m_Heading * (2f * kMeter);
            m_FloorY = App.ActiveCanvas.transform.TransformPoint(
                0f, App.Scene.FloorHeightCanvasUnits, 0f).y;
            AddTrack(m_FloorY);
            // Spawn on the first surface within reach, using the calibrated floor as the fallback.
            m_Spawn.y = Mathf.Max(head.position.y, m_FloorY) + 0.35f * RideMeter;
            Physics.SyncTransforms();
            m_Spawn.y = (TryGround(m_Spawn, m_Spawn.y - m_FloorY + RideMeter, out var start)
                ? start.point.y : m_FloorY) + WheelRadius + 0.01f * RideMeter;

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
            CreateModel(bodyObject.transform);
            CreateRideAudio(bodyObject);
            m_Model.rotation = Quaternion.LookRotation(m_Heading);
        }

        internal static Scene CreatePhysicsScene() =>
            SceneManager.CreateScene($"Skater physics {++s_PhysicsSceneId}",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));

        private void AddTrack(float floorY)
        {
            var floorObject = new GameObject("Calibrated floor collision");
            floorObject.transform.SetParent(m_Simulation.transform);
            floorObject.transform.position = new Vector3(m_Spawn.x, floorY - 0.1f * kMeter, m_Spawn.z);
            var floor = floorObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(160f, 0.2f, 160f) * kMeter;
            m_Track.Add(floor);

            var added = new HashSet<MeshFilter>();
            foreach (var canvas in App.Scene.AllCanvases)
            {
                if (!canvas.gameObject.activeInHierarchy)
                    continue;
                foreach (var stroke in SketchMemoryScript.m_Instance.GetAllActiveStrokes(canvas))
                {
                    var brush = BrushCatalog.m_Instance.GetBrush(stroke.m_BrushGuid);
                    bool modular = ModularCopingBrush.IsModular(brush);
                    bool standaloneCoping = TransitionBrush.IsStandalonePoolCoping(brush) ||
                        TransitionBrush.IsStandaloneSteelCoping(brush);
                    if (!TransitionBrush.IsTransition(brush) && !SlabBrush.IsSlab(brush) && !modular && !standaloneCoping)
                        continue;
                    AddCopingRail(stroke, brush, canvas.transform, modular);
                    var source = stroke.m_BatchSubset != null
                        ? stroke.m_BatchSubset.m_ParentBatch.gameObject : stroke.m_Object;
                    if (source == null || !source.activeInHierarchy ||
                        !source.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                        !added.Add(filter))
                        continue;

                    var proxy = new GameObject("Skate surface collision");
                    proxy.transform.SetParent(m_Simulation.transform);
                    proxy.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation);
                    proxy.transform.localScale = filter.transform.lossyScale;
                    var collider = proxy.AddComponent<MeshCollider>();
                    collider.sharedMesh = filter.sharedMesh;
                    m_Track.Add(collider);
                }
            }
        }

        private bool TryGround(Vector3 center, float reach, out RaycastHit ground)
        {
            ground = default;
            bool found = false;
            var ray = new Ray(center, Vector3.down);
            foreach (var surface in m_Track)
            {
                if (surface.Raycast(ray, out var hit, reach) && hit.normal.y > 0.15f)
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
            if (m_Body == null)
                return;
            float dt = Time.fixedDeltaTime;
            if (m_GrabHand.HasValue)
            {
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            m_GrindCooldown = Mathf.Max(0f, m_GrindCooldown - dt);
            if (m_GrindRail != null)
            {
                AdvanceGrind(dt);
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }

            m_Body.AddForce(Physics.gravity * RideMeter, ForceMode.Acceleration);
            if (m_Body.position.y < m_Spawn.y - 20f * RideMeter)
            {
                m_Body.position = m_Spawn;
                m_Body.linearVelocity = Vector3.zero;
                m_PushTime = 0f;
            }

            Vector3 velocity = m_Body.linearVelocity;
            if (m_GrindCooldown <= 0f && TryStartGrind(velocity))
            {
                m_RequestedPush = false;
                m_SkatePhysics.Simulate(dt);
                return;
            }
            bool activeInput = Time.frameCount - m_InputFrame <= 1;
            bool grounded = TryGround(m_Body.position, 0.3f * RideMeter, out var hit) &&
                hit.distance * hit.normal.y <= WheelRadius + 0.025f * RideMeter;
            m_RollingSpeed = grounded ? Vector3.ProjectOnPlane(velocity, hit.normal).magnitude : 0f;
            if (grounded)
            {
                float steer = activeInput ? m_Steering : 0f;
                float turnRate = Mathf.Lerp(160f, 85f, velocity.magnitude / (7f * RideMeter));
                m_Heading = Quaternion.AngleAxis(steer * turnRate * dt, Vector3.up) * m_Heading;
                Vector3 forward = Vector3.ProjectOnPlane(m_Heading, hit.normal).normalized;
                Vector3 lateral = Vector3.Cross(hit.normal, forward);
                m_Body.AddForce(-lateral * Vector3.Dot(velocity, lateral) * 17f, ForceMode.Acceleration);
                m_Body.AddForce(-Vector3.ProjectOnPlane(velocity, hit.normal) * 0.23f, ForceMode.Acceleration);
                if (activeInput && m_RequestedPush && m_PushTime <= 0f &&
                    Vector3.Dot(velocity, forward) < 13f * RideMeter)
                {
                    m_Body.AddForce(forward * (1.4f * RideMeter), ForceMode.VelocityChange);
                    m_PushTime = kPushDuration;
                }
            }
            m_RequestedPush = false;

            // Open Brush leaves the main physics scene in script mode for Quest rendering performance.
            m_SkatePhysics.Simulate(dt);
        }

        private void LateUpdate()
        {
            if (m_Model == null || m_Body == null)
                return;
            Vector3 up = !m_GrabHand.HasValue && TryGround(m_Body.position, 0.25f * RideMeter, out var hit)
                ? hit.normal : Vector3.up;
            Vector3 forward = Vector3.ProjectOnPlane(m_Heading, up).normalized;
            if (forward != Vector3.zero)
                m_Model.rotation = Quaternion.Slerp(m_Model.rotation, Quaternion.LookRotation(forward, up),
                    1f - Mathf.Exp(-18f * Time.deltaTime));
            m_PushTime = Mathf.Max(0f, m_PushTime - Time.deltaTime);
            float stride = Mathf.Sin(Mathf.PI * m_PushTime / kPushDuration);
            m_Lean = Vector2.Lerp(m_Lean, m_LeanTarget, 1f - Mathf.Exp(-10f * Time.deltaTime));
            PoseRider(stride);
            UpdateRideAudio();
        }

        private void CreateModel(Transform parent)
        {
            m_Model = new GameObject("Skater and board").transform;
            m_Model.SetParent(parent, false);
            m_Model.localScale = Vector3.one * RideMeter;
            Color grip = new(0.12f, 0.15f, 0.2f);
            Color deck = new(0.98f, 0.62f, 0.16f);
            Color pants = new(0.17f, 0.22f, 0.28f);
            Color shirt = new(0.10f, 0.14f, 0.24f);
            Color skin = new(0.89f, 0.64f, 0.46f);
            Shape("Deck", PrimitiveType.Cube, new Vector3(0, 0.06f, 0), new Vector3(0.23f, 0.035f, 0.79f), deck);
            Shape("Grip tape", PrimitiveType.Cube, new Vector3(0, 0.081f, 0), new Vector3(0.22f, 0.008f, 0.77f), grip);
            foreach (float axle in new[] { -0.25f, 0.25f })
            {
                Shape("Truck", PrimitiveType.Cube, new Vector3(0, -0.02f, axle), new Vector3(0.22f, 0.035f, 0.035f), pants);
                foreach (float side in new[] { -0.115f, 0.115f })
                    Shape("Wheel", PrimitiveType.Cylinder, new Vector3(side, -0.04f, axle),
                        new Vector3(0.10f, 0.017f, 0.10f), Color.white).localRotation = Quaternion.Euler(0, 0, 90f);
            }
            m_Pelvis = Shape("Pelvis", PrimitiveType.Sphere, Vector3.zero,
                new Vector3(0.26f, 0.24f, 0.38f), pants);
            m_Chest = new GameObject("Upper body").transform;
            m_Chest.SetParent(m_Model, false);
            UpperBodyShape("Hoodie", PrimitiveType.Capsule, Vector3.up * 0.23f,
                new Vector3(0.29f, 0.25f, 0.42f), shirt);
            UpperBodyShape("Hood", PrimitiveType.Sphere, new Vector3(0, 0.64f, 0.04f),
                new Vector3(0.27f, 0.31f, 0.28f), shirt);
            UpperBodyShape("Face", PrimitiveType.Sphere, new Vector3(0, 0.62f, 0.14f),
                new Vector3(0.17f, 0.22f, 0.14f), skin);
            m_FrontArm = CreateArm("Front", shirt, skin);
            m_BackArm = CreateArm("Back", shirt, skin);

            var shoeSize = new Vector3(0.16f, 0.055f, 0.11f);
            Shape("Front shoe", PrimitiveType.Cube, new Vector3(-0.04f, 0.105f, 0.22f), shoeSize, grip);
            Shape("Front sole", PrimitiveType.Cube, new Vector3(-0.04f, 0.084f, 0.22f),
                new Vector3(0.17f, 0.014f, 0.12f), Color.white);
            m_PushShoe = Shape("Push shoe", PrimitiveType.Cube, Vector3.zero, shoeSize, grip);
            var sole = Shape("Push sole", PrimitiveType.Cube, Vector3.zero, Vector3.one, Color.white);
            sole.SetParent(m_PushShoe, false);
            sole.localPosition = Vector3.down * 0.38f;
            sole.localScale = new Vector3(1.06f, 0.25f, 1.08f);
            m_FrontLeg = Shape("Front thigh", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_FrontShin = Shape("Front shin", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_PushLeg = Shape("Push thigh", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
            m_PushShin = Shape("Push shin", PrimitiveType.Capsule, Vector3.zero, Vector3.one, pants);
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

        private void PoseRider(float stride)
        {
            m_Pelvis.localPosition = new Vector3(0.07f + 0.13f * m_Lean.x, 0.77f - 0.08f * stride,
                -0.04f * stride + 0.09f * m_Lean.y);
            m_Pelvis.localRotation = Quaternion.Euler(8f * m_Lean.y, -12f * stride, -14f * m_Lean.x);
            m_Chest.localPosition = m_Pelvis.localPosition + Vector3.up * 0.08f;
            m_Chest.localRotation = Quaternion.Euler(12f * stride + 22f * m_Lean.y, 25f * stride, -29f * m_Lean.x);

            Vector3 frontHip = m_Pelvis.localPosition + m_Pelvis.localRotation * new Vector3(-0.03f, -0.04f, 0.13f);
            Vector3 pushHip = m_Pelvis.localPosition + m_Pelvis.localRotation * new Vector3(0.06f, -0.04f, -0.13f);
            m_PushShoe.localPosition = new Vector3(0.07f + 0.18f * stride, 0.105f - 0.09f * stride, -0.22f - 0.36f * stride);
            PoseLeg(m_FrontLeg, m_FrontShin, frontHip, new Vector3(-0.04f, 0.105f, 0.22f));
            PoseLeg(m_PushLeg, m_PushShin, pushHip, m_PushShoe.localPosition);

            PoseArm(m_FrontArm, 1f, stride);
            PoseArm(m_BackArm, -1f, stride);
        }

        private void PoseArm((Transform Upper, Transform Forearm, Transform Hand) arm, float side, float stride)
        {
            Vector3 shoulder = m_Chest.localPosition + m_Chest.localRotation * new Vector3(0f, 0.38f, side * 0.17f);
            Vector3 elbow = shoulder + new Vector3(0.10f * side, -0.20f, side * (0.13f + 0.03f * stride));
            Vector3 wrist = elbow + new Vector3(0.09f + 0.13f * side * stride, -0.20f + 0.09f * stride,
                side * (0.14f + 0.08f * m_Lean.x * side));
            Segment(arm.Upper, shoulder, elbow, 0.12f);
            Segment(arm.Forearm, elbow, wrist, 0.095f);
            arm.Hand.localRotation = Quaternion.FromToRotation(Vector3.up, wrist - elbow);
            arm.Hand.localPosition = wrist + (wrist - elbow).normalized * 0.045f;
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

        private static void PoseLeg(Transform thigh, Transform shin, Vector3 hip, Vector3 foot)
        {
            Vector3 axis = foot - hip;
            Vector3 bend = Vector3.ProjectOnPlane(Vector3.right, axis).normalized;
            float kneeOffset = Mathf.Sqrt(Mathf.Max(0f, 0.40f * 0.40f - axis.sqrMagnitude * 0.25f));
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
