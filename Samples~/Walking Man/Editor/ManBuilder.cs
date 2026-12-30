#nullable enable
using System.Collections.Generic;
using System.IO;
using Posefinder.Editor;
using Posefinder.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Posefinder.Sample.Editor
{
    /// <summary>Creates the assets and the scene of the sample. The animation clips are generated procedurally, so that the sample contains no captured
    /// data.</summary>
    public static class ManBuilder
    {
        const string Folder = "Assets/Posefinder Sample";
        // Asset GUIDs, independent of the import location.
        const string ManId = "b615ac00ba2045648b024238d98d0f95", ColorId = "ceb5397b23aa4247897a60439b2a16af", NormalId = "17841719360c453ba9a78e963ab51f69", TorchColorId = "c4411de61e634a4aa608f6bbaaaa0bd0", TorchId = "9415fa96efb145d4abdf6a1b8dee6a0b", PosesId = "7f766b012cf842b2b49381e36045037f";

        [MenuItem("Tools/Posefinder/Build Walking Man")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            // Creating a scene unloads unreferenced assets, so it has to be done first.
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            MotionSource source = BuildAssets(Folder);
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.transform.localScale = Vector3.one * 10f;
            floor.GetComponent<Renderer>().sharedMaterial = Tiles(Folder);
            Dusk();
            GameObject man = Place(source);
            GiveTorch(man, Folder);
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), Folder + "/Walking Man.unity");
        }

        /// <summary>Grid texture with a cell size of 0.5 m, which makes foot sliding visible.</summary>
        static Material Tiles(string folder)
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGB24, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            Color light = new Color(0.52f, 0.54f, 0.57f), dark = new Color(0.44f, 0.46f, 0.49f);
            picture.SetPixels(new[] { light, dark, dark, light });
            picture.Apply();
            AssetDatabase.CreateAsset(picture, folder + "/Floor Tiles.asset");
            var floor = new Material(Bare.Surface()) { mainTexture = picture, mainTextureScale = Vector2.one * 100f };
            AssetDatabase.CreateAsset(floor, folder + "/Floor.mat");
            return floor;
        }

        /// <summary>Low light, so that the torch is visible.</summary>
        static void Dusk()
        {
            var sun = Object.FindAnyObjectByType<Light>();
            sun.color = new Color(0.62f, 0.72f, 0.95f);
            sun.intensity = 0.55f;
            sun.transform.rotation = Quaternion.Euler(42f, -75f, 0f);
            // With the default bias the shadow starts beside the feet.
            (sun.shadowBias, sun.shadowNormalBias) = (0.01f, 0.1f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.27f, 0.30f, 0.37f);
            Camera.main!.fieldOfView = 36f;
            Camera.main.clearFlags = CameraClearFlags.SolidColor;
            Camera.main.backgroundColor = new Color(0.12f, 0.15f, 0.21f);
        }

        static T Load<T>(string id) where T : Object => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(id));

        static void Save(Object asset, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AssetDatabase.CreateAsset(asset, path);
        }

        /// <summary>Creates the character with its material.</summary>
        public static GameObject Man(string folder)
        {
            var man = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(ManId));
            var skin = man.GetComponentInChildren<SkinnedMeshRenderer>();
            Material[] looks = skin.sharedMaterials;
            for (int i = 0; i < looks.Length; i++)
            {
                string name = looks[i].name;
                string path = $"{folder}/{name}.mat";
                looks[i] = new Material(Bare.Surface()) { mainTexture = Load<Texture2D>(ColorId) };
                looks[i].SetTexture("_BumpMap", Load<Texture2D>(NormalId));
                looks[i].EnableKeyword("_NORMALMAP");
                float shine = name.Contains("Eyes") ? 0.85f : name.Contains("Shorts") ? 0.08f : 0.36f;
                looks[i].SetFloat(looks[i].HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", shine);
                Save(looks[i], path);
            }
            skin.sharedMaterials = looks;
            return man;
        }

        /// <summary>Adds the pose layer and attaches the torch to the hand.</summary>
        public static TorchBearer GiveTorch(GameObject man, string folder)
        {
            // The right hand holds the torch. The left arm has no weight and is controlled by the locomotion.
            PoseMask Mask(string name, float arm, float torso)
            {
                var mask = ScriptableObject.CreateInstance<PoseMask>();
                mask.Set(AvatarMaskBodyPart.RightArm, arm).Set(AvatarMaskBodyPart.RightFingers, 1f).Set(AvatarMaskBodyPart.Body, torso);
                Save(mask, $"{folder}/Torch {name}.asset");
                return mask;
            }

            AnimationClip Clip(string name)
            {
                foreach (Object each in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(PosesId)))
                    if (each is AnimationClip clip && clip.name == name) return clip;
                throw new System.InvalidOperationException($"The torch file does not contain the clip {name}.");
            }
            man.AddComponent<MotionPoseLayer>();
            var bearer = man.AddComponent<TorchBearer>();
            bearer.carryPose = Clip("Torch Carried");
            bearer.attackClip = Clip("Torch Swung");
            bearer.twoHandedPose = Clip("Torch in Both Hands");
            bearer.standingMask = Mask("Standing", 1f, 1f);
            bearer.crouchedMask = Mask("Crouched", 1f, 0f);
            bearer.relaxedMask = Mask("Relaxed", 0.6f, 0f);
            bearer.firmMask = Mask("Firm", 0.9f, 0f);
            bearer.twoHandedMask = Resources.Load<PoseMask>("Posefinder/Arms and Torso");
            bearer.torch = Torch(folder);
            Transform grip = Find(man.transform, "RightGrip");
            bearer.torch.transform.SetParent(grip, false);
            return bearer;
        }

        static Transform Find(Transform under, string name)
        {
            foreach (Transform each in under.GetComponentsInChildren<Transform>())
                if (each.name == name) return each;
            throw new System.InvalidOperationException($"{under.name} has no {name}.");
        }

        static GameObject Torch(string folder)
        {
            var torch = new GameObject("Torch");
            var stick = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(TorchId));
            stick.transform.SetParent(torch.transform, false);
            var look = new Material(Bare.Surface()) { mainTexture = Load<Texture2D>(TorchColorId) };
            look.SetFloat(look.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", 0.12f);
            // The point light is on the axis of the fire and barely lights the surfaces around it.
            look.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            look.EnableKeyword("_EMISSION");
            look.SetTexture("_EmissionMap", look.mainTexture);
            look.SetColor("_EmissionColor", new Color(0.55f, 0.30f, 0.15f));
            Save(look, folder + "/Torch.mat");
            foreach (Renderer each in stick.GetComponentsInChildren<Renderer>()) each.sharedMaterial = look;

            var fire = new Material(Shader.Find("Posefinder Sample/Fire"));
            Save(fire, folder + "/Fire.mat");
            Vector3 top = Vector3.up * 0.305f;
            Particles("Flame", torch.transform, top, fire, 130f, new Vector2(0.28f, 0.40f), new Vector2(0.12f, 0.18f), 0.80f, 0.036f, 0.55f,
                new[] { new Color(1f, 0.62f, 0.18f), new Color(1f, 0.36f, 0.05f), new Color(0.80f, 0.20f, 0.02f) }, 0.55f);
            Particles("Sparks", torch.transform, top, fire, 9f, new Vector2(0.7f, 1.5f), new Vector2(0.010f, 0.020f), 0.9f, 0.035f, 0.35f,
                new[] { new Color(1f, 0.75f, 0.35f), new Color(1f, 0.40f, 0.10f), new Color(0.7f, 0.12f, 0.02f) }, 3f);
            var light = new GameObject("Light").AddComponent<Light>();
            light.transform.SetParent(torch.transform, false);
            light.transform.localPosition = Vector3.up * 0.46f;
            light.type = LightType.Point;
            light.color = new Color(1f, 0.58f, 0.24f);
            light.range = 7f;
            light.gameObject.AddComponent<Flame>();
            return torch;
        }

        static void Particles(string name, Transform under, Vector3 at, Material look, float rate, Vector2 life, Vector2 size, float rise, float wide, float along, Color[] colors, float unrest)
        {
            var made = new GameObject(name);
            made.transform.SetParent(under, false);
            made.transform.localPosition = at;
            var system = made.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startSpeed = 0f;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
            // The particles are simulated in world space and inherit most of the velocity.
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.emitterVelocityMode = ParticleSystemEmitterVelocityMode.Transform;
            main.maxParticles = 200;
            ParticleSystem.InheritVelocityModule takes = system.inheritVelocity;
            takes.enabled = true;
            takes.mode = ParticleSystemInheritVelocityMode.Current;
            takes.curve = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, along)));
            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = rate;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = wide;
            ParticleSystem.VelocityOverLifetimeModule speed = system.velocityOverLifetime;
            speed.enabled = true;
            speed.space = ParticleSystemSimulationSpace.World;
            speed.x = speed.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            speed.y = new ParticleSystem.MinMaxCurve(rise * 0.7f, rise * 1.3f);
            ParticleSystem.NoiseModule noise = system.noise;
            noise.enabled = true;
            noise.strength = 0.09f;
            noise.frequency = unrest;
            noise.scrollSpeed = 1.2f;
            ParticleSystem.SizeOverLifetimeModule grows = system.sizeOverLifetime;
            grows.enabled = true;
            grows.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.30f)));
            ParticleSystem.ColorOverLifetimeModule tint = system.colorOverLifetime;
            tint.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(colors[0], 0f), new GradientColorKey(colors[1], 0.45f), new GradientColorKey(colors[2], 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.7f, 0.12f), new GradientAlphaKey(0.38f, 0.55f), new GradientAlphaKey(0f, 1f) });
            tint.color = gradient;
            var drawn = made.GetComponent<ParticleSystemRenderer>();
            drawn.sharedMaterial = look;
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Adds the character to the open scene.</summary>
        public static GameObject Place(MotionSource source)
        {
            GameObject man = Man(Folder);
            var character = man.AddComponent<MotionCharacter>();
            var set = new SerializedObject(character);
            set.FindProperty("_database").objectReferenceValue = source.database;
            set.ApplyModifiedPropertiesWithoutUndo();
            man.AddComponent<Walker>().view = Camera.main;
            man.AddComponent<MotionDebugView>().enabled = false;
            var group = new GameObject("Motion Group").AddComponent<MotionGroup>();
            var list = new SerializedObject(group);
            SerializedProperty characters = list.FindProperty("_characters");
            characters.arraySize = 1;
            characters.GetArrayElementAtIndex(0).objectReferenceValue = character;
            list.ApplyModifiedPropertiesWithoutUndo();
            return man;
        }

        public static MotionSource BuildAssets(string folder)
        {
            Directory.CreateDirectory(folder + "/Clips");
            AssetDatabase.Refresh();
            GameObject model = Bare.Save(folder);
            foreach ((string name, Performance.Leg[] legs) in Performance.Takes())
            {
                AnimationClip clip = Performance.Perform(model, legs);
                AssetDatabase.CreateAsset(clip, $"{folder}/Clips/{name}.anim");
            }
            // An existing source keeps its database.
            string path = folder + "/Walking Man.asset";
            var source = AssetDatabase.LoadAssetAtPath<MotionSource>(path);
            bool isNew = source == null;
            if (source == null) source = ScriptableObject.CreateInstance<MotionSource>();
            source.tags.Clear();
            source.model = model;
            source.folders = new List<DefaultAsset> { AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder + "/Clips") };
            source.tags.Add(new MotionSource.TagRule { include = "Walk", tags = "walk" });
            source.tags.Add(new MotionSource.TagRule { include = "Run", tags = "run" });
            if (isNew) AssetDatabase.CreateAsset(source, path);
            else EditorUtility.SetDirty(source);
            Debug.Log("Walking Man: " + MotionBaker.Bake(source));
            return source;
        }
    }

    /// <summary>Skeleton for the generated clips with the bones required by Humanoid.</summary>
    static class Bare
    {
        public const float Thigh = 0.42f, Shin = 0.42f, Ankle = 0.08f, HipWidth = 0.1f;
        public const float HipHeight = Thigh + Shin + Ankle;

        // Name, parent, local position in T-pose, Humanoid bone name.
        static readonly (string name, string parent, Vector3 at, string human)[] Bones =
        {
            ("Hips", "", new Vector3(0f, HipHeight, 0f), "Hips"),
            ("Spine", "Hips", new Vector3(0f, 0.12f, 0f), "Spine"),
            ("Chest", "Spine", new Vector3(0f, 0.16f, 0f), "Chest"),
            ("Neck", "Chest", new Vector3(0f, 0.25f, 0f), "Neck"),
            ("Head", "Neck", new Vector3(0f, 0.08f, 0f), "Head"),
            ("LeftArm", "Chest", new Vector3(-0.19f, 0.2f, 0f), "LeftUpperArm"),
            ("LeftForearm", "LeftArm", new Vector3(-0.27f, 0f, 0f), "LeftLowerArm"),
            ("LeftHand", "LeftForearm", new Vector3(-0.25f, 0f, 0f), "LeftHand"),
            ("RightArm", "Chest", new Vector3(0.19f, 0.2f, 0f), "RightUpperArm"),
            ("RightForearm", "RightArm", new Vector3(0.27f, 0f, 0f), "RightLowerArm"),
            ("RightHand", "RightForearm", new Vector3(0.25f, 0f, 0f), "RightHand"),
            ("LeftThigh", "Hips", new Vector3(-HipWidth, 0f, 0f), "LeftUpperLeg"),
            ("LeftShin", "LeftThigh", new Vector3(0f, -Thigh, 0f), "LeftLowerLeg"),
            ("LeftFoot", "LeftShin", new Vector3(0f, -Shin, 0f), "LeftFoot"),
            ("RightThigh", "Hips", new Vector3(HipWidth, 0f, 0f), "RightUpperLeg"),
            ("RightShin", "RightThigh", new Vector3(0f, -Thigh, 0f), "RightLowerLeg"),
            ("RightFoot", "RightShin", new Vector3(0f, -Shin, 0f), "RightFoot"),
        };

        public static GameObject Save(string folder)
        {
            var body = new GameObject("Bare Skeleton");
            try
            {
                var made = new Dictionary<string, Transform> { [""] = body.transform };
                foreach (var bone in Bones)
                {
                    Transform each = new GameObject(bone.name).transform;
                    each.SetParent(made[bone.parent], false);
                    each.localPosition = bone.at;
                    made[bone.name] = each;
                }
                var human = new List<HumanBone>();
                var skeleton = new List<SkeletonBone>();
                foreach (Transform each in body.GetComponentsInChildren<Transform>())
                    skeleton.Add(new SkeletonBone { name = each.name, position = each.localPosition, rotation = each.localRotation, scale = Vector3.one });
                foreach (var bone in Bones)
                    human.Add(new HumanBone { boneName = bone.name, humanName = bone.human, limit = new HumanLimit { useDefaultValues = true } });
                Avatar avatar = AvatarBuilder.BuildHumanAvatar(body, new HumanDescription
                {
                    human = human.ToArray(), skeleton = skeleton.ToArray(), upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f,
                    lowerLegTwist = 0.5f, armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
                });
                avatar.name = "Bare Skeleton";
                AssetDatabase.CreateAsset(avatar, folder + "/Bare Skeleton Avatar.asset");
                body.AddComponent<Animator>().avatar = avatar;
                return PrefabUtility.SaveAsPrefabAsset(body, folder + "/Bare Skeleton.prefab");
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        public static Shader Surface()
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            return pipeline != null ? pipeline.defaultShader : Shader.Find("Standard");
        }
    }

    /// <summary>Generates locomotion clips procedurally: the feet are stationary during contacts, and the joints are computed by inverse kinematics. The clips
    /// contain starts, stops, turns and changes of speed.</summary>
    static class Performance
    {
        const int Rate = 60;

        /// <summary>A section of a route with constant target speed and direction.</summary>
        public struct Leg
        {
            public float Seconds, Speed;
            /// <summary>Angles in degrees. 0 is forward, positive values are to the right.</summary>
            public float Way, Facing;
        }

        static Leg Go(float seconds, float speed, float way) => new Leg { Seconds = seconds, Speed = speed, Way = way, Facing = way };
        static Leg Rest(float seconds, float facing) => new Leg { Seconds = seconds, Way = facing, Facing = facing };

        public static IEnumerable<(string name, Leg[] legs)> Takes()
        {
            yield return ("Idle", new[] { Rest(6f, 0f) });
            foreach ((string name, float speed) in new[] { ("Walk", 1.3f), ("Run", 3f) })
            {
                yield return (name + " Steady", new[] { Go(8f, speed, 0f) });
                foreach (int side in new[] { -1, 1 })
                {
                    string hand = side < 0 ? "Left" : "Right";
                    var stops = new List<Leg>();
                    var corners = new List<Leg>();
                    foreach (float turn in new[] { 0f, 45f, 90f, 135f, 180f })
                    {
                        float seconds = 1.6f + turn / 300f;
                        stops.AddRange(new[] { Rest(1.2f, 0f), Go(seconds, speed, side * turn), Rest(1.4f, side * turn), Go(seconds + 0.3f, speed, 0f) });
                        corners.AddRange(new[] { Go(1.7f, speed, 0f), Go(1.7f, speed, side * turn), Go(1.7f, speed, 0f) });
                    }
                    yield return ($"{name} Starts and Stops {hand}", stops.ToArray());
                    yield return ($"{name} Corners {hand}", corners.ToArray());
                    var curve = new List<Leg>();
                    for (int i = 0; i < 48; i++) curve.Add(Go(0.25f, speed, side * i * 15f));
                    yield return ($"{name} Curve {hand}", curve.ToArray());
                }
            }
            yield return ("Walk to Run and back", new[] { Go(2f, 1.3f, 0f), Go(2.5f, 3f, 0f), Go(2.5f, 1.3f, 0f), Go(2f, 3f, 0f), Go(2f, 1.3f, 0f) });
        }

        public static AnimationClip Perform(GameObject model, Leg[] legs)
        {
            float seconds = 0f;
            foreach (Leg leg in legs) seconds += leg.Seconds;
            int count = Mathf.RoundToInt(seconds * Rate) + 1;
            var place = new Vector3[count];
            var yaw = new float[count];
            var speed = new float[count];
            Route(legs, place, yaw, speed);
            float[] phase = Steps(speed);
            var feet = new[] { Foot(place, yaw, speed, phase, 0f, -1f), Foot(place, yaw, speed, phase, 0.5f, 1f) };

            var height = new float[count];
            for (int f = 0; f < count; f++)
            {
                height[f] = Bare.HipHeight - 0.015f - 0.02f * Mathf.Min(1f, speed[f] / 3f);
                foreach (Vector3[] foot in feet)
                {
                    if (foot[f].y > 0.01f) continue;
                    Vector3 off = foot[f] - place[f];
                    float across = new Vector2(off.x, off.z).magnitude - Bare.HipWidth * 0.5f, leg = (Bare.Thigh + Bare.Shin) * 0.995f;
                    height[f] = Mathf.Min(height[f], Bare.Ankle + Mathf.Sqrt(Mathf.Max(0.2f, leg * leg - across * across)));
                }
            }
            for (int pass = 0; pass < 3; pass++) Smooth(height, 4);

            GameObject body = Object.Instantiate(model, Vector3.zero, Quaternion.identity);
            try
            {
                return Record(body, place, yaw, speed, phase, feet, height);
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        static void Route(Leg[] legs, Vector3[] place, float[] yaw, float[] speed)
        {
            var velocity = Vector3.zero;
            float turn = legs[0].Facing, ends = legs[0].Seconds;
            if (legs[0].Speed > 0f) velocity = Quaternion.Euler(0f, legs[0].Way, 0f) * Vector3.forward * legs[0].Speed;
            Vector3 eased = velocity;
            float easedTurn = turn;
            int at = 0;
            for (int f = 0; f < place.Length; f++)
            {
                while (f / (float)Rate >= ends && at + 1 < legs.Length) ends += legs[++at].Seconds;
                Vector3 wanted = Quaternion.Euler(0f, legs[at].Way, 0f) * Vector3.forward * legs[at].Speed;
                // Two consecutive filters, which make velocity and acceleration continuous.
                float share = 1f - Mathf.Exp(-14f / Rate);
                velocity = Vector3.Lerp(velocity, wanted, share);
                eased = Vector3.Lerp(eased, velocity, share);
                turn += Mathf.DeltaAngle(turn, legs[at].Facing) * share;
                easedTurn += (turn - easedTurn) * share;
                yaw[f] = easedTurn;
                speed[f] = eased.magnitude;
                if (f + 1 < place.Length) place[f + 1] = place[f] + eased / Rate;
            }
        }

        static float OnGround(float speed) => Mathf.Lerp(0.64f, 0.38f, Mathf.InverseLerp(1f, 3f, speed));

        /// <summary>Phase of the gait cycle. It only stops while both feet are on the ground.</summary>
        static float[] Steps(float[] speed)
        {
            var phase = new float[speed.Length];
            float now = 0.07f;
            for (int f = 0; f < speed.Length; f++)
            {
                phase[f] = now;
                bool still = speed[f] < 0.12f && speed[Mathf.Min(speed.Length - 1, f + 12)] < 0.12f;
                float left = Mathf.Repeat(now, 1f), right = Mathf.Repeat(now + 0.5f, 1f), down = OnGround(speed[f]);
                if (still && left < down && right < down) continue;
                now += Mathf.Lerp(0.9f, 1.45f, Mathf.InverseLerp(0.8f, 3f, speed[f])) / Rate;
            }
            return phase;
        }

        static Vector3[] Foot(Vector3[] place, float[] yaw, float[] speed, float[] phase, float ahead, float side)
        {
            int count = place.Length;
            var foot = new Vector3[count];
            var down = new bool[count];
            for (int f = 0; f < count; f++) down[f] = Mathf.Repeat(phase[f] + ahead, 1f) < OnGround(speed[f]);
            var plants = new List<(int from, int to, Vector3 at)>();
            for (int f = 0; f < count; f++)
            {
                if (!down[f]) continue;
                int from = f;
                while (f + 1 < count && down[f + 1]) f++;
                // In the middle of the contact the foot is below its hip.
                int middle = (from + f) / 2;
                plants.Add((from, f, place[middle] + Quaternion.Euler(0f, yaw[middle], 0f) * new Vector3(side * Bare.HipWidth, 0f, 0f)));
            }
            for (int p = 0; p < plants.Count; p++)
            {
                (int from, int to, Vector3 at) = plants[p];
                for (int f = p == 0 ? 0 : from; f <= to; f++) foot[f] = at;
                int next = p + 1 < plants.Count ? plants[p + 1].from : count;
                Vector3 goal = p + 1 < plants.Count ? plants[p + 1].at : at;
                float lift = Mathf.Lerp(0.07f, 0.17f, Mathf.InverseLerp(1f, 3f, speed[to]));
                for (int f = to + 1; f < next; f++)
                {
                    float u = (f - to) / (float)(next - to);
                    foot[f] = Vector3.Lerp(at, goal, u * u * (3f - 2f * u));
                    foot[f].y = lift * Mathf.Sin(Mathf.PI * u);
                }
            }
            return foot;
        }

        static void Smooth(float[] values, int reach)
        {
            var from = (float[])values.Clone();
            for (int i = 0; i < values.Length; i++)
            {
                float sum = 0f;
                for (int k = -reach; k <= reach; k++) sum += from[Mathf.Clamp(i + k, 0, values.Length - 1)];
                values[i] = sum / (2 * reach + 1);
            }
        }

        static AnimationClip Record(GameObject body, Vector3[] place, float[] yaw, float[] speed, float[] phase, Vector3[][] feet, float[] height)
        {
            var bones = new Dictionary<string, Transform>();
            foreach (Transform each in body.GetComponentsInChildren<Transform>()) bones[each.name] = each;
            using var handler = new HumanPoseHandler(body.GetComponent<Animator>().avatar, body.transform);
            var pose = new HumanPose();
            int count = place.Length, joints = HumanTrait.MuscleCount;
            var muscles = new Keyframe[joints][];
            for (int m = 0; m < joints; m++) muscles[m] = new Keyframe[count];
            var root = new Keyframe[7][];
            for (int i = 0; i < 7; i++) root[i] = new Keyframe[count];
            Quaternion last = Quaternion.identity;
            for (int f = 0; f < count; f++)
            {
                float pace = Mathf.Min(1f, speed[f] / 3f), swing = Mathf.Sin(2f * Mathf.PI * (phase[f] + 0.1f)) * Mathf.Min(1f, speed[f]);
                Quaternion facing = Quaternion.Euler(0f, yaw[f], 0f);
                bones["Hips"].SetPositionAndRotation(place[f] + Vector3.up * height[f], facing * Quaternion.Euler(4f * pace, 6f * swing, 0f));
                bones["Spine"].localRotation = Quaternion.Euler(5f * pace, -5f * swing, 0f);
                bones["Chest"].localRotation = Quaternion.Euler(4f * pace, -7f * swing, 0f);
                bones["Neck"].localRotation = Quaternion.Euler(-7f * pace, 5f * swing, 0f);
                for (int side = -1; side <= 1; side += 2)
                {
                    string hand = side < 0 ? "Left" : "Right";
                    float arm = side * swing * Mathf.Lerp(22f, 42f, pace), bend = Mathf.Lerp(12f, 75f, pace);
                    bones[hand + "Arm"].localRotation = Quaternion.Euler(arm, 0f, 0f) * Quaternion.Euler(0f, 0f, -side * 78f);
                    bones[hand + "Forearm"].localRotation = Quaternion.Euler(0f, -side * bend, 0f);
                    Vector3 foot = feet[side < 0 ? 0 : 1][f];
                    Bend(bones[hand + "Thigh"], bones[hand + "Shin"], bones[hand + "Foot"], foot + Vector3.up * Bare.Ankle, facing * Vector3.forward);
                    bones[hand + "Foot"].rotation = facing * Quaternion.Euler(foot.y * 160f, 0f, 0f);
                }
                handler.GetHumanPose(ref pose);
                float time = f / (float)Rate;
                Quaternion turn = pose.bodyRotation;
                if (Quaternion.Dot(turn, last) < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
                last = turn;
                var values = new[] { pose.bodyPosition.x, pose.bodyPosition.y, pose.bodyPosition.z, turn.x, turn.y, turn.z, turn.w };
                for (int i = 0; i < 7; i++) root[i][f] = new Keyframe(time, values[i]);
                for (int m = 0; m < joints; m++) muscles[m][f] = new Keyframe(time, pose.muscles[m]);
            }

            var clip = new AnimationClip { frameRate = Rate };
            string[] names = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            for (int i = 0; i < 7; i++) Set(clip, names[i], root[i]);
            for (int m = 0; m < joints; m++)
                // The skeleton has no fingers. Finger curves use different property names.
                if (m < FirstFinger()) Set(clip, HumanTrait.MuscleName[m], muscles[m]);
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.keepOriginalOrientation = settings.keepOriginalPositionY = settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }

        static int FirstFinger()
        {
            for (int m = 0; m < HumanTrait.MuscleCount; m++)
                if (HumanTrait.MuscleName[m].StartsWith("Left Thumb")) return m;
            return HumanTrait.MuscleCount;
        }

        static void Set(AnimationClip clip, string name, Keyframe[] keys)
        {
            // The conversion occasionally returns NaN for a knee. The value is interpolated.
            var curve = new AnimationCurve(System.Array.FindAll(keys, key => !float.IsNaN(key.value)));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), name), curve);
        }

        /// <summary>Two-bone inverse kinematics for a leg. The knee bends forward.</summary>
        static void Bend(Transform thigh, Transform shin, Transform foot, Vector3 goal, Vector3 front)
        {
            Vector3 hip = thigh.position, line = goal - hip;
            float length = Mathf.Clamp(line.magnitude, 0.2f, (Bare.Thigh + Bare.Shin) * 0.9995f);
            float cos = (Bare.Thigh * Bare.Thigh + length * length - Bare.Shin * Bare.Shin) / (2f * Bare.Thigh * length);
            Vector3 along = line.normalized, side = Vector3.Cross(along, front).normalized, out_ = Vector3.Cross(side, along);
            float angle = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f));
            Vector3 knee = hip + (along * Mathf.Cos(angle) + out_ * Mathf.Sin(angle)) * Bare.Thigh, end = hip + along * length;
            thigh.rotation = Quaternion.LookRotation(Vector3.Cross(side, (knee - hip).normalized) * -1f, (hip - knee).normalized);
            shin.rotation = Quaternion.LookRotation(Vector3.Cross(side, (end - knee).normalized) * -1f, (knee - end).normalized);
        }
    }
}
