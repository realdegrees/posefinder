#nullable enable
using System;
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Posefinder.Editor
{
    /// <summary>Samples clips on a hidden instance of the model. Clips that are not imported as Humanoid are sampled on the skeleton of their file, and the pose is
    /// transferred to the model by bone name.</summary>
    public sealed class PoseReader : IDisposable
    {
        public sealed class Result
        {
            public float FrameRate;
            public RootPose[] Root = Array.Empty<RootPose>();
            /// <summary>Positions of all Humanoid bones per frame in clip space. Missing bones are zero.</summary>
            public System.Numerics.Vector3[] Bones = Array.Empty<System.Numerics.Vector3>();
            public System.Numerics.Vector3[] LeftBall = Array.Empty<System.Numerics.Vector3>();
            public System.Numerics.Vector3[] RightBall = Array.Empty<System.Numerics.Vector3>();
            /// <summary>Orientation of the chest relative to the root in degrees: yaw to the right, backward pitch, roll with the right shoulder up.</summary>
            public System.Numerics.Vector3[] Chest = Array.Empty<System.Numerics.Vector3>();
            /// <summary>Values in the order of <see cref="PoseLayout"/>. Values that depend on the complete clip are added by the baker.</summary>
            public float[] Poses = Array.Empty<float>();
        }

        readonly GameObject _stage, _body;
        readonly Animator _animator;
        readonly HumanPoseHandler _handler;
        readonly Transform?[] _bones = new Transform?[(int)HumanBodyBones.LastBone];
        readonly Transform _left, _right, _leftBall, _rightBall;
        readonly Transform? _root;
        readonly Quaternion _rootAtRest = Quaternion.identity;
        readonly float _humanScale;
        readonly Transform[] _all;
        readonly Transform _chest, _pelvis;
        readonly Quaternion _chestStraight, _pelvisStraight;
        HumanPose _pose;

        public PoseReader(GameObject model, Avatar avatar, MotionSource source)
        {
            // The pose handler works relative to the instance, which is placed at the origin.
            _stage = new GameObject("Motion bake") { hideFlags = HideFlags.HideAndDontSave };
            _body = Object.Instantiate(model, _stage.transform);
            _body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            _animator = _body.GetComponent<Animator>();
            _animator.avatar = avatar;
            _animator.applyRootMotion = true;
            _humanScale = _animator.humanScale;
            _left = Bone(HumanBodyBones.LeftFoot);
            _right = Bone(HumanBodyBones.RightFoot);
            Transform? leftToes = _animator.GetBoneTransform(HumanBodyBones.LeftToes), rightToes = _animator.GetBoneTransform(HumanBodyBones.RightToes);
            _leftBall = leftToes != null ? leftToes : _left;
            _rightBall = rightToes != null ? rightToes : _right;
            _all = _body.GetComponentsInChildren<Transform>();
            _chest = BodyJoint.Chest(_animator);
            _pelvis = Bone(HumanBodyBones.Hips);
            _chestStraight = Quaternion.Inverse(RestPose.Of(_animator, _chest));
            _pelvisStraight = Quaternion.Inverse(RestPose.Of(_animator, _pelvis));
            for (int i = 0; i < _bones.Length; i++) _bones[i] = _animator.GetBoneTransform((HumanBodyBones)i);
            foreach (MotionSource.BoneWeight each in source.bones) Bone(each.bone);
            if (source.rootBone.Length > 0)
                foreach (Transform each in _all)
                    if (each.name == source.rootBone) _root = each;
            if (_root != null) _rootAtRest = _root.rotation;
            _handler = new HumanPoseHandler(avatar, _body.transform);
        }

        Transform Bone(HumanBodyBones bone)
        {
            Transform? found = _animator.GetBoneTransform(bone);
            return found != null ? found : throw new InvalidOperationException($"The model has no {bone}.");
        }

        /// <param name="file">Model file of the clip. Required for clips that are not Humanoid.</param>
        public Result Read(AnimationClip clip, GameObject? file, float frameRate)
        {
            bool human = clip.humanMotion;
            if (!human && file == null) throw new InvalidOperationException($"{clip.name} is neither Humanoid nor in a model file.");
            GameObject? actor = human ? null : Object.Instantiate(file!, _stage.transform);
            try
            {
                return Play(clip, actor, frameRate);
            }
            finally
            {
                if (actor != null) Object.DestroyImmediate(actor);
            }
        }

        Result Play(AnimationClip clip, GameObject? actor, float frameRate)
        {
            bool human = actor == null;
            var pairs = new List<(Transform from, Transform to)>();
            if (actor != null)
            {
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var byName = new Dictionary<string, Transform>();
                foreach (Transform each in actor.GetComponentsInChildren<Transform>()) byName[each.name] = each;
                // Parents precede their children in the hierarchy.
                foreach (Transform to in _all)
                    if (to != _body.transform && byName.TryGetValue(to.name, out Transform? from)) pairs.Add((from, to));
                if (pairs.Count == 0) throw new InvalidOperationException($"{clip.name} moves no bone the model has.");
            }
            int frames = Mathf.Max(2, Mathf.RoundToInt(clip.length * frameRate) + 1);
            int joints = HumanTrait.MuscleCount, width = PoseLayout.Joints + joints;
            var result = new Result
            {
                FrameRate = (frames - 1) / clip.length, Root = new RootPose[frames],
                Bones = new System.Numerics.Vector3[frames * _bones.Length], LeftBall = new System.Numerics.Vector3[frames],
                RightBall = new System.Numerics.Vector3[frames], Chest = new System.Numerics.Vector3[frames], Poses = new float[frames * width],
            };
            for (int f = 0; f < frames; f++)
            {
                _body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                float time = f == frames - 1 ? clip.length : f / result.FrameRate;
                clip.SampleAnimation(human ? _body : actor!, time);
                foreach ((Transform from, Transform to) in pairs) to.SetPositionAndRotation(from.position, from.rotation);
                RootPose root = human || _root == null ? _body.transform.ToRootPose() : Root(_root);
                result.Root[f] = root;
                for (int b = 0; b < _bones.Length; b++) if (_bones[b] is { } bone) result.Bones[f * _bones.Length + b] = bone.position.ToNumerics();
                result.LeftBall[f] = _leftBall.position.ToNumerics();
                result.RightBall[f] = _rightBall.position.ToNumerics();

                // The pose is read with the root at the origin, and thereby relative to the root.
                Quaternion back = Quaternion.Inverse(root.Rotation());
                Transform body = _body.transform;
                body.SetPositionAndRotation(back * (body.position - root.Position.ToUnity()), back * body.rotation);
                result.Chest[f] = RestPose.Angles(_chest.rotation * _chestStraight).ToNumerics();
                _handler.GetHumanPose(ref _pose);
                int at = f * width;
                Write(result.Poses, at + PoseLayout.BodyPosition, _pose.bodyPosition);
                result.Poses[at + PoseLayout.BodyRotation] = _pose.bodyRotation.x;
                result.Poses[at + PoseLayout.BodyRotation + 1] = _pose.bodyRotation.y;
                result.Poses[at + PoseLayout.BodyRotation + 2] = _pose.bodyRotation.z;
                result.Poses[at + PoseLayout.BodyRotation + 3] = _pose.bodyRotation.w;
                Write(result.Poses, at + PoseLayout.Feet, _left.position / _humanScale);
                Write(result.Poses, at + PoseLayout.Feet + 3, _right.position / _humanScale);
                Write(result.Poses, at + PoseLayout.Balls, _leftBall.position / _humanScale);
                Write(result.Poses, at + PoseLayout.Balls + 3, _rightBall.position / _humanScale);
                result.Poses[at + PoseLayout.PelvisTurn] = RestPose.Angles(_pelvis.rotation * _pelvisStraight).x;
                for (int m = 0; m < joints; m++) result.Poses[at + PoseLayout.Joints + m] = _pose.muscles[m];
            }
            return result;
        }

        RootPose Root(Transform root)
        {
            Vector3 forward = root.rotation * Quaternion.Inverse(_rootAtRest) * Vector3.forward;
            return new RootPose(root.position.ToNumerics(), Mathf.Atan2(forward.x, forward.z));
        }

        static void Write(float[] to, int at, Vector3 value)
        {
            to[at] = value.x;
            to[at + 1] = value.y;
            to[at + 2] = value.z;
        }

        public void Dispose()
        {
            _handler.Dispose();
            Object.DestroyImmediate(_stage);
        }
    }
}
