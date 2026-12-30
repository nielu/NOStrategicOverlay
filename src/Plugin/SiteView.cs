using System.Collections.Generic;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using MapObstacle = NOStrategicOverlay.Core.Obstacle;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The objects of one site. Each root sits at the site and counteracts the map zoom: one in the icon
    /// layer, one in the tag layer, one in the card layer above both.
    /// </summary>
    internal class SiteView
    {
        /// <summary>Radius of the game's airbase icon in canvas units.</summary>
        private const float RingRadius = 30f;
        private const float BarTop = 31f;

        public SiteLabel Label;
        public string Name;
        public TagState State;
        public readonly RectTransform IconRoot;
        public readonly RectTransform TagRoot;
        public readonly RectTransform CardRoot;
        public readonly Panel Full;
        public readonly Panel Folded;
        public readonly Panel Card;
        public bool UsesCard;
        public bool HasFull;
        public bool HasFolded;

        private readonly Image icon;
        private readonly Image ringBack;
        private readonly Image ringFill;
        private readonly RectTransform marker;
        private readonly Image markerFill;
        private readonly Image markerEdge;
        private readonly Image markerDot;
        private readonly TextMeshProUGUI markerCount;
        private readonly Panel bar;
        private float barTop;

        public SiteView(string key, Transform icons, Transform tags, Transform cards, TextMetrics metrics)
        {
            IconRoot = Ui.Rect(key, icons);
            TagRoot = Ui.Rect(key, tags);
            CardRoot = Ui.Rect(key, cards);

            icon = Ui.Image("icon", IconRoot);
            ringBack = Ui.Image("ring", IconRoot);
            ringFill = Ui.Image("ring share", IconRoot);
            foreach (var ring in new[] { ringBack, ringFill })
            {
                ring.sprite = Sprites.Ring;
                ring.rectTransform.sizeDelta = Vector2.one * (2f * RingRadius);
            }
            ringFill.type = Image.Type.Filled;
            ringFill.fillMethod = Image.FillMethod.Radial360;
            ringFill.fillOrigin = (int)Image.Origin360.Top;
            ringFill.fillClockwise = true;

            marker = Ui.Rect("marker", TagRoot);
            markerFill = Ui.Image("fill", marker);
            markerEdge = Ui.Image("edge", marker);
            markerDot = Ui.Image("dot", marker);
            markerCount = metrics.Create("count", marker);
            markerCount.alignment = TextAlignmentOptions.Center;
            markerCount.fontStyle = FontStyles.Bold;
            markerCount.fontSize = 11f;
            markerCount.rectTransform.sizeDelta = new Vector2(24f, 14f);

            bar = new Panel("health", TagRoot, metrics);
            Full = new Panel("tag", TagRoot, metrics);
            Folded = new Panel("folded", TagRoot, metrics);
            Card = new Panel("card", CardRoot, metrics);
        }

        public bool Alive
        {
            get { return IconRoot != null && TagRoot != null && CardRoot != null; }
        }

        public void Destroy()
        {
            foreach (var root in new[] { IconRoot, TagRoot, CardRoot })
            {
                if (root != null)
                    Object.Destroy(root.gameObject);
            }
        }

        /// <summary>The icon the game draws only for friendly bases, and the contested ring.</summary>
        public void PaintIcon(Sprite airbase, Material material, Vector2 size, float scale, bool shown)
        {
            var isBase = Label.Kind == SiteKind.Airbase;
            var own = isBase && Label.Side != Side.Friendly;
            Ui.SetActive(icon, shown && own);
            if (own)
            {
                icon.sprite = airbase;
                // As the game's own icons look.
                icon.material = material;
                icon.rectTransform.sizeDelta = size;
                icon.rectTransform.localScale = Vector3.one * scale;
                icon.color = Palette.Alpha(Palette.Of(Label.Side), Label.LastKnown ? 0.7f : 1f);
            }

            var contest = isBase ? Label.Contest : null;
            Ui.SetActive(ringBack, shown && contest != null);
            Ui.SetActive(ringFill, shown && contest != null);
            if (contest == null)
                return;
            // The capturer of a neutral base is not synced, so its progress has a neutral colour.
            var neutral = Label.Side == Side.Neutral;
            ringBack.color = neutral ? Palette.Alpha(Palette.Neutral, 0.3f) : Palette.Against(Label.Side);
            ringFill.color = neutral ? Color.white : Palette.Of(Label.Side);
            ringFill.fillAmount = neutral ? contest.CaptureProgress : contest.OwnerShare;
        }

        /// <summary>The marker of a site the game does not draw, and the health bar.</summary>
        public void PaintMarker()
        {
            var kind = Label.Kind;
            Ui.SetActive(marker, kind != SiteKind.Airbase);
            if (kind != SiteKind.Airbase)
            {
                var factory = kind == SiteKind.FactorySite;
                var color = factory ? Palette.Of(Label.Side) : Palette.Amber;
                var size = Vector2.one * (factory ? 24f : 17f);
                markerFill.sprite = factory ? Sprites.Hexagon : Sprites.Diamond;
                markerFill.color = Palette.Marker;
                markerFill.rectTransform.sizeDelta = size;
                markerEdge.sprite = factory ? Sprites.HexagonOutline : Sprites.DiamondOutline;
                markerEdge.color = color;
                markerEdge.rectTransform.sizeDelta = size;
                Ui.SetActive(markerDot, !factory);
                markerDot.sprite = Sprites.Dot;
                markerDot.color = color;
                markerDot.rectTransform.sizeDelta = Vector2.one * 4f;
                Ui.SetActive(markerCount, factory);
                markerCount.color = color;
                var count = Label.FactoryCount.ToString();
                if (markerCount.text != count)
                    markerCount.text = count;
            }

            // Whether it is shown is decided in ShowHealthBar, once every icon has its place.
            var health = Label.Health;
            if (health == null || health.Standing >= health.Total)
                return;
            bar.Begin();
            bar.Box(0, 0, 46f, 5f, new Color(0f, 0f, 0f, 0.75f), Sprites.Box(2.5f, false));
            bar.Box(1f, 1f, 44f, 3f, Palette.Lost, Sprites.Box(1.5f, false));
            var damaged = 44f * Mathf.Clamp01(health.StandingFraction + health.RepairableFraction);
            if (damaged >= 1f)
                bar.Box(1f, 1f, damaged, 3f, Palette.Amber, Sprites.Box(1.5f, false));
            var standing = 44f * Mathf.Clamp01(health.StandingFraction);
            if (standing >= 1f)
                bar.Box(1f, 1f, standing, 3f, Palette.Of(Label.Side), Sprites.Box(1.5f, false));
            bar.End(46f, 5f);
        }

        /// <summary>
        /// Places everything below the site. The icon keeps the game's size; the rest grows with the factor.
        /// </summary>
        public void Arrange(float factor)
        {
            var scale = new Vector3(factor, factor, 1f);
            marker.localScale = scale;
            barTop = Label.Kind == SiteKind.Airbase ? BarTop : 12f * factor + 3f;
            var damaged = Label.Health != null && Label.Health.Standing < Label.Health.Total;
            var top = barTop + (damaged ? 6f * factor : 0f);
            Hang(bar, barTop - factor, scale);
            Hang(Full, top, scale);
            Hang(Folded, top, scale);
            Hang(Card, top, scale);
        }

        /// <summary>Where a panel ends up, around a site at the given point with y upwards.</summary>
        public ScreenRect RectOf(Panel panel, Vector2 site, float factor)
        {
            var width = panel.Size.x * factor;
            var height = panel.Size.y * factor;
            var top = site.y + panel.Rect.localPosition.y;
            return new ScreenRect(site.x - width / 2f, top - height, width, height);
        }

        public void ShowHealthBar(string id, Vector2 site, float factor, IList<MapObstacle> obstacles)
        {
            Ui.SetActive(bar.Rect, HealthBar.Shown(Label.Health, id, RectOf(bar, site, factor), obstacles));
        }

        public void Show(TagState state)
        {
            State = state;
            var full = state == TagState.Full && HasFull;
            Ui.SetActive(Card.Rect, full && UsesCard);
            Ui.SetActive(Full.Rect, full && !UsesCard);
            Ui.SetActive(Folded.Rect, state == TagState.Folded && HasFolded);
        }

        public void Pulse(float alpha)
        {
            Pulse(Full, alpha);
            Pulse(Folded, alpha);
            Pulse(Card, alpha);
        }

        private static void Pulse(Panel panel, float alpha)
        {
            for (var i = 0; i < panel.Pulsing.Count; i++)
                panel.Pulsing[i].canvasRenderer.SetAlpha(alpha);
        }

        private static void Hang(Panel panel, float top, Vector3 scale)
        {
            panel.Rect.localPosition = new Vector3(0f, -top, 0f);
            panel.Rect.localScale = scale;
        }
    }
}
