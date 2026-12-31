using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The vehicles each side has been bought and not yet sent, for as long as its mission lasts. Kept apart from
    /// the commanders, which come and go with the settings: what was paid for is delivered all the same.
    /// </summary>
    internal static class Purchases
    {
        private static readonly Dictionary<FactionHQ, BoughtStock<VehicleDefinition>> Sides =
            new Dictionary<FactionHQ, BoughtStock<VehicleDefinition>>();

        /// <summary>Without sight of what leaves the stock nothing is bought.</summary>
        public static bool Watching { get; private set; }

        public static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(FactionHQ), "ModifyUnitSupply");
            if (method == null)
                throw new MissingMemberException("FactionHQ's unit stock is not as expected");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Purchases), "Postfix"));
            Watching = true;
        }

        public static BoughtStock<VehicleDefinition> Of(FactionHQ hq)
        {
            BoughtStock<VehicleDefinition> bought;
            if (!Sides.TryGetValue(hq, out bought))
            {
                // Those of missions gone by.
                foreach (var gone in Sides.Keys.Where(k => k == null).ToList())
                    Sides.Remove(gone);
                Sides.Add(hq, bought = new BoughtStock<VehicleDefinition>());
            }
            return bought;
        }

        /// <summary>
        /// For a side no commander sends vehicles for: the game releases what is above the reserve, so only
        /// what was bought below it is left to send.
        /// </summary>
        public static void Deliver(FactionHQ hq)
        {
            BoughtStock<VehicleDefinition> bought;
            if (!Sides.TryGetValue(hq, out bought))
                return;
            List<VehicleDepot> depots = null;
            foreach (var type in bought.Types)
            {
                var stock = hq.GetVehicleSupplyRemaining(type);
                if (stock <= 0 || stock > hq.reserveVehicles)
                    continue;
                depots = depots ?? ReinforcementRunner.Depots(hq);
                foreach (var depot in depots)
                {
                    if (!depot.TrySpawnVehicle(type))
                        continue;
                    hq.ModifyUnitSupply(type, -1);
                    Plugin.Log.LogInfo("[reinf] " + (hq.faction == null ? "?" : hq.faction.factionName)
                        + " delivers a bought \"" + type.unitName + "\" at " + depot.name);
                    break;
                }
            }
        }

        private static void Postfix(FactionHQ __instance, UnitDefinition unitDefinition, int count)
        {
            try
            {
                var type = unitDefinition as VehicleDefinition;
                BoughtStock<VehicleDefinition> bought;
                if (count < 0 && type != null && Sides.TryGetValue(__instance, out bought))
                    bought.Withdrawn(type, -count);
            }
            catch (Exception e)
            {
                Watching = false;
                Plugin.Log.LogError("[reinf] no more convoys are bought, after an error: " + e);
            }
        }
    }
}
