using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The CMD button to the right of OBJ on the objective info panel, and its own scrolling panel there: for
    /// each shown side its commander's personality and stance, its intent, what it is doing now and what next.
    /// </summary>
    internal class CommandTab
    {
        private const int Sides = 2;
        private const float RefreshSeconds = 2f;
        private const float RetrySeconds = 10f;

        // Looked up once: Update runs every frame.
        private static readonly FieldInfo MissionButtonField = Field("missionButton");
        private static readonly FieldInfo ObjectiveButtonField = Field("objectiveButton");
        private static readonly FieldInfo ObjectiveTextField = Field("objectiveButtonText");
        private static readonly FieldInfo MissionInfoField = Field("missionInfo");
        private static readonly FieldInfo ObjectiveInfoField = Field("objectiveInfo");

        private class Block
        {
            public LogisticsSection.Row Title;
            public LogisticsSection.Row IntentHeading;
            public LogisticsSection.Row Intent;
            public LogisticsSection.Row Steps;
            public LogisticsSection.Row NowHeading;
            public readonly List<LogisticsSection.Row> Now = new List<LogisticsSection.Row>();
            public LogisticsSection.Row NextHeading;
            public LogisticsSection.Row Next;
        }

        private readonly AdvisorHost advisor;
        private readonly BoardLink link;
        private readonly CommandSection command;
        private readonly ErrorThrottle errors = new ErrorThrottle();
        private readonly List<Block> blocks = new List<Block>();
        private List<ShownBoard> boards = new List<ShownBoard>();
        private ObjectiveInfoList list;
        private Button button;
        private RectTransform panel;
        private RectTransform viewport;
        private RectTransform section;
        private ScrollRect scroller;
        private bool described;
        private float nextRefresh;
        private float retryAt;
        private int shownVersion;
        private BoardView shownView;

        public CommandTab(AdvisorHost advisor, BoardLink link, CommandSection command)
        {
            this.advisor = advisor;
            this.link = link;
            this.command = command;
        }

        /// <summary>Call every frame. Catches its own failures: the other tabs must go on working.</summary>
        public void Update(float now)
        {
            if (now < retryAt)
                return;
            try
            {
                var current = SceneSingleton<ObjectiveInfoList>.i;
                if (current == null)
                    return;
                list = current;
                // MISSION or OBJ has been clicked, or the game has shown one of them.
                if (Showing && (Info(MissionInfoField, "missionInfo").activeSelf
                    || Info(ObjectiveInfoField, "objectiveInfo").activeSelf))
                    panel.gameObject.SetActive(false);
                if (now < nextRefresh && shownVersion == advisor.Version && shownView == link.View)
                    return;
                nextRefresh = now + RefreshSeconds;
                shownVersion = advisor.Version;
                shownView = link.View;
                Refresh();
            }
            catch (Exception e)
            {
                retryAt = now + RetrySeconds;
                Report(e);
                Remove();
            }
        }

        private bool Showing { get { return panel != null && panel.gameObject.activeSelf; } }

        private void Refresh()
        {
            boards = Plugin.ObjectiveTab.Value
                ? command.Boards().Where(b => b.View.Brief != null).ToList() : new List<ShownBoard>();
            if (boards.Count == 0)
            {
                if (Showing)
                    Leave();
                if (button != null)
                    button.gameObject.SetActive(false);
                return;
            }
            // Unity destroys both together with the game's panel (new mission).
            if (button == null || panel == null)
                Build();
            button.gameObject.SetActive(true);
            if (Showing)
                Fill();
        }

        private void Show()
        {
            try
            {
                if (boards.Count == 0 || panel == null)
                    return;
                var mission = Info(MissionInfoField, "missionInfo");
                var objective = Info(ObjectiveInfoField, "objectiveInfo");
                mission.SetActive(false);
                panel.gameObject.SetActive(true);
                Fill();
                // Laid out only while active.
                objective.SetActive(true);
                Canvas.ForceUpdateCanvases();
                Place((RectTransform)objective.transform);
                objective.SetActive(false);
            }
            catch (Exception e)
            {
                Report(e);
                Remove();
            }
        }

        /// <summary>Back to the game's own first tab.</summary>
        private void Leave()
        {
            panel.gameObject.SetActive(false);
            list.ShowMissionInfo();
        }

        /// <summary>
        /// Puts the view where the OBJ tab has its rows, at the same scale, and scrolls it to the top.
        /// </summary>
        private void Place(RectTransform objective)
        {
            var container = LogisticsSection.Container(list);
            var scroll = container.GetComponentsInParent<ScrollRect>(true)
                .FirstOrDefault(s => s.transform.IsChildOf(objective));
            var area = scroll == null ? container
                : scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
            var corners = new Vector3[4];
            area.GetWorldCorners(corners);
            var top = panel.InverseTransformPoint((corners[1] + corners[2]) * 0.5f);
            // Without a view of its own the OBJ tab's rows may run to the bottom of the tab.
            var bottom = scroll == null ? panel.rect.yMin : panel.InverseTransformPoint(corners[0]).y;
            viewport.sizeDelta = new Vector2(panel.rect.width, Mathf.Max(0f, top.y - bottom));
            viewport.localPosition = new Vector3(top.x, top.y, 0f);
            if (scroll != null)
                scroller.scrollSensitivity = scroll.scrollSensitivity;
            section.anchoredPosition = Vector2.zero;
            var scale = container.lossyScale;
            var own = panel.lossyScale;
            if (own.x != 0f && own.y != 0f)
                section.localScale = new Vector3(scale.x / own.x, scale.y / own.y, 1f);
        }

        private void Fill()
        {
            for (var s = 0; s < blocks.Count; s++)
            {
                var block = blocks[s];
                var board = s < boards.Count ? boards[s] : null;
                var brief = board == null ? null : board.View.Brief;
                Set(block.Title, brief == null ? null : board.Title + BriefDisplay.Title(brief, board.View.Stance));
                var intent = brief == null ? null : brief.Intent;
                Set(block.IntentHeading, intent == null ? null : "INTENT");
                Set(block.Intent, intent, intent == null ? null : BriefDisplay.Aim(intent.Kind), "");
                Set(block.Steps, intent == null || brief.Steps.Count == 0 ? null : BriefDisplay.Steps(brief));
                Set(block.NowHeading, brief == null || brief.Now.Count == 0 ? null : "NOW");
                for (var i = 0; i < block.Now.Count; i++)
                {
                    var line = brief != null && i < brief.Now.Count ? brief.Now[i] : null;
                    Set(block.Now[i], line, line == null ? null : BriefDisplay.Label(line),
                        line == null ? null : BriefDisplay.Detail(line));
                }
                var next = brief == null ? null : brief.Next;
                Set(block.NextHeading, next == null ? null : "NEXT");
                Set(block.Next, next, next == null ? null : BriefDisplay.Aim(next.Kind), "");
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(section);
        }

        /// <summary>A row of one text, hidden without one.</summary>
        private static void Set(LogisticsSection.Row row, string text)
        {
            row.Object.SetActive(text != null);
            row.Name.text = text ?? "";
        }

        private static void Set(LogisticsSection.Row row, BriefLine line, string label, string detail)
        {
            row.Object.SetActive(line != null);
            if (line == null)
                return;
            row.Name.text = label;
            row.Pos.text = CommandSection.Where(line.Name, line.TargetId, line.Position);
            row.Dist.text = detail;
            row.Target = new GlobalPosition(line.Position.X, 0f, line.Position.Z);
        }

        private void Build()
        {
            Remove();
            var mission = Read<Button>(MissionButtonField, "missionButton");
            var objective = Read<Button>(ObjectiveButtonField, "objectiveButton");
            var info = (RectTransform)Info(ObjectiveInfoField, "objectiveInfo").transform;
            Describe(mission, objective, info);
            try
            {
                BuildButton(mission, objective);
                BuildPanel(info);
            }
            catch
            {
                Remove();
                throw;
            }
        }

        private void BuildButton(Button mission, Button objective)
        {
            var original = objective.transform;
            var created = UnityEngine.Object.Instantiate(objective.gameObject, original.parent);
            created.name = "[NOStrategicOverlay] CMD button";
            button = created.GetComponent<Button>();
            // The listeners set in the editor would show the OBJ tab; a new event has none.
            foreach (var copied in created.GetComponentsInChildren<Button>(true))
                copied.onClick = new Button.ButtonClickedEvent();
            foreach (var trigger in created.GetComponentsInChildren<EventTrigger>(true))
                UnityEngine.Object.DestroyImmediate(trigger);
            button.onClick.AddListener(Show);

            var text = Counterpart(Read<TMP_Text>(ObjectiveTextField, "objectiveButtonText"), original, created);
            if (text != null)
                text.text = "CMD";

            if (original.parent.GetComponent<LayoutGroup>() != null)
                created.transform.SetSiblingIndex(original.GetSiblingIndex() + 1);
            else
                created.transform.position = original.position + (original.position - mission.transform.position);
        }

        /// <summary>The copy's own label: at the same place below the button as the original's.</summary>
        private static TMP_Text Counterpart(TMP_Text text, Transform original, GameObject copy)
        {
            var path = new Stack<int>();
            var at = text.transform;
            while (at != null && at != original)
            {
                path.Push(at.GetSiblingIndex());
                at = at.parent;
            }
            if (at == null)
                return copy.GetComponentInChildren<TMP_Text>(true);
            var found = copy.transform;
            foreach (var index in path)
                found = found.GetChild(index);
            return found.GetComponent<TMP_Text>();
        }

        private void BuildPanel(RectTransform info)
        {
            var created = new GameObject("[NOStrategicOverlay] CMD panel", typeof(RectTransform));
            created.layer = info.gameObject.layer;
            panel = (RectTransform)created.transform;
            created.SetActive(false);
            panel.SetParent(info.parent, false);
            panel.anchorMin = info.anchorMin;
            panel.anchorMax = info.anchorMax;
            panel.pivot = info.pivot;
            panel.sizeDelta = info.sizeDelta;
            panel.anchoredPosition3D = info.anchoredPosition3D;
            panel.localScale = info.localScale;
            panel.SetSiblingIndex(info.GetSiblingIndex() + 1);
            var background = info.GetComponent<Image>();
            if (background != null)
            {
                var copy = created.AddComponent<Image>();
                copy.sprite = background.sprite;
                copy.type = background.type;
                copy.color = background.color;
                copy.material = background.material;
                // The game's is a frame only.
                copy.fillCenter = background.fillCenter;
                copy.pixelsPerUnitMultiplier = background.pixelsPerUnitMultiplier;
            }

            var prefab = LogisticsSection.RowPrefab(list);
            BuildViewport();
            section = LogisticsSection.CreateSection("[NOStrategicOverlay] brief", viewport);
            section.anchorMin = section.anchorMax = section.pivot = new Vector2(0.5f, 1f);
            scroller.content = section;
            for (var s = 0; s < Sides; s++)
            {
                var block = new Block
                {
                    Title = LogisticsSection.CreateTitle(prefab, section),
                    IntentHeading = LogisticsSection.CreateTitle(prefab, section),
                    Intent = CreateRow(prefab),
                    Steps = LogisticsSection.CreateTitle(prefab, section),
                    NowHeading = LogisticsSection.CreateTitle(prefab, section)
                };
                for (var i = 0; i < CommanderBrief.MaxNow; i++)
                    block.Now.Add(CreateRow(prefab));
                block.NextHeading = LogisticsSection.CreateTitle(prefab, section);
                block.Next = CreateRow(prefab);
                blocks.Add(block);
            }
        }

        /// <summary>What does not fit in the panel is cut off and scrolled to.</summary>
        private void BuildViewport()
        {
            var created = new GameObject(
                "[NOStrategicOverlay] CMD view", typeof(RectTransform), typeof(RectMask2D), typeof(Image),
                typeof(ScrollRect));
            created.layer = panel.gameObject.layer;
            viewport = (RectTransform)created.transform;
            viewport.SetParent(panel, false);
            viewport.pivot = new Vector2(0.5f, 1f);
            // Unseen, but it takes the scroll wheel and drags between the rows.
            created.GetComponent<Image>().color = Color.clear;
            scroller = created.GetComponent<ScrollRect>();
            scroller.viewport = viewport;
            scroller.horizontal = false;
            scroller.movementType = ScrollRect.MovementType.Clamped;
            scroller.scrollSensitivity = 20f;
        }

        private LogisticsSection.Row CreateRow(ObjectiveInfoList_Item prefab)
        {
            return LogisticsSection.CreateTargetRow(prefab, section, 150f, 310f, 180f);
        }

        /// <summary>Takes the button and the panel away, leaving the game's own tabs as they were.</summary>
        private void Remove()
        {
            try
            {
                if (Showing && list != null)
                    Leave();
                if (button != null)
                    UnityEngine.Object.Destroy(button.gameObject);
                if (panel != null)
                    UnityEngine.Object.Destroy(panel.gameObject);
            }
            catch (Exception e)
            {
                Report(e);
            }
            button = null;
            panel = null;
            viewport = null;
            section = null;
            scroller = null;
            blocks.Clear();
        }

        /// <summary>The prefab cannot be seen in the code, so what was found is logged once.</summary>
        private void Describe(Button mission, Button objective, RectTransform info)
        {
            if (described)
                return;
            described = true;
            var container = LogisticsSection.Container(list);
            Plugin.Log.LogInfo("CMD tab: buttons' parent " + Layout(objective.transform.parent)
                + ", layout group: " + (objective.transform.parent.GetComponent<LayoutGroup>() != null)
                + "; MISSION " + Layout(mission.transform) + Listeners(mission)
                + "; OBJ " + Layout(objective.transform) + Listeners(objective)
                + "; OBJ tab " + Layout(info) + " in " + Layout(info.parent)
                + "; container " + Layout(container));
        }

        private static string Layout(Transform on)
        {
            var rect = on as RectTransform;
            return on.name + " [" + string.Join(" ", on.GetComponents<Component>().Select(c => c.GetType().Name))
                + "] at " + on.localPosition
                + (rect == null ? "" : " size " + rect.rect.size + " anchors " + rect.anchorMin + " "
                    + rect.anchorMax + " pivot " + rect.pivot);
        }

        private static string Listeners(Button on)
        {
            var calls = new List<string>();
            for (var i = 0; i < on.onClick.GetPersistentEventCount(); i++)
            {
                var target = on.onClick.GetPersistentTarget(i);
                calls.Add((target == null ? "?" : target.name) + "." + on.onClick.GetPersistentMethodName(i));
            }
            return ", on click " + string.Join(" ", calls.ToArray());
        }

        private static FieldInfo Field(string name)
        {
            return AccessTools.Field(typeof(ObjectiveInfoList), name);
        }

        private GameObject Info(FieldInfo field, string name)
        {
            return Read<GameObject>(field, name);
        }

        private T Read<T>(FieldInfo field, string name) where T : class
        {
            return LogisticsSection.Read<T>(field, list, name);
        }

        private void Report(Exception e)
        {
            if (errors.ShouldLog(e.Message, Time.unscaledTime))
                Plugin.Log.LogError("CMD tab: " + e);
        }
    }
}
