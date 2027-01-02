#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    public static class MotionBaker
    {
        /// <summary>Bakes all clips of a source into its database. Creates the database next to the source if none is assigned.</summary>
        /// <returns>A summary of the result.</returns>
        public static string Bake(MotionSource source)
        {
            HideFlags flags = source.hideFlags;
            source.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            try
            {
                return BakeKept(source);
            }
            finally
            {
                source.hideFlags = flags;
            }
        }

        static string BakeKept(MotionSource source)
        {
            GameObject model = source.model != null ? source.model : throw new InvalidOperationException("No source model assigned. Assign the Humanoid model the clips were authored on.");
            Animator? animator = model.GetComponent<Animator>();
            Avatar? avatar = animator != null ? animator.avatar : null;
            if (avatar == null || !avatar.isHuman) throw new InvalidOperationException($"{model.name} has no Humanoid avatar. Set Animation Type to Humanoid in the Rig tab of its import settings.");

            var tagNames = new List<string>();
            var eventNames = new List<string>();
            foreach (MotionSource.TagRule rule in source.tags)
                foreach (string tag in MotionSource.Split(rule.tags)) Index(tagNames, tag);

            Schema schema = source.BuildSchema();
            var clips = new List<Clip>();
            var poses = new List<float[]>();
            var contacts = new List<byte[]>();
            var events = new List<(int clip, int frame, int id)>();
            List<ClipPiece>? pieces = Pieces(source, model, avatar);
            if (pieces == null) return "Bake cancelled.";
            if (pieces.Count == 0) throw new InvalidOperationException("The clip folders contain no animation clips.");
            for (int i = 0; i < pieces.Count; i++)
            {
                ClipPiece piece = pieces[i];
                PoseReader.Result read = piece.Read;
                ClipAnnotations? notes = piece.Notes.Length > 0 ? JsonUtility.FromJson<ClipAnnotations>(piece.Notes) : null;
                int frames = read.Root.Length;
                var tags = new List<TagRange>();
                foreach (MotionSource.TagRule rule in source.tags)
                {
                    if (rule.include.Trim().Length > 0 && !MotionSource.ContainsAny(piece.Path, rule.include)) continue;
                    if (MotionSource.ContainsAny(piece.Path, rule.exclude)) continue;
                    foreach (string tag in MotionSource.Split(rule.tags)) tags.Add(new TagRange(Bit(tagNames, tag), 0, frames - 1));
                }
                if (notes != null)
                {
                    foreach (ClipAnnotations.TagSpan span in notes.tags)
                        tags.Add(new TagRange(Bit(tagNames, span.tag), Frame(span.start, read.FrameRate, frames), Frame(span.end, read.FrameRate, frames)));
                    foreach (ClipAnnotations.Span span in notes.noEntry)
                        tags.Add(new TagRange(Database.NoEntry, Frame(span.start, read.FrameRate, frames), Frame(span.end, read.FrameRate, frames)));
                    foreach (ClipAnnotations.Mark mark in notes.events)
                        events.Add((clips.Count, Frame(mark.time, read.FrameRate, frames), Index(eventNames, mark.name)));
                }
                string name = Name(pieces, i);
                bool loops = MotionSource.ContainsAny(name, source.loops);
                clips.Add(new Clip(name, read.FrameRate, read.Root, Compared(read.Bones, source, frames), loops, tags, source.PreferenceOf(piece.Path)));
                byte[] stands = Stands(read, notes);
                AddSwing(read, stands, loops);
                poses.Add(read.Poses);
                contacts.Add(stands);
            }

            Database db = DatabaseBuilder.Build(schema, clips, source.tail);
            var root = new RootPose[db.FrameCount];
            var standing = new byte[db.FrameCount];
            for (int i = 0; i < clips.Count; i++)
            {
                clips[i].Root.CopyTo(root, db.Clips[i].Start);
                contacts[i].CopyTo(standing, db.Clips[i].Start);
            }
            var marks = new List<MotionEvent>();
            foreach ((int clip, int frame, int id) in events) marks.Add(new MotionEvent(db.Clips[clip].Start + frame, id));
            marks.Sort((a, b) => a.Frame.CompareTo(b.Frame));
            PoseTable table = PoseTable.Pack(poses[0].Length / clips[0].FrameCount, poses);

            MotionDatabase? database = source.database;
            bool isNew = database == null;
            if (database == null) database = ScriptableObject.CreateInstance<MotionDatabase>();
            database.Store(new MotionData(db, root, standing, marks), table, tagNames, eventNames, animator!.humanScale, source.Settings());
            if (isNew)
            {
                string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(source))!;
                AssetDatabase.CreateAsset(database, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{source.name} Database.asset"));
                source.database = database;
                EditorUtility.SetDirty(source);
                AssetDatabase.SaveAssetIfDirty(source);
            }
            EditorUtility.SetDirty(database);
            AssetDatabase.SaveAssetIfDirty(database);
            return $"Baked {clips.Count} clips, {db.FrameCount} poses, {tagNames.Count} tags and {marks.Count} events.";
        }

        /// <summary>Describes the changes since the last bake. Empty if the database is up to date.</summary>
        public static string Changes(MotionSource source)
        {
            if (source.database == null || !source.database.IsBaked) return "The database has not been baked.";
            if (source.model == null) return "";
            Dictionary<string, (string stamp, string notes)> known = new PieceStore(source).Stamps();
            string body = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(source.model)).ToString();
            int fresh = 0, changed = 0, kept = 0;
            foreach ((string path, string guid) in Files(source))
            {
                if (!known.TryGetValue(guid, out (string stamp, string notes) was)) fresh++;
                else if (was.stamp != Stamp(path, body, source) || was.notes != NotesOf(path)) changed++;
                known.Remove(guid);
            }
            foreach (string guid in known.Keys)
                if (!PieceStore.IsGone(guid)) kept++;
            var parts = new List<string>();
            if (fresh > 0) parts.Add($"{fresh} new {(fresh == 1 ? "clip" : "clips")}");
            if (changed > 0) parts.Add($"{changed} modified {(changed == 1 ? "clip" : "clips")}");
            if (kept > 0) parts.Add($"{kept} {(kept == 1 ? "clip" : "clips")} outside the folders");
            if (source.database.BakedWith != source.Settings()) parts.Add("modified settings");
            return parts.Count == 0 ? "" : $"The database is out of date: {string.Join(", ", parts)}.";
        }

        static string Stamp(string path, string body, MotionSource source)
            => FormattableString.Invariant($"{ClipPiece.Version} {AssetDatabase.GetAssetDependencyHash(path)} {body} {source.frameRate} {source.rootBone}");

        static string NotesOf(string path) => File.Exists(ClipAnnotations.PathBeside(path)) ? File.ReadAllText(ClipAnnotations.PathBeside(path)) : "";

        /// <summary>Asset paths and GUIDs of all files with animation clips in the folders of a source.</summary>
        public static SortedDictionary<string, string> Files(MotionSource source)
        {
            var folders = new List<string>();
            foreach (DefaultAsset folder in source.folders)
                if (folder != null) folders.Add(AssetDatabase.GetAssetPath(folder));
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (folders.Count == 0) return files;
            foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", folders.ToArray()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!MotionSource.ContainsAny(path, source.exclude)) files[path] = guid;
            }
            return files;
        }

        /// <summary>Sampled data of all clips, ordered by path. Only new and modified clips are sampled. Clips whose source file was deleted keep their last sampled
        /// data until <see cref="PieceStore.Remove"/> is called.</summary>
        /// <returns>Null if the bake was cancelled. Data sampled before that is kept.</returns>
        static List<ClipPiece>? Pieces(MotionSource source, GameObject model, Avatar avatar)
        {
            var store = new PieceStore(source);
            SortedDictionary<string, string> files = Files(source);
            Dictionary<string, List<ClipPiece>> known = store.Load();
            var pieces = new List<ClipPiece>();
            string body = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(model)).ToString();
            PoseReader? reader = null;
            int looked = 0, opened = 0;
            try
            {
                foreach ((string path, string guid) in files)
                {
                    looked++;
                    string stamp = Stamp(path, body, source), notes = NotesOf(path);
                    if (known.TryGetValue(guid, out List<ClipPiece>? before) && before[0].Stamp == stamp)
                    {
                        foreach (ClipPiece piece in before)
                        {
                            if (piece.Path != path || piece.Notes != notes)
                            {
                                (piece.Path, piece.Notes) = (path, notes);
                                store.Save(piece);
                            }
                            pieces.Add(piece);
                        }
                        continue;
                    }
                    if (EditorUtility.DisplayCancelableProgressBar("Baking Motion Database", Path.GetFileNameWithoutExtension(path), looked / (float)files.Count)) return null;
                    reader ??= new PoseReader(model, avatar, source);
                    store.Remove(guid);
                    var file = AssetDatabase.LoadMainAssetAtPath(path) as GameObject;
                    int order = 0;
                    foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    {
                        if (!(asset is AnimationClip clip) || clip.name.StartsWith("__preview__")) continue;
                        var piece = new ClipPiece { Guid = guid, Path = path, Clip = clip.name, Order = order++, Stamp = stamp, Notes = notes, Read = reader.Read(clip, file, source.frameRate) };
                        store.Save(piece);
                        pieces.Add(piece);
                    }
                    // Loaded model files are released regularly to limit the memory use.
                    if (opened++ % 40 == 39) EditorUtility.UnloadUnusedAssetsImmediate(true);
                }
            }
            finally
            {
                reader?.Dispose();
                EditorUtility.ClearProgressBar();
            }
            foreach (List<ClipPiece> each in known.Values)
                if (PieceStore.IsGone(each[0].Guid) && !MotionSource.ContainsAny(each[0].Path, source.exclude)) pieces.AddRange(each);
            pieces.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path) is var way && way != 0 ? way : a.Order.CompareTo(b.Order));
            return pieces;
        }

        /// <summary>Extracts the bones of the schema from the sampled bones.</summary>
        static System.Numerics.Vector3[] Compared(System.Numerics.Vector3[] all, MotionSource source, int frames)
        {
            int width = all.Length / frames;
            var some = new System.Numerics.Vector3[frames * source.bones.Count];
            for (int f = 0; f < frames; f++)
                for (int b = 0; b < source.bones.Count; b++) some[f * source.bones.Count + b] = all[f * width + (int)source.bones[b].bone];
            return some;
        }

        /// <summary>The file name. The clip name is appended only if the file contains several clips, since many exporters name all clips alike.</summary>
        static string Name(List<ClipPiece> pieces, int i)
        {
            string file = Path.GetFileNameWithoutExtension(pieces[i].Path);
            bool shared = (i > 0 && pieces[i - 1].Path == pieces[i].Path) || (i + 1 < pieces.Count && pieces[i + 1].Path == pieces[i].Path);
            return shared ? $"{file} {pieces[i].Clip}" : file;
        }

        /// <summary>Computes the periodic part of the chest rotation and of the body height, which requires the complete clip.</summary>
        static void AddSwing(PoseReader.Result read, byte[] stands, bool loops)
        {
            int frames = read.Root.Length, width = read.Poses.Length / frames;
            var speed = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                int before = Math.Max(0, f - 1), after = Math.Min(frames - 1, f + 1);
                System.Numerics.Vector3 moved = read.Root[after].Position - read.Root[before].Position;
                speed[f] = new System.Numerics.Vector2(moved.X, moved.Z).Length() * read.FrameRate / (after - before);
            }
            float[] strides = Swing.Strides(speed, stands, read.FrameRate);
            var curve = new float[frames];
            void Put(int number, Func<int, float> of)
            {
                for (int f = 0; f < frames; f++) curve[f] = of(f);
                float[] swing = Swing.Of(curve, strides, loops);
                for (int f = 0; f < frames; f++) read.Poses[f * width + number] = swing[f];
            }
            float turned = 0f;
            Put(PoseLayout.ChestSwing, f => turned = f == 0 ? read.Chest[0].X : turned + Mathf.DeltaAngle(turned, read.Chest[f].X));
            Put(PoseLayout.ChestSwing + 1, f => read.Chest[f].Y);
            Put(PoseLayout.ChestSwing + 2, f => read.Chest[f].Z);
            Put(PoseLayout.Bob, f => read.Poses[f * width + PoseLayout.BodyPosition + 1]);
        }

        static byte[] Stands(PoseReader.Result read, ClipAnnotations? notes)
        {
            int frames = read.Root.Length;
            var stands = new byte[frames];
            for (int side = 0; side < 2; side++)
            {
                byte bit = (byte)(1 << side);
                if (notes is { hasContacts: true })
                {
                    foreach (ClipAnnotations.Span span in side == 0 ? notes.left : notes.right)
                        for (int f = Frame(span.start, read.FrameRate, frames); f <= Frame(span.end, read.FrameRate, frames); f++) stands[f] |= bit;
                    continue;
                }
                bool[] measured = Contacts.Measure(side == 0 ? read.LeftBall : read.RightBall, read.FrameRate);
                for (int f = 0; f < frames; f++)
                    if (measured[f]) stands[f] |= bit;
            }
            return stands;
        }

        static int Frame(float time, float frameRate, int frames) => Mathf.Clamp(Mathf.RoundToInt(time * frameRate), 0, frames - 1);

        static ulong Bit(List<string> names, string tag)
        {
            int at = Index(names, tag);
            // Bit 63 is reserved for Database.NoEntry.
            if (at >= 57) throw new InvalidOperationException("A database supports at most 57 tags.");
            return 1UL << at;
        }

        static int Index(List<string> names, string name)
        {
            int at = names.IndexOf(name);
            if (at >= 0) return at;
            names.Add(name);
            return names.Count - 1;
        }
    }
}
