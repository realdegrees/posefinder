#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Vec3 = System.Numerics.Vector3;

namespace Posefinder.Editor
{
    /// <summary>Detects the obstacle position and the contact times of traversal clips.</summary>
    public static class TraversalReader
    {
        /// <summary>Name of the bone that marks the front edge of the obstacle in clips of the Game Animation Sample.</summary>
        const string Edge = "attach";
        /// <summary>Maximum horizontal and vertical speed of a hand in contact, in metres per second.</summary>
        const float Still = 0.9f, StillUp = 1.35f;

        /// <summary>The source a database was baked from.</summary>
        public static MotionSource? SourceOf(MotionDatabase database)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:MotionSource"))
            {
                var source = AssetDatabase.LoadAssetAtPath<MotionSource>(AssetDatabase.GUIDToAssetPath(guid));
                if (source != null && source.database == database) return source;
            }
            return null;
        }

        /// <summary>Sets the obstacle position and the contact times of clips.</summary>
        /// <returns>Description of the clips that could not be measured. Empty if there are none.</returns>
        public static string Measure(MotionSource source, IReadOnlyList<TraversalClip> clips)
        {
            Animator? animator = source.model != null ? source.model.GetComponent<Animator>() : null;
            if (animator == null || animator.avatar == null) return $"{source.name} has no Humanoid model.";
            var missed = new List<string>();
            using var reader = new PoseReader(source.model!, animator.avatar, source);
            foreach (TraversalClip climb in clips)
                if (Open(source, climb.clip) is not var (clip, file)) missed.Add($"{climb.clip}: the source file is not in the project.");
                else if (!Measure(climb, reader.Read(clip, file, source.frameRate), WallIn(clip, file))) missed.Add($"{climb.clip}: no hand contact was detected. Enter the values manually.");
            return string.Join("\n", missed);
        }

        static (AnimationClip clip, GameObject? file)? Open(MotionSource source, string name)
        {
            foreach (string path in MotionBaker.Files(source).Keys)
            {
                string file = Path.GetFileNameWithoutExtension(path);
                if (file != name && !name.StartsWith(file + " ")) continue;
                foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__") && (file == name || name == $"{file} {clip.name}"))
                        return (clip, AssetDatabase.LoadMainAssetAtPath(path) as GameObject);
            }
            return null;
        }

        /// <summary>Position of the edge bone, if the clip has one.</summary>
        static Vec3? WallIn(AnimationClip clip, GameObject? file)
        {
            if (file == null || file.transform.FindDeep(Edge) == null) return null;
            GameObject stage = Object.Instantiate(file);
            stage.hideFlags = HideFlags.HideAndDontSave;
            stage.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            clip.SampleAnimation(stage, 0f);
            Vec3 at = stage.transform.FindDeep(Edge)!.position.ToNumerics();
            Object.DestroyImmediate(stage);
            return at;
        }

        static Transform? FindDeep(this Transform from, string name)
        {
            foreach (Transform each in from.GetComponentsInChildren<Transform>()) if (each.name == name) return each;
            return null;
        }

        static bool Measure(TraversalClip climb, PoseReader.Result read, Vec3? edge)
        {
            int frames = read.Root.Length, wide = read.Bones.Length / frames;
            RootPose from = read.Root[0];
            Vec3 Hand(int f, HumanBodyBones hand) => from.ToLocalPoint(read.Bones[f * wide + (int)hand]);
            Vec3 Ball(int f, bool left) => from.ToLocalPoint((left ? read.LeftBall : read.RightBall)[f]);
            var hands = new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand };
            bool Holds(int f, HumanBodyBones hand)
            {
                Vec3 moved = (Hand(f + 1, hand) - Hand(f, hand)) * read.FrameRate;
                return Mathf.Abs(moved.Z) < Still && Mathf.Abs(moved.Y) < StillUp;
            }

            Vec3 wall = default;
            if (edge is { } known) wall = from.ToLocalPoint(known);
            else
            {
                // A hand that is stationary while the root moves is assumed to be on the edge, slightly behind and above it.
                for (int f = 0; f + 1 < frames && wall == default; f++)
                    foreach (HumanBodyBones hand in hands)
                        if (Vec3.Distance(read.Root[f + 1].Position, read.Root[f].Position) * read.FrameRate > 0.4f && Hand(f, hand).Y > 0.25f && Holds(f, hand) && wall == default)
                            wall = Hand(f, hand) - new Vec3(0f, 0.03f, 0.05f);
                if (wall == default) return false;
            }

            bool Touches(int f, HumanBodyBones hand)
            {
                Vec3 off = Hand(f, hand) - wall;
                return off.Z is > -0.2f and < 0.45f && Mathf.Abs(off.Y) < 0.13f && Holds(f, hand);
            }
            bool Held(int f) => Touches(f, hands[0]) || Touches(f, hands[1]);
            float Past(int f) => from.ToLocalPoint(read.Root[f].Position).Z - wall.Z;
            int First(int start, int end, Func<int, bool> when)
            {
                for (int f = start; f < end; f++) if (when(f)) return f;
                return -1;
            }

            int holds = First(0, frames - 1, Held);
            // Without a hand contact, the time at which the root passes the edge is used.
            int lets = holds = holds < 0 ? Mathf.Max(0, First(0, frames, f => Past(f) >= 0f)) : holds;
            while (lets + 1 < frames - 1 && Held(lets + 1)) lets++;
            int leaves = holds;
            while (leaves > 0 && Mathf.Min(Ball(leaves, true).Y, Ball(leaves, false).Y) > 0.05f) leaves--;
            int floor = First(lets, frames, f => Mathf.Min(Ball(f, true).Y, Ball(f, false).Y) < 0.06f && Past(f) > 0.2f);
            int top = First(lets, frames - 1, f => OnTop(f, true) || OnTop(f, false));
            bool OnTop(int f, bool left)
            {
                Vec3 off = Ball(f, left) - wall;
                return off.Z > 0f && Mathf.Abs(off.Y) < 0.09f && Mathf.Abs(Ball(f + 1, left).Z - Ball(f, left).Z) * read.FrameRate < Still;
            }
            int lands = floor >= 0 ? floor : top;
            float Time(int f) => f < 0 ? 0f : (float)Math.Round(f / read.FrameRate, 3);
            (climb.distance, climb.top) = ((float)Math.Round(wall.Z, 3), (float)Math.Round(wall.Y, 3));
            climb.hands = Hands.None;
            foreach (HumanBodyBones hand in hands)
            {
                int touches = 0;
                for (int f = holds; f <= lets && f + 1 < frames; f++) if (Touches(f, hand)) touches++;
                if (touches > 0) climb.hands |= hand == HumanBodyBones.LeftHand ? Hands.Left : Hands.Right;
            }
            (climb.takeoff, climb.contact, climb.release, climb.landing) = (Time(leaves), Time(holds), Time(lets), Time(lands));
            return true;
        }
    }
}
