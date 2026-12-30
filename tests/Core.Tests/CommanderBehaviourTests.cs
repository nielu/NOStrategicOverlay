using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Cases the two-commander simulation found.</summary>
    public class CommanderBehaviourTests
    {
        private static CommanderScenario World(int vehicles)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            return world;
        }

        [Fact]
        public void GroupOnItsWayFromTheAssemblyPoint_KeepsStriking()
        {
            var world = World(8);
            world.Capture("near", 0.5f);
            // Guns that reach far push the assembly point well back.
            world.Enemy("e1", 20000f).GroundRange = 6000f;
            var assembly = world.Tick().MainAttack.Assembly.Value;

            // All of them have left the assembly point and are not yet inside the base.
            for (var i = 0; i < world.Units.Count; i++)
                world.Units[i].Position = new MapPoint(16000f + i * 10f, 0f);
            var plan = world.Tick(45f);

            Assert.True(world.Units[0].Position.X - assembly.X > world.Options.GatherRadius);
            Assert.Equal(Phase.Strike, plan.MainAttack.Phase);
        }

        [Fact]
        public void VanguardAheadOfTheAssemblyPoint_CountsAsGathered()
        {
            var world = World(8);
            world.Capture("near", 0.5f);
            world.Enemy("e1", 20000f).GroundRange = 6000f;
            world.Tick();

            for (var i = 0; i < 4; i++)
                world.Units[i].Position = new MapPoint(16000f + i * 10f, 0f);

            Assert.Equal(Phase.Strike, world.Tick(45f).MainAttack.Phase);
        }

        [Fact]
        public void AttackThatWentInUnderAirDefence_DoesNotTurnBackWhenSuppressingBecomesPossible()
        {
            var world = World(8);
            world.Capture("near", 0.5f);
            world.Look("near");
            world.Enemy("sam", 20000f, 5000f, strength: 0f, airRange: 10000f);
            var guards = Enumerable.Range(0, 8).Select(i => world.Enemy("g" + i, 20000f + i * 10f, 5000f)).ToList();
            Assert.Equal(OperationKind.Capture, world.Tick().MainAttack.Kind);

            foreach (var guard in guards)
                world.Contacts.Remove(guard);
            var plan = world.Tick(45f);

            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
        }

        [Fact]
        public void VehiclesWithNothingElseToDo_JoinTheMainAttack()
        {
            var world = World(20);
            world.Capture("near", 0.5f);
            world.Look("near");

            var plan = world.Tick();

            var placed = plan.Operations.Sum(o => o.Units.Count) + plan.Reserve.Count
                + plan.Garrisons.Values.Sum(g => g.Count);
            Assert.Equal(20, placed);
            Assert.True(plan.MainAttack.Units.Count >= 10);
        }

        [Fact]
        public void GoalTooStrong_ALesserBaseIsTakenMeanwhile()
        {
            var world = World(6);
            world.Site("other", "", 0f, 20000f);
            world.Capture("near", 1f);
            for (var i = 0; i < 8; i++)
                world.Enemy("e" + i, 20000f + i * 10f);
            world.Look("other");

            var plan = world.Tick();

            Assert.Equal("other", plan.MainAttack.TargetId);
            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
        }

        [Fact]
        public void GoalTooStrong_AnUnscoutedLesserBaseIsReconnoitred()
        {
            var world = World(6);
            world.Site("other", "", 0f, 20000f);
            world.Capture("near", 1f);
            for (var i = 0; i < 8; i++)
                world.Enemy("e" + i, 20000f + i * 10f);

            var plan = world.Tick();

            Assert.Contains(plan.Operations, o => o.Kind == OperationKind.Recon && o.TargetId == "other");
        }

        [Fact]
        public void GoalWithinReach_OtherBasesAreLeftAlone()
        {
            var world = World(8);
            world.Site("other", "", 0f, 20000f);
            world.Capture("near", 0.5f);
            world.Look("near");

            var plan = world.Tick();

            Assert.Equal("near", plan.MainAttack.TargetId);
            Assert.DoesNotContain(plan.Operations, o => o.TargetId == "other");
        }
    }
}
