#nullable enable
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;

namespace Posefinder.Unity
{
    /// <summary>Rendered feet of a character.</summary>
    public struct FootState
    {
        public Vector3 Left, Right;
        /// <summary>Whether the foot is locked to the ground.</summary>
        public bool LeftPlanted, RightPlanted;
    }

    /// <summary>Input of the animation jobs for one step. It is written to native memory, which avoids two calls into the engine per character.</summary>
    struct PoseInput
    {
        public int First, Second;
        public float Between;
        /// <summary>Incremented in every step. Repeated evaluations of the same step do not change the state.</summary>
        public int Step;
        public float DeltaTime;
        public int Cuts;
        public float Blend;
        public bool Restart;

        public RootPose Body;
        /// <summary>Weights of the foot targets, left and right. 0 while a layered clip controls the leg.</summary>
        public Vector2 FeetShare;
        /// <summary>The rendered root relative to the transform.</summary>
        public RootPose Offset;
        /// <summary>Size of the character. Lengths of the pose table are multiplied by it.</summary>
        public float Size;
        /// <summary>Weight of the periodic vertical movement of the body.</summary>
        public float Bob;
        /// <summary>Rotation of the rendered root in this step in addition to the rotation of the clip, in radians.</summary>
        public float Turned;
        public Stride Stride;
        public System.Numerics.Vector2 ClipVelocity;
        public byte Contacts;
        public bool LockFeet;
        public FootLockSettings FootLock;
        /// <summary>Additional rotation of the torso in world space, and whether <see cref="MotionFeetJob"/> has to apply it.</summary>
        public Quaternion Torso;
        public bool HasTorso, BendTorso;
    }

    /// <summary>State of a character that is shared by its animation jobs. It is kept in native memory because jobs are copied.</summary>
    unsafe struct DrawnState
    {
        public PoseInput Now;
        /// <summary>The rendered pose of the last step.</summary>
        public float* Pose;
        public PoseView Poses;
        public PoseBlend Blend;
        public FootLock Left, Right;
        public FootState Feet;
        public int Step, Cuts, FeetStep;
        /// <summary>Distance by which the pelvis is lowered to reach the locked feet, in metres.</summary>
        public float Lowered;
        /// <summary>Vertical offset of the pelvis toward the height of a layered action, in metres.</summary>
        public float PelvisOffset;
        /// <summary>See <see cref="PoseLayout.ChestSwing"/>.</summary>
        public Vector3 ChestSwing;
        /// <summary>Yaw of the rendered pelvis relative to the rendered root in degrees.</summary>
        public float PelvisTurn;
    }

    /// <summary>Applies the selected frame to the Humanoid: samples the pose table, blends transitions and computes the foot targets with stride warping and foot
    /// locking. <see cref="MotionFeetJob"/> applies the foot targets.</summary>
    [BurstCompile]
    unsafe struct MotionPoseJob : IAnimationJob
    {
        [NativeDisableUnsafePtrRestriction] public DrawnState* Memory;
        [ReadOnly] public NativeArray<MuscleHandle> Muscles;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            if (!stream.isHumanStream || Memory == null || Memory->Poses.Values == null) return;
            AnimationHumanStream human = stream.AsHuman();
            ref PoseInput now = ref Memory->Now;
            float* pose = Memory->Pose;
            if (Memory->Step != now.Step) Advance();
            Quaternion offset = now.Offset.Rotation();
            human.bodyLocalPosition = offset * new Vector3(pose[0], pose[1] - pose[PoseLayout.Bob] * (1f - now.Bob), pose[2]) + now.Offset.Position.ToUnity() / now.Size;
            var rotation = new Quaternion(pose[3], pose[4], pose[5], pose[6]);
            human.bodyLocalRotation = offset * rotation;
            for (int i = 0; i < Muscles.Length; i++) human.SetMuscle(Muscles[i], pose[PoseLayout.Joints + i]);
            for (var goal = AvatarIKGoal.LeftFoot; goal <= AvatarIKGoal.RightHand; goal++)
            {
                human.SetGoalWeightPosition(goal, 0f);
                human.SetGoalWeightRotation(goal, 0f);
            }
            // Without goals this only converts the muscle values to bone transforms.
            human.SolveIK();
        }

        /// <summary>Fraction of the orientation warping applied to the pelvis.</summary>
        const float HipShare = 0.4f;

