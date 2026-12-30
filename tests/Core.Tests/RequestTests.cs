using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class RequestTests
    {
        private static string Needs(BaseSnapshot b, params RearmSnapshot[] units)
        {
            var items = new object[units.Length + 1];
            items[0] = b;
            units.CopyTo(items, 1);
            var text = Assert.Single(Build(World(items))).Text;
            var at = text.IndexOf("NEEDS: ", System.StringComparison.Ordinal);
            return at < 0 ? null : text.Substring(at);
        }

        [Fact]
        public void Destroyed_building_needs_repair()
        {
            var b = Base();
            b.BuildingsTotal = 2;
            b.BuildingsDestroyed = 1;
            b.BuildingsRepairable = 1;
            Assert.Equal("NEEDS: REPAIR", Needs(b));
        }

        [Fact]
        public void Destroyed_factory_needs_repair()
        {
            var b = Base();
            b.Factories.Add(Factory(destroyed: true));
            Assert.Equal("NEEDS: REPAIR", Needs(b));
        }

        [Fact]
        public void Carrier_is_never_repaired_defended_or_captured()
        {
            foreach (var side in new[] { Side.Friendly, Side.Enemy, Side.Neutral })
            {
                var b = Base(side: side);
                b.Carrier = true;
                b.LastKnownPosition = b.Position;
                b.BuildingsTotal = 2;
                b.BuildingsDestroyed = 1;
                b.BuildingsRepairable = 1;
                b.ControlBalance = 0.5f;
                Assert.Null(Needs(b));
            }
        }

        [Fact]
        public void Waiting_units_are_counted()
        {
            Assert.Equal("NEEDS: REARM ×2", Needs(Base(), Unit("u1"), Unit("u2")));
            Assert.Equal("NEEDS: REARM ×2 (1 on the way)", Needs(Base(), Unit("u1"), Unit("u2", served: true)));
        }

        [Fact]
        public void Contested_friendly_base_needs_defence()
        {
            var b = Base();
            b.ControlBalance = 0.5f;
            Assert.Equal("NEEDS: DEFEND", Needs(b));
        }

        [Fact]
        public void No_defence_when_not_capturable()
        {
            var b = Base();
            b.ControlBalance = 0.5f;
            b.Capturable = false;
            Assert.Null(Needs(b));
        }

        [Theory]
        [InlineData(Side.Enemy)]
        [InlineData(Side.Neutral)]
        public void Other_bases_can_be_captured(Side side)
        {
            var b = Base(side: side);
            b.BuildingsTotal = 2;
            b.BuildingsDestroyed = 1;
            b.BuildingsRepairable = 1;
            Assert.Equal("NEEDS: CAPTURE", Needs(b));
            b.Capturable = false;
            Assert.Null(Needs(b));
        }

        [Fact]
        public void Requests_are_ordered()
        {
            var b = Base();
            b.BuildingsTotal = 2;
            b.BuildingsDestroyed = 1;
            b.BuildingsRepairable = 1;
            b.ControlBalance = 0.5f;
            Assert.Equal("NEEDS: REPAIR · REARM ×1 · DEFEND", Needs(b, Unit("u1")));
        }
    }
}
