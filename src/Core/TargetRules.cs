using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    public static class TargetRules
    {
        /// <summary>
        /// Applies the game's own list of what is left of a running objective: the rest has been counted
        /// for good. An in-order list names only the current target.
        /// </summary>
        public static void MarkRemaining(List<MissionTarget> targets, ICollection<string> remaining, bool inOrder)
        {
            var current = inOrder ? targets.FindIndex(t => remaining.Contains(t.Id)) : -1;
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (inOrder)
                    target.Later = current >= 0 && i > current;
                if (inOrder ? current < 0 || i < current : !remaining.Contains(target.Id))
                {
                    target.Done = true;
                    target.Missing = false;
                    target.Omitted = false;
                }
            }
        }
    }
}
