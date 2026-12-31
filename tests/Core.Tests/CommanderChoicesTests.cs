using System;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class CommanderChoicesTests
    {
        [Fact]
        public void Every_choice_is_offered_with_Random_first_and_in_the_settings_order()
        {
            Assert.Equal(
                (PersonalityChoice[])Enum.GetValues(typeof(PersonalityChoice)), CommanderChoices.All);
            Assert.Equal(PersonalityChoice.Random, CommanderChoices.All[0]);
        }

        [Theory]
        [InlineData(PersonalityChoice.Random, "Commander: Random")]
        [InlineData(PersonalityChoice.AirFocused, "Commander: Air Focused")]
        [InlineData(PersonalityChoice.Quartermaster, "Commander: Quartermaster")]
        public void A_choice_is_named_for_the_mission_setup(PersonalityChoice choice, string label)
        {
            Assert.Equal(label, CommanderChoices.Label(choice));
        }

        [Theory]
        [InlineData("Boscali", PersonalityChoice.Fortress)]
        [InlineData("Primeva", PersonalityChoice.Gambler)]
        [InlineData("Somebody", PersonalityChoice.Random)]
        public void Each_side_has_its_own(string faction, PersonalityChoice expected)
        {
            Assert.Equal(
                expected, CommanderChoices.For(faction, PersonalityChoice.Fortress, PersonalityChoice.Gambler));
        }

        [Fact]
        public void Every_personality_can_be_chosen()
        {
            var names = CommanderChoices.All.Select(c => c.ToString()).ToList();
            Assert.All((PersonalityKind[])Enum.GetValues(typeof(PersonalityKind)),
                k => Assert.Contains(k.ToString(), names));
        }
    }
}
