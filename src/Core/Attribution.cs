using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>What the game rewards a player for, as far as tasks care.</summary>
    public enum RewardKind { Kill, Recon, Jamming, Supply, Repair, Capture, AirKill }

    /// <summary>Which tasks one of the game's rewards was earned toward.</summary>
    public static class Attribution
    {
        /// <summary>Metres from a task's position within which a reward counts for it.</summary>
        private const float Near = 2000f;
        private const float CaptureRange = 3000f;
        private const float DefendRange = 6000f;
        /// <summary>Also how close an aircraft has been to have looked (IntelOptions.LookRange).</summary>
        private const float LookRange = 4000f;
        /// <summary>An attacker shot down this close to what is covered.</summary>
        private const float CoverRange = 10000f;
        /// <summary>A base's buildings are spread out.</summary>
        private const float RepairRange = 3000f;

        /// <param name="targetId">Of the unit or base the reward was for, or null.</param>
        /// <param name="at">Where it happened, or null.</param>
        public static List<BoardTask> Match(
            IEnumerable<BoardTask> tasks, RewardKind kind, string targetId, MapPoint? at)
        {
            return tasks.Where(t => Serves(t, kind, targetId, at)).ToList();
        }

        private static bool Serves(BoardTask task, RewardKind kind, string targetId, MapPoint? at)
        {
            // An aircraft shot down is a kill like any other, except for air cover.
            if (task.Type == TaskType.Cap)
                return kind == RewardKind.AirKill && Within(task, at, CoverRange);
            if (kind == RewardKind.AirKill)
                kind = RewardKind.Kill;
            var member = targetId != null && task.Members.Contains(targetId);
            switch (task.Type)
            {
                // Strikes and suppressions have their targets named: a kill next to one is not on it.
                case TaskType.Strike:
                case TaskType.Dead:
                    return member && (kind == RewardKind.Kill || kind == RewardKind.Jamming);
                case TaskType.Nuke:
                    return member && kind == RewardKind.Kill;
                case TaskType.Capture:
                    return kind == RewardKind.Capture ? task.TargetId == targetId
                        : kind == RewardKind.Kill && Within(task, at, CaptureRange);
                case TaskType.Defend:
                    return (kind == RewardKind.Kill || kind == RewardKind.Jamming)
                        && (member || Within(task, at, DefendRange));
                case TaskType.Recon:
                    return kind == RewardKind.Recon && Within(task, at, LookRange);
                case TaskType.Rearm:
                    return kind == RewardKind.Supply && (member || Within(task, at, Near));
                case TaskType.Repair:
                    return kind == RewardKind.Repair && Within(task, at, RepairRange);
                default:
                    return false;
            }
        }

        private static bool Within(BoardTask task, MapPoint? at, float range)
        {
            return at.HasValue && Situation.Distance(task.Position, at.Value) <= range;
        }
    }
}
