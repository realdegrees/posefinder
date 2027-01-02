#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Settings of the foot placement. <see cref="MaxDrop"/> and <see cref="MaxRaise"/> are for an adult and are multiplied by the size of the character.</summary>
    [Serializable]
    public struct FootPlacementSettings
    {
        /// <summary>Distance in metres by which the pelvis is lowered at most so that the lower foot reaches its ground. Ground farther below is ignored.</summary>
        public float MaxDrop;
        /// <summary>Distance in metres by which a foot is moved up or down at most.</summary>
        public float MaxRaise;
        /// <summary>Shortest distance between hip and ankle as a share of the length of the leg. A foot on ground that is higher stays below it, in the ground. A clip that bends
        /// the leg farther is not changed. 0 disables the limit.</summary>
        public float MinLegLength;
        /// <summary>Distance between hip and ankle as a share of the length of the leg up to which the leg of the lower foot is stretched on the way down a flight of stairs, before
        /// the pelvis is lowered. A clip that stretches the leg farther is not changed. 0 lowers the pelvis by the whole depth.</summary>
        public float MaxLegLength;
        /// <summary>Time in seconds in which the pelvis covers half of the distance to its new height.</summary>
        public float PelvisHalfLife;
        /// <summary>Time in seconds before a foot lands on a flight of stairs at which the pelvis begins to be lowered for it. Only on the way down.</summary>
        public float PelvisLead;
        /// <summary>Time in seconds in which the effect begins, and in which it ends. At a jump it ends as fast as it begins.</summary>
        public float BlendIn, BlendOut;
        /// <summary>Time in seconds with which a foot follows ground that falls away under it.</summary>
        public float FallTime;
        /// <summary>Height in metres above its place on the ground up to which a foot counts as standing, and the distance above it over which that fades.</summary>
        public float ContactHeight, ContactFade;

        public static FootPlacementSettings Default => new FootPlacementSettings
        {
            MaxDrop = 0.5f, MaxRaise = 0.45f, MinLegLength = 0.26f, MaxLegLength = 0.985f, PelvisHalfLife = 0.12f, PelvisLead = 0.1f, BlendIn = 0.125f, BlendOut = 0.35f, FallTime = 0.06f, ContactHeight = 0.06f, ContactFade = 0.12f,
        };
    }

    /// <summary>Position of a foot in the animation.</summary>
    public struct FootPose
    {
        public Vector3 Ankle;
        /// <summary>Tip of the toes, at the height of the sole.</summary>
        public Vector3 Toes;
        public Vector3 Hip;
        /// <summary>Length of thigh and shin in metres. Without it <see cref="FootPlacementSettings.MinLegLength"/> and <see cref="FootPlacementSettings.MaxLegLength"/> have no effect.</summary>
        public float LegLength;
    }

    /// <summary>The ground under a foot.</summary>
    public struct FootGround
    {
        public bool Hit;
        /// <summary>Height on which the foot stands.</summary>
        public float Height;
        public bool AnkleHit, ToeHit;
        public float AnkleHeight, ToeHeight;
        public Vector3 Normal;

        /// <summary>Combines the ground under the ankle and the toes. A foot that is partly over an edge stands on the higher side.</summary>
        public static FootGround Under(in FootPose foot, bool ankleHit, float ankleHeight, Vector3 ankleNormal, bool toeHit, float toeHeight, Vector3 toeNormal)
        {
            FootGround ground = default;
            ground.Hit = ankleHit || toeHit;
            ground.AnkleHit = ankleHit;
            ground.ToeHit = toeHit;
            ground.AnkleHeight = ankleHeight;
            ground.ToeHeight = toeHeight;
            ground.Normal = ankleHit ? ankleNormal : Vector3.UnitY;
            ground.Height = ankleHeight;
            if (!toeHit) return ground;
            // The height is carried along the surface under the toes, so that on a slope both values agree.
            float up = MathF.Max(toeNormal.Y, 0.1f);
            float back = toeHeight - (toeNormal.X * (foot.Ankle.X - foot.Toes.X) + toeNormal.Z * (foot.Ankle.Z - foot.Toes.Z)) / up;
            ground.Height = ankleHit ? MathF.Max(ankleHeight, back) : back;
            return ground;
        }
    }

    /// <summary>The next step of a foot in the clip.</summary>
    public struct FootStep
    {
        /// <summary>Whether the clip has steps. Otherwise the other values are not used.</summary>
        public bool Known;
        public bool Stands;
        /// <summary>Time in seconds until the foot is on the ground again.</summary>
        public float Lands;
        /// <summary>The ground at the position where it will stand.</summary>
        public bool LandHit;
        public float LandHeight;
    }

    /// <summary>Input of a step of <see cref="FootPlacement"/>.</summary>
    public struct FootPlacementInput
    {
        public float DeltaTime;
        /// <summary>Whether the feet are placed. The effect is blended in and out.</summary>
        public bool Active;
        /// <summary>Whether the effect ends quickly, as at a jump.</summary>
        public bool Quick;
        /// <summary>Height of the rendered root, and the part of it that smoothing of steps has added.</summary>
        public float Root, Lift;
        /// <summary>Speed in metres per second at which the body goes down a flight of stairs, see <see cref="StairFlight"/>. 0 without one.</summary>
        public float Descent;
        /// <summary>Height of the ankle above the sole of a standing foot.</summary>
        public float Sole;
        public FootPose Left, Right;
        /// <summary>Height of the ground plane of the body under each foot. Equals <see cref="Root"/> if the body is upright.</summary>
        public float LeftPlane, RightPlane;
        public FootGround LeftGround, RightGround;
        public FootStep LeftStep, RightStep;
        /// <summary>Additional distance in metres by which the pelvis is lowered.</summary>
        public float AddedDrop;
        /// <summary>Additional displacement of each foot while it is on the ground.</summary>
        public Vector3 LeftShift, RightShift;
    }

    /// <summary>Correction of a foot relative to the animation.</summary>
    public struct PlacedFoot
    {
        public Vector3 Offset;
        /// <summary>Slope of the ground in degrees, positive if it rises toward +X or +Z. The foot is rotated by it.</summary>
        public float East, North;

        /// <summary>Normal of the ground the foot is aligned to.</summary>
        public readonly Vector3 Normal
        {
            get
            {
                var up = new Vector3(-Real.Tan(East * (MathF.PI / 180f)), 1f, -Real.Tan(North * (MathF.PI / 180f)));
                return up / Real.Sqrt(up.LengthSquared());
            }
        }
    }

    /// <summary>
    /// Places the feet on slopes, stairs and uneven ground. All corrections are relative to the animation and are zero on flat ground. The pelvis is lowered as far as the
    /// lower standing foot needs to reach its ground. A foot in the air is carried from the ground it left to the ground it will stand on.
    /// </summary>
    public struct FootPlacement
    {
        /// <summary>Distance in metres beyond the limit over which ground is ignored gradually.</summary>
        const float DepthFade = 0.1f;
        const float ToeSole = 0.001f, GuardFade = 0.05f;
        const float Degrees = MathF.PI / 180f;

        Foot _left, _right;
        float _weight, _drop;

        /// <summary>Distance in metres by which the pelvis is lowered.</summary>
        public float Drop { get; private set; }
        public PlacedFoot Left { get; private set; }
        public PlacedFoot Right { get; private set; }
        /// <summary>Whether corrections can still be visible without <see cref="FootPlacementInput.Active"/>.</summary>
        public readonly bool Shows => _weight > 0f || _drop > 1e-4f;

        /// <summary>The character was moved without continuity. The ground of the last step does not count any more.</summary>
        public void Forget() => _left = _right = default;

        public void Step(in FootPlacementInput input, in FootPlacementSettings settings)
        {
            float dt = input.DeltaTime;
            _weight = Towards(_weight, input.Active ? 1f : 0f, dt / MathF.Max(input.Active || input.Quick ? settings.BlendIn : settings.BlendOut, 1e-4f));
            float wanted = MathF.Max(Demand(in input, in settings, in input.Left, input.LeftPlane, in input.LeftGround, in input.LeftStep),
                Demand(in input, in settings, in input.Right, input.RightPlane, in input.RightGround, in input.RightStep));
            wanted = MathF.Min(wanted, settings.MaxDrop) * _weight;
            _drop += (wanted - _drop) * Real.Share(MathF.Max(dt, 1e-4f), settings.PelvisHalfLife);
            float drop = _drop + input.AddedDrop;
            Drop = drop <= 1e-4f ? 0f : drop;
            Left = Place(ref _left, in input, in settings, in input.Left, input.LeftGround, in input.LeftStep, input.LeftPlane, input.LeftShift);
            Right = Place(ref _right, in input, in settings, in input.Right, input.RightGround, in input.RightStep, input.RightPlane, input.RightShift);
        }

        /// <summary>Distance by which the pelvis has to be lowered for a foot. Only a foot on the ground counts, and only ground in reach. On a slope this is half of the
        /// difference in height between the feet, on stairs all of it. On the way down a flight the height of the body above it counts as well, and the foot that is about to land,
        /// but the leg is stretched first.</summary>
        static float Demand(in FootPlacementInput input, in FootPlacementSettings settings, in FootPose foot, float plane, in FootGround ground,
            in FootStep next)
        {
            float stands = TruePlane(plane, input.Lift), wanted = 0f, stretch = input.Descent > 0f ? Stretch(in foot, settings.MaxLegLength) : 0f;
            if (ground.Hit) wanted = MathF.Max(0f, To(in input, MathF.Max(0f, stands - ground.Height), settings.MaxDrop) - stretch) * Contact(in foot, plane, input.Sole, in settings);
            if (input.Descent <= 0f || settings.PelvisLead <= 0f || !next.Known || next.Stands || !next.LandHit) return wanted;
            float lands = MathF.Max(0f, stands - input.Descent * next.Lands - next.LandHeight);
            return MathF.Max(wanted, MathF.Max(0f, To(in input, lands, settings.MaxDrop) - stretch) * Clamp01(2f - next.Lands / settings.PelvisLead));

            static float To(in FootPlacementInput input, float depth, float most)
                => (depth + (input.Descent > 0f ? MathF.Max(input.Lift, 0f) * Clamp01(depth / DepthFade) : 0f)) * Reach(depth, most);
        }

        /// <summary>Distance by which the ankle can be lowered under the hip until the leg has its longest length.</summary>
        static float Stretch(in FootPose foot, float longest)
        {
            float x = foot.Ankle.X - foot.Hip.X, z = foot.Ankle.Z - foot.Hip.Z, most = foot.LegLength * longest, left = most * most - x * x - z * z;
            return left <= 0f ? 0f : MathF.Max(0f, Real.Sqrt(left) - (foot.Hip.Y - foot.Ankle.Y));
        }

        /// <summary>A body that is still above the step it left is measured from the height it will have. One that is still below the step it climbed is not, or it would be
        /// lowered twice.</summary>
        static float TruePlane(float plane, float lift) => plane - MathF.Max(lift, 0f);

        static float Reach(float depth, float most) => most <= 0f ? 1f : 1f - Clamp01((depth - most) / DepthFade);

        /// <summary>A foot is on the ground with its ankle or its toes, so it still is when its heel is raised.</summary>
        static float Contact(in FootPose foot, float plane, float sole, in FootPlacementSettings settings)
        {
            float fade = MathF.Max(settings.ContactFade, 1e-4f);
            return MathF.Max(1f - Clamp01((foot.Ankle.Y - (plane + sole) - settings.ContactHeight) / fade), 1f - Clamp01((foot.Toes.Y - plane - settings.ContactHeight) / fade));
        }

        PlacedFoot Place(ref Foot foot, in FootPlacementInput input, in FootPlacementSettings settings, in FootPose pose, FootGround ground, in FootStep next,
            float plane, Vector3 shift)
        {
            if (next.Known && !next.Stands) foot.Swing.Begin();
            // High above a flight of stairs the ground it left is out of reach.
            if (!ground.Hit && next.Known && foot.Swing.Swings)
            {
                ground.Hit = true;
                ground.Height = foot.Swing.From;
                ground.Normal = Vector3.UnitY;
            }
            foot.Swing.Keep(in next, ref ground);
            if (!ground.Hit || !foot.Known)
            {
                foot.Under = ground.Height;
                foot.Speed = 0f;
                foot.Known = ground.Hit;
            }
            else ground.Height = Follow(ref foot.Under, ref foot.Speed, ground.Height, settings.FallTime, input.DeltaTime);
            if (!ground.Hit)
            {
                foot.Swing = default;
                PlacedFoot lowered = default;
                lowered.Offset.Y = -Drop;
                return lowered;
            }

            float contact = Reach(TruePlane(plane, input.Lift) - ground.Height, settings.MaxDrop) * Contact(in pose, plane, input.Sole, in settings);
            foot.Swing.Step(in next, ground.Height, input.DeltaTime, out float carried, out float carries);

            float at = pose.Ankle.Y, stood = at - input.Lift;
            float swings = Lerp(at, at + (carried - plane), carries), under = Lerp(ground.Height, carried, carries);
            float y = Lerp(swings, at + (under - plane), contact), share = contact + carries * (1f - contact);
            // The sole does not go below the ground.
            float sinks = ground.Height + input.Sole - stood;
            if (sinks > 0f)
            {
                y = MathF.Max(y, ground.Height + input.Sole);
                share = MathF.Max(share, Clamp01(sinks / GuardFade));
            }
            // Neither do the toes. This adds to the height found so far, because that one already follows the slope.
            Vector3 ahead = pose.Toes - pose.Ankle;
            float raised = ground.ToeHit ? MathF.Max(0f, ground.ToeHeight + ToeSole - (y + RiseOn(ground.Normal, ahead))) : 0f;
            if (raised > 0f)
            {
                y += raised;
                share = MathF.Max(share, Clamp01(raised / GuardFade));
            }
            if (settings.MaxRaise > 0f) y = MathF.Min(MathF.Max(y, stood - settings.MaxRaise), stood + settings.MaxRaise);

            // Where the ankle is not raised completely, the toes are rotated out of the ground.
            float missing = raised * (1f - share), length = Real.Sqrt(ahead.LengthSquared());
            Vector3 normal = ground.Normal;
            if (missing > 0f && length > 1e-3f) normal = Tipped(normal, ahead, MathF.Min(Real.Asin(MathF.Min(1f, missing / length)), 45f * Degrees));

            PlacedFoot placed = default;
            placed.Offset.X = shift.X * contact * share;
            placed.Offset.Y = ((y - at) * _weight + shift.Y * contact) * share - Drop * (1f - share);
            placed.Offset.Z = shift.Z * contact * share;
            placed.Offset.Y = LimitBend(in pose, placed.Offset, settings.MinLegLength);
            float tilts = share * _weight;
            placed.East = Real.Atan2(-normal.X, normal.Y) / Degrees * tilts;
            placed.North = Real.Atan2(-normal.Z, normal.Y) / Degrees * tilts;
            return placed;
        }

        /// <summary>Height of a foot at which its leg is not bent too far. A strongly bent knee turns far for a small change of the distance.</summary>
        readonly float LimitBend(in FootPose pose, Vector3 offset, float share)
        {
            if (offset.Y <= -Drop) return offset.Y;
            Vector3 leg = pose.Ankle - pose.Hip;
            float least = MathF.Min(share * pose.LegLength, Real.Sqrt(leg.LengthSquared())), x = leg.X + offset.X, z = leg.Z + offset.Z, below = least * least - x * x - z * z;
            return below <= 0f ? offset.Y : MathF.Min(offset.Y, MathF.Max(-Drop - leg.Y - Real.Sqrt(below), -Drop));
        }

        /// <summary>Rising ground counts at once. Falling ground is followed like a critically damped spring, as a foot comes down from an edge.</summary>
        static float Follow(ref float y, ref float speed, float to, float seconds, float dt)
        {
            if (to >= y)
            {
                y = to;
                speed = 0f;
                return y;
            }
            float omega = 2f / MathF.Max(seconds, 1e-4f), x = omega * dt, left = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
            float off = y - to, moved = (speed + omega * off) * dt;
            speed = (speed - omega * moved) * left;
            y = to + (off + moved) * left;
            if (y < to)
            {
                y = to;
                speed = 0f;
            }
            return y;
        }

        static Vector3 Tipped(Vector3 normal, Vector3 ahead, float radians)
        {
            float flat = Real.Sqrt(ahead.X * ahead.X + ahead.Z * ahead.Z);
            return flat < 1e-3f ? normal : Turned(normal, new Vector3(-ahead.Z / flat, 0f, ahead.X / flat), Real.Sin(radians), Real.Cos(radians));
        }

        /// <summary>Height of the toes above the ankle after the foot was aligned to the ground.</summary>
        static float RiseOn(Vector3 normal, Vector3 ahead)
        {
            float flat = Real.Sqrt(normal.X * normal.X + normal.Z * normal.Z);
            if (flat < 1e-5f) return ahead.Y;
            float length = Real.Sqrt(normal.LengthSquared());
            return Turned(ahead, new Vector3(normal.Z / flat, 0f, -normal.X / flat), flat / length, normal.Y / length).Y;
        }

        static Vector3 Turned(Vector3 v, Vector3 axis, float sin, float cos)
            => v * cos + Vector3.Cross(axis, v) * sin + axis * (Vector3.Dot(axis, v) * (1f - cos));

        static float Towards(float from, float to, float by) => from < to ? MathF.Min(from + by, to) : MathF.Max(from - by, to);
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        struct Foot
        {
            /// <summary>The ground it follows.</summary>
            public float Under, Speed;
            public bool Known;
            public Swing Swing;
        }

        /// <summary>A foot in the air, between two places on the ground.</summary>
        struct Swing
        {
            const float Fade = 0.12f, ToRate = 20f, LiftOver = 0.25f, KeepsFrom = 0.1f;

            public bool Swings;
            /// <summary>Heights of the ground it left and of the ground it will stand on.</summary>
            public float From, To;
            float _through, _time;

            /// <summary>A foot of which only the toes are over the edge of higher ground stands on the lower ground, unless it is on its way up.</summary>
            public readonly void Keep(in FootStep next, ref FootGround ground)
            {
                if (!next.Known || !ground.AnkleHit || !ground.ToeHit || !next.Stands && !(Swings && _through > LiftOver)) return;
                float comes = Swings ? To : From;
                if (ground.ToeHeight < comes + KeepsFrom || ground.AnkleHeight > comes + KeepsFrom) return;
                ground.Height = ground.AnkleHeight;
                ground.ToeHit = false;
            }

            public void Begin()
            {
                if (Swings) return;
                Swings = true;
                _through = _time = 0f;
            }

            public void Step(in FootStep next, float ground, float dt, out float height, out float weight)
            {
                height = ground;
                weight = 0f;
                if (!next.Known || next.Stands)
                {
                    Swings = false;
                    From = To = ground;
                    return;
                }
                bool starts = _time == 0f;
                _time += dt;
                _through += (1f - _through) * MathF.Min(1f, dt / MathF.Max(next.Lands, dt));
                float comes = next.LandHit ? next.LandHeight : From;
                if (starts) To = comes;
                else if (_through < 1f) To += (comes - To) * (1f - Real.Exp(-ToRate * dt));
                // The foot rises early, so that it clears the edge. It is never below a step it is already over.
                float left = 1f - Clamp01(_through);
                height = MathF.Max(From + (To - From) * (1f - left * left), MathF.Min(ground, To));
                // Only a way up is carried. On the way down the foot keeps to the ground under it until it is past the edge.
                weight = Clamp01((To - From) / Fade);
            }
        }
    }
}
