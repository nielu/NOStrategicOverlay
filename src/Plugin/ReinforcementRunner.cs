using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Carries out what one side's commander decides about its vehicle stock: releases from the depots and
    /// convoys bought with the side's funds. What it decides is in Core.Reinforcements.
    /// </summary>
    internal class ReinforcementRunner
    {
        private const string Tag = "[reinf] ";

        private readonly string side;
        /// <summary>What it has bought and not yet released.</summary>
        private readonly Dictionary<VehicleDefinition, int> bought = new Dictionary<VehicleDefinition, int>();
        /// <summary>The types last seen in stock, by the key Core knows them by.</summary>
        private readonly Dictionary<string, VehicleDefinition> types = new Dictionary<string, VehicleDefinition>();
        private bool introduced;
        private bool holding;
        private bool noDepot;
        private string needs;

        /// <summary>When the commander last planned, in seconds of the mission.</summary>
        public float PlannedAt;

        public ReinforcementRunner(string side)
        {
            this.side = side;
        }

        public void Release(FactionHQ hq, Commander commander, Demand demand, float now)
        {
            var surplus = Surplus(hq);
            var releases = commander.Reinforcements.Release(now, surplus, demand);
            if (commander.Reinforcements.Holding != holding)
            {
                holding = commander.Reinforcements.Holding;
                if (holding)
                    Info("holds back " + surplus.Sum(s => s.Count) + " vehicles to send them together");
            }
            if (releases.Count == 0)
                return;

            var depots = Depots(hq);
            NoDepot(depots.Count == 0);
            foreach (var release in releases)
            {
                VehicleDefinition type;
                if (!types.TryGetValue(release.Type, out type))
                    continue;
                var at = release.At.HasValue
                    ? new GlobalPosition(release.At.Value.X, 0f, release.At.Value.Z).ToLocalPosition()
                    : (Vector3?)null;
                // The nearest that will: each has its own cooldown.
                foreach (var depot in at.HasValue
                    ? depots.OrderBy(d => (d.transform.position - at.Value).sqrMagnitude) : depots.AsEnumerable())
                {
                    if (!depot.TrySpawnVehicle(type))
                        continue;
                    var stock = hq.GetVehicleSupplyRemaining(type);
                    hq.ModifyUnitSupply(type, -1);
                    int owed;
                    if (bought.TryGetValue(type, out owed) && owed > 0)
                        bought[type] = owed - 1;
                    Info("releases \"" + type.unitName + "\" at " + depot.name + " (" + release.Why + "), stock "
                        + stock + "->" + hq.GetVehicleSupplyRemaining(type));
                    break;
                }
            }
        }

        /// <summary>Buys a convoy if the commander wants one.</summary>
        public void Buy(FactionHQ hq, Commander commander, Demand demand, float now)
        {
            var groups = hq.faction.GetConvoyGroups();
            if (!introduced)
            {
                introduced = true;
                Introduce(hq, commander, groups);
            }
            var needed = demand.ToString();
            if (needed != needs)
            {
                needs = needed;
                Info("needs: " + needed);
            }

            // Nothing is paid for that could not be delivered.
            var none = Depots(hq).Count == 0;
            NoDepot(none);
            if (none)
                return;

            var offers = new List<ConvoyOffer>();
            for (var i = 0; i < groups.Count; i++)
            {
                var kind = Kind(groups[i]);
                if (kind == ConvoyKind.None)
                    continue;
                offers.Add(new ConvoyOffer
                {
                    Index = i, Kind = kind, Cost = groups[i].GetCost(),
                    CooldownLeft = hq.ServerGetDelaySpawnConvoy((byte)i)
                });
            }
            var funds = hq.factionFunds;
            var offer = commander.Reinforcements.Buy(
                now, funds, hq.excessFundsThreshold, offers, Surplus(hq), demand);
            if (offer == null)
                return;

            var group = groups[offer.Index];
            hq.AddConvoy(group);
            hq.AddFunds(-offer.Cost);
            foreach (var part in group.Constituents)
            {
                var type = (VehicleDefinition)part.Type;
                int owed;
                bought.TryGetValue(type, out owed);
                bought[type] = owed + part.Count;
            }
            Info("buys \"" + group.Name + "\" (" + offer.Kind + ") for " + Number(offer.Cost) + ", funds "
                + Number(funds) + "->" + Number(hq.factionFunds) + ", needs: " + needed);
        }

        private void Introduce(FactionHQ hq, Commander commander, List<Faction.ConvoyGroup> groups)
        {
            Info("mission reserve " + hq.reserveVehicles + " of each type, funds " + Number(hq.factionFunds)
                + ", convoys never take them below "
                + Number(commander.Reinforcements.FloorShare * hq.excessFundsThreshold));
            foreach (var group in groups)
                Info("convoy \"" + group.Name + "\" is " + Kind(group) + ", costs " + Number(group.GetCost()));
        }

        private static ConvoyKind Kind(Faction.ConvoyGroup group)
        {
            int armour = 0, mechanised = 0, airDefence = 0, supply = 0;
            foreach (var part in group.Constituents)
            {
                var type = part.Type as VehicleDefinition;
                // Only what goes into vehicle stock can be delivered.
                if (type == null)
                    return ConvoyKind.None;
                if (type.vehicleType == VehicleType.MBT)
                    armour += part.Count;
                else if (type.vehicleType == VehicleType.AFV)
                    mechanised += part.Count;
                else if (type.vehicleType == VehicleType.AAA || type.vehicleType == VehicleType.IR_SAM
                    || type.vehicleType == VehicleType.R_SAM)
                    airDefence += part.Count;
                else if (IsSupply(type))
                    supply += part.Count;
            }
            return Reinforcements.Classify(armour, mechanised, airDefence, supply);
        }

        private List<StockVehicle> Surplus(FactionHQ hq)
        {
            var found = new List<StockVehicle>();
            types.Clear();
            foreach (var entry in hq.VehicleSupply)
            {
                var type = entry.Key;
                var count = entry.Value.Count;
                int owed;
                if (bought.TryGetValue(type, out owed) && owed > count)
                    bought[type] = owed = Math.Max(0, count);
                var surplus = Reinforcements.Surplus(count, hq.reserveVehicles, owed);
                if (surplus <= 0 || type.unitPrefab == null)
                    continue;
                types[type.jsonKey] = type;
                var unit = type.unitPrefab.GetComponent<Unit>();
                var role = type.roleIdentity;
                var kind = type.vehicleType;
                found.Add(new StockVehicle
                {
                    Type = type.jsonKey, Count = surplus,
                    Strength = Strength.Of(
                        role.antiSurface, role.antiAir, unit == null ? 0f : unit.GetMaxRangeAntiAir(),
                        Mathf.Max(0f, type.captureStrength)),
                    Fighting = kind == VehicleType.MBT || kind == VehicleType.AFV || kind == VehicleType.LCV
                        || kind == VehicleType.UGV,
                    Supply = IsSupply(type)
                });
            }
            return found;
        }

        private static bool IsSupply(VehicleDefinition type)
        {
            return type.unitPrefab != null && type.unitPrefab.GetComponentInChildren<Rearmer>(true) != null;
        }

        private static List<VehicleDepot> Depots(FactionHQ hq)
        {
            return UnityEngine.Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None)
                .Where(d => d.HQ == hq && d.attachedUnit != null && !d.Disabled).ToList();
        }

        private void NoDepot(bool none)
        {
            if (none && !noDepot)
                Info("no working vehicle depot: nothing is released or bought");
            noDepot = none;
        }

        private void Info(string message)
        {
            Plugin.Log.LogInfo(Tag + side + " " + message);
        }

        private static string Number(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
