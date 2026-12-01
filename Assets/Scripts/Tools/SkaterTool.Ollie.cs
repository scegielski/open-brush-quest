// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        private const float kOllieMaxCharge = 0.70f;
        private const float kOllieMaxHeight = 1.55f;
        private bool m_OlliePressed;
        private bool m_OllieReleased;
        private float m_OllieCharge;
        private float m_OllieTime;
        private float m_OllieDuration;
        private float m_OllieDirection;
        private float m_OllieTravelDirection;
        private int m_OllieTrigger;
        private float m_OllieLanding;
        private float m_OllieLandingArmLift;
        private float m_OlliePoseStrength;
        private bool m_OllieFromTransition;
        private Vector3 m_OllieTakeoffNormal;
        private Vector3 m_OllieTakeoffPosition;
        private Vector3 m_OllieWallInward;
        private float m_OllieWallWeight;
        private Collider m_OllieFace;
        private float m_OllieFaceGrace;
        private Collider m_OllieLandingSurface;
        private AudioSource m_OllieChargeAudio;
        private AudioClip m_OllieChargeTone;

        internal static float OllieHeightMeters(float charge) =>
            Mathf.SmoothStep(0.06f, kOllieMaxHeight, Mathf.Clamp01(charge / kOllieMaxCharge));

        internal static float OllieChargePitch(float charge) =>
            Mathf.Lerp(0.80f, 1.85f, Mathf.Clamp01(charge / kOllieMaxCharge));

        internal static Vector3 OllieLaunchVelocity(Vector3 velocity, Vector3 normal, float popSpeed, bool fromTransition)
        {
            if (!fromTransition)
                return Vector3.ProjectOnPlane(velocity, Vector3.up) + Vector3.up * popSpeed;

            Vector3 pop = Vector3.Slerp(normal, Vector3.up, 0.45f) * popSpeed;
            Vector3 launch = Vector3.ProjectOnPlane(velocity, normal) + pop;
            launch.y = Mathf.Max(launch.y, popSpeed * 0.45f);
            float follow = OllieWallWeight(normal);
            Vector3 inward = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            float drift = Vector3.Dot(launch, inward);
            launch.y = Mathf.Lerp(launch.y, Mathf.Max(velocity.y + popSpeed, popSpeed * 0.65f), follow);
            Vector3 across = Vector3.Cross(Vector3.up, inward);
            return launch + inward * ((popSpeed * 0.045f - drift) * follow) -
                across * (Vector3.Dot(launch, across) * follow * 0.72f);
        }

        private static float OllieWallWeight(Vector3 normal) =>
            Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.24f, 0.68f, normal.y));

        internal static Vector3 SteerOllie(Vector3 boardHeading, Vector3 desiredTravel, float direction,
            float strength, bool fromTransition, float dt)
        {
            if (strength <= 0f || desiredTravel == Vector3.zero)
                return boardHeading;

            float angle = Vector3.SignedAngle(boardHeading * direction, desiredTravel, Vector3.up);
            float turnLimit = (fromTransition ? 490f : 290f) * strength * dt;
            return Quaternion.AngleAxis(Mathf.Clamp(angle, -turnLimit, turnLimit), Vector3.up) * boardHeading;
        }

        private bool UpdateOllie(bool grounded, bool onTransition, RaycastHit hit, Vector3 velocity, bool activeInput, float dt)
        {
            Vector3 normal = hit.normal;
            if (m_OllieTime > 0f)
            {
                ReadOllieCharge(false, dt);
                m_OllieTime += dt;
                if (TryLandObstacleGrind(velocity, dt))
                    return true;
                bool touchedDown = grounded && m_OllieTime > 0.12f && Vector3.Dot(velocity, normal) <= 0.12f * RideMeter;
                bool clearedCoping = m_OllieTime > 0.12f && TryRecoverCopingLanding(m_OllieLandingSurface, grounded, hit);
                if (!clearedCoping && !touchedDown && m_OllieTime < m_OllieDuration + 0.7f)
                {
                    if (m_OllieWallWeight > 0f)
                    {
                        Vector3 guided = AirInsetVelocity(velocity, m_Body.position, m_OllieTakeoffPosition,
                            m_OllieWallInward, 0.08f * RideMeter, RideMeter);
                        m_Body.linearVelocity = Vector3.Lerp(velocity, guided, m_OllieWallWeight);
                    }
                    if (activeInput)
                        m_Heading = SteerOllie(m_Heading, m_DesiredTravel, m_OllieTravelDirection, m_SteeringStrength, m_OllieFromTransition, dt);
                    return true;
                }
                bool landed = grounded || clearedCoping;
                m_OllieLandingArmLift = landed ? OllieArmLift() : 0f;
                m_OllieTime = 0f;
                m_OllieLandingSurface = null;
                m_LandingCrouch = landed ? Mathf.Lerp(0.28f, 0.48f, m_OlliePoseStrength) : 0f;
                m_OllieLanding = landed ? 0.28f : 0f;
                return clearedCoping;
            }

            m_OllieFaceGrace = Mathf.Max(0f, m_OllieFaceGrace - dt);
            if (onTransition && normal.y < 0.86f)
            {
                m_OllieFace = hit.collider;
                m_OllieFaceGrace = 0.16f;
            }

            Vector3 rimNormal = default;
            bool atLip = (m_OlliePressed || m_OllieCharge > 0f) && m_OllieFaceGrace > 0f &&
                TryOllieLipFrame(grounded ? hit.collider : null, out rimNormal);
            // A brief gap at the seam between two rideable meshes must not cancel a charged pop.
            bool recentSupport = !grounded && m_OllieCharge > 0f && m_RideContactGrace > 0.06f &&
                m_RideSupport != null;
            normal = atLip ? rimNormal : recentSupport ? m_RideNormal : normal;
            bool fromTransition = onTransition || atLip || normal.y < 0.985f;
            bool canCharge = (grounded || atLip || recentSupport) && m_AirTime <= 0f && m_KickTurnTime <= 0f;
            if (!ReadOllieCharge(canCharge, dt))
                return false;

            float height = OllieHeightMeters(m_OllieCharge);
            Vector3 launch = OllieLaunchVelocity(velocity, normal, OlliePopSpeed(height), fromTransition);
            m_OllieLandingSurface = atLip ? m_OllieFace : onTransition ? hit.collider : null;
            if (recentSupport && m_AirRamps.Contains(m_RideSupport))
                m_OllieLandingSurface = m_RideSupport;
            BeginOllie(launch, normal, fromTransition, height, dt);
            return true;
        }

        private bool TryOllieLipFrame(Collider contact, out Vector3 normal)
        {
            normal = default;
            if (m_OllieFace == null || (contact != null && contact != m_OllieFace))
                return false;

            Vector3 position = m_Body.position;
            float best = Mathf.Pow(0.42f * RideMeter, 2f);
            foreach (var rail in m_RampLips)
            {
                if (rail.Surface != m_OllieFace || rail.Bounds.SqrDistance(position) > best)
                    continue;
                float along = rail.NearestDistance(position);
                Vector3 sample = rail.Sample(along, out _);
                Vector3 inward = rail.Inward(along);
                float distance = (position - sample).sqrMagnitude;
                // Taking off from the deck itself should still be a flat-ground ollie.
                if (distance >= best || inward == Vector3.zero || position.y > sample.y + 0.14f * RideMeter ||
                    Vector3.Dot(position - sample, inward) < -0.05f * RideMeter)
                    continue;
                best = distance;
                normal = FindDropInNormal(rail.Surface, sample, inward);
            }
            return normal != Vector3.zero;
        }

        internal static int OllieTriggerDirection(bool rightPressed, bool leftPressed) =>
            rightPressed ? 1 : leftPressed ? -1 : 0;

        private void QueueOllieTriggers(bool right, bool left)
        {
            if (m_OllieTrigger == 0)
            {
                m_OllieTrigger = OllieTriggerDirection(right && !m_GrabTriggerHeld, left && !m_LeftTriggerHeld);
                m_OlliePressed = m_OllieTrigger != 0;
            }
            m_OllieReleased |= m_OllieTrigger > 0 && !right && m_GrabTriggerHeld ||
                m_OllieTrigger < 0 && !left && m_LeftTriggerHeld;
        }

        private bool OllieTriggerHeld => m_OllieTrigger > 0 ? m_GrabTriggerHeld :
            m_OllieTrigger < 0 && m_LeftTriggerHeld;

        private bool ReadOllieCharge(bool canCharge, float dt)
        {
            bool pressed = m_OlliePressed;
            bool released = m_OllieReleased;
            m_OlliePressed = m_OllieReleased = false;
            if (!canCharge)
            {
                m_OllieCharge = 0f;
                m_OllieTrigger = 0;
            }
            else if (pressed || (m_OllieCharge > 0f && OllieTriggerHeld))
                m_OllieCharge = Mathf.Min(kOllieMaxCharge, m_OllieCharge + dt);
            return released && m_OllieCharge > 0f;
        }

        private float OlliePopSpeed(float height) => Mathf.Sqrt(2f * Mathf.Abs(Physics.gravity.y) * height) * RideMeter;

        private void BeginOllie(Vector3 launch, Vector3 normal, bool onTransition, float height, float dt)
        {
            m_VertDropSurface = null;
            m_OllieFromTransition = onTransition;
            m_OllieTakeoffNormal = onTransition ? normal : Vector3.up;
            m_OllieTakeoffPosition = m_Body.position;
            m_OllieWallInward = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            m_OllieWallWeight = onTransition ? OllieWallWeight(normal) : 0f;
            m_Body.linearVelocity = launch;
            m_OllieDuration = launch.y * 2f / (Mathf.Abs(Physics.gravity.y) * RideMeter);
            m_OllieDirection = m_OllieTrigger < 0 ? -1f : 1f;
            m_OllieTravelDirection = m_RidingFakie ? -1f : 1f;
            m_OllieTrigger = 0;
            m_OllieLanding = 0f;
            m_OlliePoseStrength = Mathf.Lerp(0.72f, 1f, height / kOllieMaxHeight);
            m_OllieTime = dt;
            m_OllieCharge = m_PushTime = m_RollingSpeed = 0f;
            m_RampApproachTime = m_KickTurnReady = 0f;
            m_LastTileSurface = null;
            ResetPump();
            PlayRideSound(m_Ollie, 0.66f);
        }

        private bool TryOllieFromGrind(float dt)
        {
            if (!ReadOllieCharge(true, dt))
                return false;

            Vector3 contact = m_GrindRail.Sample(m_GrindDistance, out var tangent);
            Vector3 inward = m_GrindRail.Inward(m_GrindDistance);
            bool intoRamp = inward != Vector3.zero &&
                (m_GrindMove == CopingMove.SlashGrind || Vector3.Dot(m_DesiredTravel, inward) > 0.15f);
            float height = OllieHeightMeters(m_OllieCharge);
            Vector3 travel = Vector3.ProjectOnPlane(tangent * m_GrindVelocity, Vector3.up);
            if (intoRamp)
                travel += inward * (0.32f * RideMeter);
            m_Body.isKinematic = false;
            m_Body.position = contact + Vector3.up * (WheelRadius + 0.06f * RideMeter);
            if (intoRamp)
                m_Body.position += inward * (0.12f * RideMeter);
            Collider surface = m_GrindRail.Surface;
            m_GrindRail = null;
            m_GrindCooldown = 0.40f;
            Vector3 normal = intoRamp && surface != null ? FindDropInNormal(surface, contact, inward) : Vector3.up;
            m_OllieLandingSurface = intoRamp ? surface : null;
            bool fromRamp = m_OllieLandingSurface != null;
            Vector3 launch = OllieLaunchVelocity(travel, normal, OlliePopSpeed(height), fromRamp);
            BeginOllie(launch, normal, fromRamp, height, dt);
            return true;
        }

        private bool PosingOllie => m_EditingAnimation
            ? PreviewingOllie && m_AnimationEditorTime >= 0f && m_AnimationEditorTime <= 1f : m_OllieTime > 0f;
        private float OlliePoseDirection => m_EditingAnimation ? (PreviewingOllie ? 1f : 0f) : m_OllieDirection;
        private float OlliePoseStrength => m_EditingAnimation ? (PreviewingOllie ? 1f : 0f) : m_OlliePoseStrength;
        private float OlliePoseCharge => m_EditingAnimation
            ? PreviewingOllie && m_AnimationEditorTime < 0f
                ? kOllieMaxCharge * Mathf.InverseLerp(SkaterPoseClip.OllieTimes[0], 0f, m_AnimationEditorTime) : 0f
            : RenderElapsed(m_OllieCharge);
        private float OllieProgress => m_EditingAnimation ? Mathf.Clamp01(m_AnimationEditorTime) :
            m_OllieTime > 0f ? Mathf.Clamp01(RenderElapsed(m_OllieTime) / m_OllieDuration) : 0f;
        private float OllieLandingProgress => m_EditingAnimation
            ? Mathf.InverseLerp(1f, SkaterPoseClip.OllieTimes[^1], m_AnimationEditorTime)
            : m_OllieLanding > 0f ? RenderElapsed(0.28f - m_OllieLanding) / 0.28f : 1f;

        private float OllieTuck() => PosingOllie
            ? 0.88f * OlliePoseStrength * OllieEnvelope(OllieProgress, 0.08f, 0.38f, 0.54f, 0.93f)
            : 0f;

        private float OllieLevelOut() => OlliePoseStrength *
            OllieEnvelope(OllieProgress, 0.26f, 0.47f, 0.61f, 0.91f);

        private float OllieArmLift()
        {
            if (PosingOllie)
                return OlliePoseStrength * OllieEnvelope(OllieProgress, 0f, 0.24f, 0.57f, 1.08f);
            float lift = m_EditingAnimation
                ? PreviewingOllie && m_AnimationEditorTime > 1f ? OllieEnvelope(1f, 0f, 0.24f, 0.57f, 1.08f) : 0f
                : m_OllieLandingArmLift;
            return lift * Mathf.SmoothStep(0f, 1f, 1f - OllieLandingProgress);
        }

        private float OllieLandingWeight() => (m_EditingAnimation ? m_AnimationEditorTime > 1f : m_OllieLanding > 0f)
            ? OlliePoseStrength * OllieEnvelope(OllieLandingProgress, -0.08f, 0.2f, 0.26f, 1f) : 0f;

        private float OllieFrontFootRoll() =>
            OllieShoeRoll(OllieProgress, OlliePoseDirection) * Mathf.Lerp(0.84f, 1f, OlliePoseStrength);

        internal static float OllieShoeRoll(float phase, float direction) =>
            72f * direction * OllieEnvelope(phase, 0.045f, 0.19f, 0.33f, 0.63f);

        internal static float RolledShoeLift(float degrees)
        {
            // Raise the shoe by the change in its lowest edge when it rolls off the sole.
            float angle = Mathf.Abs(degrees) * Mathf.Deg2Rad;
            return 0.046f * Mathf.Sin(angle) + 0.035f * (Mathf.Cos(angle) - 1f);
        }

        private static float OllieEnvelope(float phase, float start, float peak, float hold, float end) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, peak, phase)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(hold, end, phase)));

        internal static Vector3 OllieFootOffset(float phase, bool leading, float direction)
        {
            if (leading)
            {
                float setup = OllieEnvelope(phase, 0f, 0.06f, 0.10f, 0.27f);
                float slide = OllieEnvelope(phase, 0.05f, 0.27f, 0.43f, 0.86f);
                // Follow the rise of the nose or tail while the outer edge drags along the deck.
                return new Vector3(0f, 0.036f * slide, (0.12f * slide - 0.064f * setup) * direction);
            }
            float pop = OllieEnvelope(phase, 0f, 0.11f, 0.16f, 0.37f);
            float follow = OllieEnvelope(phase, 0.25f, 0.46f, 0.55f, 0.87f);
            return new Vector3(0f, 0.095f * follow - 0.041f * pop, (0.026f * follow - 0.11f * pop) * direction);
        }

        private static float OlliePitch(float phase, float strength)
        {
            float pop = OllieEnvelope(phase, 0f, 0.10f, 0.14f, 0.41f);
            float level = OllieEnvelope(phase, 0.31f, 0.49f, 0.58f, 0.82f);
            return strength * (-40f * pop + 4f * level);
        }

        private Quaternion OllieRotation(Vector3 surfaceBelow)
        {
            float phase = OllieProgress;
            float pitch = OlliePitch(phase, m_OlliePoseStrength);
            float levelBlend = Mathf.SmoothStep(0f, 1f, phase / 0.38f) * (1f - 0.88f * m_OllieWallWeight);
            Vector3 up = Vector3.Slerp(m_OllieTakeoffNormal, Vector3.up, levelBlend);
            if (m_OllieWallWeight < 0.5f || surfaceBelow.y < 0.86f)
                up = Vector3.Slerp(up, surfaceBelow, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 1f, phase)));
            Vector3 forward = RideForward(m_Heading, up);
            if (m_OllieWallWeight > 0.5f)
            {
                float steeringAngle = Vector3.SignedAngle(-m_OllieWallInward, m_Heading, Vector3.up);
                forward = Quaternion.AngleAxis(steeringAngle, up) * -DropInForward(m_OllieWallInward, up);
                pitch *= 0.40f;
            }
            return Quaternion.LookRotation(forward, up) * Quaternion.Euler(pitch * m_OllieDirection, 0f, 0f);
        }

        private void CreateOllieChargeAudio(GameObject parent)
        {
            const int rate = 22050;
            var samples = new float[rate / 10];
            for (int i = 0; i < samples.Length; ++i)
            {
                float phase = 2f * Mathf.PI * 24f * i / samples.Length;
                samples[i] = 0.70f * Mathf.Sin(phase) + 0.13f * Mathf.Sin(phase * 2f);
            }
            m_OllieChargeTone = AudioClip.Create("Ollie charge", samples.Length, 1, rate, false);
            m_OllieChargeTone.SetData(samples, 0);
            m_OllieChargeAudio = CreateAudio(parent, m_OllieChargeTone, loop: true);
            m_OllieChargeAudio.spatialBlend = 0f;
        }

        private void UpdateOllieChargeAudio()
        {
            if (m_OllieChargeAudio == null)
                return;
            bool charging = m_OllieCharge > 0f && OllieTriggerHeld;
            m_OllieChargeAudio.pitch = OllieChargePitch(m_OllieCharge);
            m_OllieChargeAudio.volume = Mathf.MoveTowards(m_OllieChargeAudio.volume, charging ? 0.24f : 0f,
                (charging ? 4f : 10f) * Time.unscaledDeltaTime);
            if (charging && !m_OllieChargeAudio.isPlaying)
                m_OllieChargeAudio.Play();
            if (!charging && m_OllieChargeAudio.isPlaying && m_OllieChargeAudio.volume == 0f)
                m_OllieChargeAudio.Stop();
        }

        private void ReleaseOllieChargeAudio()
        {
            if (m_OllieChargeAudio != null)
                m_OllieChargeAudio.Stop();
            if (m_OllieChargeTone != null)
                Destroy(m_OllieChargeTone);
            m_OllieChargeAudio = null;
            m_OllieChargeTone = null;
        }

        private void ResetOllie()
        {
            m_OlliePressed = m_OllieReleased = false;
            m_OllieTrigger = 0;
            m_OllieLanding = 0f;
            m_OllieCharge = m_OllieTime = m_OllieFaceGrace = 0f;
            m_OllieLandingSurface = m_OllieFace = null;
        }
    }
}
