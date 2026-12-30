using System;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay.Core.Tests
{
    internal enum Shape { Symmetric, Lopsided }

    /// <summary>
    /// Shaped like a real mission: 80 km, a capital and 8 bases a side, neutrals between, factories in the
    /// rear, a few holding vehicles at bases and an air defence at each capital.
    /// </summary>
    internal static class Maps
    {
        /// <summary>Blue's side; Red's is the mirror image.</summary>
        private static readonly float[,] Home =
        {
            { 40000f, 0f }, { 32000f, 14000f }, { 32000f, -14000f }, { 24000f, 4000f },
            { 18000f, 22000f }, { 18000f, -22000f }, { 12000f, -6000f }, { 10000f, 10000f }
        };

        private static readonly float[,] Neutral = { { 0f, 0f }, { 0f, 18000f }, { 0f, -18000f } };

        public static War Build(Shape shape, Victory victory, int seed, PlannerOptions options = null)
        {
            var war = new War(seed, options) { Victory = victory };
            foreach (var side in war.Sides)
            {
                var sign = side.Name == "Blue" ? -1f : 1f;
                var strong = shape == Shape.Lopsided && side.Name == "Red";
                var letter = side.Name.Substring(0, 1);
                side.Capital = letter + "0";
                side.Cap = strong ? 56 : 36;
                side.Trickle = strong ? 2 : 4;
                for (var i = 0; i < Home.GetLength(0); i++)
                {
                    var x = sign * Home[i, 0];
                    var z = Home[i, 1];
                    war.Airbase(letter + i, side.Name, x, z);
                    war.Vehicles(side.Name, i == 0 ? 3 : 1, x, z, holding: true);
                }
                war.Factory(letter + "F1", side.Name, sign * 36000f, 6000f);
                war.Factory(letter + "F2", side.Name, sign * 28000f, -10000f);
                war.AirDefence(side.Name, sign * 39000f, 1000f);
                var count = strong ? 36 : 22;
                war.Vehicles(side.Name, count / 2, sign * 24000f, 4000f);
                war.Vehicles(side.Name, count / 4, sign * 32000f, -14000f);
                war.Vehicles(side.Name, count - count / 2 - count / 4, sign * 32000f, 14000f);
            }
            for (var i = 0; i < Neutral.GetLength(0); i++)
                war.Airbase("N" + i, "", Neutral[i, 0], Neutral[i, 1]);
            return war;
        }
    }
}
