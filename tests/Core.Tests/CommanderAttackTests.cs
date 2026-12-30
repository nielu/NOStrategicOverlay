using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class CommanderAttackTests
    {
        private static CommanderScenario World(int vehicles = 8)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            return world;
        }

        private static Decision Decided(Plan plan, OperationKind kind, string target)
        {
            return Assert.Single(plan.Decisions, d => d.Kind == kind && d.TargetId == target);
        }

        [Fact]
        public void SpottedUndefendedBase_IsTakenAtOnce_WithACapturer()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");

            var plan = world.Tick();

            var main = plan.MainAttack;
            Assert.NotNull(main);
            Assert.Equal(OperationKind.Capture, main.Kind);
            Assert.Equal("near", main.TargetId);
            Assert.True(main.Assigned.Capture > 0f);
            Assert.Equal(Phase.Gather, main.Phase);
            Assert.Equal(main.Units.Count, main.UnitsNeeded);
            Assert.Contains(Phase.Take, main.Recipe);
            Assert.Equal(Verdict.Chosen, Decided(plan, OperationKind.Capture, "near").Verdict);
            Assert.True(main.Score.Total > 0f);
        }

        /// <summary>
        /// Where they were told to wait may not be where the plan's assembly point is, as when that is in water.
        /// </summary>
        [Fact]
        public void VehiclesWaitingWhereTheyWereSent_CountAsGathered()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            var first = world.Tick().MainAttack;
            Assert.Equal(Phase.Gather, first.Phase);

            foreach (var unit in first.Units)
                world.Waiting[unit] = "Capture:elsewhere";
            Assert.Equal(Phase.Gather, world.Tick(45f).MainAttack.Phase);

            foreach (var unit in first.Units)
                world.Waiting[unit] = first.Key;
            Assert.Equal(Phase.Strike, world.Tick(90f).MainAttack.Phase);
        }

        [Fact]
        public void UnscoutedBase_IsReconnoitred_NotAttacked()
        {
            var world = World();
            world.Capture("near", 0.5f);

            var plan = world.Tick();

            Assert.Null(plan.MainAttack);
            var recon = Assert.Single(plan.Operations, o => o.Kind == OperationKind.Recon);
            Assert.Equal("near", recon.TargetId);
            Assert.Single(recon.Units);
            var blocked = Decided(plan, OperationKind.Capture, "near");
            Assert.Equal(Verdict.Blocked, blocked.Verdict);
            Assert.Contains("scouted", blocked.Reason);
        }

        [Fact]
        public void StrongerDefenders_AreNotAttackedPiecemeal()
        {
            var world = World(5);
            world.Capture("near", 1f);
            for (var i = 0; i < 6; i++)
                world.Enemy("e" + i, 20000f + i * 10f);

            var plan = world.Tick();

            Assert.Null(plan.MainAttack);
            Assert.Contains("strength", Decided(plan, OperationKind.Capture, "near").Reason);
        }

        [Fact]
        public void DefendedCapital_LosesToAWeakNearerBase()
        {
            var world = World(10);
            world.Site("capital", "Red", 40000f);
            world.Capture("near", 0.11f);
            world.Capture("capital", 1f);
            world.Look("near");
            for (var i = 0; i < 9; i++)
                world.Enemy("e" + i, 40000f + i * 10f);

            var plan = world.Tick();

            Assert.Equal("near", plan.MainAttack.TargetId);
        }

        [Fact]
        public void OnlyOneMainAttack()
        {
            var world = World(20);
            world.Site("other", "Red", 0f, 20000f);
            world.Capture("near", 0.5f);
            world.Capture("other", 0.4f);
            world.Look("near");
            world.Look("other");

            var plan = world.Tick();

            Assert.Single(plan.Operations, o => o.Kind == OperationKind.Capture);
            Assert.Equal(Verdict.Lost, Decided(plan, OperationKind.Capture, "other").Verdict);
        }

        [Fact]
        public void AirDefenceCoveringTheTarget_IsSuppressedFirst()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            world.Enemy("sam", 20000f, 5000f, strength: 0f, airRange: 10000f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.SuppressAirDefence, plan.MainAttack.Kind);
            Assert.Equal("sam", plan.MainAttack.TargetId);
            Assert.Equal("near", plan.MainAttack.For);
            Assert.Contains("air defence", Decided(plan, OperationKind.Capture, "near").Reason);
        }

        [Fact]
        public void AirDefenceThatCannotBeDealtWith_DoesNotStallTheAttack()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            world.Enemy("cruiser", 20000f, 8000f, strength: 0f, kind: UnitClass.Ship, airRange: 10000f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
            Assert.True(plan.MainAttack.Score.AirDefence < 1f);
        }

        [Fact]
        public void UnspottedDestroyTarget_IsNeverPlannedOn_WhateverTheGoalSays()
        {
            var world = World();
            world.Destroy("radar", 1f);
            world.Goals[0].Position = new MapPoint(20000f, 0f);

            var plan = world.Tick();

            Assert.DoesNotContain(plan.Operations, o => o.TargetId == "radar");
            Assert.Contains("spotted", Decided(plan, OperationKind.Strike, "radar").Reason);
            // It has to be found: look at what the enemy holds.
            Assert.Contains(plan.Operations, o => o.Kind == OperationKind.Recon && o.TargetId == "near");
        }

        [Fact]
        public void SpottedDestroyTargetsSideBySide_AreOneStrike()
        {
            var world = World();
            world.Enemy("radar", 20000f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("depot", 20300f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("radar", 0.2f);
            world.Destroy("depot", 0.2f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Strike, plan.MainAttack.Kind);
            Assert.Equal(0.4f, plan.MainAttack.Score.Value, 3);
        }

        [Fact]
        public void UnknownFactory_IsNotInterdicted_AKnownOneIs()
        {
            var world = World();
            var works = world.Site("works", "Red", 15000f, 0f, SiteKind.FactorySite);

            Assert.DoesNotContain(world.Tick().Decisions, d => d.TargetId == "works");

            works.KnownTo.Add("Blue");
            var plan = world.Tick(45f);

            Assert.Equal(OperationKind.Interdict, plan.MainAttack.Kind);
            Assert.Equal("works", plan.MainAttack.TargetId);
        }

        [Fact]
        public void EnemyVehiclesOnTheRoad_AreInterdicted()
        {
            var world = World();
            for (var i = 0; i < 3; i++)
                world.Enemy("c" + i, 10000f + i * 100f, 4000f, strength: 0.5f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Interdict, plan.MainAttack.Kind);
        }

        [Fact]
        public void BusyUnits_AreNeverUsed()
        {
            var world = World(3);
            foreach (var unit in world.Units)
                world.Busy.Add(unit.Id);
            world.Capture("near", 0.5f);
            world.Look("near");

            var plan = world.Tick();

            Assert.Null(plan.MainAttack);
            Assert.DoesNotContain(plan.Operations, o => o.Units.Any());
        }
    }
}
