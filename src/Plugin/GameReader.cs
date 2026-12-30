using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Builds a WorldSnapshot from state that a multiplayer client also has.
    /// Nothing here may rely on fields that only the host fills.
    /// </summary>
    internal static class GameReader
    {
        // Destroyed buildings can leave airbase.buildings, so totals are remembered for the mission.
        private static readonly HighWaterMarks BuildingTotals = new HighWaterMarks();
        private static readonly HighWaterMarks HangarTotals = new HighWaterMarks();
        // Completed positions drop out of an objective, so how many it had is remembered too.
        private static readonly HighWaterMarks ObjectivePositions = new HighWaterMarks();

        public static bool IsHost
        {
            get
            {
                // The i getter logs an error when the manager is not loaded yet.
                if (!NetworkManagerNuclearOption.IsLoaded)
                    return false;
                var manager = NetworkManagerNuclearOption.i;
                return manager != null && manager.Server != null && manager.Server.Active;
            }
        }

        public static bool TryRead(out WorldSnapshot snapshot)
        {
            snapshot = null;
            FactionHQ localHq;
            if (!GameManager.GetLocalHQ(out localHq))
                return false;
            // MissionManager.i is needed for the factory timers.
            if (!MissionManager.IsRunning || MissionManager.CurrentMission == null
                || NetworkSceneSingleton<MissionManager>.i == null)
                return false;

            // Set by the host at each mission start and synced to clients.
            var startTime = NetworkSceneSingleton<MissionManager>.i.multiplayerStartTime;
            BuildingTotals.BeginMission(MissionManager.CurrentMission, startTime);
            HangarTotals.BeginMission(MissionManager.CurrentMission, startTime);
            ObjectivePositions.BeginMission(MissionManager.CurrentMission, startTime);

            snapshot = new WorldSnapshot();
            var baseBuildings = new HashSet<Building>();
            foreach (var entry in FactionRegistry.airbaseLookup)
            {
                var airbase = entry.Value;
                if (airbase == null || airbase.center == null || airbase.SavedAirbase == null)
                    continue;
                // A sunk carrier stays in the lookup as a neutral airbase.
                Unit carrier;
                if (airbase.TryGetAttachedUnit(out carrier) && (carrier == null || carrier.disabled))
                    continue;
                // A disabled base is not shown, and its factories are read as standalone ones. Its totals
                // are still remembered, in case it is enabled after buildings have been deleted.
                if (airbase.disabled)
                {
                    int buildings, hangars;
                    ObserveTotals(entry.Key, airbase, out buildings, out hangars);
                    continue;
                }
                snapshot.Bases.Add(ReadBase(entry.Key, airbase, localHq, baseBuildings));
            }
            ReadLooseFactories(snapshot, localHq, baseBuildings);
            ReadRearm(snapshot, localHq);
            ReadObjectives(snapshot, localHq);
            return true;
        }

        /// <summary>
        /// The airbase at a position, or null. Disabled and sunk bases and foreign carriers (they move,
        /// so naming one would tell where it is) are not named.
        /// </summary>
        public static string AirbaseNameAt(GlobalPosition position)
        {
            FactionHQ localHq;
            if (!GameManager.GetLocalHQ(out localHq))
                return null;
            var bases = new List<BaseSnapshot>();
            foreach (var entry in FactionRegistry.airbaseLookup)
            {
                var airbase = entry.Value;
                if (airbase == null || airbase.center == null || airbase.SavedAirbase == null || airbase.disabled)
                    continue;
                Unit carrier;
                if (airbase.TryGetAttachedUnit(out carrier)
                    && (carrier == null || carrier.disabled || !localHq.ContainsAirbase(airbase)))
                    continue;
                bases.Add(new BaseSnapshot
                {
                    Name = NameOf(entry.Key, airbase),
                    Position = ToPoint(airbase.center.GlobalPosition()),
                    Radius = airbase.GetRadius()
                });
            }
            var found = OverlayBuilder.AirbaseAt(bases, ToPoint(position));
            return found == null ? null : found.Name;
        }

        internal static string NameOf(string key, Airbase airbase)
        {
            var name = airbase.SavedAirbase.DisplayName;
            if (!string.IsNullOrEmpty(name))
                return name;
            Unit carrier;
            return airbase.TryGetAttachedUnit(out carrier) && carrier != null ? carrier.unitName : key;
        }

        /// <summary>The same positions as the game's OBJ tab lists, so nothing hidden is revealed.</summary>
        private static void ReadObjectives(WorldSnapshot snapshot, FactionHQ localHq)
        {
            if (MissionManager.Runner == null)
                return;
            var results = new List<MissionPosition.PositionResult>();
            // The origin only serves the distances in the results, which are not used.
            MissionPosition.GetAllPositionsResults(
                localHq, Datum.originPosition.ToGlobalPosition(), includeHidden: false, results: results);

            var positions = new Dictionary<Objective, int>();
            foreach (var result in results)
            {
                int count;
                positions.TryGetValue(result.Objective, out count);
                positions[result.Objective] = count + 1;
            }
            foreach (var result in results)
            {
                var saved = result.Objective.SavedObjective;
                if (saved.Hidden)
                    continue;
                snapshot.Objectives.Add(new ObjectiveSnapshot
                {
                    Id = saved.UniqueName,
                    Name = string.IsNullOrEmpty(saved.DisplayName) ? saved.ObjectiveTypeEnum.ToString() : saved.DisplayName,
                    Percent = result.Objective.CompletePercent,
                    SinglePosition = ObjectivePositions.NeverMoreThanOne(saved.UniqueName, positions[result.Objective]),
                    Position = ToPoint(result.Position)
                });
            }
        }

        private static BaseSnapshot ReadBase(
            string key, Airbase airbase, FactionHQ localHq, HashSet<Building> baseBuildings)
        {
            Unit carrier;
            var isCarrier = airbase.TryGetAttachedUnit(out carrier);

            // Airbase.CurrentHQ can be stale on clients; the HQ's synced airbase list is not.
            FactionHQ owner = null;
            foreach (var hq in FactionRegistry.GetAllHQs())
            {
                if (hq != null && hq.ContainsAirbase(airbase))
                    owner = hq;
            }

            var result = new BaseSnapshot
            {
                Id = key,
                Name = NameOf(key, airbase),
                Position = ToPoint(airbase.center.GlobalPosition()),
                Radius = airbase.GetRadius(),
                Side = SideOf(owner, localHq),
                ControlBalance = airbase.capture != null ? airbase.capture.controlBalance : 1f,
                // Capture.capturable is set on the host only, from this same value.
                Capturable = airbase.SavedAirbase.Capturable,
                Carrier = isCarrier
            };

            if (isCarrier && result.Side != Side.Friendly && carrier != null)
            {
                var known = localHq.GetKnownPosition(carrier);
                if (known.HasValue)
                    result.LastKnownPosition = ToPoint(known.Value);
            }

            var standing = 0;
            foreach (var building in airbase.buildings)
            {
                if (building == null)
                    continue;
                baseBuildings.Add(building);
                if (!building.disabled)
                    standing++;
                else if (building.IsRepairable())
                    result.BuildingsRepairable++;
                var factory = ReadFactory(building);
                if (factory != null)
                {
                    factory.Known = IsTracked(building, localHq);
                    result.Factories.Add(factory);
                }
            }
            ObserveTotals(key, airbase, out result.BuildingsTotal, out result.HangarsTotal);
            result.BuildingsDestroyed = result.BuildingsTotal - standing;

            foreach (var hangar in airbase.hangars)
            {
                if (hangar != null && hangar.attachedUnit != null && !hangar.Disabled)
                    result.HangarsUsable++;
            }

            result.HasWarheadStorage = airbase.HasStorage();
            result.Warheads = airbase.GetWarheads();
            // A carrier's storage is added to its airbase by the host only.
            if (!result.HasWarheadStorage && isCarrier && carrier != null)
            {
                foreach (var store in carrier.GetComponentsInChildren<WarheadStorage>())
                {
                    if (store.attachedUnit == null)
                        continue;
                    result.HasWarheadStorage = true;
                    if (!store.Disabled)
                        result.Warheads += store.number;
                }
            }
            return result;
        }

        private static void ObserveTotals(string key, Airbase airbase, out int buildings, out int hangars)
        {
            // The counts include references to objects Unity has already destroyed.
            var present = 0;
            foreach (var building in airbase.buildings)
            {
                if ((object)building != null)
                    present++;
            }
            buildings = BuildingTotals.Observe(key, present);

            present = 0;
            foreach (var hangar in airbase.hangars)
            {
                if ((object)hangar != null)
                    present++;
            }
            hangars = HangarTotals.Observe(key, present);
        }

        private static FactoryInfo ReadFactory(Building building)
        {
            Factory factory;
            if (!building.TryGetComponent(out factory) || factory.factoryType == Factory.FactoryType.None
                || factory.attachedUnit == null)
                return null;

            return new FactoryInfo
            {
                Product = factory.GetProduction(),
                Progress01 = 1f - factory.GetNextProduction(false),
                SecondsLeft = factory.GetNextProduction(true),
                Destroyed = factory.attachedUnit.disabled,
                Repairable = building.IsRepairable()
            };
        }

        private static void ReadLooseFactories(
            WorldSnapshot snapshot, FactionHQ localHq, HashSet<Building> baseBuildings)
        {
            // Not allUnits: a destroyed building is removed from it and a repair does not put it back.
            foreach (var persistent in UnitRegistry.persistentUnitLookup.Values)
            {
                var building = persistent.unit as Building;
                if (building == null || baseBuildings.Contains(building))
                    continue;
                var info = ReadFactory(building);
                if (info == null)
                    continue;

                var side = SideOf(building.NetworkHQ, localHq);
                snapshot.LooseFactories.Add(new FactorySnapshot
                {
                    Id = building.persistentID.ToString(),
                    Position = ToPoint(building.GlobalPosition()),
                    Side = side,
                    Known = side == Side.Friendly || IsTracked(building, localHq),
                    Info = info
                });
            }
        }

        private static bool IsTracked(Building building, FactionHQ localHq)
        {
            return localHq.GetTrackingData(building.persistentID) != null;
        }

        private static void ReadRearm(WorldSnapshot snapshot, FactionHQ localHq)
        {
            var controller = localHq.RearmMissionController;
            if (controller == null)
                return;

            var served = new HashSet<Unit>();
            foreach (var mission in controller.RearmersWithMissions)
            {
                if (mission.RequesterUnit != null)
                    served.Add(mission.RequesterUnit);
            }

            var seen = new HashSet<Unit>();
            foreach (var unit in controller.UnitsNeedingRearm)
            {
                // Aircraft ask too, but nothing can be ferried to them.
                if (unit == null || unit is Aircraft || unit.disabled || !seen.Add(unit))
                    continue;
                snapshot.Rearm.Add(new RearmSnapshot
                {
                    UnitId = unit.persistentID.ToString(),
                    Position = ToPoint(unit.GlobalPosition()),
                    Served = served.Contains(unit)
                });
            }
        }

        private static Side SideOf(FactionHQ owner, FactionHQ localHq)
        {
            if (owner == null)
                return Side.Neutral;
            return owner == localHq ? Side.Friendly : Side.Enemy;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }
    }
}
