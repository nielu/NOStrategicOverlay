using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Can the commander release vehicles where it wants them and buy convoys? For the local side, and the
    /// sides' funds and stock once a minute.
    /// </summary>
    internal static partial class OrderExperiment
    {
        private const float SidesSeconds = 60f;
        private const float WatchSeconds = 60f;
        /// <summary>
        /// From the depot's own place, its rail alone carries a vehicle about 48 m: farther, it has driven.
        /// </summary>
        private const float DroveOff = 65f;
        private static readonly float[] ReportAt = { 10f, 30f, WatchSeconds };

        private class Watch
        {
            public VehicleDefinition Definition;
            public FactionHQ Hq;
            public GlobalPosition From;
            /// <summary>The vehicles of this type before the release.</summary>
            public HashSet<Unit> Before;
            public GroundVehicle Vehicle;
            public float Since;
            public int Reported;
        }

        private static readonly List<Watch> Watches = new List<Watch>();
        private static readonly HashSet<FactionHQ> BlockedSides = new HashSet<FactionHQ>();

        private static ConfigEntry<KeyCode> supplyKey;
        private static bool supplyKeyFree;
        private static bool canHoldBack;
        private static bool holdingBack;
        private static int blockedReleases;
        private static string lastReleased;
        private static int nextConvoy;
        private static float lastSides = float.NegativeInfinity;
        private static float nextWatch;

        /// <summary>The harness is holding all releases back.</summary>
        internal static bool HoldingReleases
        {
            get { return holdingBack; }
        }

        private static void BindSupply()
        {
            var value = supplyKey.Value;
            supplyKeyFree = value != key.Value && !ExperimentRules.Clashes(
                (int)value, (int)Plugin.ToggleKey.Value, (int)Plugin.DumpKey.Value);
            if (!supplyKeyFree)
                Plugin.Log.LogWarning(Tag + "supply off: SupplyKey " + value + " is already used");
            try
            {
                Patch(new Harmony(Plugin.Guid + ".experiment.supply"),
                    AccessTools.Method(typeof(FactionHQ), "DeployVehicles"), nameof(DeployVehiclesPrefix), null);
                canHoldBack = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + "holding releases back is off: " + e);
            }
            if (supplyKeyFree)
                Plugin.Log.LogInfo(Tag + "supply on: key=" + value);
        }

        private static bool SupplyState()
        {
            return holdingBack || Watches.Count > 0 || lastReleased != null || nextConvoy > 0;
        }

        private static void ResetSupply()
        {
            if (holdingBack)
                Info("mission changed: the game releases vehicles again");
            holdingBack = false;
            Watches.Clear();
            BlockedSides.Clear();
            blockedReleases = 0;
            lastReleased = null;
            nextConvoy = 0;
        }

        private static bool Watched(Unit unit)
        {
            foreach (var watch in Watches)
            {
                if (watch.Vehicle == unit)
                    return true;
            }
            return false;
        }

        private static bool DeployVehiclesPrefix(FactionHQ __instance)
        {
            if (!holdingBack)
                return true;
            try
            {
                blockedReleases++;
                if (BlockedSides.Add(__instance))
                    Info("held back " + Side(__instance) + ": the game's release of vehicles");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + e);
            }
            return false;
        }

        private static void ReadSupplyKey()
        {
            if (!supplyKeyFree || !Input.GetKeyDown(supplyKey.Value))
                return;
            var action = ExperimentRules.SupplyActionFor(Shift(), Ctrl());
            FactionHQ hq;
            if (!GameReader.IsHost)
            {
                Info("no supply " + action + ": not the host");
                return;
            }
            if (!GameManager.GetLocalHQ(out hq) || !MissionManager.IsRunning
                || NetworkSceneSingleton<MissionManager>.i == null)
            {
                Info("no supply " + action + ": no faction or no running mission");
                return;
            }
            ResetOnNewMission();
            Remember();

            var cursor = default(GlobalPosition);
            GlobalPosition found;
            var map = SceneSingleton<DynamicMap>.i;
            var onMap = false;
            if (map != null && DynamicMap.mapMaximized && map.TryGetCursorCoordinates(out found))
            {
                onMap = true;
                cursor = found;
            }
            Info("supply " + action + " t=" + Now() + (onMap ? " cursor=" + Place(cursor) : ""));
            // A part of the listing that fails does not stop the action.
            Guard("supply listing", () => LogSupply(hq, onMap, cursor));

            if (action == SupplyAction.HoldBack)
                ToggleHoldBack();
            else if (action == SupplyAction.Buy)
                Buy(hq);
            else if (onMap)
                Release(hq, cursor);
            else
                Info("no release: open the map and put the cursor on it");
        }

        private static void ToggleHoldBack()
        {
            if (!canHoldBack)
            {
                Info("cannot hold releases back: the patch failed");
                return;
            }
            holdingBack = !holdingBack;
            BlockedSides.Clear();
            Info("holding back the game's releases, all sides: " + holdingBack + " blockedSoFar=" + blockedReleases);
        }

        private static void LogSupply(FactionHQ hq, bool onMap, GlobalPosition cursor)
        {
            var stock = new List<string>();
            foreach (var entry in hq.VehicleSupply)
                stock.Add("\"" + entry.Key.unitName + "\"=" + entry.Value.Count);
            stock.Sort(StringComparer.Ordinal);
            Info("stock " + Side(hq) + " vehicles: " + string.Join(", ", stock.ToArray()));
            Info("side " + Side(hq) + " reserveVehicles=" + hq.reserveVehicles + " funds=" + Money(hq.factionFunds)
                + " holdingBack=" + holdingBack);

            var depots = 0;
            foreach (var depot in UnityEngine.Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None))
            {
                if (depot.HQ != hq)
                    continue;
                depots++;
                var at = depot.transform.GlobalPosition();
                Info("depot " + Name(depot) + " at=" + Place(at) + " disabled=" + depot.Disabled
                    + (onMap ? " fromCursor=" + Number(Off(cursor, at)) : ""));
            }
            Info("depots: " + depots);

            var groups = hq.faction.GetConvoyGroups();
            for (var i = 0; i < groups.Count; i++)
            {
                var parts = new List<string>();
                foreach (var part in groups[i].Constituents)
                    parts.Add(part.Count + "x \"" + part.Type.unitName + "\"");
                Info("convoy " + i + " \"" + groups[i].Name + "\" cost=" + Money(groups[i].GetCost())
                    + " cooldownLeft=" + Number(hq.ServerGetDelaySpawnConvoy((byte)i))
                    + ": " + string.Join(", ", parts.ToArray()));
            }
            Info("convoy groups: " + groups.Count);
        }

        private static void Release(FactionHQ hq, GlobalPosition cursor)
        {
            var inStock = new List<VehicleDefinition>();
            foreach (var entry in hq.VehicleSupply)
            {
                if (entry.Value.Count > 0)
                    inStock.Add(entry.Key);
            }
            inStock.Sort((a, b) => string.CompareOrdinal(a.jsonKey, b.jsonKey));
            var keys = new List<string>();
            foreach (var definition in inStock)
                keys.Add(definition.jsonKey);
            var index = ExperimentRules.NextInCycle(keys, lastReleased);
            if (index < 0)
            {
                Info("no release: no vehicle in stock");
                return;
            }
            VehicleDepot depot;
            if (!hq.TryGetNearestDepot(cursor.ToLocalPosition(), out depot))
            {
                Info("no release: no working depot");
                return;
            }

            var chosen = inStock[index];
            var before = hq.GetVehicleSupplyRemaining(chosen);
            var present = new HashSet<Unit>();
            foreach (var unit in UnitRegistry.allUnits)
            {
                if (unit is GroundVehicle && unit.definition == chosen)
                    present.Add(unit);
            }
            if (!depot.TrySpawnVehicle(chosen))
            {
                Info("no release of \"" + chosen.unitName + "\" at " + Name(depot)
                    + ": the depot refused, disabled or still cooling down; press again");
                return;
            }
            hq.ModifyUnitSupply(chosen, -1);
            lastReleased = chosen.jsonKey;
            var from = depot.transform.GlobalPosition();
            Info("release \"" + chosen.unitName + "\" at " + Name(depot) + " at=" + Place(from) + " stock=" + before
                + "->" + hq.GetVehicleSupplyRemaining(chosen));
            Watches.Add(new Watch
            {
                Definition = chosen, Hq = hq, From = from, Before = present, Since = Time.timeSinceLevelLoad
            });
        }

        private static void Buy(FactionHQ hq)
        {
            var groups = hq.faction.GetConvoyGroups();
            if (groups.Count == 0)
            {
                Info("no purchase: the side has no convoy groups");
                return;
            }
            var index = nextConvoy % groups.Count;
            // On even when refused, so that one dear group does not block the others.
            nextConvoy++;
            var group = groups[index];
            var cost = group.GetCost();
            var funds = hq.factionFunds;
            if (funds < cost)
            {
                Info("no purchase of " + index + " \"" + group.Name + "\": funds " + Money(funds)
                    + " are short of " + Money(cost));
                return;
            }
            var before = new List<int>();
            foreach (var part in group.Constituents)
                before.Add(hq.GetUnitSupply(part.Type));
            hq.AddConvoy(group);
            hq.AddFunds(-cost);
            var arrived = new List<string>();
            for (var i = 0; i < group.Constituents.Count; i++)
            {
                var type = group.Constituents[i].Type;
                arrived.Add("\"" + type.unitName + "\" " + before[i] + "->" + hq.GetUnitSupply(type));
            }
            Info("bought " + index + " \"" + group.Name + "\" cost=" + Money(cost) + " funds=" + Money(funds) + "->"
                + Money(hq.factionFunds) + " stock: " + string.Join(", ", arrived.ToArray()));
        }

        private static void PollReleases()
        {
            if (Watches.Count == 0 || Time.unscaledTime < nextWatch)
                return;
            nextWatch = Time.unscaledTime + PollSeconds;
            for (var i = Watches.Count - 1; i >= 0; i--)
            {
                var watch = Watches[i];
                var name = "\"" + watch.Definition.unitName + "\"";
                var age = Time.timeSinceLevelLoad - watch.Since;
                if (ReferenceEquals(watch.Vehicle, null))
                {
                    watch.Vehicle = NewVehicle(watch);
                    if (!ReferenceEquals(watch.Vehicle, null))
                        Info("appeared " + Describe(watch.Vehicle) + " after=" + Number(age));
                }
                if (age < ReportAt[watch.Reported])
                    continue;
                watch.Reported++;
                var last = watch.Reported == ReportAt.Length;
                if (ReferenceEquals(watch.Vehicle, null))
                    Info("released " + name + " after=" + Number(age) + " appeared=False");
                else if (watch.Vehicle == null || watch.Vehicle.disabled)
                {
                    Info("released " + name + " after=" + Number(age) + " appeared=True then destroyed or removed");
                    last = true;
                }
                else
                {
                    var away = Off(watch.From, watch.Vehicle.GlobalPosition());
                    Info("released " + Describe(watch.Vehicle) + " after=" + Number(age) + " fromDepot=" + Number(away)
                        + " speed=" + Number(watch.Vehicle.speed) + " droveOff=" + (away > DroveOff)
                        + " hold=" + watch.Vehicle.GetHoldPosition());
                }
                if (last)
                    Watches.RemoveAt(i);
            }
        }

        private static GroundVehicle NewVehicle(Watch watch)
        {
            GroundVehicle nearest = null;
            var best = float.MaxValue;
            foreach (var unit in UnitRegistry.allUnits)
            {
                var vehicle = unit as GroundVehicle;
                if (vehicle == null || vehicle.definition != watch.Definition || vehicle.NetworkHQ != watch.Hq
                    || watch.Before.Contains(vehicle) || Watched(vehicle))
                    continue;
                var distance = Off(watch.From, vehicle.GlobalPosition());
                if (distance >= best)
                    continue;
                best = distance;
                nearest = vehicle;
            }
            return nearest;
        }

        private static void LogSides()
        {
            if (!ExperimentRules.Due(lastSides, Time.unscaledTime, SidesSeconds) || !GameReader.IsHost
                || !MissionManager.IsRunning || NetworkSceneSingleton<MissionManager>.i == null)
                return;
            lastSides = Time.unscaledTime;
            foreach (var hq in FactionRegistry.GetAllHQs())
            {
                var vehicles = 0;
                foreach (var entry in hq.VehicleSupply)
                    vehicles += entry.Value.Count;
                var aircraft = 0;
                foreach (var entry in hq.AircraftSupply)
                    aircraft += entry.Value.Count;
                Info("funds " + Side(hq) + " t=" + Now() + " funds=" + Money(hq.factionFunds) + " vehicleStock="
                    + vehicles + " aircraftStock=" + aircraft + " reserveVehicles=" + hq.reserveVehicles
                    + " players=" + hq.GetPlayers(false).Count
                    + " escalation=" + Number(NetworkSceneSingleton<MissionManager>.i.currentEscalation)
                    + (holdingBack ? " releasesBlocked=" + blockedReleases : ""));
            }
        }

        private static string Side(FactionHQ hq)
        {
            return hq.faction != null ? hq.faction.factionName : "?";
        }

        private static string Name(VehicleDepot depot)
        {
            return "\"" + depot.name + "\" " + (depot.attachedUnit != null ? Describe(depot.attachedUnit) : "");
        }

        private static string Money(float value)
        {
            return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
