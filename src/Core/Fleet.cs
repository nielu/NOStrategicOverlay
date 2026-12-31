using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>A warship of ours that may be placed. Reach and distances in metres.</summary>
    public class Warship
    {
        public string Id;
        public MapPoint Position;
        /// <summary>What it is worth, to tell which ship is the stronger.</summary>
        public float Power;
        /// <summary>Of its weapons against what is on the surface, those that reach over the horizon left out.</summary>
        public float Reach;
        /// <summary>Ships of one class can sail the same water; the id where there is no class.</summary>
        public string Class;
    }

    /// <summary>A destination a ship was given, as the game remembers it.</summary>
    public struct ShipCommand
    {
        /// <summary>Tells one from the next.</summary>
        public float Time;
        public MapPoint To;
        public bool Player;
    }

    /// <summary>
    /// Whose a warship is by the orders it has had. A ship a player has ordered is the player's for the rest
    /// of the mission. Anyone else's order, the mission's for one, holds until the ship has been there.
    /// </summary>
    public class CommandClaims
    {
        private readonly HashSet<string> players = new HashSet<string>();
        private readonly Dictionary<string, float> reached = new Dictionary<string, float>();

        public void Ordered(string id)
        {
            players.Add(id);
        }

        /// <param name="last">The last order the game has for the ship, or null.</param>
        /// <param name="ours">The last destination we gave it, or null.</param>
        /// <param name="reach">This near an order's destination a ship has been there (metres).</param>
        public bool Claimed(string id, ShipCommand? last, MapPoint ship, MapPoint? ours, float reach)
        {
            if (last.HasValue && last.Value.Player)
                players.Add(id);
            if (players.Contains(id))
                return true;
            if (!last.HasValue || (ours.HasValue && Route.Straight(last.Value.To, ours.Value).Metres <= 50f))
                return false;
            float time;
            if (reached.TryGetValue(id, out time) && time == last.Value.Time)
                return false;
            if (Route.Straight(ship, last.Value.To).Metres > reach)
                return true;
            reached[id] = last.Value.Time;
            return false;
        }
    }

    /// <summary>A known enemy that can hit a ship: where it was last seen.</summary>
    public class SeaThreat
    {
        public MapPoint Position;
        public float Reach;
        public float Power;
        public bool Ship;
    }

    public class FleetPicture
    {
        public List<Warship> Ships = new List<Warship>();
        public List<SeaThreat> Threats = new List<SeaThreat>();
        /// <summary>Own places under threat, the most urgent first.</summary>
        public List<MapPoint> Defend = new List<MapPoint>();
        /// <summary>The main attack's target, or null.</summary>
        public MapPoint? Attack;
        /// <summary>Whether a ship may lie there.</summary>
        public Func<string, MapPoint, bool> Water;
        /// <summary>Whether a ship can sail straight from one point to the other.</summary>
        public Func<string, MapPoint, MapPoint, bool> Route;
        /// <summary>Whether the guns of an enemy ashore could be laid on a point; null if they always can.</summary>
        public Func<SeaThreat, MapPoint, bool> Sight;
    }

    /// <summary>Where one warship is to be.</summary>
    public class Station
    {
        public string Id;
        public MapPoint At;
        public MapPoint Target;
        public bool Defending;
    }

    /// <summary>
    /// Where one side's idle warships go: one to each own place under threat that it can cover, the others to
    /// support the main attack, or else to the threatened places too. A ship without a station is left to
    /// the game. Stations are reached over water, straight or by way of turning points on a grid. Keep one
    /// per side and mission.
    /// </summary>
    public class Fleet
    {
        /// <summary>Directions from the target that are looked at.</summary>
        private const int Bearings = 24;
        /// <summary>Of the standoff: nearer or farther than this a ship is moved.</summary>
        private const float Nearest = 0.75f;
        private const float Farthest = 1.35f;
        /// <summary>Of the reach: the farthest a ship stands, so that the target stays within it.</summary>
        private const float Within = 0.95f;
        /// <summary>Between the points of a route that are checked for enemies (metres).</summary>
        private const float Sample = 500f;
        /// <summary>Turning points tried in the search for one way.</summary>
        private const int MaxTurns = 3000;
        /// <summary>Looks remembered before they are all forgotten.</summary>
        private const int MaxSeen = 200000;

        private readonly PlannerOptions options;
        private Dictionary<string, MapPoint> last = new Dictionary<string, MapPoint>();
        /// <summary>What was found where, kept as the ground does not change.</summary>
        private readonly Dictionary<Look, bool> seen = new Dictionary<Look, bool>();
        private FleetPicture picture;
        private List<SeaThreat> threats;
        private int checks;

        /// <summary>A place, or the way between two, as ships of one class find it.</summary>
        private struct Look : IEquatable<Look>
        {
            private readonly string kind;
            private readonly int fromX, fromZ, toX, toZ;

            public Look(string kind, MapPoint from, MapPoint to)
            {
                this.kind = kind;
                fromX = (int)Math.Round(from.X);
                fromZ = (int)Math.Round(from.Z);
                toX = (int)Math.Round(to.X);
                toZ = (int)Math.Round(to.Z);
            }

            public bool Equals(Look other)
            {
                return fromX == other.fromX && fromZ == other.fromZ && toX == other.toX && toZ == other.toZ
                    && kind == other.kind;
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (((fromX * 397 ^ fromZ) * 397 ^ toX) * 397 ^ toZ) * 397 ^ kind.GetHashCode();
                }
            }
        }

        public Fleet(PlannerOptions options)
        {
            this.options = options;
        }

        /// <summary>Longer reaches of guns ashore are not stayed out of (metres).</summary>
        public float CoastReach { get { return options.ShipCoastReach; } }

        /// <summary>
        /// How a warship's order is watched: see GroundOrders. Only getting nearer is progress, as a ship that
        /// sails the wrong way also moves, and one destination from anyone else ends the order.
        /// </summary>
        public static OrderOptions Orders()
        {
            return new OrderOptions
            {
                ReissueDistance = 500f, ArriveRadius = 500f, StuckSeconds = 240f, Wandered = float.MaxValue,
                MaxReplaced = 1, PlayerArriveRadius = 500f
            };
        }

        public List<Station> Plan(FleetPicture picture)
        {
            this.picture = picture;
            checks = options.ShipChecks;
            if (seen.Count > MaxSeen)
                seen.Clear();
            var free = picture.Ships
                .Where(s => s.Id != null && Sane.Point(s.Position) && Sane.Number(s.Power) && Sane.Number(s.Reach)
                    && s.Reach > 0f)
                .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            threats = picture.Threats
                .Where(t => Sane.Point(t.Position) && Sane.Number(t.Reach) && Sane.Number(t.Power) && t.Reach > 0f)
                .ToList();
            var places = picture.Defend.Where(Sane.Point).ToList();
            var stations = new List<Station>();

            foreach (var place in places)
            {
                foreach (var ship in free.OrderBy(s => Distance(s.Position, place)).ToList())
                {
                    if (!Add(stations, ship, place, true))
                        continue;
                    free.Remove(ship);
                    break;
                }
            }
            foreach (var ship in free)
            {
                if (picture.Attack.HasValue && Sane.Point(picture.Attack.Value)
                    && Add(stations, ship, picture.Attack.Value, false))
                    continue;
                foreach (var place in places.OrderBy(p => Distance(ship.Position, p)))
                {
                    if (Add(stations, ship, place, true))
                        break;
                }
            }
            last = stations.ToDictionary(s => s.Id, s => s.At);
            return stations.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// The way for a ship of the last plan from where it now is to a station: the turning points and the
        /// station itself. Null if none is known. It is looked for in the water and among the enemies of that
        /// plan.
        /// </summary>
        public List<MapPoint> Course(string id, MapPoint from, MapPoint to)
        {
            var known = picture == null ? null : picture.Ships.FirstOrDefault(s => s.Id == id);
            if (known == null || !Sane.Point(from) || !Sane.Point(to))
                return null;
            var ship = new Warship
            {
                Id = id, Class = known.Class, Position = from, Power = known.Power, Reach = known.Reach
            };
            if (Passes(ship, from, to) && picture.Route(id, from, to))
                return new List<MapPoint> { to };
            checks = MaxSeen;
            var way = Way(ship, new List<MapPoint> { to });
            if (way == null)
                return null;

            // Straight on past every turning point that is not needed.
            var course = new List<MapPoint>();
            var at = from;
            for (var i = 0; i < way.Count; i++)
            {
                if (i + 1 < way.Count && Passes(ship, at, way[i + 1]) && picture.Route(id, at, way[i + 1]))
                    continue;
                course.Add(at = way[i]);
            }
            return course;
        }

        private bool Add(List<Station> stations, Warship ship, MapPoint target, bool defending)
        {
            var at = Find(ship, target, stations);
            if (!at.HasValue)
                return false;
            stations.Add(new Station { Id = ship.Id, At = at.Value, Target = target, Defending = defending });
            return true;
        }

        private MapPoint? Find(Warship ship, MapPoint target, List<Station> taken)
        {
            var limit = ship.Reach * Within;
            var standoff = Math.Min(
                Math.Min(ship.Reach * options.ShipStandoffShare, options.ShipStandoff) * options.ShipCaution,
                limit);
            var near = standoff * Nearest;
            var far = Math.Min(standoff * Farthest, limit);
            Func<MapPoint, bool> good = p =>
            {
                var distance = Distance(p, target);
                return distance >= near && distance <= far
                    && !taken.Any(s => Distance(s.At, p) < options.ShipSpacing)
                    && !threats.Any(t => Covers(t, ship, p))
                    && picture.Water(ship.Id, p);
            };

            // Where it was sent, or where it is, if that will do.
            MapPoint before;
            if (last.TryGetValue(ship.Id, out before) && good(before))
                return before;
            if (good(ship.Position))
                return ship.Position;

            // The standoff itself first, then a bit farther and a bit nearer.
            var goals = new List<MapPoint>();
            foreach (var factor in new[] { 1f, 1.2f, 0.8f, Farthest })
            {
                var radius = Math.Min(standoff * factor, limit);
                var points = Enumerable.Range(0, Bearings)
                    .Select(i => i * 2.0 * Math.PI / Bearings)
                    .Select(a => new MapPoint(
                        target.X + radius * (float)Math.Cos(a), target.Z + radius * (float)Math.Sin(a)))
                    .OrderBy(p => Distance(p, ship.Position));
                foreach (var point in points)
                {
                    if (Distance(point, ship.Position) < options.ShipLeg || !good(point))
                        continue;
                    if (Passes(ship, ship.Position, point) && picture.Route(ship.Id, ship.Position, point))
                        return point;
                    goals.Add(point);
                }
            }
            // None straight ahead: round the land to whichever is nearest by water.
            var way = goals.Count == 0 ? null : Way(ship, goals);
            return way == null ? (MapPoint?)null : way[way.Count - 1];
        }

        /// <summary>
        /// Turning points on the grid and then one of the goals, each leg of it over water and clear of the
        /// enemy, or null. The search is by the length sailed and what is left to sail (A*).
        /// </summary>
        private List<MapPoint> Way(Warship ship, List<MapPoint> goals)
        {
            var step = options.ShipGrid;
            var kind = ship.Class ?? ship.Id;
            var open = new SortedSet<Tuple<float, int>>();
            var turns = new List<MapPoint>();
            var sailed = new List<float>();
            var parent = new List<int>();
            var index = new Dictionary<Tuple<int, int>, int>();
            var done = new HashSet<int>();

            Action<int, int, int> visit = (x, z, from) =>
            {
                var at = new MapPoint(x * step, z * step);
                var origin = from < 0 ? ship.Position : turns[from];
                var length = (from < 0 ? 0f : sailed[from]) + Distance(origin, at);
                var key = Tuple.Create(x, z);
                int known;
                var listed = index.TryGetValue(key, out known);
                if ((listed && (done.Contains(known) || sailed[known] <= length))
                    || !Passes(ship, origin, at)
                    || !Remembered(new Look(kind, at, at), () => picture.Water(ship.Id, at))
                    // From the ship itself the way is new every time, and there are only a few such.
                    || !(from < 0 ? picture.Route(ship.Id, origin, at)
                        : Remembered(new Look(kind, origin, at), () => picture.Route(ship.Id, origin, at))))
                    return;
                var left = goals.Min(g => Distance(at, g));
                if (listed)
                    open.Remove(Tuple.Create(sailed[known] + left, known));
                else
                {
                    known = turns.Count;
                    index.Add(key, known);
                    turns.Add(at);
                    sailed.Add(0f);
                    parent.Add(-1);
                }
                sailed[known] = length;
                parent[known] = from;
                open.Add(Tuple.Create(length + left, known));
            };

            var centreX = (int)Math.Round(ship.Position.X / step);
            var centreZ = (int)Math.Round(ship.Position.Z / step);
            for (var x = -1; x <= 1; x++)
                for (var z = -1; z <= 1; z++)
                    visit(centreX + x, centreZ + z, -1);

            // With nothing left to spend, the search still goes over what has been looked at.
            while (open.Count > 0 && done.Count < MaxTurns)
            {
                var next = open.Min;
                open.Remove(next);
                var here = next.Item2;
                done.Add(here);
                var at = turns[here];
                foreach (var goal in goals.Where(g => Distance(at, g) <= 2f * step).OrderBy(g => Distance(at, g)))
                {
                    if (!Passes(ship, at, goal)
                        || !Remembered(new Look(kind, at, goal), () => picture.Route(ship.Id, at, goal)))
                        continue;
                    var way = new List<MapPoint> { goal };
                    for (var i = here; i >= 0; i = parent[i])
                        way.Add(turns[i]);
                    way.Reverse();
                    return way;
                }
                var gridX = (int)Math.Round(at.X / step);
                var gridZ = (int)Math.Round(at.Z / step);
                for (var x = -1; x <= 1; x++)
                    for (var z = -1; z <= 1; z++)
                        if (x != 0 || z != 0)
                            visit(gridX + x, gridZ + z, here);
            }
            return null;
        }

        /// <summary>
        /// What a place or a leg was found to be. A new one is looked at if the plan has a look left to spend,
        /// and else counts as no way this time.
        /// </summary>
        private bool Remembered(Look key, Func<bool> look)
        {
            bool found;
            if (seen.TryGetValue(key, out found))
                return found;
            if (checks <= 0)
                return false;
            checks--;
            return seen[key] = look();
        }

        /// <summary>Whether the straight way there enters no reach that the ship is not in already.</summary>
        private bool Passes(Warship ship, MapPoint from, MapPoint to)
        {
            var ahead = threats.Where(t => !Covers(t, ship, ship.Position)).ToList();
            var steps = (int)Math.Ceiling(Distance(from, to) / Sample);
            for (var i = 1; i <= steps; i++)
            {
                var share = (float)i / steps;
                var point = new MapPoint(from.X + (to.X - from.X) * share, from.Z + (to.Z - from.Z) * share);
                if (ahead.Any(t => Covers(t, ship, point)))
                    return false;
            }
            return true;
        }

        /// <summary>A ship no stronger than ours is no reason to keep away; guns ashore always are.</summary>
        private bool Covers(SeaThreat threat, Warship ship, MapPoint point)
        {
            if (threat.Ship && threat.Power <= ship.Power)
                return false;
            var reach = Math.Min(threat.Reach, threat.Ship ? options.ShipSeaReach : options.ShipCoastReach);
            return Distance(threat.Position, point) <= reach + options.ShipMargin * options.ShipCaution
                && (threat.Ship || picture.Sight == null || picture.Sight(threat, point));
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return NOStrategicOverlay.Core.Route.Straight(a, b).Metres;
        }
    }
}
