namespace NOStrategicOverlay.Core
{
    public enum DetailLevel { Far, Regional, Near }

    /// <summary>Map zoom, in canvas units per kilometre, at which more detail is shown.</summary>
    public class ZoomThresholds
    {
        public float Regional = 10f;
        public float Near = 40f;

        /// <summary>Tags scaled up by the UI size factor need as much more zoom.</summary>
        public DetailLevel Level(float unitsPerKm, float uiFactor, LabelMode mode)
        {
            if (mode == LabelMode.Compact)
                return DetailLevel.Far;
            var zoom = unitsPerKm / uiFactor;
            if (zoom >= Near)
                return DetailLevel.Near;
            return zoom >= Regional ? DetailLevel.Regional : DetailLevel.Far;
        }
    }

    public static class UiSize
    {
        /// <summary>Body text of the design, in canvas units.</summary>
        public const float BodyUnits = 11f;
        public const float MinimumBodyPixels = 13f;
        private const float Noise = 0.01f;

        /// <summary>Keeps the factor in use unless the new one differs by more than 1%.</summary>
        public static float Settle(float current, float measured)
        {
            return System.Math.Abs(measured - current) <= current * Noise ? current : measured;
        }

        /// <summary>What to multiply every design size by.</summary>
        public static float Factor(float pixelsPerUnit, float labelScale)
        {
            var factor = 1f;
            if (pixelsPerUnit > 0 && pixelsPerUnit * BodyUnits < MinimumBodyPixels)
                factor = MinimumBodyPixels / (pixelsPerUnit * BodyUnits);
            return labelScale > 0 ? factor * labelScale : factor;
        }
    }
}
