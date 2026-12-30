using System.Collections.Generic;
using System.Linq;
using System.Text;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class PayNoticeTests
    {
        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions(), 100);
        private readonly PayQueue pay = new PayQueue();
        private readonly BoardSync sync = new BoardSync();

        private void Pay(string player, string name = "Helibase", float score = 1.6f)
        {
            pay.Add(player, new PayNotice
            {
                Type = TaskType.Recon, Name = name, TargetId = "id|1", Position = new MapPoint(-10, 20),
                Score = score, Money = 3.2f
            });
        }

        /// <summary>Everything due at this moment, returning what the player is newly told.</summary>
        private List<PayNotice> Run(float now, object session = null, string player = "me")
        {
            string args;
            var sent = 0;
            while ((args = sync.Next(session ?? "game", now)) != null)
            {
                Assert.True(++sent < 50);
                var reply = BoardCommands.Execute(board, player, args, now, pay);
                Assert.True(Encoding.UTF8.GetByteCount(reply.Message) < 1200);
                sync.Receive(reply.Ok, reply.Message, now);
            }
            return sync.TakePaid();
        }

        [Fact]
        public void A_payment_arrives_once_with_its_amounts()
        {
            Pay("me");
            var got = Assert.Single(Run(0f));
            Assert.Equal(TaskType.Recon, got.Type);
            Assert.Equal("Helibase", got.Name);
            Assert.Equal("id|1", got.TargetId);
            Assert.Equal(-10f, got.Position.X);
            Assert.Equal(20f, got.Position.Z);
            Assert.Equal(1.6f, got.Score, 3);
            Assert.Equal(3.2f, got.Money, 3);
            Assert.NotNull(sync.View);
            Assert.Empty(Run(10f));
            Assert.Empty(pay.After("me", 0));
        }

        [Fact]
        public void A_payment_made_while_the_board_is_unchanged_arrives()
        {
            Run(0f);
            Pay("me");
            Assert.Single(Run(5f));
        }

        [Fact]
        public void A_lost_reply_is_sent_again()
        {
            Pay("me");
            var args = sync.Next("game", 0f);
            BoardCommands.Execute(board, "me", args, 0f, pay);
            sync.Fail(1f);
            Assert.Single(Run(100f));
        }

        [Fact]
        public void Many_payments_take_several_replies_and_each_arrives_once()
        {
            for (var i = 0; i < 8; i++)
                Pay("me", new string('n', 200) + i);
            Assert.Equal(8, Run(0f).Select(n => n.Id).Distinct().Count());
        }

        [Fact]
        public void Nobody_is_told_of_another_players_payment()
        {
            Pay("them");
            Assert.Empty(Run(0f));
            Assert.Single(pay.After("them", 0));
        }

        [Fact]
        public void A_player_who_leaves_is_not_told_on_coming_back()
        {
            Pay("me");
            pay.Drop("me");
            Assert.Empty(Run(0f));
        }

        [Fact]
        public void The_same_game_after_a_break_does_not_repeat_a_payment()
        {
            Pay("me");
            var args = sync.Next("game", 0f);
            var reply = BoardCommands.Execute(board, "me", args, 0f, pay);
            sync.Receive(reply.Ok, reply.Message, 0f);
            sync.Next(null, 1f);
            // The host has not yet heard that it arrived.
            Assert.Single(Run(2f));
        }

        [Fact]
        public void Numbers_go_on_after_a_mission_change_on_the_host()
        {
            Pay("me");
            Run(0f);
            pay.Clear();
            Pay("me");
            Assert.Single(Run(10f));
        }

        [Fact]
        public void Another_game_starts_from_nothing()
        {
            Pay("me");
            Run(0f);
            var other = new PayQueue();
            other.Add("me", new PayNotice { Type = TaskType.Dead, Name = "x", TargetId = "t", Score = 1f });
            sync.Next("other", 10f);
            var reply = BoardCommands.Execute(board, "me", "state 0 0", 10f, other);
            sync.Receive(reply.Ok, reply.Message, 10f);
            Assert.Single(sync.TakePaid());
        }

        [Fact]
        public void A_queue_nobody_reads_stays_short()
        {
            for (var i = 0; i < 100; i++)
                Pay("me");
            Assert.Equal(PayQueue.Most, pay.After("me", 0).Count);
        }

        [Fact]
        public void The_popup_reads_like_the_games_own()
        {
            Assert.Equal("RECON Helibase I9 DONE  +1.6  +$3.20m",
                PayNotice.Text(TaskType.Recon, "Helibase I9", 1.6f, "$3.20m"));
        }
    }
}
