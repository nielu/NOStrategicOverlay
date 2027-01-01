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
            // A wall of destroyers across the map, between the ship and every station.
            picture.HalfMap = new MapPoint(100000f, 60000f);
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
            var ship = Frigate("a", -40000f);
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
            ship.Ordered = first;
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

        /// <summary>
        /// A spit of land along x = -30000, up to z = 20000: nothing sails straight across it.
        /// </summary>
        private void Spit()
        {
            picture.Route = (id, from, to) =>
            {
                if (to.X >= -500f)
                    return false;
                if ((from.X + 30000f) * (to.X + 30000f) > 0f)
                    return true;
                var share = (-30000f - from.X) / (to.X - from.X);
                return from.Z + (to.Z - from.Z) * share > 20000f;
            };
        }

        [Fact]
        public void SailsRoundLandByTurningPoints_EveryLegClear()
        {
            var ship = Frigate("a", -60000f);
            picture.Attack = Coast;
            Spit();
            var station = Of().Plan(picture).Single();
            var course = station.Course;
            Assert.True(course.Count > 1);
            Assert.True(course.Count < 8);
            Assert.Equal(station.At.X, course[course.Count - 1].X);
            Assert.Equal(station.At.Z, course[course.Count - 1].Z);
            var from = ship.Position;
            foreach (var point in course)
            {
                Assert.True(picture.Route("a", from, point));
                Assert.True(picture.Water("a", point));
                from = point;
            }
        }

        [Fact]
        public void AClearStraightCourseHasNoTurningPoints()
        {
            var ship = Frigate("a", -40000f);
            picture.Attack = Coast;
            var station = Of().Plan(picture).Single();
            Assert.Single(station.Course);
        }

        [Fact]
        public void TurningPointsKeepOutOfAStrongerShipsReach()
        {
            var ship = Frigate("a", -60000f);
            picture.Attack = Coast;
            Spit();
            // On the near way round the end of the spit.
            Enemy(-30000f, 24000f, 1350f, 6000f);
            var station = Of().Plan(picture).Single();
            var from = ship.Position;
            foreach (var point in station.Course)
            {
                for (var i = 0; i <= 100; i++)
                {
                    var on = new MapPoint(
                        from.X + (point.X - from.X) * i / 100f, from.Z + (point.Z - from.Z) * i / 100f);
                    Assert.True(Distance(on, new MapPoint(-30000f, 24000f)) > 7000f);
                }
                from = point;
            }
        }

        [Fact]
        public void APlanIsMadeInStepsThatEachStopWhenBusy()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            Spit();
            var whole = Of().Plan(picture).Single();
            var looks = 0;
            var water = picture.Water;
            var route = picture.Route;
            picture.Water = (id, p) => { looks++; return water(id, p); };
            picture.Route = (id, from, to) => { looks++; return route(id, from, to); };
            var at = 0;
            picture.Busy = () => looks - at >= 50;
            var job = Of().Begin(picture);
            var steps = 0;
            while (!job.Done)
            {
                at = looks;
                job.Step();
                steps++;
                Assert.True(looks - at <= 52, (looks - at) + " looks in one step");
            }
            Assert.True(steps > 3);
            Assert.Equal(whole.At.X, job.Stations.Single().At.X);
            Assert.Equal(whole.At.Z, job.Stations.Single().At.Z);
        }

        /// <summary>Eight ships shut in a bay, five places and an attack outside, sixty enemies.</summary>
        private Func<int> ShutIn()
        {
            var looks = 0;
            picture.Water = (id, p) => { looks++; return p.X < -500f; };
            picture.Route = (id, from, to) =>
            {
                looks++;
                return from.X < -40000f && to.X < -40000f && Math.Abs(to.Z) < 20000f && to.X > -80000f;
            };
            for (var i = 0; i < 8; i++)
                Frigate("s" + i, -60000f, i * 1000f).Class = "frigate";
            for (var i = 0; i < 5; i++)
                picture.Defend.Add(new MapPoint(2000f, i * 8000f));
            picture.Attack = new MapPoint(2000f, -20000f);
            for (var i = 0; i < 60; i++)
                Enemy(3000f + i % 6 * 2000f, i * 1000f - 30000f, 2f, 8000f, false);
            return () => looks;
        }

        [Fact]
        public void ThirtyPlansWithNoWayAnywhere_CostLittleMoreThanOne()
        {
            var looks = ShutIn();
            var fleet = Of();
            Assert.Empty(fleet.Plan(picture));
            var work = fleet.Work;
            var first = looks();
            // Each ship searches the bay once, whatever the number of places it cannot get to.
            Assert.True(work < 2000000, work + " work in the first plan");
            Assert.True(first < 20000, first + " looks in the first plan");
            for (var plan = 1; plan < 30; plan++)
                Assert.Empty(fleet.Plan(picture));
            Assert.True(fleet.Work - work < work * 29 / 4, (fleet.Work - work) + " more work after " + work);
            Assert.True(looks() - first < 100, (looks() - first) + " more looks after " + first);
        }

        [Fact]
        public void NoWayIsForgottenAfterAFewPlans_SoADestroyedBlockerIsNotRemembered()
        {
            Frigate("a", -40000f);
            picture.Attack = Coast;
            // Two of a sort, side by side: the one shuts the ship in, the other is far enough off.
            Enemy(-30000f, 0f, 1350f, 20000f);
            Enemy(-30000f, 500f, 2f, 1000f, false);
            picture.Route = (id, from, to) => to.X < -500f && Math.Abs(to.Z) < 6000f && to.X > -60000f;
            var fleet = Of();
            Assert.Empty(fleet.Plan(picture));
            picture.Threats.RemoveAt(0);
            var plans = 1;
            while (fleet.Plan(picture).Count == 0 && plans < 20)
                plans++;
            Assert.InRange(plans, 1, 6);
        }

        /// <summary>
        /// A wall along x = -30000 from far in the south up to z = end, open sea all round its end.
        /// </summary>
        [Theory]
        [InlineData(20000f, -65000f, 0f)]
        [InlineData(20000f, -80000f, -40000f)]
        [InlineData(30000f, -70000f, -20000f)]
        [InlineData(30000f, -80000f, -40000f)]
        public void AShipFarBehindAWallFindsTheLongWayRound(float end, float x, float z)
        {
            var ship = Frigate("a", x, z);
            ship.Reach = 20000f;
            picture.Attack = Coast;
            picture.Route = (id, from, to) =>
            {
                if (to.X >= -500f)
                    return false;
                if ((from.X + 30000f) * (to.X + 30000f) > 0f)
                    return true;
                var share = (-30000f - from.X) / (to.X - from.X);
                return from.Z + (to.Z - from.Z) * share > end;
            };
            var station = Of().Plan(picture).Single();
            var at = ship.Position;
            foreach (var point in station.Course)
            {
                Assert.True(picture.Route("a", at, point));
                at = point;
            }
        }

        [Fact]
        public void NoWayIsSearchedBeyondTheMap()
        {
            Frigate("a", -40000f);
            picture.Attack = Coast;
            picture.HalfMap = new MapPoint(50000f, 30000f);
            var farthest = 0f;
            var sideways = 0f;
            // Nothing leads anywhere near the coast.
            picture.Route = (id, from, to) =>
            {
                farthest = Math.Max(farthest, Math.Abs(to.X));
                sideways = Math.Max(sideways, Math.Abs(to.Z));
                return to.X < -30000f;
            };
            Assert.Empty(Of().Plan(picture));
            Assert.InRange(farthest, 40000f, 50000f);
            Assert.InRange(sideways, 20000f, 30000f);
        }

        [Fact]
        public void ALongRunIsLookedAtInPieces_EachInAStepOfItsOwn()
        {
            var ship = Frigate("a", -120000f);
            picture.Attack = Coast;
            var longest = 0f;
            var looked = 0;
            var route = picture.Route;
            picture.Route = (id, from, to) =>
            {
                looked++;
                longest = Math.Max(longest, Distance(from, to));
                return route(id, from, to);
            };
            picture.Busy = () => true;
            var job = Of().Begin(picture);
            while (!job.Done)
            {
                var before = looked;
                job.Step();
                Assert.True(looked - before <= 1);
            }
            var course = job.Stations.Single().Course;
            Assert.True(longest <= 30001f, longest.ToString());
            Assert.True(course.Count >= 4);
            var at = ship.Position;
            foreach (var point in course)
            {
                Assert.True(Distance(at, point) <= 30001f);
                at = point;
            }
        }

        [Fact]
        public void GunsThatCannotSeeAPointDoNotBarIt()
        {
            Frigate("a", -60000f);
            picture.Attack = Coast;
            var free = Of().Plan(picture).Single().At;
            Enemy(free.X, free.Z, 2f, 3000f, false);
            picture.Sight = (threat, point) => false;
            var station = Of().Plan(picture).Single().At;
            Assert.Equal(free.X, station.X);
            Assert.Equal(free.Z, station.Z);
        }

        [Fact]
        public void ReachingATurningPointIsProgress_ThoughItLeadsAway()
        {
            var orders = new GroundOrders(Fleet.Orders());
            var state = new UnitState { Position = new MapPoint(-30000f, 0f), Free = true };
            Func<string, UnitState?> read = id => state;
            var to = new MapPoint(-13000f, 0f);
            var turn = new MapPoint(-30000f, 20000f);
            orders.Want(new Dictionary<string, MapPoint> { { "a", to } });
            orders.Next(0f, read);
            orders.Issued("a", 0f, to, turn, state);
            state.Position = new MapPoint(-30000f, 10000f);
            Assert.Empty(orders.Check(200f, read));
            state.Position = turn;
            orders.Leg("a", 300f, to, state);
            Assert.Empty(orders.Check(500f, read));
            Assert.Equal(ReleaseReason.Stuck, orders.Check(600f, read).Single().Reason);
        }

        private readonly CommandClaims claims = new CommandClaims();

        [Fact]
        public void AShipNobodyHasOrderedIsNotClaimed()
        {
            Assert.False(claims.Claimed("a", null, new MapPoint(0f, 0f), null, 600f));
        }

        [Fact]
        public void APlayersOrderClaimsAShipForGood()
        {
            var order = new ShipCommand { Time = 10f, To = new MapPoint(5000f, 0f), Player = true };
            Assert.True(claims.Claimed("a", order, new MapPoint(0f, 0f), null, 600f));
            // There, and later someone else's order.
            Assert.True(claims.Claimed("a", order, order.To, null, 600f));
            var mission = new ShipCommand { Time = 400f, To = order.To };
            Assert.True(claims.Claimed("a", mission, order.To, null, 600f));
            Assert.True(claims.Claimed("a", null, order.To, null, 600f));
        }

        [Fact]
        public void APlayersOrderSeenOnceIsRemembered()
        {
            claims.Ordered("a");
            Assert.True(claims.Claimed("a", null, new MapPoint(0f, 0f), null, 600f));
            Assert.False(claims.Claimed("b", null, new MapPoint(0f, 0f), null, 600f));
        }

        [Fact]
        public void AnothersOrderClaimsAShipUntilItIsThere()
        {
            var order = new ShipCommand { Time = 10f, To = new MapPoint(5000f, 0f) };
            Assert.True(claims.Claimed("a", order, new MapPoint(0f, 0f), null, 600f));
            Assert.False(claims.Claimed("a", order, new MapPoint(4700f, 0f), null, 600f));
            // It has been there; sailing off again does not bring the order back.
            Assert.False(claims.Claimed("a", order, new MapPoint(0f, 0f), null, 600f));
            var next = new ShipCommand { Time = 500f, To = order.To };
            Assert.True(claims.Claimed("a", next, new MapPoint(0f, 0f), null, 600f));
        }

        [Fact]
        public void OurOwnOrderClaimsNothing()
        {
            var ours = new MapPoint(5000f, 0f);
            var order = new ShipCommand { Time = 10f, To = new MapPoint(5010f, 0f) };
            Assert.False(claims.Claimed("a", order, new MapPoint(0f, 0f), ours, 600f));
        }
    }
}
