using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public class LogisticsRow
    {
        public SiteRequest Request;
        /// <summary>Metres, null when there is nothing to measure from.</summary>
        public float? Distance;
    }

    /// <summary>The rows of the Logistics section, most urgent first.</summary>
    public class LogisticsList
    {
        public List<LogisticsRow> Rows;
        /// <summary>Requests left out for lack of room.</summary>
        public int More;

        public static LogisticsList Arrange(IEnumerable<SiteRequest> requests, MapPoint? from, int maxRows)
        {
            var sorted = requests
                .Select(r => new LogisticsRow
                {
                    Request = r,
                    Distance = from.HasValue ? OverlayBuilder.Distance(from.Value, r.Position) : (float?)null
                })
                .OrderBy(row => Urgency(row.Request.Kind))
                .ThenBy(row => row.Distance ?? 0f)
                .ThenBy(row => row.Request.SiteName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Request.SiteId, StringComparer.Ordinal)
                .ToList();
            return new LogisticsList
            {
                Rows = sorted.Take(maxRows).ToList(),
                More = Math.Max(0, sorted.Count - maxRows)
            };
        }

        /// <summary>ASCII only: the game's list fonts have little else.</summary>
        public static string Text(SiteRequest request)
        {
            var text = request.Kind.ToString().ToUpperInvariant();
            if (request.Kind == RequestKind.Rearm)
                text += " x" + request.Count.ToString(CultureInfo.InvariantCulture);
            return text;
        }

        private static int Urgency(RequestKind kind)
        {
            switch (kind)
            {
                case RequestKind.Defend: return 0;
                case RequestKind.Repair: return 1;
                case RequestKind.Rearm: return 2;
                default: return 3;
            }
        }
    }
}
