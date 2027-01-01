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

        [Theory]
        [InlineData(false, AirCapability.AntiAir, true)]
        [InlineData(true, AirCapability.Supply, true)]
        [InlineData(true, AirCapability.Vehicles, false)]
        [InlineData(true, AirCapability.NavalSupply, false)]
        [InlineData(true, AirCapability.Repair, false)]
        public void Of_what_the_game_has_switched_off_only_vehicle_rearming_is_used(
            bool disabled, AirCapability can, bool used)
        {
            Assert.Equal(used, AirRules.Accepts(disabled, can));
        }

        [Fact]
        public void The_next_repair_aircraft_waits_ten_minutes()
        {
            world.Air = Force();
            world.Air.Repair = new MapPoint();
            world.Tick();
            Assert.Equal(new[] { "engineer" }, Support(world.Tick(90f)));
            var one = new AirUnit { Id = "a1", Can = AirCapability.Repair };
            world.Air.Flying.Add(one);
            world.Tick(135f);
            one.Spent = true;

            Assert.Empty(Support(world.Tick(180f)));
            world.Air.Flying.Clear();
            Assert.Empty(Support(world.Tick(720f)));
            Assert.Equal(new[] { "engineer" }, Support(world.Tick(735f)));
        }

        [Fact]
        public void A_support_aircraft_that_lingers_gives_up_its_place()
        {
            world.Air = Force();
            world.Air.Repair = new MapPoint();
            world.Air.Flying.Add(new AirUnit { Id = "a1", Can = AirCapability.Repair });
            Assert.Empty(Support(world.Tick()));
            Assert.Empty(Support(world.Tick(555f)));

            var plan = world.Tick(600f);

            Assert.Equal(new[] { "engineer" }, Support(plan));
            Assert.Empty(plan.Air.Missions.Single(m => m.Kind == AirMissionKind.Repair).Aircraft);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        public void A_small_air_force_has_at_most_one_support_aircraft(int limit, int flights)
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Air = Force();
            world.Air.Limit = limit;
            world.Air.Rearm = new MapPoint();

            Assert.Equal(flights, Support(world.Tick()).Length);
        }

        [Theory]
        // One free place beside a spent aircraft: the combat mission has it.
        [InlineData(2, false, 0)]
        // Two free: one each.
        [InlineData(2, true, 1)]
        public void Support_does_not_take_the_last_combat_place(int limit, bool empty, int flights)
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Enemy("target", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("target", 0.5f);
            world.Air = Force();
            world.Air.Limit = limit;
            world.Air.Rearm = new MapPoint();
            if (!empty)
                world.Air.Flying.Add(new AirUnit { Id = "old", Can = AirCapability.AntiAir, Spent = true });

            var plan = world.Tick();

            Assert.Equal(flights, Support(plan).Length);
            Assert.Contains(plan.Air.Spawns, s => s.MissionKey.StartsWith("Strike"));
        }

        [Fact]
        public void A_support_aircraft_already_up_leaves_the_other_place_to_combat()
        {
            world.Personality = PersonalityKind.Quartermaster;
            world.Air = Force();
            world.Air.Limit = 2;
            world.Air.Rearm = new MapPoint();
            world.Air.Flying.Add(new AirUnit { Id = "a1", Can = AirCapability.Repair, Spent = true });

            Assert.Empty(Support(world.Tick()));
        }

        [Theory]
        [InlineData(PersonalityKind.Balanced, "Capture:strip")]
        // A raider goes for the bunker first.
        [InlineData(PersonalityKind.Raider, "Interdict:bunker")]
        public void A_supply_node_does_not_keep_the_commander_from_bases_no_goal_names(
            PersonalityKind kind, string attack)
        {
            world.Personality = kind;
            world.Site("fort", "Red", 30000f);
            world.Capture("fort", 1f);
            world.Look("fort");
            for (var i = 0; i < 20; i++)
                world.Enemy("tank" + i, 30000f, i * 10f);
            world.Site("strip", "Red", 0f, 15000f);
            world.Look("strip");
            Node("bunker", 500f, -15000f);

            Assert.Equal(attack, world.Tick().MainAttack.Key);
        }

        [Fact]
        public void No_task_to_destroy_what_stands_in_a_base_being_taken()
        {
            world.Site("town", "Red", 15000f);
            world.Capture("town", 0.2f);
            world.Look("town");
            Node("bunker", 15500f);

            var first = world.Tick();
            Assert.Equal("Capture:town", first.MainAttack.Key);
            Assert.DoesNotContain(first.Unmanned.Concat(first.Paused), o => o.TargetId == "bunker");

            // Another attack takes over, and the capture stays on the list.
            world.Site("near", "Red", 0f, 4000f);
            world.Capture("near", 1f);
            world.Look("near");
            var second = world.Tick(45f);

            Assert.Equal("Capture:near", second.MainAttack.Key);
            Assert.DoesNotContain(
                second.Operations.Concat(second.Unmanned).Concat(second.Paused), o => o.TargetId == "bunker");
        }

        [Fact]
        public void A_truck_that_drives_off_takes_nothing_of_the_depot_with_it()
        {
            var truck = Node("1201", 20300f, kind: UnitClass.Vehicle);
            var depot = Node("depot", 20000f);
            var first = world.Tick();
            truck.Position = new MapPoint(20300f, 15000f);
            truck.LastSeen = depot.LastSeen = 45f;
            var second = world.Tick(45f);

            foreach (var plan in new[] { first, second })
            {
                var all = plan.Operations.Concat(plan.Unmanned).Concat(plan.Paused)
                    .Where(o => o.Kind == OperationKind.Interdict).ToList();
                Assert.Equal(new[] { "1201", "depot" }, all.Select(o => o.TargetId).OrderBy(i => i).ToArray());
                var node = plan.Operations.Concat(plan.Unmanned).Single(o => o.Kind == OperationKind.Interdict);
                Assert.Equal(node.TargetId == "depot" ? new[] { "depot" } : new[] { "1201" }, node.Members);
                Assert.Equal(20000f, all.Single(o => o.TargetId == "depot").Position.X);
            }
        }

        [Fact]
        public void A_convoy_named_after_a_truck_does_not_share_its_name()
        {
            var truck = Node("1201", 20000f, kind: UnitClass.Vehicle);
            var others = Enumerable.Range(0, 3)
                .Select(i => world.Enemy("130" + i, 20400f + i * 50f, strength: 0.1f)).ToList();
            world.Supply = false;
            world.Tick();
            // One with an earlier id joins, so that the truck is not what the convoy is found by.
            others.Add(world.Enemy("1100", 20600f, strength: 0.1f, lastSeen: 45f));
            truck.LastSeen = 45f;
            foreach (var other in others)
                other.LastSeen = 45f;
            world.Tick(45f);
            world.Supply = true;
            truck.Position = new MapPoint(20000f, 12000f);
            truck.LastSeen = 90f;
            foreach (var other in others)
                other.LastSeen = 90f;

            var plan = world.Tick(90f);

            var keys = plan.Decisions.Select(d => d.Kind + ":" + d.TargetId).ToList();
            Assert.Equal(keys.Distinct(), keys);
        }

        [Fact]
        public void The_players_supply_task_stays_on_its_node()
        {
            world.Site("town", "Red", 10000f);
            world.Capture("town", 1f);
            world.Look("town");
            var nodes = new[] { Node("depot1", 30000f, -8000f), Node("depot2", 30000f, 8000f) };

            string first = null;
            for (var tick = 0; tick < 6; tick++)
            {
                var now = tick * 45f;
                nodes[tick % 2].LastSeen = now;
                var plan = world.Tick(now);
                var listed = plan.Unmanned.Single(o => o.Kind == OperationKind.Interdict).TargetId;
                first = first ?? listed;
                Assert.Equal(first, listed);
            }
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
