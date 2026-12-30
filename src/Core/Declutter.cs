using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>X, Y is the lower left (or upper left) corner; any one screen space will do.</summary>
    public struct ScreenRect
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;

        public ScreenRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>By more than the margin in both directions.</summary>
        public bool Overlaps(ScreenRect other, float margin)
        {
            return X < other.X + other.Width - margin && X + Width > other.X + margin
                && Y < other.Y + other.Height - margin && Y + Height > other.Y + margin;
        }
    }

    public enum TagState { Full, Folded, Hidden }

    public class TagBox
    {
        /// <summary>Unique among the tags.</summary>
        public string Id;
        public int Priority;
        public ScreenRect Full;
        /// <summary>Where the pips are drawn once folded.</summary>
        public ScreenRect Folded;
        /// <summary>Without pips a tag in the way is hidden.</summary>
        public bool HasPips;
    }

    /// <summary>An icon or objective marker that tags should not cover.</summary>
    public class Obstacle
    {
        /// <summary>The tag that may cover it, null for none.</summary>
        public string OwnerId;
        public ScreenRect Rect;
    }

    public static class HealthBar
    {
        /// <summary>
        /// Only damage is worth a bar, and it never covers another site's icon or marker, or an objective text.
        /// </summary>
        public static bool Shown(SiteHealth health, string id, ScreenRect bar, IList<Obstacle> obstacles)
        {
            return health != null && health.Standing < health.Total
                && !obstacles.Any(o => o.OwnerId != id && bar.Overlaps(o.Rect, 0f));
        }
    }

    public static class Declutter
    {
        private const float Margin = 1f;

        /// <summary>
        /// Tags take their places by priority, then by id. One that would cover an earlier tag or another
        /// site's obstacle folds; folded it is not tested again.
        /// </summary>
        public static Dictionary<string, TagState> Arrange(IEnumerable<TagBox> tags, IList<Obstacle> obstacles)
        {
            var states = new Dictionary<string, TagState>();
            var taken = new List<ScreenRect>();
            foreach (var tag in tags.OrderByDescending(t => t.Priority).ThenBy(t => t.Id, StringComparer.Ordinal))
            {
                var clash = taken.Any(r => tag.Full.Overlaps(r, Margin))
                    || obstacles.Any(o => o.OwnerId != tag.Id && tag.Full.Overlaps(o.Rect, Margin));
                var state = !clash ? TagState.Full : tag.HasPips ? TagState.Folded : TagState.Hidden;
                states[tag.Id] = state;
                if (state != TagState.Hidden)
                    taken.Add(state == TagState.Full ? tag.Full : tag.Folded);
            }
            return states;
        }
    }
}
