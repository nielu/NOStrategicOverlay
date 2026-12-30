using System;
using HarmonyLib;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The game's own AI aircraft spawn, skipped only when the commander has put one up in its place or the
    /// side has its full number. Anything going wrong leaves it to the game.
    /// </summary>
    internal static class AirSpawnPatch
    {
        public static AdvisorHost Host;
        private static bool warned;

        public static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(FactionHQ), "DeployAIAircraft");
            if (method == null || !AirCommand.Possible())
                throw new MissingMemberException("FactionHQ's AI aircraft spawning is not as expected");
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(AirSpawnPatch), "Prefix"));
        }

        private static bool Prefix(FactionHQ __instance)
        {
            try
            {
                return Host == null || !Host.DeployAircraft(__instance);
            }
            catch (Exception e)
            {
                if (!warned)
                    Plugin.Log.LogError("[air] the game spawns its own aircraft, after an error: " + e);
                warned = true;
                return true;
            }
        }
    }
}
