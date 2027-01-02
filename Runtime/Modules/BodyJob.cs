#nullable enable
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;

namespace Posefinder.Unity
{
    /// <summary>Determines how a bone is combined with the clip.</summary>
    enum BodyPart : byte
    {
        /// <summary>Pelvis and legs, blended before the torso.</summary>
        Legs,
        /// <summary>Rotated together toward the target of the chest.</summary>
        Spine,
        Neck,
        /// <summary>Rotated in world space.</summary>
        Head,
        /// <summary>Arms, fingers, eyes, jaw and transforms outside the Humanoid skeleton.</summary>
        Free,
    }

    /// <summary>Determines the source of the torso rotation.</summary>
    enum ChestOwner : byte
    {
        /// <summary>Pose search only. The layer has no influence.</summary>
        Search,
        /// <summary>Clip of the base pose while standing.</summary>
        Hold,
        /// <summary>Pose search with reduced periodic motion.</summary>
        Run,
        /// <summary>Played clip, aligned with the aim direction.</summary>
        Raised,
    }

    /// <summary>Part of an arm that decides how the hand holds an object.</summary>
    enum HandHold : byte { None, LeftForearm, RightForearm, LeftHand, RightHand }

    /// <summary>A bone controlled by the pose search or the layer.</summary>
    struct BodyJoint
    {
        public TransformStreamHandle Bone;
        public BodyPart Part;
        /// <summary>Whether position and scale are animated, as for the hips and transforms outside the Humanoid skeleton.</summary>
        public bool Moves, Scales;
        /// <summary>Upper arm.</summary>
        public bool Lifts;
        /// <summary>Shoulder to hand. These bones are blended after the lean compensation and recorded from the final pose, since Unity redistributes the arm twist
        /// between them.</summary>
        public bool Late;
        /// <summary>Lower arm, or the hand and everything below it.</summary>
        public HandHold Holds;
        /// <summary>Direction of the lower arm in its own space.</summary>
        public Vector3 Along;

        /// <summary>Determines the part of the arm a transform belongs to.</summary>
        public static HandHold HoldOf(Animator animator, Transform at)
        {
            if (at == animator.GetBoneTransform(HumanBodyBones.LeftLowerArm)) return HandHold.LeftForearm;
            if (at == animator.GetBoneTransform(HumanBodyBones.RightLowerArm)) return HandHold.RightForearm;
            if (at.IsChildOf(animator.GetBoneTransform(HumanBodyBones.LeftHand))) return HandHold.LeftHand;
            return at.IsChildOf(animator.GetBoneTransform(HumanBodyBones.RightHand)) ? HandHold.RightHand : HandHold.None;
        }

        public static Transform Chest(Animator animator)
        {
            foreach (HumanBodyBones bone in new[] { HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine })
                if (animator.GetBoneTransform(bone) is { } found && found != null) return found;
            throw new System.InvalidOperationException($"{animator.name} has no spine bone.");
        }

