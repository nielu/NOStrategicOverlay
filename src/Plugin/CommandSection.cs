using System.Collections.Generic;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>One side's board as the OBJ tab shows it.</summary>
    internal class ShownBoard
    {
        /// <summary>The side's name and a space, or "" for the player's only board.</summary>
        public string Title;
        public BoardView View;
        public bool Claimable;
    }

    /// <summary>
    /// The task board in the OBJ tab, collapsible, above Logistics: for each shown side its stance and tasks,
    /// from the commander on the host and from the host on a client. Click a task to mark its target, its box
    /// to claim it or give it up.
    /// </summary>
    internal class CommandSection
    {
        private const int Sides = 2;
        private const int MaxRows = 8;
        private const float RefreshSeconds = 2f;

        private class TaskRow
        {
            public LogisticsSection.Row Row;
            public TMP_Text Box;
            public Button Claim;
            public TaskView Task;
        }

        private class Block
        {
            public LogisticsSection.Row Stance;
            public readonly List<TaskRow> Tasks = new List<TaskRow>();
            public LogisticsSection.Row More;
        }

        private readonly AdvisorHost advisor;
        private readonly BoardLink link;
        private RectTransform root;
        private LogisticsSection.Row header;
        private readonly List<Block> blocks = new List<Block>();
        private bool collapsed;
        private float nextRefresh;
        private int shownVersion;
        private BoardView shownView;

        public CommandSection(AdvisorHost advisor, BoardLink link)
        {
            this.advisor = advisor;
            this.link = link;
        }

        /// <summary>Call every frame, after the logistics section.</summary>
        public void Update(float now, RectTransform logistics)
        {
            var list = SceneSingleton<ObjectiveInfoList>.i;
            if (list == null || !Plugin.ObjectiveTab.Value || !LogisticsSection.Open(list))
            {
                if (list != null && !Plugin.ObjectiveTab.Value)
                    Hide();
                nextRefresh = 0f;
                return;
            }
            if (now >= nextRefresh || shownVersion != advisor.Version || shownView != link.View)
            {
                nextRefresh = now + RefreshSeconds;
                shownVersion = advisor.Version;
                shownView = link.View;
                Refresh(list);
            }
            // The logistics section moves itself to the end whenever it refreshes.
            if (root != null && logistics != null && logistics.parent == root.parent
                && root.GetSiblingIndex() > logistics.GetSiblingIndex())
                root.SetSiblingIndex(logistics.GetSiblingIndex());
        }

        /// <summary>Only one of the two sources has anything: a client runs no commander.</summary>
        internal List<ShownBoard> Boards()
        {
            var boards = advisor.Boards();
            if (link.View != null)
                boards.Add(new ShownBoard { Title = "", View = link.View, Claimable = true });
            return boards;
        }

        private void Refresh(ObjectiveInfoList list)
        {
            var boards = Boards();
            if (boards.Count == 0)
            {
                Hide();
                return;
            }
            var container = LogisticsSection.Container(list);
            // Unity destroys the section together with the panel (new mission).
            if (root == null || root.parent != container)
                Build(list, container);
            root.gameObject.SetActive(true);
            root.SetAsLastSibling();

            header.Name.text = "COMMAND " + (collapsed ? "[+]" : "[-]");
            var hud = SceneSingleton<CombatHUD>.i;
            var aircraft = hud != null ? hud.aircraft : null;
            for (var s = 0; s < blocks.Count; s++)
            {
                var block = blocks[s];
                var board = !collapsed && s < boards.Count ? boards[s] : null;
                block.Stance.Object.SetActive(board != null);
                var tasks = board == null ? null : BoardDisplay.Shown(board.View, MaxRows);
                if (board != null)
                    block.Stance.Name.text = board.Title + PlanView.Label(board.View.Stance);
                var more = board == null ? 0 : board.View.Tasks.Count - tasks.Count;
                block.More.Object.SetActive(more > 0);
                block.More.Name.text = "+" + more + " more";
                for (var i = 0; i < block.Tasks.Count; i++)
                {
                    var row = block.Tasks[i];
                    var shown = tasks != null && i < tasks.Count;
                    row.Row.Object.SetActive(shown);
                    row.Task = shown ? tasks[i] : null;
                    if (!shown)
                        continue;
                    var task = tasks[i];
                    var target = new GlobalPosition(task.Position.X, 0f, task.Position.Z);
                    var distance = aircraft == null ? null
                        : UnitConverter.DistanceReading(FastMath.Distance(aircraft.GlobalPosition(), target));
                    row.Row.Name.text = BoardDisplay.RowLabel(task, tasks);
                    row.Row.Pos.text = Where(task.Name, task.TargetId, task.Position);
                    row.Row.Dist.text = BoardDisplay.Detail(task, distance);
                    row.Row.Target = target;
                    // Kept in the layout when there is nothing to claim, so that the columns stay aligned.
                    row.Claim.enabled = board.Claimable && BoardDisplay.CanClaim(task);
                    row.Box.text = row.Claim.enabled ? (task.Mine ? "[x]" : "[ ]") : "";
                }
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
        }

        /// <summary>A base by its name alone, anything else with its place on this player's grid.</summary>
        internal static string Where(string name, string targetId, MapPoint position)
        {
            var map = SceneSingleton<DynamicMap>.i;
            if (FactionRegistry.airbaseLookup.ContainsKey(targetId) || map == null || map.gridLabels == null)
                return name;
            return name + " " + map.gridLabels.GetGridPosition(new GlobalPosition(position.X, 0f, position.Z));
        }

        private void Toggle(TaskRow row)
        {
            if (row.Task == null)
                return;
            // Each does nothing where the other has the board.
            if (GameReader.IsHost)
                advisor.Toggle(row.Task);
            else
                link.Toggle(row.Task);
        }

        private void Hide()
        {
            if (root != null && root.gameObject.activeSelf)
                root.gameObject.SetActive(false);
        }

        private void Build(ObjectiveInfoList list, RectTransform container)
        {
            if (root != null)
                Object.Destroy(root.gameObject);
            blocks.Clear();

            var prefab = LogisticsSection.RowPrefab(list);
            var section = LogisticsSection.CreateSection("[NOStrategicOverlay] command", container);
            try
            {
                header = LogisticsSection.CreateTitle(prefab, section);
                header.Button.onClick.AddListener(() =>
                {
                    collapsed = !collapsed;
                    nextRefresh = 0f;
                });
                for (var s = 0; s < Sides; s++)
                {
                    var block = new Block { Stance = LogisticsSection.CreateTitle(prefab, section) };
                    for (var i = 0; i < MaxRows; i++)
                        block.Tasks.Add(CreateTaskRow(prefab, section));
                    block.More = LogisticsSection.CreateTitle(prefab, section);
                    blocks.Add(block);
                }
            }
            catch
            {
                Object.Destroy(section.gameObject);
                throw;
            }
            root = section;
        }

        private TaskRow CreateTaskRow(ObjectiveInfoList_Item prefab, Transform parent)
        {
            var row = new TaskRow { Row = LogisticsSection.CreateTargetRow(prefab, parent, 150f, 250f, 180f) };
            // A fourth column with a button of its own, so that clicking it does not mark the target.
            row.Box = Object.Instantiate(row.Row.Dist, row.Row.Dist.transform.parent);
            row.Box.rectTransform.sizeDelta = new Vector2(60f, row.Box.rectTransform.sizeDelta.y);
            row.Box.raycastTarget = true;
            row.Claim = row.Box.gameObject.AddComponent<Button>();
            row.Claim.transition = Selectable.Transition.None;
            row.Claim.targetGraphic = row.Box;
            row.Claim.onClick.AddListener(() =>
            {
                Toggle(row);
                nextRefresh = 0f;
            });
            return row;
        }
    }
}
