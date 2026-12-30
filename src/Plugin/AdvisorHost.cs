using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using BepInEx.Logging;
using NOStrategicOverlay.Core;
using NuclearOption.SavedMission;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Runs both sides' commanders on the host, one step a frame, and holds their plans. It only reads the
    /// game: nothing here gives an order or changes anything.
    /// </summary>
    internal class AdvisorHost
    {
        private const string Tag = "[advisor] ";
        /// <summary>A road search slower than this is logged (milliseconds).</summary>
        private const double SlowRoadStep = 30;

        /// <summary>One side's memory of one mission.</summary>
        internal class Side
        {
            public string Name;
            public FactionHQ Hq;
            public readonly SideMemory Memory = new SideMemory();
            public readonly Geography Geography = new Geography(new GeographyOptions());
            public Commander Commander;
            public List<Goal> Goals;
            /// <summary>Of this tick; null if it could not be read.</summary>
            public SideReading Reading;
            public HashSet<string> Busy;
            public List<SupportNeed> Needs;
            public float ReadAt;
            public bool Mapped;
            public Plan Plan;
            public string Signature;
        }

        private readonly AdvisorSchedule schedule = new AdvisorSchedule();
        private readonly AdvisorSession session = new AdvisorSession();
        private readonly TimingLog timings = new TimingLog();
        private readonly IntelOptions intel = new IntelOptions();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly System.Random seeds = new System.Random();
        private readonly HashSet<string> errors = new HashSet<string>();
        private readonly Dictionary<string, Side> sides = new Dictionary<string, Side>();
        /// <summary>The sides of this tick, in the order the schedule counts them.</summary>
        private readonly List<Side> ticking = new List<Side>();
        private readonly Dictionary<string, string> unitNames = new Dictionary<string, string>();
        private readonly Dictionary<string, SiteKind> siteKinds = new Dictionary<string, SiteKind>();
        private MissionGraph graph;
        private bool running;

        /// <summary>Goes up whenever there is something new to show, or nothing any more.</summary>
        public int Version { get; private set; }

        /// <summary>Call every frame.</summary>
        public void Update()
        {
            try
            {
                if (!Plugin.AdvisorEnabled.Value || !GameReader.IsHost || !MissionManager.IsRunning
                    || MissionManager.CurrentMission == null || NetworkSceneSingleton<MissionManager>.i == null)
                {
                    Reset();
                    return;
                }
                var now = Time.timeSinceLevelLoad;
                if (session.Restarts(
                    MissionManager.CurrentMission, NetworkSceneSingleton<MissionManager>.i.multiplayerStartTime,
                    LocalSide(), now))
                    Forget();
                running = true;
                var work = schedule.Next(now, Plugin.AdvisorTickSeconds.Value);
                // Not called on an idle frame: its closures would be allocated all the same.
                if (work.Step != AdvisorStep.None)
                    Do(work, now);
                StepRoads();
            }
            catch (Exception e)
            {
                LogOnce("update", e);
            }
        }

        /// <summary>The plans to show: the host's own side, or both with the reveal setting.</summary>
        public List<Side> Visible()
        {
            var local = LocalSide();
            var reveal = OverlayRules.EffectiveReveal(Plugin.RevealAllWhenHost.Value, GameReader.IsHost);
            return sides.Values.Where(s => s.Plan != null && (reveal || s.Name == local))
                .OrderByDescending(s => s.Name == local).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
        }

        public static string LocalSide()
        {
            FactionHQ hq;
            return GameManager.GetLocalHQ(out hq) && hq != null && hq.faction != null ? hq.faction.factionName : null;
        }

        /// <summary>Puts the plan's chips and assembly points among the labels.</summary>
        public void Decorate(List<SiteLabel> labels)
        {
            var local = LocalSide();
            var marks = new List<CommandMark>();
            foreach (var side in Visible())
            {
                // Without a grid reference: a label of its own gets one when it is drawn.
                marks.AddRange(CommandMarks.From(
                    side.Plan, (id, at) => NameOf(id, null), side.Name == local ? "" : side.Name + " "));
            }
            CommandMarks.Apply(labels, marks);
        }

        /// <summary>The current plans, for the dump key.</summary>
        public void Dump(ManualLogSource log)
        {
            var visible = Visible();
            if (visible.Count == 0)
            {
                log.LogInfo(Tag + "no plan (enabled=" + Plugin.AdvisorEnabled.Value + " host=" + GameReader.IsHost
                    + " side=" + (LocalSide() ?? "none") + ")");
            }
            foreach (var side in visible)
                Write(log, side);
        }

        /// <summary>A site by its name, anything else by its type and grid.</summary>
        public string NameOf(string id, MapPoint? position)
        {
            Airbase airbase;
            SiteKind kind;
            var known = siteKinds.TryGetValue(id, out kind);
            if (known && kind == SiteKind.Airbase && FactionRegistry.airbaseLookup.TryGetValue(id, out airbase)
                && airbase != null && airbase.SavedAirbase != null)
                return GameReader.NameOf(id, airbase);
            string name;
            if (known && kind == SiteKind.FactorySite)
                name = "Factory";
            else if (id.StartsWith(SupportNeeds.FieldPrefix, StringComparison.Ordinal))
                name = "Field";
            // A group of air defences named after a unit may end in '+'.
            else if (!unitNames.TryGetValue(id.TrimEnd('+'), out name))
                name = id;
            var map = SceneSingleton<DynamicMap>.i;
            if (!position.HasValue || map == null || map.gridLabels == null)
                return name;
            return name + " " + map.gridLabels.GetGridPosition(
                new GlobalPosition(position.Value.X, 0f, position.Value.Z));
        }

        private void Reset()
        {
            if (!running)
                return;
            running = false;
            session.Reset();
            Forget();
        }

        private void Forget()
        {
            schedule.Reset();
            timings.Reset();
            sides.Clear();
            ticking.Clear();
            unitNames.Clear();
            siteKinds.Clear();
            graph = null;
            Version++;
        }

        private void Do(AdvisorWork work, float now)
        {
            if (work.Step == AdvisorStep.ReadMission)
            {
                Run("mission", () => ReadMission());
                return;
            }
            if (graph == null || work.Side >= ticking.Count)
                return;
            var side = ticking[work.Side];
            if (side.Hq == null)
                return;
            switch (work.Step)
            {
                case AdvisorStep.Goals:
                    Run("goals " + side.Name, () => side.Goals = GoalSolver.For(graph, side.Name));
                    break;
                case AdvisorStep.Read:
                    Run("read " + side.Name, () => Read(side, now));
                    break;
                case AdvisorStep.Geography:
                    Run("geography " + side.Name, () => Survey(side));
                    break;
                case AdvisorStep.Plan:
                    Run("commander " + side.Name, () => Plan(side));
                    break;
            }
        }

        private void ReadMission()
        {
            ticking.Clear();
            graph = null;
            MissionGraph read;
            if (!MissionReader.TryRead(out read))
                return;
            siteKinds.Clear();
            foreach (var site in read.Sites)
                siteKinds[site.Id] = site.Kind;
            foreach (var hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq.faction == null)
                    continue;
                var name = hq.faction.factionName;
                Side side;
                if (!sides.TryGetValue(name, out side))
                {
                    var seed = seeds.Next();
                    side = new Side
                    {
                        Name = name,
                        Commander = new Commander(new PlannerOptions(), new StanceOptions(), seed)
                    };
                    sides.Add(name, side);
                    Plugin.Log.LogInfo(Tag + "commander for " + name + ", seed " + seed);
                }
                side.Hq = hq;
                ticking.Add(side);
            }
            ticking.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            graph = read;
            schedule.SetSides(ticking.Count);
        }

        private void Read(Side side, float now)
        {
            side.Reading = null;
            side.Mapped = false;
            SideReading reading;
            if (!IntelReader.TryRead(side.Hq, out reading))
                return;
            side.Memory.Update(now, reading, graph.Sites, intel);
            side.Busy = AdvisorReader.Busy(side.Hq);
            side.Needs = AdvisorReader.Needs(side.Hq, graph.Sites, intel.SiteRadius);
            AdvisorReader.Names(side.Hq, unitNames);
            side.ReadAt = now;
            side.Reading = reading;
        }

        private void Survey(Side side)
        {
            if (side.Reading == null)
                return;
            side.Geography.Update(
                side.Name, side.Reading.Units, side.Memory.Contacts, graph.Sites, side.ReadAt, intel);
            side.Mapped = true;
        }

        private void Plan(Side side)
        {
            if (side.Reading == null || !side.Mapped || side.Goals == null)
                return;
            var plan = side.Commander.Tick(new PlannerInput
            {
                Faction = side.Name,
                Now = side.ReadAt,
                Goals = side.Goals,
                EnemyGoals = ticking.Where(s => s != side && s.Goals != null).SelectMany(s => s.Goals).ToList(),
                Sites = graph.Sites,
                Memory = side.Memory,
                Units = side.Reading.Units,
                Busy = side.Busy,
                Geography = side.Geography,
                Distances = RoadDistances.Current,
                Intel = intel,
                Needs = side.Needs
            });
            side.Plan = plan;
            Version++;

            var signature = PlanLog.Signature(plan);
            if (signature == side.Signature)
                return;
            side.Signature = signature;
            Write(Plugin.Log, side);
        }

        private void Write(ManualLogSource log, Side side)
        {
            log.LogInfo(Tag + string.Join("\n" + Tag, PlanLog.Lines(side.Plan, side.Name, NameOf).ToArray()));
        }

        /// <summary>One failing step leaves the others and the rest of the mod running.</summary>
        private void Run(string step, Action action)
        {
            clock.Restart();
            try
            {
                action();
            }
            catch (Exception e)
            {
                LogOnce(step, e);
            }
            var milliseconds = clock.Elapsed.TotalMilliseconds;
            if (timings.ShouldLog(step, milliseconds))
                LogTime(step, milliseconds);
        }

        private void StepRoads()
        {
            clock.Restart();
            try
            {
                RoadDistances.Step();
            }
            catch (Exception e)
            {
                LogOnce("roads", e);
            }
            var milliseconds = clock.Elapsed.TotalMilliseconds;
            // The first search's cost is logged by RoadDistances itself.
            if (milliseconds > SlowRoadStep)
                LogTime("roads", milliseconds);
        }

        private static void LogTime(string step, double milliseconds)
        {
            Plugin.Log.LogInfo(Tag + "time " + step + ": "
                + milliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
        }

        private void LogOnce(string step, Exception e)
        {
            if (errors.Add(step + ": " + e.Message))
                Plugin.Log.LogError(Tag + step + " failed: " + e);
        }
    }
}
