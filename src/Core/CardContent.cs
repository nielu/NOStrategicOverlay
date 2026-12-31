using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>What the zoomed-in card says besides its gauges.</summary>
    public static class CardContent
    {
        /// <summary>All of them: the card may show the objectives of an idle enemy base.</summary>
        public static List<Chip> Chips(SiteLabel label)
        {
            return TagContent.Chips(label, true);
        }

        /// <summary>Only a fact makes a card; a site with none keeps its tag.</summary>
        public static bool HasCard(SiteLabel label)
        {
            if (Chips(label).Count > 0 || KnownFactories(label) != null)
                return true;
            return label.Detailed
                && ((label.Kind == SiteKind.Airbase && label.Health != null) || label.HangarsTotal > 0
                    || label.Warheads.HasValue || label.Contest != null
                    || label.Deliveries.Count > 0 || label.Destroyed.Count > 0);
        }

        /// <summary>All that is told about factories without detail. Null if there is nothing to tell.</summary>
        public static string KnownFactories(SiteLabel label)
        {
            if (label.Detailed || label.FactoryCount == 0)
                return null;
            return label.FactoryCount.ToString(CultureInfo.InvariantCulture)
                + (label.FactoryCount == 1 ? " factory" : " factories");
        }

        /// <summary>Null when no factory is destroyed.</summary>
        public static string DestroyedNote(SiteLabel label)
        {
            if (label.Destroyed.Count == 0)
                return null;
            var parts = label.Destroyed
                .GroupBy(d => d.Repairable)
                .OrderByDescending(g => g.Key)
                .Select(g => string.Join(", ", g.Select(d => DeliveryBoard.Count(d.Product, d.Count)).ToArray())
                    + " factory destroyed, " + (g.Key ? "repairable" : "lost"));
            return string.Join("; ", parts.ToArray());
        }

        /// <summary>m:ss</summary>
        public static string Time(int seconds)
        {
            if (seconds < 0)
                seconds = 0;
            return (seconds / 60).ToString(CultureInfo.InvariantCulture)
                + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>How wide the card's content needs to be.</summary>
    public static class CardLayout
    {
        /// <summary>
        /// The widest line of items side by side with gaps, starting a new one with each item that would pass
        /// the longest allowed; never narrower than the widest item.
        /// </summary>
        public static float Row(IEnumerable<float> items, float gap, float longest)
        {
            var widest = 0f;
            var line = 0f;
            foreach (var item in items)
            {
                var longer = line > 0f ? line + gap + item : item;
                line = line > 0f && longer > longest ? item : longer;
                if (line > widest)
                    widest = line;
            }
            return widest;
        }
    }

    public class BoardRow
    {
        public Delivery Delivery;
        public List<string> Lines;
    }

    /// <summary>The production list of a card: deliveries, soonest first, down two columns.</summary>
    public static class DeliveryBoard
    {
        private const int LineLength = 17;
        private const string Separator = " · ";

        internal static string Count(string product, int count)
        {
            return count > 1 ? product + " ×" + count.ToString(CultureInfo.InvariantCulture) : product;
        }

        /// <summary>The products of one delivery, wrapped.</summary>
        public static List<string> Lines(Delivery delivery)
        {
            var lines = new List<string>();
            var line = "";
            foreach (var product in delivery.Products)
            {
                var entry = Count(product.Product, product.Count);
                if (line.Length == 0)
                    line = entry;
                else if (line.Length + Separator.Length + entry.Length > LineLength)
                {
                    lines.Add(line);
                    line = entry;
                }
                else
                    line += Separator + entry;
            }
            if (line.Length > 0)
                lines.Add(line);
            return lines;
        }

        public static List<BoardRow>[] Columns(IEnumerable<Delivery> deliveries)
        {
            var rows = deliveries.Select(d => new BoardRow { Delivery = d, Lines = Lines(d) }).ToList();
            var total = rows.Sum(r => r.Lines.Count);
            var columns = new[] { new List<BoardRow>(), new List<BoardRow>() };
            var before = 0;
            foreach (var row in rows)
            {
                columns[before * 2 < total ? 0 : 1].Add(row);
                before += row.Lines.Count;
            }
            return columns;
        }
    }
}
