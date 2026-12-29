#nullable enable
using System;
using UnityEngine;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Additional rotation of the torso in degrees, relative to the facing of the character. It is distributed over the spine; the head keeps its
    /// direction, and hands that are stabilized keep their path.</summary>
    [Serializable]
    public struct TorsoOffset : IEquatable<TorsoOffset>
    {
        [Tooltip("Rotation about the vertical axis in degrees, positive to the right.")]
        public float Yaw;
        [Tooltip("Lean in degrees, positive to the front.")]
        public float Pitch;
        [Tooltip("Lean in degrees, positive to the right.")]
        public float Roll;

        public TorsoOffset(float yaw, float pitch = 0f, float roll = 0f) => (Yaw, Pitch, Roll) = (yaw, pitch, roll);

        public static TorsoOffset operator +(TorsoOffset a, TorsoOffset b) => new(a.Yaw + b.Yaw, a.Pitch + b.Pitch, a.Roll + b.Roll);

        internal bool IsZero => Yaw == 0f && Pitch == 0f && Roll == 0f;
        internal Quaternion Rotation => Quaternion.AngleAxis(Yaw, Vector3.up) * Quaternion.AngleAxis(Pitch, Vector3.right) * Quaternion.AngleAxis(-Roll, Vector3.forward);

        public bool Equals(TorsoOffset other) => Yaw == other.Yaw && Pitch == other.Pitch && Roll == other.Roll;
    }

    /// <summary>The playables a <see cref="MotionModule"/> inserts into the graph of its character. Either may be left empty. The last input of each receives the
    /// pose, all other inputs belong to the module.</summary>
    public struct ModulePlayables
    {
        /// <summary>Runs on the matched pose, before the feet are locked to the ground.</summary>
        public Playable BeforeFootLocking;
        /// <summary>Runs on the final pose.</summary>
        public Playable AfterFootLocking;
    }

    /// <summary>
    /// Base class of components that extend a <see cref="MotionCharacter"/>. A module registers itself while it is enabled. It can read and change the state of
    /// the character before and after the pose search, insert animation jobs into its graph and rotate the torso. <see cref="MotionPoseLayer"/> is a module.
    /// </summary>
    [RequireComponent(typeof(MotionCharacter))]
    public abstract class MotionModule : MonoBehaviour
    {
        /// <summary>The character this module belongs to. Available from <see cref="OnAttach"/> on.</summary>
        public MotionCharacter Character { get; private set; } = null!;

        /// <summary>Modules run in ascending order, those with the same value in the order in which they were enabled. Pose layering is at 0.</summary>
        public virtual int Order => 0;

        /// <summary>Rotation this module adds to the torso. The offsets of all modules and of <see cref="MotionCharacter.TorsoOffset"/> are summed.</summary>
        public TorsoOffset TorsoOffset { get; protected set; }

        internal ModulePlayables Playables;
        internal bool IsAttached;
        /// <summary>It applies the torso offset itself. Otherwise the character does so before the feet are locked.</summary>
        internal virtual bool AppliesTorsoOffset => false;

        protected virtual void OnEnable()
        {
            Character = GetComponent<MotionCharacter>();
            Character.Add(this);
        }

        protected virtual void OnDisable()
        {
            if (Character != null) Character.Remove(this);
        }

        /// <summary>The graph of the character exists. Returns the playables to insert; the character connects them and destroys them again.</summary>
        protected internal virtual ModulePlayables OnAttach(PlayableGraph graph) => default;
        /// <summary>The playables of this module were destroyed. Native memory of their jobs can be released.</summary>
        protected internal virtual void OnDetach() { }
        /// <summary>Called in every step before the pose search, on the main thread.</summary>
        protected internal virtual void BeforeSearch(float deltaTime) { }
        /// <summary>Called after the pose search and before the animation jobs run, on the main thread. Not called in steps without a new pose.</summary>
        protected internal virtual void AfterSearch() { }
        /// <summary>The character was moved without continuity. State that depends on earlier steps has to be reset.</summary>
        protected internal virtual void OnTeleported() { }
        /// <summary>The character was not updated for some time, as while it was not visible.</summary>
        protected internal virtual void OnResumed(float seconds) { }

        /// <summary>Draws the corrections of this module. Called once per frame while a <see cref="MotionDebugView"/> with the layer
        /// <see cref="MotionDebugLayers.Modules"/> is enabled on the character.</summary>
        protected internal virtual void OnDrawDebug(MotionDebugDraw draw) { }

        /// <summary>Calls <see cref="OnAttach"/> again, after a change that needs other playables.</summary>
        protected void Reattach()
        {
            if (IsAttached) Character.Reattach(this);
        }
    }
}
