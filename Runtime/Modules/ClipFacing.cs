#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Yaw of the pelvis and the chest over the duration of a layered clip. Sampled once per clip and avatar, when the clip is preloaded or played for the
    /// first time.</summary>
    sealed class ClipFacing
    {
        const float Rate = 30f;

        static readonly Dictionary<(Avatar, AnimationClip), ClipFacing> Read = new();

        readonly float[] _hips, _chest;

        ClipFacing(float[] hips, float[] chest, IReadOnlyDictionary<string, Quaternion> start) => (_hips, _chest, Start) = (hips, chest, start);

        /// <summary>Local rotations of all transforms in the first frame, by their path below the Animator.</summary>
        public IReadOnlyDictionary<string, Quaternion> Start { get; }

        public static string PathOf(Transform at, Transform root)
        {
            string path = at.name;
            for (Transform above = at.parent; above != null && above != root; above = above.parent) path = above.name + "/" + path;
            return path;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Forget() => Read.Clear();

        /// <summary>Filtered yaw of the pelvis relative to the character at a time of the clip, in radians.</summary>
        public float Hips(float time) => At(_hips, time);

        /// <summary>Yaw of the chest relative to the character at a time of the clip, in radians.</summary>
        public float Chest(float time) => At(_chest, time);

        static float At(float[] curve, float time)
        {
            float at = Mathf.Clamp(time * Rate, 0f, curve.Length - 1);
            int frame = Mathf.Min((int)at, curve.Length - 1);
            return Mathf.LerpAngle(curve[frame] * Mathf.Rad2Deg, curve[Mathf.Min(frame + 1, curve.Length - 1)] * Mathf.Rad2Deg, at - frame) * Mathf.Deg2Rad;
        }

        public static ClipFacing Of(Animator animator, AnimationClip clip)
        {
            if (Read.TryGetValue((animator.avatar, clip), out ClipFacing known)) return known;
            return Read[(animator.avatar, clip)] = From(animator, clip);
        }

        /// <summary>Samples the clip on a skeleton without meshes.</summary>
        static ClipFacing From(Animator animator, AnimationClip clip)
        {
            var bones = new Dictionary<Transform, Transform>();
            Transform body = Bare(animator.transform, null, bones);
            body.gameObject.hideFlags = HideFlags.HideAndDontSave;
            body.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            PlayableGraph graph = default;
            try
            {
                var plays = body.gameObject.AddComponent<Animator>();
                plays.avatar = animator.avatar;
                plays.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                graph = PlayableGraph.Create("Clip stance");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetApplyFootIK(false);
                AnimationPlayableOutput.Create(graph, "Bones", plays).SetSourcePlayable(playable);

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips), chest = BodyJoint.Chest(animator);
                Quaternion hipsStraight = Quaternion.Inverse(RestPose.Of(animator, hips)), chestStraight = Quaternion.Inverse(RestPose.Of(animator, chest));
                var turned = new float[Mathf.Max(1, Mathf.CeilToInt(clip.length * Rate) + 1)];
                var chestTurned = new float[turned.Length];
                var start = new Dictionary<string, Quaternion>();
                for (int f = 0; f < turned.Length; f++)
                {
                    playable.SetTime(Mathf.Min(f / Rate, clip.length));
                    graph.Evaluate();
                    Quaternion back = Quaternion.Inverse(body.rotation);
                    turned[f] = RestPose.Angles(back * bones[hips].rotation * hipsStraight).x * Mathf.Deg2Rad;
                    if (f == 0) foreach ((Transform from, Transform to) in bones) if (from != animator.transform) start[PathOf(from, animator.transform)] = to.localRotation;
                    chestTurned[f] = RestPose.Angles(back * bones[chest].rotation * chestStraight).x * Mathf.Deg2Rad;
                }
                return new ClipFacing(YawTrend.Of(turned, Rate), chestTurned, start);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                if (Application.isPlaying) Object.Destroy(body.gameObject);
                else Object.DestroyImmediate(body.gameObject);
            }
        }

        static Transform Bare(Transform of, Transform? under, Dictionary<Transform, Transform> made)
        {
            Transform bone = new GameObject(of.name).transform;
            bone.SetParent(under, false);
            bone.SetLocalPositionAndRotation(of.localPosition, of.localRotation);
            bone.localScale = of.localScale;
            made[of] = bone;
            foreach (Transform each in of) Bare(each, bone, made);
            return bone;
        }
    }
}
