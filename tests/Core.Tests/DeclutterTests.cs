using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class DeclutterTests
    {
        private static TagBox Tag(string id, int priority, float x, float width = 100, float folded = 30,
            bool hasPips = true)
        {
            return new TagBox
            {
                Id = id, Priority = priority, HasPips = hasPips,
                Full = new ScreenRect(x, 0, width, 20), Folded = new ScreenRect(x + (width - folded) / 2, 0, folded, 20)
            };
        }

        private static Obstacle Block(string owner, float x, float width = 20, float y = 0)
        {
            return new Obstacle { OwnerId = owner, Rect = new ScreenRect(x, y, width, 20) };
        }

        private static TagState[] Arrange(IList<TagBox> tags, params Obstacle[] obstacles)
        {
            var states = Declutter.Arrange(tags, obstacles);
            return tags.Select(t => states[t.Id]).ToArray();
        }

        [Fact]
        public void Tags_apart_stay_full()
        {
            Assert.Equal(new[] { TagState.Full, TagState.Full }, Arrange(new[] { Tag("a", 1, 0), Tag("b", 2, 200) }));
        }

        [Fact]
        public void The_less_important_of_two_overlapping_tags_folds()
        {
            Assert.Equal(new[] { TagState.Folded, TagState.Full },
                Arrange(new[] { Tag("a", 10, 0), Tag("b", 20, 50) }));
        }

        [Fact]
        public void Without_pips_it_is_hidden_and_takes_no_room()
        {
            Assert.Equal(new[] { TagState.Full, TagState.Hidden, TagState.Full },
                Arrange(new[] { Tag("a", 30, 0), Tag("b", 20, 90, hasPips: false), Tag("c", 10, 150) }));
        }

        [Fact]
        public void A_folded_tag_only_takes_its_folded_room()
        {
            // b folds into 125..155, so c (from 160) is free although b's full width reached it.
            Assert.Equal(new[] { TagState.Full, TagState.Folded, TagState.Full },
                Arrange(new[] { Tag("a", 30, 0), Tag("b", 20, 90), Tag("c", 10, 160) }));
        }

        [Fact]
        public void A_folded_tag_still_in_the_way_is_kept()
        {
            Assert.Equal(new[] { TagState.Full, TagState.Folded }, Arrange(new[] { Tag("a", 2, 0), Tag("b", 1, 0) }));
        }

        [Fact]
        public void Obstacles_of_other_sites_fold_a_tag_but_its_own_do_not()
        {
            var tags = new[] { Tag("a", 1, 0) };
            Assert.Equal(TagState.Full, Arrange(tags, Block("a", 0))[0]);
            Assert.Equal(TagState.Folded, Arrange(tags, Block("b", 0))[0]);
            Assert.Equal(TagState.Folded, Arrange(tags, Block(null, 0))[0]);
        }

        [Fact]
        public void Touching_by_no_more_than_the_margin_is_no_overlap()
        {
            Assert.Equal(TagState.Full, Arrange(new[] { Tag("a", 1, 0) }, Block("b", 99))[0]);
            Assert.Equal(TagState.Folded, Arrange(new[] { Tag("a", 1, 0) }, Block("b", 98.5f))[0]);
            Assert.Equal(TagState.Full, Arrange(new[] { Tag("a", 1, 0) }, Block("b", 0, y: 19))[0]);
        }

        [Fact]
        public void Equal_priorities_are_settled_by_id_whatever_the_order()
        {
            var a = Tag("a", 5, 0);
            var b = Tag("b", 5, 50);
            foreach (var tags in new[] { new[] { a, b }, new[] { b, a } })
            {
                var states = Declutter.Arrange(tags, new Obstacle[0]);
                Assert.Equal(TagState.Full, states["a"]);
                Assert.Equal(TagState.Folded, states["b"]);
            }
        }
    }
}
