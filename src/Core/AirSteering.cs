using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// Which of one side's AI aircraft are under the commander's direction, and on what. An aircraft that is
    /// not named here flies as the game likes. One per side and mission.
    /// </summary>
    public class AirDirector
    {
        private List<AirMission> missions = new List<AirMission>();
        /// <summary>Aircraft there were when the plan was made: what it left off a mission stays off.</summary>
        private HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
        private float takenAt;
        private float planLife;

        /// <param name="life">Seconds the plan stands without a newer one.</param>
        public void Take(AirPlan plan, IEnumerable<string> flying, float now, float life)
        {
            missions = plan.Missions.ToList();
            known = new HashSet<string>(flying, StringComparer.Ordinal);
            takenAt = now;
            planLife = life;
        }

        public void Cancel()
        {
            missions.Clear();
        }

        /// <summary>Aircraft id to the mission it is to fly, now.</summary>
        public Dictionary<string, AirMission> Directions(
            IList<AirUnit> flying, float now, Func<string, bool> destroyed)
        {
            var directed = new Dictionary<string, AirMission>(StringComparer.Ordinal);
            if (now - takenAt > planLife)
                return directed;
            var able = flying.Where(u => !u.Spent && (u.Can & AirCapability.Nuclear) == 0).ToList();
            // The game's own transport pilots pick where supplies and repairs go.
            foreach (var mission in missions.Where(m => !AirChooser.Supports(m.Kind)))
            {
                if (mission.Members.Count > 0 && mission.Members.All(destroyed))
                    continue;
                var count = 0;
                foreach (var unit in able.Where(u => mission.Aircraft.Contains(u.Id)))
                {
                    directed[unit.Id] = mission;
                    count++;
                }
                // Put up for it since the plan was made.
                foreach (var unit in able.Where(u => u.SpawnedFor == mission.Key && !known.Contains(u.Id)))
                {
                    if (count >= mission.Wanted)
                        break;
                    directed[unit.Id] = mission;
                    count++;
                }
            }
            return directed;
        }
    }

    /// <summary>The target the game has just picked for a directed aircraft.</summary>
    public struct AirPick
    {
        public bool Any;
        /// <summary>An aircraft or a missile.</summary>
        public bool Air;
        /// <summary>One of the mission's own targets.</summary>
        public bool OfMission;
        /// <summary>Metres from the aircraft, and from the mission's place.</summary>
        public float Distance;
        public float FromPoint;
    }

    public enum AirSteering
    {
        /// <summary>What the game picked stands.</summary>
        Game,
        /// <summary>The mission's target instead.</summary>
        Mission,
        /// <summary>No target: on to the mission's place.</summary>
        Clear
    }

    public static class AirSteer
    {
        /// <summary>Aircraft and missiles this near are fought whatever the mission (metres).</summary>
        public const float SelfDefence = 15000f;
        /// <summary>Anything this near the aircraft, or the objective, is part of the fight.</summary>
        public const float Contact = 10000f;
        /// <summary>How far around what it covers air cover goes after aircraft.</summary>
        public const float CoverReach = 30000f;

        /// <param name="missionTarget">One of the mission's targets can be attacked, or jammed, now.</param>
        public static AirSteering Choose(AirMissionKind kind, AirPick pick, bool missionTarget)
        {
            // A transport's targets are only for its own defence.
            if (kind == AirMissionKind.Transport)
                return AirSteering.Game;
            if (pick.Any && pick.Air
                && (pick.Distance <= SelfDefence || (kind == AirMissionKind.Cap && pick.FromPoint <= CoverReach)))
                return AirSteering.Game;
            if (missionTarget)
            {
                // Jamming takes a weapon the game would not choose.
                return pick.Any && pick.OfMission && kind != AirMissionKind.Sead
                    ? AirSteering.Game : AirSteering.Mission;
            }
            if (!pick.Any || pick.Distance <= Contact)
                return AirSteering.Game;
            var attack = kind == AirMissionKind.Strike || kind == AirMissionKind.Dead;
            return attack && pick.FromPoint <= Contact ? AirSteering.Game : AirSteering.Clear;
        }
    }
}
