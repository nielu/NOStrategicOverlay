using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NOStrategicOverlay
{
    [BepInPlugin(Guid, "NOStrategicOverlay", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.noms.strategicoverlay";
        public const string Version = "0.1.0";

        // Static so that the helper outlives the plugin object.
        internal static ManualLogSource Log;
        internal static ConfigEntry<KeyCode> ToggleKey;
        internal static ConfigEntry<KeyCode> DumpKey;
        internal static ConfigEntry<float> RefreshSeconds;
        internal static ConfigEntry<float> ClusterDistance;
        internal static ConfigEntry<bool> RevealAllWhenHost;
        internal static ConfigEntry<float> MinMapZoom;
        internal static ConfigEntry<bool> ObjectiveTab;
        internal static ConfigEntry<bool> HideGameBasePopup;
        internal static ConfigEntry<float> RegionalZoom;
        internal static ConfigEntry<float> NearZoom;
        internal static ConfigEntry<float> LabelScale;
        internal static ConfigEntry<bool> AdvisorEnabled;
        internal static ConfigEntry<float> AdvisorTickSeconds;

        private static OverlayHelper helper;

        private void Awake()
        {
            Log = Logger;
            ToggleKey = Config.Bind("General", "ToggleKey", KeyCode.F10, "Cycle labels: full, compact, off");
            DumpKey = Config.Bind("General", "DumpKey", KeyCode.F11, "Write labels and cargo catalogue to the log");
            RefreshSeconds = Config.Bind("General", "RefreshSeconds", 2f, "Seconds between data refreshes");
            ClusterDistance = Config.Bind("General", "ClusterDistance", 1500f,
                "Factories and waiting units closer than this (metres) share a label");
            RevealAllWhenHost = Config.Bind("General", "RevealAllWhenHost", false,
                "Show enemy details, only when you are the host");
            MinMapZoom = Config.Bind("General", "MinMapZoom", 0.5f, new ConfigDescription(
                "How far the map zooms out; the game's own limit is 1",
                new AcceptableValueRange<float>(0.2f, 1f)));
            ObjectiveTab = Config.Bind("General", "ObjectiveTab", true,
                "Add airbase names and a Logistics section to the OBJ tab of the map screen");
            HideGameBasePopup = Config.Bind("Labels", "HideGameBasePopup", true,
                "Hide the game's hover popup over bases while the labels are on");
            RegionalZoom = Config.Bind("Labels", "RegionalZoom", 10f,
                "Map zoom, in canvas units per kilometre, from which tags carry words and numbers");
            NearZoom = Config.Bind("Labels", "NearZoom", 40f,
                "Map zoom, in canvas units per kilometre, from which full cards open");
            LabelScale = Config.Bind("Labels", "LabelScale", 1f, new ConfigDescription(
                "Size of tags and cards", new AcceptableValueRange<float>(0.5f, 3f)));

            AdvisorEnabled = Config.Bind("Advisor", "Enabled", true,
                "Run the commander and its task board when you are the host; it gives no orders");
            AdvisorTickSeconds = Config.Bind("Advisor", "TickSeconds", 45f, new ConfigDescription(
                "Seconds between plans", new AcceptableValueRange<float>(AdvisorSchedule.MinimumTick, 600f)));

            OrderExperiment.Bind(Config);

            // The overlay works without the patch, so a failure here must not stop the plugin.
            try
            {
                new Harmony(Guid).PatchAll(typeof(MapZoomPatch));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Map zoom limit unchanged: " + e.Message);
            }

            try
            {
                new Harmony(Guid).PatchAll(typeof(ObjectiveRowPatch));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("No airbase names in the OBJ tab: " + e.Message);
            }

            try
            {
                new Harmony(Guid).PatchAll(typeof(BasePopupPatch));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("The game's base popup stays: " + e.Message);
            }

            // Likewise: without it only the host sees tasks.
            try
            {
                BoardServer.Register();
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Clients get no tasks: " + e.Message);
            }

            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (helper == null)
                    helper = new GameObject("[NOStrategicOverlay]").AddComponent<OverlayHelper>();
            };

            Log.LogInfo("NOStrategicOverlay " + Version + " loaded");
        }
    }
}
