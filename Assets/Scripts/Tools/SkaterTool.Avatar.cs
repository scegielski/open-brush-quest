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
        private const string kStylizedPunkModel = "StylizedPunkSkater";
        private static readonly string[] kAvatarModels = { "PunkSkater", "MetalSkater", "EmoSkater", kStylizedPunkModel };
        private static readonly string[] kAvatarLabels = { "Punk", "Heavy metal", "Emo", "Stylized punk" };
        private const string kAvatarPreference = "Skater.Character";
        private const int kDefaultCharacterHeightPercent = 100;
        private const int kCharacterHeightStep = 5;
        internal const int MinCharacterHeightPercent = 50;
        internal const int MaxCharacterHeightPercent = 150;

        internal static int CharacterCount => kAvatarModels.Length;
        internal static int CharacterIndex => Mathf.Clamp(PlayerPrefs.GetInt(kAvatarPreference), 0, CharacterCount - 1);
        internal static string CharacterName => kAvatarLabels[CharacterIndex];
        internal static int CharacterHeightPercent => GetCharacterHeightPercent(CharacterIndex);

        internal static string CharacterHeightPreference(int character) => kAvatarPreference + "." + kAvatarModels[character] + ".Height";
        private static int GetCharacterHeightPercent(int character) =>
            Mathf.Clamp(PlayerPrefs.GetInt(CharacterHeightPreference(character), kDefaultCharacterHeightPercent),
                MinCharacterHeightPercent, MaxCharacterHeightPercent);

        private int m_AvatarBoardParts;
        private int m_AvatarFallbackEnd;
        private GameObject m_AvatarInstance;
        private readonly Dictionary<Material, Material> m_AvatarMaterials = new();
        private Transform m_AvatarHips;
        private Transform m_AvatarChest;
        private Transform m_AvatarHead;
        private float m_AvatarAnkleHeight;
        private float m_AvatarHeightMultiplier = 1f;
        private Vector3 m_NormalizedAvatarScale;
        private Quaternion m_HipBind;
        private Quaternion m_ChestBind;
        private Quaternion m_HeadBind;
        private Vector3 m_ChestBindPosition;
        private Vector3 m_HeadBindPosition;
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

            private const float kPoleSpread = 3f;
            private Vector3 m_PoleAxis;

            internal Transform End => m_End;
            internal Transform Bend => m_Lower;
            internal Vector3 PolePosition { get; private set; }

            internal Vector3 PoleOffsetMotion(Vector3 worldMotion)
            {
                // Invert the pole's display spread so it follows the controller one-to-one.
                return m_PoleAxis == Vector3.zero ? worldMotion
                    : worldMotion + Vector3.ProjectOnPlane(worldMotion, m_PoleAxis) * (1f / kPoleSpread - 1f);
            }

            public DrivenLimb(Transform upper, Transform lower, Transform end, Transform board, Transform toe = null)
            {
                m_Upper = upper;
                m_Lower = lower;
                m_End = end;
                float scale = board.lossyScale.x;
                m_UpperLength = Vector3.Distance(upper.position, lower.position) / scale;
                m_LowerLength = Vector3.Distance(lower.position, end.position) / scale;
                m_UpperBind = upper.localRotation;
                m_LowerBind = lower.localRotation;
                m_EndBind = end.localRotation;
                Quaternion endInBoard = Quaternion.Inverse(board.rotation) * end.rotation;
                Vector3 ankleToToe = toe != null ? Vector3.ProjectOnPlane(toe.position - end.position, board.up) : Vector3.zero;
                m_AnkleToShoeCenter = Quaternion.Inverse(end.rotation) * ankleToToe * (0.50f / scale);
                Vector3 toeDirection = board.InverseTransformVector(ankleToToe);
                float forwardYaw = Vector3.SignedAngle(toeDirection, Vector3.forward, Vector3.up);
                float reverseYaw = Vector3.SignedAngle(toeDirection, Vector3.back, Vector3.up);
                m_RegularFootInBoard = Quaternion.AngleAxis(forwardYaw * 0.31f, Vector3.up) * endInBoard;
                m_FakieFootInBoard = Quaternion.AngleAxis(reverseYaw * 0.31f, Vector3.up) * endInBoard;
                m_ToeDirectionInBoard = Quaternion.Inverse(endInBoard) * toeDirection;
            }

            public void Pose(Vector3 target, Vector3 bendTarget, Transform board, bool plantFoot,
                float heightMultiplier, float push = 0f, float fakie = 0f, float extensionLimit = 1f,
                Vector3 travel = default, float heelLift = 0f, float shoeRoll = 0f, SkaterPoseOffset? edit = null)
            {
                m_Upper.localRotation = m_UpperBind;
                m_Lower.localRotation = m_LowerBind;
                m_End.localRotation = m_EndBind;

                float scale = board.lossyScale.x * heightMultiplier;
                float upperLength = m_UpperLength * scale;
                float lowerLength = m_LowerLength * scale;
                Quaternion authoredRotation = edit.HasValue
                    ? board.rotation * edit.Value.Rotation * Quaternion.Inverse(board.rotation) : Quaternion.identity;
                Quaternion footRotation = Quaternion.identity;
                if (plantFoot)
                {
                    var ridingFoot = Quaternion.Slerp(m_RegularFootInBoard, m_FakieFootInBoard, fakie);
                    float yaw = Vector3.SignedAngle(ridingFoot * m_ToeDirectionInBoard, travel, Vector3.up);
                    var toeOff = Quaternion.AngleAxis(heelLift, Vector3.Cross(Vector3.up, travel));
                    var roll = Quaternion.AngleAxis(shoeRoll, ridingFoot * m_ToeDirectionInBoard);
                    footRotation = board.rotation * toeOff * Quaternion.AngleAxis(yaw * push, Vector3.up) *
                        roll * ridingFoot;
                    target += board.up * (RolledShoeLift(shoeRoll) * scale);
                    target -= footRotation * m_AnkleToShoeCenter * scale;
                }
                if (edit.HasValue)
                    target += board.TransformVector(edit.Value.Position);

                Vector3 start = m_Upper.position;
                Vector3 axis = target - start;
                if (axis.sqrMagnitude < 0.000001f)
                {
                    m_PoleAxis = Vector3.zero;
                    PolePosition = bendTarget;
                    return;
                }
                Vector3 direction = axis.normalized;
                m_PoleAxis = direction;
                Vector3 bendOffset = Vector3.ProjectOnPlane(bendTarget - start, direction);
                // Extend the control away from the limb axis without changing the bend plane
                // stored by existing keyframes.
                PolePosition = bendTarget + bendOffset * (kPoleSpread - 1f);
                Vector3 bend = bendOffset.normalized;
                if (bend == Vector3.zero)
                    bend = Vector3.ProjectOnPlane(board.right, direction).normalized;
                float distance = Mathf.Clamp(axis.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.0001f,
                    (upperLength + lowerLength) * extensionLimit - 0.0001f);
                float projected = (distance * distance + upperLength * upperLength - lowerLength * lowerLength) / (2f * distance);
                float offset = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - projected * projected));
                Vector3 middle = start + direction * projected + bend * offset;
                Vector3 reachable = start + direction * distance;

                m_Upper.rotation = Quaternion.FromToRotation(m_Lower.position - start, middle - start) * m_Upper.rotation;
                m_Lower.rotation = Quaternion.FromToRotation(m_End.position - m_Lower.position,
                    reachable - m_Lower.position) * m_Lower.rotation;
                if (plantFoot || edit.HasValue)
                    m_End.rotation = authoredRotation * (plantFoot ? footRotation : m_End.rotation);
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

        internal void CycleSkaterAvatar() => StepCharacter(1);

        internal void StepCharacter(int direction)
        {
            if (m_Model == null || direction == 0 || (IsAnimationTool ? !AnimationControlsAvailable : m_Body == null))
                return;

            int previous = CharacterIndex;
            int next = (previous + Math.Sign(direction) + CharacterCount) % CharacterCount;
            if (m_EditingAnimation)
            {
                SaveAnimationKeyframe();
                DisposeOnionSkins();
                m_AnimationEditorHover = null;
            }
            else
                ReleaseSkaterXRay();

            ReleasePunkAvatar();
            SetFallbackAvatarVisible(true);
            CreateSkaterAvatar(next);
            if (m_AvatarInstance == null)
                CreateSkaterAvatar(previous);
            else
            {
                PlayerPrefs.SetInt(kAvatarPreference, next);
                PlayerPrefs.Save();
            }

            if (m_EditingAnimation)
            {
                PoseAnimationPreview();
                UpdateSkeletonOverlay();
            }
            else
            {
                CreateSkaterXRay();
                PrepareSkaterOcclusion();
                OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                    InputManager.ControllerName.Brush, CharacterName + " skater", alsoConsole: false);
            }
        }

        internal void StepCharacterHeight(int direction)
        {
            if (!AnimationControlsAvailable || m_AvatarInstance == null || direction == 0)
                return;

            int character = CharacterIndex;
            int current = GetCharacterHeightPercent(character);
            int next = Mathf.Clamp(current + Math.Sign(direction) * kCharacterHeightStep,
                MinCharacterHeightPercent, MaxCharacterHeightPercent);
            if (next == current)
                return;

            PlayerPrefs.SetInt(CharacterHeightPreference(character), next);
            PlayerPrefs.Save();
            ApplyCharacterHeight(next);
            m_AnimationEditorHover = null;
            m_OnionSource = null;
            PoseAnimationPreview();
            UpdateSkeletonOverlay();
        }

        private void ApplyCharacterHeight(int percent)
        {
            m_AvatarHeightMultiplier = percent / (float)kDefaultCharacterHeightPercent;
            m_AvatarInstance.transform.localScale = m_NormalizedAvatarScale * m_AvatarHeightMultiplier;
        }

        private void SetFallbackAvatarVisible(bool visible)
        {
            for (int i = m_AvatarBoardParts; i < m_AvatarFallbackEnd; ++i)
            {
                foreach (var renderer in m_Model.GetChild(i).GetComponentsInChildren<Renderer>())
                    renderer.enabled = visible;
            }
        }

        private void CreateSkaterAvatar(int? style = null, bool showSkeleton = true)
        {
            int character = style ?? CharacterIndex;
            string modelName = kAvatarModels[character];
            var asset = Resources.Load<GameObject>(kAvatarResources + modelName);
            var shader = Resources.Load<Shader>(kAvatarResources + "PunkSkaterSurface");
            if (asset == null || shader == null)
                return;

            var instance = Instantiate(asset, m_Model, false);
            instance.name = kAvatarLabels[character] + " skater";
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
            m_NormalizedAvatarScale = instance.transform.localScale;
            m_AvatarAnkleHeight = modelName == kStylizedPunkModel
                ? m_Model.InverseTransformVector((leftFoot.position + rightFoot.position) * 0.5f -
                    instance.transform.position).y
                : 0.055f;
            var animator = instance.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            m_AvatarHips = hips;
            m_AvatarChest = chest;
            m_AvatarHead = head;
            m_HipBind = Quaternion.Inverse(m_Model.rotation) * hips.rotation;
            m_ChestBind = Quaternion.Inverse(m_Model.rotation) * chest.rotation;
            m_HeadBind = Quaternion.Inverse(m_Model.rotation) * head.rotation;
            m_ChestBindPosition = chest.localPosition;
            m_HeadBindPosition = head.localPosition;
            var leftToe = FindRigBone(bones, "LeftToeBase");
            var rightToe = FindRigBone(bones, "RightToeBase");
            m_AvatarFaceInBoard = Vector3.right;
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
            if (showSkeleton)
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

            m_AvatarInstance = instance;
            ApplyCharacterHeight(GetCharacterHeightPercent(character));
            SetFallbackAvatarVisible(false);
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
            string textureName = name.Contains("stylizedpunkalbedo") ? "StylizedPunkAlbedo" :
                name.Contains("eyebrow") ? "Brows" :
                name.Contains("eyelash") ? "Lashes" :
                name.Contains("low-poly") ? "Eyes" :
                name.Contains("teeth") ? "Teeth" :
                name.Contains("metalskaterhair") ? "MetalSkaterHair" :
                name.Contains("emoskaterhair") ? "EmoSkaterHair" :
                name.Replace('_', ' ').Contains("teen skater body") ? "Skin" : null;
            if (textureName != null)
            {
                material.SetTexture("_MainTex", Resources.Load<Texture2D>(kAvatarResources + textureName));
                color = Color.white;
                if (textureName is "Brows" or "Lashes")
                    material.SetFloat("_Cutoff", 0.38f);
                else if (textureName is "MetalSkaterHair" or "EmoSkaterHair")
                    material.SetFloat("_Cutoff", 0.35f);
            }
            material.SetColor("_Color", color);
            m_AvatarMaterials.Add(source, material);
            return material;
        }

        private void PosePunkAvatar(float frontAlignment, float backAlignment, Vector3 travel, float heelLift,
            bool switchPush, Quaternion bodyRoll, Vector3 pelvisOffset, SkaterPoseOffset torsoEdit)
        {
            if (m_AvatarHips == null)
                return;

            float heightMultiplier = m_AvatarHeightMultiplier;
            Vector3 pelvis = m_Pelvis.position;
            Vector3 hipTarget = pelvis;
            if (heightMultiplier != 1f)
            {
                // Measure the nominal hip height from the feet on the deck. Authored offsets
                // still use the same physical units as the board and other animation targets.
                Vector3 boardStance = m_BoardVisuals.TransformPoint(Vector3.up * kFrontFoot.y);
                Vector3 up = m_Model.up;
                float hipHeight = Vector3.Dot(pelvis - m_Model.TransformVector(pelvisOffset) - boardStance, up);
                hipTarget += up * (hipHeight * (heightMultiplier - 1f));
            }

            Vector3 FitRiderTarget(Vector3 target) =>
                heightMultiplier == 1f ? target : hipTarget + (target - pelvis) * heightMultiplier;

            m_AvatarHips.position = hipTarget;
            m_AvatarHips.rotation = m_Model.rotation * m_Pelvis.localRotation * m_HipBind;
            Vector3 torsoOffset = m_Model.TransformVector(torsoEdit.Position);
            m_AvatarChest.localPosition = m_ChestBindPosition;
            m_AvatarChest.position += torsoOffset;
            m_AvatarChest.rotation = m_Chest.rotation * m_ChestBind;
            var headEdit = AnimationOffset(SkaterPoseTarget.Head);
            m_AvatarHead.localPosition = m_HeadBindPosition;
            m_AvatarHead.position += m_Model.TransformVector(headEdit.Position);
            float gazeYaw = Vector3.SignedAngle(m_AvatarFaceInBoard, travel, Vector3.up);
            m_AvatarHead.rotation = m_Model.rotation * headEdit.Rotation * bodyRoll *
                Quaternion.AngleAxis(gazeYaw, Vector3.up) * m_HeadBind;

            // Keep the shoe targets in board space. Only the ankle-to-shoe offset grows with the avatar.
            Vector3 ankleHeight = Vector3.up * (m_AvatarAnkleHeight * heightMultiplier);
            float fakie = m_EditingAnimation ? 0f : m_FakiePose;
            float ollieRoll = OllieFrontFootRoll();
            Vector3 frontKnee = FitRiderTarget(m_FrontShin.position) +
                m_Model.TransformVector(AnimationOffset(SkaterPoseTarget.FrontKnee).Position);
            Vector3 backKnee = FitRiderTarget(m_PushShin.position) +
                m_Model.TransformVector(AnimationOffset(SkaterPoseTarget.BackKnee).Position);
            m_AvatarFrontLeg.Pose(m_BoardVisuals.TransformPoint(m_FrontShoe.localPosition + ankleHeight),
                frontKnee, m_BoardVisuals, plantFoot: true, heightMultiplier, push: frontAlignment, fakie: fakie,
                travel: travel, heelLift: switchPush ? heelLift : 0f, shoeRoll: OlliePoseDirection > 0f ? ollieRoll : 0f,
                edit: AnimationOffset(SkaterPoseTarget.FrontFoot));
            m_AvatarBackLeg.Pose(m_BoardVisuals.TransformPoint(m_PushShoe.localPosition + ankleHeight),
                backKnee, m_BoardVisuals, plantFoot: true, heightMultiplier, push: backAlignment, fakie: fakie,
                travel: travel, heelLift: switchPush ? 0f : heelLift, shoeRoll: OlliePoseDirection < 0f ? ollieRoll : 0f,
                edit: AnimationOffset(SkaterPoseTarget.BackFoot));

            Vector3 FitArmTarget(Vector3 target) => heightMultiplier == 1f
                ? target : FitRiderTarget(target - torsoOffset) + torsoOffset;
            float armReach = Mathf.Lerp(0.964f, 0.994f, OllieArmLift());
            float grab = AirGrabWeight();
            Vector3 frontElbow = FitArmTarget(m_FrontArm.Forearm.position) +
                m_Model.TransformVector(AnimationOffset(SkaterPoseTarget.FrontElbow).Position);
            Vector3 backElbow = FitArmTarget(m_BackArm.Forearm.position) +
                m_Model.TransformVector(AnimationOffset(SkaterPoseTarget.BackElbow).Position);
            Vector3 frontHand = FitArmTarget(m_FrontArm.Hand.position);
            if (grab > 0f && heightMultiplier != 1f)
            {
                // The hand still reaches for the same grip point as the board is grabbed.
                Vector3 grip = m_Model.TransformPoint(AirGrabTarget(AirPoseSpin));
                frontHand += (grip - FitArmTarget(grip)) * grab;
            }

            m_AvatarFrontArm.Pose(frontHand, frontElbow, m_Model, plantFoot: false, heightMultiplier,
                extensionLimit: Mathf.Lerp(armReach, 1f, grab), edit: AnimationOffset(SkaterPoseTarget.FrontHand));
            m_AvatarBackArm.Pose(FitArmTarget(m_BackArm.Hand.position), backElbow, m_Model,
                plantFoot: false, heightMultiplier, extensionLimit: armReach, edit: AnimationOffset(SkaterPoseTarget.BackHand));
        }

        private void ReleasePunkAvatar()
        {
            ReleaseSkeletonOverlay();
            if (m_AvatarInstance != null)
            {
                m_AvatarInstance.SetActive(false);
                Destroy(m_AvatarInstance);
                m_AvatarInstance = null;
            }
            m_AvatarHips = m_AvatarChest = m_AvatarHead = null;
            foreach (var material in m_AvatarMaterials.Values)
                Destroy(material);
            m_AvatarMaterials.Clear();
        }
    }
}
