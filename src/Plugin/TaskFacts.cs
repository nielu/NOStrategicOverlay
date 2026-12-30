using System.Collections.Generic;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The units tasks are about, as they really are, on the host. Only for judging what is done: nothing read
    /// here reaches a side's picture or plan.
    /// </summary>
    internal class UnitIndex
    {
        /// <summary>Kept after a unit has gone, so that it can be told from one never found.</summary>
        private readonly Dictionary<string, Unit> units = new Dictionary<string, Unit>();

        /// <summary>Call before judging.</summary>
        public void Refresh()
        {
            foreach (var persistent in UnitRegistry.persistentUnitLookup.Values)
            {
                var unit = persistent.unit;
                if (unit != null)
                    units[IntelReader.IdOf(unit)] = unit;
            }
        }

        public bool TryGet(string id, out Unit unit)
        {
            return units.TryGetValue(id, out unit);
        }

        public void Clear()
        {
            units.Clear();
        }
    }

    internal class TaskFacts : IGameFacts
    {
        private readonly UnitIndex units;
        private readonly SideMemory memory;
        private readonly IntelOptions intel;
        private readonly NuclearBlasts blasts;
        private readonly HashSet<Unit> waiting = new HashSet<Unit>();

        public TaskFacts(
            FactionHQ hq, string side, SideMemory memory, IntelOptions intel, UnitIndex units,
            NuclearBlasts blasts, float now)
        {
            this.blasts = blasts;
            this.intel = intel;
            this.units = units;
            this.memory = memory;
            Side = side;
            Now = now;
            var rearm = hq.RearmMissionController;
            if (rearm == null)
                return;
            foreach (var unit in rearm.UnitsNeedingRearm)
            {
                if (unit != null)
                    waiting.Add(unit);
            }
        }

        public string Side { get; private set; }
        public float Now { get; private set; }

        public MemberFact Member(string id)
        {
            var fact = new MemberFact();
            Unit unit;
            if (!units.TryGet(id, out unit))
                return fact;
            fact.Nuked = blasts.Nuked(id);
            // The game object of a destroyed unit is removed in time.
            if (unit == null)
            {
                fact.State = MemberState.Destroyed;
                return fact;
            }
            // Handed back or put into storage is not destroyed, and not there to be judged.
            if (unit.disabled && unit.unitState == Unit.UnitState.Returned)
                return fact;
            fact.State = unit.disabled ? MemberState.Destroyed : MemberState.Alive;
            var position = unit.GlobalPosition();
            fact.Position = new MapPoint(position.x, position.z);
            fact.Waiting = waiting.Contains(unit);
            fact.Seen = memory.Sees(id, Now, intel);
            var building = unit as Building;
            fact.Repairable = unit.disabled && building != null && building.IsRepairable();
            return fact;
        }

        public string Owner(string siteId)
        {
            Airbase airbase;
            if (FactionRegistry.airbaseLookup.TryGetValue(siteId, out airbase) && airbase != null)
                return airbase.disabled ? "" : NameOf(airbase.CurrentHQ);
            Unit unit;
            return units.TryGet(siteId, out unit) && unit is Building && unit != null ? NameOf(unit.NetworkHQ) : null;
        }

        public float? LookedAt(string siteId)
        {
            return memory.LookedAt(siteId);
        }

        private static string NameOf(FactionHQ hq)
        {
            return hq != null && hq.faction != null ? hq.faction.factionName : "";
        }
    }
}
