using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class FactoryLineTests
    {
        private static string Lines(params FactoryInfo[] factories)
        {
            var b = Base();
            b.Carrier = true; // no REPAIR line
            b.Factories.AddRange(factories);
            return Text(b).Substring("Base b1\n".Length);
        }

        [Fact]
        public void Single_factory_shows_progress_and_time()
        {
            Assert.Equal("IFV factory 47% (7:12)", Lines(Factory()));
        }

        [Fact]
        public void Several_of_a_product_use_the_soonest_standing_one()
        {
            Assert.Equal("IFV factory ×3 47% (7:12) [1 destroyed]", Lines(
                Factory(progress: 0.1f, seconds: 900),
                Factory(),
                Factory(progress: 0.9f, seconds: 5, destroyed: true)));
        }

        [Fact]
        public void All_destroyed()
        {
            Assert.Equal("IFV factory ×3 destroyed",
                Lines(Factory(destroyed: true), Factory(destroyed: true), Factory(destroyed: true)));
            Assert.Equal("IFV factory destroyed", Lines(Factory(destroyed: true)));
        }

        [Fact]
        public void Products_get_one_line_each_in_name_order()
        {
            Assert.Equal("IFV factory 47% (7:12)\nTank factory 47% (7:12)", Lines(Factory("Tank"), Factory()));
        }

        [Fact]
        public void At_most_six_lines_then_a_count()
        {
            var lines = Lines("ABCDEFGH".Select(c => Factory(c.ToString())).ToArray()).Split('\n');
            Assert.Equal(7, lines.Length);
            Assert.StartsWith("F factory", lines[5]);
            Assert.Equal("+2 more", lines[6]);
        }

        [Theory]
        [InlineData(1.5f, -3f, "100% (0:00)")]
        [InlineData(-1f, 59.9f, "0% (0:59)")]
        [InlineData(0.999f, 3725f, "99% (62:05)")]
        public void Progress_and_time_are_clamped(float progress, float seconds, string expected)
        {
            Assert.Equal("IFV factory " + expected, Lines(Factory(progress: progress, seconds: seconds)));
        }
    }
}
