using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Artillery drives, fires and rearms by itself; only its choice of where to fire on is replaced, when it
    /// next looks for a place to drive to. Nothing on the vehicle is changed, so there is nothing to restore.
    /// </summary>
    internal static class ArtilleryOrders
    {
        private struct Area
        {
            public GroundOrderRunner Owner;
            public MapPoint Point;
        }

        private static readonly Dictionary<GroundVehicle, Area> Areas = new Dictionary<GroundVehicle, Area>();
        private static AccessTools.FieldRef<MobileArtilleryAI, GroundVehicle> vehicleOf;
        private static FieldInfo targetField;
        private static bool logged;

        public static void Install()
        {
            vehicleOf = AccessTools.FieldRefAccess<MobileArtilleryAI, GroundVehicle>("vehicle");
            targetField = AccessTools.Field(typeof(MobileArtilleryAI), "currentTargetPosition");
            if (targetField == null)
                throw new MissingFieldException("MobileArtilleryAI", "currentTargetPosition");
            new Harmony(Plugin.Guid + ".artillery").Patch(
                AccessTools.Method(typeof(MobileArtilleryAI), "TryFindNewDestination"),
                prefix: new HarmonyMethod(typeof(ArtilleryOrders), nameof(Choosing)));
        }

        public static void Set(GroundVehicle vehicle, GroundOrderRunner owner, MapPoint? point)
        {
            if (point.HasValue)
                Areas[vehicle] = new Area { Owner = owner, Point = point.Value };
            else
                Areas.Remove(vehicle);
        }

        public static void Clear(GroundOrderRunner owner)
        {
            var gone = new List<GroundVehicle>();
            foreach (var pair in Areas)
            {
                if (pair.Value.Owner == owner)
                    gone.Add(pair.Key);
            }
            foreach (var vehicle in gone)
                Areas.Remove(vehicle);
        }

        /// <summary>The owner's artillery that is pointed somewhere and nobody else's.</summary>
        public static IEnumerable<GroundVehicle> Under(GroundOrderRunner owner)
        {
            foreach (var pair in Areas)
            {
                if (pair.Value.Owner == owner && pair.Key != null && AdvisorReader.Free(pair.Key, true))
                    yield return pair.Key;
            }
        }

        private static void Choosing(MobileArtilleryAI __instance, ref GlobalPosition targetPosition)
        {
            try
            {
                if (Areas.Count == 0)
                    return;
                var vehicle = vehicleOf(__instance);
                Area area;
                // Its own objective-seeking may well be off by design, which is no claim on it here.
                if (vehicle == null || !Areas.TryGetValue(vehicle, out area) || !AdvisorReader.Free(vehicle, true))
                    return;
                targetPosition = new GlobalPosition(area.Point.X, 0f, area.Point.Z);
                // The game also judges from this whether it is in range on the way.
                targetField.SetValue(__instance, (GlobalPosition?)targetPosition);
            }
            catch (Exception e)
            {
                if (!logged)
                    Plugin.Log.LogError("[orders] artillery keeps its own target: " + e);
                logged = true;
            }
        }
    }
}
