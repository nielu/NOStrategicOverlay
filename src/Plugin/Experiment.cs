using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Temporary test harness: does an order given by a mod stick? Orders the units selected on the map to the
    /// cursor and logs what becomes of the order, restricts what launchers and ship missiles fire on, and
    /// releases and buys vehicles. Host only, off by default. Its parts fail one by one.
    /// </summary>
    internal static partial class OrderExperiment
    {
        private const string Tag = "[experiment] ";
        private const float PollSeconds = 1f;
        private const float StatusSeconds = 15f;
        private const float VehicleArrive = 50f;
        private const float AircraftArrive = 1000f;
        private const float CursorPickPixels = 25f;

        private class Tracked
        {
            public Unit Unit;
            public string Name;
            public OrderRecord Record;
            public GlobalPosition Ordered;
            /// <summary>The destination the unit had right after the order. Unused for aircraft.</summary>
            public GlobalPosition Accepted;
            public bool WasAccepted;
            /// <summary>The enemy an aircraft was told to prefer; null for a point order.</summary>
            public Unit Target;
            public bool HasTarget;
            public UnitCommand.ProcessCommand OnCommand;
            public int PositionCalls;
            public int ObjectiveCalls;
            public int TargetCalls;
            public int Overridden;
            public int RetargetsBlocked;
            public bool OutOfAmmo;
            public string LastChoice = "-";
            public string LastSeen;
        }

        private static readonly Dictionary<Unit, Tracked> Orders = new Dictionary<Unit, Tracked>();

        /// <summary>The unit is one the harness is watching, so the commander leaves it alone.</summary>
        internal static bool Holds(Unit unit)
        {
            return Orders.ContainsKey(unit) || Restrictions.ContainsKey(unit) || Watched(unit);
        }
        private static readonly List<Tracked> Scratch = new List<Tracked>();
        private static readonly Dictionary<Type, FieldInfo> TargetFields = new Dictionary<Type, FieldInfo>();

        private static ConfigEntry<bool> enabled;
        private static ConfigEntry<KeyCode> key;
        private static ConfigEntry<float> contactKm;

        private static FieldInfo navigateField;
        private static FieldInfo commandedField;
        private static FieldInfo vehiclePathField;
        private static FieldInfo routeWaypointsField;
        private static FieldInfo routeNodesField;
        private static FieldInfo shipDestinationField;
        private static FieldInfo shipCommandedField;
        private static FieldInfo deployRangeField;
        private static FieldInfo pilotDestinationField;

        /// <summary>The harness is enabled.</summary>
        private static bool on;
        /// <summary>Orders work.</summary>
        private static bool ready;
        private static readonly ErrorThrottle Errors = new ErrorThrottle();
        private static object mission;
        private static double missionStart;
        private static float nextPoll;
        private static float nextStatus;

        public static void Bind(ConfigFile config)
        {
            enabled = config.Bind("Experiment", "Enabled", false,
                "Test harness: order the units selected on the map and log whether the order holds. Host only");
            key = config.Bind("Experiment", "Key", KeyCode.F8,
                "Order to the cursor; with Shift the plain order only; with Ctrl release all");
            contactKm = config.Bind("Experiment", "ContactKm", 10f,
                "An aircraft sent to a point ignores targets farther than this (km)");
            supplyKey = config.Bind("Experiment", "SupplyKey", KeyCode.F9,
                "Release one vehicle from stock at the depot nearest the cursor; with Shift hold back the game's "
                    + "own releases; with Ctrl buy the next convoy");
            if (!enabled.Value)
                return;
            on = true;
            BindOrders();
            BindStrikes();
            BindSupply();
        }

        private static void BindOrders()
        {
            if (ExperimentRules.Clashes((int)key.Value, (int)Plugin.ToggleKey.Value, (int)Plugin.DumpKey.Value))
            {
                Plugin.Log.LogWarning(Tag + "orders off: Key " + key.Value + " is already used by the overlay");
                return;
            }

            try
            {
                navigateField = Field(typeof(GroundVehicle), "navigateToObjectives");
                commandedField = Field(typeof(GroundVehicle), "commandedDestination");
                vehiclePathField = Field(typeof(GroundVehicle), "pathfinder");
                routeWaypointsField = Field(typeof(PathfindingAgent), "waypoints");
                routeNodesField = Field(typeof(PathfindingAgent), "nodes");
                shipDestinationField = Field(typeof(ShipAI), "destination");
                shipCommandedField = Field(typeof(ShipAI), "commandedDestination");
                deployRangeField = Field(typeof(AssaultCarrierAI), "inDeployRange");
                pilotDestinationField = Field(typeof(PilotBaseState), "destination");
                InstallPatches();
                ready = true;
                Plugin.Log.LogInfo(Tag + "on: key=" + key.Value + " contactKm=" + Number(contactKm.Value));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + "orders off: " + e);
            }
        }

        private static FieldInfo Field(Type type, string name)
        {
            var field = AccessTools.Field(type, name);
            if (field == null)
                throw new MissingFieldException(type.Name, name);
            return field;
        }

        public static void Update()
        {
            if (!on)
                return;
            Guard("mission change", ResetOnNewMission);
            if (ready)
            {
                Guard("order key", ReadOrderKey);
                Guard("orders", PollOrders);
                Guard("targets", PollStrikes);
            }
            Guard("supply key", ReadSupplyKey);
            Guard("releases", PollReleases);
            Guard("funds", LogSides);
        }

        /// <summary>A failure in one part must not stop the others.</summary>
        private static void Guard(string part, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                if (Errors.ShouldLog(part + e.Message, Time.unscaledTime))
                    Plugin.Log.LogError(Tag + part + " failed: " + e);
            }
        }

        private static bool Shift()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

        private static bool Ctrl()
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        }

        private static void ReadOrderKey()
        {
            if (!Input.GetKeyDown(key.Value))
                return;
            var action = ExperimentRules.ActionFor(Shift(), Ctrl());
            if (action == ExperimentAction.Release)
                Clear("released by key");
            else
                OrderSelected(action == ExperimentAction.Hold ? OrderMethod.Hold : OrderMethod.Plain);
        }

        private static void PollOrders()
        {
            if (Orders.Count == 0 || Time.unscaledTime < nextPoll)
                return;
            nextPoll = Time.unscaledTime + PollSeconds;
            var status = Time.unscaledTime >= nextStatus;
            if (status)
                nextStatus = Time.unscaledTime + StatusSeconds;
            Poll(status);
        }

        private static void ResetOnNewMission()
        {
            var state = Orders.Count > 0 || Restrictions.Count > 0 || SupplyState();
            if (!state || !MissionChanged())
                return;
            if (Orders.Count > 0 || Restrictions.Count > 0)
                Clear("mission changed");
            ResetSupply();
        }

        /// <summary>Which mission what the harness holds belongs to.</summary>
        private static void Remember()
        {
            mission = MissionManager.CurrentMission;
            missionStart = NetworkSceneSingleton<MissionManager>.i.multiplayerStartTime;
        }

        private static bool MissionChanged()
        {
            var manager = NetworkSceneSingleton<MissionManager>.i;
            return !MissionManager.IsRunning || manager == null
                || !ReferenceEquals(mission, MissionManager.CurrentMission)
                || missionStart != manager.multiplayerStartTime;
        }

        private static void OrderSelected(OrderMethod method)
        {
            var label = method == OrderMethod.Hold ? "hold" : "plain";
            FactionHQ hq;
            var map = SceneSingleton<DynamicMap>.i;
            GlobalPosition cursor;
            if (!GameReader.IsHost)
            {
                Info("no order: not the host");
                return;
            }
            if (!GameManager.GetLocalHQ(out hq) || !MissionManager.IsRunning
                || NetworkSceneSingleton<MissionManager>.i == null)
            {
                Info("no order: no faction or no running mission");
                return;
            }
            if (map == null || !DynamicMap.mapMaximized || !map.TryGetCursorCoordinates(out cursor))
            {
                Info("no order: open the map and put the cursor on it");
                return;
            }

            ResetOnNewMission();
            Remember();
            var enemy = EnemyUnderCursor(hq);
            Info(label + " order: selected=" + map.selectedIcons.Count + " cursor=" + Place(cursor)
                + " enemyUnderCursor=" + (enemy != null ? Describe(enemy) : "none"));

            foreach (var icon in map.selectedIcons)
            {
                var unitIcon = icon as UnitMapIcon;
                var unit = unitIcon != null ? unitIcon.unit : null;
                if (unit == null || unit.disabled || unit.NetworkHQ != hq)
                {
                    Info("skip " + (unit != null ? Describe(unit) : "a non-unit")
                        + ": not a live friendly unit");
                    continue;
                }
                try
                {
                    var vehicle = unit as GroundVehicle;
                    var ship = unit as Ship;
                    var aircraft = unit as Aircraft;
                    if (TryStrikeOrder(unit, method, enemy))
                        continue;
                    if (vehicle != null)
                        OrderVehicle(vehicle, method, cursor);
                    else if (ship != null)
                        OrderShip(ship, method, cursor);
                    else if (aircraft != null)
                        OrderAircraft(aircraft, method, cursor, enemy);
                    else
                        Info("skip " + Describe(unit) + ": not a vehicle, ship or aircraft");
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + "order failed for " + Describe(unit) + ": " + e);
                }
            }
            // The first status comes a full period after the latest order.
            nextStatus = Time.unscaledTime + StatusSeconds;
        }

        /// <summary>Removes any earlier order so that its watcher does not report the new one.</summary>
        private static Tracked Forget(Unit unit)
        {
            Tracked previous;
            if (!Orders.TryGetValue(unit, out previous))
                return null;
            Unsubscribe(previous);
            Orders.Remove(unit);
            return previous;
        }

        private static void OrderVehicle(GroundVehicle vehicle, OrderMethod method, GlobalPosition point)
        {
            var own = vehicle.GetComponentInChildren<MobileArtilleryAI>(true) != null ? "MobileArtilleryAI"
                : vehicle.GetComponentInChildren<RearmVehicleAI>(true) != null ? "RearmVehicleAI"
                : vehicle.GetComponentInChildren<Repairer>(true) != null ? "Repairer"
                : vehicle.GetComponentInChildren<WreckCollector>(true) != null ? "WreckCollector"
                : null;
            if (own != null)
            {
                Info("skip " + Describe(vehicle) + ": has its own " + own);
                return;
            }

            // The cursor is at height 0, and an off-road order keeps that height: the vehicle would circle
            // below or above it. GetDryPosition is what a player's order goes through.
            var agent = (PathfindingAgent)vehiclePathField.GetValue(vehicle);
            var cursor = point;
            point = agent.GetDryPosition(vehicle.GlobalPosition(), cursor);
            var moved = Off(cursor, point);
            if (moved > 1f)
                Info("moved " + Describe(vehicle) + ": the point is in water, " + Place(cursor) + " -> "
                    + Place(point) + " by " + Number(moved));

            GroundOrderRunner.Surrender(vehicle);
            var previous = Forget(vehicle);
            var current = (bool)navigateField.GetValue(vehicle);
            var record = OrderRecord.Next(previous != null ? previous.Record : null, method, current);
            navigateField.SetValue(vehicle, record.Flag);

            var commanded = (bool)commandedField.GetValue(vehicle);
            var onBridge = OnBridge(vehicle);
            var before = vehicle.GetDestination();
            vehicle.UnitCommand.SetDestination(point, playerCommand: false);
            var tracked = Track(vehicle, record, point, before, vehicle.GetDestination());

            GlobalPosition objective;
            var objectiveText = MissionPosition.TryGetClosestPosition(vehicle, out objective)
                ? Number(Off(point, objective)) : "none";
            Info("order " + Describe(vehicle) + " method=" + method + " ordered=" + Place(point)
                + " height=" + Number(point.y)
                + " destination=" + Place(tracked.Accepted) + " accepted=" + tracked.WasAccepted
                + " dist=" + Number(Off(vehicle.GlobalPosition(), point))
                + " navigateToObjectives=" + current + "->" + record.Flag
                + " commandedBefore=" + commanded + " hold=" + vehicle.GetHoldPosition()
                + " onBridge=" + onBridge + " route=" + Route(vehicle)
                + " pointToObjective=" + objectiveText);
            if (commanded)
                Info("note " + Describe(vehicle) + ": already had a commanded destination, so the game does not "
                    + "re-target it; it is no use as a control");
            if (!tracked.WasAccepted)
                Info("ignored " + Describe(vehicle) + ": destination unchanged, onBridge=" + onBridge);
        }

        private static void OrderShip(Ship ship, OrderMethod method, GlobalPosition point)
        {
            var ai = ship.unitAI as ShipAI;
            if (ai == null)
            {
                Info("skip " + Describe(ship) + ": no ShipAI");
                return;
            }
            FleetRunner.Surrender(ship);
            var previous = Forget(ship);
            var holding = ship.holdPosition;
            var record = OrderRecord.Next(previous != null ? previous.Record : null, method, holding);
            var commanded = (bool)shipCommandedField.GetValue(ai);
            var before = (GlobalPosition)shipDestinationField.GetValue(ai);
            ship.UnitCommand.SetDestination(point, playerCommand: false);
            var tracked = Track(ship, record, point, before, (GlobalPosition)shipDestinationField.GetValue(ai));
            ship.SetHoldPosition(record.ShipHold);

            var follower = ship.IsUnitGroupFollower();
            Info("order " + Describe(ship) + " method=" + method + " ai=" + ai.GetType().Name
                + " state=" + ai.state + " ordered=" + Place(point) + " destination=" + Place(tracked.Accepted)
                + " accepted=" + tracked.WasAccepted + " offOrdered=" + Number(Off(point, tracked.Accepted))
                + " dist=" + Number(Off(ship.GlobalPosition(), point)) + " commandedBefore=" + commanded
                + " hold=" + holding + "->" + ship.holdPosition + " groupFollower=" + follower);
            if (!tracked.WasAccepted)
                Info("ignored " + Describe(ship) + ": destination unchanged, groupFollower=" + follower);
        }

        private static void OrderAircraft(Aircraft aircraft, OrderMethod method, GlobalPosition point, Unit enemy)
        {
            var pilot = aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            if (aircraft.Player != null || pilot == null || pilot.playerControlled
                || pilot.currentState is PilotPlayerState)
            {
                Info("skip " + Describe(aircraft) + ": not AI piloted");
                return;
            }
            if (method == OrderMethod.Plain)
            {
                var old = Forget(aircraft);
                if (old != null)
                    Restore(old);
                Info("skip " + Describe(aircraft) + ": aircraft have no plain order; any hold order is released");
                return;
            }

            var previous = Forget(aircraft);
            var record = OrderRecord.Next(previous != null ? previous.Record : null, method,
                pilot.flightInfo.EnemyContact);
            var terrain = point;
            RaycastHit hit;
            if (PathfindingAgent.RaycastTerrain(point, out hit))
                terrain = hit.point.ToGlobalPosition();
            // Over water the ray hits the sea bed.
            terrain.y = Mathf.Max(terrain.y, Datum.SeaLevel.y);
            var tracked = new Tracked
            {
                Unit = aircraft,
                Name = Describe(aircraft),
                Record = record,
                Ordered = terrain,
                Target = enemy,
                HasTarget = enemy != null,
                WasAccepted = true
            };
            Orders[aircraft] = tracked;
            if (enemy == null)
                pilot.flightInfo.EnemyContact = false;
            Info("order " + tracked.Name + (enemy != null ? " mode=target " + Describe(enemy) : " mode=point")
                + " ordered=" + Place(terrain) + " enemyContactBefore=" + record.OriginalFlag);
            LogAircraft(tracked, aircraft, "at-order");
        }

        private static Tracked Track(Unit unit, OrderRecord record, GlobalPosition ordered, GlobalPosition before,
            GlobalPosition after)
        {
            var tracked = new Tracked
            {
                Unit = unit,
                Name = Describe(unit),
                Record = record,
                Ordered = ordered,
                Accepted = after,
                WasAccepted = ExperimentRules.Accepted(Off(ordered, after), Off(before, after))
            };
            tracked.OnCommand = (ref UnitCommand.Command command) => OnCommand(tracked, command);
            ((ICommandable)unit).UnitCommand.ProcessSetDestination += tracked.OnCommand;
            Orders[unit] = tracked;
            return tracked;
        }

        private static void Unsubscribe(Tracked tracked)
        {
            var commandable = tracked.Unit as ICommandable;
            if (tracked.OnCommand != null && tracked.Unit != null && commandable.UnitCommand != null)
                commandable.UnitCommand.ProcessSetDestination -= tracked.OnCommand;
        }

        /// <summary>Someone else called SetDestination on an ordered unit. The unit has handled it already.</summary>
        private static void OnCommand(Tracked tracked, UnitCommand.Command command)
        {
            try
            {
                var vehicle = tracked.Unit as GroundVehicle;
                string outcome;
                if (vehicle != null)
                {
                    outcome = " applied=" + (Off(vehicle.GetDestination(), command.position) <= 1f)
                        + " onBridge=" + OnBridge(vehicle);
                }
                else
                {
                    // A ship moves the point into water, so there is no exact match to test for.
                    var ai = ((Ship)tracked.Unit).unitAI as ShipAI;
                    var destination = (GlobalPosition)shipDestinationField.GetValue(ai);
                    outcome = " shipDestination=" + Place(destination)
                        + " offCommand=" + Number(Off(destination, command.position));
                }
                Info("command " + tracked.Name + " t=" + Number(command.time) + " to=" + Place(command.position)
                    + " from=" + (command.FromPlayer ? "player" : "game") + " by=" + Callers()
                    + outcome);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + e);
            }
        }

        private static string Callers()
        {
            var names = new List<string>();
            var trace = new StackTrace(false);
            for (var i = 0; i < trace.FrameCount && names.Count < 3; i++)
            {
                var method = trace.GetFrame(i).GetMethod();
                var type = method != null ? method.DeclaringType : null;
                if (type == null || type == typeof(UnitCommand) || type == typeof(OrderExperiment)
                    || (type.DeclaringType == typeof(OrderExperiment)))
                    continue;
                names.Add(type.Name + "." + method.Name);
            }
            return string.Join("<", names.ToArray());
        }

        private static void Poll(bool status)
        {
            Scratch.Clear();
            Scratch.AddRange(Orders.Values);
            foreach (var tracked in Scratch)
            {
                if (tracked.Unit == null || tracked.Unit.disabled)
                {
                    Info("gone " + tracked.Name + ": destroyed or removed");
                    Unsubscribe(tracked);
                    Orders.Remove(tracked.Unit);
                    continue;
                }
                var aircraft = tracked.Unit as Aircraft;
                if (aircraft != null)
                    PollAircraft(tracked, aircraft, status);
                else
                    PollSurface(tracked, status);
            }
        }

        private static void PollSurface(Tracked tracked, bool status)
        {
            var vehicle = tracked.Unit as GroundVehicle;
            var ship = tracked.Unit as Ship;
            var ai = ship != null ? ship.unitAI as ShipAI : null;
            var destination = vehicle != null
                ? vehicle.GetDestination()
                : (GlobalPosition)shipDestinationField.GetValue(ai);
            var details = vehicle != null
                ? " onBridge=" + OnBridge(vehicle) + " route=" + Route(vehicle) + " hold=" + vehicle.GetHoldPosition()
                    + " commanded=" + commandedField.GetValue(vehicle)
                    + " navigateToObjectives=" + navigateField.GetValue(vehicle)
                : " state=" + ai.state + " hold=" + ship.holdPosition
                    + " commanded=" + shipCommandedField.GetValue(ai) + " groupFollower=" + ship.IsUnitGroupFollower()
                    + " retargetsBlocked=" + tracked.RetargetsBlocked;

            if (!tracked.Record.Replaced && Off(destination, tracked.Accepted) > 1f)
            {
                tracked.Record.Replaced = true;
                Info("replaced " + tracked.Name + " was=" + Place(tracked.Accepted) + " now=" + Place(destination)
                    + " nowFromSelf=" + Number(Off(tracked.Unit.GlobalPosition(), destination)) + details);
            }
            if (!status)
                return;
            var distance = Off(tracked.Unit.GlobalPosition(), tracked.Ordered);
            var arrive = ship != null ? ship.maxRadius + 100f + Off(tracked.Ordered, tracked.Accepted) : VehicleArrive;
            Info("status " + tracked.Name + " method=" + tracked.Record.Method + " "
                + ExperimentRules.Judge(tracked.WasAccepted, tracked.Record.Replaced, distance, tracked.Unit.speed,
                    arrive)
                + " t=" + Now() + " dist=" + Number(distance) + " destination=" + Place(destination)
                + " destinationOff=" + Number(Off(destination, tracked.Ordered))
                + " speed=" + Number(tracked.Unit.speed) + details);
        }

        private static void PollAircraft(Tracked tracked, Aircraft aircraft, bool status)
        {
            if (aircraft.Player != null)
            {
                Info("gone " + tracked.Name + ": now flown by a player");
                Orders.Remove(aircraft);
                return;
            }
            if (tracked.HasTarget && (tracked.Target == null || tracked.Target.disabled))
            {
                Info("done " + tracked.Name + ": the ordered target is destroyed");
                Orders.Remove(aircraft);
                Restore(tracked);
                return;
            }

            var pilot = aircraft.pilots[0];
            var state = pilot.currentState;
            var target = CurrentTarget(state);
            var seen = (state != null ? state.GetType().Name + "/" + state.GetCurrentState() : "none")
                + "|" + (target != null ? target.persistentID.ToString() : "-")
                + "|" + pilot.flightInfo.EnemyContact + "|" + tracked.OutOfAmmo + "|" + LowFuel(aircraft);
            if (tracked.LastSeen != seen)
                LogAircraft(tracked, aircraft, "change");
            else if (status)
                LogAircraft(tracked, aircraft, "status");
            tracked.LastSeen = seen;
        }

        private static void LogAircraft(Tracked tracked, Aircraft aircraft, string kind)
        {
            var pilot = aircraft.pilots[0];
            var state = pilot.currentState;
            var target = CurrentTarget(state);
            var point = tracked.Ordered;
            if (tracked.HasTarget && tracked.Target != null)
                aircraft.NetworkHQ.TryGetKnownPosition(tracked.Target, out point);
            var distance = Off(aircraft.GlobalPosition(), point);
            var aiDestination = state != null
                ? (GlobalPosition)pilotDestinationField.GetValue(state) : default(GlobalPosition);
            Info(kind + " " + tracked.Name + " mode=" + (tracked.HasTarget ? "target" : "point") + " t=" + Now()
                + " state=" + (state != null ? state.GetType().Name + " \"" + state.GetCurrentState() + "\"" : "none")
                + " target=" + (target != null
                    ? Describe(target) + " at " + Number(Off(aircraft.GlobalPosition(), target.GlobalPosition()))
                    : "none")
                + " dist=" + Number(distance) + (distance <= AircraftArrive ? " AT-POINT" : "")
                + " aiDestination=" + Place(aiDestination) + " aiDestinationOff=" + Number(Off(aiDestination, point))
                + " radarAlt=" + Number(aircraft.radarAlt) + " fuel=" + aircraft.GetFuelLevel().ToString(
                    "0.00", CultureInfo.InvariantCulture) + " lowFuel=" + LowFuel(aircraft)
                + " outOfAmmo=" + tracked.OutOfAmmo + " enemyContact=" + pilot.flightInfo.EnemyContact
                + " calls[position=" + tracked.PositionCalls + " objective=" + tracked.ObjectiveCalls
                + " chooseTarget=" + tracked.TargetCalls + "] overridden=" + tracked.Overridden
                + " lastChoice=" + tracked.LastChoice);
        }

        private static bool LowFuel(Aircraft aircraft)
        {
            return aircraft.GetFuelLevel() < aircraft.GetAircraftParameters().lowFuelThreshold;
        }

        private static Unit CurrentTarget(PilotBaseState state)
        {
            if (state == null)
                return null;
            FieldInfo field;
            var type = state.GetType();
            if (!TargetFields.TryGetValue(type, out field))
                TargetFields[type] = field = type.GetField("currentTarget",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            var target = field != null ? field.GetValue(state) as Unit : null;
            return target != null ? target : null;
        }

        private static void Clear(string why)
        {
            if (Orders.Count == 0 && Restrictions.Count == 0)
            {
                Info(why + ": nothing was ordered");
                return;
            }
            Info(why + ": " + Orders.Count + " orders, " + Restrictions.Count + " fire restrictions");
            var sameMission = !MissionChanged();
            foreach (var tracked in Orders.Values)
            {
                Unsubscribe(tracked);
                if (sameMission)
                    Restore(tracked);
            }
            Orders.Clear();
            ClearStrikes();
        }

        private static void Restore(Tracked tracked)
        {
            if (tracked.Unit == null || tracked.Unit.disabled)
                return;
            var vehicle = tracked.Unit as GroundVehicle;
            var aircraft = tracked.Unit as Aircraft;
            var ship = tracked.Unit as Ship;
            if (ship != null)
            {
                ship.SetHoldPosition(tracked.Record.OriginalFlag);
                Info("restored " + tracked.Name + " holdPosition=" + tracked.Record.OriginalFlag);
            }
            else if (vehicle != null)
            {
                navigateField.SetValue(vehicle, tracked.Record.OriginalFlag);
                Info("restored " + tracked.Name + " navigateToObjectives=" + tracked.Record.OriginalFlag);
            }
            else if (aircraft != null && tracked.Record.OriginalFlag)
            {
                aircraft.pilots[0].flightInfo.EnemyContact = true;
            }
        }

        private static Unit EnemyUnderCursor(FactionHQ hq)
        {
            Unit nearest = null;
            var best = CursorPickPixels * CursorPickPixels;
            var mouse = (Vector2)Input.mousePosition;
            foreach (var entry in hq.trackingDatabase)
            {
                Unit unit;
                UnitMapIcon icon;
                if (!entry.Value.TryGetUnit(out unit) || unit == null || unit.disabled || unit.NetworkHQ == null
                    || unit.NetworkHQ == hq || !DynamicMap.TryGetMapIcon(unit, out icon)
                    || !icon.gameObject.activeInHierarchy)
                    continue;
                var distance = ((Vector2)icon.transform.position - mouse).sqrMagnitude;
                if (distance > best)
                    continue;
                best = distance;
                nearest = unit;
            }
            return nearest;
        }

        private static bool OnBridge(GroundVehicle vehicle)
        {
            var agent = (PathfindingAgent)vehiclePathField.GetValue(vehicle);
            return agent != null && agent.IsOnBridge();
        }

        /// <summary>Waypoints and road nodes left; 0/0 far from the destination means there is no route.</summary>
        private static string Route(GroundVehicle vehicle)
        {
            var agent = vehiclePathField.GetValue(vehicle);
            if (agent == null)
                return "?";
            return ((System.Collections.ICollection)routeWaypointsField.GetValue(agent)).Count + "/"
                + ((System.Collections.ICollection)routeNodesField.GetValue(agent)).Count;
        }

        private static float Off(GlobalPosition a, GlobalPosition b)
        {
            return ExperimentRules.Distance(a.x, a.z, b.x, b.z);
        }

        private static string Describe(Unit unit)
        {
            return "id=" + unit.persistentID + " \"" + (unit.definition != null ? unit.definition.unitName : "?")
                + "\"";
        }

        private static string Now()
        {
            var manager = NetworkSceneSingleton<MissionManager>.i;
            return manager != null ? Number(manager.MissionTime) : "?";
        }

        private static string Place(GlobalPosition position)
        {
            return Number(position.x) + "," + Number(position.z);
        }

        private static string Number(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        private static void Info(string message)
        {
            Plugin.Log.LogInfo(Tag + message);
        }
    }
}
