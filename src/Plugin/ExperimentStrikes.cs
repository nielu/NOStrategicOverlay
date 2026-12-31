using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// What a launcher or a ship's missiles may fire on. The game's list of targets in range is cut down to the
    /// chosen one, or to nothing, for that unit's fire control only; all else about firing is the game's.
    /// </summary>
    internal static partial class OrderExperiment
    {
        private const int ListedTargets = 10;

        private class Restriction
        {
            public Unit Unit;
            public string Name;
            /// <summary>The only target offered; null holds fire.</summary>
            public Unit Target;
            public bool HoldFire;
            public List<FireControl> Controls;
            /// <summary>What the controls are entered under; a destroyed one no longer gives its own.</summary>
            public readonly List<Transform> Transforms = new List<Transform>();
            public Action<Missile> OnMissile;
            public readonly List<Missile> Launched = new List<Missile>();
            public readonly Dictionary<FireControl, string> Offers = new Dictionary<FireControl, string>();
            public string Ammo;
            public int Assessments;
            public bool TargetGone;
            public float NextStatus;
        }

        private static readonly Dictionary<Unit, Restriction> Restrictions = new Dictionary<Unit, Restriction>();
        private static readonly Dictionary<Transform, Restriction> ByTransform =
            new Dictionary<Transform, Restriction>();
        private static readonly List<Restriction> StrikeScratch = new List<Restriction>();

        private static FieldInfo modeField;
        private static FieldInfo stationsField;
        private static FieldInfo salvoTargetsField;
        private static FieldInfo planningField;
        private static bool strikesReady;
        private static float nextStrikePoll;

        private static void BindStrikes()
        {
            if (!ready)
            {
                Plugin.Log.LogWarning(Tag + "target choice off: orders could not be bound, so there is no key for it");
                return;
            }
            try
            {
                modeField = Field(typeof(FireControl), "targetAcquisitionMode");
                stationsField = Field(typeof(FireControl), "subscribedWeaponStations");
                salvoTargetsField = Field(typeof(FireControl), "salvoTargets");
                planningField = Field(typeof(FireControl), "planningSalvo");
                Patch(new Harmony(Plugin.Guid + ".experiment.targets"),
                    AccessTools.Method(typeof(FactionHQ), "GetTargetsWithinRange",
                        new[] { typeof(List<TrackingInfo>), typeof(Transform), typeof(float), typeof(bool) }),
                    null, nameof(TargetsPostfix));
                strikesReady = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + "target choice off: " + e);
            }
        }

        /// <summary>Whether the press was about what the unit fires on, rather than where it goes.</summary>
        private static bool TryStrikeOrder(Unit unit, OrderMethod method, Unit enemy)
        {
            if (!strikesReady)
                return false;
            var controls = new List<FireControl>();
            foreach (var control in unit.GetComponentsInChildren<FireControl>(true))
            {
                var mode = modeField.GetValue(control).ToString();
                if (mode == "strategicStrike" || mode == "datalink")
                    controls.Add(control);
            }
            var action = method == OrderMethod.Hold ? ExperimentAction.Hold : ExperimentAction.Plain;
            var order = ExperimentRules.StrikeOrderFor(action, controls.Count > 0, enemy != null);
            if (order == StrikeOrder.Move)
                return false;
            Restrict(unit, controls, order == StrikeOrder.Restrict ? enemy : null);
            return true;
        }

        private static void Restrict(Unit unit, List<FireControl> controls, Unit target)
        {
            Lift(unit);
            var vehicle = unit as GroundVehicle;
            // The commander's order would keep a launcher moving, and it fires only when it stands.
            if (vehicle != null)
                GroundOrderRunner.Surrender(vehicle);

            var restriction = new Restriction
            {
                Unit = unit,
                Name = Describe(unit),
                Target = target,
                HoldFire = target == null,
                Controls = controls,
                NextStatus = Time.unscaledTime + StatusSeconds
            };
            restriction.OnMissile = missile => restriction.Launched.Add(missile);
            unit.onRegisterMissile += restriction.OnMissile;
            Restrictions[unit] = restriction;

            var dropped = 0;
            var planning = false;
            foreach (var control in controls)
            {
                restriction.Transforms.Add(control.transform);
                ByTransform[control.transform] = restriction;
                // Targets taken on before would be fired on in the next salvo.
                var salvo = (System.Collections.IList)salvoTargetsField.GetValue(control);
                dropped += salvo.Count;
                salvo.Clear();
                planning |= (bool)planningField.GetValue(control);
            }
            restriction.Ammo = Ammunition(restriction);
            Info((restriction.HoldFire ? "hold-fire " : "restrict ") + restriction.Name
                + (target != null ? " target=" + Describe(target) : "") + " fireControls=" + controls.Count
                + " droppedFromList=" + dropped + " salvoAlreadyPlanned=" + planning);
            LogStrike(restriction);
        }

        private static void Lift(Unit unit)
        {
            Restriction previous;
            if (!Restrictions.TryGetValue(unit, out previous))
                return;
            if (previous.Unit != null)
                previous.Unit.onRegisterMissile -= previous.OnMissile;
            foreach (var transform in previous.Transforms)
                ByTransform.Remove(transform);
            Restrictions.Remove(unit);
        }

        private static void ClearStrikes()
        {
            foreach (var restriction in Restrictions.Values)
            {
                if (restriction.Unit != null)
                    restriction.Unit.onRegisterMissile -= restriction.OnMissile;
                Info("released " + restriction.Name + ": fires as the game likes");
            }
            Restrictions.Clear();
            ByTransform.Clear();
        }

        private static void TargetsPostfix(Transform fromTransform, List<TrackingInfo> __result)
        {
            Restriction restriction;
            if (ByTransform.Count == 0 || !ByTransform.TryGetValue(fromTransform, out restriction))
                return;
            try
            {
                restriction.Assessments++;
                var offered = new List<Unit>();
                foreach (var info in __result)
                {
                    Unit unit;
                    if (info.TryGetUnit(out unit))
                        offered.Add(unit);
                }
                __result.RemoveAll(info =>
                {
                    Unit unit;
                    return restriction.Target == null || !info.TryGetUnit(out unit) || unit != restriction.Target;
                });
                var control = fromTransform.GetComponent<FireControl>();
                var ids = new List<string>();
                foreach (var unit in offered)
                    ids.Add(unit.persistentID.ToString());
                ids.Sort(StringComparer.Ordinal);
                var signature = __result.Count + "|" + string.Join(",", ids.ToArray());
                string last;
                if (control == null || (restriction.Offers.TryGetValue(control, out last) && last == signature))
                    return;
                restriction.Offers[control] = signature;
                var listed = new List<string>();
                for (var i = 0; i < offered.Count && i < ListedTargets; i++)
                {
                    listed.Add(Describe(offered[i]) + " at "
                        + Number(Off(restriction.Unit.GlobalPosition(), offered[i].GlobalPosition())));
                }
                Info("targets " + restriction.Name + " offered=" + offered.Count + " left=" + __result.Count
                    + " chosenOffered=" + (restriction.Target != null && offered.Contains(restriction.Target))
                    + " t=" + Now() + " [" + string.Join("; ", listed.ToArray())
                    + (offered.Count > ListedTargets ? "; ..." : "") + "]");
            }
            catch (Exception e)
            {
                // Holding fire is the safe side to fail on.
                __result.Clear();
                Plugin.Log.LogError(Tag + e);
            }
        }

        private static void PollStrikes()
        {
            if (Restrictions.Count == 0 || Time.unscaledTime < nextStrikePoll)
                return;
            nextStrikePoll = Time.unscaledTime + PollSeconds;
            StrikeScratch.Clear();
            StrikeScratch.AddRange(Restrictions.Values);
            foreach (var restriction in StrikeScratch)
            {
                LogLaunches(restriction);
                if (restriction.Unit == null || restriction.Unit.disabled)
                {
                    Info("gone " + restriction.Name + ": destroyed or removed, its fire restriction with it");
                    Lift(restriction.Unit);
                    continue;
                }
                if (!restriction.HoldFire && !restriction.TargetGone
                    && (restriction.Target == null || restriction.Target.disabled))
                {
                    restriction.TargetGone = true;
                    Info("done " + restriction.Name + ": the chosen target is destroyed; nothing is left to fire on");
                }
                var ammo = Ammunition(restriction);
                if (ammo != restriction.Ammo)
                {
                    Info("ammo " + restriction.Name + " was " + restriction.Ammo + " now " + ammo + " speed="
                        + Number(restriction.Unit.speed) + " t=" + Now());
                    restriction.Ammo = ammo;
                }
                if (Time.unscaledTime < restriction.NextStatus)
                    continue;
                restriction.NextStatus = Time.unscaledTime + StatusSeconds;
                LogStrike(restriction);
            }
        }

        private static void LogLaunches(Restriction restriction)
        {
            foreach (var missile in restriction.Launched)
            {
                // Destroyed missiles still say what they were and where they went.
                if (ReferenceEquals(missile, null))
                    continue;
                Unit at;
                var found = UnitRegistry.TryGetUnit(missile.targetID, out at) && at != null;
                Info("launch " + restriction.Name + " missile=\""
                    + (missile.definition != null ? missile.definition.unitName : "?")
                    // False for what the restriction does not govern: a turret's missiles, say.
                    + "\" ofFireControl=" + OfFireControl(restriction, missile) + " at="
                    + (found ? Describe(at) : "id=" + missile.targetID)
                    + " onChosen=" + (restriction.Target != null && missile.targetID == restriction.Target.persistentID));
            }
            restriction.Launched.Clear();
        }

        /// <summary>Whether the missile is a weapon of one of the fire controls' stations.</summary>
        private static bool OfFireControl(Restriction restriction, Missile missile)
        {
            var weapon = missile.GetWeaponInfo();
            foreach (var control in restriction.Controls)
            {
                if (control == null)
                    continue;
                foreach (var station in (List<WeaponStation>)stationsField.GetValue(control))
                {
                    if (station.WeaponInfo == weapon)
                        return true;
                }
            }
            return false;
        }

        /// <summary>Rounds left and full for each weapon the fire control has.</summary>
        private static string Ammunition(Restriction restriction)
        {
            var found = new List<string>();
            foreach (var control in restriction.Controls)
            {
                if (control == null)
                    continue;
                foreach (var station in (List<WeaponStation>)stationsField.GetValue(control))
                {
                    found.Add("\"" + station.WeaponInfo.weaponName + "\" " + station.Ammo + "/" + station.FullAmmo
                        + " loaded=" + station.GetAmmoLoaded());
                }
            }
            return found.Count > 0 ? string.Join(", ", found.ToArray()) : "no weapon stations";
        }

        private static void LogStrike(Restriction restriction)
        {
            var manager = NetworkSceneSingleton<MissionManager>.i;
            var planning = false;
            foreach (var control in restriction.Controls)
                planning |= control != null && (bool)planningField.GetValue(control);
            var target = "";
            if (restriction.Target != null)
            {
                var hq = restriction.Unit.NetworkHQ;
                target = " targetDist=" + Number(Off(restriction.Unit.GlobalPosition(),
                        restriction.Target.GlobalPosition()))
                    + " targetKnownAccurately="
                    + (hq != null && hq.IsTargetPositionAccurate(restriction.Target, 100f));
            }
            Info("fire-status " + restriction.Name + (restriction.HoldFire ? " mode=hold-fire" : " mode=one-target")
                + " t=" + Now() + " speed=" + Number(restriction.Unit.speed)
                + " escalation=" + (manager != null ? Number(manager.currentEscalation) : "?")
                + " tactical=" + (manager != null ? Number(manager.tacticalThreshold) : "?")
                + " strategic=" + (manager != null ? Number(manager.strategicThreshold) : "?")
                + " aboveStrategic=" + (manager != null && manager.currentEscalation > manager.strategicThreshold)
                + " assessments=" + restriction.Assessments + " planningSalvo=" + planning
                + " ammo=" + Ammunition(restriction) + target);
        }
    }
}
