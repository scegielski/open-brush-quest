// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kSlamDuration = 2.6f;
        private readonly List<SlamPart> m_SlamParts = new(16);
        private GameObject m_SlamRoot;
        private BoxCollider m_SlamBoard;
        private SphereCollider m_SlamWheel;
        private RigidbodyConstraints m_SlamBoardConstraints;
        private Vector3 m_SlamAvatarPosition;
        private Quaternion m_SlamAvatarRotation;
        private Vector3 m_SlamAvatarScale;
        private float m_SlamTime;
        private float m_SlamRecovery;
        private float m_TorsoHang;
        private float m_SidewaysSlide;
        private Vector3 m_VelocityBeforeContact;
        private Vector3 m_SpawnHeading = Vector3.forward;

        private readonly struct SlamPart
        {
            public readonly Transform Bone;
            public readonly Rigidbody Body;
            private readonly Vector3 m_LocalPosition;
            private readonly Quaternion m_LocalRotation;

            public SlamPart(Transform bone, Rigidbody body)
            {
                Bone = bone;
                Body = body;
                m_LocalPosition = bone.localPosition;
                m_LocalRotation = bone.localRotation;
            }

            public void Restore()
            {
                Bone.SetLocalPositionAndRotation(m_LocalPosition, m_LocalRotation);
            }
        }

        private bool TryTurnDownhill(RaycastHit hit, Vector3 velocity, float dt)
        {
            if (m_AirTime > 0f || m_KickTurnTime > 0f || m_OllieCharge > 0f ||
                !CanRecoverSideways(hit.normal, m_Heading, velocity / RideMeter))
                return false;
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, hit.normal).normalized;
            Vector3 surfaceVelocity = Vector3.ProjectOnPlane(velocity, hit.normal);
            Vector3 downhillVelocity = Vector3.Project(surfaceVelocity, downhill);
            m_Body.linearVelocity = downhillVelocity + (surfaceVelocity - downhillVelocity) * 0.65f;
            BeginKickTurn(hit.normal, dt, Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized);
            return true;
        }

        internal static float SidewaysSteeringGrip(Vector3 normal, Vector3 velocity, Vector3 forward)
        {
            if (normal.y >= 0.74f)
                return 1f;
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, normal).normalized;
            float downhillTravel = Vector3.Dot(velocity.normalized, downhill);
            float forwardAlignment = Mathf.Abs(Vector3.Dot(forward, downhill));
            // Wheels sliding sideways on a steep face cannot redirect all their downhill momentum.
            return Mathf.Lerp(1f, 0.22f, Mathf.InverseLerp(0.74f, 0.28f, normal.y) *
                Mathf.InverseLerp(0.35f, 0.85f, downhillTravel) *
                Mathf.InverseLerp(0.60f, 0.20f, forwardAlignment));
        }

        private bool CheckForSlam(bool grounded, RaycastHit hit, Vector3 velocity, float dt)
        {
            Vector3 incoming = m_VelocityBeforeContact;
            m_VelocityBeforeContact = velocity;
            if (m_Pelvis == null || m_SlamRecovery > 0f)
                return false;

            float meter = RideMeter;
            if (grounded && m_UnsupportedLandingTime >= 0.08f &&
                Vector3.Dot(incoming / meter, hit.normal) < -3.2f &&
                Vector3.Dot(m_Model.up, hit.normal) < 0.55f)
                return StartSlam(incoming);

            // The torso sometimes has a resting collision while the wheels hang free.
            bool suspended = !grounded && m_RiderBox != null &&
                velocity.sqrMagnitude < Mathf.Pow(0.28f * meter, 2f) &&
                !HasRiderClearance(m_Body.position, m_RiderBox.transform.rotation, 0.025f * meter);
            m_TorsoHang = suspended ? m_TorsoHang + dt : 0f;

            Vector3 downhill = grounded ? Vector3.ProjectOnPlane(Vector3.down, hit.normal).normalized : Vector3.zero;
            bool sideways = grounded && hit.normal.y < 0.72f && m_KickTurnTime <= 0f &&
                Vector3.Dot(velocity, downhill) > 2.1f * meter &&
                Mathf.Abs(Vector3.Dot(RideFacing(hit.normal), downhill)) < 0.38f;
            m_SidewaysSlide = sideways ? m_SidewaysSlide + dt : 0f;
            return (m_TorsoHang >= 0.34f || m_SidewaysSlide >= 0.38f) && StartSlam(velocity);
        }

        private bool StartSlam(Vector3 velocity)
        {
            if (m_Pelvis == null || m_SlamRoot != null || m_SlamRecovery > 0f)
                return false;

            var boardPose = m_Model.rotation;
            Vector3 releaseVelocity = Vector3.ClampMagnitude(velocity, 8f * RideMeter);
            Vector3 fall = Vector3.ProjectOnPlane(releaseVelocity, Vector3.up).normalized;
            if (fall == Vector3.zero)
                fall = m_RideNormal.y < 0.9f
                    ? Vector3.ProjectOnPlane(m_RideNormal, Vector3.up).normalized : m_Model.right;
            Vector3 spin = Vector3.Cross(Vector3.up, fall) * 2.8f;
            releaseVelocity += fall * (0.35f * RideMeter);

            m_SlamRoot = new GameObject("Skater ragdoll");
            SceneManager.MoveGameObjectToScene(m_SlamRoot, m_Body.gameObject.scene);
            m_SlamRoot.transform.SetParent(m_Body.transform.parent, false);
            if (m_AvatarInstance != null)
            {
                var avatar = m_AvatarInstance.transform;
                m_SlamAvatarPosition = avatar.localPosition;
                m_SlamAvatarRotation = avatar.localRotation;
                m_SlamAvatarScale = avatar.localScale;
                avatar.SetParent(m_SlamRoot.transform, true);

                Rigidbody hips = AddSlamPart(m_AvatarHips, m_AvatarHips.position, 0.14f, 10f);
                Vector3 chestTop = Vector3.Lerp(m_AvatarChest.position, m_AvatarHead.position, 0.55f);
                Rigidbody chest = AddSlamPart(m_AvatarChest, chestTop, 0.15f, 14f, hips);
                AddSlamPart(m_AvatarHead, m_AvatarHead.position, 0.105f, 4f, chest);
                AddSlamLimb(m_AvatarFrontLeg, hips, 0.08f, 5f);
                AddSlamLimb(m_AvatarBackLeg, hips, 0.08f, 5f);
                AddSlamLimb(m_AvatarFrontArm, chest, 0.055f, 2.5f);
                AddSlamLimb(m_AvatarBackArm, chest, 0.055f, 2.5f);
            }
            else
            {
                Rigidbody hips = AddSlamPart(m_Pelvis, m_Pelvis.position, 0.14f, 10f);
                Rigidbody chest = AddSlamPart(m_Chest, m_Chest.position + m_Chest.up * (0.55f * RideMeter),
                    0.15f, 16f, hips);
                AddSlamFallbackLimb(m_FrontLeg, m_FrontShin, m_FrontShoe, hips, 0.08f, 5f);
                AddSlamFallbackLimb(m_PushLeg, m_PushShin, m_PushShoe, hips, 0.08f, 5f);
                AddSlamFallbackLimb(m_FrontArm.Upper, m_FrontArm.Forearm, m_FrontArm.Hand, chest, 0.055f, 2.5f);
                AddSlamFallbackLimb(m_BackArm.Upper, m_BackArm.Forearm, m_BackArm.Hand, chest, 0.055f, 2.5f);
            }

            var origin = m_SlamParts[0].Body.position;
            foreach (var part in m_SlamParts)
            {
                part.Body.linearVelocity = releaseVelocity + Vector3.Cross(spin, part.Body.position - origin);
                part.Body.angularVelocity = spin;
            }

            m_SlamBoardConstraints = m_Body.constraints;
            m_SlamWheel = m_Body.GetComponent<SphereCollider>();
            if (m_SlamWheel != null)
                m_SlamWheel.enabled = false;
            if (m_RiderBox != null)
                m_RiderBox.enabled = false;
            m_SlamBoard = m_Body.gameObject.AddComponent<BoxCollider>();
            m_SlamBoard.center = Vector3.down * (0.045f * RideMeter);
            m_SlamBoard.size = new Vector3(0.20f, 0.10f, 0.79f) * RideMeter;
            foreach (var part in m_SlamParts)
                Physics.IgnoreCollision(m_SlamBoard, part.Body.GetComponentInChildren<CapsuleCollider>());

            m_Body.isKinematic = false;
            m_Body.constraints = RigidbodyConstraints.None;
            m_Body.rotation = boardPose;
            m_Model.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            m_Body.linearVelocity = releaseVelocity * 0.9f;
            m_Body.angularVelocity = -spin * 0.45f;
            m_SlamTime = 0f;
            m_GrindRail = null;
            ClearCopingStall();
            ResetAir();
            ResetOllie();
            ResetPump();
            ResetSlideTurn();
            ClearNaturalAirRotation();
            m_RideSupport = m_VertDropSurface = m_RecentDeckSurface = null;
            m_RideNormal = Vector3.up;
            m_DeckTransferTime = m_RideContactGrace = m_RollingSpeed = m_PushTime = m_RecentDeckTime = 0f;
            m_RequestedPush = false;
            m_LastTileSurface = null;
            SetSkaterXRayVisible(false);
            UpdatePushDirectionArrow();
            UpdateSlamPose();
            PlayRideSound(m_OllieLand ?? m_TailDrop, 0.95f);
            SendSkateHaptic(0.8f, 0.12f);
            return true;
        }

        private Rigidbody AddSlamPart(Transform bone, Vector3 end, float radius, float mass,
            Rigidbody parent = null, bool centered = false, float? segmentLength = null)
        {
            Vector3 start = bone.position;
            var part = new GameObject(bone.name + " physics");
            part.transform.SetParent(m_SlamRoot.transform, false);
            part.transform.SetPositionAndRotation(start, bone.rotation);
            var body = part.AddComponent<Rigidbody>();
            body.mass = mass;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.linearDamping = 0.18f;
            body.angularDamping = 0.65f;
            body.maxDepenetrationVelocity = 3.5f * RideMeter;
            body.collisionDetectionMode = mass >= 10f ? CollisionDetectionMode.ContinuousDynamic :
                CollisionDetectionMode.Discrete;

            var shape = new GameObject("Body collider");
            shape.transform.SetParent(part.transform, false);
            Vector3 axis = end - start;
            shape.transform.position = centered ? start : Vector3.Lerp(start, end, 0.5f);
            shape.transform.rotation = axis.sqrMagnitude > 1e-6f
                ? Quaternion.FromToRotation(Vector3.up, axis.normalized) : bone.rotation;
            var capsule = shape.AddComponent<CapsuleCollider>();
            capsule.radius = radius * RideMeter * m_AvatarHeightMultiplier;
            capsule.height = Mathf.Max(2f * capsule.radius, (segmentLength ?? axis.magnitude) + 1.2f * capsule.radius);
            foreach (var other in m_SlamParts)
                Physics.IgnoreCollision(capsule, other.Body.GetComponentInChildren<CapsuleCollider>());

            if (parent != null)
            {
                var joint = part.AddComponent<CharacterJoint>();
                joint.connectedBody = parent;
                joint.anchor = centered ? body.transform.InverseTransformPoint((start + parent.position) * 0.5f)
                    : Vector3.zero;
                joint.axis = body.transform.InverseTransformDirection(m_Model.right);
                joint.swingAxis = body.transform.InverseTransformDirection(m_Model.forward);
                joint.lowTwistLimit = new SoftJointLimit { limit = -35f };
                joint.highTwistLimit = new SoftJointLimit { limit = 35f };
                joint.swing1Limit = new SoftJointLimit { limit = 50f };
                joint.swing2Limit = new SoftJointLimit { limit = 40f };
                joint.enableProjection = true;
                joint.projectionDistance = 0.06f * RideMeter;
                joint.projectionAngle = 35f;
            }
            m_SlamParts.Add(new SlamPart(bone, body));
            return body;
        }

        private void AddSlamLimb(DrivenLimb limb, Rigidbody parent, float radius, float mass)
        {
            var upper = AddSlamPart(limb.Upper, limb.Bend.position, radius, mass, parent);
            AddSlamPart(limb.Bend, limb.End.position, radius * 0.8f, mass * 0.65f, upper);
        }

        private void AddSlamFallbackLimb(Transform upper, Transform lower, Transform end, Rigidbody parent,
            float radius, float mass)
        {
            var first = AddSlamPart(upper, upper.position + upper.up, radius, mass, parent,
                centered: true, segmentLength: 1.2f * upper.lossyScale.y);
            var second = AddSlamPart(lower, lower.position + lower.up, radius * 0.8f, mass * 0.65f, first,
                centered: true, segmentLength: 1.2f * lower.lossyScale.y);
            AddSlamPart(end, end.position, radius * 0.75f, mass * 0.25f, second, centered: true);
        }

        private void UpdateSlamPose()
        {
            if (m_AvatarInstance != null)
                m_AvatarInstance.transform.position = m_SlamParts[0].Body.transform.position;
            foreach (var part in m_SlamParts)
                part.Bone.SetPositionAndRotation(part.Body.transform.position, part.Body.transform.rotation);
            UpdateSkeletonOverlay();
            UpdateSkaterLocator();
        }

        private void AdvanceSlam(float dt)
        {
            m_SlamTime += dt;
            if (m_SlamTime >= kSlamDuration)
            {
                EndSlam();
                m_Body.position = m_Spawn;
                m_Body.rotation = Quaternion.identity;
                m_Body.linearVelocity = m_Body.angularVelocity = Vector3.zero;
                m_Heading = m_SpawnHeading;
                var upright = Quaternion.LookRotation(m_Heading, Vector3.up);
                m_Model.rotation = upright;
                OrientRiderCollision(upright);
                m_RidingFakie = false;
                m_FakiePose = 0f;
                m_SlamRecovery = m_GrindCooldown = 0.5f;
                m_RimHangTime = m_RimRecoveryCooldown = m_TorsoHang = m_SidewaysSlide = m_UnsupportedLandingTime = 0f;
                m_VelocityBeforeContact = Vector3.zero;
                TrySpawnDropIn();
                return;
            }

            Vector3 gravity = Physics.gravity * RideMeter;
            m_Body.AddForce(gravity, ForceMode.Acceleration);
            foreach (var part in m_SlamParts)
                part.Body.AddForce(gravity, ForceMode.Acceleration);
            m_SkatePhysics.Simulate(dt);
        }

        private void EndSlam()
        {
            if (m_SlamRoot == null)
                return;

            if (m_AvatarInstance != null)
            {
                var avatar = m_AvatarInstance.transform;
                avatar.SetParent(m_Model, false);
                avatar.SetLocalPositionAndRotation(m_SlamAvatarPosition, m_SlamAvatarRotation);
                avatar.localScale = m_SlamAvatarScale;
            }
            foreach (var part in m_SlamParts)
                part.Restore();
            m_SlamParts.Clear();
            m_SlamRoot.SetActive(false);
            Destroy(m_SlamRoot);
            m_SlamRoot = null;
            m_SlamBoard.enabled = false;
            Destroy(m_SlamBoard);
            m_SlamBoard = null;
            if (m_SlamWheel != null)
                m_SlamWheel.enabled = true;
            if (m_RiderBox != null)
                m_RiderBox.enabled = true;
            m_Body.constraints = m_SlamBoardConstraints;
        }
    }
}
