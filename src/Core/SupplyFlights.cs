using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>A commander's supply or repair aircraft as it is now.</summary>
    public class SupplyFlight
    {
        public string Id;
        /// <summary>Of its type.</summary>
        public string Name;
        /// <summary>The game recorded its delivery, which it does for helicopters only.</summary>
        public bool Delivered;
        public bool Disabled;
        /// <summary>Loads still aboard.</summary>
        public int Cargo;
    }

    public class SupplyFlightEnd
    {
        public string Id;
        public string Name;
        public bool Delivered;
    }

    /// <summary>How each supply or repair flight ends, told once. One per side and mission.</summary>
    public class SupplyFlights
    {
        /// <summary>Type name by id, of those not yet told of.</summary>
        private readonly SortedDictionary<string, string> open =
            new SortedDictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> told = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Those seen with a load aboard: an empty hold then means it was dropped.</summary>
        private readonly HashSet<string> loaded = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The flights that have now ended.</summary>
        /// <param name="seen">All those there now: one seen before and not among them is gone.</param>
        public List<SupplyFlightEnd> Observe(IEnumerable<SupplyFlight> seen)
        {
            var ended = new List<SupplyFlightEnd>();
            var there = new HashSet<string>(StringComparer.Ordinal);
            foreach (var flight in seen)
            {
                there.Add(flight.Id);
                if (told.Contains(flight.Id))
                    continue;
                if (flight.Cargo > 0)
                    loaded.Add(flight.Id);
                var delivered = flight.Delivered
                    || (!flight.Disabled && flight.Cargo <= 0 && loaded.Contains(flight.Id));
                if (delivered || flight.Disabled)
                    ended.Add(End(flight.Id, flight.Name, delivered));
                else
                    open[flight.Id] = flight.Name;
            }
            foreach (var gone in open.Where(o => !there.Contains(o.Key)).ToList())
                ended.Add(End(gone.Key, gone.Value, false));
            return ended;
        }

        private SupplyFlightEnd End(string id, string name, bool delivered)
        {
            open.Remove(id);
            told.Add(id);
            return new SupplyFlightEnd { Id = id, Name = name, Delivered = delivered };
        }
    }
}
