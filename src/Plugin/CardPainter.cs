using System.Collections.Generic;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Paints the zoomed-in card: requests, gauges and the delivery board.</summary>
    internal class CardPainter
    {
        // The card is only as wide as what is on it; rows of chips and gauges wrap at this.
        private const float LongestRow = 372f;
        private const float Left = 10f;
        private const float ColumnGap = 16f;
        private const float ChipGap = 12f;
        private const float GaugeGap = 18f;
        /// <summary>For the note on destroyed factories, which wraps.</summary>
        private const float NoteWidth = 220f;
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

            var column = 0f;
            foreach (var rows in columns)
            {
                foreach (var row in rows)
                {
                    foreach (var line in row.Lines)
                        column = Mathf.Max(column, ProductsAt + metrics.Width(line, 11f, false));
                }
            }
            var title = TagContent.Heading(label.Name, name);
            var content = metrics.Width(title, 10f, true);
            var chipWidths = new List<float>();
            foreach (var chip in chips)
                chipWidths.Add(ChipLineWidth(chip));
            content = Mathf.Max(content, CardLayout.Row(chipWidths, ChipGap, LongestRow));
            if (label.Detailed)
                content = Mathf.Max(content, CardLayout.Row(GaugeWidths(label), GaugeGap, LongestRow));
            if (label.Deliveries.Count + label.Destroyed.Count > 0)
            {
                content = Mathf.Max(content, metrics.Width("PRODUCTION", 9f, false));
                content = Mathf.Max(content, columns[1].Count > 0 ? 2 * column + ColumnGap : column);
                if (label.Destroyed.Count > 0)
                    content = Mathf.Max(content, NoteWidth);
            }
            var known = CardContent.KnownFactories(label);
            if (known != null)
                content = Mathf.Max(content, 15f + metrics.Width(known, 11f, false));
            // A unit to spare, or rounding would wrap a row that just fits.
            var width = Mathf.Ceil(content) + 1f + 2 * Left;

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
                x += line + ChipGap;
            }
            return y + 22f;
        }

        private static string Buildings(SiteLabel label)
        {
            return label.Health.Standing + "/" + label.Health.Total;
        }

        private static string Repairable(SiteLabel label)
        {
            return label.Health.Repairable > 0 ? label.Health.Repairable + " repairable" : null;
        }

        private static bool ShowsBuildings(SiteLabel label)
        {
            return label.Health != null && label.Kind == SiteKind.Airbase;
        }

        private float BuildingsWidth(SiteLabel label)
        {
            var repairable = Repairable(label);
            return 66f + metrics.Width(Buildings(label), 11f, true)
                + (repairable != null ? 6f + metrics.Width(repairable, 10f, false) : 0f);
        }

        // One pip per hangar, unless there are too many to tell apart.
        private static int Pips(SiteLabel label)
        {
            return label.HangarsTotal <= 24 ? label.HangarsTotal : 0;
        }

        private static float PipsWidth(SiteLabel label)
        {
            return Pips(label) > 0 ? Pips(label) * 6f - 2f + 6f : 0f;
        }

        private float HangarsWidth(SiteLabel label)
        {
            return PipsWidth(label) + metrics.Width(label.HangarsUsable + "/" + label.HangarsTotal, 11f, true);
        }

        private float WarheadsWidth(SiteLabel label)
        {
            return 15f + metrics.Width(label.Warheads.Value.ToString(), 11f, true);
        }

        private float ControlWidth(SiteLabel label)
        {
            return 66f + metrics.Width(label.Contest.OwnerPercent + "%", 11f, true);
        }

        /// <summary>What each gauge takes of a row, its heading included.</summary>
        private List<float> GaugeWidths(SiteLabel label)
        {
            var widths = new List<float>();
            if (ShowsBuildings(label))
                widths.Add(Mathf.Max(BuildingsWidth(label), metrics.Width("BUILDINGS", 9f, false)));
            if (label.HangarsTotal > 0)
                widths.Add(Mathf.Max(HangarsWidth(label), metrics.Width("HANGARS", 9f, false)));
            if (label.Warheads.HasValue)
                widths.Add(Mathf.Max(WarheadsWidth(label), metrics.Width("WARHEADS", 9f, false)));
            if (label.Contest != null)
                widths.Add(Mathf.Max(ControlWidth(label), metrics.Width("CONTROL", 9f, false)));
            return widths;
        }

        private float Gauges(Panel panel, SiteLabel label, float y, float width)
        {
            var x = Left;
            var top = y;
            var any = false;
            if (ShowsBuildings(label))
            {
                var count = Buildings(label);
                var repairable = Repairable(label);
                var countWidth = metrics.Width(count, 11f, true);
                var total = BuildingsWidth(label);
                Gauge(panel, "BUILDINGS", total, ref x, ref top, width);
                Bar(panel, x, top + 19f, 60f, Palette.Empty, label.Health.StandingFraction,
                    label.Health.RepairableFraction, Palette.Of(label.Side));
                panel.Text(count, x + 66f, top + 15f, countWidth, 12f, 11f, Palette.Ink, true);
                if (repairable != null)
                {
                    panel.Text(repairable, x + 72f + countWidth, top + 15f, total - 72f - countWidth, 12f, 10f,
                        Palette.Amber, false);
                }
                x += Mathf.Max(total, metrics.Width("BUILDINGS", 9f, false)) + GaugeGap;
                any = true;
            }
            if (label.HangarsTotal > 0)
            {
                var count = label.HangarsUsable + "/" + label.HangarsTotal;
                var pips = Pips(label);
                var bar = PipsWidth(label);
                var total = HangarsWidth(label);
                Gauge(panel, "HANGARS", total, ref x, ref top, width);
                for (var i = 0; i < pips; i++)
                {
                    var usable = i < label.HangarsUsable;
                    panel.Box(x + i * 6f, top + 17f, 4f, 8f, usable ? Palette.Of(label.Side) : Palette.Amber,
                        usable ? null : Sprites.Box(1f, true));
                }
                panel.Text(count, x + bar, top + 15f, total - bar, 12f, 11f, Palette.Ink, true);
                x += Mathf.Max(total, metrics.Width("HANGARS", 9f, false)) + GaugeGap;
                any = true;
            }
            if (label.Warheads.HasValue)
            {
                var count = label.Warheads.Value.ToString();
                var total = WarheadsWidth(label);
                Gauge(panel, "WARHEADS", total, ref x, ref top, width);
                panel.Box(x, top + 15f, 12f, 12f, Palette.Warhead, Sprites.Icon(Glyph.Warhead));
                panel.Text(count, x + 15f, top + 15f, total - 15f, 12f, 11f, Palette.Ink, true);
                x += Mathf.Max(total, metrics.Width("WARHEADS", 9f, false)) + GaugeGap;
                any = true;
            }
            if (label.Contest != null)
            {
                var percent = label.Contest.OwnerPercent + "%";
                var total = ControlWidth(label);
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
            var headingWidth = metrics.Width(heading, 9f, false);
            // As in GaugeWidths, which the card's width comes from.
            if (x > Left && x + Mathf.Max(needed, headingWidth) > width - Left)
            {
                x = Left;
                top += 33f;
            }
            panel.Text(heading, x, top, headingWidth, 11f, 9f, Palette.Muted, false);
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