        /// <summary>All bones of the Humanoid skeleton except eyes and jaw, parents before children.</summary>
        /// <param name="bones">Receives the <see cref="HumanBodyBones"/> of each joint.</param>
        public static void Collect(Animator animator, List<BodyJoint> joints, List<int> bones)
        {
            var found = new Dictionary<Transform, HumanBodyBones>();
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
                if (!IsFace(bone) && animator.GetBoneTransform(bone) is { } at && at != null) found[at] = bone;
            foreach (Transform at in animator.GetComponentsInChildren<Transform>())
            {
                if (!found.TryGetValue(at, out HumanBodyBones bone)) continue;
                AvatarMaskBodyPart part = PoseMask.PartOf(bone);
                bool arm = part is AvatarMaskBodyPart.LeftArm or AvatarMaskBodyPart.RightArm;
                HandHold holds = HoldOf(animator, at);
                joints.Add(new BodyJoint
                {
                    Holds = holds, Along = holds is HandHold.LeftForearm or HandHold.RightForearm
                        ? at.InverseTransformPoint(animator.GetBoneTransform(holds == HandHold.LeftForearm ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand).position).normalized : default,
                    Bone = animator.BindStreamTransform(at), Moves = bone == HumanBodyBones.Hips, Late = arm, Lifts = bone is HumanBodyBones.LeftUpperArm or HumanBodyBones.RightUpperArm,
                    Part = part switch
                    {
                        AvatarMaskBodyPart.Root or AvatarMaskBodyPart.LeftLeg or AvatarMaskBodyPart.RightLeg => BodyPart.Legs,
                        AvatarMaskBodyPart.Body => BodyPart.Spine,
                        AvatarMaskBodyPart.Head => bone == HumanBodyBones.Neck ? BodyPart.Neck : BodyPart.Head,
                        _ => BodyPart.Free,
                    },
                });
                bones.Add((int)bone);
            }
        }

        /// <summary>Eyes and jaw are only bound if a mask has a weight for them.</summary>
        public static bool IsFace(HumanBodyBones bone) => bone is HumanBodyBones.LeftEye or HumanBodyBones.RightEye or HumanBodyBones.Jaw;
    }

    /// <summary>Two-bone inverse kinematics for an arm.</summary>
    struct ArmHandles
    {
        /// <summary>Fraction of the arm length up to which the target is reached exactly.</summary>
        const float Stretch = 0.96f;

        public TransformStreamHandle Upper, Lower, Hand;
        /// <summary>Rotation axis of the elbow in the space of the upper arm. It is required because the axis cannot be derived from a straight arm.</summary>
        public Vector3 Hinge;
        /// <summary>Length of the arm in metres.</summary>
        public float Length;

