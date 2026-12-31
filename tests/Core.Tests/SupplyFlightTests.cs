using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class SupplyFlightTests
    {
        private readonly SupplyFlights flights = new SupplyFlights();

        private static SupplyFlight Flight(string id, bool delivered = false, bool disabled = false)
        {
            return new SupplyFlight { Id = id, Name = "Tarantula", Delivered = delivered, Disabled = disabled };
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
