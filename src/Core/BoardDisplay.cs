using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>What a board looks like in the OBJ tab and on the map.</summary>
    public static class BoardDisplay
    {
        public static string Label(TaskType type)
        {
            return PlanView.Label(KindOf(type));
        }

        /// <summary>"phase/phases xClaims distance", or how a closed task ended.</summary>
        public static string Detail(TaskView task, string distance)
        {
            if (!CanClaim(task))
                return task.State == TaskState.Done ? "DONE" : "FAILED";
            var parts = new[]
            {
                task.PhaseCount > 0 ? task.PhaseStep + "/" + task.PhaseCount : null,
                task.Claims > 0 ? "x" + task.Claims : null,
                distance
            };
            return string.Join(" ", parts.Where(p => !string.IsNullOrEmpty(p)).ToArray());
        }

        public static bool CanClaim(TaskView task)
        {
            return task.State == TaskState.Open || task.State == TaskState.Claimed;
        }

        /// <summary>At most this many, in the board's order, keeping the player's own.</summary>
        public static List<TaskView> Shown(BoardView board, int max)
        {
            var mine = board.Tasks.Count(t => t.Mine);
            var others = max - mine;
            var shown = board.Tasks.Where(t => t.Mine || others-- > 0).Take(max).ToList();
            // A SEAD goes right under what it covers.
            foreach (var sead in shown.Where(t => t.Type == TaskType.Sead && t.Link != 0).ToList())
            {
                if (!shown.Any(t => t.Id == sead.Link))
                    continue;
                shown.Remove(sead);
                shown.Insert(shown.FindIndex(t => t.Id == sead.Link) + 1, sead);
            }
            return shown;
        }

        /// <summary>The type, marked if it is the SEAD of the row above.</summary>
        public static string RowLabel(TaskView task, IList<TaskView> shown)
        {
            var paired = task.Type == TaskType.Sead && shown.Any(t => t.Id == task.Link);
            return (paired ? "+" : "") + Label(task.Type);
        }

        /// <summary>Rearm and repair have chips of their own already.</summary>
        public static List<CommandMark> Marks(BoardView board, string prefix)
        {
            return board.Tasks
                .Where(t => CanClaim(t) && t.Type != TaskType.Rearm && t.Type != TaskType.Repair)
                .Select(t => new CommandMark
                {
                    TargetId = t.TargetId, Position = t.Position, Kind = KindOf(t.Type), Name = t.Name,
                    Word = prefix + Label(t.Type), Value = t.Needed > 0 ? t.Assigned + "/" + t.Needed : ""
                })
                .ToList();
        }

        private static OperationKind KindOf(TaskType type)
        {
            switch (type)
            {
                case TaskType.Capture: return OperationKind.Capture;
                case TaskType.Defend: return OperationKind.Defend;
                case TaskType.Dead: return OperationKind.SuppressAirDefence;
                case TaskType.Recon: return OperationKind.Recon;
                case TaskType.Rearm: return OperationKind.Rearm;
                case TaskType.Repair: return OperationKind.Repair;
                case TaskType.Cap: return OperationKind.Cap;
                case TaskType.Sead: return OperationKind.Sead;
                case TaskType.Nuke: return OperationKind.Nuke;
                default: return OperationKind.Strike;
            }
        }
    }
}
