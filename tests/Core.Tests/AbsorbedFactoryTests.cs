using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Factories that stand inside a base's radius belong to that base's label.</summary>
    public class AbsorbedFactoryTests
    {
        [Fact]
        public void A_loose_factory_inside_the_radius_is_part_of_the_base()
        {
            var label = Assert.Single(Build(World(Base(), Loose("f", 900))));
            Assert.Equal(SiteKind.Airbase, label.Kind);
            Assert.Equal("Base b1\nIFV factory 47% (7:12)", label.Text);
            Assert.Equal(1, label.FactoryCount);
            Assert.Single(label.Deliveries);
        }

        [Fact]
        public void It_joins_the_factories_the_base_already_has()
        {
            var b = Base();
            b.Factories.Add(Factory());
            var label = Assert.Single(Build(World(b, Loose("f", 900))));
            Assert.Equal("Base b1\nIFV factory ×2 47% (7:12)", label.Text);
            Assert.Single(b.Factories);
        }

        [Fact]
        public void One_outside_the_radius_keeps_its_own_site()
        {
            var labels = Build(World(Base(), Loose("f", 1100)));
            Assert.Equal(new[] { SiteKind.Airbase, SiteKind.FactorySite }, labels.Select(l => l.Kind));
        }

        [Fact]
        public void Factories_outside_do_not_cluster_with_the_ones_taken_in()
        {
            var labels = Build(World(Base(), Loose("in", 900), Loose("out", 2000)));
            var site = labels.Single(l => l.Kind == SiteKind.FactorySite);
            Assert.Equal("out", site.Id);
            Assert.Equal(1, site.FactoryCount);
        }

        [Fact]
        public void The_nearest_base_of_the_same_side_takes_it()
        {
            var labels = Build(World(Base("far"), Base("near", x: 800), Base("foe", Side.Enemy, 600),
                Loose("f", 600)));
            Assert.Equal(1, labels.Single(l => l.Id == "near").FactoryCount);
            Assert.Equal(0, labels.Single(l => l.Id == "far").FactoryCount);
            Assert.DoesNotContain(labels, l => l.Kind == SiteKind.FactorySite);
        }

        [Fact]
        public void A_base_of_another_side_does_not_take_it()
        {
            var labels = Build(World(Base(side: Side.Enemy), Loose("f", 100)));
            Assert.Single(labels, l => l.Kind == SiteKind.FactorySite);
        }

        [Fact]
        public void A_carrier_takes_none()
        {
            var carrier = Base();
            carrier.Carrier = true;
            var labels = Build(World(carrier, Loose("f", 100)));
            Assert.Single(labels, l => l.Kind == SiteKind.FactorySite);
        }

        [Fact]
        public void A_destroyed_one_asks_the_base_for_repair()
        {
            var label = Assert.Single(Build(World(Base(), Loose("f", 100, info: Factory(destroyed: true)))));
            Assert.Contains(label.Requests, r => r.Kind == RequestKind.Repair && r.SiteId == "b1");
        }

        [Fact]
        public void Fog_counts_only_known_factories_at_an_enemy_base()
        {
            var world = World(Base(side: Side.Enemy), Loose("seen", 100, side: Side.Enemy),
                Loose("unseen", 200, side: Side.Enemy, known: false));
            var label = Assert.Single(Build(world));
            Assert.Equal("Base b1\nFactories ×1\nNEEDS: CAPTURE", label.Text);
            Assert.Equal(1, label.FactoryCount);
            Assert.Empty(label.Deliveries);
        }

        [Fact]
        public void Reveal_shows_them_all_in_detail()
        {
            var world = World(Base(side: Side.Enemy), Loose("unseen", 200, side: Side.Enemy, known: false));
            var label = Assert.Single(Build(world, reveal: true));
            Assert.Equal(1, label.FactoryCount);
            Assert.Single(label.Deliveries);
        }
    }
}
