#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Annotations of a clip, stored as JSON next to the clip file: <c>Run.fbx</c> uses <c>Run.motion.json</c>. All fields are optional. Times are in
    /// seconds.</summary>
    [Serializable]
    public sealed class ClipAnnotations
    {
        [Serializable]
        public struct Span
        {
            public float start, end;
        }

        [Serializable]
        public struct TagSpan
        {
            public string tag;
            public float start, end;
        }

        [Serializable]
        public struct Mark
        {
            public string name;
            public float time;
        }

        /// <summary>Whether <see cref="left"/> and <see cref="right"/> replace the detected foot contacts.</summary>
        public bool hasContacts;
        public Span[] left = Array.Empty<Span>();
        public Span[] right = Array.Empty<Span>();
        public TagSpan[] tags = Array.Empty<TagSpan>();
        public Mark[] events = Array.Empty<Mark>();
        /// <summary>Ranges the pose search does not select, for example the anticipation of a jump.</summary>
        public Span[] noEntry = Array.Empty<Span>();

        public static ClipAnnotations? Beside(string clipPath)
        {
            string path = PathBeside(clipPath);
            return File.Exists(path) ? JsonUtility.FromJson<ClipAnnotations>(File.ReadAllText(path)) : null;
        }

        public static string PathBeside(string clipPath) => Path.ChangeExtension(clipPath, ".motion.json");

        public void WriteBeside(string clipPath) => File.WriteAllText(PathBeside(clipPath), JsonUtility.ToJson(this, true));
    }
}
