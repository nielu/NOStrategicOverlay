using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Logging;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Writes the labels and, once, the cargo catalogue to the BepInEx log.</summary>
    internal static class DebugDump
    {
        private static bool catalogueDumped;

        public static void Run(ManualLogSource log, bool revealAllWhenHost, float clusterDistance, string mapView)
        {
            log.LogInfo("[dump] map view: " + mapView);
            DumpLabels(log, revealAllWhenHost, clusterDistance);
            // Lookup stays null until the Encyclopedia is loaded; reading i before that logs an error.
            if (!catalogueDumped && Encyclopedia.Lookup != null && Encyclopedia.i != null)
            {
                DumpCatalogue(log);
                catalogueDumped = true;
            }
        }

        private static void DumpLabels(ManualLogSource log, bool revealAllWhenHost, float clusterDistance)
        {
            WorldSnapshot world;
            if (!GameReader.TryRead(out world))
            {
                log.LogInfo("[dump] no local faction or no running mission");
                return;
            }

            var host = GameReader.IsHost;
            var reveal = OverlayRules.EffectiveReveal(revealAllWhenHost, host);
            var labels = OverlayBuilder.Build(world, new OverlayOptions
            {
                RevealAll = reveal,
                ClusterDistance = clusterDistance,
                Mode = LabelMode.Full
            });

            log.LogInfo("[dump] " + labels.Count + " labels, host=" + host + " reveal=" + reveal);
            foreach (var b in world.Bases)
            {
                // Raw counts, so the fog of war has to be applied here too.
                if (!reveal && b.Side != Side.Friendly)
                    continue;
                log.LogInfo("[dump] base " + b.Id + " (" + b.Name + "): buildings total=" + b.BuildingsTotal
                    + " destroyed=" + b.BuildingsDestroyed + " repairable=" + b.BuildingsRepairable
                    + ", hangars usable=" + b.HangarsUsable + "/" + b.HangarsTotal);
            }
            foreach (var label in labels)
            {
                log.LogInfo("[dump] " + label.Kind + " " + label.Side + " at "
                    + Metres(label.Position.X) + ", " + Metres(label.Position.Z) + " id=" + label.Id
                    + "\n" + label.Text);
            }
        }

        private static void DumpCatalogue(ManualLogSource log)
        {
            log.LogInfo("[catalogue] aircraft mounts");
            foreach (var definition in Encyclopedia.i.aircraft)
            {
                Try(log, definition, () => DumpMounts(log, definition));
            }

            log.LogInfo("[catalogue] rearm, repair, refuel and capture units");
            foreach (var entry in Encyclopedia.Lookup)
            {
                Try(log, entry.Value, () => DumpSupportUnit(log, entry.Key, entry.Value));
            }
            log.LogInfo("[catalogue] end");
        }

        private static void DumpMounts(ManualLogSource log, AircraftDefinition definition)
        {
            var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
            var listed = new HashSet<WeaponMount>();
            foreach (var hardpoints in aircraft.weaponManager.hardpointSets)
            {
                foreach (var mount in hardpoints.weaponOptions)
                {
                    if (mount == null || !(mount.Cargo || mount.Troops || mount.slingloadHook) || !listed.Add(mount))
                        continue;
                    log.LogInfo("[catalogue] " + definition.jsonKey + " (" + definition.unitName + "): "
                        + mount.jsonKey + " \"" + mount.mountName + "\" cargo=" + mount.Cargo
                        + " troops=" + mount.Troops + " slingload=" + mount.slingloadHook);
                }
            }
        }

        private static void DumpSupportUnit(ManualLogSource log, string key, UnitDefinition definition)
        {
            var traits = new List<string>();
            var prefab = definition.unitPrefab;
            if (prefab != null)
            {
                var rearmer = prefab.GetComponentInChildren<Rearmer>(true);
                if (rearmer != null)
                    traits.Add("Rearmer range=" + Metres(rearmer.Range));
                AddRange(traits, prefab.GetComponentInChildren<Repairer>(true), "radius");
                AddRange(traits, prefab.GetComponentInChildren<Refueler>(true), "range");
            }
            if (definition.captureStrength > 0)
                traits.Add("captureStrength=" + definition.captureStrength.ToString(CultureInfo.InvariantCulture));
            if (traits.Count > 0)
            {
                log.LogInfo("[catalogue] " + key + " (" + definition.unitName + "): "
                    + string.Join(", ", traits.ToArray()));
            }
        }

        /// <summary>Repairer and Refueler keep their range private.</summary>
        private static void AddRange(List<string> traits, Component component, string field)
        {
            if (component == null)
                return;
            var info = component.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            var range = info != null ? Metres((float)info.GetValue(component)) : "?";
            traits.Add(component.GetType().Name + " range=" + range);
        }

        private static void Try(ManualLogSource log, UnitDefinition definition, Action dump)
        {
            try
            {
                dump();
            }
            catch (Exception e)
            {
                log.LogWarning("[catalogue] skipped " + (definition != null ? definition.name : "null") + ": " + e.Message);
            }
        }

        private static string Metres(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
