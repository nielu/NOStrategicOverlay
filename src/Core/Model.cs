using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>Side relative to the local player.</summary>
    public enum Side { Neutral, Friendly, Enemy }

    /// <summary>World position in metres.</summary>
    public struct MapPoint
    {
        public float X;
        public float Z;

        public MapPoint(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    public class FactoryInfo
    {
        public string Product;
        public float Progress01;
        public float SecondsLeft;
        public bool Destroyed;
        /// <summary>A repair unit can bring it back once destroyed.</summary>
        public bool Repairable;
        /// <summary>Airbase factories only: the local side is tracking it.</summary>
        public bool Known;
    }

    public class BaseSnapshot
    {
        public string Id;
        public string Name;
        public MapPoint Position;
        public float Radius;
        public Side Side;
        public float ControlBalance;
        public bool Capturable;
        public bool Carrier;
        /// <summary>
        /// Foreign carriers only: where the local side last saw it, null if never tracked.
        /// Position is live and must not be shown for them without RevealAll.
        /// </summary>
        public MapPoint? LastKnownPosition;
        public int BuildingsTotal;
        public int BuildingsDestroyed;
        /// <summary>Destroyed buildings that a repair unit can bring back.</summary>
        public int BuildingsRepairable;
        public int HangarsTotal;
        public int HangarsUsable;
        public bool HasWarheadStorage;
        public int Warheads;
        public List<FactoryInfo> Factories = new List<FactoryInfo>();

        /// <summary>A copy with other factories; the original snapshot stays as it was read.</summary>
        internal BaseSnapshot WithFactories(List<FactoryInfo> factories)
        {
            var copy = (BaseSnapshot)MemberwiseClone();
            copy.Factories = factories;
            return copy;
        }
    }

    /// <summary>A factory that belongs to no airbase.</summary>
    public class FactorySnapshot
    {
        public string Id;
        public MapPoint Position;
        public Side Side;
        /// <summary>Friendly, or the local side is tracking it.</summary>
        public bool Known;
        public FactoryInfo Info;
    }

    /// <summary>A friendly unit waiting for ammo.</summary>
    public class RearmSnapshot
    {
        public string UnitId;
        public MapPoint Position;
        public bool Served;
    }

    /// <summary>One position of a mission objective that the local side is shown.</summary>
    public class ObjectiveSnapshot
    {
        /// <summary>Tells objectives of the same name apart.</summary>
        public string Id;
        public string Name;
        /// <summary>Of the whole objective, 0 to 1.</summary>
        public float Percent;
        /// <summary>The objective has not been seen with another position.</summary>
        public bool SinglePosition;
        public MapPoint Position;
    }

    public class WorldSnapshot
    {
        public List<BaseSnapshot> Bases = new List<BaseSnapshot>();
        public List<FactorySnapshot> LooseFactories = new List<FactorySnapshot>();
        public List<RearmSnapshot> Rearm = new List<RearmSnapshot>();
        public List<ObjectiveSnapshot> Objectives = new List<ObjectiveSnapshot>();
    }

    public enum LabelMode { Full, Compact, Off }

    public enum SiteKind { Airbase, FactorySite, Field }

    public class OverlayOptions
    {
        public bool RevealAll;
        public float ClusterDistance = 1500f;
        public LabelMode Mode;
    }

    public enum RequestKind { Repair, Rearm, Defend, Capture }

    public class SiteRequest
    {
        public string SiteId;
        public SiteKind SiteKind;
        public string SiteName;
        public MapPoint Position;
        public RequestKind Kind;
        /// <summary>Units waiting; 1 for the other kinds.</summary>
        public int Count = 1;
        /// <summary>Waiting units that a rearmer is already heading to.</summary>
        public int Served;
    }
}
