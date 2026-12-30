using System;
using System.Collections.Generic;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirChooserTests
    {
        private static AircraftType Type(string id, float range, params AirCapability[] loadouts)
        {
            var type = new AircraftType { Id = id, Range = range, Speed = 200f };
            for (var i = 0; i < loadouts.Length; i++)
                type.Loadouts.Add(new AirLoadout { Id = id + "-" + i, Can = loadouts[i] });
            return type;
        }

        private static AircraftChoice Choose(AirMissionKind kind, float distance, params AircraftType[] types)
        {
            return AirChooser.Choose(types, kind, distance, new Random(1));
        }

        [Fact]
        public void A_loadout_with_a_nuclear_weapon_is_never_chosen()
        {
            var bomber = Type("bomber", 0f, AirCapability.AntiSurface | AirCapability.Nuclear);

            Assert.Null(Choose(AirMissionKind.Strike, 0f, bomber));
            Assert.Null(Choose(AirMissionKind.Recon, 0f, bomber));
        }

        [Fact]
        public void A_jammer_with_anti_radar_missiles_is_preferred_for_sead()
        {
            var jammer = Type("jammer", 0f, AirCapability.Jam, AirCapability.Jam | AirCapability.AntiRadar);
            var fighter = Type("fighter", 0f, AirCapability.AntiAir);

            Assert.Equal("jammer-1", Choose(AirMissionKind.Sead, 0f, fighter, jammer).Loadout);
            Assert.Null(Choose(AirMissionKind.Sead, 0f, fighter));
        }

        [Fact]
        public void A_type_that_cannot_reach_is_left_out()
        {
            var near = Type("near", 20000f, AirCapability.AntiAir);
            var far = Type("far", 90000f, AirCapability.AntiAir);

            Assert.Equal("far", Choose(AirMissionKind.Cap, 50000f, near, far).Type);
        }

        [Fact]
        public void A_type_out_of_stock_is_left_out()
        {
            var gone = Type("gone", 0f, AirCapability.AntiAir);
            gone.Available = 0;

            Assert.Null(Choose(AirMissionKind.Cap, 0f, gone));
        }

        [Fact]
        public void Dead_takes_anti_radar_missiles_before_bombs()
        {
            var bombs = Type("bombs", 0f, AirCapability.AntiSurface);
            var arms = Type("arms", 0f, AirCapability.AntiRadar);

            Assert.Equal("arms", Choose(AirMissionKind.Dead, 0f, bombs, arms).Type);
            Assert.Equal("bombs", Choose(AirMissionKind.Dead, 0f, bombs).Type);
        }

        [Fact]
        public void A_transport_is_chosen_for_transport_only()
        {
            var helo = Type("helo", 0f, AirCapability.Troops);

            Assert.Equal("helo", Choose(AirMissionKind.Transport, 0f, helo).Type);
            Assert.Null(Choose(AirMissionKind.Strike, 0f, helo));
        }
    }
}
