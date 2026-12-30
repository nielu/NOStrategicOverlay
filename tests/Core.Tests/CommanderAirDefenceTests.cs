using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Air defences are suppressed as groups, which keep their names while any member remains.</summary>
    public class CommanderAirDefenceTests
    {
        private static CommanderScenario World(int vehicles = 8)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            world.Capture("near", 0.5f);
            world.Look("near");
            return world;
        }

        private static Contact Sam(CommanderScenario world, string id, float x, float z)
        {
            return world.Enemy(id, x, z, strength: 0f, airRange: 10000f);
        }

        private static Operation Suppression(Plan plan)
        {
            Assert.NotNull(plan.MainAttack);
            Assert.Equal(OperationKind.SuppressAirDefence, plan.MainAttack.Kind);
            return plan.MainAttack;
        }

        [Fact]
        public void AirDefencesSideBySide_AreOneTarget_AtTheirMiddle()
        {
            var world = World();
            Sam(world, "sam1", 20000f, 5000f);
            Sam(world, "sam2", 20000f, 6000f);

            var plan = world.Tick();

            var main = Suppression(plan);
            Assert.Equal("sam1", main.TargetId);
            Assert.Equal("near", main.For);
            Assert.Equal(5500f, main.Position.Z);
            Assert.Single(plan.Decisions, d => d.Kind == OperationKind.SuppressAirDefence);
        }

        [Fact]
        public void TheGroupKeepsItsName_WhenTheMemberItWasNamedAfterDies()
        {
            var world = World();
            var first = Sam(world, "sam1", 20000f, 5000f);
            Sam(world, "sam2", 20000f, 6000f);
            world.Tick();

            world.Contacts.Remove(first);
            var main = Suppression(world.Tick(45f));

            Assert.Equal("sam1", main.TargetId);
            Assert.Equal(0f, main.Since);
            Assert.Equal(6000f, main.Position.Z);
        }

        [Fact]
        public void TheGroupStaysWithMostOfItsMembers_WhenOneDrivesOff()
        {
            var world = World();
            var first = Sam(world, "sam1", 20000f, 5000f);
            Sam(world, "sam2", 20000f, 5500f);
            Sam(world, "sam3", 20000f, 6000f);
            world.Tick();

            first.Position = new MapPoint(20000f, -6000f);
            var main = Suppression(world.Tick(45f));

            Assert.Equal("sam1", main.TargetId);
            Assert.Equal(5750f, main.Position.Z);
        }

        [Fact]
        public void TheOneThatDroveOff_IsAGroupOfItsOwn()
        {
            var world = World();
            var first = Sam(world, "sam1", 20000f, 5000f);
            Sam(world, "sam2", 20000f, 5500f);
            Sam(world, "sam3", 20000f, 6000f);
            world.Tick();

            first.Position = new MapPoint(20000f, -6000f);
            var plan = world.Tick(45f);

            Assert.Equal(2, plan.Decisions.Count(d => d.Kind == OperationKind.SuppressAirDefence));
        }

        [Fact]
        public void ARunningSuppression_DoesNotTurnToAnotherGroup_HoweverMuchBetter()
        {
            var world = World();
            var own = Sam(world, "sam1", 20000f, 8000f);
            Assert.Equal("sam1", Suppression(world.Tick()).TargetId);

            // Much nearer and just seen, where its own was last seen long ago.
            Sam(world, "sam2", 11000f, 0f).LastSeen = 400f;
            var plan = world.Tick(400f);

            Assert.Equal("sam1", Suppression(plan).TargetId);
            var other = Assert.Single(plan.Decisions, d => d.TargetId == "sam2");
            Assert.True(other.Score.Total > plan.MainAttack.Score.Total * world.Options.KeepMargin);
            Assert.Equal(Verdict.Lost, other.Verdict);
            Assert.False(own.Disproved);
        }

        [Fact]
        public void ARunningSuppression_IsLeft_WhenItsGroupIsGone()
        {
            var world = World();
            var own = Sam(world, "sam1", 20000f, 8000f);
            Sam(world, "sam2", 20000f, -8000f);
            var first = Suppression(world.Tick()).TargetId;

            world.Contacts.RemoveAll(c => c.Id == first);

            Assert.NotEqual(first, Suppression(world.Tick(45f)).TargetId);
        }

        [Fact]
        public void InAnEvenSplit_TheGroupStaysWithTheMemberNearerWhereItWas()
        {
            var world = World();
            var first = Sam(world, "sam1", 20000f, 5000f);
            Sam(world, "sam2", 20000f, 5500f);
            world.Tick();

            first.Position = new MapPoint(20000f, -6000f);
            var main = Suppression(world.Tick(45f));

            Assert.Equal("sam1", main.TargetId);
            Assert.Equal(5500f, main.Position.Z);
        }

        [Fact]
        public void WhenGroupsMerge_TheOneBeingSuppressedKeepsItsName()
        {
            var world = World();
            var other = Sam(world, "sam1", 20000f, 8000f);
            Sam(world, "sam2", 15000f, -3000f);
            Assert.Equal("sam2", Suppression(world.Tick()).TargetId);

            other.Position = new MapPoint(15000f, -2500f);
            var main = Suppression(world.Tick(45f));

            Assert.Equal("sam2", main.TargetId);
            Assert.Equal(0f, main.Since);
        }

        /// <summary>A holding side asks more of a new attack, but not of the one it is clearing the way for.</summary>
        [Fact]
        public void ARunningSuppression_IsNotDroppedByAHoldingSidesCaution()
        {
            var world = World(8);
            for (var i = 0; i < 4; i++)
                world.Enemy("e" + i, 20000f + i * 10f);
            for (var i = 0; i < 10; i++)
                world.Enemy("x" + i, 60000f + i * 10f);
            Sam(world, "sam1", 20000f, 8000f);
            var patience = world.Options.Patience;
            world.Options.Patience = 0f;
            var first = world.Tick();
            world.Options.Patience = patience;
            Assert.Equal(Stance.Hold, first.Stance);
            Suppression(first);

            var plan = world.Tick(45f);

            Assert.Equal("sam1", Suppression(plan).TargetId);
        }

        [Fact]
        public void SuppressionsWithNothingBetweenThem_AreCountedAfresh()
        {
            var world = World();
            world.Options.MaxSuppressSeconds = 1000f;
            Sam(world, "sam1", 20000f, 8000f);
            Suppression(world.Tick());

            var goal = world.Goals.Single();
            world.Goals.Clear();
            Assert.Null(world.Tick(45f).MainAttack);
            world.Goals.Add(goal);

            Suppression(world.Tick(3000f));
        }

        [Fact]
        public void TimeSuspendedForADefence_IsNotCountedAsSuppression()
        {
            var world = World();
            world.Options.MaxSuppressSeconds = 100f;
            world.Options.Patience = 0f;
            Sam(world, "sam1", 20000f, 8000f).Strength = new Strength(3f, 1f, 0f);
            Suppression(world.Tick());

            var raiders = Enumerable.Range(0, 7).Select(i => world.Enemy("r" + i, 3000f + i * 10f)).ToList();
            foreach (var now in new[] { 45f, 500f })
            {
                raiders.ForEach(r => r.LastSeen = now);
                Assert.Null(world.Tick(now).MainAttack);
            }
            world.Contacts.RemoveAll(raiders.Contains);
            Suppression(world.Tick(700f));

            // About 1450 s of drive: without the 655 s of waiting this would be past the limit.
            Suppression(world.Tick(1900f));
            Assert.Equal(OperationKind.Capture, world.Tick(3000f).MainAttack.Kind);
        }

        [Fact]
        public void OneGroupAfterAnother_DoesNotPutOffTheAttackForEver()
        {
            var world = World();
            world.Options.MaxSuppressSeconds = 1000f;
            Sam(world, "sam1", 20000f, 8000f);
            Sam(world, "sam2", 20000f, -8000f);
            var first = Suppression(world.Tick()).TargetId;
            world.Contacts.RemoveAll(c => c.Id == first);
            Suppression(world.Tick(900f));

            var plan = world.Tick(3000f);

            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
            Assert.True(plan.MainAttack.Score.AirDefence < 1f);
            Assert.Equal(OperationKind.Capture, world.Tick(3045f).MainAttack.Kind);
        }
    }
}
