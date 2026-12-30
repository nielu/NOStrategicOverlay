using System.Collections.Generic;
using System.Globalization;

namespace NOStrategicOverlay.Core
{
    /// <summary>One payment as its player is told of it.</summary>
    public class PayNotice
    {
        /// <summary>Goes up with every payment the host makes; 0 if it was never queued.</summary>
        public int Id;
        public TaskType Type;
        public string Name;
        public string TargetId;
        public MapPoint Position;
        /// <summary>What the player actually got: money in the game's millions, after tax.</summary>
        public float Score;
        public float Money;

        /// <param name="money">In the game's own format.</param>
        public static string Text(TaskType type, string where, float score, string money)
        {
            return BoardDisplay.Label(type) + " " + where + " DONE  +"
                + score.ToString("F1", CultureInfo.InvariantCulture) + "  +" + money;
        }
    }

    /// <summary>
    /// The payments the host has yet to hear were received. Numbers are never reused, so a client tells an
    /// old payment from a new one after the host has started over.
    /// </summary>
    public class PayQueue
    {
        /// <summary>Kept for one player: somebody without the mod never asks.</summary>
        public const int Most = 8;

        private readonly Dictionary<string, List<PayNotice>> waiting = new Dictionary<string, List<PayNotice>>();
        private int last;

        public void Add(string player, PayNotice notice)
        {
            List<PayNotice> list;
            if (!waiting.TryGetValue(player, out list))
                waiting.Add(player, list = new List<PayNotice>());
            notice.Id = ++last;
            list.Add(notice);
            if (list.Count > Most)
                list.RemoveAt(0);
        }

        /// <summary>The player's payments after the last one received; those up to it are forgotten.</summary>
        public List<PayNotice> After(string player, int seen)
        {
            List<PayNotice> list;
            if (!waiting.TryGetValue(player, out list))
                return new List<PayNotice>();
            list.RemoveAll(n => n.Id <= seen);
            return new List<PayNotice>(list);
        }

        public void Drop(string player)
        {
            waiting.Remove(player);
        }

        public void Clear()
        {
            waiting.Clear();
        }
    }
}
