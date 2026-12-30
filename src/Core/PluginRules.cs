using System;
using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    public static class OverlayRules
    {
        /// <summary>Enemy detail is shown only to a host who asked for it.</summary>
        public static bool EffectiveReveal(bool revealAllWhenHost, bool isHost)
        {
            return revealAllWhenHost && isHost;
        }

        /// <summary>
        /// Whether the icons the mod draws are shown. The game hides its own when the map opens in flight;
        /// gameIcon is one of them, null if the faction has none to look at.
        /// </summary>
        public static bool AirbaseIconsShown(bool mapOption, bool? gameIcon, Func<bool> gameWouldShow)
        {
            return mapOption && (gameIcon ?? gameWouldShow());
        }

        /// <summary>
        /// Whether the game's popup over a base is suppressed. It overlaps the label, so it goes only where
        /// there is a label: the player is on a side, the labels are on and the base is not disabled.
        /// </summary>
        public static bool HideGamePopup(bool option, LabelMode mode, bool hasFaction, bool disabled)
        {
            return option && mode != LabelMode.Off && hasFaction && !disabled;
        }

        /// <summary>Full, Compact, Off, then Full again.</summary>
        public static LabelMode NextMode(LabelMode mode)
        {
            return mode == LabelMode.Off ? LabelMode.Full : mode + 1;
        }
    }

    /// <summary>Lets each distinct message through once, then at most once a minute.</summary>
    public class ErrorThrottle
    {
        private const float RepeatSeconds = 60f;
        private readonly Dictionary<string, float> lastLogged = new Dictionary<string, float>();

        public bool ShouldLog(string message, float now)
        {
            float last;
            if (lastLogged.TryGetValue(message, out last) && now - last < RepeatSeconds)
                return false;
            lastLogged[message] = now;
            return true;
        }
    }
}
