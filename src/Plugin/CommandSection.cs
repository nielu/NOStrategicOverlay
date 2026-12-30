using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The advisor's plan in the OBJ tab, collapsible, above Logistics: for each shown side its stance and
    /// operations. Click one to mark its target.
    /// </summary>
    internal class CommandSection
    {
        private const int Sides = 2;
        private const float RefreshSeconds = 2f;

        private class Block
        {
            public LogisticsSection.Row Stance;
            public readonly List<LogisticsSection.Row> Operations = new List<LogisticsSection.Row>();
        }

        private RectTransform root;
        private LogisticsSection.Row header;
        private readonly List<Block> blocks = new List<Block>();
        private bool collapsed;
        private float nextRefresh;
        private int shownVersion;

        /// <summary>Call every frame, after the logistics section.</summary>
        public void Update(float now, AdvisorHost advisor, RectTransform logistics)
        {
            var list = SceneSingleton<ObjectiveInfoList>.i;
            if (list == null || !Plugin.ObjectiveTab.Value || !LogisticsSection.Open(list))
            {
                if (list != null && !Plugin.ObjectiveTab.Value)
                    Hide();
                nextRefresh = 0f;
                return;
            }
            if (now >= nextRefresh || shownVersion != advisor.Version)
            {
                nextRefresh = now + RefreshSeconds;
                shownVersion = advisor.Version;
                Refresh(list, advisor);
            }
            // The logistics section moves itself to the end whenever it refreshes.
            if (root != null && logistics != null && logistics.parent == root.parent
                && root.GetSiblingIndex() > logistics.GetSiblingIndex())
                root.SetSiblingIndex(logistics.GetSiblingIndex());
        }

        private void Refresh(ObjectiveInfoList list, AdvisorHost advisor)
        {
            var sides = advisor.Visible();
            if (sides.Count == 0)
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
            var local = AdvisorHost.LocalSide();
            for (var s = 0; s < blocks.Count; s++)
            {
                var block = blocks[s];
                var side = !collapsed && s < sides.Count ? sides[s] : null;
                block.Stance.Object.SetActive(side != null);
                var operations = side == null ? null : PlanView.Shown(side.Plan);
                if (side != null)
                {
                    var stance = PlanView.Label(side.Plan.Stance);
                    block.Stance.Name.text = sides.Count > 1 || side.Name != local ? side.Name + " " + stance : stance;
                }
                for (var i = 0; i < block.Operations.Count; i++)
                {
                    var row = block.Operations[i];
                    var shown = operations != null && i < operations.Count;
                    row.Object.SetActive(shown);
                    if (!shown)
                        continue;
                    var operation = operations[i];
                    row.Name.text = PlanView.Label(operation.Kind);
                    row.Pos.text = advisor.NameOf(operation.TargetId, operation.Position);
                    row.Dist.text = PlanView.State(operation);
                    row.Target = new GlobalPosition(operation.Position.X, 0f, operation.Position.Z);
                }
            }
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
                    for (var i = 0; i < PlanView.MaxRows; i++)
                        block.Operations.Add(
                            LogisticsSection.CreateTargetRow(prefab, section, 170f, 280f, 190f));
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
    }
}
