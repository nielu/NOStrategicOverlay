using System;
using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Reads what one side knows, on the host: its tracking database and its own units. Never the position
    /// or state of an enemy unit as it is now. LastSeen is in Time.timeSinceLevelLoad, so "now" must be too.
    /// </summary>
    internal static class IntelReader
    {
        /// <summary>Longer ago than this an aircraft is somewhere else.</summary>
        private const float AircraftSeconds = 60f;
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly HashSet<string> SupplyTypes = new HashSet<string>();

        public static bool TryRead(FactionHQ hq, out SideReading reading)
        {
            reading = null;
            if (!GameReader.IsHost || !MissionManager.IsRunning || hq == null)
                return false;

            reading = new SideReading();
            ReadContacts(reading, hq);
            ReadOwnUnits(reading, hq);
            return true;
        }

        private static void ReadContacts(SideReading reading, FactionHQ hq)
        {
            foreach (var info in hq.trackingDatabase.Values)
            {
                try
                {
                    // Destroyed units are taken out of the database; this covers one on its way out.
                    Unit unit;
                    if (!info.TryGetUnit(out unit) || unit == null || unit.disabled || unit.definition == null)
                        continue;
                    UnitClass kind;
                    if (unit.NetworkHQ == null || unit.NetworkHQ == hq || !TryClass(unit, out kind))
                        continue;
                    if (kind == UnitClass.Aircraft)
                    {
                        if (Time.timeSinceLevelLoad - info.lastSpottedTime <= AircraftSeconds)
                            reading.Aircraft.Add(ToPoint(info.lastKnownPosition));
                        continue;
                    }
                    reading.Contacts.Add(new Contact
                    {
                        Id = IdOf(unit),
                        Class = kind,
                        // The type's strength: the live one may have changed since it was seen.
                        Strength = StrengthOf(unit, unit.definition.captureStrength),
                        Position = ToPoint(info.lastKnownPosition),
                        // The weapons are the type's too.
                        GroundRange = GroundRangeOf(unit),
                        AirRange = unit.GetMaxRangeAntiAir(),
                        Radar = unit.radar is Radar,
                        Supply = IsSupplyNode(unit),
                        LastSeen = info.lastSpottedTime
                    });
                }
                catch (Exception e)
                {
                    LogOnce(e);
                }
            }
        }

        private static void ReadOwnUnits(SideReading reading, FactionHQ hq)
        {
            foreach (var unit in UnitRegistry.allUnits)
            {
                try
                {
                    UnitClass kind;
                    if (unit == null || unit.disabled || unit.definition == null || unit.NetworkHQ != hq
                        || !TryClass(unit, out kind))
                        continue;
                    reading.Units.Add(new OwnUnit
                    {
                        Id = IdOf(unit),
                        Class = kind,
                        Strength = StrengthOf(unit, unit.CaptureStrength),
                        Position = ToPoint(unit.GlobalPosition()),
                        Supply = IsSupplyNode(unit),
                        // The game gives km/h.
                        TopSpeed = unit is GroundVehicle ? unit.GetTopSpeed() / 3.6f : 0f
                    });
                }
                catch (Exception e)
                {
                    LogOnce(e);
                }
            }
        }

        /// <summary>
        /// A vehicle depot, an ammunition dump or bunker, or a supply truck. Factories are sites of their own.
        /// False if it cannot be told, so that it counts as before.
        /// </summary>
        private static bool IsSupplyNode(Unit unit)
        {
            try
            {
                bool found;
                if (unit is Building)
                {
                    var definition = unit.definition as BuildingDefinition;
                    var type = definition == null ? (BuildingType?)null : definition.buildingType;
                    VehicleDepot depot;
                    Rearmer rearmer;
                    found = type != BuildingType.HGR && (type == BuildingType.DEP || type == BuildingType.AMMO
                        || unit.TryGetComponent(out depot) || unit.TryGetComponent(out rearmer));
                }
                else
                {
                    Rearmer rearmer;
                    found = unit is GroundVehicle && (unit.TryGetComponent(out rearmer)
                        || unit.GetComponentInChildren<RearmVehicleAI>(true) != null);
                }
                if (found && SupplyTypes.Add(unit.definition.unitName))
                    Plugin.Log.LogInfo("[supply] " + unit.definition.unitName + " counts as a supply node");
                return found;
            }
            catch (Exception e)
            {
                if (Logged.Add("supply: " + e.Message))
                    Plugin.Log.LogWarning("[supply] a unit cannot be told from the others: " + e);
                return false;
            }
        }

        /// <summary>False for what a ground war does not count: missiles, pilots, containers, scenery.</summary>
        private static bool TryClass(Unit unit, out UnitClass kind)
        {
            kind = UnitClass.Vehicle;
            if (unit is GroundVehicle)
            {
                // Artillery and missile launchers.
                var vehicle = unit.definition as VehicleDefinition;
                if (vehicle != null && vehicle.vehicleType == VehicleType.ART)
                    kind = UnitClass.Artillery;
                return true;
            }
            if (unit is Ship)
                kind = UnitClass.Ship;
            else if (unit is Building)
                kind = UnitClass.Building;
            else if (unit is Aircraft)
                kind = UnitClass.Aircraft;
            else
                return false;
            return true;
        }

        /// <summary>The same as MissionReader's sites and targets.</summary>
        internal static string IdOf(Unit unit)
        {
            return string.IsNullOrEmpty(unit.UniqueName) ? unit.persistentID.ToString() : unit.UniqueName;
        }

        /// <summary>The weapon range is the type's, so asking the unit tells nothing about its present state.</summary>
        private static Strength StrengthOf(Unit unit, float capture)
        {
            var role = unit.definition.roleIdentity;
            return Strength.Of(role.antiSurface, role.antiAir, unit.GetMaxRangeAntiAir(), Mathf.Max(0f, capture));
        }

        private static float GroundRangeOf(Unit unit)
        {
            var range = 0f;
            foreach (var station in unit.weaponStations)
            {
                if (station.WeaponInfo.effectiveness.antiSurface > 0f)
                    range = Mathf.Max(range, station.WeaponInfo.targetRequirements.maxRange);
            }
            return range;
        }

        private static void LogOnce(Exception e)
        {
            if (Logged.Add(e.Message))
                Plugin.Log.LogWarning("A unit was left out of the advisor's picture: " + e);
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }
    }
}
