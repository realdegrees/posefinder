#nullable enable
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Updates several characters together and batches their pose searches. Characters without a group are updated by a shared internal group. An own group
    /// is only required for a custom update order: disable <see cref="Automatic"/>, add the characters and call <see cref="Step"/>.</summary>
    [DefaultExecutionOrder(1000)]
    [AddComponentMenu("Posefinder/Motion Group")]
    public sealed class MotionGroup : MonoBehaviour
    {
        [SerializeField] List<MotionCharacter> _characters = new List<MotionCharacter>();
        [Tooltip("Updates the characters once per frame, after the Update of other components. Disable it to call Step from code.")]
        [SerializeField] bool _automatic = true;

        static readonly ProfilerMarker Moving = new ProfilerMarker("MotionGroup.Begin"), Searching = new ProfilerMarker("MotionGroup.Search"),
            Handing = new ProfilerMarker("MotionGroup.End");

        static MotionGroup? _shared;

        SearchBatch? _batch;
        int _joined;

        public bool Automatic { get => _automatic; set => _automatic = value; }
        public IReadOnlyList<MotionCharacter> Characters => _characters;
        /// <summary>Number of searches in the last step.</summary>
        public int Searches { get; private set; }

        public void Add(MotionCharacter character)
        {
            character.Grouped = true;
            if (_shared != null && _shared != this) _shared._characters.Remove(character);
            if (_characters.Contains(character)) return;
            _characters.Add(character);
            character.Turn = _joined++;
        }

        public void Remove(MotionCharacter character) => _characters.Remove(character);

        /// <summary>Adds a character that belongs to no other group.</summary>
        internal static void Adopt(MotionCharacter character)
        {
            if (_shared == null) _shared = new GameObject("Motion Group") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<MotionGroup>();
            if (!_shared._characters.Contains(character)) _shared._characters.Add(character);
        }

        internal static void Drop(MotionCharacter character)
        {
            if (_shared != null) _shared._characters.Remove(character);
        }

        void Awake()
        {
            foreach (MotionCharacter character in _characters)
            {
                if (character == null) continue;
                character.Grouped = true;
                // Characters may have joined the shared group before this group was initialized.
                if (_shared != null && _shared != this) _shared._characters.Remove(character);
            }
        }

        void Update()
        {
            if (_automatic) Step(Time.deltaTime);
        }

        public void Step(float dt)
        {
            _batch ??= new SearchBatch();
            using (Moving.Auto())
                foreach (MotionCharacter character in _characters)
                    if (character.IsOn) character.Begin(dt, _batch);
            Searches = _batch.Count;
            using (Searching.Auto()) _batch.Run();
            using (Handing.Auto())
                foreach (MotionCharacter character in _characters)
                    if (character.IsOn) character.End(dt);
        }

        void OnDestroy() => _batch?.Dispose();
    }
}
