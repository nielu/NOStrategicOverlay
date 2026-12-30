using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using NuclearOption.SavedMission.Outcomes;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Reads the mission's objective graph, hidden objectives included, on the host. CompletePercent is
    /// never asked for: it throws on an objective that has a target list and has not started.
    /// </summary>
    internal static class MissionReader
    {
        /// <summary>A unit that an outcome puts into the world.</summary>
        private struct Spawn
        {
            public string Faction;
            /// <summary>One of the objectives that spawn it has yet to complete.</summary>
            public bool Pending;
        }

        private static readonly HashSet<string> Unreadable = new HashSet<string>();

        public static bool TryRead(out MissionGraph graph)
        {
            graph = null;
            if (!GameReader.IsHost || !MissionManager.IsRunning || MissionManager.CurrentMission == null
                || MissionManager.Objectives == null)
                return false;

            graph = new MissionGraph();
            var spawns = ReadSpawns();
            foreach (var objective in MissionManager.Objectives.AllObjectives)
            {
                try
                {
                    graph.Nodes.Add(ReadNode(objective, spawns));
                }
                catch (Exception e)
                {
                    LogOnce(objective, e);
                }
            }
            ReadAirbases(graph);
            ReadFactories(graph);
            return true;
        }

        /// <summary>One objective that cannot be read is left out; the rest of the mission still counts.</summary>
        private static void LogOnce(Objective objective, Exception e)
        {
            var name = objective.SavedObjective.UniqueName;
            if (Unreadable.Add(name))
                Plugin.Log.LogWarning("Objective '" + name + "' left out of the mission graph: " + e);
        }

        private static Dictionary<string, Spawn> ReadSpawns()
        {
            var spawns = new Dictionary<string, Spawn>();
            var units = new List<SavedUnit>();
            foreach (var objective in MissionManager.Objectives.AllObjectives)
            {
                try
                {
                    AddSpawns(spawns, objective, units);
                }
                catch (Exception e)
                {
                    LogOnce(objective, e);
                }
            }
            return spawns;
        }

        private static void AddSpawns(Dictionary<string, Spawn> spawns, Objective objective, List<SavedUnit> units)
        {
            var pending = objective.Status != ObjectiveStatus.Complete;
            foreach (var outcome in objective.Outcomes)
            {
                var spawn = outcome as SpawnUnitOutcome;
                if (spawn == null)
                    continue;
                foreach (var unit in spawn.UnitsToSpawn)
                    AddSpawn(spawns, unit, pending);
                if (spawn.GroupsToSpawn.Count == 0)
                    continue;
                units.Clear();
                MissionManager.GetAllSavedUnitsNonAlloc(units, includeBuiltIn: false);
                foreach (var unit in units)
                {
                    if (spawn.GroupsToSpawn.Exists(g => g.UniqueName == unit.groupUniqueName))
                        AddSpawn(spawns, unit, pending);
                }
            }
        }

        private static void AddSpawn(Dictionary<string, Spawn> spawns, SavedUnit unit, bool pending)
        {
            Spawn known;
            spawns.TryGetValue(unit.UniqueName, out known);
            spawns[unit.UniqueName] = new Spawn { Faction = unit.faction, Pending = pending || known.Pending };
        }

        private static ObjectiveNode ReadNode(Objective objective, Dictionary<string, Spawn> spawns)
        {
            var saved = objective.SavedObjective;
            var node = new ObjectiveNode
            {
                Id = saved.UniqueName,
                Faction = objective.FactionHQ == null ? "" : objective.FactionHQ.faction.factionName,
                Status = objective.Status == ObjectiveStatus.NotStarted ? NodeStatus.NotStarted
                    : objective.Status == ObjectiveStatus.Running ? NodeStatus.Running : NodeStatus.Complete,
                Hidden = saved.Hidden
            };
            ReadTargets(node, objective, spawns);
            ReadOutcomes(node, objective);
            return node;
        }

        private static void ReadTargets(
            ObjectiveNode node, Objective objective, Dictionary<string, Spawn> spawns)
        {
            switch (objective.SavedObjective)
            {
                case CaptureAirbaseSavedObjective capture:
                    node.Kind = ObjectiveKind.Capture;
                    SetMode(node, capture.completeOrder, capture.completeSomePercent);
                    foreach (var name in Names<SavedAirbase>(objective, a => a.UniqueName, capture.targetAirbases))
                        node.Targets.Add(AirbaseTarget(name, objective.FactionHQ));
                    // Only "all at once" lets a base that was lost again stop counting.
                    if (capture.completeOrder != CompleteOrder.CompleteAll)
                        MarkCounted<SavedAirbase>(
                            node, objective, a => a.UniqueName, capture.completeOrder == CompleteOrder.InOrder);
                    break;
                case DestroyUnitSavedObjective destroy:
                    node.Kind = ObjectiveKind.Destroy;
                    SetMode(node, destroy.completeOrder, destroy.completeSomePercent);
                    foreach (var name in Names<SavedUnit>(objective, u => u.UniqueName, destroy.targetUnits))
                        node.Targets.Add(DestroyTarget(name, spawns));
                    MarkCounted<SavedUnit>(
                        node, objective, u => u.UniqueName, destroy.completeOrder == CompleteOrder.InOrder);
                    break;
                case SpotUnitSavedObjective spot:
                    node.Kind = ObjectiveKind.Spot;
                    SetMode(node, spot.completeOrder, spot.completeSomePercent);
                    foreach (var name in Names<SavedUnit>(objective, u => u.UniqueName, spot.targetUnits))
                        node.Targets.Add(SpotTarget(name, objective.FactionHQ, spawns));
                    // Once spotted it stays counted whatever the order, destroyed or not.
                    MarkCounted<SavedUnit>(
                        node, objective, u => u.UniqueName, spot.completeOrder == CompleteOrder.InOrder);
                    break;
                case ReachWaypointsSavedObjective reach:
                    node.Kind = ObjectiveKind.Reach;
                    SetMode(node, reach.completeOrder, reach.completeSomePercent);
                    for (var i = 0; i < reach.waypoints.Count; i++)
                    {
                        var position = reach.waypoints[i].Position;
                        node.Targets.Add(new MissionTarget
                        {
                            Id = node.Id + "#" + i,
                            Position = new MapPoint(position.x, position.z)
                        });
                    }
                    var waypoints = Field<List<Waypoint>>(objective, "allItems");
                    if (waypoints != null)
                        MarkCounted<Waypoint>(
                            node, objective, w => node.Id + "#" + waypoints.IndexOf(w),
                            reach.completeOrder == CompleteOrder.InOrder);
                    break;
                case ReachUnitsSavedObjective units:
                    // The game has no rule that completes a "some" one.
                    node.Kind = units.completeOrder == CompleteOrder.CompleteSome
                        ? ObjectiveKind.Never : ObjectiveKind.Reach;
                    SetMode(node, units.completeOrder, units.completeSomePercent);
                    var names = new List<string>();
                    var loaded = Field<List<ReachUnitsObjective.TargetUnit>>(objective, "targets");
                    if (loaded == null)
                        names.AddRange(units.targets.ConvertAll(t => t.TargetUnit));
                    else
                        AddNames(names, loaded);
                    foreach (var name in names)
                        node.Targets.Add(ReachTarget(name, objective.FactionHQ, spawns));
                    MarkReached(node, objective, units.completeOrder == CompleteOrder.InOrder);
                    break;
                case CompleteOtherObjectiveSavedObjective other:
                    node.Kind = ObjectiveKind.CompleteOther;
                    SetMode(node, other.completeOrder, other.completeSomePercent);
                    foreach (var name in Names<Objective>(
                        objective, o => o.SavedObjective.UniqueName, other.targetObjectives))
                        node.Targets.Add(new MissionTarget { Id = name });
                    break;
                default:
                    var type = objective.SavedObjective.ObjectiveTypeEnum;
                    node.Kind = type == ObjectiveType.None ? ObjectiveKind.None
                        : type == ObjectiveType.WaitSeconds ? ObjectiveKind.Wait
                        : type == ObjectiveType.FactionScore ? ObjectiveKind.Score
                        : ObjectiveKind.Unknown;
                    break;
            }
        }

        private static void SetMode(ObjectiveNode node, CompleteOrder order, float share)
        {
            node.Mode = order == CompleteOrder.CompleteAny ? CompleteMode.Any
                : order == CompleteOrder.CompleteSome ? CompleteMode.Some : CompleteMode.All;
            node.Share = share;
        }

        /// <summary>A private field of the game's objective, or null.</summary>
        private static T Field<T>(Objective objective, string name) where T : class
        {
            var field = AccessTools.Field(objective.GetType(), name);
            return field == null ? null : field.GetValue(objective) as T;
        }

        /// <summary>
        /// The targets the game resolved when it loaded the objective: a name it could not find is not
        /// among them, and must not be taken for something done.
        /// </summary>
        private static IEnumerable<string> Names<T>(Objective objective, Func<T, string> id, List<string> saved)
        {
            var items = Field<List<T>>(objective, "allItems");
            if (items == null)
                return saved;
            var names = new List<string>(items.Count);
            foreach (var item in items)
                names.Add(id(item));
            return names;
        }

        /// <summary>The game leaves the unit null for a name it could not find.</summary>
        private static void AddNames(List<string> names, List<ReachUnitsObjective.TargetUnit> targets)
        {
            foreach (var target in targets)
            {
                if (target.Unit != null)
                    names.Add(target.Unit.UniqueName);
            }
        }

        /// <summary>Applies the running objective's own list of what it has not counted yet.</summary>
        private static void MarkCounted<T>(
            ObjectiveNode node, Objective objective, Func<T, string> id, bool inOrder)
        {
            if (objective.Status != ObjectiveStatus.Running)
                return;
            var list = Field<IObjectiveList<T>>(objective, "completeList");
            if (list == null)
                return;
            var remaining = new HashSet<string>();
            list.ForeachNotComplete(item => remaining.Add(id(item)));
            TargetRules.MarkRemaining(node.Targets, remaining, inOrder);
        }

        /// <summary>Reach-unit objectives keep their own list instead of a completeList.</summary>
        private static void MarkReached(ObjectiveNode node, Objective objective, bool inOrder)
        {
            if (objective.Status != ObjectiveStatus.Running)
                return;
            var toCheck = Field<List<ReachUnitsObjective.TargetUnit>>(objective, "toCheck");
            if (toCheck == null)
                return;
            var remaining = new List<string>();
            AddNames(remaining, toCheck);
            TargetRules.MarkRemaining(node.Targets, remaining, inOrder);
        }

        private static MissionTarget AirbaseTarget(string name, FactionHQ hq)
        {
            var target = new MissionTarget { Id = name };
            Airbase airbase;
            // The game counts an airbase it cannot find as captured.
            if (!FactionRegistry.airbaseLookup.TryGetValue(name, out airbase) || airbase == null)
            {
                target.Done = true;
                return target;
            }
            target.Done = hq != null && airbase.CurrentHQ == hq;
            if (airbase.center != null)
                target.Position = ToPoint(airbase.center.GlobalPosition());
            return target;
        }

        private static MissionTarget DestroyTarget(string name, Dictionary<string, Spawn> spawns)
        {
            var target = new MissionTarget { Id = name };
            Unit unit;
            if (!UnitRegistry.TryGetUnit(name, out unit, includeDestroyed: true))
                SetMissing(target, spawns);
            else if (unit == null || unit.disabled)
                target.Done = true;
            else
            {
                target.Owner = OwnerOf(unit);
                target.Position = SeenByAttacker(unit);
            }
            return target;
        }

        private static MissionTarget ReachTarget(string name, FactionHQ hq, Dictionary<string, Spawn> spawns)
        {
            var target = new MissionTarget { Id = name };
            Unit unit;
            if (!UnitRegistry.TryGetUnit(name, out unit) || unit == null)
            {
                SetMissing(target, spawns);
                return target;
            }
            target.Owner = OwnerOf(unit);
            if (hq != null && unit.NetworkHQ == hq)
                target.Position = ToPoint(unit.GlobalPosition());
            else
                target.Position = LastKnown(hq, unit);
            return target;
        }

        private static void SetMissing(MissionTarget target, Dictionary<string, Spawn> spawns)
        {
            target.Missing = true;
            Spawn spawn;
            if (!spawns.TryGetValue(target.Id, out spawn))
            {
                // It was there from the start, so it is gone for good.
                target.Omitted = true;
                return;
            }
            target.Owner = spawn.Faction;
            target.Omitted = !spawn.Pending;
        }

        private static string OwnerOf(Unit unit)
        {
            return unit.NetworkHQ == null ? "" : unit.NetworkHQ.faction.factionName;
        }

        /// <summary>
        /// Where the side that does not own the unit last saw it. Never the live position: the graph must
        /// not tell a commander more than its side has spotted.
        /// </summary>
        private static MapPoint? SeenByAttacker(Unit unit)
        {
            foreach (var hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == unit.NetworkHQ)
                    continue;
                var position = LastKnown(hq, unit);
                if (position.HasValue)
                    return position;
            }
            return null;
        }

        private static MapPoint? LastKnown(FactionHQ hq, Unit unit)
        {
            var tracked = hq == null ? null : hq.GetTrackingData(unit.persistentID);
            if (tracked == null)
                return null;
            return ToPoint(tracked.lastKnownPosition);
        }

        private static MissionTarget SpotTarget(string name, FactionHQ hq, Dictionary<string, Spawn> spawns)
        {
            var target = new MissionTarget { Id = name };
            Unit unit;
            if (!UnitRegistry.TryGetUnit(name, out unit) || unit == null)
            {
                SetMissing(target, spawns);
                return target;
            }
            target.Owner = OwnerOf(unit);
            target.Position = LastKnown(hq, unit);
            // What is tracked is spotted.
            target.Done = target.Position.HasValue;
            // A wreck that was never spotted never will be.
            if (!target.Done && unit.disabled)
            {
                target.Missing = true;
                target.Omitted = true;
            }
            return target;
        }

        private static void ReadOutcomes(ObjectiveNode node, Objective objective)
        {
            var executed = objective.SavedObjective.executionSettings;
            var sometimes = IsRandom(executed, objective.Outcomes.Count);
            foreach (var outcome in objective.Outcomes)
            {
                var settings = outcome.SavedOutcome.executionSettings;
                switch (outcome)
                {
                    case StartObjectiveOutcome start:
                        AddLinks(node.Starts, start.objectivesToStart, sometimes, settings);
                        break;
                    case CompleteObjectiveOutcome complete:
                        AddLinks(
                            complete.Saved.options == CompleteObjectiveOutcome.Options.Stop
                                ? node.Stops : node.Completes,
                            complete.objectivesToStart, sometimes, settings);
                        break;
                    case EndGameOutcome end:
                        node.Ends = end.Saved.endType == EndType.Victory ? EndKind.Victory : EndKind.Defeat;
                        node.EndsRandom = sometimes;
                        break;
                }
            }
        }

        private static void AddLinks(
            List<MissionLink> links, List<Objective> targets, bool sometimes, RandomExecutionSettings settings)
        {
            if (targets == null)
                return;
            var random = sometimes || IsRandom(settings, targets.Count);
            foreach (var target in targets)
                links.Add(new MissionLink { Id = target.SavedObjective.UniqueName, Random = random });
        }

        /// <summary>Only some of the items are executed.</summary>
        private static bool IsRandom(RandomExecutionSettings settings, int count)
        {
            if (settings == null)
                return false;
            switch (settings.executionMode)
            {
                case ExecutionMode.FixedCount: return settings.maxCount < count;
                case ExecutionMode.RandomCount: return settings.minCount < count;
                case ExecutionMode.Probabilistic: return true;
                default: return false;
            }
        }

        private static void ReadAirbases(MissionGraph graph)
        {
            foreach (var entry in FactionRegistry.airbaseLookup)
            {
                var airbase = entry.Value;
                if (airbase == null || airbase.center == null || airbase.SavedAirbase == null || airbase.disabled)
                    continue;
                Unit carrier;
                // A carrier cannot be captured or held, and its position is not ours to know.
                if (airbase.TryGetAttachedUnit(out carrier))
                    continue;
                graph.Sites.Add(new MissionSite
                {
                    Id = entry.Key,
                    Kind = SiteKind.Airbase,
                    Owner = airbase.CurrentHQ == null ? "" : airbase.CurrentHQ.faction.factionName,
                    Capturable = airbase.SavedAirbase.Capturable,
                    Position = ToPoint(airbase.center.GlobalPosition()),
                    Radius = airbase.GetRadius()
                });
            }
        }

        private static void ReadFactories(MissionGraph graph)
        {
            foreach (var persistent in UnitRegistry.persistentUnitLookup.Values)
            {
                var building = persistent.unit as Building;
                Factory factory;
                if (building == null || building.disabled || !building.TryGetComponent(out factory)
                    || factory.factoryType == Factory.FactoryType.None)
                    continue;

                var site = new MissionSite
                {
                    // The name objectives use for the same unit.
                    Id = string.IsNullOrEmpty(building.UniqueName)
                        ? building.persistentID.ToString() : building.UniqueName,
                    Kind = SiteKind.FactorySite,
                    Owner = building.NetworkHQ == null ? "" : building.NetworkHQ.faction.factionName,
                    Position = ToPoint(building.GlobalPosition())
                };
                foreach (var hq in FactionRegistry.GetAllHQs())
                {
                    if (hq != null && hq.GetTrackingData(building.persistentID) != null)
                        site.KnownTo.Add(hq.faction.factionName);
                }
                graph.Sites.Add(site);
            }
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }
    }
}
