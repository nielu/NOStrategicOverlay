using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class EnemyMemoryTests
    {
        private static readonly IntelOptions Options = new IntelOptions();

        private static MissionSite Site(string id = "Kuria", float x = 0f)
        {
            return new MissionSite { Id = id, Position = new MapPoint(x, 0f) };
        }

        private static Contact Enemy(
            string id, float x = 0f, float lastSeen = 0f, UnitClass kind = UnitClass.Vehicle, float antiArmour = 1f)
        {
            return new Contact
            {
                Id = id,
                Class = kind,
                Position = new MapPoint(x, 0f),
                LastSeen = lastSeen,
                Strength = new Strength(antiArmour, 0.5f, 3f)
            };
        }

        private static SideReading Reading(params Contact[] contacts)
        {
            return new SideReading { Contacts = contacts.ToList() };
        }

        private static SideReading Observer(float x, params Contact[] contacts)
        {
            var reading = Reading(contacts);
            reading.Units.Add(new OwnUnit { Id = "own", Class = UnitClass.Aircraft, Position = new MapPoint(x, 0f) });
            return reading;
        }

        private static SideMemory Seeing(float now, SideReading reading, params MissionSite[] sites)
        {
            var memory = new SideMemory();
            memory.Update(now, reading, sites, Options);
            return memory;
        }

        [Fact]
        public void Confidence_HalvesAfterThreeMinutesForVehicles()
        {
            Assert.Equal(1f, SideMemory.Confidence(Enemy("a", lastSeen: 100f), 100f, Options), 3);
            Assert.Equal(0.5f, SideMemory.Confidence(Enemy("a", lastSeen: 100f), 280f, Options), 3);
            Assert.Equal(0.25f, SideMemory.Confidence(Enemy("a", lastSeen: 100f), 460f, Options), 3);
        }

        [Fact]
        public void Confidence_HalvesAfterThirtyMinutesForBuildings()
        {
            var building = Enemy("a", kind: UnitClass.Building);
            Assert.True(building.Static);
            Assert.Equal(0.5f, SideMemory.Confidence(building, 1800f, Options), 3);
        }

        [Fact]
        public void Confidence_NeverAboveOne()
        {
            Assert.Equal(1f, SideMemory.Confidence(Enemy("a", lastSeen: 10f), 5f, Options), 3);
        }

        [Fact]
        public void Contact_GoneFromTheDatabaseIsForgotten()
        {
            var memory = Seeing(0f, Reading(Enemy("a"), Enemy("b")));
            memory.Update(45f, Reading(Enemy("b")), new MissionSite[0], Options);
            Assert.Equal("b", memory.Contacts.Single().Id);
        }

        [Fact]
        public void Site_NeverScouted_WithNothingKnownAndNobodyNear()
        {
            var report = Seeing(10f, Observer(4100f), Site()).Report(Site(), 10f, Options);
            Assert.Equal(SiteKnowledge.NeverScouted, report.State);
        }

        [Fact]
        public void Site_SeenEmpty_RemembersWhenItWasLookedAt()
        {
            var memory = Seeing(10f, Observer(3900f), Site());
            memory.Update(55f, Observer(9000f), new[] { Site() }, Options);

            var report = memory.Report(Site(), 100f, Options);
            Assert.Equal(SiteKnowledge.SeenEmpty, report.State);
            Assert.Equal(10f, report.Time);
            Assert.Equal(0f, report.Forces.AntiArmour);
        }

        [Fact]
        public void Site_Seen_SumsTheContactsAroundIt()
        {
            var reading = Reading(Enemy("a", 500f, 20f), Enemy("b", -1900f, 40f), Enemy("far", 2100f, 90f));
            var report = Seeing(100f, reading, Site()).Report(Site(), 100f, Options);

            Assert.Equal(SiteKnowledge.Seen, report.State);
            Assert.Equal(2f, report.Forces.AntiArmour);
            Assert.Equal(1f, report.Forces.AntiAir);
            Assert.Equal(6f, report.Forces.Capture);
            Assert.Equal(40f, report.Time);
            Assert.Equal(SideMemory.Confidence(Enemy("b", lastSeen: 40f), 100f, Options), report.Confidence, 3);
        }

        [Fact]
        public void Site_Seen_IsAsFreshAsALaterLook()
        {
            var report = Seeing(100f, Observer(0f, Enemy("a", lastSeen: 20f)), Site()).Report(Site(), 100f, Options);
            Assert.Equal(SiteKnowledge.Seen, report.State);
            Assert.Equal(100f, report.Time);
        }

        private static SideReading Observer(float x, UnitClass observer, params Contact[] contacts)
        {
            var reading = Reading(contacts);
            reading.Units.Add(new OwnUnit { Id = "own", Class = observer, Position = new MapPoint(x, 0f) });
            return reading;
        }

        [Theory]
        [InlineData(UnitClass.Vehicle, true)]
        [InlineData(UnitClass.Artillery, true)]
        [InlineData(UnitClass.Ship, true)]
        [InlineData(UnitClass.Aircraft, true)]
        [InlineData(UnitClass.Building, false)]
        public void Site_IsLookedAtByUnitsThatMove(UnitClass observer, bool looked)
        {
            var report = Seeing(10f, Observer(0f, observer), Site()).Report(Site(), 10f, Options);
            Assert.Equal(looked, report.Looked);
        }

        [Fact]
        public void Site_ContactsWithoutCombatStrengthDoNotScoutIt()
        {
            var factory = Enemy("f", kind: UnitClass.Building);
            factory.Strength = new Strength(0f, 0f, 2f);
            var report = Seeing(0f, Reading(factory), Site()).Report(Site(), 0f, Options);

            Assert.Equal(SiteKnowledge.NeverScouted, report.State);
            Assert.Equal(1, report.Contacts);
        }

        [Fact]
        public void Site_LookedAtWithOnlyHarmlessContactsIsUndefended()
        {
            var factory = Enemy("f", kind: UnitClass.Building);
            factory.Strength = new Strength(0f, 0f, 0f);
            var report = Seeing(30f, Observer(3000f, factory), Site()).Report(Site(), 30f, Options);

            Assert.Equal(SiteKnowledge.SeenEmpty, report.State);
            Assert.Equal(30f, report.Time);
            Assert.Equal(1, report.Contacts);
        }

        [Fact]
        public void Site_AntiAirAloneIsCombatStrength()
        {
            var sam = Enemy("s");
            sam.Strength = new Strength(0f, 1f, 0f);
            var report = Seeing(0f, Reading(sam), Site()).Report(Site(), 0f, Options);
            Assert.Equal(SiteKnowledge.Seen, report.State);
        }

        [Fact]
        public void Site_ArtilleryIsNotAmongItsForces()
        {
            var gun = Enemy("g", kind: UnitClass.Artillery);
            var report = Seeing(0f, Reading(gun), Site()).Report(Site(), 0f, Options);

            Assert.Equal(SiteKnowledge.NeverScouted, report.State);
            Assert.Equal(0f, report.Forces.AntiArmour);
            Assert.Equal(1, report.Contacts);
        }

        [Fact]
        public void Site_ReachesAsFarAsItsCaptureRadius()
        {
            var site = Site();
            site.Radius = 3000f;
            var report = Seeing(0f, Reading(Enemy("a", 2900f)), site).Report(site, 0f, Options);
            Assert.Equal(SiteKnowledge.Seen, report.State);
        }

        [Fact]
        public void Site_IsNeverSmallerThanTheDefaultRadius()
        {
            var site = Site();
            site.Radius = 500f;
            var report = Seeing(0f, Reading(Enemy("a", 1900f)), site).Report(site, 0f, Options);
            Assert.Equal(SiteKnowledge.Seen, report.State);
        }

        [Fact]
        public void Site_ReportsForcesInFullAndWeightedByConfidence()
        {
            var reading = Reading(Enemy("a", lastSeen: 180f), Enemy("b", lastSeen: 0f));
            var report = Seeing(180f, reading, Site()).Report(Site(), 180f, Options);

            Assert.Equal(2f, report.Forces.AntiArmour, 3);
            Assert.Equal(1.5f, report.Weighted.AntiArmour, 3);
            Assert.Equal(4.5f, report.Weighted.Capture, 3);
        }

        [Theory]
        [InlineData(120f, 1900f, UnitClass.Vehicle, true)]
        [InlineData(119f, 1900f, UnitClass.Vehicle, false)]
        [InlineData(120f, 2100f, UnitClass.Vehicle, false)]
        [InlineData(120f, 1900f, UnitClass.Building, false)]
        public void Contact_StaleAndNotFoundWhereItWasIsDisproved(
            float now, float observerAt, UnitClass enemy, bool disproved)
        {
            var reading = Observer(observerAt, UnitClass.Vehicle, Enemy("a", kind: enemy));
            var memory = Seeing(now, reading, Site());

            Assert.Equal(disproved, memory.Contacts.Single().Disproved);
            var report = memory.Report(Site(), now, Options);
            Assert.Equal(disproved ? SiteKnowledge.SeenEmpty : SiteKnowledge.Seen, report.State);
            Assert.Equal(disproved ? 0 : 1, report.Contacts);
        }

        [Fact]
        public void Contact_StaysDisprovedUntilSeenAgain()
        {
            var memory = Seeing(200f, Observer(0f, Enemy("a")), Site());
            memory.Update(245f, Reading(Enemy("a")), new[] { Site() }, Options);
            Assert.True(memory.Contacts.Single().Disproved);

            memory.Update(290f, Reading(Enemy("a", lastSeen: 280f)), new[] { Site() }, Options);
            Assert.False(memory.Contacts.Single().Disproved);
            Assert.Equal(SiteKnowledge.Seen, memory.Report(Site(), 290f, Options).State);
        }

        [Fact]
        public void Strength_AntiAirNeedsAWeaponThatReachesAircraft()
        {
            Assert.Equal(0f, Strength.Of(0f, 1f, 0f, 2f).AntiAir);
            var sam = Strength.Of(0.1f, 0.7f, 8000f, 3f);
            Assert.Equal(0.7f, sam.AntiAir);
            Assert.Equal(0.1f, sam.AntiArmour);
            Assert.Equal(3f, sam.Capture);
        }

        private static Contact Harmless(string id, float x = 0f, float lastSeen = 0f)
        {
            var contact = Enemy(id, x, lastSeen, UnitClass.Building);
            contact.Strength = new Strength(0f, 0f, 0f);
            return contact;
        }

        /// <summary>A read at 0 with nothing, then one at 45 with these, and no own unit anywhere.</summary>
        private static SiteReport Sighted(params Contact[] contacts)
        {
            var memory = Seeing(0f, Reading(), Site());
            memory.Update(45f, Reading(contacts), new[] { Site() }, Options);
            return memory.Report(Site(), 45f, Options);
        }

        [Fact]
        public void Site_TwoFreshSightingsThereAreALookAtIt()
        {
            var report = Sighted(Harmless("a", lastSeen: 30f), Harmless("b", 1900f, 45f));

            Assert.True(report.Looked);
            Assert.Equal(SiteKnowledge.SeenEmpty, report.State);
            Assert.Equal(45f, report.Time);
        }

        [Fact]
        public void Site_OneFreshSightingIsNotALookAtIt()
        {
            var report = Sighted(Harmless("a", lastSeen: 30f), Harmless("far", 2100f, 30f));

            Assert.False(report.Looked);
            Assert.Equal(SiteKnowledge.NeverScouted, report.State);
        }

        [Fact]
        public void Site_SightingsFromBeforeTheLastReadAreNotFresh()
        {
            var memory = Seeing(45f, Reading(), Site());
            memory.Update(90f, Reading(Harmless("a", lastSeen: 45f), Harmless("b", lastSeen: 80f)), new[] { Site() }, Options);

            Assert.False(memory.Report(Site(), 90f, Options).Looked);
        }

        [Fact]
        public void Site_TheFirstReadHasNoFreshSightings()
        {
            var report = Seeing(10f, Reading(Harmless("a", lastSeen: 9f), Harmless("b", lastSeen: 9f)), Site())
                .Report(Site(), 10f, Options);

            Assert.False(report.Looked);
        }

        [Fact]
        public void Site_SightedFromAfarWithCombatStrengthReadsAsDefended()
        {
            var report = Sighted(
                Enemy("a", lastSeen: 30f, kind: UnitClass.Building), Harmless("b", lastSeen: 30f));

            Assert.True(report.Looked);
            Assert.Equal(SiteKnowledge.Seen, report.State);
            Assert.Equal(1f, report.Forces.AntiArmour);
        }

        /// <summary>Vehicles only pass through: seeing them says nothing of what else is there.</summary>
        [Fact]
        public void Site_VehiclesSightedThereAndGoneDoNotMakeItEmpty()
        {
            var memory = Seeing(0f, Reading(), Site());
            memory.Update(45f, Reading(Enemy("a", lastSeen: 45f), Enemy("b", lastSeen: 45f)), new[] { Site() }, Options);
            memory.Update(
                90f, Reading(Enemy("a", 8000f, 90f), Enemy("b", 8000f, 90f)), new[] { Site() }, Options);

            var report = memory.Report(Site(), 90f, Options);
            Assert.False(report.Looked);
            Assert.Equal(SiteKnowledge.NeverScouted, report.State);
        }

        [Theory]
        [InlineData(0.1f, 0f)]
        [InlineData(0.2f, 0f)]
        [InlineData(0.46f, 0f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(1f, 1f)]
        public void Strength_AntiAirNeedsAnAirDefenceRating(float rating, float counted)
        {
            Assert.Equal(counted, Strength.Of(1f, rating, 4000f, 0f).AntiAir);
        }

        [Fact]
        public void Site_EnemiesThatLeftAnUnvisitedSiteDoNotMakeItEmpty()
        {
            var memory = Seeing(0f, Reading(Enemy("a")), Site());
            memory.Update(45f, Reading(Enemy("a", 20000f, 45f)), new[] { Site() }, Options);
            Assert.Equal(SiteKnowledge.NeverScouted, memory.Report(Site(), 45f, Options).State);
        }

        [Fact]
        public void A_contact_is_seen_only_while_fresh()
        {
            var memory = new SideMemory();
            var reading = new SideReading();
            reading.Contacts.Add(new Contact { Id = "a", LastSeen = 0f });
            var options = new IntelOptions();
            memory.Update(0f, reading, new MissionSite[0], options);
            Assert.True(memory.Sees("a", 100f, options));
            Assert.False(memory.Sees("a", 400f, options));
            Assert.False(memory.Sees("b", 0f, options));
        }
    }
}
