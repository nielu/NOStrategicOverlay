using System;
using System.Linq;
using HarmonyLib;
using NOStrategicOverlay.Core;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// A commander choice for each side in the mission setup: a second dropdown under the faction tab's own.
    /// With "Both" picked there it sets both sides. The choice is kept in the settings, not in the mission.
    /// </summary>
    [HarmonyPatch(typeof(FactionSettingsTab), nameof(FactionSettingsTab.SelectFaction))]
    internal static class CommanderSetupPatch
    {
        private const string Name = "[NOStrategicOverlay] commander";
        private const string Both = "Both";

        private static readonly AccessTools.FieldRef<FactionSettingsTab, TMP_Dropdown> FactionSelect =
            AccessTools.FieldRefAccess<FactionSettingsTab, TMP_Dropdown>("factionSelect");
        private static readonly ErrorThrottle Errors = new ErrorThrottle();

        [HarmonyPostfix]
        private static void Postfix(FactionSettingsTab __instance)
        {
            try
            {
                // The mission editor saves missions; this is for starting one.
                if (GameManager.gameState == GameState.Editor || !Plugin.AdvisorEnabled.Value)
                    return;
                var factions = FactionSelect(__instance);
                if (factions == null || factions.options.Count == 0)
                    return;
                Refresh(factions, Find(factions) ?? Create(factions));
            }
            catch (Exception e)
            {
                if (Errors.ShouldLog(e.Message, Time.unscaledTime))
                    Plugin.Log.LogError("Commander choice: " + e);
            }
        }

        private static TMP_Dropdown Find(TMP_Dropdown factions)
        {
            var found = factions.transform.parent.Find(Name);
            return found == null ? null : found.GetComponent<TMP_Dropdown>();
        }

        private static TMP_Dropdown Create(TMP_Dropdown factions)
        {
            var copy = UnityEngine.Object.Instantiate(factions.gameObject, factions.transform.parent);
            copy.name = Name;
            copy.transform.SetSiblingIndex(factions.transform.GetSiblingIndex() + 1);
            var dropdown = copy.GetComponent<TMP_Dropdown>();
            // The copied listeners would pick a faction; a new event has none.
            dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            dropdown.onValueChanged.AddListener(index => Choose(factions, index));
            return dropdown;
        }

        /// <summary>The sides the faction dropdown stands for.</summary>
        private static string[] Picked(TMP_Dropdown factions)
        {
            var picked = factions.options[factions.value].text;
            return picked == Both
                ? factions.options.Select(o => o.text).Where(t => t != Both).ToArray()
                : new[] { picked };
        }

        private static void Refresh(TMP_Dropdown factions, TMP_Dropdown dropdown)
        {
            var chosen = Picked(factions).Select(Chosen).Distinct().ToList();
            var labels = CommanderChoices.All.Select(CommanderChoices.Label).ToList();
            // The two sides differ, and both are picked.
            if (chosen.Count > 1)
                labels.Add("Commander: Mixed");
            dropdown.ClearOptions();
            dropdown.AddOptions(labels);
            dropdown.SetValueWithoutNotify(
                chosen.Count == 1 ? Array.IndexOf(CommanderChoices.All, chosen[0]) : labels.Count - 1);
            dropdown.RefreshShownValue();
        }

        private static PersonalityChoice Chosen(string faction)
        {
            return CommanderChoices.For(
                faction, Plugin.BoscaliCommander.Value, Plugin.PrimevaCommander.Value);
        }

        private static void Choose(TMP_Dropdown factions, int index)
        {
            try
            {
                // Past the end is "Mixed", which changes nothing.
                if (index < 0 || index >= CommanderChoices.All.Length)
                    return;
                foreach (var faction in Picked(factions))
                {
                    if (faction == CommanderChoices.Boscali)
                        Plugin.BoscaliCommander.Value = CommanderChoices.All[index];
                    else if (faction == CommanderChoices.Primeva)
                        Plugin.PrimevaCommander.Value = CommanderChoices.All[index];
                }
                Refresh(factions, Find(factions));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Commander choice: " + e);
            }
        }
    }
}
