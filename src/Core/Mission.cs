using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>Never: the game cannot complete it by itself, only another objective's outcome can.</summary>
    public enum ObjectiveKind { None, Destroy, Capture, Spot, Reach, Wait, CompleteOther, Score, Unknown, Never }

    public enum NodeStatus { NotStarted, Running, Complete }

    /// <summary>How many targets complete an objective; "in order" counts as All.</summary>
    public enum CompleteMode { All, Any, Some }

    /// <summary>The end of game an objective's completion declares for its own faction.</summary>
    public enum EndKind { None, Victory, Defeat }

    public class MissionTarget
    {
        /// <summary>Airbase or unit name; an objective id for CompleteOther.</summary>
        public string Id;
        /// <summary>Already counts: captured, destroyed, spotted. Unused for CompleteOther.</summary>
        public bool Done;
        /// <summary>Not in the world: a later outcome may or may not spawn it.</summary>
        public bool Missing;
        /// <summary>Missing, and no outcome that is still to come spawns it.</summary>
        public bool Omitted;
        /// <summary>Counts only once the targets before it are done; a destroy goal all the same.</summary>
        public bool Later;
        /// <summary>Faction that owns the unit, empty if none or not a unit.</summary>
        public string Owner = "";
        public MapPoint? Position;
    }

    public class MissionLink
    {
        public string Id;
        /// <summary>The mission only sometimes follows this link.</summary>
        public bool Random;
    }

    public class ObjectiveNode
    {
        public string Id;
        /// <summary>Empty for none.</summary>
        public string Faction = "";
        public ObjectiveKind Kind;
        public NodeStatus Status;
        public bool Hidden;
        public List<MissionTarget> Targets = new List<MissionTarget>();
        public CompleteMode Mode;
        /// <summary>Of the targets, for CompleteMode.Some.</summary>
        public float Share;
        public List<MissionLink> Starts = new List<MissionLink>();
        public List<MissionLink> Completes = new List<MissionLink>();
        /// <summary>Stopped objectives count as complete but fire nothing.</summary>
        public List<MissionLink> Stops = new List<MissionLink>();
        public EndKind Ends;
        public bool EndsRandom;
    }

    /// <summary>An airbase or factory, for when the objectives lead nowhere.</summary>
    public class MissionSite
    {
        public string Id;
        public SiteKind Kind;
        /// <summary>Faction name, empty for neutral.</summary>
        public string Owner = "";
        public bool Capturable;
        public MapPoint Position;
        /// <summary>The capture radius in metres, 0 for a site that has none.</summary>
        public float Radius;
        /// <summary>Factions that are tracking it; only factories need it.</summary>
        public List<string> KnownTo = new List<string>();
    }

    public class MissionGraph
    {
        public List<ObjectiveNode> Nodes = new List<ObjectiveNode>();
        public List<MissionSite> Sites = new List<MissionSite>();
    }

    public enum GoalKind { Capture, Destroy, Spot, Reach, Hold }

    public class Goal
    {
        public GoalKind Kind;
        public string TargetId;
        /// <summary>Null for a fallback goal.</summary>
        public string ObjectiveId;
        /// <summary>0 to 1, higher matters more.</summary>
        public float Value;
        /// <summary>Targets still to take care of on the way to victory; 0 for a fallback goal.</summary>
        public int Steps;
        /// <summary>The path contains randomness, unspawned targets or an unknown objective type.</summary>
        public bool Uncertain;
        public MapPoint? Position;
    }
}
