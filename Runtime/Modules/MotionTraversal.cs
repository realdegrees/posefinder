#nullable enable
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Module for vaults and climbs. The game detects an obstacle and calls <see cref="Begin"/>. The module selects the move and the clip from a <see
    /// cref="TraversalSet"/>, plays the clip along a path that is fitted to the obstacle, and leaves the arms it needs to the move.</summary>
    [AddComponentMenu("Posefinder/Motion Traversal")]
    public sealed class MotionTraversal : MotionModule
    {
        [Tooltip("The moves of the character and the obstacles they are used for.")]
        [SerializeField] TraversalSet? _moves;

        TraversalHistory _last;
        bool _usesHands;

        /// <summary>Runs after the jumps, which can end a move, and before the pose layer, which then knows which hands are free.</summary>
        public override int Order => -5;

        public TraversalSet? Moves { get => _moves; set => _moves = value; }

        /// <summary>Plays the move for an obstacle. Returns false if none supports it. <see cref="MotionCharacter.IsPlaying"/> is true until the move is
        /// complete.</summary>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="leave">Exit speed in metres per second.</param>
        /// <param name="pace">Whether the clip or the game moves the root during the clip.</param>
        /// <param name="free">The hands that can touch the obstacle. The pose layer continues to control the arms that the move does not use, for example an arm that
        /// carries an object. If no move supports the free hands, the method returns false.</param>
        /// <param name="airborne">Whether the character is airborne and catches the edge. The clip then starts at the height of the character below the edge.</param>
        public bool Begin(Obstacle wall, float speed, float leave, PathTiming pace = PathTiming.Clip, Hands free = Hands.Both, bool airborne = false)
        {
            if (_moves == null || Character == null || Character.Matcher is not { Clip: >= 0 } matcher) return false;
            if (!_moves.TryPlan(transform.ToRootPose(), wall, speed, leave, matcher.NearestFrame, matcher.Scale, out TraversalPlan plan, free, airborne, _last)) return false;
            _last = _last.Then(plan.Clip);
            Character.Play(plan.First, plan.Last, plan.Path, pace);
            Use(plan.Hands);
            return true;
        }

        protected override void BeforeSearch(float deltaTime)
        {
            if (_usesHands && !Character.IsPlaying) Use(Hands.None);
        }

        protected override void OnDisable()
        {
            if (_usesHands) Use(Hands.None);
            base.OnDisable();
        }

        void Use(Hands hands)
        {
            _usesHands = hands != Hands.None;
            if (Character.Module<MotionPoseLayer>() is { } layer) layer.UsedHands = hands;
        }
    }
}
