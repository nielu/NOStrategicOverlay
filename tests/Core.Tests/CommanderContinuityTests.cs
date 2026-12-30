using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>A running operation stays itself from tick to tick.</summary>
    public class CommanderContinuityTests
    {
        private static CommanderScenario World(int vehicles = 8)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            return world;
        }

        [Fact]
        public void DefenceTakingEveryVehicle_SuspendsTheAttack_WhichThenResumes()
        {
            var world = World(6);
            world.Capture("near", 0.5f);
            world.Look("near");
            Assert.Equal("near", world.Tick().MainAttack.TargetId);

            world.EnemyCapture("home", 1f);
            var raiders = Enumerable.Range(0, 6).Select(i => world.Enemy("t" + i, 4000f, lastSeen: 45f)).ToList();
            var raided = world.Tick(45f);

            Assert.Null(raided.MainAttack);
            var waiting = Assert.Single(raided.Decisions, d => d.Kind == OperationKind.Capture && d.TargetId == "near");
            Assert.Contains("defence", waiting.Reason);

            foreach (var raider in raiders)
                world.Contacts.Remove(raider);
            // Not straight back: a threat that comes and goes would have it set off and turn round.
            Assert.Null(world.Tick(90f).MainAttack);
            var plan = world.Tick(45f + world.Options.ResumeAfter);

            Assert.Equal("near", plan.MainAttack.TargetId);
            // The same attack, its time limit moved on by the waiting.
            Assert.Equal(45f, plan.MainAttack.Since);
        }

        [Fact]
        public void NothingStandsInForASuspendedAttack_UntilItHasWaitedTooLong()
        {
            var world = World();
            world.Site("other", "Red", 0f, 20000f);
            world.Capture("near", 1f);
            world.Capture("other", 0.1f);
            world.Look("other");
            for (var i = 0; i < 3; i++)
                world.Enemy("e" + i, 20000f + i * 10f);
            Assert.Equal("near", world.Tick().MainAttack.TargetId);

            world.EnemyCapture("home", 1f);
            var raiders = Enumerable.Range(0, 3).Select(i => world.Enemy("t" + i, 4000f, lastSeen: 45f)).ToList();
            var plan = world.Tick(45f);

            // The vehicles left would do for the other base, but a side has one attack.
            Assert.Null(plan.MainAttack);
            var other = Assert.Single(plan.Decisions, d => d.Kind == OperationKind.Capture && d.TargetId == "other");
            Assert.Equal(Verdict.Lost, other.Verdict);
            Assert.Contains("Capture:near", other.Reason);

            var later = 90f + world.Options.SuspendLimit;
            foreach (var raider in raiders)
                raider.LastSeen = later;
            Assert.Equal("other", world.Tick(later).MainAttack.TargetId);
        }

        [Fact]
        public void AnAttacksScore_DoesNotDependOnItsBeingTheRunningOne()
        {
            var running = World(2);
            var fresh = World(2);
            foreach (var world in new[] { running, fresh })
            {
                world.Options.SparesJoinAttack = false;
                world.Capture("near", 0.5f);
                world.Look("near");
            }
            running.Tick();
            foreach (var world in new[] { running, fresh })
            {
                // Those on the attack are now a little farther off than others.
                world.Units[0].Position = new MapPoint(9000f, 0f);
                world.Units[1].Position = new MapPoint(9010f, 0f);
                world.Vehicles(2, 10000f, prefix: "x");
            }

            var score = running.Tick(45f).MainAttack.Score;

            Assert.Equal(fresh.Tick(45f).MainAttack.Score.Travel, score.Travel);
        }

        [Fact]
        public void OpportunityBehindAnAirDefence_IsStillTheRunningAttackOnceItIsCleared()
        {
            var world = World();
            world.Site("other", "", 0f, 20000f);
            world.Look("other");
            world.Capture("near", 1f);
            for (var i = 0; i < 20; i++)
                world.Enemy("e" + i, 20000f + i * 10f);
            var sam = world.Enemy("sam", 0f, 26000f, strength: 0f, airRange: 10000f);
            Assert.Equal("sam", world.Tick().MainAttack.TargetId);

            // More than a new attack could take on, not more than a running one carries on against.
            world.Contacts.Remove(sam);
            for (var i = 0; i < 5; i++)
                world.Enemy("g" + i, 0f, 20000f + i * 10f, lastSeen: 45f);
            var plan = world.Tick(45f);

            Assert.Equal("other", plan.MainAttack.TargetId);
        }

        [Fact]
        public void AttackThatHasLeft_DoesNotGoBackToGathering()
        {
            var world = World();
            world.Capture("near", 0.5f);
            for (var i = 0; i < 3; i++)
                world.Enemy("e" + i, 20000f + i * 10f);
            world.Tick();
            foreach (var unit in world.Units)
                unit.Position = new MapPoint(17500f, 0f);
            Assert.Equal(Phase.Strike, world.Tick(45f).MainAttack.Phase);

            world.Units.RemoveRange(0, 5);

            Assert.Equal(Phase.Strike, world.Tick(90f).MainAttack.Phase);
        }

        [Fact]
        public void Convoy_KeepsItsIdentity_AsMembersDieAndJoin()
        {
            var world = World(12);
            var members = Enumerable.Range(5, 4).Select(i => world.Enemy("e" + i, 15000f + i * 10f, 9000f)).ToList();
            var first = world.Tick().MainAttack;
            Assert.Equal(OperationKind.Interdict, first.Kind);

            world.Contacts.Remove(members[0]);
            Assert.Equal(first.Key, world.Tick(45f).MainAttack.Key);

            world.Enemy("e1", 15000f, 9000f, lastSeen: 45f);
            Assert.Equal(first.Key, world.Tick(90f).MainAttack.Key);
        }

        private static OwnUnit AntiAir(CommanderScenario world, float x, float z = 0f)
        {
            var unit = new OwnUnit
            {
                Id = "aa", Class = UnitClass.Vehicle, Strength = new Strength(0f, 1f, 0f),
                Position = new MapPoint(x, z), TopSpeed = 15f
            };
            world.Units.Add(unit);
            return unit;
        }

        [Fact]
        public void AttackGroup_TakesAnAntiAirVehicleAlong()
        {
            var world = World();
            world.Capture("near", 0.5f);
            world.Look("near");
            AntiAir(world, -3000f);

            Assert.Contains("aa", world.Tick().MainAttack.Units);
        }

        [Fact]
        public void DefenceGroup_TakesAnAntiAirVehicleAlong()
        {
            var world = World();
            world.Enemy("e1", 4000f);
            AntiAir(world, -3000f);

            var defence = Assert.Single(world.Tick().Operations, o => o.Kind == OperationKind.Defend);

            Assert.Contains("aa", defence.Units);
        }

        [Fact]
        public void Recon_LeavesTheAntiAirVehicleAlone()
        {
            var world = World(6);
            world.Capture("near", 0.5f);
            AntiAir(world, 900f);

            var recon = Assert.Single(world.Tick().Operations, o => o.Kind == OperationKind.Recon);

            Assert.DoesNotContain("aa", recon.Units);
        }
    }
}
