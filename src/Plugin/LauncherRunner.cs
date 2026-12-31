using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Reads what one side has and knows for its long-range missiles, and keeps what Core.LaunchControl makes of
    /// it for the fire controls to ask. Enemy units are taken where last seen.
    /// </summary>
    internal class LauncherRunner
    {
        private const string Tag = "[launch] ";
        /// <summary>Fire controls ask seconds apart at least; one picture serves those in between.</summary>
        private const float PlanSeconds = 5f;
        /// <summary>
        /// How far from a launcher without a radar of its own one may be (metres): the game links it to fire
        /// control within 300, which takes a radar within 300.
        /// </summary>
        private const float RadarReach = 600f;
        /// <summary>Product of the weapon's and the unit's anti-missile ratings from which it is a defence.</summary>
        private const float Defends = 0.1f;

        /// <summary>One weapon of a unit type that can shoot down a missile.</summary>
        private class Gun
        {
            public float Range;
            public float MaxSpeed;
            public bool Low;
            public int Soak;
            /// <summary>Fires only by a radar near it.</summary>
            public bool NeedsRadar;
            /// <summary>Sees by the datalink: its own detectors set no limit.</summary>
            public bool Linked;
        }

        private static readonly Dictionary<UnitDefinition, List<Gun>> Guns =
            new Dictionary<UnitDefinition, List<Gun>>();
        private static readonly ConditionalWeakTable<Unit, FireControl[]> Controls =
            new ConditionalWeakTable<Unit, FireControl[]>();
        private static readonly FieldInfo TurretMode =
            AccessTools.Field(typeof(Turret), "targetAcquisitionMode");
        private static readonly FieldInfo DetectorSpeed =
            AccessTools.Field(typeof(TargetDetector), "maxSpeed");
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private readonly string side;
        /// <summary>By fire control: the missiles ordered on each target.</summary>
        private Dictionary<FireControl, Dictionary<PersistentID, int>> orders =
            new Dictionary<FireControl, Dictionary<PersistentID, int>>();
        private readonly Dictionary<FireControl, string> said = new Dictionary<FireControl, string>();
        private string heldBack;
        private float plannedAt = float.NegativeInfinity;

        public LauncherRunner(string side)
        {
            this.side = side;
        }

        /// <summary>
        /// The missiles this fire control may send, by target: empty to hold fire. Null if it is not the
        /// commander's to say.
        /// </summary>
        public Dictionary<PersistentID, int> Orders(
            FactionHQ hq, FireControl control, LaunchControl launch, Plan plan)
        {
            bool strategic;
            var unit = LauncherPatch.UnitOf(control);
            if (unit == null || unit.NetworkHQ != hq || !LauncherPatch.Launches(control, out strategic)
                || OrderExperiment.Holds(unit))
                return null;
            var now = Time.timeSinceLevelLoad;
            if (now - plannedAt >= PlanSeconds || !orders.ContainsKey(control))
            {
                Refresh(hq, launch, plan, now);
                plannedAt = now;
            }
            Dictionary<PersistentID, int> found;
            return orders.TryGetValue(control, out found) ? found : null;
        }

        /// <summary>What was last ordered, for the salvo about to be made of it.</summary>
        public Dictionary<PersistentID, int> Last(FireControl control)
        {
            Dictionary<PersistentID, int> found;
            return orders.TryGetValue(control, out found) ? found : null;
        }

        private void Refresh(FactionHQ hq, LaunchControl launch, Plan plan, float now)
        {
            // Nothing stale is left to size a salvo by if reading fails.
            orders.Clear();
            var picture = new LaunchPicture { Now = now };
            var controls = new Dictionary<string, FireControl>();
            var ids = new Dictionary<string, PersistentID>();
            var names = new Dictionary<string, string>();
            ReadLaunchers(hq, picture, controls);
            ReadEnemy(hq, picture, ids, names);
            ReadFriends(hq, plan, picture);
            var result = launch.Plan(picture);

            var next = controls.ToDictionary(c => c.Value, c => new Dictionary<PersistentID, int>());
            foreach (var order in result.Orders)
            {
                PersistentID id;
                if (!ids.TryGetValue(order.Target, out id))
                    continue;
                next[controls[order.Launcher]][id] = order.Missiles;
            }
            orders = next;

            foreach (var control in controls)
            {
                var mine = result.Orders.Where(o => o.Launcher == control.Key)
                    .Select(o => Name(names, o.Target) + " x" + o.Missiles).ToArray();
                var launcher = picture.Launchers.First(l => l.Id == control.Key);
                var waiting = mine.Length == 0 && launcher.Kind != LauncherKind.Ship && !Escalated();
                var line = mine.Length > 0 ? "may fire on " + string.Join(", ", mine)
                    : "holds fire, " + (waiting
                        ? "escalation is not past the strategic threshold"
                        : "the game offers it " + launcher.Needs.Count + " targets and none is ordered");
                // How many it is offered changes all the time and is no news by itself.
                var reason = mine.Length > 0 || waiting ? line : "holds fire, none is ordered";
                string last;
                if (said.TryGetValue(control.Value, out last) && last == reason)
                    continue;
                said[control.Value] = reason;
                var unit = LauncherPatch.UnitOf(control.Value);
                Info(unit.definition.unitName + " " + IntelReader.IdOf(unit) + " " + line);
            }
            var held = "leaves " + result.Defended + " targets under air defences, " + result.Unsafe
                + " too near own units for a warhead";
            if (held != heldBack && controls.Count > 0)
            {
                heldBack = held;
                Info(held);
            }
        }

        private static string Name(Dictionary<string, string> names, string id)
        {
            string name;
            return names.TryGetValue(id, out name) ? name + " " + id : id;
        }

        private void ReadLaunchers(FactionHQ hq, LaunchPicture picture, Dictionary<string, FireControl> controls)
        {
            var escalated = Escalated();
            var list = new List<TrackingInfo>();
            foreach (var unit in UnitRegistry.allUnits)
            {
                if (unit == null || unit.disabled || unit.NetworkHQ != hq || OrderExperiment.Holds(unit))
                    continue;
                foreach (var control in Controls.GetValue(unit, u => u.GetComponentsInChildren<FireControl>(true)))
                {
                    try
                    {
                        bool strategic;
                        if (control == null || !LauncherPatch.Launches(control, out strategic))
                            continue;
                        var stations = LauncherPatch.Stations(control);
                        if (stations.Count == 0)
                            continue;
                        var info = stations[0].WeaponInfo;
                        var missiles = stations.Sum(s => s.Ammo);
                        var preparing = LauncherPatch.PlanningSalvo(control);
                        var ready = missiles > 0 && !preparing;
                        if (strategic)
                        {
                            // The game's own conditions for a strategic launcher to look for targets.
                            var turrets = LauncherPatch.Turrets(control);
                            ready &= escalated && unit.speed < 1f && turrets.Count > 0
                                && turrets[0].GetWeapon().GetAmmoLoaded() > 0;
                        }
                        var launcher = new Launcher
                        {
                            Id = control.GetInstanceID().ToString(),
                            Kind = info.nuclear ? LauncherKind.Nuclear
                                : strategic ? LauncherKind.Ballistic : LauncherKind.Ship,
                            Position = ToPoint(unit.GlobalPosition()),
                            Missiles = missiles,
                            Speed = info.GetMaxSpeed(),
                            Ready = ready,
                            Preparing = preparing
                        };
                        ReadNeeds(hq, control, unit, stations[0], launcher, list);
                        picture.Launchers.Add(launcher);
                        controls[launcher.Id] = control;
                    }
                    catch (Exception e)
                    {
                        // Not in the picture, so not in the orders: the game chooses for it.
                        LogOnce("a launcher is left to the game", e);
                    }
                }
            }
        }

        private static bool Escalated()
        {
            var manager = NetworkSceneSingleton<MissionManager>.i;
            return manager.currentEscalation > manager.strategicThreshold;
        }

        /// <summary>What the game itself would take on, so that no order is for what it will not fire on.</summary>
        private static void ReadNeeds(
            FactionHQ hq, FireControl control, Unit unit, WeaponStation station, Launcher launcher,
            List<TrackingInfo> list)
        {
            LauncherPatch.Asking = true;
            try
            {
                hq.GetTargetsWithinRange(list, control.transform, LauncherPatch.MaxRange(control), false);
            }
            finally
            {
                LauncherPatch.Asking = false;
            }
            var minimum = station.WeaponInfo.targetRequirements.minRange;
            foreach (var info in list)
            {
                Unit target;
                if (!info.TryGetUnit(out target) || target == null || target.disabled)
                    continue;
                bool waiting;
                var needed = station.WeaponInfo.CalcAttacksNeeded(target) - info.missileAttacks;
                if (needed > 0f
                    && CombatAI.AnalyzeTarget(station, unit, info, out waiting).GetCombinedScore() > 0f
                    && FastMath.Distance(unit.GlobalPosition(), info.lastKnownPosition) >= minimum)
                    launcher.Needs[IntelReader.IdOf(target)] = needed;
            }
        }

        private static void ReadEnemy(
            FactionHQ hq, LaunchPicture picture, Dictionary<string, PersistentID> ids,
            Dictionary<string, string> names)
        {
            var enemies = new List<KeyValuePair<Unit, MapPoint>>();
            var radars = new List<KeyValuePair<Unit, MapPoint>>();
            foreach (var info in hq.trackingDatabase.Values)
            {
                Unit unit;
                if (!info.TryGetUnit(out unit) || unit == null || unit.disabled || unit.definition == null
                    || unit.NetworkHQ == null || unit.NetworkHQ == hq
                    || !(unit is Building || unit is GroundVehicle || unit is Ship))
                    continue;
                var at = ToPoint(info.lastKnownPosition);
                enemies.Add(new KeyValuePair<Unit, MapPoint>(unit, at));
                if (unit.GetComponentInChildren<Radar>(true) != null)
                    radars.Add(new KeyValuePair<Unit, MapPoint>(unit, at));
            }

            foreach (var enemy in enemies)
            {
                var unit = enemy.Key;
                try
                {
                    var id = IntelReader.IdOf(unit);
                    var building = unit.definition as BuildingDefinition;
                    var kind = Kind(unit, building);
                    ids[id] = unit.persistentID;
                    names[id] = unit.definition.unitName;
                    picture.Targets.Add(new LaunchTarget
                    {
                        Id = id, Kind = kind, Position = enemy.Value, Value = unit.definition.value,
                        Strategic = unit.definition.typeIdentity.strategic > 0f, Building = unit is Building
                    });
                    ReadDefences(unit, id, enemy.Value, radars, picture.Defences);
                }
                catch (Exception e)
                {
                    LogOnce("an enemy unit is left out", e);
                }
            }
        }

        private static LaunchTargetKind Kind(Unit unit, BuildingDefinition building)
        {
            if (unit is Ship)
                return LaunchTargetKind.Ship;
            if (building != null)
            {
                Factory factory;
                VehicleDepot depot;
                if (building.buildingType == BuildingType.FAC || unit.TryGetComponent(out factory))
                    return LaunchTargetKind.Factory;
                if (building.buildingType == BuildingType.DEP || unit.TryGetComponent(out depot))
                    return LaunchTargetKind.Depot;
                if (building.buildingType == BuildingType.AMMO)
                    return LaunchTargetKind.Dump;
                return building.buildingType == BuildingType.RDR
                    || (building.buildingType == BuildingType.DEF && unit.definition.roleIdentity.antiAir > 0.5f)
                    ? LaunchTargetKind.AirDefence : LaunchTargetKind.Building;
            }
            var vehicle = unit.definition as VehicleDefinition;
            var type = vehicle == null ? (VehicleType?)null : vehicle.vehicleType;
            return type == VehicleType.AAA || type == VehicleType.IR_SAM || type == VehicleType.R_SAM
                || type == VehicleType.RDR || unit.GetComponentInChildren<Radar>(true) != null
                ? LaunchTargetKind.AirDefence : LaunchTargetKind.Vehicle;
        }

        private static void ReadDefences(
            Unit unit, string id, MapPoint at, List<KeyValuePair<Unit, MapPoint>> radars,
            List<MissileDefence> defences)
        {
            var guns = GunsOf(unit);
            if (guns.Count == 0)
                return;
            var own = unit.GetComponentsInChildren<Radar>(true);
            var seesByRadar = own.Any(r => !r.IsJammed());
            var sight = 0f;
            foreach (var detector in unit.GetComponentsInChildren<TargetDetector>(true))
            {
                if (!(detector is Radar))
                    sight = Mathf.Max(sight, (float)DetectorSpeed.GetValue(detector));
            }
            var linked = radars.Any(r => Route.Straight(r.Value, at).Metres <= RadarReach
                && r.Key.GetComponentsInChildren<Radar>(true).Any(radar => !radar.IsJammed()));
            foreach (var gun in guns)
            {
                if (gun.NeedsRadar && !linked)
                    continue;
                var seen = gun.NeedsRadar || gun.Linked || seesByRadar ? float.MaxValue : sight;
                defences.Add(new MissileDefence
                {
                    Id = id, Position = at, Range = gun.Range, MaxSpeed = Mathf.Min(gun.MaxSpeed, seen),
                    Low = gun.Low, Soak = gun.Soak
                });
            }
        }

        /// <summary>Kept by type: what it carries does not change.</summary>
        private static List<Gun> GunsOf(Unit unit)
        {
            List<Gun> guns;
            if (Guns.TryGetValue(unit.definition, out guns))
                return guns;
            guns = new List<Gun>();
            var armed = false;
            var noRadar = unit.GetComponentInChildren<Radar>(true) == null;
            foreach (var turret in unit.GetComponentsInChildren<Turret>(true))
            {
                var turretMode = TurretMode.GetValue(turret).ToString();
                foreach (var station in turret.GetWeaponStations())
                {
                    var info = station.WeaponInfo;
                    if (info == null)
                        continue;
                    armed = true;
                    if (info.effectiveness.antiMissile * unit.definition.roleIdentity.antiMissile < Defends)
                        continue;
                    guns.Add(new Gun
                    {
                        Range = info.targetRequirements.maxRange,
                        MaxSpeed = info.targetRequirements.maxSpeed,
                        Low = info.targetRequirements.minAltitude <= 10f,
                        // A gun or a laser gets about two before one is through; a launcher, what it has ready.
                        Soak = info.missile ? Mathf.Clamp(station.FullAmmo, 1, 4) : 2,
                        NeedsRadar = turretMode == "searchForRadar" && noRadar,
                        Linked = turretMode == "datalink"
                    });
                }
            }
            // A unit whose weapons are not set up yet is looked at again.
            if (armed)
            {
                Guns[unit.definition] = guns;
                if (guns.Count > 0)
                {
                    Plugin.Log.LogInfo(Tag + unit.definition.unitName + " can shoot down missiles: "
                        + string.Join(", ", guns.Select(g => (g.Range / 1000f).ToString("0.#") + " km x" + g.Soak
                            + (g.NeedsRadar ? " with a radar near" : "")).ToArray()));
                }
            }
            return guns;
        }

        private static void ReadFriends(FactionHQ hq, Plan plan, LaunchPicture picture)
        {
            foreach (var unit in UnitRegistry.allUnits)
            {
                if (unit != null && !unit.disabled && unit.NetworkHQ == hq
                    && (unit is GroundVehicle || unit is Ship || unit is Building))
                    picture.Friends.Add(ToPoint(unit.GlobalPosition()));
            }
            foreach (var airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase != null && airbase.CurrentHQ == hq && airbase.center != null)
                    picture.Friends.Add(ToPoint(airbase.center.GlobalPosition()));
            }
            foreach (var player in hq.GetPlayers(false))
            {
                var aircraft = player.Aircraft;
                if (aircraft != null && !aircraft.disabled)
                    picture.Friends.Add(ToPoint(aircraft.GlobalPosition()));
            }
            // Where the side is about to be.
            var main = plan.MainAttack;
            if (main != null && main.Kind == OperationKind.Capture)
                picture.Friends.Add(main.Position);
        }

        /// <summary>Whether a vehicle is a strategic launcher: it fires only standing, and reaches any map.</summary>
        public static bool Strategic(Unit unit)
        {
            foreach (var control in Controls.GetValue(unit, u => u.GetComponentsInChildren<FireControl>(true)))
            {
                bool strategic;
                if (control != null && LauncherPatch.Launches(control, out strategic) && strategic)
                    return true;
            }
            return false;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }

        private static void LogOnce(string what, Exception e)
        {
            if (Logged.Add(what + e.Message))
                Plugin.Log.LogWarning(Tag + what + ": " + e);
        }

        private void Info(string message)
        {
            Plugin.Log.LogInfo(Tag + side + " " + message);
        }
    }
}
