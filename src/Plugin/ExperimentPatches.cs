using System;
using System.Collections.Generic;
using HarmonyLib;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The experiment's patches. Installed only when it is enabled, and each does nothing for a unit that has
    /// no order. Parameter names must match the game's.
    /// </summary>
    internal static partial class OrderExperiment
    {
        private static AccessTools.FieldRef<ShipAI, Ship> shipOfAi;

        private static void InstallPatches()
        {
            var harmony = new Harmony(Plugin.Guid + ".experiment");
            shipOfAi = AccessTools.FieldRefAccess<ShipAI, Ship>("ship");

            Patch(harmony, AccessTools.Method(typeof(MissionPosition), "TryGetClosestPosition",
                new[] { typeof(Unit), typeof(GlobalPosition).MakeByRefType() }), null, nameof(PositionPostfix));
            Patch(harmony, AccessTools.Method(typeof(MissionPosition), "TryGetClosestObjectivePosition",
                new[] { typeof(Unit), typeof(MissionPosition.PositionResult).MakeByRefType() }),
                null, nameof(ObjectivePostfix));
            Patch(harmony, AccessTools.Method(typeof(CombatAI), "ChooseHQTarget"), null, nameof(TargetPostfix));
            Patch(harmony, AccessTools.Method(typeof(ShipAI), "ChooseTarget"), nameof(ShipRetargetPrefix), null);
            Patch(harmony, AccessTools.Method(typeof(LandingCraftAI), "ChooseTarget"),
                nameof(ShipRetargetPrefix), null);
            Patch(harmony, AccessTools.Method(typeof(AssaultCarrierAI), "ChooseDestination"),
                nameof(ShipRetargetPrefix), null);
        }

        private static void Patch(Harmony harmony, System.Reflection.MethodInfo target, string prefix, string postfix)
        {
            if (target == null)
                throw new MissingMethodException("A method to patch is gone (" + (prefix ?? postfix) + ")");
            harmony.Patch(target,
                prefix != null ? new HarmonyMethod(typeof(OrderExperiment), prefix) : null,
                postfix != null ? new HarmonyMethod(typeof(OrderExperiment), postfix) : null);
        }

        private static Tracked AircraftOrder(Unit unit)
        {
            Tracked tracked;
            if (Orders.Count == 0 || !(unit is Aircraft) || !Orders.TryGetValue(unit, out tracked))
                return null;
            return tracked;
        }

        private static void PositionPostfix(Unit unit, ref GlobalPosition destination, ref bool __result)
        {
            var tracked = AircraftOrder(unit);
            if (tracked == null || tracked.HasTarget)
                return;
            tracked.PositionCalls++;
            destination = tracked.Ordered;
            __result = true;
        }

        private static void ObjectivePostfix(Unit unit, ref MissionPosition.PositionResult result, ref bool __result)
        {
            var tracked = AircraftOrder(unit);
            if (tracked == null || tracked.HasTarget)
                return;
            tracked.ObjectiveCalls++;
            result = MissionPosition.ResultForPosition(tracked.Ordered, unit.GlobalPosition());
            __result = true;
        }

        private static void TargetPostfix(Unit searcher, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults __result)
        {
            var tracked = AircraftOrder(searcher);
            if (tracked == null)
                return;
            try
            {
                tracked.TargetCalls++;
                tracked.OutOfAmmo = __result.outOfAmmo;
                if (tracked.HasTarget)
                    Prefer(tracked, searcher, stationList, ref __result);
                else
                    DropDistant(tracked, (Aircraft)searcher, stationList, ref __result);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + e);
            }
        }

        private static void Prefer(Tracked tracked, Unit searcher, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults result)
        {
            var info = tracked.Target != null && !tracked.Target.disabled
                ? searcher.NetworkHQ.GetTrackingData(tracked.Target.persistentID) : null;
            if (info == null)
            {
                tracked.LastChoice = "ordered-target-not-tracked";
                return;
            }
            WeaponStation best = null;
            var opportunity = 0f;
            var waiting = false;
            foreach (var station in stationList)
            {
                if (station.Ammo <= 0 || station.Cargo)
                    continue;
                bool waitingForAllies;
                var found = CombatAI.AnalyzeTarget(station, searcher, info, out waitingForAllies, 0f, -1f, 100f);
                waiting |= waitingForAllies;
                if (found.opportunity > opportunity)
                {
                    opportunity = found.opportunity;
                    best = station;
                }
            }
            if (best == null)
            {
                tracked.LastChoice = waiting ? "waiting-for-allied-attacks" : "no-weapon-for-ordered-target";
                return;
            }
            tracked.LastChoice = "ordered-target";
            tracked.Overridden++;
            result = new CombatAI.TargetSearchResults(tracked.Target, best, opportunity, result.outOfAmmo, false);
        }

        private static void DropDistant(Tracked tracked, Aircraft aircraft, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults result)
        {
            var target = result.target;
            var info = target != null ? aircraft.NetworkHQ.GetTrackingData(target.persistentID) : null;
            var distance = info != null ? FastMath.Distance(info.GetPosition(), aircraft.GlobalPosition()) : 0f;
            if (ExperimentRules.DropTarget(target != null, distance, contactKm.Value * 1000f))
            {
                tracked.Overridden++;
                var dropped = Describe(target) + " at " + Number(distance);
                CombatAI.TargetSearchResults close;
                if (TryChooseInContact(aircraft, stationList, result.outOfAmmo, out close))
                {
                    result = close;
                    tracked.LastChoice = "closer-instead-of-" + Number(distance);
                    Info("closer " + tracked.Name + ": " + Describe(close.target) + " instead of " + dropped);
                }
                else
                {
                    result = new CombatAI.TargetSearchResults(null, null, 0f, result.outOfAmmo, false);
                    tracked.LastChoice = "dropped-distant-" + Number(distance);
                    Info("dropped " + tracked.Name + ": " + dropped + " nearestTracked=" + NearestTracked(aircraft));
                }
            }
            else
            {
                tracked.LastChoice = target != null ? "in-contact-" + Number(distance) : "no-target";
            }
            // The game stops heading for objectives once it has seen an enemy, until this is cleared.
            if (result.target == null)
                aircraft.pilots[0].flightInfo.EnemyContact = false;
        }

        /// <summary>
        /// CombatAI.ChooseHQTarget over the enemies within contact range only, including its refusal to take
        /// on a defended target from far off.
        /// </summary>
        private static bool TryChooseInContact(Aircraft aircraft, List<WeaponStation> stationList, bool outOfAmmo,
            out CombatAI.TargetSearchResults chosen)
        {
            chosen = default(CombatAI.TargetSearchResults);
            var hq = aircraft.NetworkHQ;
            Unit best = null;
            WeaponStation bestStation = null;
            var bestScore = 0f;
            var bestRange = 0f;
            var opportunity = 0f;
            foreach (var station in stationList)
            {
                if (station.Ammo <= 0 || station.Cargo
                    || (station.WeaponInfo.energy && aircraft.GetPowerSupply().GetCharge() < 0.6f))
                    continue;
                foreach (var entry in hq.trackingDatabase)
                {
                    Unit unit;
                    if (!entry.Value.TryGetUnit(out unit) || unit.NetworkHQ == null || unit.NetworkHQ == hq)
                        continue;
                    var range = FastMath.Distance(entry.Value.GetPosition(), aircraft.GlobalPosition());
                    if (range > contactKm.Value * 1000f)
                        continue;
                    bool waiting;
                    var found = CombatAI.AnalyzeTarget(station, aircraft, entry.Value, out waiting, 0f, range, 100f);
                    opportunity = Math.Max(opportunity, found.opportunity);
                    var score = ExperimentRules.ContactScore(found.opportunity, found.threat, range,
                        station.WeaponInfo.targetRequirements.maxRange, contactKm.Value * 1000f);
                    if (score > bestScore && hq.IsTargetPositionAccurate(unit, 1000f))
                    {
                        best = unit;
                        bestStation = station;
                        bestScore = score;
                        bestRange = range;
                    }
                }
            }
            if (best == null)
                return false;
            var caution = opportunity * aircraft.bravery * 2f;
            if (caution < 0.35f && hq.GetAircraftThreat(best.persistentID) > caution
                && bestRange > bestStation.WeaponInfo.targetRequirements.maxRange * 2f)
                return false;
            chosen = new CombatAI.TargetSearchResults(best, bestStation, opportunity, outOfAmmo, false);
            return true;
        }

        private static string NearestTracked(Aircraft aircraft)
        {
            var nearest = float.MaxValue;
            foreach (var entry in aircraft.NetworkHQ.trackingDatabase)
            {
                Unit unit;
                if (entry.Value.TryGetUnit(out unit) && unit.NetworkHQ != null && unit.NetworkHQ != aircraft.NetworkHQ)
                    nearest = Math.Min(nearest,
                        FastMath.Distance(entry.Value.GetPosition(), aircraft.GlobalPosition()));
            }
            return nearest < float.MaxValue ? Number(nearest) : "none";
        }

        private static bool ShipRetargetPrefix(ShipAI __instance)
        {
            if (Orders.Count == 0)
                return true;
            var ship = shipOfAi(__instance);
            Tracked tracked;
            if (ship == null || !Orders.TryGetValue(ship, out tracked) || tracked.Record.Method != OrderMethod.Hold)
                return true;
            // Update still deploys cargo from this flag, which only the skipped method refreshes.
            var carrier = __instance as AssaultCarrierAI;
            if (carrier != null)
                deployRangeField.SetValue(carrier, false);
            tracked.RetargetsBlocked++;
            return false;
        }
    }
}
