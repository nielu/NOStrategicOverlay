using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// What a commanded side's launchers and warships may fire their long-range missiles on: the game's list of
    /// targets in range is cut down for that fire control, and its salvo sized to what was ordered. When to
    /// fire, and the firing, are the game's. Nothing is changed that would need restoring.
    /// </summary>
    internal static class LauncherPatch
    {
        public static AdvisorHost Host;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private static FieldInfo mode;
        private static FieldInfo unit;
        private static FieldInfo stations;
        private static FieldInfo salvo;
        private static FieldInfo planning;
        private static FieldInfo turrets;
        private static FieldInfo range;
        private static FieldInfo shots;
        private static FieldInfo tracking;

        /// <summary>The list is being asked for by the commander itself, which wants all of it.</summary>
        public static bool Asking;

        /// <summary>Without it nothing is filtered, so nothing needs holding back from orders either.</summary>
        public static bool Installed { get; private set; }

        public static void Install(Harmony harmony)
        {
            mode = Field(typeof(FireControl), "targetAcquisitionMode");
            unit = Field(typeof(FireControl), "attachedUnit");
            stations = Field(typeof(FireControl), "subscribedWeaponStations");
            salvo = Field(typeof(FireControl), "salvoTargets");
            planning = Field(typeof(FireControl), "planningSalvo");
            turrets = Field(typeof(FireControl), "turrets");
            range = Field(typeof(FireControl), "maxRange");
            var target = AccessTools.Inner(typeof(FireControl), "FireControlTarget");
            if (target == null)
                throw new MissingMemberException("FireControl", "FireControlTarget");
            shots = Field(target, "shotsRequired");
            tracking = Field(target, "trackingInfo");
            var plan = AccessTools.Method(typeof(FireControl), "PlanSalvo");
            var list = AccessTools.Method(typeof(FactionHQ), "GetTargetsWithinRange",
                new[] { typeof(List<TrackingInfo>), typeof(Transform), typeof(float), typeof(bool) });
            if (plan == null || list == null)
                throw new MissingMemberException("FactionHQ's targets or the fire control's salvo");
            // The salvo first: a cut list without it would send single missiles into air defences.
            harmony.Patch(plan, prefix: new HarmonyMethod(typeof(LauncherPatch), nameof(Planning)));
            harmony.Patch(list, postfix: new HarmonyMethod(typeof(LauncherPatch), nameof(Listed)));
            Installed = true;
        }

        private static FieldInfo Field(Type type, string name)
        {
            var field = AccessTools.Field(type, name);
            if (field == null)
                throw new MissingFieldException(type.Name, name);
            return field;
        }

        /// <summary>A fire control that looks for long-range targets itself or over the datalink.</summary>
        public static bool Launches(FireControl control, out bool strategic)
        {
            var value = mode.GetValue(control).ToString();
            strategic = value == "strategicStrike";
            return strategic || value == "datalink";
        }

        public static Unit UnitOf(FireControl control)
        {
            return (Unit)unit.GetValue(control);
        }

        public static List<WeaponStation> Stations(FireControl control)
        {
            return (List<WeaponStation>)stations.GetValue(control);
        }

        public static List<Turret> Turrets(FireControl control)
        {
            return (List<Turret>)turrets.GetValue(control);
        }

        public static bool PlanningSalvo(FireControl control)
        {
            return (bool)planning.GetValue(control);
        }

        public static float MaxRange(FireControl control)
        {
            return (float)range.GetValue(control);
        }

        private static void Listed(FactionHQ __instance, Transform fromTransform, List<TrackingInfo> __result)
        {
            if (Asking || Host == null)
                return;
            try
            {
                var control = fromTransform.GetComponent<FireControl>();
                if (control == null)
                    return;
                var allowed = Host.LaunchTargets(__instance, control);
                if (allowed == null)
                    return;
                var left = new List<TrackingInfo>();
                foreach (var info in __result)
                {
                    if (allowed.ContainsKey(info.id))
                        left.Add(info);
                }
                // Targets taken on before would be fired on in the next salvo. A salvo already being made
                // ready has its own list and is not touched.
                ((IList)salvo.GetValue(control)).Clear();
                __result.Clear();
                __result.AddRange(left);
            }
            catch (Exception e)
            {
                LogOnce("the game chooses its own targets", e);
            }
        }

        private static void Planning(FireControl __instance)
        {
            try
            {
                var missiles = Host == null ? null : Host.LaunchSalvo(__instance);
                if (missiles == null)
                    return;
                foreach (var target in (IList)salvo.GetValue(__instance))
                {
                    var info = (TrackingInfo)tracking.GetValue(target);
                    int count;
                    if (missiles.TryGetValue(info.id, out count))
                        shots.SetValue(target, (float)count);
                }
            }
            catch (Exception e)
            {
                LogOnce("the game sizes its own salvo", e);
            }
        }

        private static void LogOnce(string what, Exception e)
        {
            if (Logged.Add(what + e.Message))
                Plugin.Log.LogError("[launch] " + what + ", after an error: " + e);
        }
    }
}
