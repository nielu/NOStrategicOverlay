using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirPlannerTests
    {
        private readonly CommanderScenario world = new CommanderScenario();

        public AirPlannerTests()
        {
            world.Site("home", "Blue", 0f);
            world.Vehicles(6, 0f);
            world.Air = Force();
        }

        internal static AirForce Force(int limit = 8)
        {
            var force = new AirForce { Limit = limit };
            Add(force, "fighter", AirCapability.AntiAir);
            Add(force, "attacker", AirCapability.AntiSurface | AirCapability.AntiArmour);
            Add(force, "weasel", AirCapability.AntiRadar);
            Add(force, "jammer", AirCapability.Jam | AirCapability.AntiRadar);
            Add(force, "helo", AirCapability.Troops);
            Add(force, "bomber", AirCapability.Nuclear | AirCapability.AntiSurface | AirCapability.AntiAir);
            return force;
        }

        private static void Add(AirForce force, string id, AirCapability can)
        {
            var type = new AircraftType { Id = id, Speed = 200f };
            type.Loadouts.Add(new AirLoadout { Id = id + "-l", Can = can });
            force.Types.Add(type);
        }

        private AirUnit Flying(string id, AirCapability can, string spawnedFor = null)
        {
            var unit = new AirUnit { Id = id, Can = can, SpawnedFor = spawnedFor };
            world.Air.Flying.Add(unit);
            return unit;
        }

        private void Threaten()
        {
            world.Enemy("raider", 4000f);
        }

        /// <summary>A depot to strike, under an air defence the ground forces cannot take on.</summary>
        private Contact Covered(bool radar = true, float antiAir = 1f)
        {
            world.Enemy("depot", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("depot", 0.5f);
            var sam = world.Enemy("sam", 26000f, strength: 30f, airRange: 10000f);
            sam.Radar = radar;
            sam.Strength = new Strength(30f, antiAir, 0f);
            return sam;
        }

        private static AirMission Mission(Plan plan, AirMissionKind kind)
        {
            return plan.Air.Missions.FirstOrDefault(m => m.Kind == kind);
        }

        [Fact]
        public void A_mission_names_what_it_is_to_hit_or_jam()
        {
            var sam = Covered(antiAir: 1f);
            var light = world.Tick();

            Assert.Equal(new[] { "sam" }, Mission(light, AirMissionKind.Dead).Members);

            sam.Strength = new Strength(30f, 3f, 0f);
            var heavy = world.Tick(20f);

            Assert.Equal(new[] { "sam" }, Mission(heavy, AirMissionKind.Sead).Members);
        }

        [Fact]
        public void A_strike_mission_names_the_targets_of_the_attack()
        {
            Covered();

            var plan = world.Tick();

            Assert.NotEmpty(plan.MainAttack.Members);
            Assert.Equal(plan.MainAttack.Members, Mission(plan, AirMissionKind.Strike).Members);
        }

        [Fact]
        public void Nothing_to_do_asks_for_no_aircraft()
        {
            var plan = world.Tick();

            Assert.Empty(plan.Air.Missions);
            Assert.Empty(plan.Air.Spawns);
        }

        [Fact]
        public void A_threatened_base_gets_air_cover()
        {
            Threaten();

            var plan = world.Tick();

            var cap = Mission(plan, AirMissionKind.Cap);
            Assert.Equal("home", cap.TargetId);
            var spawn = plan.Air.Spawns.First();
            Assert.Equal(cap.Key, spawn.MissionKey);
            Assert.Equal("fighter", spawn.Type);
            var task = Assert.Single(plan.Air.Tasks, t => t.Kind == OperationKind.Cap);
            Assert.Equal("home", task.TargetId);
        }

        [Fact]
        public void The_aircraft_limit_and_the_reserve_are_kept()
        {
            Threaten();
            world.Air.Limit = 3;
            Flying("a", AirCapability.Troops);
            Flying("b", AirCapability.Troops);

            Assert.Single(world.Tick().Air.Spawns);

            world.Air.Limit = 8;
            world.Air.Supply = 5;
            world.Air.Reserve = 5;

            Assert.Empty(world.Tick(10f).Air.Spawns);
        }

        [Fact]
        public void No_more_of_a_type_is_asked_for_than_there_is()
        {
            Threaten();
            world.Air.Types.Single(t => t.Id == "fighter").Available = 1;

            Assert.Single(world.Tick().Air.Spawns);
        }

        [Fact]
        public void An_aircraft_stays_with_its_mission_and_counts_for_it()
        {
            Threaten();
            var key = Mission(world.Tick(), AirMissionKind.Cap).Key;
            Flying("f1", AirCapability.AntiAir, key);
            Flying("f2", AirCapability.AntiAir);

            var plan = world.Tick(10f);

            Assert.Equal(new[] { "f1", "f2" }, Mission(plan, AirMissionKind.Cap).Aircraft.OrderBy(a => a));
            Assert.Empty(plan.Air.Spawns);
        }

        [Fact]
        public void A_spent_aircraft_is_not_on_any_mission()
        {
            Threaten();
            Flying("f1", AirCapability.AntiAir).Spent = true;

            var cap = Mission(world.Tick(), AirMissionKind.Cap);

            Assert.Empty(cap.Aircraft);
        }

        [Fact]
        public void An_aircraft_of_a_finished_mission_takes_another()
        {
            var raider = world.Enemy("raider", 4000f);
            world.Enemy("depot", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("depot", 0.5f);
            Flying("a1", AirCapability.AntiAir | AirCapability.AntiSurface);
            Assert.Contains("a1", Mission(world.Tick(), AirMissionKind.Cap).Aircraft);

            world.Contacts.Remove(raider);
            var plan = world.Tick(30f);

            Assert.Contains("a1", plan.Air.Missions.Single(m => m.Aircraft.Count > 0).Aircraft);
        }

        [Fact]
        public void Base_cover_takes_a_fighter_from_elsewhere_when_none_can_be_spawned()
        {
            world.Enemy("depot", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("depot", 0.5f);
            world.Air.Limit = 1;
            Flying("m1", AirCapability.AntiAir | AirCapability.AntiSurface);
            Assert.Contains("m1", Mission(world.Tick(), AirMissionKind.Strike).Aircraft);

            Threaten();
            var plan = world.Tick(30f);

            Assert.Contains("m1", Mission(plan, AirMissionKind.Cap).Aircraft);
        }

        [Fact]
        public void A_weak_air_defence_is_destroyed_and_a_heavy_radar_one_jammed()
        {
            var sam = Covered(antiAir: 1f);
            var light = world.Tick();
            Assert.NotNull(Mission(light, AirMissionKind.Dead));
            Assert.Null(Mission(light, AirMissionKind.Sead));

            sam.Strength = new Strength(30f, 3f, 0f);
            var heavy = world.Tick(10f);
            Assert.NotNull(Mission(heavy, AirMissionKind.Sead));
            Assert.Null(Mission(heavy, AirMissionKind.Dead));

            // A little weaker: it stays what it was.
            sam.Strength = new Strength(30f, 1.8f, 0f);
            Assert.NotNull(Mission(world.Tick(20f), AirMissionKind.Sead));
        }

        [Fact]
        public void A_heavy_air_defence_without_radar_cannot_be_jammed()
        {
            Covered(radar: false, antiAir: 3f);

            var plan = world.Tick();

            Assert.NotNull(Mission(plan, AirMissionKind.Dead));
            Assert.Null(Mission(plan, AirMissionKind.Sead));
            Assert.DoesNotContain(plan.Air.Tasks, t => t.Kind == OperationKind.Sead);
        }

        [Fact]
        public void A_strike_under_radar_air_defence_gets_a_linked_sead_task()
        {
            Covered();

            var plan = world.Tick();

            var sead = Assert.Single(plan.Air.Tasks, t => t.Kind == OperationKind.Sead);
            Assert.Equal(OperationKind.Strike, plan.MainAttack.Kind);
            Assert.Equal(plan.MainAttack.Key, sead.Link);
            Assert.Equal("sam", sead.TargetId);
            Assert.Equal(new[] { "sam" }, sead.Members);
        }

        [Fact]
        public void An_undefended_base_to_capture_gets_troops_flown_in()
        {
            world.Site("far", "Red", 20000f);
            world.Look("far");
            world.Capture("far", 0.5f);

            var transport = Mission(world.Tick(), AirMissionKind.Transport);

            Assert.Equal("far", transport.TargetId);
        }

        [Fact]
        public void A_mission_keeps_its_place_while_the_target_hardly_moves()
        {
            var raider = world.Enemy("raider", 4000f);
            var first = Mission(world.Tick(), AirMissionKind.Cap).Position;

            raider.Position = new MapPoint(4200f, 100f);
            foreach (var unit in world.Units)
                unit.Position = new MapPoint(unit.Position.X + 200f, unit.Position.Z);

            Assert.Equal(first, Mission(world.Tick(30f), AirMissionKind.Cap).Position);
        }

        [Fact]
        public void Base_cover_stays_a_little_after_the_threat_has_gone()
        {
            var raider = world.Enemy("raider", 4000f);
            world.Tick();
            world.Contacts.Remove(raider);

            var soon = world.Tick(60f);
            Assert.Equal("home", Mission(soon, AirMissionKind.Cap).TargetId);
            Assert.Contains(soon.Air.Tasks, t => t.Kind == OperationKind.Cap && t.TargetId == "home");

            Assert.Null(Mission(world.Tick(300f), AirMissionKind.Cap));
        }

        [Fact]
        public void The_log_tells_of_the_air_side_and_is_written_again_when_it_changes()
        {
            var quiet = world.Tick();
            var before = PlanLog.Signature(quiet);
            Threaten();

            var plan = world.Tick(10f);
            var lines = string.Join("\n", PlanLog.Lines(plan, "Blue", (id, at) => id));

            Assert.Contains("air Cap home 0/2", lines);
            Assert.Contains("put up fighter", lines);
            plan.Operations.Clear();
            plan.Decisions.Clear();
            plan.Stance = quiet.Stance;
            Assert.NotEqual(before, PlanLog.Signature(plan));
        }

        [Fact]
        public void A_gathering_group_gets_no_air_cover()
        {
            world.Enemy("depot", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("depot", 0.5f);

            var plan = world.Tick();

            Assert.Equal(Phase.Gather, plan.MainAttack.Phase);
            Assert.Null(Mission(plan, AirMissionKind.Cap));
            Assert.DoesNotContain(plan.Air.Tasks, t => t.Kind == OperationKind.Cap);
        }

        [Fact]
        public void An_aircraft_coming_back_does_not_overfill_its_mission()
        {
            world.Enemy("depot", 20000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("depot", 0.5f);
            var both = AirCapability.AntiAir | AirCapability.AntiSurface;
            world.Air.Limit = 2;
            Flying("u1", both, "Strike:depot");
            Flying("u2", both, "Strike:depot");
            world.Tick();
            var raider = world.Enemy("raider", 4000f);
            world.Tick(30f);
            world.Air.Limit = 4;
            Flying("v1", AirCapability.AntiSurface, "Strike:depot");
            Flying("v2", AirCapability.AntiAir, "Cap:home");
            world.Tick(60f);

            world.Contacts.Remove(raider);
            var plan = world.Tick(400f);

            var strike = Mission(plan, AirMissionKind.Strike);
            Assert.Equal(strike.Wanted, strike.Aircraft.Count);
        }

        [Fact]
        public void A_radar_beside_an_air_defence_makes_it_one_to_jam()
        {
            var sam = Covered(radar: false, antiAir: 3f);
            var radar = world.Enemy("search", sam.Position.X + 500f, strength: 0f, kind: UnitClass.Building);
            radar.Radar = true;

            var plan = world.Tick();

            Assert.NotNull(Mission(plan, AirMissionKind.Sead));
            var sead = Assert.Single(plan.Air.Tasks, t => t.Kind == OperationKind.Sead);
            Assert.Equal(new[] { "search" }, sead.Members);
        }

        [Fact]
        public void No_troops_are_flown_onto_a_large_base_that_is_defended_at_its_edge()
        {
            world.Site("far", "Red", 20000f).Radius = 4000f;
            world.Look("far");
            world.Capture("far", 0.5f);
            world.Enemy("guard", 23000f);

            var plan = world.Tick();

            Assert.Equal(OperationKind.Capture, plan.MainAttack.Kind);
            Assert.Null(Mission(plan, AirMissionKind.Transport));
            Assert.NotNull(Mission(plan, AirMissionKind.Strike));
        }

        private void Complex()
        {
            world.Enemy("plant1", 60000f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("plant2", 60300f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("plant3", 60600f, strength: 0f, kind: UnitClass.Building);
            world.NuclearAllowed = true;
            world.Warheads = 2;
        }

        private static Operation Nuke(Plan plan)
        {
            return plan.Air.Tasks.SingleOrDefault(t => t.Kind == OperationKind.Nuke);
        }

        [Fact]
        public void A_spotted_complex_is_offered_as_a_nuclear_strike_when_the_side_may_and_can()
        {
            Complex();

            var nuke = Nuke(world.Tick());

            Assert.Equal(new[] { "plant1", "plant2", "plant3" }, nuke.Members.OrderBy(m => m));
            Assert.InRange(nuke.Position.X, 60000f, 60600f);
        }

        [Fact]
        public void No_nuclear_strike_without_escalation_or_warheads()
        {
            Complex();
            world.NuclearAllowed = false;
            Assert.Null(Nuke(world.Tick()));

            world.NuclearAllowed = true;
            world.Warheads = 0;
            Assert.Null(Nuke(world.Tick(10f)));
        }

        [Fact]
        public void No_nuclear_strike_on_what_has_not_been_spotted()
        {
            world.Site("far", "Red", 60000f);
            world.Capture("far", 1f);
            world.Destroy("plant", 1f);
            world.NuclearAllowed = true;
            world.Warheads = 2;

            Assert.Null(Nuke(world.Tick()));
        }

        [Fact]
        public void No_nuclear_strike_beside_our_own_units()
        {
            Complex();
            world.Vehicles(3, 61000f);

            Assert.Null(Nuke(world.Tick()));
        }

        [Fact]
        public void The_nuclear_target_stays_while_the_warheads_are_on_their_way()
        {
            Complex();
            var key = Nuke(world.Tick()).Key;

            world.Warheads = 0;

            Assert.Equal(key, Nuke(world.Tick(30f)).Key);
        }

        [Fact]
        public void A_target_half_destroyed_is_not_offered_again_at_once()
        {
            Complex();
            world.Enemy("plant4", 60900f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("plant5", 61200f, strength: 0f, kind: UnitClass.Building);
            Assert.NotNull(Nuke(world.Tick()));

            world.Contacts.RemoveAll(c => c.Id == "plant1" || c.Id == "plant2" || c.Id == "plant3");

            Assert.Null(Nuke(world.Tick(30f)));
            Assert.NotNull(Nuke(world.Tick(30f + world.Options.Cooldown + 1f)));
        }

        [Fact]
        public void A_nuclear_target_our_units_come_close_to_is_withdrawn_for_safety()
        {
            Complex();
            var key = Nuke(world.Tick()).TargetId;
            world.Vehicles(1, 61000f);

            var plan = world.Tick(30f);

            Assert.Null(Nuke(plan));
            var withdrawn = Assert.Single(plan.Decisions, d => d.Kind == OperationKind.Nuke);
            Assert.Equal(key, withdrawn.TargetId);
            Assert.Equal("withdrawn for safety", withdrawn.Reason);
        }

        [Fact]
        public void Spotting_more_buildings_neither_re_cuts_a_nuclear_target_nor_counts_as_striking_it()
        {
            world.NuclearAllowed = true;
            world.Warheads = 1;
            var at = new[] { 60000f, 61000f, 61500f, 61800f };
            for (var i = 0; i < at.Length; i++)
                world.Enemy("p" + (i + 2), at[i], strength: 0f, kind: UnitClass.Building);
            var key = Nuke(world.Tick()).Key;

            // Sorts first, and a cluster around it would take only one of the others.
            world.Enemy("p1", 58100f, strength: 0f, kind: UnitClass.Building);
            var nuke = Nuke(world.Tick(30f));

            Assert.Equal(key, nuke.Key);
            Assert.Subset(new HashSet<string>(nuke.Members), new HashSet<string> { "p2", "p3", "p4", "p5" });
        }

        [Fact]
        public void A_nuclear_target_with_no_warheads_left_is_dropped_after_a_while()
        {
            Complex();
            world.Tick();
            world.Warheads = 0;

            Assert.NotNull(Nuke(world.Tick(30f)));
            Assert.Null(Nuke(world.Tick(30f + world.Options.WarheadGrace + 1f)));
        }

        [Fact]
        public void A_nuclear_strike_under_radar_air_defence_gets_a_linked_sead_task()
        {
            Complex();
            world.Enemy("sam", 63000f, strength: 30f, airRange: 10000f).Radar = true;

            var plan = world.Tick();

            var sead = Assert.Single(plan.Air.Tasks, t => t.Kind == OperationKind.Sead);
            Assert.Equal(Nuke(plan).Key, sead.Link);
        }
    }
}
