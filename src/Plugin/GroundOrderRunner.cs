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
    /// Carries out one side's plan with its idle vehicles, on the host. An order is the plain one plus the
    /// vehicle's own objective-seeking turned off; that flag is put back whenever a vehicle is let go of.
    /// Everything that decides is in Core.GroundOrders.
    /// </summary>
    internal class GroundOrderRunner
    {
        private const string Tag = "[orders] ";

        private class Tracked
        {
            public GroundVehicle Vehicle;
            /// <summary>The flag as it was, which is also what it goes back to.</summary>
            public bool Flag;
            public GlobalPosition Ordered;
            public UnitCommand.ProcessCommand OnCommand;
        }

        private static readonly FieldInfo NavigateField =
            AccessTools.Field(typeof(GroundVehicle), "navigateToObjectives");
        private static readonly FieldInfo PathfinderField =
            AccessTools.Field(typeof(GroundVehicle), "pathfinder");
        /// <summary>Which runner has which vehicle under orders.</summary>
        private static readonly Dictionary<GroundVehicle, GroundOrderRunner> Held =
            new Dictionary<GroundVehicle, GroundOrderRunner>();
        private static bool warned;

        private readonly string side;
        private readonly GroundOrders orders = new GroundOrders(new OrderOptions());
        private readonly Dictionary<string, Tracked> tracked = new Dictionary<string, Tracked>();
        private readonly Dictionary<string, GroundVehicle> vehicles = new Dictionary<string, GroundVehicle>();
        private readonly List<GroundVehicle> artillery = new List<GroundVehicle>();
        /// <summary>Where vehicles may stand at each base, found once; null where nowhere.</summary>
        private readonly Dictionary<string, Park> parking = new Dictionary<string, Park>();
        private FactionHQ hq;
        private bool issuing;
        /// <summary>There is a plan being carried out.</summary>
        private bool active;

        public GroundOrderRunner(string side)
        {
            this.side = side;
        }

        /// <summary>
        /// Without a way to tell who else is using a vehicle, or to give it back, none is ordered.
        /// </summary>
        public static bool Possible()
        {
            var possible = NavigateField != null && PathfinderField != null && AdvisorReader.CanTell;
            if (!possible && !warned)
            {
                warned = true;
                Plugin.Log.LogWarning(Tag + "off: the game's vehicle has changed");
            }
            return possible;
        }

        public bool Holds(GroundVehicle vehicle)
        {
            GroundOrderRunner runner;
            return Held.TryGetValue(vehicle, out runner) && runner == this;
        }

        public bool Blocked(string id)
        {
            return orders.Blocked(id);
        }

        /// <summary>Someone else in the mod is about to use the vehicle: it gets its flag back first.</summary>
        public static void Surrender(GroundVehicle vehicle)
        {
            GroundOrderRunner runner;
            if (!Held.TryGetValue(vehicle, out runner))
                return;
            var id = IntelReader.IdOf(vehicle);
            runner.orders.Failed(id, Time.timeSinceLevelLoad);
            runner.Release(id, "taken by the experiment");
        }

        /// <summary>A new plan. Orders follow one at a time, from Order.</summary>
        public void Take(FactionHQ own, Plan plan, List<MissionSite> sites)
        {
            var first = !active;
            active = true;
            hq = own;
            ArtilleryOrders.Clear(this);
            vehicles.Clear();
            artillery.Clear();
            foreach (var unit in UnitRegistry.allUnits)
            {
                var vehicle = unit as GroundVehicle;
                if (vehicle == null || vehicle.disabled || vehicle.definition == null || vehicle.NetworkHQ != hq)
                    continue;
                vehicles[IntelReader.IdOf(vehicle)] = vehicle;
                if (vehicle.GetComponentInChildren<MobileArtilleryAI>(true) != null)
                    artillery.Add(vehicle);
            }

            var parks = new Dictionary<string, Park>();
            foreach (var site in sites.Where(s => s.Kind == SiteKind.Airbase && s.Owner == side))
            {
                Park park;
                if (!parking.TryGetValue(site.Id, out park))
                {
                    parking[site.Id] = park = Parking.Choose(
                        site.Position, site.Radius, Ground.CanWait, Ground.Passable);
                }
                if (park != null)
                    parks[site.Id] = park;
            }
            orders.Update(plan, parks, Read);

            var area = GroundOrders.ArtilleryArea(plan);
            foreach (var vehicle in artillery)
                ArtilleryOrders.Set(vehicle, this, area);

            if (first)
            {
                Plugin.Log.LogInfo(Tag + side + " " + vehicles.Values.Count(v => AdvisorReader.Free(v, Holds(v)))
                    + " of " + vehicles.Count + " vehicles may be ordered, " + artillery.Count + " artillery");
            }
        }

        /// <summary>For the planner: who has arrived where it was sent to gather.</summary>
        public Dictionary<string, string> Waiting()
        {
            return orders.Waiting(Read);
        }

        /// <summary>The vehicles under orders now, each with its id in the plan.</summary>
        public IEnumerable<KeyValuePair<string, GroundVehicle>> UnderOrders()
        {
            return tracked.Select(p => new KeyValuePair<string, GroundVehicle>(p.Key, p.Value.Vehicle));
        }

        /// <summary>Lets go of the vehicles that are someone else's now, or stuck.</summary>
        public void Check()
        {
            foreach (var pair in tracked)
            {
                var vehicle = pair.Value.Vehicle;
                if (vehicle != null && !vehicle.disabled && Off(vehicle.GetDestination(), pair.Value.Ordered) > 1f)
                    orders.Replaced(pair.Key);
            }
            foreach (var release in orders.Check(Time.timeSinceLevelLoad, Read))
                Release(release.Id, release.Reason.ToString());
        }

        /// <summary>Gives one order if one is due; an order costs a road search.</summary>
        public bool Order()
        {
            var now = Time.timeSinceLevelLoad;
            var request = orders.Next(now, Read);
            if (request == null)
                return false;
            try
            {
                Issue(request, now);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + side + " order to " + request.Id + " failed: " + e);
                orders.Failed(request.Id, now);
                Release(request.Id, "error");
            }
            return true;
        }

        public void ReleaseAll(string why)
        {
            // Asked every frame while orders are off.
            if (!active)
                return;
            active = false;
            var held = orders.ReleaseAll();
            var count = tracked.Count;
            foreach (var id in held.Union(tracked.Keys).ToList())
                Release(id, null);
            ArtilleryOrders.Clear(this);
            vehicles.Clear();
            artillery.Clear();
            parking.Clear();
            if (count > 0)
                Plugin.Log.LogInfo(Tag + side + " let go of " + count + " vehicles: " + why);
        }

        private void Issue(OrderRequest request, float now)
        {
            var vehicle = Find(request.Id);
            // The same adjustment as for a player's order: a point in water has no vehicle reaching it.
            var agent = (PathfindingAgent)PathfinderField.GetValue(vehicle);
            var point = agent.GetDryPosition(
                vehicle.GlobalPosition(), new GlobalPosition(request.To.X, 0f, request.To.Z));

            Tracked order;
            if (!tracked.TryGetValue(request.Id, out order))
            {
                order = new Tracked { Vehicle = vehicle, Flag = (bool)NavigateField.GetValue(vehicle) };
                order.Ordered = vehicle.GetDestination();
                var id = request.Id;
                order.OnCommand = (ref UnitCommand.Command command) => OnCommand(id, command);
                vehicle.UnitCommand.ProcessSetDestination += order.OnCommand;
                tracked.Add(id, order);
                Held[vehicle] = this;
            }

            issuing = true;
            try
            {
                vehicle.UnitCommand.SetDestination(point, playerCommand: false);
            }
            finally
            {
                issuing = false;
            }

            // Ignored on a bridge.
            if (Off(vehicle.GetDestination(), point) > 1f)
            {
                orders.Ignored(request.Id, now);
                if (!orders.Holds(request.Id))
                    Release(request.Id, null);
                return;
            }
            NavigateField.SetValue(vehicle, false);
            order.Ordered = vehicle.GetDestination();
            orders.Issued(request.Id, now, request.To, ToPoint(point), Read(request.Id).Value);
            Plugin.Log.LogInfo(Tag + side + " " + request.Id + " to " + Number(point.x) + "," + Number(point.z)
                + " " + request.Why);
        }

        /// <summary>Someone else gave an ordered vehicle a destination; it has handled it already.</summary>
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
                orders.PlayerOrder(id, ToPoint(command.position));
                Release(id, "a player's order");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + e);
            }
        }

        private void Release(string id, string why)
        {
            Tracked order;
            if (!tracked.TryGetValue(id, out order))
                return;
            tracked.Remove(id);
            try
            {
                var vehicle = order.Vehicle;
                // Null once the game has destroyed it.
                if (!ReferenceEquals(vehicle, null))
                    Held.Remove(vehicle);
                if (vehicle == null)
                    return;
                if (vehicle.UnitCommand != null)
                    vehicle.UnitCommand.ProcessSetDestination -= order.OnCommand;
                NavigateField.SetValue(vehicle, order.Flag);
                if (why != null)
                    Plugin.Log.LogInfo(Tag + side + " let go of " + id + ": " + why);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + side + " could not let go of " + id + ": " + e);
            }
        }

        private GroundVehicle Find(string id)
        {
            Tracked order;
            if (tracked.TryGetValue(id, out order))
                return order.Vehicle;
            GroundVehicle vehicle;
            return vehicles.TryGetValue(id, out vehicle) ? vehicle : null;
        }

        private UnitState? Read(string id)
        {
            var vehicle = Find(id);
            if (vehicle == null || vehicle.disabled)
                return null;
            return new UnitState
            {
                Position = ToPoint(vehicle.GlobalPosition()),
                Free = vehicle.NetworkHQ == hq && AdvisorReader.Free(vehicle, Holds(vehicle)),
                Speed = vehicle.speed
            };
        }

        private static float Off(GlobalPosition a, GlobalPosition b)
        {
            return Route.Straight(ToPoint(a), ToPoint(b)).Metres;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }

        private static string Number(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
