using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The AI aircraft under a commander's direction, on the host, and what the patches in AirPilotPatches do
    /// for them. An aircraft that is not in the table flies as the game likes, so letting one go is taking it
    /// out. Nothing here ever orders a player's aircraft.
    /// </summary>
    internal static partial class AirPilots
    {
        private const string Tag = "[air] ";
        /// <summary>A direction not renewed in this long is dead, whatever stopped the renewing.</summary>
        private const float Held = 5f;

        private class Directed
        {
            public AirCommand Owner;
            public Aircraft Aircraft;
            public string Name;
            public string Key;
            public AirMissionKind Kind;
            public string TargetId;
            public MapPoint Place;
            public GlobalPosition Point;
            public List<Unit> Members;
            public float Until;
            /// <summary>The mission target last chosen, kept while it will do.</summary>
            public Unit Target;
            /// <summary>The game had seen an enemy, and is to think so again afterwards.</summary>
            public bool Contact;
        }

        private static readonly Dictionary<Aircraft, Directed> Table = new Dictionary<Aircraft, Directed>();
        private static readonly HashSet<string> Failed = new HashSet<string>();

        /// <summary>The patches that steer are in.</summary>
        public static bool Ready { get; private set; }

        public static bool AiFlown(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled || aircraft.Player != null || aircraft.NetworkHQ == null
                || aircraft.pilots == null || aircraft.pilots.Length == 0)
                return false;
            var pilot = aircraft.pilots[0];
            return pilot != null && !pilot.playerControlled && !(pilot.currentState is PilotPlayerState);
        }

        /// <summary>Sends an AI aircraft on a mission, or keeps it on it.</summary>
        public static void Direct(
            AirCommand owner, Aircraft aircraft, AirMission mission, UnitIndex units, float now)
        {
            if (!Ready || !AiFlown(aircraft))
                return;
            Directed directed;
            if (!Table.TryGetValue(aircraft, out directed))
            {
                directed = new Directed
                {
                    Owner = owner, Aircraft = aircraft,
                    Name = (aircraft.definition != null ? aircraft.definition.unitName : "aircraft") + " "
                        + aircraft.persistentID
                };
                Table.Add(aircraft, directed);
            }
            if (directed.Key != mission.Key || directed.Place.X != mission.Position.X
                || directed.Place.Z != mission.Position.Z)
            {
                if (directed.Key != mission.Key)
                    Plugin.Log.LogInfo(Tag + directed.Name + " takes " + mission.Key);
                directed.Key = mission.Key;
                directed.Kind = mission.Kind;
                directed.TargetId = mission.TargetId;
                directed.Place = mission.Position;
                directed.Point = OnGround(mission.Position);
                // Nothing seen before the order is to keep it from setting off.
                ForgetContact(directed);
            }
            var members = new List<Unit>();
            foreach (var id in mission.Members)
            {
                Unit unit;
                if (units.TryGet(id, out unit) && unit != null)
                    members.Add(unit);
            }
            directed.Members = members;
            directed.Until = now + Held;
        }

        /// <summary>The aircraft flies as the game likes again.</summary>
        public static void Release(Aircraft aircraft, string why)
        {
            Directed directed;
            if (ReferenceEquals(aircraft, null) || !Table.TryGetValue(aircraft, out directed))
                return;
            Table.Remove(aircraft);
            try
            {
                // Not for one that has been destroyed.
                if (aircraft == null || aircraft.disabled)
                    return;
                if (directed.Contact && AiFlown(aircraft))
                    aircraft.pilots[0].flightInfo.EnemyContact = true;
                Plugin.Log.LogInfo(Tag + "let go of " + directed.Name + " (" + directed.Key + "): " + why);
            }
            catch (Exception e)
            {
                Fail("release", e);
            }
        }

        public static void ReleaseAll(AirCommand owner, string why)
        {
            if (Table.Count == 0)
                return;
            foreach (var aircraft in Table.Values.Where(d => owner == null || d.Owner == owner)
                .Select(d => d.Aircraft).ToList())
                Release(aircraft, why);
        }

        /// <summary>Lets go of what the owner no longer has among its aircraft.</summary>
        public static void Keep(AirCommand owner, ICollection<Aircraft> alive)
        {
            if (Table.Count == 0)
                return;
            foreach (var aircraft in Table.Values.Where(d => d.Owner == owner && !alive.Contains(d.Aircraft))
                .Select(d => d.Aircraft).ToList())
                Release(aircraft, "gone");
        }

        /// <summary>The owner's aircraft under direction now, each with what it is on.</summary>
        public static void Under(AirCommand owner, Action<Aircraft, AirMissionKind, string> visit)
        {
            foreach (var directed in Table.Values)
            {
                if (directed.Owner == owner && Time.timeSinceLevelLoad <= directed.Until
                    && AiFlown(directed.Aircraft))
                    visit(directed.Aircraft, directed.Kind, directed.TargetId);
            }
        }

        /// <summary>The direction of a unit, or null: the one question every patch asks.</summary>
        private static Directed For(Unit unit)
        {
            if (Table.Count == 0)
                return null;
            var aircraft = unit as Aircraft;
            Directed directed;
            if (ReferenceEquals(aircraft, null) || !Table.TryGetValue(aircraft, out directed))
                return null;
            if (Time.timeSinceLevelLoad > directed.Until || !Plugin.AdvisorEnabled.Value
                || !Plugin.DirectAircraft.Value || !AiFlown(aircraft))
                return null;
            return directed;
        }

        private static void ForgetContact(Directed directed)
        {
            var info = directed.Aircraft.pilots[0].flightInfo;
            directed.Contact |= info.EnemyContact;
            info.EnemyContact = false;
        }

        internal static GlobalPosition OnGround(MapPoint at)
        {
            var point = new GlobalPosition(at.X, 0f, at.Z);
            RaycastHit hit;
            if (PathfindingAgent.RaycastTerrain(point, out hit))
                point = hit.point.ToGlobalPosition();
            // Over water the ray hits the sea bed.
            point.y = Mathf.Max(point.y, Datum.SeaLevel.y);
            return point;
        }

        private static void Fail(string where, Exception e)
        {
            if (Failed.Add(where))
                Plugin.Log.LogError(Tag + where + " failed, the game flies as it likes there: " + e);
        }
    }
}
