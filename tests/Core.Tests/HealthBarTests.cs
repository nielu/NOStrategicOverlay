using System.Collections.Generic;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class HealthBarTests
    {
        private static readonly ScreenRect Bar = new ScreenRect(0, 0, 46, 5);

        private static SiteHealth Health(int total, int standing)
        {
            return new SiteHealth { Total = total, Standing = standing };
        }

        private static List<Obstacle> At(string owner, ScreenRect rect)
        {
            return new List<Obstacle> { new Obstacle { OwnerId = owner, Rect = rect } };
        }

        [Fact]
        public void A_healthy_site_has_no_bar()
        {
            Assert.False(HealthBar.Shown(Health(17, 17), "a", Bar, new List<Obstacle>()));
        }

        [Fact]
        public void A_site_without_health_has_no_bar()
        {
            Assert.False(HealthBar.Shown(null, "a", Bar, new List<Obstacle>()));
        }

        [Fact]
        public void A_damaged_site_has_one()
        {
            Assert.True(HealthBar.Shown(Health(17, 16), "a", Bar, new List<Obstacle>()));
        }

        [Fact]
        public void Its_own_icon_does_not_hide_it()
        {
            Assert.True(HealthBar.Shown(Health(17, 16), "a", Bar, At("a", new ScreenRect(0, 0, 50, 50))));
        }

        [Theory]
        // Another site's icon, and an objective text, which nobody owns.
        [InlineData("b")]
        [InlineData(null)]
        public void It_never_covers_anything_else(string owner)
        {
            Assert.False(HealthBar.Shown(Health(17, 16), "a", Bar, At(owner, new ScreenRect(40, 2, 50, 50))));
        }

        [Fact]
        public void Something_clear_of_the_bar_does_not_hide_it()
        {
            Assert.True(HealthBar.Shown(Health(17, 16), "a", Bar, At("b", new ScreenRect(100, 0, 50, 50))));
        }
    }
}
