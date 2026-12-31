using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class LaunchControlTests
    {
        private static LaunchControl Of(PersonalityKind kind = PersonalityKind.Balanced)
        {
            return new LaunchControl(Personality.Apply(kind, new PlannerOptions()));
        }

        private static LaunchTarget Target(
            string id, LaunchTargetKind kind, float x = 40000f, float value = 20f, bool building = true)
        {
            return new LaunchTarget
            {
                Id = id, Kind = kind, Position = new MapPoint(x, 0f), Value = value, Strategic = building,
                Building = building
            };
        }

        private static LaunchTarget Tank(string id, float x)
        {
            return Target(id, LaunchTargetKind.Vehicle, x, 10f, false);
        }

        private static Launcher Launcher(
            string id, IEnumerable<LaunchTarget> can, int missiles = 2, LauncherKind kind = LauncherKind.Ballistic)
        {
            return new Launcher
            {
                Id = id, Kind = kind, Missiles = missiles, Speed = kind == LauncherKind.Ship ? 300f : 1400f,
                Ready = true, Position = new MapPoint(-50000f, 0f), Needs = can.ToDictionary(t => t.Id, t => 0.8f)
            };
        }

        /// <summary>A long-range missile battery: it takes this many incoming missiles.</summary>
        private static MissileDefence Sam(float x = 40000f, int soak = 4, float range = 15000f)
        {
            return new MissileDefence
            {
                Id = "sam" + x, Position = new MapPoint(x, 0f), Range = range, MaxSpeed = 100000f, Low = true,
                Soak = soak
            };
        }

        private static LaunchPicture Picture(
            IEnumerable<Launcher> launchers, IEnumerable<LaunchTarget> targets, float now = 100f,
            params MissileDefence[] defences)
        {
            return new LaunchPicture
            {
                Now = now, Launchers = launchers.ToList(), Targets = targets.ToList(), Defences = defences.ToList()
            };
        }

        private static string[] Orders(LaunchPlan plan)
        {
            return plan.Orders.Select(o => o.Launcher + ">" + o.Target + "x" + o.Missiles).ToArray();
        }

        [Fact]
        public void An_undefended_factory_gets_only_as_many_missiles_as_it_needs()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var plan = Of().Plan(Picture(new[] { Launcher("a", targets), Launcher("b", targets) }, targets));
            Assert.Equal(new[] { "a>factoryx1" }, Orders(plan));
        }

        [Fact]
        public void Nothing_suitable_holds_fire()
        {
            var targets = new[]
            {
                Target("hangar", LaunchTargetKind.Building), Tank("lone", 60000f),
                Target("ship", LaunchTargetKind.Ship, 30000f, 800f, false),
                // Not worth a ballistic missile.
                Target("emplacement", LaunchTargetKind.AirDefence, 45000f, 0.25f)
            };
            Assert.Empty(Of().Plan(Picture(new[] { Launcher("a", targets) }, targets)).Orders);
        }

        [Fact]
        public void Only_what_the_launcher_can_fire_on_is_given_to_it()
        {
            var factory = Target("factory", LaunchTargetKind.Factory);
            var launcher = Launcher("a", new LaunchTarget[0]);
            Assert.Empty(Of().Plan(Picture(new[] { launcher }, new[] { factory })).Orders);
        }

        [Fact]
        public void A_defence_the_side_cannot_saturate_keeps_the_target_safe()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var plan = Of().Plan(Picture(new[] { Launcher("a", targets) }, targets, 100f, Sam()));
            Assert.Empty(plan.Orders);
            Assert.Equal(1, plan.Defended);
        }

        [Fact]
        public void Enough_launchers_saturate_the_defence_together()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            // One to destroy it and six for the battery to take.
            var launchers = new[] { "a", "b", "c", "d" }.Select(id => Launcher(id, targets)).ToArray();
            var plan = Of().Plan(Picture(launchers, targets, 100f, Sam()));
            Assert.Equal(new[] { "a>factoryx2", "b>factoryx2", "c>factoryx2", "d>factoryx1" }, Orders(plan));
        }

        /// <summary>Ten launchers against one target under a battery that takes this many.</summary>
        private static LaunchPlan UnderSam(LaunchTarget target, int soak)
        {
            var targets = new[] { target };
            var launchers = Enumerable.Range(0, 10).Select(i => Launcher("l" + i, targets)).ToArray();
            return Of().Plan(Picture(launchers, targets, 100f, Sam(40000f, soak)));
        }

        [Fact]
        public void A_defended_vehicle_gets_a_salvo_of_eight_at_most()
        {
            var vehicle = Target("aa", LaunchTargetKind.AirDefence, 40000f, 20f, false);
            // One to destroy it and six for the battery to take.
            Assert.Equal(7, UnderSam(vehicle, 4).Orders.Sum(o => o.Missiles));

            // Nine would get through: none are sent, rather than eight.
            var left = UnderSam(vehicle, 5);
            Assert.Empty(left.Orders);
            Assert.Equal(1, left.Defended);
        }

        [Fact]
        public void A_defended_building_takes_whatever_salvo_gets_through()
        {
            var building = Target("radar", LaunchTargetKind.AirDefence);
            Assert.Equal(9, UnderSam(building, 5).Orders.Sum(o => o.Missiles));
        }

        [Theory]
        [InlineData(PersonalityKind.Gambler, 3, true)]
        [InlineData(PersonalityKind.Aggressive, 3, true)]
        [InlineData(PersonalityKind.Balanced, 3, false)]
        [InlineData(PersonalityKind.Balanced, 4, true)]
        [InlineData(PersonalityKind.Cautious, 20, false)]
        [InlineData(PersonalityKind.Methodical, 20, false)]
        public void Personality_decides_how_soon_it_tries_to_saturate(
            PersonalityKind kind, int launchers, bool fires)
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var fleet = Enumerable.Range(0, launchers).Select(i => Launcher("l" + i, targets)).ToArray();
            var plan = Of(kind).Plan(Picture(fleet, targets, 100f, Sam()));
            Assert.Equal(fires, plan.Orders.Count > 0);
        }

        [Fact]
        public void A_defence_out_of_range_of_the_target_or_too_slow_for_the_missile_does_not_count()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var far = Sam(80000f);
            var slow = Sam();
            // 90 km of ballistic flight arrives at about 940 m/s.
            slow.MaxSpeed = 700f;
            var plan = Of().Plan(Picture(new[] { Launcher("a", targets) }, targets, 100f, far, slow));
            Assert.Single(plan.Orders);
        }

        [Fact]
        public void A_slow_defence_still_counts_against_a_short_shot()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory, -20000f) };
            var slow = Sam(-20000f);
            slow.MaxSpeed = 700f;
            var plan = Of().Plan(Picture(new[] { Launcher("a", targets) }, targets, 100f, slow));
            Assert.Empty(plan.Orders);
        }

        [Fact]
        public void A_defence_that_cannot_see_low_does_not_count_against_a_ships_missile()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var high = Sam();
            high.Low = false;
            var ship = Launcher("ship", targets, 16, LauncherKind.Ship);
            Assert.Single(Of().Plan(Picture(new[] { ship }, targets, 100f, high)).Orders);
        }

        [Fact]
        public void Air_defences_that_cannot_stop_the_missile_are_targets_and_ships_are_for_ship_missiles()
        {
            var targets = new[]
            {
                Target("aa", LaunchTargetKind.AirDefence, 40000f, 8f, false),
                Target("ship", LaunchTargetKind.Ship, 30000f, 800f, false)
            };
            Assert.Equal(new[] { "a>aax1" }, Orders(Of().Plan(Picture(new[] { Launcher("a", targets) }, targets))));
            var ship = Launcher("s", targets, 16, LauncherKind.Ship);
            Assert.Equal(
                new[] { "s>aax1", "s>shipx1" }, Orders(Of().Plan(Picture(new[] { ship }, targets))).OrderBy(o => o));
        }

        [Fact]
        public void A_ships_missiles_go_to_enemy_ships_first()
        {
            var targets = new[]
            {
                Target("factory", LaunchTargetKind.Factory),
                Target("ship", LaunchTargetKind.Ship, 30000f, 800f, false)
            };
            var ship = Launcher("s", targets, 1, LauncherKind.Ship);
            Assert.Equal(new[] { "s>shipx1" }, Orders(Of().Plan(Picture(new[] { ship }, targets))));
        }

        [Fact]
        public void Massed_vehicles_get_one_missile_among_them()
        {
            var tanks = Enumerable.Range(0, 5).Select(i => Tank("t" + i, 40000f + i * 50f)).ToArray();
            var plan = Of().Plan(Picture(new[] { Launcher("a", tanks, 2), Launcher("b", tanks, 2) }, tanks));
            Assert.Single(plan.Orders);
            Assert.Equal(1, plan.Orders[0].Missiles);
        }

        [Fact]
        public void A_nuclear_launcher_takes_strategic_targets_only()
        {
            var tanks = Enumerable.Range(0, 6).Select(i => Tank("t" + i, 40000f + i * 50f)).ToList();
            var targets = tanks.Concat(new[]
            {
                Target("alone", LaunchTargetKind.Depot, 90000f),
                Target("factory", LaunchTargetKind.Factory, 60000f)
            }).ToArray();
            var plan = Of().Plan(Picture(new[] { Launcher("n", targets, 2, LauncherKind.Nuclear) }, targets));
            Assert.Equal(new[] { "n>factoryx1" }, Orders(plan));
        }

        [Fact]
        public void A_cluster_of_buildings_takes_one_nuclear_missile()
        {
            var targets = new[]
            {
                Target("hangar1", LaunchTargetKind.Building, 40000f),
                Target("hangar2", LaunchTargetKind.Building, 40300f)
            };
            var plan = Of().Plan(Picture(new[] { Launcher("n", targets, 2, LauncherKind.Nuclear) }, targets));
            Assert.Single(plan.Orders);
        }

        [Fact]
        public void No_nuclear_missile_near_own_units_or_players()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var picture = Picture(new[] { Launcher("n", targets, 2, LauncherKind.Nuclear) }, targets);
            picture.Friends.Add(new MapPoint(42000f, 0f));
            var control = Of();
            var plan = control.Plan(picture);
            Assert.Empty(plan.Orders);
            Assert.Equal(1, plan.Unsafe);
        }

        [Fact]
        public void A_nuclear_order_is_withdrawn_when_someone_comes_near()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var launchers = new[] { Launcher("n", targets, 2, LauncherKind.Nuclear) };
            var control = Of();
            Assert.Single(control.Plan(Picture(launchers, targets)).Orders);
            var later = Picture(launchers, targets, 105f);
            later.Friends.Add(new MapPoint(41000f, 0f));
            Assert.Empty(control.Plan(later).Orders);
        }

        [Fact]
        public void Nuclear_missiles_from_two_launchers_do_not_add_up_against_a_defence()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var launchers = new[] { "a", "b", "c", "d" }
                .Select(id => Launcher(id, targets, 2, LauncherKind.Nuclear)).ToArray();
            Assert.Empty(Of(PersonalityKind.Gambler).Plan(Picture(launchers, targets, 100f, Sam())).Orders);
        }

        [Fact]
        public void An_order_stands_while_the_other_launchers_make_ready_to_fire()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var launchers = new[] { "a", "b", "c", "d" }.Select(id => Launcher(id, targets)).ToArray();
            var control = Of();
            var first = Orders(control.Plan(Picture(launchers, targets, 100f, Sam())));
            // The first is planning its salvo and no longer counts as ready.
            launchers[0].Ready = false;
            var second = Orders(control.Plan(Picture(launchers, targets, 110f, Sam())));
            Assert.Equal(first, second);
        }

        [Fact]
        public void A_target_that_has_just_been_fired_on_is_left_a_while_and_then_tried_again()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var launchers = new[] { Launcher("a", targets), Launcher("b", targets) };
            var control = Of();
            Assert.Single(control.Plan(Picture(launchers, targets, 100f)).Orders);
            Assert.Empty(control.Plan(Picture(launchers, targets, 200f)).Orders);
            // Longer than the missile takes to get there, 90 km out.
            Assert.Empty(control.Plan(Picture(launchers, targets, 300f)).Orders);
            Assert.Single(control.Plan(Picture(launchers, targets, 600f)).Orders);
        }

        // The shipped warships: their point defence by what each weapon can take, and the missiles they carry.
        private static IEnumerable<MissileDefence> PointDefence(LaunchTarget ship, params int[] soaks)
        {
            return soaks.Select(soak => new MissileDefence
            {
                Id = ship.Id, Position = ship.Position, Range = 3000f, MaxSpeed = 100000f, Low = true, Soak = soak
            });
        }

        private static readonly int[] Frigate = { 4, 2, 2, 2, 4, 4 };
        private static readonly int[] Corvette = { 4, 2, 2 };

        /// <summary>A destroyer's AShM-300 (pK 3) or a frigate's AGM-99 (pK 2) against a ship of this toughness.</summary>
        private static Launcher Warship(string id, int missiles, float pK, params KeyValuePair<LaunchTarget, float>[] at)
        {
            return new Launcher
            {
                Id = id, Kind = LauncherKind.Ship, Missiles = missiles, Speed = 300f, Ready = true,
                Position = new MapPoint(0f, 0f), Needs = at.ToDictionary(t => t.Key.Id, t => t.Value / pK)
            };
        }

        private static KeyValuePair<LaunchTarget, float> Tough(LaunchTarget target, float toughness)
        {
            return new KeyValuePair<LaunchTarget, float>(target, toughness);
        }

        private static LaunchTarget Ship(string id, float value = 750f)
        {
            return Target(id, LaunchTargetKind.Ship, 40000f, value, false);
        }

        [Theory]
        [InlineData(PersonalityKind.Balanced)]
        [InlineData(PersonalityKind.Cautious)]
        [InlineData(PersonalityKind.Methodical)]
        public void A_warships_own_point_defence_does_not_keep_it_safe(PersonalityKind kind)
        {
            var frigate = Ship("frigate");
            var destroyer = Warship("d", 48, 3f, Tough(frigate, 40f));
            var plan = Of(kind).Plan(Picture(
                new[] { destroyer }, new[] { frigate }, 100f, PointDefence(frigate, Frigate).ToArray()));
            // 14 to sink it and 27 for the 18 its defences can take.
            Assert.Equal(new[] { "d>frigatex41" }, Orders(plan));
        }

        [Fact]
        public void A_warship_short_of_missiles_fires_what_it_has()
        {
            var frigate = Ship("frigate");
            var ours = Warship("f", 32, 2f, Tough(frigate, 40f));
            var plan = Of().Plan(Picture(
                new[] { ours }, new[] { frigate }, 100f, PointDefence(frigate, Frigate).ToArray()));
            Assert.Equal(new[] { "f>frigatex32" }, Orders(plan));
        }

        [Fact]
        public void What_is_left_over_from_one_ship_is_not_thrown_at_the_next()
        {
            var frigate = Ship("frigate");
            var corvette = Ship("corvette", 190f);
            // Out of reach of each other's guns.
            corvette.Position = new MapPoint(60000f, 0f);
            var destroyer = Warship("d", 48, 3f, Tough(frigate, 40f), Tough(corvette, 8f));
            var plan = Of().Plan(Picture(
                new[] { destroyer }, new[] { frigate, corvette }, 100f,
                PointDefence(frigate, Frigate).Concat(PointDefence(corvette, Corvette)).ToArray()));
            Assert.Equal(new[] { "d>frigatex41" }, Orders(plan));
        }

        [Fact]
        public void No_second_warship_adds_a_salvo_while_the_first_is_still_making_its_own_ready()
        {
            var frigate = Ship("frigate");
            var first = Warship("a", 48, 3f, Tough(frigate, 40f));
            var second = Warship("b", 48, 3f, Tough(frigate, 40f));
            var defences = PointDefence(frigate, Frigate).ToArray();
            var control = Of();
            second.Ready = false;
            Assert.Equal(
                new[] { "a>frigatex41" },
                Orders(control.Plan(Picture(new[] { first, second }, new[] { frigate }, 100f, defences))));
            first.Ready = false;
            first.Preparing = true;
            second.Ready = true;
            // Ten seconds a missile: long past the time an order otherwise stands or a target is left.
            foreach (var now in new[] { 170f, 285f, 500f })
            {
                Assert.Equal(
                    new[] { "a>frigatex41" },
                    Orders(control.Plan(Picture(new[] { first, second }, new[] { frigate }, now, defences))));
            }
            // Launched: the missiles are still on their way.
            first.Preparing = false;
            first.Missiles = 7;
            Assert.Empty(control.Plan(Picture(new[] { first, second }, new[] { frigate }, 600f, defences)).Orders);
        }

        /// <summary>The orders given over some minutes, each counted once; the targets stand meanwhile.</summary>
        private static List<string> OverTime(LaunchTarget[] targets, LauncherKind kind, float until)
        {
            var control = Of();
            var launchers = new[] { Launcher("a", targets, 2, kind), Launcher("b", targets, 2, kind) };
            var given = new List<string>();
            for (var now = 100f; now <= until; now += 10f)
            {
                foreach (var order in Orders(control.Plan(Picture(launchers, targets, now))))
                {
                    if (!given.Contains(order))
                        given.Add(order);
                }
            }
            return given;
        }

        [Fact]
        public void A_cluster_gets_no_further_nuclear_missile_while_the_first_is_flying()
        {
            var targets = Enumerable.Range(0, 6)
                .Select(i => Target("h" + i, LaunchTargetKind.Building, 100000f + i * 150f, 5f)).ToArray();
            // 150 km: about five minutes in the air.
            Assert.Single(OverTime(targets, LauncherKind.Nuclear, 440f));
        }

        [Fact]
        public void Massed_vehicles_get_no_further_missile_while_the_first_is_flying()
        {
            var tanks = Enumerable.Range(0, 6).Select(i => Tank("t" + i, 100000f + i * 50f)).ToArray();
            Assert.Single(OverTime(tanks, LauncherKind.Ballistic, 440f));
        }

        [Fact]
        public void Only_strategic_buildings_make_a_cluster_for_a_nuclear_warhead()
        {
            var bunker = Target("bunker", LaunchTargetKind.Building, 40000f);
            var tower = Target("tower", LaunchTargetKind.Building, 40300f);
            tower.Strategic = false;
            var targets = new[] { bunker, tower };
            Assert.Empty(
                Of().Plan(Picture(new[] { Launcher("n", targets, 2, LauncherKind.Nuclear) }, targets)).Orders);
        }

        [Fact]
        public void A_launcher_that_is_not_ready_is_given_nothing()
        {
            var targets = new[] { Target("factory", LaunchTargetKind.Factory) };
            var launcher = Launcher("a", targets);
            launcher.Ready = false;
            Assert.Empty(Of().Plan(Picture(new[] { launcher }, targets)).Orders);
        }
    }
}
