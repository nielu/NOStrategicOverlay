using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>
    /// A box that is repainted from scratch, reusing its objects. Coordinates are canvas units from its top
    /// left corner, y downwards. Its pivot is the middle of the top edge.
    /// </summary>
    internal class Panel
    {
        public readonly RectTransform Rect;
        public Vector2 Size { get; private set; }
        /// <summary>Graphics that blink.</summary>
        public readonly List<Graphic> Pulsing = new List<Graphic>();

        private readonly RectTransform shapes;
        private readonly RectTransform texts;
        private readonly TextMetrics metrics;
        private readonly List<Image> images = new List<Image>();
        private readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>();
        private int imageCount;
        private int labelCount;

        public Panel(string name, Transform parent, TextMetrics metrics)
        {
            this.metrics = metrics;
            Rect = Ui.Rect(name, parent);
            Rect.pivot = new Vector2(0.5f, 1f);
            // Texts in their own container, so that they are above every shape.
            shapes = Stretched("shapes");
            texts = Stretched("texts");
        }

        public void Begin()
        {
            // Objects created under an inactive parent are not initialised until it is shown.
            Ui.SetActive(Rect, true);
            imageCount = 0;
            labelCount = 0;
            Pulsing.Clear();
        }

        public void End(float width, float height)
        {
            for (var i = imageCount; i < images.Count; i++)
                Ui.SetActive(images[i], false);
            for (var i = labelCount; i < labels.Count; i++)
                Ui.SetActive(labels[i], false);
            Size = new Vector2(width, height);
            Rect.sizeDelta = Size;
        }

        /// <summary>Without a sprite a plain rectangle.</summary>
        public Image Box(float x, float y, float width, float height, Color color, Sprite sprite = null)
        {
            if (imageCount == images.Count)
                images.Add(Ui.Image("shape", shapes));
            var image = images[imageCount++];
            Ui.SetActive(image, true);
            image.sprite = sprite;
            image.type = sprite != null && sprite.border.x > 0 ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.canvasRenderer.SetAlpha(1f);
            Place(image.rectTransform, x, y, width, height);
            return image;
        }

        /// <summary>One line, centred on the middle of the box.</summary>
        public TextMeshProUGUI Text(string value, float x, float y, float width, float height, float size, Color color,
            bool bold, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            if (labelCount == labels.Count)
                labels.Add(metrics.Create("text", texts));
            var label = labels[labelCount++];
            Ui.SetActive(label, true);
            label.fontSize = size;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.color = color;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.canvasRenderer.SetAlpha(1f);
            if (label.text != value)
                label.text = value;
            Place(label.rectTransform, x, y, width, height);
            return label;
        }

        private RectTransform Stretched(string name)
        {
            var rect = Ui.Rect(name, Rect);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            var corner = new Vector2(0f, 1f);
            rect.anchorMin = corner;
            rect.anchorMax = corner;
            rect.pivot = corner;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
