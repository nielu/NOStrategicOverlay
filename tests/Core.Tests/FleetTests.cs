using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>
    /// Sea to the west of x = 0, land to the east, unless a test says otherwise. Power is the unit's value,
    /// reach that of its guns and short missiles.
    /// </summary>
    public class FleetTests
    {
        private static readonly MapPoint Coast = new MapPoint(2000f, 0f);

        private readonly FleetPicture picture = new FleetPicture
        {
            Water = (id, p) => p.X < -500f,
            Route = (id, from, to) => to.X < -500f
        };

        private static Fleet Of(PersonalityKind kind = PersonalityKind.Balanced)
        {
            return new Fleet(Core.Personality.Apply(kind, new PlannerOptions()));
        }

        private Warship Frigate(string id, float x, float z = 0f)
        {
            var ship = new Warship { Id = id, Position = new MapPoint(x, z), Power = 750f, Reach = 40000f };
            picture.Ships.Add(ship);
            return ship;
        }

        private void Enemy(float x, float z, float power, float reach, bool ship = true)
        {
            picture.Threats.Add(new SeaThreat
            {
                Position = new MapPoint(x, z), Power = power, Reach = reach, Ship = ship
            });
        }

        private static float Distance(MapPoint a, MapPoint b)
        {
            return Route.Straight(a, b).Metres;
        }

        [Fact]
        public void WithNothingToDo_NoShipIsPlaced()
        {
            Frigate("a", -30000f);
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void ShipSupportsTheAttack_FromWaterWithinReach()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var station = Of().Plan(picture).Single();
            Assert.Equal("a", station.Id);
            Assert.False(station.Defending);
            Assert.True(station.At.X < -500f);
            Assert.InRange(Distance(station.At, Coast), 7000f, 38000f);
        }

        [Fact]
        public void TargetOutOfReachOfAnyWater_IsNotCovered()
        {
            Frigate("a", -60000f);
            picture.Attack = new MapPoint(45000f, 0f);
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void ShipWithoutSurfaceGuns_IsNotPlaced()
        {
            Frigate("a", -60000f).Reach = 0f;
            picture.Attack = Coast;
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void AThreatenedPlaceComesBeforeTheAttack_AndOneShipIsEnoughForIt()
        {
            Frigate("a", -40000f, 30000f);
            Frigate("b", -40000f, -30000f);
            picture.Defend.Add(new MapPoint(2000f, 30000f));
            picture.Attack = new MapPoint(2000f, -30000f);
            var stations = Of().Plan(picture);
            Assert.True(stations.Single(s => s.Id == "a").Defending);
            Assert.False(stations.Single(s => s.Id == "b").Defending);
        }

        [Fact]
        public void OneShipGoesToTheThreatenedPlaceRatherThanTheAttack()
        {
            Frigate("a", -40000f);
            picture.Defend.Add(Coast);
            picture.Attack = new MapPoint(2000f, -30000f);
            Assert.True(Of().Plan(picture).Single().Defending);
        }

        [Fact]
        public void SparesCoverTheThreatenedPlace_WhenThereIsNoAttack()
        {
            Frigate("a", -40000f);
            Frigate("b", -40000f, 1000f);
            picture.Defend.Add(Coast);
            var stations = Of().Plan(picture);
            Assert.Equal(2, stations.Count);
            Assert.True(Distance(stations[0].At, stations[1].At) >= 600f);
        }

        [Fact]
        public void AggressiveGoesCloser_CautiousStaysBack()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var aggressive = Distance(Of(PersonalityKind.Aggressive).Plan(picture).Single().At, Coast);
            var gambler = Distance(Of(PersonalityKind.Gambler).Plan(picture).Single().At, Coast);
            var balanced = Distance(Of().Plan(picture).Single().At, Coast);
            var cautious = Distance(Of(PersonalityKind.Cautious).Plan(picture).Single().At, Coast);
            var fortress = Distance(Of(PersonalityKind.Fortress).Plan(picture).Single().At, Coast);
            Assert.True(aggressive < balanced - 2000f);
            Assert.True(gambler < balanced - 2000f);
            Assert.True(cautious > balanced + 2000f);
            Assert.True(fortress > balanced + 2000f);
        }

        [Fact]
        public void ShortRangedShipStaysWithinItsGuns()
        {
            Frigate("a", -30000f).Reach = 10000f;
            picture.Attack = Coast;
            var station = Of(PersonalityKind.Cautious).Plan(picture).Single();
            Assert.InRange(Distance(station.At, Coast), 4000f, 9500f);
        }

        [Fact]
        public void KeepsClearOfAStrongerEnemyShip()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var free = Of().Plan(picture).Single().At;
            // A destroyer right where it would have gone.
            Enemy(free.X, free.Z, 1350f, 8000f);
            var station = Of().Plan(picture).Single();
            Assert.True(Distance(station.At, free) > 9000f);
        }

        [Fact]
        public void AWeakerEnemyShipIsNoReasonToKeepAway()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var free = Of().Plan(picture).Single().At;
            Enemy(free.X, free.Z, 190f, 10000f);
            Assert.Equal(free.X, Of().Plan(picture).Single().At.X);
        }

        [Fact]
        public void KeepsClearOfCoastalGuns_HoweverWeak()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var free = Of().Plan(picture).Single().At;
            Enemy(free.X, free.Z, 2f, 3000f, false);
            Assert.True(Distance(Of().Plan(picture).Single().At, free) > 3000f);
        }

        [Fact]
        public void DoesNotPassAStrongerShipOnTheWay()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            // A wall of destroyers between the ship and every station.
            for (var z = -60000f; z <= 60000f; z += 15000f)
                Enemy(-45000f, z, 1350f, 8000f);
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void NoStationWhereThereIsNoRoute()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            picture.Route = (id, from, to) => false;
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void TheRouteIsFromTheShipToTheStation()
        {
            var ship = Frigate("a", -60000f);
            picture.Attack = Coast;
            var asked = new List<MapPoint>();
            picture.Route = (id, from, to) =>
            {
                Assert.Equal(ship.Position.X, from.X);
                asked.Add(to);
                return to.Z > 5000f;
            };
            Assert.True(Of().Plan(picture).Single().At.Z > 5000f);
            Assert.NotEmpty(asked);
        }

        [Fact]
        public void AShipWellPlacedAlreadyStaysWhereItIs()
        {
            var ship = Frigate("a", -13000f);
            picture.Attack = Coast;
            var station = Of().Plan(picture).Single();
            Assert.Equal(ship.Position.X, station.At.X);
            Assert.Equal(ship.Position.Z, station.At.Z);
        }

        [Fact]
        public void AnOrderedShipIsNotSentElsewhereForNothing()
        {
            var ship = Frigate("a", -60000f);
            picture.Attack = Coast;
            var fleet = Of();
            var first = fleet.Plan(picture).Single().At;
            ship.Position = new MapPoint(-35000f, 9000f);
            picture.Attack = new MapPoint(2000f, 1500f);
            var second = fleet.Plan(picture).Single().At;
            Assert.Equal(first.X, second.X);
            Assert.Equal(first.Z, second.Z);
        }

        [Fact]
        public void NoStationIsCloseAhead()
        {
            // It may not stay, in the shallows, and the nearest good water is just next to it.
            var ship = Frigate("a", -13000f);
            picture.Attack = Coast;
            picture.Water = (id, p) => p.X < -500f && Distance(p, ship.Position) > 100f;
            var station = Of().Plan(picture).Single();
            Assert.True(Distance(station.At, ship.Position) >= 1500f);
        }

        [Fact]
        public void NumbersThatAreNoNumbers_DoNotThrow()
        {
            Frigate("a", float.NaN);
            Frigate("b", -60000f).Reach = float.PositiveInfinity;
            picture.Attack = new MapPoint(float.NaN, 0f);
            picture.Defend.Add(Coast);
            Enemy(float.NaN, 0f, float.NaN, float.NaN);
            Assert.Empty(Of().Plan(picture));
        }

        [Fact]
        public void AFleetOrderIsGivenOnce_AndLetGoWhenNothingWantsTheShip()
        {
            var orders = new GroundOrders(Fleet.Orders());
            var state = new UnitState { Position = new MapPoint(-30000f, 0f), Free = true };
            Func<string, UnitState?> read = id => state;
            var to = new MapPoint(-13000f, 0f);
            orders.Want(new Dictionary<string, MapPoint> { { "a", to } });
            var request = orders.Next(0f, read);
            Assert.Equal(to.X, request.To.X);
            orders.Issued("a", 0f, request.To, request.To, state);
            orders.Want(new Dictionary<string, MapPoint> { { "a", to } });
            Assert.Null(orders.Next(100f, read));
            orders.Want(new Dictionary<string, MapPoint>());
            Assert.Equal(ReleaseReason.NoDestination, orders.Check(101f, read).Single().Reason);
            Assert.False(orders.Holds("a"));
        }

        [Fact]
        public void AShipThatOnlyCirclesIsGivenUp()
        {
            var orders = new GroundOrders(Fleet.Orders());
            var state = new UnitState { Position = new MapPoint(-30000f, 0f), Free = true };
            Func<string, UnitState?> read = id => state;
            var to = new MapPoint(-13000f, 0f);
            orders.Want(new Dictionary<string, MapPoint> { { "a", to } });
            orders.Next(0f, read);
            orders.Issued("a", 0f, to, to, state);
            // Three kilometres out to sea: moving, and no nearer.
            state.Position = new MapPoint(-33000f, 0f);
            Assert.Empty(orders.Check(200f, read));
            Assert.Equal(ReleaseReason.Stuck, orders.Check(400f, read).Single().Reason);
            Assert.True(orders.Blocked("a"));
        }

        [Fact]
        public void AnyoneElsesDestinationEndsAFleetOrderAtOnce()
        {
            var orders = new GroundOrders(Fleet.Orders());
            var state = new UnitState { Position = new MapPoint(-30000f, 0f), Free = true };
            Func<string, UnitState?> read = id => state;
            var to = new MapPoint(-13000f, 0f);
            orders.Want(new Dictionary<string, MapPoint> { { "a", to } });
            orders.Next(0f, read);
            orders.Issued("a", 0f, to, to, state);
            orders.Replaced("a");
            Assert.Equal(ReleaseReason.Overridden, orders.Check(1f, read).Single().Reason);
        }
    }
}
