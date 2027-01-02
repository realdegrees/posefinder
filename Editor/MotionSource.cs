#nullable enable
using System;
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Settings for baking a <see cref="MotionDatabase"/>: source clips, tag rules and the channels of the pose search schema with their weights.</summary>
    [CreateAssetMenu(menuName = "Posefinder/Motion Source", fileName = "MotionSource")]
    public sealed class MotionSource : ScriptableObject
    {
        [Serializable]
        public sealed class TagRule
        {
            [Tooltip("The rule applies to clips whose asset path contains one of these comma-separated terms. If empty, it applies to all clips.")]
            public string include = "";
            [Tooltip("The rule does not apply to clips whose asset path contains one of these comma-separated terms.")]
            public string exclude = "";
            [Tooltip("Comma-separated tags assigned to the clip.")]
            public string tags = "";
        }

        [Serializable]
        public sealed class ClipPreference
        {
            [Tooltip("The preference applies to clips whose asset path contains one of these comma-separated terms.")]
            public string include = "";
            [Tooltip("Cost by which these clips may be worse than other clips and are still selected. Compare it with the costs in the panel of the debug view.")]
            [Min(0f)] public float cost = 0.2f;
        }

        [Serializable]
        public sealed class BoneWeight
        {
            public HumanBodyBones bone = HumanBodyBones.LeftFoot;
            [Tooltip("Weight of the position relative to the root.")]
            [Min(0f)] public float position = 1f;
            [Tooltip("Weight of the velocity.")]
            [Min(0f)] public float velocity = 1f;
        }

        [Serializable]
        public sealed class TrajectorySample
        {
            [Tooltip("Time of the sample in seconds relative to the current frame. Negative values are in the past.")]
            public float time = 0.2f;
            [Tooltip("Weight of the position.")]
            [Min(0f)] public float position = 1f;
            [Tooltip("Weight of the facing direction.")]
            [Min(0f)] public float facing = 1f;
        }

        [Tooltip("Humanoid model the clips were authored on. The clips are sampled on it during the bake.")]
        public GameObject? model;
        [Tooltip("Folders that contain the source clips.")]
        public List<DefaultAsset> folders = new List<DefaultAsset>();
        [Tooltip("Name of the root motion bone in clips that are not imported as Humanoid.")]
        public string rootBone = "root";
        [Tooltip("Clips whose asset path contains one of these comma-separated terms are not baked.")]
        public string exclude = "";
        [Tooltip("Clips whose name contains one of these comma-separated terms are treated as loops.")]
        public string loops = "Loop";
        public List<TagRule> tags = new List<TagRule>();
        [Tooltip("Clips that are selected before others that fit about as well. The highest matching entry applies.")]
        public List<ClipPreference> preferences = new List<ClipPreference>();
        [Tooltip("Sample rate of the baked poses in frames per second.")]
        [Range(15f, 60f)] public float frameRate = 30f;
        [Tooltip("Time in seconds at the end of non-looping clips that is excluded from the search.")]
        [Min(0f)] public float tail = 0.2f;

        [Header("Schema")]
        [Tooltip("Trajectory samples compared by the pose search.")]
        public List<TrajectorySample> trajectory = new List<TrajectorySample>
        {
            new TrajectorySample { time = -0.4f, position = 0.5f, facing = 0f }, new TrajectorySample { time = -0.2f, position = 0.5f, facing = 0f },
            new TrajectorySample { time = 0.2f }, new TrajectorySample { time = 0.4f }, new TrajectorySample { time = 0.7f }, new TrajectorySample { time = 1f },
        };
        [Tooltip("Bones compared by the pose search.")]
        public List<BoneWeight> bones = new List<BoneWeight>
        {
            new BoneWeight { bone = HumanBodyBones.LeftFoot }, new BoneWeight { bone = HumanBodyBones.RightFoot },
            new BoneWeight { bone = HumanBodyBones.Hips },
        };
        [Tooltip("Weight of the root velocity.")]
        [Min(0f)] public float rootVelocity = 1f;

        [Header("Output")]
        [Tooltip("Baked database. Created next to this asset by the first bake.")]
        public MotionDatabase? database;

        /// <summary>Hash of all settings that influence the bake.</summary>
        public string Settings()
        {
            string text = FormattableString.Invariant($"{exclude}|{loops}|{frameRate}|{tail}|{rootVelocity}|{rootBone}");
            foreach (TagRule each in tags) text += $"|{each.include};{each.exclude};{each.tags}";
            foreach (ClipPreference each in preferences) text += FormattableString.Invariant($"|{each.include}+{each.cost}");
            foreach (TrajectorySample each in trajectory) text += FormattableString.Invariant($"|{each.time};{each.position};{each.facing}");
            foreach (BoneWeight each in bones) text += FormattableString.Invariant($"|{each.bone};{each.position};{each.velocity}");
            return Hash128.Compute(text).ToString();
        }

        public static string[] Split(string list)
        {
            string[] parts = list.Split(',');
            var words = new List<string>();
            foreach (string part in parts)
                if (part.Trim().Length > 0) words.Add(part.Trim());
            return words.ToArray();
        }

        public static bool ContainsAny(string text, string list)
        {
            foreach (string word in Split(list))
                if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Preference of a clip by its asset path.</summary>
        public float PreferenceOf(string path)
        {
            float most = 0f;
            foreach (ClipPreference each in preferences) if (ContainsAny(path, each.include)) most = Mathf.Max(most, each.cost);
            return most;
        }

        public Schema BuildSchema()
        {
            var names = new string[bones.Count];
            var channels = new List<Channel>();
            foreach (TrajectorySample at in trajectory)
                if (at.position > 0f) channels.Add(Channel.TrajectoryPosition(at.time, at.position));
            foreach (TrajectorySample at in trajectory)
                if (at.facing > 0f) channels.Add(Channel.TrajectoryFacing(at.time, at.facing));
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = bones[i].bone.ToString();
                if (bones[i].position > 0f) channels.Add(Channel.BonePosition(i, bones[i].position));
                if (bones[i].velocity > 0f) channels.Add(Channel.BoneVelocity(i, bones[i].velocity));
            }
            if (rootVelocity > 0f) channels.Add(Channel.RootVelocity(rootVelocity));
            return new Schema(names, channels);
        }
    }
}
