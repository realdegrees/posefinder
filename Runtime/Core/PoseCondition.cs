#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Condition under which one of several poses is used.</summary>
    public struct PoseCondition
    {
        /// <summary>Speed in metres per second from which the pose is used. Once it is in use, the speed has to fall below half of this value. 0 disables the condition.</summary>
        public float MinSpeed;
        /// <summary>The pose is used while the search is limited to frames with one of these tags. 0 disables the condition.</summary>
        public ulong AnyTag;
        /// <summary>The condition is never met, for example because its tag does not exist.</summary>
        public bool Never;

        /// <summary>Index of the last condition that is met, or -1.</summary>
        /// <param name="requested">Filter of the pose search.</param>
        /// <param name="moving">One bit per condition whose speed was reached in the last call. Conditions are limited to 64.</param>
        public static int Select(ReadOnlySpan<PoseCondition> conditions, float speed, in TagFilter requested, ref ulong moving)
        {
            int selected = -1;
            for (int i = 0; i < conditions.Length; i++)
            {
                PoseCondition condition = conditions[i];
                ulong bit = 1UL << i;
                bool fast = condition.MinSpeed <= 0f || speed > ((moving & bit) != 0 ? condition.MinSpeed * 0.5f : condition.MinSpeed);
                moving = fast ? moving | bit : moving & ~bit;
                if (fast && !condition.Never && (condition.AnyTag == 0 || Requests(requested, condition.AnyTag))) selected = i;
            }
            return selected;
        }

        /// <summary>Whether every frame that passes the filter has one of the tags.</summary>
        static bool Requests(in TagFilter filter, ulong tags) => (filter.All & tags) != 0 || filter.Any != 0 && (filter.Any & ~tags) == 0;
    }
}
