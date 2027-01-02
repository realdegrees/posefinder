#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Traversal moves of a game and the obstacles they are used for. <see cref="MotionTraversal"/> plays them.</summary>
    [CreateAssetMenu(menuName = "Posefinder/Traversal Set", fileName = "Traversal Set")]
    public sealed class TraversalSet : ScriptableObject
    {
        [Tooltip("Motion Database that contains the traversal clips. It has to be the database of the character.")]
        [SerializeField] MotionDatabase? _database;
        [SerializeField] List<TraversalMove> _moves = new List<TraversalMove>();
        [Tooltip("Cost of playing the same motion as the last time, and half of it for the one before. A move with several motions then varies, but only if another one fits about as well. "
            + "0 always plays the best fitting clip. A high value selects clips that start with a visible change of the pose.")]
        [SerializeField, Min(0f)] float _repetitionCost = TraversalPlanner.Repetition;

        [Tooltip("Limits within which a clip is played faster or slower, so that the character keeps its speed however far from the obstacle it starts.")]
        [SerializeField] PathPaceSettings _pace = PathPaceSettings.Default;

        TraversalPlanner? _climbing;

        public MotionDatabase? Database { get => _database; set { _database = value; Changed(); } }
        public List<TraversalMove> Moves => _moves;
        /// <summary>Cost of repeating the last motion. 0 always plays the best fitting clip.</summary>
        public float RepetitionCost { get => _repetitionCost; set => _repetitionCost = Mathf.Max(0f, value); }

        /// <summary>Limits within which a clip is played faster or slower to keep the speed of the character.</summary>
        public PathPaceSettings Pace { get => _pace; set => _pace = value; }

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

        /// <summary>Selects the move with which an airborne character catches an edge, or null if none supports it. The result is identical on all machines.</summary>
        /// <param name="above">Height of the edge above the feet in metres.</param>
        /// <param name="height">Height above the ground behind the obstacle in metres.</param>
        public TraversalMove? PickInAir(float above, float height, float depth, float speed, Hands free = Hands.Both) => Ready?.PickInAir(above, height, depth, speed, free);

        /// <summary>Selects the move and the clip for an obstacle and fits the path of the clip to it. Returns false if no move supports the obstacle.</summary>
        /// <param name="body">The simulated root of the character.</param>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="leave">Exit speed in metres per second.</param>
        /// <param name="shown">The frame of the database that is currently shown, see <see cref="Matcher.NearestFrame"/>.</param>
        /// <param name="size">Size of the character, see <see cref="Matcher.Scale"/>.</param>
        /// <param name="free">The hands that can touch the obstacle.</param>
        /// <param name="airborne">Whether the character is airborne and catches the edge. The clip then starts at the height of the character below the edge.</param>
        /// <param name="history">The last clips of this character.</param>
        public bool TryPlan(RootPose body, Obstacle wall, float speed, float leave, int shown, float size, out TraversalPlan plan, Hands free = Hands.Both, bool airborne = false, in TraversalHistory history = default)
        {
            plan = default;
            return Ready is { } climbing && climbing.TryPlan(body, wall, speed, leave, shown, size, out plan, free, airborne, history, _repetitionCost, _pace);
        }
    }
}
