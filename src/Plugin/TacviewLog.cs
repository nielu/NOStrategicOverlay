using System;
using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Writes the commanders' intent into the game's own Tacview recording: markers, lines, unit labels and
    /// bookmarks. Host only, and only while the game is recording. Everything goes through the recorder's
    /// public calls, on the main thread, with the game's own time (Time.time), and markers take ids the game
    /// keeps for things that are not units. What is to be written is decided in Core.Intent. Nothing thrown
    /// here gets out.
    /// </summary>
    internal class TacviewLog
    {
        private const string Tag = "[tacview] ";

        private readonly IntentBoard board = new IntentBoard();
        private readonly IntentBookmarks bookmarks = new IntentBookmarks();
        /// <summary>Marker key to its object in the recording.</summary>
        private readonly Dictionary<string, PersistentID> ids = new Dictionary<string, PersistentID>();
        /// <summary>The units that have a label, by their id in the recording.</summary>
        private readonly Dictionary<string, Unit> labelled = new Dictionary<string, Unit>();
        private readonly HashSet<string> errors = new HashSet<string>();
        private string recording;

        /// <summary>Brings the recording up to date with the sides' plans and who is under orders.</summary>
        public void Update(IList<AdvisorHost.Side> sides, Func<string, string> name)
        {
            try
            {
                var current = Current();
                if (current == null)
                {
                    Clear();
                    return;
                }
                var markers = new List<IntentMarker>();
                var labels = new Dictionary<string, string>();
                var units = new Dictionary<string, Unit>();
                // Turned off: nothing is wanted, so what was written is taken back.
                foreach (var side in Plugin.CommanderTacview.Value ? sides : new AdvisorHost.Side[0])
                {
                    if (side.Hq == null || side.Plan == null)
                        continue;
                    foreach (var marker in Intent.Markers(side.Name, side.Plan, name))
                    {
                        if (!float.IsNaN(marker.Position.X) && !float.IsNaN(marker.Position.Z))
                            markers.Add(marker);
                    }
                    Action<Unit, string> label = (unit, text) =>
                    {
                        if (unit == null || unit.disabled || !unit.persistentID.IsValid)
                            return;
                        var key = unit.persistentID.ToString();
                        labels[key] = text;
                        units[key] = unit;
                    };
                    foreach (var vehicle in ArtilleryOrders.Under(side.Orders))
                        label(vehicle, Intent.ArtilleryLabel(side.Plan, name));
                    foreach (var pair in side.Orders.UnderOrders())
                        label(pair.Value, Intent.VehicleLabel(side.Plan, pair.Key, name));
                    AirPilots.Under(side.Air, (aircraft, kind, target) =>
                        label(aircraft, Intent.AircraftLabel(kind, target, name)));
                }
                Write(current, markers, labels, units);
            }
            catch (Exception e)
            {
                Fail("update", e);
            }
        }

        /// <summary>A side's new plan.</summary>
        public void Planned(string side, Plan plan, Func<string, string> name)
        {
            try
            {
                // Followed while not recording too, so that a recording started later gets changes only.
                Bookmark(bookmarks.Changes(side, plan, name));
            }
            catch (Exception e)
            {
                Fail("bookmark", e);
            }
        }

        public void Completed(string side, BoardTask task)
        {
            try
            {
                Bookmark(new[] { IntentBookmarks.Done(side, task.Type, task.Name) });
            }
            catch (Exception e)
            {
                Fail("bookmark", e);
            }
        }

        /// <summary>The mission is over, or nothing is to be shown: takes back what is in the recording.</summary>
        public void Forget()
        {
            bookmarks.Clear();
            Clear();
        }

        private void Clear()
        {
            try
            {
                if (recording == null)
                    return;
                // Still the same recording: its markers and labels are removed.
                if (Current() == recording)
                {
                    Write(recording, new List<IntentMarker>(), new Dictionary<string, string>(),
                        new Dictionary<string, Unit>());
                }
                Write(null, new List<IntentMarker>(), new Dictionary<string, string>(),
                    new Dictionary<string, Unit>());
            }
            catch (Exception e)
            {
                Fail("clear", e);
            }
        }

        /// <summary>What tells the recording being made from any other; null if there is none of ours.</summary>
        private static string Current()
        {
            if (!GameReader.IsHost || !ACMITelemetryManager.IsRecording)
                return null;
            return ACMITelemetryManager.RecordingStartTime.ToString("R") + " "
                + ACMITelemetryManager.CurrentRecordingPath;
        }

        private void Bookmark(IEnumerable<string> marks)
        {
            if (!Plugin.CommanderTacview.Value || Current() == null)
                return;
            foreach (var mark in marks)
                ACMITelemetryManager.LogBookmark(Time.time, mark);
        }

        private void Write(
            string current, List<IntentMarker> markers, Dictionary<string, string> labels,
            Dictionary<string, Unit> units)
        {
            if (current != recording)
            {
                recording = current;
                ids.Clear();
                labelled.Clear();
            }
            foreach (var action in board.Update(current, markers, labels))
            {
                try
                {
                    if (action.Act == IntentAct.UnitLabel)
                        Label(action, units);
                    else
                        Mark(action);
                }
                catch (Exception e)
                {
                    Fail(action.Act.ToString(), e);
                }
            }
        }

        private void Label(IntentAction action, Dictionary<string, Unit> units)
        {
            Unit unit;
            if (action.Text != null)
            {
                unit = units[action.Key];
                labelled[action.Key] = unit;
            }
            else
            {
                if (!labelled.TryGetValue(action.Key, out unit))
                    return;
                labelled.Remove(action.Key);
                // The game has removed a destroyed one: writing to it would bring it back.
                if (unit == null || unit.disabled)
                    return;
            }
            Text(unit.persistentID, action.Text);
        }

        private void Mark(IntentAction action)
        {
            var time = Time.time;
            PersistentID id;
            if (action.Act == IntentAct.Create)
            {
                id = ACMITelemetryManager.GetNextTransientId();
                ids[action.Key] = id;
                var marker = action.Marker;
                var at = AirPilots.OnGround(marker.Position);
                var geo = ACMITelemetryManager.CartesianToGeodetic(at.x, at.z);
                ACMITelemetryManager.LogObjectCreation(
                    id, marker.Assembly ? "Commander assembly" : "Commander target", "Navaid+Static+Waypoint",
                    Colour(marker.Side), time, geo.lon, geo.lat, at.y, 0f, 0f, 0f, at.x, at.z, 0f);
                Text(id, action.Text);
                return;
            }
            if (!ids.TryGetValue(action.Key, out id))
                return;
            switch (action.Act)
            {
                case IntentAct.Remove:
                    ids.Remove(action.Key);
                    // So that Tacview does not take it for something destroyed.
                    ACMITelemetryManager.LogLeftArea(time, id);
                    ACMITelemetryManager.LogObjectDestruction(id, time);
                    break;
                case IntentAct.Move:
                    var at = AirPilots.OnGround(action.Marker.Position);
                    var geo = ACMITelemetryManager.CartesianToGeodetic(at.x, at.z);
                    ACMITelemetryManager.LogObjectTransform(
                        id, time, geo.lon, geo.lat, at.y, 0f, 0f, 0f, at.x, at.z, 0f);
                    break;
                case IntentAct.Label:
                    Text(id, action.Text);
                    break;
                case IntentAct.Line:
                    var target = default(PersistentID);
                    var drawn = action.Text != null && ids.TryGetValue(action.Text, out target);
                    ACMITelemetryManager.LogTargetLock(id, time, AcmiStringTable.PropLockedTarget, target);
                    ACMITelemetryManager.LogObjectProperty(
                        id, time, AcmiStringTable.PropLockedTargetMode, drawn ? 1f : 0f);
                    break;
            }
        }

        /// <summary>Sets an object's label, or with null removes it.</summary>
        private static void Text(PersistentID id, string label)
        {
            // Typed, or a token would be written as a number. The token of "" writes an empty value.
            ushort property = AcmiStringTable.GetOrAddToken("Label");
            ushort value = AcmiStringTable.GetOrAddToken(label);
            ACMITelemetryManager.LogObjectProperty(id, Time.time, property, value);
        }

        /// <summary>The game's own colours for the sides' units.</summary>
        private static string Colour(string side)
        {
            switch (side)
            {
                case "Boscali": return "Violet";
                case "Primeva": return "Orange";
                default: return "Grey";
            }
        }

        private void Fail(string where, Exception e)
        {
            if (errors.Add(where + ": " + e.Message))
                Plugin.Log.LogError(Tag + where + " failed: " + e);
        }
    }
}
