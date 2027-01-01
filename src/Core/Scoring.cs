using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>Sets a candidate's required strength and score against the vehicles that are free for it.</summary>
    internal static class Scoring
    {
        private const float PathStep = 1000f;
        /// <summary>Enemies this close to the target are its defenders, not something on the way.</summary>
        private const float PathEnd = 9000f;
        private const string Unreachable = "no free vehicle can reach it";

        /// <summary>
        /// Scored with the nearest vehicles, wherever they are now assigned: a score that leaned towards an
        /// operation's own would rate it lower just for running, and two would take turns.
        /// </summary>
        /// <param name="margin">Anti-armour needed over the defenders.</param>
        public static void Attack(Situation situation, Candidate candidate, List<OwnUnit> pool, float margin)
        {
            var options = situation.Options;
            candidate.Minimum = candidate.Defenders * margin;
            if (candidate.Defenders <= 0f && !candidate.NeedsCapture)
                candidate.Minimum = 0.001f * situation.UnitStrength;
            candidate.Desired = Math.Max(
                candidate.Defenders * options.DesiredMargin, options.AttackUnits * situation.UnitStrength);
            candidate.Desired = Math.Max(candidate.Desired, candidate.Minimum);
            if (candidate.Block != null)
                return;

            var force = new Force();
            var free = new List<OwnUnit>(pool);
            if (!Allocation.Fill(
                force, free, candidate.Position, candidate.Minimum * candidate.Share, candidate.NeedsCapture,
                situation.Input.Distances, unit => 1f))
            {
                candidate.Block = Short(situation, candidate, pool);
                // More vehicles would not help against water or mountains.
                candidate.TooFew = situation.Commandable.Count == 0 || candidate.Block != Unreachable;
                return;
            }
            var available = pool.Sum(u => u.Strength.AntiArmour);
            var fight = Math.Min(candidate.Desired, available);
            var total = situation.Commandable.Sum(u => u.Strength.AntiArmour);
            candidate.Eta = force.Eta;
            candidate.Score = new Score
            {
                Value = candidate.Value,
                Odds = candidate.Defenders <= 0f ? 1f : fight / (fight + candidate.Defenders),
                Information = candidate.Information,
                Travel = TravelFactor(situation, force.Eta),
                Exposure = Exposure(situation, force, candidate.Position),
                AirDefence = candidate.AirDefence,
                Cost = 0.5f + (total > 0f ? Math.Min(candidate.Desired, total) / total : 0f)
            };
        }

        /// <summary>Sized to the threat; blocked if not even AbortShare of it can be matched.</summary>
        public static void Defence(
            Situation situation, Candidate candidate, List<OwnUnit> pool, Func<OwnUnit, float> weight)
        {
            var options = situation.Options;
            candidate.Minimum = Math.Max(candidate.Defenders, 0.001f * situation.UnitStrength);
            candidate.Desired = candidate.Minimum * options.DefendDesired;

            var force = new Force();
            Allocation.Fill(
                force, new List<OwnUnit>(pool), candidate.Position, candidate.Minimum, false,
                situation.Input.Distances, weight);
            if (force.Units.Count == 0 || force.Strength.AntiArmour < candidate.Minimum * options.AbortShare)
            {
                candidate.Block = "cannot hold: " + Short(situation, candidate, pool);
                return;
            }
            var total = situation.Commandable.Sum(u => u.Strength.AntiArmour);
            var fight = Math.Min(candidate.Desired, pool.Sum(u => u.Strength.AntiArmour));
            candidate.Score = new Score
            {
                Value = candidate.Value,
                Odds = candidate.Defenders <= 0f ? 1f : fight / (fight + candidate.Defenders),
                Information = candidate.Information, Travel = TravelFactor(situation, force.Eta), Exposure = 1f,
                AirDefence = 1f, Cost = 0.5f + (total > 0f ? Math.Min(candidate.Desired, total) / total : 0f)
            };
        }

        public static void Recon(
            Situation situation, Candidate candidate, List<OwnUnit> pool, Func<OwnUnit, float> weight)
        {
            var force = new Force();
            if (!Allocation.Scout(
                force, new List<OwnUnit>(pool), candidate.Position, situation.Input.Distances, weight))
            {
                candidate.Block = "no free vehicle can reach it";
                return;
            }
            candidate.Eta = force.Eta;
            candidate.Score = new Score
            {
                Value = candidate.Value, Odds = 1f, Information = 1f, Travel = TravelFactor(situation, force.Eta),
                Exposure = Exposure(situation, force, candidate.Position), AirDefence = 1f, Cost = 0.5f
            };
        }

        private static string Short(Situation situation, Candidate candidate, List<OwnUnit> pool)
        {
            var reachable = pool.Where(u => !float.IsPositiveInfinity(Travel.Seconds(
                situation.Input.Distances.Route(u.Position, candidate.Position), u.TopSpeed))).ToList();
            if (reachable.Count == 0)
                return Unreachable;
            if (candidate.NeedsCapture && reachable.All(u => u.Strength.Capture <= 0f))
                return "no free vehicle that can capture";
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture, "not enough strength: {0:0.0} of {1:0.0}",
                reachable.Sum(u => u.Strength.AntiArmour), candidate.Minimum * candidate.Share);
        }

        private static float TravelFactor(Situation situation, float seconds)
        {
            return 1f / (1f + seconds / situation.Options.TravelScale);
        }

        /// <summary>The share of the straight way there that a known enemy can hit.</summary>
        private static float Exposure(Situation situation, Force force, MapPoint target)
        {
            var from = Centre(force.Units);
            var length = Situation.Distance(from, target);
            int samples = 0, hit = 0;
            for (var at = PathStep; at < length - PathEnd; at += PathStep)
            {
                samples++;
                var share = at / length;
                if (situation.Input.Geography.InEnemyRange(new MapPoint(
                    from.X + (target.X - from.X) * share, from.Z + (target.Z - from.Z) * share)))
                    hit++;
            }
            return samples == 0 ? 1f : 1f - situation.Options.ExposurePenalty * hit / samples;
        }

        public static MapPoint Centre(IList<OwnUnit> units)
        {
            return units.Count == 0 ? new MapPoint()
                : new MapPoint(units.Average(u => u.Position.X), units.Average(u => u.Position.Z));
        }
    }
}
