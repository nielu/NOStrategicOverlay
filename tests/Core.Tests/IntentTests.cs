using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class IntentTests
    {
        private static string Name(string id)
        {
            return id == "kuria" ? "Kuria" : id;
        }

        private static Operation Attack(Phase phase = Phase.Gather, bool assembly = true)
        {
            return new Operation
            {
                Kind = OperationKind.Capture, TargetId = "kuria", Position = new MapPoint(1000f, 2000f),
                Phase = phase, Assembly = assembly ? new MapPoint(500f, 600f) : (MapPoint?)null,
                Units = new List<string> { "1", "2", "3", "4", "5" }, UnitsNeeded = 8
            };
        }

        private static Plan Plan(params Operation[] operations)
        {
            return new Plan
            {
                Operations = operations.ToList(),
                MainAttack = operations.FirstOrDefault(o => o.Kind == OperationKind.Capture)
            };
        }

        private static List<IntentMarker> Markers(params Operation[] operations)
        {
            return Intent.Markers("Boscali", Plan(operations), Name);
        }

        private static Dictionary<string, string> NoUnits()
        {
            return new Dictionary<string, string>();
        }

        [Fact]
        public void A_gathering_attack_has_a_target_and_an_assembly_marker_with_a_line()
        {
            var markers = Markers(Attack());
            Assert.Equal(2, markers.Count);
            var target = markers[0];
            var assembly = markers[1];
            Assert.Equal("ATTACK Kuria GATHER 5/8", target.Label);
            Assert.False(target.Assembly);
            Assert.Null(target.LineTo);
            Assert.Equal(1000f, target.Position.X);
            Assert.Equal("ASSEMBLY ATTACK Kuria", assembly.Label);
            Assert.True(assembly.Assembly);
            Assert.Equal(target.Key, assembly.LineTo);
            Assert.Equal(500f, assembly.Position.X);
            Assert.All(markers, m => Assert.Equal("Boscali", m.Side));
        }

        [Fact]
        public void The_assembly_marker_goes_once_the_group_has_set_off()
        {
            Assert.Single(Markers(Attack(Phase.Take)));
            Assert.Single(Markers(Attack(assembly: false)));
        }

        [Fact]
        public void The_two_sides_markers_on_one_target_are_different()
        {
            var ours = Markers(Attack());
            var theirs = Intent.Markers("Primeva", Plan(Attack()), Name);
            Assert.Empty(ours.Select(m => m.Key).Intersect(theirs.Select(m => m.Key)));
        }

        [Fact]
        public void A_vehicle_is_labelled_with_its_operation_garrison_or_parking()
        {
            var plan = Plan(Attack());
            plan.Garrisons["kuria"] = new List<string> { "9" };
            Assert.Equal("ATTACK Kuria", Intent.VehicleLabel(plan, "1", Name));
            Assert.Equal("GARRISON Kuria", Intent.VehicleLabel(plan, "9", Name));
            Assert.Equal("PARK", Intent.VehicleLabel(plan, "77", Name));
        }

        [Fact]
        public void Aircraft_and_artillery_are_labelled_with_what_they_are_for()
        {
            Assert.Equal("DEAD Kuria", Intent.AircraftLabel(AirMissionKind.Dead, "kuria", Name));
            Assert.Equal("CAP Kuria", Intent.AircraftLabel(AirMissionKind.Cap, "kuria", Name));
            Assert.Equal("ARTILLERY Kuria", Intent.ArtilleryLabel(Plan(Attack()), Name));
            Assert.Equal("ARTILLERY", Intent.ArtilleryLabel(Plan(), Name));
        }

        [Fact]
        public void New_markers_are_created_and_lines_come_after_them()
        {
            var board = new IntentBoard();
            var actions = board.Update("a", Markers(Attack()), NoUnits());
            Assert.Equal(
                new[] { IntentAct.Create, IntentAct.Create, IntentAct.Line }, actions.Select(a => a.Act));
            Assert.Equal(actions[1].Key, actions[2].Key);
            Assert.Equal(actions[0].Key, actions[2].Text);
        }

        [Fact]
        public void Nothing_is_written_twice()
        {
            var board = new IntentBoard();
            var units = new Dictionary<string, string> { { "7", "ATTACK Kuria" } };
            board.Update("a", Markers(Attack()), units);
            Assert.Empty(board.Update("a", Markers(Attack()), units));
        }

        [Fact]
        public void A_new_label_or_place_is_written_again()
        {
            var board = new IntentBoard();
            board.Update("a", Markers(Attack(assembly: false)), NoUnits());

            var stronger = Attack(assembly: false);
            stronger.Units.Add("6");
            var relabel = Assert.Single(board.Update("a", Markers(stronger), NoUnits()));
            Assert.Equal(IntentAct.Label, relabel.Act);
            Assert.Equal("ATTACK Kuria GATHER 6/8", relabel.Text);

            stronger.Position = new MapPoint(1100f, 2000f);
            var move = Assert.Single(board.Update("a", Markers(stronger), NoUnits()));
            Assert.Equal(IntentAct.Move, move.Act);
            Assert.Equal(1100f, move.Marker.Position.X);
        }

        [Fact]
        public void An_ended_operation_has_its_markers_removed()
        {
            var board = new IntentBoard();
            board.Update("a", Markers(Attack()), NoUnits());
            var actions = board.Update("a", Markers(), NoUnits());
            Assert.Equal(new[] { IntentAct.Remove, IntentAct.Remove }, actions.Select(a => a.Act));
        }

        [Fact]
        public void A_released_unit_has_its_label_cleared()
        {
            var board = new IntentBoard();
            var set = Assert.Single(board.Update(
                "a", Markers(), new Dictionary<string, string> { { "7", "PARK" } }));
            Assert.Equal(IntentAct.UnitLabel, set.Act);
            Assert.Equal("7", set.Key);
            Assert.Equal("PARK", set.Text);

            var clear = Assert.Single(board.Update("a", Markers(), NoUnits()));
            Assert.Equal(IntentAct.UnitLabel, clear.Act);
            Assert.Null(clear.Text);
        }

        [Fact]
        public void Another_recording_gets_everything_again_and_none_gets_nothing()
        {
            var board = new IntentBoard();
            var units = new Dictionary<string, string> { { "7", "PARK" } };
            var first = board.Update("a", Markers(Attack()), units).Count;
            Assert.Equal(first, board.Update("b", Markers(Attack()), units).Count);
            Assert.Empty(board.Update(null, Markers(Attack()), units));
            Assert.Equal(first, board.Update("b", Markers(Attack()), units).Count);
        }

        [Fact]
        public void Bookmarks_mark_a_change_of_stance_and_of_main_attack()
        {
            var book = new IntentBookmarks();
            var plan = Plan(Attack());
            plan.Stance = Stance.Attack;
            Assert.Equal(
                new[] { "Boscali stance ATTACK", "Boscali ATTACK Kuria" }, book.Changes("Boscali", plan, Name));
            Assert.Empty(book.Changes("Boscali", plan, Name));

        }

        private static Plan Without(bool givenUp = false, bool standing = false)
        {
            var plan = Plan();
            plan.Stance = Stance.Hold;
            if (givenUp)
            {
                plan.Decisions.Add(new Decision
                {
                    Kind = OperationKind.Capture, TargetId = "kuria", Verdict = Verdict.Blocked, GivenUp = true
                });
            }
            if (standing)
                plan.Paused.Add(new Operation { Kind = OperationKind.Capture, TargetId = "kuria" });
            return plan;
        }

        private static IntentBookmarks Attacking()
        {
            var book = new IntentBookmarks();
            var plan = Plan(Attack());
            plan.Stance = Stance.Hold;
            book.Changes("Boscali", plan, Name);
            return book;
        }

        [Fact]
        public void A_given_up_attack_is_called_off_once()
        {
            var book = Attacking();
            Assert.Equal(
                new[] { "Boscali attack called off" }, book.Changes("Boscali", Without(givenUp: true), Name));
            Assert.Empty(book.Changes("Boscali", Without(), Name));
        }

        [Fact]
        public void A_suspended_attack_is_silent_and_so_is_its_resumption()
        {
            var book = Attacking();
            Assert.Empty(book.Changes("Boscali", Without(standing: true), Name));
            var resumed = Plan(Attack());
            resumed.Stance = Stance.Hold;
            Assert.Empty(book.Changes("Boscali", resumed, Name));
        }

        [Fact]
        public void A_suspended_attack_that_is_then_given_up_is_called_off()
        {
            var book = Attacking();
            book.Changes("Boscali", Without(standing: true), Name);
            Assert.Single(book.Changes("Boscali", Without(givenUp: true), Name));
        }

        [Fact]
        public void An_attack_that_succeeded_is_not_called_off_and_a_later_one_there_is_new()
        {
            var book = Attacking();
            Assert.Empty(book.Changes("Boscali", Without(), Name));
            var again = Plan(Attack());
            again.Stance = Stance.Hold;
            Assert.Equal(new[] { "Boscali ATTACK Kuria" }, book.Changes("Boscali", again, Name));
        }

        [Fact]
        public void The_opening_hold_is_no_change_and_a_forgotten_side_starts_over()
        {
            var book = new IntentBookmarks();
            var plan = Plan();
            plan.Stance = Stance.Hold;
            Assert.Empty(book.Changes("Boscali", plan, Name));
            plan = Plan(Attack());
            plan.Stance = Stance.Hold;
            Assert.Single(book.Changes("Boscali", plan, Name));
            book.Clear();
            Assert.Single(book.Changes("Boscali", plan, Name));
        }

        [Fact]
        public void A_completed_task_has_a_bookmark()
        {
            Assert.Equal("Boscali DONE ATTACK Kuria", IntentBookmarks.Done("Boscali", TaskType.Capture, "Kuria"));
        }

        [Fact]
        public void A_bookmark_has_no_field_separator_in_it()
        {
            Assert.Equal(
                "Boscali DONE ATTACK A/B", IntentBookmarks.Done("Boscali", TaskType.Capture, "A|B"));
        }
    }
}
