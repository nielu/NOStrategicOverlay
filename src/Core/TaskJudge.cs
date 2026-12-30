using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public enum MemberState { Unknown, Alive, Destroyed }

    /// <summary>A task's member as it really is now.</summary>
    public struct MemberFact
    {
        public MemberState State;
        public MapPoint Position;
        /// <summary>Waiting for ammo.</summary>
        public bool Waiting;
        /// <summary>Destroyed, and a repair unit can bring it back.</summary>
        public bool Repairable;
        /// <summary>The side sees it now, so it knows where it is.</summary>
        public bool Seen;
        /// <summary>Destroyed by a nuclear weapon.</summary>
        public bool Nuked;
    }

    /// <summary>
    /// The host's game state, for judging tasks only: it is the truth, not what a side knows, so that a task
    /// is never taken for done because its target has merely dropped out of sight.
    /// </summary>
    public interface IGameFacts
    {
        /// <summary>The side whose tasks these are.</summary>
        string Side { get; }
        float Now { get; }
        MemberFact Member(string id);
        /// <summary>Faction of a base or factory, empty if nobody's, null if it is neither or unknown.</summary>
        string Owner(string siteId);
        /// <summary>When the side last looked at the site.</summary>
        float? LookedAt(string siteId);
    }

    public class JudgeOptions
    {
        public float DefendSeconds = 120f;
        /// <summary>A threat farther than this from what it threatened has gone.</summary>
        public float ThreatGoneDistance = 7000f;
        /// <summary>A member seen this far from its target, and no longer listed with it, has left it.</summary>
        public float LeftDistance = 3000f;
        /// <summary>An unfinished task that has left the plan is kept this long.</summary>
        public float KeepSeconds = 600f;
        /// <summary>This share of a nuclear target destroyed by nuclear weapons will do.</summary>
        public float NukeShare = 0.5f;
    }

    /// <summary>Says when a task is done or has failed. One per side and mission.</summary>
    public class TaskJudge
    {
        private readonly JudgeOptions options;
        /// <summary>Destroyed targets already counted as done: no second task is done by them.</summary>
        private readonly HashSet<string> spent = new HashSet<string>();

        public TaskJudge(JudgeOptions options)
        {
            this.options = options;
        }

        public TaskVerdict Judge(BoardTask task, IGameFacts facts)
        {
            switch (task.Type)
            {
                case TaskType.Capture:
                    return facts.Owner(task.TargetId) == facts.Side ? TaskVerdict.Done : TaskVerdict.Unmet;
                case TaskType.Strike:
                case TaskType.Dead:
                    return Destruction(task, facts);
                case TaskType.Defend:
                    return Defence(task, facts);
                case TaskType.Recon:
                    var looked = facts.LookedAt(task.TargetId);
                    return looked.HasValue && looked.Value > task.Since ? TaskVerdict.Done : TaskVerdict.Unmet;
                case TaskType.Rearm:
                    return Rearming(task, facts);
                case TaskType.Repair:
                    return Repairs(task, facts);
                case TaskType.Nuke:
                    return Nuclear(task, facts);
                case TaskType.Cap:
                    var owner = facts.Owner(task.TargetId);
                    if (owner != null && owner != facts.Side)
                        return TaskVerdict.Failed;
                    // No longer in the plan, and somebody shot an attacker down: the cover did its work.
                    return task.PlannedAt < facts.Now && task.Contributions.Count > 0
                        ? TaskVerdict.Done : TaskVerdict.Unmet;
                // A SEAD task is judged by the board, on what it covers.
                default:
                    return TaskVerdict.Unmet;
            }
        }

        /// <summary>
        /// Done when everything it has been listed with is destroyed, but for what has been seen to leave.
        /// </summary>
        private TaskVerdict Destruction(BoardTask task, IGameFacts facts)
        {
            // Only while it is in the plan: a target that moved as a whole has left nobody behind.
            if (task.ListedAt >= facts.Now)
            {
                task.Members.RemoveWhere(m =>
                {
                    if (task.Listing.Contains(m))
                        return false;
                    var member = facts.Member(m);
                    return member.State == MemberState.Alive && member.Seen
                        && Situation.Distance(member.Position, task.Position) > options.LeftDistance;
                });
            }
            // What stands again, rebuilt, can be destroyed again.
            spent.ExceptWith(task.Members.Where(m => facts.Member(m).State == MemberState.Alive));
            var states = task.Members.Select(m => facts.Member(m).State).ToList();
            task.SeenAlive |= states.Contains(MemberState.Alive);
            var destroyed = states.Count(s => s == MemberState.Destroyed);
            if (states.Count > 0 && destroyed == states.Count)
            {
                // Id 0 asks whether there is anything left to put up.
                if (task.Id == 0)
                    return TaskVerdict.Done;
                // Gone before the task was put up: that is no one's work.
                if ((!task.SeenAlive && !task.Untouched) || task.Members.All(spent.Contains))
                    return TaskVerdict.Unmet;
                spent.UnionWith(task.Members);
                return TaskVerdict.Done;
            }
            return destroyed > 0 && Recent(task, facts) ? TaskVerdict.Waiting : TaskVerdict.Unmet;
        }

        private TaskVerdict Defence(BoardTask task, IGameFacts facts)
        {
            var owner = facts.Owner(task.TargetId);
            if ((owner != null && owner != facts.Side) || facts.Member(task.TargetId).State == MemberState.Destroyed)
                return TaskVerdict.Failed;
            var threats = task.Members.Select(facts.Member).ToList();
            var gone = threats.Count > 0 && threats.All(t => t.State == MemberState.Destroyed
                || (t.State == MemberState.Alive
                    && Situation.Distance(t.Position, task.Position) > options.ThreatGoneDistance));
            if (task.Id == 0)
                return gone ? TaskVerdict.Done : TaskVerdict.Unmet;
            if (!gone)
            {
                task.GoneSince = null;
                return Recent(task, facts) ? TaskVerdict.Waiting : TaskVerdict.Unmet;
            }
            task.GoneSince = task.GoneSince ?? facts.Now;
            if (facts.Now - task.GoneSince.Value < options.DefendSeconds)
                return TaskVerdict.Waiting;
            // If nothing of it was destroyed it only drove past or away: nobody defended anything.
            return threats.Any(t => t.State == MemberState.Destroyed) ? TaskVerdict.Done : TaskVerdict.Unmet;
        }

        /// <summary>Done when none of them waits any more and at least one is alive to have been served.</summary>
        private static TaskVerdict Rearming(BoardTask task, IGameFacts facts)
        {
            // A batch that has all died is nobody's to serve: whoever waits now is.
            if (task.Batch != null && task.Batch.All(m => facts.Member(m).State == MemberState.Destroyed))
                task.Batch = null;
            var units = (task.Batch ?? task.Members).Select(facts.Member).ToList();
            var alive = units.Where(u => u.State == MemberState.Alive).ToList();
            return alive.Count > 0 && !alive.Any(u => u.Waiting) ? TaskVerdict.Done : TaskVerdict.Unmet;
        }

        private static TaskVerdict Repairs(BoardTask task, IGameFacts facts)
        {
            var buildings = task.Members.Select(facts.Member).ToList();
            return facts.Owner(task.TargetId) == facts.Side
                && buildings.Any(b => b.State == MemberState.Alive)
                && !buildings.Any(b => b.State == MemberState.Destroyed && b.Repairable)
                ? TaskVerdict.Done : TaskVerdict.Unmet;
        }

        /// <summary>
        /// Done when enough of the target has gone to a nuclear weapon. Claimed or worked on, it is kept a
        /// while after it leaves the plan.
        /// </summary>
        private TaskVerdict Nuclear(BoardTask task, IGameFacts facts)
        {
            var nuked = task.Members.Select(facts.Member)
                .Count(m => m.State == MemberState.Destroyed && m.Nuked);
            // Before asking whose it is: it may have been taken right after the strike.
            if (nuked > 0 && nuked >= task.Members.Count * options.NukeShare)
                return TaskVerdict.Done;
            if (facts.Owner(task.TargetId) == facts.Side)
                return TaskVerdict.Failed;
            return !task.Untouched && Recent(task, facts) ? TaskVerdict.Waiting : TaskVerdict.Unmet;
        }

        private bool Recent(BoardTask task, IGameFacts facts)
        {
            return facts.Now - task.PlannedAt < options.KeepSeconds;
        }
    }
}
