using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirRulesTests
    {
        private static MountFacts Aam(string id = "aam", int rounds = 2)
        {
            return new MountFacts { Id = id, AntiAir = 0.93f, AntiRadar = 0.1f, Armour = 3f, Rounds = rounds };
        }

        private static MountFacts Agm(string id = "agm", float surface = 0.64f, int rounds = 3)
        {
            return new MountFacts { Id = id, AntiSurface = surface, AntiAir = 0.5f, Armour = 7f, Rounds = rounds };
        }

        private static MountFacts Rocket()
        {
            return new MountFacts { Id = "rocket", AntiSurface = 0.55f, AntiAir = 0.5f, Armour = 5.1f, Rounds = 14 };
        }

        private static MountFacts Arm(string id = "arm")
        {
            return new MountFacts { Id = id, AntiRadar = 1f, Armour = 4f, Rounds = 2 };
        }

        private static MountFacts Jammer()
        {
            return new MountFacts { Id = "jammer", AntiRadar = 0.1f, Armour = 10f, Jammer = true, Rounds = 1 };
        }

        private static MountFacts Gun()
        {
            return new MountFacts { Id = "gun", AntiSurface = 0.75f, AntiAir = 0.76f, Armour = 6f, Gun = true };
        }

        private static AirCapability Can(params MountFacts[] mounts)
        {
            return AirRules.Capability(mounts);
        }

        [Theory]
        // Landing or parked, whatever else.
        [InlineData(true, false, false, false, false, true)]
        // Taxiing: in after a flight, not out to its first.
        [InlineData(false, true, true, false, false, true)]
        [InlineData(false, true, false, false, false, false)]
        // Its cargo delivered, unless it is still on the delivery run with more.
        [InlineData(false, false, true, true, false, true)]
        [InlineData(false, false, true, true, true, false)]
        // Fighting or on its way.
        [InlineData(false, false, true, false, false, false)]
        public void An_aircraft_on_its_way_home_is_done(
            bool landing, bool taxiing, bool takenOff, bool delivered, bool delivering, bool done)
        {
            Assert.Equal(done, AirRules.GoingHome(landing, taxiing, takenOff, delivered, delivering));
        }

        [Fact]
        public void A_loadout_can_do_what_its_weapons_can()
        {
            Assert.Equal(AirCapability.AntiSurface | AirCapability.AntiArmour, Can(Agm(), null));
            Assert.Equal(AirCapability.AntiSurface, Can(Rocket()));
            Assert.Equal(AirCapability.AntiRadar | AirCapability.Jam, Can(Arm(), Jammer()));
            Assert.Equal(AirCapability.AntiAir, Can(Aam()));
            Assert.Equal(AirCapability.None, Can(Gun()));
            Assert.Equal(AirCapability.Troops, Can(new MountFacts { Troops = true }));
            Assert.Equal(AirCapability.Vehicles, Can(new MountFacts { Cargo = true, Vehicles = true }));
            Assert.True((Can(Aam(), new MountFacts { Nuclear = true }) & AirCapability.Nuclear) != 0);
        }

        [Fact]
        public void Self_defence_missiles_do_not_make_a_strike_loadout_an_air_cover_one()
        {
            Assert.True((Can(Agm(), Agm(), Aam()) & AirCapability.AntiAir) == 0);
            Assert.True((Can(Agm(), Aam(), Aam()) & AirCapability.AntiAir) != 0);
        }

        [Fact]
        public void Unknown_cargo_and_drones_are_not_for_the_commander()
        {
            Assert.False(AirRules.Usable(new[] { new MountFacts { Cargo = true } }));
            Assert.False(AirRules.Usable(new[] { new MountFacts { MountedUnit = true } }));
            Assert.True(AirRules.Usable(new[] { new MountFacts { Cargo = true, Vehicles = true }, null }));
            Assert.True(AirRules.Usable(new[] { Agm() }));
        }

        [Theory]
        [InlineData(6, 0, 1f, 0, 1f, 6)]
        [InlineData(6, 2, 1f, 3, 1f, 5)]
        [InlineData(6, 0, 1f, 1, 0.5f, 6)]
        [InlineData(2, 0, 1f, 5, 1f, 0)]
        public void The_limit_is_the_games(int limit, int enemies, float add, int friends, float reduce, int most)
        {
            Assert.Equal(most, AirRules.Limit(limit, enemies, add, friends, reduce));
        }

        [Fact]
        public void The_reserve_of_each_type_grows_with_the_players()
        {
            Assert.Equal(3, AirRules.Available(6, 1, 2, 1));
            Assert.Equal(0, AirRules.Available(2, 1, 2, 1));
        }

        private static HardpointFacts Point(params MountFacts[] options)
        {
            return new HardpointFacts { Options = options.ToList() };
        }

        private static string Mounts(List<BuiltLoadout> built, string id)
        {
            var loadout = built.FirstOrDefault(l => l.Id == id);
            return loadout == null ? null : string.Join(",", loadout.Mounts.Select(m => m ?? "-").ToArray());
        }

        [Fact]
        public void A_type_without_standard_loadouts_gets_one_mount_a_hardpoint_set()
        {
            var built = AirRules.Build(new[]
            {
                Point(Gun()),
                Point(Aam("aam1"), Agm("agm1"), Arm()),
                Point(Aam("aam2"), Agm("agm2"), Jammer())
            });

            Assert.Equal("gun,aam1,aam2", Mounts(built, "AntiAir"));
            Assert.Equal("gun,agm1,agm2", Mounts(built, "Strike"));
            Assert.Equal("gun,arm,agm2", Mounts(built, "Dead"));
            Assert.Equal("gun,arm,jammer", Mounts(built, "Sead"));
        }

        [Fact]
        public void No_loadout_is_built_for_what_the_type_cannot_do()
        {
            var built = AirRules.Build(new[] { Point(Aam()) });

            Assert.Equal(new[] { "AntiAir" }, built.Select(l => l.Id).ToArray());
        }

        [Fact]
        public void Nuclear_and_cargo_mounts_are_never_built_in()
        {
            var nuke = Agm("nuke", 1f);
            nuke.Nuclear = true;
            var cargo = new MountFacts { Id = "cargo", Cargo = true, Vehicles = true };

            var built = AirRules.Build(new[] { Point(nuke, cargo, Agm()) });

            Assert.Equal("agm", Mounts(built, "Strike"));
        }

        [Fact]
        public void A_hardpoint_set_that_another_rules_out_stays_empty()
        {
            var second = Point(Agm("big"));
            second.Precludes.Add(0);

            var built = AirRules.Build(new[] { Point(Agm()), second });

            Assert.Equal("agm,-", Mounts(built, "Strike"));
        }
    }

    public class SpawnBookTests
    {
        private static AirSpawn Spawn(string mission)
        {
            return new AirSpawn { MissionKey = mission, Type = "t", Loadout = "l" };
        }

        private static SeenAircraft Seen(string id, string hangar)
        {
            return new SeenAircraft { Id = id, Hangar = hangar, Can = AirCapability.AntiAir };
        }

        private static List<AirUnit> Observe(SpawnBook book, float now, params SeenAircraft[] seen)
        {
            return book.Observe(seen, now);
        }

        private static SpawnBook Ordered(params AirSpawn[] spawns)
        {
            var book = new SpawnBook();
            Order(book, spawns);
            return book;
        }

        private const float Life = 90f;

        private static void Order(SpawnBook book, params AirSpawn[] spawns)
        {
            book.Order(new AirPlan { Spawns = spawns.ToList() }, new AircraftType[0], 0f, Life);
        }

        private static AirMission Cover(int wanted, params string[] aircraft)
        {
            return new AirMission
            {
                Kind = AirMissionKind.Cap, TargetId = "a", Wanted = wanted, Aircraft = aircraft.ToList()
            };
        }

        private static AircraftType Fighter(int available)
        {
            var type = new AircraftType { Id = "f", Available = available };
            type.Loadouts.Add(new AirLoadout { Id = "l", Can = AirCapability.AntiAir });
            return type;
        }

        private static SpawnBook Planned(AirMission mission, int stock, params AirSpawn[] spawns)
        {
            var book = new SpawnBook();
            var plan = new AirPlan { Missions = new List<AirMission> { mission }, Spawns = spawns.ToList() };
            book.Order(plan, new[] { Fighter(stock) }, 0f, Life);
            return book;
        }

        [Fact]
        public void Room_is_held_for_what_the_missions_still_need()
        {
            var book = Planned(Cover(2, "x"), 5, Spawn("Cap:a"));
            Observe(book, 1f, Seen("x", "h1"), Seen("game", "h2"));
            Assert.Equal(1, book.Held(1f));

            // Its aircraft is lost before the next plan.
            Observe(book, 2f, Seen("game", "h2"));
            Assert.Equal(2, book.Held(2f));

            // One on the way is no longer only held for: it is counted as pending.
            book.Started(book.Wanted(2f)[0], "h1", AirCapability.AntiAir, new MapPoint(), 2f);
            Observe(book, 3f, Seen("game", "h2"));
            Assert.Equal(1, book.Held(3f));
            Observe(book, 4f, Seen("game", "h2"), Seen("new", "h1"));
            Assert.Equal(1, book.Held(4f));
        }

        [Fact]
        public void A_spent_aircraft_no_longer_fills_its_place()
        {
            var book = Planned(Cover(1, "x"), 5);
            var spent = Seen("x", "h1");
            spent.Spent = true;
            Observe(book, 1f, spent);

            Assert.Equal(1, book.Held(1f));
        }

        [Fact]
        public void Nothing_is_held_for_what_cannot_be_had()
        {
            var none = Planned(Cover(2), 0);
            Assert.Equal(0, none.Held(1f));

            // One airframe, and it is the one ordered.
            var one = Planned(Cover(2), 1, new AirSpawn { MissionKey = "Cap:a", Type = "f", Loadout = "l" });
            Assert.Equal(1, one.Held(1f));
        }

        [Fact]
        public void A_spawn_that_keeps_failing_is_let_go()
        {
            var book = Planned(Cover(2), 5, Spawn("Cap:a"));

            for (var i = 0; i < SpawnBook.Attempts - 1; i++)
                book.Failed(book.Wanted(1f)[0]);
            Assert.Equal(2, book.Held(1f));
            book.Failed(book.Wanted(1f)[0]);

            Assert.Empty(book.Wanted(1f));
            Assert.Equal(0, book.Held(1f));
        }

        [Fact]
        public void Nothing_is_held_on_an_old_or_cancelled_plan()
        {
            Assert.Equal(0, Planned(Cover(2), 5).Held(Life + 1f));
            var book = Planned(Cover(2), 5);
            book.Cancel();
            Assert.Equal(0, book.Held(1f));
        }

        [Fact]
        public void A_spawn_is_used_once_and_flies_for_its_mission_while_it_is_still_to_appear()
        {
            var book = Ordered(Spawn("Cap:a"), Spawn("Strike:b"));
            var first = book.Wanted(1f)[0];

            book.Started(first, "h1", AirCapability.AntiAir, new MapPoint(1f, 2f), 1f);

            Assert.Equal("Strike:b", Assert.Single(book.Wanted(2f)).MissionKey);
            var coming = Assert.Single(Observe(book, 2f));
            Assert.Equal("Cap:a", coming.SpawnedFor);
            Assert.Equal(AirCapability.AntiAir, coming.Can);
            Assert.Equal(1, book.Pending);
        }

        [Fact]
        public void The_new_aircraft_from_its_hangar_takes_its_place()
        {
            var book = Ordered(Spawn("Cap:a"));
            Observe(book, 0f, Seen("old", "h1"));
            book.Started(book.Wanted(0f)[0], "h1", AirCapability.AntiAir, new MapPoint(), 0f);

            var flying = Observe(book, 5f, Seen("old", "h1"), Seen("other", "h2"), Seen("new", "h1"));

            Assert.Equal(0, book.Pending);
            Assert.Equal(3, flying.Count);
            Assert.Equal("Cap:a", flying.Single(u => u.Id == "new").SpawnedFor);
            Assert.Null(flying.Single(u => u.Id == "old").SpawnedFor);
            Assert.Null(flying.Single(u => u.Id == "other").SpawnedFor);
            // And it stays its mission's.
            Assert.Equal("Cap:a", Observe(book, 10f, Seen("new", "h1")).Single().SpawnedFor);
        }

        [Fact]
        public void An_aircraft_that_never_appears_is_given_up()
        {
            var book = Ordered(Spawn("Cap:a"));
            book.Started(book.Wanted(0f)[0], "h1", AirCapability.AntiAir, new MapPoint(), 0f);

            Assert.Empty(Observe(book, SpawnBook.GiveUpAfter + 1f));
            Assert.Equal(0, book.Pending);
        }

        [Fact]
        public void Old_orders_and_cancelled_ones_are_not_carried_out()
        {
            var book = Ordered(Spawn("Cap:a"));
            Assert.Empty(book.Wanted(Life + 1f));

            Order(book, Spawn("Cap:a"));
            book.Cancel();
            Assert.Empty(book.Wanted(1f));
        }

        [Theory]
        [InlineData(6, 0, 6, true, 0, SpawnAction.Hold)]
        [InlineData(5, 1, 6, false, 0, SpawnAction.Hold)]
        [InlineData(5, 0, 6, true, 1, SpawnAction.Spawn)]
        [InlineData(5, 0, 6, false, 0, SpawnAction.Game)]
        [InlineData(3, 1, 6, false, 2, SpawnAction.Hold)]
        [InlineData(3, 1, 6, false, 1, SpawnAction.Game)]
        public void The_game_only_spawns_into_room_the_commander_has_no_use_for(
            int flying, int pending, int limit, bool wanted, int held, SpawnAction action)
        {
            Assert.Equal(action, AirRules.Next(flying, pending, limit, wanted, held));
        }
    }
}
