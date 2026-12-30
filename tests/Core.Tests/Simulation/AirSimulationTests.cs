using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NOStrategicOverlay.Core;
using Xunit;
using Xunit.Abstractions;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Both commanders with aircraft, on the lopsided and symmetric maps.</summary>
    public class AirSimulationTests
    {
        private class Result
        {
            public War War;
            public int Ticks;
            public int Sorties;
            public int Moves;
            public int Longest;
            /// <summary>Player tasks of each kind put up, and those gone and back within three ticks.</summary>
            public readonly Dictionary<OperationKind, int> Put = new Dictionary<OperationKind, int>();
            public readonly Dictionary<OperationKind, int> Back = new Dictionary<OperationKind, int>();
        }

        private readonly ITestOutputHelper output;

        public AirSimulationTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        private static void Add(Dictionary<OperationKind, int> counts, OperationKind kind)
        {
            int count;
            counts.TryGetValue(kind, out count);
            counts[kind] = count + 1;
        }

        private static Result Fought(Shape shape, int seed)
        {
            var war = Maps.Build(shape, Victory.Bases | Victory.Factories, seed);
            war.AirPower = true;
            var result = new Result { War = war };
            var gone = new[] { new Dictionary<string, int>(), new Dictionary<string, int>() };
            var last = new[] { new HashSet<string>(), new HashSet<string>() };
            var waiting = new Dictionary<string, int>();
            while (war.Ticks < 1500 && war.Winner == null)
            {
                war.Step();
                for (var i = 0; i < 2; i++)
                {
                    var side = war.Sides[i];
                    var air = side.Plan.Air;
                    var keys = new HashSet<string>(air.Tasks.Select(t => t.Key));
                    foreach (var task in air.Tasks.Where(t => !last[i].Contains(t.Key)))
                    {
                        int at;
                        Add(result.Put, task.Kind);
                        if (gone[i].TryGetValue(task.Key, out at) && war.Ticks - at <= 3)
                            Add(result.Back, task.Kind);
                    }
                    foreach (var key in last[i].Where(k => !keys.Contains(k)))
                        gone[i][key] = war.Ticks;
                    last[i] = keys;

                    Assert.True(side.Planes.Count <= 6, "over the aircraft limit");
                    var manned = air.Missions.SelectMany(m => m.Aircraft).ToList();
                    Assert.True(manned.Count == manned.Distinct().Count(), "an aircraft on two missions");
                    // No aircraft that can serve a short mission is left without one.
                    foreach (var plane in side.Planes)
                    {
                        var idle = plane.Stores > 0 && air.Missions.Count > 0
                            && !air.Missions.Any(m => m.Aircraft.Contains(plane.Id))
                            && air.Missions.Any(m => m.Aircraft.Count < m.Wanted && AirChooser.Serves(plane.Can, m.Kind))
                            && plane.SpawnedFor != null && plane.Mission != plane.SpawnedFor;
                        int ticks;
                        waiting.TryGetValue(plane.Id, out ticks);
                        waiting[plane.Id] = idle ? ticks + 1 : 0;
                        result.Longest = System.Math.Max(result.Longest, waiting[plane.Id]);
                    }
                }
            }
            result.Ticks = war.Ticks;
            result.Sorties = war.Sides.Sum(s => s.Sorties);
            result.Moves = war.Sides.Sum(s => s.Moves);
            return result;
        }

        [Fact]
        public void With_aircraft_the_wars_are_still_decided_and_nothing_stalls_or_jumps()
        {
            var results = new Result[20];
            Parallel.For(0, 20, i => results[i] = Fought(i < 10 ? Shape.Symmetric : Shape.Lopsided, i % 10 + 1));
            foreach (var r in results)
            {
                output.WriteLine(
                    "{0} after {1}: sorties {2}, shot down {3}, landed {4}, moved {5}, longest idle {6}; {7}; back {8}",
                    r.War.Winner ?? "nobody", r.Ticks, r.Sorties, r.War.Sides.Sum(s => s.ShotDown),
                    r.War.Sides.Sum(s => s.Landed), r.Moves, r.Longest,
                    string.Join(" ", r.Put.Select(p => p.Key + "=" + p.Value)),
                    string.Join(" ", r.Back.Select(p => p.Key + "=" + p.Value)));
            }

            var symmetric = results.Take(10).ToList();
            var lopsided = results.Skip(10).ToList();
            Assert.InRange(symmetric.Count(r => r.War.Winner != null), 9, 10);
            Assert.InRange(lopsided.Count(r => r.War.Winner == "Red"), 8, 10);
            Assert.All(results, r => Assert.True(r.Sorties > 0));
            Assert.True(results.Max(r => r.Longest) < 3, "an aircraft was left idle");
            // Aircraft see their mission through; only base cover takes one off.
            var moved = (double)results.Sum(r => r.Moves) / results.Sum(r => r.Sorties);
            Assert.True(moved < 0.05, "aircraft taken off a running mission, per sortie: " + moved);
            var put = results.Sum(r => r.Put.Values.Sum());
            var back = results.Sum(r => r.Back.Values.Sum());
            Assert.True(back < put * 0.1, "tasks gone and straight back: " + back + " of " + put);
        }
    }
}
