using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class HighWaterMarksTests
    {
        private readonly object mission = new object();

        private HighWaterMarks Started()
        {
            var marks = new HighWaterMarks();
            marks.BeginMission(mission, 10);
            return marks;
        }

        [Fact]
        public void The_highest_count_is_kept_per_key()
        {
            var marks = Started();
            Assert.Equal(5, marks.Observe("a", 5));
            Assert.Equal(5, marks.Observe("a", 3));
            Assert.Equal(6, marks.Observe("a", 6));
            Assert.Equal(2, marks.Observe("b", 2));
        }

        [Fact]
        public void The_same_mission_keeps_the_marks()
        {
            var marks = Started();
            marks.Observe("a", 5);
            marks.BeginMission(mission, 10);
            Assert.Equal(5, marks.Observe("a", 1));
        }

        [Fact]
        public void Another_mission_clears_the_marks()
        {
            var marks = Started();
            marks.Observe("a", 5);
            marks.BeginMission(new object(), 10);
            Assert.Equal(1, marks.Observe("a", 1));
        }

        [Fact]
        public void A_key_is_single_only_while_it_never_counted_more_than_one()
        {
            var marks = Started();
            Assert.True(marks.NeverMoreThanOne("a", 1));
            Assert.False(marks.NeverMoreThanOne("b", 15));
            Assert.False(marks.NeverMoreThanOne("b", 1));
            marks.BeginMission(new object(), 10);
            Assert.True(marks.NeverMoreThanOne("b", 1));
        }

        [Fact]
        public void A_restart_of_the_same_mission_clears_the_marks()
        {
            var marks = Started();
            marks.Observe("a", 5);
            marks.BeginMission(mission, 900);
            Assert.Equal(1, marks.Observe("a", 1));
        }
    }
}
