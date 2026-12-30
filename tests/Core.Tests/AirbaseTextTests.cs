using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirbaseTextTests
    {
        [Fact]
        public void Off_returns_nothing()
        {
            Assert.Empty(Build(World(Base()), mode: LabelMode.Off));
        }

        [Fact]
        public void Label_carries_id_kind_position_and_side()
        {
            var label = Assert.Single(Build(World(Base("x", Side.Enemy, 5, 7))));
            Assert.Equal("x", label.Id);
            Assert.Equal(SiteKind.Airbase, label.Kind);
            Assert.Equal(5, label.Position.X);
            Assert.Equal(7, label.Position.Z);
            Assert.Equal(Side.Enemy, label.Side);
        }

        [Fact]
        public void Bare_base_is_name_only()
        {
            Assert.Equal("Base b1", Text(Base()));
        }

        [Fact]
        public void Stats_are_joined_on_one_line()
        {
            var b = Base();
            b.BuildingsTotal = 16;
            b.BuildingsDestroyed = 3;
            b.HangarsTotal = 6;
            b.HangarsUsable = 4;
            b.HasWarheadStorage = true;
            b.ControlBalance = 0.625f;
            b.Capturable = false;
            b.Carrier = true;
            Assert.Equal("Base b1\nBuildings 81% · Hangars 4/6 · Warheads 0 · Control 62%", Text(b));
        }

        [Theory]
        [InlineData(3, "Buildings 0%")]
        [InlineData(-1, "Buildings 100%")]
        public void Buildings_percent_is_clamped(int destroyed, string expected)
        {
            var b = Base(side: Side.Enemy);
            b.Capturable = false;
            b.BuildingsTotal = 2;
            b.BuildingsDestroyed = destroyed;
            Assert.Equal("Base b1\n" + expected, Text(b, reveal: true));
        }

        [Fact]
        public void Warheads_need_storage()
        {
            var b = Base();
            b.Warheads = 3;
            Assert.Equal("Base b1", Text(b));
        }

        [Theory]
        [InlineData(0f, "Base b1")]
        [InlineData(0.625f, "Base b1\nCapture 62%")]
        [InlineData(1f, "Base b1")]
        public void Neutral_base_shows_capture_progress(float balance, string expected)
        {
            var b = Base(side: Side.Neutral);
            b.ControlBalance = balance;
            b.Capturable = false;
            Assert.Equal(expected, Text(b));
        }

        [Theory]
        [InlineData(-0.5f, "Control 0%")]
        [InlineData(float.NaN, "Control 0%")]
        [InlineData(0.999f, "Control 99%")]
        public void Control_percent_is_clamped_and_floored(float balance, string expected)
        {
            var b = Base();
            b.ControlBalance = balance;
            b.Capturable = false;
            Assert.Equal("Base b1\n" + expected, Text(b));
        }
    }
}
