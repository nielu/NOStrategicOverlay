using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;
using UnityEngine.UI;
// The game has a class of the same name.
using MapObstacle = NOStrategicOverlay.Core.Obstacle;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Draws the sites on the full-screen map. The layer is a child of the map image, above the airbase
    /// layer and below the info layer with the game's tooltip, in the same coordinates as the icon layer.
    /// Panning moves it with the map; only zoom, data and settings make it lay out again.
    /// </summary>
    internal class LabelRenderer
    {
        /// <summary>The scale the game gives its 1 unit airbase icon.</summary>
        private const float IconScale = 50f;
        /// <summary>An objective marker belongs to a site no farther than this, in metres.</summary>
        private const float MarkerOwnerDistance = 2000f;

        private static readonly AccessTools.FieldRef<DynamicMap, GameObject> AirbaseLayer =
            AccessTools.FieldRefAccess<DynamicMap, GameObject>("airbaseLayer");
        private static readonly AccessTools.FieldRef<ObjectiveMarkerManager, List<ObjectiveMarker>> Markers =
            AccessTools.FieldRefAccess<ObjectiveMarkerManager, List<ObjectiveMarker>>("objectiveMarkers");
        private static readonly AccessTools.FieldRef<ObjectiveMarker, Text> MarkerName =
            AccessTools.FieldRefAccess<ObjectiveMarker, Text>("objName");

        private static readonly AccessTools.FieldRef<DynamicMap, Dictionary<Airbase, AirbaseMapIcon>> GameIcons =
            AccessTools.FieldRefAccess<DynamicMap, Dictionary<Airbase, AirbaseMapIcon>>("airbaseIconLookup");
        private static readonly Func<DynamicMap, bool> GameShowsAirbases =
            AccessTools.MethodDelegate<Func<DynamicMap, bool>>(
                AccessTools.Method(typeof(DynamicMap), "ShouldShowAirbase"));

        private readonly Dictionary<string, SiteView> views = new Dictionary<string, SiteView>();
        private readonly List<SiteView> ordered = new List<SiteView>();
        private readonly List<TagBox> boxes = new List<TagBox>();
        private readonly List<MapObstacle> obstacles = new List<MapObstacle>();
        private readonly ZoomThresholds thresholds = new ZoomThresholds();
        private readonly TextMetrics metrics = new TextMetrics();
        private readonly TagPainter tags;
        private readonly CardPainter cards;

        private List<SiteLabel> labels = new List<SiteLabel>();
        private bool dataChanged;
        // Kept so that asking every frame allocates nothing.
        private readonly Func<bool> gameWouldShow;
        private RectTransform root;
        private RectTransform iconContainer;
        private RectTransform tagContainer;
        private RectTransform cardContainer;

        // What the current layout was made for.
        private DetailLevel level;
        private float zoom;
        private float factor;
        private bool icons;

        // The last drawn frame, for the log.
        private bool logged;
        private float unitsPerKm;
        private float pixelsPerUnit;
        private float canvasScale;

        public LabelRenderer()
        {
            tags = new TagPainter(metrics);
            cards = new CardPainter(metrics, tags);
            gameWouldShow = () => GameShowsAirbases(SceneSingleton<DynamicMap>.i);
        }

        /// <summary>The measurements of the last drawn frame, for tuning the settings.</summary>
        public string ViewInfo
        {
            get
            {
                if (!logged && canvasScale == 0f)
                    return "the map has not been opened yet";
                return string.Format(CultureInfo.InvariantCulture,
                    "screen={0}x{1} canvasScale={2:0.###} unitsPerKm={3:0.##} pixelsPerUnit={4:0.###}"
                    + " uiFactor={5:0.###} level={6}",
                    Screen.width, Screen.height, canvasScale, unitsPerKm, pixelsPerUnit, factor, level);
            }
        }

        public void SetLabels(List<SiteLabel> newLabels)
        {
            // Cleared every frame while nothing is shown.
            if (newLabels == labels)
                return;
            labels = newLabels;
            dataChanged = true;
        }

        /// <summary>Call every frame, after the map has handled zoom and pan.</summary>
        public void Draw(bool visible, LabelMode mode)
        {
            if (!DynamicMap.mapMaximized)
                logged = false;
            var map = SceneSingleton<DynamicMap>.i;
            var options = SceneSingleton<MapOptions>.i;
            if (!visible || map == null || map.iconLayer == null || map.mapImage == null || options == null)
            {
                if (root != null)
                    Ui.SetActive(root, false);
                return;
            }
            Attach(map);

            var newZoom = map.mapImage.transform.localScale.x;
            unitsPerKm = map.mapDisplayFactor * 1000f * newZoom;
            var canvas = root.GetComponentInParent<Canvas>().rootCanvas;
            canvasScale = canvas.scaleFactor;
            pixelsPerUnit = PixelsPerUnit(canvas) / newZoom;
            // Measured, so it wavers while panning: that must not lay everything out again.
            var newFactor = UiSize.Settle(factor, UiSize.Factor(pixelsPerUnit, Plugin.LabelScale.Value));
            thresholds.Regional = Plugin.RegionalZoom.Value;
            thresholds.Near = Plugin.NearZoom.Value;
            var newLevel = thresholds.Level(unitsPerKm, newFactor, mode);

            // Something destroyed from outside is made again by Sync.
            for (var i = 0; i < ordered.Count; i++)
                dataChanged |= !ordered[i].Alive;

            var repaint = dataChanged || newLevel != level;
            var arrange = repaint || newZoom != zoom || newFactor != factor;
            var newIcons = OverlayRules.AirbaseIconsShown(options.showAirbaseIcon, GameIcon(map), gameWouldShow);
            arrange |= newIcons != icons;
            level = newLevel;
            zoom = newZoom;
            factor = newFactor;
            icons = newIcons;

            if (repaint)
            {
                // Cleared first, so that a failure is retried on the next refresh and not every frame.
                dataChanged = false;
                Sync(map);
            }
            if (arrange)
                Arrange(map);
            if (!logged)
            {
                logged = true;
                Plugin.Log.LogInfo("Map view: " + ViewInfo);
            }

            var alpha = 0.8f + 0.2f * Mathf.Cos(Time.unscaledTime * (2f * Mathf.PI / 1.2f));
            for (var i = 0; i < ordered.Count; i++)
                ordered[i].Pulse(alpha);
        }

        /// <summary>Whether the game shows its airbase icons; null when it has none.</summary>
        private static bool? GameIcon(DynamicMap map)
        {
            foreach (var icon in GameIcons(map).Values)
            {
                if (icon != null && icon.iconImage != null)
                    return icon.iconImage.enabled;
            }
            return null;
        }

        private void Attach(DynamicMap map)
        {
            var parent = map.mapImage.transform;
            // Unity destroys the layer together with the map (new scene).
            if (root == null || iconContainer == null || tagContainer == null || cardContainer == null)
            {
                if (root != null)
                    UnityEngine.Object.Destroy(root.gameObject);
                views.Clear();
                ordered.Clear();
                root = Ui.Rect("[NOStrategicOverlay] layer", parent);
                // A canvas of its own, so that changes here do not rebuild the game's.
                root.gameObject.AddComponent<Canvas>().additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1;
                iconContainer = Ui.Rect("icons", root);
                tagContainer = Ui.Rect("tags", root);
                cardContainer = Ui.Rect("cards", root);
                metrics.Attach(root);
                dataChanged = true;
            }
            else if (root.parent != parent)
            {
                root.SetParent(parent, false);
            }
            Ui.SetActive(root, true);

            var airbases = AirbaseLayer(map);
            if (airbases == null || airbases.transform.parent != parent)
                return;
            var below = airbases.transform.GetSiblingIndex();
            var index = root.GetSiblingIndex();
            // Moving up from underneath shifts the airbase layer down by one.
            var wanted = index < below ? below : below + 1;
            if (index != wanted)
                root.SetSiblingIndex(wanted);
        }

        /// <summary>
        /// Screen pixels per unit of the layer, measured: it covers the canvas scaler and every scale
        /// between the canvas and the map image.
        /// </summary>
        private float PixelsPerUnit(Canvas canvas)
        {
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var from = RectTransformUtility.WorldToScreenPoint(camera, root.TransformPoint(Vector3.zero));
            var to = RectTransformUtility.WorldToScreenPoint(camera, root.TransformPoint(new Vector3(100f, 0f, 0f)));
            return Vector2.Distance(from, to) / 100f;
        }

        /// <summary>Brings the objects in line with the labels and paints them.</summary>
        private void Sync(DynamicMap map)
        {
            var wanted = new Dictionary<string, SiteLabel>();
            foreach (var label in labels)
                wanted[label.Kind + ":" + label.Id] = label;

            var gone = new List<string>();
            foreach (var entry in views)
            {
                if (!wanted.ContainsKey(entry.Key) || !entry.Value.Alive)
                    gone.Add(entry.Key);
            }
            foreach (var key in gone)
            {
                views[key].Destroy();
                views.Remove(key);
            }

            ordered.Clear();
            boxes.Clear();
            foreach (var entry in wanted)
            {
                SiteView view;
                if (!views.TryGetValue(entry.Key, out view))
                {
                    view = new SiteView(entry.Key, iconContainer, tagContainer, cardContainer, metrics);
                    views.Add(entry.Key, view);
                }
                Paint(map, view, entry.Value);
                ordered.Add(view);
                boxes.Add(new TagBox { Id = entry.Key, Priority = entry.Value.Priority });
            }
        }

        private void Paint(DynamicMap map, SiteView view, SiteLabel label)
        {
            view.Label = label;
            var grid = label.Kind == SiteKind.Airbase || map.gridLabels == null
                ? null
                : map.gridLabels.GetGridPosition(new GlobalPosition(label.Position.X, 0f, label.Position.Z));
            view.Name = TagContent.DisplayName(label.Kind, label.Name, grid);
            view.PaintMarker();

            var far = level == DetailLevel.Far;
            var full = TagContent.Full(label, level, view.Name);
            var folded = TagContent.Folded(label, level, view.Name);
            view.UsesCard = level == DetailLevel.Near && CardContent.HasCard(label);
            view.HasFull = view.UsesCard || !full.Empty;
            view.HasFolded = !folded.Empty;
            if (view.UsesCard)
                cards.Paint(view.Card, label, view.Name);
            else if (view.HasFull)
                tags.Paint(view.Full, full, label, far, false);
            if (view.HasFolded)
                tags.Paint(view.Folded, folded, label, far, level != DetailLevel.Near);
        }

        /// <summary>Positions every site for the current zoom and decides which tags fold.</summary>
        private void Arrange(DynamicMap map)
        {
            var mapFactor = map.mapDisplayFactor;
            var scale = Vector3.one / zoom;
            var prefab = map.airbaseMapIconPrefab.iconImage.rectTransform;
            var iconSize = prefab.sizeDelta;
            var iconRadius = iconSize.x * IconScale / 2f;

            obstacles.Clear();
            for (var i = 0; i < ordered.Count; i++)
            {
                var view = ordered[i];
                var label = view.Label;
                var local = new Vector3(label.Position.X * mapFactor, label.Position.Z * mapFactor, 0f);
                Place(view.IconRoot, local, scale);
                Place(view.TagRoot, local, scale);
                Place(view.CardRoot, local, scale);
                view.PaintIcon(GameAssets.i.airbaseSprite, map.airbaseMapIconPrefab.iconImage.material, iconSize,
                    IconScale, icons);
                view.Arrange(factor);

                // Canvas units on screen, without the pan, which changes nothing between the sites.
                var site = new Vector2(local.x, local.y) * zoom;
                var box = boxes[i];
                box.HasPips = view.HasFolded;
                if (view.HasFull)
                    box.Full = view.RectOf(view.UsesCard ? view.Card : view.Full, site, factor);
                if (view.HasFolded)
                    box.Folded = view.RectOf(view.Folded, site, factor);

                var radius = label.Kind == SiteKind.Airbase ? (icons ? iconRadius : 0f) : 12f * factor;
                if (radius > 0 && !label.GivesWay)
                {
                    obstacles.Add(new MapObstacle
                    {
                        OwnerId = box.Id,
                        Rect = new ScreenRect(site.x - radius, site.y - radius, 2 * radius, 2 * radius)
                    });
                }
            }
            AddMarkers(map);
            for (var i = 0; i < ordered.Count; i++)
            {
                var position = ordered[i].Label.Position;
                var site = new Vector2(position.X, position.Z) * (mapFactor * zoom);
                ordered[i].ShowHealthBar(boxes[i].Id, site, factor, obstacles);
            }

            var visible = new List<TagBox>();
            for (var i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].HasFull)
                    visible.Add(boxes[i]);
            }
            var states = Declutter.Arrange(visible, obstacles);
            for (var i = 0; i < ordered.Count; i++)
            {
                TagState state;
                ordered[i].Show(states.TryGetValue(boxes[i].Id, out state) ? state : TagState.Hidden);
            }
            Stack();
        }

        private static void Place(Transform site, Vector3 position, Vector3 scale)
        {
            site.localPosition = position;
            site.localScale = scale;
            site.localRotation = Quaternion.identity;
        }

        /// <summary>The game's objective markers and their texts, which tags should not cover.</summary>
        private void AddMarkers(DynamicMap map)
        {
            var manager = map.GetComponent<ObjectiveMarkerManager>();
            if (manager == null)
                return;
            foreach (var marker in Markers(manager))
            {
                if (marker == null || !marker.gameObject.activeInHierarchy || marker.markerImg == null
                    || !marker.markerImg.enabled)
                    continue;
                // Marker positions are in the same coordinates as ours.
                var local = (Vector2)marker.transform.localPosition;
                var owner = NearestSite(local / map.mapDisplayFactor);
                var site = local * zoom;
                var size = marker.markerImg.rectTransform.sizeDelta;
                obstacles.Add(new MapObstacle
                {
                    OwnerId = owner,
                    Rect = new ScreenRect(site.x - size.x / 2f, site.y - size.y / 2f, size.x, size.y)
                });

                var text = MarkerName(marker);
                if (text == null || !text.enabled)
                    continue;
                var rect = text.rectTransform;
                var width = text.preferredWidth * rect.localScale.x;
                var height = text.preferredHeight * rect.localScale.y;
                var centre = site + (Vector2)rect.localPosition;
                // Never the owner's to cover.
                obstacles.Add(new MapObstacle
                {
                    Rect = new ScreenRect(centre.x - width / 2f, centre.y - height / 2f, width, height)
                });
            }
        }

        private string NearestSite(Vector2 world)
        {
            string nearest = null;
            var best = MarkerOwnerDistance;
            for (var i = 0; i < ordered.Count; i++)
            {
                var position = ordered[i].Label.Position;
                var distance = Vector2.Distance(world, new Vector2(position.X, position.Z));
                if (distance <= best)
                {
                    best = distance;
                    nearest = boxes[i].Id;
                }
            }
            return nearest;
        }

        /// <summary>The more important a site, the higher it is drawn.</summary>
        private void Stack()
        {
            var order = new List<int>();
            for (var i = 0; i < ordered.Count; i++)
                order.Add(i);
            order.Sort((a, b) =>
            {
                var priority = boxes[a].Priority.CompareTo(boxes[b].Priority);
                return priority != 0 ? priority : string.CompareOrdinal(boxes[b].Id, boxes[a].Id);
            });
            foreach (var i in order)
            {
                ordered[i].TagRoot.SetAsLastSibling();
                ordered[i].CardRoot.SetAsLastSibling();
            }
        }
    }
}
