using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    // The numbers of both enums are on the wire.
    public enum TaskType { Capture, Defend, Strike, Dead, Recon, Rearm, Repair, Cap, Sead, Nuke }

    public enum TaskState { Open, Claimed, Done, Failed }

    /// <summary>What the game state says about a task.</summary>
    public enum TaskVerdict
    {
        Unmet,
        /// <summary>Not yet, but keep it although its operation has gone.</summary>
        Waiting,
        Done,
        Failed
    }

    public class TaskBoardOptions
    {
        /// <summary>This many tasks, and one more for each player of the side.</summary>
        public int BaseTasks = 3;
        public float ClaimSeconds = 600f;
        /// <summary>How long a done or failed task stays on view.</summary>
        public float LingerSeconds = 30f;
        /// <summary>A SEAD task is done only after this much jamming.</summary>
        public float JamSeconds = 20f;
        /// <summary>Size of each type's reward, before the goal's value.</summary>
        public Dictionary<TaskType, float> Rewards = new Dictionary<TaskType, float>
        {
            { TaskType.Capture, 3f }, { TaskType.Defend, 2f }, { TaskType.Strike, 2f }, { TaskType.Dead, 2.5f },
            { TaskType.Recon, 1f }, { TaskType.Rearm, 1f }, { TaskType.Repair, 1f }, { TaskType.Cap, 1.5f },
            // A SEAD task's is times the reward of what it covers, not times the goal's value.
            { TaskType.Sead, 1f }, { TaskType.Nuke, 4f }
        };
    }

    public class BoardTask
    {
        public int Id { get; internal set; }
        public TaskType Type { get; internal set; }
        public string TargetId { get; internal set; }
        public string Name { get; internal set; }
        public MapPoint Position { get; internal set; }
        public TaskState State { get; internal set; }
        public Phase Phase { get; internal set; }
        /// <summary>"Phase n of m", both 0 if unknown.</summary>
        public int PhaseStep { get; internal set; }
        public int PhaseCount { get; internal set; }
        public int Assigned { get; internal set; }
        public int Needed { get; internal set; }
        /// <summary>The type's reward times 0.5 to 1.5 for the goal's value.</summary>
        public float Reward { get; internal set; }
        /// <summary>When it was put up.</summary>
        public float Since { get; internal set; }
        /// <summary>The id of the task it is paired with, 0 if none: a SEAD and the strike it covers.</summary>
        public int Link { get; internal set; }
        public IReadOnlyCollection<string> Claimants { get { return Claims; } }

        internal readonly SortedSet<string> Claims = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>
        /// Player to what the claim's expiry counts from: the first claim, or the last contribution since.
        /// Kept when the claim is dropped, so that claiming again does not put it off.
        /// </summary>
        internal readonly Dictionary<string, float> Timers =
            new Dictionary<string, float>(StringComparer.Ordinal);
        internal readonly SortedDictionary<string, float> Contributions =
            new SortedDictionary<string, float>(StringComparer.Ordinal);
        internal int Priority;
        internal bool Listed;
        internal float ClosedAt;

        /// <summary>
        /// Every member it has been listed with, less those seen to have left; see Operation.Members.
        /// </summary>
        internal readonly SortedSet<string> Members = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>When a plan last had it.</summary>
        internal float PlannedAt;
        /// <summary>The members of the last operation that described it, and when.</summary>
        internal List<string> Listing = new List<string>();
        internal float ListedAt;
        /// <summary>For rearming: the units waiting when first claimed or worked on; null before.</summary>
        internal SortedSet<string> Batch;
        /// <summary>Claimants whose aircraft have been there while they held the claim.</summary>
        internal readonly HashSet<string> Visited = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>A member has been seen to stand.</summary>
        internal bool SeenAlive;
        /// <summary>Since when its whole threat has been gone.</summary>
        internal float? GoneSince;
        /// <summary>Nobody has claimed it or done anything for it.</summary>
        internal bool Untouched { get { return Claims.Count == 0 && Contributions.Count == 0; } }
    }

    public struct Payout
    {
        public string Player;
        public float Amount;
    }

    /// <summary>A task that has just been done or has failed. Nobody is paid for a failed one.</summary>
    public class TaskResult
    {
        public BoardTask Task;
        public List<Payout> Payouts = new List<Payout>();
    }

    /// <summary>A task as one player sees it: what the host reads and what a client is sent.</summary>
    public class TaskView
    {
        public int Id;
        public TaskType Type;
        public TaskState State;
        public string TargetId;
        public string Name;
        public MapPoint Position;
        public Phase Phase;
        public int PhaseStep;
        public int PhaseCount;
        public int Assigned;
        public int Needed;
        public float Reward;
        public int Claims;
        public int Link;
        /// <summary>This player is one of the claimants.</summary>
        public bool Mine;
    }

    public class BoardView
    {
        public int Revision;
        public Stance Stance;
        /// <summary>Null until there is a plan.</summary>
        public CommanderBrief Brief;
        public List<TaskView> Tasks = new List<TaskView>();
    }

    /// <summary>
    /// One side's tasks, made from its commander's plans. Keep one per side and mission; the host alone has it.
    /// </summary>
    public class TaskBoard
    {
        /// <summary>A claimant who did nothing is paid only for having been this close (metres).</summary>
        private const float VisitRange = 3000f;

        private readonly TaskBoardOptions options;
        /// <summary>Every task in progress, listed or held back by the pacing.</summary>
        private readonly List<BoardTask> live = new List<BoardTask>();
        private readonly List<BoardTask> closed = new List<BoardTask>();
        /// <summary>
        /// Closed while the target was still planned: not put up again until that goes, or the judge no longer
        /// calls it done or failed.
        /// </summary>
        private readonly HashSet<string> blocked = new HashSet<string>(StringComparer.Ordinal);
        private int nextId = 1;
        private string signature;
        private CommanderBrief brief;
        /// <summary>The pages of each player's last request, so that all of them show one board.</summary>
        internal readonly Dictionary<string, List<string>> Snapshots =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <param name="firstRevision">Differs between boards a client might take for one another.</param>
        public TaskBoard(TaskBoardOptions options, int firstRevision = 0)
        {
            this.options = options;
            Revision = Math.Max(0, firstRevision);
            Stance = Stance.Hold;
            Touch();
        }

        public int Revision { get; private set; }
        public Stance Stance { get; private set; }
        /// <summary>For completion and attribution: also what the pacing holds back.</summary>
        public IReadOnlyList<BoardTask> Live { get { return live; } }

        /// <summary>
        /// Call every tick with the latest plan; the same plan again does no harm. Returns what was closed.
        /// </summary>
        /// <param name="judge">What the game state says of a task, or null.</param>
        /// <param name="briefed">The plan the brief is told from, if not the one the tasks are made from.</param>
        public List<TaskResult> Update(
            Plan plan, float now, int players, Func<string, MapPoint, string> name,
            Func<BoardTask, TaskVerdict> judge, Plan briefed = null)
        {
            Stance = plan.Stance;
            brief = CommanderBrief.From(briefed ?? plan, name);
            closed.RemoveAll(t => now - t.ClosedAt >= options.LingerSeconds);

            var planned = new HashSet<string>(StringComparer.Ordinal);
            var rearming = new Dictionary<string, KeyValuePair<Operation, int>>(StringComparer.Ordinal);
            // Defences come before everything else, with vehicles or without; then the main attack and what
            // only players can do. A SEAD comes after what it covers.
            var ground = plan.Operations.Concat(plan.Unmanned).ToList();
            var operations = ground.Where(o => o.Kind == OperationKind.Defend)
                .Concat(ground.Where(o => plan.SupportFirst
                    && (o.Kind == OperationKind.Rearm || o.Kind == OperationKind.Repair)))
                .Concat(ground.Where(o => o == plan.MainAttack))
                .Concat(plan.Air.Tasks)
                .Concat(ground.Where(o => o.Kind != OperationKind.Defend && o != plan.MainAttack)).ToList();
            var active = new Dictionary<string, BoardTask>(StringComparer.Ordinal);
            var wanted = new HashSet<BoardTask>();
            for (var i = 0; i < operations.Count; i++)
            {
                var operation = operations[i];
                var type = TypeOf(operation.Kind);
                var key = Key(type, operation.TargetId);
                BoardTask covers = null;
                if (type == TaskType.Sead
                    && (operation.Link == null || !active.TryGetValue(operation.Link, out covers)))
                    continue;
                // A SEAD task is its air defence and what it covers: one group may serve two strikes.
                if (!planned.Add(covers == null ? key : key + ":" + covers.Id))
                    continue;
                if (type == TaskType.Rearm)
                    rearming[key] = new KeyValuePair<Operation, int>(operation, i);
                var task = covers == null ? Find(type, operation.TargetId) : null;
                if (covers != null)
                {
                    var sead = live.FirstOrDefault(t => t.Type == TaskType.Sead && t.Link == covers.Id);
                    if (sead != null && sead.TargetId == operation.TargetId)
                        task = sead;
                    // The one somebody is on is not given up for another air defence.
                    else if (sead != null && !sead.Untouched)
                        continue;
                    else if (sead != null)
                        live.Remove(sead);
                }
                if (task == null)
                {
                    task = new BoardTask { Type = type, TargetId = operation.TargetId, Since = now };
                    Describe(task, operation, i, name, now);
                    if (blocked.Contains(key))
                    {
                        // Asked with no id yet: is it a new need, or the one that was closed?
                        var verdict = judge == null ? TaskVerdict.Unmet : judge(task);
                        if (verdict == TaskVerdict.Done || verdict == TaskVerdict.Failed)
                            continue;
                        blocked.Remove(key);
                    }
                    task.Id = nextId++;
                    live.Add(task);
                }
                else
                {
                    Describe(task, operation, i, name, now);
                }
                active[operation.Key] = task;
                if (covers != null)
                {
                    Pair(task, covers);
                    wanted.Add(task);
                }
            }
            // These keep their tasks but put none up.
            foreach (var operation in plan.Paused)
            {
                var type = TypeOf(operation.Kind);
                if (!planned.Add(Key(type, operation.TargetId)))
                    continue;
                var task = Find(type, operation.TargetId);
                if (task == null)
                    continue;
                task.Priority = int.MaxValue;
                task.PlannedAt = now;
                task.Name = name(operation.TargetId, operation.Position);
                task.Position = operation.Position;
                task.Assigned = 0;
            }
            blocked.IntersectWith(planned);
            Expire(now);

            var results = new List<TaskResult>();
            // SEAD tasks go by what they cover, below.
            foreach (var task in live.Where(t => t.Type != TaskType.Sead).ToList())
            {
                var verdict = judge == null ? TaskVerdict.Unmet : judge(task);
                var key = Key(task.Type, task.TargetId);
                var present = planned.Contains(key);
                // What has already been done is paid for, even if the same plan gives it up.
                if (verdict != TaskVerdict.Done && !present && plan.Decisions.Any(
                    d => d.GivenUp && TypeOf(d.Kind) == task.Type && d.TargetId == task.TargetId))
                    verdict = TaskVerdict.Failed;

                if (verdict == TaskVerdict.Done || verdict == TaskVerdict.Failed)
                {
                    results.Add(Close(task, verdict == TaskVerdict.Done, now));
                    // Units that have arrived since a rearming batch was taken get the next task at once.
                    KeyValuePair<Operation, int> next;
                    if (verdict == TaskVerdict.Done && rearming.TryGetValue(key, out next)
                        && next.Key.Members.Except(task.Batch ?? task.Members).Any())
                        PutUpNext(next.Key, next.Value, task, name, now);
                    else if (present)
                        blocked.Add(key);
                }
                else if (!present)
                {
                    if (verdict == TaskVerdict.Waiting)
                        task.Priority = int.MaxValue;
                    else
                        live.Remove(task);
                }
            }
            CloseSeads(results, wanted, active.Values, now);
            Pace(players);
            Touch();
            return results;
        }

        private void Pair(BoardTask sead, BoardTask covers)
        {
            sead.Link = covers.Id;
            covers.Link = sead.Id;
            float multiplier;
            if (!options.Rewards.TryGetValue(TaskType.Sead, out multiplier))
                multiplier = 1f;
            sead.Reward = covers.Reward * multiplier;
        }

        /// <summary>
        /// A SEAD task lasts as long as what it covers. It is done if that is and the jamming was enough.
        /// </summary>
        private void CloseSeads(
            List<TaskResult> results, HashSet<BoardTask> wanted, ICollection<BoardTask> active, float now)
        {
            foreach (var sead in live.Where(t => t.Type == TaskType.Sead).ToList())
            {
                var covers = Find(sead.Link);
                if (covers == null)
                {
                    var ended = results.FirstOrDefault(r => r.Task.Id == sead.Link);
                    var done = ended != null && ended.Task.State == TaskState.Done;
                    if (done && sead.Contributions.Values.Sum() >= options.JamSeconds)
                        results.Add(Close(sead, true, now));
                    else if (ended != null && !done && sead.Contributions.Count > 0)
                        results.Add(Close(sead, false, now));
                    else
                        live.Remove(sead);
                }
                // The strike goes on but no longer needs it, and nobody is on it.
                else if (!wanted.Contains(sead) && sead.Untouched && active.Contains(covers))
                {
                    live.Remove(sead);
                    if (covers.Link == sead.Id)
                        covers.Link = 0;
                }
            }
        }

        /// <summary>False unless the task is listed. Claiming reserves nothing.</summary>
        public bool Claim(string player, int id, float now)
        {
            var task = Find(id);
            if (string.IsNullOrEmpty(player) || task == null || !task.Listed)
                return false;
            float since;
            if (!task.Claims.Contains(player)
                && (!task.Timers.TryGetValue(player, out since) || now - since > options.ClaimSeconds))
                task.Timers[player] = now;
            task.Claims.Add(player);
            task.State = TaskState.Claimed;
            TakeBatch(task);
            Touch();
            return true;
        }

        public bool Unclaim(string player, int id)
        {
            var task = Find(id);
            if (string.IsNullOrEmpty(player) || task == null || !Drop(task, player))
                return false;
            Touch();
            return true;
        }

        /// <summary>Something a player did toward a task, claimed or not.</summary>
        public void Contribute(string player, int id, float weight, float now)
        {
            var task = Find(id);
            // Also false for a weight that is not a number.
            if (string.IsNullOrEmpty(player) || task == null || !(weight > 0f && weight <= float.MaxValue))
                return;
            float sum;
            task.Contributions.TryGetValue(player, out sum);
            task.Contributions[player] = sum + weight;
            TakeBatch(task);
            if (task.Timers.ContainsKey(player))
                task.Timers[player] = now;
        }

        /// <summary>A player's jammer has been on this radar.</summary>
        public void Jammed(string player, string unitId, float seconds, float now)
        {
            foreach (var task in live.Where(t => t.Type == TaskType.Sead && t.Members.Contains(unitId)))
                Contribute(player, task.Id, seconds, now);
        }

        /// <summary>
        /// Something the game rewarded a player for, counted for every task it serves. Returns how many.
        /// </summary>
        /// <param name="targetId">Of the unit or base it was for, or null.</param>
        /// <param name="at">Where it happened, or null.</param>
        public int Credit(string player, RewardKind kind, string targetId, MapPoint? at, float weight, float now)
        {
            var matched = Attribution.Match(live, kind, targetId, at);
            foreach (var task in matched)
                Contribute(player, task.Id, weight, now);
            return matched.Count;
        }

        /// <summary>
        /// A player's aircraft is here: having gone to look counts for recon, once, and having gone to what
        /// one has claimed makes the claim worth something.
        /// </summary>
        public void Presence(string player, MapPoint at, float now)
        {
            foreach (var task in live)
            {
                if (task.Claims.Contains(player) && Situation.Distance(task.Position, at) <= VisitRange)
                    task.Visited.Add(player);
            }
            foreach (var task in Attribution.Match(live, RewardKind.Recon, null, at))
            {
                if (!task.Contributions.ContainsKey(player))
                    Contribute(player, task.Id, 1f, now);
            }
        }

        /// <summary>The player was shot down: the claims go, what was done still counts.</summary>
        public void Release(string player)
        {
            if (string.IsNullOrEmpty(player))
                return;
            foreach (var task in live)
                Drop(task, player);
            Touch();
        }

        /// <summary>The player left the game or the side.</summary>
        public void Leave(string player)
        {
            if (string.IsNullOrEmpty(player))
                return;
            foreach (var task in live)
            {
                task.Contributions.Remove(player);
                task.Timers.Remove(player);
            }
            Snapshots.Remove(player);
            Release(player);
        }

        /// <summary>The listed tasks, most important first, then those just closed.</summary>
        public BoardView View(string player)
        {
            var view = new BoardView { Revision = Revision, Stance = Stance, Brief = brief };
            foreach (var task in Shown())
            {
                view.Tasks.Add(new TaskView
                {
                    Id = task.Id, Type = task.Type, State = task.State, TargetId = task.TargetId, Name = task.Name,
                    Position = task.Position, Phase = task.Phase, PhaseStep = task.PhaseStep,
                    PhaseCount = task.PhaseCount, Assigned = task.Assigned, Needed = task.Needed,
                    Reward = task.Reward, Claims = task.Claims.Count, Link = task.Link,
                    Mine = player != null && task.Claims.Contains(player)
                });
            }
            return view;
        }

        public static TaskType TypeOf(OperationKind kind)
        {
            switch (kind)
            {
                case OperationKind.Capture: return TaskType.Capture;
                case OperationKind.Defend: return TaskType.Defend;
                case OperationKind.SuppressAirDefence: return TaskType.Dead;
                case OperationKind.Recon: return TaskType.Recon;
                case OperationKind.Rearm: return TaskType.Rearm;
                case OperationKind.Repair: return TaskType.Repair;
                case OperationKind.Cap: return TaskType.Cap;
                case OperationKind.Sead: return TaskType.Sead;
                case OperationKind.Nuke: return TaskType.Nuke;
                default: return TaskType.Strike;
            }
        }

        private IEnumerable<BoardTask> Shown()
        {
            return live.Where(t => t.Listed).OrderBy(t => t.Priority).ThenBy(t => t.Id).Concat(closed);
        }

        private BoardTask Find(int id)
        {
            return live.FirstOrDefault(t => t.Id == id);
        }

        private BoardTask Find(TaskType type, string target)
        {
            return live.FirstOrDefault(t => t.Type == type && t.TargetId == target);
        }

        private static string Key(TaskType type, string target)
        {
            return type + ":" + target;
        }

        private void Describe(
            BoardTask task, Operation operation, int priority, Func<string, MapPoint, string> name, float now)
        {
            task.Priority = priority;
            task.PlannedAt = now;
            task.ListedAt = now;
            task.Listing = operation.Members;
            task.Members.UnionWith(operation.Members);
            task.Name = name(operation.TargetId, operation.Position);
            task.Position = operation.Position;
            task.Phase = operation.Phase;
            var at = operation.Recipe == null ? -1 : Array.IndexOf(operation.Recipe, operation.Phase);
            task.PhaseStep = at + 1;
            task.PhaseCount = at < 0 ? 0 : operation.Recipe.Length;
            task.Assigned = operation.Units.Count;
            task.Needed = operation.UnitsNeeded;
            float multiplier;
            if (!options.Rewards.TryGetValue(task.Type, out multiplier))
                multiplier = 1f;
            var value = operation.Score.Value;
            // Anything that is not a number counts as no value.
            value = value > 0f ? Math.Min(1f, value) : 0f;
            task.Reward = multiplier * (0.5f + value);
        }

        private void Expire(float now)
        {
            foreach (var task in live)
            {
                foreach (var player in task.Claims.Where(c => now - task.Timers[c] > options.ClaimSeconds).ToList())
                    Drop(task, player);
            }
        }

        private static bool Drop(BoardTask task, string player)
        {
            if (!task.Claims.Remove(player))
                return false;
            task.Visited.Remove(player);
            if (task.Claims.Count == 0)
                task.State = TaskState.Open;
            return true;
        }

        private TaskResult Close(BoardTask task, bool done, float now)
        {
            live.Remove(task);
            closed.Add(task);
            task.State = done ? TaskState.Done : TaskState.Failed;
            task.ClosedAt = now;
            var result = new TaskResult { Task = task };
            if (!done)
                return result;
            var shares = task.Contributions.Count > 0
                ? task.Contributions.ToList()
                : task.Claims.Where(task.Visited.Contains)
                    .Select(p => new KeyValuePair<string, float>(p, 1f)).ToList();
            var total = shares.Sum(s => s.Value);
            foreach (var share in shares)
                result.Payouts.Add(new Payout { Player = share.Key, Amount = task.Reward * (share.Value / total) });
            return result;
        }

        /// <summary>A fresh task for what a closed rearming one did not cover.</summary>
        private void PutUpNext(
            Operation operation, int priority, BoardTask done, Func<string, MapPoint, string> name, float now)
        {
            var task = new BoardTask
            {
                Id = nextId++, Type = done.Type, TargetId = done.TargetId, Since = now
            };
            Describe(task, operation, priority, name, now);
            task.Members.ExceptWith(done.Batch ?? done.Members);
            live.Add(task);
        }

        private static void TakeBatch(BoardTask task)
        {
            if (task.Type == TaskType.Rearm && task.Batch == null)
                task.Batch = new SortedSet<string>(task.Members, StringComparer.Ordinal);
        }

        /// <summary>Claimed ones first, then one of each type, then the rest, all by priority.</summary>
        private void Pace(int players)
        {
            var limit = options.BaseTasks + Math.Max(0, players);
            var ordered = live.OrderBy(t => t.Priority).ThenBy(t => t.Id).ToList();
            var types = new HashSet<TaskType>();
            var count = 0;
            foreach (var task in ordered)
            {
                task.Listed = task.Claims.Count > 0;
                if (!task.Listed)
                    continue;
                types.Add(task.Type);
                count++;
            }
            foreach (var task in ordered)
            {
                if (count >= limit)
                    break;
                if (task.Listed || !types.Add(task.Type))
                    continue;
                task.Listed = true;
                count++;
            }
            foreach (var task in ordered)
            {
                if (count >= limit)
                    break;
                if (task.Listed)
                    continue;
                task.Listed = true;
                count++;
            }
            // A pair is shown together, over the limit if need be.
            foreach (var task in ordered.Where(t => t.Listed && t.Link != 0).ToList())
            {
                var partner = Find(task.Link);
                if (partner != null)
                    partner.Listed = true;
            }
        }

        /// <summary>A new revision whenever what anyone is shown has changed.</summary>
        private void Touch()
        {
            var parts = new List<string> { Stance.ToString(), brief == null ? "" : brief.Signature() };
            foreach (var task in Shown())
            {
                parts.Add(string.Join("\u001f", new object[]
                {
                    task.Id, task.State, task.Name, task.Position.X, task.Position.Z, task.Phase, task.PhaseStep,
                    task.PhaseCount, task.Assigned, task.Needed, task.Reward, task.Link, string.Join(",", task.Claims)
                }));
            }
            var now = string.Join("\u001e", parts);
            if (now == signature)
                return;
            signature = now;
            Revision++;
        }
    }
}
