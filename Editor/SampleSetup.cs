#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Posefinder.Editor
{
    /// <summary>Creates the assets required to bake the clips of Epic's sample: a Humanoid model on their skeleton and a Motion Source with tag rules for their naming
    /// convention.</summary>
    public static class SampleSetup
    {
        static readonly (HumanBodyBones human, string bone)[] Body =
        {
            (HumanBodyBones.Hips, "pelvis"), (HumanBodyBones.Spine, "spine_01"), (HumanBodyBones.Chest, "spine_03"), (HumanBodyBones.UpperChest, "spine_05"),
            (HumanBodyBones.Neck, "neck_01"), (HumanBodyBones.Head, "head"),
        };

        static readonly (string human, string bone)[] Sides =
        {
            ("Shoulder", "clavicle"), ("UpperArm", "upperarm"), ("LowerArm", "lowerarm"), ("Hand", "hand"),
            ("UpperLeg", "thigh"), ("LowerLeg", "calf"), ("Foot", "foot"), ("Toes", "ball"),
        };

        static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" }, Joints = { "Proximal", "Intermediate", "Distal" };

        // Capsules from a bone to another bone or by an offset in world space, with their radius.
        static readonly (string from, string to, Vector3 on, float thick)[] Shapes =
        {
            ("pelvis", "spine_02", default, 0.13f), ("spine_02", "spine_04", default, 0.125f), ("spine_04", "neck_01", default, 0.13f), ("neck_01", "head", default, 0.05f),
            ("head", "", new Vector3(0f, 0.15f, 0.02f), 0.09f),
            ("clavicle", "upperarm", default, 0.055f), ("upperarm", "lowerarm", default, 0.047f), ("lowerarm", "hand", default, 0.038f), ("hand", "middle_01", default, 0.036f),
            ("middle_01", "middle_03", default, 0.028f),
            ("pelvis", "thigh", default, 0.1f), ("thigh", "calf", default, 0.075f), ("calf", "foot", default, 0.052f), ("foot", "ball", default, 0.042f),
            ("ball", "", new Vector3(0f, 0f, 0.05f), 0.034f),
        };

        /// <param name="folder">Folder with the exported clips.</param>
        public static MotionSource Build(string folder)
        {
            string path = folder + "/Sample Clips.asset";
            var source = AssetDatabase.LoadAssetAtPath<MotionSource>(path);
            if (source != null) return source;
            string[] clips = Directory.GetFiles(folder, "*.fbx", SearchOption.AllDirectories);
            if (clips.Length == 0) throw new InvalidOperationException($"{folder} contains no clips.");
            source = ScriptableObject.CreateInstance<MotionSource>();
            source.model = Figure(AssetDatabase.LoadAssetAtPath<GameObject>(clips[0].Replace('\\', '/')), folder);
            source.folders.Add(AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder));
            source.loops = "_Loop";
            void Rule(string include, string exclude, string tags) => source.tags.Add(new MotionSource.TagRule { include = include, exclude = exclude, tags = tags });
            Rule("/Idle/, Crouch_to_Stand", "Crouch_Idle, Stand_to_Crouch", "idle");
            Rule("_Idle_Break", "", "idle break");
            Rule("/Walk/", "", "walk");
            Rule("/Run/", "", "run");
            Rule("/Sprint/", "", "sprint");
            Rule("/Crouch/, Crouch_Idle", "Crouch_to_Stand", "crouch");
            Rule("/Walk/, /Run/, /Sprint/, /Crouch/", "_Stop_, _Idle, Stand_to_Crouch, Crouch_to_Stand", "moving");
            Rule("_Stop_", "/Crouch/", "stopping");
            Rule("/Slide/", "_Out_", "slide");
            Rule("/Slide/", "_Into_, _Loop", "out of slide");
            Rule("/Jump/", "", "airborne");
            Rule("_Heavy", "", "heavy");
            Rule("/Traversal/", "", "climb");
            AssetDatabase.CreateAsset(source, path);
            return source;
        }

        /// <summary>Whether a database contains the traversal clips of the sample.</summary>
        public static bool HasClimbs(MotionDatabase database)
        {
            foreach (ClipRange clip in database.Data.Database.Clips) if (clip.Name.Contains("_Traversal_")) return true;
            return false;
        }

        /// <summary>Traversal moves for the clips of the sample, with the obstacle sizes they suit. The clips still have to be measured.</summary>
        public static List<TraversalMove> Climbs(MotionDatabase database)
        {
            var moves = new Dictionary<string, TraversalMove>();
            foreach (ClipRange clip in database.Data.Database.Clips)
            {
                string of = clip.Name;
                if (!of.Contains("_Traversal_")) continue;
                bool vault = of.Contains("_Hurdle_"), climb = of.Contains("_Climb_"), deep = of.Contains("_V2_");
                if (!vault && !climb && !of.Contains("_Mantle_")) continue;
                (string gait, float speed) = of.Contains("_stand_") ? ("standing", 0f) : of.Contains("_walk_") ? ("walking", 1.5f) : ("running", 4f);
                // The sample has a single vault from standing, which is used for all depths.
                string name = $"{(climb ? "Climb" : vault ? "Vault" : "Step up")}{(deep && speed > 0f ? " (deep)" : "")}, {gait}";
                if (!moves.TryGetValue(name, out TraversalMove? move))
                {
                    move = new TraversalMove { name = name, kind = vault ? TraversalKind.Over : TraversalKind.Onto, speed = speed };
                    (move.minHeight, move.maxHeight) = climb ? (1.5f, 2.8f) : (0.3f, 1.5f);
                    (move.minDepth, move.maxDepth) = climb ? (0f, 1000f) : !vault ? (0.6f, 1000f) : speed == 0f ? (0f, 0.6f) : deep ? (0.25f, 0.6f) : (0f, 0.25f);
                    moves.Add(name, move);
                }
                move.clips.Add(new TraversalClip { clip = of, motion = of.Replace("_Lfoot", "").Replace("_Rfoot", "") });
            }
            return new List<TraversalMove>(moves.Values);
        }

        static GameObject Figure(GameObject clip, string folder)
        {
            GameObject body = Object.Instantiate(clip);
            body.name = "Figure";
            try
            {
                var bones = new Dictionary<string, Transform>();
                foreach (Transform each in body.GetComponentsInChildren<Transform>()) bones[each.name] = each;
                foreach (string needed in new[] { "root", "pelvis", "upperarm_l", "thigh_r" })
                    if (!bones.ContainsKey(needed)) throw new InvalidOperationException($"{clip.name} is not a clip of the sample: bone {needed} is missing.");
                // A Humanoid avatar is created from a T-pose. The bind pose of the skeleton is an A-pose.
                foreach (string side in new[] { "_l", "_r" })
                {
                    Vector3 outward = bones["upperarm" + side].position.x < 0f ? Vector3.left : Vector3.right;
                    Straighten("upperarm", "lowerarm", outward);
                    Straighten("lowerarm", "hand", outward);
                    Straighten("hand", "middle_01", outward);
                    Straighten("thigh", "calf", Vector3.down);
                    Straighten("calf", "foot", Vector3.down);

                    void Straighten(string from, string to, Vector3 way)
                    {
                        Transform a = bones[from + side];
                        a.rotation = Quaternion.FromToRotation(bones[to + side].position - a.position, way) * a.rotation;
                    }
                }
                var animator = body.GetComponent<Animator>();
                if (animator == null) animator = body.AddComponent<Animator>();
                Avatar avatar = Measure(body, bones);
                AssetDatabase.CreateAsset(avatar, folder + "/Figure Avatar.asset");
                animator.avatar = avatar;
                Dress(bones, folder);
                return PrefabUtility.SaveAsPrefabAsset(body, folder + "/Figure.prefab");
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        static Avatar Measure(GameObject body, Dictionary<string, Transform> bones)
        {
            var human = new List<HumanBone>();
            void Map(string name, string bone)
            {
                if (bones.ContainsKey(bone)) human.Add(new HumanBone { humanName = name, boneName = bone, limit = new HumanLimit { useDefaultValues = true } });
            }
            foreach ((HumanBodyBones name, string bone) in Body) Map(name.ToString(), bone);
            foreach ((string side, string end) in new[] { ("Left", "_l"), ("Right", "_r") })
            {
                foreach ((string name, string bone) in Sides) Map(side + name, bone + end);
                foreach (string finger in Fingers)
                    for (int joint = 0; joint < 3; joint++)
                        Map($"{side} {finger} {Joints[joint]}", $"{(finger == "Little" ? "pinky" : finger.ToLowerInvariant())}_0{joint + 1}{end}");
            }
            var skeleton = new List<SkeletonBone>();
            foreach (Transform each in body.GetComponentsInChildren<Transform>())
                skeleton.Add(new SkeletonBone { name = each.name, position = each.localPosition, rotation = each.localRotation, scale = each.localScale });
            Avatar avatar = AvatarBuilder.BuildHumanAvatar(body, new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton.ToArray(), upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            });
            if (!avatar.isValid || !avatar.isHuman) throw new InvalidOperationException("The Humanoid avatar could not be created. See the Console for details.");
            avatar.name = "Figure Avatar";
            return avatar;
        }

        static void Dress(Dictionary<string, Transform> bones, string folder)
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            var skin = new Material(pipeline != null ? pipeline.defaultShader : Shader.Find("Standard")) { color = new Color(0.85f, 0.55f, 0.32f) };
            AssetDatabase.CreateAsset(skin, folder + "/Figure.mat");
            foreach ((string from, string to, Vector3 on, float thick) in Shapes)
                foreach (string side in bones.ContainsKey(from) && (to.Length == 0 || bones.ContainsKey(to)) ? new[] { "" } : new[] { "_l", "_r" })
                {
                    Transform bone = bones.TryGetValue(from + side, out Transform? sided) ? sided : bones[from];
                    Vector3 way = to.Length == 0 ? on : bones[to + side].position - bone.position;
                    GameObject shape = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    Object.DestroyImmediate(shape.GetComponent<Collider>());
                    shape.name = $"{from}{side} Shape";
                    shape.GetComponent<Renderer>().sharedMaterial = skin;
                    shape.transform.SetPositionAndRotation(bone.position + way * 0.5f, Quaternion.FromToRotation(Vector3.up, way));
                    shape.transform.localScale = new Vector3(thick * 2f, way.magnitude * 0.5f + thick, thick * 2f);
                    shape.transform.SetParent(bone, true);
                }
        }
    }
}
