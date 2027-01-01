using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class ExperimentTests
    {
        [Theory]
        [InlineData(false, false, ExperimentAction.Hold)]
        [InlineData(true, false, ExperimentAction.Plain)]
        [InlineData(false, true, ExperimentAction.Release)]
        // Release wins, so that a slip of the fingers never gives an order.
        [InlineData(true, true, ExperimentAction.Release)]
        public void Modifiers_choose_the_action(bool shift, bool ctrl, ExperimentAction expected)
        {
            Assert.Equal(expected, ExperimentRules.ActionFor(shift, ctrl));
        }

        [Fact]
        public void A_key_the_overlay_uses_clashes()
        {
            Assert.True(ExperimentRules.Clashes(10, 10, 11));
            Assert.True(ExperimentRules.Clashes(11, 10, 11));
            Assert.False(ExperimentRules.Clashes(8, 10, 11));
        }

        [Fact]
        public void Distance_is_measured_on_the_ground()
        {
            Assert.Equal(5f, ExperimentRules.Distance(1f, 1f, 4f, 5f), 3);
        }

        [Theory]
        // Taken as ordered.
        [InlineData(0f, 800f, true)]
        // Moved to the nearest water, but it did move.
        [InlineData(300f, 800f, true)]
        // Unit already heading there.
        [InlineData(0f, 0f, true)]
        // Destination untouched, as on a bridge.
        [InlineData(800f, 0f, false)]
        public void An_order_is_accepted_when_the_destination_is_the_point_or_has_moved(
            float offOrdered, float movedFromBefore, bool expected)
        {
            Assert.Equal(expected, ExperimentRules.Accepted(offOrdered, movedFromBefore));
        }

        [Theory]
        [InlineData(false, false, 10f, 0f, OrderStatus.Ignored)]
        [InlineData(true, true, 10f, 0f, OrderStatus.Replaced)]
        // A replaced order stays replaced even if it was also ignored at first.
        [InlineData(false, true, 10f, 0f, OrderStatus.Replaced)]
        [InlineData(true, false, 40f, 0.5f, OrderStatus.Arrived)]
        [InlineData(true, false, 40f, -5f, OrderStatus.Moving)]
        [InlineData(true, false, 400f, 5f, OrderStatus.Moving)]
        [InlineData(true, false, 400f, 0.2f, OrderStatus.Stopped)]
        public void Status_says_what_became_of_the_order(
            bool accepted, bool replaced, float distance, float speed, OrderStatus expected)
        {
            Assert.Equal(expected, ExperimentRules.Judge(accepted, replaced, distance, speed, 50f));
        }

        [Theory]
        [InlineData(OrderMethod.Hold, true, false)]
        [InlineData(OrderMethod.Hold, false, false)]
        [InlineData(OrderMethod.Plain, true, true)]
        [InlineData(OrderMethod.Plain, false, false)]
        public void The_hold_method_clears_the_flag_and_the_plain_order_leaves_it(
            OrderMethod method, bool current, bool expected)
        {
            var record = OrderRecord.Next(null, method, current);

            Assert.Equal(current, record.OriginalFlag);
            Assert.Equal(expected, record.Flag);
        }

        [Fact]
        public void A_repeated_order_keeps_the_original_flag()
        {
            var first = OrderRecord.Next(null, OrderMethod.Hold, true);
            // The flag now reads false, because of us.
            var second = OrderRecord.Next(first, OrderMethod.Hold, false);
            var control = OrderRecord.Next(second, OrderMethod.Plain, false);

            Assert.True(second.OriginalFlag);
            // The control group must not inherit the hold.
            Assert.True(control.Flag);
        }

        [Fact]
        public void A_new_order_is_not_replaced_yet()
        {
            var first = OrderRecord.Next(null, OrderMethod.Hold, true);
            first.Replaced = true;

            Assert.False(OrderRecord.Next(first, OrderMethod.Hold, false).Replaced);
        }

        [Theory]
        // Opportunity, times one plus threat, per metre.
        [InlineData(2f, 1f, 4000f, 5000f, 0.001f)]
        // Well beyond the weapon's reach counts half, as the game does.
        [InlineData(2f, 1f, 8000f, 5000f, 0.00025f)]
        // Beyond contact range it does not count at all.
        [InlineData(2f, 1f, 11000f, 50000f, 0f)]
        // The game marks an unusable weapon with a huge negative opportunity.
        [InlineData(float.MinValue, 1f, 4000f, 5000f, 0f)]
        public void Only_close_targets_are_scored(
            float opportunity, float threat, float range, float weaponRange, float expected)
        {
            Assert.Equal(expected,
                ExperimentRules.ContactScore(opportunity, threat, range, weaponRange, 10000f), 6);
        }

        [Theory]
        // Nothing chosen, nothing to drop.
        [InlineData(false, 0f, false)]
        [InlineData(true, 9000f, false)]
        [InlineData(true, 11000f, true)]
        public void A_distant_target_is_not_contact(bool hasTarget, float distance, bool dropped)
        {
            Assert.Equal(dropped, ExperimentRules.DropTarget(hasTarget, distance, 10000f));
        }

        [Theory]
        // A held ship also gets the game's hold-position flag, whatever it was before.
        [InlineData(OrderMethod.Hold, false, true)]
        [InlineData(OrderMethod.Hold, true, true)]
        // The control group keeps the ship's own.
        [InlineData(OrderMethod.Plain, false, false)]
        [InlineData(OrderMethod.Plain, true, true)]
        public void A_held_ship_also_holds_position(OrderMethod method, bool original, bool expected)
        {
            Assert.Equal(expected, OrderRecord.Next(null, method, original).ShipHold);
        }

        [Theory]
        [InlineData(ExperimentAction.Hold, true, true, StrikeOrder.Restrict)]
        // Open ground is the drive order as before.
        [InlineData(ExperimentAction.Hold, true, false, StrikeOrder.Move)]
        [InlineData(ExperimentAction.Plain, true, true, StrikeOrder.HoldFire)]
        [InlineData(ExperimentAction.Plain, true, false, StrikeOrder.HoldFire)]
        [InlineData(ExperimentAction.Hold, false, true, StrikeOrder.Move)]
        [InlineData(ExperimentAction.Plain, false, true, StrikeOrder.Move)]
        public void A_unit_with_fire_control_is_given_targets_instead_of_a_point(
            ExperimentAction action, bool hasFireControl, bool enemyUnderCursor, StrikeOrder expected)
        {
            Assert.Equal(expected, ExperimentRules.StrikeOrderFor(action, hasFireControl, enemyUnderCursor));
        }

        [Theory]
        [InlineData(false, false, SupplyAction.Release)]
        [InlineData(true, false, SupplyAction.HoldBack)]
        [InlineData(false, true, SupplyAction.Buy)]
        // Both at once never spends funds.
        [InlineData(true, true, SupplyAction.HoldBack)]
        public void Modifiers_choose_the_supply_action(bool shift, bool ctrl, SupplyAction expected)
        {
            Assert.Equal(expected, ExperimentRules.SupplyActionFor(shift, ctrl));
        }

        [Theory]
        [InlineData(null, 0)]
        [InlineData("AA", 1)]
        [InlineData("Radar", 2)]
        // Round to the start.
        [InlineData("Tank", 0)]
        // The type last released has run out.
        [InlineData("Mortar", 1)]
        public void Each_release_takes_the_next_type_in_stock(string last, int expected)
        {
            Assert.Equal(expected, ExperimentRules.NextInCycle(new[] { "AA", "Radar", "Tank" }, last));
        }

        [Fact]
        public void No_stock_has_no_next_type()
        {
            Assert.Equal(-1, ExperimentRules.NextInCycle(new string[0], "AA"));
        }

        [Theory]
        // Never yet, then only once the period has passed.
        [InlineData(float.NegativeInfinity, 5f, true)]
        [InlineData(5f, 64f, false)]
        [InlineData(5f, 65f, true)]
        public void Funds_are_logged_once_a_minute(float last, float now, bool due)
        {
            Assert.Equal(due, ExperimentRules.Due(last, now, 60f));
        }
    }
}
