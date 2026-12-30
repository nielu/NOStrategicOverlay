using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    internal class Force
    {
        public readonly List<OwnUnit> Units = new List<OwnUnit>();
        public Strength Strength;
        /// <summary>Seconds until the last of them is there.</summary>
        public float Eta;

        public void Add(OwnUnit unit, float seconds)
        {
            Units.Add(unit);
            Strength += unit.Strength;
            Eta = Math.Max(Eta, seconds);
        }
    }

    /// <summary>
    /// The vehicles that can get somewhere, taken nearest first. A heap: only as many are put in order as
    /// are taken, which is a few of hundreds.
    /// </summary>
    internal class Near
    {
        internal struct Entry
        {
            public OwnUnit Unit;
            public float Seconds;
            public float Weighted;
        }

        private readonly Entry[] heap;
        private int count;

        public Near(List<OwnUnit> pool, MapPoint target, IDistanceProvider distances, Func<OwnUnit, float> weight)
        {
            heap = new Entry[pool.Count];
            foreach (var unit in pool)
            {
                var seconds = Travel.Seconds(distances.Route(unit.Position, target), unit.TopSpeed);
                if (!float.IsPositiveInfinity(seconds))
                    heap[count++] = new Entry { Unit = unit, Seconds = seconds, Weighted = seconds * weight(unit) };
            }
            for (var i = count / 2 - 1; i >= 0; i--)
                Sink(i);
        }

        public bool Take(out Entry nearest)
        {
            nearest = default(Entry);
            if (count == 0)
                return false;
            nearest = heap[0];
            heap[0] = heap[--count];
            Sink(0);
            return true;
        }

        public bool TakeNearestCapturer(out Entry nearest)
        {
            var found = -1;
            for (var i = 0; i < count; i++)
            {
                if (heap[i].Unit.Strength.Capture > 0f && (found < 0 || Before(heap[i], heap[found])))
                    found = i;
            }
            nearest = default(Entry);
            if (found < 0)
                return false;
            nearest = heap[found];
            heap[found] = heap[--count];
            // The one moved there may belong above or below.
            for (var i = count / 2 - 1; i >= 0; i--)
                Sink(i);
            return true;
        }

        private static bool Before(Entry a, Entry b)
        {
            return a.Weighted != b.Weighted
                ? a.Weighted < b.Weighted : string.CompareOrdinal(a.Unit.Id, b.Unit.Id) < 0;
        }

        private void Sink(int at)
        {
            while (true)
            {
                var least = at;
                var child = at * 2 + 1;
                if (child < count && Before(heap[child], heap[least]))
                    least = child;
                if (child + 1 < count && Before(heap[child + 1], heap[least]))
                    least = child + 1;
                if (least == at)
                    return;
                var moved = heap[at];
                heap[at] = heap[least];
                heap[least] = moved;
                at = least;
            }
        }
    }

    /// <summary>Picks the nearest vehicles, with travel time weighted by where each one is now.</summary>
    internal static class Allocation
    {
        private const float Slack = 0.001f;

        /// <summary>Adds the nearest anti-air vehicle still free, if the force has none.</summary>
        public static void Escort(
            Force force, List<OwnUnit> pool, MapPoint target, IDistanceProvider distances, Func<OwnUnit, float> weight)
        {
            if (force.Units.Count == 0 || force.Strength.AntiAir > 0f)
                return;
            var guards = pool.Where(u => u.Strength.AntiAir > 0f).ToList();
            var guard = new Force();
            if (!Fill(guard, guards, target, 0f, false, distances, weight))
                return;
            force.Add(guard.Units[0], guard.Eta);
            pool.Remove(guard.Units[0]);
        }

        /// <summary>One vehicle to go and look, an anti-air one only if there is no other.</summary>
        public static bool Scout(
            Force force, List<OwnUnit> pool, MapPoint target, IDistanceProvider distances, Func<OwnUnit, float> weight)
        {
            var others = pool.Where(u => u.Strength.AntiAir <= 0f).ToList();
            if (!Fill(force, others, target, 0f, false, distances, weight))
                return Fill(force, pool, target, 0f, false, distances, weight);
            pool.Remove(force.Units[0]);
            return true;
        }

        /// <summary>
        /// Adds vehicles from the pool to the force until it has this much anti-armour, a capturer if one is
        /// needed, and at least one vehicle. Takes them out of the pool. False if the pool runs short.
        /// </summary>
        public static bool Fill(
            Force force, List<OwnUnit> pool, MapPoint target, float antiArmour, bool capture,
            IDistanceProvider distances, Func<OwnUnit, float> weight)
        {
            var near = new Near(pool, target, distances, weight);

            if (capture && force.Strength.Capture <= 0f)
            {
                Near.Entry capturer;
                if (!near.TakeNearestCapturer(out capturer))
                    return false;
                force.Add(capturer.Unit, capturer.Seconds);
                pool.Remove(capturer.Unit);
            }
            Near.Entry next;
            while ((force.Units.Count == 0 || force.Strength.AntiArmour < antiArmour - Slack) && near.Take(out next))
            {
                // One that cannot shoot adds nothing to an attack that needs guns.
                if (antiArmour > 0f && next.Unit.Strength.AntiArmour <= 0f)
                    continue;
                force.Add(next.Unit, next.Seconds);
                pool.Remove(next.Unit);
            }
            return force.Units.Count > 0 && force.Strength.AntiArmour >= antiArmour - Slack;
        }
    }
}
