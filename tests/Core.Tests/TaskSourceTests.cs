using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class TaskSourceTests
    {
        /// <summary>A million kg: a blast power of 100, so damage out to about 3.7 km.</summary>
        private const float Yield = 1000000f;

        private static MapPoint At(float x) { return new MapPoint(x, 0f); }

        [Fact]
        public void A_death_inside_a_passing_nuclear_blast_is_the_weapons()
        {
            var blasts = new NuclearBlasts();
            Assert.False(blasts.Any);
            blasts.Add(At(0f), Yield, 100f);
            Assert.True(blasts.Any);
            blasts.Killed("near", At(3000f), 109f);
            blasts.Killed("far", At(5000f), 109f);
            Assert.True(blasts.Nuked("near"));
            Assert.False(blasts.Nuked("far"));
        }

        [Fact]
        public void A_death_long_after_the_blast_has_passed_is_not()
        {
            var blasts = new NuclearBlasts();
            blasts.Add(At(0f), Yield, 100f);
            blasts.Killed("fire", At(340f), 130f);
            blasts.Killed("later", At(340f), 140f);
            Assert.True(blasts.Nuked("fire"));
            Assert.False(blasts.Nuked("later"));
        }

        [Fact]
        public void What_was_rebuilt_and_destroyed_without_one_is_not_nuked()
        {
            var blasts = new NuclearBlasts();
            blasts.Add(At(0f), Yield, 100f);
            blasts.Killed("a", At(0f), 100f);
            blasts.Killed("a", At(0f), 2000f);
            Assert.False(blasts.Nuked("a"));
        }

        [Fact]
        public void Clearing_forgets_blasts_and_the_dead()
        {
            var blasts = new NuclearBlasts();
            blasts.Add(At(0f), Yield, 100f);
            blasts.Killed("a", At(0f), 100f);
            blasts.Clear();
            Assert.False(blasts.Any);
            Assert.False(blasts.Nuked("a"));
        }

        [Fact]
        public void Jamming_counts_the_time_between_its_ticks()
        {
            var clock = new JamClock();
            Assert.Equal(0.2f, clock.Seconds("p", "radar", 10f), 3);
            Assert.Equal(0.25f, clock.Seconds("p", "radar", 10.25f), 3);
            // A second pod on it in the same instant adds nothing.
            Assert.Equal(0f, clock.Seconds("p", "radar", 10.25f), 3);
            // Another radar, another player: each their own.
            Assert.Equal(0.2f, clock.Seconds("p", "other", 10.3f), 3);
            Assert.Equal(0.2f, clock.Seconds("q", "radar", 10.3f), 3);
        }

        [Fact]
        public void A_pause_in_jamming_is_not_counted()
        {
            var clock = new JamClock();
            clock.Seconds("p", "radar", 10f);
            Assert.Equal(0.2f, clock.Seconds("p", "radar", 60f), 3);
            clock.Clear();
            Assert.Equal(0.2f, clock.Seconds("p", "radar", 60.1f), 3);
        }
    }
}
