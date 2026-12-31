using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class BoardWireTests
    {
        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions());

        private void Fill(int count, string name = "Base")
        {
            var operations = Enumerable.Range(0, count).Select(i => new Operation
            {
                Kind = OperationKind.Defend, TargetId = "t" + i, Position = new MapPoint(-12345.6f, 200f + i),
                Score = new Score { Value = 0.25f }, Recipe = new[] { Phase.Move, Phase.Hold }, Phase = Phase.Hold,
                Units = new List<string> { "u" }, UnitsNeeded = 3
            }).ToList();
            board.Update(
                new Plan { Stance = Stance.Attack, Operations = operations }, 0f, count, (id, at) => name + " " + id,
                null);
        }

        private BoardReply Send(string args, string player = "x")
        {
            return BoardCommands.Execute(board, player, args, 0f);
        }

        /// <summary>One poll, with every page it takes.</summary>
        private PollResult Poll(BoardClient client, out int pages)
        {
            pages = 0;
            PollResult result;
            do
            {
                var reply = Send(client.NextArgs);
                Assert.True(reply.Ok);
                Assert.True(Encoding.UTF8.GetByteCount(reply.Message) < 1200);
                result = client.Receive(reply.Message);
                pages++;
            }
            while (result == PollResult.More);
            return result;
        }

        [Fact]
        public void A_board_arrives_as_the_host_sees_it()
        {
            Fill(1, "A|b\n%7C\r");
            Send("claim " + board.Live[0].Id);
            var client = new BoardClient();
            int pages;
            Assert.Equal(PollResult.Updated, Poll(client, out pages));

            var sent = board.View("x");
            var got = client.View;
            Assert.Equal(sent.Revision, got.Revision);
            Assert.Equal(Stance.Attack, got.Stance);
            var task = Assert.Single(got.Tasks);
            Assert.Equal(sent.Tasks[0].Id, task.Id);
            Assert.Equal(TaskType.Defend, task.Type);
            Assert.Equal(TaskState.Claimed, task.State);
            Assert.Equal("t0", task.TargetId);
            Assert.Equal("A|b\n%7C\r t0", task.Name);
            Assert.Equal(-12346f, task.Position.X);
            Assert.Equal(200f, task.Position.Z);
            Assert.Equal(Phase.Hold, task.Phase);
            Assert.Equal(2, task.PhaseStep);
            Assert.Equal(2, task.PhaseCount);
            Assert.Equal(1, task.Assigned);
            Assert.Equal(3, task.Needed);
            Assert.Equal(1.5f, task.Reward);
            Assert.Equal(1, task.Claims);
            Assert.True(task.Mine);
        }

        [Fact]
        public void An_unchanged_board_costs_one_tiny_reply()
        {
            Fill(3);
            var client = new BoardClient();
            int pages;
            Poll(client, out pages);
            var reply = Send(client.NextArgs);
            Assert.True(reply.Message.Length < 20);
            Assert.Equal(PollResult.Unchanged, client.Receive(reply.Message));
            Assert.Equal(3, client.View.Tasks.Count);

            client.Reset();
            Assert.Null(client.View);
            Assert.Equal(PollResult.Updated, Poll(client, out pages));
        }

        [Fact]
        public void A_large_board_comes_in_pages()
        {
            Fill(40, new string('ź', 300));
            var client = new BoardClient();
            int pages;
            Assert.Equal(PollResult.Updated, Poll(client, out pages));
            Assert.True(pages > 1);
            Assert.Equal(40, client.View.Tasks.Count);
            Assert.Equal(board.View("x").Tasks.Select(t => t.Id), client.View.Tasks.Select(t => t.Id));
            Assert.StartsWith("źź", client.View.Tasks[0].Name);
        }

        [Fact]
        public void All_pages_come_from_the_board_as_it_was_asked_for()
        {
            Fill(40, new string('n', 90));
            var client = new BoardClient();
            Assert.Equal(PollResult.More, client.Receive(Send(client.NextArgs).Message));
            var revision = board.Revision;
            PollResult result;
            do
            {
                // Claims coming and going, then most of the board gone.
                Send("claim " + board.Live[0].Id, "other");
                Send("unclaim " + board.Live[0].Id, "other");
                Fill(2);
                result = client.Receive(Send(client.NextArgs).Message);
            }
            while (result == PollResult.More);
            Assert.Equal(PollResult.Updated, result);
            Assert.Equal(revision, client.View.Revision);
            Assert.Equal(40, client.View.Tasks.Count);
        }

        [Fact]
        public void A_page_the_host_no_longer_has_is_a_changed_board_not_an_error()
        {
            Fill(40, new string('n', 90));
            var client = new BoardClient();
            client.Receive(Send(client.NextArgs).Message);
            board.Leave("x");
            var reply = Send(client.NextArgs);
            Assert.True(reply.Ok);
            Assert.Equal(PollResult.Changed, client.Receive(reply.Message));
            Assert.Equal("state 0 0", client.NextArgs);
        }

        [Fact]
        public void Claim_and_unclaim_answer_and_errors_say_so()
        {
            Fill(1);
            var id = board.Live[0].Id;
            Assert.True(Send("claim " + id).Ok);
            Assert.Single(board.Live[0].Claimants);
            Assert.True(Send("  unclaim  " + id + " ").Ok);
            Assert.Empty(board.Live[0].Claimants);

            var bad = new[]
            {
                null, "", "nonsense", "claim", "claim x", "claim 999", "unclaim " + id, "claim 1 2",
                "claim 99999999999999999999", "state x", "state 0 -1", "state 0 0 0 0", "state 0 0 x",
                new string('a', 5000)
            };
            foreach (var args in bad)
            {
                var reply = Send(args);
                Assert.False(reply.Ok);
                Assert.Equal(PollResult.Error, new BoardClient().Receive(reply.Message));
            }
            Assert.False(Send("state", "").Ok);
            Assert.False(BoardCommands.Execute(null, "x", "state", 0f).Ok);
            Assert.True(Send("state").Ok);
        }

        [Fact]
        public void Another_wire_version_is_told_apart_from_garbage()
        {
            var client = new BoardClient();
            Assert.Equal(PollResult.VersionMismatch, client.Receive("nso5|5|="));
            Assert.Equal(PollResult.Invalid, client.Receive("nso|5|="));
            Assert.Equal(PollResult.Invalid, client.Receive("Unknown command"));
        }

        [Fact]
        public void Truncated_and_garbled_replies_never_throw_or_show()
        {
            Fill(3);
            var reply = Send("state").Message;
            var client = new BoardClient();
            for (var length = 0; length < reply.Length - 1; length++)
                Assert.NotEqual(PollResult.Updated, client.Receive(reply.Substring(0, length)));
            Assert.Null(client.View);
            Assert.Equal(PollResult.Invalid, client.Receive(null));

            var garbage = new[]
            {
                "nso4|", "nso4|x|=", "nso4|1|0|0|1|0", "nso4|1|5|1|1|0", "nso4|1|0|1000000|1|0", "nso4|1|0|1|9|0",
                "nso4|1|0|1|1|5", reply.Replace("|1|", "|x|"), reply.Replace("-12346", "NaN"),
                reply.Replace("-12346", "1e99"), reply + "\n" + reply, new string('|', 100000),
                "nso99999999999999999999|"
            };
            foreach (var text in garbage)
                Assert.NotEqual(PollResult.Updated, new BoardClient().Receive(text));

            var random = new Random(1);
            const string Alphabet = "nso4BINX|=!.\n%-0123456789eENaNIn ";
            for (var i = 0; i < 3000; i++)
            {
                var text = new StringBuilder(reply);
                for (var j = 0; j < 4; j++)
                    text[random.Next(text.Length)] = Alphabet[random.Next(Alphabet.Length)];
                new BoardClient().Receive(text.ToString());
            }
        }
    }
}
