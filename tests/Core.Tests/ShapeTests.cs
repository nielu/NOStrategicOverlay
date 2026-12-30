using System;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class ShapeTests
    {
        private static int At(byte[] mask, int width, float x, float y)
        {
            return mask[(int)y * width + (int)x];
        }

        [Fact]
        public void Raster_is_row_major_from_the_top_with_coverage_at_the_edges()
        {
            var mask = Shapes.Raster((x, y) => x < 1.5f && y < 1, 4, 2, 1);
            Assert.Equal(new byte[] { 255, 128, 0, 0, 0, 0, 0, 0 }, mask);
        }

        [Fact]
        public void Every_glyph_draws_something_and_leaves_the_corners_clear()
        {
            foreach (Glyph glyph in Enum.GetValues(typeof(Glyph)))
            {
                var mask = Shapes.Icon(glyph, 48);
                Assert.Equal(48 * 48, mask.Length);
                Assert.True(Array.Exists(mask, a => a == 255), glyph + " is empty");
                Assert.True(mask[0] == 0, glyph + " fills the corner");
            }
        }

        [Fact]
        public void Glyphs_match_their_drawings()
        {
            // 4 pixels per unit of the 12 unit drawing.
            Assert.Equal(255, At(Shapes.Icon(Glyph.Objective, 48), 48, 24, 24));
            Assert.Equal(0, At(Shapes.Icon(Glyph.Objective, 48), 48, 24, 13));
            // The hangar door is open.
            Assert.Equal(0, At(Shapes.Icon(Glyph.Hangar, 48), 48, 24, 36));
            Assert.Equal(255, At(Shapes.Icon(Glyph.Hangar, 48), 48, 24, 12));
        }

        [Fact]
        public void Rounded_box_has_round_corners_and_the_outline_is_hollow()
        {
            var fill = Shapes.RoundedBox(40, 16, 0);
            Assert.Equal(0, At(fill, 40, 0, 0));
            Assert.Equal(255, At(fill, 40, 20, 20));
            var outline = Shapes.RoundedBox(40, 16, 4);
            Assert.Equal(255, At(outline, 40, 20, 1));
            Assert.Equal(0, At(outline, 40, 20, 20));
        }

        [Fact]
        public void Ring_hexagon_and_diamond()
        {
            var ring = Shapes.Ring(64, 6);
            Assert.Equal(0, At(ring, 64, 32, 32));
            Assert.Equal(255, At(ring, 64, 32, 2));
            var hexagon = Shapes.Hexagon(64, 0);
            Assert.Equal(255, At(hexagon, 64, 32, 32));
            Assert.Equal(0, At(hexagon, 64, 1, 1));
            Assert.Equal(0, At(Shapes.Hexagon(64, 4), 64, 32, 32));
            Assert.Equal(255, At(Shapes.Diamond(64, 0), 64, 32, 32));
            Assert.Equal(0, At(Shapes.Diamond(64, 6), 64, 32, 32));
        }
    }
}
