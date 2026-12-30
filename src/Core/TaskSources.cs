using System;
using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The nuclear weapons that have just gone off, and what died to them: the game does not say what
    /// killed a unit.
    /// </summary>
    public class NuclearBlasts
    {
        /// <summary>
        /// Times the cube root of the yield in kg: how far the game's shockwave still does damage (metres).
        /// </summary>
        private const float Reach = 36.8f;
        /// <summary>The game's shockwave (metres a second).</summary>
        private const float Speed = 340f;
        /// <summary>What catches fire or collapses dies after the wave has passed.</summary>
        private const float Aftermath = 30f;

        private struct Blast
        {
            public MapPoint Position;
            public float Radius;
            public float Time;
        }

        private readonly List<Blast> blasts = new List<Blast>();
        private readonly HashSet<string> dead = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Whether there has been one at all.</summary>
        public bool Any { get { return blasts.Count > 0; } }

        public void Add(MapPoint at, float yieldKg, float now)
        {
            var radius = Reach * (float)Math.Pow(Math.Max(0f, yieldKg), 1.0 / 3.0);
            blasts.Add(new Blast { Position = at, Radius = radius, Time = now });
        }

        /// <summary>A unit has just been destroyed here.</summary>
        public void Killed(string unitId, MapPoint at, float now)
        {
            foreach (var blast in blasts)
            {
                var distance = Situation.Distance(blast.Position, at);
                if (distance <= blast.Radius && now >= blast.Time
                    && now <= blast.Time + distance / Speed + Aftermath)
                {
                    dead.Add(unitId);
                    return;
                }
            }
            // Rebuilt since a nuclear weapon took it, and now destroyed by something else.
            dead.Remove(unitId);
        }

        public bool Nuked(string unitId)
        {
            return dead.Contains(unitId);
        }

        public void Clear()
        {
            blasts.Clear();
            dead.Clear();
        }
    }

    /// <summary>
    /// How long a player's jammers have been on a radar, from the game's ticks of them. Two pods on one radar
    /// count once.
    /// </summary>
    public class JamClock
    {
        /// <summary>The game's jamming tick, which the first one counts as.</summary>
        private const float Tick = 0.2f;
        /// <summary>A longer gap than this is a pause.</summary>
        private const float Gap = 0.5f;

        private readonly Dictionary<string, float> last = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>The seconds this tick adds.</summary>
        public float Seconds(string player, string unitId, float now)
        {
            var key = player + "\n" + unitId;
            float before;
            var seconds = last.TryGetValue(key, out before) && now - before <= Gap ? now - before : Tick;
            last[key] = now;
            return seconds;
        }

        public void Clear()
        {
            last.Clear();
        }
    }
}
