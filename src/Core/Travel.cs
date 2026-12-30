using System;
using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    public struct Route
    {
        public float Metres;
        /// <summary>False only when the roads are known not to connect.</summary>
        public bool Reachable;
        /// <summary>A straight line, standing in for a road distance that has not been measured.</summary>
        public bool Estimated;

        public static Route Straight(MapPoint from, MapPoint to)
        {
            var x = to.X - from.X;
            var z = to.Z - from.Z;
            return new Route { Metres = (float)Math.Sqrt(x * x + z * z), Reachable = true, Estimated = true };
        }
    }

    public interface IDistanceProvider
    {
        Route Route(MapPoint from, MapPoint to);
    }

    public static class Travel
    {
        /// <summary>Infinite when there is no way or nothing to move with.</summary>
        public static float Seconds(Route route, float metresPerSecond)
        {
            return route.Reachable && metresPerSecond > 0f ? route.Metres / metresPerSecond : float.PositiveInfinity;
        }
    }

    /// <summary>
    /// Road distances that are slow to measure: asked for at any time, measured a few at a time by Step,
    /// and kept. Ends in the same cell share a distance. A search can cost a frame, so there is at most one
    /// per interval, longer after a slow one. One per road network.
    /// </summary>
    public class RoadCache : IDistanceProvider
    {
        /// <summary>Further requests are dropped; they are asked for again on a later tick.</summary>
        public const int MaxPending = 64;
        private const double Interval = 0.25;
        private const double SlowSearch = 0.01;
        private const double LongestWait = 5;

        private struct Request
        {
            public MapPoint From;
            public MapPoint To;
        }

        private readonly Func<MapPoint, MapPoint, Route> measure;
        private readonly Func<double> clock;
        private readonly float cellSize;
        private double next = double.MinValue;
        private readonly Dictionary<(int, int, int, int), Route> measured =
            new Dictionary<(int, int, int, int), Route>();
        private readonly HashSet<(int, int, int, int)> waiting = new HashSet<(int, int, int, int)>();
        private readonly Queue<Request> queue = new Queue<Request>();

        /// <param name="clock">Seconds, fine enough to time a search.</param>
        public RoadCache(Func<MapPoint, MapPoint, Route> measure, Func<double> clock, float cellSize = 500f)
        {
            this.measure = measure;
            this.clock = clock;
            this.cellSize = cellSize;
        }

        public int Pending { get { return queue.Count; } }
        public double LastSearchSeconds { get; private set; }

        public Route Route(MapPoint from, MapPoint to)
        {
            var key = Key(from, to);
            Route route;
            if (measured.TryGetValue(key, out route))
                return route;
            if (queue.Count < MaxPending && waiting.Add(key))
                queue.Enqueue(new Request { From = from, To = to });
            return Core.Route.Straight(from, to);
        }

        /// <summary>Call once a frame; true if it searched.</summary>
        public bool Step()
        {
            var start = clock();
            if (queue.Count == 0 || start < next)
                return false;
            var request = queue.Dequeue();
            var key = Key(request.From, request.To);
            waiting.Remove(key);
            measured[key] = measure(request.From, request.To);
            LastSearchSeconds = clock() - start;
            next = start + (LastSearchSeconds > SlowSearch
                ? Math.Min(LongestWait, Interval * LastSearchSeconds / SlowSearch) : Interval);
            return true;
        }

        private (int, int, int, int) Key(MapPoint from, MapPoint to)
        {
            return (Index(from.X), Index(from.Z), Index(to.X), Index(to.Z));
        }

        private int Index(float metres)
        {
            return (int)Math.Floor(metres / cellSize);
        }
    }
}
