using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class StanceTests
    {
        private static readonly StanceOptions Options = new StanceOptions();

        private static OwnUnit[] Own(int count, float antiArmour = 1f, UnitClass kind = UnitClass.Vehicle)
        {
            return Enumerable.Range(0, count)
                .Select(i => new OwnUnit { Class = kind, Strength = new Strength(antiArmour, 0f, 0f) }).ToArray();
        }

        private static Contact[] Enemy(int count, UnitClass kind = UnitClass.Vehicle)
        {
            return Enumerable.Range(0, count)
                .Select(i => new Contact { Class = kind, Strength = new Strength(1f, 0f, 0f) }).ToArray();
        }

        private static MissionSite Base(string owner, bool capturable = true, SiteKind kind = SiteKind.Airbase)
        {
            return new MissionSite { Kind = kind, Owner = owner, Capturable = capturable };
        }

        [Fact]
        public void Balance_ComparesAntiArmourOfOwnVehiclesWithKnownEnemyOnes()
        {
            Assert.Equal(1.25f, StanceRules.Balance(Own(20, 0.5f), Enemy(8), 0.5f, Options), 3);
        }

        [Fact]
        public void Balance_CountsVehiclesOnly()
        {
            var own = Own(6).Concat(Own(10, kind: UnitClass.Ship)).Concat(Own(10, kind: UnitClass.Aircraft))
                .Concat(Own(10, kind: UnitClass.Artillery));
            var enemy = Enemy(6).Concat(Enemy(9, UnitClass.Building)).Concat(Enemy(9, UnitClass.Ship))
                .Concat(Enemy(9, UnitClass.Artillery));
            Assert.Equal(1f, StanceRules.Balance(own, enemy, 0.5f, Options), 3);
        }

        [Theory]
        [InlineData(4)]
        [InlineData(40)]
        public void Balance_AssumesAnUnseenEnemyOfSixtyPercentOfOurStrength(int own)
        {
            Assert.Equal(1.667f, StanceRules.Balance(Own(own), Enemy(0), 0.5f, Options), 3);
            Assert.Equal(1.667f, StanceRules.Balance(Own(own), Enemy(1), 0.5f, Options), 3);
        }

        [Fact]
        public void Balance_IsNothingWithoutStrengthOfOurOwn()
        {
            Assert.Equal(0f, StanceRules.Balance(Own(0), Enemy(0), 0.5f, Options));
            Assert.Equal(0f, StanceRules.Balance(Own(0), Enemy(4), 1f, Options));
        }

        [Fact]
        public void Balance_LeansWithTheShareOfBasesHeld()
        {
            Assert.Equal(0.8f, StanceRules.Balance(Own(5), Enemy(5), 0f, Options), 3);
            Assert.Equal(1.2f, StanceRules.Balance(Own(5), Enemy(5), 1f, Options), 3);
        }

        [Fact]
        public void Held_IsTheShareOfCapturableAirbasesThatASideHolds()
        {
            var sites = new[]
            {
                Base("Boscali"), Base("Primeva"), Base(""), Base(""), Base("Primeva"), Base("Primeva"),
                Base("Boscali", capturable: false), Base("Boscali", kind: SiteKind.FactorySite)
            };
            Assert.Equal(0.25f, StanceRules.Held(sites, "Boscali"), 3);
        }

        [Fact]
        public void Held_IsEvenWhenNeitherSideHoldsOne()
        {
            Assert.Equal(0.5f, StanceRules.Held(new MissionSite[0], "Boscali"), 3);
            Assert.Equal(0.5f, StanceRules.Held(new[] { Base("") }, "Boscali"), 3);
        }

        [Theory]
        [InlineData(Stance.Hold, 1.29f, Stance.Hold)]
        [InlineData(Stance.Hold, 1.3f, Stance.Attack)]
        [InlineData(Stance.Attack, 1f, Stance.Attack)]
        [InlineData(Stance.Attack, 0.99f, Stance.Hold)]
        [InlineData(Stance.Attack, 0.5f, Stance.Rebuild)]
        [InlineData(Stance.Hold, 0.51f, Stance.Hold)]
        [InlineData(Stance.Hold, 0.5f, Stance.Rebuild)]
        [InlineData(Stance.Rebuild, 0.75f, Stance.Rebuild)]
        [InlineData(Stance.Rebuild, 0.76f, Stance.Hold)]
        [InlineData(Stance.Rebuild, 1.3f, Stance.Attack)]
        public void Next_LeavesAStanceLaterThanItEntersIt(Stance current, float balance, Stance expected)
        {
            Assert.Equal(expected, StanceRules.Next(current, balance, Options));
        }
    }
}
