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
        /// <summary>Where it is under order to now, or null. That station is kept while it will do.</summary>
        public MapPoint? Ordered;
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
        /// <summary>Whether enough has been done for now, asked after each step; null if never.</summary>
        public Func<bool> Busy;
        /// <summary>
        /// The map reaches this far east and west, and north and south, of its middle; no way round land is
        /// searched beyond. Null if not known.
        /// </summary>
        public MapPoint? HalfMap;
    }

    /// <summary>Where one warship is to be.</summary>
    public class Station
    {
        public string Id;
        public MapPoint At;
        public MapPoint Target;
        public bool Defending;
        /// <summary>
        /// The turning points from where the ship was and then the station itself; null for one it is under
        /// order to already.
        /// </summary>
        public List<MapPoint> Course;
    }

    /// <summary>A plan of where warships go, made a little at a time.</summary>
    public class FleetJob
    {
        private readonly Func<bool> busy;
        private readonly IEnumerator<int> steps;
        private readonly Action stepped;

        internal FleetJob(Func<bool> busy, IEnumerator<int> steps, List<Station> stations, Action stepped)
        {
            this.busy = busy;
            this.steps = steps;
            this.stepped = stepped;
            Stations = stations;
        }

        /// <summary>Complete once Done.</summary>
        public List<Station> Stations { get; private set; }
        public bool Done { get; private set; }

        /// <summary>Carries on until the plan is made or the picture says it is busy. True once it is made.</summary>
        public bool Step()
        {
            while (!Done)
            {
                if (!steps.MoveNext())
                {
                    Done = true;
                    break;
                }
                stepped();
                if (busy != null && busy())
                    break;
            }
            return Done;
        }
    }

    /// <summary>
    /// Where one side's idle warships go: one to each own place under threat that it can cover, the others to
    /// support the main attack, or else to the threatened places too. A ship without a station is left to
    /// the game. Stations are reached over water, straight or by way of turning points on a grid. A plan is a
    /// job of many small steps, so that it can be spread over frames. Keep one per side and mission, and
    /// finish or drop one job before beginning the next.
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
        /// <summary>
        /// A longer straight run is looked at, and sailed, in pieces: one look costs casts by the metre
        /// (metres).
        /// </summary>
        private const float Piece = 30000f;
        /// <summary>Turning points tried from where one ship is, in one plan: a large map's whole.</summary>
        private const int MaxTurns = 10000;
        /// <summary>Looks remembered before they are all forgotten.</summary>
        private const int MaxSeen = 600000;
        /// <summary>The squares that enemies are sorted into, so that only those near a point are asked.</summary>
        private const float Square = 5000f;
        /// <summary>
        /// Plans after which a way that was not found is looked for again: what barred it may be gone.
        /// </summary>
        private const int Forget = 5;
        /// <summary>A ship this near to where no way was found from is not looked from again (metres).</summary>
        private const float Moved = 3000f;

        private readonly PlannerOptions options;
        /// <summary>What was found where, kept as the ground does not change.</summary>
        private readonly Dictionary<Look, bool> seen = new Dictionary<Look, bool>();
        /// <summary>By ship and target: where the ship was, and at which plan, when no way was found.</summary>
        private readonly Dictionary<string, Tuple<MapPoint, int>> nowhere =
            new Dictionary<string, Tuple<MapPoint, int>>();
        private int plans;

        // Of the job in hand.
        private FleetPicture picture;
        private readonly List<SeaThreat> threats = new List<SeaThreat>();
        private readonly Dictionary<long, List<SeaThreat>> near = new Dictionary<long, List<SeaThreat>>();
        private readonly Dictionary<string, Search> searches = new Dictionary<string, Search>();
        private readonly Dictionary<string, HashSet<SeaThreat>> about =
            new Dictionary<string, HashSet<SeaThreat>>();
        private readonly Dictionary<Look, bool> safe = new Dictionary<Look, bool>();
        private readonly Dictionary<string, string> strengths = new Dictionary<string, string>();

        /// <summary>Steps taken and enemies asked about, ever: what planning has cost.</summary>
        public long Work { get; private set; }

        /// <summary>A place, or the way between two, as ships of one kind find it.</summary>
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
                // Grid places are all multiples of one number, so they are mixed well apart.
                unchecked
                {
                    var hash = kind.GetHashCode();
                    hash = hash * 486187739 + fromX;
                    hash = hash * 486187739 + fromZ;
                    hash = hash * 486187739 + toX;
                    hash = hash * 486187739 + toZ;
                    return hash ^ (hash >> 15);
                }
            }
        }

        /// <summary>
        /// The turning points found so far from where one ship is. The way sailed to each does not depend on
        /// the target, so one search serves all of a plan's: only the order to go on in is changed.
        /// </summary>
        private class Search
        {
            public readonly List<MapPoint> At = new List<MapPoint>();
            public readonly List<float> Sailed = new List<float>();
            public readonly List<int> Parent = new List<int>();
            public readonly List<bool> Settled = new List<bool>();
            public readonly Dictionary<long, int> Index = new Dictionary<long, int>();
            /// <summary>By the way sailed and what is left to the target.</summary>
            public SortedSet<Tuple<float, int>> Open = new SortedSet<Tuple<float, int>>();
            public MapPoint Target;
            public float Far;
            public int Count;
            public bool Begun;
        }

        private class Found
        {
            public List<MapPoint> Course;
            public MapPoint? Kept;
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

        /// <summary>A plan made at once.</summary>
        public List<Station> Plan(FleetPicture picture)
        {
            var job = Begin(picture);
            while (!job.Step())
            {
            }
            return job.Stations;
        }

        /// <summary>A plan to be made step by step. The picture must stay as it is until it is made.</summary>
        public FleetJob Begin(FleetPicture picture)
        {
            var stations = new List<Station>();
            return new FleetJob(picture.Busy, Run(picture, stations).GetEnumerator(), stations, () => Work++);
        }

        private IEnumerable<int> Run(FleetPicture picture, List<Station> stations)
        {
            this.picture = picture;
            threats.Clear();
            near.Clear();
            searches.Clear();
            about.Clear();
            safe.Clear();
            strengths.Clear();
            if (seen.Count > MaxSeen)
                seen.Clear();
            var free = picture.Ships
                .Where(s => s.Id != null && Sane.Point(s.Position) && Sane.Number(s.Power) && Sane.Number(s.Reach)
                    && s.Reach > 0f)
                .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            plans++;
            foreach (var threat in picture.Threats)
            {
                if (!Sane.Point(threat.Position) || !Sane.Number(threat.Reach) || !Sane.Number(threat.Power)
                    || threat.Reach <= 0f)
                    continue;
                threats.Add(threat);
                Sort(threat);
                if (threats.Count % 25 == 0)
                    yield return 0;
            }
            var places = picture.Defend.Where(Sane.Point).ToList();

            foreach (var place in places)
            {
                foreach (var ship in free.OrderBy(s => Distance(s.Position, place)).ToList())
                {
                    var found = new Found();
                    foreach (var step in Find(ship, place, stations, found))
                        yield return step;
                    if (!Add(stations, ship, place, true, found))
                        continue;
                    free.Remove(ship);
                    break;
                }
            }
            foreach (var ship in free)
            {
                var found = new Found();
                if (picture.Attack.HasValue && Sane.Point(picture.Attack.Value))
                {
                    foreach (var step in Find(ship, picture.Attack.Value, stations, found))
                        yield return step;
                    if (Add(stations, ship, picture.Attack.Value, false, found))
                        continue;
                }
                foreach (var place in places.OrderBy(p => Distance(ship.Position, p)))
                {
                    foreach (var step in Find(ship, place, stations, found))
                        yield return step;
                    if (Add(stations, ship, place, true, found))
                        break;
                }
            }
            stations.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            // Not needed until the next plan, and large.
            searches.Clear();
            safe.Clear();
        }

        private static bool Add(List<Station> stations, Warship ship, MapPoint target, bool defending, Found found)
        {
            if (found.Course == null && !found.Kept.HasValue)
                return false;
            stations.Add(new Station
            {
                Id = ship.Id, At = found.Kept ?? found.Course[found.Course.Count - 1], Course = found.Course,
                Target = target, Defending = defending
            });
            return true;
        }

        private IEnumerable<int> Find(Warship ship, MapPoint target, List<Station> taken, Found found)
        {
            var sought = ship.Id + " " + Cell(target.X, 100f) + " " + Cell(target.Z, 100f);
            Tuple<MapPoint, int> missed;
            if (nowhere.TryGetValue(sought, out missed) && plans - missed.Item2 < Forget
                && Distance(missed.Item1, ship.Position) < Moved)
            {
                yield return 0;
                yield break;
            }
            var limit = ship.Reach * Within;
            var standoff = Math.Min(
                Math.Min(ship.Reach * options.ShipStandoffShare, options.ShipStandoff) * options.ShipCaution,
                limit);
            var closest = standoff * Nearest;
            var far = Math.Min(standoff * Farthest, limit);
            // Whether another ship's station was in the way, which the next plan may not have.
            var crowded = false;
            Func<MapPoint, bool> good = p =>
            {
                var distance = Distance(p, target);
                if (distance < closest || distance > far || Covered(ship, p, null))
                    return false;
                if (taken.Any(s => Distance(s.At, p) < options.ShipSpacing))
                {
                    crowded = true;
                    return false;
                }
                return Open(ship, p);
            };

            // Where it is under order to, or where it is, if that will do.
            if (ship.Ordered.HasValue && good(ship.Ordered.Value))
            {
                found.Kept = ship.Ordered;
                yield return 0;
                yield break;
            }
            if (good(ship.Position))
            {
                found.Course = new List<MapPoint> { ship.Position };
                yield return 0;
                yield break;
            }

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
                    var fits = Distance(point, ship.Position) >= options.ShipLeg && good(point);
                    yield return 0;
                    if (!fits)
                        continue;
                    var run = new List<MapPoint>();
                    foreach (var step in Straight(ship, ship.Position, point, run))
                        yield return step;
                    if (run.Count > 0)
                    {
                        found.Course = run;
                        yield break;
                    }
                    goals.Add(point);
                }
            }

            // None straight ahead: round the land to whichever is nearest by water.
            var way = new List<MapPoint>();
            if (goals.Count > 0)
            {
                foreach (var step in Way(ship, target, far, goals, way))
                    yield return step;
            }
            if (way.Count == 0)
            {
                if (!crowded)
                    nowhere[sought] = Tuple.Create(ship.Position, plans);
                yield return 0;
                yield break;
            }

            // Straight on past every turning point that is not needed.
            var course = new List<MapPoint>();
            var at = ship.Position;
            for (var i = 0; i < way.Count; i++)
            {
                if (i + 1 < way.Count && Distance(at, way[i + 1]) <= Piece)
                {
                    var past = Leg(ship, at, way[i + 1]);
                    yield return 0;
                    if (past)
                        continue;
                }
                course.Add(at = way[i]);
            }
            found.Course = course;
        }

        /// <summary>
        /// Puts into run the ends of the pieces of the straight way there, if every one can be sailed, a
        /// piece a step; else nothing.
        /// </summary>
        private IEnumerable<int> Straight(Warship ship, MapPoint from, MapPoint to, List<MapPoint> run)
        {
            var pieces = Math.Max(1, (int)Math.Ceiling(Distance(from, to) / Piece));
            var at = from;
            var ends = new List<MapPoint>();
            for (var i = 1; i <= pieces; i++)
            {
                var share = (float)i / pieces;
                var end = i == pieces ? to
                    : new MapPoint(from.X + (to.X - from.X) * share, from.Z + (to.Z - from.Z) * share);
                var clear = Leg(ship, at, end);
                yield return 0;
                if (!clear)
                    yield break;
                ends.Add(at = end);
            }
            run.AddRange(ends);
        }

        /// <summary>
        /// Puts into way the turning points and then one of the goals, each leg of it over water and clear of
        /// the enemy, or nothing. The goals are all within far of the target, and the turning points are
        /// searched by the way sailed and what is then left to that ring (A*).
        /// </summary>
        private IEnumerable<int> Way(
            Warship ship, MapPoint target, float far, List<MapPoint> goals, List<MapPoint> way)
        {
            var step = options.ShipGrid;
            Search search;
            if (!searches.TryGetValue(ship.Id, out search))
                searches.Add(ship.Id, search = new Search());
            if (!search.Begun)
            {
                search.Target = target;
                search.Far = far;
                var centreX = Cell(ship.Position.X + step / 2f, step);
                var centreZ = Cell(ship.Position.Z + step / 2f, step);
                for (var x = -1; x <= 1; x++)
                {
                    for (var z = -1; z <= 1; z++)
                    {
                        Visit(search, ship, centreX + x, centreZ + z, -1);
                        yield return 0;
                    }
                }
                search.Begun = true;
            }
            else if (search.Far != far || search.Target.X != target.X || search.Target.Z != target.Z)
            {
                search.Target = target;
                search.Far = far;
                var waiting = search.Open.Select(o => o.Item2).ToList();
                search.Open = new SortedSet<Tuple<float, int>>();
                for (var i = 0; i < waiting.Count; i++)
                {
                    var node = waiting[i];
                    search.Open.Add(Tuple.Create(search.Sailed[node] + Left(search, search.At[node]), node));
                    if (i % 100 == 99)
                        yield return 0;
                }
            }

            // First from the turning points that an earlier target's search has been to.
            var tried = new List<Tuple<float, int, MapPoint>>();
            foreach (var goal in goals)
            {
                var goalX = Cell(goal.X + step / 2f, step);
                var goalZ = Cell(goal.Z + step / 2f, step);
                for (var x = goalX - 2; x <= goalX + 2; x++)
                {
                    for (var z = goalZ - 2; z <= goalZ + 2; z++)
                    {
                        int node;
                        if (search.Index.TryGetValue(Key(x, z), out node) && search.Settled[node]
                            && Distance(search.At[node], goal) <= 2f * step)
                        {
                            tried.Add(Tuple.Create(
                                search.Sailed[node] + Distance(search.At[node], goal), node, goal));
                        }
                    }
                }
            }
            yield return 0;
            foreach (var option in tried.OrderBy(t => t.Item1))
            {
                var arrives = Leg(ship, search.At[option.Item2], option.Item3);
                if (arrives)
                {
                    Back(search, option.Item2, option.Item3, way);
                    yield break;
                }
                yield return 0;
            }

            while (search.Open.Count > 0 && search.Count < MaxTurns)
            {
                var next = search.Open.Min;
                search.Open.Remove(next);
                var here = next.Item2;
                search.Settled[here] = true;
                search.Count++;
                var at = search.At[here];
                var gridX = Cell(at.X + step / 2f, step);
                var gridZ = Cell(at.Z + step / 2f, step);
                // Its neighbours first: a later target must find them whether this one stops here or not.
                for (var x = -1; x <= 1; x++)
                {
                    for (var z = -1; z <= 1; z++)
                    {
                        if (x == 0 && z == 0)
                            continue;
                        Visit(search, ship, gridX + x, gridZ + z, here);
                        yield return 0;
                    }
                }
                if (Left(search, at) > 2f * step)
                    continue;
                foreach (var goal in goals.Where(g => Distance(at, g) <= 2f * step).OrderBy(g => Distance(at, g)))
                {
                    if (Leg(ship, at, goal))
                    {
                        Back(search, here, goal, way);
                        yield break;
                    }
                    yield return 0;
                }
            }
        }

        private static void Back(Search search, int node, MapPoint goal, List<MapPoint> way)
        {
            way.Add(goal);
            for (var i = node; i >= 0; i = search.Parent[i])
                way.Add(search.At[i]);
            way.Reverse();
        }

        /// <summary>No more than is left to sail from there to any goal.</summary>
        private static float Left(Search search, MapPoint at)
        {
            return Math.Max(0f, Distance(at, search.Target) - search.Far);
        }

        /// <summary>Lists a turning point, or a shorter way to one, if the leg to it can be sailed.</summary>
        private void Visit(Search search, Warship ship, int x, int z, int from)
        {
            var step = options.ShipGrid;
            var at = new MapPoint(x * step, z * step);
            var half = picture.HalfMap;
            if (half.HasValue && (Math.Abs(at.X) > half.Value.X || Math.Abs(at.Z) > half.Value.Z))
                return;
            var origin = from < 0 ? ship.Position : search.At[from];
            var length = (from < 0 ? 0f : search.Sailed[from]) + Distance(origin, at);
            var key = Key(x, z);
            int node;
            var listed = search.Index.TryGetValue(key, out node);
            if ((listed && (search.Settled[node] || search.Sailed[node] <= length)) || !Open(ship, at)
                || !Leg(ship, origin, at))
                return;
            if (listed)
                search.Open.Remove(Tuple.Create(search.Sailed[node] + Left(search, at), node));
            else
            {
                node = search.At.Count;
                search.Index.Add(key, node);
                search.At.Add(at);
                search.Sailed.Add(0f);
                search.Parent.Add(-1);
                search.Settled.Add(false);
            }
            search.Sailed[node] = length;
            search.Parent[node] = from;
            search.Open.Add(Tuple.Create(length + Left(search, at), node));
        }

        /// <summary>A leg of a way, asked of the enemy once a plan for each strength of ship.</summary>
        private bool Leg(Warship ship, MapPoint from, MapPoint to)
        {
            var clear = Passes(ship, from, to, About(ship));
            return clear && Water(new Look(Kind(ship), from, to), () => picture.Route(ship.Id, from, to));
        }

        private bool Open(Warship ship, MapPoint at)
        {
            return Water(new Look(Kind(ship), at, at), () => picture.Water(ship.Id, at));
        }

        private static string Kind(Warship ship)
        {
            return ship.Class ?? ship.Id;
        }

        /// <summary>What a place or a leg was found to be, looked at once only.</summary>
        private bool Water(Look key, Func<bool> look)
        {
            bool found;
            if (!seen.TryGetValue(key, out found))
                seen[key] = found = look();
            return found;
        }

        /// <summary>The enemies whose reach the ship is in already: no way is barred by those.</summary>
        private HashSet<SeaThreat> About(Warship ship)
        {
            HashSet<SeaThreat> found;
            if (!about.TryGetValue(ship.Id, out found))
            {
                found = new HashSet<SeaThreat>();
                List<SeaThreat> list;
                if (near.TryGetValue(Key(Cell(ship.Position.X, Square), Cell(ship.Position.Z, Square)), out list))
                {
                    foreach (var threat in list.Where(t => Covers(t, ship, ship.Position)))
                        found.Add(threat);
                }
                about.Add(ship.Id, found);
            }
            return found;
        }

        /// <summary>Whether the straight way there enters no reach that the ship is not in already.</summary>
        private bool Passes(Warship ship, MapPoint from, MapPoint to, HashSet<SeaThreat> already)
        {
            // Ships of one strength find the same legs barred, unless they start under different guns.
            string strength;
            if (!strengths.TryGetValue(ship.Id, out strength))
                strengths.Add(ship.Id, strength = already.Count == 0 ? "p" + ship.Power : "s" + ship.Id);
            var key = new Look(strength, from, to);
            bool clear;
            if (safe.TryGetValue(key, out clear))
                return clear;
            var steps = (int)Math.Ceiling(Distance(from, to) / Sample);
            clear = true;
            for (var i = 1; i <= steps && clear; i++)
            {
                var share = (float)i / steps;
                var point = new MapPoint(from.X + (to.X - from.X) * share, from.Z + (to.Z - from.Z) * share);
                clear = !Covered(ship, point, already);
            }
            safe[key] = clear;
            return clear;
        }

        private bool Covered(Warship ship, MapPoint point, HashSet<SeaThreat> but)
        {
            List<SeaThreat> list;
            if (!near.TryGetValue(Key(Cell(point.X, Square), Cell(point.Z, Square)), out list))
                return false;
            foreach (var threat in list)
            {
                if ((but == null || !but.Contains(threat)) && Covers(threat, ship, point))
                    return true;
            }
            return false;
        }

        private float Radius(SeaThreat threat)
        {
            return Math.Min(threat.Reach, threat.Ship ? options.ShipSeaReach : options.ShipCoastReach)
                + options.ShipMargin * options.ShipCaution;
        }

        private void Sort(SeaThreat threat)
        {
            var radius = Radius(threat);
            var at = threat.Position;
            for (var x = Cell(at.X - radius, Square); x <= Cell(at.X + radius, Square); x++)
            {
                for (var z = Cell(at.Z - radius, Square); z <= Cell(at.Z + radius, Square); z++)
                {
                    List<SeaThreat> list;
                    if (!near.TryGetValue(Key(x, z), out list))
                        near.Add(Key(x, z), list = new List<SeaThreat>());
                    list.Add(threat);
                }
            }
        }

        /// <summary>A ship no stronger than ours is no reason to keep away; guns ashore always are.</summary>
        private bool Covers(SeaThreat threat, Warship ship, MapPoint point)
        {
            Work++;
            if (threat.Ship && threat.Power <= ship.Power)
                return false;
            var x = threat.Position.X - point.X;
            var z = threat.Position.Z - point.Z;
            var radius = Radius(threat);
            return x * x + z * z <= radius * radius
                && (threat.Ship || picture.Sight == null || picture.Sight(threat, point));
        }

        private static int Cell(float metres, float size)
        {
            return (int)Math.Floor(metres / size);
        }

        /// <summary>
        /// One number for a square, its bits mixed: a long's hash is its halves together, which for x and z
        /// side by side would put most of a map's squares in the same few chains.
        /// </summary>
        private static long Key(int x, int z)
        {
            return x * 1000003L + z;
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return NOStrategicOverlay.Core.Route.Straight(a, b).Metres;
        }
    }
}
