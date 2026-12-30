using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    internal static class Palette
    {
        public static readonly Color Friendly = Rgb(0x45a8ff);
        public static readonly Color Enemy = Rgb(0xff5245);
        public static readonly Color Neutral = Rgb(0xc5ced6);
        public static readonly Color Amber = Rgb(0xffb224);
        public static readonly Color Gold = Rgb(0xe8c85a);
        public static readonly Color Ink = Rgb(0xe9eff5);
        public static readonly Color Muted = Rgb(0x8fa2b4);
        public static readonly Color Warhead = Rgb(0xffe27a);
        public static readonly Color Plate = Alpha(Rgb(0x070d13), 0.9f);
        public static readonly Color CardPlate = Alpha(Rgb(0x070d13), 0.95f);
        public static readonly Color Marker = Rgb(0x070d13);
        public static readonly Color OnAmber = Rgb(0x1a1203);
        public static readonly Color CaptureBack = Rgb(0x0b1b2b);
        public static readonly Color CaptureFill = Rgb(0x1f5f9c);
        public static readonly Color ObjectiveBack = Rgb(0x1c1706);
        public static readonly Color ObjectiveFill = Rgb(0x7a6418);
        public static readonly Color CommandBack = Rgb(0x0f6b5c);
        public static readonly Color Empty = Rgb(0x2c3742);
        public static readonly Color Lost = Rgb(0x39444e);
        public static readonly Color Rule = Rgb(0x23303b);

        public static Color Of(Side side)
        {
            return side == Side.Friendly ? Friendly : side == Side.Enemy ? Enemy : Neutral;
        }

        /// <summary>The side that would be taking control from an owned base.</summary>
        public static Color Against(Side side)
        {
            return side == Side.Friendly ? Enemy : Friendly;
        }

        public static Color Alpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private static Color Rgb(int value)
        {
            return new Color32((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);
        }
    }
}
