using System;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class SupplyTests
    {
        private readonly CommanderScenario world = new CommanderScenario { Supply = true };

        public SupplyTests()
        {
            world.Site("home", "Blue", 0f);
            world.Vehicles(6, 0f);
        }

        private Contact Node(string id, float x, float z = 0f, UnitClass kind = UnitClass.Building)
        {
            var node = world.Enemy(id, x, z, strength: 0f, kind: kind);
            node.Supply = true;
            return node;
        }

        private void OwnNode(string id, float x, float z = 0f)
        {
            world.Units.Add(new OwnUnit
            {
                Id = id, Class = UnitClass.Building, Position = new MapPoint(x, z), Supply = true
            });
        }

        private static Operation Raid(Plan plan)
        {
            return plan.Operations.FirstOrDefault(o => o.Kind == OperationKind.Interdict);
        }

        [Fact]
        public void A_known_enemy_supply_node_is_attacked_with_all_that_stands_by_it()
        {
            Node("depot", 20000f);
            Node("dump", 20500f);

            var plan = world.Tick();

            var raid = Raid(plan);
            Assert.Equal("depot", raid.TargetId);
            Assert.Equal(new[] { "depot", "dump" }, raid.Members);
            Assert.NotEmpty(raid.Units);
            Assert.Contains(plan.Supply, line => line.Contains("depot"));
        }

        [Fact]
        public void A_supply_truck_is_a_target_while_its_place_is_fresh()
        {
            Node("truck", 20000f, kind: UnitClass.Vehicle);

            Assert.Equal("truck", Raid(world.Tick()).TargetId);
            Assert.Null(Raid(world.Tick(2000f)));
        }

        [Fact]
        public void With_supply_off_no_supply_node_is_a_target()
        {
            world.Supply = false;
            Node("depot", 20000f);

            var plan = world.Tick();

            Assert.Null(Raid(plan));
            Assert.DoesNotContain(plan.Unmanned, o => o.TargetId == "depot");
            Assert.Empty(plan.Supply);
        }

        [Fact]
        public void A_supply_node_that_is_not_the_main_attack_is_still_a_task_for_players()
        {
            world.Site("town", "Red", 10000f);
            world.Capture("town", 1f);
            world.Look("town");
            Node("depot", 30000f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
            var raid = Assert.Single(plan.Unmanned, o => o.TargetId == "depot");
            Assert.Equal(OperationKind.Interdict, raid.Kind);
            Assert.Empty(raid.Units);
            var board = new TaskBoard(new TaskBoardOptions());
            board.Update(plan, 0f, 4, (id, at) => id, null);
            Assert.Contains(board.View(null).Tasks, t => t.Type == TaskType.Strike && t.TargetId == "depot");
        }

        [Theory]
        [InlineData(PersonalityKind.Raider, 2.5f, 100f)]
        [InlineData(PersonalityKind.Quartermaster, 1.3f, 2.4f)]
        public void Some_value_enemy_supplies_more(PersonalityKind kind, float atLeast, float atMost)
        {
            var balanced = Personality.Apply(PersonalityKind.Balanced, new PlannerOptions());
            var leaned = Personality.Apply(kind, new PlannerOptions());

            Assert.InRange(leaned.SupplyValue / balanced.SupplyValue, atLeast, atMost);
        }

        [Fact]
        public void A_raider_goes_for_the_dump_before_a_goal_a_balanced_commander_prefers()
        {
            Func<PersonalityKind, string> aim = kind =>
            {
                var scenario = new CommanderScenario { Supply = true, Personality = kind };
                scenario.Site("home", "Blue", 0f);
                scenario.Vehicles(6, 0f);
                scenario.Site("town", "Red", 20000f);
                scenario.Capture("town", 0.2f);
                scenario.Look("town");
                scenario.Enemy("dump", 0f, 20000f, strength: 0f, kind: UnitClass.Building).Supply = true;
                return scenario.Tick().MainAttack.TargetId;
            };

            Assert.Equal("town", aim(PersonalityKind.Balanced));
            Assert.Equal("dump", aim(PersonalityKind.Raider));
        }

        [Fact]
        public void A_threat_to_an_own_depot_is_defended()
        {
            OwnNode("depot", 30000f);
            world.Enemy("raider", 31000f);

            var plan = world.Tick();

            var defence = Assert.Single(plan.Operations, o => o.Kind == OperationKind.Defend);
            Assert.Equal("depot", defence.TargetId);
            Assert.Contains(plan.Supply, line => line.Contains("depot"));
        }

        [Fact]
        public void With_supply_off_an_own_depot_is_not_defended()
        {
            world.Supply = false;
            OwnNode("depot", 30000f);
            world.Enemy("raider", 31000f);

            Assert.DoesNotContain(world.Tick().Operations, o => o.Kind == OperationKind.Defend);
        }

        [Theory]
        [InlineData(PersonalityKind.Fortress)]
        [InlineData(PersonalityKind.Quartermaster)]
        public void Some_value_their_own_supplies_more(PersonalityKind kind)
        {
            Func<PersonalityKind, float> value = k =>
            {
                var scenario = new CommanderScenario { Supply = true, Personality = k };
                scenario.Site("home", "Blue", 0f);
                scenario.Vehicles(6, 0f);
                scenario.Site("works", "Blue", 30000f, kind: SiteKind.FactorySite);
                scenario.Enemy("raider", 31000f);
                return scenario.Tick().Operations.Single(o => o.Kind == OperationKind.Defend).Score.Value;
            };
            var leaned = Personality.Apply(kind, new PlannerOptions());
            var balanced = value(PersonalityKind.Balanced);

            Assert.Equal(leaned.DefendSupplyValue, value(kind));
            Assert.True(value(kind) > balanced * 1.5f);
        }

        private static AirForce Force()
        {
            var force = AirPlannerTests.Force();
            Add(force, "lifter", AirCapability.Supply);
            Add(force, "tender", AirCapability.NavalSupply);
            Add(force, "engineer", AirCapability.Repair);
            return force;
        }

        private static void Add(AirForce force, string id, AirCapability can)
        {
            var type = new AircraftType { Id = id, Speed = 100f };
            type.Loadouts.Add(new AirLoadout { Id = id + "-l", Can = can });
            force.Types.Add(type);
        }

        private static string[] Support(Plan plan)
        {
            return plan.Air.Spawns.Where(s => s.MissionKey.Contains("Supply") || s.MissionKey.StartsWith("Repair"))
                .Select(s => s.Type).ToArray();
        }

        [Fact]
        public void A_supply_aircraft_is_put_up_once_units_have_waited()
        {
            world.Air = Force();
            world.Air.Rearm = new MapPoint(3000f, 0f);

            Assert.Empty(Support(world.Tick()));
            var plan = world.Tick(90f);

            Assert.Equal(new[] { "lifter" }, Support(plan));
            var mission = plan.Air.Missions.Single(m => m.Kind == AirMissionKind.Supply);
            Assert.Equal(1, mission.Wanted);
            Assert.Equal(3000f, mission.Position.X);
            Assert.Contains(plan.Supply, line => line.Contains("Supply"));
        }

        [Theory]
        [InlineData(true, false, "lifter")]
        [InlineData(false, true, "tender")]
        public void The_aircraft_carries_what_is_waited_for(bool vehicles, bool ships, string type)
        {
            world.Air = Force();
            world.Air.Rearm = vehicles ? new MapPoint() : (MapPoint?)null;
            world.Air.NavalRearm = ships ? new MapPoint() : (MapPoint?)null;
            world.Tick();

            Assert.Equal(new[] { type }, Support(world.Tick(90f)));
        }

        [Fact]
        public void Only_one_support_aircraft_is_up_at_a_time()
        {
            world.Air = Force();
            world.Air.Rearm = new MapPoint();
            world.Air.Repair = new MapPoint();
            world.Tick();

            Assert.Equal(new[] { "lifter" }, Support(world.Tick(90f)));

            world.Air.Flying.Add(new AirUnit { Id = "a1", Can = AirCapability.Repair });
            var plan = world.Tick(135f);

            Assert.Empty(Support(plan));
            Assert.Equal(new[] { "a1" }, plan.Air.Missions.Single(m => m.Kind == AirMissionKind.Repair).Aircraft);
        }

        [Fact]
        public void A_quartermaster_puts_them_up_at_once_and_two_of_them()
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Air = Force();
            world.Air.Rearm = new MapPoint();

            Assert.Equal(new[] { "lifter", "lifter" }, Support(world.Tick()));
        }

        [Fact]
        public void A_quartermaster_sends_one_for_each_need()
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Air = Force();
            world.Air.Rearm = new MapPoint();
            world.Air.Repair = new MapPoint();

            Assert.Equal(new[] { "engineer", "lifter" }, Support(world.Tick()).OrderBy(t => t).ToArray());
        }

        [Fact]
        public void Support_aircraft_keep_within_the_limit_and_supply_off_puts_none_up()
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Air = Force();
            world.Air.Limit = 0;
            world.Air.Rearm = new MapPoint();
            Assert.Empty(world.Tick().Air.Spawns);

            world.Air.Limit = 4;
            world.Supply = false;
            var plan = world.Tick(45f);

            Assert.Empty(Support(plan));
            Assert.DoesNotContain(plan.Air.Missions, m => m.Kind == AirMissionKind.Supply);
        }

        [Theory]
        [InlineData(AirCapability.Supply)]
        [InlineData(AirCapability.NavalSupply)]
        [InlineData(AirCapability.Repair)]
        public void A_support_loadout_serves_no_other_mission(AirCapability support)
        {
            var can = support | AirCapability.AntiAir | AirCapability.AntiSurface;
            foreach (AirMissionKind kind in Enum.GetValues(typeof(AirMissionKind)))
                Assert.Equal(kind.ToString() == support.ToString(), AirChooser.Serves(can, kind));
        }

        [Fact]
        public void The_game_flies_a_support_aircraft()
        {
            var plan = new AirPlan();
            var mission = new AirMission { Kind = AirMissionKind.Supply, TargetId = "waiting", Wanted = 1 };
            mission.Aircraft.Add("a1");
            plan.Missions.Add(mission);
            var director = new AirDirector();
            director.Take(plan, new[] { "a1" }, 0f, 100f);

            var directions = director.Directions(
                new[]
                {
                    new AirUnit { Id = "a1", Can = AirCapability.Supply },
                    new AirUnit { Id = "a2", Can = AirCapability.Supply, SpawnedFor = mission.Key }
                },
                1f, id => false);

            Assert.Empty(directions);
        }

        [Fact]
        public void Rearming_and_repair_loadouts_are_the_commanders_to_put_up()
        {
            Func<MountFacts, AirCapability> can = m => AirRules.Capability(new[] { m });

            Assert.Equal(AirCapability.Supply, can(new MountFacts { Cargo = true, Supply = true }));
            Assert.Equal(AirCapability.NavalSupply, can(new MountFacts { Cargo = true, NavalSupply = true }));
            Assert.Equal(AirCapability.Repair, can(new MountFacts { Cargo = true, Repair = true }));
            Assert.True(AirRules.Usable(new[] { new MountFacts { Cargo = true, Supply = true } }));
            Assert.True(AirRules.Usable(new[] { new MountFacts { Cargo = true, NavalSupply = true } }));
            Assert.True(AirRules.Usable(new[] { new MountFacts { Cargo = true, Repair = true } }));
        }
    }
}
