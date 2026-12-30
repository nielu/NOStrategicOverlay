using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>Distances in metres, weights and ranges to tune.</summary>
    public class GeographyOptions
    {
        public float CellSize = 2000f;
        public float InfluenceRadius = 12000f;
        public float BaseWeight = 10f;
        public float ShipWeight = 5f;
        public float BuildingWeight = 4f;
        public float VehicleWeight = 3f;
        public float AircraftWeight = 0.5f;
        /// <summary>A place this close to the front line is at the front, any other is in the rear.</summary>
        public float FrontDistance = 6000f;
        /// <summary>
        /// Without a front line: own sites up to this many times as far from an enemy airbase as the
        /// nearest own site is are at the front.
        /// </summary>
        public float FrontSiteRatio = 1.5f;
        /// <summary>The nearest to a target that a group gathers.</summary>
        public float AssemblyDistance = 3000f;
        public float AssemblyStep = 500f;
        public float ThreatMargin = 500f;
        /// <summary>Longer ground ranges do not push the assembly point further back.</summary>
        public float MaxThreatRange = 8000f;
        /// <summary>Whether vehicles can wait there, as the host knows the ground; null if anywhere will do.</summary>
        public Func<MapPoint, bool> CanGather;
    }

    /// <summary>The reach of one known enemy air defence.</summary>
    public struct ThreatCircle
    {
        public string ContactId;
        public MapPoint Centre;
        public float Radius;
        public float AntiAir;
        /// <summary>Of the contact, 0 to 1.</summary>
        public float Confidence;
    }

    /// <summary>
    /// One side's picture of the ground at one moment, from its own units, its memory of the enemy and who
    /// holds the airbases. Keep one per side and Update it: its buffers are reused.
    /// </summary>
    public class Geography
    {
        private struct Cell : IEquatable<Cell>
        {
            public int X;
            public int Z;

            public Cell(int x, int z)
            {
                X = x;
                Z = z;
            }

            // Without these every dictionary lookup boxes the key.
            public bool Equals(Cell other)
            {
                return X == other.X && Z == other.Z;
            }

            public override int GetHashCode()
            {
                return X * 397 ^ Z;
            }
        }

        private struct Weight
        {
            public float Own;
            public float Enemy;
        }

        private readonly GeographyOptions options;
        private readonly Dictionary<Cell, Weight> influence = new Dictionary<Cell, Weight>();
        private readonly List<MapPoint> front = new List<MapPoint>();
        private readonly List<ThreatCircle> airDefences = new List<ThreatCircle>();
        /// <summary>Where known enemies can hit ground units, and how far.</summary>
        private readonly List<KeyValuePair<MapPoint, float>> groundThreats = new List<KeyValuePair<MapPoint, float>>();

        private readonly List<MapPoint> ownSites = new List<MapPoint>();
        private readonly List<MapPoint> enemyBases = new List<MapPoint>();
        /// <summary>Stands in for the front line: the farthest from an enemy airbase that is at the front.</summary>
        private float frontReach;

        public Geography(GeographyOptions options)
        {
            this.options = options;
        }

        public IList<MapPoint> Front { get { return front; } }
        public IList<ThreatCircle> AirDefences { get { return airDefences; } }

        public static Geography Build(
            string faction, IEnumerable<OwnUnit> units, IEnumerable<Contact> contacts, IEnumerable<MissionSite> sites,
            float now, IntelOptions intel, GeographyOptions options)
        {
            var geography = new Geography(options);
            geography.Update(faction, units, contacts, sites, now, intel);
            return geography;
        }

        public void Update(
            string faction, IEnumerable<OwnUnit> units, IEnumerable<Contact> contacts, IEnumerable<MissionSite> sites,
            float now, IntelOptions intel)
        {
            influence.Clear();
            front.Clear();
            airDefences.Clear();
            groundThreats.Clear();
            ownSites.Clear();
            enemyBases.Clear();

            // A position that is not on any map would stamp cells for ever.
            foreach (var unit in units.Where(u => Sane.Point(u.Position)))
                Stamp(unit.Position, WeightOf(unit.Class), 0f);

            foreach (var site in sites.Where(s => Sane.Point(s.Position)))
            {
                if (site.Owner == faction)
                    ownSites.Add(site.Position);
                // Factory sites count as the buildings they are, once a side owns or has spotted them.
                if (site.Kind != SiteKind.Airbase || string.IsNullOrEmpty(site.Owner))
                    continue;
                var own = site.Owner == faction;
                if (!own)
                    enemyBases.Add(site.Position);
                Stamp(site.Position, own ? options.BaseWeight : 0f, own ? 0f : options.BaseWeight);
            }

            foreach (var contact in contacts)
            {
                if (contact.Disproved || !Sane.Point(contact.Position) || !Sane.Number(contact.LastSeen))
                    continue;
                var confidence = SideMemory.Confidence(contact, now, intel);
                Stamp(contact.Position, 0f, WeightOf(contact.Class) * confidence);
                if (contact.AirRange > 0f && contact.Strength.AntiAir > 0f)
                {
                    airDefences.Add(new ThreatCircle
                    {
                        ContactId = contact.Id,
                        Centre = contact.Position,
                        Radius = contact.AirRange,
                        AntiAir = contact.Strength.AntiAir,
                        Confidence = confidence
                    });
                }
                // Artillery reaches too far to stay away from.
                if (contact.GroundRange > 0f && contact.Class != UnitClass.Artillery)
                {
                    groundThreats.Add(new KeyValuePair<MapPoint, float>(
                        contact.Position,
                        Math.Min(contact.GroundRange, options.MaxThreatRange) + options.ThreatMargin));
                }
            }

            TraceFront();
            var nearest = float.PositiveInfinity;
            foreach (var site in ownSites)
                nearest = Math.Min(nearest, NearestEnemyBase(site));
            frontReach = nearest * options.FrontSiteRatio;
        }

        public float OwnInfluence(MapPoint point)
        {
            return At(point).Own;
        }

        public float EnemyInfluence(MapPoint point)
        {
            return At(point).Enemy;
        }

        /// <summary>
        /// Metres to the front line; AtFront is this being no more than FrontDistance. When the two sides'
        /// influence does not meet, Front is empty and a line is assumed FrontDistance ahead of the farthest
        /// place from an enemy airbase that counts as front (see FrontSiteRatio): this is then how far back
        /// from that line the point is, 0 for anything ahead of it, enemy airbases included. Infinite
        /// without a front line when either side has nothing to measure from.
        /// </summary>
        public float DistanceToFront(MapPoint point)
        {
            var nearest = float.PositiveInfinity;
            foreach (var at in front)
                nearest = Math.Min(nearest, Distance(at, point));
            if (front.Count > 0 || float.IsPositiveInfinity(frontReach))
                return nearest;
            return Math.Max(0f, NearestEnemyBase(point) - frontReach + options.FrontDistance);
        }

        private float NearestEnemyBase(MapPoint point)
        {
            var nearest = float.PositiveInfinity;
            foreach (var at in enemyBases)
                nearest = Math.Min(nearest, Distance(at, point));
            return nearest;
        }

        public bool AtFront(MapPoint point)
        {
            return DistanceToFront(point) <= options.FrontDistance;
        }

        public IEnumerable<ThreatCircle> Covering(MapPoint point)
        {
            return airDefences.Where(c => Distance(c.Centre, point) <= c.Radius);
        }

        public bool InEnemyRange(MapPoint point)
        {
            foreach (var threat in groundThreats)
            {
                if (Distance(threat.Key, point) <= threat.Value)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The first place on the straight line from the target back towards where the group comes from that
        /// no known enemy reaches and that can be waited on, or null if there is none.
        /// </summary>
        public MapPoint? AssemblyPoint(MapPoint target, MapPoint from)
        {
            var length = Distance(target, from);
            var distance = Math.Min(options.AssemblyDistance, length);
            while (true)
            {
                var share = length > 0f ? distance / length : 0f;
                var point = new MapPoint(
                    target.X + (from.X - target.X) * share, target.Z + (from.Z - target.Z) * share);
                if (!InEnemyRange(point) && (options.CanGather == null || options.CanGather(point)))
                    return point;
                if (distance >= length)
                    return null;
                distance = Math.Min(distance + options.AssemblyStep, length);
            }
        }

        private float WeightOf(UnitClass kind)
        {
            switch (kind)
            {
                case UnitClass.Ship: return options.ShipWeight;
                case UnitClass.Building: return options.BuildingWeight;
                case UnitClass.Aircraft: return options.AircraftWeight;
                default: return options.VehicleWeight;
            }
        }

        private int Index(float metres)
        {
            return (int)Math.Floor(metres / options.CellSize);
        }

        private MapPoint Centre(Cell cell)
        {
            return new MapPoint((cell.X + 0.5f) * options.CellSize, (cell.Z + 0.5f) * options.CellSize);
        }

        private Weight At(MapPoint point)
        {
            Weight weight;
            influence.TryGetValue(new Cell(Index(point.X), Index(point.Z)), out weight);
            return weight;
        }

        /// <summary>Influence falls off to nothing at the radius.</summary>
        private void Stamp(MapPoint at, float own, float enemy)
        {
            var radius = options.InfluenceRadius;
            for (var x = Index(at.X - radius); x <= Index(at.X + radius); x++)
            {
                for (var z = Index(at.Z - radius); z <= Index(at.Z + radius); z++)
                {
                    var cell = new Cell(x, z);
                    var centre = Centre(cell);
                    var dx = centre.X - at.X;
                    var dz = centre.Z - at.Z;
                    var share = 1f - (dx * dx + dz * dz) / (radius * radius);
                    if (share <= 0f)
                        continue;
                    Weight weight;
                    influence.TryGetValue(cell, out weight);
                    weight.Own += own * share;
                    weight.Enemy += enemy * share;
                    influence[cell] = weight;
                }
            }
        }

        /// <summary>
        /// Between every two neighbouring cells that different sides dominate, and on the cells where they
        /// are exactly even.
        /// </summary>
        private void TraceFront()
        {
            foreach (var entry in influence)
            {
                if (entry.Value.Own > 0f && entry.Value.Own == entry.Value.Enemy)
                    front.Add(Centre(entry.Key));
                Cross(entry.Key, entry.Value, new Cell(entry.Key.X + 1, entry.Key.Z));
                Cross(entry.Key, entry.Value, new Cell(entry.Key.X, entry.Key.Z + 1));
                // The neighbours below and to the left are only missed when they hold nothing: no crossing.
            }
        }

        private void Cross(Cell cell, Weight weight, Cell neighbour)
        {
            Weight other;
            if (!influence.TryGetValue(neighbour, out other)
                || (weight.Own - weight.Enemy) * (other.Own - other.Enemy) >= 0f)
                return;
            var a = Centre(cell);
            var b = Centre(neighbour);
            front.Add(new MapPoint((a.X + b.X) / 2f, (a.Z + b.Z) / 2f));
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            var x = a.X - b.X;
            var z = a.Z - b.Z;
            return (float)Math.Sqrt(x * x + z * z);
        }
    }
}
