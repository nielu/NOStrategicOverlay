using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>An AI aircraft as it is in the game.</summary>
    public class SeenAircraft
    {
        public string Id;
        /// <summary>The hangar it came out of, or null.</summary>
        public string Hangar;
        public AirCapability Can;
        public MapPoint Position;
        public bool Spent;
    }

    /// <summary>
    /// One side's spawns: those still wanted, those on their way out of a hangar, and which aircraft came of
    /// which. One per side and mission.
    /// </summary>
    public class SpawnBook
    {
        /// <summary>Seconds an aircraft may take to appear: a carrier opens its doors first.</summary>
        public const float GiveUpAfter = 90f;
        /// <summary>Times a mission's spawn may be refused before the game gets the room back.</summary>
        public const int Attempts = 4;

        private class Coming
        {
            public AirUnit Unit;
            public string Hangar;
            public float Since;
        }

        private class Need
        {
            public string Key;
            /// <summary>As many as it wants and can have.</summary>
            public int Aircraft;
            public HashSet<string> Assigned;
            public int Failures;
        }

        private readonly List<AirSpawn> orders = new List<AirSpawn>();
        private readonly List<Need> needs = new List<Need>();
        private List<AirUnit> last = new List<AirUnit>();
        private float orderedAt;
        private float orderLife;
        private readonly List<Coming> coming = new List<Coming>();
        private readonly HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> missions = new Dictionary<string, string>(StringComparer.Ordinal);
        private int started;

        /// <summary>Spawned and not yet seen, as of the last look.</summary>
        public int Pending { get { return coming.Count; } }

        /// <summary>The spawns and missions of a new plan, in place of the last one's.</summary>
        /// <param name="types">What could be had when it was made.</param>
        /// <param name="life">Seconds it stands without a newer one.</param>
        public void Order(AirPlan plan, IEnumerable<AircraftType> types, float now, float life)
        {
            Cancel();
            orders.AddRange(plan.Spawns);
            orderedAt = now;
            orderLife = life;
            var had = types.ToList();
            var stock = had.GroupBy(t => t.Id).ToDictionary(same => same.Key, same => same.First().Available);
            foreach (var spawn in plan.Spawns.Where(s => stock.ContainsKey(s.Type)))
                stock[spawn.Type]--;
            foreach (var mission in plan.Missions)
            {
                var count = mission.Aircraft.Count + plan.Spawns.Count(s => s.MissionKey == mission.Key);
                // Beyond what the plan found, only what there is still an airframe for.
                while (count < mission.Wanted)
                {
                    var type = had.FirstOrDefault(
                        t => stock[t.Id] > 0 && t.Loadouts.Any(l => AirChooser.Serves(l.Can, mission.Kind)));
                    if (type == null)
                        break;
                    stock[type.Id]--;
                    count++;
                }
                needs.Add(new Need
                {
                    Key = mission.Key, Aircraft = Math.Min(count, mission.Wanted),
                    Assigned = new HashSet<string>(mission.Aircraft, StringComparer.Ordinal)
                });
            }
        }

        public void Cancel()
        {
            orders.Clear();
            needs.Clear();
        }

        /// <summary>The spawns still to do, the first first.</summary>
        public List<AirSpawn> Wanted(float now)
        {
            Expire(now);
            return orders.ToList();
        }

        /// <summary>
        /// Aircraft the missions still need that are neither there nor on the way, as of the last look: room
        /// the game is not to fill.
        /// </summary>
        public int Held(float now)
        {
            Expire(now);
            var assigned = new HashSet<string>(needs.SelectMany(n => n.Assigned), StringComparer.Ordinal);
            return needs.Sum(need => Math.Max(0, need.Aircraft - last.Count(u => !u.Spent
                && (need.Assigned.Contains(u.Id) || (u.SpawnedFor == need.Key && !assigned.Contains(u.Id))))));
        }

        /// <summary>A wanted spawn that could not be done just now.</summary>
        public void Failed(AirSpawn spawn)
        {
            var need = needs.FirstOrDefault(n => n.Key == spawn.MissionKey);
            if (need != null && ++need.Failures < Attempts)
                return;
            orders.RemoveAll(s => s.MissionKey == spawn.MissionKey);
            needs.Remove(need);
        }

        private void Expire(float now)
        {
            if (now - orderedAt > orderLife)
                Cancel();
        }

        /// <summary>A wanted spawn the game has accepted.</summary>
        public void Started(AirSpawn spawn, string hangar, AirCapability can, MapPoint at, float now)
        {
            orders.Remove(spawn);
            coming.Add(new Coming
            {
                Hangar = hangar, Since = now,
                Unit = new AirUnit
                {
                    Id = "coming:" + ++started, Can = can, Position = at, SpawnedFor = spawn.MissionKey, Coming = true
                }
            });
            last.Add(coming[coming.Count - 1].Unit);
        }

        /// <summary>All AI aircraft of the side, those still to appear included.</summary>
        public List<AirUnit> Observe(IEnumerable<SeenAircraft> seen, float now)
        {
            var flying = new List<AirUnit>();
            foreach (var aircraft in seen)
            {
                if (known.Add(aircraft.Id))
                {
                    var from = coming.FirstOrDefault(c => c.Hangar == aircraft.Hangar);
                    if (from != null)
                    {
                        coming.Remove(from);
                        missions[aircraft.Id] = from.Unit.SpawnedFor;
                    }
                }
                string mission;
                missions.TryGetValue(aircraft.Id, out mission);
                flying.Add(new AirUnit
                {
                    Id = aircraft.Id, Can = aircraft.Can, Position = aircraft.Position, Spent = aircraft.Spent,
                    SpawnedFor = mission
                });
            }
            coming.RemoveAll(c => now - c.Since > GiveUpAfter);
            flying.AddRange(coming.Select(c => c.Unit));
            last = flying;
            return flying;
        }
    }
}
