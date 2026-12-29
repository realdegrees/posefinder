#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Cached result of sampling one clip. It allows the database to be rebuilt without the source file.</summary>
    public sealed class ClipPiece
    {
        /// <summary>Version of the file format and the sampling. A change invalidates all cached clips.</summary>
        public const int Version = 2;

        public string Guid = "", Path = "", Clip = "";
        /// <summary>Index of the clip in its file.</summary>
        public int Order;
        /// <summary>Hash of the file, the model and the settings.</summary>
        public string Stamp = "";
        /// <summary>The annotations at the time of sampling. Empty if there were none.</summary>
        public string Notes = "";
        public PoseReader.Result Read = new PoseReader.Result();

        public void Write(BinaryWriter to)
        {
            to.Write(Version);
            foreach (string text in new[] { Guid, Path, Clip, Stamp, Notes }) to.Write(text);
            to.Write(Order);
            to.Write(Read.FrameRate);
            Put(to, Read.Root);
            Put(to, Read.Bones);
            Put(to, Read.LeftBall);
            Put(to, Read.RightBall);
            Put(to, Read.Chest);
            Put(to, Read.Poses);
        }

        /// <returns>Null if the file has another version.</returns>
        public static ClipPiece? From(BinaryReader from)
        {
            if (from.ReadInt32() != Version) return null;
            return new ClipPiece
            {
                Guid = from.ReadString(), Path = from.ReadString(), Clip = from.ReadString(), Stamp = from.ReadString(), Notes = from.ReadString(),
                Order = from.ReadInt32(),
                Read = new PoseReader.Result
                {
                    FrameRate = from.ReadSingle(), Root = Take<RootPose>(from), Bones = Take<System.Numerics.Vector3>(from),
                    LeftBall = Take<System.Numerics.Vector3>(from), RightBall = Take<System.Numerics.Vector3>(from), Chest = Take<System.Numerics.Vector3>(from), Poses = Take<float>(from),
                },
            };
        }

        static void Put<T>(BinaryWriter to, T[] values) where T : unmanaged
        {
            to.Write(values.Length);
            to.Write(MemoryMarshal.AsBytes(values.AsSpan()));
        }

        static T[] Take<T>(BinaryReader from) where T : unmanaged
        {
            var values = new T[from.ReadInt32()];
            Span<byte> bytes = MemoryMarshal.AsBytes(values.AsSpan());
            if (from.Read(bytes) != bytes.Length) throw new EndOfStreamException();
            return values;
        }
    }

    /// <summary>Cache of a source, stored in a folder next to it that Unity does not import.</summary>
    public sealed class PieceStore
    {
        readonly string _folder;

        public PieceStore(MotionSource source)
        {
            string path = AssetDatabase.GetAssetPath(source);
            if (path.Length == 0) throw new InvalidOperationException("Save the source as an asset first.");
            _folder = $"{System.IO.Path.GetDirectoryName(path)}/{source.name} Pieces~";
        }

        public static bool IsGone(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return path.Length == 0 || !File.Exists(path);
        }

        public Dictionary<string, List<ClipPiece>> Load()
        {
            var found = new Dictionary<string, List<ClipPiece>>();
            if (!Directory.Exists(_folder)) return found;
            foreach (string file in Directory.GetFiles(_folder, "*.motionclip"))
            {
                using var from = new BinaryReader(File.OpenRead(file));
                if (!(ClipPiece.From(from) is { } piece)) continue;
                if (!found.TryGetValue(piece.Guid, out List<ClipPiece>? same)) found[piece.Guid] = same = new List<ClipPiece>();
                same.Add(piece);
            }
            foreach (List<ClipPiece> same in found.Values) same.Sort((a, b) => a.Order.CompareTo(b.Order));
            return found;
        }

        /// <summary>Hashes of all cached files, read without loading the samples.</summary>
        public Dictionary<string, (string stamp, string notes)> Stamps()
        {
            var stamps = new Dictionary<string, (string, string)>();
            if (!Directory.Exists(_folder)) return stamps;
            foreach (string file in Directory.GetFiles(_folder, "*-0.motionclip"))
            {
                using var from = new BinaryReader(File.OpenRead(file));
                if (from.ReadInt32() != ClipPiece.Version) continue;
                string guid = from.ReadString();
                from.ReadString();
                from.ReadString();
                stamps[guid] = (from.ReadString(), from.ReadString());
            }
            return stamps;
        }

        /// <summary>Cached clips whose source files no longer exist: GUID and last path.</summary>
        public List<(string guid, string path)> Gone()
        {
            var gone = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (Directory.Exists(_folder))
                foreach (string file in Directory.GetFiles(_folder, "*.motionclip"))
                {
                    if (!IsGone(System.IO.Path.GetFileName(file).Split('-')[0])) continue;
                    using var from = new BinaryReader(File.OpenRead(file));
                    if (from.ReadInt32() != ClipPiece.Version) continue;
                    string guid = from.ReadString();
                    gone[from.ReadString()] = guid;
                }
            var list = new List<(string, string)>();
            foreach ((string path, string guid) in gone) list.Add((guid, path));
            return list;
        }

        public void Save(ClipPiece piece)
        {
            Directory.CreateDirectory(_folder);
            string file = $"{_folder}/{piece.Guid}-{piece.Order}.motionclip";
            using (var to = new BinaryWriter(File.Create(file + ".part"))) piece.Write(to);
            if (File.Exists(file)) File.Delete(file);
            File.Move(file + ".part", file);
        }

        /// <summary>Removes the clips of a file from the cache. They are not included in the next bake.</summary>
        public void Remove(string guid)
        {
            if (!Directory.Exists(_folder)) return;
            foreach (string file in Directory.GetFiles(_folder, guid + "-*.motionclip")) File.Delete(file);
        }
    }
}
