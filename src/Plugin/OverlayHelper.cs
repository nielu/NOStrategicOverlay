using System;
using System.Collections.Generic;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>Runs on its own object, because the BepInEx plugin object may be destroyed.</summary>
    internal class OverlayHelper : MonoBehaviour
    {
        // Shared, so that clearing every frame allocates nothing. The renderer only reads it.
        private static readonly List<SiteLabel> NoLabels = new List<SiteLabel>();

        private readonly ErrorThrottle errors = new ErrorThrottle();
        private readonly RefreshSchedule schedule = new RefreshSchedule();
        private readonly LabelRenderer overlay = new LabelRenderer();
        private readonly LogisticsSection logistics = new LogisticsSection();
        private readonly RewardPopup popup = new RewardPopup();
        private AdvisorHost advisor;
        private CommandSection command;
        private CommandTab commandTab;
        private BoardLink link;
        /// <summary>Static so that the popup patch can read it.</summary>
        internal static LabelMode Mode { get; private set; }

        private void Awake()
        {
            advisor = new AdvisorHost(popup);
            link = new BoardLink(popup);
            command = new CommandSection(advisor, link);
            commandTab = new CommandTab(advisor, link, command);
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            try
            {
                if (Input.GetKeyDown(Plugin.ToggleKey.Value))
                {
                    Mode = OverlayRules.NextMode(Mode);
                    Plugin.Log.LogInfo("Labels: " + Mode);
                }
                if (Input.GetKeyDown(Plugin.DumpKey.Value))
                {
                    DebugDump.Run(Plugin.Log, Plugin.RevealAllWhenHost.Value, Plugin.ClusterDistance.Value,
                        overlay.ViewInfo);
                    advisor.Dump(Plugin.Log);
                }
                Refresh();
            }
            catch (Exception e)
            {
                Report(e);
            }
            try
            {
                OrderExperiment.Update();
            }
            catch (Exception e)
            {
                Report(e);
            }
            // Catches its own failures.
            advisor.Update();
            link.Update();
            // Catches its own failures.
            popup.Update(Time.unscaledTime);
            // Apart from the labels, so that a failure in one does not stop the other.
            try
            {
                logistics.Update(Time.unscaledTime);
            }
            catch (Exception e)
            {
                Report(e);
            }
            try
            {
                command.Update(Time.unscaledTime, logistics.Root);
            }
            catch (Exception e)
            {
                Report(e);
            }
            // Catches its own failures.
            commandTab.Update(Time.unscaledTime);
        }

        private void OnDestroy()
        {
            try
            {
                advisor.Shutdown();
            }
            catch (Exception e)
            {
                Report(e);
            }
        }

        // After DynamicMap.Update, so that the labels do not lag one frame behind zoom.
        private void LateUpdate()
        {
            try
            {
                overlay.Draw(DynamicMap.mapMaximized && Mode != LabelMode.Off, Mode);
            }
            catch (Exception e)
            {
                Report(e);
            }
        }

        private void Refresh()
        {
            var mapOpen = DynamicMap.mapMaximized;
            var showing = mapOpen && Mode != LabelMode.Off;
            // Every frame, not only when a read is due: old labels must not flash when the map reopens.
            if (!showing)
                overlay.SetLabels(NoLabels);
            if (!schedule.IsDue(Time.unscaledTime, mapOpen, Mode, Plugin.RefreshSeconds.Value))
                return;

            // Read even with nothing to show: the reader remembers building and hangar totals.
            WorldSnapshot world;
            if (!GameReader.TryRead(out world))
            {
                overlay.SetLabels(NoLabels);
                return;
            }
            if (!showing)
                return;

            var labels = OverlayBuilder.Build(world, new OverlayOptions
            {
                RevealAll = OverlayRules.EffectiveReveal(Plugin.RevealAllWhenHost.Value, GameReader.IsHost),
                ClusterDistance = Plugin.ClusterDistance.Value,
                Mode = Mode
            });
            // The labels stay if the plan cannot be put on them.
            try
            {
                advisor.Decorate(labels);
                if (link.View != null)
                    CommandMarks.Apply(labels, BoardDisplay.Marks(link.View, ""));
            }
            catch (Exception e)
            {
                Report(e);
            }
            overlay.SetLabels(labels);
        }

        private void Report(Exception e)
        {
            if (errors.ShouldLog(e.Message, Time.unscaledTime))
                Plugin.Log.LogError(e);
        }
    }
}
