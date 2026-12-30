using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>Somewhere AI aircraft are wanted.</summary>
    public class AirMission
    {
        public AirMissionKind Kind;
        /// <summary>A base, a target or a group of air defences, as in the plan's operations.</summary>
        public string TargetId;
        public MapPoint Position;
        public int Wanted;
        /// <summary>AirUnit ids on it.</summary>
        public List<string> Aircraft = new List<string>();
        /// <summary>Unit ids it is to hit, or for Sead to jam.</summary>
        public List<string> Members = new List<string>();

        public string Key { get { return Kind + ":" + TargetId; } }
    }

    /// <summary>One aircraft to put up.</summary>
    public class AirSpawn
    {
        public string MissionKey;
        public string Type;
        public string Loadout;
    }

    public class AirPlan
    {
        /// <summary>The most important first.</summary>
        public List<AirMission> Missions = new List<AirMission>();
        /// <summary>The first first; only as many as the limit and the stock allow.</summary>
        public List<AirSpawn> Spawns = new List<AirSpawn>();
        /// <summary>Tasks for players: Cap, Sead and Nuke.</summary>
        public List<Operation> Tasks = new List<Operation>();
    }
}
