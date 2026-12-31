using System;
using System.Collections.Generic;
using HarmonyLib;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The game's own release of vehicles from the depots, skipped only for a side whose commander does it.
    /// Anything going wrong leaves it to the game.
    /// </summary>
    internal static class ReinforcementPatch
    {
        public static AdvisorHost Host;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(FactionHQ), "DeployVehicles");
            if (method == null)
                throw new MissingMemberException("FactionHQ's release of vehicles is not as expected");
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(ReinforcementPatch), "Prefix"));
        }

        private static bool Prefix(FactionHQ __instance)
        {
            try
            {
                return Host == null || !Host.DeployVehicles(__instance);
            }
            catch (Exception e)
            {
                if (Logged.Add(e.Message))
                    Plugin.Log.LogError("[reinf] the game releases vehicles itself, after an error: " + e);
                return true;
            }
        }
    }
}
