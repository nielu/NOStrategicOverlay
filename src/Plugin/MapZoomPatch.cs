using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Replaces the lower zoom bound in Mathf.Clamp(x, 1f, 40f) with the configured one.</summary>
    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    internal static class MapZoomPatch
    {
        private static float MinZoom()
        {
            return Plugin.MinMapZoom.Value;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var clamp = AccessTools.Method(typeof(Mathf), "Clamp",
                new[] { typeof(float), typeof(float), typeof(float) });
            for (var i = 0; i + 2 < code.Count; i++)
            {
                // All three, because the method loads 1f elsewhere too.
                if (IsFloat(code[i], 1f) && IsFloat(code[i + 1], 40f) && code[i + 2].Calls(clamp))
                {
                    // Changed in place to keep labels. A call, so that a config change applies at once.
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = AccessTools.Method(typeof(MapZoomPatch), nameof(MinZoom));
                    Plugin.Log.LogInfo("Map zoom-out limit set from MinMapZoom");
                    return code;
                }
            }
            Plugin.Log.LogWarning("Map zoom limit unchanged: clamp not found in DynamicMap.MapControls");
            return code;
        }

        private static bool IsFloat(CodeInstruction instruction, float value)
        {
            return instruction.opcode == OpCodes.Ldc_R4 && (float)instruction.operand == value;
        }
    }
}
