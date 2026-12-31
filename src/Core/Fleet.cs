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
    /// the game. Stations are reached in a straight line over water. Keep one per side and mission.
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

        private readonly PlannerOptions options;
        private Dictionary<string, MapPoint> last = new Dictionary<string, MapPoint>();

        public Fleet(PlannerOptions options)
        {
            this.options = options;
        }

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
            var free = picture.Ships
                .Where(s => s.Id != null && Sane.Point(s.Position) && Sane.Number(s.Power) && Sane.Number(s.Reach)
                    && s.Reach > 0f)
                .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            var threats = picture.Threats
                .Where(t => Sane.Point(t.Position) && Sane.Number(t.Reach) && Sane.Number(t.Power) && t.Reach > 0f)
                .ToList();
            var places = picture.Defend.Where(Sane.Point).ToList();
            var stations = new List<Station>();

            foreach (var place in places)
            {
                foreach (var ship in free.OrderBy(s => Distance(s.Position, place)).ToList())
                {
                    if (!Add(stations, picture, threats, ship, place, true))
                        continue;
                    free.Remove(ship);
                    break;
                }
            }
            foreach (var ship in free)
            {
                if (picture.Attack.HasValue && Sane.Point(picture.Attack.Value)
                    && Add(stations, picture, threats, ship, picture.Attack.Value, false))
                    continue;
                foreach (var place in places.OrderBy(p => Distance(ship.Position, p)))
                {
                    if (Add(stations, picture, threats, ship, place, true))
                        break;
                }
            }
            last = stations.ToDictionary(s => s.Id, s => s.At);
            return stations.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        }

        private bool Add(
            List<Station> stations, FleetPicture picture, List<SeaThreat> threats, Warship ship, MapPoint target,
            bool defending)
        {
            var at = Find(picture, threats, ship, target, stations);
            if (!at.HasValue)
                return false;
            stations.Add(new Station { Id = ship.Id, At = at.Value, Target = target, Defending = defending });
            return true;
        }

        private MapPoint? Find(
            FleetPicture picture, List<SeaThreat> threats, Warship ship, MapPoint target, List<Station> taken)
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
                    if (Distance(point, ship.Position) >= options.ShipLeg && good(point)
                        && Passes(threats, ship, point) && picture.Route(ship.Id, ship.Position, point))
                        return point;
                }
            }
            return null;
        }

        /// <summary>Whether the straight way there enters no reach that the ship is not in already.</summary>
        private bool Passes(List<SeaThreat> threats, Warship ship, MapPoint to)
        {
            var from = ship.Position;
            var ahead = threats.Where(t => !Covers(t, ship, from)).ToList();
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
            return Distance(threat.Position, point) <= reach + options.ShipMargin * options.ShipCaution;
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return NOStrategicOverlay.Core.Route.Straight(a, b).Metres;
        }
    }
}
