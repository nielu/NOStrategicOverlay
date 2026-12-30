using System;
using HarmonyLib;
using NOStrategicOverlay.Core;
using NuclearOption.Networking;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Watches what the game rewards players for, to tell who worked toward a task. All of it runs on the
    /// host, after or around the game's own code, and nothing here may throw into it.
    /// </summary>
    internal static class TaskHooks
    {
        /// <summary>Who holds the boards.</summary>
        internal static AdvisorHost Host;

        /// <summary>Where the recon or repair being rewarded happened.</summary>
        private static MapPoint? place;
        /// <summary>The base whose capture is being rewarded.</summary>
        private static string captured;
        private static AccessTools.FieldRef<Repairer, Unit> repairerUnit;
        private static bool logged;

        public static void Install()
        {
            var harmony = new Harmony(Plugin.Guid + ".tasks");
            // The first is the one that matters; without the others some rewards are placed less exactly.
            Patch("rewards", () => harmony.Patch(
                AccessTools.Method(typeof(FactionHQ), "RewardPlayer"),
                postfix: new HarmonyMethod(typeof(TaskHooks), nameof(Rewarded))));
            // Around the caller of ReportCaptureLocationAction, which is small enough to be inlined into it.
            Patch("captures", () => harmony.Patch(
                AccessTools.Method(typeof(Capture), "ReportTakingControl"),
                prefix: new HarmonyMethod(typeof(TaskHooks), nameof(TakingControl)),
                finalizer: new HarmonyMethod(typeof(TaskHooks), nameof(TookControl))));
            Patch("recon", () => harmony.Patch(
                AccessTools.Method(typeof(TargetDetector), "DetectTarget"),
                prefix: new HarmonyMethod(typeof(TaskHooks), nameof(Detecting)),
                finalizer: new HarmonyMethod(typeof(TaskHooks), nameof(Placed))));
            Patch("repairs", () =>
            {
                repairerUnit = AccessTools.FieldRefAccess<Repairer, Unit>("attachedUnit");
                harmony.Patch(
                    AccessTools.Method(typeof(Repairer), "Repair", Type.EmptyTypes),
                    prefix: new HarmonyMethod(typeof(TaskHooks), nameof(Repairing)),
                    finalizer: new HarmonyMethod(typeof(TaskHooks), nameof(Placed)));
            });
            // Unit.Jam only calls this and is small enough to be inlined into the jamming pod.
            Patch("jamming", () => harmony.Patch(
                AccessTools.Method(typeof(Unit), "RpcJam"),
                postfix: new HarmonyMethod(typeof(TaskHooks), nameof(Jammed))));
            // Both are needed to tell what a nuclear weapon destroyed.
            Patch("nuclear strikes", () =>
            {
                harmony.Patch(
                    AccessTools.Method(typeof(Missile), "Detonate"),
                    prefix: new HarmonyMethod(typeof(TaskHooks), nameof(Detonating)));
                harmony.Patch(
                    AccessTools.Method(typeof(Unit), "ReportKilled", new[] { typeof(KillCause) }),
                    postfix: new HarmonyMethod(typeof(TaskHooks), nameof(Killed)));
            });
        }

        /// <summary>The server's side of every tick of every jamming pod, so it has to be quick.</summary>
        private static void Jammed(Unit __instance, Unit.JamEventArgs args)
        {
            try
            {
                // AI jammers do no task.
                var aircraft = args.jammingUnit as Aircraft;
                if (Host != null && aircraft != null && aircraft.Player != null && args.jamAmount > 0f)
                    Host.Jammed(aircraft, __instance);
            }
            catch (Exception e)
            {
                LogOnce(e);
            }
        }

        private static void Detonating(Missile __instance)
        {
            try
            {
                // Already disabled: it has gone off before. Unarmed: it only breaks up.
                if (Host == null || __instance.disabled || !__instance.IsArmed())
                    return;
                var weapon = __instance.GetWeaponInfo();
                if (weapon != null && weapon.nuclear)
                    Host.NuclearDetonation(ToPoint(__instance.GlobalPosition()), __instance.GetYield());
            }
            catch (Exception e)
            {
                LogOnce(e);
            }
        }

        private static void Killed(Unit __instance)
        {
            try
            {
                if (Host != null)
                    Host.Killed(__instance);
            }
            catch (Exception e)
            {
                LogOnce(e);
            }
        }

        private static void Patch(string what, Action patch)
        {
            try
            {
                patch();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Tasks do not follow " + what + ": " + e.Message);
            }
        }

        private static void Rewarded(
            FactionHQ __instance, Player player, Unit target, float rewardScore, FactionHQ.RewardType missionType)
        {
            try
            {
                RewardKind kind;
                // The mod's own payments are of type None.
                if (Host == null || player == null || !TryKind(missionType, out kind))
                    return;
                // Air cover counts only aircraft shot down.
                if (kind == RewardKind.Kill && target is Aircraft)
                    kind = RewardKind.AirKill;
                string id = null;
                var at = place;
                if (kind == RewardKind.Capture)
                {
                    id = captured;
                    at = null;
                }
                else if (target != null)
                {
                    id = IntelReader.IdOf(target);
                    at = ToPoint(target.GlobalPosition());
                }
                else if (!at.HasValue && kind == RewardKind.Recon && player.Aircraft != null)
                {
                    at = ToPoint(player.Aircraft.GlobalPosition());
                }
                Host.Rewarded(__instance, player, kind, id, at, rewardScore);
            }
            catch (Exception e)
            {
                LogOnce(e);
            }
        }

        private static bool TryKind(FactionHQ.RewardType type, out RewardKind kind)
        {
            kind = RewardKind.Kill;
            switch (type)
            {
                case FactionHQ.RewardType.Kill: return true;
                case FactionHQ.RewardType.Recon: kind = RewardKind.Recon; return true;
                case FactionHQ.RewardType.Jamming: kind = RewardKind.Jamming; return true;
                case FactionHQ.RewardType.Supply: kind = RewardKind.Supply; return true;
                case FactionHQ.RewardType.Repair: kind = RewardKind.Repair; return true;
                case FactionHQ.RewardType.CaptureLocation: kind = RewardKind.Capture; return true;
                default: return false;
            }
        }

        private static void TakingControl(Capture __instance)
        {
            try
            {
                var airbase = __instance.GetComponent<Airbase>();
                captured = airbase == null || airbase.SavedAirbase == null ? null : airbase.SavedAirbase.UniqueName;
            }
            catch (Exception e)
            {
                captured = null;
                LogOnce(e);
            }
        }

        private static void TookControl()
        {
            captured = null;
        }

        private static void Detecting(Unit target)
        {
            try
            {
                place = target == null ? (MapPoint?)null : ToPoint(target.GlobalPosition());
            }
            catch (Exception e)
            {
                place = null;
                LogOnce(e);
            }
        }

        private static void Repairing(Repairer __instance)
        {
            try
            {
                // The repair vehicle stands next to what it repairs.
                var unit = repairerUnit(__instance);
                place = unit == null ? (MapPoint?)null : ToPoint(unit.GlobalPosition());
            }
            catch (Exception e)
            {
                place = null;
                LogOnce(e);
            }
        }

        private static void Placed()
        {
            place = null;
        }

        private static void LogOnce(Exception e)
        {
            if (!logged)
                Plugin.Log.LogError("[tasks] something in the game was not followed: " + e);
            logged = true;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }
    }
}
