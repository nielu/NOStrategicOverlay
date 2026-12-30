using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class OperationMemberTests
    {
        [Fact]
        public void Support_needs_name_their_units_and_buildings()
        {
            var needs = SupportNeeds.From(
                new[]
                {
                    new RearmWait { Id = "a", Position = new MapPoint(0f, 0f) },
                    new RearmWait { Id = "b", Position = new MapPoint(10f, 0f) }
                },
                new[] { new DamagedSite { Id = "base", Count = 1, Ids = new List<string> { "hangar" } } },
                new MissionSite[0], "us", 2000f);
            Assert.Equal(new[] { "a", "b" }, needs.Single(n => n.Kind == OperationKind.Rearm).Members);
            Assert.Equal(new[] { "hangar" }, needs.Single(n => n.Kind == OperationKind.Repair).Members);
        }

        [Fact]
        public void Attacks_and_suppressions_name_their_members()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Vehicles(6, 0f);
            world.Enemy("radar", 20000f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("depot", 20300f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("radar", 0.2f);
            world.Destroy("depot", 0.1f);
            var strike = world.Tick().Operations.Single(o => o.Kind == OperationKind.Strike);
            Assert.Equal(new[] { "radar", "depot" }, strike.Members);

            world.Enemy("sam1", 20000f, 11000f, strength: 0f, airRange: 10000f);
            world.Enemy("sam2", 20100f, 11000f, strength: 0f, airRange: 10000f);
            var suppression = world.Tick(1f).Operations.Single(o => o.Kind == OperationKind.SuppressAirDefence);
            Assert.Equal(new[] { "sam1", "sam2" }, suppression.Members);
        }

        [Fact]
        public void Defences_name_their_threats()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Vehicles(6, 0f);
            world.Enemy("tank", 3000f);
            var defence = world.Tick().Operations.Single(o => o.Kind == OperationKind.Defend);
            Assert.Equal(new[] { "tank" }, defence.Members);
        }
    }
}
