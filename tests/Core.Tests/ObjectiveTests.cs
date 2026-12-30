using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class ObjectiveTests
    {
        [Fact]
        public void ObjectiveAtABaseFollowsTheName()
        {
            var lines = Build(World(Base(), Objective("o1", 500))).Single().Text.Split('\n');
            Assert.Equal("Base b1", lines[0]);
            Assert.Equal("★ Capture airbase 55%", lines[1]);
        }

        [Fact]
        public void PercentIsOmittedForAnObjectiveWithSeveralPositions()
        {
            var text = Build(World(Base(), Objective("o1", single: false))).Single().Text;
            Assert.Contains("★ Capture airbase\n", text + "\n");
            Assert.DoesNotContain("55%", text);
        }

        [Theory]
        [InlineData(float.NaN, "0%")]
        [InlineData(1.5f, "100%")]
        [InlineData(0.999f, "99%")]
        public void PercentIsClampedAndFloored(float percent, string expected)
        {
            Assert.Contains("★ Capture airbase " + expected,
                Build(World(Base(), Objective("o1", percent: percent))).Single().Text);
        }

        [Fact]
        public void EachDistinctObjectiveGetsOneLine()
        {
            var world = World(Base(),
                Objective("o1", 0, single: false), Objective("o1", 100, single: false),
                Objective("o2", 0, name: "Destroy radar", single: false));
            var stars = Build(world).Single().Text.Split('\n').Where(l => l.StartsWith("★")).ToList();
            Assert.Equal(new[] { "★ Capture airbase", "★ Destroy radar" }, stars);
        }

        [Theory]
        [InlineData(LabelMode.Full)]
        [InlineData(LabelMode.Compact)]
        public void ObjectivesShowUnderFogInBothModes(LabelMode mode)
        {
            var enemy = Base(side: Side.Enemy);
            Assert.Contains("★ Capture airbase 55%",
                Build(World(enemy, Objective("o1")), false, mode).Single().Text);
        }

        [Fact]
        public void TheNearestContainingBaseTakesTheObjective()
        {
            var labels = Build(World(Base("b1"), Base("b2", x: 1500), Objective("o1", 900)));
            Assert.Contains("★", labels.Single(l => l.Id == "b2").Text);
            Assert.DoesNotContain("★", labels.Single(l => l.Id == "b1").Text);
        }

        [Fact]
        public void OutsideABaseTheNearestFactorySiteTakesIt()
        {
            var labels = Build(World(Base(), Loose("f1", 3000), Loose("f2", 9000), Objective("o1", 4000)));
            Assert.Equal("f1", labels.Single(l => l.Text.Contains("★")).Id);
        }

        [Fact]
        public void AnObjectiveElsewhereIsIgnored()
        {
            var labels = Build(World(Base(), Loose("f1", 30000), Unit("u1", 50000), Objective("o1", 50000)));
            Assert.DoesNotContain(labels, l => l.Text.Contains("★"));
        }

        [Fact]
        public void AForeignCarrierTakesObjectivesWhereItIsShown()
        {
            var carrier = Base(side: Side.Enemy);
            carrier.Carrier = true;
            carrier.LastKnownPosition = new MapPoint(20000, 0);
            Assert.Contains("★", Build(World(carrier, Objective("o1", 20000))).Single().Text);
            Assert.DoesNotContain("★", Build(World(carrier, Objective("o1"))).Single().Text);
        }

        [Fact]
        public void AirbaseAtReturnsNullOutsideEveryRadius()
        {
            var bases = new[] { Base("b1"), Base("b2", x: 1500) };
            Assert.Equal("b2", OverlayBuilder.AirbaseAt(bases, new MapPoint(900, 0)).Id);
            Assert.Null(OverlayBuilder.AirbaseAt(bases, new MapPoint(9000, 0)));
        }
    }
}
