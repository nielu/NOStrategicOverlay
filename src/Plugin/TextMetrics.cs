using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>The overlay's text objects and their widths.</summary>
    internal class TextMetrics
    {
        private readonly Dictionary<KeyValuePair<string, int>, float> widths =
            new Dictionary<KeyValuePair<string, int>, float>();
        private TextMeshProUGUI probe;
        private TMP_FontAsset font;

        public TextMeshProUGUI Create(string name, Transform parent)
        {
            if (font == null)
                font = FindFont();
            var text = Ui.Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.richText = false;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }

        /// <summary>An empty text to measure with; it draws nothing.</summary>
        public void Attach(Transform parent)
        {
            probe = Create("measure", parent);
        }

        public float Width(string value, float size, bool bold)
        {
            var key = new KeyValuePair<string, int>(value, (int)size * 2 + (bold ? 1 : 0));
            float width;
            if (widths.TryGetValue(key, out width))
                return width;
            Prepare(size, bold, TextWrappingModes.NoWrap);
            width = Mathf.Ceil(probe.GetPreferredValues(value).x);
            // Countdown texts would otherwise pile up over a long mission.
            if (widths.Count > 4000)
                widths.Clear();
            widths[key] = width;
            return width;
        }

        public float WrappedHeight(string value, float size, float width)
        {
            Prepare(size, false, TextWrappingModes.Normal);
            return Mathf.Ceil(probe.GetPreferredValues(value, width, 0f).y);
        }

        private void Prepare(float size, bool bold, TextWrappingModes wrapping)
        {
            probe.fontSize = size;
            probe.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            probe.textWrappingMode = wrapping;
        }

        private static TMP_FontAsset FindFont()
        {
            // defaultFontAsset throws without a settings asset.
            if (TMP_Settings.instance != null && TMP_Settings.defaultFontAsset != null)
                return TMP_Settings.defaultFontAsset;
            foreach (var text in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (text.font != null)
                    return text.font;
            }
            throw new InvalidOperationException("No TextMeshPro font found, labels cannot be drawn");
        }
    }
}
