using System;

namespace NOStrategicOverlay.Core
{
    /// <summary>Decides when the game state has to be read again.</summary>
    public class RefreshSchedule
    {
        // HighWaterMarks only see what is read, so reading goes on while nothing is shown.
        private const float BackgroundSeconds = 10f;
        private const float MinimumSeconds = 0.5f;

        private float lastRead = float.NegativeInfinity;
        private bool wasShowing;
        private LabelMode lastMode;

        /// <summary>True when a read is due now; the caller is expected to do it.</summary>
        public bool IsDue(float now, bool mapOpen, LabelMode mode, float refreshSeconds)
        {
            var showing = mapOpen && mode != LabelMode.Off;
            var changed = showing && (!wasShowing || mode != lastMode);
            wasShowing = showing;
            lastMode = mode;

            var interval = showing ? Math.Max(MinimumSeconds, refreshSeconds) : BackgroundSeconds;
            if (!changed && now - lastRead < interval)
                return false;
            lastRead = now;
            return true;
        }
    }
}
