using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class FogAndModeTests
    {
        private static BaseSnapshot FullBase(Side side)
        {
            var b = Base(side: side);
            b.BuildingsTotal = 4;
            b.BuildingsDestroyed = 1;
            b.BuildingsRepairable = 1;
            b.HangarsTotal = 2;
            b.HangarsUsable = 2;
            b.HasWarheadStorage = true;
            b.Warheads = 5;
            b.ControlBalance = 0.5f;
            b.Factories.Add(Factory());
            b.Factories.Add(Factory("Tank", destroyed: true));
            return b;
        }

        [Theory]
        [InlineData(Side.Enemy, "Control 50%")]
        [InlineData(Side.Neutral, "Capture 50%")]
        public void Fogged_base_shows_name_control_and_capture_only(Side side, string control)
        {
            Assert.Equal("Base b1\n" + control + "\nNEEDS: CAPTURE", Text(FullBase(side)));
        }

        [Fact]
        public void Revealed_enemy_base_shows_details_but_only_asks_for_capture()
        {
            Assert.Equal(
                "Base b1\nBuildings 75% · Hangars 2/2 · Warheads 5 · Control 50%\n" +
                "IFV factory 47% (7:12)\nTank factory destroyed\nNEEDS: CAPTURE",
                Text(FullBase(Side.Enemy), reveal: true));
        }

        [Fact]
        public void Friendly_base_shows_everything()
        {
            Assert.Equal(
                "Base b1\nBuildings 75% · Hangars 2/2 · Warheads 5 · Control 50%\n" +
                "IFV factory 47% (7:12)\nTank factory destroyed\nNEEDS: REPAIR · DEFEND",
                Text(FullBase(Side.Friendly)));
        }

        [Theory]
        [InlineData(Side.Enemy, "Control 50%")]
        [InlineData(Side.Neutral, "Capture 50%")]
        public void Fogged_base_counts_known_factories_without_product_or_progress(Side side, string control)
        {
            var b = FullBase(side);
            b.Factories[1].Known = true;
            b.Factories.Add(Factory());
            b.Factories[2].Known = true;
            Assert.Equal("Base b1\n" + control + "\nFactories ×2\nNEEDS: CAPTURE", Text(b));
            Assert.Equal("Base b1\nNEEDS: CAPTURE", Text(b, mode: LabelMode.Compact));
        }

        [Theory]
        [InlineData(Side.Friendly, false)]
        [InlineData(Side.Enemy, true)]
        public void Detailed_base_has_no_factory_count_line(Side side, bool reveal)
        {
            var b = FullBase(side);
            b.Factories[0].Known = true;
            Assert.DoesNotContain("Factories ×", Text(b, reveal));
        }

        [Theory]
        [InlineData(Side.Enemy)]
        [InlineData(Side.Neutral)]
        public void Fogged_site_counts_known_factories_only(Side side)
        {
            var label = Assert.Single(Build(World(
                Loose("a", 0, side: side, known: false),
                Loose("b", 100, side: side),
                Loose("c", 300, side: side, info: Factory(destroyed: true)))));
            Assert.Equal("Factory site\nFactories ×2", label.Text);
            // unknown factories must not leak through the id or the position
            Assert.Equal("b", label.Id);
            Assert.Equal(200, label.Position.X, 3);
        }

        [Fact]
        public void Site_with_no_known_factory_is_absent()
        {
            Assert.Empty(Build(World(Loose("a", side: Side.Enemy, known: false))));
        }

        [Fact]
        public void Revealed_site_shows_products_without_requests()
        {
            var label = Assert.Single(Build(World(
                Loose("a", side: Side.Enemy, known: false, info: Factory(destroyed: true))), reveal: true));
            Assert.Equal("Factory site\nIFV factory destroyed", label.Text);
        }

        [Fact]
        public void Compact_keeps_name_and_needs()
        {
            Assert.Equal("Base b1\nNEEDS: REPAIR · DEFEND", Text(FullBase(Side.Friendly), mode: LabelMode.Compact));
            Assert.Equal("Base b1", Text(Base(), mode: LabelMode.Compact));

            var labels = Build(World(Loose("f"), Unit("u", 9000)), mode: LabelMode.Compact);
            Assert.Equal("Factory site", labels.Single(l => l.Id == "f").Text);
            Assert.Equal("Field\nNEEDS: REARM ×1", labels.Single(l => l.Id == "u").Text);
        }

        [Fact]
        public void Numbers_ignore_the_current_culture()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            var culture = (System.Globalization.CultureInfo)previous.Clone();
            culture.NumberFormat.NegativeSign = "~";
            culture.DateTimeFormat.TimeSeparator = ".";
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = culture;
                var b = Base();
                b.Warheads = -1;
                b.HasWarheadStorage = true;
                b.Factories.Add(Factory());
                Assert.Equal("Base b1\nWarheads -1\nIFV factory 47% (7:12)", Text(b));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }
    }
}
