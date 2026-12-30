using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class TagContentTests
    {
        private static SiteLabel Friendly()
        {
            return new SiteLabel
            {
                Kind = SiteKind.Airbase, Side = Side.Friendly, Name = "Karst", Detailed = true,
                Health = new SiteHealth { Total = 10, Standing = 10 }, HangarsTotal = 4, HangarsUsable = 4
            };
        }

        private static SiteLabel IdleEnemy()
        {
            return new SiteLabel { Kind = SiteKind.Airbase, Side = Side.Enemy, Name = "Olis" };
        }

        private static SiteRequest Request(RequestKind kind, int count = 1, int served = 0)
        {
            return new SiteRequest { Kind = kind, Count = count, Served = served };
        }

        private static string Show(IEnumerable<Token> tokens)
        {
            return string.Join("|", tokens.Select(t =>
                t.Kind == TokenKind.Chip ? "[" + t.Chip.Style + " " + t.Chip.Word + " " + t.Chip.Value + "]"
                : t.Kind == TokenKind.Stat ? t.Icon + "=" + t.Text + (t.Warn ? "!" : "")
                : t.Kind == TokenKind.Next ? t.Text + "@" + t.Value
                : t.Text));
        }

        private static string Tag(SiteLabel label, DetailLevel level)
        {
            var tag = TagContent.Full(label, level, label.Name);
            return Show(tag.Head) + " // " + Show(tag.Tail);
        }

        private static string Folded(SiteLabel label, DetailLevel level)
        {
            var tag = TagContent.Folded(label, level, label.Name);
            return Show(tag.Head.Concat(tag.Tail));
        }

        [Fact]
        public void Idle_enemy_base_is_its_name_only_even_when_capturable_or_an_objective()
        {
            var label = IdleEnemy();
            label.Requests.Add(Request(RequestKind.Capture));
            label.Objectives.Add(new SiteObjective { Name = "Capture airbase" });
            label.FactoryCount = 3;

            Assert.Equal("Olis // ", Tag(label, DetailLevel.Regional));
            Assert.Equal("Olis", Folded(label, DetailLevel.Regional));
            Assert.Equal("Olis", Folded(label, DetailLevel.Near));
            Assert.Equal("", Folded(label, DetailLevel.Far));
        }

        [Fact]
        public void Capture_in_progress_shows_a_chip_unless_a_capture_objective_says_the_same()
        {
            var label = IdleEnemy();
            label.Contest = new SiteContest { CapturePercent = 59, CaptureProgress = .59f };
            label.Requests.Add(Request(RequestKind.Capture));
            Assert.Equal("Olis|[Capture CAPTURE 59%] // ", Tag(label, DetailLevel.Regional));

            label.Objectives.Add(new SiteObjective { Name = "Capture airbase", Percent = 55 });
            Assert.Equal("Olis|[Objective Capture airbase 55%] // ", Tag(label, DetailLevel.Regional));

            label.Objectives[0].Name = "Hold the line";
            label.Objectives[0].Percent = null;
            Assert.Equal("Olis|[Objective Hold the line ]|[Capture CAPTURE 59%] // ", Tag(label, DetailLevel.Regional));
        }

        [Fact]
        public void Chips_go_defend_objective_rearm_repair()
        {
            var label = Friendly();
            label.Contest = new SiteContest { OwnerPercent = 64 };
            label.Requests.Add(Request(RequestKind.Repair));
            label.Requests.Add(Request(RequestKind.Rearm, 3, 1));
            label.Requests.Add(Request(RequestKind.Defend));
            label.Objectives.Add(new SiteObjective { Name = "Hold" });

            Assert.Equal(
                "Karst|[Defend DEFEND 64%]|[Objective Hold ]|[Request REARM 3]|1 on the way|[Request REPAIR ] // ",
                Tag(label, DetailLevel.Regional));
            // Zoomed out: no "on the way".
            Assert.Equal("Karst|[Defend DEFEND 64%]|[Objective Hold ]|[Request REARM 3]|[Request REPAIR ] // ",
                Tag(label, DetailLevel.Far));
        }

        [Fact]
        public void Healthy_numbers_are_left_out()
        {
            Assert.Equal("Karst // ", Tag(Friendly(), DetailLevel.Regional));
        }

        [Fact]
        public void Damage_warheads_and_factories_are_listed()
        {
            var label = Friendly();
            label.Health.Standing = 8;
            label.HangarsUsable = 3;
            label.Warheads = 6;
            label.FactoryCount = 4;
            label.Deliveries.Add(new Delivery
            {
                Seconds = 94, Products = new List<ProductCount> { new ProductCount { Product = "CI-22", Count = 1 } }
            });
            label.Destroyed.Add(new DestroyedFactory { Product = "APC", Count = 2 });

            Assert.Equal("Karst // Buildings=80%!|Hangar=3/4!|Warhead=6|Factory=4|CI-22@1:34|2 destroyed",
                Tag(label, DetailLevel.Regional));
            Assert.Equal("Karst // Warhead=6|Factory=4", Tag(label, DetailLevel.Far));
        }

        [Fact]
        public void Slight_damage_is_quiet()
        {
            var label = Friendly();
            label.Health = new SiteHealth { Total = 100, Standing = 95 };
            Assert.Equal("Karst // ", Tag(label, DetailLevel.Regional));
        }

        [Fact]
        public void Folded_keeps_the_airbase_name_and_the_chips()
        {
            var label = Friendly();
            label.Warheads = 6;
            label.Requests.Add(Request(RequestKind.Repair));

            Assert.Equal("Karst|[Request REPAIR ]", Folded(label, DetailLevel.Regional));
            Assert.Equal("[Request REPAIR ]", Folded(label, DetailLevel.Far));
            // At Near the card is the full form, so the whole tag is what it folds to.
            Assert.Equal("Karst|[Request REPAIR ]|Warhead=6", Folded(label, DetailLevel.Near));
        }

        [Fact]
        public void Factory_site_is_named_when_zoomed_in_and_folds_to_chips()
        {
            var label = new SiteLabel
            {
                Kind = SiteKind.FactorySite, Side = Side.Friendly, Name = "Factory site", Detailed = true,
                FactoryCount = 4
            };
            Assert.Equal("Factory site // Factory=4", Tag(label, DetailLevel.Regional));
            Assert.Equal("", Folded(label, DetailLevel.Regional));
            // The marker carries the count.
            Assert.Equal(" // ", Tag(label, DetailLevel.Far));
        }

        [Fact]
        public void Enemy_factory_site_says_what_is_known_and_a_last_known_carrier_only_its_name()
        {
            var site = new SiteLabel { Kind = SiteKind.FactorySite, Side = Side.Enemy, Name = "Factory site", FactoryCount = 3 };
            Assert.Equal("Factory site // Factory=3", Tag(site, DetailLevel.Regional));

            var carrier = IdleEnemy();
            carrier.LastKnown = true;
            // The faded icon says it.
            Assert.Equal("Olis // ", Tag(carrier, DetailLevel.Regional));
            Assert.Equal("Olis // ", Tag(carrier, DetailLevel.Far));
        }

        [Theory]
        [InlineData("Factory site", "Factory site Ic75", "FACTORY SITE Ic75")]
        [InlineData("Field", "Field", "FIELD")]
        [InlineData("Karst Airbase", "Karst Airbase", "KARST AIRBASE")]
        public void Headings_are_upper_case_but_keep_the_grid_reference(string name, string shown, string expected)
        {
            Assert.Equal(expected, TagContent.Heading(name, shown));
        }

        [Fact]
        public void Grid_reference_is_added_to_sites_the_game_does_not_name()
        {
            Assert.Equal("Field Gc12", TagContent.DisplayName(SiteKind.Field, "Field", "Gc12"));
            Assert.Equal("Factory site Gc12", TagContent.DisplayName(SiteKind.FactorySite, "Factory site", "Gc12"));
            Assert.Equal("Field", TagContent.DisplayName(SiteKind.Field, "Field", ""));
            Assert.Equal("Karst", TagContent.DisplayName(SiteKind.Airbase, "Karst", "Gc12"));
        }
    }
}
