using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>One weapon mount of the game, as far as choosing loadouts goes.</summary>
    public class MountFacts
    {
        public string Id;
        public float AntiSurface;
        public float AntiAir;
        public float AntiRadar;
        /// <summary>The highest armour tier it is any good against.</summary>
        public float Armour;
        public int Rounds;
        public bool Gun;
        /// <summary>A beam or a pod, not something dropped or fired at the ground.</summary>
        public bool Energy;
        public bool Nuclear;
        public bool Jammer;
        public bool Troops;
        public bool Cargo;
        /// <summary>Its cargo is vehicles that can take ground.</summary>
        public bool Vehicles;
        /// <summary>Its cargo rearms vehicles, rearms ships, or repairs.</summary>
        public bool Supply;
        public bool NavalSupply;
        public bool Repair;
        /// <summary>A drone of its own.</summary>
        public bool MountedUnit;
    }

    public class HardpointFacts
    {
        /// <summary>What may be hung on it.</summary>
        public List<MountFacts> Options = new List<MountFacts>();
        /// <summary>Numbers of the sets which, when filled, leave this one empty.</summary>
        public List<int> Precludes = new List<int>();
    }

    public class BuiltLoadout
    {
        public string Id;
        /// <summary>A mount id or null for each hardpoint set, in order.</summary>
        public string[] Mounts;
    }

    /// <summary>What to do with the game's turn to put up an AI aircraft.</summary>
    public enum SpawnAction { Game, Spawn, Hold }

    /// <summary>The game's rules on AI aircraft, and what their weapons are for.</summary>
    public static class AirRules
    {
        private const float AntiAirFrom = 0.7f;
        private const float AntiSurfaceFrom = 0.4f;
        private const float AntiRadarFrom = 0.5f;
        private const float ArmourFrom = 7f;

        private static bool AirToAir(MountFacts m)
        {
            return !m.Gun && !m.Energy && m.AntiAir >= AntiAirFrom;
        }

        private static bool Ground(MountFacts m)
        {
            return !m.Gun && !m.Energy && !m.Cargo && !m.MountedUnit && m.AntiSurface >= AntiSurfaceFrom;
        }

        private static bool Radar(MountFacts m)
        {
            return !m.Jammer && m.AntiRadar >= AntiRadarFrom;
        }

        public static AirCapability Capability(IEnumerable<MountFacts> mounts)
        {
            var can = AirCapability.None;
            var air = 0;
            var other = 0;
            foreach (var m in mounts)
            {
                if (m == null)
                    continue;
                if (m.Nuclear)
                    can |= AirCapability.Nuclear;
                if (m.Jammer)
                    can |= AirCapability.Jam;
                if (Radar(m))
                    can |= AirCapability.AntiRadar;
                if (Ground(m))
                    can |= AirCapability.AntiSurface | (m.Armour >= ArmourFrom ? AirCapability.AntiArmour : 0);
                if (m.Troops)
                    can |= AirCapability.Troops;
                if (m.Cargo && m.Vehicles)
                    can |= AirCapability.Vehicles;
                if (m.Cargo && m.Supply)
                    can |= AirCapability.Supply;
                if (m.Cargo && m.NavalSupply)
                    can |= AirCapability.NavalSupply;
                if (m.Cargo && m.Repair)
                    can |= AirCapability.Repair;
                if (AirToAir(m))
                    air++;
                else if (Ground(m) || Radar(m))
                    other++;
            }
            // A missile or two for self defence among bombs is no air cover.
            if (air > 0 && air >= other)
                can |= AirCapability.AntiAir;
            return can;
        }

        /// <summary>
        /// Whether a loadout of the game's standard ones may be put up. One the game has switched off only if
        /// it rearms vehicles: all such are, and without them nothing could.
        /// </summary>
        public static bool Accepts(bool disabled, AirCapability can)
        {
            return !disabled || (can & AirCapability.Supply) != 0;
        }

        /// <summary>False for drones and for cargo that nothing here has a use for.</summary>
        public static bool Usable(IEnumerable<MountFacts> mounts)
        {
            return !mounts.Any(m => m != null && (m.MountedUnit
                || (m.Cargo && !m.Vehicles && !m.Troops && !m.Supply && !m.NavalSupply && !m.Repair)));
        }

        /// <summary>Loadouts for a type the game has none for, one for each thing it can be armed for.</summary>
        public static List<BuiltLoadout> Build(IList<HardpointFacts> sets)
        {
            var built = new List<BuiltLoadout>();
            Add(built, sets, "AntiAir", AirCapability.AntiAir, AirToAir);
            Add(built, sets, "Strike", AirCapability.AntiSurface, m => Ground(m) && m.Armour >= ArmourFrom, Ground);
            Add(built, sets, "Dead", AirCapability.AntiRadar | AirCapability.AntiSurface, Radar, Ground);
            Add(built, sets, "Sead", AirCapability.Jam, m => m.Jammer, Radar);
            return built;
        }

        private static void Add(
            List<BuiltLoadout> built, IList<HardpointFacts> sets, string id, AirCapability purpose,
            params Func<MountFacts, bool>[] wanted)
        {
            var chosen = new MountFacts[sets.Count];
            // Then what defends it, then a gun.
            var order = wanted.Concat(new Func<MountFacts, bool>[] { AirToAir, m => m.Gun }).ToList();
            for (var i = 0; i < sets.Count; i++)
            {
                if (sets[i].Precludes.Any(p => p >= 0 && p < i && chosen[p] != null)
                    || Enumerable.Range(0, i).Any(j => chosen[j] != null && sets[j].Precludes.Contains(i)))
                    continue;
                var options = sets[i].Options
                    .Where(m => m != null && !m.Nuclear && !m.Cargo && !m.Troops && !m.MountedUnit).ToList();
                foreach (var fits in order)
                {
                    chosen[i] = options.Where(fits)
                        .OrderByDescending(m => Math.Max(m.AntiSurface, Math.Max(m.AntiAir, m.AntiRadar)))
                        .ThenByDescending(m => m.Rounds)
                        .ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault();
                    if (chosen[i] != null)
                        break;
                }
            }
            if ((Capability(chosen) & purpose) != 0)
                built.Add(new BuiltLoadout { Id = id, Mounts = chosen.Select(m => m == null ? null : m.Id).ToArray() });
        }

        /// <summary>Whether the game's AI has finished with the sortie, so that it crews no mission.</summary>
        /// <param name="landing">Landing or parked.</param>
        /// <param name="takenOff">It has flown, so that taxiing is the way in.</param>
        /// <param name="delivered">It has put cargo down.</param>
        /// <param name="delivering">Still on the delivery run.</param>
        public static bool GoingHome(bool landing, bool taxiing, bool takenOff, bool delivered, bool delivering)
        {
            return landing || (taxiing && takenOff) || (delivered && !delivering);
        }

        /// <summary>The most AI aircraft the game lets a side have.</summary>
        public static int Limit(int limit, int enemyPlayers, float perEnemy, int friendlyPlayers, float perFriendly)
        {
            // The game puts one up while it has fewer than this.
            var most = (float)limit + enemyPlayers * perEnemy - friendlyPlayers * perFriendly;
            return Math.Max(0, (int)Math.Ceiling(most));
        }

        /// <summary>Airframes of one type that AI may take.</summary>
        public static int Available(int stock, int reserve, int players, int extraPerPlayer)
        {
            return Math.Max(0, stock - (reserve + players * extraPerPlayer));
        }

        /// <param name="flying">As the game counts them.</param>
        /// <param name="pending">Spawned and not yet there, which the game does not count.</param>
        /// <param name="held">Still needed by the commander's missions: the game may not take that room.</param>
        public static SpawnAction Next(int flying, int pending, int limit, bool wanted, int held)
        {
            if (flying + pending >= limit)
                return SpawnAction.Hold;
            if (wanted)
                return SpawnAction.Spawn;
            return flying + pending + held < limit ? SpawnAction.Game : SpawnAction.Hold;
        }
    }
}