        void Advance()
        {
            ref PoseInput now = ref Memory->Now;
            float* pose = Memory->Pose;
            Memory->Poses.Sample(now.First, now.Second, now.Between, pose);
            WarpStride();
            if (now.Restart)
            {
                Memory->Blend.Reset();
                Memory->Left.Reset();
                Memory->Right.Reset();
                Memory->Lowered = 0f;
            }
            else if (Memory->Cuts != now.Cuts) Memory->Blend.Cut(now.Blend);
            Memory->Cuts = now.Cuts;
            Memory->Step = now.Step;
            Memory->Blend.Step(pose, now.DeltaTime);
            Memory->ChestSwing = new Vector3(pose[PoseLayout.ChestSwing], pose[PoseLayout.ChestSwing + 1], pose[PoseLayout.ChestSwing + 2]);
            Memory->PelvisTurn = pose[PoseLayout.PelvisTurn];

            FootState feet = default;
            feet.Left = Foot(0, ref Memory->Left, (now.Contacts & 1) != 0);
            feet.Right = Foot(1, ref Memory->Right, (now.Contacts & 2) != 0);
            feet.LeftPlanted = Memory->Left.Planted;
            feet.RightPlanted = Memory->Right.Planted;
            Memory->Feet = feet;
        }

        /// <summary>Applies stride warping to the sampled pose, so that it is included in transitions.</summary>
        void WarpStride()
        {
            ref PoseInput now = ref Memory->Now;
            float* pose = Memory->Pose;
            var centre = new System.Numerics.Vector3(pose[0], 0f, pose[2]);
            for (int side = 0; side < 2; side++)
            {
                float* at = pose + PoseLayout.Feet + side * 3;
                float* ball = pose + PoseLayout.Balls + side * 3;
                // The rotation of the foot is unchanged, so the ball moves with the ankle.
                var foot = new System.Numerics.Vector3(at[0], at[1], at[2]);
                System.Numerics.Vector3 moved = now.Stride.Apply(foot, centre, now.ClipVelocity) - foot;
                at[0] += moved.X;
                at[2] += moved.Z;
                ball[0] += moved.X;
                ball[2] += moved.Z;
            }
            float turn = now.Stride.Turn * HipShare * Mathf.Rad2Deg;
            Quaternion body = Quaternion.AngleAxis(turn, Vector3.up) * new Quaternion(pose[3], pose[4], pose[5], pose[6]);
            (pose[3], pose[4], pose[5], pose[6]) = (body.x, body.y, body.z, body.w);
            pose[PoseLayout.PelvisTurn] += turn;
        }

