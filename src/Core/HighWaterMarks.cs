using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>Highest count seen per key during one mission.</summary>
    public class HighWaterMarks
    {
        private readonly Dictionary<string, int> marks = new Dictionary<string, int>();
        private object mission;
        private double startTime;

        /// <summary>Forgets the marks when the mission object or its start time differs from the last call.</summary>
        public void BeginMission(object mission, double startTime)
        {
            if (ReferenceEquals(this.mission, mission) && this.startTime == startTime)
                return;
            this.mission = mission;
            this.startTime = startTime;
            marks.Clear();
        }

        public int Observe(string key, int current)
        {
            int mark;
            if (marks.TryGetValue(key, out mark) && mark >= current)
                return mark;
            marks[key] = current;
            return current;
        }

        /// <summary>False from the first time the key counts more than one, until the next mission.</summary>
        public bool NeverMoreThanOne(string key, int current)
        {
            return Observe(key, current) <= 1;
        }
    }
}
