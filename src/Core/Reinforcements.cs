using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public enum ConvoyKind { None, Armour, Mechanised, AirDefence, Logistics }

    /// <summary>What a side is short of on the ground, and where, as its last plan has it.</summary>
    public class Demand
    {
        /// <summary>An own place with enemy aircraft near it.</summary>
        public MapPoint? AirThreat;
        /// <summary>An own place under threat on the ground.</summary>
        public MapPoint? Defence;
        /// <summary>Where a ground unit waits for ammunition with no truck free.</summary>
        public MapPoint? Logistics;
        /// <summary>The main attack, if it is a capture.</summary>
        public MapPoint? Capture;
        /// <summary>The main attack, if it goes in under air defences.</summary>
        public MapPoint? UnderAir;
        /// <summary>The main attack.</summary>
        public MapPoint? Attack;
        /// <summary>Where the rest goes.</summary>
        public MapPoint? Front;
        /// <summary>An attack has fewer vehicles than it would like.</summary>
        public bool Short;

        /// <summary>For the log: what is needed, not where exactly.</summary>
        public override string ToString()
        {
            var needs = new List<string>();
            if (Defence.HasValue)
                needs.Add("defence");
            if (AirThreat.HasValue)
                needs.Add("air threat");
            if (Logistics.HasValue)
                needs.Add("trucks");
            if (Capture.HasValue)
                needs.Add("capture");
            else if (Attack.HasValue)
                needs.Add("attack");
            if (UnderAir.HasValue)
                needs.Add("under air defences");
            if (Short)
                needs.Add("short of vehicles");
            return needs.Count == 0 ? "nothing" : string.Join(", ", needs.ToArray());
        }
    }

    /// <summary>One type of vehicle in stock that may leave.</summary>
    public class StockVehicle
    {
        public string Type;
        public Strength Strength;
        /// <summary>Tanks and other vehicles that fight on the ground; not artillery.</summary>
        public bool Fighting;
        /// <summary>A munitions truck.</summary>
        public bool Supply;
        /// <summary>How many may leave.</summary>
        public int Count;
    }

    /// <summary>
    /// What has been paid for and is still in stock, by type. Whatever leaves the stock, by whoever's hand,
    /// comes off it first, so that it never comes to stand for the mission's own reserve.
    /// </summary>
    public class BoughtStock<T>
    {
        private readonly Dictionary<T, int> owed = new Dictionary<T, int>();

        public IEnumerable<T> Types { get { return owed.Keys.ToList(); } }

        public int Owed(T type)
        {
            int count;
            return owed.TryGetValue(type, out count) ? count : 0;
        }

        public void Add(T type, int count)
        {
            if (count > 0)
                owed[type] = Owed(type) + count;
        }

        public void Withdrawn(T type, int count)
        {
            var left = Owed(type) - count;
            if (left > 0)
                owed[type] = left;
            else
                owed.Remove(type);
        }
    }

    /// <summary>One vehicle of this type is to leave the depot nearest the place.</summary>
    public class VehicleRelease
    {
        public string Type;
        public MapPoint? At;
        public string Why;
    }

    /// <summary>A convoy group of the side's, as it stands now.</summary>
    public class ConvoyOffer
    {
        public int Index;
        public ConvoyKind Kind;
        public float Cost;
        /// <summary>Seconds until the game allows it again.</summary>
        public float CooldownLeft;
    }

    /// <summary>
    /// When a side's vehicles leave its depots, which ones and where, and which convoys it buys. Keep one per
    /// side and mission.
    /// </summary>
    public class Reinforcements
    {
        /// <summary>Capture strength from which a type is sent to a capture.</summary>
        private const float Captures = 6f;
        /// <summary>With this many fighting vehicles in stock none are bought.</summary>
        private const int EnoughInStock = 3;

        private readonly PlannerOptions options;
        private float? since;
        private bool wave;
        private float? boughtAt;
        private float? waitingSince;

        public Reinforcements(PlannerOptions options)
        {
            this.options = options;
        }

        /// <summary>The share of the starting funds that buying leaves alone.</summary>
        public float FloorShare { get { return options.ConvoyFloor; } }

        /// <summary>There is surplus that is being held back.</summary>
        public bool Holding { get; private set; }

        /// <summary>
        /// The stock above the mission's reserve, and whatever of the reserve's count the commander has
        /// bought on top: that was paid for to be sent, not kept.
        /// </summary>
        public static int Surplus(int count, int reserve, int bought)
        {
            return Math.Max(0, Math.Max(count - reserve, Math.Min(bought, count)));
        }

        /// <summary>
        /// A stocked type's strength, from its ratings and its kind of vehicle. A unit's prefab has no weapons
        /// yet to take a range from, and tractors and radar trucks are rated anti-air too.
        /// </summary>
        /// <param name="vehicleType">The game's name for it.</param>
        public static Strength StockStrength(string vehicleType, float antiSurface, float antiAir, float capture)
        {
            // UGV for the Hexhound SAM.
            var shoots = vehicleType == "AAA" || vehicleType == "IR_SAM" || vehicleType == "R_SAM"
                || vehicleType == "UGV";
            return Strength.Of(antiSurface, antiAir, shoots ? 1f : 0f, capture);
        }

        public static ConvoyKind Classify(int armour, int mechanised, int airDefence, int supply)
        {
            var most = Math.Max(Math.Max(armour, mechanised), Math.Max(airDefence, supply));
            if (most <= 0)
                return ConvoyKind.None;
            return airDefence == most ? ConvoyKind.AirDefence
                : armour == most ? ConvoyKind.Armour
                : mechanised == most ? ConvoyKind.Mechanised : ConvoyKind.Logistics;
        }

        /// <summary>
        /// One of each type that is to leave now, the most needed first. Vehicles for a defence, against
        /// aircraft or with ammunition leave at once; the rest once it has waited long enough or there is much
        /// of it, and then all of it goes.
        /// </summary>
        public List<VehicleRelease> Release(float now, IList<StockVehicle> surplus, Demand demand)
        {
            var stock = surplus.Where(s => s.Count > 0).ToList();
            var total = stock.Sum(s => s.Count);
            if (total == 0)
            {
                since = null;
                wave = false;
                Holding = false;
                return new List<VehicleRelease>();
            }
            since = since ?? now;
            wave |= now - since.Value >= options.ReleaseHold || total >= options.ReleaseSurplus;
            Holding = !wave;

            var releases = new List<VehicleRelease>();
            Action<MapPoint?, string, Func<StockVehicle, bool>, Func<StockVehicle, float>> add =
                (at, why, serves, rank) =>
            {
                foreach (var vehicle in stock.Where(serves).OrderByDescending(rank)
                    .ThenBy(s => s.Type, StringComparer.Ordinal))
                {
                    if (releases.All(r => r.Type != vehicle.Type))
                        releases.Add(new VehicleRelease { Type = vehicle.Type, At = at, Why = why });
                }
            };
            if (demand.Defence.HasValue)
                add(demand.Defence, "defence", s => s.Fighting && s.Strength.AntiArmour > 0f, s => s.Strength.AntiArmour);
            if (demand.AirThreat.HasValue)
                add(demand.AirThreat, "air threat", s => s.Strength.AntiAir > 0f, s => s.Strength.AntiAir);
            if (demand.Logistics.HasValue)
                add(demand.Logistics, "ammunition", s => s.Supply, s => 0f);
            if (!wave)
                return releases;
            if (demand.Capture.HasValue)
                add(demand.Capture, "capture", s => s.Strength.Capture >= Captures, s => s.Strength.Capture);
            if (demand.UnderAir.HasValue)
                add(demand.UnderAir, "air cover for the attack", s => s.Strength.AntiAir > 0f, s => s.Strength.AntiAir);
            if (demand.Attack.HasValue)
                add(demand.Attack, "attack", s => s.Fighting && s.Strength.AntiArmour > 0f, s => s.Strength.AntiArmour);
            add(demand.Front, "to the front", s => true, s => 0f);
            return releases;
        }

        /// <summary>
        /// The convoy to buy now, or null: only for a need that nothing in stock serves, with the floor of the
        /// funds left over, and not too soon after the last one.
        /// </summary>
        /// <param name="starting">The side's funds as the mission started it.</param>
        /// <param name="surplus">What is in stock and will leave.</param>
        public ConvoyOffer Buy(
            float now, float funds, float starting, IList<ConvoyOffer> offers, IList<StockVehicle> surplus,
            Demand demand)
        {
            waitingSince = demand.Logistics.HasValue ? waitingSince ?? now : (float?)null;
            // Funds that began at nothing hold only what is earned, and that pays the players.
            if (starting <= 0f)
                return null;
            if (boughtAt.HasValue && now - boughtAt.Value < options.ConvoyInterval)
                return null;
            var floor = options.ConvoyFloor * starting;
            var stock = surplus.Where(s => s.Count > 0).ToList();
            var trucks = waitingSince.HasValue && now - waitingSince.Value >= options.ConvoyTruckDelay
                && !stock.Any(s => s.Supply);
            var airDefence = demand.AirThreat.HasValue && !stock.Any(s => s.Strength.AntiAir > 0f);
            var armour = (demand.Short || (options.ConvoyEarly && demand.Attack.HasValue))
                && stock.Where(s => s.Fighting).Sum(s => s.Count) < EnoughInStock;
            foreach (var kind in options.ConvoyOrder)
            {
                var wanted = kind == ConvoyKind.Logistics ? trucks
                    : kind == ConvoyKind.AirDefence ? airDefence
                    : kind != ConvoyKind.None && armour;
                if (!wanted)
                    continue;
                var offer = offers
                    .Where(o => o.Kind == kind && o.CooldownLeft <= 0f && o.Cost >= 0f && funds - o.Cost >= floor)
                    .OrderBy(o => o.Cost).ThenBy(o => o.Index).FirstOrDefault();
                if (offer == null)
                    continue;
                boughtAt = now;
                return offer;
            }
            return null;
        }

        /// <summary>What a plan leaves a side short of.</summary>
        internal static Demand Read(Situation situation, Plan plan)
        {
            var demand = new Demand();
            var input = situation.Input;
            var defence = plan.Operations.Concat(plan.Unmanned).FirstOrDefault(o => o.Kind == OperationKind.Defend);
            if (defence != null)
                demand.Defence = defence.Position;

            var places = situation.Sites.Where(s => s.Owner == input.Faction)
                .OrderBy(s => s.Kind == SiteKind.Airbase ? 0 : 1).ThenBy(s => s.Id, StringComparer.Ordinal);
            foreach (var place in places)
            {
                if (!input.EnemyAircraft.Any(a => Situation.Distance(a, place.Position) <= situation.Options.AirWatch))
                    continue;
                demand.AirThreat = place.Position;
                break;
            }
            demand.Logistics = input.TruckNeed;

            var main = plan.MainAttack;
            if (main != null)
            {
                demand.Attack = main.Position;
                if (main.Kind == OperationKind.Capture)
                    demand.Capture = main.Position;
                if (main.Score.AirDefence > 0f && main.Score.AirDefence < 1f)
                    demand.UnderAir = main.Position;
                demand.Short = main.Assigned.AntiArmour < main.Desired - 0.01f;
            }
            else
            {
                demand.Short = plan.Decisions.Any(d => d.TooFew);
            }
            var enemy = situation.Sites.FirstOrDefault(s => s.Owner != null && s.Owner != input.Faction);
            demand.Front = demand.Attack ?? demand.Defence ?? (enemy == null ? (MapPoint?)null : enemy.Position);
            return demand;
        }
    }
}