        public static ArmHandles Of(Animator animator, bool left) => new ArmHandles
        {
            Hinge = Quaternion.Inverse(RestPose.Of(animator, animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm))) * (left ? Vector3.up : Vector3.down),
            Length = Between(animator, left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm)
                + Between(animator, left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand),
            Upper = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm)),
            Lower = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm)),
            Hand = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand)),
        };

        static float Between(Animator animator, HumanBodyBones from, HumanBodyBones to)
            => Vector3.Distance(animator.GetBoneTransform(from).position, animator.GetBoneTransform(to).position);

        /// <summary>Moves the hand to a target position and rotation, limited by the length of the arm.</summary>
        public void Reach(AnimationStream stream, Vector3 to, Quaternion turned, float share)
        {
            if (share <= 0f) return;
            Vector3 shoulder = Upper.GetPosition(stream), elbow = Lower.GetPosition(stream), hand = Hand.GetPosition(stream);
            Quaternion hold = Quaternion.Slerp(Hand.GetRotation(stream), turned, share);
            to = Vector3.Lerp(hand, to, share);
            float upper = (elbow - shoulder).magnitude, lower = (hand - elbow).magnitude;
            float most = upper + lower, away = Mathf.Max((to - shoulder).magnitude, Mathf.Abs(upper - lower) + 1e-3f), free = most * Stretch;
            // Close to full extension the reached distance approaches the arm length asymptotically, which avoids a locked elbow.
            if (away > free) away = free + (most - free) * (1f - Mathf.Exp((free - away) / (most - free)));
            float inside = Mathf.Acos(Mathf.Clamp((upper * upper + lower * lower - away * away) / (2f * upper * lower), -1f, 1f)) * Mathf.Rad2Deg;
            // The more the arm is stretched, the more the axis of the elbow decides instead of the current bend.
            Vector3 fold = Vector3.Cross(elbow - shoulder, hand - elbow) / Mathf.Max(upper * lower, 1e-6f), hinge = Upper.GetRotation(stream) * Hinge;
            float sure = Mathf.Clamp01(fold.magnitude * 4f);
            Vector3 axis = sure > 0f ? Vector3.Slerp(hinge, fold.normalized, sure) : hinge;
            Quaternion bend = Quaternion.AngleAxis(Vector3.Angle(shoulder - elbow, hand - elbow) - inside, axis);
            Lower.SetRotation(stream, bend * Lower.GetRotation(stream));
            hand = elbow + bend * (hand - elbow);
            Upper.SetRotation(stream, Quaternion.FromToRotation(hand - shoulder, to - shoulder) * Upper.GetRotation(stream));
            Hand.SetRotation(stream, hold);
        }
    }

    /// <summary>Last rendered transform of a bone with its velocity, and the extrapolated transform since the last transition.</summary>
    struct BodyMemory
    {
        public Quaternion Shown, Carried;
        public Vector3 Turning, CarriedTurning;
        public Vector3 At, CarriedAt, Moving, CarriedMoving;

        /// <summary>Records the rendered transform.</summary>
        public void Note(Quaternion now, bool known, float dt)
        {
            Turning = known ? Between(Shown, now) / dt : Vector3.zero;
            Shown = now;
        }

        public void Note(Vector3 at, bool known, float dt)
        {
            Moving = known ? (at - At) / dt : Vector3.zero;
            At = at;
        }

        /// <summary>Advances the extrapolated transform. At a transition it starts from the last rendered transform.</summary>
        public void Go(bool cut, in BodyBlend blend)
        {
            if (cut) (Carried, CarriedTurning, CarriedAt, CarriedMoving) = (Shown, Turning, At, Moving);
            Carried = BodyJob.Turned(CarriedTurning * blend.Travelled) * Carried;
            CarriedTurning *= blend.Left;
            CarriedAt += CarriedMoving * blend.Travelled;
            CarriedMoving *= blend.Left;
        }

        static Vector3 Between(Quaternion from, Quaternion to)
        {
            Quaternion turn = to * Quaternion.Inverse(from);
            if (turn.w < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            var axis = new Vector3(turn.x, turn.y, turn.z);
            float half = axis.magnitude;
            return half > 1e-6f ? axis * (2f * Mathf.Atan2(half, turn.w) / half) : Vector3.zero;
        }
    }

    /// <summary>State of the inertial blends of the lower body (0) and the upper body (1).</summary>
    struct BodyBlend
    {
        /// <summary>Half-life of the extrapolated velocity in seconds.</summary>
        const float HalfLife = 0.05f;

        public int Step, Remembered;
        public float DeltaTime;
        /// <summary>Distance covered in this step per unit of velocity, and the factor by which the velocity is reduced.</summary>
        public float Travelled, Left;
        /// <summary>Number of recorded steps, up to 2.</summary>
        public int Known;
        Vector2 _elapsed, _duration;
        /// <summary>Whether a transition starts in this step.</summary>
        public bool CutLegs, CutAbove;
        /// <summary>Whether the free bones except the arms were already recorded in this step.</summary>
        public bool FreeNoted;

        public void Cut(int half, float seconds)
        {
            _elapsed[half] = 0f;
            _duration[half] = Known > 0 ? seconds : 0f;
            if (half == 0) CutLegs = true;
            else CutAbove = true;
        }

        public void Advance(float dt)
        {
            const float rate = 0.6931472f / HalfLife;
            Left = Mathf.Exp(-rate * dt);
            Travelled = (1f - Left) / rate;
            for (int i = 0; i < 2; i++) _elapsed[i] += dt;
        }

        /// <summary>Weight of the new source: 0 for the lower body, 1 for the upper body.</summary>
        public float ShareOf(int half)
        {
            float t = _duration[half] > 0f ? Mathf.Clamp01(_elapsed[half] / _duration[half]) : 1f;
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>Input of <see cref="BodyJob"/> for one step. It is read from native memory, which avoids two calls into the engine per character.</summary>
    struct BodyInput
    {
        public ChestOwner Who;
        /// <summary>Whether the clip controls the lower body.</summary>
        public bool Legs;
        /// <summary>Rotations of the simulated root, of the rendered root and of the aim direction.</summary>
        public Quaternion Facing, Rendered, Aim;
        public float Swing;
        /// <summary>Weight with which the hands keep the angle to the lower arm they have in the clip, and the share of the clip in it. The remainder is the first frame
        /// of the first base pose.</summary>
        public float HandKeep, HandMotion;
        /// <summary>Weights of the clip on the chest and the head, which are rotated in world space.</summary>
        public float Chest, Head;
        /// <summary>Progress of the release, and the weights of the base pose on the chest and the head.</summary>
        public float Release, AfterChest, AfterHead;
        /// <summary>Whether a mask has a weight for the pelvis, the legs or the neck.</summary>
        public bool Lower;
        /// <summary>Factor for the weights of the arms, by which an action leaves the arm swing to the locomotion.</summary>
        public float ArmShare;
        /// <summary>Whether the clip is an action, and the weights of the hand stabilization and the added locomotion.</summary>
        public bool Acts;
        public float Keep, AddedRotation, AddedLean;
        /// <summary>Weight of the pelvis height of an action.</summary>
        public float PelvisHeight;
        /// <summary>Distribution of torso rotation over the spine.</summary>
        public Vector3 Shares;
        public bool HasLine;
        public TransformStreamHandle Line;
        public Vector3 Axis;
    }

    /// <summary>Combines the pose search and a layered clip. All changes to the spine are made here.</summary>
    [BurstCompile]
    unsafe struct BodyJob : IAnimationJob
    {
        /// <summary>Accessed by reference: a handle caches its binding on first use, which would be lost in a copy.</summary>
        public NativeArray<BodyJoint> Joints;
        public NativeArray<BodyMemory> Memory;
        /// <summary>Weight of the clip on each joint, and the weight after the release.</summary>
        public NativeArray<Vector2> Weights;
        /// <summary>Rotation of each joint in the first frame of the first base pose.</summary>
        [ReadOnly] public NativeArray<Quaternion> Starts;
        public NativeArray<BodyBlend> Blend;
        public NativeArray<BodyInput> Input;
        /// <summary>Joints of the hands.</summary>
        public int LeftHand, RightHand;
        public ArmHandles Left, Right;
        public SpineHandles Spine;
        public TransformStreamHandle Pelvis;
        public PoseAccess Pose;
        /// <summary>Vertical offset of the pelvis toward the height of an action, in metres.</summary>
        public NativeArray<float> PelvisOffset;

        /// <summary>Rotation from the chest bone to an upright, forward-facing chest.</summary>
        public Quaternion Straight;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            // The output stream is initialized with the last input, which therefore has to be the pose search.
            if (Now.Who != ChestOwner.Search) Lay(stream, stream.GetInputStream(0));
            else
            {
                MovePelvis(stream, 0f);
                Carry(stream, true);
                if (Pose.HasTorsoOffset) Spine.Rotate(stream, Pose.TorsoOffset);
            }
            Carry(stream, false);
            if (!Fresh) return;
            BodyBlend blend = Blend[0];
            blend.CutLegs = blend.CutAbove = false;
            blend.FreeNoted = Now.Who != ChestOwner.Search;
            Blend[0] = blend;
        }

        ref BodyInput Now => ref UnsafeUtility.ArrayElementAsRef<BodyInput>(Input.GetUnsafePtr(), 0);
        ref BodyJoint Joint(int i) => ref UnsafeUtility.ArrayElementAsRef<BodyJoint>(Joints.GetUnsafePtr(), i);

        bool Fresh => Blend[0].Remembered != Blend[0].Step;

        void Lay(AnimationStream stream, AnimationStream clip)
        {
            if (!clip.isValid) return;
            int chest = Spine.Count - 1;
            Quaternion ofRun = Spine[chest].GetRotation(stream), ofClip = Spine[chest].GetRotation(clip);
            Quaternion look = Spine.HasHead ? Spine.Head.GetRotation(stream) : Quaternion.identity;
            for (int i = 0; i < Joints.Length && (Now.Legs || Now.Lower); i++)
            {
                ref BodyJoint joint = ref Joint(i);
                if (joint.Part is BodyPart.Free or BodyPart.Head || joint.Part == BodyPart.Spine && !Now.Legs) continue;
                float weight = Now.Legs ? 1f : WeightOf(i);
                if (weight <= 0f) continue;
                joint.Bone.SetLocalRotation(stream, Mix(joint.Bone.GetLocalRotation(stream), joint.Bone.GetLocalRotation(clip), weight));
                if (joint.Moves) joint.Bone.SetLocalPosition(stream, Vector3.Lerp(joint.Bone.GetLocalPosition(stream), joint.Bone.GetLocalPosition(clip), weight));
            }
            LayFree(stream, clip);

            MovePelvis(stream, Now.Who == ChestOwner.Raised && Now.Acts && Now.PelvisHeight > 0f ? (Pelvis.GetPosition(clip).y - Pelvis.GetPosition(stream).y) * Now.PelvisHeight : 0f);
            // The torso compensates for the rendered pelvis, so the lower body is blended first.
            Carry(stream, true);

            // Periodic chest rotation: yaw to the right, backward pitch, roll with the right shoulder up.
            Vector3 swing = Pose.ChestSwing;
            Quaternion wanted = ofRun, ran = ofRun, exact = ofRun;
            float runs = Now.Who == ChestOwner.Run ? 1f : Now.Who == ChestOwner.Raised ? Now.Release : 0f;
            if (runs > 0f)
            {
                float less = 1f - Now.Swing;
                Quaternion stands = ofRun * Straight;
                ran = Quaternion.AngleAxis(-swing.x * less, Vector3.up) * Quaternion.AngleAxis(swing.y * less, stands * Vector3.right)
                    * Quaternion.AngleAxis(-swing.z * less, stands * Vector3.forward) * ofRun;
            }
            Quaternion looks = Spine.HasHead ? Spine.Head.GetRotation(clip) : Quaternion.identity, looked = look;
            if (Now.Who == ChestOwner.Raised)
            {
                Quaternion turn = OntoAim(clip);
                // Rotation about the aim direction does not affect the alignment.
                Quaternion sway = Now.Legs ? Quaternion.identity : Now.Acts ? Added(ofRun, swing) : Quaternion.AngleAxis(swing.z * Now.Swing, Now.Aim * Vector3.forward);
                wanted = Mix(ofRun, sway * turn * ofClip, Now.Chest);
                exact = Mix(ofRun, turn * ofClip, Now.Chest);
                look = Mix(looked, turn * looks, Now.Head);
            }
            if (Now.Who != ChestOwner.Raised || Now.Release > 0f)
            {
                bool raised = Now.Who == ChestOwner.Raised;
                Quaternion turn = Now.Rendered * Quaternion.AngleAxis(swing.x * Now.Swing, Vector3.up) * Quaternion.AngleAxis(-swing.y * Now.Swing, Vector3.right)
                    * Quaternion.AngleAxis(swing.z * Now.Swing, Vector3.forward) * Quaternion.Inverse(Now.Facing);
                Quaternion held = Mix(ran, turn * ofClip, raised ? Now.AfterChest : Now.Chest), ahead = Mix(looked, turn * looks, raised ? Now.AfterHead : Now.Head);
                wanted = raised ? Mix(wanted, held, Now.Release) : held;
                look = raised ? Mix(look, ahead, Now.Release) : ahead;
            }

            if (Pose.HasTorsoOffset) wanted = Pose.TorsoOffset * wanted;

            bool keeps = Now.Acts && Now.Keep > 0f && !Now.Legs;
            if (!keeps) Spine.Bend(stream, wanted, Now.Shares);
            else
            {
                // Reference for the hands: the clip with its own pelvis, only aligned with the aim direction.
                Spine.Bend(stream, exact, Now.Shares);
                Vector3 off = Spine.ChestAt(clip, exact, Now.Shares) - Spine[chest].GetPosition(stream);
                Vector3 left = Left.Hand.GetPosition(stream) + off, right = Right.Hand.GetPosition(stream) + off;
                Quaternion leftTurned = Left.Hand.GetRotation(stream), rightTurned = Right.Hand.GetRotation(stream);
                Spine.Bend(stream, wanted, Now.Shares);
                Left.Reach(stream, left, leftTurned, Now.Keep * WeightOf(LeftHand));
                Right.Reach(stream, right, rightTurned, Now.Keep * WeightOf(RightHand));
            }
            if (runs > 0f) Lift(stream, RestPose.Angles(Quaternion.Inverse(Now.Facing) * ofClip * Straight).y, swing.y * Now.Swing, runs);
            if (Spine.HasHead) Spine.Head.SetRotation(stream, look);
        }

        /// <summary>Moves the pelvis of the locomotion vertically. The offset is filtered, so that it is continuous when an action starts and ends.</summary>
        void MovePelvis(AnimationStream stream, float target)
        {
            const float HalfLife = 0.06f, Limit = 0.12f;
            float offset = PelvisOffset[0];
            if (Now.Legs) offset = 0f;
            else if (Fresh)
            {
                float limit = Limit * Pose.Size;
                target = Mathf.Clamp(target, -limit, limit);
                offset = target + (offset - target) * Mathf.Exp(-0.6931472f * Blend[0].DeltaTime / HalfLife);
            }
            PelvisOffset[0] = offset;
            if (Mathf.Abs(offset) > 1e-4f) Pelvis.SetPosition(stream, Pelvis.GetPosition(stream) + Vector3.up * offset);
        }

        /// <summary>Lean and periodic rotation of the locomotion that are added to an action.</summary>
        Quaternion Added(Quaternion ofRun, Vector3 swing)
        {
            float lean = RestPose.Angles(ofRun * Straight).y;
            return Now.Rendered * Quaternion.AngleAxis(swing.x * Now.AddedRotation, Vector3.up) * Quaternion.AngleAxis(-lean * Now.AddedLean, Vector3.right)
                * Quaternion.AngleAxis(swing.z * Now.AddedRotation, Vector3.forward) * Quaternion.Inverse(Now.Rendered);
        }

        static Quaternion Mix(Quaternion from, Quaternion to, float share) => share <= 0f ? from : share >= 1f ? to : Quaternion.Slerp(from, to, share);

        /// <summary>Weight of the clip on a joint.</summary>
        float WeightOf(int i)
        {
            Vector2 weight = Weights[i];
            if (Joint(i).Late) weight.x *= Now.ArmShare;
            return Now.Release > 0f ? Mathf.Lerp(weight.x, weight.y, Now.Release) : weight.x;
        }

        /// <summary>Applies the clip to all bones that are not blended with the torso or the legs. Each bone is read and written once.</summary>
        void LayFree(AnimationStream stream, AnimationStream clip)
        {
            BodyBlend blend = Blend[0];
            bool fresh = Fresh, note = fresh && blend.DeltaTime > 0f, known = blend.Known > 0;
            float share = blend.ShareOf(1);
            float left = LeftHand >= 0 && WeightOf(LeftHand) > 0f ? Now.HandKeep : 0f, right = RightHand >= 0 && WeightOf(RightHand) > 0f ? Now.HandKeep : 0f;
            for (int i = 0; i < Joints.Length; i++)
            {
                ref BodyJoint joint = ref Joint(i);
                if (joint.Part != BodyPart.Free) continue;
                float hold = WeightOf(i);
                float keep = joint.Holds is HandHold.LeftHand or HandHold.LeftForearm ? left : joint.Holds is HandHold.RightHand or HandHold.RightForearm ? right : 0f;
                if (joint.Holds is HandHold.LeftHand or HandHold.RightHand && hold > 0f) hold = Mathf.Lerp(hold, 1f, keep);
                Quaternion turned = hold > 0f ? joint.Bone.GetLocalRotation(clip) : joint.Bone.GetLocalRotation(stream);
                if (keep > 0f && hold > 0f) turned = Kept(stream, clip, ref joint, i, turned, hold, keep);
                else if (hold > 0f && hold < 1f) turned = Quaternion.Slerp(joint.Bone.GetLocalRotation(stream), turned, hold);
                Vector3 at = default;
                if (joint.Moves) at = hold >= 1f ? joint.Bone.GetLocalPosition(clip) : Vector3.Lerp(joint.Bone.GetLocalPosition(stream), joint.Bone.GetLocalPosition(clip), hold);
                if (!joint.Late)
                {
                    BodyMemory memory = Memory[i];
                    if (share < 1f)
                    {
                        if (fresh) memory.Go(blend.CutAbove, blend);
                        turned = Quaternion.Slerp(memory.Carried, turned, share);
                        at = Vector3.Lerp(memory.CarriedAt, at, share);
                    }
                    if (note)
                    {
                        memory.Note(turned, known, blend.DeltaTime);
                        if (joint.Moves) memory.Note(at, known, blend.DeltaTime);
                    }
                    if (fresh) Memory[i] = memory;
                }
                joint.Bone.SetLocalRotation(stream, turned);
                if (joint.Moves) joint.Bone.SetLocalPosition(stream, at);
                if (joint.Scales && hold > 0f) joint.Bone.SetLocalScale(stream, Vector3.Lerp(joint.Bone.GetLocalScale(stream), joint.Bone.GetLocalScale(clip), hold));
            }
        }

        /// <summary>Rotation of a joint of the lower arm or the hand that keeps its angle from the clip. The elbow and everything above it follow the weights of the
        /// mask, so that the arm still swings.</summary>
        Quaternion Kept(AnimationStream stream, AnimationStream clip, ref BodyJoint joint, int i, Quaternion turned, float hold, float keep)
        {
            if (Now.HandMotion < 1f) turned = Quaternion.Slerp(turned, Quaternion.Slerp(Starts[i], turned, Now.HandMotion), keep);
            Quaternion mixed = hold < 1f ? Quaternion.Slerp(joint.Bone.GetLocalRotation(stream), turned, hold) : turned;
            if (joint.Holds is HandHold.LeftHand or HandHold.RightHand) return mixed;
            // Only the twist about the axis of the lower arm decides how the hand is turned.
            Quaternion twist = Twist(mixed, joint.Along);
            return mixed * Quaternion.Inverse(twist) * Quaternion.Slerp(twist, Twist(turned, joint.Along), keep);
        }

        /// <summary>The part of a rotation about an axis.</summary>
        static Quaternion Twist(Quaternion of, Vector3 axis)
        {
            float along = of.x * axis.x + of.y * axis.y + of.z * axis.z, size = Mathf.Sqrt(along * along + of.w * of.w);
            return size < 1e-5f ? Quaternion.identity : new Quaternion(axis.x * along / size, axis.y * along / size, axis.z * along / size, of.w / size);
        }

        /// <summary>Rotation that aligns the aim axis of the clip with the aim direction.</summary>
        Quaternion OntoAim(AnimationStream clip)
        {
            Vector3 ahead = Now.Facing * Vector3.forward, line = ahead;
            if (Now.HasLine)
            {
                Vector3 points = Now.Line.GetRotation(clip) * Now.Axis;
                // During the transition into the pose the aim axis is not meaningful yet.
                float near = Mathf.InverseLerp(40f, 15f, Vector3.Angle(ahead, points));
                line = Vector3.Slerp(ahead, points, near * near * (3f - 2f * near));
            }
            return Now.Aim * Quaternion.Inverse(Quaternion.LookRotation(line));
        }

        /// <summary>Compensates for the difference in lean between locomotion and base pose by rotating both arms about the shoulder axis, so that held objects keep
        /// their height and both hands keep their grip.</summary>
        void Lift(AnimationStream stream, float hold, float step, float share)
        {
            Quaternion stands = Spine[Spine.Count - 1].GetRotation(stream) * Straight;
            // The arms follow an additional rotation of the torso.
            float lean = RestPose.Angles(Pose.HasTorsoOffset ? Quaternion.Inverse(Pose.TorsoOffset) * stands : stands).y - step;
            Quaternion lift = Quaternion.AngleAxis((lean - hold) * share, stands * Vector3.right);
            for (int i = 0; i < Joints.Length; i++)
                if (Joint(i).Lifts) Joint(i).Bone.SetRotation(stream, Quaternion.Slerp(Quaternion.identity, lift, WeightOf(i)) * Joint(i).Bone.GetRotation(stream));
        }

        /// <summary>Blends the extrapolated pose of the previous source with the current pose.</summary>
        void Carry(AnimationStream stream, bool legs)
        {
            BodyBlend blend = Blend[0];
            bool fresh = Fresh;
            float share = blend.ShareOf(legs ? 0 : 1);
            if (share >= 1f) return;
            for (int i = 0; i < Joints.Length; i++)
            {
                ref BodyJoint joint = ref Joint(i);
                if (joint.Part == BodyPart.Legs != legs || joint.Part == BodyPart.Free && !joint.Late && Now.Who != ChestOwner.Search) continue;
                BodyMemory memory = Memory[i];
                if (fresh)
                {
                    memory.Go(legs ? blend.CutLegs : blend.CutAbove, blend);
                    Memory[i] = memory;
                }
                joint.Bone.SetLocalRotation(stream, Quaternion.Slerp(memory.Carried, joint.Bone.GetLocalRotation(stream), share));
                if (joint.Moves) joint.Bone.SetLocalPosition(stream, Vector3.Lerp(memory.CarriedAt, joint.Bone.GetLocalPosition(stream), share));
            }
        }

        public static Quaternion Turned(Vector3 radians)
        {
            float angle = radians.magnitude;
            return angle > 1e-6f ? Quaternion.AngleAxis(angle * Mathf.Rad2Deg, radians / angle) : Quaternion.identity;
        }
    }

    /// <summary>Records the final pose for the next transition.</summary>
    [BurstCompile]
    unsafe struct RememberJob : IAnimationJob
    {
        public NativeArray<BodyJoint> Joints;
        public NativeArray<BodyMemory> Memory;
        public NativeArray<BodyBlend> Blend;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            BodyBlend blend = Blend[0];
            if (blend.Remembered == blend.Step || blend.DeltaTime <= 0f) return;
            for (int i = 0; i < Joints.Length; i++)
            {
                ref BodyJoint joint = ref UnsafeUtility.ArrayElementAsRef<BodyJoint>(Joints.GetUnsafePtr(), i);
                if (blend.FreeNoted && joint.Part == BodyPart.Free && !joint.Late) continue;
                BodyMemory memory = Memory[i];
                memory.Note(joint.Bone.GetLocalRotation(stream), blend.Known > 0, blend.DeltaTime);
                if (joint.Moves) memory.Note(joint.Bone.GetLocalPosition(stream), blend.Known > 0, blend.DeltaTime);
                Memory[i] = memory;
            }
            blend.Known = 1;
            blend.Remembered = blend.Step;
            Blend[0] = blend;
        }
    }
}
