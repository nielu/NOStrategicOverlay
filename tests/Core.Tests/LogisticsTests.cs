using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class LogisticsTests
    {
        private static List<SiteRequest> Requests(WorldSnapshot world, LabelMode mode = LabelMode.Full)
        {
            return OverlayBuilder.Requests(world, new OverlayOptions { Mode = mode });
        }

        private static SiteRequest Request(string name, RequestKind kind, float x = 0, int count = 1)
        {
            return new SiteRequest
            {
                SiteId = name, SiteName = name, Kind = kind, Count = count, Position = new MapPoint(x, 0)
            };
        }

        [Fact]
        public void AFriendlyBaseListsItsRequests()
        {
            var b = Base(x: 100);
            b.BuildingsRepairable = 1;
            b.ControlBalance = 0.5f;
            var requests = Requests(World(b, Unit("u1", 100, served: true), Unit("u2", 100)));

            Assert.Equal(new[] { RequestKind.Repair, RequestKind.Rearm, RequestKind.Defend },
                requests.Select(r => r.Kind));
            Assert.All(requests, r => Assert.Equal("Base b1", r.SiteName));
            Assert.All(requests, r => Assert.Equal(100, r.Position.X));
            var rearm = requests.Single(r => r.Kind == RequestKind.Rearm);
            Assert.Equal(2, rearm.Count);
            Assert.Equal(1, rearm.Served);
        }

        [Fact]
        public void FactorySitesAndFieldsAreListed()
        {
            var destroyed = Loose("f1", 5000, info: Factory(destroyed: true));
            var requests = Requests(World(destroyed, Unit("u1", 20000)));
            Assert.Equal(new[] { "Factory site:Repair", "Field:Rearm" },
                requests.Select(r => r.SiteName + ":" + r.Kind));
        }

        [Fact]
        public void EnemyAndNeutralSitesAreNotListed()
        {
            var enemy = Base("e", Side.Enemy);
            enemy.BuildingsRepairable = 1;
            Assert.Empty(Requests(World(enemy, Base("n", Side.Neutral, 5000),
                Loose("f1", 20000, side: Side.Enemy, info: Factory(destroyed: true)))));
        }

        [Fact]
        public void RequestsDoNotDependOnTheLabelMode()
        {
            var b = Base();
            b.ControlBalance = 0.5f;
            Assert.Single(Requests(World(b), LabelMode.Off));
        }

        [Fact]
        public void SortedByKindThenDistance()
        {
            var list = LogisticsList.Arrange(new[]
            {
                Request("a", RequestKind.Rearm, 100), Request("b", RequestKind.Repair, 200),
                Request("c", RequestKind.Defend, 900), Request("d", RequestKind.Defend, 300)
            }, new MapPoint(0, 0), 10);

            Assert.Equal(new[] { "d", "c", "b", "a" }, list.Rows.Select(r => r.Request.SiteName));
            Assert.Equal(300, list.Rows[0].Distance);
            Assert.Equal(0, list.More);
        }

        [Fact]
        public void SortedByNameWithoutAnAircraft()
        {
            var list = LogisticsList.Arrange(new[]
            {
                Request("Zulu", RequestKind.Rearm, 1), Request("alpha", RequestKind.Rearm, 900)
            }, null, 10);

            Assert.Equal(new[] { "alpha", "Zulu" }, list.Rows.Select(r => r.Request.SiteName));
            Assert.All(list.Rows, r => Assert.Null(r.Distance));
        }

        [Fact]
        public void RowsAreLimited()
        {
            var requests = Enumerable.Range(0, 13).Select(i => Request("s" + i, RequestKind.Repair));
            var list = LogisticsList.Arrange(requests, null, 10);
            Assert.Equal(10, list.Rows.Count);
            Assert.Equal(3, list.More);
        }

        [Theory]
        [InlineData(RequestKind.Defend, 0, "DEFEND")]
        [InlineData(RequestKind.Repair, 0, "REPAIR")]
        [InlineData(RequestKind.Rearm, 3, "REARM x3")]
        public void RowTextIsPlainAscii(RequestKind kind, int count, string expected)
        {
            // The list uses the game's themed fonts, which have no multiplication sign.
            Assert.Equal(expected, LogisticsList.Text(Request("a", kind, count: count)));
        }
    }
}
