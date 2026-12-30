using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>Creates the overlay's objects. None of them takes mouse input.</summary>
    internal static class Ui
    {
        public static RectTransform Rect(string name, Transform parent)
        {
            var created = new GameObject(name, typeof(RectTransform));
            created.layer = parent.gameObject.layer;
            var rect = (RectTransform)created.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = Vector2.zero;
            rect.localPosition = Vector3.zero;
            return rect;
        }

        public static Image Image(string name, Transform parent)
        {
            var image = Rect(name, parent).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        public static void SetActive(Component component, bool active)
        {
            if (component.gameObject.activeSelf != active)
                component.gameObject.SetActive(active);
        }
    }
}
