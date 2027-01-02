#nullable enable
using System;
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
        /// <summary>Whether the foot is on the ground in the clip.</summary>
        public bool LeftContact, RightContact;
    }

    /// <summary>A pose in the form of the Humanoid, without its muscle values. Positions are relative to the transform of the character and divided by <see
    /// cref="Animator.humanScale"/> and the scale of the transform.</summary>
    public struct HumanoidPose
    {
        /// <summary>Position and rotation of the body as in <see cref="AnimationHumanStream.bodyLocalPosition"/> and <see
        /// cref="AnimationHumanStream.bodyLocalRotation"/>.</summary>
        public Vector3 BodyPosition;
        public Quaternion BodyRotation;
        /// <summary>Targets of the ankles. The muscle values do not include stride warping. <see cref="PoseAccess.MoveFeet"/> moves the legs to these targets.</summary>
        public Vector3 LeftFoot, RightFoot;
        /// <summary>Whether the foot is on the ground in the clip.</summary>
        public bool LeftContact, RightContact;
    }

    /// <summary>Access to the pose of a character from any job, for games that compute the final pose without an Animator. A character may only be evaluated by one
    /// thread at a time, and not during <see cref="MotionGroup.Step"/>. Valid until the character is disabled or its database is changed.</summary>
    public unsafe struct PoseAccess
    {
        /// <summary>Number of muscle values. Their order is that of <see cref="MuscleHandle.GetMuscleHandles"/>.</summary>
        public const int MuscleCount = 95;

        [NativeDisableUnsafePtrRestriction] internal DrawnState* State;

        /// <summary>Computes the pose of the last step. Repeated calls return the same pose. False while no pose was selected yet.</summary>
        /// <param name="muscles">Receives <see cref="MuscleCount"/> values.</param>
        public bool TryEvaluate(float* muscles, out HumanoidPose pose)
        {
            pose = default;
            if (State == null || !State->Evaluate(out pose)) return false;
            UnsafeUtility.MemCpy(muscles, State->Pose + PoseLayout.Joints, MuscleCount * sizeof(float));
            return true;
        }

        /// <summary>Length in metres of one unit of the Humanoid for this character.</summary>
        public float Size => State != null ? State->Now.Size : 1f;
        /// <summary>Periodic rotation of the chest in the current frame of the clip in degrees, see <see cref="PoseLayout.ChestSwing"/>.</summary>
        public Vector3 ChestSwing => State != null ? State->ChestSwing : Vector3.zero;
        /// <summary>Whether the torso is rotated in this step, and by how much in world space: the sum of all torso offsets. For modules with <see
        /// cref="MotionModule.AppliesTorsoOffset"/>.</summary>
        public bool HasTorsoOffset => State != null && State->Now.HasTorso;
        public Quaternion TorsoOffset => HasTorsoOffset ? State->Now.Torso : Quaternion.identity;

        /// <summary>Moves the legs of the evaluated pose to its foot targets, as the Animator does. Does nothing while a module controls the legs.</summary>
        /// <param name="pose">The bones of the pose returned by <see cref="TryEvaluate"/>.</param>
        public void MoveFeet<T>(ref T pose) where T : struct, ILegPose
        {
            if (State != null && State->Poses.Values != null) State->MoveFeet(ref pose);
        }
    }

    /// <summary>The bones that are read and written to move the feet, parents before their children.</summary>
    public enum LegBone { Pelvis, LeftThigh, LeftShin, LeftFoot, RightThigh, RightShin, RightFoot }

    /// <summary>The legs of a pose in world space. Bones move with their parents: a change to the pelvis or a thigh has to be included in the next value read from the
    /// bones below it.</summary>
    /// <remarks>Implement it in a struct, so that Burst can compile the calls.</remarks>
    public interface ILegPose
    {
        Vector3 GetPosition(LegBone bone);
        Quaternion GetRotation(LegBone bone);
        /// <summary>Only called for <see cref="LegBone.Pelvis"/>.</summary>
        void SetPosition(LegBone bone, Vector3 position);
        void SetRotation(LegBone bone, Quaternion rotation);
    }

    /// <summary>A separate copy of the pose state of a character. It allows a second evaluation while the Animator evaluates the same step on another thread.</summary>
    public sealed unsafe class PoseStateCopy : IDisposable
    {
        NativeArray<DrawnState> _state;
        NativeArray<float> _values;

        /// <summary>Copies the state of the character. Has to be called after <see cref="MotionGroup.Step"/> and before the Animator evaluates the step. The
        /// returned access is valid until the next call.</summary>
        public PoseAccess Take(MotionCharacter character)
        {
            DrawnState* from = character.PoseAccess.State;
            if (from == null || from->Poses.Values == null) return default;
            int width = from->Poses.Width, length = width + PoseBlend.Memory(width);
            if (!_state.IsCreated) _state = new NativeArray<DrawnState>(1, Allocator.Persistent);
            if (_values.Length != length)
            {
                if (_values.IsCreated) _values.Dispose();
                _values = new NativeArray<float>(length, Allocator.Persistent);
            }
            var state = (DrawnState*)_state.GetUnsafePtr();
            var values = (float*)_values.GetUnsafePtr();
            *state = *from;
            state->Pose = values;
            UnsafeUtility.MemCpy(values, from->Pose, width * sizeof(float));
            state->Blend = from->Blend.CopyTo(values + width);
            return new PoseAccess { State = state };
        }

        public void Dispose()
        {
            if (_state.IsCreated) _state.Dispose();
            if (_values.IsCreated) _values.Dispose();
        }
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
        /// <summary>Weights of the foot targets, left and right. 0 while a module controls the leg.</summary>
        public Vector2 FeetShare;
        /// <summary>The rendered root relative to the transform.</summary>
        public RootPose Offset;
        /// <summary>Size of the character. Lengths of the pose table are multiplied by it.</summary>
        public float Size;
        /// <summary>Weight of the periodic vertical movement of the body.</summary>
        public float Bob;
        /// <summary>Velocity of the rendered root in world space in metres per second, and the kept share of the swing past it after a stop.</summary>
        public System.Numerics.Vector2 BodyVelocity;
        public float StopSwing;
        public Stride Stride;
        public System.Numerics.Vector2 ClipVelocity;
        public byte Contacts;
        /// <summary>Additional rotation of the torso in world space, and whether <see cref="MotionFeetJob"/> has to apply it.</summary>
        public Quaternion Torso;
        public bool HasTorso, BendTorso;
    }

    /// <summary>Measurements of the legs of an avatar, and the inverse kinematics that use them.</summary>
    public struct LegRig
    {
        /// <summary>Length of a leg in metres.</summary>
        public float Length;
        /// <summary>Rotation axes of the knees in the space of the thighs. They are required because the axis cannot be derived from a straight leg.</summary>
        public Vector3 LeftHinge, RightHinge;

        public static LegRig Of(Animator animator)
        {
            Vector3 knee = Find(animator, LegBone.LeftShin).position;
            return new LegRig
            {
                Length = Vector3.Distance(Find(animator, LegBone.LeftThigh).position, knee) + Vector3.Distance(knee, Find(animator, LegBone.LeftFoot).position),
                LeftHinge = Hinge(animator, LegBone.LeftThigh), RightHinge = Hinge(animator, LegBone.RightThigh),
            };
        }

        /// <summary>Moves a foot to a position in world space. The knee keeps its direction and the foot its rotation.</summary>
        /// <param name="thigh"><see cref="LegBone.LeftThigh"/> or <see cref="LegBone.RightThigh"/>.</param>
        public readonly void Solve<T>(ref T pose, LegBone thigh, Vector3 foot) where T : struct, ILegPose
            => DrawnState.Solve(ref pose, thigh, thigh == LegBone.LeftThigh ? LeftHinge : RightHinge, foot);

        static Vector3 Hinge(Animator animator, LegBone thigh) => Quaternion.Inverse(RestPose.Of(animator, Find(animator, thigh))) * Vector3.right;

        internal static Transform Find(Animator animator, LegBone bone) => animator.GetBoneTransform(bone switch
        {
            LegBone.Pelvis => HumanBodyBones.Hips,
            LegBone.LeftThigh => HumanBodyBones.LeftUpperLeg,
            LegBone.LeftShin => HumanBodyBones.LeftLowerLeg,
            LegBone.LeftFoot => HumanBodyBones.LeftFoot,
            LegBone.RightThigh => HumanBodyBones.RightUpperLeg,
            LegBone.RightShin => HumanBodyBones.RightLowerLeg,
            _ => HumanBodyBones.RightFoot,
        });
    }

    /// <summary>State of a character that is shared by its animation jobs. It is kept in native memory because jobs are copied.</summary>
    unsafe struct DrawnState
    {
        public PoseInput Now;
        /// <summary>The rendered pose of the last step.</summary>
        public float* Pose;
        public PoseView Poses;
        public PoseBlend Blend;
        public StopSwing Swing;
        public FootState Feet;
        public int Step, Cuts;
        /// <summary>See <see cref="PoseLayout.ChestSwing"/>.</summary>
        public Vector3 ChestSwing;
        /// <summary>Yaw of the rendered pelvis relative to the rendered root in degrees.</summary>
        public float PelvisTurn;
        public LegRig Legs;

        /// <summary>The pose of the current step. Repeated calls in the same step return the same pose.</summary>
        public bool Evaluate(out HumanoidPose result)
        {
            result = default;
            if (Poses.Values == null) return false;
            if (Step != Now.Step) Advance();
            Quaternion offset = Now.Offset.Rotation();
            result.BodyPosition = offset * new Vector3(Pose[0], Pose[1] - Pose[PoseLayout.Bob] * (1f - Now.Bob), Pose[2]) + Now.Offset.Position.ToUnity() / Now.Size;
            result.BodyRotation = offset * new Quaternion(Pose[3], Pose[4], Pose[5], Pose[6]);
            result.LeftFoot = Now.Offset.ToWorldPoint(Now.Body.ToLocalPoint(Feet.Left.ToNumerics())).ToUnity() / Now.Size;
            result.RightFoot = Now.Offset.ToWorldPoint(Now.Body.ToLocalPoint(Feet.Right.ToNumerics())).ToUnity() / Now.Size;
            result.LeftContact = (Now.Contacts & 1) != 0;
            result.RightContact = (Now.Contacts & 2) != 0;
            return true;
        }

        /// <summary>Fraction of the orientation warping applied to the pelvis.</summary>
        const float HipShare = 0.4f;

        /// <summary>Computes the pose of the current step from the pose of the previous step.</summary>
        void Advance()
        {
            PoseInput now = Now;
            float* pose = Pose;
            Poses.Sample(now.First, now.Second, now.Between, pose);
            WarpStride();
            if (now.Restart)
            {
                Blend.Reset();
                Swing.Reset();
            }
            else if (Cuts != now.Cuts) Blend.Cut(now.Blend);
            Cuts = now.Cuts;
            Step = now.Step;
            Blend.Step(pose, now.DeltaTime);
            ChestSwing = new Vector3(pose[PoseLayout.ChestSwing], pose[PoseLayout.ChestSwing + 1], pose[PoseLayout.ChestSwing + 2]);
            PelvisTurn = pose[PoseLayout.PelvisTurn];

            MoveBody();

            FootState feet = default;
            feet.Left = Foot(0);
            feet.Right = Foot(1);
            feet.LeftContact = (now.Contacts & 1) != 0;
            feet.RightContact = (now.Contacts & 2) != 0;
            Feet = feet;
        }

        /// <summary>Moves the body for the scaled swing of a stop. The targets of the feet do not change.</summary>
        void MoveBody()
        {
            PoseInput now = Now;
            System.Numerics.Vector3 at = now.Body.ToWorldDirection(new System.Numerics.Vector3(Pose[0], 0f, Pose[2]));
            System.Numerics.Vector2 by = Swing.Step(new System.Numerics.Vector2(at.X, at.Z) * now.Size, now.BodyVelocity, now.StopSwing, now.DeltaTime) / now.Size;
            System.Numerics.Vector3 moved = now.Body.ToLocalDirection(new System.Numerics.Vector3(by.X, 0f, by.Y));
            Pose[0] += moved.X;
            Pose[2] += moved.Z;
        }

        /// <summary>Applies stride warping to the sampled pose, so that it is included in transitions.</summary>
        void WarpStride()
        {
            PoseInput now = Now;
            float* pose = Pose;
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

        Vector3 Foot(int side)
        {
            float* at = Pose + PoseLayout.Feet + side * 3;
            return Now.Body.ToWorldPoint(new System.Numerics.Vector3(at[0], at[1], at[2]) * Now.Size).ToUnity();
        }

        /// <summary>Moves the legs to the foot targets by inverse kinematics.</summary>
        public void MoveFeet<T>(ref T pose) where T : struct, ILegPose
        {
            Vector2 shares = Now.FeetShare;
            if (Mathf.Max(shares.x, shares.y) <= 0f) return;
            // During transitions the ankles of the blended joints differ from the blended foot targets.
            Vector3 toLeft = Vector3.Lerp(pose.GetPosition(LegBone.LeftFoot), Feet.Left, shares.x);
            Vector3 toRight = Vector3.Lerp(pose.GetPosition(LegBone.RightFoot), Feet.Right, shares.y);
            Solve(ref pose, LegBone.LeftThigh, Legs.LeftHinge, toLeft);
            Solve(ref pose, LegBone.RightThigh, Legs.RightHinge, toRight);
        }

        /// <summary>Two-bone inverse kinematics for a leg. The knee keeps its direction. The foot keeps its rotation.</summary>
        internal static void Solve<T>(ref T pose, LegBone hipBone, Vector3 straight, Vector3 to) where T : struct, ILegPose
        {
            LegBone kneeBone = hipBone + 1, ankleBone = hipBone + 2;
            Quaternion foot = pose.GetRotation(ankleBone);
            Vector3 hip = pose.GetPosition(hipBone), knee = pose.GetPosition(kneeBone), ankle = pose.GetPosition(ankleBone);
            float thigh = Vector3.Distance(hip, knee), shin = Vector3.Distance(knee, ankle);
            float now = Vector3.Distance(hip, ankle), far = Mathf.Max(Reach(Vector3.Distance(hip, to), thigh + shin), Mathf.Abs(thigh - shin) + 1e-3f);
            Vector3 fold = Vector3.Cross(ankle - knee, hip - knee) / Mathf.Max(thigh * shin, 1e-6f), hinge = pose.GetRotation(hipBone) * straight;
            // A transition can overextend the knee. It is then bent in the anatomical direction.
            float corner = Corner(thigh, shin, now), sure = Mathf.Clamp01(Vector3.Dot(fold, hinge) * 4f);
            if (Vector3.Dot(fold, hinge) < 0f) corner = 2f * Mathf.PI - corner;
            Vector3 axis = Vector3.Slerp(hinge, sure > 0f ? fold.normalized : hinge, sure);
            pose.SetRotation(kneeBone, Quaternion.AngleAxis((corner - Corner(thigh, shin, far)) * Mathf.Rad2Deg, axis) * pose.GetRotation(kneeBone));
            ankle = pose.GetPosition(ankleBone);
            pose.SetRotation(hipBone, Quaternion.FromToRotation(ankle - hip, to - hip) * pose.GetRotation(hipBone));
            pose.SetRotation(ankleBone, foot);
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

    /// <summary>Applies the selected frame to the Humanoid: samples the pose table, blends transitions and computes the foot targets with stride warping. <see
    /// cref="MotionFeetJob"/> applies them.</summary>
    [BurstCompile]
    unsafe struct MotionPoseJob : IAnimationJob
    {
        [NativeDisableUnsafePtrRestriction] public DrawnState* Memory;
        [ReadOnly] public NativeArray<MuscleHandle> Muscles;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            if (!stream.isHumanStream || Memory == null || !Memory->Evaluate(out HumanoidPose pose)) return;
            AnimationHumanStream human = stream.AsHuman();
            human.bodyLocalPosition = pose.BodyPosition;
            human.bodyLocalRotation = pose.BodyRotation;
            for (int i = 0; i < Muscles.Length; i++) human.SetMuscle(Muscles[i], Memory->Pose[PoseLayout.Joints + i]);
            for (var goal = AvatarIKGoal.LeftFoot; goal <= AvatarIKGoal.RightHand; goal++)
            {
                human.SetGoalWeightPosition(goal, 0f);
                human.SetGoalWeightRotation(goal, 0f);
            }
            // Without goals this only converts the muscle values to bone transforms.
            human.SolveIK();
        }
    }

    /// <summary>Handles of the spine bones from the lowest to the chest, and of the head, for an animation job.</summary>
    public unsafe struct SpineHandles
    {
        /// <summary>Default distribution of a rotation over the spine bones.</summary>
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

    /// <summary>The bones of the legs in the stream of the Animator, for an animation job. <see cref="Stream"/> has to be set before and reset after its use.</summary>
    public unsafe struct LegHandles : ILegPose
    {
        public AnimationStream Stream;
        TransformStreamHandle _pelvis, _leftThigh, _leftShin, _leftFoot, _rightThigh, _rightShin, _rightFoot;

        public static LegHandles Of(Animator animator)
        {
            LegHandles legs = default;
            for (var bone = LegBone.Pelvis; bone <= LegBone.RightFoot; bone++) legs[bone] = animator.BindStreamTransform(LegRig.Find(animator, bone));
            return legs;
        }

        ref TransformStreamHandle this[LegBone bone] => ref UnsafeUtility.ArrayElementAsRef<TransformStreamHandle>(UnsafeUtility.AddressOf(ref _pelvis), (int)bone);

        public Vector3 GetPosition(LegBone bone) => this[bone].GetPosition(Stream);
        public Quaternion GetRotation(LegBone bone) => this[bone].GetRotation(Stream);
        public void SetPosition(LegBone bone, Vector3 position) => this[bone].SetPosition(Stream, position);
        public void SetRotation(LegBone bone, Quaternion rotation) => this[bone].SetRotation(Stream, rotation);
    }

    /// <summary>Moves the feet to the targets of <see cref="MotionPoseJob"/> by inverse kinematics, after all other changes to the pose.</summary>
    [BurstCompile]
    unsafe struct MotionFeetJob : IAnimationJob
    {
        [NativeDisableUnsafePtrRestriction] public DrawnState* Memory;
        public LegHandles Legs;
        public SpineHandles Spine;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            if (Memory == null || Memory->Poses.Values == null) return;
            if (Memory->Now.HasTorso && Memory->Now.BendTorso) Spine.Rotate(stream, Memory->Now.Torso);
            Legs.Stream = stream;
            Memory->MoveFeet(ref Legs);
            Legs.Stream = default;
        }
    }
}
