using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    [Flags]
    public enum AirCapability
    {
        None = 0,
        AntiRadar = 1,
        Jam = 2,
        AntiSurface = 4,
        AntiArmour = 8,
        AntiAir = 16,
        Troops = 32,
        Vehicles = 64,
        Nuclear = 128,
        /// <summary>Cargo that rearms vehicles, ships, or repairs buildings.</summary>
        Supply = 256,
        NavalSupply = 512,
        Repair = 1024
    }

    public enum AirMissionKind { Cap, Strike, Dead, Sead, Recon, Transport, Supply, NavalSupply, Repair }

    public class AirLoadout
    {
        public string Id;
        public AirCapability Can;
    }

    public class AircraftType
    {
        public string Id;
        /// <summary>Metres a second.</summary>
        public float Speed;
        /// <summary>Metres from an own airbase it can work at, 0 if unknown.</summary>
        public float Range;
        /// <summary>Airframes in stock.</summary>
        public int Available = int.MaxValue;
        public List<AirLoadout> Loadouts = new List<AirLoadout>();
    }

    public class AircraftChoice
    {
        public string Type;
        public string Loadout;
    }

    /// <summary>Which aircraft and loadout the commander sends on a mission. Never a nuclear one.</summary>
    public static class AirChooser
    {
        private const AirCapability Cargo = AirCapability.Troops | AirCapability.Vehicles;
        private const AirCapability Support =
            AirCapability.Supply | AirCapability.NavalSupply | AirCapability.Repair;

        /// <summary>Whether something that can do this is any use on the mission.</summary>
        public static bool Serves(AirCapability can, AirMissionKind kind)
        {
            if ((can & AirCapability.Nuclear) != 0 || (!Supports(kind) && (can & Support) != 0))
                return false;
            return Wanted(kind).Any(wanted => wanted(can));
        }

        /// <summary>A supply or repair run, which the game's own pilots fly.</summary>
        public static bool Supports(AirMissionKind kind)
        {
            return kind == AirMissionKind.Supply || kind == AirMissionKind.NavalSupply
                || kind == AirMissionKind.Repair;
        }

        /// <summary>It carries supplies or repairs, so it is for nothing else.</summary>
        public static bool Carries(AirCapability can)
        {
            return (can & Support) != 0;
        }

        /// <summary>What will do, the best first.</summary>
        private static Func<AirCapability, bool>[] Wanted(AirMissionKind kind)
        {
            switch (kind)
            {
                case AirMissionKind.Cap: return new[] { All(AirCapability.AntiAir) };
                case AirMissionKind.Strike:
                    return new[] { All(AirCapability.AntiArmour), All(AirCapability.AntiSurface) };
                case AirMissionKind.Dead:
                    return new[] { All(AirCapability.AntiRadar), All(AirCapability.AntiSurface) };
                case AirMissionKind.Sead:
                    return new[] { All(AirCapability.Jam | AirCapability.AntiRadar), All(AirCapability.Jam) };
                case AirMissionKind.Transport:
                    return new[] { All(AirCapability.Vehicles), All(AirCapability.Troops) };
                case AirMissionKind.Supply: return new[] { All(AirCapability.Supply) };
                case AirMissionKind.NavalSupply: return new[] { All(AirCapability.NavalSupply) };
                case AirMissionKind.Repair: return new[] { All(AirCapability.Repair) };
                default:
                    return new Func<AirCapability, bool>[] { can => (can & Cargo) == 0, can => true };
            }
        }

        private static Func<AirCapability, bool> All(AirCapability needed)
        {
            return can => (can & needed) == needed;
        }

        /// <summary>One of the best that can get that far, or null.</summary>
        /// <param name="distance">Metres from the nearest own airbase.</param>
        public static AircraftChoice Choose(
            IEnumerable<AircraftType> types, AirMissionKind kind, float distance, Random random)
        {
            var reaching = types
                .Where(t => t.Available > 0 && (t.Range <= 0f || distance <= t.Range))
                .OrderBy(t => t.Id, StringComparer.Ordinal)
                .SelectMany(t => t.Loadouts
                    .Where(l => Serves(l.Can, kind))
                    .OrderBy(l => l.Id, StringComparer.Ordinal)
                    .Select(l => new { Type = t, Loadout = l }))
                .ToList();
            foreach (var wanted in Wanted(kind))
            {
                var fit = reaching.Where(r => wanted(r.Loadout.Can)).ToList();
                if (fit.Count == 0)
                    continue;
                var chosen = fit[random.Next(fit.Count)];
                return new AircraftChoice { Type = chosen.Type.Id, Loadout = chosen.Loadout.Id };
            }
            return null;
        }
    }

    /// <summary>An AI aircraft of the side in the air or on the way up.</summary>
    public class AirUnit
    {
        public string Id;
        /// <summary>What it carries.</summary>
        public AirCapability Can;
        public MapPoint Position;
        /// <summary>Out of stores or fuel: it goes home by the game's own ways.</summary>
        public bool Spent;
        /// <summary>The MissionKey of the spawn it came from, or null.</summary>
        public string SpawnedFor;
        /// <summary>Spawned and not yet there: its Id will change.</summary>
        public bool Coming;
    }

    /// <summary>The air force a side may direct.</summary>
    public class AirForce
    {
        /// <summary>The most AI aircraft the game allows the side now.</summary>
        public int Limit;
        /// <summary>Airframes in stock, and how many of them are not to be used.</summary>
        public int Supply = int.MaxValue;
        public int Reserve;
        /// <summary>All AI aircraft of the side.</summary>
        public List<AirUnit> Flying = new List<AirUnit>();
        /// <summary>What can be spawned now.</summary>
        public List<AircraftType> Types = new List<AircraftType>();
        /// <summary>Where a vehicle or a ship waits for ammo and a base for repair, or null.</summary>
        public MapPoint? Rearm;
        public MapPoint? NavalRearm;
        public MapPoint? Repair;
    }
}
