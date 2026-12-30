using System;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Keeps the game's hover popup off the bases that carry a label.</summary>
    [HarmonyPatch(typeof(MapToolTip), nameof(MapToolTip.ShowTooltip))]
    internal static class BasePopupPatch
    {
        private static readonly ErrorThrottle Errors = new ErrorThrottle();

        [HarmonyPrefix]
        private static void Prefix(ref MapIcon mapIcon)
        {
            try
            {
                var icon = mapIcon as AirbaseMapIcon;
                if (icon == null || icon.airbase == null)
                    return;
                FactionHQ hq;
                var hasFaction = GameManager.GetLocalHQ(out hq);
                // Showing nothing is how the game itself closes the popup.
                if (OverlayRules.HideGamePopup(Plugin.HideGameBasePopup.Value, OverlayHelper.Mode, hasFaction,
                        icon.airbase.disabled))
                    mapIcon = null;
            }
            catch (Exception e)
            {
                if (Errors.ShouldLog(e.Message, Time.unscaledTime))
                    Plugin.Log.LogError(e);
            }
        }
    }
}
