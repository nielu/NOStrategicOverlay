using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using NuclearOption.SavedMission;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// One side's AI aircraft, on the host: what the game has that may be put up, what is flying, and putting
    /// up what the commander wants instead of the game's random pick. One per side and mission.
    /// Never a nuclear weapon, and never a null loadout: the game arms that itself, with nukes if it may.
    /// </summary>
    internal class AirCommand
    {
        private const string Tag = "[air] ";
        private static readonly FieldInfo ActiveField = AccessTools.Field(typeof(FactionHQ), "activeAIAircraft");

        private class Armament
        {
            public string Id;
            public AirCapability Can;
            public Loadout Loadout;
            public float Fuel;
        }

        private class Entry
        {
            public AircraftDefinition Definition;
            public WeaponManager Weapons;
            public readonly Dictionary<string, Armament> Loadouts = new Dictionary<string, Armament>();
        }

        private static readonly HashSet<string> Logged = new HashSet<string>();
        private readonly SpawnBook book = new SpawnBook();
        private readonly AirDirector director = new AirDirector();
        private readonly SupplyFlights supplies = new SupplyFlights();
        private readonly Dictionary<string, MapPoint> missions = new Dictionary<string, MapPoint>();
        private Dictionary<string, Entry> catalogue;

        public static bool Possible()
        {
            return ActiveField != null;
        }

        /// <summary>What the planner may direct, now.</summary>
        public AirForce Read(FactionHQ hq, float now)
        {
            var force = new AirForce { Flying = Look(hq, now), Limit = Limit(hq), Reserve = 0, Supply = 0 };
            var bases = Bases(hq).ToList();
            foreach (var pair in Catalogue(hq))
            {
                var definition = pair.Value.Definition;
                var available = Available(hq, definition);
                if (available <= 0 || !bases.Any(b => b.CanSpawnAircraft(definition)))
                    continue;
                var loadouts = pair.Value.Loadouts.Values
                    .Where(l => Plugin.Supply.Value || !AirChooser.Carries(l.Can))
                    .Select(l => new AirLoadout { Id = l.Id, Can = l.Can }).ToList();
                if (loadouts.Count == 0)
                    continue;
                force.Supply += available;
                force.Types.Add(new AircraftType { Id = pair.Key, Available = available, Loadouts = loadouts });
            }
            if (Plugin.Supply.Value)
            {
                ReadWaiting(hq, force);
                LogUnserved(hq, force);
            }
            return force;
        }

        /// <summary>
        /// Who waits for supplies or repair, asked the way the game asks before it puts up such an aircraft:
        /// its transport pilots serve nobody else.
        /// </summary>
        private static void ReadWaiting(FactionHQ hq, AirForce force)
        {
            try
            {
                var controller = hq.RearmMissionController;
                Unit unit;
                if (controller != null && controller.TryGetUnitNeedingRearm(false, true, out unit))
                    force.Rearm = ToPoint(unit.GlobalPosition());
                if (controller != null && controller.TryGetUnitNeedingRearm(true, false, out unit))
                    force.NavalRearm = ToPoint(unit.GlobalPosition());
                force.Repair = Damaged(hq);
            }
            catch (Exception e)
            {
                LogSupply("no supply or repair aircraft, the need cannot be read: " + e.Message);
            }
        }

        /// <summary>A repair vehicle mends what is within this of it (metres).</summary>
        private const float RepairReach = 300f;

        /// <summary>
        /// An own base with a destroyed building that the game can bring back and no repair vehicle beside it
        /// at work, or null.
        /// </summary>
        private static MapPoint? Damaged(FactionHQ hq)
        {
            List<GlobalPosition> repairers = null;
            foreach (var airbase in Bases(hq))
            {
                if (airbase.AttachedAirbase || airbase.center == null)
                    continue;
                foreach (var building in airbase.buildings)
                {
                    if (building == null || !building.disabled || !building.IsRepairable())
                        continue;
                    repairers = repairers ?? Repairers(hq);
                    var at = building.GlobalPosition();
                    if (!repairers.Any(r => FastMath.InRange(r, at, RepairReach)))
                        return ToPoint(airbase.center.GlobalPosition());
                }
            }
            return null;
        }

        private static List<GlobalPosition> Repairers(FactionHQ hq)
        {
            var found = new List<GlobalPosition>();
            foreach (var unit in UnitRegistry.allUnits)
            {
                var vehicle = unit as GroundVehicle;
                Repairer repairer;
                if (vehicle != null && !vehicle.disabled && vehicle.NetworkHQ == hq
                    && vehicle.TryGetComponent(out repairer))
                    found.Add(vehicle.GlobalPosition());
            }
            return found;
        }

        /// <summary>A need that nothing to be had can fly, told once for each.</summary>
        private static void LogUnserved(FactionHQ hq, AirForce force)
        {
            Action<MapPoint?, AirMissionKind> look = (at, kind) =>
            {
                if (at.HasValue && !force.Types.Any(t => t.Loadouts.Any(l => AirChooser.Serves(l.Can, kind))))
                {
                    LogSupply(hq.faction.factionName + " has a " + kind
                        + " need and no aircraft type it can put up serves it");
                }
            };
            look(force.Rearm, AirMissionKind.Supply);
            look(force.NavalRearm, AirMissionKind.NavalSupply);
            look(force.Repair, AirMissionKind.Repair);
        }

        private static void LogSupply(string message)
        {
            if (Logged.Add(message))
                Plugin.Log.LogWarning("[supply] " + message);
        }

        /// <summary>A new plan, made from what Read gave.</summary>
        public void Take(AirPlan plan, AirForce force, float now, float life)
        {
            if (force == null)
            {
                Cancel();
                return;
            }
            missions.Clear();
            foreach (var mission in plan.Missions)
                missions[mission.Key] = mission.Position;
            book.Order(plan, force.Types, now, life);
            director.Take(plan, force.Flying.Select(u => u.Id), now, life);
        }

        /// <summary>The game spawns, and flies its aircraft, as it likes until the next plan.</summary>
        public void Cancel()
        {
            book.Cancel();
            director.Cancel();
            AirPilots.ReleaseAll(this, "no plan");
        }

        /// <summary>Keeps the aircraft on their missions and lets go of those that are done. Call often.</summary>
        public void Steer(FactionHQ hq, UnitIndex units, float now)
        {
            var flying = Look(hq, now);
            var directions = director.Directions(flying, now, id =>
            {
                Unit unit;
                // Null once the game has removed the object.
                return units.TryGet(id, out unit) && (unit == null || unit.disabled);
            });
            var spent = new HashSet<string>(flying.Where(u => u.Spent).Select(u => u.Id), StringComparer.Ordinal);
            var alive = new HashSet<Aircraft>();
            foreach (var aircraft in Active(hq))
            {
                if (aircraft == null)
                    continue;
                alive.Add(aircraft);
                var id = IntelReader.IdOf(aircraft);
                AirMission mission;
                if (directions.TryGetValue(id, out mission) && AirPilots.AiFlown(aircraft))
                    AirPilots.Direct(this, aircraft, mission, units, now);
                else
                    AirPilots.Release(aircraft, spent.Contains(id) ? "out of stores or fuel, or going home" : "mission over");
            }
            AirPilots.Keep(this, alive);
        }

        /// <summary>The game's turn to put up an aircraft. True if the game is not to do it itself.</summary>
        public bool Deploy(FactionHQ hq, float now)
        {
            // First, so that what has appeared is not counted twice.
            Look(hq, now);
            var wanted = book.Wanted(now);
            var flying = Active(hq).Count;
            var limit = Limit(hq);
            var action = AirRules.Next(flying, book.Pending, limit, wanted.Count > 0, book.Held(now));
            if (action != SpawnAction.Spawn)
                return action == SpawnAction.Hold;
            foreach (var spawn in wanted)
            {
                if (TrySpawn(hq, spawn, now))
                    return true;
                Entry entry;
                Armament armament;
                if (Catalogue(hq).TryGetValue(spawn.Type, out entry)
                    && entry.Loadouts.TryGetValue(spawn.Loadout, out armament) && AirChooser.Carries(armament.Can))
                {
                    LogSupply(hq.faction.factionName + " could not put up " + entry.Definition.unitName + " ("
                        + armament.Id + ")");
                }
                book.Failed(spawn);
            }
            // Nothing could be put up: the game may still use what is not being held.
            return AirRules.Next(flying, book.Pending, limit, false, book.Held(now)) == SpawnAction.Hold;
        }

        private bool TrySpawn(FactionHQ hq, AirSpawn spawn, float now)
        {
            Entry entry;
            Armament armament;
            if (!Catalogue(hq).TryGetValue(spawn.Type, out entry)
                || !entry.Loadouts.TryGetValue(spawn.Loadout, out armament))
                return false;
            var definition = entry.Definition;
            if (Available(hq, definition) <= 0 || hq.restrictedAircraft.Contains(definition.jsonKey)
                || armament.Loadout == null || !armament.Loadout.AllowedByHQ(entry.Weapons, hq)
                || (Capability(armament.Loadout) & AirCapability.Nuclear) != 0
                || (!Plugin.Supply.Value && AirChooser.Carries(armament.Can)))
                return false;

            MapPoint at;
            var placed = missions.TryGetValue(spawn.MissionKey, out at);
            var bases = Bases(hq)
                .Where(b => b.CanSpawnAircraft(definition) && Stocked(armament.Loadout, b))
                .OrderBy(b => placed ? Distance(b, at) : 0f);
            foreach (var airbase in bases)
            {
                var livery = definition.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
                var result = airbase.TrySpawnAircraft(
                    null, definition, new LiveryKey(livery), armament.Loadout, null, armament.Fuel);
                if (!result.Allowed)
                    continue;
                var hangar = result.Hangar;
                var position = hangar.transform.GlobalPosition();
                book.Started(spawn, KeyOf(hangar), armament.Can, new MapPoint(position.x, position.z), now);
                Plugin.Log.LogInfo((AirChooser.Carries(armament.Can) ? "[supply] " : Tag)
                    + hq.faction.factionName + " puts up " + definition.unitName + " ("
                    + armament.Id + ") for " + spawn.MissionKey);
                return true;
            }
            return false;
        }

        private List<AirUnit> Look(FactionHQ hq, float now)
        {
            var seen = new List<SeenAircraft>();
            var byId = new Dictionary<string, Aircraft>(StringComparer.Ordinal);
            foreach (var aircraft in Active(hq))
            {
                if (aircraft == null || aircraft.definition == null)
                    continue;
                byId[IntelReader.IdOf(aircraft)] = aircraft;
                var position = aircraft.GlobalPosition();
                var hangar = aircraft.NetworkspawningHangar;
                seen.Add(new SeenAircraft
                {
                    Id = IntelReader.IdOf(aircraft),
                    Hangar = hangar == null ? null : KeyOf(hangar),
                    Can = aircraft.loadout == null ? AirCapability.None : Capability(aircraft.loadout),
                    Position = new MapPoint(position.x, position.z),
                    Spent = Spent(aircraft)
                });
            }
            var flying = book.Observe(seen, now);
            LogDeliveries(hq, flying, byId);
            return flying;
        }

        /// <summary>How each supply or repair aircraft the commander put up ends.</summary>
        private void LogDeliveries(FactionHQ hq, List<AirUnit> flying, Dictionary<string, Aircraft> byId)
        {
            var seen = new List<SupplyFlight>();
            foreach (var unit in flying)
            {
                Aircraft aircraft;
                if (unit.SpawnedFor == null || !AirChooser.Carries(unit.Can) || !byId.TryGetValue(unit.Id, out aircraft))
                    continue;
                var pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
                seen.Add(new SupplyFlight
                {
                    Id = unit.Id, Name = aircraft.definition.unitName, Disabled = aircraft.disabled,
                    Delivered = pilot != null && pilot.flightInfo.LastCargoDelivery != 0f,
                    Cargo = aircraft.weaponStations
                        .Where(s => s.WeaponInfo != null && s.WeaponInfo.cargo).Sum(s => s.Ammo)
                });
            }
            foreach (var end in supplies.Observe(seen))
            {
                Plugin.Log.LogInfo("[supply] " + hq.faction.factionName + " " + end.Name + " " + end.Id
                    + (end.Delivered ? " delivered" : " ended without delivering"));
            }
        }

        /// <summary>Out of something or low on fuel, which sends the game's AI home, or already going.</summary>
        private static bool Spent(Aircraft aircraft)
        {
            return aircraft.disabled
                || GoingHome(aircraft)
                || aircraft.GetFuelLevel() < aircraft.definition.aircraftParameters.lowFuelThreshold
                || aircraft.weaponStations.Any(s => s.WeaponInfo != null && !s.WeaponInfo.sling
                    && !s.WeaponInfo.jato && s.Ammo <= 0);
        }

        private static bool GoingHome(Aircraft aircraft)
        {
            var pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            if (pilot == null)
                return false;
            var state = pilot.currentState;
            var flight = pilot.flightInfo;
            return AirRules.GoingHome(
                state is AIPilotLandingState || state is AIPilotShortLandingState || state is AIHeloLandingState
                    || state is PilotParkedState,
                state is AIPilotTaxiState, flight.HasTakenOff, flight.LastCargoDelivery != 0f,
                state is AIHeloTransportState);
        }

        /// <summary>The game's own list, which its limit counts.</summary>
        private static List<Aircraft> Active(FactionHQ hq)
        {
            return (List<Aircraft>)ActiveField.GetValue(hq);
        }

        private static int Limit(FactionHQ hq)
        {
            var enemies = FactionRegistry.GetAllHQs().Where(o => o != hq).Sum(o => o.GetPlayers(false).Count);
            return AirRules.Limit(
                hq.AIAircraftLimit, enemies, hq.addAIPerEnemyPlayer,
                hq.factionPlayers.Count, hq.reduceAIPerFriendlyPlayer);
        }

        private static int Available(FactionHQ hq, AircraftDefinition definition)
        {
            FactionHQ.RuntimeSupply supply;
            return hq.AircraftSupply.TryGetValue(definition, out supply)
                ? AirRules.Available(
                    supply.Count, hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer)
                : 0;
        }

        private static IEnumerable<Airbase> Bases(FactionHQ hq)
        {
            return hq.GetAirbases().Where(b => b != null && b.CurrentHQ == hq && !b.disabled);
        }

        private static float Distance(Airbase airbase, MapPoint at)
        {
            var position = airbase.center.GlobalPosition();
            var x = position.x - at.X;
            var z = position.z - at.Z;
            return x * x + z * z;
        }

        private static bool Stocked(Loadout loadout, Airbase airbase)
        {
            return loadout.mounts.All(m => WeaponChecker.MountAllowedAirbase(m.WeaponMount, airbase));
        }

        private static string KeyOf(Hangar hangar)
        {
            return hangar.GetInstanceID().ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private Dictionary<string, Entry> Catalogue(FactionHQ hq)
        {
            if (catalogue != null)
                return catalogue;
            var read = new Dictionary<string, Entry>();
            foreach (var definition in Encyclopedia.i.aircraft.ToList())
            {
                try
                {
                    var entry = ReadType(hq, definition);
                    if (entry == null || entry.Loadouts.Count == 0)
                        continue;
                    read[definition.jsonKey] = entry;
                    Plugin.Log.LogInfo(Tag + hq.faction.factionName + " may use " + definition.unitName + ": "
                        + string.Join("; ", entry.Loadouts.Values.Select(l => l.Id + " [" + l.Can + "]").ToArray()));
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning(Tag + "an aircraft type was left out: " + e);
                }
            }
            return catalogue = read;
        }

        private static Entry ReadType(FactionHQ hq, AircraftDefinition definition)
        {
            if (definition == null || definition.aircraftParameters == null || definition.unitPrefab == null
                || hq.restrictedAircraft.Contains(definition.jsonKey))
                return null;
            var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
            if (aircraft == null || aircraft.weaponManager == null)
                return null;
            var entry = new Entry { Definition = definition, Weapons = aircraft.weaponManager };
            var standard = definition.aircraftParameters.StandardLoadouts;
            if (standard != null && standard.Length > 0)
            {
                for (var i = 0; i < standard.Length; i++)
                {
                    var one = standard[i];
                    if (one != null && one.loadout != null)
                        Add(hq, entry, i + " " + one.Name, one.loadout, one.FuelRatio, one.disabled);
                }
                return entry;
            }

            // The game has none for this type, so they are put together from what its hardpoints may carry.
            var mounts = new Dictionary<string, WeaponMount>();
            var sets = new List<HardpointFacts>();
            foreach (var set in entry.Weapons.hardpointSets)
            {
                var facts = new HardpointFacts { Precludes = set.precludingHardpointSets.Select(p => (int)p).ToList() };
                foreach (var option in set.weaponOptions)
                {
                    if (option == null || option.info == null || option.Cargo || option.info.nuclear
                        || !WeaponChecker.MountAllowedHQ(option, hq))
                        continue;
                    mounts[option.name] = option;
                    facts.Options.Add(FactsOf(option, null));
                }
                sets.Add(facts);
            }
            foreach (var built in AirRules.Build(sets))
            {
                var loadout = new Loadout(built.Mounts
                    .Select(id => id == null ? Loadout.Mount.Empty : new Loadout.Mount(mounts[id])).ToList());
                Add(hq, entry, built.Id, loadout, definition.aircraftParameters.DefaultFuelLevel, false);
            }
            return entry;
        }

        private static void Add(
            FactionHQ hq, Entry entry, string id, Loadout loadout, float fuel, bool disabled)
        {
            if (!loadout.AllowedByHQ(entry.Weapons, hq))
                return;
            var mounts = MountsOf(loadout);
            var can = AirRules.Capability(mounts);
            if (!AirRules.Usable(mounts) || (can & AirCapability.Nuclear) != 0 || !AirRules.Accepts(disabled, can))
                return;
            entry.Loadouts[id] = new Armament { Id = id, Can = can, Loadout = loadout, Fuel = fuel };
        }

        private static AirCapability Capability(Loadout loadout)
        {
            return AirRules.Capability(MountsOf(loadout));
        }

        private static List<MountFacts> MountsOf(Loadout loadout)
        {
            return loadout.mounts
                .Where(m => m.WeaponMount != null && m.WeaponMount.info != null)
                .Select(m => FactsOf(m.WeaponMount, m.CargoLoad)).ToList();
        }

        private static MountFacts FactsOf(WeaponMount mount, CargoLoad cargo)
        {
            var info = mount.info;
            var facts = new MountFacts
            {
                Id = mount.name,
                AntiSurface = info.effectiveness.antiSurface,
                AntiAir = info.effectiveness.antiAir,
                AntiRadar = info.effectiveness.antiRadar,
                Armour = info.armorTierEffectiveness,
                Rounds = mount.ammo,
                Gun = info.gun,
                Energy = info.energy,
                Nuclear = info.nuclear,
                Jammer = info.jammer,
                Troops = info.troops,
                Cargo = info.cargo,
                Vehicles = info.cargo && cargo != null && TakesGround(cargo),
                MountedUnit = info.mountedUnit
            };
            if (info.cargo && cargo != null)
                ReadCargo(cargo, facts);
            return facts;
        }

        /// <summary>
        /// Whether it delivers supplies or repairs, told by the last unit in it, as the game tells it.
        /// </summary>
        private static void ReadCargo(CargoLoad cargo, MountFacts facts)
        {
            try
            {
                UnitDefinition unit;
                if (!cargo.TryGetLastCarriedUnit(out unit) || unit.unitPrefab == null)
                    return;
                Repairer repairer;
                Rearmer rearmer;
                if (unit.unitPrefab.TryGetComponent(out repairer))
                    facts.Repair = true;
                else if (unit.unitPrefab.TryGetComponent(out rearmer))
                {
                    facts.NavalSupply = rearmer.Naval;
                    facts.Supply = !rearmer.Naval;
                }
            }
            catch (Exception e)
            {
                LogSupply("a cargo cannot be read, its loadout is left to the game: " + e.Message);
            }
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }

        /// <summary>Carries vehicles, all of which can capture and none of which rearms or repairs.</summary>
        private static bool TakesGround(CargoLoad cargo)
        {
            return cargo.CarriedUnits.Count > 0 && cargo.CarriedUnits.All(key =>
            {
                UnitDefinition unit;
                Rearmer rearmer;
                Repairer repairer;
                return Encyclopedia.Lookup.TryGetValue(key, out unit) && unit.captureStrength > 0f
                    && unit.unitPrefab != null && !unit.unitPrefab.TryGetComponent(out rearmer)
                    && !unit.unitPrefab.TryGetComponent(out repairer);
            });
        }
    }
}
