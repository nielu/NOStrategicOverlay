using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Where the mod's vehicles may stand and wait: on dry ground and off every runway.</summary>
    internal static class Ground
    {
        /// <summary>Kept beyond a runway's edge: room for the vehicles spread round a point.</summary>
        private const float RunwayMargin = 300f;

        public static bool CanWait(MapPoint point)
        {
            return Clear(point, RunwayMargin);
        }

        /// <summary>Where there is no such place: dry, and off the runway itself.</summary>
        public static bool Passable(MapPoint point)
        {
            return Clear(point, 0f);
        }

        private static bool Clear(MapPoint point, float margin)
        {
            RaycastHit hit;
            if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(point.X, 0f, point.Z), out hit)
                || WaterManager.IsUnderWater(hit.point))
                return false;
            foreach (var airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.runways == null)
                    continue;
                foreach (var runway in airbase.runways)
                {
                    if (runway == null || runway.Start == null || runway.End == null)
                        continue;
                    var off = runway.GetNearestPoint(hit.point, extend: false) - hit.point;
                    off.y = 0f;
                    if (off.magnitude < runway.GetWidth() * 0.5f + margin)
                        return false;
                }
            }
            return true;
        }
    }
}
