using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The air side of one commander: where AI aircraft are wanted, what to put up, and the tasks only
    /// players can do. It follows the ground plan and changes nothing in it. One per side and mission.
    /// </summary>
    internal class AirPlanner
    {
        private class NukeTarget
        {
            public string Id;
            public MapPoint Position;
            public List<string> Members;
            public float Value;
            /// <summary>How far from its position its buildings are.</summary>
            public float Reach;
            /// <summary>Every member it has been seen with.</summary>
            public HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
        }

        private readonly Random random;
        /// <summary>Aircraft id to the mission it is on.</summary>
        private Dictionary<string, string> assigned = new Dictionary<string, string>();
        /// <summary>Where each mission of the last tick was.</summary>
        private Dictionary<string, MapPoint> places = new Dictionary<string, MapPoint>();
        /// <summary>What was last chosen to be put up for each mission.</summary>
        private Dictionary<string, AircraftChoice> choices = new Dictionary<string, AircraftChoice>();
        /// <summary>The defence of the base under cover, and when it was last under threat.</summary>
        private Operation covered;
        private float coveredAt;
        /// <summary>The groups of air defences being jammed, by name.</summary>
        private HashSet<string> heavy = new HashSet<string>();
        /// <summary>The group each covered task's SEAD is for, by the task's key.</summary>
        private Dictionary<string, string> jammed = new Dictionary<string, string>();
        private NukeTarget nuke;
        /// <summary>Since when there has been no warhead for it in store.</summary>
        private float? unarmedSince;
        /// <summary>Every nuclear target there has been a task for, by name.</summary>
        private readonly Dictionary<string, MapPoint> offered =
            new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        /// <summary>Where a nuclear target was mostly destroyed, and when.</summary>
        private readonly List<KeyValuePair<MapPoint, float>> struck = new List<KeyValuePair<MapPoint, float>>();

        /// <summary>Since when each kind of support has been waited for.</summary>
        private readonly Dictionary<AirMissionKind, float> waiting = new Dictionary<AirMissionKind, float>();

        /// <summary>Every support aircraft seen: when first, and what it carried.</summary>
        private readonly Dictionary<string, KeyValuePair<float, AirCapability>> carriers =
            new Dictionary<string, KeyValuePair<float, AirCapability>>(StringComparer.Ordinal);
        /// <summary>Those up too long, which count for nothing.</summary>
        private readonly HashSet<string> lingering = new HashSet<string>(StringComparer.Ordinal);

        public AirPlanner(Random random)
        {
            this.random = random;
        }

        public AirPlan Plan(Situation situation, Plan plan)
        {
            var air = new AirPlan();
            var main = plan.MainAttack;
            var bases = plan.Operations.Concat(plan.Unmanned)
                .Where(o => o.Kind == OperationKind.Defend
                    && situation.Sites.Any(s => s.Id == o.TargetId && s.Kind == SiteKind.Airbase))
                .ToList();
            var threatened = Threatened(situation, bases);
            AddMissions(situation, plan, air, threatened);
            KeepPlaces(situation, air);
            if (situation.Input.Air != null)
                Man(situation, air);
            AddTasks(situation, plan, air, threatened);
            Withdraw(situation, plan);
            return air;
        }

        /// <summary>
        /// The base under cover while it is threatened, else another that is. A threat that comes and goes
        /// does not take the cover with it at once.
        /// </summary>
        private Operation Threatened(Situation situation, List<Operation> bases)
        {
            var now = situation.Input.Now;
            var found = bases.FirstOrDefault(o => covered != null && o.TargetId == covered.TargetId)
                ?? bases.FirstOrDefault();
            if (found != null)
                coveredAt = now;
            else if (covered != null && now - coveredAt <= situation.Options.CoverLinger
                && situation.Sites.Any(s => s.Id == covered.TargetId && s.Owner == situation.Input.Faction))
                found = covered;
            return covered = found;
        }

        /// <summary>The most urgent first.</summary>
        private void AddMissions(Situation situation, Plan plan, AirPlan air, Operation threatened)
        {
            Action<AirMissionKind, string, MapPoint, int, IEnumerable<string>> add =
                (kind, target, at, wanted, members) =>
            {
                if (air.Missions.Any(m => m.Kind == kind && m.TargetId == target))
                    return;
                var mission = new AirMission { Kind = kind, TargetId = target, Position = at, Wanted = wanted };
                if (members != null)
                    mission.Members.AddRange(members);
                air.Missions.Add(mission);
            };
            if (threatened != null)
                add(AirMissionKind.Cap, threatened.TargetId, threatened.Position, situation.Options.CapAircraft, null);

            var main = plan.MainAttack;
            var wasHeavy = heavy;
            heavy = new HashSet<string>();
            if (main != null)
            {
                var covering = Covering(situation, main.Position).ToList();
                foreach (var defence in situation.AirDefences.Where(g => covering.Contains(g)
                    || (main.Kind == OperationKind.SuppressAirDefence && g.Name == main.TargetId)))
                {
                    var jam = Heavy(situation, defence, wasHeavy.Contains(defence.Name));
                    if (jam)
                        heavy.Add(defence.Name);
                    add(
                        jam ? AirMissionKind.Sead : AirMissionKind.Dead, defence.Name, defence.Position,
                        jam ? 1 : situation.Options.DeadAircraft,
                        (jam ? Radars(situation, defence) : defence.Members).Select(c => c.Id));
                }

                if (main.Kind != OperationKind.SuppressAirDefence)
                {
                    var site = situation.Sites.FirstOrDefault(s => s.Id == main.TargetId);
                    var radius = site == null ? situation.Input.Intel.SiteRadius : situation.Radius(site);
                    var defended = situation.Defenders(main.Position, radius) > 0f;
                    if (main.Kind != OperationKind.Capture || defended)
                        add(
                            AirMissionKind.Strike, main.TargetId, main.Position, situation.Options.StrikeAircraft,
                            main.Members);
                    else if (covering.Count == 0)
                        add(AirMissionKind.Transport, main.TargetId, main.Position, 1, null);
                }
            }
            var recon = plan.Operations.FirstOrDefault(o => o.Kind == OperationKind.Recon);
            if (recon != null)
                add(AirMissionKind.Recon, recon.TargetId, recon.Position, 1, null);
            // Behind the first combat mission, which so has the only free place, and before the rest, which
            // would otherwise take every one there is.
            air.Missions.InsertRange(Math.Min(1, air.Missions.Count), Support(situation));
        }

        /// <summary>
        /// Supply and repair runs for what has been waiting. A need gets no more of them within the cooldown
        /// than the side may have at once; those already up count, and keep their mission first. A small air
        /// force has one at most, and combat always keeps a place.
        /// </summary>
        private List<AirMission> Support(Situation situation)
        {
            var found = new List<AirMission>();
            var force = situation.Input.Air;
            lingering.Clear();
            if (!situation.Input.Supply || force == null)
            {
                waiting.Clear();
                return found;
            }
            var options = situation.Options;
            var now = situation.Input.Now;
            var carrying = force.Flying.Where(u => u.Id != null && AirChooser.Carries(u.Can)).ToList();
            foreach (var unit in carrying.Where(u => !u.Coming))
            {
                KeyValuePair<float, AirCapability> seen;
                if (!carriers.TryGetValue(unit.Id, out seen))
                    carriers.Add(unit.Id, new KeyValuePair<float, AirCapability>(now, unit.Can));
                else if (now - seen.Key >= options.SupportCooldown)
                    lingering.Add(unit.Id);
            }
            var live = carrying.Where(u => !u.Spent && !lingering.Contains(u.Id)).ToList();
            var flights = force.Limit <= 1 ? 0
                : force.Limit < options.SupportManyFrom ? Math.Min(1, options.SupportFlights)
                : options.SupportFlights;

            var due = new List<KeyValuePair<AirMission, int>>();
            Action<AirMissionKind, MapPoint?> look = (kind, at) =>
            {
                if (!at.HasValue || !Sane.Point(at.Value))
                {
                    waiting.Remove(kind);
                    return;
                }
                float since;
                if (!waiting.TryGetValue(kind, out since))
                    waiting[kind] = since = now;
                if (now - since < options.SupportFlightDelay)
                    return;
                var up = live.Count(u => AirChooser.Serves(u.Can, kind));
                var lately = carriers.Values.Count(
                    c => now - c.Key < options.SupportCooldown && AirChooser.Serves(c.Value, kind))
                    + live.Count(u => u.Coming && AirChooser.Serves(u.Can, kind));
                // One that nothing can fly must not take the place of one that can be flown.
                var can = force.Types.Any(
                    t => t.Available > 0 && t.Loadouts.Any(l => AirChooser.Serves(l.Can, kind)));
                var wanted = up + (can ? Math.Max(0, flights - lately) : 0);
                if (wanted > 0)
                    due.Add(new KeyValuePair<AirMission, int>(
                        new AirMission { Kind = kind, TargetId = "waiting", Position = at.Value }, wanted));
            };
            look(AirMissionKind.Supply, force.Rearm);
            look(AirMissionKind.NavalSupply, force.NavalRearm);
            look(AirMissionKind.Repair, force.Repair);

            var served = due.Select(d => d.Key.Kind).ToList();
            var places = Math.Max(0, flights - live.Count(u => !served.Any(k => AirChooser.Serves(u.Can, k))));
            // New ones only into places that leave one for combat.
            var free = Math.Max(0, force.Limit - 1 - carrying.Count);
            var ordered = due.OrderByDescending(d => live.Any(u => AirChooser.Serves(u.Can, d.Key.Kind))).ToList();
            // One to each need before any gets its second.
            for (var round = 1; round <= flights; round++)
            {
                foreach (var need in ordered)
                {
                    var mission = need.Key;
                    if (mission.Wanted >= round || mission.Wanted >= need.Value || places <= 0)
                        continue;
                    if (mission.Wanted >= live.Count(u => AirChooser.Serves(u.Can, mission.Kind)))
                    {
                        if (free <= 0)
                            continue;
                        free--;
                    }
                    mission.Wanted++;
                    places--;
                }
            }
            found.AddRange(ordered.Select(d => d.Key).Where(m => m.Wanted > 0));
            return found;
        }

        /// <summary>
        /// What can be jammed at a group of air defences: its own radars, and those beside it, which need
        /// not be able to shoot.
        /// </summary>
        private static List<Contact> Radars(Situation situation, AirDefenceGroup group)
        {
            return situation.Contacts.Where(c => c.Radar && group.Members.Any(m => m == c
                || Situation.Distance(m.Position, c.Position) <= situation.Input.Intel.SiteRadius)).ToList();
        }

        private static bool Heavy(Situation situation, AirDefenceGroup group, bool was)
        {
            if (Radars(situation, group).Count == 0)
                return false;
            var options = situation.Options;
            var kept = was ? options.HeavyKept : 1f;
            return group.Members.Sum(c => c.Strength.AntiAir) >= options.HeavyAirDefence * kept
                || group.Members.Any(c => c.AirRange >= options.HeavyAirReach);
        }

        private static IEnumerable<AirDefenceGroup> Covering(Situation situation, MapPoint at)
        {
            var ids = new HashSet<string>(situation.Input.Geography.Covering(at).Select(c => c.ContactId));
            return situation.AirDefences.Where(g => g.Members.Any(c => ids.Contains(c.Id)));
        }

        private void KeepPlaces(Situation situation, AirPlan air)
        {
            var now = new Dictionary<string, MapPoint>();
            foreach (var mission in air.Missions)
            {
                MapPoint last;
                if (places.TryGetValue(mission.Key, out last)
                    && Situation.Distance(last, mission.Position) < situation.Options.AirMove)
                    mission.Position = last;
                now[mission.Key] = mission.Position;
            }
            places = now;
        }

        /// <summary>
        /// Aircraft stay on their mission; free ones, then new ones, go where they are short, one to each
        /// mission before any gets its next.
        /// </summary>
        private void Man(Situation situation, AirPlan air)
        {
            var force = situation.Input.Air;
            var flying = force.Flying.Where(u => u.Id != null).GroupBy(u => u.Id).Select(same => same.First())
                .OrderBy(u => u.Id, StringComparer.Ordinal).ToList();
            var free = flying
                .Where(u => !u.Spent && (u.Can & AirCapability.Nuclear) == 0 && !lingering.Contains(u.Id)).ToList();
            // Those already on a mission first, then new ones to what they were put up for, as far as there
            // is room.
            Func<AirUnit, string> on = u =>
            {
                string key;
                assigned.TryGetValue(u.Id, out key);
                return key;
            };
            foreach (var wanted in new[] { on, u => u.SpawnedFor })
            {
                foreach (var unit in free.ToList())
                {
                    var key = wanted(unit);
                    var mission = air.Missions.FirstOrDefault(m => m.Key == key
                        && m.Aircraft.Count < m.Wanted && AirChooser.Serves(unit.Can, m.Kind));
                    if (mission == null)
                        continue;
                    mission.Aircraft.Add(unit.Id);
                    free.Remove(unit);
                }
            }
            var rounds = air.Missions.Count == 0 ? 0 : air.Missions.Max(m => m.Wanted);
            for (var round = 1; round <= rounds; round++)
            {
                foreach (var mission in air.Missions)
                {
                    if (mission.Aircraft.Count >= Math.Min(round, mission.Wanted))
                        continue;
                    var nearest = free.Where(u => AirChooser.Serves(u.Can, mission.Kind))
                        .OrderBy(u => Situation.Distance(u.Position, mission.Position))
                        .ThenBy(u => u.Id, StringComparer.Ordinal).FirstOrDefault();
                    if (nearest == null)
                        continue;
                    free.Remove(nearest);
                    mission.Aircraft.Add(nearest.Id);
                }
            }
            Spawn(situation, air, flying.Count, rounds);
            CoverTheBase(air, flying);

            assigned = new Dictionary<string, string>();
            foreach (var mission in air.Missions)
            {
                foreach (var id in mission.Aircraft)
                    assigned[id] = mission.Key;
            }
        }

        private void Spawn(Situation situation, AirPlan air, int flying, int rounds)
        {
            var force = situation.Input.Air;
            var slots = Math.Max(0, Math.Min(force.Limit - flying, force.Supply - force.Reserve));
            var stock = force.Types.Where(t => t.Id != null).GroupBy(t => t.Id)
                .ToDictionary(same => same.Key, same => same.First().Available);
            var homes = situation.Sites
                .Where(s => s.Owner == situation.Input.Faction && s.Kind == SiteKind.Airbase).ToList();
            var chosen = new Dictionary<string, AircraftChoice>();
            for (var round = 1; round <= rounds; round++)
            {
                foreach (var mission in air.Missions)
                {
                    if (air.Spawns.Count >= slots)
                        break;
                    var coming = mission.Aircraft.Count + air.Spawns.Count(s => s.MissionKey == mission.Key);
                    if (coming >= Math.Min(round, mission.Wanted))
                        continue;
                    var distance = homes.Count == 0
                        ? 0f : homes.Min(s => Situation.Distance(s.Position, mission.Position));
                    var types = force.Types.Where(t => t.Id != null && stock[t.Id] > 0).ToList();
                    AircraftChoice choice;
                    // The same as last time while it can still be had.
                    if (!choices.TryGetValue(mission.Key, out choice)
                        || !types.Any(t => t.Id == choice.Type && (t.Range <= 0f || distance <= t.Range)
                            && t.Loadouts.Any(l => l.Id == choice.Loadout
                                && AirChooser.Serves(l.Can, mission.Kind))))
                        choice = AirChooser.Choose(types, mission.Kind, distance, random);
                    if (choice == null)
                        continue;
                    chosen[mission.Key] = choice;
                    stock[choice.Type]--;
                    air.Spawns.Add(new AirSpawn
                    {
                        MissionKey = mission.Key, Type = choice.Type, Loadout = choice.Loadout
                    });
                }
            }
            choices = chosen;
        }

        /// <summary>A threatened base with no cover and none to come takes it from the least urgent mission.</summary>
        private void CoverTheBase(AirPlan air, List<AirUnit> flying)
        {
            if (covered == null)
                return;
            var cap = air.Missions.FirstOrDefault(m => m.Kind == AirMissionKind.Cap && m.TargetId == covered.TargetId);
            if (cap == null || cap.Aircraft.Count > 0 || air.Spawns.Any(s => s.MissionKey == cap.Key))
                return;
            foreach (var mission in Enumerable.Reverse(air.Missions))
            {
                var id = mission.Aircraft.FirstOrDefault(
                    a => flying.Any(u => u.Id == a && AirChooser.Serves(u.Can, cap.Kind)));
                if (id == null)
                    continue;
                mission.Aircraft.Remove(id);
                cap.Aircraft.Add(id);
                return;
            }
        }

        private void AddTasks(Situation situation, Plan plan, AirPlan air, Operation threatened)
        {
            var main = plan.MainAttack;
            var used = new HashSet<string>();
            var now = new Dictionary<string, string>();
            if (main != null && (main.Kind == OperationKind.Strike || main.Kind == OperationKind.Interdict))
                AddSead(situation, air, main, used, now);
            var target = Nuke(situation, plan);
            if (target != null)
            {
                var operation = new Operation
                {
                    Kind = OperationKind.Nuke, TargetId = target.Id, Position = target.Position,
                    Members = target.Members.ToList(), Score = new Score { Value = target.Value }
                };
                air.Tasks.Add(operation);
                AddSead(situation, air, operation, used, now);
            }
            jammed = now;

            if (threatened != null)
            {
                var mission = air.Missions.First(
                    m => m.Kind == AirMissionKind.Cap && m.TargetId == threatened.TargetId);
                air.Tasks.Add(new Operation
                {
                    Kind = OperationKind.Cap, TargetId = threatened.TargetId, Position = mission.Position,
                    Score = new Score { Value = threatened.Score.Value }
                });
            }
        }

        /// <summary>For the strongest radar air defence over the task's target, the same while it is there.</summary>
        private void AddSead(
            Situation situation, AirPlan air, Operation task, HashSet<string> used, Dictionary<string, string> now)
        {
            string last;
            jammed.TryGetValue(task.Key, out last);
            var group = Covering(situation, task.Position)
                .Where(g => !used.Contains(g.Name) && Radars(situation, g).Count > 0)
                .OrderByDescending(g => g.Name == last)
                .ThenByDescending(g => g.Members.Sum(c => c.Strength.AntiAir))
                .ThenBy(g => g.Name, StringComparer.Ordinal).FirstOrDefault();
            if (group == null)
                return;
            used.Add(group.Name);
            now[task.Key] = group.Name;
            air.Tasks.Add(new Operation
            {
                Kind = OperationKind.Sead, TargetId = group.Name, Position = group.Position, Link = task.Key,
                Members = Radars(situation, group).Select(c => c.Id).ToList(),
                Score = new Score { Value = task.Score.Value }
            });
        }

        /// <summary>Whether our own side is there, or on its way to take it.</summary>
        private static bool Unsafe(Situation situation, Plan plan, string id, MapPoint at)
        {
            var range = situation.Options.NukeSafety;
            var faction = situation.Input.Faction;
            var main = plan.MainAttack;
            return situation.Sites.Any(s => s.Id == id && s.Owner == faction)
                || (main != null && main.Kind == OperationKind.Capture
                    && Situation.Distance(main.Position, at) <= range)
                || situation.Units.Any(u => u.Class != UnitClass.Aircraft && u.Class != UnitClass.Building
                    && Situation.Distance(u.Position, at) <= range);
        }

        /// <summary>A target that has become unsafe fails its task, whoever has claimed it.</summary>
        private void Withdraw(Situation situation, Plan plan)
        {
            foreach (var target in offered.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Where(t => Unsafe(situation, plan, t.Key, t.Value)))
            {
                plan.Decisions.Add(new Decision
                {
                    Kind = OperationKind.Nuke, TargetId = target.Key, Verdict = Verdict.Blocked,
                    Reason = "withdrawn for safety", GivenUp = true
                });
            }
        }

        /// <summary>
        /// The enemy base, factory or cluster of buildings with the most spotted on it, the same while it is
        /// still one.
        /// </summary>
        private NukeTarget Nuke(Situation situation, Plan plan)
        {
            var options = situation.Options;
            var at = situation.Input.Now;
            var targets = NukeTargets(situation, nuke);
            var current = nuke == null ? null : targets.FirstOrDefault(t => t.Id == nuke.Id);
            if (nuke != null)
            {
                // Only what is really gone counts, not what a new look has grouped differently.
                var standing = new HashSet<string>(situation.Contacts
                    .Where(c => c.Class == UnitClass.Building).Select(c => c.Id)
                    .Concat(situation.Sites.Where(s => s.Kind == SiteKind.FactorySite).Select(s => s.Id)));
                if (nuke.Seen.Count(m => !standing.Contains(m)) * 2 >= nuke.Seen.Count)
                {
                    struck.Add(new KeyValuePair<MapPoint, float>(nuke.Position, at));
                    current = null;
                }
            }
            struck.RemoveAll(s => at - s.Value > options.Cooldown);
            // Warheads loaded onto an aircraft leave the store, so it outlasts them, for a while.
            unarmedSince = situation.Input.Warheads > 0 ? (float?)null : unarmedSince ?? at;
            var spent = unarmedSince.HasValue && at - unarmedSince.Value > options.WarheadGrace;

            if (!situation.Input.NuclearAllowed)
                return nuke = null;
            if (current != null && !spent && !Unsafe(situation, plan, current.Id, current.Position))
            {
                current.Seen.UnionWith(nuke.Seen);
                return nuke = current;
            }
            if (situation.Input.Warheads <= 0)
                return nuke = null;
            nuke = targets
                .Where(t => !Unsafe(situation, plan, t.Id, t.Position)
                    && !struck.Any(s => Situation.Distance(s.Key, t.Position) <= situation.Input.Intel.SiteRadius))
                .OrderByDescending(t => t.Value).ThenBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault();
            if (nuke != null)
                offered[nuke.Id] = nuke.Position;
            return nuke;
        }

        /// <summary>
        /// Only what has been spotted: buildings in the side's memory and factories it tracks. The current
        /// target keeps its place and its buildings, and has first call on those around it.
        /// </summary>
        private static List<NukeTarget> NukeTargets(Situation situation, NukeTarget current)
        {
            var faction = situation.Input.Faction;
            var found = new List<NukeTarget>();
            var buildings = situation.Contacts.Where(c => c.Class == UnitClass.Building).ToList();
            var sites = situation.Sites
                .Where(s => !string.IsNullOrEmpty(s.Owner) && s.Owner != faction
                    && (s.Kind == SiteKind.Airbase
                        || (s.Kind == SiteKind.FactorySite && s.KnownTo.Contains(faction))))
                .OrderByDescending(s => current != null && s.Id == current.Id).ToList();
            Action<string, MapPoint, float, List<string>, float> add = (id, position, reach, members, bonus) =>
                found.Add(new NukeTarget
                {
                    Id = id, Position = position, Reach = reach, Members = members,
                    Value = Math.Min(1f, (members.Count + bonus) / 6f),
                    Seen = new HashSet<string>(members, StringComparer.Ordinal)
                });

            if (current != null && !situation.Sites.Any(s => s.Id == current.Id))
            {
                var kept = buildings.Where(b => current.Seen.Contains(b.Id)
                    || Situation.Distance(b.Position, current.Position) <= current.Reach).ToList();
                buildings.RemoveAll(kept.Contains);
                if (kept.Count > 0)
                    add(current.Id, current.Position, current.Reach, kept.Select(b => b.Id).ToList(), 0f);
            }
            foreach (var site in sites)
            {
                var factory = site.Kind == SiteKind.FactorySite;
                var radius = situation.Radius(site);
                var there = buildings.Where(b => Situation.Distance(b.Position, site.Position) <= radius).ToList();
                buildings.RemoveAll(there.Contains);
                var members = there.Select(b => b.Id).ToList();
                if (factory && !members.Contains(site.Id))
                    members.Add(site.Id);
                if (factory || members.Count >= situation.Options.NukeBuildings
                    || (current != null && site.Id == current.Id && members.Count > 0))
                    add(site.Id, site.Position, radius, members, 1f);
            }
            // Every turn takes its first one out, so this ends.
            var spread = situation.Input.Intel.SiteRadius;
            while (buildings.Count > 0)
            {
                var first = buildings[0];
                var cluster = buildings
                    .Where(b => b == first || Situation.Distance(b.Position, first.Position) <= spread).ToList();
                buildings.RemoveAll(cluster.Contains);
                if (cluster.Count >= situation.Options.NukeBuildings)
                    add(
                        first.Id, new MapPoint(cluster.Average(b => b.Position.X), cluster.Average(b => b.Position.Z)),
                        spread, cluster.Select(b => b.Id).ToList(), 0f);
            }
            return found;
        }
    }
}
