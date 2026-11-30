// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const string kAvatarResources = "SkaterAvatar/";
        private const string kPunkModel = kAvatarResources + "PunkSkater";
        private readonly Dictionary<Material, Material> m_AvatarMaterials = new();
        private Transform m_AvatarHips;
        private Transform m_AvatarChest;
        private Transform m_AvatarHead;
        private Quaternion m_HipBind;
        private Quaternion m_ChestBind;
        private Quaternion m_HeadBind;
        private Vector3 m_AvatarFaceInBoard = Vector3.right;
        private DrivenLimb m_AvatarFrontLeg;
        private DrivenLimb m_AvatarBackLeg;
        private DrivenLimb m_AvatarFrontArm;
        private DrivenLimb m_AvatarBackArm;

        private sealed class DrivenLimb
        {
            private readonly Transform m_Upper;
            private readonly Transform m_Lower;
            private readonly Transform m_End;
            private readonly float m_UpperLength;
            private readonly float m_LowerLength;
            private readonly Quaternion m_UpperBind;
            private readonly Quaternion m_LowerBind;
            private readonly Quaternion m_EndBind;
            private readonly Vector3 m_ToeDirectionInBoard;
            private readonly Quaternion m_RegularFootInBoard;
            private readonly Quaternion m_FakieFootInBoard;
            private readonly Vector3 m_AnkleToShoeCenter;

            public DrivenLimb(Transform upper, Transform lower, Transform end, Transform board, Transform toe = null)
            {
                m_Upper = upper;
                m_Lower = lower;
                m_End = end;
                m_UpperLength = Vector3.Distance(upper.position, lower.position);
                m_LowerLength = Vector3.Distance(lower.position, end.position);
                m_UpperBind = upper.localRotation;
                m_LowerBind = lower.localRotation;
                m_EndBind = end.localRotation;
                Quaternion endInBoard = Quaternion.Inverse(board.rotation) * end.rotation;
                Vector3 ankleToToe = toe != null ? Vector3.ProjectOnPlane(toe.position - end.position, board.up) : Vector3.zero;
                m_AnkleToShoeCenter = Quaternion.Inverse(end.rotation) * ankleToToe * 0.50f;
                Vector3 toeDirection = board.InverseTransformVector(ankleToToe);
                float forwardYaw = Vector3.SignedAngle(toeDirection, Vector3.forward, Vector3.up);
                float reverseYaw = Vector3.SignedAngle(toeDirection, Vector3.back, Vector3.up);
                m_RegularFootInBoard = Quaternion.AngleAxis(forwardYaw * 0.31f, Vector3.up) * endInBoard;
                m_FakieFootInBoard = Quaternion.AngleAxis(reverseYaw * 0.31f, Vector3.up) * endInBoard;
                m_ToeDirectionInBoard = Quaternion.Inverse(endInBoard) * toeDirection;
            }

            public void Pose(Vector3 target, Vector3 bendTarget, Transform board, bool plantFoot,
                float push = 0f, float fakie = 0f, float extensionLimit = 1f,
                Vector3 travel = default, float heelLift = 0f)
            {
                m_Upper.localRotation = m_UpperBind;
                m_Lower.localRotation = m_LowerBind;
                m_End.localRotation = m_EndBind;

                Quaternion footRotation = Quaternion.identity;
                if (plantFoot)
                {
                    var ridingFoot = Quaternion.Slerp(m_RegularFootInBoard, m_FakieFootInBoard, fakie);
                    float yaw = Vector3.SignedAngle(ridingFoot * m_ToeDirectionInBoard, travel, Vector3.up);
                    var toeOff = Quaternion.AngleAxis(heelLift, Vector3.Cross(Vector3.up, travel));
                    footRotation = board.rotation * toeOff * Quaternion.AngleAxis(yaw * push, Vector3.up) * ridingFoot;
                    target -= footRotation * m_AnkleToShoeCenter;
                }

                Vector3 start = m_Upper.position;
                Vector3 axis = target - start;
                if (axis.sqrMagnitude < 0.000001f)
                    return;
                Vector3 direction = axis.normalized;
                Vector3 bend = Vector3.ProjectOnPlane(bendTarget - start, direction).normalized;
                if (bend == Vector3.zero)
                    bend = Vector3.ProjectOnPlane(board.right, direction).normalized;
                float distance = Mathf.Clamp(axis.magnitude, Mathf.Abs(m_UpperLength - m_LowerLength) + 0.0001f,
                    (m_UpperLength + m_LowerLength) * extensionLimit - 0.0001f);
                float projected = (distance * distance + m_UpperLength * m_UpperLength -
                    m_LowerLength * m_LowerLength) / (2f * distance);
                float offset = Mathf.Sqrt(Mathf.Max(0f, m_UpperLength * m_UpperLength - projected * projected));
                Vector3 middle = start + direction * projected + bend * offset;
                Vector3 reachable = start + direction * distance;

                m_Upper.rotation = Quaternion.FromToRotation(m_Lower.position - start, middle - start) * m_Upper.rotation;
                m_Lower.rotation = Quaternion.FromToRotation(m_End.position - m_Lower.position,
                    reachable - m_Lower.position) * m_Lower.rotation;
                if (plantFoot)
                    m_End.rotation = footRotation;
            }
        }

        internal static GameObject LoadPunkSkater() => Resources.Load<GameObject>(kPunkModel);

        private static Transform FindRigBone(Transform[] bones, string suffix)
        {
            foreach (var bone in bones)
            {
                if (bone.name.EndsWith(suffix, StringComparison.Ordinal))
                    return bone;
            }
            return null;
        }

        private void CreatePunkAvatar(int boardParts)
        {
            var asset = LoadPunkSkater();
            var shader = Resources.Load<Shader>(kAvatarResources + "PunkSkaterSurface");
            if (asset == null || shader == null)
                return;

            int bodyEnd = m_Model.childCount;
            var instance = Instantiate(asset, m_Model, false);
            instance.name = "Punk skater";
            var bones = instance.GetComponentsInChildren<Transform>(true);
            var hips = FindRigBone(bones, "Hips");
            var chest = FindRigBone(bones, "Spine2");
            var head = FindRigBone(bones, "Head");
            var leftHip = FindRigBone(bones, "LeftUpLeg");
            var rightHip = FindRigBone(bones, "RightUpLeg");
            var leftKnee = FindRigBone(bones, "LeftLeg");
            var rightKnee = FindRigBone(bones, "RightLeg");
            var leftFoot = FindRigBone(bones, "LeftFoot");
            var rightFoot = FindRigBone(bones, "RightFoot");
            var leftArm = FindRigBone(bones, "LeftArm");
            var rightArm = FindRigBone(bones, "RightArm");
            var leftElbow = FindRigBone(bones, "LeftForeArm");
            var rightElbow = FindRigBone(bones, "RightForeArm");
            var leftHand = FindRigBone(bones, "LeftHand");
            var rightHand = FindRigBone(bones, "RightHand");
            var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (hips == null || chest == null || head == null || leftHip == null || rightHip == null ||
                leftKnee == null || rightKnee == null || leftFoot == null || rightFoot == null || leftArm == null ||
                rightArm == null || leftElbow == null || rightElbow == null || leftHand == null || rightHand == null ||
                renderers.Length == 0)
            {
                Destroy(instance);
                return;
            }

            Vector3 left = Vector3.ProjectOnPlane(m_Model.InverseTransformVector(leftHip.position - rightHip.position),
                Vector3.up);
            float yaw = Vector3.SignedAngle(left, Vector3.forward, Vector3.up);
            instance.transform.localRotation = Quaternion.AngleAxis(yaw, Vector3.up) * instance.transform.localRotation;
            float height = m_Model.InverseTransformVector(head.position - (leftFoot.position + rightFoot.position) * 0.5f).y;
            if (height <= 0.001f)
            {
                Destroy(instance);
                return;
            }
            instance.transform.localScale *= 1.34f / height;
            var animator = instance.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            m_AvatarHips = hips;
            m_AvatarChest = chest;
            m_AvatarHead = head;
            m_HipBind = Quaternion.Inverse(m_Model.rotation) * hips.rotation;
            m_ChestBind = Quaternion.Inverse(m_Model.rotation) * chest.rotation;
            m_HeadBind = Quaternion.Inverse(m_Model.rotation) * head.rotation;
            var leftToe = FindRigBone(bones, "LeftToeBase");
            var rightToe = FindRigBone(bones, "RightToeBase");
            if (leftToe != null && rightToe != null)
            {
                Vector3 forwardInBoard = m_Model.InverseTransformDirection(
                    (leftToe.position - leftFoot.position) + (rightToe.position - rightFoot.position));
                m_AvatarFaceInBoard = Vector3.ProjectOnPlane(forwardInBoard, Vector3.up).normalized;
            }
            m_AvatarFrontLeg = new DrivenLimb(leftHip, leftKnee, leftFoot, m_Model, leftToe);
            m_AvatarBackLeg = new DrivenLimb(rightHip, rightKnee, rightFoot, m_Model, rightToe);
            m_AvatarFrontArm = new DrivenLimb(leftArm, leftElbow, leftHand, m_Model);
            m_AvatarBackArm = new DrivenLimb(rightArm, rightElbow, rightHand, m_Model);
            CreateSkeletonOverlay(bones);
            foreach (var renderer in renderers)
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; ++i)
                    materials[i] = GetAvatarMaterial(materials[i], shader);
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
                var bounds = renderer.localBounds;
                bounds.Expand(bounds.size.magnitude * 0.24f);
                renderer.localBounds = bounds;
            }

            for (int i = boardParts; i < bodyEnd; ++i)
            {
                foreach (var renderer in m_Model.GetChild(i).GetComponentsInChildren<Renderer>())
                    renderer.enabled = false;
            }
        }

        private Material GetAvatarMaterial(Material source, Shader shader)
        {
            source ??= Resources.Load<Material>("SkaterSurface");
            if (m_AvatarMaterials.TryGetValue(source, out var material))
                return material;

            material = new Material(shader) { name = source.name };
            Color color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") :
                source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
            string name = source.name.ToLowerInvariant();
            string textureName = name.Contains("eyebrow") ? "Brows" :
                name.Contains("eyelash") ? "Lashes" :
                name.Contains("low-poly") ? "Eyes" :
                name.Contains("teeth") ? "Teeth" :
                name.Replace('_', ' ').Contains("teen skater body") ? "Skin" : null;
            if (textureName != null)
            {
                material.SetTexture("_MainTex", Resources.Load<Texture2D>(kAvatarResources + textureName));
                color = Color.white;
                if (textureName is "Brows" or "Lashes")
                    material.SetFloat("_Cutoff", 0.38f);
            }
            material.SetColor("_Color", color);
            m_AvatarMaterials.Add(source, material);
            return material;
        }

        private void PosePunkAvatar(float frontAlignment, float backAlignment, Vector3 travel, float heelLift,
            bool switchPush)
        {
            if (m_AvatarHips == null)
                return;

            m_AvatarHips.position = m_Pelvis.position;
            m_AvatarHips.rotation = m_Model.rotation * m_Pelvis.localRotation * m_HipBind;
            m_AvatarChest.rotation = m_Chest.rotation * m_ChestBind;
            float gazeYaw = Vector3.SignedAngle(m_AvatarFaceInBoard, travel, Vector3.up);
            m_AvatarHead.rotation = m_Model.rotation * Quaternion.AngleAxis(gazeYaw, Vector3.up) * m_HeadBind;
            Vector3 ankleHeight = Vector3.up * 0.055f;
            m_AvatarFrontLeg.Pose(m_Model.TransformPoint(m_FrontShoe.localPosition + ankleHeight),
                m_FrontShin.position, m_Model, plantFoot: true, push: frontAlignment, fakie: m_FakiePose,
                travel: travel, heelLift: switchPush ? heelLift : 0f);
            m_AvatarBackLeg.Pose(m_Model.TransformPoint(m_PushShoe.localPosition + ankleHeight),
                m_PushShin.position, m_Model, plantFoot: true, push: backAlignment, fakie: m_FakiePose,
                travel: travel, heelLift: switchPush ? 0f : heelLift);
            m_AvatarFrontArm.Pose(m_FrontArm.Hand.position, m_FrontArm.Forearm.position, m_Model, plantFoot: false,
                extensionLimit: Mathf.Lerp(0.964f, 1f, AirGrabWeight()));
            m_AvatarBackArm.Pose(m_BackArm.Hand.position, m_BackArm.Forearm.position, m_Model, plantFoot: false,
                extensionLimit: 0.964f);
        }

        private void ReleasePunkAvatar()
        {
            ReleaseSkeletonOverlay();
            m_AvatarHips = m_AvatarChest = m_AvatarHead = null;
            foreach (var material in m_AvatarMaterials.Values)
                Destroy(material);
            m_AvatarMaterials.Clear();
        }
    }
}
