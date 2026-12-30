using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>White sprites made from Core's masks, tinted by the images that show them.</summary>
    internal static class Sprites
    {
        /// <summary>Texture pixels per canvas unit; the canvases use 100 reference pixels per unit.</summary>
        private const int Resolution = 4;
        private const float PixelsPerUnit = 100f * Resolution;

        private static readonly Dictionary<int, Sprite> Icons = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Sprite> Fills = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Sprite> Outlines = new Dictionary<int, Sprite>();
        private static Sprite ring;
        private static Sprite hexagon;
        private static Sprite hexagonOutline;
        private static Sprite diamond;
        private static Sprite diamondOutline;
        private static Sprite dot;

        public static Sprite Icon(Glyph glyph)
        {
            Sprite sprite;
            if (!Icons.TryGetValue((int)glyph, out sprite) || sprite == null)
                Icons[(int)glyph] = sprite = Make(Shapes.Icon(glyph, 48), 48, 0);
            return sprite;
        }

        /// <summary>A 9-sliced rounded box; the outline is 1 unit wide. Radius in units.</summary>
        public static Sprite Box(float radius, bool outline)
        {
            var cache = outline ? Outlines : Fills;
            var pixels = Mathf.RoundToInt(radius * Resolution);
            Sprite sprite;
            if (!cache.TryGetValue(pixels, out sprite) || sprite == null)
            {
                var border = Mathf.Max(pixels, outline ? Resolution : 0) + 2;
                var size = 2 * border + 4;
                cache[pixels] = sprite = Make(
                    Shapes.RoundedBox(size, pixels, outline ? Resolution : 0), size, border);
            }
            return sprite;
        }

        // Sizes below are 4 pixels per unit of the drawn size.
        public static Sprite Ring { get { return ring != null ? ring : (ring = Make(Shapes.Ring(240, 12), 240, 0)); } }

        public static Sprite Hexagon
        {
            get { return hexagon != null ? hexagon : (hexagon = Make(Shapes.Hexagon(96, 0), 96, 0)); }
        }

        public static Sprite HexagonOutline
        {
            get { return hexagonOutline != null ? hexagonOutline : (hexagonOutline = Make(Shapes.Hexagon(96, 6), 96, 0)); }
        }

        public static Sprite Diamond
        {
            get { return diamond != null ? diamond : (diamond = Make(Shapes.Diamond(68, 0), 68, 0)); }
        }

        public static Sprite DiamondOutline
        {
            get { return diamondOutline != null ? diamondOutline : (diamondOutline = Make(Shapes.Diamond(68, 6), 68, 0)); }
        }

        public static Sprite Dot
        {
            get { return dot != null ? dot : (dot = Make(Shapes.RoundedBox(16, 8, 0), 16, 0)); }
        }

        private static Sprite Make(byte[] mask, int size, int border)
        {
            // Mipmaps, because the sprites are shrunk up to four times on small screens.
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            var colors = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                // Textures start at the bottom row, masks at the top.
                for (var x = 0; x < size; x++)
                    colors[(size - 1 - y) * size + x] = new Color32(255, 255, 255, mask[y * size + x]);
            }
            texture.SetPixels32(colors);
            texture.Apply(true, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                PixelsPerUnit, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}
