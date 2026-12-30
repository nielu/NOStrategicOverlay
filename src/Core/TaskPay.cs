namespace NOStrategicOverlay.Core
{
    /// <summary>A share of a task's reward in the game's money and score.</summary>
    public struct TaskPay
    {
        /// <summary>
        /// Score for a reward of size 1. The game gives the square root of a killed unit's value for a kill
        /// and at least 25 for a base taken, shared among those who took it. A task is 0.5 to 4.5 in size,
        /// so it pays 1.5 to 13.5.
        /// </summary>
        public const float Unit = 3f;

        public float Score;
        public float Allocation;

        /// <param name="killReward">The faction's: the game scales money by it for kills and captures.</param>
        public static TaskPay For(float share, float multiplier, float killReward)
        {
            var score = Positive(share * Unit * multiplier);
            return new TaskPay { Score = score, Allocation = Positive(score * killReward) };
        }

        /// <summary>0 for anything that is not an amount.</summary>
        private static float Positive(float value)
        {
            return value > 0f && value <= float.MaxValue ? value : 0f;
        }
    }
}
