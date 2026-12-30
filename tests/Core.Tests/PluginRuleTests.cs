using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class PluginRuleTests
    {
        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, true)]
        public void Reveal_needs_both_the_config_and_hosting(bool config, bool host, bool expected)
        {
            Assert.Equal(expected, OverlayRules.EffectiveReveal(config, host));
        }

        [Theory]
        [InlineData(true, LabelMode.Full, true, false, true)]
        [InlineData(true, LabelMode.Compact, true, false, true)]
        // The player turned it off, or turned the labels off.
        [InlineData(false, LabelMode.Full, true, false, false)]
        [InlineData(true, LabelMode.Off, true, false, false)]
        // No labels without a faction, and none for a disabled base: the popup is all there is.
        [InlineData(true, LabelMode.Full, false, false, false)]
        [InlineData(true, LabelMode.Full, true, true, false)]
        public void Game_base_popup_is_hidden_only_where_a_label_replaces_it(
            bool option, LabelMode mode, bool hasFaction, bool disabled, bool expected)
        {
            Assert.Equal(expected, OverlayRules.HideGamePopup(option, mode, hasFaction, disabled));
        }

        [Theory]
        // The map option wins.
        [InlineData(false, true, true, false)]
        // The game's own icons tell what it decided, even if it would decide otherwise now.
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, true)]
        // No icon of its own to look at: the game's rule.
        [InlineData(true, null, false, false)]
        [InlineData(true, null, true, true)]
        public void Airbase_icons_follow_the_games(bool option, bool? gameIcon, bool gameWouldShow, bool expected)
        {
            Assert.Equal(expected, OverlayRules.AirbaseIconsShown(option, gameIcon, () => gameWouldShow));
        }

        [Fact]
        public void An_error_is_logged_once_and_then_at_most_once_a_minute()
        {
            var throttle = new ErrorThrottle();
            Assert.True(throttle.ShouldLog("boom", 10));
            Assert.False(throttle.ShouldLog("boom", 69));
            Assert.True(throttle.ShouldLog("other", 69));
            Assert.True(throttle.ShouldLog("boom", 70));
            Assert.False(throttle.ShouldLog("boom", 71));
        }

        private static BaseSnapshot Carrier(Side side, MapPoint? lastKnown)
        {
            var b = Base(side: side, x: 100, z: 200);
            b.Carrier = true;
            b.LastKnownPosition = lastKnown;
            return b;
        }

        [Theory]
        [InlineData(Side.Enemy)]
        [InlineData(Side.Neutral)]
        public void Untracked_foreign_carrier_is_absent(Side side)
        {
            Assert.Empty(Build(World(Carrier(side, null))));
        }

        [Fact]
        public void Tracked_enemy_carrier_is_labelled_where_it_was_last_known()
        {
            var label = Build(World(Carrier(Side.Enemy, new MapPoint(5, 6)))).Single();
            Assert.Equal(5, label.Position.X);
            Assert.Equal(6, label.Position.Z);
        }

        [Fact]
        public void Reveal_shows_an_enemy_carrier_at_its_live_position()
        {
            var label = Build(World(Carrier(Side.Enemy, null)), reveal: true).Single();
            Assert.Equal(100, label.Position.X);
            Assert.Equal(200, label.Position.Z);
        }

        [Fact]
        public void Friendly_carrier_needs_no_tracking()
        {
            var label = Build(World(Carrier(Side.Friendly, null))).Single();
            Assert.Equal(100, label.Position.X);
        }
    }
}
