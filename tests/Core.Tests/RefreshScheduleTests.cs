using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class RefreshScheduleTests
    {
        private readonly RefreshSchedule schedule = new RefreshSchedule();

        private bool Due(float now, bool mapOpen, LabelMode mode = LabelMode.Full, float refresh = 2)
        {
            return schedule.IsDue(now, mapOpen, mode, refresh);
        }

        [Fact]
        public void Reads_every_refresh_interval_while_the_map_is_open()
        {
            Assert.True(Due(0, true));
            Assert.False(Due(1.9f, true));
            Assert.True(Due(2, true));
        }

        [Fact]
        public void Reads_every_ten_seconds_while_the_map_is_closed()
        {
            Assert.True(Due(0, false));
            Assert.False(Due(9.9f, false));
            Assert.True(Due(10, false));
        }

        [Fact]
        public void Reads_every_ten_seconds_while_labels_are_off()
        {
            Assert.True(Due(0, true, LabelMode.Off));
            Assert.False(Due(9.9f, true, LabelMode.Off));
            Assert.True(Due(10, true, LabelMode.Off));
        }

        [Fact]
        public void Reads_at_once_when_the_map_opens()
        {
            Due(0, false);
            Assert.True(Due(0.1f, true));
        }

        [Fact]
        public void Reads_at_once_when_the_mode_changes()
        {
            Due(0, true);
            Assert.True(Due(0.1f, true, LabelMode.Compact));
        }

        [Fact]
        public void A_tiny_refresh_setting_does_not_read_every_frame()
        {
            Due(0, true, refresh: 0);
            Assert.False(Due(0.1f, true, refresh: 0));
            Assert.True(Due(0.5f, true, refresh: 0));
        }

        [Theory]
        [InlineData(LabelMode.Full, LabelMode.Compact)]
        [InlineData(LabelMode.Compact, LabelMode.Off)]
        [InlineData(LabelMode.Off, LabelMode.Full)]
        public void Toggle_cycles_the_modes(LabelMode from, LabelMode to)
        {
            Assert.Equal(to, OverlayRules.NextMode(from));
        }
    }
}
