using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay.Core.Tests
{
    [Flags]
    internal enum Victory { Capital = 1, Bases = 2, Factories = 4 }

    /// <summary>
    /// An abstract war for two commanders. Vehicles drive in straight lines, see 4 km, shoot 1.5 km, and take a
    /// base when their capture strength exceeds the owner's inside it. It tests the planner, not the game.
    /// </summary>
    internal class War
    {
        public const float TickSeconds = 45f;
        private const float Speed = 15f;
        private const float Sight = 4000f;
        private const float Range = 1500f;
        private const float HitRate = 0.2f;
        private const float CaptureWork = 30f;
        /// <summary>Ticks between reports from the air, which find one enemy unit anywhere.</summary>
        private const int Overflight = 10;

        private class Straight : IDistanceProvider
        {
            public Route Route(MapPoint from, MapPoint to)
            {
                return Core.Route.Straight(from, to);
            }
        }

        public class Unit
        {
            public string Id;
            public string Faction;
            public UnitClass Class;
            public Strength Strength;
            public MapPoint Position;
            public float Speed;
            public float AirRange;
            public bool Holding;
            public float Damage;
            public bool Radar;
        }

        /// <summary>An AI aircraft: flies to its mission, acts on it a few times and lands.</summary>
        public class Plane
        {
            public string Id;
            public AirCapability Can;
            public MapPoint Position;
            public int Stores = 3;
            public string SpawnedFor;
            public string Mission;
            /// <summary>Times it has been taken off a mission that went on.</summary>
            public int Moves;
        }

        public class Base
        {
            public MissionSite Site;
            /// <summary>Toward a change of owner, by the side in Taking.</summary>
            public float Progress;
            public string Taking;
        }

        public class Side
        {
            public string Name;
            public string Enemy;
            public Commander Commander;
            public readonly SideMemory Memory = new SideMemory();
            public Geography Geography;
            public readonly Dictionary<string, Contact> Tracked = new Dictionary<string, Contact>();
            public string Capital;
            /// <summary>Ticks between reinforcements, and the most vehicles it can have.</summary>
            public int Trickle = 4;
            public int Cap;
            public Plan Plan;
            /// <summary>Used with GameOrders.</summary>
            public readonly GroundOrders Orders = new GroundOrders(new OrderOptions());
            public readonly List<Plan> Plans = new List<Plan>();
            public readonly List<Plane> Planes = new List<Plane>();
            public int Airframes = 20;
            public int Sorties;
            public int ShotDown;
            public int Landed;
            /// <summary>Times an aircraft was taken off one mission for another, over all of them.</summary>
            public int Moves;
        }

        public readonly List<Base> Bases = new List<Base>();
        /// <summary>All there ever were: the objective still names the destroyed ones.</summary>
        private readonly List<MissionSite> factories = new List<MissionSite>();
        public readonly List<Unit> Units = new List<Unit>();
        public readonly Side[] Sides = new Side[2];
        public Victory Victory = Victory.Capital;
        public int Ticks;
        /// <summary>
        /// Vehicles move as they do in the game: by the plugin's order rules, and one never ordered drives at
        /// the enemy as the game has it, instead of every idle one pulling back.
        /// </summary>
        public bool GameOrders;
        /// <summary>Both commanders direct aircraft, may use nuclear weapons and have warheads.</summary>
        public bool AirPower;
        /// <summary>
        /// Where no order can end: as in the game, one that would is moved back toward the vehicle.
        /// </summary>
        public Func<MapPoint, bool> Water;
        public string Winner;
        public int Losses;
        public int Captures;
        private readonly Random random;
        private readonly int seed;
        private readonly PlannerOptions options;
        private int number;
        private readonly Dictionary<string, MapPoint> destinations = new Dictionary<string, MapPoint>();

        private bool Dry(MapPoint at)
        {
            return Water == null || !Water(at);
        }

        private MapPoint DryPosition(MapPoint from, MapPoint to)
        {
            for (var i = 0; i < 5 && !Dry(to); i++)
                to = new MapPoint((to.X + from.X) / 2f, (to.Z + from.Z) / 2f);
            return to;
        }

        /// <summary>Gives the sides their personalities, before the first step.</summary>
        public War Play(PersonalityKind blue, PersonalityKind red)
        {
            for (var i = 0; i < 2; i++)
                Sides[i].Commander = Commander(options, i, i == 0 ? blue : red);
            return this;
        }

        private Commander Commander(PlannerOptions options, int side, PersonalityKind personality)
        {
            return new Commander(options ?? new PlannerOptions(), new StanceOptions(), seed * 31 + side, personality);
        }

        public War(int seed, PlannerOptions options = null)
        {
            this.seed = seed;
            this.options = options;
            random = new Random(seed);
            var names = new[] { "Blue", "Red" };
            for (var i = 0; i < 2; i++)
            {
                Sides[i] = new Side
                {
                    Name = names[i], Enemy = names[1 - i],
                    Geography = new Geography(new GeographyOptions { CanGather = Dry }),
                    Commander = Commander(options, i, PersonalityKind.Balanced)
                };
            }
        }

        public float Now { get { return Ticks * TickSeconds; } }

        public Side Of(string faction)
        {
            return Sides.Single(s => s.Name == faction);
        }

        public Base Airbase(string id, string owner, float x, float z)
        {
            return Add(id, owner, x, z, SiteKind.Airbase, 1000f);
        }

        /// <summary>A factory is a site and a building of the same name, which can be destroyed.</summary>
        public void Factory(string id, string owner, float x, float z)
        {
            factories.Add(Add(id, owner, x, z, SiteKind.FactorySite, 0f).Site);
            Units.Add(new Unit
            {
                Id = id, Faction = owner, Class = UnitClass.Building, Position = new MapPoint(x, z)
            });
        }

        private Base Add(string id, string owner, float x, float z, SiteKind kind, float radius)
        {
            var added = new Base
            {
                Site = new MissionSite
                {
                    Id = id, Owner = owner, Kind = kind, Capturable = kind == SiteKind.Airbase,
                    Position = new MapPoint(x, z), Radius = radius
                }
            };
            Bases.Add(added);
            return added;
        }

        public void Vehicles(string faction, int count, float x, float z, bool holding = false)
        {
            for (var i = 0; i < count; i++)
            {
                number++;
                Units.Add(new Unit
                {
                    Id = faction.Substring(0, 1) + number.ToString("000"), Faction = faction, Class = UnitClass.Vehicle,
                    // Every third is a tank: more gun, slower capture.
                    Strength = number % 3 == 0 ? new Strength(1.5f, 0f, 1f) : new Strength(1f, 0f, 3f),
                    Position = new MapPoint(x + (float)random.NextDouble() * 300f, z + (float)random.NextDouble() * 300f),
                    Speed = Speed, Holding = holding
                });
            }
        }

        public void AirDefence(string faction, float x, float z)
        {
            number++;
            Units.Add(new Unit
            {
                Id = faction.Substring(0, 1) + "sam" + number, Faction = faction, Class = UnitClass.Vehicle,
                Strength = new Strength(0f, 1f, 0f), Position = new MapPoint(x, z), AirRange = 10000f, Holding = true,
                Radar = true
            });
        }

        public MissionGraph Graph()
        {
            var graph = new MissionGraph { Sites = Bases.Select(b => b.Site).ToList() };
            foreach (var side in Sides)
            {
                var enemy = Of(side.Enemy);
                if ((Victory & Victory.Capital) != 0)
                    graph.Nodes.Add(Node(side, "capital", ObjectiveKind.Capture, CompleteMode.All,
                        Bases.Where(b => b.Site.Id == enemy.Capital)
                            .Select(b => Target(b.Site, b.Site.Owner == side.Name))));
                if ((Victory & Victory.Bases) != 0)
                    graph.Nodes.Add(Node(side, "bases", ObjectiveKind.Capture, CompleteMode.Some,
                        Bases.Where(b => b.Site.Kind == SiteKind.Airbase)
                            .Select(b => Target(b.Site, b.Site.Owner == side.Name))));
                if ((Victory & Victory.Factories) != 0)
                    graph.Nodes.Add(Node(side, "factories", ObjectiveKind.Destroy, CompleteMode.All,
                        factories.Where(f => f.Owner == side.Enemy).Select(f =>
                        {
                            var target = Target(f, Units.All(u => u.Id != f.Id));
                            target.Owner = side.Enemy;
                            return target;
                        })));
            }
            return graph;
        }

        private static ObjectiveNode Node(
            Side side, string id, ObjectiveKind kind, CompleteMode mode, IEnumerable<MissionTarget> targets)
        {
            return new ObjectiveNode
            {
                Id = id + "-" + side.Name, Faction = side.Name, Kind = kind, Mode = mode, Share = 0.75f,
                Status = NodeStatus.Running, Ends = EndKind.Victory, Targets = targets.ToList()
            };
        }

        private static MissionTarget Target(MissionSite site, bool done)
        {
            return new MissionTarget { Id = site.Id, Done = done, Position = site.Position };
        }

        public void Run(int ticks)
        {
            while (Ticks < ticks && Winner == null)
                Step();
        }

        public void Step()
        {
            var graph = Graph();
            foreach (var side in Sides)
                Plan(side, graph);
            foreach (var side in Sides)
                Move(side);
            Fight();
            if (AirPower)
            {
                foreach (var side in Sides)
                    Fly(side);
            }
            Take();
            Reinforce();
            Judge();
            Ticks++;
        }

        private bool Sees(string faction, MapPoint at)
        {
            return Units.Any(u => u.Faction == faction && u.Class != UnitClass.Building
                    && Distance(u.Position, at) <= Sight)
                || Bases.Any(b => b.Site.Owner == faction && b.Site.Kind == SiteKind.Airbase
                    && Distance(b.Site.Position, at) <= Sight);
        }

        private void Plan(Side side, MissionGraph graph)
        {
            var spotted = Units.Where(u => u.Faction == side.Enemy && Sees(side.Name, u.Position)).ToList();
            var enemy = Units.Where(u => u.Faction == side.Enemy).ToList();
            if (Ticks % Overflight == 0 && enemy.Count > 0)
                spotted.Add(enemy[random.Next(enemy.Count)]);
            foreach (var unit in spotted)
            {
                side.Tracked[unit.Id] = new Contact
                {
                    Id = unit.Id, Class = unit.Class, Strength = unit.Strength, Position = unit.Position,
                    AirRange = unit.AirRange, Radar = unit.Radar, GroundRange = unit.Strength.AntiArmour > 0f ? Range : 0f, LastSeen = Now
                };
                var site = Bases.FirstOrDefault(b => b.Site.Id == unit.Id);
                if (site != null && !site.Site.KnownTo.Contains(side.Name))
                    site.Site.KnownTo.Add(side.Name);
            }

            var own = Units.Where(u => u.Faction == side.Name).Select(u => new OwnUnit
            {
                Id = u.Id, Class = u.Class, Strength = u.Strength, Position = u.Position, TopSpeed = u.Speed
            }).ToList();
            var intel = new IntelOptions();
            side.Memory.Update(
                Now, new SideReading { Contacts = side.Tracked.Values.ToList(), Units = own }, graph.Sites, intel);
            side.Geography.Update(side.Name, own, side.Memory.Contacts, graph.Sites, Now, intel);
            side.Plan = side.Commander.Tick(new PlannerInput
            {
                Faction = side.Name, Now = Now, Goals = GoalSolver.For(graph, side.Name),
                EnemyGoals = GoalSolver.For(graph, side.Enemy), Sites = graph.Sites, Memory = side.Memory,
                Units = own, Busy = new HashSet<string>(Units.Where(u => u.Holding).Select(u => u.Id)),
                Geography = side.Geography, Distances = new Straight(), Intel = intel,
                Waiting = GameOrders ? side.Orders.Waiting(Reader(side)) : new Dictionary<string, string>(),
                Supply = true, Air = AirPower ? Force(side) : null, NuclearAllowed = AirPower, Warheads = AirPower ? 2 : 0
            });
            side.Plans.Add(side.Plan);
        }

        private Func<string, UnitState?> Reader(Side side)
        {
            var mine = Units.Where(u => u.Faction == side.Name && u.Speed > 0f).ToDictionary(u => u.Id);
            return id =>
            {
                Unit unit;
                return mine.TryGetValue(id, out unit)
                    ? new UnitState { Position = unit.Position, Free = !unit.Holding, Speed = 0f }
                    : (UnitState?)null;
            };
        }

        private static readonly AirCapability[] Planes =
        {
            AirCapability.AntiAir, AirCapability.AntiSurface | AirCapability.AntiArmour, AirCapability.AntiRadar,
            AirCapability.Jam | AirCapability.AntiRadar, AirCapability.Troops
        };

        private AirForce Force(Side side)
        {
            var force = new AirForce { Limit = 6, Supply = side.Airframes, Reserve = 2 };
            foreach (var can in Planes)
            {
                var type = new AircraftType { Id = can.ToString(), Speed = 200f };
                type.Loadouts.Add(new AirLoadout { Id = "l", Can = can });
                force.Types.Add(type);
            }
            force.Flying = side.Planes.Select(p => new AirUnit
            {
                Id = p.Id, Can = p.Can, Position = p.Position, Spent = p.Stores <= 0, SpawnedFor = p.SpawnedFor
            }).ToList();
            return force;
        }

        /// <summary>
        /// Spawns what the plan asks for, flies everything 9 km, and lets those that have arrived do their
        /// mission. Enemy air defences shoot at them, half as well while being jammed.
        /// </summary>
        private void Fly(Side side)
        {
            var home = Bases.Where(b => b.Site.Kind == SiteKind.Airbase && b.Site.Owner == side.Name)
                .OrderBy(b => b.Site.Id == side.Capital ? 0 : 1).FirstOrDefault();
            if (home == null)
                return;
            foreach (var spawn in side.Plan.Air.Spawns)
            {
                number++;
                side.Airframes--;
                side.Sorties++;
                side.Planes.Add(new Plane
                {
                    Id = "p" + number, Position = home.Site.Position, SpawnedFor = spawn.MissionKey,
                    Can = (AirCapability)Enum.Parse(typeof(AirCapability), spawn.Type)
                });
            }
            if (Ticks % 4 == 3)
                side.Airframes++;

            var missions = side.Plan.Air.Missions;
            foreach (var plane in side.Planes.ToList())
            {
                var mission = missions.FirstOrDefault(m => m.Aircraft.Contains(plane.Id))
                    ?? missions.FirstOrDefault(m => m.Key == plane.SpawnedFor && plane.Mission == null);
                // Only off a mission that goes on: moving on from a finished one is as it should be.
                if (mission != null && plane.Mission != null && plane.Mission != mission.Key
                    && missions.Any(m => m.Key == plane.Mission))
                {
                    plane.Moves++;
                    side.Moves++;
                }
                plane.Mission = mission == null ? plane.Mission : mission.Key;
                // With nothing to do it burns its fuel.
                if (mission == null)
                    plane.Stores--;
                var to = plane.Stores <= 0 || mission == null ? home.Site.Position : mission.Position;
                plane.Position = Towards(plane.Position, to, 9000f);
                if (plane.Stores <= 0 && Distance(plane.Position, home.Site.Position) < 1f)
                {
                    side.Planes.Remove(plane);
                    side.Airframes++;
                    side.Landed++;
                    continue;
                }
                if (mission != null && plane.Stores > 0 && Distance(plane.Position, mission.Position) < 1f)
                    Act(side, plane, mission);
                if (Shot(side, plane))
                {
                    side.Planes.Remove(plane);
                    side.ShotDown++;
                }
            }
        }

        private void Act(Side side, Plane plane, AirMission mission)
        {
            plane.Stores--;
            var near = Units.Where(u => u.Faction == side.Enemy && Distance(u.Position, mission.Position) <= 3000f)
                .ToList();
            switch (mission.Kind)
            {
                case AirMissionKind.Strike:
                case AirMissionKind.Dead:
                    var targets = mission.Kind == AirMissionKind.Dead ? near.Where(u => u.AirRange > 0f).ToList() : near;
                    if (targets.Count > 0)
                        Hurt(targets[random.Next(targets.Count)], 0.35f);
                    break;
                case AirMissionKind.Cap:
                    var other = Of(side.Enemy);
                    var foe = other.Planes.FirstOrDefault(p => Distance(p.Position, mission.Position) <= 10000f);
                    if (foe != null && random.NextDouble() < 0.3)
                    {
                        other.Planes.Remove(foe);
                        other.ShotDown++;
                    }
                    break;
                case AirMissionKind.Transport:
                    Vehicles(side.Name, 1, mission.Position.X, mission.Position.Z);
                    plane.Stores = 0;
                    break;
            }
        }

        private bool Shot(Side side, Plane plane)
        {
            var jammers = side.Planes.Where(p => (p.Can & AirCapability.Jam) != 0 && p.Mission != null
                && p.Mission.StartsWith("Sead:", StringComparison.Ordinal)).ToList();
            foreach (var sam in Units.Where(u => u.Faction == side.Enemy && u.AirRange > 0f
                && Distance(u.Position, plane.Position) <= u.AirRange))
            {
                var chance = jammers.Any(j => Distance(j.Position, sam.Position) <= 15000f) ? 0.05 : 0.1;
                if (random.NextDouble() < chance)
                    return true;
            }
            return false;
        }

        private static MapPoint Towards(MapPoint from, MapPoint to, float step)
        {
            var length = Distance(from, to);
            return length <= step ? to
                : new MapPoint(from.X + (to.X - from.X) * step / length, from.Z + (to.Z - from.Z) * step / length);
        }

        private void MoveAsInGame(Side side)
        {
            var mine = Units.Where(u => u.Faction == side.Name && u.Speed > 0f).ToDictionary(u => u.Id);
            var read = Reader(side);
            var bases = Bases.Where(b => b.Site.Kind == SiteKind.Airbase).Select(b => b.Site).ToList();
            var parks = bases.Where(b => b.Owner == side.Name).ToDictionary(b => b.Id, b => new Park(b.Position, b.Position, b.Radius));
            side.Orders.Update(side.Plan, parks, read);
            side.Orders.Check(Now, read);
            OrderRequest request;
            while ((request = side.Orders.Next(Now, read)) != null)
            {
                var state = read(request.Id).Value;
                var ordered = DryPosition(state.Position, request.To);
                destinations[request.Id] = ordered;
                side.Orders.Issued(request.Id, Now, request.To, ordered, state);
            }
            var targets = bases.Where(b => b.Owner != side.Name).Select(b => b.Position).ToList();
            foreach (var unit in mine.Values.Where(u => !u.Holding))
            {
                if (side.Orders.Holds(unit.Id))
                    Drive(unit, destinations[unit.Id]);
                else if (targets.Count > 0)
                    Drive(unit, targets.OrderBy(t => Distance(t, unit.Position)).First());
            }
        }

        private static void Drive(Unit unit, MapPoint to)
        {
            var length = Distance(unit.Position, to);
            var step = unit.Speed * TickSeconds;
            unit.Position = length <= step ? to : new MapPoint(
                unit.Position.X + (to.X - unit.Position.X) * step / length,
                unit.Position.Z + (to.Z - unit.Position.Z) * step / length);
        }

        private void Move(Side side)
        {
            if (GameOrders)
            {
                MoveAsInGame(side);
                return;
            }
            var orders = new Dictionary<string, MapPoint>();
            foreach (var operation in side.Plan.Operations)
            {
                var gather = operation.Phase == Phase.Gather && operation.Assembly.HasValue;
                foreach (var unit in operation.Units)
                    orders[unit] = gather ? operation.Assembly.Value : operation.Position;
            }
            foreach (var garrison in side.Plan.Garrisons)
            {
                var at = Bases.Single(b => b.Site.Id == garrison.Key).Site.Position;
                foreach (var unit in garrison.Value)
                    orders[unit] = at;
            }
            foreach (var unit in side.Plan.Reserve)
                orders[unit] = Units.Single(u => u.Id == unit).Position;
            var homes = Bases.Where(b => b.Site.Owner == side.Name && b.Site.Kind == SiteKind.Airbase)
                .Select(b => b.Site.Position).ToList();
            foreach (var unit in Units)
            {
                if (unit.Faction != side.Name || unit.Holding || unit.Speed <= 0f)
                    continue;
                MapPoint to;
                // One with nothing to do pulls back to the nearest base.
                if (!orders.TryGetValue(unit.Id, out to))
                {
                    if (homes.Count == 0)
                        continue;
                    to = homes.OrderBy(h => Distance(h, unit.Position)).First();
                }
                Drive(unit, to);
            }
        }

        private void Fight()
        {
            var hits = new List<KeyValuePair<Unit, float>>();
            foreach (var shooter in Units.Where(u => u.Strength.AntiArmour > 0f))
            {
                var targets = Units.Where(u => u.Faction != shooter.Faction
                    && Distance(u.Position, shooter.Position) <= Range).ToList();
                if (targets.Count == 0)
                    continue;
                // Buildings are shot at when nothing shoots back.
                var soldiers = targets.Where(u => u.Class != UnitClass.Building).ToList();
                var from = soldiers.Count > 0 ? soldiers : targets;
                hits.Add(new KeyValuePair<Unit, float>(
                    from[random.Next(from.Count)],
                    shooter.Strength.AntiArmour * HitRate * (0.5f + (float)random.NextDouble())));
            }
            foreach (var hit in hits)
                hit.Key.Damage += hit.Value;
            foreach (var dead in Units.Where(u => u.Damage >= Toughness(u)).ToList())
                Destroy(dead);
        }

        private static float Toughness(Unit unit)
        {
            return unit.Class == UnitClass.Building ? 2f : 1f;
        }

        private void Hurt(Unit unit, float damage)
        {
            unit.Damage += damage;
            if (unit.Damage >= Toughness(unit))
                Destroy(unit);
        }

        private void Destroy(Unit dead)
        {
            Units.Remove(dead);
            // A destroyed factory is no longer a site, as in the plugin's reading.
            Bases.RemoveAll(b => b.Site.Kind == SiteKind.FactorySite && b.Site.Id == dead.Id);
            Losses++;
            foreach (var side in Sides)
                side.Tracked.Remove(dead.Id);
        }

        private void Take()
        {
            foreach (var held in Bases.Where(b => b.Site.Capturable))
            {
                var inside = Units.Where(u => u.Class == UnitClass.Vehicle
                    && Distance(u.Position, held.Site.Position) <= held.Site.Radius).ToList();
                var best = Sides.Select(s => s.Name).Where(n => n != held.Site.Owner)
                    .Select(n => new
                    {
                        Name = n,
                        Surplus = inside.Where(u => u.Faction == n).Sum(u => u.Strength.Capture)
                            - inside.Where(u => u.Faction != n).Sum(u => u.Strength.Capture)
                    })
                    .OrderByDescending(x => x.Surplus).First();
                if (best.Surplus <= 0f)
                {
                    held.Progress = Math.Max(0f, held.Progress - 0.1f);
                    continue;
                }
                if (held.Taking != best.Name)
                    held.Progress = 0f;
                held.Taking = best.Name;
                held.Progress += best.Surplus / CaptureWork;
                if (held.Progress < 1f)
                    continue;
                held.Site.Owner = best.Name;
                held.Progress = 0f;
                Captures++;
            }
        }

        private void Reinforce()
        {
            foreach (var side in Sides)
            {
                if (Ticks % side.Trickle != side.Trickle - 1
                    || Units.Count(u => u.Faction == side.Name && u.Speed > 0f) >= side.Cap)
                    continue;
                var at = Bases.Where(b => b.Site.Kind == SiteKind.Airbase && b.Site.Owner == side.Name)
                    .OrderBy(b => b.Site.Id == side.Capital ? 0 : 1).FirstOrDefault();
                if (at != null)
                    Vehicles(side.Name, 1, at.Site.Position.X, at.Site.Position.Z);
            }
        }

        private void Judge()
        {
            foreach (var side in Sides)
            {
                var graph = Graph();
                if (graph.Nodes.Where(n => n.Faction == side.Name).Any(n => n.Targets.Count(t => t.Done)
                    >= (n.Mode == CompleteMode.Some ? (int)Math.Ceiling(n.Targets.Count * n.Share) : n.Targets.Count)))
                {
                    Winner = side.Name;
                    return;
                }
            }
        }

        public static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }
    }
}
