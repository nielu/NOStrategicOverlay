using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class BoardDisplayTests
    {
        private static TaskView Task(int id, TaskType type = TaskType.Capture, TaskState state = TaskState.Open)
        {
            return new TaskView
            {
                Id = id, Type = type, State = state, TargetId = "t" + id, Name = "Base " + id,
                Position = new MapPoint(id * 10000f, 0f)
            };
        }

        private static BoardView Board(params TaskView[] tasks)
        {
            return new BoardView { Tasks = tasks.ToList() };
        }

        [Fact]
        public void Types_have_short_labels()
        {
            Assert.Equal("ATTACK", BoardDisplay.Label(TaskType.Capture));
            Assert.Equal("DEAD", BoardDisplay.Label(TaskType.Dead));
            Assert.Equal("REARM", BoardDisplay.Label(TaskType.Rearm));
        }

        [Fact]
        public void The_detail_has_phase_claims_and_distance()
        {
            var task = Task(1);
            Assert.Equal("", BoardDisplay.Detail(task, null));
            task.PhaseStep = 2;
            task.PhaseCount = 4;
            Assert.Equal("2/4 12km", BoardDisplay.Detail(task, "12km"));
            task.Claims = 3;
            Assert.Equal("2/4 x3 12km", BoardDisplay.Detail(task, "12km"));
        }

        [Fact]
        public void A_closed_task_says_only_how_it_ended()
        {
            var task = Task(1, state: TaskState.Done);
            task.PhaseStep = 1;
            task.PhaseCount = 2;
            Assert.Equal("DONE", BoardDisplay.Detail(task, "12km"));
            task.State = TaskState.Failed;
            Assert.Equal("FAILED", BoardDisplay.Detail(task, "12km"));
            Assert.False(BoardDisplay.CanClaim(task));
            Assert.True(BoardDisplay.CanClaim(Task(2, state: TaskState.Claimed)));
        }

        [Fact]
        public void Claimed_tasks_are_never_cut_from_a_long_list()
        {
            var board = Board(Enumerable.Range(1, 8).Select(i => Task(i)).ToArray());
            board.Tasks[7].Mine = true;
            var shown = BoardDisplay.Shown(board, 3);
            Assert.Equal(new[] { 1, 2, 8 }, shown.Select(t => t.Id));
            Assert.Equal(8, BoardDisplay.Shown(board, 10).Count);
        }

        [Fact]
        public void Marks_cover_the_targets_that_still_need_doing()
        {
            var attack = Task(1);
            attack.Assigned = 3;
            attack.Needed = 5;
            var marks = BoardDisplay.Marks(
                Board(attack, Task(2, TaskType.Rearm), Task(3, TaskType.Repair), Task(4, state: TaskState.Done),
                    Task(5, TaskType.Dead)),
                "Red ");
            Assert.Equal(new[] { "t1", "t5" }, marks.Select(m => m.TargetId));
            Assert.Equal("Red ATTACK", marks[0].Word);
            Assert.Equal("3/5", marks[0].Value);
            Assert.Equal("Base 1", marks[0].Name);
            Assert.Equal(OperationKind.Capture, marks[0].Kind);
            Assert.Equal("", marks[1].Value);
        }

        [Fact]
        public void A_sead_is_listed_under_what_it_covers_and_marked_as_its_pair()
        {
            var strike = Task(1, TaskType.Strike);
            var sead = Task(3, TaskType.Sead);
            strike.Link = 3;
            sead.Link = 1;
            var shown = BoardDisplay.Shown(Board(strike, Task(2), sead), 8);
            Assert.Equal(new[] { 1, 3, 2 }, shown.Select(t => t.Id));
            Assert.Equal("STRIKE", BoardDisplay.RowLabel(shown[0], shown));
            Assert.Equal("+SEAD", BoardDisplay.RowLabel(shown[1], shown));
            Assert.Equal("ATTACK", BoardDisplay.RowLabel(shown[2], shown));
        }

        [Fact]
        public void A_sead_whose_pair_is_not_listed_stands_alone()
        {
            var sead = Task(3, TaskType.Sead);
            sead.Link = 1;
            var shown = BoardDisplay.Shown(Board(Task(2), sead), 8);
            Assert.Equal(new[] { 2, 3 }, shown.Select(t => t.Id));
            sead.Link = 0;
            Assert.Equal("SEAD", BoardDisplay.RowLabel(sead, shown));
        }
    }
}
