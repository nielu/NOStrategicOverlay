using System;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The overlay's icons and plates as alpha masks, so that no asset has to be shipped. Masks are row
    /// major, top row first.
    /// </summary>
    public static class Shapes
    {
        private const int Samples = 4;

        /// <summary>Alpha is the share of a pixel's sample points that are inside.</summary>
        public static byte[] Raster(Func<float, float, bool> inside, int width, int height, float unitsPerPixel)
        {
            var mask = new byte[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var hits = 0;
                    for (var sy = 0; sy < Samples; sy++)
                    {
                        for (var sx = 0; sx < Samples; sx++)
                        {
                            if (inside((x + (sx + .5f) / Samples) * unitsPerPixel,
                                (y + (sy + .5f) / Samples) * unitsPerPixel))
                                hits++;
                        }
                    }
                    mask[y * width + x] = (byte)((hits * 255 + Samples * Samples / 2) / (Samples * Samples));
                }
            }
            return mask;
        }

        /// <summary>A square icon, drawn on a 12 unit grid.</summary>
        public static byte[] Icon(Glyph glyph, int size)
        {
            return Raster(Drawing(glyph), size, size, 12f / size);
        }

        /// <summary>A square with rounded corners; a stroke above 0 leaves only the outline.</summary>
        public static byte[] RoundedBox(int size, float radius, float stroke)
        {
            var half = size / 2f;
            return Raster((x, y) =>
            {
                var distance = BoxDistance(x - half, y - half, half, radius);
                return distance <= 0 && (stroke <= 0 || distance > -stroke);
            }, size, size, 1f);
        }

        public static byte[] Ring(int size, float thickness)
        {
            var half = size / 2f;
            return Raster((x, y) =>
            {
                var distance = Length(x - half, y - half);
                return distance <= half && distance > half - thickness;
            }, size, size, 1f);
        }

        /// <summary>A hexagon with its points left and right; stroke as for the box.</summary>
        public static byte[] Hexagon(int size, float stroke)
        {
            var half = size / 2f;
            var height = half * .866f;
            return Raster((x, y) =>
            {
                var dx = Math.Abs(x - half);
                var dy = Math.Abs(y - half);
                // Distances to the top edge and to the slanted one, negative inside.
                var distance = Math.Max(dy - height, .866f * dx + .5f * dy - height);
                return distance <= 0 && (stroke <= 0 || distance > -stroke);
            }, size, size, 1f);
        }

        public static byte[] Diamond(int size, float stroke)
        {
            var half = size / 2f;
            return Raster((x, y) =>
            {
                var distance = (Math.Abs(x - half) + Math.Abs(y - half) - half) * .707f;
                return distance <= 0 && (stroke <= 0 || distance > -stroke);
            }, size, size, 1f);
        }

        private static Func<float, float, bool> Drawing(Glyph glyph)
        {
            switch (glyph)
            {
                case Glyph.Wrench:
                    // A handle and a jaw open to the upper right.
                    return (x, y) => SegmentDistance(x, y, 6.6f, 5.4f, 2.6f, 9.4f) <= 1.1f
                        || (Math.Abs(Length(x - 8.3f, y - 3.7f) - 2.7f) <= .9f && !Between(x - 8.3f, y - 3.7f, -80, -10));
                case Glyph.Ammo:
                    return (x, y) => Shell(x, y, 3.9f) || Shell(x, y, 8.3f);
                case Glyph.Shield:
                    return Polygon(6, .8f, 10.3f, 2.4f, 10.3f, 5.7f, 9.4f, 8.3f, 8, 10, 6, 11.2f,
                        4, 10, 2.6f, 8.3f, 1.7f, 5.7f, 1.7f, 2.4f);
                case Glyph.Flag:
                    var cloth = Polygon(4.2f, 1.6f, 10.5f, 1.6f, 8.6f, 4, 10.5f, 6.4f, 4.2f, 6.4f);
                    return (x, y) => Rect(x, y, 2.2f, 1, 1.3f, 10) || cloth(x, y);
                case Glyph.Objective:
                    return (x, y) =>
                    {
                        var distance = Length(x - 6, y - 6);
                        return distance <= 1.9f || Math.Abs(distance - 4.5f) <= .75f;
                    };
                case Glyph.Factory:
                    return Polygon(1, 11, 1, 5.2f, 4.2f, 7.2f, 4.2f, 5.2f, 7.4f, 7.2f, 7.4f, 1.5f, 9.8f, 1.5f, 10.9f, 11);
                case Glyph.Warhead:
                    return (x, y) =>
                    {
                        var distance = Length(x - 6, y - 6);
                        if (distance <= 1)
                            return true;
                        return distance >= 1.9f && distance <= 5.4f
                            && (Between(x - 6, y - 6, -120, -60) || Between(x - 6, y - 6, 0, 60)
                                || Between(x - 6, y - 6, 120, 180));
                    };
                case Glyph.Hangar:
                    return (x, y) => x >= 1 && x <= 11 && y <= 11 && (y >= 6.2f || Length(x - 6, y - 6.2f) <= 5)
                        && !(x > 3.2f && x < 8.8f && y > 7);
                default:
                    return (x, y) => Rect(x, y, 1.5f, 4.5f, 3.8f, 6.5f) || Rect(x, y, 6.4f, 1.5f, 4.1f, 9.5f);
            }
        }

        /// <summary>An upright cartridge around the given axis.</summary>
        private static bool Shell(float x, float y, float axis)
        {
            var dx = Math.Abs(x - axis);
            if (y > 11 || y < 1 || dx > 1.6f)
                return false;
            if (y >= 5.4f)
                return true;
            var t = (y - 1) / 4.4f;
            return dx <= 1.6f * (float)Math.Sqrt(t);
        }

        /// <summary>Degrees clockwise from the right, as y grows downwards.</summary>
        private static bool Between(float x, float y, float from, float to)
        {
            var angle = Math.Atan2(y, x) * 180 / Math.PI;
            return angle >= from && angle <= to;
        }

        private static bool Rect(float x, float y, float left, float top, float width, float height)
        {
            return x >= left && x <= left + width && y >= top && y <= top + height;
        }

        private static Func<float, float, bool> Polygon(params float[] points)
        {
            return (x, y) =>
            {
                var inside = false;
                for (int i = 0, j = points.Length - 2; i < points.Length; j = i, i += 2)
                {
                    if ((points[i + 1] > y) != (points[j + 1] > y)
                        && x < (points[j] - points[i]) * (y - points[i + 1]) / (points[j + 1] - points[i + 1]) + points[i])
                        inside = !inside;
                }
                return inside;
            };
        }

        private static float BoxDistance(float x, float y, float half, float radius)
        {
            var dx = Math.Abs(x) - (half - radius);
            var dy = Math.Abs(y) - (half - radius);
            return Length(Math.Max(dx, 0), Math.Max(dy, 0)) + Math.Min(Math.Max(dx, dy), 0) - radius;
        }

        private static float SegmentDistance(float x, float y, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            var t = Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)));
            return Length(x - ax - t * dx, y - ay - t * dy);
        }

        private static float Length(float x, float y)
        {
            return (float)Math.Sqrt(x * x + y * y);
        }
    }
}