        Vector3 Foot(int side, ref FootLock hold, bool contact)
        {
            ref PoseInput now = ref Memory->Now;
            float* pose = Memory->Pose;
            float* at = pose + PoseLayout.Feet + side * 3;
            float* ball = pose + PoseLayout.Balls + side * 3;
            var local = new System.Numerics.Vector3(at[0], at[1], at[2]) * now.Size;
            System.Numerics.Vector3 fitted = now.Body.ToWorldPoint(local);
            if (!now.LockFeet)
            {
                hold.Reset();
                return fitted.ToUnity();
            }
            // The ball of the foot is locked, which allows the heel to rise.
            System.Numerics.Vector3 toBall = now.Body.ToWorldDirection(new System.Numerics.Vector3(ball[0] - at[0], ball[1] - at[1], ball[2] - at[2]) * now.Size);
            System.Numerics.Vector3 held = hold.Step(fitted + toBall, contact, now.Turned, now.DeltaTime, now.FootLock);
            return (held - new RootPose(default, hold.Twist).ToWorldDirection(toBall)).ToUnity();
        }
    }

    /// <summary>Handles of the spine bones from the lowest to the chest, and of the head.</summary>
    unsafe struct SpineHandles
    {
        public static readonly Vector3 Shares = new(0.4f, 0.35f, 0.25f);

        TransformStreamHandle _a, _b, _c;
        public TransformStreamHandle Head;
        public int Count;
        public bool HasHead;

        public static SpineHandles Of(Animator animator)
        {
            SpineHandles spine = default;
            foreach (HumanBodyBones bone in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                if (animator.GetBoneTransform(bone) is { } at && at != null) spine[spine.Count++] = animator.BindStreamTransform(at);
            if (animator.GetBoneTransform(HumanBodyBones.Head) is { } head && head != null) (spine.Head, spine.HasHead) = (animator.BindStreamTransform(head), true);
            return spine;
        }

        public ref TransformStreamHandle this[int i] => ref UnsafeUtility.ArrayElementAsRef<TransformStreamHandle>(UnsafeUtility.AddressOf(ref _a), i);

        /// <summary>Rotates the chest in world space. The head keeps its orientation.</summary>
        public void Rotate(AnimationStream stream, Quaternion by)
        {
            if (Count == 0) return;
            Quaternion look = HasHead ? Head.GetRotation(stream) : Quaternion.identity;
            Bend(stream, by * this[Count - 1].GetRotation(stream), Shares);
            if (HasHead) Head.SetRotation(stream, look);
        }

        /// <summary>Rotates the chest to a world rotation, distributed over the spine bones.</summary>
        public void Bend(AnimationStream stream, Quaternion wanted, Vector3 shares)
        {
            // World rotations are expensive to set, so all are read first and written as local rotations from the bottom up.
            float left = 0f;
            for (int i = 0; i < Count; i++) left += shares[i];
            Quaternion* stood = stackalloc Quaternion[3];
            for (int i = 0; i < Count; i++) stood[i] = this[i].GetRotation(stream);
            Quaternion added = Quaternion.identity;
            for (int i = 0; i < Count; i++)
            {
                Quaternion local = this[i].GetLocalRotation(stream), parent = added * stood[i] * Quaternion.Inverse(local);
                Quaternion missing = wanted * Quaternion.Inverse(added * stood[Count - 1]);
                added = Quaternion.Slerp(Quaternion.identity, missing, shares[i] / left) * added;
                this[i].SetLocalRotation(stream, Quaternion.Inverse(parent) * added * stood[i]);
                left -= shares[i];
            }
        }

        /// <summary>Position of the chest in another pose with its spine rotated in the same way.</summary>
        public Vector3 ChestAt(AnimationStream pose, Quaternion wanted, Vector3 shares)
        {
            float left = 0f;
            for (int i = 0; i < Count; i++) left += shares[i];
            Quaternion last = this[Count - 1].GetRotation(pose), added = Quaternion.identity;
            Vector3 from = this[0].GetPosition(pose), at = from;
            for (int i = 0; i < Count; i++)
            {
                Vector3 here = this[i].GetPosition(pose);
                at += added * (here - from);
                from = here;
                added = Quaternion.Slerp(Quaternion.identity, wanted * Quaternion.Inverse(added * last), shares[i] / left) * added;
                left -= shares[i];
            }
            return at;
        }
    }

    struct LegHandles
    {
        public TransformStreamHandle Hip, Knee, Ankle;
        /// <summary>Rotation axis of the knee in the space of the thigh. It is required because the axis cannot be derived from a straight leg.</summary>
        public Vector3 Hinge;
    }

    /// <summary>Moves the feet to the targets of <see cref="MotionPoseJob"/> by inverse kinematics, after all other changes to the pose.</summary>
    [BurstCompile]
    unsafe struct MotionFeetJob : IAnimationJob
    {
        [NativeDisableUnsafePtrRestriction] public DrawnState* Memory;
        public TransformStreamHandle Pelvis;
        public LegHandles Left, Right;
        public SpineHandles Spine;
        /// <summary>Length of the leg in metres.</summary>
        public float Leg;
        /// <summary>Maximum lowering of the pelvis relative to the size of the character.</summary>
        const float LowestHips = 0.05f;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            if (Memory == null || Memory->Poses.Values == null) return;
            if (Memory->Now.HasTorso && Memory->Now.BendTorso) Spine.Rotate(stream, Memory->Now.Torso);
            Vector2 shares = Memory->Now.FeetShare;
            float share = Mathf.Max(shares.x, shares.y);
            if (share <= 0f) return;
            // During transitions the ankles of the blended joints differ from the blended foot targets.
            Vector3 left = Left.Ankle.GetPosition(stream), right = Right.Ankle.GetPosition(stream);
            Vector3 toLeft = Vector3.Lerp(left, Memory->Feet.Left, shares.x), toRight = Vector3.Lerp(right, Memory->Feet.Right, shares.y);
            bool fresh = Memory->FeetStep != Memory->Step;
            if (fresh)
            {
                Memory->FeetStep = Memory->Step;
                Lower(stream, toLeft, toRight);
            }
            if (Memory->Lowered > 0f) Pelvis.SetPosition(stream, Pelvis.GetPosition(stream) - Vector3.up * (Memory->Lowered * share));
            Solve(stream, ref Left, toLeft, Memory->Left.Twist * shares.x);
            Solve(stream, ref Right, toRight, Memory->Right.Twist * shares.y);
            if (!fresh) return;
            Memory->Left.Fell((Left.Ankle.GetPosition(stream) - toLeft).ToNumerics());
            Memory->Right.Fell((Right.Ankle.GetPosition(stream) - toRight).ToNumerics());
        }

        void Lower(AnimationStream stream, Vector3 toLeft, Vector3 toRight)
        {
            float needed = 0f, most = LowestHips * Memory->Now.Size;
            if (Memory->Left.Planted)
            {
                needed = Missing(Left.Hip.GetPosition(stream), toLeft);
                if (needed > most) Memory->Left.Stretch();
            }
            if (Memory->Right.Planted)
            {
                float other = Missing(Right.Hip.GetPosition(stream), toRight);
                if (other > most) Memory->Right.Stretch();
                needed = Mathf.Max(needed, other);
            }
            needed = Mathf.Min(needed, most);
            float half = needed > Memory->Lowered ? 0.02f : 0.08f;
            Memory->Lowered = Mathf.Lerp(needed, Memory->Lowered, Mathf.Exp(-0.6931472f * Memory->Now.DeltaTime / half));
        }

        /// <summary>Distance by which the hip has to be lowered for the leg to reach a foot.</summary>
        float Missing(Vector3 hip, Vector3 foot)
        {
            float longest = Leg * Longest;
            Vector3 way = foot - hip;
            float high = longest * longest - way.x * way.x - way.z * way.z;
            return high > 0f ? Mathf.Max(0f, -way.y - Mathf.Sqrt(high)) : 0f;
        }

        /// <summary>Two-bone inverse kinematics for a leg. The knee keeps its direction. The foot keeps its rotation except for the twist in radians.</summary>
        static void Solve(AnimationStream stream, ref LegHandles leg, Vector3 to, float twist)
        {
            Quaternion foot = leg.Ankle.GetRotation(stream);
            Vector3 hip = leg.Hip.GetPosition(stream), knee = leg.Knee.GetPosition(stream), ankle = leg.Ankle.GetPosition(stream);
            float thigh = Vector3.Distance(hip, knee), shin = Vector3.Distance(knee, ankle);
            float now = Vector3.Distance(hip, ankle), far = Mathf.Max(Reach(Vector3.Distance(hip, to), thigh + shin), Mathf.Abs(thigh - shin) + 1e-3f);
            Vector3 fold = Vector3.Cross(ankle - knee, hip - knee) / Mathf.Max(thigh * shin, 1e-6f), hinge = leg.Hip.GetRotation(stream) * leg.Hinge;
            // A transition can overextend the knee. It is then bent in the anatomical direction.
            float corner = Corner(thigh, shin, now), sure = Mathf.Clamp01(Vector3.Dot(fold, hinge) * 4f);
            if (Vector3.Dot(fold, hinge) < 0f) corner = 2f * Mathf.PI - corner;
            Vector3 axis = Vector3.Slerp(hinge, sure > 0f ? fold.normalized : hinge, sure);
            leg.Knee.SetRotation(stream, Quaternion.AngleAxis((corner - Corner(thigh, shin, far)) * Mathf.Rad2Deg, axis) * leg.Knee.GetRotation(stream));
            ankle = leg.Ankle.GetPosition(stream);
            leg.Hip.SetRotation(stream, Quaternion.FromToRotation(ankle - hip, to - hip) * leg.Hip.GetRotation(stream));
            leg.Ankle.SetRotation(stream, Quaternion.AngleAxis(twist * Mathf.Rad2Deg, Vector3.up) * foot);
        }

        /// <summary>Reached distance for a target distance. Close to full extension, small changes of the distance cause large rotations of the knee. From <see
        /// cref="Free"/> on the reached distance therefore approaches <see cref="Longest"/> asymptotically.</summary>
        static float Reach(float far, float full)
        {
            float free = full * Free, room = full * (Longest - Free);
            return far <= free ? far : free + room * (1f - Mathf.Exp((free - far) / room));
        }

        /// <summary>Fractions of the leg length.</summary>
        const float Free = 0.98f, Longest = 0.992f;

        /// <summary>Angle of the knee for a distance between hip and ankle.</summary>
        static float Corner(float thigh, float shin, float far)
            => Mathf.Acos(Mathf.Clamp((thigh * thigh + shin * shin - far * far) / (2f * thigh * shin), -1f, 1f));
    }
}
