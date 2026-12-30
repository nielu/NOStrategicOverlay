using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class ViewRuleTests
    {
        [Theory]
        [InlineData(6f, DetailLevel.Far)]
        [InlineData(9.99f, DetailLevel.Far)]
        [InlineData(10f, DetailLevel.Regional)]
        [InlineData(39.9f, DetailLevel.Regional)]
        [InlineData(40f, DetailLevel.Near)]
        [InlineData(float.NaN, DetailLevel.Far)]
        public void Detail_follows_zoom(float unitsPerKm, DetailLevel expected)
        {
            Assert.Equal(expected, new ZoomThresholds().Level(unitsPerKm, 1f, LabelMode.Full));
        }

        [Fact]
        public void Thresholds_are_configurable()
        {
            var thresholds = new ZoomThresholds { Regional = 2, Near = 4 };
            Assert.Equal(DetailLevel.Regional, thresholds.Level(3, 1, LabelMode.Full));
            Assert.Equal(DetailLevel.Near, thresholds.Level(4, 1, LabelMode.Full));
        }

        [Fact]
        public void Larger_tags_need_more_zoom()
        {
            Assert.Equal(DetailLevel.Far, new ZoomThresholds().Level(15, 2, LabelMode.Full));
            Assert.Equal(DetailLevel.Regional, new ZoomThresholds().Level(20, 2, LabelMode.Full));
        }

        [Fact]
        public void Compact_is_always_the_zoomed_out_level()
        {
            Assert.Equal(DetailLevel.Far, new ZoomThresholds().Level(100, 1, LabelMode.Compact));
        }

        [Theory]
        // Measuring while the map pans gives slightly different numbers.
        [InlineData(1.182f, 1.1821f, 1.182f)]
        [InlineData(1.182f, 1.177f, 1.182f)]
        [InlineData(1.182f, 1.3f, 1.3f)]
        [InlineData(1.182f, 1f, 1f)]
        [InlineData(0f, 1.182f, 1.182f)]
        public void Factor_changes_only_by_more_than_measuring_noise(float current, float measured, float expected)
        {
            Assert.Equal(expected, UiSize.Settle(current, measured));
        }

        [Theory]
        // 13 px for an 11 unit body text.
        [InlineData(1f, 1f, 13f / 11f)]
        [InlineData(0.75f, 1f, 13f / 8.25f)]
        [InlineData(2f, 1f, 1f)]
        [InlineData(2f, 1.5f, 1.5f)]
        [InlineData(1f, 2f, 26f / 11f)]
        [InlineData(0f, 1f, 1f)]
        [InlineData(float.NaN, 1.5f, 1.5f)]
        [InlineData(2f, 0f, 1f)]
        [InlineData(2f, float.NaN, 1f)]
        public void Body_text_is_at_least_13_pixels_then_scaled_by_the_user(
            float pixelsPerUnit, float labelScale, float expected)
        {
            Assert.Equal(expected, UiSize.Factor(pixelsPerUnit, labelScale), 4);
        }
    }
}
