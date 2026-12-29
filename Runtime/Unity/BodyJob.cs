#nullable enable
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;

namespace Posefinder.Unity
{
    enum BodyPart : byte { Legs, Spine, Neck, Head, Arms }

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

    /// <summary>A bone controlled by the pose search or the layer.</summary>
    struct BodyJoint
    {
        public TransformStreamHandle Bone;
        public BodyPart Part;
        /// <summary>Whether position and scale are animated, as for the hips and additional transforms.</summary>
        public bool Moves, Scales;
        /// <summary>Upper arm.</summary>
        public bool Lifts;
        /// <summary>Shoulder to hand. These bones are blended after the lean compensation and recorded from the final pose, since Unity redistributes the arm twist
        /// between them.</summary>
        public bool Late;
        /// <summary>Whether the bone belongs to the right arm.</summary>
        public bool Right;

        public static Transform Chest(Animator animator)
        {
            foreach (HumanBodyBones bone in new[] { HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine })
                if (animator.GetBoneTransform(bone) is { } found && found != null) return found;
            throw new System.InvalidOperationException($"{animator.name} has no spine bone.");
        }

        /// <summary>All controlled bones, parents before children.</summary>
        public static NativeArray<BodyJoint> Of(Animator animator, AvatarMask? mask)
        {
            var parts = new Dictionary<Transform, BodyPart>();
            bool Has(AvatarMaskBodyPart part) => mask == null || mask.GetHumanoidBodyPartActive(part);
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
            {
                Transform at = animator.GetBoneTransform(bone);
                if (at == null || bone is HumanBodyBones.LeftEye or HumanBodyBones.RightEye or HumanBodyBones.Jaw) continue;
                switch (bone)
                {
                    case HumanBodyBones.Hips or HumanBodyBones.LeftUpperLeg or HumanBodyBones.RightUpperLeg or HumanBodyBones.LeftLowerLeg or HumanBodyBones.RightLowerLeg
                        or HumanBodyBones.LeftFoot or HumanBodyBones.RightFoot or HumanBodyBones.LeftToes or HumanBodyBones.RightToes:
                        parts[at] = BodyPart.Legs;
                        break;
                    case HumanBodyBones.Spine or HumanBodyBones.Chest or HumanBodyBones.UpperChest:
                        parts[at] = BodyPart.Spine;
                        break;
                    case HumanBodyBones.Neck:
                        parts[at] = BodyPart.Neck;
                        break;
                    case HumanBodyBones.Head:
                        parts[at] = BodyPart.Head;
                        break;
                    case HumanBodyBones.LeftShoulder or HumanBodyBones.LeftUpperArm or HumanBodyBones.LeftLowerArm or HumanBodyBones.LeftHand:
                        if (Has(AvatarMaskBodyPart.LeftArm)) parts[at] = BodyPart.Arms;
                        break;
                    case HumanBodyBones.RightShoulder or HumanBodyBones.RightUpperArm or HumanBodyBones.RightLowerArm or HumanBodyBones.RightHand:
                        if (Has(AvatarMaskBodyPart.RightArm)) parts[at] = BodyPart.Arms;
                        break;
                    default:
                        if (Has(bone >= HumanBodyBones.RightThumbProximal ? AvatarMaskBodyPart.RightFingers : AvatarMaskBodyPart.LeftFingers)) parts[at] = BodyPart.Arms;
                        break;
                }
            }
            var human = new HashSet<Transform>(parts.Keys);
            for (int i = 0; mask != null && i < mask.transformCount; i++)
                if (mask.GetTransformActive(i) && animator.transform.Find(mask.GetTransformPath(i)) is { } extra && extra != animator.transform && !human.Contains(extra))
                    parts[extra] = BodyPart.Arms;
            var joints = new List<BodyJoint>();
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), right = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rightShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder) is { } shoulder && shoulder != null ? shoulder : right;
            Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand), rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            foreach (Transform at in animator.GetComponentsInChildren<Transform>())
                if (parts.TryGetValue(at, out BodyPart part))
                    joints.Add(new BodyJoint { Bone = animator.BindStreamTransform(at), Part = part, Moves = at == hips || !human.Contains(at), Scales = !human.Contains(at), Lifts = part == BodyPart.Arms && (at == left || at == right), Late = part == BodyPart.Arms && (leftHand.IsChildOf(at) || rightHand.IsChildOf(at)), Right = at.IsChildOf(rightShoulder) });
            return new NativeArray<BodyJoint>(joints.ToArray(), Allocator.Persistent);
        }
    }

    /// <summary>Two-bone inverse kinematics for an arm.</summary>
    struct BodyArm
    {
        /// <summary>Fraction of the arm length up to which the target is reached exactly.</summary>
        const float Stretch = 0.96f;

        public TransformStreamHandle Upper, Lower, Hand;

        public static BodyArm Of(Animator animator, bool left) => new BodyArm
        {
            Upper = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm)),
            Lower = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm)),
            Hand = animator.BindStreamTransform(animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand)),
        };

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
            Vector3 axis = Vector3.Cross(elbow - shoulder, hand - elbow);
            if (axis.sqrMagnitude > 1e-10f)
            {
                Quaternion bend = Quaternion.AngleAxis(Vector3.Angle(shoulder - elbow, hand - elbow) - inside, axis.normalized);
                Lower.SetRotation(stream, bend * Lower.GetRotation(stream));
                hand = elbow + bend * (hand - elbow);
            }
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
        /// <summary>Whether fingers and additional transforms were already recorded in this step.</summary>
        public bool ArmsNoted;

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
        /// <summary>Weights of the clip on arms and fingers, left and right.</summary>
        public Vector2 Arms, Hands;
        /// <summary>Weights of the clip on torso and head.</summary>
        public float Chest, Head;
        /// <summary>Progress of the release, and the torso and head weights of the base pose.</summary>
        public float Release, AfterChest, AfterHead;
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
        public NativeArray<BodyBlend> Blend;
        public NativeArray<BodyInput> Input;
        public BodyArm Left, Right;
        public SpineHandles Spine;
        public TransformStreamHandle Pelvis;
        [NativeDisableUnsafePtrRestriction] public DrawnState* State;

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
                if (HasTorso) Spine.Rotate(stream, State->Now.Torso);
            }
            Carry(stream, false);
            if (!Fresh) return;
            BodyBlend blend = Blend[0];
            blend.CutLegs = blend.CutAbove = false;
            blend.ArmsNoted = Now.Who != ChestOwner.Search;
            Blend[0] = blend;
        }

        ref BodyInput Now => ref UnsafeUtility.ArrayElementAsRef<BodyInput>(Input.GetUnsafePtr(), 0);
        ref BodyJoint Joint(int i) => ref UnsafeUtility.ArrayElementAsRef<BodyJoint>(Joints.GetUnsafePtr(), i);

        bool HasTorso => State != null && State->Now.HasTorso;

        bool Fresh => Blend[0].Remembered != Blend[0].Step;

        void Lay(AnimationStream stream, AnimationStream clip)
        {
            if (!clip.isValid) return;
            int chest = Spine.Count - 1;
            Quaternion ofRun = Spine[chest].GetRotation(stream), ofClip = Spine[chest].GetRotation(clip);
            Quaternion look = Spine.HasHead ? Spine.Head.GetRotation(stream) : Quaternion.identity;
            for (int i = 0; i < Joints.Length; i++)
            {
                ref BodyJoint joint = ref Joint(i);
                if (joint.Part == BodyPart.Arms || !Now.Legs || joint.Part == BodyPart.Head) continue;
                joint.Bone.SetLocalRotation(stream, joint.Bone.GetLocalRotation(clip));
                if (joint.Moves) joint.Bone.SetLocalPosition(stream, joint.Bone.GetLocalPosition(clip));
            }
            LayArms(stream, clip);

            MovePelvis(stream, Now.Who == ChestOwner.Raised && Now.Acts && Now.PelvisHeight > 0f ? (Pelvis.GetPosition(clip).y - Pelvis.GetPosition(stream).y) * Now.PelvisHeight : 0f);
            // The torso compensates for the rendered pelvis, so the lower body is blended first.
            Carry(stream, true);

            // Periodic chest rotation: yaw to the right, backward pitch, roll with the right shoulder up.
            Vector3 swing = State != null ? State->ChestSwing : Vector3.zero;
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

            if (HasTorso) wanted = State->Now.Torso * wanted;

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
                Left.Reach(stream, left, leftTurned, Now.Keep * Now.Arms.x);
                Right.Reach(stream, right, rightTurned, Now.Keep * Now.Arms.y);
            }
            if (runs > 0f) Lift(stream, RestPose.Angles(Quaternion.Inverse(Now.Facing) * ofClip * Straight).y, swing.y * Now.Swing, runs);
            if (Spine.HasHead) Spine.Head.SetRotation(stream, look);
        }

        /// <summary>Moves the pelvis of the locomotion vertically. The offset is filtered, so that it is continuous when an action starts and ends.</summary>
        void MovePelvis(AnimationStream stream, float target)
        {
            const float HalfLife = 0.06f, Limit = 0.12f;
            if (State == null) return;
            if (Now.Legs) State->PelvisOffset = 0f;
            else if (Fresh)
            {
                float limit = Limit * State->Now.Size;
                target = Mathf.Clamp(target, -limit, limit);
                State->PelvisOffset = target + (State->PelvisOffset - target) * Mathf.Exp(-0.6931472f * Blend[0].DeltaTime / HalfLife);
            }
            if (Mathf.Abs(State->PelvisOffset) > 1e-4f) Pelvis.SetPosition(stream, Pelvis.GetPosition(stream) + Vector3.up * State->PelvisOffset);
        }

        /// <summary>Lean and periodic rotation of the locomotion that are added to an action.</summary>
        Quaternion Added(Quaternion ofRun, Vector3 swing)
        {
            float lean = RestPose.Angles(ofRun * Straight).y;
            return Now.Rendered * Quaternion.AngleAxis(swing.x * Now.AddedRotation, Vector3.up) * Quaternion.AngleAxis(-lean * Now.AddedLean, Vector3.right)
                * Quaternion.AngleAxis(swing.z * Now.AddedRotation, Vector3.forward) * Quaternion.Inverse(Now.Rendered);
        }

        static Quaternion Mix(Quaternion from, Quaternion to, float share) => share <= 0f ? from : share >= 1f ? to : Quaternion.Slerp(from, to, share);

        /// <summary>Weight of the clip on a bone. Additional transforms always follow the clip.</summary>
        float HoldOf(in BodyJoint joint)
        {
            if (joint.Scales) return 1f;
            Vector2 of = joint.Late ? Now.Arms : Now.Hands;
            return joint.Right ? of.y : of.x;
        }

        /// <summary>Applies the clip to arms, fingers and additional transforms. Each bone is read and written once.</summary>
        void LayArms(AnimationStream stream, AnimationStream clip)
        {
            BodyBlend blend = Blend[0];
            bool fresh = Fresh, note = fresh && blend.DeltaTime > 0f, known = blend.Known > 0;
            float share = blend.ShareOf(1);
            for (int i = 0; i < Joints.Length; i++)
            {
                ref BodyJoint joint = ref Joint(i);
                if (joint.Part != BodyPart.Arms) continue;
                float hold = HoldOf(joint);
                Quaternion turned = hold > 0f ? joint.Bone.GetLocalRotation(clip) : joint.Bone.GetLocalRotation(stream);
                if (hold > 0f && hold < 1f) turned = Quaternion.Slerp(joint.Bone.GetLocalRotation(stream), turned, hold);
                Vector3 at = joint.Moves ? joint.Bone.GetLocalPosition(clip) : default;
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
                if (joint.Scales) joint.Bone.SetLocalScale(stream, joint.Bone.GetLocalScale(clip));
            }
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
            float lean = RestPose.Angles(HasTorso ? Quaternion.Inverse(State->Now.Torso) * stands : stands).y - step;
            Quaternion lift = Quaternion.AngleAxis((lean - hold) * share, stands * Vector3.right);
            for (int i = 0; i < Joints.Length; i++)
                if (Joint(i).Lifts) Joint(i).Bone.SetRotation(stream, Quaternion.Slerp(Quaternion.identity, lift, HoldOf(Joint(i))) * Joint(i).Bone.GetRotation(stream));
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
                if (joint.Part == BodyPart.Legs != legs || joint.Part == BodyPart.Arms && !joint.Late && Now.Who != ChestOwner.Search) continue;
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
                if (blend.ArmsNoted && joint.Part == BodyPart.Arms && !joint.Late) continue;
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
