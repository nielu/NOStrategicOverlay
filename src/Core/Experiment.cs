using System;
using System.Collections.Generic;

// The order-holding experiment. To remove it, delete this file, its tests, src/Plugin/Experiment*.cs
// and the two calls in Plugin.cs and OverlayHelper.cs.
namespace NOStrategicOverlay.Core
{
    public enum ExperimentAction
    {
        Hold,
        Plain,
        Release
    }

    public enum OrderMethod
    {
        /// <summary>The order, plus stopping the unit's own re-targeting.</summary>
        Hold,
        /// <summary>The order alone: the control group.</summary>
        Plain
    }

    public enum OrderStatus
    {
        Moving,
        Arrived,
        Stopped,
        Replaced,
        Ignored
    }

    /// <summary>What a press gives a unit: a place to go, the one target it may fire on, or none at all.</summary>
    public enum StrikeOrder
    {
        Move,
        Restrict,
        HoldFire
    }

    public enum SupplyAction
    {
        Release,
        HoldBack,
        Buy
    }

    public class OrderRecord
    {
        public OrderMethod Method { get; private set; }

        /// <summary>The unit's flag as it was before the experiment first touched it.</summary>
        public bool OriginalFlag { get; private set; }

        public bool Replaced { get; set; }

        /// <summary>What the flag should read while this order stands.</summary>
        public bool Flag
        {
            get { return Method != OrderMethod.Hold && OriginalFlag; }
        }

        /// <summary>What a ship's hold-position flag should read while this order stands.</summary>
        public bool ShipHold
        {
            get { return Method == OrderMethod.Hold || OriginalFlag; }
        }

        public static OrderRecord Next(OrderRecord previous, OrderMethod method, bool currentFlag)
        {
            return new OrderRecord
            {
                Method = method,
                OriginalFlag = previous != null ? previous.OriginalFlag : currentFlag
            };
        }
    }

    public static class ExperimentRules
    {
        private const float SameSpot = 1f;
        private const float StandingSpeed = 1f;

        public static ExperimentAction ActionFor(bool shift, bool ctrl)
        {
            if (ctrl)
                return ExperimentAction.Release;
            return shift ? ExperimentAction.Plain : ExperimentAction.Hold;
        }

        public static StrikeOrder StrikeOrderFor(ExperimentAction action, bool hasFireControl,
            bool enemyUnderCursor)
        {
            if (!hasFireControl)
                return StrikeOrder.Move;
            if (action == ExperimentAction.Plain)
                return StrikeOrder.HoldFire;
            return enemyUnderCursor ? StrikeOrder.Restrict : StrikeOrder.Move;
        }

        /// <summary>Shift wins over Ctrl, so that a slip of the fingers never spends funds.</summary>
        public static SupplyAction SupplyActionFor(bool shift, bool ctrl)
        {
            if (shift)
                return SupplyAction.HoldBack;
            return ctrl ? SupplyAction.Buy : SupplyAction.Release;
        }

        /// <summary>
        /// The index of the name after <paramref name="last"/> in an ordinally sorted list, round to the start;
        /// -1 in an empty one.
        /// </summary>
        public static int NextInCycle(IReadOnlyList<string> sorted, string last)
        {
            for (var i = 0; last != null && i < sorted.Count; i++)
            {
                if (string.CompareOrdinal(sorted[i], last) > 0)
                    return i;
            }
            return sorted.Count > 0 ? 0 : -1;
        }

        public static bool Due(float last, float now, float period)
        {
            return now - last >= period;
        }

        public static bool Clashes(int key, int toggleKey, int dumpKey)
        {
            return key == toggleKey || key == dumpKey;
        }

        public static float Distance(float x1, float z1, float x2, float z2)
        {
            var dx = x2 - x1;
            var dz = z2 - z1;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Whether the unit took the order: its destination is the point, or moved towards one.</summary>
        public static bool Accepted(float offOrdered, float movedFromBefore)
        {
            return offOrdered <= SameSpot || movedFromBefore > SameSpot;
        }

        public static OrderStatus Judge(bool accepted, bool replaced, float distance, float speed,
            float arriveRadius)
        {
            if (replaced)
                return OrderStatus.Replaced;
            if (!accepted)
                return OrderStatus.Ignored;
            if (Math.Abs(speed) >= StandingSpeed)
                return OrderStatus.Moving;
            return distance <= arriveRadius ? OrderStatus.Arrived : OrderStatus.Stopped;
        }

        /// <summary>
        /// The game's target score (CombatAI.ChooseHQTarget), but zero for what is beyond contact range or
        /// cannot be attacked.
        /// </summary>
        public static float ContactScore(float opportunity, float threat, float range, float weaponRange,
            float contactRange)
        {
            if (range > contactRange || opportunity <= 0f)
                return 0f;
            var score = opportunity * (1f + threat) / range;
            return range > weaponRange * 1.2f ? score * 0.5f : score;
        }

        /// <summary>An aircraft sent to a point leaves alone what is too far to be a fight it is in.</summary>
        public static bool DropTarget(bool hasTarget, float distance, float contactRange)
        {
            return hasTarget && distance > contactRange;
        }
    }
}
