using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class CommanderDefenceTests
    {
        private static CommanderScenario World(int vehicles = 10)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 30000f);
            world.Vehicles(vehicles, 0f);
            return world;
        }

        private static void Attackers(CommanderScenario world, int count, float x = 4000f)
        {
            for (var i = 0; i < count; i++)
                world.Enemy("a" + i, x + i * 10f);
        }

        [Fact]
        public void BaseUnderThreat_GetsADefenceSizedToIt()
        {
            var world = World();
            Attackers(world, 2);

            var plan = world.Tick();

            var defence = Assert.Single(plan.Operations, o => o.Kind == OperationKind.Defend);
            Assert.Equal("home", defence.TargetId);
            Assert.Equal(2f, defence.Minimum, 3);
            Assert.Equal(3f, defence.Assigned.AntiArmour, 3);
        }

        [Fact]
        public void HopelessDefence_DoesNotSendUnitsOneAfterAnother()
        {
            var world = World(3);
            Attackers(world, 10);

            var plan = world.Tick();

            Assert.DoesNotContain(plan.Operations, o => o.Kind == OperationKind.Defend);
            var decision = Assert.Single(plan.Decisions, d => d.Kind == OperationKind.Defend);
            Assert.Equal(Verdict.Blocked, decision.Verdict);
        }

        [Fact]
        public void DefenceComesBeforeTheAttack()
        {
            var world = World(5);
            world.Capture("near", 1f);
            world.Look("near");
            Attackers(world, 4);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Defend, plan.Operations[0].Kind);
            var defending = plan.Operations[0].Units;
            Assert.Equal(5, defending.Count);
            Assert.Null(plan.MainAttack);
        }

        [Fact]
        public void AttackLeavesAReserveAndAGarrison()
        {
            var world = World(10);
            world.EnemyCapture("home", 1f);
            world.Capture("near", 1f);
            world.Look("near");
            for (var i = 0; i < 5; i++)
                world.Enemy("d" + i, 30000f + i * 10f);

            var plan = world.Tick();

            Assert.Equal(2, plan.Reserve.Count);
            Assert.Single(plan.Garrisons["home"]);
            var held = plan.Reserve.Concat(plan.Garrisons["home"]).ToList();
            Assert.Equal(3, held.Distinct().Count());
            Assert.Empty(plan.MainAttack.Units.Intersect(held));
            Assert.Equal(7, plan.MainAttack.Units.Count);
        }

        [Fact]
        public void EnemyGoals_NeverRevealWhereOurEnemyThinksWeAre()
        {
            var world = World();
            // A goal of the enemy's on something that is not ours to defend, with a position.
            world.EnemyGoals.Add(new Goal
            {
                Kind = GoalKind.Destroy, TargetId = "bystander", ObjectiveId = "x", Value = 1f,
                Position = new MapPoint(4000f, 0f)
            });
            Attackers(world, 2);

            var plan = world.Tick();

            Assert.DoesNotContain(plan.Operations, o => o.TargetId == "bystander");
        }

        [Fact]
        public void OurUnitTheEnemyMustDestroy_IsDefendedWhereItIs()
        {
            var world = World();
            world.Units.Add(new OwnUnit { Id = "radar", Class = UnitClass.Building, Position = new MapPoint(0f, 20000f) });
            world.EnemyGoals.Add(new Goal
            {
                Kind = GoalKind.Destroy, TargetId = "radar", ObjectiveId = "x", Value = 0.5f
            });
            world.Enemy("a", 0f, 24000f);

            var plan = world.Tick();

            var defence = Assert.Single(plan.Operations, o => o.Kind == OperationKind.Defend);
            Assert.Equal("radar", defence.TargetId);
            Assert.Equal(20000f, defence.Position.Z);
        }

        [Fact]
        public void SupportNeeds_AreListedWithoutUsingForces()
        {
            var world = World();
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Rearm, TargetId = "sam", Urgency = 1f });
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Repair, TargetId = "works", Urgency = 0.5f });
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Repair, TargetId = "shed", Urgency = 0.1f });

            var plan = world.Tick();

            Assert.Equal(new[] { "sam", "works" }, plan.Operations.Select(o => o.TargetId));
            Assert.All(plan.Operations, o => Assert.Empty(o.Units));
        }

        [Fact]
        public void OneGroupOfAttackers_IsAnsweredOnce_WhereItIsClosest()
        {
            var world = World();
            world.Site("works", "Blue", 0f, 2000f, SiteKind.FactorySite);
            Attackers(world, 3);

            var plan = world.Tick();

            var defence = Assert.Single(plan.Operations, o => o.Kind == OperationKind.Defend);
            Assert.Equal("home", defence.TargetId);
            // Nor is the same group a convoy to go and interdict.
            Assert.DoesNotContain(plan.Decisions, d => d.Kind == OperationKind.Interdict);
        }
    }
}
