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
    /// The CMD screen, on the first free button under MIS at the side of the map: for each shown side its
    /// commander's personality and stance, its intent, what it is doing now and what next. The game shows and
    /// hides it as it does its own screens.
    /// </summary>
    internal class CommandTab
    {
        private const int Sides = 2;
        private const float RefreshSeconds = 2f;
        private const float RetrySeconds = 10f;

        // Looked up once: Update runs every frame.
        private static readonly FieldInfo ButtonsField = AccessTools.Field(typeof(VirtualMFD), "rightButtons");
        private static readonly FieldInfo ScreensField = AccessTools.Field(typeof(VirtualMFD), "rightScreens");
        private static readonly FieldInfo MissionButtonField = Field("missionButton");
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
        private VirtualMFD mfd;
        private Button button;
        private MFDScreen screen;
        private int slot;
        /// <summary>What the slot's button said before it was taken.</summary>
        private string unused;
        private RectTransform section;
        private ScrollRect scroller;
        private bool wasOpen;
        private bool logged;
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

        /// <summary>Call every frame. Catches its own failures: the other screens must go on working.</summary>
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
                var open = screen != null && screen.isActive;
                var opened = open && !wasOpen;
                wasOpen = open;
                if (!opened && now < nextRefresh && shownVersion == advisor.Version && shownView == link.View)
                    return;
                nextRefresh = now + RefreshSeconds;
                shownVersion = advisor.Version;
                shownView = link.View;
                Refresh(opened);
            }
            catch (Exception e)
            {
                retryAt = now + RetrySeconds;
                Report(e);
                Remove();
            }
        }

        private void Refresh(bool opened)
        {
            boards = Plugin.ObjectiveTab.Value
                ? command.Boards().Where(b => b.View.Brief != null).ToList() : new List<ShownBoard>();
            if (boards.Count == 0)
            {
                Remove();
                return;
            }
            // Unity destroys the screen with the game's own (new mission).
            if (screen == null)
                Build();
            if (screen == null || !screen.isActive)
                return;
            Fill();
            if (opened)
                scroller.verticalNormalizedPosition = 1f;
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
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)section.parent);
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
            // The MIS screen is on the same object as its list, and is set up once the game's buttons are.
            var mis = list.GetComponent<MFDScreen>();
            if (mis == null || mis.virtualMFD == null || mis.displayPanel == null)
                return;
            var buttons = (List<Button>)ButtonsField.GetValue(mis.virtualMFD);
            var screens = (List<MFDScreen>)ScreensField.GetValue(mis.virtualMFD);
            var free = Enumerable.Range(0, buttons.Count)
                .Where(i => buttons[i] != null && (i >= screens.Count || screens[i] == null))
                // The first one below MIS, else any.
                .OrderBy(i => i > screens.IndexOf(mis) ? 0 : 1).ThenBy(i => i)
                .Select(i => (int?)i).FirstOrDefault();
            if (free == null)
            {
                Once("CMD screen: every button at the side of the map is taken");
                return;
            }

            var label = buttons[free.Value].GetComponentInChildren<TextMeshProUGUI>(true);
            var highlight = buttons[free.Value].transform.Find("Highlight");
            var lit = highlight == null ? null : highlight.GetComponent<Image>();
            if (label == null || lit == null)
                throw new InvalidOperationException("the side button has no label or highlight");

            var root = BuildScreen(mis);
            try
            {
                var panel = BuildPanel(mis, root);
                var created = root.AddComponent<MFDScreen>();
                created.label = label;
                created.highlight = lit;
                created.displayPanel = panel;
                unused = label.text;
                created.Setup(mis.virtualMFD, "CMD");
                root.SetActive(true);
                // Closed as the game closes its own: out of the way, to the right.
                created.CloseScreen(Screen.width * Vector3.right);

                while (screens.Count <= free.Value)
                    screens.Add(null);
                screens[free.Value] = created;
                mfd = mis.virtualMFD;
                slot = free.Value;
                button = buttons[slot];
                button.enabled = true;
                screen = created;
            }
            catch
            {
                UnityEngine.Object.Destroy(root);
                blocks.Clear();
                throw;
            }
            Once("CMD screen: side button " + (slot + 1));
        }

        /// <summary>A window like the MIS screen's. Left inactive, so that nothing copied into it starts.</summary>
        private static GameObject BuildScreen(MFDScreen mis)
        {
            var like = (RectTransform)mis.transform;
            var root = new GameObject("[NOStrategicOverlay] MFD_CMD", typeof(RectTransform));
            root.SetActive(false);
            root.layer = like.gameObject.layer;
            var rect = (RectTransform)root.transform;
            rect.SetParent(like.parent, false);
            rect.anchorMin = like.anchorMin;
            rect.anchorMax = like.anchorMax;
            rect.pivot = like.pivot;
            rect.sizeDelta = like.sizeDelta;
            rect.localScale = like.localScale;
            var background = like.GetComponent<Image>();
            if (background != null)
            {
                var copy = root.AddComponent<Image>();
                copy.sprite = background.sprite;
                copy.type = background.type;
                copy.color = background.color;
                copy.material = background.material;
                copy.fillCenter = background.fillCenter;
                copy.pixelsPerUnitMultiplier = background.pixelsPerUnitMultiplier;
            }
            return root;
        }

        /// <summary>
        /// A copy of the MIS screen's content with its heading and the OBJ list, emptied: the list scrolls and
        /// is styled as the game's own.
        /// </summary>
        private GameObject BuildPanel(MFDScreen mis, GameObject root)
        {
            var original = mis.displayPanel.transform;
            var panel = UnityEngine.Object.Instantiate(mis.displayPanel, root.transform, false);
            var objective = Counterpart(Info(ObjectiveInfoField, "objectiveInfo").transform, original, panel);
            var rows = Counterpart(LogisticsSection.Container(list), original, panel);
            var mission = Counterpart(Info(MissionInfoField, "missionInfo").transform, original, panel);
            var buttons = Counterpart(
                LogisticsSection.Read<Button>(MissionButtonField, list, "missionButton").transform.parent,
                original, panel);
            UnityEngine.Object.DestroyImmediate(mission.gameObject);
            UnityEngine.Object.DestroyImmediate(buttons.gameObject);
            for (var i = rows.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(rows.GetChild(i).gameObject);
            objective.gameObject.SetActive(true);
            foreach (Transform child in panel.transform)
            {
                var heading = child.GetComponent<TMP_Text>();
                if (heading != null)
                    heading.text = "COMMAND";
            }
            scroller = objective.GetComponent<ScrollRect>();
            if (scroller == null)
                throw new InvalidOperationException("the OBJ list does not scroll");
            BuildRows((RectTransform)rows);
            return panel;
        }

        /// <summary>The copy's own of something under the original: at the same place below it.</summary>
        private static Transform Counterpart(Transform of, Transform original, GameObject copy)
        {
            var path = new Stack<int>();
            var at = of;
            while (at != null && at != original)
            {
                path.Push(at.GetSiblingIndex());
                at = at.parent;
            }
            // The whole panel is never one of them.
            if (at == null || path.Count == 0)
                throw new InvalidOperationException(of.name + " is not inside the MIS screen");
            var found = copy.transform;
            foreach (var index in path)
                found = found.GetChild(index);
            return found;
        }

        private void BuildRows(RectTransform container)
        {
            var prefab = LogisticsSection.RowPrefab(list);
            section = LogisticsSection.CreateSection("[NOStrategicOverlay] brief", container);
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

        private LogisticsSection.Row CreateRow(ObjectiveInfoList_Item prefab)
        {
            return LogisticsSection.CreateTargetRow(prefab, section, 150f, 310f, 180f);
        }

        /// <summary>Gives the side button back and takes the screen away.</summary>
        private void Remove()
        {
            try
            {
                if (screen != null && button != null && mfd != null)
                {
                    // Closed by the game's own way, so that it forgets it as well.
                    if (screen.isActive)
                        mfd.PressRightButton(button);
                    var screens = (List<MFDScreen>)ScreensField.GetValue(mfd);
                    if (slot < screens.Count && screens[slot] == screen)
                        screens[slot] = null;
                    button.enabled = false;
                    screen.label.text = unused;
                }
                if (screen != null)
                    UnityEngine.Object.Destroy(screen.gameObject);
            }
            catch (Exception e)
            {
                Report(e);
            }
            mfd = null;
            button = null;
            screen = null;
            section = null;
            scroller = null;
            wasOpen = false;
            blocks.Clear();
        }

        private void Once(string message)
        {
            if (logged)
                return;
            logged = true;
            Plugin.Log.LogInfo(message);
        }

        private static FieldInfo Field(string name)
        {
            return AccessTools.Field(typeof(ObjectiveInfoList), name);
        }

        private GameObject Info(FieldInfo field, string name)
        {
            return LogisticsSection.Read<GameObject>(field, list, name);
        }

        private void Report(Exception e)
        {
            if (errors.ShouldLog(e.Message, Time.unscaledTime))
                Plugin.Log.LogError("CMD tab: " + e);
        }
    }
}
