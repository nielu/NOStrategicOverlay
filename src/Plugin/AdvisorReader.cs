using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// What the advisor needs about one side's own things, on the host: which vehicles are spoken for and
    /// what waits for ammo or repair. Only reads.
    /// </summary>
    internal static class AdvisorReader
    {
        private static readonly FieldInfo WaypointsField = AccessTools.Field(typeof(GroundVehicle), "savedWaypoints");
        /// <summary>
        /// Set by a player's order and by a mission waypoint, and cleared once there (unless the type holds
        /// where it was sent) or when a hold is released; until then the game does not re-target the vehicle.
        /// </summary>
        private static readonly FieldInfo CommandedField =
            AccessTools.Field(typeof(GroundVehicle), "commandedDestination");
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private static readonly FieldInfo NavigateField =
            AccessTools.Field(typeof(GroundVehicle), "navigateToObjectives");

        /// <summary>Whether a player's or the mission's claim on a vehicle can be told at all.</summary>
        public static bool CanTell
        {
            get { return WaypointsField != null && CommandedField != null; }
        }

        /// <summary>
        /// Whether a vehicle may be ordered. Beyond Busy: not one a player has deployed or slung, not one carried
        /// or dropping, not one of a formation, and not one whose objective-seeking was off before the mod
        /// touched it.
        /// </summary>
        public static bool Free(GroundVehicle vehicle, bool held)
        {
            try
            {
                return !IsBusy(vehicle) && !Fixed(vehicle, held);
            }
            catch (Exception e)
            {
                LogOnce("A vehicle counts as busy, it cannot be read: " + e.Message);
                return false;
            }
        }

        private static bool Fixed(GroundVehicle vehicle, bool held)
        {
            return vehicle.Networkowner != null || !vehicle.enabled || vehicle.IsSlung() || vehicle.unitGroupId != PersistentID.None
                || (!held && NavigateField != null && !(bool)NavigateField.GetValue(vehicle));
        }

        /// <summary>
        /// Own ground vehicles that are holding, have mission waypoints to come, are under a player's or the
        /// mission's order or the experiment's, or drive themselves to rearm, repair or collect wrecks. With
        /// orders given, also those they cannot be given to, so that the plan does not count on them.
        /// </summary>
        public static HashSet<string> Busy(FactionHQ hq, GroundOrderRunner orders)
        {
            if (WaypointsField == null)
                LogOnce("GroundVehicle.savedWaypoints not found: vehicles with mission waypoints count as free");
            if (CommandedField == null)
                LogOnce("GroundVehicle.commandedDestination not found: vehicles a player ever ordered count as busy");
            var busy = new HashSet<string>();
            foreach (var unit in UnitRegistry.allUnits)
            {
                var vehicle = unit as GroundVehicle;
                if (vehicle == null || vehicle.disabled || vehicle.definition == null || vehicle.NetworkHQ != hq)
                    continue;
                try
                {
                    var id = IntelReader.IdOf(vehicle);
                    if (IsBusy(vehicle)
                        || (orders != null && (orders.Blocked(id) || Fixed(vehicle, orders.Holds(vehicle)))))
                        busy.Add(id);
                }
                catch (Exception e)
                {
                    // Left alone when it cannot be told.
                    busy.Add(IntelReader.IdOf(vehicle));
                    LogOnce("A vehicle counts as busy, it cannot be read: " + e.Message);
                }
            }
            return busy;
        }

        private static bool IsBusy(GroundVehicle vehicle)
        {
            if (vehicle.GetHoldPosition() || OrderExperiment.Holds(vehicle))
                return true;
            // A strategic launcher is in reach of anything from where it stands, and fires only standing.
            if (Plugin.Launchers.Value && LauncherPatch.Installed && LauncherRunner.Strategic(vehicle))
                return true;
            var waypoints = WaypointsField == null ? null : WaypointsField.GetValue(vehicle) as ICollection;
            if (waypoints != null && waypoints.Count > 0)
                return true;
            if (CommandedField != null
                ? (bool)CommandedField.GetValue(vehicle)
                : vehicle.UnitCommand != null && vehicle.UnitCommand.GetCommandCached().FromPlayer)
                return true;
            return (bool)DrivesItself.GetValue(vehicle, Looked);
        }

        /// <summary>
        /// Kept per vehicle: searching its parts is not for every second, and it does not change.
        /// </summary>
        private static readonly ConditionalWeakTable<GroundVehicle, object> DrivesItself =
            new ConditionalWeakTable<GroundVehicle, object>();
        private static readonly ConditionalWeakTable<GroundVehicle, object>.CreateValueCallback Looked =
            vehicle => vehicle.GetComponentInChildren<RearmVehicleAI>(true) != null
                || vehicle.GetComponentInChildren<Repairer>(true) != null
                || vehicle.GetComponentInChildren<WreckCollector>(true) != null;

        /// <summary>Type names by id of what the side has or tracks, to put a name to a target.</summary>
        public static void Names(FactionHQ hq, Dictionary<string, string> names)
        {
            foreach (var info in hq.trackingDatabase.Values)
            {
                Unit unit;
                if (info.TryGetUnit(out unit) && unit != null && unit.definition != null)
                    names[IntelReader.IdOf(unit)] = unit.definition.unitName;
            }
            foreach (var unit in UnitRegistry.allUnits)
            {
                if (unit != null && unit.definition != null && unit.NetworkHQ == hq)
                    names[IntelReader.IdOf(unit)] = unit.definition.unitName;
            }
        }

        public static List<SupportNeed> Needs(FactionHQ hq, List<MissionSite> sites, float radius)
        {
            return SupportNeeds.From(Waiting(hq), Damaged(hq), sites, hq.faction.factionName, radius);
        }

        /// <summary>
        /// Where a ground unit or building waits for ammunition with no truck assigned to it, while every truck
        /// of the side is busy or out of action; else null. The controller's missions say who serves whom: a
        /// truck on its way still calls itself available.
        /// </summary>
        public static MapPoint? TruckNeed(FactionHQ hq)
        {
            var controller = hq.RearmMissionController;
            if (controller == null)
                return null;
            var served = new HashSet<Unit>();
            var busy = new HashSet<Rearmer>();
            foreach (var mission in controller.Missions)
            {
                if (mission.Rearmer == null)
                    continue;
                served.Add(mission.Requester);
                busy.Add(mission.Rearmer);
            }
            Unit waiting = null;
            foreach (var unit in controller.UnitsNeedingRearm)
            {
                if (unit != null && !unit.disabled && !(unit is Aircraft) && !(unit is Ship) && !served.Contains(unit))
                {
                    waiting = unit;
                    break;
                }
            }
            if (waiting == null)
                return null;
            foreach (var unit in UnitRegistry.allUnits)
            {
                Rearmer truck;
                if (unit is GroundVehicle && !unit.disabled && unit.NetworkHQ == hq && unit.TryGetComponent(out truck)
                    && !truck.Naval && truck.AvailableForMission && truck.Capacity > 0f && !busy.Contains(truck))
                    return null;
            }
            return ToPoint(waiting.GlobalPosition());
        }

        private static List<RearmWait> Waiting(FactionHQ hq)
        {
            var found = new List<RearmWait>();
            var controller = hq.RearmMissionController;
            if (controller == null)
                return found;
            var served = new HashSet<Unit>();
            foreach (var mission in controller.RearmersWithMissions)
            {
                if (mission.RequesterUnit != null)
                    served.Add(mission.RequesterUnit);
            }
            var seen = new HashSet<Unit>();
            foreach (var unit in controller.UnitsNeedingRearm)
            {
                // As the overlay: nothing can be ferried to aircraft.
                if (unit == null || unit is Aircraft || unit.disabled || !seen.Add(unit))
                    continue;
                found.Add(new RearmWait
                {
                    Id = IntelReader.IdOf(unit), Position = ToPoint(unit.GlobalPosition()), Served = served.Contains(unit)
                });
            }
            return found;
        }

        /// <summary>Airbases by their buildings, factories outside them one by one.</summary>
        private static List<DamagedSite> Damaged(FactionHQ hq)
        {
            var found = new List<DamagedSite>();
            var inBases = new HashSet<Building>();
            foreach (var entry in FactionRegistry.airbaseLookup)
            {
                var airbase = entry.Value;
                if (airbase == null || airbase.center == null || airbase.disabled)
                    continue;
                var ids = new List<string>();
                foreach (var building in airbase.buildings)
                {
                    if (building == null)
                        continue;
                    inBases.Add(building);
                    if (building.disabled && building.IsRepairable())
                        ids.Add(IntelReader.IdOf(building));
                }
                if (ids.Count > 0 && airbase.CurrentHQ == hq)
                {
                    found.Add(new DamagedSite
                    {
                        Id = entry.Key, Position = ToPoint(airbase.center.GlobalPosition()), Count = ids.Count,
                        Ids = ids
                    });
                }
            }
            foreach (var persistent in UnitRegistry.persistentUnitLookup.Values)
            {
                var building = persistent.unit as Building;
                Factory factory;
                if (building == null || !building.disabled || building.NetworkHQ != hq || inBases.Contains(building)
                    || !building.TryGetComponent(out factory) || factory.factoryType == Factory.FactoryType.None
                    || !building.IsRepairable())
                    continue;
                found.Add(new DamagedSite
                {
                    Id = IntelReader.IdOf(building), Position = ToPoint(building.GlobalPosition()), Count = 1,
                    Ids = new List<string> { IntelReader.IdOf(building) }
                });
            }
            return found;
        }

        private static void LogOnce(string message)
        {
            if (Logged.Add(message))
                Plugin.Log.LogWarning("[advisor] " + message);
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }
    }
}
