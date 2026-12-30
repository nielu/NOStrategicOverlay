using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class PlayerWatchTests
    {
        private class Plane
        {
            public bool ShotDown;
        }

        private readonly PlayerWatch watch = new PlayerWatch();

        private List<PlayerChange> Update(params SeenPlayer[] players)
        {
            return watch.Update(players, a => ((Plane)a).ShotDown);
        }

        private static SeenPlayer Player(string key, string side, Plane aircraft = null)
        {
            return new SeenPlayer { Key = key, Side = side, Aircraft = aircraft };
        }

        [Fact]
        public void A_player_who_is_gone_leaves_that_sides_board()
        {
            Assert.Empty(Update(Player("a", "Blue"), Player("b", "Red")));
            var change = Update(Player("b", "Red")).Single();
            Assert.Equal("a", change.Key);
            Assert.Equal("Blue", change.Side);
            Assert.True(change.Left);
            Assert.Empty(Update(Player("b", "Red")));
        }

        [Fact]
        public void Changing_side_is_leaving_the_old_one()
        {
            Update(Player("a", "Blue"));
            var change = Update(Player("a", "Red")).Single();
            Assert.Equal("Blue", change.Side);
            Assert.True(change.Left);
            change = Update(Player("a", null)).Single();
            Assert.Equal("Red", change.Side);
            Assert.Empty(Update());
        }

        [Fact]
        public void A_shot_down_aircraft_releases_the_claims_once()
        {
            var plane = new Plane();
            Update(Player("a", "Blue", plane));
            plane.ShotDown = true;
            var change = Update(Player("a", "Blue", plane)).Single();
            Assert.False(change.Left);
            Assert.Equal("Blue", change.Side);
            Assert.Empty(Update(Player("a", "Blue", plane)));
        }

        [Fact]
        public void The_old_aircraft_is_still_checked_after_it_is_gone_from_the_player()
        {
            var plane = new Plane();
            Update(Player("a", "Blue", plane));
            plane.ShotDown = true;
            Assert.False(Update(Player("a", "Blue", new Plane())).Single().Left);

            var next = new Plane();
            Update(Player("a", "Blue", next));
            Assert.Empty(Update(Player("a", "Blue")));
            next.ShotDown = true;
            Assert.Single(Update(Player("a", "Blue")));
        }

        [Fact]
        public void Coming_back_from_a_sortie_keeps_the_claims()
        {
            Update(Player("a", "Blue", new Plane()));
            Assert.Empty(Update(Player("a", "Blue")));
            Assert.Empty(Update(Player("a", "Blue", new Plane())));
        }

        [Fact]
        public void Forgetting_everything_reports_nothing()
        {
            Update(Player("a", "Blue"));
            watch.Reset();
            Assert.Empty(Update());
        }
    }
}
