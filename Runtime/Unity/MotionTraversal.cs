#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Traversal moves of a game and the obstacles they are used for. <see cref="Pick"/> selects the move for an obstacle, <see cref="Begin"/> plays
    /// it.</summary>
    [CreateAssetMenu(menuName = "Posefinder/Motion Traversal", fileName = "MotionTraversal")]
    public sealed class MotionTraversal : ScriptableObject
    {
        [Tooltip("Motion Database that contains the traversal clips. It has to be the database of the character.")]
        [SerializeField] MotionDatabase? _database;
        [SerializeField] List<TraversalMove> _moves = new List<TraversalMove>();

        TraversalPlanner? _climbing;

        public MotionDatabase? Database { get => _database; set { _database = value; Changed(); } }
        public List<TraversalMove> Moves => _moves;

        /// <summary>Has to be called after moves were changed by code. The inspector calls it automatically.</summary>
        public void Changed() => _climbing = null;

        void OnValidate() => Changed();
        void OnDisable() => Changed();

        TraversalPlanner? Ready
        {
            get
            {
                if (_climbing == null && _database != null && _database.IsBaked) _climbing = new TraversalPlanner(_database.Data, _moves);
                return _climbing;
            }
        }

        /// <summary>Selects the move for an obstacle, or null if none supports it. The result is identical on all machines.</summary>
        /// <param name="height">Height above the ground in front of the obstacle in metres.</param>
        /// <param name="depth">Depth of the obstacle in metres.</param>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="free">The hands that can touch the obstacle. Moves that need another hand are not selected.</param>
        public TraversalMove? Pick(float height, float depth, float speed, Hands free = Hands.Both) => Ready?.Pick(height, depth, speed, free);

        /// <summary>Plays the move for an obstacle. Returns false if none supports it. <see cref="MotionCharacter.IsPlaying"/> is true until the move is
        /// complete.</summary>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="leave">Exit speed in metres per second.</param>
        /// <param name="pace">Whether the clip or the game moves the root during the clip.</param>
        /// <param name="free">The hands that can touch the obstacle. The pose layer continues to control the arms that the move does not use, for example an arm that
        /// carries an object. If no move supports the free hands, the method returns false.</param>
        public bool Begin(MotionCharacter character, Obstacle wall, float speed, float leave, PathTiming pace = PathTiming.Clip, Hands free = Hands.Both)
        {
            Matcher? matcher = character.Matcher;
            if (matcher == null || matcher.Clip < 0 || Ready is not { } climbing || climbing.Pick(wall.Height, wall.Depth, speed, free) is not { } move) return false;
            TraversalPlan play = climbing.Fit(move, character.transform.ToRootPose(), wall, speed, leave, matcher.NearestFrame, matcher.Scale, free);
            character.Play(play.First, play.Last, play.Path, pace);
            if (character.PoseLayer != null) character.PoseLayer.UsedHands = play.Hands;
            return true;
        }
    }
}
