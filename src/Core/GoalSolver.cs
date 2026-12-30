using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// Walks the mission graph back from victory. Cost is counted in targets still to take care of;
    /// both tables below only ever improve, so cycles end by themselves.
    /// </summary>
    public static class GoalSolver
    {
        private struct Cost
        {
            public static readonly Cost None = new Cost(int.MaxValue, false);

            public readonly int Steps;
            public readonly bool Uncertain;

            public Cost(int steps, bool uncertain)
            {
                Steps = steps;
                Uncertain = uncertain;
            }

            public bool Reachable { get { return Steps != int.MaxValue; } }

            public Cost Plus(Cost other)
            {
                return Reachable && other.Reachable
                    ? new Cost(Steps + other.Steps, Uncertain || other.Uncertain)
                    : None;
            }

            public Cost Through(MissionLink link)
            {
                return Reachable ? new Cost(Steps, Uncertain || link.Random) : None;
            }

            public bool Beats(Cost other)
            {
                return Steps < other.Steps || (Steps == other.Steps && !Uncertain && other.Uncertain);
            }
        }

        /// <summary>Another objective's link to one, and where it comes from.</summary>
        private struct Edge
        {
            public ObjectiveNode From;
            public MissionLink Link;
        }

        /// <summary>
        /// What completing one objective leads to: for every other one, what it takes to get it started
        /// and to have it complete and fire its outcomes.
        /// </summary>
        private class Consequences
        {
            public readonly Dictionary<ObjectiveNode, Cost> Started = new Dictionary<ObjectiveNode, Cost>();
            public readonly Dictionary<ObjectiveNode, Cost> Fired = new Dictionary<ObjectiveNode, Cost>();
        }

        private class Walk
        {
            private readonly string faction;
            private readonly Dictionary<string, ObjectiveNode> nodes;
            private readonly List<ObjectiveNode> open;
            private readonly List<ObjectiveNode> counters;
            /// <summary>What it takes to complete an objective.</summary>
            private readonly Dictionary<ObjectiveNode, Cost> work = new Dictionary<ObjectiveNode, Cost>();
            /// <summary>What is left to do to win once it has completed.</summary>
            private readonly Dictionary<ObjectiveNode, Cost> after = new Dictionary<ObjectiveNode, Cost>();
            private readonly Dictionary<ObjectiveNode, List<Edge>> startedBy;
            private readonly Dictionary<ObjectiveNode, List<Edge>> completedBy;
            /// <summary>What completing an objective takes by itself, once it runs.</summary>
            private readonly Dictionary<ObjectiveNode, Cost> own = new Dictionary<ObjectiveNode, Cost>();
            private readonly Dictionary<ObjectiveNode, Consequences> consequences =
                new Dictionary<ObjectiveNode, Consequences>();

            public Walk(MissionGraph graph, string faction)
            {
                this.faction = faction;
                nodes = graph.Nodes.ToDictionary(n => n.Id);
                open = graph.Nodes.Where(n => n.Status != NodeStatus.Complete).ToList();
                counters = open.Where(n => n.Kind == ObjectiveKind.CompleteOther).ToList();
                startedBy = Incoming(n => n.Starts);
                completedBy = Incoming(n => n.Completes);
                SolveWork();
                foreach (var node in open)
                {
                    own[node] = node.Kind == ObjectiveKind.CompleteOther
                        ? CheapestTargets(node, Required(node) - Done(node), null)
                        : OwnWork(node);
                }
                SolveAfter();
            }

            private Dictionary<ObjectiveNode, List<Edge>> Incoming(Func<ObjectiveNode, List<MissionLink>> links)
            {
                var incoming = open.ToDictionary(n => n, n => new List<Edge>());
                foreach (var from in open)
                {
                    foreach (var link in links(from))
                    {
                        ObjectiveNode to;
                        List<Edge> edges;
                        if (nodes.TryGetValue(link.Id, out to) && incoming.TryGetValue(to, out edges))
                            edges.Add(new Edge { From = from, Link = link });
                    }
                }
                return incoming;
            }

            private void SolveWork()
            {
                foreach (var node in nodes.Values)
                {
                    work[node] = node.Status == NodeStatus.Complete ? new Cost(0, false)
                        : node.Kind == ObjectiveKind.CompleteOther ? Cost.None
                        : OwnWork(node);
                }
                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var node in open)
                    {
                        if (node.Kind == ObjectiveKind.CompleteOther && CanWork(node))
                            changed |= Improve(work, node, CheapestTargets(node, Required(node) - Done(node), null));
                        foreach (var link in node.Completes)
                        {
                            ObjectiveNode other;
                            if (nodes.TryGetValue(link.Id, out other))
                                changed |= Improve(work, other, work[node].Through(link));
                        }
                    }
                }
            }

            private void SolveAfter()
            {
                foreach (var node in nodes.Values)
                    after[node] = Wins(node) ? new Cost(0, node.EndsRandom) : Cost.None;
                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var node in open)
                        changed |= Relax(node);
                }
            }

            private bool Relax(ObjectiveNode node)
            {
                var changed = false;
                foreach (var link in node.Completes)
                {
                    ObjectiveNode other;
                    if (nodes.TryGetValue(link.Id, out other) && other.Status != NodeStatus.Complete)
                        changed |= Improve(after, node, after[other].Through(link));
                }
                foreach (var link in node.Starts)
                {
                    // Starting one that runs or is over does nothing.
                    ObjectiveNode other;
                    if (!nodes.TryGetValue(link.Id, out other) || other.Status != NodeStatus.NotStarted)
                        continue;
                    var cost = work[other];
                    // A higher tier of the same targets only costs the difference.
                    if (cost.Reachable && work[node].Reachable && SameTargets(node, other))
                        cost = new Cost(Math.Max(0, cost.Steps - work[node].Steps), cost.Uncertain);
                    changed |= Improve(after, node, cost.Plus(after[other]).Through(link));
                }

                foreach (var counter in counters)
                {
                    // What completing this objective adds to the counter: itself, and what it stops.
                    var counted = new List<string>();
                    var random = false;
                    foreach (var target in counter.Targets)
                    {
                        ObjectiveNode other;
                        if (!nodes.TryGetValue(target.Id, out other) || other.Status == NodeStatus.Complete)
                            continue;
                        if (other == node)
                        {
                            counted.Add(other.Id);
                            continue;
                        }
                        var stops = node.Stops.Where(l => l.Id == other.Id).ToList();
                        if (stops.Count == 0)
                            continue;
                        counted.Add(other.Id);
                        random |= stops.All(l => l.Random);
                    }
                    if (counted.Count == 0)
                        continue;
                    var rest = Toward(counter, node, Required(counter) - Done(counter) - counted.Count, counted);
                    if (random)
                        rest = rest.Through(new MissionLink { Random = true });
                    changed |= Improve(after, node, rest.Plus(after[counter]));
                }
                return changed;
            }

            /// <summary>
            /// What a counter still needs after <paramref name="self"/> has completed, starting it included.
            /// </summary>
            private Cost Toward(ObjectiveNode counter, ObjectiveNode self, int need, List<string> counted)
            {
                if (counter.Status != NodeStatus.NotStarted)
                    return CheapestTargets(counter, need, counted);

                var then = After(self);
                var best = Cost.None;
                foreach (var edge in startedBy[counter])
                {
                    var starter = edge.From;
                    Cost cost;
                    if (starter != self && IsLowerTier(starter, counter))
                    {
                        cost = then.Started[starter].Plus(CheapestTargets(counter, need, counted));
                    }
                    else if (!counted.Contains(starter.Id) && counter.Targets.Any(t => t.Id == starter.Id))
                    {
                        // The starter is one of the items needed, so it is paid for once.
                        var with = new List<string>(counted) { starter.Id };
                        cost = then.Fired[starter].Plus(CheapestTargets(counter, need - 1, with));
                    }
                    else
                    {
                        cost = then.Fired[starter].Plus(CheapestTargets(counter, need, counted));
                    }
                    cost = cost.Through(edge.Link);
                    if (cost.Beats(best))
                        best = cost;
                }
                return best;
            }

            private Consequences After(ObjectiveNode self)
            {
                Consequences result;
                if (consequences.TryGetValue(self, out result))
                    return result;
                result = consequences[self] = new Consequences();
                foreach (var node in open)
                {
                    result.Started[node] = node.Status == NodeStatus.NotStarted ? Cost.None : new Cost(0, false);
                    result.Fired[node] = Cost.None;
                }
                result.Fired[self] = new Cost(0, false);

                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var node in open)
                    {
                        if (node == self)
                            continue;
                        // What self stops never fires; a stop that only sometimes happens is a risk.
                        var stops = self.Stops.Where(l => l.Id == node.Id).ToList();
                        if (stops.Any(l => !l.Random))
                        {
                            result.Started[node] = Cost.None;
                            continue;
                        }
                        if (node.Status == NodeStatus.NotStarted)
                        {
                            foreach (var edge in startedBy[node])
                            {
                                // A lower tier's items are among this one's, so its own work is not added.
                                var cost = IsLowerTier(edge.From, node) && edge.From != self
                                    ? result.Started[edge.From]
                                    : result.Fired[edge.From];
                                changed |= Improve(result.Started, node, cost.Through(edge.Link));
                            }
                        }
                        var fired = result.Started[node].Plus(own[node]);
                        foreach (var edge in completedBy[node])
                        {
                            var cost = result.Fired[edge.From].Through(edge.Link);
                            if (cost.Beats(fired))
                                fired = cost;
                        }
                        if (stops.Count > 0)
                            fired = fired.Through(stops[0]);
                        changed |= Improve(result.Fired, node, fired);
                    }
                }
                return result;
            }

            /// <summary>A counter whose items are all among those the higher one needs anyway.</summary>
            private static bool IsLowerTier(ObjectiveNode lower, ObjectiveNode higher)
            {
                return lower.Kind == ObjectiveKind.CompleteOther && higher.Kind == ObjectiveKind.CompleteOther
                    && Required(lower) <= Required(higher)
                    && lower.Targets.All(t => higher.Targets.Any(h => h.Id == t.Id));
            }

            private static bool Improve(Dictionary<ObjectiveNode, Cost> table, ObjectiveNode node, Cost cost)
            {
                if (!cost.Beats(table[node]))
                    return false;
                table[node] = cost;
                return true;
            }

            private bool Wins(ObjectiveNode node)
            {
                if (node.Ends == EndKind.Victory)
                    return node.Faction == faction;
                return node.Ends == EndKind.Defeat && node.Faction != faction && !string.IsNullOrEmpty(node.Faction);
            }

            /// <summary>
            /// Whether this faction's commander can count on the objective completing. Destroying counts
            /// whoever does it, and some complete on their own; the game never runs the rest without a
            /// faction.
            /// </summary>
            private bool CanWork(ObjectiveNode node)
            {
                switch (node.Kind)
                {
                    case ObjectiveKind.Never:
                        return false;
                    case ObjectiveKind.Destroy:
                    case ObjectiveKind.None:
                    case ObjectiveKind.Wait:
                    case ObjectiveKind.CompleteOther:
                        return true;
                    case ObjectiveKind.Unknown:
                        return node.Faction == faction || string.IsNullOrEmpty(node.Faction);
                    default:
                        return node.Faction == faction;
                }
            }

            private static bool IsUnknown(ObjectiveNode node)
            {
                return node.Kind == ObjectiveKind.Unknown || node.Kind == ObjectiveKind.Score;
            }

            private Cost OwnWork(ObjectiveNode node)
            {
                if (!CanWork(node))
                    return Cost.None;
                if (IsUnknown(node))
                    return new Cost(1, true);
                if (node.Kind == ObjectiveKind.None || node.Kind == ObjectiveKind.Wait)
                    return new Cost(0, false);
                var left = Math.Max(0, Required(node) - Done(node));
                return Available(node).Count() < left
                    ? Cost.None
                    : new Cost(left, node.Targets.Any(t => t.Missing || t.Omitted));
            }

            private static int Required(ObjectiveNode node)
            {
                var count = node.Targets.Count;
                if (node.Mode == CompleteMode.Any)
                    return Math.Min(1, count);
                if (node.Mode == CompleteMode.Some && count > 0)
                    return Math.Max(1, (int)Math.Ceiling(count * node.Share));
                return count;
            }

            private int Done(ObjectiveNode node)
            {
                if (node.Kind != ObjectiveKind.CompleteOther)
                    return node.Targets.Count(t => t.Done);
                ObjectiveNode target;
                return node.Targets.Count(t => nodes.TryGetValue(t.Id, out target) && target.Status == NodeStatus.Complete);
            }

            /// <summary>
            /// The targets that can still count: what is missing may yet spawn unless it is omitted.
            /// Our own units are not ours to destroy.
            /// </summary>
            private IEnumerable<MissionTarget> Available(ObjectiveNode node)
            {
                return node.Targets.Where(t => !t.Done && !t.Omitted
                    && !(node.Kind == ObjectiveKind.Destroy && t.Owner == faction));
            }

            /// <summary>The cheapest way to complete this many of a counter's remaining objectives.</summary>
            private Cost CheapestTargets(ObjectiveNode counter, int count, List<string> except)
            {
                var costs = new List<Cost>();
                foreach (var target in counter.Targets)
                {
                    ObjectiveNode node;
                    if (nodes.TryGetValue(target.Id, out node) && node.Status != NodeStatus.Complete
                        && (except == null || !except.Contains(node.Id)) && work[node].Reachable)
                        costs.Add(work[node]);
                }
                if (costs.Count < count)
                    return Cost.None;
                return costs.OrderBy(c => c.Steps).ThenBy(c => c.Uncertain).Take(Math.Max(0, count))
                    .Aggregate(new Cost(0, false), (sum, c) => sum.Plus(c));
            }

            private static bool SameTargets(ObjectiveNode a, ObjectiveNode b)
            {
                return a.Kind == b.Kind && a.Targets.Count > 0
                    && a.Targets.Select(t => t.Id).SequenceEqual(b.Targets.Select(t => t.Id));
            }

            public IEnumerable<Goal> Goals()
            {
                foreach (var node in open)
                {
                    GoalKind kind;
                    if (node.Status != NodeStatus.Running || !TryGoalKind(node.Kind, out kind))
                        continue;
                    var work = OwnWork(node);
                    var total = work.Plus(after[node]);
                    if (!total.Reachable || work.Steps == 0)
                        continue;

                    var choices = Available(node).ToList();
                    // Fewer steps count for more; a target that others could replace counts for less.
                    var value = (0.5f + 0.5f * work.Steps / choices.Count) / Math.Max(1, total.Steps);
                    // Destroying may be done in any order; an earlier wreck counts when its turn comes.
                    var anyOrder = node.Kind == ObjectiveKind.Destroy;
                    foreach (var target in choices.Where(t => (anyOrder || !t.Later) && !t.Missing))
                    {
                        yield return new Goal
                        {
                            Kind = kind,
                            TargetId = target.Id,
                            ObjectiveId = node.Id,
                            Value = value,
                            Steps = total.Steps,
                            Uncertain = total.Uncertain,
                            Position = target.Position
                        };
                    }
                }
            }

            private static bool TryGoalKind(ObjectiveKind objective, out GoalKind goal)
            {
                switch (objective)
                {
                    case ObjectiveKind.Capture: goal = GoalKind.Capture; return true;
                    case ObjectiveKind.Destroy: goal = GoalKind.Destroy; return true;
                    case ObjectiveKind.Spot: goal = GoalKind.Spot; return true;
                    case ObjectiveKind.Reach: goal = GoalKind.Reach; return true;
                    default: goal = default(GoalKind); return false;
                }
            }
        }

        /// <summary>What the faction should go for, the most valuable first.</summary>
        public static List<Goal> For(MissionGraph graph, string faction)
        {
            var goals = new Walk(graph, faction).Goals().ToList();
            if (goals.Count == 0)
                goals = Fallback(graph, faction).ToList();

            return goals.GroupBy(g => new { g.Kind, g.TargetId })
                .Select(same => same.OrderByDescending(g => g.Value).ThenBy(g => g.Uncertain).First())
                .OrderByDescending(g => g.Value)
                .ThenBy(g => g.TargetId, StringComparer.Ordinal)
                .ToList();
        }

        private static IEnumerable<Goal> Fallback(MissionGraph graph, string faction)
        {
            foreach (var site in graph.Sites)
            {
                var own = site.Owner == faction;
                GoalKind kind;
                float value;
                if (site.Kind == SiteKind.Airbase && !own && site.Capturable)
                {
                    kind = GoalKind.Capture;
                    value = 0.5f;
                }
                else if (site.Kind == SiteKind.FactorySite && !own && !string.IsNullOrEmpty(site.Owner)
                    && site.KnownTo.Contains(faction))
                {
                    kind = GoalKind.Destroy;
                    value = 0.3f;
                }
                else if (site.Kind == SiteKind.Airbase && own)
                {
                    kind = GoalKind.Hold;
                    value = 0.2f;
                }
                else
                {
                    continue;
                }
                yield return new Goal { Kind = kind, TargetId = site.Id, Value = value, Position = site.Position };
            }
        }
    }
}
