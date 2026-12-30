using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class PersonalityTests
    {
        private static readonly PersonalityKind[] All =
            (PersonalityKind[])Enum.GetValues(typeof(PersonalityKind));

        private static string Values(object options)
        {
            return string.Join(";", options.GetType().GetFields().Select(f => f.Name + "=" + f.GetValue(options)));
        }

        [Fact]
        public void Balanced_leaves_the_numbers_alone()
        {
            var planner = new PlannerOptions();
            var stance = new StanceOptions();

            Assert.Same(planner, Personality.Apply(PersonalityKind.Balanced, planner));
            Assert.Same(stance, Personality.Apply(PersonalityKind.Balanced, stance));
            Assert.Equal(Values(new PlannerOptions()), Values(planner));
            Assert.Equal(Values(new StanceOptions()), Values(stance));
            Assert.Equal(PersonalityKind.Balanced, new Commander(planner, stance, 1).Personality);
        }

        [Fact]
        public void The_others_change_a_copy_and_stay_moderate()
        {
            foreach (var kind in All.Where(k => k != PersonalityKind.Balanced))
            {
                var planner = new PlannerOptions();
                var stance = new StanceOptions();

                var shifted = Personality.Apply(kind, planner);
                var stanced = Personality.Apply(kind, stance);

                Assert.Equal(Values(new PlannerOptions()), Values(planner));
                Assert.Equal(Values(new StanceOptions()), Values(stance));
                Assert.NotEqual(Values(planner), Values(shifted));
                Assert.InRange(shifted.AttackMargin, 1.15f, 1.6f);
                Assert.InRange(shifted.ReserveShare, 0.1f, 0.3f);
                Assert.InRange(shifted.DefendDesired, 1.3f, 1.8f);
                // Stances keep their gaps, so they do not flicker.
                Assert.True(stanced.AttackUntil < stanced.AttackAt);
                Assert.True(stanced.RebuildAt < stanced.RebuildUntil);
            }
        }

        [Fact]
        public void Each_leans_the_way_its_name_says()
        {
            Func<PersonalityKind, PlannerOptions> of = k => Personality.Apply(k, new PlannerOptions());
            var balanced = of(PersonalityKind.Balanced);
            var aggressive = of(PersonalityKind.Aggressive);
            var cautious = of(PersonalityKind.Cautious);
            var air = of(PersonalityKind.AirFocused);

            Assert.True(aggressive.AttackMargin < balanced.AttackMargin);
            Assert.True(aggressive.ReserveShare < balanced.ReserveShare);
            Assert.True(aggressive.Patience < balanced.Patience);
            Assert.True(cautious.AttackMargin > balanced.AttackMargin);
            Assert.True(cautious.ReserveShare > balanced.ReserveShare);
            Assert.True(cautious.DefendDesired > balanced.DefendDesired);
            Assert.True(air.CapAircraft > balanced.CapAircraft);
            Assert.True(air.StrikeAircraft > balanced.StrikeAircraft);
            Assert.True(air.FactoryValue > balanced.FactoryValue);
        }

        [Fact]
        public void A_fixed_choice_is_taken_and_a_random_one_follows_the_seed()
        {
            foreach (var kind in All)
            {
                var choice = (PersonalityChoice)Enum.Parse(typeof(PersonalityChoice), kind.ToString());
                for (var seed = 0; seed < 20; seed++)
                    Assert.Equal(kind, Personality.Pick(choice, seed));
            }
            var seeds = new Random(7);
            var drawn = new List<PersonalityKind>();
            for (var i = 0; i < 400; i++)
            {
                var seed = seeds.Next();
                drawn.Add(Personality.Pick(PersonalityChoice.Random, seed));
                Assert.Equal(drawn[i], Personality.Pick(PersonalityChoice.Random, seed));
            }
            foreach (var kind in All)
                Assert.InRange(drawn.Count(k => k == kind), 60, 140);
        }

        /// <summary>The first minutes, from one starting state and seed: who goes where and what takes off.</summary>
        private static string Opening(Shape shape, int seed, PersonalityKind kind)
        {
            var war = Maps.Build(shape, Victory.Bases | Victory.Factories, seed).Play(kind, kind);
            war.AirPower = true;
            war.Run(10);
            var plans = war.Sides[0].Plans;
            return string.Join("\n", plans.Select(p =>
                string.Join(";", p.Operations.Select(o => o.Key + " " + o.Units.Count))
                + "|" + p.Reserve.Count + "|" + p.Garrisons.Count
                + "|" + string.Join(";", p.Air.Spawns.Select(s => s.MissionKey))));
        }

        [Fact]
        public void Openings_differ_between_personalities()
        {
            foreach (var shape in new[] { Shape.Symmetric, Shape.Lopsided })
            {
                for (var seed = 1; seed <= 3; seed++)
                {
                    var openings = All.Select(k => Opening(shape, seed, k)).ToList();
                    Assert.Equal(All.Length, openings.Distinct().Count());
                }
            }
        }
    }
}
