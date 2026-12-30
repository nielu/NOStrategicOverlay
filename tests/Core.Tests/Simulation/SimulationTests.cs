using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>
    /// Both commanders against each other on the abstract war: does the logic keep behaving? Outcomes are
    /// judged over several seeds, as any one war can go either way.
    /// </summary>
    public class SimulationTests
    {
        private const Victory Conquest = Victory.Bases | Victory.Factories;
        /// <summary>Ticks of the default cooldown of 300 s that must pass whole.</summary>
        private const int LeftAlone = 6;
        /// <summary>The opening, in which changes of main attack are counted.</summary>
        private const int Counted = 400;

        internal class Result
        {
            public War War;
            /// <summary>Main attack changed on four ticks running.</summary>
            public bool Churned;
            /// <summary>Back to the attack of two ticks ago, and the ticks of one side that could have.</summary>
            public int Returns;
            public int SideTicks;
        }

        private static string Key(Plan plan)
        {
            return plan.MainAttack == null ? null : plan.MainAttack.Key;
        }

        /// <summary>Runs a war, checking after every tick what must hold at any time.</summary>
        internal static Result Fought(
            Shape shape, Victory victory, int seed, int ticks, PersonalityKind blue = PersonalityKind.Balanced,
            PersonalityKind red = PersonalityKind.Balanced)
        {
            var war = Maps.Build(shape, victory, seed).Play(blue, red);
            var result = new Result { War = war };
            var changes = new int[2];
            var idle = new int[2];
            var last = new string[2];
            var older = new string[2];
            var givenUp = new[] { new Dictionary<string, int>(), new Dictionary<string, int>() };
            var quiet = 0;
            var events = 0;
            while (war.Ticks < ticks && war.Winner == null)
            {
                war.Step();
                var where = string.Format(
                    "{0} {1} {2} v {3} seed {4} tick {5}", shape, victory, blue, red, seed, war.Ticks);

                // The war goes on: someone dies or a base changes hands at least every hour.
                quiet = war.Losses + war.Captures == events ? quiet + 1 : 0;
                events = war.Losses + war.Captures;
                Assert.True(quiet < 80, "nothing happens: " + where);

                for (var i = 0; i < 2; i++)
                {
                    var side = war.Sides[i];
                    var plan = side.Plan;
                    var key = Key(plan);

                    changes[i] = key == last[i] ? 0 : changes[i] + 1;
                    result.Churned |= changes[i] >= 4;
                    if (war.Ticks <= Counted)
                    {
                        result.SideTicks++;
                        if (key != null && key != last[i] && key == older[i])
                            result.Returns++;
                    }
                    older[i] = last[i];
                    last[i] = key;

                    foreach (var operation in plan.Operations)
                    {
                        int at;
                        Assert.False(
                            givenUp[i].TryGetValue(operation.Key, out at) && war.Ticks - at <= LeftAlone,
                            "given up and straight back: " + side.Name + " " + operation.Key + " " + where);
                    }
                    foreach (var decision in plan.Decisions.Where(
                        d => d.Reason.StartsWith("given up: ", StringComparison.Ordinal)
                            && !d.Reason.EndsWith(" s ago", StringComparison.Ordinal)
                            || d.Reason.StartsWith("no result", StringComparison.Ordinal)))
                        givenUp[i][decision.Kind + ":" + decision.TargetId] = war.Ticks;

                    // A side too weak for anything it could attack rebuilds.
                    var vehicles = war.Units.Count(u => u.Faction == side.Name && u.Speed > 0f && !u.Holding);
                    var sent = plan.Operations.Sum(o => o.Units.Count);
                    idle[i] = vehicles >= 3 && sent == 0 && plan.Stance != Stance.Rebuild ? idle[i] + 1 : 0;
                    Assert.True(idle[i] < 10, "idle with free vehicles: " + side.Name + " " + where);

                    var main = plan.MainAttack;
                    if (main == null || main.Kind != OperationKind.Capture)
                        continue;
                    var site = war.Bases.Single(b => b.Site.Id == main.TargetId).Site;
                    Assert.True(
                        side.Memory.Report(site, war.Now, new IntelOptions()).State != SiteKnowledge.NeverScouted,
                        "attack on a base never scouted: " + side.Name + " " + where);
                }
            }
            return result;
        }

        /// <summary>One war for each seed from 1, side by side.</summary>
        private static Result[] Wars(Shape shape, Victory victory, int seeds, int ticks)
        {
            var results = new Result[seeds];
            Parallel.For(0, seeds, i => results[i] = Fought(shape, victory, i + 1, ticks));
            return results;
        }

        /// <summary>
        /// Over ten seeds an operation that is not kept (KeepMargin 1) goes back and forth at least twice as
        /// often as this allows, and one kept as it should be at most two thirds as often.
        /// </summary>
        [Fact]
        public void Conquest_IsDecided_WithoutGoingBackAndForth()
        {
            var symmetric = Wars(Shape.Symmetric, Conquest, 10, 1500);
            var lopsided = Wars(Shape.Lopsided, Conquest, 10, 1500);
            var all = symmetric.Concat(lopsided).ToList();

            var returns = 1000.0 * all.Sum(r => r.Returns) / all.Sum(r => r.SideTicks);
            Assert.True(returns < 0.9, "returns to the attack before last per 1000 ticks: " + returns);
            Assert.DoesNotContain(all, r => r.Churned);
            Assert.InRange(symmetric.Count(r => r.War.Winner != null), 9, 10);
            Assert.InRange(lopsided.Count(r => r.War.Winner == "Red"), 8, 10);
        }

        /// <summary>Equal sides may hold each other off a capital for ever; they must keep trying.</summary>
        [Fact]
        public void Capital_KeepsBeingFought_AndTheStrongerSideTakesIt()
        {
            var symmetric = Wars(Shape.Symmetric, Victory.Capital, 6, 800);
            var lopsided = Wars(Shape.Lopsided, Victory.Capital, 6, 1500);

            Assert.InRange(symmetric.Concat(lopsided).Count(r => r.Churned), 0, 2);
            Assert.InRange(lopsided.Count(r => r.War.Winner == "Red"), 5, 6);
        }

        /// <summary>
        /// In the game only vehicles the commander has moved go home; the others drive at the enemy. Wars must
        /// still end that way.
        /// </summary>
        [Fact]
        public void Conquest_IsStillDecided_WhenOnlyMovedVehiclesGoHome()
        {
            var results = new War[10];
            Parallel.For(0, 10, i =>
            {
                results[i] = Maps.Build(Shape.Lopsided, Conquest, i + 1);
                results[i].GameOrders = true;
                results[i].Run(1500);
            });
            var symmetric = new War[10];
            Parallel.For(0, 10, i =>
            {
                symmetric[i] = Maps.Build(Shape.Symmetric, Conquest, i + 1);
                symmetric[i].GameOrders = true;
                symmetric[i].Run(1500);
            });

            var ended = symmetric.Count(w => w.Winner != null);
            var red = results.Count(w => w.Winner == "Red");
            Assert.True(ended >= 8 && red >= 8, "symmetric ended " + ended + ", lopsided won by Red " + red);
        }

        /// <summary>Water in front of the target, with a way round it: the attack must not wait in it.</summary>
        [Fact]
        public void An_attack_across_a_bay_still_goes_in()
        {
            for (var seed = 1; seed <= 3; seed++)
            {
                var war = new War(seed) { Victory = Victory.Capital, GameOrders = true };
                war.Airbase("B0", "Blue", 0f, 0f);
                war.Airbase("R0", "Red", 25000f, 0f);
                war.Of("Blue").Capital = "B0";
                war.Of("Red").Capital = "R0";
                war.Of("Blue").Cap = 20;
                war.Of("Red").Cap = 0;
                war.Of("Blue").Trickle = 1000;
                war.Of("Red").Trickle = 1000;
                war.Vehicles("Blue", 20, 0f, 0f);
                war.Vehicles("Red", 4, 25000f, 0f, holding: true);
                war.Water = p => p.X > 9000f && p.X < 23500f;

                war.Run(400);

                Assert.Equal("Blue", war.Winner);
            }
        }

        [Fact]
        public void SameSeed_SameWar()
        {
            Func<List<string>> run = () => Fought(Shape.Symmetric, Conquest, 4, 150).War.Sides
                .SelectMany(s => s.Plans)
                .Select(p => string.Join(";", p.Operations.Select(
                    o => o.Key + " " + o.Phase + " " + string.Join(",", o.Units))))
                .ToList();

            Assert.Equal(run(), run());
        }
    }
}
