using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class GroundOrdersTests
    {
        private static readonly MapPoint Target = new MapPoint(10000f, 0f);
        private static readonly MapPoint Assembly = new MapPoint(7000f, 0f);
        private static readonly MapPoint West = new MapPoint(-5000f, 0f);
        private static readonly MapPoint East = new MapPoint(5000f, 0f);

        private readonly GroundOrders orders = new GroundOrders(new OrderOptions());
        private readonly Dictionary<string, UnitState> units = new Dictionary<string, UnitState>();
        private readonly Dictionary<string, Park> parks =
            new Dictionary<string, Park> { { "W", West }, { "E", East } };

        private UnitState? Read(string id)
        {
            UnitState state;
            return units.TryGetValue(id, out state) ? state : (UnitState?)null;
        }

        private void Unit(string id, float x, float z = 0f, bool free = true, float speed = 0f)
        {
            units[id] = new UnitState { Position = new MapPoint(x, z), Free = free, Speed = speed };
        }

        private static Operation Attack(Phase phase, MapPoint? assembly, params string[] ids)
        {
            return new Operation
            {
                Kind = OperationKind.Capture, TargetId = "T", Position = Target, Phase = phase,
                Assembly = assembly, Units = ids.ToList()
            };
        }

        private void Planned(params Operation[] operations)
        {
            var plan = new Plan();
            plan.Operations.AddRange(operations);
            orders.Update(plan, parks, Read);
        }

        /// <summary>Gives every order there is to give, as the plugin would, one by one.</summary>
        private List<OrderRequest> Drain(float now)
        {
            var given = new List<OrderRequest>();
            OrderRequest request;
            while ((request = orders.Next(now, Read)) != null)
            {
                Assert.True(given.Count < 100, "the same order over and over");
                given.Add(request);
                orders.Issued(request.Id, now, request.To, request.To, Read(request.Id).Value);
            }
            return given;
        }

        [Fact]
        public void A_free_unit_of_an_operation_is_ordered_to_its_target_once()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, Assembly, "a"));

            var order = Assert.Single(Drain(0f));
            Assert.Equal(Target.X, order.To.X);
            Assert.True(orders.Holds("a"));
            Planned(Attack(Phase.Strike, Assembly, "a"));
            Assert.Empty(Drain(100f));
        }

        [Fact]
        public void A_gathering_attack_waits_at_the_assembly_point_until_it_is_to_strike()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Gather, Assembly, "a"));
            Assert.Equal(Assembly.X, Assert.Single(Drain(0f)).To.X);

            Planned(Attack(Phase.Strike, Assembly, "a"));
            Assert.Equal(Target.X, Assert.Single(Drain(45f)).To.X);
        }

        [Fact]
        public void An_order_says_why_the_unit_is_wanted_there()
        {
            Unit("a", 0f);
            Unit("b", 0f);
            Unit("c", 0f);
            var plan = new Plan();
            plan.Operations.Add(Attack(Phase.Gather, Assembly, "a"));
            plan.Operations.Add(new Operation
            {
                Kind = OperationKind.Defend, TargetId = "E", Position = East, Units = new List<string> { "b" }
            });
            plan.Garrisons["W"] = new List<string> { "c" };
            orders.Update(plan, parks, Read);

            Assert.Equal(
                new[] { "a Capture:T", "b Defend:E", "c Garrison:W" },
                Drain(0f).Select(o => o.Id + " " + o.Why).OrderBy(o => o));

            // No longer in the plan: each goes to the nearest base.
            orders.Update(new Plan(), parks, Read);
            Assert.All(Drain(45f), o => Assert.Equal("home", o.Why));
        }

        [Fact]
        public void A_unit_spoken_for_is_never_ordered()
        {
            Unit("a", 0f, free: false);
            Planned(Attack(Phase.Strike, null, "a", "gone"));

            Assert.Empty(Drain(0f));
            Assert.False(orders.Holds("a"));
        }

        [Fact]
        public void A_unit_taken_between_plan_and_order_is_not_ordered()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Unit("a", 0f, free: false);

            Assert.Empty(Drain(0f));
        }

        [Theory]
        [InlineData(150f, false)]
        [InlineData(250f, true)]
        public void Only_a_destination_that_moves_far_enough_is_ordered_again(float moved, bool again)
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            var operation = Attack(Phase.Strike, null, "a");
            operation.Position = new MapPoint(Target.X + moved, 0f);
            Planned(operation);

            Assert.Equal(again ? 1 : 0, Drain(45f).Count);
        }

        [Fact]
        public void A_replaced_order_is_given_again_after_a_pause()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            orders.Replaced("a");

            Assert.Empty(Drain(10f));
            Assert.Single(Drain(31f));
            Assert.Empty(Drain(100f));
        }

        [Fact]
        public void A_unit_whose_order_keeps_being_replaced_is_let_go_of()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            var now = 0f;
            for (var i = 0; i < 3; i++)
            {
                orders.Replaced("a");
                orders.Check(now, Read);
                Assert.Equal(i < 2, orders.Holds("a"));
                now += 40f;
                Drain(now);
            }

            Assert.False(orders.Holds("a"));
            Assert.True(orders.Blocked("a"));
        }

        [Fact]
        public void A_player_order_releases_the_unit_until_it_has_arrived_and_stands()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);

            Assert.True(orders.PlayerOrder("a", new MapPoint(3000f, 0f)));
            Assert.False(orders.Holds("a"));
            Assert.True(orders.Blocked("a"));

            // Idle again but nowhere near where the player sent it, as after an order ignored on a bridge.
            orders.Check(5000f, Read);
            Planned(Attack(Phase.Strike, null, "a"));
            Assert.Empty(Drain(5000f));

            Unit("a", 2980f, speed: 5f);
            orders.Check(5001f, Read);
            Assert.True(orders.Blocked("a"));

            Unit("a", 2980f, free: false);
            orders.Check(5002f, Read);
            Assert.True(orders.Blocked("a"));

            Unit("a", 2980f);
            orders.Check(5003f, Read);
            Assert.False(orders.Blocked("a"));
        }

        [Fact]
        public void A_unit_spoken_for_or_gone_is_released_at_the_next_check()
        {
            Unit("a", 0f);
            Unit("b", 0f);
            Planned(Attack(Phase.Strike, null, "a", "b"));
            Drain(0f);
            Unit("a", 0f, free: false);
            units.Remove("b");

            var released = orders.Check(1f, Read);

            Assert.Equal(new[] { ReleaseReason.Taken, ReleaseReason.Gone }, released.Select(r => r.Reason));
            Assert.False(orders.Holds("a"));
            Assert.False(orders.Blocked("a"));
        }

        [Fact]
        public void A_unit_that_makes_no_progress_is_released_for_a_while()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);

            Assert.Empty(orders.Check(170f, Read));
            Assert.Equal(ReleaseReason.Stuck, Assert.Single(orders.Check(181f, Read)).Reason);
            Assert.True(orders.Blocked("a"));
            Planned(Attack(Phase.Strike, null, "a"));
            Assert.Empty(Drain(200f));

            orders.Check(181f + 601f, Read);
            Assert.False(orders.Blocked("a"));
        }

        [Fact]
        public void New_orders_do_not_put_off_the_stuck_limit()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            Planned(Attack(Phase.Gather, Assembly, "a"));
            Drain(90f);

            Assert.Equal(ReleaseReason.Stuck, Assert.Single(orders.Check(181f, Read)).Reason);
        }

        [Theory]
        // Getting closer.
        [InlineData(300f, 0f)]
        // Driving round: no closer, but well away from where it was.
        [InlineData(0f, 600f)]
        public void A_unit_on_its_way_is_not_stuck(float x, float z)
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            Unit("a", x, z);
            Assert.Empty(orders.Check(170f, Read));
            Assert.Empty(orders.Check(300f, Read));
        }

        [Fact]
        public void A_unit_that_has_arrived_waits_as_long_as_it_takes()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Gather, Assembly, "a"));
            Drain(0f);
            Unit("a", Assembly.X - 150f);

            Assert.Empty(orders.Check(100f, Read));
            Assert.Empty(orders.Check(5000f, Read));
            Assert.True(orders.Holds("a"));
        }

        [Fact]
        public void An_ignored_order_is_tried_again_and_holds_nothing()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            var request = orders.Next(0f, Read);
            orders.Ignored(request.Id, 0f);

            Assert.False(orders.Holds("a"));
            Assert.Null(orders.Next(5f, Read));
            Assert.NotNull(orders.Next(11f, Read));
        }

        [Fact]
        public void A_unit_no_longer_wanted_goes_to_the_nearest_own_base_and_stays_held()
        {
            Unit("a", 3000f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            Planned();

            Assert.Equal(East.X, Assert.Single(Drain(45f)).To.X);
            Assert.True(orders.Holds("a"));
            // The other base is nearer by now, but it is not turned round.
            Unit("a", -2000f);
            Planned();
            Assert.Empty(Drain(90f));

            // Its base is lost: another one.
            parks.Remove("E");
            Planned();
            Assert.Equal(West.X, Assert.Single(Drain(135f)).To.X);
        }

        [Fact]
        public void With_no_base_left_an_unwanted_unit_is_released()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            parks.Clear();
            Planned();

            Assert.Equal(ReleaseReason.NoDestination, Assert.Single(orders.Check(45f, Read)).Reason);
        }

        [Fact]
        public void A_unit_the_commander_never_moved_is_left_alone()
        {
            Unit("a", 0f);
            var plan = new Plan();
            plan.Reserve.Add("a");
            orders.Update(plan, parks, Read);

            Assert.Empty(Drain(0f));
        }

        [Fact]
        public void A_garrison_goes_to_the_parking_of_its_base()
        {
            Unit("a", 0f);
            parks["B"] = new MapPoint(2000f, 0f);
            var plan = new Plan();
            plan.Garrisons["B"] = new List<string> { "a" };
            orders.Update(plan, parks, Read);

            Assert.Equal(2000f, Assert.Single(Drain(0f)).To.X);
        }

        [Fact]
        public void Releasing_everything_returns_the_held_units_and_forgets_the_rest()
        {
            Unit("a", 0f);
            Unit("b", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            Drain(0f);
            Planned(Attack(Phase.Strike, null, "a", "b"));

            Assert.Equal(new[] { "a" }, orders.ReleaseAll());
            Assert.Empty(Drain(100f));
            Assert.False(orders.Holds("a"));
        }

        [Fact]
        public void A_unit_that_failed_is_left_alone_for_a_while()
        {
            Unit("a", 0f);
            Planned(Attack(Phase.Strike, null, "a"));
            orders.Failed("a", 0f);

            Assert.Empty(Drain(0f));
            Assert.True(orders.Blocked("a"));
        }

        private static float Apart(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }

        [Theory]
        [InlineData(Phase.Gather)]
        [InlineData(Phase.Hold)]
        public void Vehicles_that_wait_are_spread_round_the_point(Phase phase)
        {
            var ids = Enumerable.Range(0, 20).Select(i => "u" + i.ToString("00")).ToArray();
            foreach (var id in ids)
                Unit(id, 0f);
            var point = phase == Phase.Gather ? Assembly : East;
            var operation = phase == Phase.Gather
                ? Attack(phase, Assembly, ids)
                : new Operation
                {
                    Kind = OperationKind.Defend, TargetId = "E", Position = new MapPoint(5300f, 0f), Phase = phase,
                    Units = ids.ToList()
                };
            Planned(operation);

            var given = Drain(0f).Select(o => o.To).ToList();

            Assert.Equal(20, given.Count);
            Assert.All(given, to => Assert.InRange(Apart(to, point), 0f, 200f));
            foreach (var one in given)
                Assert.All(given.Where(o => !o.Equals(one)), other => Assert.True(Apart(one, other) > 20f));

            // The same plan again, and one vehicle fewer: nobody else is moved about.
            operation.Units = ids.Skip(1).ToList();
            Planned(operation);
            Assert.DoesNotContain(Drain(45f), o => o.Id != "u00");
        }

        [Fact]
        public void Vehicles_that_have_reached_a_gathering_place_are_waiting_for_that_attack()
        {
            Unit("a", 0f);
            Unit("b", 0f);
            Planned(Attack(Phase.Gather, Assembly, "a", "b"));
            OrderRequest request;
            while ((request = orders.Next(0f, Read)) != null)
            {
                // Moved out of water, a long way from what was asked.
                orders.Issued(request.Id, 0f, request.To, new MapPoint(3000f, 0f), Read(request.Id).Value);
            }
            Unit("a", 3050f);

            var waiting = orders.Waiting(Read);

            Assert.Equal(new[] { "a" }, waiting.Keys);
            Assert.Equal("Capture:T", waiting["a"]);
            Planned(Attack(Phase.Strike, Assembly, "a", "b"));
            Assert.Empty(orders.Waiting(Read));
        }

        [Theory]
        [InlineData(300, 45)]
        [InlineData(100, 45)]
        public void Nobody_is_starved_of_orders(int count, int perTick)
        {
            var ids = Enumerable.Range(0, count).Select(i => "u" + i.ToString("000")).ToArray();
            foreach (var id in ids)
                Unit(id, 0f);
            var given = new HashSet<string>();
            for (var tick = 0; tick < 10; tick++)
            {
                var operation = Attack(Phase.Strike, null, ids);
                operation.Position = new MapPoint(20000f + 675f * tick, 0f);
                Planned(operation);
                for (var i = 0; i < perTick; i++)
                {
                    var now = tick * 45f + i * 45f / perTick;
                    var request = orders.Next(now, Read);
                    if (request == null)
                        break;
                    given.Add(request.Id);
                    orders.Issued(request.Id, now, request.To, request.To, Read(request.Id).Value);
                }
            }

            Assert.Equal(count, given.Count);
        }

        [Fact]
        public void Parking_is_the_nearest_clear_place_to_the_centre_of_a_base()
        {
            var centre = new MapPoint(0f, 0f);
            Assert.Equal(1000f, Parking.Choose(new MapPoint(1000f, 0f), 0f, p => true, p => true).At.X);

            // A runway running north through the middle of the base.
            var clear = Parking.Choose(centre, 1000f, p => System.Math.Abs(p.X) > 300f, p => true).At;
            Assert.True(System.Math.Abs(clear.X) > 300f);
            Assert.InRange(Apart(clear, centre), 300f, 500f);

            Assert.Null(Parking.Choose(centre, 0f, p => false, p => true));
        }

        [Fact]
        public void Parking_stays_inside_the_capture_radius_even_where_nothing_is_clear()
        {
            var centre = new MapPoint(0f, 0f);
            var nearRunway = Parking.Choose(
                centre, 800f, p => System.Math.Abs(p.X) > 900f, p => System.Math.Abs(p.X) > 30f);
            Assert.InRange(Apart(nearRunway.At, centre), 30f, 800f);
            Assert.True(System.Math.Abs(nearRunway.At.X) > 30f);

            Assert.Equal(0f, Apart(Parking.Choose(centre, 800f, p => false, p => false).At, centre));
        }

        [Fact]
        public void Vehicles_guarding_a_base_all_stand_inside_its_capture_radius()
        {
            var ids = Enumerable.Range(0, 60).Select(i => "u" + i.ToString("00")).ToArray();
            foreach (var id in ids)
                Unit(id, 3000f);
            var centre = new MapPoint(0f, 0f);
            // Parked at the very edge.
            parks["B"] = new Park(new MapPoint(550f, 0f), centre, 600f);
            var plan = new Plan();
            plan.Garrisons["B"] = ids.ToList();
            orders.Update(plan, parks, Read);

            var given = Drain(0f).Select(o => o.To).ToList();

            Assert.Equal(60, given.Count);
            Assert.All(given, to => Assert.InRange(Apart(to, centre), 0f, 600f));
            foreach (var one in given)
                Assert.All(given.Where(o => !o.Equals(one)), other => Assert.True(Apart(one, other) > 20f));
        }

        [Fact]
        public void Artillery_is_given_the_main_attack_and_nothing_else()
        {
            var plan = new Plan();
            Assert.Null(GroundOrders.ArtilleryArea(plan));

            // For a defence the game's own choice is as good or better.
            plan.Operations.Add(new Operation { Kind = OperationKind.Defend, Position = West });
            Assert.Null(GroundOrders.ArtilleryArea(plan));

            plan.MainAttack = Attack(Phase.Gather, Assembly);
            Assert.Equal(Target.X, GroundOrders.ArtilleryArea(plan).Value.X);
        }
    }
}
