using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>A player as the host sees one now.</summary>
    public struct SeenPlayer
    {
        public string Key;
        /// <summary>Null without one.</summary>
        public string Side;
        /// <summary>Whatever stands for the aircraft flown, or null.</summary>
        public object Aircraft;
    }

    /// <summary>What a side's board has to be told about a player.</summary>
    public struct PlayerChange
    {
        public string Key;
        public string Side;
        /// <summary>Left the game or the side; otherwise shot down.</summary>
        public bool Left;
    }

    /// <summary>Notices from one look to the next who left and who was shot down.</summary>
    public class PlayerWatch
    {
        private readonly Dictionary<string, SeenPlayer> known = new Dictionary<string, SeenPlayer>();

        /// <param name="players">Everyone in the game.</param>
        /// <param name="shotDown">Asked of aircraft given here before, also ones no longer flown.</param>
        public List<PlayerChange> Update(IEnumerable<SeenPlayer> players, Func<object, bool> shotDown)
        {
            var changes = new List<PlayerChange>();
            var gone = new HashSet<string>(known.Keys);
            foreach (var player in players)
            {
                gone.Remove(player.Key);
                SeenPlayer last;
                known.TryGetValue(player.Key, out last);
                if (last.Side != player.Side)
                {
                    Leave(changes, last);
                    last.Aircraft = null;
                }
                else if (last.Aircraft != null && shotDown(last.Aircraft))
                {
                    changes.Add(new PlayerChange { Key = player.Key, Side = player.Side });
                    last.Aircraft = null;
                }
                var now = player;
                if (now.Aircraft == null || shotDown(now.Aircraft))
                    now.Aircraft = last.Aircraft;
                known[player.Key] = now;
            }
            foreach (var key in gone.ToList())
            {
                Leave(changes, known[key]);
                known.Remove(key);
            }
            return changes;
        }

        public void Reset()
        {
            known.Clear();
        }

        private static void Leave(List<PlayerChange> changes, SeenPlayer player)
        {
            if (player.Side != null)
                changes.Add(new PlayerChange { Key = player.Key, Side = player.Side, Left = true });
        }
    }
}
