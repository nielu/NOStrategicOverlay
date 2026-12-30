using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class SiteTests
    {
        [Fact]
        public void Loose_factories_cluster_by_single_linkage_at_the_centroid()
        {
            var label = Assert.Single(Build(World(Loose("f3", 0), Loose("f1", 1400), Loose("f2", 2800, 300))));
            Assert.Equal("f1", label.Id);
            Assert.Equal(SiteKind.FactorySite, label.Kind);
            Assert.Equal(Side.Friendly, label.Side);
            Assert.Equal(1400, label.Position.X, 3);
            Assert.Equal(100, label.Position.Z, 3);
            Assert.Equal("Factory site\nIFV factory ×3 47% (7:12)", label.Text);
        }

        [Fact]
        public void Distant_or_differently_sided_factories_stay_apart()
        {
            var labels = Build(World(Loose("a"), Loose("b", 1600), Loose("c", 100, side: Side.Enemy)));
            Assert.Equal(new[] { "a", "b", "c" }, labels.Select(l => l.Id).OrderBy(i => i));
        }

        [Fact]
        public void Destroyed_factory_at_a_friendly_site_needs_repair()
        {
            var label = Assert.Single(Build(World(Loose("a", info: Factory(destroyed: true)))));
            Assert.Equal("Factory site\nIFV factory destroyed\nNEEDS: REPAIR", label.Text);
        }

        [Fact]
        public void Unit_goes_to_the_nearest_friendly_base_containing_it()
        {
            var labels = Build(World(Base("far"), Base("near", x: 800), Base("foe", Side.Enemy, 600),
                Unit("u", 600)));
            Assert.Contains("REARM ×1", labels.Single(l => l.Id == "near").Text);
            Assert.DoesNotContain("REARM", labels.Single(l => l.Id == "far").Text);
            Assert.DoesNotContain("REARM", labels.Single(l => l.Id == "foe").Text);
            Assert.Equal(3, labels.Count);
        }

        [Fact]
        public void Unit_outside_the_base_radius_is_a_field_label()
        {
            var labels = Build(World(Base(), Unit("u", 50000)));
            Assert.DoesNotContain("REARM", labels.Single(l => l.Id == "b1").Text);
            Assert.Equal(SiteKind.Field, labels.Single(l => l.Id == "u").Kind);
        }

        [Fact]
        public void A_factory_can_merge_two_existing_sites()
        {
            var label = Assert.Single(Build(World(Loose("a", 0), Loose("c", 2800), Loose("b", 1400))));
            Assert.Equal("a", label.Id);
            Assert.Equal(1400, label.Position.X, 3);
        }

        [Fact]
        public void A_unit_can_merge_two_existing_fields()
        {
            var label = Assert.Single(Build(World(Unit("a", 0), Unit("c", 2800), Unit("b", 1400))));
            Assert.Equal("Field\nNEEDS: REARM ×3", label.Text);
        }

        [Fact]
        public void Base_wins_over_a_closer_factory_site()
        {
            var labels = Build(World(Base(), Loose("f", 1100), Unit("u", 900)));
            Assert.Contains("REARM ×1", labels.Single(l => l.Id == "b1").Text);
            Assert.DoesNotContain("REARM", labels.Single(l => l.Id == "f").Text);
        }

        [Fact]
        public void Unit_near_any_member_of_a_friendly_site_is_assigned_to_it()
        {
            var label = Assert.Single(Build(World(Loose("a"), Loose("b", 1400), Unit("u", 2800, served: true))));
            Assert.Equal("Factory site\nIFV factory ×2 47% (7:12)\nNEEDS: REARM ×1 (1 on the way)", label.Text);
        }

        [Fact]
        public void Enemy_sites_get_no_units()
        {
            var labels = Build(World(Loose("a", side: Side.Enemy), Unit("u")), reveal: true);
            Assert.Equal(2, labels.Count);
            Assert.DoesNotContain("REARM", labels.Single(l => l.Id == "a").Text);
        }

        [Fact]
        public void Remaining_units_cluster_into_field_labels()
        {
            var labels = Build(World(Unit("u9", 0), Unit("u2", 1000), Unit("u5", 9000)));
            Assert.Equal(2, labels.Count);
            var field = labels.Single(l => l.Id == "u2");
            Assert.Equal(SiteKind.Field, field.Kind);
            Assert.Equal(Side.Friendly, field.Side);
            Assert.Equal(500, field.Position.X, 3);
            Assert.Equal("Field\nNEEDS: REARM ×2", field.Text);
            Assert.Equal("Field\nNEEDS: REARM ×1", labels.Single(l => l.Id == "u5").Text);
        }
    }
}
