using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// One side's commander. Each tick it proposes operations, scores them and shares out the vehicles.
    /// Keep one per side and mission.
    /// </summary>
    public class Commander
    {
        private class Running
        {
            public string Key;
            /// <summary>While it is a suppression: the target it is for.</summary>
            public string For;
            public bool Opportunity;
            /// <summary>It went in under air defences that could not be dealt with.</summary>
            public bool UnderAir;
            /// <summary>The group has set off from where it gathered.</summary>
            public bool Left;
            /// <summary>While suspended: how long it had run, and the drive its limit does not count.</summary>
            public float Ran;
            public float Drive;
            /// <summary>While suspended: when the vehicles for it were last missing.</summary>
            public float Starved;
            /// <summary>While suspended: since when.</summary>
            public float At;
        }

        private readonly PlannerOptions options;
        private readonly StanceOptions stanceOptions;
        private readonly Random random;
        private readonly AirPlanner air;
        private Stance stance = Stance.Hold;

        /// <summary>When each operation of the last tick was first chosen.</summary>
        private Dictionary<string, float> since = new Dictionary<string, float>();
        /// <summary>The drive to each of them as it was then, which its time limit does not count.</summary>
        private Dictionary<string, float> drive = new Dictionary<string, float>();
        /// <summary>The operation, or garrison, each vehicle was on.</summary>
        private Dictionary<string, string> assigned = new Dictionary<string, string>();
        private readonly Dictionary<string, float> givenUp = new Dictionary<string, float>();
        /// <summary>When the scout to each place was last lost: no other vehicle goes for a while.</summary>
        private readonly Dictionary<string, float> scoutLost = new Dictionary<string, float>();
        /// <summary>The main attack of the last tick, or null.</summary>
        private Running current;
        /// <summary>A main attack waiting for the vehicles that defences have taken, or null.</summary>
        private Running suspended;
        private bool defending;
        /// <summary>The defences of the last tick that nobody could be sent to.</summary>
        private readonly HashSet<string> unmanned = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The members of each enemy group seen moving at the last tick, by its name.</summary>
        private readonly Dictionary<string, HashSet<string>> convoys = new Dictionary<string, HashSet<string>>();
        /// <summary>The strikes so far: see Proposer.Name.</summary>
        private readonly Dictionary<string, HashSet<string>> strikes = new Dictionary<string, HashSet<string>>();
        /// <summary>Bases that have been the main attack and are not ours yet: their captures stay listed.</summary>
        private readonly HashSet<string> taking = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The supply node last put up for the players, or null.</summary>
        private string listed;
        /// <summary>The enemy supply nodes so far, by name: see Proposer.Name.</summary>
        private readonly Dictionary<string, HashSet<string>> supplies = new Dictionary<string, HashSet<string>>();
        /// <summary>The groups of enemy air defences at the last tick, by name.</summary>
        private readonly Dictionary<string, AirDefenceGroup> airDefences = new Dictionary<string, AirDefenceGroup>();
        /// <summary>
        /// Since when the main attack has been one suppression after another, time suspended left out, or null.
        /// </summary>
        private float? suppressingSince;
        private float tickedAt;
        /// <summary>When there last was a main attack.</summary>
        private float? attackedAt;

        public Commander(
            PlannerOptions options, StanceOptions stanceOptions, int seed,
            PersonalityKind personality = PersonalityKind.Balanced)
        {
            Personality = personality;
            this.options = Core.Personality.Apply(personality, options);
            this.stanceOptions = Core.Personality.Apply(personality, stanceOptions);
            random = new Random(seed);
            // Its own numbers, so that aircraft do not change what the ground forces do.
            air = new AirPlanner(new Random(seed ^ 0x5a5a));
            Reinforcements = new Reinforcements(this.options);
            Launchers = new LaunchControl(this.options);
            Fleet = new Fleet(this.options);
        }

        /// <summary>Where this side's idle warships are to be.</summary>
        public Fleet Fleet { get; private set; }

        /// <summary>What this side's long-range missiles are spent on.</summary>
        public LaunchControl Launchers { get; private set; }

        /// <summary>What leaves this side's depots and what it buys, by the plans' demand.</summary>
        public Reinforcements Reinforcements { get; private set; }

        public PersonalityKind Personality { get; private set; }

        public Plan Tick(PlannerInput input)
        {
            var situation = new Situation(input, options);
            var plan = new Plan { Time = input.Now, Personality = Personality, SupportFirst = options.SupportFirst };
            plan.Balance = StanceRules.Balance(
                situation.Units, input.Memory.Contacts.Where(Sane.Contact),
                StanceRules.Held(situation.Sites, input.Faction), stanceOptions);
            plan.Stance = stance = StanceRules.Next(stance, plan.Balance, stanceOptions);

            var pool = new List<OwnUnit>(situation.Commandable);
            attackedAt = attackedAt ?? input.Now;

            var threats = Defend(situation, plan, pool);
            defending = plan.Operations.Count > 0;
            Garrison(situation, plan, pool);
            Reserve(situation, plan, pool);

            var clearing = Clearing();
            Proposer.GroupAirDefences(
                situation, airDefences,
                clearing == null ? null : clearing.Key.Substring(clearing.Key.IndexOf(':') + 1));
            var attacks = Proposer.Attacks(situation, threats, convoys, strikes, supplies);
            MoveOn(situation, attacks, current);
            MoveOn(situation, attacks, suspended);
            taking.RemoveWhere(id => !situation.Sites.Any(s => s.Id == id && s.Owner != input.Faction)
                || GivenUpLately(OperationKind.Capture + ":" + id, input.Now));
            LeaveOut(situation, attacks, attacks);
            var candidates = Assess(situation, attacks, pool);
            if (situation.Goals.Count > 0 && ((current != null && current.Opportunity)
                || (suspended != null && suspended.Opportunity)
                || candidates.Where(c => !c.Supply).All(c => c.Block != null)))
                AddOpportunities(situation, attacks, candidates, pool);
            var recons = Proposer.Recons(situation, attacks);
            // With no goal to attack, a free base comes before a raid on supplies.
            var bases = !options.RaidsBeforeBases && candidates.Any(a => a.Opportunity && a.Block == null);
            var winner = Choose(bases ? candidates.Where(a => !a.Supply).ToList() : candidates);
            var held = Held(input.Now, winner, candidates);
            if (held != null)
                winner = null;
            var kept = winner != null && RunningAs(winner.Key) != null;
            if (winner != null && winner.Kind == OperationKind.Capture)
            {
                taking.Add(winner.TargetId);
                LeaveOut(situation, attacks, attacks);
                LeaveOut(situation, attacks, candidates);
            }

            var main = new Force();
            if (winner != null)
            {
                Allocation.Fill(
                    main, pool, winner.Position, winner.Minimum * winner.Share, winner.NeedsCapture, input.Distances,
                    Weight(winner.Key));
            }
            var scouting = Scout(situation, plan, recons, pool);
            if (winner != null)
            {
                Allocation.Fill(
                    main, pool, winner.Position, winner.Desired, false, input.Distances, Weight(winner.Key));
                Allocation.Escort(main, pool, winner.Position, input.Distances, Weight(winner.Key));
                // Those with nothing else to do go along: idle they are no use to anyone.
                if (options.SparesJoinAttack)
                    Allocation.Fill(
                        main, pool, winner.Position, float.MaxValue, false, input.Distances, Weight(winner.Key));
                var running = RunningAs(winner.Key);
                winner.Left = running != null && running.Left;
                plan.MainAttack = Build(situation, winner, main);
                plan.Operations.Add(plan.MainAttack);
            }
            plan.Operations.AddRange(scouting);
            Support(situation, plan);
            SupplyTask(situation, plan, attacks, winner);
            Pause(situation, plan, attacks, candidates.Concat(recons).ToList());

            Explain(plan, candidates, winner, kept, held);
            Remember(plan, winner, held, recons);
            plan.Demand = Reinforcements.Read(situation, plan);
            plan.Air = air.Plan(situation, plan);
            foreach (var mission in plan.Air.Missions.Where(m => AirChooser.Supports(m.Kind)))
                plan.Supply.Add("flight " + mission.Kind + " x" + mission.Wanted);
            return plan;
        }

        /// <summary>No supply node is a target of its own inside a base that is being taken.</summary>
        private void LeaveOut(Situation situation, List<Candidate> attacks, List<Candidate> from)
        {
            var bases = situation.Sites.Where(s => taking.Contains(s.Id)).ToList();
            from.RemoveAll(c => c.Supply
                && bases.Any(b => Situation.Distance(b.Position, c.Position) <= situation.Radius(b)));
        }

        private bool GivenUpLately(string key, float now)
        {
            float at;
            return givenUp.TryGetValue(key, out at) && now - at < options.Cooldown;
        }

        /// <summary>
        /// While the main attack is elsewhere, the best enemy supply node is still put up for the players,
        /// with no vehicles of ours.
        /// </summary>
        private void SupplyTask(Situation situation, Plan plan, List<Candidate> attacks, Candidate winner)
        {
            if (winner != null && winner.Supply)
            {
                listed = winner.Key;
                plan.Supply.Add("attack " + winner.TargetId);
                return;
            }
            // The same as last time while it will do, so that the task does not wander between like ones.
            var spare = attacks
                .Where(a => a.Supply && !a.GivenUp && !GivenUpLately(a.Key, situation.Input.Now))
                .OrderByDescending(a => a.Key == listed).ThenByDescending(a => a.Value)
                .ThenByDescending(a => a.Score.Total).ThenBy(a => a.Key, StringComparer.Ordinal).FirstOrDefault();
            if (spare == null)
                return;
            listed = spare.Key;
            plan.Unmanned.Add(Unstaffed(situation, spare));
            plan.Supply.Add("target for players " + spare.TargetId);
        }

        private Running RunningAs(string key)
        {
            if (suspended != null && suspended.Key == key)
                return suspended;
            return current != null && current.Key == key ? current : null;
        }

        private void Remember(Plan plan, Candidate winner, Running held, List<Candidate> recons)
        {
            var drives = new Dictionary<string, float>();
            var timed = winner == null ? recons : recons.Concat(new[] { winner }).ToList();
            foreach (var candidate in timed.Where(c => plan.Operations.Any(
                o => o.Key == c.Key && (o.Kind != OperationKind.Recon || o.Units.Count > 0))))
            {
                float seconds;
                drives[candidate.Key] = drive.TryGetValue(candidate.Key, out seconds) ? seconds : candidate.Eta;
            }
            current = winner == null ? null : new Running
            {
                Key = winner.Key, For = winner.For, Opportunity = winner.Opportunity,
                UnderAir = winner.AirDefence < 1f,
                Left = winner.Left || plan.MainAttack.Phase == Phase.Strike || plan.MainAttack.Phase == Phase.Take
            };
            // Still the last tick's: what it waited since then does not count.
            if (suspended != null && suppressingSince.HasValue)
                suppressingSince += plan.Time - tickedAt;
            tickedAt = plan.Time;
            if (winner == null && held == null)
                suppressingSince = null;
            suspended = held;
            drive = drives;
            if (winner != null)
            {
                attackedAt = plan.Time;
                suppressingSince = winner.Kind == OperationKind.SuppressAirDefence
                    ? suppressingSince ?? plan.Time : (float?)null;
            }
            since = new Dictionary<string, float>();
            foreach (var operation in plan.Operations)
                since[operation.Key] = operation.Since;
            if (suspended != null)
            {
                // Waiting does not count against the time it is allowed.
                since[suspended.Key] = plan.Time - suspended.Ran;
                drive[suspended.Key] = suspended.Drive;
            }
            assigned = new Dictionary<string, string>();
            foreach (var operation in plan.Operations)
            {
                foreach (var unit in operation.Units)
                    assigned[unit] = operation.Key;
            }
            foreach (var garrison in plan.Garrisons)
            {
                foreach (var unit in garrison.Value)
                    assigned[unit] = "Garrison:" + garrison.Key;
            }
        }

        /// <summary>The attack that stays suspended past this tick: the one that already was, first.</summary>
        private Running Held(float now, Candidate winner, List<Candidate> candidates)
        {
            foreach (var running in new[] { suspended, current })
            {
                if (running == null || (winner != null && winner.Key == running.Key)
                    || !candidates.Any(c => c.Suspended && c.Key == running.Key))
                    continue;
                if (candidates.Any(c => c.Starved && c.Key == running.Key))
                    running.Starved = now;
                if (running != suspended)
                {
                    running.At = now;
                    float started, road;
                    running.Ran = since.TryGetValue(running.Key, out started) ? now - started : 0f;
                    running.Drive = drive.TryGetValue(running.Key, out road) ? road : 0f;
                    // Its vehicles have gone elsewhere: it gathers again.
                    running.Left = false;
                }
                else if (now - running.At > options.SuspendLimit)
                {
                    continue;
                }
                return running;
            }
            return null;
        }

        /// <summary>Once the air defence being suppressed is gone, the target it covered is the running one.</summary>
        private static void MoveOn(Situation situation, List<Candidate> attacks, Running running)
        {
            if (running == null || running.For == null
                || situation.AirDefences.Any(g => OperationKind.SuppressAirDefence + ":" + g.Name == running.Key))
                return;
            var next = attacks.FirstOrDefault(a => a.TargetId == running.For);
            // The bases no goal names are not proposed yet; they are all captures.
            running.Key = next != null ? next.Key
                : running.Opportunity ? OperationKind.Capture + ":" + running.For : null;
            running.For = null;
            running.Left = false;
        }

        /// <summary>The running or suspended operation that is a suppression, or null.</summary>
        private Running Clearing()
        {
            if (suspended != null && suspended.For != null)
                return suspended;
            return current != null && current.For != null ? current : null;
        }

        /// <summary>
        /// A vehicle counts as nearer to the operation it is on, and farther from another's, so it only
        /// changes over for a clear gain.
        /// </summary>
        private Func<OwnUnit, float> Weight(string key)
        {
            return unit =>
            {
                string on;
                if (!assigned.TryGetValue(unit.Id, out on))
                    return 1f;
                return on == key ? 1f / options.KeepMargin : options.KeepMargin;
            };
        }

        private bool On(OwnUnit unit, string key)
        {
            string on;
            return assigned.TryGetValue(unit.Id, out on) && on == key;
        }

        private void GiveUp(Candidate candidate, float now, string why)
        {
            candidate.Block = why;
            candidate.GivenUp = true;
            givenUp[candidate.Key] = now;
        }

        /// <summary>
        /// Blocks what was given up lately, and what has run for longer than the drive there and its limit.
        /// </summary>
        private bool Stale(Situation situation, Candidate candidate, float longest)
        {
            var now = situation.Input.Now;
            float at, started, road;
            drive.TryGetValue(candidate.Key, out road);
            if (givenUp.TryGetValue(candidate.Key, out at) && now - at < options.Cooldown)
                candidate.Block = string.Format("given up {0:0} s ago", now - at);
            else if (since.TryGetValue(candidate.Key, out started) && now - started > longest + road)
                GiveUp(candidate, now, string.Format("no result after {0:0} s", now - started));
            else
                return false;
            return true;
        }

        /// <summary>
        /// A running attack needs only AbortShare of its minimum and is given up, for a while, below that.
        /// A new one is not started by a rebuilding side against defenders, and a holding one asks for more
        /// until it has not attacked for Patience.
        /// </summary>
        private void Evaluate(Situation situation, Candidate attack, List<OwnUnit> pool)
        {
            var running = RunningAs(attack.Key) != null;
            var margin = options.AttackMargin;
            // The side is committed to the target it is clearing the way to: no more is asked of it.
            var clearing = Clearing();
            var cleared = clearing != null && clearing.For == attack.TargetId
                && attack.Kind != OperationKind.SuppressAirDefence;
            attack.Share = running || cleared ? options.AbortShare : 1f;
            var possible = attack.Block == null && !Stale(situation, attack, options.MaxAttackSeconds);
            if (possible && !running)
            {
                if (stance == Stance.Rebuild && attack.Defenders > 0f)
                    attack.Block = "rebuilding: only undefended targets";
                else if (stance == Stance.Hold && !cleared && situation.Input.Now - attackedAt.Value < options.Patience)
                    margin = options.DesiredMargin;
            }
            var open = attack.Block == null;
            Scoring.Attack(situation, attack, pool, margin);
            if (!running || !open)
                return;
            var waiting = suspended != null && suspended.Key == attack.Key;
            if (attack.Block == null)
            {
                if (waiting && situation.Input.Now - suspended.Starved < options.ResumeAfter)
                {
                    attack.Suspended = true;
                    attack.Block = "suspended: just short of vehicles for defence";
                }
                return;
            }
            // Short of vehicles only because defences have them: it waits, and is not marked down.
            if (defending && Allocation.Fill(
                new Force(), new List<OwnUnit>(situation.Commandable), attack.Position,
                attack.Minimum * attack.Share, attack.NeedsCapture, situation.Input.Distances, Weight(attack.Key)))
            {
                attack.Suspended = true;
                attack.Starved = true;
                attack.Block = "suspended: vehicles are on defence";
            }
            else
            {
                GiveUp(attack, situation.Input.Now, "given up: " + attack.Block);
            }
        }

        /// <summary>
        /// First call on every vehicle. The best defence gets its minimum first, and only when all have
        /// theirs does any get more.
        /// </summary>
        private HashSet<string> Defend(Situation situation, Plan plan, List<OwnUnit> pool)
        {
            var defences = Proposer.Defences(
                situation, key => since.ContainsKey(key) || unmanned.Contains(key)
                    ? options.ThreatConfidenceKept : options.ThreatConfidence);
            foreach (var defence in defences)
                Scoring.Defence(situation, defence, pool, Weight(defence.Key));

            var sent = new List<KeyValuePair<Candidate, Force>>();
            foreach (var defence in Ranked(defences))
            {
                var trial = new List<OwnUnit>(pool);
                var force = new Force();
                Allocation.Fill(
                    force, trial, defence.Position, defence.Minimum, false, situation.Input.Distances,
                    Weight(defence.Key));
                if (force.Units.Count == 0 || force.Strength.AntiArmour < defence.Minimum * options.AbortShare)
                {
                    Record(plan, defence, Verdict.Lost, "the vehicles went to defences that matter more");
                    continue;
                }
                pool.RemoveAll(force.Units.Contains);
                sent.Add(new KeyValuePair<Candidate, Force>(defence, force));
            }
            foreach (var pair in sent)
            {
                Allocation.Fill(
                    pair.Value, pool, pair.Key.Position, pair.Key.Desired, false, situation.Input.Distances,
                    Weight(pair.Key.Key));
                Allocation.Escort(
                    pair.Value, pool, pair.Key.Position, situation.Input.Distances, Weight(pair.Key.Key));
                plan.Operations.Add(Build(situation, pair.Key, pair.Value));
                Record(plan, pair.Key, Verdict.Chosen, "under threat");
                if (pair.Key.Supply)
                    plan.Supply.Add("defend " + pair.Key.TargetId);
            }
            unmanned.Clear();
            foreach (var defence in defences.Where(d => !sent.Any(s => s.Key == d)))
            {
                unmanned.Add(defence.Key);
                plan.Unmanned.Add(Unstaffed(situation, defence));
            }
            foreach (var defence in defences.Where(d => d.Block != null))
                Record(plan, defence, Verdict.Blocked, defence.Block);
            return new HashSet<string>(defences.SelectMany(d => d.Threats));
        }

        /// <summary>A vehicle at each of the most valuable bases that has no defence of its own.</summary>
        private void Garrison(Situation situation, Plan plan, List<OwnUnit> pool)
        {
            var count = options.VehiclesPerGarrison > 0
                ? situation.Commandable.Count / options.VehiclesPerGarrison : 0;
            var bases = Proposer.Places(situation)
                .Where(p => situation.Sites.Any(s => s.Id == p.TargetId && s.Kind == SiteKind.Airbase)
                    && !plan.Operations.Any(o => o.Kind == OperationKind.Defend && o.TargetId == p.TargetId))
                .Take(count);
            foreach (var place in bases)
            {
                var force = new Force();
                if (Allocation.Fill(
                    force, pool, place.Position, 0.001f * situation.UnitStrength, false,
                    situation.Input.Distances, Weight("Garrison:" + place.TargetId)))
                    plan.Garrisons[place.TargetId] = force.Units.Select(u => u.Id).ToList();
            }
        }

        /// <summary>A share of the strength kept back from attacks, taken from the rear.</summary>
        private void Reserve(Situation situation, Plan plan, List<OwnUnit> pool)
        {
            var limit = options.ReserveShare * situation.Commandable.Sum(u => u.Strength.AntiArmour);
            var held = 0f;
            // The running attack keeps its vehicles.
            string on;
            var key = current != null ? current.Key : suspended != null ? suspended.Key : null;
            var rear = pool
                .OrderBy(u => assigned.TryGetValue(u.Id, out on) && on == key)
                .ThenByDescending(u => situation.Input.Geography.DistanceToFront(u.Position))
                .ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
            foreach (var unit in rear)
            {
                var strength = unit.Strength.AntiArmour;
                if (strength <= 0f || held + strength > limit + 0.001f)
                    continue;
                held += strength;
                pool.Remove(unit);
                plan.Reserve.Add(unit.Id);
            }
        }

        /// <summary>Rearming and repair drive themselves: listed, with no forces of ours.</summary>
        private void Support(Situation situation, Plan plan)
        {
            var needs = situation.Needs.OrderByDescending(n => n.Urgency)
                .ThenBy(n => n.TargetId, StringComparer.Ordinal).ToList();
            for (var i = 0; i < needs.Count; i++)
            {
                var candidate = new Candidate
                {
                    Kind = needs[i].Kind, TargetId = needs[i].TargetId, Position = needs[i].Position,
                    Value = options.SupportValue * needs[i].Urgency, Members = needs[i].Members
                };
                candidate.Score = new Score
                {
                    Value = candidate.Value, Odds = 1f, Information = 1f, Travel = 1f, Exposure = 1f,
                    AirDefence = 1f, Cost = 1f
                };
                var listed = i < options.MaxSupport;
                if (listed)
                    plan.Operations.Add(Build(situation, candidate, new Force()));
                else
                    plan.Unmanned.Add(Unstaffed(situation, candidate));
                Record(plan, candidate, listed ? Verdict.Chosen : Verdict.Lost,
                    listed ? "needed" : "more urgent needs first");
            }
        }

        /// <summary>An operation with nobody on it, scored or not.</summary>
        private Operation Unstaffed(Situation situation, Candidate candidate)
        {
            var operation = Build(situation, candidate, new Force());
            operation.Score.Value = candidate.Value;
            return operation;
        }

        /// <summary>
        /// What still stands without being worked on: every candidate not taken up, the bases only proposed
        /// when nothing else can be, and every group of air defences. Given up ones are left out.
        /// </summary>
        private static void Pause(
            Situation situation, Plan plan, List<Candidate> attacks, List<Candidate> candidates)
        {
            var taken = new HashSet<string>(
                plan.Operations.Concat(plan.Unmanned).Select(o => o.Key)
                    .Concat(candidates.Where(c => c.GivenUp).Select(c => c.Key)),
                StringComparer.Ordinal);
            var standing = candidates.Where(c => !c.Unseen)
                .Concat(Proposer.Opportunities(situation, attacks))
                .Concat(situation.AirDefences.Select(g => new Candidate
                {
                    Kind = OperationKind.SuppressAirDefence, TargetId = g.Name, Position = g.Position
                }));
            foreach (var candidate in standing)
            {
                if (taken.Add(candidate.Key))
                {
                    plan.Paused.Add(new Operation
                    {
                        Kind = candidate.Kind, TargetId = candidate.TargetId, Position = candidate.Position
                    });
                }
            }
        }

        /// <summary>Other bases, so that a side whose goals are all out of reach does not stand idle.</summary>
        private void AddOpportunities(
            Situation situation, List<Candidate> attacks, List<Candidate> candidates, List<OwnUnit> pool)
        {
            var others = Proposer.Opportunities(situation, attacks);
            attacks.AddRange(others);
            foreach (var candidate in Assess(situation, others, pool))
            {
                if (candidates.Any(c => c.Key == candidate.Key))
                    continue;
                candidate.Opportunity = true;
                candidates.Add(candidate);
            }
        }

        /// <summary>The attacks and, first, the suppressions they need.</summary>
        private List<Candidate> Assess(Situation situation, List<Candidate> attacks, List<OwnUnit> pool)
        {
            foreach (var attack in attacks)
                Evaluate(situation, attack, pool);

            var clearing = Clearing();
            var suppressions = Proposer.Suppressions(situation, attacks, clearing == null ? null : clearing.For);
            // A running attack does not turn back to a suppression that was once given up, nor, if it went
            // in under air defences, to one that has become affordable since.
            var running = attacks.FirstOrDefault(a => RunningAs(a.Key) != null);
            if (running != null)
            {
                var underAir = RunningAs(running.Key).UnderAir;
                var covering = Proposer.Covering(situation, running).Select(g => g.Name).ToList();
                foreach (var suppression in suppressions.Where(
                    s => covering.Contains(s.TargetId) && (underAir || givenUp.ContainsKey(s.Key))))
                    suppression.Block = "not now: " + running.Key + " goes in without it";
            }
            foreach (var suppression in suppressions)
                Evaluate(situation, suppression, pool);

            var viable = new HashSet<string>(suppressions.Where(s => s.Block == null).Select(s => s.TargetId));
            float road = 0f;
            if (clearing != null)
                drive.TryGetValue(clearing.Key, out road);
            var overdue = suppressingSince.HasValue
                && situation.Input.Now - suppressingSince.Value > options.MaxSuppressSeconds + road;
            foreach (var attack in attacks.Where(a => a.Block == null))
            {
                var covering = Proposer.Covering(situation, attack).ToList();
                if (covering.Count == 0)
                    continue;
                var first = overdue ? null : covering.FirstOrDefault(g => viable.Contains(g.Name));
                if (first != null)
                {
                    attack.Block = "under air defence: suppress " + first.Name + " first";
                }
                else
                {
                    attack.AirDefence = options.AirDefencePenalty;
                    Evaluate(situation, attack, pool);
                }
            }
            if (overdue && attacks.Any(a => a.Block == null && a.AirDefence < 1f))
            {
                foreach (var suppression in suppressions.Where(s => s.Block == null))
                    suppression.Block = "air defences have had long enough: the attack goes in under them";
            }
            return attacks.Concat(suppressions).ToList();
        }

        private Candidate Choose(List<Candidate> candidates)
        {
            var viable = Ranked(candidates);
            if (viable.Count == 0)
                return null;
            // A suspended attack that can go on again comes before the one that stood in for it.
            var running = viable.FirstOrDefault(c => suspended != null && c.Key == suspended.Key)
                ?? viable.FirstOrDefault(c => current != null && c.Key == current.Key);
            // A suppression goes on to the end: it is not left for another group of air defences.
            if (running != null && running.Kind == OperationKind.SuppressAirDefence)
                viable.RemoveAll(c => c.Kind == OperationKind.SuppressAirDefence && c != running);
            if (running != null && viable[0].Score.Total <= running.Score.Total * options.KeepMargin)
                return running;
            var near = viable.Where(c => c.Score.Total >= viable[0].Score.Total * options.NearEqual).ToList();
            return near.Count > 1 ? near[random.Next(near.Count)] : viable[0];
        }

        private static List<Candidate> Ranked(IEnumerable<Candidate> candidates)
        {
            return candidates.Where(c => c.Block == null && !float.IsNaN(c.Score.Total))
                .OrderByDescending(c => c.Score.Total).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
        }

        private List<Operation> Scout(Situation situation, Plan plan, List<Candidate> recons, List<OwnUnit> pool)
        {
            var now = situation.Input.Now;
            var held = new List<Candidate>();
            foreach (var recon in recons)
            {
                if (assigned.ContainsValue(recon.Key) && !situation.Units.Any(u => On(u, recon.Key)))
                    scoutLost[recon.Key] = now;
                if (Stale(situation, recon, options.MaxReconSeconds))
                    continue;
                float at;
                if (scoutLost.TryGetValue(recon.Key, out at) && now - at < options.Cooldown)
                {
                    recon.Score = new Score
                    {
                        Value = recon.Value, Odds = 1f, Information = 1f, Travel = 1f, Exposure = 1f,
                        AirDefence = 1f, Cost = 0.5f
                    };
                    held.Add(recon);
                }
                else
                {
                    Scoring.Recon(situation, recon, pool, Weight(recon.Key));
                }
            }

            // The place still needs looking at: it stays, with nobody on it, for aircraft and players. It comes
            // first, so that an aircraft stands in for the lost vehicle.
            var operations = new List<Operation>();
            foreach (var recon in Ranked(held))
            {
                var operation = Build(situation, recon, new Force());
                // Its time limit starts again when a vehicle goes, over that vehicle's own drive.
                operation.Since = now;
                drive.Remove(recon.Key);
                operations.Add(operation);
                Record(plan, recon, Verdict.Chosen, "the scout was lost: no vehicle for now");
            }

            var ranked = Ranked(recons.Except(held))
                .OrderByDescending(r => r.Score.Total * (since.ContainsKey(r.Key) ? options.KeepMargin : 1f));
            var vehicles = 0;
            foreach (var recon in ranked)
            {
                var force = new Force();
                var sent = vehicles < options.MaxRecon
                    && Allocation.Scout(force, pool, recon.Position, situation.Input.Distances, Weight(recon.Key));
                if (sent)
                {
                    vehicles++;
                    operations.Add(Build(situation, recon, force));
                }
                Record(plan, recon, sent ? Verdict.Chosen : Verdict.Lost,
                    sent ? "scouting" : "other recon first or no vehicle left");
            }
            foreach (var recon in recons.Where(r => r.Block != null))
                Record(plan, recon, Verdict.Blocked, recon.Block);
            return operations;
        }

        private Operation Build(Situation situation, Candidate candidate, Force force)
        {
            var operation = new Operation
            {
                Kind = candidate.Kind, TargetId = candidate.TargetId, Position = candidate.Position,
                For = candidate.For, Score = candidate.Score, Minimum = candidate.Minimum,
                Desired = candidate.Desired, Assigned = force.Strength,
                Units = force.Units.Select(u => u.Id).ToList(), Members = candidate.Members.ToList()
            };
            float started;
            operation.Since = since.TryGetValue(operation.Key, out started) ? started : situation.Input.Now;
            operation.UnitsNeeded = Math.Max(
                operation.Units.Count, (int)Math.Ceiling(candidate.Minimum / situation.UnitStrength - 0.01f));
            Phases.Describe(situation, candidate, operation, force);
            return operation;
        }

        private void Explain(Plan plan, List<Candidate> candidates, Candidate winner, bool kept, Running held)
        {
            foreach (var candidate in candidates.OrderByDescending(c => c.Score.Total)
                .ThenBy(c => c.Key, StringComparer.Ordinal))
            {
                if (candidate.Block != null)
                    Record(plan, candidate, Verdict.Blocked, candidate.Block);
                else if (held != null)
                    Record(plan, candidate, Verdict.Lost, held.Key + " is suspended, not replaced");
                else if (candidate == winner)
                    Record(plan, candidate, Verdict.Chosen, kept ? "main attack, kept" : "main attack");
                else if (kept && winner.Kind == OperationKind.SuppressAirDefence
                    && candidate.Kind == OperationKind.SuppressAirDefence)
                    Record(plan, candidate, Verdict.Lost, "running " + winner.Key + " is finished first");
                else if (kept)
                    Record(plan, candidate, Verdict.Lost, string.Format(
                        "running {0} is kept: not {1:0} % better", winner.Key, (options.KeepMargin - 1f) * 100f));
                else
                    Record(plan, candidate, Verdict.Lost, "main attack is " + winner.Key);
            }
        }

        private static void Record(Plan plan, Candidate candidate, Verdict verdict, string reason)
        {
            plan.Decisions.Add(new Decision
            {
                Kind = candidate.Kind, TargetId = candidate.TargetId, Score = candidate.Score,
                Minimum = candidate.Minimum, Verdict = verdict, Reason = reason, GivenUp = candidate.GivenUp,
                TooFew = candidate.TooFew
            });
        }
    }
}
