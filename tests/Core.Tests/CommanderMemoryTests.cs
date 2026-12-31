using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>What the commander carries from tick to tick.</summary>
    public class CommanderMemoryTests
    {
        private static CommanderScenario World(int vehicles = 8)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            return world;
        }

        private static CommanderScenario TwoTargets(float near, float other)
        {
            var world = World();
            world.Site("other", "Red", 0f, 20000f);
            world.Capture("near", near);
            world.Capture("other", other);
            world.Look("near");
            world.Look("other");
            return world;
        }

        private static List<Contact> Defenders(CommanderScenario world, int count)
        {
            var added = new List<Contact>();
            for (var i = 0; i < count; i++)
                added.Add(world.Enemy("d" + world.Contacts.Count, 20000f + world.Contacts.Count * 10f));
            return added;
        }

        [Fact]
        public void RunningAttack_IsKeptUnlessARivalIsAQuarterBetter()
        {
            var world = TwoTargets(0.5f, 0.45f);
            Assert.Equal("near", world.Tick().MainAttack.TargetId);

            world.Goals[1].Value = 0.55f;
            var kept = world.Tick(45f);
            Assert.Equal("near", kept.MainAttack.TargetId);
            Assert.Equal(0f, kept.MainAttack.Since);
            Assert.Contains("25 %", kept.Decisions.Single(d => d.TargetId == "other").Reason);

            world.Goals[1].Value = 0.7f;
            Assert.Equal("other", world.Tick(90f).MainAttack.TargetId);
        }

        [Fact]
        public void RunningAttack_GoesOnWithSomeReinforcement_IsGivenUpWhenFarTooWeak_AndNotRetriedAtOnce()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            Defenders(world, 3);
            Assert.NotNull(world.Tick().MainAttack);

            var some = Defenders(world, 2);
            Assert.NotNull(world.Tick(45f).MainAttack);

            var more = Defenders(world, 3);
            Assert.Null(world.Tick(90f).MainAttack);

            world.Contacts.RemoveAll(c => some.Contains(c) || more.Contains(c));
            var cooling = world.Tick(135f);
            Assert.Null(cooling.MainAttack);
            var decision = cooling.Decisions.Single(d => d.Kind == OperationKind.Capture);
            Assert.Contains("given up", decision.Reason);
            // While it cools down it is not scored, so it is not what comes next either.
            Assert.Equal(0f, decision.Score.Total);
            Assert.Null(CommanderBrief.From(cooling, (id, at) => id).Next);

            Assert.NotNull(world.Tick(90f + world.Options.Cooldown + 1f).MainAttack);
        }

        [Fact]
        public void AttackWithNoResult_IsGivenUpInTheEnd()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            world.Tick();

            // The allowance starts with the drive there: 20 km at 15 m/s.
            Assert.NotNull(world.Tick(world.Options.MaxAttackSeconds + 1300f).MainAttack);
            Assert.Null(world.Tick(world.Options.MaxAttackSeconds + 1340f).MainAttack);
        }

        [Fact]
        public void FarTarget_IsNotGivenUpWhileStillOnTheWay()
        {
            var world = World();
            world.Site("distant", "Red", 0f, 60000f);
            world.Capture("distant", 0.5f);
            System.Func<Plan, bool> scouting = plan =>
                plan.Operations.Any(o => o.Kind == OperationKind.Recon && o.TargetId == "distant");
            Assert.True(scouting(world.Tick()));

            // 4000 s of road.
            Assert.True(scouting(world.Tick(world.Options.MaxReconSeconds + 1f)));
        }

        [Fact]
        public void ClearedTarget_IsAttackedNext()
        {
            var world = TwoTargets(0.5f, 0.45f);
            var sam = world.Enemy("sam", 20000f, 5000f, strength: 0f, airRange: 10000f);
            Assert.Equal(OperationKind.SuppressAirDefence, world.Tick().MainAttack.Kind);

            world.Contacts.Remove(sam);
            world.Goals[1].Value = 0.55f;

            Assert.Equal("near", world.Tick(45f).MainAttack.TargetId);
        }

        [Fact]
        public void HoldingSide_AsksForMore_UntilItHasWaitedLongEnough()
        {
            var world = World();
            world.Site("far", "Red", 60000f);
            world.Capture("near", 0.5f);
            world.Look("near");
            Defenders(world, 4);
            for (var i = 0; i < 4; i++)
                world.Enemy("f" + i, 60000f + i * 10f);

            var first = world.Tick();
            Assert.Equal(Stance.Hold, first.Stance);
            Assert.Null(first.MainAttack);

            Assert.NotNull(world.Tick(world.Options.Patience + 1f).MainAttack);
        }

        [Fact]
        public void RebuildingSide_TakesOnlyWhatIsUndefended()
        {
            var world = TwoTargets(0.9f, 0.1f);
            world.Units.RemoveRange(2, 6);
            world.Site("far", "Red", 60000f);
            Defenders(world, 1);
            for (var i = 0; i < 10; i++)
                world.Enemy("f" + i, 60000f + i * 10f);

            var plan = world.Tick();

            Assert.Equal(Stance.Rebuild, plan.Stance);
            Assert.Equal("other", plan.MainAttack.TargetId);
            Assert.Contains("rebuild", plan.Decisions.Single(d => d.TargetId == "near").Reason);
        }

        [Fact]
        public void NearEqualTargets_AreChosenBySeed_AndTheSameSeedChoosesTheSame()
        {
            var picks = new List<string>();
            for (var seed = 0; seed < 20; seed++)
            {
                var first = TwoTargets(0.5f, 0.5f);
                var again = TwoTargets(0.5f, 0.5f);
                first.Seed = again.Seed = seed;
                var pick = first.Tick().MainAttack.TargetId;
                Assert.Equal(pick, again.Tick().MainAttack.TargetId);
                picks.Add(pick);
            }
            Assert.Contains("near", picks);
            Assert.Contains("other", picks);
        }

        [Fact]
        public void UnitsStayOnTheirOperation_UnlessAnotherIsClearlyNearer()
        {
            var world = World();
            // Or every new vehicle joins, wherever it is.
            world.Options.SparesJoinAttack = false;
            world.Capture("near", 0.5f);
            world.Look("near");
            var before = world.Tick().MainAttack.Units;

            world.Vehicles(1, 2000f, prefix: "x");
            Assert.Equal(before, world.Tick(45f).MainAttack.Units);

            world.Vehicles(1, 12000f, prefix: "y");
            Assert.Contains(world.Units.Last().Id, world.Tick(90f).MainAttack.Units);
        }

        [Fact]
        public void Defence_IsNotDroppedAsSoonAsTheThreatFades()
        {
            var kept = World();
            kept.Enemy("a", 4000f);
            kept.Tick();
            var cold = World();
            cold.Enemy("a", 4000f);

            Assert.Contains(kept.Tick(450f).Operations, o => o.Kind == OperationKind.Defend);
            Assert.DoesNotContain(cold.Tick(450f).Operations, o => o.Kind == OperationKind.Defend);
        }

        [Fact]
        public void Recon_IsKept_AndGivenUpInTheEnd()
        {
            var world = World();
            world.Options.MaxRecon = 1;
            world.Site("other", "Red", 0f, 20000f);
            world.Capture("near", 0.5f);
            world.Capture("other", 0.45f);
            Assert.Equal("near", world.Tick().Operations.Single().TargetId);

            world.Goals[1].Value = 0.55f;
            Assert.Equal("near", world.Tick(45f).Operations.Single().TargetId);

            Assert.Equal("other", world.Tick(world.Options.MaxReconSeconds + 1340f).Operations.Single().TargetId);
        }

        [Fact]
        public void LostScout_IsNotReplacedAtOnce_ButTheReconStands()
        {
            var world = World();
            world.Capture("near", 0.5f);
            var scout = world.Tick().Operations.Single().Units.Single();

            world.Units.RemoveAll(u => u.Id == scout);
            var plan = world.Tick(45f);

            // Aircraft and players can still look: only the vehicle is held back.
            var recon = Assert.Single(plan.Operations);
            Assert.Empty(recon.Units);
            var decision = plan.Decisions.Single(d => d.Kind == OperationKind.Recon);
            Assert.False(decision.GivenUp);
            Assert.Contains("lost", decision.Reason);
            Assert.Empty(world.Tick(90f).Operations.Single().Units);
            // Counted from the loss, not from the last tick without a vehicle.
            Assert.Single(world.Tick(46f + world.Options.Cooldown).Operations.Single().Units);
        }

        [Fact]
        public void SuppressionThatCameToNothing_DoesNotPullTheAttackBackLater()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            world.Enemy("sam", 20000f, 5000f, strength: 0f, airRange: 10000f);
            world.Options.Cooldown = 100f;
            world.Options.MaxAttackSeconds = 1000f;
            Assert.Equal(OperationKind.SuppressAirDefence, world.Tick().MainAttack.Kind);
            Assert.Equal(OperationKind.Capture, world.Tick(2400f).MainAttack.Kind);

            Assert.Equal(OperationKind.Capture, world.Tick(2600f).MainAttack.Kind);
        }
    }
}
