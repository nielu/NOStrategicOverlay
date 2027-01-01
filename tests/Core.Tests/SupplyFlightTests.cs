using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class SupplyFlightTests
    {
        private readonly SupplyFlights flights = new SupplyFlights();

        private static SupplyFlight Flight(string id, bool delivered = false, bool disabled = false, int cargo = 0)
        {
            return new SupplyFlight
            {
                Id = id, Name = "Tarantula", Delivered = delivered, Disabled = disabled, Cargo = cargo
            };
        }

        private string[] Ended(params SupplyFlight[] seen)
        {
            return flights.Observe(seen).Select(e => e.Name + " " + e.Id + " " + e.Delivered).ToArray();
        }

        [Fact]
        public void A_delivery_is_told_once()
        {
            Assert.Empty(Ended(Flight("a")));
            Assert.Equal(new[] { "Tarantula a True" }, Ended(Flight("a", true)));
            Assert.Empty(Ended(Flight("a", true)));
            Assert.Empty(Ended());
        }

        // A plane drops its load without the game recording a delivery.
        [Fact]
        public void One_that_has_emptied_its_hold_has_delivered()
        {
            Assert.Empty(Ended(Flight("a")));
            Assert.Empty(Ended(Flight("a", cargo: 2)));
            Assert.Empty(Ended(Flight("a", cargo: 1)));
            Assert.Equal(new[] { "Tarantula a True" }, Ended(Flight("a", cargo: 0)));
            Assert.Empty(Ended());
        }

        [Fact]
        public void An_empty_hold_means_nothing_if_never_seen_loaded_or_shot_down()
        {
            Ended(Flight("a"), Flight("b", cargo: 2));
            Assert.Equal(new[] { "Tarantula b False" }, Ended(Flight("a"), Flight("b", disabled: true)));
        }

        [Fact]
        public void One_that_is_gone_without_delivering_is_told_once()
        {
            Ended(Flight("a"), Flight("b"));
            Assert.Equal(new[] { "Tarantula a False" }, Ended(Flight("b")));
            Assert.Empty(Ended(Flight("b")));
        }

        [Fact]
        public void A_disabled_one_is_gone_unless_it_had_delivered()
        {
            Ended(Flight("a"), Flight("b"));
            Assert.Equal(
                new[] { "Tarantula a False", "Tarantula b True" },
                Ended(Flight("a", disabled: true), Flight("b", true, true)));
            Assert.Empty(Ended(Flight("a", disabled: true)));
            Assert.Empty(Ended());
        }
    }
}
