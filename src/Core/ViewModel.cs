using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>Standing and repairable share of a base's buildings or a factory site's factories.</summary>
    public class SiteHealth
    {
        public int Total;
        public int Standing;
        /// <summary>Destroyed, and a repair unit can bring them back.</summary>
        public int Repairable;

        public float StandingFraction { get { return (float)Standing / Total; } }
        public float RepairableFraction { get { return (float)Repairable / Total; } }
        /// <summary>Standing, floored.</summary>
        public int Percent { get { return Standing * 100 / Total; } }
    }

    /// <summary>A base that is not fully controlled. The capturer's side is not known.</summary>
    public class SiteContest
    {
        /// <summary>The owner's share, or what is still neutral. 1 - CaptureProgress.</summary>
        public float OwnerShare;
        public float CaptureProgress;
        public int OwnerPercent;
        public int CapturePercent;
    }

    public class SiteObjective
    {
        public string Name;
        /// <summary>Null for an objective with several positions.</summary>
        public int? Percent;
    }

    public class ProductCount
    {
        public string Product;
        public int Count;
    }

    /// <summary>The factories that finish within 2 s of the soonest of them.</summary>
    public class Delivery
    {
        /// <summary>Whole seconds left for the soonest.</summary>
        public int Seconds;
        /// <summary>Of the soonest.</summary>
        public float Progress01;
        /// <summary>Sorted by product name.</summary>
        public List<ProductCount> Products = new List<ProductCount>();
    }

    public class DestroyedFactory
    {
        public string Product;
        public int Count;
        public bool Repairable;
    }

    /// <summary>
    /// One place on the map. Everything but Text is for the renderer and does not depend on the label mode.
    /// What fog of war hides is null, zero or empty.
    /// </summary>
    public class SiteLabel
    {
        public string Id;
        public SiteKind Kind;
        public MapPoint Position;
        public Side Side;
        /// <summary>For the log dump.</summary>
        public string Text;

        public string Name;
        /// <summary>Friendly, or enemy detail is revealed.</summary>
        public bool Detailed;
        public bool Carrier;
        /// <summary>Position is where a foreign carrier was last seen.</summary>
        public bool LastKnown;
        /// <summary>The same requests as the NEEDS line, in its order.</summary>
        public List<SiteRequest> Requests = new List<SiteRequest>();
        public List<SiteObjective> Objectives = new List<SiteObjective>();
        /// <summary>Null without detail, buildings or factories.</summary>
        public SiteHealth Health;
        public int HangarsTotal;
        public int HangarsUsable;
        /// <summary>Null without detail or storage.</summary>
        public int? Warheads;
        /// <summary>Null on a fully controlled base and an untouched neutral one.</summary>
        public SiteContest Contest;
        /// <summary>All factories, or only those the local side knows of when not Detailed.</summary>
        public int FactoryCount;
        /// <summary>Soonest first.</summary>
        public List<Delivery> Deliveries = new List<Delivery>();
        public List<DestroyedFactory> Destroyed = new List<DestroyedFactory>();
        /// <summary>What the advisor's plan has to say about the place.</summary>
        public List<Chip> Commands = new List<Chip>();
        /// <summary>A marker that no tag folds for: an assembly point.</summary>
        public bool GivesWay;
        /// <summary>Higher wins when tags collide.</summary>
        public int Priority;

        /// <summary>An enemy or neutral base that somebody is capturing.</summary>
        public bool CaptureInProgress
        {
            get { return Kind == SiteKind.Airbase && Side != Side.Friendly && Contest != null; }
        }

        /// <summary>False for an idle enemy or neutral base: the game marks its objectives already.</summary>
        public bool ObjectiveInTag
        {
            get { return Kind != SiteKind.Airbase || Side == Side.Friendly || Contest != null; }
        }

        /// <summary>The tag is just the name: an idle enemy or neutral base without revealed detail.</summary>
        public bool NameOnly
        {
            get { return !Detailed && Kind == SiteKind.Airbase && Contest == null; }
        }
    }
}
