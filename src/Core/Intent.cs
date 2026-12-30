using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>An operation's target or assembly point, as the recording shows it.</summary>
    public class IntentMarker
    {
        public string Key;
        public string Side;
        public string Label;
        public MapPoint Position;
        public bool Assembly;
        /// <summary>The key of the marker a line goes to, or null.</summary>
        public string LineTo;
    }

    /// <summary>What the commanders mean to do, in short words for the game's Tacview recording.</summary>
    public static class Intent
    {
        public static List<IntentMarker> Markers(string side, Plan plan, Func<string, string> name)
        {
            var markers = new List<IntentMarker>();
            foreach (var operation in plan.Operations)
            {
                var what = What(operation, name);
                var key = side + "/" + operation.Key;
                markers.Add(new IntentMarker
                {
                    Key = key, Side = side, Position = operation.Position,
                    Label = what + " " + PlanView.State(operation)
                });
                // As on the map: not once the group has set off.
                if (operation.Assembly.HasValue
                    && (operation.Phase == Phase.Gather || operation.Phase == Phase.Recon
                        || operation.Phase == Phase.Suppress || operation.Phase == Phase.Prepare))
                {
                    markers.Add(new IntentMarker
                    {
                        Key = key + "/assembly", Side = side, Position = operation.Assembly.Value,
                        Label = "ASSEMBLY " + what, Assembly = true, LineTo = key
                    });
                }
            }
            return markers;
        }

        /// <summary>For a vehicle under orders.</summary>
        public static string VehicleLabel(Plan plan, string id, Func<string, string> name)
        {
            var operation = plan.Operations.FirstOrDefault(o => o.Units.Contains(id));
            if (operation != null)
                return What(operation, name);
            foreach (var garrison in plan.Garrisons)
            {
                if (garrison.Value.Contains(id))
                    return "GARRISON " + name(garrison.Key);
            }
            // Held, with no use for it: on its way to the nearest own base.
            return "PARK";
        }

        public static string ArtilleryLabel(Plan plan, Func<string, string> name)
        {
            return plan.MainAttack == null ? "ARTILLERY" : "ARTILLERY " + name(plan.MainAttack.TargetId);
        }

        public static string AircraftLabel(AirMissionKind kind, string targetId, Func<string, string> name)
        {
            return kind.ToString().ToUpperInvariant() + " " + name(targetId);
        }

        internal static string What(Operation operation, Func<string, string> name)
        {
            return PlanView.Label(operation.Kind) + " " + name(operation.TargetId);
        }
    }

    public enum IntentAct { Remove, Create, Move, Label, Line, UnitLabel }

    public class IntentAction
    {
        public IntentAct Act;
        /// <summary>The marker's, or for UnitLabel the unit's.</summary>
        public string Key;
        /// <summary>For Create and Move.</summary>
        public IntentMarker Marker;
        /// <summary>The label, or for Line the key it goes to; null clears.</summary>
        public string Text;
    }

    /// <summary>What has been written to the current recording, and what is to be written next.</summary>
    public class IntentBoard
    {
        /// <summary>A marker is not moved for less than this (metres).</summary>
        private const float Moved = 1f;

        private readonly Dictionary<string, IntentMarker> markers = new Dictionary<string, IntentMarker>();
        private readonly Dictionary<string, string> units = new Dictionary<string, string>();
        private string recording;

        /// <param name="current">What tells this recording from any other; null if there is none.</param>
        /// <param name="wanted">All the markers there are to be.</param>
        /// <param name="labels">Unit id to label: all that are to have one.</param>
        public List<IntentAction> Update(
            string current, IList<IntentMarker> wanted, IDictionary<string, string> labels)
        {
            if (current != recording)
            {
                recording = current;
                markers.Clear();
                units.Clear();
            }
            var actions = new List<IntentAction>();
            if (current == null)
                return actions;

            var keys = new HashSet<string>(wanted.Select(m => m.Key));
            foreach (var key in markers.Keys.Where(k => !keys.Contains(k)).ToList())
            {
                markers.Remove(key);
                actions.Add(new IntentAction { Act = IntentAct.Remove, Key = key });
            }

            var lines = new List<IntentAction>();
            foreach (var marker in wanted)
            {
                IntentMarker shown;
                var existed = markers.TryGetValue(marker.Key, out shown);
                if (!existed)
                {
                    actions.Add(new IntentAction
                    {
                        Act = IntentAct.Create, Key = marker.Key, Marker = marker, Text = marker.Label
                    });
                }
                else
                {
                    if (shown.Label != marker.Label)
                        actions.Add(new IntentAction { Act = IntentAct.Label, Key = marker.Key, Text = marker.Label });
                    if (Route.Straight(shown.Position, marker.Position).Metres > Moved)
                        actions.Add(new IntentAction { Act = IntentAct.Move, Key = marker.Key, Marker = marker });
                    else
                        marker.Position = shown.Position;
                }
                var line = marker.LineTo != null && keys.Contains(marker.LineTo) ? marker.LineTo : null;
                if (line != (existed ? shown.LineTo : null))
                    lines.Add(new IntentAction { Act = IntentAct.Line, Key = marker.Key, Text = line });
                markers[marker.Key] = new IntentMarker
                {
                    Key = marker.Key, Label = marker.Label, Position = marker.Position, LineTo = line
                };
            }
            actions.AddRange(lines);

            foreach (var id in units.Keys.Where(k => !labels.ContainsKey(k)).ToList())
            {
                units.Remove(id);
                actions.Add(new IntentAction { Act = IntentAct.UnitLabel, Key = id });
            }
            foreach (var pair in labels)
            {
                string label;
                if (units.TryGetValue(pair.Key, out label) && label == pair.Value)
                    continue;
                units[pair.Key] = pair.Value;
                actions.Add(new IntentAction { Act = IntentAct.UnitLabel, Key = pair.Key, Text = pair.Value });
            }
            return actions;
        }
    }

    /// <summary>The moments worth a bookmark on the recording's timeline.</summary>
    public class IntentBookmarks
    {
        private class Seen
        {
            /// <summary>What a commander starts at.</summary>
            public Stance Stance = Stance.Hold;
            public string Main;
        }

        private readonly Dictionary<string, Seen> sides = new Dictionary<string, Seen>();

        public List<string> Changes(string side, Plan plan, Func<string, string> name)
        {
            Seen seen;
            if (!sides.TryGetValue(side, out seen))
                sides.Add(side, seen = new Seen());
            var marks = new List<string>();
            if (plan.Stance != seen.Stance)
            {
                seen.Stance = plan.Stance;
                marks.Add(Text(side + " stance " + PlanView.Label(plan.Stance)));
            }
            if (plan.MainAttack != null)
            {
                if (plan.MainAttack.Key != seen.Main)
                {
                    seen.Main = plan.MainAttack.Key;
                    marks.Add(Text(side + " " + Intent.What(plan.MainAttack, name)));
                }
            }
            else if (seen.Main != null)
            {
                if (plan.Decisions.Any(d => d.GivenUp && d.Kind + ":" + d.TargetId == seen.Main))
                {
                    seen.Main = null;
                    marks.Add(Text(side + " attack called off"));
                }
                // One that still stands is only waiting; one that is gone has ended, as by succeeding.
                else if (!plan.Paused.Any(o => o.Key == seen.Main))
                {
                    seen.Main = null;
                }
            }
            return marks;
        }

        public static string Done(string side, TaskType type, string name)
        {
            return Text(side + " DONE " + BoardDisplay.Label(type) + " " + name);
        }

        public void Clear()
        {
            sides.Clear();
        }

        /// <summary>An event's fields are separated by '|', which the game's writer does not escape.</summary>
        private static string Text(string text)
        {
            return text.Replace('|', '/');
        }
    }
}
