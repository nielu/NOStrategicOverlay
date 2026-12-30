using System;
using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The length of a way the game's road search found, counting only the part of the first and last road
    /// that is driven. Roads are their points, in either direction.
    /// </summary>
    public static class RoadRoute
    {
        /// <summary>Road ends this close are the same junction, as in the game.</summary>
        private const float Junction = 10f;

        /// <param name="firstNode">The junction the search started from.</param>
        /// <param name="edges">The roads from junction to junction, in order; none if there is one junction.</param>
        /// <param name="startRoad">The road the start is on, at the first junction.</param>
        /// <param name="endRoad">The road the end is on, at the last junction.</param>
        public static float Length(
            MapPoint start, MapPoint end, MapPoint firstNode, IList<IList<MapPoint>> edges,
            IList<MapPoint> startRoad, IList<MapPoint> endRoad)
        {
            var chain = new List<IList<MapPoint>>();
            var node = firstNode;
            foreach (var edge in edges)
            {
                var road = From(edge, node);
                chain.Add(road);
                node = road[road.Count - 1];
            }

            if (chain.Count == 0)
            {
                chain.Add(From(startRoad, firstNode, reverse: true));
                if (!SameRoad(startRoad, endRoad))
                    chain.Add(From(endRoad, firstNode));
            }
            else
            {
                // A road between the same two junctions as an edge is driven instead of it; any other one
                // leads up to the first junction or on from the last.
                if (SameEnds(startRoad, chain[0]))
                    chain[0] = From(startRoad, chain[0][0]);
                else
                    chain.Insert(0, From(startRoad, firstNode, reverse: true));
                var last = chain[chain.Count - 1];
                if (SameEnds(endRoad, last))
                    chain[chain.Count - 1] = From(endRoad, last[0]);
                else
                    chain.Add(From(endRoad, node));
            }

            var first = chain[0];
            var final = chain[chain.Count - 1];
            var on = Nearest(first, start);
            var off = Nearest(final, end);
            var length = Distance(start, first[on]) + Distance(final[off], end);
            if (chain.Count == 1)
                return length + Along(first, Math.Min(on, off), Math.Max(on, off));
            length += Along(first, on, first.Count - 1) + Along(final, 0, off);
            for (var i = 1; i < chain.Count - 1; i++)
                length += Along(chain[i], 0, chain[i].Count - 1);
            return length;
        }

        /// <summary>The road turned to begin at the node, or with reverse to finish at it.</summary>
        private static IList<MapPoint> From(IList<MapPoint> road, MapPoint node, bool reverse = false)
        {
            var begins = Distance(road[0], node) <= Distance(road[road.Count - 1], node);
            if (begins != reverse)
                return road;
            var turned = new List<MapPoint>(road);
            turned.Reverse();
            return turned;
        }

        private static bool SameEnds(IList<MapPoint> road, IList<MapPoint> other)
        {
            var turned = From(road, other[0]);
            return Distance(turned[0], other[0]) <= Junction
                && Distance(turned[turned.Count - 1], other[other.Count - 1]) <= Junction;
        }

        private static bool SameRoad(IList<MapPoint> road, IList<MapPoint> other)
        {
            return road.Count == other.Count && SameEnds(road, other);
        }

        private static int Nearest(IList<MapPoint> road, MapPoint to)
        {
            var nearest = 0;
            for (var i = 1; i < road.Count; i++)
            {
                if (Distance(road[i], to) < Distance(road[nearest], to))
                    nearest = i;
            }
            return nearest;
        }

        private static float Along(IList<MapPoint> road, int from, int to)
        {
            var length = 0f;
            for (var i = from; i < to; i++)
                length += Distance(road[i], road[i + 1]);
            return length;
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            var x = a.X - b.X;
            var z = a.Z - b.Z;
            return (float)Math.Sqrt(x * x + z * z);
        }
    }
}
