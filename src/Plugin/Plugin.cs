using System.Collections.Generic;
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
        /// <summary>Set in Plugin.csproj, or by release.ps1.</summary>
        public const string Version = BuildVersion.Number;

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
        internal static ConfigEntry<bool> GiveOrders;
        internal static ConfigEntry<bool> DirectAircraft;
        internal static ConfigEntry<bool> Supply;
        internal static ConfigEntry<bool> Reinforcements;
        internal static ConfigEntry<bool> BuyConvoys;
        internal static ConfigEntry<bool> Launchers;
        internal static ConfigEntry<bool> Ships;
        internal static ConfigEntry<bool> CommanderTacview;
        internal static ConfigEntry<PersonalityChoice> BoscaliCommander;
        internal static ConfigEntry<PersonalityChoice> PrimevaCommander;

        internal static ConfigEntry<bool> TasksEnabled;
        internal static ConfigEntry<float> TaskRewardMultiplier;
        internal static readonly Dictionary<TaskType, ConfigEntry<float>> TaskSizes =
            new Dictionary<TaskType, ConfigEntry<float>>();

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
                "Run the commander, its task board and its orders when you are the host");
            AdvisorTickSeconds = Config.Bind("Advisor", "TickSeconds", 45f, new ConfigDescription(
                "Seconds between plans", new AcceptableValueRange<float>(AdvisorSchedule.MinimumTick, 600f)));

            GiveOrders = Config.Bind("Commander", "GiveOrders", true,
                "Both sides' commanders order their idle ground vehicles about; a player's order always wins");
            DirectAircraft = Config.Bind("Commander", "DirectAircraft", true,
                "Both sides' commanders choose which AI aircraft the game puts up, within the game's own limits, "
                    + "and send them on their missions");
            Supply = Config.Bind("Commander", "Supply", true,
                "Both sides' commanders attack enemy depots, ammunition dumps and supply trucks, defend their own "
                    + "and put up supply and repair aircraft");
            Reinforcements = Config.Bind("Commander", "Reinforcements", true,
                "Both sides' commanders decide which spare vehicles leave the depots, when and where");
            BuyConvoys = Config.Bind("Commander", "BuyConvoys", true,
                "Both sides' commanders buy convoys with their side's funds when they need them; "
                    + "needs Reinforcements");
            Launchers = Config.Bind("Commander", "Launchers", true,
                "Both sides' commanders choose what ballistic launchers and warships' missiles fire on, and hold "
                    + "fire where air defences would stop them");
            Ships = Config.Bind("Commander", "Ships", true,
                "Both sides' commanders move their idle warships to cover threatened places and support attacks, "
                    + "from water within reach of their guns");
            CommanderTacview = Config.Bind("Commander", "Tacview", true,
                "Write what the commanders intend into the game's Tacview recording, when you are the host");
            const string Leans = "'s commander, also set in the mission setup; Random draws one when the mission starts";
            BoscaliCommander = Config.Bind(
                "Commander", "BoscaliPersonality", PersonalityChoice.Random, "Boscali" + Leans);
            PrimevaCommander = Config.Bind(
                "Commander", "PrimevaPersonality", PersonalityChoice.Random, "Primeva" + Leans);

            TasksEnabled = Config.Bind("Tasks", "Enabled", true,
                "Put up tasks for the players and pay for finished ones, when you are the host");
            TaskRewardMultiplier = Config.Bind("Tasks", "RewardMultiplier", 1f, new ConfigDescription(
                "Scales every task's reward; 0 pays nothing", new AcceptableValueRange<float>(0f, 10f)));
            foreach (var size in new TaskBoardOptions().Rewards)
            {
                TaskSizes[size.Key] = Config.Bind("Tasks", size.Key + "Reward", size.Value, new ConfigDescription(
                    size.Key == TaskType.Sead
                        ? "This task's reward, as a multiple of the reward of the strike it covers"
                        : "Size of this task's reward: it pays 1.5 to 4.5 times this in score, shared",
                    new AcceptableValueRange<float>(0f, 20f)));
            }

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

            // Without it the choice is in the settings file only.
            try
            {
                new Harmony(Guid).PatchAll(typeof(CommanderSetupPatch));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("No commander choice in the mission setup: " + e.Message);
            }

            try
            {
                new Harmony(Guid).PatchAll(typeof(BasePopupPatch));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("The game's base popup stays: " + e.Message);
            }

            // Without it artillery picks its own targets.
            try
            {
                ArtilleryOrders.Install();
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Artillery keeps its own targets: " + e.Message);
            }

            // Without it the game picks its own aircraft.
            try
            {
                AirSpawnPatch.Install(new Harmony(Guid));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("The game picks its own aircraft: " + e.Message);
            }

            // Without it no convoys are bought.
            try
            {
                Purchases.Install(new Harmony(Guid));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("No convoys are bought: " + e.Message);
            }

            // Without it the game releases vehicles from the depots itself.
            try
            {
                ReinforcementPatch.Install(new Harmony(Guid));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("The game releases vehicles itself: " + e.Message);
            }

            // Without it launchers and warships fire as the game likes.
            try
            {
                LauncherPatch.Install(new Harmony(Guid));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Launchers fire as the game likes: " + e.Message);
            }

            // Without it they go where the game sends them.
            try
            {
                AirPilots.Install(new Harmony(Guid));
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Directed aircraft fly as the game likes: " + e.Message);
            }

            // Without these, completed tasks go to their claimants alone.
            try
            {
                TaskHooks.Install();
            }
            catch (System.Exception e)
            {
                Log.LogWarning("Tasks do not follow rewards: " + e.Message);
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

            var commit = BuildVersion.Commit.Length > 0 ? " (" + BuildVersion.Commit + ")" : "";
            Log.LogInfo("NOStrategicOverlay " + Version + commit + " loaded");
        }
    }
}
