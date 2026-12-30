using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Paints a tag of one line, or two when it would be too wide.</summary>
    internal class TagPainter
    {
        private const float StackWidth = 240f;
        private const float ChipHeight = 14f;

        private readonly TextMetrics metrics;

        public TagPainter(TextMetrics metrics)
        {
            this.metrics = metrics;
        }

        public void Paint(Panel panel, TagModel tag, SiteLabel label, bool far, bool folded)
        {
            var small = far || folded;
            var height = small ? 17f : 20f;
            var padding = small ? 3f : 6f;
            var gap = folded ? 4f : far ? 5f : 7f;
            var head = RowWidth(tag.Head, label, tag.Pips, gap);
            var tail = RowWidth(tag.Tail, label, tag.Pips, gap);
            var both = tag.Head.Count > 0 && tag.Tail.Count > 0;
            var width = head + tail + (both ? gap : 0) + 2 * padding;
            var stacked = both && width > StackWidth;
            if (stacked)
            {
                width = Mathf.Max(head, tail) + 2 * padding;
                height = 2 * ChipHeight + 10f;
            }

            panel.Begin();
            panel.Box(0, 0, width, height, Palette.Plate, Sprites.Box(4f, false));
            panel.Box(0, 0, width, height,
                Palette.Alpha(Palette.Of(label.Side), far ? 0.34f : 0.58f), Sprites.Box(4f, true));
            var y = stacked ? 3f : (height - ChipHeight) / 2f;
            var x = Row(panel, tag.Head, label, tag.Pips, padding, y, gap);
            if (stacked)
            {
                x = padding;
                y += ChipHeight + 4f;
            }
            Row(panel, tag.Tail, label, tag.Pips, x, y, gap);
            panel.End(width, height);
        }

        /// <summary>A chip on the panel; returns its width.</summary>
        public float DrawChip(Panel panel, Chip chip, bool pip, float x, float y)
        {
            var width = ChipWidth(chip, pip);
            var back = chip.Style == ChipStyle.Request ? Palette.Amber
                : chip.Style == ChipStyle.Defend ? Palette.Enemy
                : chip.Style == ChipStyle.Capture ? Palette.CaptureBack
                : chip.Style == ChipStyle.Command ? Palette.CommandBack : Palette.ObjectiveBack;
            var text = chip.Style == ChipStyle.Request ? Palette.OnAmber : Color.white;
            var plate = panel.Box(x, y, width, ChipHeight, back, Sprites.Box(3f, false));
            if (chip.Style == ChipStyle.Defend)
                panel.Pulsing.Add(plate);
            if (chip.Style == ChipStyle.Capture || chip.Style == ChipStyle.Objective)
            {
                var capture = chip.Style == ChipStyle.Capture;
                var filled = width * Mathf.Clamp01(chip.Progress);
                if (filled >= 1f)
                {
                    panel.Box(x, y, filled, ChipHeight,
                        capture ? Palette.CaptureFill : Palette.ObjectiveFill, Sprites.Box(3f, false));
                }
                panel.Box(x, y, width, ChipHeight,
                    capture ? Palette.Friendly : Palette.Gold, Sprites.Box(3f, true));
            }

            var cursor = x + 4f;
            panel.Box(cursor, y + 2f, 10f, 10f,
                chip.Style == ChipStyle.Objective ? Palette.Gold : text, Sprites.Icon(chip.Icon));
            cursor += 10f;
            if (!pip)
                cursor = ChipText(panel, chip.Word, cursor, y, text);
            if (chip.Value.Length > 0)
                ChipText(panel, chip.Value, cursor, y, text);
            return width;
        }

        public float ChipWidth(Chip chip, bool pip)
        {
            var width = 4f + 10f + 4f;
            if (!pip)
                width += 3f + metrics.Width(chip.Word, 10f, true);
            if (chip.Value.Length > 0)
                width += 3f + metrics.Width(chip.Value, 10f, true);
            return width;
        }

        private float ChipText(Panel panel, string value, float x, float y, Color color)
        {
            var width = metrics.Width(value, 10f, true);
            panel.Text(value, x + 3f, y, width, ChipHeight, 10f, color, true);
            return x + 3f + width;
        }

        private float RowWidth(List<Token> tokens, SiteLabel label, bool pips, float gap)
        {
            var width = 0f;
            foreach (var token in tokens)
                width += TokenWidth(token, label, pips) + gap;
            return tokens.Count > 0 ? width - gap : 0f;
        }

        /// <summary>Returns where the next item of the line would go.</summary>
        private float Row(Panel panel, List<Token> tokens, SiteLabel label, bool pips, float x, float y, float gap)
        {
            foreach (var token in tokens)
            {
                DrawToken(panel, token, label, pips, x, y);
                x += TokenWidth(token, label, pips) + gap;
            }
            return x;
        }

        private float TokenWidth(Token token, SiteLabel label, bool pips)
        {
            switch (token.Kind)
            {
                case TokenKind.Chip:
                    return ChipWidth(token.Chip, pips);
                case TokenKind.Name:
                    return metrics.Width(NameText(token, label), NameSize(label), true);
                case TokenKind.Note:
                    return metrics.Width(token.Text, 10f, false);
                case TokenKind.Stat:
                    return 12f + 3f + metrics.Width(token.Text, 11f, true);
                case TokenKind.Next:
                    return metrics.Width(token.Text, 11f, false) + 4f + metrics.Width(token.Value, 11f, true);
                default:
                    return metrics.Width(token.Text, 11f, true);
            }
        }

        private void DrawToken(Panel panel, Token token, SiteLabel label, bool pips, float x, float y)
        {
            var width = TokenWidth(token, label, pips);
            switch (token.Kind)
            {
                case TokenKind.Chip:
                    DrawChip(panel, token.Chip, pips, x, y);
                    break;
                case TokenKind.Name:
                    panel.Text(NameText(token, label), x, y, width, ChipHeight, NameSize(label),
                        Palette.Of(label.Side), true);
                    break;
                case TokenKind.Note:
                    panel.Text(token.Text, x, y, width, ChipHeight, 10f, Palette.Muted, false);
                    break;
                case TokenKind.Stat:
                    var icon = token.Warn ? Palette.Amber
                        : token.Icon == Glyph.Warhead ? Palette.Warhead : Palette.Muted;
                    panel.Box(x, y + 1f, 12f, 12f, icon, Sprites.Icon(token.Icon));
                    panel.Text(token.Text, x + 15f, y, width - 15f, ChipHeight, 11f,
                        token.Warn ? Palette.Amber : Palette.Ink, true);
                    break;
                case TokenKind.Next:
                    var product = metrics.Width(token.Text, 11f, false);
                    panel.Text(token.Text, x, y, product, ChipHeight, 11f, Palette.Muted, false);
                    panel.Text(token.Value, x + product + 4f, y, width - product - 4f, ChipHeight, 11f,
                        Palette.Ink, true);
                    break;
                default:
                    panel.Text(token.Text, x, y, width, ChipHeight, 11f, Palette.Amber, true);
                    break;
            }
        }

        private static float NameSize(SiteLabel label)
        {
            return label.Kind == SiteKind.Airbase ? 11f : 10f;
        }

        private static string NameText(Token token, SiteLabel label)
        {
            return label.Kind == SiteKind.Airbase ? token.Text : TagContent.Heading(label.Name, token.Text);
        }
    }
}
