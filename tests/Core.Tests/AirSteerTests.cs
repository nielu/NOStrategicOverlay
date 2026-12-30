using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirSteerTests
    {
        private static AirPick Pick(
            float distance, bool air = false, bool ofMission = false, float fromPoint = 100000f)
        {
            return new AirPick
            {
                Any = true, Air = air, OfMission = ofMission, Distance = distance, FromPoint = fromPoint
            };
        }

        [Theory]
        [InlineData(AirMissionKind.Cap)]
        [InlineData(AirMissionKind.Strike)]
        [InlineData(AirMissionKind.Dead)]
        [InlineData(AirMissionKind.Sead)]
        [InlineData(AirMissionKind.Recon)]
        public void A_near_enemy_aircraft_or_missile_is_always_fought(AirMissionKind kind)
        {
            Assert.Equal(AirSteering.Game, AirSteer.Choose(kind, Pick(14000f, air: true), true));
        }

        [Theory]
        [InlineData(AirMissionKind.Strike)]
        [InlineData(AirMissionKind.Dead)]
        [InlineData(AirMissionKind.Sead)]
        public void The_mission_target_comes_before_anything_else(AirMissionKind kind)
        {
            Assert.Equal(AirSteering.Mission, AirSteer.Choose(kind, Pick(5000f), true));
            Assert.Equal(AirSteering.Mission, AirSteer.Choose(kind, Pick(40000f, air: true), true));
            Assert.Equal(AirSteering.Mission, AirSteer.Choose(kind, new AirPick(), true));
        }

        [Fact]
        public void The_games_own_weapon_choice_stands_for_a_mission_target_except_when_jamming()
        {
            Assert.Equal(AirSteering.Game, AirSteer.Choose(AirMissionKind.Dead, Pick(30000f, ofMission: true), true));
            Assert.Equal(AirSteering.Mission, AirSteer.Choose(AirMissionKind.Sead, Pick(30000f, ofMission: true), true));
        }

        [Fact]
        public void Without_a_mission_target_what_is_near_is_fought_and_what_is_far_is_left()
        {
            Assert.Equal(AirSteering.Game, AirSteer.Choose(AirMissionKind.Recon, Pick(9000f), false));
            Assert.Equal(AirSteering.Clear, AirSteer.Choose(AirMissionKind.Recon, Pick(11000f), false));
            Assert.Equal(AirSteering.Game, AirSteer.Choose(AirMissionKind.Recon, new AirPick(), false));
        }

        [Fact]
        public void What_is_at_the_objective_is_attacked_from_any_distance()
        {
            Assert.Equal(AirSteering.Game, AirSteer.Choose(AirMissionKind.Strike, Pick(30000f, fromPoint: 3000f), false));
            Assert.Equal(AirSteering.Clear, AirSteer.Choose(AirMissionKind.Recon, Pick(30000f, fromPoint: 3000f), false));
        }

        [Fact]
        public void Air_cover_goes_after_aircraft_around_what_it_covers()
        {
            Assert.Equal(AirSteering.Game,
                AirSteer.Choose(AirMissionKind.Cap, Pick(45000f, air: true, fromPoint: 25000f), false));
            Assert.Equal(AirSteering.Clear,
                AirSteer.Choose(AirMissionKind.Cap, Pick(45000f, air: true, fromPoint: 35000f), false));
        }

        [Fact]
        public void A_transport_keeps_the_games_targets()
        {
            Assert.Equal(AirSteering.Game, AirSteer.Choose(AirMissionKind.Transport, Pick(40000f), false));
        }
    }
}
