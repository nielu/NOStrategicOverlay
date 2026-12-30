using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class BoardSyncTests
    {
        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions(), 100);
        private readonly BoardSync sync = new BoardSync();

        private void Fill(int count, string name = "Base")
        {
            var operations = Enumerable.Range(0, count).Select(i => new Operation
            {
                Kind = OperationKind.Defend, TargetId = "t" + i, Position = new MapPoint(i, i),
                Units = new List<string>()
            }).ToList();
            board.Update(new Plan { Operations = operations }, 0f, count, (id, at) => name + " " + id, null);
        }

        private bool Answer(string args, float now)
        {
            var reply = BoardCommands.Execute(board, "me", args, now);
            sync.Receive(reply.Ok, reply.Message, now);
            return reply.Ok;
        }

        /// <summary>Sends and answers until nothing more is due at this moment; returns what was sent.</summary>
        private List<string> Run(float now, object session = null)
        {
            var sent = new List<string>();
            string args;
            while ((args = sync.Next(session ?? "game", now)) != null)
            {
                sent.Add(args);
                Assert.True(sent.Count < 50);
                Answer(args, now);
            }
            return sent;
        }

        [Fact]
        public void Nothing_is_sent_without_a_host_to_talk_to()
        {
            Assert.Null(sync.Next(null, 0f));
            Assert.Null(sync.Next(null, 100f));
            Assert.Null(sync.View);
            sync.Toggle(1, false);
            Assert.Null(sync.Next(null, 101f));
            Assert.Equal("state 0 0", sync.Next("game", 102f));
        }

        [Fact]
        public void The_board_is_asked_for_every_five_seconds()
        {
            Fill(2);
            Assert.Equal(new[] { "state 0 0" }, Run(10f));
            Assert.Equal(2, sync.View.Tasks.Count);
            Assert.Empty(Run(14.9f));
            Assert.Equal(new[] { "state " + board.Revision + " 0" }, Run(15f));
        }

        [Fact]
        public void One_request_at_a_time()
        {
            Assert.NotNull(sync.Next("game", 0f));
            Assert.True(sync.Pending);
            Assert.Null(sync.Next("game", 6f));
        }

        [Fact]
        public void All_pages_are_fetched_at_once()
        {
            Fill(20, new string('n', 90));
            Assert.True(Run(0f).Count > 1);
            Assert.Equal(20, sync.View.Tasks.Count);
        }

        [Fact]
        public void A_claim_goes_out_at_once_and_the_board_is_read_again()
        {
            Fill(1);
            Run(0f);
            var id = sync.View.Tasks[0].Id;
            sync.Toggle(id, false);
            var sent = Run(1f);
            Assert.Equal("claim " + id, sent[0]);
            Assert.StartsWith("state ", sent[1]);
            Assert.True(sync.View.Tasks[0].Mine);

            sync.Toggle(id, true);
            Assert.Equal("unclaim " + id, Run(2f)[0]);
            Assert.False(sync.View.Tasks[0].Mine);
        }

        [Fact]
        public void A_claim_waits_for_the_request_in_flight()
        {
            Fill(1);
            Run(0f);
            var args = sync.Next("game", 5f);
            sync.Toggle(sync.View.Tasks[0].Id, false);
            sync.Toggle(sync.View.Tasks[0].Id, false);
            Assert.Null(sync.Next("game", 5.1f));
            Answer(args, 5.2f);
            Assert.Single(Run(5.3f), s => s.StartsWith("claim "));
        }

        [Fact]
        public void A_refused_claim_reads_the_board_again_without_backing_off()
        {
            Fill(1);
            Run(0f);
            sync.Toggle(999, false);
            var sent = Run(1f);
            Assert.Equal(2, sent.Count);
            Assert.StartsWith("state ", sent[1]);
            Assert.NotNull(sync.View);
        }

        [Fact]
        public void Failures_back_off_up_to_a_minute_and_a_reply_ends_that()
        {
            var now = 0f;
            foreach (var wait in new[] { 10f, 20f, 40f, 60f, 60f })
            {
                Assert.NotNull(sync.Next("game", now));
                sync.Fail(now);
                Assert.Null(sync.Next("game", now + wait - 0.1f));
                now += wait;
            }
            Answer(sync.Next("game", now), now);
            Assert.NotNull(sync.Next("game", now + 5f));
        }

        [Fact]
        public void A_reply_that_never_comes_times_out()
        {
            Assert.NotNull(sync.Next("game", 0f));
            Assert.Null(sync.Next("game", BoardSync.TimeoutSeconds + 1f));
            Assert.False(sync.Pending);
            Assert.NotNull(sync.Next("game", BoardSync.TimeoutSeconds + 12f));
        }

        [Fact]
        public void The_board_stays_through_failures()
        {
            Fill(1);
            Run(0f);
            Assert.NotNull(sync.Next("game", 5f));
            sync.Fail(5f);
            Assert.Single(sync.View.Tasks);
        }

        [Fact]
        public void A_host_with_no_board_for_us_clears_it()
        {
            Fill(1);
            Run(0f);
            sync.Next("game", 5f);
            var reply = BoardCommands.Execute(null, "me", "state 0 0", 5f);
            sync.Receive(reply.Ok, reply.Message, 5f);
            Assert.Null(sync.View);
            Assert.Null(sync.Next("game", 9f));
            Assert.NotNull(sync.Next("game", 15f));
        }

        [Fact]
        public void A_refusal_that_is_not_ours_stops_all_sending_until_another_game()
        {
            sync.Next("game", 0f);
            sync.Receive(false, "Unknown server command '/nso'.", 0f);
            sync.Toggle(1, false);
            Assert.Null(sync.Next("game", 1000f));
            Assert.NotNull(sync.Next("next game", 1001f));
        }

        [Fact]
        public void Another_version_shows_nothing_and_is_not_asked_again()
        {
            Fill(1);
            Run(0f);
            sync.Next("game", 5f);
            sync.Receive(true, "nso4|7|=", 5f);
            Assert.True(sync.Mismatched);
            Assert.Null(sync.View);
            Assert.Null(sync.Next("game", 1000f));
            Assert.NotNull(sync.Next("next game", 1001f));
            Assert.False(sync.Mismatched);
        }

        [Fact]
        public void Another_game_or_side_starts_over()
        {
            Fill(1);
            Run(0f);
            Assert.Equal("state 0 0", sync.Next("other side", 1f));
            Assert.Null(sync.View);
            Assert.Null(sync.Next(null, 2f));
            Assert.False(sync.Pending);
        }

        [Fact]
        public void A_reply_after_starting_over_is_ignored()
        {
            Fill(1);
            var args = sync.Next("game", 0f);
            var reply = BoardCommands.Execute(board, "me", args, 0f);
            Assert.Null(sync.Next(null, 1f));
            sync.Receive(reply.Ok, reply.Message, 1f);
            Assert.Null(sync.View);
        }
    }
}
