using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public enum Stance { Hold, Attack, Rebuild }

    /// <summary>Starting values to tune. A stance is left later than it is entered, so it does not flicker.</summary>
    public class StanceOptions
    {
        /// <summary>
        /// The least the enemy is assumed to have, as a share of our own: little spotted is not little there.
        /// </summary>
        public float AssumedEnemyShare = 0.6f;
        public float AttackAt = 1.3f;
        public float AttackUntil = 1f;
        public float RebuildAt = 0.5f;
        public float RebuildUntil = 0.75f;

        public StanceOptions Copy()
        {
            return (StanceOptions)MemberwiseClone();
        }
    }

    public static class StanceRules
    {
        /// <summary>
        /// Own front-line vehicles against the known enemy ones, leaning on the share of bases held. Old
        /// and disproved contacts count in full: a unit not destroyed is still somewhere.
        /// </summary>
        public static float Balance(
            IEnumerable<OwnUnit> own, IEnumerable<Contact> enemy, float held, StanceOptions options)
        {
            var ours = own.Where(u => u.Class == UnitClass.Vehicle).Sum(u => u.Strength.AntiArmour);
            var theirs = enemy.Where(c => c.Class == UnitClass.Vehicle).Sum(c => c.Strength.AntiArmour);
            if (ours <= 0f)
                return 0f;
            return ours / Math.Max(theirs, options.AssumedEnemyShare * ours) * (0.8f + 0.4f * held);
        }

        /// <summary>
        /// The faction's share of the capturable airbases that any side holds, even if nobody holds one.
        /// </summary>
        public static float Held(IEnumerable<MissionSite> sites, string faction)
        {
            var held = sites.Where(s => s.Kind == SiteKind.Airbase && s.Capturable && !string.IsNullOrEmpty(s.Owner))
                .ToList();
            return held.Count == 0 ? 0.5f : (float)held.Count(s => s.Owner == faction) / held.Count;
        }

        public static Stance Next(Stance current, float balance, StanceOptions options)
        {
            if (current == Stance.Attack && balance >= options.AttackUntil)
                return Stance.Attack;
            if (current == Stance.Rebuild && balance <= options.RebuildUntil)
                return Stance.Rebuild;
            if (balance >= options.AttackAt)
                return Stance.Attack;
            return balance <= options.RebuildAt ? Stance.Rebuild : Stance.Hold;
        }
    }
}
