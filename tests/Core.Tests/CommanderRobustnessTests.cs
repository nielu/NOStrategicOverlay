using System;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Bad readings from the game must neither hang a tick nor throw.</summary>
    public class CommanderRobustnessTests
    {
        private static CommanderScenario World(int vehicles = 8)
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(vehicles, 0f);
            world.Capture("near", 0.5f);
            world.Look("near");
            return world;
        }

        /// <summary>
        /// On a thread of its own: the simulations keep the pool busy, and on a machine with few cores a tick
        /// would wait there far longer than it takes. The limit only has to tell an end from none.
        /// </summary>
        private static Plan Ticked(CommanderScenario world)
        {
            Plan plan = null;
            ExceptionDispatchInfo failed = null;
            var run = new Thread(() =>
            {
                try
                {
                    world.Tick();
                    plan = world.Tick(45f);
                }
                catch (Exception e)
                {
                    failed = ExceptionDispatchInfo.Capture(e);
                }
            }) { IsBackground = true };
            run.Start();
            Assert.True(run.Join(TimeSpan.FromSeconds(60)), "the tick does not end");
            if (failed != null)
                failed.Throw();
            return plan;
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(1e30f)]
        public void BadPositions_AreLeftOut(float bad)
        {
            var world = World();
            world.Enemy("lost", bad);
            world.Enemy("sam", bad, 0f, strength: 0f, airRange: 10000f);
            world.Site("nowhere", "Red", bad);
            world.Capture("nowhere", 0.5f);
            world.Units[0].Position = new MapPoint(bad, 0f);
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Rearm, TargetId = "gone", Position = new MapPoint(bad, 0f) });

            var plan = Ticked(world);

            Assert.Equal("near", plan.MainAttack.TargetId);
            Assert.DoesNotContain(world.Units[0].Id, plan.MainAttack.Units);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void BadNumbers_DoNotThrow(float bad)
        {
            var world = World();
            world.Capture("near", bad);
            world.Units[0].Strength = new Strength(bad, 0f, 1f);
            world.Units[1].TopSpeed = bad;
            world.Enemy("e1", 20000f, 0f, bad);
            world.Enemy("e2", 20000f, 0f, lastSeen: bad);
            world.Sites[1].Radius = bad;

            var plan = Ticked(world);

            Assert.Equal("near", plan.MainAttack.TargetId);
        }

        [Fact]
        public void DuplicatesAndMissingIds_DoNotThrow()
        {
            var world = World();
            world.Capture("near", 0.4f);
            world.Site("x", "", 0f, 20000f);
            world.Site("x", "", 0f, 21000f);
            world.Capture("x", 0.3f);
            world.Capture("x", 0.2f);
            world.Capture(null, 0.2f);
            world.Sites.Add(new MissionSite { Id = null, Owner = "Blue" });
            for (var i = 0; i < 2; i++)
                world.Needs.Add(new SupportNeed { Kind = OperationKind.Rearm, TargetId = "home", Urgency = 1f });
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Repair, TargetId = null, Urgency = 1f });

            var plan = Ticked(world);

            Assert.Equal(plan.Operations.Count, plan.Operations.Select(o => o.Key).Distinct().Count());
        }

        [Fact]
        public void NoGarrisonsAsked_IsNoDivisionByZero()
        {
            var world = World();
            world.Options.VehiclesPerGarrison = 0;

            Assert.Empty(Ticked(world).Garrisons);
        }
    }
}
