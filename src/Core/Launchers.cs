using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>A side's ballistic launcher, conventional or nuclear, or a warship's long-range missiles.</summary>
    public enum LauncherKind { Ballistic, Nuclear, Ship }

    /// <summary>In the order they are served. Only a ship's missiles are for ships.</summary>
    public enum LaunchTargetKind { Ship, Factory, Depot, AirDefence, Dump, Vehicle, Building }

    public class Launcher
    {
        public string Id;
        public LauncherKind Kind;
        public MapPoint Position;
        /// <summary>Missiles it has to fire.</summary>
        public int Missiles;
        /// <summary>The missile's top speed, metres a second.</summary>
        public float Speed;
        /// <summary>The game would have it look for targets now.</summary>
        public bool Ready;
        /// <summary>
        /// What the game would let it fire on, by target id, with the missiles the game expects each to take.
        /// </summary>
        public Dictionary<string, float> Needs = new Dictionary<string, float>();
    }

    /// <summary>An enemy unit as the side knows it.</summary>
    public class LaunchTarget
    {
        public string Id;
        public LaunchTargetKind Kind;
        public MapPoint Position;
        public float Value;
        /// <summary>The game rates it as worth a nuclear weapon.</summary>
        public bool Strategic;
        public bool Building;
    }

    /// <summary>A known enemy weapon that can shoot down an incoming missile.</summary>
    public class MissileDefence
    {
        public string Id;
        public MapPoint Position;
        /// <summary>Metres it reaches, and the fastest thing it can see and engage, metres a second.</summary>
        public float Range;
        public float MaxSpeed;
        /// <summary>It can engage a missile skimming the sea.</summary>
        public bool Low;
        /// <summary>Incoming missiles it can take before one gets past.</summary>
        public int Soak;
    }

    /// <summary>What one side has and knows, for its missiles.</summary>
    public class LaunchPicture
    {
        /// <summary>Seconds.</summary>
        public float Now;
        public List<Launcher> Launchers = new List<Launcher>();
        public List<LaunchTarget> Targets = new List<LaunchTarget>();
        public List<MissileDefence> Defences = new List<MissileDefence>();
        /// <summary>Own units and players, and where they are about to go: no nuclear warhead near them.</summary>
        public List<MapPoint> Friends = new List<MapPoint>();
    }

    /// <summary>This launcher may fire this many missiles on this target.</summary>
    public class LaunchOrder
    {
        public string Launcher;
        public string Target;
        public int Missiles;
    }

    public class LaunchPlan
    {
        /// <summary>A launcher with no order holds its fire.</summary>
        public List<LaunchOrder> Orders = new List<LaunchOrder>();
        /// <summary>Targets left alone because of the air defences over them.</summary>
        public int Defended;
        /// <summary>Targets left alone because own units are too near for a nuclear warhead.</summary>
        public int Unsafe;
    }

    /// <summary>
    /// What a side's long-range missiles are spent on. Keep one per side and mission: an order stands while its
    /// launchers make ready, and a target just fired on is left until the result shows.
    /// </summary>
    public class LaunchControl
    {
        private const float Gravity = 9.81f;

        private class Given
        {
            public float At;
            public List<LaunchOrder> Orders;
        }

        private readonly PlannerOptions options;
        /// <summary>By target.</summary>
        private readonly Dictionary<string, Given> given = new Dictionary<string, Given>();

        public LaunchControl(PlannerOptions options)
        {
            this.options = options;
        }

        public LaunchPlan Plan(LaunchPicture picture)
        {
            var plan = new LaunchPlan();
            foreach (var old in given.Where(g => picture.Now - g.Value.At >= options.LaunchRetry)
                .Select(g => g.Key).ToList())
                given.Remove(old);

            var targets = picture.Targets.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            var launchers = picture.Launchers.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
            var left = launchers.ToDictionary(l => l.Key, l => l.Value.Missiles);
            // Where an order is, so that a group of vehicles or buildings gets one.
            var taken = new List<KeyValuePair<LauncherKind, LaunchTarget>>();

            foreach (var entry in given.OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                LaunchTarget target;
                if (picture.Now - entry.Value.At >= options.LaunchHold || !targets.TryGetValue(entry.Key, out target))
                    continue;
                foreach (var order in entry.Value.Orders)
                {
                    Launcher launcher;
                    if (!launchers.TryGetValue(order.Launcher, out launcher)
                        || (launcher.Kind == LauncherKind.Nuclear && NearFriends(picture, target)))
                        continue;
                    plan.Orders.Add(order);
                    left[order.Launcher] -= order.Missiles;
                    taken.Add(new KeyValuePair<LauncherKind, LaunchTarget>(launcher.Kind, target));
                }
            }

            var defended = new HashSet<string>();
            var unsafeTargets = new HashSet<string>();
            var fired = new HashSet<string>();
            foreach (var target in targets.Values.OrderBy(t => t.Kind).ThenByDescending(t => t.Value)
                .ThenBy(t => t.Id, StringComparer.Ordinal))
            {
                if (given.ContainsKey(target.Id))
                    continue;
                foreach (var kind in new[] { LauncherKind.Ballistic, LauncherKind.Ship, LauncherKind.Nuclear })
                {
                    var able = launchers.Values
                        .Where(l => l.Kind == kind && l.Ready && left[l.Id] > 0 && l.Needs.ContainsKey(target.Id))
                        .OrderBy(l => Situation.Distance(l.Position, target.Position))
                        .ThenBy(l => l.Id, StringComparer.Ordinal).ToList();
                    if (able.Count == 0 || !Suits(picture, kind, target) || Covered(taken, kind, target))
                        continue;
                    if (kind == LauncherKind.Nuclear && NearFriends(picture, target))
                    {
                        unsafeTargets.Add(target.Id);
                        continue;
                    }
                    var orders = Salvo(picture, kind, target, able, left);
                    if (orders == null)
                    {
                        defended.Add(target.Id);
                        continue;
                    }
                    plan.Orders.AddRange(orders);
                    given[target.Id] = new Given { At = picture.Now, Orders = orders };
                    taken.Add(new KeyValuePair<LauncherKind, LaunchTarget>(kind, target));
                    fired.Add(target.Id);
                    break;
                }
            }
            plan.Defended = defended.Count(id => !fired.Contains(id));
            plan.Unsafe = unsafeTargets.Count(id => !fired.Contains(id));
            return plan;
        }

        /// <summary>
        /// The orders that will get through to the target, taken from the missiles left; null if its defences
        /// cannot be saturated, or are not to be.
        /// </summary>
        private List<LaunchOrder> Salvo(
            LaunchPicture picture, LauncherKind kind, LaunchTarget target, List<Launcher> able,
            Dictionary<string, int> left)
        {
            var soak = 0;
            var need = 0f;
            foreach (var launcher in able)
                need = Math.Max(need, launcher.Needs[target.Id]);
            // Each launcher's missile arrives at its own speed; what can stop the slowest counts against all.
            var speed = able.Min(l => ArrivalSpeed(l, target));
            foreach (var defence in picture.Defences)
            {
                if (Situation.Distance(defence.Position, target.Position) <= defence.Range && defence.MaxSpeed >= speed
                    && (kind != LauncherKind.Ship || defence.Low))
                    soak += defence.Soak;
            }
            if (soak > 0 && !options.Saturate)
                return null;
            var wanted = Math.Max(1, (int)Math.Ceiling(need))
                + (soak > 0 ? (int)Math.Ceiling(soak * options.SaturationMargin) : 0);
            // The game lets no second launcher put a nuclear warhead on a target another is about to.
            var firing = kind == LauncherKind.Nuclear ? able.Where(l => left[l.Id] >= wanted).Take(1).ToList() : able;
            if (firing.Sum(l => left[l.Id]) < wanted)
                return null;

            var orders = new List<LaunchOrder>();
            foreach (var launcher in firing)
            {
                if (wanted <= 0)
                    break;
                var missiles = Math.Min(wanted, left[launcher.Id]);
                orders.Add(new LaunchOrder { Launcher = launcher.Id, Target = target.Id, Missiles = missiles });
                left[launcher.Id] -= missiles;
                wanted -= missiles;
            }
            return orders;
        }

        /// <summary>A ballistic missile falls about as fast as it takes to throw it that far.</summary>
        private static float ArrivalSpeed(Launcher launcher, LaunchTarget target)
        {
            if (launcher.Kind == LauncherKind.Ship)
                return launcher.Speed;
            return Math.Min(
                launcher.Speed,
                (float)Math.Sqrt(Gravity * Situation.Distance(launcher.Position, target.Position)));
        }

        private bool Suits(LaunchPicture picture, LauncherKind kind, LaunchTarget target)
        {
            if (kind == LauncherKind.Nuclear)
            {
                return target.Building && target.Strategic
                    && (target.Kind == LaunchTargetKind.Factory
                        || picture.Targets.Count(t => t.Building
                            && Situation.Distance(t.Position, target.Position) <= options.LaunchClusterRadius)
                        >= options.NukeBuildings);
            }
            switch (target.Kind)
            {
                case LaunchTargetKind.Factory:
                case LaunchTargetKind.Depot:
                case LaunchTargetKind.Dump:
                    return true;
                case LaunchTargetKind.AirDefence:
                    return kind == LauncherKind.Ship || target.Value >= options.LaunchMinValue;
                case LaunchTargetKind.Ship:
                    return kind == LauncherKind.Ship;
                case LaunchTargetKind.Vehicle:
                    return picture.Targets.Count(t => t.Kind == LaunchTargetKind.Vehicle
                        && Situation.Distance(t.Position, target.Position) <= options.LaunchMassRadius)
                        >= options.LaunchMass;
                default:
                    return false;
            }
        }

        /// <summary>Whether a missile already given out lands close enough for this one to be wasted.</summary>
        private bool Covered(
            List<KeyValuePair<LauncherKind, LaunchTarget>> taken, LauncherKind kind, LaunchTarget target)
        {
            if (kind == LauncherKind.Nuclear)
            {
                return taken.Any(t => t.Key == kind
                    && Situation.Distance(t.Value.Position, target.Position) <= options.NukeSafety);
            }
            return target.Kind == LaunchTargetKind.Vehicle && taken.Any(t => t.Value.Kind == target.Kind
                && Situation.Distance(t.Value.Position, target.Position) <= options.LaunchMassRadius);
        }

        private bool NearFriends(LaunchPicture picture, LaunchTarget target)
        {
            return picture.Friends.Any(f => Situation.Distance(f, target.Position) <= options.NukeSafety);
        }
    }
}
