using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class CardContentTests
    {
        private static SiteLabel IdleEnemy()
        {
            return new SiteLabel { Kind = SiteKind.Airbase, Side = Side.Enemy, Name = "Olis" };
        }

        private static Delivery Row(params string[] products)
        {
            return new Delivery
            {
                Products = products.Select(p => new ProductCount { Product = p, Count = 1 }).ToList()
            };
        }

        [Fact]
        public void Idle_enemy_base_has_a_card_only_with_something_to_say()
        {
            var label = IdleEnemy();
            label.Requests.Add(new SiteRequest { Kind = RequestKind.Capture });
            Assert.False(CardContent.HasCard(label));

            label.Objectives.Add(new SiteObjective { Name = "Capture airbase" });
            Assert.True(CardContent.HasCard(label));
            Assert.Equal("Capture airbase", CardContent.Chips(label).Single().Word);
        }

        [Fact]
        public void Friendly_base_has_a_card_when_it_has_anything_to_gauge()
        {
            var label = new SiteLabel { Kind = SiteKind.Airbase, Side = Side.Friendly, Detailed = true };
            Assert.False(CardContent.HasCard(label));
            label.HangarsTotal = 2;
            Assert.True(CardContent.HasCard(label));
        }

        [Theory]
        [InlineData(SiteKind.Airbase, Side.Enemy)]
        [InlineData(SiteKind.Airbase, Side.Neutral)]
        [InlineData(SiteKind.Airbase, Side.Friendly)]
        public void A_site_with_nothing_to_tell_has_no_card(SiteKind kind, Side side)
        {
            var label = new SiteLabel
            {
                Kind = kind, Side = side, Name = "Olis", Detailed = side == Side.Friendly
            };
            label.Requests.Add(new SiteRequest { Kind = RequestKind.Capture });

            Assert.False(CardContent.HasCard(label));
            Assert.Null(CardContent.KnownFactories(label));
            var tag = TagContent.Full(label, DetailLevel.Regional, label.Name);
            Assert.Equal("Olis", Assert.Single(tag.Head).Text);
            Assert.Empty(tag.Tail);
        }

        [Fact]
        public void A_last_known_position_alone_makes_no_card()
        {
            var label = IdleEnemy();
            label.LastKnown = true;
            Assert.False(CardContent.HasCard(label));
        }

        [Fact]
        public void Known_factories_are_a_count_and_nothing_more()
        {
            var label = IdleEnemy();
            label.FactoryCount = 1;
            Assert.True(CardContent.HasCard(label));
            Assert.Equal("1 factory", CardContent.KnownFactories(label));
            label.Kind = SiteKind.FactorySite;
            label.FactoryCount = 3;
            Assert.Equal("3 factories", CardContent.KnownFactories(label));
            // With detail the card lists them instead.
            label.Detailed = true;
            Assert.Null(CardContent.KnownFactories(label));
        }

        // A chip says what is wanted by itself; only somebody coming adds to it.
        [Theory]
        [InlineData(RequestKind.Rearm, 3, 0, null)]
        [InlineData(RequestKind.Rearm, 1, 1, "1 on the way")]
        [InlineData(RequestKind.Rearm, 4, 2, "2 on the way")]
        [InlineData(RequestKind.Repair, 1, 0, null)]
        [InlineData(RequestKind.Defend, 1, 0, null)]
        public void Chips_carry_no_explanation(RequestKind kind, int count, int served, string expected)
        {
            var label = new SiteLabel { Kind = SiteKind.Airbase, Side = Side.Friendly, Detailed = true };
            label.Requests.Add(new SiteRequest { Kind = kind, Count = count, Served = served });
            Assert.Equal(expected, CardContent.Chips(label).Single().Note);
        }

        [Fact]
        public void Deliveries_wrap_at_17_characters()
        {
            var lines = DeliveryBoard.Lines(Row("A-19", "C-75", "CI-22", "EW-25"));
            Assert.Equal(new[] { "A-19 · C-75", "CI-22 · EW-25" }, lines.ToArray());

            var counted = new Delivery
            {
                Products = new List<ProductCount> { new ProductCount { Product = "APC", Count = 2 } }
            };
            Assert.Equal(new[] { "APC ×2" }, DeliveryBoard.Lines(counted).ToArray());
        }

        [Fact]
        public void Board_fills_two_columns_by_line_count_keeping_the_order()
        {
            var first = Row("AAAAAAAAAA", "BBBBBBBBBB", "CCCCCCCCCC");
            var second = Row("D");
            var third = Row("E");
            var columns = DeliveryBoard.Columns(new List<Delivery> { first, second, third });

            Assert.Equal(new[] { first }, columns[0].Select(r => r.Delivery).ToArray());
            Assert.Equal(new[] { second, third }, columns[1].Select(r => r.Delivery).ToArray());
        }

        [Fact]
        public void Destroyed_factories_say_whether_they_can_be_repaired()
        {
            var label = new SiteLabel();
            Assert.Null(CardContent.DestroyedNote(label));
            label.Destroyed.Add(new DestroyedFactory { Product = "APC", Count = 2, Repairable = true });
            label.Destroyed.Add(new DestroyedFactory { Product = "IFV", Count = 1, Repairable = true });
            label.Destroyed.Add(new DestroyedFactory { Product = "MBT", Count = 1 });
            Assert.Equal("APC ×2, IFV factory destroyed, repairable; MBT factory destroyed, lost",
                CardContent.DestroyedNote(label));
        }

        [Fact]
        public void A_row_is_as_wide_as_its_items_and_the_gaps_between_them()
        {
            Assert.Equal(162f, CardLayout.Row(new[] { 100f, 50f }, 12f, 372f));
        }

        [Fact]
        public void A_row_that_wraps_is_as_wide_as_its_widest_line()
        {
            Assert.Equal(200f, CardLayout.Row(new[] { 200f, 200f }, 12f, 372f));
            Assert.Equal(262f, CardLayout.Row(new[] { 100f, 100f, 200f, 50f }, 12f, 372f));
            Assert.Equal(372f, CardLayout.Row(new[] { 180f, 180f, 10f }, 12f, 372f));
        }

        [Fact]
        public void An_item_longer_than_that_still_fits()
        {
            Assert.Equal(400f, CardLayout.Row(new[] { 400f, 20f }, 12f, 372f));
        }

        [Fact]
        public void A_row_with_nothing_takes_no_width()
        {
            Assert.Equal(0f, CardLayout.Row(new float[0], 12f, 372f));
        }

        [Theory]
        [InlineData(0, "0:00")]
        [InlineData(94, "1:34")]
        [InlineData(1425, "23:45")]
        [InlineData(-3, "0:00")]
        public void Time_is_minutes_and_seconds(int seconds, string expected)
        {
            Assert.Equal(expected, CardContent.Time(seconds));
        }
    }
}
