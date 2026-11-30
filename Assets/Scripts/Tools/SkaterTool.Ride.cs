// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    internal sealed partial class SkaterTool
    {
        internal enum CopingMove { None, Grind, Air, AxleStall, RockAndRoll, Boardslide, FiftyFifty, SlashGrind }

        internal static CopingMove SelectCopingMove(Vector3 travel, Vector3 railTangent, float speedMeters,
            bool wantsFiftyFifty = false)
        {
            travel = Vector3.ProjectOnPlane(travel, Vector3.up);
            railTangent = Vector3.ProjectOnPlane(railTangent, Vector3.up);
            if (travel.sqrMagnitude < 0.00001f || railTangent.sqrMagnitude < 0.00001f)
                return CopingMove.None;

            bool shallow = IsShallowCopingApproach(travel, railTangent);
            if (wantsFiftyFifty && shallow && speedMeters >= 0.65f)
                return CopingMove.FiftyFifty;
            if (speedMeters <= 1.4f)
                return shallow ? CopingMove.AxleStall : CopingMove.RockAndRoll;
            if (speedMeters < 3.2f)
                return shallow ? CopingMove.SlashGrind : CopingMove.Boardslide;
            return shallow ? CopingMove.SlashGrind : CopingMove.Air;
        }

        private static bool IsShallowCopingApproach(Vector3 travel, Vector3 tangent) =>
            Mathf.Abs(Vector3.Dot(travel.normalized, tangent.normalized)) >= 0.70710578f;

        private float GrindHeight => kTruckGrindHeight * RideMeter;
        private float GrindRange => 0.23f * RideMeter;
        private float MinGrindSpeed => 0.85f * RideMeter;

        private sealed class CopingRail
        {
            public readonly Vector3[] Points;
            public readonly float[] Distances;
            public readonly Bounds Bounds;
            public readonly bool Closed;
            public bool Steel;
            public bool HasDeck;
            public int TileRows;
            public float TileStartBelowLip;
            public Vector3[] FaceDirections;
            public Collider Surface;
            public float Length => Distances[Distances.Length - 1];

            public CopingRail(Vector3[] points)
            {
                Points = points;
                Distances = new float[points.Length];
                var bounds = new Bounds(points[0], Vector3.zero);
                for (int i = 1; i < points.Length; ++i)
                {
                    Distances[i] = Distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
                    bounds.Encapsulate(points[i]);
                }

                Bounds = bounds;
                Closed = points.Length > 3 && (points[0] - points[points.Length - 1]).sqrMagnitude < 0.0001f;
            }

            public Vector3 Sample(float distance, out Vector3 tangent)
            {
                int found = System.Array.BinarySearch(Distances, distance);
                int index = Mathf.Clamp(found >= 0 ? found : ~found, 1, Points.Length - 1);
                Vector3 a = Points[index - 1];
                Vector3 b = Points[index];
                tangent = (b - a).normalized;
                return Vector3.Lerp(a, b, Mathf.InverseLerp(Distances[index - 1], Distances[index], distance));
            }

            public Vector3 Inward(float distance)
            {
                if (FaceDirections == null)
                    return Vector3.zero;
                int found = System.Array.BinarySearch(Distances, distance);
                int index = Mathf.Clamp(found >= 0 ? found : ~found, 1, Points.Length - 1);
                return Vector3.ProjectOnPlane(Vector3.Lerp(FaceDirections[index - 1], FaceDirections[index],
                    Mathf.InverseLerp(Distances[index - 1], Distances[index], distance)), Vector3.up).normalized;
            }

            public float NearestDistance(Vector3 point)
            {
                float best = float.PositiveInfinity;
                float distance = 0f;
                for (int i = 1; i < Points.Length; ++i)
                {
                    Vector3 segment = Points[i] - Points[i - 1];
                    if (segment.sqrMagnitude < 0.0001f)
                        continue;
                    float t = Mathf.Clamp01(Vector3.Dot(point - Points[i - 1], segment) / segment.sqrMagnitude);
                    float squared = (point - (Points[i - 1] + segment * t)).sqrMagnitude;
                    if (squared < best)
                    {
                        best = squared;
                        distance = Mathf.Lerp(Distances[i - 1], Distances[i], t);
                    }
                }
                return distance;
            }
        }

        private readonly List<CopingRail> m_CopingRails = new();
        private CopingRail m_GrindRail;
        private float m_GrindDistance;
        private float m_GrindVelocity;
        private float m_GrindTime;
        private const float kRollOnGrindDuration = 0.16f;
        private bool m_GrindRollOn;
        private Vector3 m_RollOnStart;
        private Vector3 m_RollOnRailStart;
        private Quaternion m_RollOnRotation;
        private float m_FiveOPitch;
        private float m_GrindHapticTime;
        private float m_SlashGrindDuration;
        private float m_BoardslideHeadingSign;
        private Quaternion m_BoardslideStart;
        private float m_FiftyFiftyRequest;
        private bool m_FiftyFiftyHeld;
        private CopingMove m_GrindMove;
        private Vector3 m_BoardslideInward;
        private float m_GrindCooldown;
        private float m_RollingSpeed;
        private AudioSource m_RollAudio;
        private AudioSource m_GrindAudio;
        private AudioSource m_SteelAudio;
        private AudioSource m_WheelSpinAudio;
        private AudioSource m_SlideAudio;
        private AudioSource m_BoardSlideAudio;
        private AudioClip[] m_WheelSlides;
        private int m_NextWheelSlide;
        private AudioSource m_ImpactAudio;
        private AudioClip m_TailScrape;
        private AudioClip m_TailDrop;
        private AudioClip m_TailTap;
        private AudioClip m_Ollie;
        private AudioClip m_OllieLand;
        private AudioClip m_PumpSound;

        private void AddCopingRail(Stroke stroke, BrushDescriptor brush, Transform canvas, bool modular, Collider surface)
        {
            var samples = stroke.m_ControlPoints;
            if (samples == null || samples.Length < (modular ? 1 : 2))
                return;

            Vector3[] positions;
            List<Vector3> faceDirections = null;
            if (modular)
            {
                positions = ModularCopingBrush.GetGrindPath(stroke);
                for (int i = 0; i < positions.Length; ++i)
                    positions[i] = canvas.TransformPoint(positions[i]);
            }
            else
            {
                bool standaloneSteel = TransitionBrush.IsStandaloneSteelCoping(brush);
                if (!standaloneSteel && !TransitionBrush.IsStandalonePoolCoping(brush) &&
                    !TransitionBrush.IsTransition(brush))
                    return;

                var points = new List<Vector3>(samples.Length);
                bool transition = TransitionBrush.IsTransition(brush);
                if (transition)
                    faceDirections = new List<Vector3>(samples.Length);
                bool closed = transition && SplineCurve.IsClosed(stroke);
                float steelRadius = standaloneSteel ? TransitionBrush.SteelDiameterInchesFor(stroke) *
                    0.5f * TransitionBrush.UnitsPerInch * stroke.m_BrushScale : 0f;
                for (int i = 0; i < samples.Length; ++i)
                {
                    var point = canvas.TransformPoint(samples[i].m_Pos + Vector3.up * steelRadius);
                    if (points.Count > 0 && (point - points[points.Count - 1]).sqrMagnitude <= 0.000001f)
                        continue;
                    points.Add(point);
                    if (transition)
                        faceDirections.Add(canvas.TransformDirection(TransitionBrush.RideFaceDirection(stroke, i, closed)));
                }
                if (points.Count < 2)
                    return;
                positions = points.ToArray();
            }

            var finish = TransitionBrush.OptionsFor(brush, stroke);
            bool steel = TransitionBrush.IsStandaloneSteelCoping(brush) || finish.Coping == TransitionBrush.CopingKind.Steel;
            var rail = new CopingRail(positions)
            {
                Steel = steel, Surface = surface, HasDeck = finish.Deck, FaceDirections = faceDirections?.ToArray(),
                TileRows = finish.Tile ? TransitionBrush.TileRowsForPercent(stroke.m_TransitionFinish.TileRepeatPercent) : 0,
                TileStartBelowLip = finish.Tile ? canvas.TransformVector(
                    Vector3.up * TransitionBrush.TileStartBelowCoping(stroke, finish.Coping)).magnitude : 0f
            };
            if (TransitionBrush.IsTransition(brush))
                m_RampLips.Add(rail);
            if (modular || TransitionBrush.IsStandalonePoolCoping(brush) ||
                TransitionBrush.IsStandaloneSteelCoping(brush) ||
                finish.Coping != TransitionBrush.CopingKind.None)
                m_CopingRails.Add(rail);
        }

        private bool FindRail(Vector3 position, Vector3 velocity, CopingRail excluded,
            out CopingRail bestRail, out float bestDistance, out float bestVelocity)
        {
            bestRail = null;
            bestDistance = bestVelocity = 0f;
            float bestScore = GrindRange * GrindRange;
            foreach (var rail in m_CopingRails)
            {
                if (rail == excluded || rail.Bounds.SqrDistance(position) > bestScore)
                    continue;
                for (int i = 1; i < rail.Points.Length; ++i)
                {
                    Vector3 start = rail.Points[i - 1];
                    Vector3 segment = rail.Points[i] - start;
                    float length = rail.Distances[i] - rail.Distances[i - 1];
                    if (length < 0.0001f)
                        continue;
                    Vector3 direction = segment / length;
                    float alongSpeed = Vector3.Dot(velocity, direction);
                    if (Mathf.Abs(alongSpeed) < MinGrindSpeed ||
                        !IsShallowCopingApproach(Vector3.ProjectOnPlane(velocity, Vector3.up),
                            Vector3.ProjectOnPlane(direction, Vector3.up)))
                        continue;
                    float along = Mathf.Clamp(Vector3.Dot(position - start, direction), 0f, length);
                    Vector3 offset = position - (start + direction * along);
                    float score = offset.sqrMagnitude;
                    if (offset.y < -0.08f * RideMeter || score >= bestScore)
                        continue;

                    bestScore = score;
                    bestRail = rail;
                    bestDistance = rail.Distances[i - 1] + along;
                    bestVelocity = alongSpeed;
                }
            }
            return bestRail != null;
        }

        private void BeginGrind(CopingMove move, CopingRail rail, float distance, Vector3 tangent,
            Vector3 velocity, Vector3 inward, bool rollOn = false)
        {
            m_GrindRail = rail;
            m_GrindRollOn = rollOn;
            if (rollOn)
            {
                m_RollOnStart = m_Body.position;
                m_RollOnRailStart = rail.Sample(distance, out _);
                m_RollOnRotation = m_Model != null ? m_Model.rotation : Quaternion.LookRotation(m_Heading);
            }
            m_GrindDistance = distance;
            m_GrindMove = move;
            m_GrindVelocity = Vector3.Dot(velocity, tangent);
            m_SlashGrindDuration = SlashGrindDuration(m_GrindVelocity / RideMeter);
            m_GrindTime = m_FiftyFiftyRequest = 0f;
            m_SlashControl = Vector2.zero;
            m_FiveOPitch = 0f;
            if (move == CopingMove.Boardslide)
            {
                m_BoardslideInward = inward;
                m_BoardslideStart = m_Model != null ? m_Model.rotation : Quaternion.LookRotation(m_Heading);
                Vector3 cross = Vector3.Cross(Vector3.up, tangent).normalized;
                m_BoardslideHeadingSign = Mathf.Sign(Vector3.Dot(cross, m_BoardslideStart * Vector3.forward));
                float sign = Mathf.Abs(m_GrindVelocity) > 0.15f * RideMeter
                    ? Mathf.Sign(m_GrindVelocity) : Mathf.Sign(Vector3.Dot(m_Heading, tangent) + 0.001f);
                m_GrindVelocity = sign * Mathf.Max(Mathf.Abs(m_GrindVelocity), velocity.magnitude * 0.42f);
            }
            if (move == CopingMove.FiftyFifty && Mathf.Abs(m_GrindVelocity) < 0.65f * RideMeter)
            {
                Vector3 preferred = m_DesiredTravel == Vector3.zero ? m_Heading : m_DesiredTravel;
                float direction = rollOn && m_GrindVelocity != 0f ? Mathf.Sign(m_GrindVelocity)
                    : Mathf.Sign(Vector3.Dot(preferred, tangent));
                m_GrindVelocity = direction *
                    Mathf.Max(0.65f * RideMeter, velocity.magnitude * 0.42f);
            }
            m_Body.linearVelocity = Vector3.zero;
            m_Body.isKinematic = true;
            m_PushTime = m_RampApproachTime = m_KickTurnReady = 0f;
            m_GrindHapticTime = 0.085f;
            SendSkateHaptic(0.64f, 0.045f);
            PlayRideSound(m_TailDrop, 0.58f);
            AdvanceGrind(0f);
        }

        private void AdvanceGrind(float dt)
        {
            if (m_GrindMove == CopingMove.SlashGrind && m_FiftyFiftyRequest > 0f)
            {
                m_GrindMove = CopingMove.FiftyFifty;
                m_FiftyFiftyRequest = m_GrindTime = 0f;
            }
            m_GrindTime += dt;
            m_GrindHapticTime -= dt;
            if (m_GrindHapticTime <= 0f && Mathf.Abs(m_GrindVelocity) > 0.35f * RideMeter)
            {
                m_GrindHapticTime = 0.11f;
                SendSkateHaptic(0.28f, 0.052f);
            }
            m_SlashControl = Vector2.MoveTowards(m_SlashControl, m_GrindMove == CopingMove.SlashGrind ? m_GrindStick : Vector2.zero, 5f * dt);
            Vector3 position = m_GrindRail.Sample(m_GrindDistance, out var tangent);
            Vector3 travelHeading = Vector3.ProjectOnPlane(tangent, Vector3.up).normalized * Mathf.Sign(m_GrindVelocity);
            float pitch = m_GrindMove == CopingMove.FiftyFifty ? FiveOPitchForStick(m_GrindStickWorld, travelHeading) : 0f;
            m_FiveOPitch = Mathf.MoveTowards(m_FiveOPitch, pitch, 150f * dt);
            m_GrindVelocity += Vector3.Dot(Physics.gravity * RideMeter, tangent) * dt;
            m_GrindVelocity = Mathf.MoveTowards(m_GrindVelocity, 0f, 0.65f * RideMeter * dt);
            float next = m_GrindDistance + m_GrindVelocity * dt;
            if (m_GrindRail.Closed && m_GrindRail.Length > 0f)
                next = Mathf.Repeat(next, m_GrindRail.Length);
            if (next < 0f || next > m_GrindRail.Length)
            {
                position = m_GrindRail.Sample(Mathf.Clamp(next, 0f, m_GrindRail.Length), out tangent);
                if (!FindRail(position, tangent * m_GrindVelocity, m_GrindRail,
                    out var nextRail, out next, out var nextVelocity))
                {
                    ExitGrind(position, tangent, 0f);
                    return;
                }
                m_GrindRail = nextRail;
                m_GrindVelocity = nextVelocity;
            }

            bool timedSlash = m_GrindMove == CopingMove.SlashGrind && m_GrindTime >= m_SlashGrindDuration;
            if ((m_OllieCharge <= 0f && (timedSlash || (m_GrindTime > (m_GrindRollOn ? kRollOnGrindDuration : 0.10f) && Mathf.Abs(m_Steering) > 0.8f))) ||
                Mathf.Abs(m_GrindVelocity) < 0.35f * RideMeter)
            {
                ExitGrind(position, tangent, m_Steering);
                return;
            }

            m_GrindDistance = next;
            position = m_GrindRail.Sample(next, out tangent);
            bool boardslide = m_GrindMove == CopingMove.Boardslide;
            Vector3 alongRail = Vector3.ProjectOnPlane(tangent, Vector3.up).normalized;
            if (boardslide)
            {
                Vector3 crossRail = Vector3.Cross(Vector3.up, alongRail);
                m_Heading = crossRail * m_BoardslideHeadingSign;
            }
            else
                m_Heading = alongRail * Mathf.Sign(m_GrindVelocity);
            if (m_GrindMove == CopingMove.SlashGrind)
                m_Body.MovePosition(SlashGrindBoardCenter(position, GrindRotation(), RideMeter));
            else if (boardslide)
                m_Body.MovePosition(position - GrindRotation() * (Vector3.up * (kBoardSlideContactHeight * RideMeter)));
            else
            {
                Vector3 center = m_GrindRollOn ? RollOnGrindPosition(position) : position + Vector3.up * GrindHeight;
                center += FiveOTailPivot(m_Heading, m_FiveOPitch, RideMeter) * (m_GrindRollOn ? RollOnGrindBlend : 1f);
                m_Body.MovePosition(center);
            }
            m_RollingSpeed = 0f;
        }

        private float RollOnGrindBlend =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(m_GrindTime / kRollOnGrindDuration));

        private Vector3 RollOnGrindPosition(Vector3 railPoint) =>
            Vector3.Lerp(m_RollOnStart + railPoint - m_RollOnRailStart,
                railPoint + Vector3.up * GrindHeight, RollOnGrindBlend);

        private void ExitGrind(Vector3 position, Vector3 tangent, float steer)
        {
            Vector3 forward = Vector3.ProjectOnPlane(tangent * Mathf.Sign(m_GrindVelocity), Vector3.up).normalized;
            Vector3 inward = m_GrindRail.Inward(m_GrindDistance);
            Vector3 lateral = Vector3.Cross(Vector3.up, forward);
            if (m_GrindMove == CopingMove.Boardslide && inward == Vector3.zero)
                inward = m_BoardslideInward;
            float angle = GrindExitAngle(forward, m_DesiredTravel, steer);
            if (m_GrindMove == CopingMove.SlashGrind && inward != Vector3.zero)
                angle = Mathf.Sign(Vector3.Dot(lateral, inward)) * Mathf.Max(42f, Mathf.Abs(angle));
            else if (m_GrindMove == CopingMove.Boardslide && Mathf.Abs(angle) < 12f && inward != Vector3.zero)
                angle = Mathf.Sign(Vector3.Dot(lateral, inward)) * 32f;
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * forward;
            bool intoRamp = inward != Vector3.zero && Mathf.Abs(angle) > 12f && Vector3.Dot(direction, inward) > 0.04f;
            m_Body.isKinematic = false;
            m_Body.position = position + Vector3.up * (WheelRadius + 0.055f * RideMeter);
            m_Body.linearVelocity = direction * Mathf.Abs(m_GrindVelocity) + Vector3.up * (Mathf.Abs(steer) * 0.35f * RideMeter);
            m_Heading = direction;
            if (intoRamp && m_GrindRail.Surface != null)
                ReenterFromGrind(position, inward, direction, Mathf.Abs(m_GrindVelocity), m_GrindRail.Surface);
            m_GrindRail = null;
            m_GrindCooldown = 0.3f;
        }

        internal static float GrindExitAngle(Vector3 forward, Vector3 wanted, float steer) =>
            Mathf.Abs(steer) < 0.08f ? 0f :
                wanted.sqrMagnitude < 0.01f ? steer * 78f :
                Mathf.Clamp(Vector3.SignedAngle(forward, wanted, Vector3.up), -82f, 82f);

        private Quaternion GrindRotation()
        {
            if (m_GrindMove == CopingMove.Boardslide)
                return Quaternion.Slerp(m_BoardslideStart, BoardslideRotation(m_Heading),
                    Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(m_GrindTime / 0.16f)));
            Vector3 inward = m_GrindMove == CopingMove.SlashGrind ? m_GrindRail.Inward(m_GrindDistance) : Vector3.zero;
            if (inward != Vector3.zero)
                return SlashGrindRotation(m_Heading, inward, m_SlashControl);
            Quaternion target = Quaternion.LookRotation(m_Heading) * Quaternion.Euler(-m_FiveOPitch, 0f, 0f);
            return m_GrindRollOn ? Quaternion.Slerp(m_RollOnRotation, target, RollOnGrindBlend) : target;
        }

        internal static float SlashGrindDuration(float speedMetersPerSecond) =>
            Mathf.Lerp(0.42f, 1.55f, Mathf.InverseLerp(0.85f, 6.8f, Mathf.Abs(speedMetersPerSecond)));

        internal static float FiveOPitchForStick(Vector3 stickWorld, Vector3 travelHeading) =>
            25f * Mathf.InverseLerp(0.16f, 1f, Vector3.Dot(stickWorld, -travelHeading));

        internal static Vector3 FiveOTailPivot(Vector3 heading, float pitch, float meter)
        {
            if (pitch <= 0f)
                return Vector3.zero;
            Quaternion facing = Quaternion.LookRotation(heading, Vector3.up);
            Vector3 r = kRearTruckContact * meter;
            return facing * (r - Quaternion.Euler(-pitch, 0f, 0f) * r);
        }

        private void ReenterFromGrind(Vector3 lip, Vector3 inward, Vector3 direction, float speed, Collider surface)
        {
            float meter = RideMeter;
            Vector3 normal = FindDropInNormal(surface, lip, inward);
            Vector3 below = lip - Vector3.up * (0.13f * meter);
            Vector3 position = below + inward * (WheelRadius + 0.055f * meter);
            if (surface.Raycast(new Ray(below + inward * (0.46f * meter), -inward), out var hit, 0.58f * meter) &&
                Vector3.Dot(hit.normal, inward) > 0.25f && hit.normal.y < 0.92f)
            {
                normal = hit.normal;
                position = hit.point + normal * (WheelRadius + 0.012f * meter);
            }

            Vector3 downhill = DropInForward(inward, normal);
            Vector3 tangent = Vector3.Cross(normal, downhill).normalized;
            float across = Vector3.Dot(direction, tangent);
            float intoBowl = Mathf.Clamp01(Vector3.Dot(direction, inward));
            m_Body.position = position;
            m_Body.linearVelocity = tangent * (across * speed * 0.70f) +
                downhill * Mathf.Max(0.95f * meter, speed * Mathf.Lerp(0.58f, 1f, intoBowl));
            m_Heading = inward;
            m_RidingFakie = false;
            SetDropFace(surface, normal);
            var rotation = Quaternion.LookRotation(downhill, normal);
            if (m_Model != null)
                m_Model.rotation = rotation;
            OrientRiderCollision(rotation);
        }

        internal static float SmithAmount(Vector2 stick) => Mathf.Max(0f, Mathf.Max(-stick.x, -stick.y)) * (1f - Mathf.Max(0f, stick.y));

        internal static Quaternion SlashGrindRotation(Vector3 alongRail, Vector3 inward, Vector2 stick = default)
        {
            float straight = Mathf.Max(0f, stick.y);
            float smith = SmithAmount(stick);
            Vector3 forward = Vector3.Slerp(alongRail, inward, (1f - straight) * Mathf.Lerp(0.38f, 0.17f, smith)).normalized;
            Vector3 bowlSide = Vector3.ProjectOnPlane(inward, forward).normalized;
            Vector3 up = Vector3.Slerp(Vector3.up, bowlSide, (1f - straight) * Mathf.Lerp(0.51f, 0.34f, smith));
            return Quaternion.LookRotation(forward, up) * Quaternion.Euler(32f * smith, 0f, 0f);
        }

        internal static Vector3 SlashGrindBoardCenter(Vector3 rearTruck, Quaternion rotation, float meter) =>
            rearTruck - rotation * (kRearTruckContact * meter);

        internal static Quaternion BoardslideRotation(Vector3 towardBowl) =>
            Quaternion.LookRotation(towardBowl) * Quaternion.Euler(33f, 0f, 0f);

        private void CreateRideAudio(GameObject parent)
        {
            m_RollAudio = CreateAudio(parent, LoadSound("slow_rolling"), loop: true);
            m_GrindAudio = CreateAudio(parent, LoadSound("grind_pool"), loop: true);
            m_SteelAudio = CreateAudio(parent, LoadSound("grind_steel"), loop: true);
            m_WheelSpinAudio = CreateAudio(parent, LoadSound("wheel_spin"), loop: true);
            m_SlideAudio = CreateAudio(parent, null, loop: false);
            m_SlideAudio.volume = 0f;
            m_BoardSlideAudio = CreateAudio(parent, LoadSound("board_slide"), loop: true);
            m_WheelSlides = new[] { LoadSound("wheel_slide1"), LoadSound("wheel_slide2"), LoadSound("wheel_slide3") };
            m_NextWheelSlide = 0;
            m_ImpactAudio = CreateAudio(parent, null, loop: false);
            m_TailScrape = LoadSound("tail_scrape");
            m_TailDrop = LoadSound("tail_drop");
            m_TailTap = LoadSound("tail_tap");
            m_TileClick = LoadSound("tile_roll_temp");
            m_TileAudio = CreateAudio(parent, null, loop: false);
            m_TileAudio.spatialBlend = 0f;
            m_TileAudio.priority = 28;
            m_Ollie = LoadSound("ollie");
            m_OllieLand = LoadSound("ollie_land");
            m_PumpSound = CreatePumpSound();
            CreateOllieChargeAudio(parent);
        }

        private static AudioClip CreatePumpSound()
        {
            const int rate = 22050;
            var data = new float[3200];
            for (int i = 0; i < data.Length; ++i)
            {
                float p = i / (float)data.Length;
                float envelope = Mathf.Sin(Mathf.PI * p) * (1f - p);
                data[i] = 0.31f * envelope * Mathf.Sin(2f * Mathf.PI * i / rate * (430f + 335f * p));
            }
            var clip = AudioClip.Create("Pump timing confirmation", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        internal static AudioClip LoadSound(string name) => Resources.Load<AudioClip>("SkaterAudio/" + name);

        private AudioSource CreateAudio(GameObject parent, AudioClip clip, bool loop)
        {
            var source = parent.AddComponent<AudioSource>();
            source.clip = clip;
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.minDistance = Mathf.Max(RideMeter, 0.55f * kMeter);
            source.maxDistance = 18f * kMeter;
            source.volume = loop ? 0f : 1f;
            return source;
        }

        private static void SendSkateHaptic(float amplitude, float duration)
        {
            if (InputManager.m_Instance != null && RightController is UnityXRControllerInfo controller)
                controller.SendHapticImpulse(amplitude, duration);
        }

        private void PlayRideSound(AudioClip clip, float volume)
        {
            if (m_ImpactAudio != null && clip != null)
                m_ImpactAudio.PlayOneShot(clip, volume);
        }

        private void UpdateRideAudio()
        {
            if (m_RollAudio == null)
                return;
            float roll = m_GrindRail == null ? m_RollingSpeed / RideMeter : 0f;
            float grind = m_GrindRail != null ? Mathf.Abs(m_GrindVelocity) / RideMeter : 0f;
            bool boardsliding = m_GrindRail != null && m_GrindMove == CopingMove.Boardslide;
            bool steel = m_GrindRail?.Steel == true;
            float rollMix = m_LastTileSurface != null || m_TileClickCooldown > 0f ? 0.20f : 0.69f;
            UpdateLoop(m_RollAudio, roll, rollMix);
            UpdateLoop(m_GrindAudio, !boardsliding && !steel ? grind : 0f, 0.56f);
            UpdateLoop(m_SteelAudio, !boardsliding && steel ? grind : 0f, 0.56f);
            UpdateLoop(m_BoardSlideAudio, boardsliding ? grind : 0f, 0.65f);
            UpdateLoop(m_WheelSpinAudio, m_AirTime > 0f ? m_AirWheelSpeed : 0f, 0.48f);
            UpdateSlideAudio();
            UpdateOllieChargeAudio();
        }

        private void UpdateSlideAudio()
        {
            bool moving = m_SlideSpeed > 0.10f;
            float volume = moving ? Mathf.Lerp(0.30f, 0.70f, Mathf.InverseLerp(0.1f, 6f, m_SlideSpeed)) : 0f;
            m_SlideAudio.volume = Mathf.MoveTowards(m_SlideAudio.volume, volume, 7f * Time.deltaTime);
            if (moving && !m_SlideAudio.isPlaying)
            {
                m_SlideAudio.clip = m_WheelSlides[m_NextWheelSlide];
                m_NextWheelSlide = (m_NextWheelSlide + 1) % m_WheelSlides.Length;
                if (m_SlideAudio.clip != null)
                    m_SlideAudio.Play();
            }
            else if (!moving && m_SlideAudio.isPlaying && m_SlideAudio.volume == 0f)
                m_SlideAudio.Stop();
        }

        private static void UpdateLoop(AudioSource source, float speed, float volume)
        {
            float target = Mathf.InverseLerp(0.2f, 7f, speed) * volume;
            source.volume = Mathf.MoveTowards(source.volume, target, 4f * Time.deltaTime);
            source.pitch = Mathf.Lerp(0.7f, 1.65f, Mathf.Clamp01(speed / 9f));
            if (target > 0f && !source.isPlaying)
                source.Play();
            if (source.volume == 0f && source.isPlaying)
                source.Stop();
        }

        private void ReleaseRideEffects()
        {
            m_CopingRails.Clear();
            m_RampLips.Clear();
            m_GrindRail = null;
            m_GrindCooldown = m_RollingSpeed = 0f;
            m_TileTriangles.Clear();
            m_LastTileSurface = null;
            m_FrontTile = m_BackTile = default;
            m_TileClickPending = false;
            m_TileClickCooldown = 0f;
            ReleaseOllieChargeAudio();
            if (m_PumpSound != null)
                Destroy(m_PumpSound);
        }
    }
}
