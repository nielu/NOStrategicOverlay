using System.Collections.Generic;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Paints the zoomed-in card: requests, gauges and the delivery board.</summary>
    internal class CardPainter
    {
        private const float MinimumWidth = 392f;
        private const float Left = 10f;
        private const float ColumnGap = 16f;
        // Time, progress bar and the gaps around them.
        private const float ProductsAt = 32f + 6f + 30f + 6f;

        private readonly TextMetrics metrics;
        private readonly TagPainter tags;

        public CardPainter(TextMetrics metrics, TagPainter tags)
        {
            this.metrics = metrics;
            this.tags = tags;
        }

        public void Paint(Panel panel, SiteLabel label, string name)
        {
            var side = Palette.Of(label.Side);
            var chips = CardContent.Chips(label);
            var columns = DeliveryBoard.Columns(label.Deliveries);

            var column = (MinimumWidth - 2 * Left - ColumnGap) / 2f;
            foreach (var rows in columns)
            {
                foreach (var row in rows)
                {
                    foreach (var line in row.Lines)
                        column = Mathf.Max(column, ProductsAt + metrics.Width(line, 11f, false));
                }
            }
            var width = Mathf.Max(MinimumWidth, 2 * Left + 2 * column + ColumnGap);
            var title = TagContent.Heading(label.Name, name);
            width = Mathf.Max(width, metrics.Width(title, 10f, true) + 2 * Left);
            foreach (var chip in chips)
                width = Mathf.Max(width, ChipLineWidth(chip) + 2 * Left);

            panel.Begin();
            // The height is known only at the end.
            var plate = panel.Box(0, 0, width, 0, Palette.CardPlate, Sprites.Box(6f, false));
            var border = panel.Box(0, 0, width, 0, Palette.Alpha(side, 0.7f), Sprites.Box(6f, true));
            var y = 8f;
            panel.Text(title, Left, y, width - 2 * Left, 12f, 10f, side, true);
            y += 18f;
            y = Requests(panel, chips, y, width);
            if (label.Detailed)
                y = Gauges(panel, label, y, width);
            if (label.Deliveries.Count + label.Destroyed.Count > 0)
                y = Production(panel, label, columns, y, width, column);

            var known = CardContent.KnownFactories(label);
            if (known != null)
            {
                panel.Box(Left, y + 1f, 12f, 12f, Palette.Muted, Sprites.Icon(Glyph.Factory));
                panel.Text(known, Left + 15f, y, width - 2 * Left - 15f, 14f, 11f, Palette.Ink, false);
                y += 14f;
            }
            var height = y + 6f;
            plate.rectTransform.sizeDelta = new Vector2(width, height);
            border.rectTransform.sizeDelta = new Vector2(width, height);
            panel.End(width, height);
        }

        private float ChipLineWidth(Chip chip)
        {
            var width = tags.ChipWidth(chip, false);
            return chip.Note == null ? width : width + 6f + metrics.Width(chip.Note, 10f, false);
        }

        /// <summary>Each chip, with what there is to add to it, flowing over as many lines as needed.</summary>
        private float Requests(Panel panel, List<Chip> chips, float y, float width)
        {
            if (chips.Count == 0)
                return y;
            var x = Left;
            foreach (var chip in chips)
            {
                var line = ChipLineWidth(chip);
                if (x > Left && x + line > width - Left)
                {
                    x = Left;
                    y += 18f;
                }
                var used = tags.DrawChip(panel, chip, false, x, y) + 6f;
                if (chip.Note != null)
                    panel.Text(chip.Note, x + used, y, line - used, 14f, 10f, Palette.Muted, false);
                x += line + 12f;
            }
            return y + 22f;
        }

        private float Gauges(Panel panel, SiteLabel label, float y, float width)
        {
            var x = Left;
            var top = y;
            var any = false;
            if (label.Health != null && label.Kind == SiteKind.Airbase)
            {
                var count = label.Health.Standing + "/" + label.Health.Total;
                var repairable = label.Health.Repairable > 0 ? label.Health.Repairable + " repairable" : null;
                var countWidth = metrics.Width(count, 11f, true);
                var total = 66f + countWidth
                    + (repairable != null ? 6f + metrics.Width(repairable, 10f, false) : 0f);
                Gauge(panel, "BUILDINGS", total, ref x, ref top, width);
                Bar(panel, x, top + 19f, 60f, Palette.Empty, label.Health.StandingFraction,
                    label.Health.RepairableFraction, Palette.Of(label.Side));
                panel.Text(count, x + 66f, top + 15f, countWidth, 12f, 11f, Palette.Ink, true);
                if (repairable != null)
                {
                    panel.Text(repairable, x + 72f + countWidth, top + 15f, total - 72f - countWidth, 12f, 10f,
                        Palette.Amber, false);
                }
                x += Mathf.Max(total, metrics.Width("BUILDINGS", 9f, false)) + 18f;
                any = true;
            }
            if (label.HangarsTotal > 0)
            {
                var count = label.HangarsUsable + "/" + label.HangarsTotal;
                // One pip per hangar, unless there are too many to tell apart.
                var pips = label.HangarsTotal <= 24 ? label.HangarsTotal : 0;
                var bar = pips > 0 ? pips * 6f - 2f + 6f : 0f;
                var total = bar + metrics.Width(count, 11f, true);
                Gauge(panel, "HANGARS", total, ref x, ref top, width);
                for (var i = 0; i < pips; i++)
                {
                    var usable = i < label.HangarsUsable;
                    panel.Box(x + i * 6f, top + 17f, 4f, 8f, usable ? Palette.Of(label.Side) : Palette.Amber,
                        usable ? null : Sprites.Box(1f, true));
                }
                panel.Text(count, x + bar, top + 15f, total - bar, 12f, 11f, Palette.Ink, true);
                x += Mathf.Max(total, metrics.Width("HANGARS", 9f, false)) + 18f;
                any = true;
            }
            if (label.Warheads.HasValue)
            {
                var count = label.Warheads.Value.ToString();
                var total = 15f + metrics.Width(count, 11f, true);
                Gauge(panel, "WARHEADS", total, ref x, ref top, width);
                panel.Box(x, top + 15f, 12f, 12f, Palette.Warhead, Sprites.Icon(Glyph.Warhead));
                panel.Text(count, x + 15f, top + 15f, total - 15f, 12f, 11f, Palette.Ink, true);
                x += Mathf.Max(total, metrics.Width("WARHEADS", 9f, false)) + 18f;
                any = true;
            }
            if (label.Contest != null)
            {
                var percent = label.Contest.OwnerPercent + "%";
                var total = 66f + metrics.Width(percent, 11f, true);
                Gauge(panel, "CONTROL", total, ref x, ref top, width);
                panel.Box(x, top + 19f, 60f, 4f, Palette.Against(label.Side), Sprites.Box(2f, false));
                var owned = 60f * Mathf.Clamp01(label.Contest.OwnerShare);
                if (owned >= 1f)
                    panel.Box(x, top + 19f, owned, 4f, Palette.Of(label.Side), Sprites.Box(2f, false));
                panel.Text(percent, x + 66f, top + 15f, total - 66f, 12f, 11f, Palette.Ink, true);
                any = true;
            }
            return any ? top + 35f : y;
        }

        /// <summary>The heading of a gauge, wrapping to a new row of gauges first if it does not fit.</summary>
        private void Gauge(Panel panel, string heading, float needed, ref float x, ref float top, float width)
        {
            if (x > Left && x + needed > width - Left)
            {
                x = Left;
                top += 33f;
            }
            panel.Text(heading, x, top, metrics.Width(heading, 9f, false), 11f, 9f, Palette.Muted, false);
        }

        private static void Bar(Panel panel, float x, float y, float width, Color rest, float standing,
            float repairable, Color color)
        {
            panel.Box(x, y, width, 4f, rest, Sprites.Box(2f, false));
            var damaged = width * Mathf.Clamp01(standing + repairable);
            if (damaged >= 1f)
                panel.Box(x, y, damaged, 4f, Palette.Amber, Sprites.Box(2f, false));
            var whole = width * Mathf.Clamp01(standing);
            if (whole >= 1f)
                panel.Box(x, y, whole, 4f, color, Sprites.Box(2f, false));
        }

        private float Production(Panel panel, SiteLabel label, List<BoardRow>[] columns, float y, float width,
            float column)
        {
            var side = Palette.Of(label.Side);
            panel.Box(Left, y, width - 2 * Left, 1f, Palette.Rule);
            y += 6f;
            panel.Text("PRODUCTION", Left, y, width - 2 * Left, 11f, 9f, Palette.Muted, false);
            y += 16f;

            var tallest = y;
            for (var c = 0; c < columns.Length; c++)
            {
                var x = Left + c * (column + ColumnGap);
                var rowY = y;
                foreach (var row in columns[c])
                {
                    panel.Text(CardContent.Time(row.Delivery.Seconds), x, rowY, 32f, 15f, 11f, Palette.Ink, true,
                        TextAlignmentOptions.MidlineRight);
                    panel.Box(x + 38f, rowY + 5.5f, 30f, 4f, Palette.Empty, Sprites.Box(2f, false));
                    var progress = 30f * Mathf.Clamp01(row.Delivery.Progress01);
                    if (progress >= 1f)
                        panel.Box(x + 38f, rowY + 5.5f, progress, 4f, side, Sprites.Box(2f, false));
                    foreach (var line in row.Lines)
                    {
                        panel.Text(line, x + ProductsAt, rowY, column - ProductsAt, 15f, 11f, Palette.Ink, false);
                        rowY += 15f;
                    }
                }
                tallest = Mathf.Max(tallest, rowY);
            }
            y = tallest;

            var note = CardContent.DestroyedNote(label);
            if (note != null)
            {
                y += 5f;
                var textWidth = width - 2 * Left - 15f;
                var height = Mathf.Max(14f, metrics.WrappedHeight(note, 11f, textWidth));
                panel.Box(Left, y + 1f, 12f, 12f, Palette.Amber, Sprites.Icon(Glyph.Wrench));
                var text = panel.Text(note, Left + 15f, y, textWidth, height, 11f, Palette.Amber, false,
                    TextAlignmentOptions.TopLeft);
                text.textWrappingMode = TextWrappingModes.Normal;
                y += height;
            }
            return y + 2f;
        }
    }
}
