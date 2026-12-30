using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NOStrategicOverlay.Core;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The patches that steer. Each does nothing for an aircraft that is not directed, and leaves the game to
    /// it if anything goes wrong. Parameter names must match the game's.
    /// </summary>
    internal static partial class AirPilots
    {
        private const float LandedAlt = 0.2f;
        private const float LandedSpeed = 10f;
        /// <summary>Touchdown points are looked for this near the objective, with some to spare.</summary>
        private const float Touchdown = 4000f;

        // Of PilotBaseState.
        private static FieldInfo aircraftField;
        private static FieldInfo pilotField;
        private static FieldInfo destinationField;
        private static FieldInfo controlsField;

        private static FieldInfo lastModeChangeField;

        private static FieldInfo heloTransportPosition;
        private static FieldInfo heloAirdrop;
        private static MethodInfo heloManageLanding;

        private static FieldInfo dropPosition;
        private static FieldInfo dropAltitude;
        private static FieldInfo dropInProgress;
        private static FieldInfo dropVector;
        private static FieldInfo dropStation;
        private static FieldInfo dropParameters;
        private static FieldInfo dropFilter;

        /// <summary>Throws if the aircraft cannot be steered; transports are each on their own.</summary>
        public static void Install(Harmony harmony)
        {
            aircraftField = Field(typeof(PilotBaseState), "aircraft");
            pilotField = Field(typeof(PilotBaseState), "pilot");
            destinationField = Field(typeof(PilotBaseState), "destination");
            controlsField = Field(typeof(PilotBaseState), "controlInputs");
            lastModeChangeField = Field(typeof(AIPilotCombatModes), "lastModeChange");

            Patch(harmony, AccessTools.Method(typeof(MissionPosition), "TryGetClosestPosition",
                new[] { typeof(Unit), typeof(GlobalPosition).MakeByRefType() }), null, nameof(PositionPostfix));
            Patch(harmony, AccessTools.Method(typeof(CombatAI), "ChooseHQTarget"), null, nameof(TargetPostfix));
            Ready = true;

            Optional("Helicopters keep their own destination for troops", () =>
            {
                var type = typeof(AIHeloTransportState);
                heloTransportPosition = Field(type, "transportPosition");
                heloAirdrop = Field(type, "airdrop");
                heloManageLanding = AccessTools.Method(type, "ManageLanding");
                if (heloManageLanding == null)
                    throw new MissingMethodException(type.Name, "ManageLanding");
                Patch(harmony, AccessTools.Method(type, "TransportTroops"), nameof(TroopsPrefix), null);
            });
            Optional("Helicopters keep their own destination for vehicles", () =>
            {
                var type = typeof(AIHeloTransportState);
                heloTransportPosition = Field(type, "transportPosition");
                var plan = AccessTools.Inner(type, "TouchdownPlan");
                Patch(harmony, plan == null ? null : AccessTools.Method(plan, "PlanTouchdown"),
                    nameof(TouchdownPrefix), null);
                Patch(harmony, AccessTools.Method(type, "TransportCombatVehicle"), null, nameof(VehiclePostfix));
            });
            Optional("Transport aircraft keep their own destination", () =>
            {
                var type = typeof(AIPilotTransportState);
                dropPosition = Field(type, "transportPosition");
                dropAltitude = Field(type, "targetAlt");
                dropInProgress = Field(type, "airdropInProgress");
                dropVector = Field(type, "airdropVector");
                dropStation = Field(type, "cargoWeaponStation");
                dropParameters = Field(type, "aircraftParameters");
                dropFilter = Field(type, "controlsFilter");
                Patch(harmony, AccessTools.Method(type, "AirdropCargo"), nameof(AirdropPrefix), null);
            });
        }

        private static void Optional(string otherwise, Action install)
        {
            try
            {
                install();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + otherwise + ": " + e.Message);
            }
        }

        private static FieldInfo Field(Type type, string name)
        {
            var field = AccessTools.Field(type, name);
            if (field == null)
                throw new MissingFieldException(type.Name, name);
            return field;
        }

        private static void Patch(Harmony harmony, MethodInfo target, string prefix, string postfix)
        {
            if (target == null)
                throw new MissingMethodException("A method to patch is gone (" + (prefix ?? postfix) + ")");
            harmony.Patch(target,
                prefix != null ? new HarmonyMethod(typeof(AirPilots), prefix) : null,
                postfix != null ? new HarmonyMethod(typeof(AirPilots), postfix) : null);
        }

        /// <summary>Where an aircraft with no target goes.</summary>
        private static void PositionPostfix(Unit unit, ref GlobalPosition destination, ref bool __result)
        {
            try
            {
                var directed = For(unit);
                if (directed == null)
                    return;
                destination = directed.Point;
                __result = true;
                // The game sends home an aircraft that has circled two minutes; air cover stays up.
                var state = directed.Aircraft.pilots[0].currentState;
                if (directed.Kind == AirMissionKind.Cap && state is AIPilotCombatModes)
                    lastModeChangeField.SetValue(state, Time.timeSinceLevelLoad);
            }
            catch (Exception e)
            {
                Fail("destination", e);
            }
        }

        private static void TargetPostfix(Unit searcher, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults __result)
        {
            try
            {
                var directed = For(searcher);
                if (directed == null || directed.Kind == AirMissionKind.Transport)
                    return;
                var aircraft = directed.Aircraft;
                WeaponStation station;
                float opportunity;
                var mission = MissionTarget(directed, stationList, out station, out opportunity);

                var game = __result.target;
                var pick = new AirPick();
                var info = game != null ? aircraft.NetworkHQ.GetTrackingData(game.persistentID) : null;
                if (info != null)
                {
                    pick.Any = true;
                    pick.Air = game is Aircraft || game is Missile;
                    pick.OfMission = directed.Members.Contains(game);
                    pick.Distance = FastMath.Distance(info.GetPosition(), aircraft.GlobalPosition());
                    pick.FromPoint = FastMath.Distance(info.GetPosition(), directed.Point);
                }
                var steer = AirSteer.Choose(directed.Kind, pick, mission != null);
                if (steer == AirSteering.Mission)
                {
                    __result = new CombatAI.TargetSearchResults(mission, station, opportunity, false, false);
                    return;
                }
                if (steer == AirSteering.Clear)
                {
                    CombatAI.TargetSearchResults near;
                    __result = TryChooseNear(aircraft, stationList, out near)
                        ? near : new CombatAI.TargetSearchResults(null, null, 0f, false, false);
                }
                if (__result.target != null)
                    return;
                // With nothing to fight it is to go where it was sent: the game would head home instead if it
                // had seen an enemy, or thought it had nothing left to fire.
                ForgetContact(directed);
                __result = new CombatAI.TargetSearchResults(
                    null, null, 0f, false, __result.waitingForAlliedAttacks);
            }
            catch (Exception e)
            {
                Fail("targets", e);
            }
        }

        /// <summary>One of the mission's targets the side knows of and this aircraft can act on, or null.</summary>
        private static Unit MissionTarget(Directed directed, List<WeaponStation> stationList,
            out WeaponStation station, out float opportunity)
        {
            station = null;
            opportunity = 0f;
            var aircraft = directed.Aircraft;
            var jam = directed.Kind == AirMissionKind.Sead;
            Unit best = null;
            var bestScore = 0f;
            foreach (var unit in directed.Members)
            {
                if (unit == null || unit.disabled || unit.NetworkHQ == aircraft.NetworkHQ
                    || (jam && unit.radar == null))
                    continue;
                var info = aircraft.NetworkHQ.GetTrackingData(unit.persistentID);
                // As the game's own choice asks of a target.
                if (info == null || !aircraft.NetworkHQ.IsTargetPositionAccurate(unit, 1000f))
                    continue;
                foreach (var one in stationList)
                {
                    if (one.Ammo <= 0 || one.Cargo || (jam && !one.WeaponInfo.jammer))
                        continue;
                    // The game would never choose to jam for its own sake.
                    var found = 1f;
                    if (!jam)
                    {
                        bool waiting;
                        found = CombatAI.AnalyzeTarget(one, aircraft, info, out waiting, 0f, -1f, 100f).opportunity;
                    }
                    if (found <= 0f)
                        continue;
                    // For jamming a radar that is on comes first, then the nearest.
                    var score = jam
                        ? (unit.HasRadarEmission() ? 2f : 1f)
                            + 1f / (1f + FastMath.Distance(info.GetPosition(), aircraft.GlobalPosition()))
                        : found;
                    if (unit == directed.Target && (!jam || unit.HasRadarEmission()))
                        score = float.MaxValue;
                    if (score <= bestScore)
                        continue;
                    best = unit;
                    bestScore = score;
                    station = one;
                    opportunity = found;
                }
            }
            directed.Target = best;
            return best;
        }

        /// <summary>
        /// CombatAI.ChooseHQTarget over what is near only, including its refusal to take on a defended target
        /// from far off.
        /// </summary>
        private static bool TryChooseNear(Aircraft aircraft, List<WeaponStation> stationList,
            out CombatAI.TargetSearchResults chosen)
        {
            chosen = default(CombatAI.TargetSearchResults);
            var hq = aircraft.NetworkHQ;
            Unit best = null;
            WeaponStation bestStation = null;
            var bestScore = 0f;
            var bestRange = 0f;
            var opportunity = 0f;
            foreach (var entry in hq.trackingDatabase)
            {
                Unit unit;
                if (!entry.Value.TryGetUnit(out unit) || unit.NetworkHQ == null || unit.NetworkHQ == hq)
                    continue;
                var reach = unit is Aircraft || unit is Missile ? AirSteer.SelfDefence : AirSteer.Contact;
                var range = FastMath.Distance(entry.Value.GetPosition(), aircraft.GlobalPosition());
                if (range > reach)
                    continue;
                foreach (var station in stationList)
                {
                    if (station.Ammo <= 0 || station.Cargo
                        || (station.WeaponInfo.energy && aircraft.GetPowerSupply().GetCharge() < 0.6f))
                        continue;
                    bool waiting;
                    var found = CombatAI.AnalyzeTarget(station, aircraft, entry.Value, out waiting, 0f, range, 100f);
                    opportunity = Mathf.Max(opportunity, found.opportunity);
                    var score = ExperimentRules.ContactScore(found.opportunity, found.threat, range,
                        station.WeaponInfo.targetRequirements.maxRange, reach);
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
            chosen = new CombatAI.TargetSearchResults(best, bestStation, opportunity, false, false);
            return true;
        }

        private static Directed Transport(object state)
        {
            if (Table.Count == 0)
                return null;
            var directed = For((Aircraft)aircraftField.GetValue(state));
            return directed != null && directed.Kind == AirMissionKind.Transport ? directed : null;
        }

        /// <summary>In place of the game's choice of where to land troops.</summary>
        private static bool TroopsPrefix(AIHeloTransportState __instance, bool checkMode)
        {
            try
            {
                if (!checkMode)
                    return true;
                var directed = Transport(__instance);
                if (directed == null)
                    return true;
                var aircraft = directed.Aircraft;
                var point = directed.Point;
                // Down somewhere else: the game deals with that.
                if (aircraft.radarAlt < LandedAlt && aircraft.speed < LandedSpeed
                    && FastMath.OutOfRange((GlobalPosition)destinationField.GetValue(__instance), point, 100f))
                    return true;
                heloAirdrop.SetValue(__instance, false);
                heloTransportPosition.SetValue(__instance, point);
                destinationField.SetValue(__instance, point);
                heloManageLanding.Invoke(
                    __instance, new object[] { FastMath.Distance(point, aircraft.GlobalPosition()) });
                return false;
            }
            catch (Exception e)
            {
                Fail("troops", e);
                return true;
            }
        }

        /// <summary>A helicopter with vehicles looks for its touchdown point around the objective.</summary>
        private static void TouchdownPrefix(
            Aircraft aircraft, ref GlobalPosition rawTarget, ref GlobalPosition adjustedTarget)
        {
            try
            {
                var directed = For(aircraft);
                if (directed == null || directed.Kind != AirMissionKind.Transport)
                    return;
                rawTarget = directed.Point;
                adjustedTarget = directed.Point;
            }
            catch (Exception e)
            {
                Fail("touchdown", e);
            }
        }

        /// <summary>Until a touchdown point is found the game's own place is still the one flown to.</summary>
        private static void VehiclePostfix(AIHeloTransportState __instance, bool checkMode)
        {
            try
            {
                if (!checkMode)
                    return;
                var directed = Transport(__instance);
                if (directed == null)
                    return;
                heloTransportPosition.SetValue(__instance, directed.Point);
                if (FastMath.OutOfRange(
                    (GlobalPosition)destinationField.GetValue(__instance), directed.Point, Touchdown))
                    destinationField.SetValue(__instance, directed.Point);
            }
            catch (Exception e)
            {
                Fail("vehicles", e);
            }
        }

        /// <summary>The game's airdrop, at the objective instead of at a base it picks.</summary>
        private static bool AirdropPrefix(AIPilotTransportState __instance, bool checkMode)
        {
            try
            {
                if (!checkMode)
                    return true;
                var directed = Transport(__instance);
                if (directed == null)
                    return true;
                var aircraft = directed.Aircraft;
                var parameters = (AircraftParameters)dropParameters.GetValue(__instance);
                var filter = (ControlsFilter)dropFilter.GetValue(__instance);
                var controls = (ControlInputs)controlsField.GetValue(__instance);
                var point = directed.Point;
                var distance = FastMath.Distance(point, aircraft.GlobalPosition());
                var wanted = distance > 5000f ? parameters.maxSpeed : parameters.takeoffSpeed * 1.5f;
                var fast = aircraft.speed - wanted;
                controls.throttle = 0.5f - fast * 0.1f;
                controls.customAxis1 = 1f;
                if (filter.ReverseThrust && !parameters.verticalLanding && fast > 10f)
                {
                    controls.throttle = 1f;
                    controls.customAxis1 = 0f;
                }
                dropAltitude.SetValue(__instance, 200f);
                var dropping = (bool)dropInProgress.GetValue(__instance);
                if (distance < 2000f && !dropping)
                {
                    dropping = true;
                    dropInProgress.SetValue(__instance, true);
                    var toward = point - aircraft.GlobalPosition();
                    toward.y = 0f;
                    dropVector.SetValue(__instance, toward.normalized);
                }
                if (dropping)
                    point = aircraft.GlobalPosition() + (Vector3)dropVector.GetValue(__instance) * 5000f;
                dropPosition.SetValue(__instance, point);
                destinationField.SetValue(__instance, point);
                if (dropping)
                {
                    aircraft.weaponManager.currentWeaponStation = (WeaponStation)dropStation.GetValue(__instance);
                    ((Pilot)pilotField.GetValue(__instance)).Fire();
                }
                return false;
            }
            catch (Exception e)
            {
                Fail("airdrop", e);
                return true;
            }
        }
    }
}
