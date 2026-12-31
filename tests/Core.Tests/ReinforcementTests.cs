using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class ReinforcementTests
    {
        private static Reinforcements Of(PersonalityKind kind = PersonalityKind.Balanced)
        {
            return new Reinforcements(Personality.Apply(kind, new PlannerOptions()));
        }

        private static StockVehicle Tank(int count = 1)
        {
            return new StockVehicle { Type = "tank", Strength = new Strength(3f, 0f, 3f), Fighting = true, Count = count };
        }

        private static StockVehicle Carrier(int count = 1)
        {
            return new StockVehicle { Type = "apc", Strength = new Strength(1f, 0f, 12f), Fighting = true, Count = count };
        }

        private static StockVehicle AntiAir(int count = 1)
        {
            return new StockVehicle { Type = "sam", Strength = new Strength(0.2f, 2f, 2f), Count = count };
        }

        private static StockVehicle Truck(int count = 1)
        {
            return new StockVehicle { Type = "truck", Strength = new Strength(0f, 0f, 2f), Supply = true, Count = count };
        }

        private static List<VehicleRelease> Release(
            Reinforcements reinforcements, float now, Demand demand, params StockVehicle[] surplus)
        {
            return reinforcements.Release(now, surplus, demand ?? new Demand());
        }

        private static string[] Types(IEnumerable<VehicleRelease> releases)
        {
            return releases.Select(r => r.Type).ToArray();
        }

        [Theory]
        [InlineData(3, 5, 0, 0)]
        [InlineData(7, 5, 0, 2)]
        // Bought on top of a stock below the reserve: what was bought goes, the rest stays.
        [InlineData(7, 5, 4, 4)]
        [InlineData(10, 5, 4, 5)]
        [InlineData(2, 5, 4, 2)]
        public void Only_what_is_above_the_reserve_or_was_bought_is_surplus(
            int count, int reserve, int bought, int surplus)
        {
            Assert.Equal(surplus, Reinforcements.Surplus(count, reserve, bought));
        }

        // The ratings of the shipped types; their unit prefabs carry no weapons to take a range from.
        [Theory]
        [InlineData("IR_SAM", 0.74f, true)]
        [InlineData("R_SAM", 1f, true)]
        [InlineData("AAA", 0.67f, true)]
        // The Hexhound SAM.
        [InlineData("UGV", 0.5f, true)]
        // Only against missiles.
        [InlineData("AAA", 0.01f, false)]
        // Tractors, fire control and radar trucks are rated anti-air but cannot shoot.
        [InlineData("TRUCK", 1f, false)]
        [InlineData("RDR", 1f, false)]
        public void Which_stocked_vehicles_are_air_defence_goes_by_their_type(string type, float rating, bool is_)
        {
            var strength = Reinforcements.StockStrength(type, 0.1f, rating, 3f);

            Assert.Equal(is_ ? rating : 0f, strength.AntiAir);
            Assert.Equal(0.1f, strength.AntiArmour);
            Assert.Equal(3f, strength.Capture);
        }

        [Fact]
        public void What_leaves_stock_by_any_way_is_no_longer_owed()
        {
            var bought = new BoughtStock<string>();
            bought.Add("tank", 4);
            bought.Add("tank", 1);

            bought.Withdrawn("tank", 3);
            Assert.Equal(2, bought.Owed("tank"));

            bought.Withdrawn("tank", 7);
            bought.Withdrawn("apc", 1);
            Assert.Equal(0, bought.Owed("tank"));
            Assert.Equal(0, bought.Owed("apc"));
            Assert.Empty(bought.Types);
        }

        [Fact]
        public void Surplus_is_held_back_for_a_while_and_then_all_goes()
        {
            var reinforcements = Of();

            Assert.Empty(Release(reinforcements, 0f, null, Tank(), AntiAir()));
            Assert.True(reinforcements.Holding);
            Assert.Empty(Release(reinforcements, 119f, null, Tank(), AntiAir()));

            Assert.Equal(2, Release(reinforcements, 120f, null, Tank(), AntiAir()).Count);
            Assert.False(reinforcements.Holding);
        }

        [Fact]
        public void The_whole_wave_goes_however_little_is_left_of_it_and_the_next_waits_again()
        {
            var reinforcements = Of();
            Release(reinforcements, 0f, null, Tank(2));
            Release(reinforcements, 120f, null, Tank(2));

            Assert.Single(Release(reinforcements, 125f, null, Tank()));
            Release(reinforcements, 130f, null);
            Assert.Empty(Release(reinforcements, 135f, null, Tank()));
        }

        [Fact]
        public void A_large_surplus_goes_at_once()
        {
            Assert.Single(Release(Of(), 0f, null, Tank(8)));
        }

        [Theory]
        [InlineData(PersonalityKind.Aggressive, 0f)]
        [InlineData(PersonalityKind.Gambler, 0f)]
        [InlineData(PersonalityKind.Balanced, 120f)]
        [InlineData(PersonalityKind.Fortress, 300f)]
        [InlineData(PersonalityKind.Methodical, 300f)]
        public void How_long_it_holds_depends_on_the_personality(PersonalityKind kind, float hold)
        {
            var reinforcements = Of(kind);
            if (hold > 0f)
            {
                Assert.Empty(Release(reinforcements, 0f, null, Tank()));
                Assert.Empty(Release(reinforcements, hold - 1f, null, Tank()));
            }
            else
            {
                Assert.Single(Release(reinforcements, 0f, null, Tank()));
                return;
            }
            Assert.Single(Release(reinforcements, hold, null, Tank()));
        }

        [Fact]
        public void What_a_defence_an_air_threat_or_a_supply_need_calls_for_is_not_held()
        {
            var demand = new Demand
            {
                Defence = new MapPoint(1f, 0f), AirThreat = new MapPoint(2f, 0f), Logistics = new MapPoint(3f, 0f)
            };

            var releases = Release(Of(), 0f, demand, Truck(), AntiAir(), Tank());

            Assert.Equal(new[] { "tank", "sam", "truck" }, Types(releases));
            Assert.Equal(new[] { 1f, 2f, 3f }, releases.Select(r => r.At.Value.X).ToArray());
        }

        [Fact]
        public void Only_what_the_urgent_need_calls_for_leaves_while_the_rest_is_held()
        {
            var demand = new Demand { AirThreat = new MapPoint(2f, 0f) };

            Assert.Equal(new[] { "sam" }, Types(Release(Of(), 0f, demand, Truck(), AntiAir(), Tank())));
        }

        [Fact]
        public void Vehicles_that_capture_go_first_to_a_capture_and_anti_air_to_an_attack_under_air_defences()
        {
            var demand = new Demand
            {
                Attack = new MapPoint(1f, 0f), Capture = new MapPoint(1f, 0f), UnderAir = new MapPoint(1f, 0f),
                Front = new MapPoint(9f, 0f)
            };

            var releases = Release(Of(PersonalityKind.Aggressive), 0f, demand, Truck(), Tank(), AntiAir(), Carrier());

            Assert.Equal(new[] { "apc", "sam", "tank", "truck" }, Types(releases));
            Assert.Equal(new[] { 1f, 1f, 1f, 9f }, releases.Select(r => r.At.Value.X).ToArray());
        }

        private static ConvoyOffer Offer(int index, ConvoyKind kind, float cost = 100f, float cooldown = 0f)
        {
            return new ConvoyOffer { Index = index, Kind = kind, Cost = cost, CooldownLeft = cooldown };
        }

        private static readonly ConvoyOffer[] All =
        {
            Offer(0, ConvoyKind.Armour), Offer(1, ConvoyKind.Mechanised), Offer(2, ConvoyKind.AirDefence),
            Offer(3, ConvoyKind.Logistics)
        };

        private static ConvoyOffer Buy(
            Reinforcements reinforcements, Demand demand, float now = 0f, float funds = 1000f,
            float starting = 1000f, ConvoyOffer[] offers = null, params StockVehicle[] surplus)
        {
            return reinforcements.Buy(now, funds, starting, offers ?? All, surplus, demand);
        }

        private static Demand AirThreat()
        {
            return new Demand { AirThreat = new MapPoint(0f, 0f) };
        }

        [Fact]
        public void Nothing_is_bought_without_a_need()
        {
            Assert.Null(Buy(Of(), new Demand { Attack = new MapPoint(0f, 0f) }));
        }

        [Fact]
        public void Air_defence_is_bought_against_an_air_threat_and_armour_for_a_short_attack()
        {
            Assert.Equal(2, Buy(Of(), AirThreat()).Index);
            Assert.Equal(0, Buy(Of(), new Demand { Short = true }).Index);
        }

        [Fact]
        public void Nothing_is_bought_while_stock_that_serves_the_need_waits_to_leave()
        {
            Assert.Null(Buy(Of(), AirThreat(), surplus: AntiAir()));
            Assert.Null(Buy(Of(), new Demand { Short = true }, surplus: Tank(3)));
        }

        [Fact]
        public void The_funds_keep_their_floor()
        {
            Assert.Null(Buy(Of(), AirThreat(), funds: 599f));
            Assert.NotNull(Buy(Of(), AirThreat(), funds: 600f));
            Assert.Null(Buy(Of(), AirThreat(), funds: 0f, starting: 0f));
            // A side that started with nothing earns only what pays its players.
            Assert.Null(Buy(Of(), AirThreat(), funds: 5000f, starting: 0f));
            // A Gambler spends deeper, a Cautious commander less.
            Assert.NotNull(Buy(Of(PersonalityKind.Gambler), AirThreat(), funds: 300f));
            Assert.Null(Buy(Of(PersonalityKind.Cautious), AirThreat(), funds: 700f));
        }

        [Fact]
        public void A_group_still_cooling_down_is_not_bought()
        {
            var offers = new[] { Offer(2, ConvoyKind.AirDefence, cooldown: 1f) };

            Assert.Null(Buy(Of(), AirThreat(), offers: offers));
        }

        [Fact]
        public void Purchases_are_spaced_out()
        {
            var reinforcements = Of();
            Assert.NotNull(Buy(reinforcements, AirThreat()));

            Assert.Null(Buy(reinforcements, AirThreat(), now: 299f));
            Assert.NotNull(Buy(reinforcements, AirThreat(), now: 300f));
        }

        [Fact]
        public void Logistics_are_bought_once_units_have_waited_and_a_Quartermaster_does_not_wait()
        {
            var demand = new Demand { Logistics = new MapPoint(0f, 0f) };
            var reinforcements = Of();

            Assert.Null(Buy(reinforcements, demand));
            Assert.Equal(3, Buy(reinforcements, demand, now: 90f).Index);
            Assert.Equal(3, Buy(Of(PersonalityKind.Quartermaster), demand).Index);
        }

        [Theory]
        [InlineData(PersonalityKind.Balanced, ConvoyKind.AirDefence)]
        [InlineData(PersonalityKind.Cautious, ConvoyKind.AirDefence)]
        [InlineData(PersonalityKind.Fortress, ConvoyKind.AirDefence)]
        [InlineData(PersonalityKind.Methodical, ConvoyKind.AirDefence)]
        [InlineData(PersonalityKind.AirFocused, ConvoyKind.AirDefence)]
        [InlineData(PersonalityKind.Aggressive, ConvoyKind.Armour)]
        [InlineData(PersonalityKind.Gambler, ConvoyKind.Armour)]
        [InlineData(PersonalityKind.Raider, ConvoyKind.Mechanised)]
        [InlineData(PersonalityKind.Quartermaster, ConvoyKind.Logistics)]
        public void Each_personality_has_its_favourite(PersonalityKind kind, ConvoyKind favourite)
        {
            var demand = new Demand
            {
                AirThreat = new MapPoint(0f, 0f), Logistics = new MapPoint(0f, 0f), Short = true
            };
            var reinforcements = Of(kind);
            // Long enough for logistics to count.
            reinforcements.Buy(0f, 0f, 1000f, All, new StockVehicle[0], demand);

            Assert.Equal(favourite, Buy(reinforcements, demand, now: 100f).Kind);
        }

        [Fact]
        public void The_bold_buy_armour_for_an_attack_that_is_not_yet_short()
        {
            var demand = new Demand { Attack = new MapPoint(0f, 0f) };

            Assert.Equal(ConvoyKind.Armour, Buy(Of(PersonalityKind.Aggressive), demand).Kind);
            Assert.Equal(ConvoyKind.Armour, Buy(Of(PersonalityKind.Gambler), demand).Kind);
        }

        [Theory]
        [InlineData(4, 0, 0, 0, ConvoyKind.Armour)]
        [InlineData(0, 4, 1, 0, ConvoyKind.Mechanised)]
        [InlineData(0, 0, 3, 0, ConvoyKind.AirDefence)]
        [InlineData(0, 0, 0, 4, ConvoyKind.Logistics)]
        [InlineData(0, 0, 0, 0, ConvoyKind.None)]
        public void A_convoy_is_what_most_of_it_is(
            int armour, int mechanised, int airDefence, int supply, ConvoyKind kind)
        {
            Assert.Equal(kind, Reinforcements.Classify(armour, mechanised, airDefence, supply));
        }

        private static CommanderScenario World()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("far", "Red", 30000f);
            world.Capture("far", 1f);
            world.Look("far");
            return world;
        }

        [Fact]
        public void A_capture_is_an_attack_that_is_short_without_vehicles_and_not_with_plenty()
        {
            var world = World();
            world.Vehicles(8, 0f);

            var demand = world.Tick().Demand;

            Assert.Equal(30000f, demand.Attack.Value.X);
            Assert.Equal(30000f, demand.Capture.Value.X);
            Assert.False(demand.Short);
            Assert.True(World().Tick().Demand.Short);
        }

        [Fact]
        public void A_threat_to_an_own_base_calls_for_a_defence_there()
        {
            var world = World();
            world.Vehicles(8, 0f);
            world.Enemy("tank", 2000f);

            var demand = world.Tick().Demand;

            Assert.Equal(0f, demand.Defence.Value.X);
        }

        [Fact]
        public void Enemy_aircraft_near_an_own_place_are_an_air_threat_and_the_wary_look_farther()
        {
            var world = World();
            world.EnemyAircraft.Add(new MapPoint(-10000f, 0f));
            Assert.Equal(0f, world.Tick().Demand.AirThreat.Value.X);

            foreach (var kind in new[] { PersonalityKind.Balanced, PersonalityKind.Fortress })
            {
                var far = World();
                far.Personality = kind;
                far.EnemyAircraft.Add(new MapPoint(-25000f, 0f));
                Assert.Equal(kind == PersonalityKind.Fortress, far.Tick().Demand.AirThreat.HasValue);
            }
        }

        [Fact]
        public void Ground_units_waiting_with_no_truck_free_call_for_one()
        {
            var world = World();
            world.TruckNeed = new MapPoint(500f, 0f);

            Assert.Equal(500f, world.Tick().Demand.Logistics.Value.X);
        }
    }
}
