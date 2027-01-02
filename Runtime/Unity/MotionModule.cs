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

    /// <summary>The playables a <see cref="MotionModule"/> inserts into the graph of its character. Either may be left empty. One input of each
    /// receives the pose, all other inputs belong to the module. A clip among them needs <c>SetApplyFootIK(false)</c>, or the feet jump as soon as it has weight.
    /// </summary>
    public struct ModulePlayables
    {
        /// <summary>Runs on the matched pose, before the legs are moved to the foot targets.</summary>
        public Playable BeforeFeet;
        /// <summary>Runs on the final pose.</summary>
        public Playable AfterFeet;
        /// <summary>Index of the input that receives the pose, for example 0 for the base layer of a layer mixer. The last input by default.</summary>
        public int? PoseInput;
        /// <summary>The playable that receives the pose, for a module that inserts a chain of several playables: the first of the chain, while <see
        /// cref="BeforeFeet"/> or <see cref="AfterFeet"/> is its last. By default the inserted playable itself.</summary>
        public Playable Entry;
    }

    /// <summary>
    /// Base class of components that extend a <see cref="MotionCharacter"/>. A module registers itself while it is enabled. It can read and change the state of
    /// the character before and after the pose search, insert animation jobs into its graph and rotate the torso. The modules of this package use nothing else.
    /// </summary>
    [RequireComponent(typeof(MotionCharacter))]
    public abstract class MotionModule : MonoBehaviour
    {
        /// <summary>The character this module belongs to. Available from <see cref="OnAttach"/> on.</summary>
        public MotionCharacter Character { get; private set; } = null!;

        /// <summary>Modules run in ascending order, those with the same value in the order in which they were enabled. The modules of the package
        /// have the values -10 (airborne), -5 (traversal), 0 (pose layer), 10 (foot IK), 25 (flinch), 50 (hands) and 100 (head look).</summary>
        public virtual int Order => 0;

        /// <summary>Rotation this module adds to the torso. The offsets of all modules and of <see cref="MotionCharacter.TorsoOffset"/> are summed.</summary>
        public TorsoOffset TorsoOffset { get; protected set; }

        /// <summary>Share of the pose of the legs this module determines, for example with an own clip, from 0 to 1. The module blends its pose itself, the feet follow
        /// this share. At 1 no searches are executed and the rendered root is the simulated root. Afterwards the search continues from the rendered pose.</summary>
        /// <remarks>This and the following properties are evaluated after <see cref="BeforeSearch"/>.</remarks>
        public float PoseWeight { get; protected set; }
        /// <summary>Weights of the foot targets of the pose search, left and right. The weights of all modules are multiplied.</summary>
        public Vector2 FeetWeight { get; protected set; } = Vector2.one;
        /// <summary>Weight of the periodic vertical movement of the body. The weights of all modules are multiplied.</summary>
        public float BobWeight { get; protected set; } = 1f;
        /// <summary>Length of the steps relative to what stride warping selects. Shorter steps are faster, the speed stays the same. The values of all modules are multiplied. Requires
        /// stride warping.</summary>
        public float StepScale { get; protected set; } = 1f;
        /// <summary>Playback rate of the current clip for a movement without steps, for example a jump. While it has a value, the rendered root follows the simulated root
        /// instead of the clip, and the steps are not warped. Null by default. The value of the first module that has one is used.</summary>
        public float? ClipRate { get; protected set; }
        /// <summary>Tags of clips that the pose search does not select, because this module plays them with <see cref="MotionCharacter.Play"/>.</summary>
        public ulong ReservedTags { get; protected set; }

        internal ModulePlayables Playables;
        /// <summary>Whether the playables of this module are part of the graph.</summary>
        public bool IsAttached { get; internal set; }
        /// <summary>Whether this module applies the torso offset itself, see <see cref="PoseAccess.TorsoOffset"/>. Otherwise the character does so before the legs are
        /// moved to the foot targets.</summary>
        protected internal virtual bool AppliesTorsoOffset => false;
        /// <summary>Whether the module cannot be used with a <see cref="MotionCharacter.Rig"/>.</summary>
        protected internal virtual bool RequiresAnimator => false;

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

        /// <summary>Weight with which this module controls a bone, for the layer <see cref="MotionDebugLayers.LayerWeights"/>.</summary>
        protected internal virtual float WeightOf(Transform bone) => PoseWeight;
        /// <summary>Predicted time in seconds until the end of a movement through the air, or null. The debug view then draws the trajectory with the heights of <see
        /// cref="HeightAfter"/>.</summary>
        protected internal virtual float? FlightTime => null;
        /// <summary>Predicted change of the height of the character after a time in seconds.</summary>
        public virtual float HeightAfter(float time) => 0f;

        /// <summary>Calls <see cref="OnAttach"/> again, after a change that needs other playables.</summary>
        protected void Reattach()
        {
            if (IsAttached) Character.Reattach(this);
        }
    }
}
