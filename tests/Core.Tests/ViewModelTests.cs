using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class ViewModelTests
    {
        private static BaseSnapshot FullBase(Side side)
        {
            var b = Base(side: side);
            b.BuildingsTotal = 8;
            b.BuildingsDestroyed = 3;
            b.BuildingsRepairable = 2;
            b.HangarsTotal = 3;
            b.HangarsUsable = 2;
            b.HasWarheadStorage = true;
            b.Warheads = 5;
            b.Factories.Add(Factory());
            b.Factories.Add(Factory("Tank", destroyed: true));
            return b;
        }

        private static SiteLabel Label(BaseSnapshot b, bool reveal = false, LabelMode mode = LabelMode.Full)
        {
            return Build(World(b), reveal, mode).Single();
        }

        [Theory]
        [InlineData(LabelMode.Full)]
        [InlineData(LabelMode.Compact)]
        public void Friendly_base_carries_structured_data_in_both_modes(LabelMode mode)
        {
            var label = Label(FullBase(Side.Friendly), mode: mode);
            Assert.Equal("Base b1", label.Name);
            Assert.True(label.Detailed);
            Assert.False(label.NameOnly);
            Assert.Equal(8, label.Health.Total);
            Assert.Equal(5, label.Health.Standing);
            Assert.Equal(2, label.Health.Repairable);
            Assert.Equal(62, label.Health.Percent);
            Assert.Equal(0.625f, label.Health.StandingFraction, 3);
            Assert.Equal(0.25f, label.Health.RepairableFraction, 3);
            Assert.Equal(3, label.HangarsTotal);
            Assert.Equal(2, label.HangarsUsable);
            Assert.Equal(5, label.Warheads);
            Assert.Equal(2, label.FactoryCount);
            Assert.Null(label.Contest);
            Assert.Equal(new[] { RequestKind.Repair }, label.Requests.Select(r => r.Kind));
        }

        [Fact]
        public void A_base_without_buildings_or_storage_has_no_gauges()
        {
            var label = Label(Base());
            Assert.Null(label.Health);
            Assert.Null(label.Warheads);
            Assert.Equal(0, label.HangarsTotal);
            Assert.Empty(label.Deliveries);
            Assert.Empty(label.Destroyed);
            Assert.Empty(label.Objectives);
            Assert.Empty(label.Requests);
        }

        [Theory]
        [InlineData(Side.Enemy)]
        [InlineData(Side.Neutral)]
        public void Fog_hides_every_detail_and_an_idle_base_is_name_only(Side side)
        {
            var b = FullBase(side);
            b.Factories[0].Known = true;
            var label = Label(b);
            Assert.False(label.Detailed);
            Assert.True(label.NameOnly);
            Assert.False(label.CaptureInProgress);
            Assert.Null(label.Health);
            Assert.Equal(0, label.HangarsTotal);
            Assert.Equal(0, label.HangarsUsable);
            Assert.Null(label.Warheads);
            Assert.Empty(label.Deliveries);
            Assert.Empty(label.Destroyed);
            Assert.Equal(1, label.FactoryCount);
            Assert.Equal(new[] { RequestKind.Capture }, label.Requests.Select(r => r.Kind));
        }

        [Fact]
        public void Revealed_enemy_base_is_detailed()
        {
            var label = Label(FullBase(Side.Enemy), reveal: true);
            Assert.True(label.Detailed);
            Assert.False(label.NameOnly);
            Assert.Equal(5, label.Warheads);
            Assert.Single(label.Deliveries);
        }

        [Fact]
        public void Contested_owned_base_splits_the_ring_between_owner_and_capturer()
        {
            var b = Base(side: Side.Enemy);
            b.ControlBalance = 0.416f;
            var label = Label(b);
            Assert.True(label.CaptureInProgress);
            Assert.False(label.NameOnly);
            Assert.Equal(0.416f, label.Contest.OwnerShare, 3);
            Assert.Equal(0.584f, label.Contest.CaptureProgress, 3);
            Assert.Equal(41, label.Contest.OwnerPercent);
            Assert.Equal(59, label.Contest.CapturePercent);
        }

        [Fact]
        public void Neutral_capture_progress_is_the_control_balance()
        {
            var b = Base(side: Side.Neutral);
            b.ControlBalance = 0.35f;
            var label = Label(b);
            Assert.True(label.CaptureInProgress);
            Assert.Equal(0.35f, label.Contest.CaptureProgress, 3);
            Assert.Equal(35, label.Contest.CapturePercent);
        }

        [Fact]
        public void Untouched_neutral_base_is_not_contested()
        {
            var b = Base(side: Side.Neutral);
            b.ControlBalance = 0;
            Assert.Null(Label(b).Contest);
        }

        [Fact]
        public void Contested_friendly_base_has_a_contest_but_is_not_a_capture()
        {
            var b = Base();
            b.ControlBalance = 0.64f;
            var label = Label(b);
            Assert.Equal(64, label.Contest.OwnerPercent);
            Assert.False(label.CaptureInProgress);
        }

        [Fact]
        public void Objective_stays_out_of_the_tag_of_an_idle_enemy_base()
        {
            var enemy = Base(side: Side.Enemy);
            var label = Build(World(enemy, Objective("o1"))).Single();
            Assert.False(label.ObjectiveInTag);
            var objective = Assert.Single(label.Objectives);
            Assert.Equal("Capture airbase", objective.Name);
            Assert.Equal(55, objective.Percent);

            enemy.ControlBalance = 0.5f;
            Assert.True(Build(World(enemy, Objective("o1"))).Single().ObjectiveInTag);
            Assert.True(Build(World(Base(), Objective("o1"))).Single().ObjectiveInTag);
        }

        [Fact]
        public void Objectives_are_distinct_sorted_and_without_percent_over_several_positions()
        {
            var label = Build(World(Base(),
                Objective("o2", name: "Destroy radar", single: false), Objective("o1", single: false),
                Objective("o1", 100, single: false))).Single();
            Assert.Equal(new[] { "Capture airbase", "Destroy radar" }, label.Objectives.Select(o => o.Name));
            Assert.All(label.Objectives, o => Assert.Null(o.Percent));
        }

        [Fact]
        public void Deliveries_share_a_row_per_finish_second_soonest_first()
        {
            var b = Base();
            b.Factories.Add(Factory("Tank", 0.2f, 540.9f));
            b.Factories.Add(Factory("IFV", 0.8f, 94.7f));
            b.Factories.Add(Factory("APC", 0.2f, 540.1f));
            b.Factories.Add(Factory("Tank", 0.2f, 540.5f));
            var label = Label(b);

            Assert.Equal(new[] { 94, 540 }, label.Deliveries.Select(d => d.Seconds));
            Assert.Equal(0.8f, label.Deliveries[0].Progress01, 3);
            Assert.Equal(new[] { "APC×1", "Tank×2" },
                label.Deliveries[1].Products.Select(p => p.Product + "×" + p.Count));
            Assert.Equal(4, label.FactoryCount);
        }

        [Fact]
        public void Factories_within_two_seconds_of_the_soonest_share_its_row()
        {
            var b = Base();
            b.Factories.Add(Factory("Tank", seconds: 541.1f));
            b.Factories.Add(Factory("IFV", seconds: 540.9f));
            b.Factories.Add(Factory("APC", seconds: 542.9f));
            // More than 2 s after the row's soonest, though close to its neighbour.
            b.Factories.Add(Factory("SAM", seconds: 543f));
            var label = Label(b);

            Assert.Equal(new[] { 540, 543 }, label.Deliveries.Select(d => d.Seconds));
            Assert.Equal(new[] { "APC", "IFV", "Tank" }, label.Deliveries[0].Products.Select(p => p.Product));
        }

        [Fact]
        public void Destroyed_factories_are_grouped_and_say_whether_they_can_be_repaired()
        {
            var b = Base();
            b.Factories.Add(Factory("Tank", destroyed: true));
            b.Factories.Add(Factory("Tank", destroyed: true, repairable: false));
            b.Factories.Add(Factory("Tank", destroyed: true));
            var label = Label(b);
            Assert.Empty(label.Deliveries);
            Assert.Equal(new[] { "Tank 2 True", "Tank 1 False" },
                label.Destroyed.Select(d => d.Product + " " + d.Count + " " + d.Repairable));
        }

        [Fact]
        public void Friendly_factory_site_health_counts_its_factories()
        {
            var label = Build(World(Loose("a"), Loose("b", 100, info: Factory(destroyed: true)),
                Loose("c", 200, info: Factory(destroyed: true, repairable: false)))).Single();
            Assert.Equal("Factory site", label.Name);
            Assert.Equal(3, label.Health.Total);
            Assert.Equal(1, label.Health.Standing);
            Assert.Equal(1, label.Health.Repairable);
            Assert.Equal(3, label.FactoryCount);
            Assert.Single(label.Deliveries);
            Assert.Equal(2, label.Destroyed.Count);
        }

        [Fact]
        public void Fogged_factory_site_carries_only_the_known_count()
        {
            var label = Build(World(Loose("a", side: Side.Enemy, info: Factory(destroyed: true)),
                Loose("b", 100, side: Side.Enemy, known: false))).Single();
            Assert.False(label.Detailed);
            Assert.False(label.NameOnly);
            Assert.Null(label.Health);
            Assert.Empty(label.Deliveries);
            Assert.Empty(label.Destroyed);
            Assert.Equal(1, label.FactoryCount);
        }

        [Fact]
        public void Field_carries_its_rearm_request()
        {
            var label = Build(World(Unit("u1", served: true), Unit("u2"))).Single();
            Assert.Equal("Field", label.Name);
            var request = Assert.Single(label.Requests);
            Assert.Equal(2, request.Count);
            Assert.Equal(1, request.Served);
        }

        [Fact]
        public void Foreign_carrier_is_marked_as_last_known()
        {
            var carrier = Base(side: Side.Enemy);
            carrier.Carrier = true;
            carrier.LastKnownPosition = new MapPoint(5000, 0);
            var label = Label(carrier);
            Assert.True(label.Carrier);
            Assert.True(label.LastKnown);
            Assert.False(Label(carrier, reveal: true).LastKnown);
        }

        [Fact]
        public void Priority_orders_defend_objective_rearm_repair_capture_production_rest()
        {
            var defend = Base("defend"); defend.ControlBalance = 0.5f;
            var objective = Base("objective", x: 10000);
            var rearm = Base("rearm", x: 20000);
            var repair = Base("repair", x: 30000); repair.BuildingsRepairable = 1;
            var capture = Base("capture", Side.Enemy, 40000); capture.ControlBalance = 0.5f;
            var production = Base("production", x: 50000);
            for (var i = 0; i < 60; i++)
                production.Factories.Add(Factory());
            var warheads = Base("warheads", x: 60000); warheads.HasWarheadStorage = true; warheads.Warheads = 50;
            var quiet = Base("quiet", x: 70000);
            var world = World(quiet, warheads, production, capture, repair, rearm, objective, defend,
                Objective("o1", 10000));
            for (var i = 0; i < 30; i++)
                world.Rearm.Add(Unit("u" + i, 20000));

            var order = Build(world).OrderByDescending(l => l.Priority).Select(l => l.Id);
            Assert.Equal(new[]
            {
                "defend", "objective", "rearm", "repair", "capture", "production", "warheads", "quiet"
            }, order);
        }

        [Fact]
        public void An_objective_hidden_from_the_tag_raises_no_priority()
        {
            Assert.Equal(0, Build(World(Base(side: Side.Enemy), Objective("o1"))).Single().Priority);
        }
    }
}
