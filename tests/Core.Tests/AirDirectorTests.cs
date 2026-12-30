using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirDirectorTests
    {
        private const AirCapability Fighter = AirCapability.AntiAir;

        private readonly AirDirector director = new AirDirector();

        private static AirUnit Unit(string id, string spawnedFor = null)
        {
            return new AirUnit { Id = id, Can = Fighter, SpawnedFor = spawnedFor };
        }

        private static AirMission Cap(int wanted, params string[] aircraft)
        {
            return new AirMission
            {
                Kind = AirMissionKind.Cap, TargetId = "home", Wanted = wanted, Aircraft = aircraft.ToList()
            };
        }

        private void Take(IEnumerable<string> known, params AirMission[] missions)
        {
            director.Take(new AirPlan { Missions = missions.ToList() }, known, 100f, 90f);
        }

        private Dictionary<string, AirMission> Directions(float now, params AirUnit[] flying)
        {
            return director.Directions(flying, now, id => id.StartsWith("dead"));
        }

        [Fact]
        public void An_aircraft_is_sent_to_the_mission_the_plan_put_it_on()
        {
            Take(new[] { "a", "b" }, Cap(2, "a"));

            var on = Directions(110f, Unit("a"), Unit("b"));

            Assert.Equal("Cap:home", on["a"].Key);
            Assert.False(on.ContainsKey("b"));
        }

        [Fact]
        public void A_spent_aircraft_is_handed_back()
        {
            Take(new[] { "a" }, Cap(1, "a"));
            var unit = Unit("a");
            unit.Spent = true;

            Assert.Empty(Directions(110f, unit));
        }

        [Fact]
        public void Nothing_is_directed_once_the_plan_has_stopped_updating()
        {
            Take(new[] { "a" }, Cap(1, "a"));

            Assert.Single(Directions(190f, Unit("a")));
            Assert.Empty(Directions(191f, Unit("a")));
        }

        [Fact]
        public void Nothing_is_directed_after_a_cancel()
        {
            Take(new[] { "a" }, Cap(1, "a"));
            director.Cancel();

            Assert.Empty(Directions(110f, Unit("a")));
        }

        [Fact]
        public void A_new_aircraft_goes_to_what_it_was_put_up_for_without_waiting_for_a_plan()
        {
            Take(new[] { "coming:1" }, Cap(1, "coming:1"));

            Assert.Equal("Cap:home", Directions(110f, Unit("a", "Cap:home"))["a"].Key);
        }

        [Fact]
        public void No_more_new_aircraft_than_the_mission_wants()
        {
            Take(new string[0], Cap(2, "old"));

            var on = Directions(110f, Unit("old"), Unit("a", "Cap:home"), Unit("b", "Cap:home"));

            Assert.Equal(new[] { "a", "old" }, on.Keys.OrderBy(k => k));
        }

        [Fact]
        public void An_aircraft_the_plan_left_free_is_not_taken_back()
        {
            Take(new[] { "a" }, Cap(2));

            Assert.Empty(Directions(110f, Unit("a", "Cap:home")));
        }

        [Fact]
        public void A_mission_whose_targets_are_all_destroyed_is_over()
        {
            var dead = new AirMission
            {
                Kind = AirMissionKind.Dead, TargetId = "sam", Wanted = 1, Aircraft = new List<string> { "a" },
                Members = new List<string> { "dead1", "sam2" }
            };
            Take(new[] { "a" }, dead);
            Assert.Single(Directions(110f, Unit("a")));

            dead.Members = new List<string> { "dead1", "dead2" };
            Take(new[] { "a" }, dead);

            Assert.Empty(Directions(110f, Unit("a")));
        }
    }
}
