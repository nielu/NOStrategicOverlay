using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public enum AdvisorStep { None, ReadMission, Goals, Read, Geography, Plan }

    public struct AdvisorWork
    {
        public AdvisorStep Step;
        /// <summary>Index of the side, 0 for ReadMission.</summary>
        public int Side;
    }

    /// <summary>
    /// The steps of one tick, one for each frame: the mission, every side's goals, then side by side the
    /// reading, the geography and the plan. Times in seconds.
    /// </summary>
    public class AdvisorSchedule
    {
        /// <summary>For the mission to put its units in the world.</summary>
        public const float FirstDelay = 5f;
        public const float MinimumTick = 10f;

        private readonly Queue<AdvisorWork> queue = new Queue<AdvisorWork>();
        private float? next;

        /// <summary>Call once a frame. After ReadMission, SetSides says what else there is to do.</summary>
        public AdvisorWork Next(float now, float tickSeconds)
        {
            if (queue.Count > 0)
                return queue.Dequeue();
            next = next ?? now + FirstDelay;
            if (now < next.Value)
                return default(AdvisorWork);
            next = now + Math.Max(MinimumTick, tickSeconds);
            return new AdvisorWork { Step = AdvisorStep.ReadMission };
        }

        public void SetSides(int count)
        {
            queue.Clear();
            for (var side = 0; side < count; side++)
                Add(AdvisorStep.Goals, side);
            for (var side = 0; side < count; side++)
            {
                Add(AdvisorStep.Read, side);
                Add(AdvisorStep.Geography, side);
                Add(AdvisorStep.Plan, side);
            }
        }

        public void Reset()
        {
            queue.Clear();
            next = null;
        }

        private void Add(AdvisorStep step, int side)
        {
            queue.Enqueue(new AdvisorWork { Step = step, Side = side });
        }
    }

    /// <summary>Tells when what the advisor remembers no longer applies.</summary>
    public class AdvisorSession
    {
        private object mission;
        private double startTime;
        private string side;
        private float lastNow;

        /// <summary>
        /// True for another mission, a restarted one, or the host on another side. A host without a side
        /// keeps what there is.
        /// </summary>
        public bool Restarts(object currentMission, double currentStart, string localSide, float now)
        {
            var restarts = !ReferenceEquals(mission, currentMission) || startTime != currentStart || now < lastNow
                || (side != null && localSide != null && side != localSide);
            if (restarts)
                side = null;
            mission = currentMission;
            startTime = currentStart;
            lastNow = now;
            side = localSide ?? side;
            return restarts;
        }

        public void Reset()
        {
            mission = null;
            side = null;
        }
    }

    /// <summary>Every step's time once a mission, and after that only the slow ones.</summary>
    public class TimingLog
    {
        private const double Slow = 30;
        private readonly HashSet<string> logged = new HashSet<string>();

        public bool ShouldLog(string step, double milliseconds)
        {
            return logged.Add(step) || milliseconds > Slow;
        }

        public void Reset()
        {
            logged.Clear();
        }
    }

    public struct RearmWait
    {
        public MapPoint Position;
        public bool Served;
        public string Id;
    }

    /// <summary>A base or factory with destroyed buildings that can be rebuilt.</summary>
    public struct DamagedSite
    {
        public string Id;
        public MapPoint Position;
        public int Count;
        /// <summary>The destroyed buildings.</summary>
        public List<string> Ids;
    }

    public static class SupportNeeds
    {
        /// <summary>Starts the id of a group of waiting units that is at no site.</summary>
        public const string FieldPrefix = "field:";
        /// <summary>This many waiting or destroyed is as urgent as it gets.</summary>
        private const float Full = 5f;

        public static List<SupportNeed> From(
            IEnumerable<RearmWait> rearm, IEnumerable<DamagedSite> damaged, IEnumerable<MissionSite> sites,
            string faction, float radius)
        {
            var own = sites.Where(s => s.Owner == faction).ToList();
            var waiting = new Dictionary<string, SupportNeed>();
            var order = new List<SupportNeed>();
            foreach (var unit in rearm)
            {
                var site = own.OrderBy(s => Distance(s.Position, unit.Position))
                    .FirstOrDefault(s => Distance(s.Position, unit.Position) <= radius);
                var id = site != null ? site.Id : string.Format(
                    CultureInfo.InvariantCulture, FieldPrefix + "{0}:{1}",
                    Math.Floor(unit.Position.X / radius), Math.Floor(unit.Position.Z / radius));
                SupportNeed need;
                if (!waiting.TryGetValue(id, out need))
                {
                    need = new SupportNeed
                    {
                        Kind = OperationKind.Rearm, TargetId = id,
                        Position = site != null ? site.Position : unit.Position
                    };
                    waiting.Add(id, need);
                    order.Add(need);
                }
                need.Urgency = Math.Min(1f, need.Urgency + (unit.Served ? 0.5f : 1f) / Full);
                if (unit.Id != null)
                    need.Members.Add(unit.Id);
            }
            foreach (var site in damaged.Where(d => d.Count > 0))
            {
                order.Add(new SupportNeed
                {
                    Kind = OperationKind.Repair, TargetId = site.Id, Position = site.Position,
                    Urgency = Math.Min(1f, site.Count / Full),
                    Members = site.Ids ?? new List<string>()
                });
            }
            return order;
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }
    }

    /// <summary>How a plan is put into short words.</summary>
    public static class PlanView
    {
        public const int MaxRows = 5;

        public static string Label(OperationKind kind)
        {
            switch (kind)
            {
                case OperationKind.Capture: return "ATTACK";
                case OperationKind.SuppressAirDefence: return "DEAD";
                default: return kind.ToString().ToUpperInvariant();
            }
        }

        public static string Label(Phase phase)
        {
            return phase.ToString().ToUpperInvariant();
        }

        public static string Label(Stance stance)
        {
            return stance.ToString().ToUpperInvariant();
        }

        /// <summary>The first few operations; the main attack is never the one left out.</summary>
        public static List<Operation> Shown(Plan plan)
        {
            var shown = plan.Operations.Take(MaxRows).ToList();
            if (plan.MainAttack != null && !shown.Contains(plan.MainAttack))
                shown[shown.Count - 1] = plan.MainAttack;
            return shown;
        }

        /// <summary>"3/5", or "" for what needs no vehicles.</summary>
        public static string Strength(Operation operation)
        {
            return operation.UnitsNeeded > 0 ? operation.Units.Count + "/" + operation.UnitsNeeded : "";
        }

        public static string State(Operation operation)
        {
            return (Label(operation.Phase) + " " + Strength(operation)).TrimEnd();
        }
    }

    /// <summary>Something of the plan to show on the map.</summary>
    public class CommandMark
    {
        public string TargetId;
        public MapPoint Position;
        public string Word;
        public string Value = "";
        /// <summary>Of the target, for a mark that has no tag to go on.</summary>
        public string Name;
        public OperationKind Kind;
        public bool Assembly;
    }

    public static class CommandMarks
    {
        /// <summary>A mark goes on a tag this close to it (metres).</summary>
        private const float SameSite = 1000f;

        /// <summary>
        /// Targets and assembly points of the shown operations. Rearm and repair have chips of their own
        /// already.
        /// </summary>
        public static List<CommandMark> From(Plan plan, Func<string, MapPoint, string> name, string prefix)
        {
            var marks = new List<CommandMark>();
            foreach (var operation in PlanView.Shown(plan))
            {
                if (operation.Kind == OperationKind.Rearm || operation.Kind == OperationKind.Repair)
                    continue;
                marks.Add(new CommandMark
                {
                    TargetId = operation.TargetId, Position = operation.Position, Kind = operation.Kind,
                    Word = prefix + PlanView.Label(operation.Kind), Value = PlanView.Strength(operation),
                    Name = name(operation.TargetId, operation.Position)
                });
                if (operation.Assembly.HasValue
                    && (operation.Phase == Phase.Gather || operation.Phase == Phase.Recon
                        || operation.Phase == Phase.Suppress || operation.Phase == Phase.Prepare))
                {
                    marks.Add(new CommandMark
                    {
                        TargetId = operation.TargetId, Position = operation.Assembly.Value, Kind = operation.Kind,
                        Word = prefix + PlanView.Label(Phase.Gather), Name = "Assembly", Assembly = true
                    });
                }
            }
            return marks;
        }

        /// <summary>
        /// Puts each mark on its target's tag, or on one beside it; an assembly point, and a target with no
        /// tag near, gets a label of its own.
        /// </summary>
        public static void Apply(List<SiteLabel> labels, IEnumerable<CommandMark> marks)
        {
            var real = labels.Count;
            var added = 0;
            foreach (var mark in marks)
            {
                SiteLabel label = null;
                if (!mark.Assembly)
                {
                    var near = labels.Take(real).ToList();
                    label = near.FirstOrDefault(l => l.Id == mark.TargetId)
                        ?? near.Where(l => Distance(l.Position, mark.Position) <= SameSite)
                            .OrderBy(l => Distance(l.Position, mark.Position)).FirstOrDefault()
                        ?? labels.Skip(real).FirstOrDefault(l => l.Id == "command:" + mark.TargetId);
                }
                if (label == null)
                {
                    label = new SiteLabel
                    {
                        Id = mark.Assembly ? "command:assembly:" + added++ : "command:" + mark.TargetId,
                        Kind = SiteKind.Field, Side = Side.Neutral, Name = mark.Name, Position = mark.Position,
                        Text = mark.Name, GivesWay = mark.Assembly, Priority = mark.Assembly ? -1 : 1
                    };
                    labels.Add(label);
                }
                label.Commands.Add(new Chip
                {
                    Style = ChipStyle.Command, Icon = IconOf(mark.Kind), Word = mark.Word, Value = mark.Value
                });
            }
        }

        private static Glyph IconOf(OperationKind kind)
        {
            switch (kind)
            {
                case OperationKind.Defend: return Glyph.Shield;
                case OperationKind.Capture: return Glyph.Flag;
                default: return Glyph.Objective;
            }
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }
    }

    /// <summary>A plan for the log.</summary>
    public static class PlanLog
    {
        /// <summary>What has to differ for a plan to be worth writing again: not the scores.</summary>
        public static string Signature(Plan plan)
        {
            var operations = plan.Operations
                .Select(o => o.Key + " " + o.Phase + " " + o.Units.Count + "/" + o.UnitsNeeded)
                .OrderBy(s => s, StringComparer.Ordinal);
            var decisions = plan.Decisions
                .Select(d => d.Kind + " " + d.TargetId + " " + d.Verdict + " "
                    + new string(d.Reason.Where(c => !char.IsDigit(c)).ToArray()))
                .OrderBy(s => s, StringComparer.Ordinal);
            var air = plan.Air.Missions.Select(m => m.Key + " " + m.Aircraft.Count + "/" + m.Wanted)
                .Concat(plan.Air.Tasks.Select(t => t.Key));
            return plan.Stance + "\n" + string.Join("\n", operations) + "\n" + string.Join("\n", decisions)
                + "\n" + string.Join("\n", air);
        }

        public static List<string> Lines(Plan plan, string faction, Func<string, MapPoint?, string> name)
        {
            var lines = new List<string>
            {
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} t={1:0} stance={2} balance={3:0.00} reserve={4} garrisons={5}",
                    faction, plan.Time, plan.Stance, plan.Balance, plan.Reserve.Count, plan.Garrisons.Count)
            };
            foreach (var operation in plan.Operations)
            {
                lines.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "  {0} {1} [{2}] {3} strength {4:0.00} of {5:0.00} to {6:0.00} | {7}",
                    operation.Kind, name(operation.TargetId, operation.Position), operation.TargetId,
                    PlanView.State(operation), operation.Assigned.AntiArmour, operation.Minimum, operation.Desired,
                    operation.Score));
            }
            foreach (var mission in plan.Air.Missions)
            {
                var spawns = plan.Air.Spawns.Where(s => s.MissionKey == mission.Key).Select(s => s.Type).ToArray();
                lines.Add("  air " + mission.Kind + " " + name(mission.TargetId, mission.Position) + " "
                    + mission.Aircraft.Count + "/" + mission.Wanted
                    + (spawns.Length == 0 ? "" : ", put up " + string.Join(", ", spawns)));
            }
            foreach (var task in plan.Air.Tasks)
                lines.Add("  task " + task.Kind + " " + name(task.TargetId, task.Position) + " [" + task.TargetId + "]");
            // Those blocked before they could be scored have nothing to tell apart but the target.
            Func<Decision, bool> unscored = d => d.Verdict == Verdict.Blocked && d.Score.Cost == 0f;
            foreach (var decision in plan.Decisions.Where(d => !unscored(d)))
                lines.Add("  " + decision);
            foreach (var group in plan.Decisions.Where(unscored).GroupBy(d => new { d.Kind, d.Reason }))
            {
                lines.Add("  Blocked " + group.Key.Kind + " x" + group.Count() + ": " + group.Key.Reason + ": "
                    + string.Join(", ", group.Select(d => d.TargetId)));
            }
            return lines;
        }
    }
}
