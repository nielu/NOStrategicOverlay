using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>
    /// A collapsible list of the friendly requests below the mission objectives in the OBJ tab. Rows are
    /// copies of the game's objective row, without its components that react to the game.
    /// </summary>
    internal class LogisticsSection
    {
        private const int MaxRows = 10;
        // The width of an objective entry.
        private const float Width = 420f;

        // Looked up once: Update runs every frame.
        private static readonly FieldInfo PanelField = AccessTools.Field(typeof(ObjectiveInfoList), "objectiveInfo");
        private static readonly FieldInfo ContainerField = AccessTools.Field(typeof(ObjectiveInfoList), "container");
        private static readonly FieldInfo EntryPrefabField =
            AccessTools.Field(typeof(ObjectiveInfoList), "objectivePrefab");
        private static readonly FieldInfo ItemPrefabField =
            AccessTools.Field(typeof(ObjectiveInfoList_ObjEntry), "itemPrefab");

        private class Row
        {
            public GameObject Object;
            public TMP_Text Name;
            public TMP_Text Pos;
            public TMP_Text Dist;
            public Button Button;
            public GlobalPosition Target;
        }

        private RectTransform root;
        private Row header;
        private Row more;
        private readonly List<Row> rows = new List<Row>();
        private bool collapsed;
        private bool described;
        private float nextRefresh;

        /// <summary>Call every frame; reads the game only while the OBJ tab is on screen.</summary>
        public void Update(float now)
        {
            var list = SceneSingleton<ObjectiveInfoList>.i;
            if (list == null || !Plugin.ObjectiveTab.Value)
            {
                Hide();
                nextRefresh = 0f;
                return;
            }
            var panel = Read<GameObject>(PanelField, list, "objectiveInfo");
            if (!panel.activeInHierarchy)
            {
                // Refreshed as soon as it opens again.
                nextRefresh = 0f;
                return;
            }
            if (now < nextRefresh)
                return;
            nextRefresh = now + Math.Max(0.5f, Plugin.RefreshSeconds.Value);
            Refresh(list);
        }

        private void Refresh(ObjectiveInfoList list)
        {
            var container = (RectTransform)Read<Transform>(ContainerField, list, "container");
            var map = SceneSingleton<DynamicMap>.i;
            WorldSnapshot world;
            if (map == null || !GameReader.TryRead(out world))
            {
                Hide();
                return;
            }
            var requests = OverlayBuilder.Requests(world, new OverlayOptions
            {
                ClusterDistance = Plugin.ClusterDistance.Value
            });
            if (requests.Count == 0)
            {
                Hide();
                return;
            }

            var hud = SceneSingleton<CombatHUD>.i;
            MapPoint? from = null;
            if (hud != null && hud.aircraft != null)
            {
                var position = hud.aircraft.GlobalPosition();
                from = new MapPoint(position.x, position.z);
            }
            var logistics = LogisticsList.Arrange(requests, from, MaxRows);

            // Unity destroys the section together with the panel (new mission).
            if (root == null || root.parent != container)
                Build(list, container);
            root.gameObject.SetActive(true);
            // Below the objectives, including the ones added since.
            root.SetAsLastSibling();

            header.Name.text = "LOGISTICS (" + requests.Count + ") " + (collapsed ? "[+]" : "[-]");
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var shown = !collapsed && i < logistics.Rows.Count;
                row.Object.SetActive(shown);
                if (!shown)
                    continue;
                var entry = logistics.Rows[i];
                row.Name.text = LogisticsList.Text(entry.Request);
                row.Pos.text = entry.Request.SiteName;
                row.Dist.text = entry.Distance.HasValue ? UnitConverter.DistanceReading(entry.Distance.Value) : "-";
                row.Target = new GlobalPosition(entry.Request.Position.X, 0f, entry.Request.Position.Z);
            }
            more.Object.SetActive(!collapsed && logistics.More > 0);
            more.Name.text = "+" + logistics.More + " more";
            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
        }

        private void Hide()
        {
            if (root != null && root.gameObject.activeSelf)
                root.gameObject.SetActive(false);
        }

        private void Build(ObjectiveInfoList list, RectTransform container)
        {
            if (root != null)
                UnityEngine.Object.Destroy(root.gameObject);
            rows.Clear();

            var entry = Read<GameObject>(EntryPrefabField, list, "objectivePrefab").GetComponent<ObjectiveInfoList_ObjEntry>();
            var prefab = Read<ObjectiveInfoList_Item>(ItemPrefabField, entry, "itemPrefab");
            Describe(container, prefab);

            var created = new GameObject("[NOStrategicOverlay] logistics", typeof(RectTransform));
            created.layer = container.gameObject.layer;
            var section = (RectTransform)created.transform;
            section.SetParent(container, false);
            section.sizeDelta = new Vector2(Width, 0f);
            var layout = created.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.spacing = 2f;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            created.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            try
            {
                header = CreateTitle(prefab, section);
                header.Button.onClick.AddListener(() =>
                {
                    collapsed = !collapsed;
                    nextRefresh = 0f;
                });
                for (var i = 0; i < MaxRows; i++)
                    rows.Add(CreateRequestRow(prefab, section));
                more = CreateTitle(prefab, section);
            }
            catch
            {
                UnityEngine.Object.Destroy(created);
                throw;
            }
            root = section;
        }

        private static Row CreateRequestRow(ObjectiveInfoList_Item prefab, Transform parent)
        {
            var row = CreateRow(prefab, parent);
            // Text is rendered at half size: these add up to the 640 units of the game's three columns.
            SetColumn(row.Name, 170f);
            SetColumn(row.Pos, 310f);
            SetColumn(row.Dist, 160f);
            row.Button.onClick.AddListener(() =>
            {
                var map = SceneSingleton<DynamicMap>.i;
                if (map != null)
                    map.SetMapTarget(row.Target);
            });
            return row;
        }

        /// <summary>A row with a single text, used for the header and for "+N more".</summary>
        private static Row CreateTitle(ObjectiveInfoList_Item prefab, Transform parent)
        {
            var row = CreateRow(prefab, parent);
            SetColumn(row.Name, 640f);
            row.Pos.gameObject.SetActive(false);
            row.Dist.gameObject.SetActive(false);
            return row;
        }

        private static Row CreateRow(ObjectiveInfoList_Item prefab, Transform parent)
        {
            var item = UnityEngine.Object.Instantiate(prefab, parent);
            var created = item.gameObject;
            var row = new Row { Object = created, Name = item.OBJ_Name, Pos = item.OBJ_Pos, Dist = item.OBJ_Dist };
            UnityEngine.Object.DestroyImmediate(item);
            // The prefab's buttons call the removed component through listeners set in the editor, which
            // cannot be removed at run time. The buttons are replaced instead.
            var old = created.GetComponent<Button>();
            if (old != null)
                UnityEngine.Object.DestroyImmediate(old);
            foreach (var child in created.GetComponentsInChildren<Button>(true))
                UnityEngine.Object.DestroyImmediate(child.gameObject);
            row.Button = created.AddComponent<Button>();
            row.Button.transition = Selectable.Transition.None;
            row.Button.targetGraphic = created.GetComponent<Graphic>();
            foreach (var text in new[] { row.Name, row.Pos, row.Dist })
                text.richText = false;
            created.SetActive(true);
            return row;
        }

        private static void SetColumn(TMP_Text text, float width)
        {
            text.rectTransform.sizeDelta = new Vector2(width, text.rectTransform.sizeDelta.y);
            ObjectiveRowPatch.Fit(text);
        }

        /// <summary>The prefabs cannot be seen in the code, so what was found is logged once.</summary>
        private void Describe(RectTransform container, ObjectiveInfoList_Item prefab)
        {
            if (described)
                return;
            described = true;
            Plugin.Log.LogInfo("OBJ tab: container " + container.name + " [" + Components(container)
                + "], scrolls: " + (container.GetComponentInParent<ScrollRect>() != null)
                + "; row " + prefab.name + " [" + Components(prefab.transform) + "], children "
                + string.Join(", ", prefab.transform.Cast<Transform>().Select(c => c.name)));
        }

        private static string Components(Component on)
        {
            return string.Join(" ", on.GetComponents<Component>().Select(c => c.GetType().Name));
        }

        private static T Read<T>(FieldInfo field, object owner, string name) where T : class
        {
            var value = field == null ? null : field.GetValue(owner) as T;
            // Unity's destroyed and unset references only compare equal to null as UnityEngine.Object.
            if (value == null || (value as UnityEngine.Object) == null)
                throw new InvalidOperationException(owner.GetType().Name + "." + name + " not found");
            return value;
        }
    }
}
