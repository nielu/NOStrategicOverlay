using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>One side's world for the planner tests. We are Blue; a vehicle has strength 1.</summary>
    internal class CommanderScenario
    {
        private class Straight : IDistanceProvider
        {
            public Route Route(MapPoint from, MapPoint to)
            {
                return Core.Route.Straight(from, to);
            }
        }

        public readonly List<MissionSite> Sites = new List<MissionSite>();
        public readonly List<OwnUnit> Units = new List<OwnUnit>();
        public readonly List<Contact> Contacts = new List<Contact>();
        public readonly List<Goal> Goals = new List<Goal>();
        public readonly List<Goal> EnemyGoals = new List<Goal>();
        public readonly List<SupportNeed> Needs = new List<SupportNeed>();
        public readonly HashSet<string> Busy = new HashSet<string>();
        public readonly List<MapPoint> EnemyAircraft = new List<MapPoint>();
        public MapPoint? TruckNeed;
        public readonly SideMemory Memory = new SideMemory();
        public readonly Dictionary<string, string> Waiting = new Dictionary<string, string>();
        public readonly PlannerOptions Options = new PlannerOptions();
        private Commander commander;
        public int Seed = 1;
        public AirForce Air;
        public bool NuclearAllowed;
        public int Warheads;
        public bool Supply;
        public PersonalityKind Personality = PersonalityKind.Balanced;

        public MissionSite Site(string id, string owner, float x, float z = 0f, SiteKind kind = SiteKind.Airbase)
        {
            var site = new MissionSite
            {
                Id = id, Owner = owner, Kind = kind, Capturable = true, Position = new MapPoint(x, z), Radius = 1000f
            };
            Sites.Add(site);
            return site;
        }

        /// <summary>Capturers with anti-armour 1.</summary>
        public void Vehicles(int count, float x, float z = 0f, string prefix = "u", float capture = 3f)
        {
            for (var i = 0; i < count; i++)
            {
                Units.Add(new OwnUnit
                {
                    Id = prefix + (Units.Count + 100), Class = UnitClass.Vehicle,
                    Strength = new Strength(1f, 0f, capture), Position = new MapPoint(x + i * 10f, z), TopSpeed = 15f
                });
            }
        }

        public Contact Enemy(
            string id, float x, float z = 0f, float strength = 1f, UnitClass kind = UnitClass.Vehicle,
            float airRange = 0f, float lastSeen = 0f)
        {
            var contact = new Contact
            {
                Id = id, Class = kind, Position = new MapPoint(x, z), LastSeen = lastSeen,
                Strength = new Strength(strength, airRange > 0f ? 1f : 0f, 0f),
                AirRange = airRange, GroundRange = 1500f
            };
            Contacts.Add(contact);
            return contact;
        }

        public void Capture(string site, float value)
        {
            Goals.Add(new Goal
            {
                Kind = GoalKind.Capture, TargetId = site, ObjectiveId = "o-" + site, Value = value, Steps = 1
            });
        }

        public void EnemyCapture(string site, float value)
        {
            EnemyGoals.Add(new Goal
            {
                Kind = GoalKind.Capture, TargetId = site, ObjectiveId = "e-" + site, Value = value, Steps = 1
            });
        }

        public void Destroy(string unit, float value)
        {
            Goals.Add(new Goal
            {
                Kind = GoalKind.Destroy, TargetId = unit, ObjectiveId = "d-" + unit, Value = value, Steps = 1
            });
        }

        /// <summary>A scout of ours was there at time 0.</summary>
        public void Look(string site)
        {
            var reading = new SideReading();
            reading.Units.Add(new OwnUnit
            {
                Class = UnitClass.Vehicle, Position = Sites.Single(s => s.Id == site).Position
            });
            Memory.Update(0f, reading, Sites, new IntelOptions());
        }

        public Plan Tick(float now = 0f)
        {
            if (commander == null)
                commander = new Commander(Options, new StanceOptions(), Seed, Personality);
            var intel = new IntelOptions();
            Memory.Update(
                now, new SideReading { Contacts = Contacts.ToList(), Units = Units.ToList() }, Sites, intel);
            return commander.Tick(new PlannerInput
            {
                Faction = "Blue", Now = now, Goals = Goals, EnemyGoals = EnemyGoals, Sites = Sites,
                Memory = Memory, Units = Units, Busy = Busy, Needs = Needs, Intel = intel, Waiting = Waiting,
                Air = Air, NuclearAllowed = NuclearAllowed, Warheads = Warheads, Supply = Supply,
                EnemyAircraft = EnemyAircraft, TruckNeed = TruckNeed,
                Geography = Geography.Build(
                    "Blue", Units, Memory.Contacts, Sites, now, intel, new GeographyOptions()),
                Distances = new Straight()
            });
        }
    }
}
