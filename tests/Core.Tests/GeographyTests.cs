using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class GeographyTests
    {
        private static MissionSite Base(string owner, float x, float z = 0f, SiteKind kind = SiteKind.Airbase)
        {
            return new MissionSite { Id = owner + x, Kind = kind, Owner = owner, Position = new MapPoint(x, z) };
        }

        private static OwnUnit Own(float x, float z = 0f, UnitClass kind = UnitClass.Vehicle)
        {
            return new OwnUnit { Class = kind, Position = new MapPoint(x, z) };
        }

        private static Contact Enemy(
            float x, float z = 0f, float groundRange = 0f, float airRange = 0f,
            UnitClass kind = UnitClass.Vehicle, float lastSeen = 0f)
        {
            return new Contact
            {
                Id = "c" + x + "," + z, Class = kind, Position = new MapPoint(x, z), LastSeen = lastSeen,
                GroundRange = groundRange, AirRange = airRange,
                Strength = new Strength(1f, airRange > 0f ? 0.5f : 0f, 0f)
            };
        }

        private static Geography Build(
            OwnUnit[] units = null, Contact[] contacts = null, MissionSite[] sites = null, float now = 0f)
        {
            return Geography.Build(
                "Blue", units ?? new OwnUnit[0], contacts ?? new Contact[0], sites ?? new MissionSite[0], now,
                new IntelOptions(), new GeographyOptions());
        }

        [Fact]
        public void Front_RunsBetweenTheTwoSidesBases()
        {
            var geography = Build(sites: new[] { Base("Blue", 0f), Base("Red", 20000f) });

            Assert.NotEmpty(geography.Front);
            Assert.All(geography.Front, p => Assert.InRange(p.X, 8000f, 12000f));
            Assert.True(geography.AtFront(new MapPoint(10000f, 0f)));
            Assert.False(geography.AtFront(new MapPoint(0f, 0f)));
            Assert.False(geography.AtFront(new MapPoint(20000f, 0f)));
        }

        [Fact]
        public void Front_IsAbsentWithoutAKnownEnemy()
        {
            var geography = Build(new[] { Own(0f) }, sites: new[] { Base("Blue", 0f), Base("", 5000f) });

            Assert.Empty(geography.Front);
            Assert.False(geography.AtFront(new MapPoint(0f, 0f)));
            Assert.Equal(float.PositiveInfinity, geography.DistanceToFront(new MapPoint(0f, 0f)));
        }

        [Fact]
        public void Front_MovesWithTheStrongerSide()
        {
            var even = Build(new[] { Own(0f) }, new[] { Enemy(10000f) });
            var ahead = Build(new[] { Own(0f), Own(0f), Own(0f) }, new[] { Enemy(10000f) });

            var at = new MapPoint(5000f, 0f);
            Assert.True(ahead.Front.Where(p => p.Z > -2000f && p.Z < 2000f).Average(p => p.X)
                > even.Front.Where(p => p.Z > -2000f && p.Z < 2000f).Average(p => p.X));
            Assert.True(ahead.OwnInfluence(at) > ahead.EnemyInfluence(at));
        }

        [Fact]
        public void Influence_ForgetsDisprovedContactsAndFadesOldOnes()
        {
            var at = new MapPoint(1000f, 1000f);
            var fresh = Build(contacts: new[] { Enemy(1000f, 1000f) });
            var old = Build(contacts: new[] { Enemy(1000f, 1000f) }, now: 180f);
            var gone = Enemy(1000f, 1000f);
            gone.Disproved = true;

            Assert.Equal(3f, fresh.EnemyInfluence(at), 3);
            Assert.Equal(1.5f, old.EnemyInfluence(at), 3);
            Assert.Equal(0f, Build(contacts: new[] { gone }).EnemyInfluence(at));
        }

        [Fact]
        public void Influence_LeavesFactorySitesToUnitsAndMemory()
        {
            var geography = Build(sites: new[] { Base("Red", 1000f, 1000f, SiteKind.FactorySite) });

            Assert.Equal(0f, geography.EnemyInfluence(new MapPoint(1000f, 1000f)));
        }

        [Fact]
        public void AirDefences_AreCirclesOfKnownContactsThatReachAircraft()
        {
            var gone = Enemy(500f, airRange: 9000f);
            gone.Disproved = true;
            var geography = Build(
                contacts: new[] { Enemy(0f, airRange: 9000f), Enemy(100f, groundRange: 3000f), gone }, now: 180f);

            var circle = Assert.Single(geography.AirDefences);
            Assert.Equal(9000f, circle.Radius);
            Assert.Equal(0.5f, circle.AntiAir);
            Assert.Equal(0.5f, circle.Confidence, 3);
            Assert.Single(geography.Covering(new MapPoint(8900f, 0f)));
            Assert.Empty(geography.Covering(new MapPoint(9100f, 0f)));
        }

        [Fact]
        public void AirDefences_NeedAntiAirStrengthAsWellAsRange()
        {
            var toothless = Enemy(0f);
            toothless.AirRange = 9000f;

            Assert.Empty(Build(contacts: new[] { toothless }).AirDefences);
        }

        [Fact]
        public void Front_WithoutContactIsTheOwnSitesNearestTheEnemy()
        {
            var geography = Build(sites: new[]
            {
                Base("Blue", 0f), Base("Blue", -20000f), Base("Blue", -40000f, 0f, SiteKind.FactorySite),
                Base("Red", 40000f), Base("Red", 90000f)
            });

            Assert.Empty(geography.Front);
            // The nearest own site is 40 km from an enemy airbase, so the front reaches 60 km.
            Assert.True(geography.AtFront(new MapPoint(0f, 0f)));
            Assert.True(geography.AtFront(new MapPoint(-20000f, 0f)));
            Assert.False(geography.AtFront(new MapPoint(-20100f, 0f)));
            Assert.False(geography.AtFront(new MapPoint(-40000f, 0f)));
            Assert.Equal(6000f, geography.DistanceToFront(new MapPoint(-20000f, 0f)), 0);
            Assert.Equal(26000f, geography.DistanceToFront(new MapPoint(-40000f, 0f)), 0);
            Assert.Equal(0f, geography.DistanceToFront(new MapPoint(30000f, 0f)));
        }

        [Fact]
        public void Update_ReplacesThePictureWithoutAllocatingItAgain()
        {
            var units = Enumerable.Range(0, 200).Select(i => Own(i * 400f, i % 7 * 3000f)).ToArray();
            var contacts = new[] { Enemy(100000f, groundRange: 3000f, airRange: 5000f) };
            var sites = new[] { Base("Blue", 0f), Base("Red", 20000f) };
            var intel = new IntelOptions();
            var geography = Build(units, contacts, sites);
            var front = geography.Front.Count;
            var influence = geography.OwnInfluence(new MapPoint(0f, 0f));

            var before = GC.GetAllocatedBytesForCurrentThread();
            geography.Update("Blue", units, contacts, sites, 0f, intel);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.InRange(allocated, 0, 1000);
            Assert.Equal(front, geography.Front.Count);
            Assert.Equal(influence, geography.OwnInfluence(new MapPoint(0f, 0f)));
            Assert.Single(geography.AirDefences);

            geography.Update("Blue", new OwnUnit[0], new Contact[0], new MissionSite[0], 0f, intel);

            Assert.Empty(geography.Front);
            Assert.Empty(geography.AirDefences);
            Assert.Equal(0f, geography.OwnInfluence(new MapPoint(0f, 0f)));
            Assert.False(geography.InEnemyRange(new MapPoint(100000f, 0f)));
        }

        [Fact]
        public void AssemblyPoint_IsShortOfTheTarget()
        {
            var point = Build().AssemblyPoint(new MapPoint(10000f, 0f), new MapPoint(0f, 0f));

            Assert.Equal(7000f, point.Value.X, 1);
            Assert.Equal(0f, point.Value.Z, 1);
        }

        [Fact]
        public void AssemblyPoint_StaysOutOfKnownEnemyRange()
        {
            var geography = Build(contacts: new[] { Enemy(10000f, groundRange: 4000f) });

            var point = geography.AssemblyPoint(new MapPoint(10000f, 0f), new MapPoint(0f, 0f));

            // 4000 of range and 500 of margin, found in steps of 500.
            Assert.Equal(5000f, point.Value.X, 1);
        }

        [Fact]
        public void AssemblyPoint_IgnoresArtilleryAndCapsLongRanges()
        {
            var geography = Build(contacts: new[]
            {
                Enemy(10000f, groundRange: 30000f, kind: UnitClass.Artillery),
                Enemy(30000f, groundRange: 50000f, kind: UnitClass.Ship)
            });

            var point = geography.AssemblyPoint(new MapPoint(30000f, 0f), new MapPoint(0f, 0f));

            Assert.Equal(21000f, point.Value.X, 1);
        }

        [Fact]
        public void AssemblyPoint_IsNothingWhenTheWholeWayIsInRange()
        {
            var geography = Build(contacts: new[] { Enemy(1000f, groundRange: 4000f) });

            Assert.Null(geography.AssemblyPoint(new MapPoint(2000f, 0f), new MapPoint(0f, 0f)));
        }

        [Fact]
        public void AssemblyPoint_SkipsGroundNobodyCanWaitOn()
        {
            var options = new GeographyOptions { CanGather = p => p.X < 4000f || p.X > 9000f };
            var geography = new Geography(options);

            var point = geography.AssemblyPoint(new MapPoint(10000f, 0f), new MapPoint(0f, 0f));

            Assert.Equal(3500f, point.Value.X, 1);
            options.CanGather = p => false;
            Assert.Null(geography.AssemblyPoint(new MapPoint(10000f, 0f), new MapPoint(0f, 0f)));
        }

        [Fact]
        public void AssemblyPoint_IsTheStartWhenThatIsAlreadyClose()
        {
            var point = Build().AssemblyPoint(new MapPoint(1000f, 0f), new MapPoint(0f, 0f));

            Assert.Equal(0f, point.Value.X, 1);
        }
    }
}
