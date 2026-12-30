using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>What can be computed with. A reading from the game may hold anything.</summary>
    internal static class Sane
    {
        /// <summary>Metres; far beyond any map, and small enough for grid indices.</summary>
        private const float Farthest = 1e7f;

        public static bool Number(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static bool Point(MapPoint point)
        {
            // False for NaN too.
            return Math.Abs(point.X) < Farthest && Math.Abs(point.Z) < Farthest;
        }

        public static bool Strength(Strength strength)
        {
            return Number(strength.AntiArmour) && Number(strength.AntiAir) && Number(strength.Capture);
        }

        public static bool Contact(Contact contact)
        {
            return contact.Id != null && Point(contact.Position) && Strength(contact.Strength)
                && Number(contact.LastSeen);
        }

        public static bool Unit(OwnUnit unit)
        {
            return unit.Id != null && Point(unit.Position) && Strength(unit.Strength) && Number(unit.TopSpeed);
        }
    }

    /// <summary>
    /// The input put in a fixed order, so the same knowledge always gives the same plan. Disproved
    /// contacts are not in it, nor is anything that cannot be computed with or is listed twice.
    /// </summary>
    internal class Situation
    {
        public readonly PlannerInput Input;
        public readonly PlannerOptions Options;
        public readonly List<Contact> Contacts;
        public readonly List<MissionSite> Sites;
        public readonly List<OwnUnit> Units;
        /// <summary>One for each kind and target, the most valuable.</summary>
        public readonly List<Goal> Goals;
        public readonly List<Goal> EnemyGoals;
        public readonly List<SupportNeed> Needs;
        /// <summary>Set once a tick by Proposer.GroupAirDefences.</summary>
        public List<AirDefenceGroup> AirDefences = new List<AirDefenceGroup>();
        /// <summary>The vehicles the commander may send.</summary>
        public readonly List<OwnUnit> Commandable;
        /// <summary>Anti-armour of the average fighting vehicle: the unit that sizes are counted in.</summary>
        public readonly float UnitStrength;

        public Situation(PlannerInput input, PlannerOptions options)
        {
            Input = input;
            Options = options;
            Contacts = input.Memory.Contacts.Where(c => !c.Disproved && Sane.Contact(c))
                .OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
            Sites = input.Sites.Where(s => s.Id != null && Sane.Point(s.Position))
                .GroupBy(s => s.Id).Select(same => same.First())
                .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            Units = input.Units.Where(Sane.Unit).GroupBy(u => u.Id).Select(same => same.First())
                .OrderBy(u => u.Id, StringComparer.Ordinal).ToList();
            Goals = Distinct(input.Goals);
            EnemyGoals = Distinct(input.EnemyGoals);
            Needs = input.Needs
                .Where(n => n.TargetId != null && Sane.Point(n.Position) && Sane.Number(n.Urgency))
                .GroupBy(n => new { n.Kind, n.TargetId })
                .Select(same => same.OrderByDescending(n => n.Urgency).First())
                .ToList();
            Commandable = Units
                .Where(u => u.Class == UnitClass.Vehicle && u.TopSpeed > 0f && !input.Busy.Contains(u.Id)
                    && (u.Strength.Fights || u.Strength.Capture > 0f))
                .ToList();
            var fighting = Commandable.Where(u => u.Strength.AntiArmour > 0f).ToList();
            UnitStrength = fighting.Count == 0 ? 1f : fighting.Average(u => u.Strength.AntiArmour);
        }

        private static List<Goal> Distinct(IEnumerable<Goal> goals)
        {
            return goals.Where(g => g.TargetId != null && Sane.Number(g.Value) && g.Value >= 0f)
                .GroupBy(g => new { g.Kind, g.TargetId })
                .Select(same => same.OrderByDescending(g => g.Value).First())
                .ToList();
        }

        public float Radius(MissionSite site)
        {
            return Sane.Number(site.Radius) ? Math.Max(Input.Intel.SiteRadius, site.Radius) : Input.Intel.SiteRadius;
        }

        public IEnumerable<Contact> Near(MapPoint at, float radius)
        {
            return Contacts.Where(c => Distance(c.Position, at) <= radius);
        }

        /// <summary>Known anti-armour there, however old: a unit not destroyed is still somewhere.</summary>
        public float Defenders(MapPoint at, float radius)
        {
            return Near(at, radius).Where(c => c.Class != UnitClass.Artillery).Sum(c => c.Strength.AntiArmour);
        }

        /// <summary>Of the freshest of these, 0 to 1; 0 if there are none.</summary>
        public float Freshness(IEnumerable<Contact> contacts)
        {
            var best = 0f;
            foreach (var contact in contacts)
                best = Math.Max(best, SideMemory.Confidence(contact, Input.Now, Input.Intel));
            return best;
        }

        public static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }
    }
}
