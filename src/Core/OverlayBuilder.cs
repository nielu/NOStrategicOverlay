using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public static class OverlayBuilder
    {
        private const string Separator = " · ";
        private const int MaxFactoryLines = 6;
        // Factories on one cycle start fractions of a second apart.
        private const float SameDeliverySeconds = 2f;

        public static List<SiteLabel> Build(WorldSnapshot world, OverlayOptions options)
        {
            var labels = new List<SiteLabel>();
            if (options.Mode == LabelMode.Off)
                return labels;

            foreach (var site in Sites(world, options))
            {
                List<string> lines;
                if (site.Kind == SiteKind.Airbase)
                    lines = AirbaseText(site.Base, options);
                else if (site.Kind == SiteKind.FactorySite)
                    lines = FactorySiteText(site.Factories, options);
                else
                    lines = new List<string> { site.Name };
                var label = Describe(site, options);
                lines.InsertRange(1, label.Objectives.Select(ObjectiveLine));
                AddNeedsLine(lines, label.Requests);
                label.Text = string.Join("\n", lines);
                labels.Add(label);
            }
            return labels;
        }

        /// <summary>What can be done for the friendly sites, whether or not labels are shown.</summary>
        public static List<SiteRequest> Requests(WorldSnapshot world, OverlayOptions options)
        {
            return Sites(world, options).Where(s => s.Side == Side.Friendly).SelectMany(Requests).ToList();
        }

        /// <summary>The nearest airbase whose radius contains the position, or null.</summary>
        public static BaseSnapshot AirbaseAt(IEnumerable<BaseSnapshot> bases, MapPoint position)
        {
            return bases
                .Where(b => Distance(b.Position, position) <= b.Radius)
                .OrderBy(b => Distance(b.Position, position))
                .FirstOrDefault();
        }

        /// <summary>One labelled place, with everything that was assigned to it.</summary>
        private class Site
        {
            public string Id;
            public SiteKind Kind;
            public string Name;
            public MapPoint Position;
            public Side Side;
            public BaseSnapshot Base;
            public List<FactorySnapshot> Factories;
            public List<RearmSnapshot> Waiting = new List<RearmSnapshot>();
            public List<ObjectiveSnapshot> Objectives = new List<ObjectiveSnapshot>();
        }

        private static List<Site> Sites(WorldSnapshot world, OverlayOptions options)
        {
            var bases = world.Bases
                // A foreign carrier moves, so its live position would give it away.
                .Where(b => options.RevealAll || !IsForeignCarrier(b) || b.LastKnownPosition.HasValue)
                .Select(b => new Site
                {
                    Id = b.Id, Kind = SiteKind.Airbase, Name = b.Name, Side = b.Side, Base = b,
                    Position = !options.RevealAll && IsForeignCarrier(b) ? b.LastKnownPosition.Value : b.Position
                })
                .ToList();

            // Filtered before clustering so that unknown factories cannot show through a site's id or position.
            var visible = world.LooseFactories.Where(f => options.RevealAll || f.Side == Side.Friendly || f.Known);
            var loose = AbsorbFactories(bases, visible);
            var factorySites = Cluster(loose, f => f.Position, options.ClusterDistance, f => f.Side)
                .Select(c => new Site
                {
                    Id = SmallestId(c.Select(f => f.Id)), Kind = SiteKind.FactorySite, Name = "Factory site",
                    Side = c[0].Side, Factories = c, Position = Centroid(c.Select(f => f.Position))
                })
                .ToList();

            var inField = new List<RearmSnapshot>();
            foreach (var unit in world.Rearm)
            {
                var friendlyBases = bases.Where(s => s.Side == Side.Friendly).Select(s => s.Base);
                var home = AirbaseAt(friendlyBases, unit.Position);
                var site = home != null
                    ? bases.First(s => s.Base == home)
                    : FactorySiteNear(
                        factorySites.Where(s => s.Side == Side.Friendly), unit.Position, options.ClusterDistance);
                if (site != null)
                    site.Waiting.Add(unit);
                else
                    inField.Add(unit);
            }

            // Matched against where each base is shown.
            var shownBases = bases.ToDictionary(
                s => new BaseSnapshot { Position = s.Position, Radius = s.Base.Radius }, s => s);
            foreach (var objective in world.Objectives)
            {
                var home = AirbaseAt(shownBases.Keys, objective.Position);
                var site = home != null
                    ? shownBases[home]
                    : FactorySiteNear(factorySites, objective.Position, options.ClusterDistance);
                if (site != null)
                    site.Objectives.Add(objective);
            }

            var fields = Cluster(inField, u => u.Position, options.ClusterDistance, u => Side.Friendly)
                .Select(c => new Site
                {
                    Id = SmallestId(c.Select(u => u.UnitId)), Kind = SiteKind.Field, Name = "Field",
                    Side = Side.Friendly, Waiting = c, Position = Centroid(c.Select(u => u.Position))
                });
            return bases.Concat(factorySites).Concat(fields).ToList();
        }

        /// <summary>
        /// A factory inside the radius of a base of its side is listed by that base, so that its own label does
        /// not sit on the base. Returns the others. Carriers move and take none.
        /// </summary>
        private static List<FactorySnapshot> AbsorbFactories(List<Site> bases, IEnumerable<FactorySnapshot> factories)
        {
            var others = new List<FactorySnapshot>();
            var taken = new Dictionary<Site, List<FactoryInfo>>();
            foreach (var factory in factories)
            {
                var candidates = bases.Where(s => s.Side == factory.Side && !s.Base.Carrier).ToList();
                var home = AirbaseAt(candidates.Select(s => s.Base), factory.Position);
                if (home == null)
                {
                    others.Add(factory);
                    continue;
                }
                var site = candidates.First(s => s.Base == home);
                List<FactoryInfo> infos;
                if (!taken.TryGetValue(site, out infos))
                    taken[site] = infos = new List<FactoryInfo>();
                var info = factory.Info;
                infos.Add(new FactoryInfo
                {
                    Product = info.Product, Progress01 = info.Progress01, SecondsLeft = info.SecondsLeft,
                    Destroyed = info.Destroyed, Repairable = info.Repairable, Known = factory.Known
                });
            }
            foreach (var pair in taken)
                pair.Key.Base = pair.Key.Base.WithFactories(pair.Key.Base.Factories.Concat(pair.Value).ToList());
            return others;
        }

        private static Site FactorySiteNear(IEnumerable<Site> sites, MapPoint position, float distance)
        {
            return sites
                .Select(s => new { Site = s, Nearest = s.Factories.Min(f => Distance(f.Position, position)) })
                .Where(s => s.Nearest <= distance)
                .OrderBy(s => s.Nearest)
                .Select(s => s.Site)
                .FirstOrDefault();
        }

        /// <summary>The label's structured data. Under fog of war it holds no more than the text does.</summary>
        private static SiteLabel Describe(Site site, OverlayOptions options)
        {
            var b = site.Base;
            var label = new SiteLabel
            {
                Id = site.Id, Kind = site.Kind, Position = site.Position, Side = site.Side, Name = site.Name,
                Detailed = options.RevealAll || site.Side == Side.Friendly,
                Requests = Requests(site),
                Objectives = Objectives(site.Objectives)
            };

            var factories = new List<FactoryInfo>();
            if (b != null)
            {
                label.Carrier = b.Carrier;
                label.LastKnown = !options.RevealAll && IsForeignCarrier(b);
                label.Contest = Contest(b);
                if (label.Detailed)
                {
                    factories = b.Factories;
                    label.Health = Health(b.BuildingsTotal, b.BuildingsTotal - b.BuildingsDestroyed,
                        b.BuildingsRepairable);
                    label.HangarsTotal = b.HangarsTotal;
                    label.HangarsUsable = b.HangarsUsable;
                    label.Warheads = b.HasWarheadStorage ? b.Warheads : (int?)null;
                }
                label.FactoryCount = label.Detailed ? factories.Count : b.Factories.Count(f => f.Known);
            }
            else if (site.Factories != null)
            {
                if (label.Detailed)
                {
                    factories = site.Factories.Select(f => f.Info).ToList();
                    label.Health = Health(factories.Count, factories.Count(f => !f.Destroyed),
                        factories.Count(f => f.Destroyed && f.Repairable));
                }
                label.FactoryCount = site.Factories.Count;
            }
            label.Deliveries = Deliveries(factories);
            label.Destroyed = Destroyed(factories);
            label.Priority = Priority(label);
            return label;
        }

        private static List<SiteObjective> Objectives(List<ObjectiveSnapshot> objectives)
        {
            return objectives
                .GroupBy(o => o.Id)
                .Select(g => g.First())
                .OrderBy(o => o.Name, StringComparer.Ordinal)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .Select(o => new SiteObjective
                {
                    Name = o.Name, Percent = o.SinglePosition ? Percent(o.Percent) : (int?)null
                })
                .ToList();
        }

        private static string ObjectiveLine(SiteObjective objective)
        {
            return "★ " + objective.Name
                + (objective.Percent.HasValue ? " " + Number(objective.Percent.Value) + "%" : "");
        }

        private static SiteHealth Health(int total, int standing, int repairable)
        {
            if (total <= 0)
                return null;
            standing = Math.Max(0, Math.Min(total, standing));
            return new SiteHealth
            {
                Total = total, Standing = standing,
                Repairable = Math.Max(0, Math.Min(total - standing, repairable))
            };
        }

        private static SiteContest Contest(BaseSnapshot b)
        {
            var control = b.ControlBalance;
            if (!(control < 1 || float.IsNaN(control)))
                return null;
            if (b.Side == Side.Neutral && !(control > 0))
                return null;

            var share = control > 0 ? control : 0f;
            var progress = b.Side == Side.Neutral ? share : 1f - share;
            var percent = Percent(control);
            return new SiteContest
            {
                OwnerShare = 1f - progress,
                CaptureProgress = progress,
                OwnerPercent = b.Side == Side.Neutral ? 100 - percent : percent,
                CapturePercent = b.Side == Side.Neutral ? percent : 100 - percent
            };
        }

        private static List<Delivery> Deliveries(IEnumerable<FactoryInfo> factories)
        {
            var rows = new List<List<FactoryInfo>>();
            foreach (var factory in factories.Where(f => !f.Destroyed).OrderBy(f => f.SecondsLeft))
            {
                // Measured from the row's soonest, so that a chain of near misses does not grow one row.
                if (rows.Count > 0 && factory.SecondsLeft - rows[rows.Count - 1][0].SecondsLeft <= SameDeliverySeconds)
                    rows[rows.Count - 1].Add(factory);
                else
                    rows.Add(new List<FactoryInfo> { factory });
            }
            return rows
                .Select(row => new Delivery
                {
                    Seconds = WholeSeconds(row[0].SecondsLeft),
                    Progress01 = row[0].Progress01,
                    Products = row.GroupBy(f => f.Product)
                        .OrderBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => new ProductCount { Product = p.Key, Count = p.Count() })
                        .ToList()
                })
                .ToList();
        }

        private static List<DestroyedFactory> Destroyed(IEnumerable<FactoryInfo> factories)
        {
            return factories
                .Where(f => f.Destroyed)
                .GroupBy(f => new { f.Product, f.Repairable })
                .OrderBy(g => g.Key.Product, StringComparer.Ordinal)
                .ThenByDescending(g => g.Key.Repairable)
                .Select(g => new DestroyedFactory
                {
                    Product = g.Key.Product, Repairable = g.Key.Repairable, Count = g.Count()
                })
                .ToList();
        }

        /// <summary>DEFEND, objective, REARM, REPAIR, capture in progress, production, warheads, the rest.</summary>
        private static int Priority(SiteLabel label)
        {
            if (label.Requests.Any(r => r.Kind == RequestKind.Defend))
                return 100;
            if (label.ObjectiveInTag && label.Objectives.Count > 0)
                return 90;
            var rearm = label.Requests.FirstOrDefault(r => r.Kind == RequestKind.Rearm);
            if (rearm != null)
                return 80 + Math.Min(9, rearm.Count);
            if (label.Requests.Any(r => r.Kind == RequestKind.Repair))
                return 70;
            if (label.CaptureInProgress)
                return 60;
            if (!label.Detailed)
                return 0;
            if (label.FactoryCount > 0)
                return 20 + Math.Min(39, label.FactoryCount);
            return label.Warheads > 0 ? 10 + Math.Min(9, label.Warheads.Value) : 0;
        }

        private static bool IsForeignCarrier(BaseSnapshot b)
        {
            return b.Carrier && b.Side != Side.Friendly;
        }

        private static List<string> FactorySiteText(List<FactorySnapshot> site, OverlayOptions options)
        {
            var lines = new List<string> { "Factory site" };
            if (options.Mode == LabelMode.Full)
            {
                if (options.RevealAll || site[0].Side == Side.Friendly)
                    AddFactoryLines(lines, site.Select(f => f.Info));
                else
                    AddFactoryCount(lines, site.Count);
            }
            return lines;
        }

        /// <summary>Single-linkage clustering of items of the same side.</summary>
        private static List<List<T>> Cluster<T>(
            IEnumerable<T> items, Func<T, MapPoint> position, float distance, Func<T, Side> side)
        {
            var clusters = new List<List<T>>();
            foreach (var item in items)
            {
                var linked = clusters
                    .Where(c => c.Any(other => side(other) == side(item)
                        && Distance(position(other), position(item)) <= distance))
                    .ToList();
                var merged = new List<T> { item };
                foreach (var cluster in linked)
                {
                    merged.AddRange(cluster);
                    clusters.Remove(cluster);
                }
                clusters.Add(merged);
            }
            return clusters;
        }

        private static MapPoint Centroid(IEnumerable<MapPoint> points)
        {
            var list = points.ToList();
            return new MapPoint(list.Average(p => p.X), list.Average(p => p.Z));
        }

        private static string SmallestId(IEnumerable<string> ids)
        {
            return ids.OrderBy(id => id, StringComparer.Ordinal).First();
        }

        private static List<string> AirbaseText(BaseSnapshot b, OverlayOptions options)
        {
            var lines = new List<string> { b.Name };

            if (options.Mode == LabelMode.Full)
            {
                var detailed = options.RevealAll || b.Side == Side.Friendly;
                AddStatsLine(lines, b, detailed);
                if (detailed)
                    AddFactoryLines(lines, b.Factories);
                else
                    AddFactoryCount(lines, b.Factories.Count(f => f.Known));
            }
            return lines;
        }

        private static void AddStatsLine(List<string> lines, BaseSnapshot b, bool detailed)
        {
            var stats = new List<string>();
            if (detailed)
            {
                if (b.BuildingsTotal > 0)
                    {
                    var percent = (b.BuildingsTotal - b.BuildingsDestroyed) * 100 / b.BuildingsTotal;
                    stats.Add("Buildings " + Number(Math.Max(0, Math.Min(100, percent))) + "%");
                }
                if (b.HangarsTotal > 0)
                    stats.Add("Hangars " + Number(b.HangarsUsable) + "/" + Number(b.HangarsTotal));
                if (b.HasWarheadStorage)
                    stats.Add("Warheads " + Number(b.Warheads));
            }
            if (b.ControlBalance < 1 || float.IsNaN(b.ControlBalance))
            {
                if (b.Side != Side.Neutral)
                    stats.Add("Control " + Number(Percent(b.ControlBalance)) + "%");
                else if (b.ControlBalance > 0)
                    stats.Add("Capture " + Number(Percent(b.ControlBalance)) + "%");
            }
            if (stats.Count > 0)
                lines.Add(string.Join(Separator, stats));
        }

        /// <summary>In the order in which a label lists them.</summary>
        private static List<SiteRequest> Requests(Site site)
        {
            var requests = new List<SiteRequest>();
            var friendly = site.Side == Side.Friendly;
            var b = site.Base;
            var repair = b != null
                ? !b.Carrier && (b.BuildingsRepairable > 0 || b.Factories.Any(f => f.Destroyed && f.Repairable))
                : site.Factories != null && site.Factories.Any(f => f.Info.Destroyed && f.Info.Repairable);
            if (friendly && repair)
                requests.Add(Request(site, RequestKind.Repair));

            if (site.Waiting.Count > 0)
            {
                var rearm = Request(site, RequestKind.Rearm);
                rearm.Count = site.Waiting.Count;
                rearm.Served = site.Waiting.Count(u => u.Served);
                requests.Add(rearm);
            }

            var contestable = b != null && b.Capturable && !b.Carrier;
            if (contestable && friendly && b.ControlBalance < 1)
                requests.Add(Request(site, RequestKind.Defend));
            if (contestable && !friendly)
                requests.Add(Request(site, RequestKind.Capture));
            return requests;
        }

        private static SiteRequest Request(Site site, RequestKind kind)
        {
            return new SiteRequest
            {
                SiteId = site.Id, SiteKind = site.Kind, SiteName = site.Name, Position = site.Position, Kind = kind
            };
        }

        private static void AddNeedsLine(List<string> lines, List<SiteRequest> requests)
        {
            if (requests.Count > 0)
                lines.Add("NEEDS: " + string.Join(Separator, requests.Select(RequestText)));
        }

        private static string RequestText(SiteRequest request)
        {
            var text = request.Kind.ToString().ToUpperInvariant();
            if (request.Kind != RequestKind.Rearm)
                return text;
            text += " ×" + Number(request.Count);
            if (request.Served > 0)
                text += " (" + Number(request.Served) + " on the way)";
            return text;
        }

        internal static float Distance(MapPoint a, MapPoint b)
        {
            float x = a.X - b.X, z = a.Z - b.Z;
            return (float)Math.Sqrt(x * x + z * z);
        }

        /// <summary>All that fog of war tells about factories.</summary>
        private static void AddFactoryCount(List<string> lines, int count)
        {
            if (count > 0)
                lines.Add("Factories ×" + Number(count));
        }

        private static void AddFactoryLines(List<string> lines, IEnumerable<FactoryInfo> factories)
        {
            var groups = factories.GroupBy(f => f.Product).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
            foreach (var group in groups.Take(MaxFactoryLines))
                lines.Add(FactoryLine(group.Key, group.ToList()));
            if (groups.Count > MaxFactoryLines)
                lines.Add("+" + Number(groups.Count - MaxFactoryLines) + " more");
        }

        private static string FactoryLine(string product, List<FactoryInfo> factories)
        {
            var line = product + " factory";
            if (factories.Count > 1)
                line += " ×" + Number(factories.Count);

            var soonest = factories.Where(f => !f.Destroyed).OrderBy(f => f.SecondsLeft).FirstOrDefault();
            if (soonest == null)
                return line + " destroyed";

            line += " " + Number(Percent(soonest.Progress01)) + "% (" + Time(soonest.SecondsLeft) + ")";
            var destroyed = factories.Count(f => f.Destroyed);
            if (destroyed > 0)
                line += " [" + Number(destroyed) + " destroyed]";
            return line;
        }

        private static string Time(float seconds)
        {
            var total = WholeSeconds(seconds);
            return Number(total / 60) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        private static int WholeSeconds(float seconds)
        {
            return seconds > 0 ? (int)seconds : 0;
        }

        private static int Percent(float fraction)
        {
            var percent = (float)(fraction * 100f);
            if (!(percent > 0))
                return 0;
            return percent >= 100 ? 100 : (int)Math.Floor(percent);
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
