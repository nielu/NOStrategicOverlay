using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>One possible operation, on its way through scoring.</summary>
    internal class Candidate
    {
        public OperationKind Kind;
        public string TargetId;
        public MapPoint Position;
        /// <summary>The size of the target's area.</summary>
        public float Radius;
        public float Value;
        public string For;
        /// <summary>Known anti-armour at the target.</summary>
        public float Defenders;
        public bool NeedsCapture;
        public float Information = 1f;
        public float AirDefence = 1f;
        /// <summary>The share of the minimum that will do: under 1 for an attack already running.</summary>
        public float Share = 1f;
        /// <summary>Not for a goal: proposed because no goal could be attacked.</summary>
        public bool Opportunity;
        /// <summary>A running attack that waits for its vehicles.</summary>
        public bool Suspended;
        /// <summary>Suspended and still without the vehicles.</summary>
        public bool Starved;
        /// <summary>A running attack whose group has set off.</summary>
        public bool Left;
        /// <summary>For a defence: the contacts it answers.</summary>
        public List<string> Threats;
        /// <summary>See Operation.Members.</summary>
        public List<string> Members = new List<string>();
        /// <summary>Why it cannot be done now, or null.</summary>
        public string Block;
        /// <summary>Given up in this tick.</summary>
        public bool GivenUp;
        /// <summary>An attack blocked for want of free vehicles.</summary>
        public bool TooFew;
        /// <summary>A strike's target that is not spotted: there is nothing to point at.</summary>
        public bool Unseen;
        /// <summary>An enemy depot, dump or supply truck, or the defence of one of ours.</summary>
        public bool Supply;

        public float Minimum;
        public float Desired;
        public Score Score;
        /// <summary>Seconds until the vehicles it was scored with are all there.</summary>
        public float Eta;

        public string Key { get { return Kind + ":" + TargetId; } }
    }

    /// <summary>Enemy air defences side by side: one thing to suppress.</summary>
    internal class AirDefenceGroup
    {
        /// <summary>The id of a member it has or had; the same while any member remains.</summary>
        public string Name;
        /// <summary>The middle of its members.</summary>
        public MapPoint Position;
        public List<Contact> Members;
    }

    /// <summary>What could be done, from goals and what the side knows. No forces, no memory of past ticks.</summary>
    internal static class Proposer
    {
        /// <summary>Tells apart a group named after a contact that left a group of the same name.</summary>
        public const char NameSuffix = '+';

        /// <summary>Capture, Strike and Interdict.</summary>
        /// <param name="threats">Contacts that a defence answers: not also convoys.</param>
        public static List<Candidate> Attacks(
            Situation situation, ICollection<string> threats, Dictionary<string, HashSet<string>> convoys,
            Dictionary<string, HashSet<string>> clusters, Dictionary<string, HashSet<string>> supplies)
        {
            var attacks = new List<Candidate>();
            attacks.AddRange(Captures(situation));
            attacks.AddRange(Strikes(situation, clusters));
            attacks.AddRange(Interdictions(situation, attacks, threats, convoys, supplies));
            return attacks;
        }

        private static IEnumerable<Candidate> Captures(Situation situation)
        {
            foreach (var goal in situation.Goals.Where(g => g.Kind == GoalKind.Capture))
            {
                var site = situation.Sites.FirstOrDefault(s => s.Id == goal.TargetId);
                if (site != null && site.Owner == situation.Input.Faction)
                    continue;
                if (site == null)
                {
                    yield return new Candidate
                    {
                        Kind = OperationKind.Capture, TargetId = goal.TargetId, Value = goal.Value,
                        NeedsCapture = true, Block = "not a base ground units can reach"
                    };
                    continue;
                }
                yield return Capture(situation, site, goal.Value);
            }
        }

        /// <summary>Bases that are not ours and that no goal names.</summary>
        public static List<Candidate> Opportunities(Situation situation, List<Candidate> attacks)
        {
            var found = new List<Candidate>();
            foreach (var site in situation.Sites.Where(
                s => s.Kind == SiteKind.Airbase && s.Capturable && s.Owner != situation.Input.Faction
                    && !attacks.Any(a => a.Kind == OperationKind.Capture && a.TargetId == s.Id)))
            {
                var candidate = Capture(situation, site, situation.Options.OpportunityValue);
                candidate.Opportunity = true;
                found.Add(candidate);
            }
            return found;
        }

        private static Candidate Capture(Situation situation, MissionSite site, float value)
        {
            var candidate = new Candidate
            {
                Kind = OperationKind.Capture, TargetId = site.Id, Value = value, NeedsCapture = true,
                Position = site.Position, Radius = situation.Radius(site)
            };
            candidate.Defenders = situation.Defenders(site.Position, candidate.Radius);

            var report = situation.Input.Memory.Report(site, situation.Input.Now, situation.Input.Intel);
            if (report.State == SiteKnowledge.NeverScouted)
                candidate.Block = "never scouted";
            else if (report.State == SiteKnowledge.Seen)
                candidate.Information = 0.5f + 0.5f * report.Confidence;
            else
                candidate.Information = 0.5f + 0.5f * (float)Math.Pow(
                    0.5, Math.Max(0f, situation.Input.Now - report.Time) / situation.Options.EmptyHalfLife);
            return candidate;
        }

        /// <summary>
        /// Only targets the side tracks, or factories it knows of: the goal's own position may be what the
        /// mission knows rather than what we have seen. Targets side by side are one strike.
        /// </summary>
        private static IEnumerable<Candidate> Strikes(
            Situation situation, Dictionary<string, HashSet<string>> clusters)
        {
            var strikes = new List<Candidate>();
            var goals = situation.Goals.Where(g => g.Kind == GoalKind.Destroy)
                .OrderByDescending(g => g.Value).ThenBy(g => g.TargetId, StringComparer.Ordinal);
            foreach (var goal in goals)
            {
                var contact = situation.Contacts.FirstOrDefault(c => c.Id == goal.TargetId);
                var factory = situation.Sites.FirstOrDefault(s => s.Id == goal.TargetId && Known(s, situation));
                if (contact == null && factory == null)
                {
                    strikes.Add(new Candidate
                    {
                        Kind = OperationKind.Strike, TargetId = goal.TargetId, Value = goal.Value,
                        Block = "not spotted", Unseen = true
                    });
                    continue;
                }
                var position = contact != null ? contact.Position : factory.Position;
                var ship = contact != null && contact.Class == UnitClass.Ship;
                var cluster = ship ? null : strikes.FirstOrDefault(
                    s => s.Block == null && Situation.Distance(s.Position, position) <= situation.Input.Intel.SiteRadius);
                if (cluster != null)
                {
                    cluster.Value = Math.Min(1f, cluster.Value + goal.Value);
                    cluster.Members.Add(goal.TargetId);
                    continue;
                }
                strikes.Add(new Candidate
                {
                    Kind = OperationKind.Strike, TargetId = goal.TargetId, Value = goal.Value,
                    Position = position, Radius = situation.Input.Intel.SiteRadius,
                    Members = new List<string> { goal.TargetId },
                    Defenders = situation.Defenders(position, situation.Input.Intel.SiteRadius),
                    Information = contact == null ? 1f
                        : 0.5f + 0.5f * SideMemory.Confidence(contact, situation.Input.Now, situation.Input.Intel),
                    Block = ship ? "ground units cannot attack ships" : null
                });
            }
            Name(strikes, clusters);
            return strikes;
        }

        /// <summary>
        /// A strike keeps the name it had while any of its targets remains, so that it is one operation also
        /// after the target it is named after has gone.
        /// </summary>
        /// <param name="clusters">Every strike so far, by name, with all the targets it has had.</param>
        private static void Name(List<Candidate> strikes, Dictionary<string, HashSet<string>> clusters)
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var strike in strikes.Where(s => !s.Unseen))
            {
                var name = clusters.Where(c => !taken.Contains(c.Key) && c.Value.Overlaps(strike.Members))
                    .Select(c => c.Key).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
                if (name == null)
                {
                    name = strike.TargetId;
                    while (taken.Contains(name) || clusters.ContainsKey(name))
                        name += NameSuffix;
                    clusters.Add(name, new HashSet<string>());
                }
                taken.Add(name);
                clusters[name].UnionWith(strike.Members);
                strike.TargetId = name;
            }
            // A target that is not spotted may be the one a strike is still named after.
            foreach (var unseen in strikes.Where(s => s.Unseen && taken.Contains(s.TargetId)))
                unseen.TargetId += NameSuffix;
        }

        /// <summary>Enemy factories we know of, and groups of enemy vehicles away from any base.</summary>
        /// <param name="convoys">The groups of the last tick, replaced by those of this one.</param>
        private static IEnumerable<Candidate> Interdictions(
            Situation situation, List<Candidate> already, ICollection<string> threats,
            Dictionary<string, HashSet<string>> convoys, Dictionary<string, HashSet<string>> supplies)
        {
            var found = new List<Candidate>();
            var radius = situation.Input.Intel.SiteRadius;
            Func<MapPoint, bool> covered = at => already.Concat(found)
                .Any(c => c.Block == null && c.Kind != OperationKind.Capture && Situation.Distance(c.Position, at) <= radius);

            foreach (var site in situation.Sites)
            {
                if (site.Kind != SiteKind.FactorySite || string.IsNullOrEmpty(site.Owner)
                    || site.Owner == situation.Input.Faction || !Known(site, situation) || covered(site.Position))
                    continue;
                var factory = Interdiction(situation, site.Id, site.Position, FactoryValue(situation), 1f);
                factory.Members.Add(site.Id);
                found.Add(factory);
            }

            found.AddRange(SupplyNodes(situation, threats, covered, supplies));

            var moving = situation.Contacts
                .Where(c => c.Class == UnitClass.Vehicle && !threats.Contains(c.Id)
                    && SideMemory.Confidence(c, situation.Input.Now, situation.Input.Intel) >= 0.5f
                    && !situation.Sites.Any(s => s.Kind == SiteKind.Airbase
                        && Situation.Distance(s.Position, c.Position) <= situation.Radius(s)))
                .ToList();
            var seen = new Dictionary<string, HashSet<string>>();
            Func<Contact, List<Contact>> around = seed => moving
                .Where(c => c == seed
                    || Situation.Distance(c.Position, seed.Position) <= situation.Options.ConvoySpread)
                .ToList();
            Action<string, Contact, List<Contact>> add = (name, seed, group) =>
            {
                // A truck that was once of this group is a target of its own, under this name.
                while (found.Any(f => f.Supply && f.TargetId == name))
                    name += NameSuffix;
                seen[name] = new HashSet<string>(group.Select(c => c.Id));
                if (covered(seed.Position))
                    return;
                var convoy = Interdiction(
                    situation, name, seed.Position, situation.Options.ConvoyValue,
                    0.5f + 0.5f * situation.Freshness(group));
                convoy.Members.AddRange(group.Select(c => c.Id));
                found.Add(convoy);
            };

            // Those of the last tick first, so that they keep their names as members die and join.
            foreach (var known in convoys.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var seed = moving.FirstOrDefault(c => known.Value.Contains(c.Id));
                if (seed == null)
                    continue;
                var group = around(seed);
                if (group.Count < situation.Options.ConvoySize)
                    continue;
                moving.RemoveAll(group.Contains);
                add(known.Key, seed, group);
            }
            // Every turn takes its first one out, so this ends.
            while (moving.Count > 0)
            {
                var first = moving[0];
                var group = around(first);
                moving.RemoveAt(0);
                moving.RemoveAll(group.Contains);
                if (group.Count < situation.Options.ConvoySize)
                    continue;
                var named = group.FirstOrDefault(c => !seen.ContainsKey(c.Id));
                if (named != null)
                    add(named.Id, first, group);
            }
            convoys.Clear();
            foreach (var group in seen)
                convoys.Add(group.Key, group.Value);
            return found;
        }

        private static float FactoryValue(Situation situation)
        {
            return situation.Input.Supply
                ? Math.Max(situation.Options.FactoryValue, situation.Options.SupplyValue)
                : situation.Options.FactoryValue;
        }

        /// <summary>
        /// Enemy depots and dumps, those side by side as one target, and supply trucks, each on its own so
        /// that one driving off takes nothing with it.
        /// </summary>
        private static List<Candidate> SupplyNodes(
            Situation situation, ICollection<string> threats, Func<MapPoint, bool> covered,
            Dictionary<string, HashSet<string>> names)
        {
            var found = new List<Candidate>();
            var trucks = new List<Candidate>();
            if (!situation.Input.Supply)
                return found;
            var radius = situation.Input.Intel.SiteRadius;
            foreach (var contact in situation.Contacts)
            {
                if (!contact.Supply || threats.Contains(contact.Id)
                    || (contact.Class != UnitClass.Building && contact.Class != UnitClass.Vehicle))
                    continue;
                var confidence = SideMemory.Confidence(contact, situation.Input.Now, situation.Input.Intel);
                // A truck seen too long ago could be anywhere.
                if (!contact.Static && confidence < 0.5f)
                    continue;
                var beside = contact.Static
                    ? found.FirstOrDefault(c => Situation.Distance(c.Position, contact.Position) <= radius) : null;
                if (beside != null)
                {
                    beside.Members.Add(contact.Id);
                    continue;
                }
                if (covered(contact.Position))
                    continue;
                var node = Interdiction(
                    situation, contact.Id, contact.Position, situation.Options.SupplyValue,
                    0.5f + 0.5f * confidence);
                node.Members.Add(contact.Id);
                node.Supply = true;
                (contact.Static ? found : trucks).Add(node);
            }
            Name(found, names);
            found.AddRange(trucks);
            return found;
        }

        private static Candidate Interdiction(
            Situation situation, string id, MapPoint position, float value, float information)
        {
            return new Candidate
            {
                Kind = OperationKind.Interdict, TargetId = id, Position = position, Value = value,
                Radius = situation.Input.Intel.SiteRadius,
                Defenders = situation.Defenders(position, situation.Input.Intel.SiteRadius),
                Information = information
            };
        }

        /// <summary>
        /// Our bases and factories, and our units a mission goal of the enemy's names, that known enemy
        /// vehicles are close to. Each enemy counts once, at the place it is closest to.
        /// </summary>
        public static List<Candidate> Defences(Situation situation, Func<string, float> confidenceNeeded)
        {
            var places = Places(situation);
            var threats = places.ToDictionary(p => p, p => new List<Contact>());
            foreach (var contact in situation.Contacts.Where(
                c => c.Class == UnitClass.Vehicle && (c.Strength.Fights || c.Strength.Capture > 0f)))
            {
                var confidence = SideMemory.Confidence(contact, situation.Input.Now, situation.Input.Intel);
                var closest = places
                    .Where(p => Situation.Distance(contact.Position, p.Position)
                            <= Math.Max(situation.Options.ThreatDistance, p.Radius)
                        && confidence >= confidenceNeeded(p.Key))
                    .OrderBy(p => Situation.Distance(contact.Position, p.Position))
                    .FirstOrDefault();
                if (closest != null)
                    threats[closest].Add(contact);
            }

            var found = new List<Candidate>();
            foreach (var place in places)
            {
                var threat = threats[place];
                if (threat.Count == 0)
                    continue;
                place.Defenders = threat.Sum(c => c.Strength.AntiArmour);
                place.Information = 0.5f + 0.5f * situation.Freshness(threat);
                place.Threats = threat.Select(c => c.Id).ToList();
                place.Members = place.Threats;
                found.Add(place);
            }
            return found;
        }

        /// <summary>
        /// What is ours to defend, with what it is worth: at least its default, more if the enemy has to
        /// take it to win. The enemy's fallback goals are left out: they depend on what the enemy has spotted.
        /// </summary>
        public static List<Candidate> Places(Situation situation)
        {
            var faction = situation.Input.Faction;
            var places = new Dictionary<string, Candidate>();
            foreach (var site in situation.Sites.Where(s => s.Owner == faction && s.Kind != SiteKind.Field))
            {
                places[site.Id] = Defence(
                    site.Id, site.Position, situation.Radius(site), site.Kind == SiteKind.Airbase
                        ? situation.Options.DefendBaseValue : situation.Options.DefendSiteValue);
            }
            foreach (var goal in situation.EnemyGoals)
            {
                if (goal.ObjectiveId == null || (goal.Kind != GoalKind.Capture && goal.Kind != GoalKind.Destroy))
                    continue;
                Candidate place;
                if (places.TryGetValue(goal.TargetId, out place))
                {
                    place.Value = Math.Max(place.Value, goal.Value);
                    continue;
                }
                var unit = goal.Kind == GoalKind.Destroy
                    ? situation.Units.FirstOrDefault(u => u.Id == goal.TargetId) : null;
                if (unit != null)
                {
                    places[unit.Id] = Defence(
                        unit.Id, unit.Position, situation.Input.Intel.SiteRadius,
                        Math.Max(situation.Options.DefendSiteValue, goal.Value));
                }
            }
            if (situation.Input.Supply)
                OwnSupplies(situation, places);
            return places.Values.OrderByDescending(p => p.Value)
                .ThenBy(p => p.TargetId, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Our factories, depots and dumps are worth defending at DefendSupplyValue; one inside a place
        /// that is already defended raises that place's worth.
        /// </summary>
        private static void OwnSupplies(Situation situation, Dictionary<string, Candidate> places)
        {
            var value = situation.Options.DefendSupplyValue;
            foreach (var site in situation.Sites.Where(
                s => s.Kind == SiteKind.FactorySite && s.Owner == situation.Input.Faction))
            {
                Candidate factory;
                if (!places.TryGetValue(site.Id, out factory))
                    continue;
                factory.Value = Math.Max(factory.Value, value);
                factory.Supply = true;
            }
            foreach (var unit in situation.Units.Where(u => u.Supply && u.Class == UnitClass.Building))
            {
                var place = places.Values
                    .Where(p => p.TargetId == unit.Id || Situation.Distance(p.Position, unit.Position) <= p.Radius)
                    .OrderBy(p => Situation.Distance(p.Position, unit.Position))
                    .ThenBy(p => p.TargetId, StringComparer.Ordinal).FirstOrDefault();
                if (place == null)
                {
                    place = Defence(unit.Id, unit.Position, situation.Input.Intel.SiteRadius, value);
                    places.Add(unit.Id, place);
                }
                place.Value = Math.Max(place.Value, value);
                place.Supply = true;
            }
        }

        private static Candidate Defence(string id, MapPoint position, float radius, float value)
        {
            return new Candidate
            {
                Kind = OperationKind.Defend, TargetId = id, Position = position, Radius = radius, Value = value
            };
        }

        private static bool Known(MissionSite site, Situation situation)
        {
            return site.Owner == situation.Input.Faction || site.KnownTo.Contains(situation.Input.Faction);
        }

        /// <summary>
        /// Puts the known air defences into groups. Those of the last tick come first, so that they keep their
        /// names while a member remains, each around where most of its members still are.
        /// </summary>
        /// <param name="groups">The groups of the last tick, replaced by those of this one.</param>
        /// <param name="first">The group that has first call on its members, or null.</param>
        public static void GroupAirDefences(
            Situation situation, Dictionary<string, AirDefenceGroup> groups, string first)
        {
            var radius = situation.Input.Intel.SiteRadius;
            var free = situation.Contacts.Where(c => c.Strength.AntiAir > 0f && c.AirRange > 0f).ToList();
            var found = new List<AirDefenceGroup>();
            Func<Contact, Contact, bool> together = (a, b) => a == b
                || ((a.Class == UnitClass.Ship) == (b.Class == UnitClass.Ship)
                    && Situation.Distance(a.Position, b.Position) <= radius);
            Action<string, Contact> add = (name, seed) =>
            {
                var members = free.Where(c => together(seed, c)).ToList();
                free.RemoveAll(members.Contains);
                found.Add(new AirDefenceGroup
                {
                    Name = name, Members = members,
                    Position = new MapPoint(members.Average(c => c.Position.X), members.Average(c => c.Position.Z))
                });
            };

            foreach (var known in groups.OrderByDescending(g => g.Key == first)
                .ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                var members = new HashSet<string>(known.Value.Members.Select(c => c.Id));
                var left = free.Where(c => members.Contains(c.Id)).ToList();
                var seed = left.OrderByDescending(c => left.Count(other => together(c, other)))
                    .ThenBy(c => Situation.Distance(c.Position, known.Value.Position))
                    .FirstOrDefault();
                if (seed != null)
                    add(known.Key, seed);
            }
            // Every turn takes its seed out, so this ends.
            while (free.Count > 0)
            {
                var seed = free[0];
                var name = seed.Id;
                // The group that was named after it may live on without it.
                while (groups.ContainsKey(name) || found.Any(g => g.Name == name))
                    name += NameSuffix;
                add(name, seed);
            }

            groups.Clear();
            foreach (var group in found)
                groups.Add(group.Name, group);
            situation.AirDefences = found.OrderByDescending(g => g.Name == first)
                .ThenBy(g => g.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// One suppression per group of air defences that covers an attack from outside it, or with a long
        /// reach; short-ranged ones at the target are part of its defence. For the most valuable target.
        /// </summary>
        /// <param name="first">The target of the running suppression, kept while its group covers it, or null.</param>
        public static List<Candidate> Suppressions(Situation situation, List<Candidate> attacks, string first)
        {
            var found = new List<Candidate>();
            foreach (var attack in attacks.Where(a => a.Block == null)
                .OrderByDescending(a => a.TargetId == first).ThenByDescending(a => a.Value)
                .ThenBy(a => a.Key, StringComparer.Ordinal))
            {
                foreach (var group in Covering(situation, attack))
                {
                    if (found.Any(f => f.TargetId == group.Name))
                        continue;
                    var position = group.Position;
                    found.Add(new Candidate
                    {
                        Kind = OperationKind.SuppressAirDefence, TargetId = group.Name, For = attack.TargetId,
                        Members = group.Members.Select(c => c.Id).ToList(),
                        Position = position, Radius = situation.Input.Intel.SiteRadius, Value = attack.Value,
                        Defenders = situation.Defenders(position, situation.Input.Intel.SiteRadius),
                        Information = 0.5f + 0.5f * situation.Freshness(group.Members),
                        Block = group.Members.All(c => c.Class == UnitClass.Ship)
                            ? "ground units cannot attack ships" : null
                    });
                }
            }
            return found;
        }

        /// <summary>The groups with a member that covers the attack's target.</summary>
        public static IEnumerable<AirDefenceGroup> Covering(Situation situation, Candidate attack)
        {
            var covering = new HashSet<string>(situation.Input.Geography.Covering(attack.Position)
                .Where(c => c.Radius >= situation.Options.LongAirRange
                    || Situation.Distance(c.Centre, attack.Position) > attack.Radius)
                .Select(c => c.ContactId));
            return situation.AirDefences.Where(g => g.Members.Any(c => covering.Contains(c.Id)));
        }

        /// <summary>
        /// Bases never scouted that we want to take, and, when a target's whereabouts are unknown, the
        /// enemy's bases.
        /// </summary>
        public static List<Candidate> Recons(Situation situation, List<Candidate> attacks)
        {
            var found = new List<Candidate>();
            foreach (var attack in attacks.Where(a => a.Kind == OperationKind.Capture && a.Block == "never scouted"))
                found.Add(Recon(situation, attack.TargetId, attack.Position, attack.Radius, attack.Value));

            var lost = attacks.Where(a => a.Kind == OperationKind.Strike && a.Block == "not spotted")
                .Concat(situation.Goals.Where(g => g.Kind == GoalKind.Spot)
                    .Select(g => new Candidate { TargetId = g.TargetId, Value = g.Value }))
                .ToList();
            if (lost.Count == 0)
                return found;
            var value = lost.Max(c => c.Value);
            foreach (var site in situation.Sites)
            {
                if (site.Kind != SiteKind.Airbase || string.IsNullOrEmpty(site.Owner)
                    || site.Owner == situation.Input.Faction || found.Any(f => f.TargetId == site.Id))
                    continue;
                var report = situation.Input.Memory.Report(site, situation.Input.Now, situation.Input.Intel);
                if (!report.Looked || situation.Input.Now - report.Time > situation.Options.EmptyHalfLife)
                    found.Add(Recon(situation, site.Id, site.Position, situation.Radius(site), value));
            }
            return found;
        }

        private static Candidate Recon(Situation situation, string id, MapPoint position, float radius, float value)
        {
            return new Candidate
            {
                Kind = OperationKind.Recon, TargetId = id, Position = position, Radius = radius,
                Value = value * situation.Options.ReconShare
            };
        }
    }
}
