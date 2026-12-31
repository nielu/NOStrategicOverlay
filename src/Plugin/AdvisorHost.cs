using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using BepInEx.Logging;
using NOStrategicOverlay.Core;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Runs both sides' commanders on the host, one step a frame, and holds their plans and task boards.
    /// What it does to the game: orders idle vehicles (GroundOrderRunner), chooses the AI aircraft that are put
    /// up and where they fly (AirCommand, AirPilots), releases vehicles from the depots and buys convoys
    /// (ReinforcementRunner), chooses what long-range missiles are for (LauncherRunner), places idle warships
    /// (FleetRunner), pays for finished tasks and tells those paid.
    /// </summary>
    internal class AdvisorHost
    {
        private const string Tag = "[advisor] ";
        private const string TaskTag = "[tasks] ";
        /// <summary>A road search slower than this is logged (milliseconds).</summary>
        private const double SlowRoadStep = 30;
        /// <summary>How often players are looked at, for leaving and being shot down.</summary>
        private const float WatchSeconds = 1f;
        private const float CheckSeconds = 1f;
        /// <summary>Between orders, and after one that was slow: each can cost a road search.</summary>
        private const float OrderSeconds = 0.1f;
        private const float SlowOrderSeconds = 0.5f;
        /// <summary>How often directed aircraft are looked at.</summary>
        private const float SteerSeconds = 1f;
        /// <summary>How often the recording is brought up to date.</summary>
        private const float TacviewSeconds = 1f;
        private const double SlowOrder = 10;
        /// <summary>How often ships are looked at, and at most one ordered per side.</summary>
        private const float ShipSeconds = 1f;
        /// <summary>After orders failed altogether.</summary>
        private const float RetryOrderSeconds = 60f;

        /// <summary>One side's memory of one mission.</summary>
        internal class Side
        {
            public string Name;
            public FactionHQ Hq;
            public readonly SideMemory Memory = new SideMemory();
            public readonly Geography Geography =
                new Geography(new GeographyOptions { CanGather = Ground.CanWait });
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
            /// <summary>What was last logged about supplies.</summary>
            public string Supplies = "";
            public TaskBoard Board;
            public TaskJudge Judge;
            public GroundOrderRunner Orders;
            public readonly AirCommand Air = new AirCommand();
            public ReinforcementRunner Reinforce;
            public LauncherRunner Launch;
            public FleetRunner Ships;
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
        private readonly TaskBoardOptions tasks = new TaskBoardOptions();
        private readonly JudgeOptions judging = new JudgeOptions();
        private readonly UnitIndex units = new UnitIndex();
        private readonly NuclearBlasts blasts = new NuclearBlasts();
        private readonly JamClock jamming = new JamClock();
        private readonly PlayerWatch watch = new PlayerWatch();
        /// <summary>For the clients to fetch. The host's own go straight to the popup.</summary>
        private readonly PayQueue payments = new PayQueue();
        private readonly RewardPopup popup;
        private float nextWatch;
        private float nextCheck;
        private float nextOrder;
        private float nextSteer;
        private float nextShips;
        private float nextTacview;
        private int nextSide;
        private readonly TacviewLog tacview = new TacviewLog();

        /// <summary>Goes up whenever there is something new to show, or nothing any more.</summary>
        public int Version { get; private set; }

        public AdvisorHost(RewardPopup popup)
        {
            this.popup = popup;
            BoardServer.Host = this;
            TaskHooks.Host = this;
            AirSpawnPatch.Host = this;
            ReinforcementPatch.Host = this;
            LauncherPatch.Host = this;
            foreach (var entry in Plugin.TaskSizes)
                tasks.Rewards[entry.Key] = entry.Value.Value;
        }

        /// <summary>
        /// Something the game has just rewarded a player for, counted toward the tasks of the side that paid.
        /// </summary>
        public void Rewarded(
            FactionHQ hq, Player player, RewardKind kind, string targetId, MapPoint? at, float score)
        {
            Side side;
            if (!Plugin.TasksEnabled.Value || !running || hq == null || hq.faction == null
                || !sides.TryGetValue(hq.faction.factionName, out side))
                return;
            side.Board.Credit(
                Key(player.SteamID, player.PlayerIndex), kind, targetId, at, score, Time.timeSinceLevelLoad);
        }

        /// <summary>A tick of a player's jamming pod on a unit, counted toward its side's SEAD tasks.</summary>
        public void Jammed(Aircraft jammer, Unit target)
        {
            var hq = jammer.NetworkHQ;
            Side side;
            if (!Plugin.TasksEnabled.Value || !running || target == null || hq == null || hq.faction == null
                || target.NetworkHQ == hq || !sides.TryGetValue(hq.faction.factionName, out side))
                return;
            var player = Key(jammer.Player.SteamID, jammer.Player.PlayerIndex);
            var id = IntelReader.IdOf(target);
            var now = Time.timeSinceLevelLoad;
            side.Board.Jammed(player, id, jamming.Seconds(player, id, now), now);
        }

        public void NuclearDetonation(MapPoint at, float yieldKg)
        {
            if (running)
                blasts.Add(at, yieldKg, Time.timeSinceLevelLoad);
        }

        /// <summary>Something has been destroyed.</summary>
        public void Killed(Unit unit)
        {
            if (!running || !blasts.Any)
                return;
            var position = unit.GlobalPosition();
            blasts.Killed(IntelReader.IdOf(unit), new MapPoint(position.x, position.z), Time.timeSinceLevelLoad);
        }

        /// <summary>The game's turn to put up an AI aircraft. True if the game is not to do it itself.</summary>
        public bool DeployAircraft(FactionHQ hq)
        {
            Side side;
            if (!Directing || !running || !GameReader.IsHost || !MissionManager.IsRunning || hq == null
                || hq.faction == null || !sides.TryGetValue(hq.faction.factionName, out side) || side.Hq != hq)
                return false;
            return side.Air.Deploy(hq, Time.timeSinceLevelLoad);
        }

        /// <summary>The game's turn to release vehicles. True if the game is not to do it itself.</summary>
        public bool DeployVehicles(FactionHQ hq)
        {
            Side side = null;
            if (!GameReader.IsHost || !MissionManager.IsRunning || hq == null)
                return false;
            var now = Time.timeSinceLevelLoad;
            // A commander that has stopped planning no longer runs the side.
            var commanded = Plugin.AdvisorEnabled.Value && Plugin.Reinforcements.Value && running
                && hq.faction != null && sides.TryGetValue(hq.faction.factionName, out side) && side.Hq == hq
                && side.Plan != null && now - side.Reinforce.PlannedAt <= 3f * Plugin.AdvisorTickSeconds.Value;
            // While the experiment holds releases back nobody makes any.
            if (OrderExperiment.HoldingReleases)
                return commanded;
            if (commanded)
                side.Reinforce.Release(hq, side.Commander, side.Plan.Demand, now);
            else
                Purchases.Deliver(hq);
            return commanded;
        }

        /// <summary>
        /// The missiles a fire control may send, by target: empty to hold fire. Null to leave it to the game.
        /// </summary>
        public Dictionary<PersistentID, int> LaunchTargets(FactionHQ hq, FireControl control)
        {
            var side = Launching(hq);
            return side == null ? null : side.Launch.Orders(hq, control, side.Commander.Launchers, side.Plan);
        }

        /// <summary>The same as last asked, for the salvo being made of it.</summary>
        public Dictionary<PersistentID, int> LaunchSalvo(FireControl control)
        {
            var unit = LauncherPatch.UnitOf(control);
            var side = unit == null || OrderExperiment.Holds(unit) ? null : Launching(unit.NetworkHQ);
            return side == null ? null : side.Launch.Last(control);
        }

        /// <summary>The side whose commander chooses what its missiles are for, or null.</summary>
        private Side Launching(FactionHQ hq)
        {
            Side side;
            return Plugin.AdvisorEnabled.Value && Plugin.Launchers.Value && running && GameReader.IsHost
                && MissionManager.IsRunning && hq != null && hq.faction != null
                && sides.TryGetValue(hq.faction.factionName, out side) && side.Hq == hq && side.Plan != null
                // A commander that has stopped planning no longer runs the side.
                && Time.timeSinceLevelLoad - side.Reinforce.PlannedAt <= 3f * Plugin.AdvisorTickSeconds.Value
                ? side : null;
        }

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
                StepOrders(now);
                StepAircraft(now);
                StepShips(now);
                StepTacview(now);
                if (now >= nextWatch)
                {
                    nextWatch = now + WatchSeconds;
                    Run("players", () => WatchPlayers());
                }
            }
            catch (Exception e)
            {
                LogOnce("update", e);
                ReleaseOrders("an error");
                AirPilots.ReleaseAll(null, "an error");
            }
        }

        /// <summary>The mod is going away: every vehicle gets back what it had.</summary>
        public void Shutdown()
        {
            tacview.Forget();
            ReleaseOrders("shutting down");
            AirPilots.ReleaseAll(null, "shutting down");
        }

        private static bool Ordering
        {
            get { return Plugin.GiveOrders.Value && GroundOrderRunner.Possible(); }
        }

        private static bool Directing
        {
            get { return Plugin.AdvisorEnabled.Value && Plugin.DirectAircraft.Value && AirCommand.Possible(); }
        }

        private static bool Sailing
        {
            get { return Plugin.Ships.Value && FleetRunner.Possible(); }
        }

        private void StepShips(float now)
        {
            if (now < nextShips)
                return;
            nextShips = now + ShipSeconds;
            foreach (var side in sides.Values)
            {
                try
                {
                    if (!Sailing)
                        side.Ships.ReleaseAll("ships are off");
                    // A commander that has stopped planning no longer runs the side.
                    else if (side.Plan == null
                        || Time.timeSinceLevelLoad - side.Reinforce.PlannedAt > 3f * Plugin.AdvisorTickSeconds.Value)
                        side.Ships.ReleaseAll("no plan");
                    else
                    {
                        side.Ships.Check();
                        side.Ships.Order();
                    }
                }
                catch (Exception e)
                {
                    LogOnce("ships " + side.Name, e);
                    ReleaseShips(side, "an error");
                }
            }
        }

        private void ReleaseShips(Side side, string why)
        {
            try
            {
                side.Ships.ReleaseAll(why);
            }
            catch (Exception e)
            {
                LogOnce("release ships", e);
            }
        }

        /// <summary>What the commander is told about aircraft and nuclear weapons.</summary>
        private void ReadAir(Side side, PlannerInput input)
        {
            Run("warheads " + side.Name, () =>
            {
                input.NuclearAllowed = MissionManager.AllowTactical();
                input.Warheads = side.Hq.GetWarheadStockpile();
            });
            if (Directing)
                Run("aircraft " + side.Name, () => input.Air = side.Air.Read(side.Hq, Time.timeSinceLevelLoad));
        }

        private void StepOrders(float now)
        {
            try
            {
                if (!Ordering)
                {
                    ReleaseOrders("orders are off");
                    return;
                }
                if (now >= nextCheck)
                {
                    nextCheck = now + CheckSeconds;
                    foreach (var side in sides.Values)
                        side.Orders.Check();
                }
                if (now < nextOrder || ticking.Count == 0)
                    return;
                clock.Restart();
                // The sides take turns.
                for (var i = 0; i < ticking.Count; i++)
                {
                    var side = ticking[nextSide++ % ticking.Count];
                    if (!side.Orders.Order())
                        continue;
                    nextOrder = now + (clock.Elapsed.TotalMilliseconds > SlowOrder ? SlowOrderSeconds : OrderSeconds);
                    return;
                }
                nextOrder = now + SlowOrderSeconds;
            }
            catch (Exception e)
            {
                LogOnce("orders", e);
                ReleaseOrders("an error");
                nextCheck = nextOrder = now + RetryOrderSeconds;
            }
        }

        private void StepAircraft(float now)
        {
            if (now < nextSteer)
                return;
            nextSteer = now + SteerSeconds;
            if (!Directing)
            {
                AirPilots.ReleaseAll(null, "direction is off");
                return;
            }
            foreach (var side in ticking)
            {
                try
                {
                    if (side.Hq != null)
                        side.Air.Steer(side.Hq, units, now);
                }
                catch (Exception e)
                {
                    LogOnce("steering " + side.Name, e);
                    AirPilots.ReleaseAll(side.Air, "an error");
                }
            }
        }

        private void StepTacview(float now)
        {
            if (now < nextTacview)
                return;
            nextTacview = now + TacviewSeconds;
            tacview.Update(ticking, id => NameOf(id, null));
        }

        private void ReleaseOrders(string why)
        {
            foreach (var side in sides.Values)
            {
                try
                {
                    side.Orders.ReleaseAll(why);
                }
                catch (Exception e)
                {
                    LogOnce("release", e);
                }
                ReleaseShips(side, why);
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

        /// <summary>The boards to show: the host's own side's, and the other's with the reveal setting.</summary>
        public List<ShownBoard> Boards()
        {
            var local = LocalSide();
            var me = LocalKey();
            var visible = Visible();
            return visible.Select(s => new ShownBoard
            {
                Title = visible.Count > 1 || s.Name != local ? s.Name + " " : "",
                View = s.Board.View(s.Name == local ? me : null),
                Claimable = s.Name == local && me != null
            }).ToList();
        }

        /// <summary>Claims a task of the host's own side, or gives it up.</summary>
        public void Toggle(TaskView task)
        {
            Side side;
            var local = LocalSide();
            var me = LocalKey();
            if (local == null || me == null || !sides.TryGetValue(local, out side))
                return;
            var changed = task.Mine
                ? side.Board.Unclaim(me, task.Id)
                : side.Board.Claim(me, task.Id, Time.timeSinceLevelLoad);
            if (changed)
                Version++;
        }

        /// <summary>A client's command, answered from the board of the side the game says it is on.</summary>
        public BoardReply Answer(PlayerHandle sender, string args)
        {
            var key = Key(sender.SteamId, sender.PlayerIndex);
            var name = sender.FactionName;
            Side side = null;
            if (name != null)
                sides.TryGetValue(name, out side);
            var board = side == null ? null : side.Board;
            var revision = board == null ? 0 : board.Revision;
            var reply = BoardCommands.Execute(board, key, args, Time.timeSinceLevelLoad, payments);
            // A claim shows in the host's own list at once.
            if (board != null && board.Revision != revision)
                Version++;
            return reply;
        }

        private static string Key(ulong steamId, int index)
        {
            // Without Steam there is no id, but the game's own number is the player's for the session.
            return steamId != 0
                ? steamId.ToString(CultureInfo.InvariantCulture)
                : "#" + index.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The host's own player, or null on a dedicated server.</summary>
        private static string LocalKey()
        {
            Player player;
            return GameManager.GetLocalPlayer(out player) && player != null
                ? Key(player.SteamID, player.PlayerIndex) : null;
        }

        private void WatchPlayers()
        {
            // The faction's own list: the game's lookup of all players is filled on clients only, so it is
            // empty on a dedicated server.
            var seen = new List<SeenPlayer>();
            foreach (var side in sides.Values)
            {
                if (side.Hq == null)
                    continue;
                foreach (var player in side.Hq.GetPlayers(false))
                {
                    var aircraft = player.Aircraft;
                    if (Plugin.TasksEnabled.Value && aircraft != null && !aircraft.disabled)
                    {
                        var position = aircraft.GlobalPosition();
                        side.Board.Presence(
                            Key(player.SteamID, player.PlayerIndex), new MapPoint(position.x, position.z),
                            Time.timeSinceLevelLoad);
                    }
                    seen.Add(new SeenPlayer
                    {
                        Key = Key(player.SteamID, player.PlayerIndex),
                        Side = side.Name,
                        Aircraft = aircraft == null ? null : aircraft
                    });
                }
            }
            foreach (var change in watch.Update(seen, ShotDown))
            {
                Side side;
                if (!sides.TryGetValue(change.Side, out side))
                    continue;
                if (change.Left)
                {
                    side.Board.Leave(change.Key);
                    payments.Drop(change.Key);
                }
                else
                    side.Board.Release(change.Key);
                Version++;
            }
        }

        private static bool ShotDown(object flown)
        {
            var aircraft = (Aircraft)flown;
            // Also disabled when it is handed back after a sortie.
            return aircraft != null && aircraft.disabled && aircraft.unitState != Unit.UnitState.Returned;
        }

        /// <summary>What has just been closed on a side's board.</summary>
        private void Settle(Side side, List<TaskResult> results)
        {
            // The board closes a task once, so each is paid once.
            foreach (var result in results)
            {
                if (result.Task.State == TaskState.Done)
                    tacview.Completed(side.Name, result.Task);
                var line = new List<string>();
                if (side.Hq != null)
                {
                    foreach (var payout in result.Payouts)
                        line.Add(payout.Player + " " + Pay(side, result.Task, payout));
                }
                Plugin.Log.LogInfo(TaskTag + side.Name + " " + BoardDisplay.Label(result.Task.Type) + " "
                    + result.Task.Name + " #" + result.Task.Id + " " + result.Task.State
                    + (line.Count == 0 ? ", nobody paid" : ": " + string.Join(", ", line.ToArray())));
            }
        }

        /// <summary>Pays one share to a player still on the side, and says what was done.</summary>
        private string Pay(Side side, BoardTask task, Payout payout)
        {
            try
            {
                var player = side.Hq.GetPlayers(false)
                    .FirstOrDefault(p => Key(p.SteamID, p.PlayerIndex) == payout.Player);
                if (player == null)
                    return "gone, unpaid";
                var pay = TaskPay.For(payout.Amount, Plugin.TaskRewardMultiplier.Value, side.Hq.killReward);
                if (pay.Score <= 0f)
                    return "nothing";
                var score = player.PlayerScore;
                var money = player.Allocation;
                // Type None: the game's own money and rank handling, without its kill-feed message.
                side.Hq.RewardPlayer(player, null, pay.Allocation, pay.Score, FactionHQ.RewardType.None);
                var notice = new PayNotice
                {
                    Type = task.Type, Name = task.Name, TargetId = task.TargetId, Position = task.Position,
                    // As received: the game takes its player tax out of the money.
                    Score = player.PlayerScore - score, Money = player.Allocation - money
                };
                if (payout.Player == LocalKey())
                    popup.Add(notice);
                else
                    payments.Add(payout.Player, notice);
                return "score " + notice.Score.ToString("0.0", CultureInfo.InvariantCulture) + " money "
                    + notice.Money.ToString("0.0", CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                LogOnce("pay", e);
                return "failed";
            }
        }

        /// <summary>Puts the tasks' chips and the plan's assembly points among the labels.</summary>
        public void Decorate(List<SiteLabel> labels)
        {
            var local = LocalSide();
            var marks = new List<CommandMark>();
            foreach (var side in Visible())
            {
                var prefix = side.Name == local ? "" : side.Name + " ";
                marks.AddRange(BoardDisplay.Marks(side.Board.View(null), prefix));
                marks.AddRange(CommandMarks.From(side.Plan, (id, at) => NameOf(id, null), prefix)
                    .Where(m => m.Assembly));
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
            {
                log.LogInfo(Tag + side.Name + " personality " + side.Commander.Personality);
                Write(log, side);
            }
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
            // While the sides are still known.
            tacview.Forget();
            nextTacview = 0f;
            ReleaseOrders("mission or side changed");
            AirPilots.ReleaseAll(null, "mission or side changed");
            nextSteer = 0f;
            nextShips = 0f;
            nextCheck = 0f;
            nextOrder = 0f;
            schedule.Reset();
            timings.Reset();
            sides.Clear();
            ticking.Clear();
            units.Clear();
            blasts.Clear();
            jamming.Clear();
            watch.Reset();
            payments.Clear();
            popup.Clear();
            nextWatch = 0f;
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
            {
                side.Orders.ReleaseAll("the side is gone");
                side.Air.Cancel();
                ReleaseShips(side, "the side is gone");
                return;
            }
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
            {
                ReleaseOrders("no plan");
                return;
            }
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
                        Commander = new Commander(
                            new PlannerOptions(), new StanceOptions(), seed,
                            Personality.Pick(
                                CommanderChoices.For(
                                    name, Plugin.BoscaliCommander.Value, Plugin.PrimevaCommander.Value),
                                seed)),
                        // A new board must not look like an earlier one a client still holds.
                        Board = new TaskBoard(tasks, seeds.Next(1, 1 << 30)),
                        Judge = new TaskJudge(judging),
                        Orders = new GroundOrderRunner(name),
                        Reinforce = new ReinforcementRunner(name),
                        Launch = new LauncherRunner(name),
                        Ships = new FleetRunner(name)
                    };
                    sides.Add(name, side);
                    Plugin.Log.LogInfo(Tag + "commander for " + name + ", seed " + seed
                        + ", personality " + side.Commander.Personality);
                }
                side.Hq = hq;
                ticking.Add(side);
            }
            ticking.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            graph = read;
            foreach (var side in sides.Values.Where(s => !ticking.Contains(s)))
            {
                side.Orders.ReleaseAll("the side is gone");
                side.Air.Cancel();
                ReleaseShips(side, "the side is gone");
            }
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
            side.Busy = AdvisorReader.Busy(side.Hq, Ordering ? side.Orders : null);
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
            {
                // Orders from an old plan are not left standing.
                side.Orders.ReleaseAll("no plan");
                side.Air.Cancel();
                ReleaseShips(side, "no plan");
                return;
            }
            var input = new PlannerInput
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
                Needs = side.Needs,
                Supply = Plugin.Supply.Value,
                EnemyAircraft = side.Reading.Aircraft,
                Waiting = Ordering ? side.Orders.Waiting() : new Dictionary<string, string>()
            };
            ReadAir(side, input);
            if (Plugin.Reinforcements.Value)
                Run("trucks " + side.Name, () => input.TruckNeed = AdvisorReader.TruckNeed(side.Hq));
            Plan plan;
            try
            {
                plan = side.Commander.Tick(input);
                if (Ordering)
                    side.Orders.Take(side.Hq, plan, graph.Sites);
            }
            catch
            {
                side.Orders.ReleaseAll("an error");
                side.Air.Cancel();
                ReleaseShips(side, "an error");
                throw;
            }
            // What the missions are to hit is found by id.
            if (Directing)
                Run("units", () => units.Refresh());
            // Two plans missed and the game has its aircraft back.
            side.Air.Take(plan.Air, input.Air, Time.timeSinceLevelLoad, 2f * Plugin.AdvisorTickSeconds.Value);
            side.Plan = plan;
            side.Reinforce.PlannedAt = Time.timeSinceLevelLoad;
            if (Plugin.Reinforcements.Value && Plugin.BuyConvoys.Value && !OrderExperiment.HoldingReleases)
                Run("convoys " + side.Name, () => side.Reinforce.Buy(
                    side.Hq, side.Commander, plan.Demand, Time.timeSinceLevelLoad));
            if (Sailing)
            {
                Run("ships " + side.Name, () =>
                {
                    try
                    {
                        side.Ships.Take(side.Hq, plan, side.Commander.Fleet);
                    }
                    catch
                    {
                        // Back to the game rather than left on old orders.
                        side.Ships.ReleaseAll("an error");
                        throw;
                    }
                });
            }
            tacview.Planned(side.Name, plan, id => NameOf(id, null));
            UpdateTasks(side, plan);
            Version++;

            var supplies = string.Join(", ", plan.Supply.ToArray());
            if (supplies != side.Supplies)
            {
                side.Supplies = supplies;
                Plugin.Log.LogInfo("[supply] " + side.Name + ": " + (supplies.Length == 0 ? "nothing" : supplies));
            }

            var signature = PlanLog.Signature(plan);
            if (signature == side.Signature)
                return;
            side.Signature = signature;
            Write(Plugin.Log, side);
        }

        private void UpdateTasks(Side side, Plan plan)
        {
            var now = Time.timeSinceLevelLoad;
            Func<BoardTask, TaskVerdict> judge = null;
            var shown = plan;
            if (Plugin.TasksEnabled.Value)
            {
                units.Refresh();
                var facts = new TaskFacts(side.Hq, side.Name, side.Memory, intel, units, blasts, now);
                judge = task =>
                {
                    try
                    {
                        return side.Judge.Judge(task, facts);
                    }
                    catch (Exception e)
                    {
                        LogOnce("judge " + task.Type, e);
                        return TaskVerdict.Unmet;
                    }
                };
            }
            else
            {
                // Takes every task off the board.
                shown = new Plan { Stance = plan.Stance };
            }
            // Names go without a grid reference: each player's own map adds it.
            Settle(side, side.Board.Update(
                shown, now, side.Hq.factionPlayers.Count, (id, at) => NameOf(id, null), judge, plan));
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
