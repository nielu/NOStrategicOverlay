using System;
using HarmonyLib;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Adds the airbase name to the grid position in the rows of the OBJ tab.</summary>
    [HarmonyPatch(typeof(ObjectiveInfoList_Item), nameof(ObjectiveInfoList_Item.Refresh))]
    internal static class ObjectiveRowPatch
    {
        private static readonly ErrorThrottle Errors = new ErrorThrottle();

        [HarmonyPostfix]
        private static void Postfix(ObjectiveInfoList_Item __instance, MissionPosition.PositionResult position)
        {
            try
            {
                if (!Plugin.ObjectiveTab.Value || __instance.OBJ_Name == null || __instance.OBJ_Pos == null)
                    return;
                WidenPositionColumn(__instance);
                var name = GameReader.AirbaseNameAt(position.Position);
                if (name != null)
                    __instance.OBJ_Pos.text = __instance.OBJ_Pos.text + " " + name;
            }
            catch (Exception e)
            {
                if (Errors.ShouldLog(e.Message, Time.unscaledTime))
                    Plugin.Log.LogError(e);
            }
        }

        /// <summary>
        /// The prefab gives the grid position 120 units and the objective type 360. All rows are changed,
        /// not only those at an airbase, so that the columns stay aligned.
        /// </summary>
        private static void WidenPositionColumn(ObjectiveInfoList_Item row)
        {
            const float Moved = 130f;
            var name = row.OBJ_Name.rectTransform;
            var pos = row.OBJ_Pos.rectTransform;
            // Also false once widened, and for a layout this was not written for.
            if (name.sizeDelta.x < 300f || pos.sizeDelta.x > 180f)
                return;
            name.sizeDelta -= new Vector2(Moved, 0f);
            pos.sizeDelta += new Vector2(Moved, 0f);
            Fit(row.OBJ_Name);
            Fit(row.OBJ_Pos);
        }

        /// <summary>One line that shrinks, then cuts off, instead of spilling over its neighbours.</summary>
        internal static void Fit(TMP_Text text)
        {
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = text.fontSize * 0.6f;
            text.enableAutoSizing = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }
}
