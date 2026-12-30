using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class RoadRouteTests
    {
        /// <summary>A road through the given x, z pairs.</summary>
        private static IList<MapPoint> Road(params float[] points)
        {
            return Enumerable.Range(0, points.Length / 2)
                .Select(i => new MapPoint(points[2 * i], points[2 * i + 1])).ToList();
        }

        /// <summary>Ten kilometres along x, a point every 500 metres.</summary>
        private static IList<MapPoint> Long()
        {
            return Enumerable.Range(0, 21).Select(i => new MapPoint(i * 500f, 0f)).ToList();
        }

        private static float Length(
            MapPoint start, MapPoint end, MapPoint firstNode, IList<MapPoint> startRoad, IList<MapPoint> endRoad,
            params IList<MapPoint>[] edges)
        {
            return RoadRoute.Length(start, end, firstNode, edges, startRoad, endRoad);
        }

        private static MapPoint At(float x, float z = 0f)
        {
            return new MapPoint(x, z);
        }

        [Fact]
        public void Length_OnOneRoadIsOnlyTheStretchBetween()
        {
            var road = Long();

            Assert.Equal(500f, Length(At(4000f), At(4500f), At(0f), road, road), 1);
            Assert.Equal(500f, Length(At(4500f), At(4000f), At(0f), road, road), 1);
        }

        [Fact]
        public void Length_TrimsTheFirstAndLastEdgeTheEndsAreOn()
        {
            var road = Long();

            Assert.Equal(500f, Length(At(4000f), At(4500f), At(0f), road, road, road), 1);
        }

        [Fact]
        public void Length_AddsTheWayToTheRoadAndOffIt()
        {
            var road = Long();

            Assert.Equal(800f, Length(At(4000f, 100f), At(4500f, -200f), At(0f), road, road), 1);
        }

        [Fact]
        public void Length_IncludesPartOfTheRoadBeforeTheFirstNodeAndAfterTheLast()
        {
            var before = Road(-1000f, 0f, -500f, 0f, 0f, 0f);
            var edge = Road(2000f, 0f, 0f, 0f);
            var after = Road(3000f, 0f, 2500f, 0f, 2000f, 0f);

            // 500 back to the first node, the edge, 500 on from the last one.
            Assert.Equal(3000f, Length(At(-500f), At(2500f), At(0f), before, after, edge), 1);
        }

        [Fact]
        public void Length_ThroughASingleNodeUsesBothRoads()
        {
            var one = Road(0f, 0f, 0f, 500f, 0f, 1000f);
            var other = Road(1000f, 0f, 500f, 0f, 0f, 0f);

            Assert.Equal(1000f, Length(At(0f, 500f), At(500f), At(0f), one, other), 1);
        }

        [Fact]
        public void Length_TakesTheParallelRoadTheEndIsOn()
        {
            var straight = Road(0f, 0f, 1000f, 0f);
            var around = Road(0f, 0f, 0f, 500f, 1000f, 500f, 1000f, 0f);

            // Along the other road, not the edge the search chose.
            Assert.Equal(1000f, Length(At(0f, 500f), At(1000f, 500f), At(0f), around, around, straight), 1);
        }
    }
}
