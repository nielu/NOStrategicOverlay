using System.Collections.Generic;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class TravelTests
    {
        private readonly List<MapPoint> measured = new List<MapPoint>();

        private double now;
        private double searchTakes;

        private RoadCache Cache(bool reachable = true)
        {
            return new RoadCache((from, to) =>
            {
                measured.Add(to);
                now += searchTakes;
                return new Route { Metres = 1234f, Reachable = reachable };
            }, () => now);
        }

        private bool StepAt(RoadCache cache, double time)
        {
            now = time;
            return cache.Step();
        }

        private static readonly MapPoint Start = new MapPoint(0f, 0f);

        [Fact]
        public void Route_IsAStraightEstimateUntilTheRoadIsMeasured()
        {
            var cache = Cache();

            var route = cache.Route(Start, new MapPoint(3000f, 4000f));

            Assert.Equal(5000f, route.Metres, 1);
            Assert.True(route.Reachable);
            Assert.True(route.Estimated);
            Assert.Empty(measured);
        }

        [Fact]
        public void Step_SearchesOnceASecondAndEachRouteOnce()
        {
            var cache = Cache();
            for (var i = 1; i <= 3; i++)
            {
                cache.Route(Start, new MapPoint(i * 1000f, 0f));
                cache.Route(Start, new MapPoint(i * 1000f, 0f));
            }

            Assert.Equal(3, cache.Pending);
            Assert.True(StepAt(cache, 1.0));
            Assert.False(StepAt(cache, 1.9));
            Assert.Single(measured);
            Assert.False(cache.Route(Start, new MapPoint(1000f, 0f)).Estimated);
            Assert.True(cache.Route(Start, new MapPoint(3000f, 0f)).Estimated);
            Assert.True(StepAt(cache, 2.0));
            Assert.True(StepAt(cache, 3.0));
            Assert.False(StepAt(cache, 9.0));
            Assert.Equal(3, measured.Count);
        }

        [Theory]
        [InlineData(0.005, 1.0)]
        [InlineData(0.01, 2.0)]
        [InlineData(2.0, 5.0)]
        public void Step_BacksOffAfterASlowSearch(double takes, double wait)
        {
            var cache = Cache();
            searchTakes = takes;
            cache.Route(Start, new MapPoint(1000f, 0f));
            cache.Route(Start, new MapPoint(2000f, 0f));

            Assert.True(StepAt(cache, 10.0));

            Assert.Equal(takes, cache.LastSearchSeconds, 6);
            Assert.False(StepAt(cache, 10.0 + wait - 0.001));
            Assert.True(StepAt(cache, 10.0 + wait + 0.001));
        }

        [Fact]
        public void SearchTimesAreAveraged()
        {
            var cache = Cache();
            cache.Route(Start, new MapPoint(1000f, 0f));
            cache.Route(Start, new MapPoint(2000f, 0f));
            searchTakes = 0.01;
            StepAt(cache, 10.0);
            searchTakes = 0.03;
            StepAt(cache, 20.0);

            Assert.Equal(2, cache.Searches);
            Assert.Equal(0.02, cache.AverageSearchSeconds, 6);
        }

        [Fact]
        public void Route_QueuesNoMoreThanTheCap()
        {
            var cache = Cache();
            for (var i = 1; i <= RoadCache.MaxPending + 5; i++)
                cache.Route(Start, new MapPoint(i * 1000f, 0f));

            Assert.Equal(RoadCache.MaxPending, cache.Pending);

            StepAt(cache, 1.0);
            var dropped = new MapPoint((RoadCache.MaxPending + 1) * 1000f, 0f);
            cache.Route(Start, dropped);

            Assert.Equal(RoadCache.MaxPending, cache.Pending);
        }

        [Fact]
        public void Route_IsSharedByPointsInTheSameCell()
        {
            var cache = Cache();
            cache.Route(Start, new MapPoint(1000f, 0f));
            StepAt(cache, 1.0);

            var route = cache.Route(new MapPoint(100f, 100f), new MapPoint(1100f, 0f));

            Assert.Equal(1234f, route.Metres);
            Assert.Equal(0, cache.Pending);
        }

        [Fact]
        public void NoEstimateIsTrustedToATargetMeasuredAsCutOff()
        {
            var island = new MapPoint(20000f, 0f);
            var cache = new RoadCache(
                (from, to) => new Route { Metres = 1f, Reachable = from.X > 15000f }, () => now);
            cache.Route(Start, island);
            StepAt(cache, 1.0);

            // From somewhere not measured yet.
            Assert.False(cache.Route(new MapPoint(3000f, 0f), island).Reachable);
            // Other targets are estimated as before.
            Assert.True(cache.Route(Start, new MapPoint(0f, 9000f)).Reachable);

            // Once any road there is found, estimates to it are trusted again.
            cache.Route(new MapPoint(18000f, 0f), island);
            for (var i = 2; cache.Pending > 0; i++)
                StepAt(cache, i);
            Assert.True(cache.Route(new MapPoint(7000f, 0f), island).Reachable);
        }

        [Fact]
        public void Seconds_AreInfiniteWhenThereIsNoWayOrNoSpeed()
        {
            var there = new Route { Metres = 1000f, Reachable = true };

            Assert.Equal(100f, Travel.Seconds(there, 10f), 3);
            Assert.Equal(float.PositiveInfinity, Travel.Seconds(there, 0f));
            Assert.Equal(float.PositiveInfinity, Travel.Seconds(new Route { Metres = 1000f }, 10f));
        }
    }
}
