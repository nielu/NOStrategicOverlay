using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NOStrategicOverlay.Core;
using Xunit;
using Xunit.Abstractions;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Every personality against Balanced, from both sides, and against itself: none may stall, throw
    /// its army away or stop defending.</summary>
    public class PersonalitySimulationTests
    {
        private const Victory Conquest = Victory.Bases | Victory.Factories;
        private const int Seeds = 6;

        private readonly ITestOutputHelper output;

        public PersonalitySimulationTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        public static IEnumerable<object[]> Pairings()
        {
            var all = (PersonalityKind[])Enum.GetValues(typeof(PersonalityKind));
            return from blue in all from red in all
                   where blue == red || blue == PersonalityKind.Balanced || red == PersonalityKind.Balanced
                   select new object[] { blue, red };
        }

        private static War[] Wars(Func<int, War> build, int seeds = Seeds)
        {
            var wars = new War[seeds];
            Parallel.For(0, seeds, i =>
            {
                wars[i] = build(i + 1);
                wars[i].Run(1500);
            });
            return wars;
        }

        private string Count(string name, War[] wars)
        {
            var line = string.Format(
                "{0}: Blue {1}, Red {2}, stall {3}", name, wars.Count(w => w.Winner == "Blue"),
                wars.Count(w => w.Winner == "Red"), wars.Count(w => w.Winner == null));
            output.WriteLine(line);
            return line;
        }

        /// <summary>SimulationTests' checks after every tick, then who won.</summary>
        [Theory]
        [MemberData(nameof(Pairings))]
        public void Ground_wars_are_fought_and_decided(PersonalityKind blue, PersonalityKind red)
        {
            var results = new SimulationTests.Result[2 * Seeds];
            Parallel.For(0, results.Length, i => results[i] = SimulationTests.Fought(
                i < Seeds ? Shape.Symmetric : Shape.Lopsided, Conquest, i % Seeds + 1, 1500, blue, red));
            var symmetric = results.Take(Seeds).Select(r => r.War).ToArray();
            var lopsided = results.Skip(Seeds).Select(r => r.War).ToArray();
            var lines = Count(blue + " v " + red + " symmetric", symmetric) + "; " + Count("lopsided", lopsided);

            // Balanced too changes its main attack four ticks running in about one war in a hundred, and these
            // twelve can hold two such.
            Assert.InRange(results.Count(r => r.Churned), 0, 2);
            Assert.True(symmetric.Count(w => w.Winner != null) >= Seeds - 1, lines);
            Assert.True(lopsided.Count(w => w.Winner == "Red") >= Seeds - 2, lines);
        }

        [Theory]
        [MemberData(nameof(Pairings))]
        public void Wars_with_aircraft_and_the_games_orders_are_decided(PersonalityKind blue, PersonalityKind red)
        {
            Func<Shape, Func<int, War>> build = shape => seed =>
            {
                var war = Maps.Build(shape, Conquest, seed).Play(blue, red);
                war.AirPower = true;
                war.GameOrders = true;
                return war;
            };
            var symmetric = Wars(build(Shape.Symmetric));
            // With aircraft even Balanced as the strong side wins only about three in four, so more wars are
            // needed to tell that from chance.
            var lopsided = Wars(build(Shape.Lopsided), 2 * Seeds);
            var lines = Count(blue + " v " + red + " symmetric", symmetric) + "; " + Count("lopsided", lopsided);

            Assert.True(symmetric.Count(w => w.Winner != null) >= Seeds - 1, lines);
            Assert.True(lopsided.Count(w => w.Winner == "Red") > lopsided.Length / 2, lines);
        }

        /// <summary>A weak side that is attacked still comes to its bases' defence.</summary>
        [Theory]
        [InlineData(PersonalityKind.Balanced)]
        [InlineData(PersonalityKind.Aggressive)]
        [InlineData(PersonalityKind.Cautious)]
        [InlineData(PersonalityKind.AirFocused)]
        [InlineData(PersonalityKind.Raider)]
        [InlineData(PersonalityKind.Fortress)]
        [InlineData(PersonalityKind.Methodical)]
        [InlineData(PersonalityKind.Gambler)]
        [InlineData(PersonalityKind.Quartermaster)]
        public void The_weaker_side_still_defends(PersonalityKind kind)
        {
            for (var seed = 1; seed <= 3; seed++)
            {
                var war = Maps.Build(Shape.Lopsided, Conquest, seed).Play(kind, PersonalityKind.Balanced);
                war.Run(1500);

                Assert.Contains(
                    war.Sides[0].Plans, p => p.Operations.Any(o => o.Kind == OperationKind.Defend && o.Units.Count > 0));
            }
        }
    }
}
