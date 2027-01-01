using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>Times in seconds, distances in metres.</summary>
    public class OrderOptions
    {
        /// <summary>A destination that has moved this far is ordered again.</summary>
        public float ReissueDistance = 200f;
        /// <summary>This close to the ordered point a vehicle is there, however many are.</summary>
        public float ArriveRadius = 200f;
        /// <summary>Between orders to one vehicle, and before an ignored one is tried again.</summary>
        public float RetrySeconds = 10f;
        /// <summary>Before an order that something else replaced is given again.</summary>
        public float ReplacedSeconds = 30f;
        /// <summary>Replaced this often, the vehicle is someone else's.</summary>
        public int MaxReplaced = 3;
        public float StuckSeconds = 180f;
        /// <summary>This much closer, or this far from where it was, is progress.</summary>
        public float Closer = 50f;
        public float Wandered = 500f;
        /// <summary>How long a stuck, taken over or failing vehicle is left alone.</summary>
        public float LeftAlone = 600f;
        public float PlayerArriveRadius = 100f;
    }

    /// <summary>Where a base's vehicles stand.</summary>
    public class Park
    {
        public readonly MapPoint At;
        /// <summary>The base's, and its capture radius, which they stand inside; 0 if it has none.</summary>
        public readonly MapPoint Centre;
        public readonly float Radius;

        public Park(MapPoint at, MapPoint centre, float radius)
        {
            At = at;
            Centre = centre;
            Radius = radius;
        }

        /// <summary>A place with no radius to stay inside.</summary>
        public static implicit operator Park(MapPoint at)
        {
            return new Park(at, at, 0f);
        }
    }

    /// <summary>Where vehicles that are to wait stand.</summary>
    public static class Parking
    {
        /// <summary>Between neighbouring vehicles, roughly.</summary>
        private const float Spacing = 35f;
        private const float Step = 200f;
        private const float Farthest = 2000f;
        private const int Bearings = 12;
        /// <summary>Kept inside a capture radius.</summary>
        private const float Inside = 50f;
        /// <summary>Places tried for one vehicle before it stands on the parking spot itself.</summary>
        private const int MaxSlots = 2000;

        /// <summary>
        /// The nearest clear place to a base's centre. With a capture radius it is always inside it: where
        /// nothing there is clear, the nearest that will pass, else the centre. Without one, null if nothing
        /// is clear.
        /// </summary>
        public static Park Choose(
            MapPoint centre, float radius, Func<MapPoint, bool> clear, Func<MapPoint, bool> passable)
        {
            var reach = radius > 0f ? Math.Max(0f, radius - Inside) : Farthest;
            var at = Nearest(centre, reach, clear);
            if (!at.HasValue && radius > 0f)
                at = Nearest(centre, reach, passable) ?? centre;
            return at.HasValue ? new Park(at.Value, centre, radius) : null;
        }

        private static MapPoint? Nearest(MapPoint centre, float reach, Func<MapPoint, bool> fits)
        {
            if (fits(centre))
                return centre;
            for (var ring = 1; (ring - 1) * Step < reach; ring++)
            {
                // The last ring is the edge itself.
                var radius = Math.Min(ring * Step, reach);
                for (var i = 0; i < Bearings; i++)
                {
                    var point = Around(centre, radius, i * 2.0 * Math.PI / Bearings);
                    if (fits(point))
                        return point;
                }
            }
            return null;
        }

        /// <summary>The place of the nth vehicle at a park: its nth slot that is inside the radius.</summary>
        public static MapPoint Place(Park park, int slot)
        {
            if (park.Radius <= 0f)
                return Slot(park.At, slot);
            var reach = park.Radius - Inside;
            for (var i = 0; i < MaxSlots; i++)
            {
                var point = Slot(park.At, i);
                if (Route.Straight(point, park.Centre).Metres <= reach && slot-- == 0)
                    return point;
            }
            return park.At;
        }

        /// <summary>The place of the nth vehicle at a point: a spiral, the first on the point itself.</summary>
        public static MapPoint Slot(MapPoint point, int slot)
        {
            // The golden angle keeps each one away from those before it.
            return Around(point, Spacing * (float)Math.Sqrt(slot), slot * 2.39996);
        }

        private static MapPoint Around(MapPoint centre, float radius, double angle)
        {
            return new MapPoint(
                centre.X + radius * (float)Math.Cos(angle), centre.Z + radius * (float)Math.Sin(angle));
        }
    }

    /// <summary>A vehicle as it is now.</summary>
    public struct UnitState
    {
        public MapPoint Position;
        /// <summary>Nobody else is using it: see AdvisorReader.</summary>
        public bool Free;
        public float Speed;
    }

    public class OrderRequest
    {
        public string Id;
        public MapPoint To;
        /// <summary>
        /// Why it is wanted there: the operation's key, "Garrison:" and the base, or "home" for one the plan
        /// has no use for. Null where Want says where.
        /// </summary>
        public string Why;
    }

    public enum ReleaseReason { Gone, Taken, Stuck, Overridden, NoDestination }

    public class Release
    {
        public string Id;
        public ReleaseReason Reason;
    }

    /// <summary>
    /// Which of one side's vehicles go where, when an order is given again and when a vehicle is let go of.
    /// A vehicle is held from the first order the game takes until it is released; the caller changes and
    /// restores what that needs.
    /// </summary>
    public class GroundOrders
    {
        private class Entry
        {
            /// <summary>The point it is wanted at, or waits by.</summary>
            public MapPoint? Centre;
            /// <summary>Its place by that point; -1 for one that drives to the point itself.</summary>
            public int Slot = -1;
            /// <summary>The attack it is to gather for there.</summary>
            public string Gathering;
            /// <summary>See OrderRequest.Why.</summary>
            public string Why;
            /// <summary>Where it is to be ordered: the point, or its place by it.</summary>
            public MapPoint? Wanted;
            public bool Held;
            /// <summary>What was wanted when last ordered, and where the order put it.</summary>
            public MapPoint Asked;
            public MapPoint Ordered;
            public float Tried = float.NegativeInfinity;
            public bool Replaced;
            public int Replacements;
            public float ProgressAt;
            public float Distance;
            public MapPoint Mark;
        }

        private class Block
        {
            /// <summary>After a player's order: where it sent the vehicle.</summary>
            public MapPoint? Sent;
            /// <summary>Otherwise: how long it lasts; NaN until the next check.</summary>
            public float Until;
        }

        private readonly OrderOptions options;
        private readonly SortedDictionary<string, Entry> entries =
            new SortedDictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Block> blocks = new Dictionary<string, Block>();

        public GroundOrders(OrderOptions options)
        {
            this.options = options;
        }

        public bool Holds(string id)
        {
            Entry entry;
            return entries.TryGetValue(id, out entry) && entry.Held;
        }

        /// <summary>Not to be counted on or ordered for now.</summary>
        public bool Blocked(string id)
        {
            return blocks.ContainsKey(id);
        }

        /// <summary>
        /// The area for artillery: the main attack's. Without one it chooses for itself, as it does best when
        /// defending.
        /// </summary>
        public static MapPoint? ArtilleryArea(Plan plan)
        {
            return plan.MainAttack == null ? (MapPoint?)null : plan.MainAttack.Position;
        }

        private struct Aim
        {
            public MapPoint Point;
            /// <summary>Vehicles wait there, so each gets a place of its own.</summary>
            public bool Spread;
            /// <summary>A base's, when that is where they wait.</summary>
            public Park Park;
            public string Gathering;
            public string Why;
        }

        /// <summary>
        /// Takes a new plan. A held vehicle it has no use for is wanted at the nearest own base; one that was
        /// never ordered is left as it is.
        /// </summary>
        /// <param name="parks">Own bases by id, each with the place where vehicles may stand.</param>
        public void Update(Plan plan, IReadOnlyDictionary<string, Park> parks, Func<string, UnitState?> read)
        {
            var aims = new SortedDictionary<string, Aim>(StringComparer.Ordinal);
            foreach (var operation in plan.Operations)
            {
                var aim = new Aim { Point = operation.Position };
                Park park;
                if (operation.Phase == Phase.Gather && operation.Assembly.HasValue)
                    aim = new Aim { Point = operation.Assembly.Value, Spread = true, Gathering = operation.Key };
                else if (operation.Kind == OperationKind.Defend && parks.TryGetValue(operation.TargetId, out park))
                    aim = At(park);
                aim.Why = operation.Key;
                foreach (var unit in operation.Units)
                    aims[unit] = aim;
            }
            foreach (var garrison in plan.Garrisons)
            {
                Park park;
                if (!parks.TryGetValue(garrison.Key, out park))
                    continue;
                var aim = At(park);
                aim.Why = "Garrison:" + garrison.Key;
                foreach (var unit in garrison.Value)
                    aims[unit] = aim;
            }

            foreach (var id in entries.Keys.Where(id => !aims.ContainsKey(id)).ToList())
            {
                var entry = entries[id];
                if (!entry.Held)
                {
                    entries.Remove(id);
                    continue;
                }
                // One already on its way to a base is not turned round for a nearer one.
                var home = entry.Slot >= 0 && entry.Centre.HasValue
                    ? parks.Values.FirstOrDefault(p => Same(p.At, entry.Centre.Value)) : null;
                if (home == null)
                {
                    var state = read(id);
                    home = state.HasValue ? Nearest(parks.Values, state.Value.Position) : null;
                }
                if (home != null)
                {
                    var aim = At(home);
                    aim.Why = "home";
                    aims[id] = aim;
                }
                else
                {
                    entry.Centre = null;
                    entry.Wanted = null;
                    entry.Slot = -1;
                    entry.Gathering = null;
                }
            }

            foreach (var pair in aims)
            {
                Entry entry;
                if (!entries.TryGetValue(pair.Key, out entry))
                    entries.Add(pair.Key, entry = new Entry());
                // A place is kept while the point stays about where it was.
                if (!pair.Value.Spread || !entry.Centre.HasValue
                    || Distance(entry.Centre.Value, pair.Value.Point) > options.ReissueDistance)
                    entry.Slot = -1;
                entry.Centre = pair.Value.Point;
                entry.Gathering = pair.Value.Gathering;
                entry.Why = pair.Value.Why;
            }
            foreach (var pair in aims.Where(a => a.Value.Spread))
            {
                var entry = entries[pair.Key];
                if (entry.Slot >= 0)
                    continue;
                var taken = new HashSet<int>(entries.Values
                    .Where(e => e.Slot >= 0 && e.Centre.HasValue
                        && Distance(e.Centre.Value, entry.Centre.Value) <= options.ReissueDistance)
                    .Select(e => e.Slot));
                var slot = 0;
                while (taken.Contains(slot))
                    slot++;
                entry.Slot = slot;
            }
            foreach (var pair in aims)
            {
                var entry = entries[pair.Key];
                entry.Wanted = entry.Slot < 0 ? pair.Value.Point
                    : pair.Value.Park != null ? Parking.Place(pair.Value.Park, entry.Slot)
                    : Parking.Slot(pair.Value.Point, entry.Slot);
            }
        }

        /// <summary>
        /// As Update, for units that each have a point of their own to be at, as warships do. A held one that
        /// is not listed is released at the next Check.
        /// </summary>
        public void Want(IReadOnlyDictionary<string, MapPoint> points)
        {
            foreach (var id in entries.Keys.Where(id => !points.ContainsKey(id)).ToList())
            {
                if (entries[id].Held)
                    entries[id].Wanted = null;
                else
                    entries.Remove(id);
            }
            foreach (var point in points)
            {
                Entry entry;
                if (!entries.TryGetValue(point.Key, out entry))
                    entries.Add(point.Key, entry = new Entry());
                entry.Centre = entry.Wanted = point.Value;
            }
        }

        private static Aim At(Park park)
        {
            return new Aim { Point = park.At, Spread = true, Park = park };
        }

        /// <summary>The vehicles that have arrived where they were sent to gather, with the attack's key.</summary>
        public Dictionary<string, string> Waiting(Func<string, UnitState?> read)
        {
            var waiting = new Dictionary<string, string>();
            foreach (var pair in entries)
            {
                var entry = pair.Value;
                if (!entry.Held || entry.Gathering == null
                    || Distance(entry.Wanted.Value, entry.Asked) > options.ReissueDistance)
                    continue;
                var state = read(pair.Key);
                if (state.HasValue && Distance(state.Value.Position, entry.Ordered) <= options.ArriveRadius)
                    waiting[pair.Key] = entry.Gathering;
            }
            return waiting;
        }

        /// <summary>The vehicles to let go of now. Also ends the blocks that are over.</summary>
        public List<Release> Check(float now, Func<string, UnitState?> read)
        {
            var over = new List<string>();
            foreach (var pair in blocks)
            {
                var block = pair.Value;
                if (block.Sent.HasValue)
                {
                    var state = read(pair.Key);
                    if (!state.HasValue || (state.Value.Free && Math.Abs(state.Value.Speed) < 1f
                        && Distance(state.Value.Position, block.Sent.Value) <= options.PlayerArriveRadius))
                        over.Add(pair.Key);
                }
                else if (float.IsNaN(block.Until))
                {
                    block.Until = now + options.LeftAlone;
                }
                else if (now >= block.Until)
                {
                    over.Add(pair.Key);
                }
            }
            foreach (var id in over)
                blocks.Remove(id);

            var released = new List<Release>();
            foreach (var pair in entries.Where(e => e.Value.Held).ToList())
            {
                var reason = Judge(pair.Value, read(pair.Key), now);
                if (!reason.HasValue)
                    continue;
                entries.Remove(pair.Key);
                if (reason == ReleaseReason.Stuck || reason == ReleaseReason.Overridden)
                    blocks[pair.Key] = new Block { Until = now + options.LeftAlone };
                released.Add(new Release { Id = pair.Key, Reason = reason.Value });
            }
            return released;
        }

        private ReleaseReason? Judge(Entry entry, UnitState? state, float now)
        {
            if (!state.HasValue)
                return ReleaseReason.Gone;
            if (!state.Value.Free)
                return ReleaseReason.Taken;
            if (!entry.Wanted.HasValue)
                return ReleaseReason.NoDestination;
            if (entry.Replacements >= options.MaxReplaced)
                return ReleaseReason.Overridden;

            var position = state.Value.Position;
            var distance = Distance(position, entry.Ordered);
            if (distance <= options.ArriveRadius || distance <= entry.Distance - options.Closer
                || Distance(position, entry.Mark) >= options.Wandered)
            {
                entry.ProgressAt = now;
                entry.Distance = distance;
                entry.Mark = position;
                return null;
            }
            return now - entry.ProgressAt > options.StuckSeconds ? ReleaseReason.Stuck : (ReleaseReason?)null;
        }

        /// <summary>
        /// The next order to give, or null: that of the vehicle longest without one, so that none is starved
        /// when there are more orders than can be given. Answer it with Issued, Ignored or Failed.
        /// </summary>
        public OrderRequest Next(float now, Func<string, UnitState?> read)
        {
            string id = null;
            Entry best = null;
            foreach (var pair in entries)
            {
                var entry = pair.Value;
                if ((best != null && entry.Tried >= best.Tried) || !entry.Wanted.HasValue
                    || blocks.ContainsKey(pair.Key))
                    continue;
                var moved = entry.Held && Distance(entry.Wanted.Value, entry.Asked) > options.ReissueDistance;
                if (entry.Held && !moved && !entry.Replaced)
                    continue;
                var wait = entry.Replaced && !moved ? options.ReplacedSeconds : options.RetrySeconds;
                if (now - entry.Tried < wait)
                    continue;
                var state = read(pair.Key);
                if (!state.HasValue || !state.Value.Free)
                    continue;
                id = pair.Key;
                best = entry;
            }
            return best == null ? null : new OrderRequest { Id = id, To = best.Wanted.Value, Why = best.Why };
        }

        /// <summary>The game took the order.</summary>
        /// <param name="asked">The request's point.</param>
        /// <param name="ordered">Where the vehicle was sent, moved out of water if need be.</param>
        public void Issued(string id, float now, MapPoint asked, MapPoint ordered, UnitState state)
        {
            Entry entry;
            if (!entries.TryGetValue(id, out entry))
                return;
            // A new order does not put off the stuck limit of a vehicle that was still on its way.
            var underWay = entry.Held && Distance(state.Position, entry.Ordered) > options.ArriveRadius;
            if (!underWay)
            {
                entry.ProgressAt = now;
                entry.Mark = state.Position;
            }
            if (entry.Held && Distance(asked, entry.Asked) > options.ReissueDistance)
                entry.Replacements = 0;
            entry.Held = true;
            entry.Asked = asked;
            entry.Ordered = ordered;
            entry.Tried = now;
            entry.Replaced = false;
            entry.Distance = Distance(state.Position, ordered);
        }

        /// <summary>
        /// A unit that goes by way of turning points has reached one: from here the next is what it is to get
        /// nearer to, or to arrive at.
        /// </summary>
        public void Leg(string id, float now, MapPoint next, UnitState state)
        {
            Entry entry;
            if (!entries.TryGetValue(id, out entry) || !entry.Held)
                return;
            entry.Ordered = next;
            entry.ProgressAt = now;
            entry.Mark = state.Position;
            entry.Distance = Distance(state.Position, next);
        }

        /// <summary>The game did not take the order, as on a bridge.</summary>
        public void Ignored(string id, float now)
        {
            Entry entry;
            if (entries.TryGetValue(id, out entry))
                entry.Tried = now;
        }

        /// <summary>Something that is not a player gave the vehicle another destination.</summary>
        public void Replaced(string id)
        {
            Entry entry;
            if (!entries.TryGetValue(id, out entry) || !entry.Held || entry.Replaced)
                return;
            entry.Replaced = true;
            entry.Replacements++;
        }

        /// <summary>
        /// A player's order wins: the vehicle is left alone until it has arrived there and stands. True if it
        /// was held and must be released.
        /// </summary>
        public bool PlayerOrder(string id, MapPoint to)
        {
            var held = Holds(id);
            entries.Remove(id);
            blocks[id] = new Block { Sent = to };
            return held;
        }

        /// <summary>Something went wrong with this vehicle: release it and leave it alone for a while.</summary>
        public void Failed(string id, float now)
        {
            entries.Remove(id);
            blocks[id] = new Block { Until = now + options.LeftAlone };
        }

        /// <summary>Forgets every order and block. The result is the vehicles to release.</summary>
        public List<string> ReleaseAll()
        {
            var held = entries.Where(e => e.Value.Held).Select(e => e.Key).ToList();
            entries.Clear();
            blocks.Clear();
            return held;
        }

        private static Park Nearest(IEnumerable<Park> parks, MapPoint from)
        {
            return parks.OrderBy(p => Distance(p.At, from)).FirstOrDefault();
        }

        private static bool Same(MapPoint a, MapPoint b)
        {
            return Distance(a, b) < 1f;
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }
    }
}
