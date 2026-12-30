using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using NOStrategicOverlay.Core;
using RoadPathfinding;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// Road distances for the advisor, from the game's own pathfinder, on the main thread only. It keeps its
    /// working data in the network's nodes but clears it at the start of every search, and the results are
    /// the caller's, so asking does not disturb the game's vehicles.
    /// </summary>
    internal static class RoadDistances
    {
        private static readonly List<Node> Path = new List<Node>();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static RoadCache cache;
        private static RoadNetwork network;
        /// <summary>A mission adds its roads to the map's network after it is made.</summary>
        private static int nodes;
        private static bool failed;
        /// <summary>The cost of a search on this network has been logged.</summary>
        private static bool timed;
        /// <summary>Searches after which their average cost is logged.</summary>
        private const int AveragedSearches = 20;
        private static bool averaged;

        /// <summary>For the mission that is running; ask again rather than keeping it.</summary>
        public static IDistanceProvider Current
        {
            get
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                var roads = level == null ? null : level.roadNetwork;
                var count = roads == null ? 0 : roads.nodes.Count;
                if (cache == null || roads != network || count != nodes)
                {
                    network = roads;
                    nodes = count;
                    cache = new RoadCache(Measure, () => Clock.Elapsed.TotalSeconds);
                    timed = false;
                    averaged = false;
                }
                return cache;
            }
        }

        /// <summary>Once a frame; the cache decides whether it is time to search.</summary>
        public static void Step()
        {
            if (cache == null || cache.Pending == 0 || !MissionManager.IsRunning || Current != cache
                || !cache.Step())
                return;
            if (!timed)
            {
                timed = true;
                Plugin.Log.LogInfo("Road search: " + nodes + " nodes, " + Milliseconds(cache.LastSearchSeconds));
            }
            if (!averaged && cache.Searches >= AveragedSearches)
            {
                averaged = true;
                Plugin.Log.LogInfo("Road search: average " + Milliseconds(cache.AverageSearchSeconds) + " over "
                    + cache.Searches);
            }
        }

        private static string Milliseconds(double seconds)
        {
            return (seconds * 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ms";
        }

        private static Route Measure(MapPoint from, MapPoint to)
        {
            try
            {
                var start = OnGround(from);
                var end = OnGround(to);
                RoadPathfinder.PathfindResult result;
                RoadPathfinder.TryPathfind(network, start, end, Path, out result);
                switch (result)
                {
                    // Nearer than the road is: vehicles drive straight there.
                    case RoadPathfinder.PathfindResult.NoRoadNearTarget:
                        return new Route { Metres = FastMath.Distance(start, end), Reachable = true };
                    case RoadPathfinder.PathfindResult.NoConnection:
                        return new Route { Metres = FastMath.Distance(start, end) };
                    case RoadPathfinder.PathfindResult.Success:
                        return new Route { Metres = Length(start, end), Reachable = true };
                }
            }
            catch (Exception e)
            {
                if (!failed)
                    Plugin.Log.LogWarning("Road distances are straight lines where the search fails: " + e);
                failed = true;
            }
            return Route.Straight(from, to);
        }

        /// <summary>The roads a vehicle would take, ends chosen the way PathfindingAgent does.</summary>
        private static float Length(GlobalPosition start, GlobalPosition end)
        {
            var edges = new List<IList<MapPoint>>();
            for (var i = 1; i < Path.Count; i++)
            {
                Road shortest = null;
                foreach (var road in Path[i - 1].connectionsLookup)
                {
                    if (road.Value == Path[i] && (shortest == null || road.Key.length < shortest.length))
                        shortest = road.Key;
                }
                edges.Add(Points(shortest));
            }
            var startRoad = RoadPathfinder.GetStartingRoadPoint(start, Path).road;
            var endRoad = RoadPathfinder.GetNearestRoadPoint(end, Path[Path.Count - 1]).road;
            return RoadRoute.Length(
                ToPoint(start), ToPoint(end), ToPoint(Path[0].position), edges, Points(startRoad), Points(endRoad));
        }

        private static IList<MapPoint> Points(Road road)
        {
            var points = new List<MapPoint>(road.points.Count);
            foreach (var point in road.points)
                points.Add(ToPoint(point));
            return points;
        }

        private static MapPoint ToPoint(GlobalPosition position)
        {
            return new MapPoint(position.x, position.z);
        }

        private static GlobalPosition OnGround(MapPoint point)
        {
            var position = new GlobalPosition(point.X, 0f, point.Z);
            RaycastHit hit;
            return PathfindingAgent.RaycastTerrain(position, out hit) ? hit.point.ToGlobalPosition() : position;
        }
    }
}
