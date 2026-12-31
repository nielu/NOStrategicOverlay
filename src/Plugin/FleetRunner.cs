using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Places one side's idle warships, on the host. An order is a destination, the ship's own choice of one
    /// turned off, and a course of straight legs, only over water that was looked at: the game's sea lanes are
    /// not used, as with none that leads there a ship sails straight ahead. Everything that decides where and
    /// which way is in Core.Fleet; whose a ship is in Core.CommandClaims; when to give up in Core.GroundOrders.
    /// </summary>
    internal class FleetRunner
    {
        private const string Tag = "[ships] ";
        /// <summary>Water shallower than this, or than the keel and UnderKeel more, is not sailed (metres).</summary>
        private const float MinDepth = 15f;
        private const float UnderKeel = 8f;
        /// <summary>Kept free of shore beside a course, beyond the ship's own size.</summary>
        private const float Beside = 150f;
        /// <summary>Between the soundings along a course.</summary>
        private const float Sounding = 150f;
        /// <summary>Kept free of shore around a station.</summary>
        private const float Room = 500f;
        /// <summary>How often a ship under way has the water ahead looked at again.</summary>
        private const float LookSeconds = 5f;
        /// <summary>This near a turning point a ship may make for the next.</summary>
        private const float TurnAt = Room;
        /// <summary>What a line of sight is remembered for, across (metres).</summary>
        private const float SightCell = 250f;
        /// <summary>Above the water: what a ship shows of itself to a gun ashore.</summary>
        private const float Superstructure = 15f;

        private class Tracked
        {
            public Ship Ship;
            public ShipAI Ai;
            /// <summary>The ship's hold as it was, which is what it goes back to.</summary>
            public bool Hold;
            public GlobalPosition Ordered;
            /// <summary>The turning points and the destination, and which of them it is making for.</summary>
            public List<GlobalPosition> Course;
            public int Leg;
            public float Looked;
            public bool Arrived;
            public UnitCommand.ProcessCommand OnCommand;
        }

        private static readonly FieldInfo CommandedField = AccessTools.Field(typeof(ShipAI), "commandedDestination");
        private static readonly FieldInfo DestinationField = AccessTools.Field(typeof(ShipAI), "destination");
        private static readonly FieldInfo PathfinderField = AccessTools.Field(typeof(ShipAI), "pathfinder");
        private static readonly FieldInfo KeelField = AccessTools.Field(typeof(ShipAI), "keel");
        private static readonly FieldInfo CourseField = AccessTools.Field(typeof(PathfindingAgent), "waypoints");
        private static readonly FieldInfo ScriptField = AccessTools.Field(typeof(Ship), "savedWaypoints");
        /// <summary>Which runner has which ship under orders.</summary>
        private static readonly Dictionary<Ship, FleetRunner> Held = new Dictionary<Ship, FleetRunner>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private readonly string side;
        private readonly GroundOrders orders = new GroundOrders(Fleet.Orders());
        private readonly Dictionary<string, Tracked> tracked = new Dictionary<string, Tracked>();
        private readonly Dictionary<string, Ship> ships = new Dictionary<string, Ship>();
        private readonly Dictionary<string, string> said = new Dictionary<string, string>();
        private readonly CommandClaims claims = new CommandClaims();
        /// <summary>The last destination we gave each ship.</summary>
        private readonly Dictionary<string, MapPoint> sent = new Dictionary<string, MapPoint>();
        /// <summary>Where guns ashore that need to see their target are, as last known.</summary>
        private readonly Dictionary<SeaThreat, Vector3> guns = new Dictionary<SeaThreat, Vector3>();
        private readonly Dictionary<KeyValuePair<SeaThreat, long>, bool> sights =
            new Dictionary<KeyValuePair<SeaThreat, long>, bool>();
        private Fleet fleet;
        private string summary;
        private FactionHQ hq;
        private bool issuing;
        private bool active;

        public FleetRunner(string side)
        {
            this.side = side;
        }

        /// <summary>Without every one of these a ship cannot be told, ordered or given back.</summary>
        public static bool Possible()
        {
            var possible = CommandedField != null && DestinationField != null && PathfinderField != null
                && KeelField != null && CourseField != null && ScriptField != null;
            if (!possible)
                LogOnce("off: the game's ships have changed");
            return possible;
        }

        /// <summary>Someone else in the mod is about to use the ship: it gets its hold back first.</summary>
        public static void Surrender(Ship ship)
        {
            FleetRunner runner;
            if (!Held.TryGetValue(ship, out runner))
                return;
            var id = IntelReader.IdOf(ship);
            runner.orders.Failed(id, Time.timeSinceLevelLoad);
            runner.Release(id, "taken by the experiment", false);
        }

        /// <summary>A new plan: which ships are wanted where. Orders follow from Order.</summary>
        public void Take(FactionHQ own, Plan plan, Fleet fleet)
        {
            active = true;
            hq = own;
            this.fleet = fleet;
            ships.Clear();
            guns.Clear();
            sights.Clear();
            var free = new HashSet<string>();
            var picture = new FleetPicture
            {
                Water = (id, at) => Open(ships[id], at),
                Route = (id, from, to) => Clear(ships[id], from, to),
                Sight = Sees
            };
            var all = 0;
            foreach (var unit in UnitRegistry.allUnits)
            {
                var ship = unit as Ship;
                if (ship == null || ship.disabled || ship.definition == null || ship.NetworkHQ != hq)
                    continue;
                all++;
                try
                {
                    var id = IntelReader.IdOf(ship);
                    // Every ship, so that one left alone is not taken for one that is gone.
                    ships[id] = ship;
                    if (!Free(ship, tracked.ContainsKey(id)) || orders.Blocked(id))
                        continue;
                    free.Add(id);
                    picture.Ships.Add(new Warship
                    {
                        Id = id, Class = ship.definition.name, Position = ToPoint(ship.GlobalPosition()),
                        Power = ship.definition.value, Reach = Reach(ship, float.MaxValue)
                    });
                }
                catch (Exception e)
                {
                    LogOnce("a ship is left to the game: " + e.Message);
                }
            }
            ReadThreats(picture.Threats, fleet);
            foreach (var operation in plan.Operations.Concat(plan.Unmanned))
            {
                if (operation.Kind == OperationKind.Defend)
                    picture.Defend.Add(operation.Position);
            }
            if (plan.MainAttack != null)
                picture.Attack = plan.MainAttack.Position;

            var stations = fleet.Plan(picture).ToDictionary(s => s.Id);
            orders.Want(stations.ToDictionary(s => s.Key, s => s.Value.At));

            foreach (var ship in ships.Where(s => free.Contains(s.Key)))
            {
                Station station;
                var line = !stations.TryGetValue(ship.Key, out station) ? "is left to the game"
                    : (station.Defending ? "covers " : "supports the attack at ") + Place(station.Target);
                string last;
                if (said.TryGetValue(ship.Key, out last) && last == line)
                    continue;
                said[ship.Key] = line;
                Info(ship.Value.definition.unitName + " " + ship.Key + " " + line);
            }
            var counts = all + " ships, " + free.Count + " free to be placed, " + picture.Threats.Count
                + " known threats to them";
            if (all > 0 && counts != summary)
            {
                summary = counts;
                Info(counts);
            }
        }

        /// <summary>Lets go of the ships that are someone else's now or stuck, and keeps the others on course.</summary>
        public void Check()
        {
            var now = Time.timeSinceLevelLoad;
            foreach (var pair in tracked.ToList())
            {
                try
                {
                    Keep(pair.Key, pair.Value, now);
                }
                catch (Exception e)
                {
                    LogOnce("a ship is let go of after an error: " + e);
                    orders.Failed(pair.Key, now);
                    Release(pair.Key, "error", false);
                }
            }
            foreach (var release in orders.Check(now, Read))
                Release(release.Id, release.Reason.ToString(), release.Reason == ReleaseReason.Overridden);
        }

        private void Keep(string id, Tracked order, float now)
        {
            var ship = order.Ship;
            if (ship == null || ship.disabled)
                return;
            if (Off((GlobalPosition)DestinationField.GetValue(order.Ai), order.Ordered) > 50f)
            {
                orders.Replaced(id);
                return;
            }
            var at = ship.GlobalPosition();
            var last = order.Leg == order.Course.Count - 1;
            if (!last)
            {
                var off = Off(at, order.Course[order.Leg]);
                if (off <= ship.maxRadius + 100f
                    || (off <= TurnAt && Clear(ship, ToPoint(at), ToPoint(order.Course[order.Leg + 1]))))
                {
                    order.Leg++;
                    order.Looked = now;
                    last = order.Leg == order.Course.Count - 1;
                    orders.Leg(id, now, ToPoint(order.Course[order.Leg]), Read(id).Value);
                    Steer(order);
                }
            }
            if (last && Off(at, order.Ordered) <= ship.maxRadius + 200f)
            {
                if (!order.Arrived)
                    Info(id + " is on station");
                order.Arrived = true;
                return;
            }
            if (now - order.Looked >= LookSeconds)
            {
                order.Looked = now;
                if (!Clear(ship, ToPoint(at), ToPoint(order.Course[order.Leg])))
                {
                    orders.Failed(id, now);
                    Release(id, "no clear water ahead", false);
                    return;
                }
            }
            // A ship that ran past its station, or drifted off it, stays stopped out there otherwise.
            if (order.Ai.state == ShipAI.ShipAIState.holding)
                order.Ai.state = ShipAI.ShipAIState.navigating;
            // The game drops a point passed close by, and the ship would sail on.
            var agent = (PathfindingAgent)PathfinderField.GetValue(order.Ai);
            if (((List<GlobalPosition>)CourseField.GetValue(agent)).Count == 0)
                Steer(order);
        }

        /// <summary>One leg at a time: given more, the game cuts corners and leaves points out.</summary>
        private static void Steer(Tracked order)
        {
            ((PathfindingAgent)PathfinderField.GetValue(order.Ai)).Shortcut(order.Course[order.Leg]);
        }

        /// <summary>Gives one order if one is due.</summary>
        public void Order()
        {
            var now = Time.timeSinceLevelLoad;
            var request = orders.Next(now, Read);
            if (request == null)
                return;
            try
            {
                Issue(request, now);
            }
            catch (Exception e)
            {
                LogOnce("an order failed: " + e);
                orders.Failed(request.Id, now);
                Release(request.Id, "error", false);
            }
        }

        public void ReleaseAll(string why)
        {
            // Asked often while ships are off.
            if (!active)
                return;
            active = false;
            var held = orders.ReleaseAll();
            var count = tracked.Count;
            foreach (var id in held.Union(tracked.Keys).ToList())
                Release(id, null, false);
            ships.Clear();
            guns.Clear();
            sights.Clear();
            said.Clear();
            summary = null;
            if (count > 0)
                Info("let go of " + count + " ships: " + why);
        }

        private void Issue(OrderRequest request, float now)
        {
            var ship = Find(request.Id);
            var ai = (ShipAI)ship.unitAI;
            // The ship has moved since its station was chosen, so the way is found from where it is now.
            var way = fleet.Course(request.Id, ToPoint(ship.GlobalPosition()), request.To);
            if (way == null || !Clear(ship, ToPoint(ship.GlobalPosition()), way[0]))
            {
                Info(request.Id + " is not ordered: no clear water to " + Place(request.To));
                orders.Failed(request.Id, now);
                Release(request.Id, "no clear water", false);
                return;
            }
            var course = way.Select(Sea).ToList();
            var point = course[course.Count - 1];

            Tracked order;
            if (!tracked.TryGetValue(request.Id, out order))
            {
                order = new Tracked
                {
                    Ship = ship, Ai = ai, Hold = ship.holdPosition, Ordered = point, Looked = now
                };
                var id = request.Id;
                order.OnCommand = (ref UnitCommand.Command command) => OnCommand(id, command);
                ship.UnitCommand.ProcessSetDestination += order.OnCommand;
                tracked.Add(id, order);
                Held[ship] = this;
            }

            Send(request.Id, ship, point);
            order.Course = course;
            order.Leg = 0;
            order.Arrived = false;
            order.Looked = now;
            order.Ordered = (GlobalPosition)DestinationField.GetValue(ai);
            if (Off(order.Ordered, point) > 50f)
            {
                Info(request.Id + " did not take the order");
                orders.Failed(request.Id, now);
                CommandedField.SetValue(ai, false);
                Release(request.Id, "order ignored", true);
                return;
            }
            ship.SetHoldPosition(true);
            Steer(order);
            orders.Issued(request.Id, now, request.To, way[0], Read(request.Id).Value);
            Info(ship.definition.unitName + " " + request.Id + " to " + Place(request.To) + ", "
                + Number(Off(ship.GlobalPosition(), point) / 1000f) + " km off"
                + (way.Count == 1 ? "" : ", by " + string.Join(" ", way.Take(way.Count - 1).Select(Place).ToArray())));
        }

        private static GlobalPosition Sea(MapPoint point)
        {
            return new GlobalPosition(point.X, Datum.SeaLevel.y, point.Z);
        }

        private void Send(string id, Ship ship, GlobalPosition point)
        {
            sent[id] = ToPoint(point);
            issuing = true;
            try
            {
                ship.UnitCommand.SetDestination(point, playerCommand: false);
            }
            finally
            {
                issuing = false;
            }
        }

        /// <summary>Someone else gave an ordered ship a destination; it has handled it already.</summary>
        private void OnCommand(string id, UnitCommand.Command command)
        {
            try
            {
                if (issuing)
                    return;
                if (!command.FromPlayer)
                {
                    orders.Replaced(id);
                    return;
                }
                claims.Ordered(id);
                orders.Failed(id, Time.timeSinceLevelLoad);
                Release(id, "a player's order", true);
            }
            catch (Exception e)
            {
                LogOnce(e.ToString());
            }
        }

        /// <param name="theirs">
        /// The ship has someone else's destination, which stays. Otherwise it is stopped where it is and may
        /// choose for itself again.
        /// </param>
        private void Release(string id, string why, bool theirs)
        {
            Tracked order;
            if (!tracked.TryGetValue(id, out order))
                return;
            tracked.Remove(id);
            try
            {
                var ship = order.Ship;
                // Null once the game has destroyed it.
                if (!ReferenceEquals(ship, null))
                    Held.Remove(ship);
                if (ship == null)
                    return;
                if (ship.UnitCommand != null)
                    ship.UnitCommand.ProcessSetDestination -= order.OnCommand;
                ship.SetHoldPosition(order.Hold);
                if (!theirs && !ship.disabled
                    && Off((GlobalPosition)DestinationField.GetValue(order.Ai), order.Ordered) <= 50f)
                {
                    Send(id, ship, ship.GlobalPosition());
                    CommandedField.SetValue(order.Ai, false);
                }
                if (why != null)
                    Info("let go of " + id + ": " + why);
            }
            catch (Exception e)
            {
                LogOnce("could not let go of a ship: " + e);
            }
        }

        /// <summary>Whether someone else's order stands: see Core.CommandClaims.</summary>
        private bool Claimed(Ship ship)
        {
            var id = IntelReader.IdOf(ship);
            var command = ship.UnitCommand.GetCommandCached();
            ShipCommand? last = null;
            // All zero where there never was one.
            if (command.time != 0f || command.position.x != 0f || command.position.z != 0f)
            {
                last = new ShipCommand
                {
                    Time = command.time, To = ToPoint(command.position), Player = command.FromPlayer
                };
            }
            MapPoint ours;
            return claims.Claimed(
                id, last, ToPoint(ship.GlobalPosition()), sent.TryGetValue(id, out ours) ? ours : (MapPoint?)null,
                ship.maxRadius + Room);
        }

        /// <summary>
        /// A destroyer, frigate, corvette or patrol boat that nobody else is using: not holding, no mission
        /// waypoints, under no one's order and in no formation. Carriers and landing craft never are.
        /// </summary>
        private bool Free(Ship ship, bool held)
        {
            var definition = ship.definition as ShipDefinition;
            if (definition == null || (definition.shipType != ShipType.DDG && definition.shipType != ShipType.FFG
                && definition.shipType != ShipType.FFL && definition.shipType != ShipType.PB))
                return false;
            // Asked first, so that a player's order is seen whatever else is the matter.
            if (Claimed(ship))
                return false;
            var ai = ship.unitAI as ShipAI;
            if (ai == null || ai.GetType() != typeof(ShipAI) || !ship.enabled || OrderExperiment.Holds(ship)
                || ship.unitGroupId != PersistentID.None)
                return false;
            var script = ScriptField.GetValue(ship) as System.Collections.ICollection;
            if (script != null && script.Count > 0)
                return false;
            // Our own order sets both, so they say nothing of a ship under it.
            return held || (!ship.holdPosition && !(bool)CommandedField.GetValue(ai));
        }

        private Ship Find(string id)
        {
            Tracked order;
            if (tracked.TryGetValue(id, out order))
                return order.Ship;
            Ship ship;
            return ships.TryGetValue(id, out ship) ? ship : null;
        }

        private UnitState? Read(string id)
        {
            var ship = Find(id);
            if (ship == null || ship.disabled)
                return null;
            return new UnitState
            {
                Position = ToPoint(ship.GlobalPosition()),
                Free = ship.NetworkHQ == hq && Free(ship, tracked.ContainsKey(id)),
                Speed = ship.speed
            };
        }

        private void ReadThreats(List<SeaThreat> threats, Fleet fleet)
        {
            foreach (var info in hq.trackingDatabase.Values)
            {
                try
                {
                    Unit unit;
                    if (!info.TryGetUnit(out unit) || unit == null || unit.disabled || unit.definition == null
                        || unit.NetworkHQ == null || unit.NetworkHQ == hq
                        || !(unit is Ship || unit is GroundVehicle || unit is Building))
                        continue;
                    var reach = Reach(unit, fleet.CoastReach);
                    if (reach <= 0f)
                        continue;
                    var threat = new SeaThreat
                    {
                        Position = ToPoint(info.lastKnownPosition), Reach = reach, Power = unit.definition.value,
                        Ship = unit is Ship
                    };
                    threats.Add(threat);
                    if (!(unit is Ship) && NeedsSight(unit))
                    {
                        guns[threat] = info.lastKnownPosition.ToLocalPosition()
                            + Vector3.up * Mathf.Max(4f, unit.maxRadius);
                    }
                }
                catch (Exception e)
                {
                    LogOnce("an enemy is left out: " + e.Message);
                }
            }
        }

        private static bool AgainstSurface(WeaponInfo info)
        {
            return info != null && info.effectiveness.antiSurface > 0f && !info.overHorizon && !info.nuclear;
        }

        /// <summary>
        /// Of the type's weapons against what is on the surface. Missiles that reach over the horizon, and
        /// guns that fire over the land farther than can be stayed out of (indirect), are neither a reason to
        /// move closer nor to keep away.
        /// </summary>
        private static float Reach(Unit unit, float indirect)
        {
            var reach = 0f;
            foreach (var station in unit.weaponStations)
            {
                var info = station.WeaponInfo;
                if (AgainstSurface(info)
                    && (info.targetRequirements.lineOfSight || info.targetRequirements.maxRange <= indirect))
                    reach = Mathf.Max(reach, info.targetRequirements.maxRange);
            }
            return reach;
        }

        private static bool NeedsSight(Unit unit)
        {
            return unit.weaponStations.All(
                s => !AgainstSurface(s.WeaponInfo) || s.WeaponInfo.targetRequirements.lineOfSight);
        }

        private bool Sees(SeaThreat threat, MapPoint point)
        {
            Vector3 gun;
            if (!guns.TryGetValue(threat, out gun))
                return true;
            var x = (int)Mathf.Floor(point.X / SightCell);
            var z = (int)Mathf.Floor(point.Z / SightCell);
            var key = new KeyValuePair<SeaThreat, long>(threat, ((long)x << 32) | (uint)z);
            bool seen;
            if (!sights.TryGetValue(key, out seen))
            {
                var at = new GlobalPosition(point.X, Datum.SeaLevel.y + Superstructure, point.Z);
                sights[key] = seen = !Physics.Linecast(gun, at.ToLocalPosition(), PhysicsLayers.StaticsMask);
            }
            return seen;
        }

        private static float Depth(Ship ship)
        {
            var keel = (Transform)KeelField.GetValue(ship.unitAI);
            var draught = keel == null ? 0f : Datum.SeaLevel.y - keel.GlobalPosition().y;
            return Mathf.Max(MinDepth, draught + UnderKeel);
        }

        /// <summary>No ground there at all counts as open sea, as the game has it.</summary>
        private static bool Deep(float x, float z, float depth)
        {
            RaycastHit hit;
            return !PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out hit)
                || hit.point.y < Datum.LocalSeaY - depth;
        }

        /// <summary>Deep water with room around it.</summary>
        private static bool Open(Ship ship, MapPoint at)
        {
            var depth = Depth(ship);
            if (!Deep(at.X, at.Z, depth))
                return false;
            for (var i = 0; i < 8; i++)
            {
                var angle = i * Mathf.PI / 4f;
                if (!Deep(at.X + Room * Mathf.Cos(angle), at.Z + Room * Mathf.Sin(angle), depth))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Whether the ship can sail straight there: the game's own line of sight under water at the keel, and
        /// deep enough along both sides of the hull. Beside the ship itself only the line is looked at, so that
        /// one lying by a shore may leave.
        /// </summary>
        private static bool Clear(Ship ship, MapPoint from, MapPoint to)
        {
            var length = Route.Straight(from, to).Metres;
            if (length <= ship.maxRadius)
                return true;
            var keel = (Transform)KeelField.GetValue(ship.unitAI);
            var y = keel == null ? Datum.SeaLevel.y - 5f : keel.GlobalPosition().y;
            if (!RoadPathfinder.VisibleUnderwater(
                new GlobalPosition(from.X, y, from.Z), new GlobalPosition(to.X, y, to.Z)))
                return false;
            var depth = Depth(ship);
            var alongX = (to.X - from.X) / length;
            var alongZ = (to.Z - from.Z) / length;
            var half = ship.maxRadius + Beside;
            for (var at = ship.maxRadius * 3f; ; at += Sounding)
            {
                var d = Mathf.Min(at, length);
                var x = from.X + alongX * d;
                var z = from.Z + alongZ * d;
                if (!Deep(x, z, depth) || !Deep(x - alongZ * half, z + alongX * half, depth)
                    || !Deep(x + alongZ * half, z - alongX * half, depth))
                    return false;
                if (at >= length)
                    return true;
            }
        }

        private static float Off(GlobalPosition a, GlobalPosition b)
        {
            return Route.Straight(ToPoint(a), ToPoint(b)).Metres;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }

        private static string Place(MapPoint point)
        {
            return Number(point.X) + "," + Number(point.Z);
        }

        private static string Number(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        private void Info(string message)
        {
            Plugin.Log.LogInfo(Tag + side + " " + message);
        }

        private static void LogOnce(string message)
        {
            if (Logged.Add(message))
                Plugin.Log.LogWarning(Tag + message);
        }
    }
}
