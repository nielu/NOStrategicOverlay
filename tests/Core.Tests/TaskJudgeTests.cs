using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Completion and attribution, driven through the board as the host does it.</summary>
    public class TaskJudgeTests
    {
        private class Facts : IGameFacts
        {
            public string Side { get { return "us"; } }
            public float Now { get; set; }
            public readonly Dictionary<string, MemberFact> Members = new Dictionary<string, MemberFact>();
            public readonly Dictionary<string, string> Owners = new Dictionary<string, string>();
            public readonly Dictionary<string, float> Looked = new Dictionary<string, float>();

            public MemberFact Member(string id)
            {
                MemberFact fact;
                return Members.TryGetValue(id, out fact) ? fact : new MemberFact();
            }

            public string Owner(string siteId)
            {
                string owner;
                return Owners.TryGetValue(siteId, out owner) ? owner : null;
            }

            public float? LookedAt(string siteId)
            {
                float at;
                return Looked.TryGetValue(siteId, out at) ? at : (float?)null;
            }
        }

        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions());
        private readonly TaskJudge judge = new TaskJudge(new JudgeOptions());
        private readonly Facts facts = new Facts();

        private static Operation Op(OperationKind kind, string target, params string[] members)
        {
            return new Operation
            {
                Kind = kind, TargetId = target, Position = new MapPoint(0f, 0f),
                Score = new Score { Value = 0.5f }, Members = members.ToList()
            };
        }

        private List<TaskResult> Tick(float now, params Operation[] operations)
        {
            facts.Now = now;
            var plan = new Plan { Operations = operations.ToList() };
            return board.Update(plan, now, 4, (id, at) => id, task => judge.Judge(task, facts));
        }

        private void Alive(string id, float x = 0f, bool waiting = false, bool seen = false)
        {
            facts.Members[id] = new MemberFact
            {
                State = MemberState.Alive, Position = new MapPoint(x, 0f), Waiting = waiting, Seen = seen
            };
        }

        /// <summary>Claims it and flies there: what a claimant who did nothing else needs to be paid.</summary>
        private void ClaimThere(string player, BoardTask task, float now = 0f)
        {
            board.Claim(player, task.Id, now);
            board.Presence(player, task.Position, now);
        }

        private void Destroyed(string id, bool repairable = false)
        {
            facts.Members[id] = new MemberFact { State = MemberState.Destroyed, Repairable = repairable };
        }

        private BoardTask Only()
        {
            return Assert.Single(board.Live);
        }

        [Fact]
        public void Capture_is_done_when_the_base_is_ours_and_pays_the_claimant()
        {
            facts.Owners["base"] = "them";
            var operation = Op(OperationKind.Capture, "base");
            Tick(0f, operation);
            ClaimThere("p", Only());
            Assert.Empty(Tick(45f, operation));

            facts.Owners["base"] = "us";
            var result = Assert.Single(Tick(90f));
            Assert.Equal(TaskState.Done, result.Task.State);
            Assert.Equal("p", Assert.Single(result.Payouts).Player);
            Assert.Empty(Tick(135f));
        }

        [Fact]
        public void Strike_is_done_when_every_member_ever_listed_is_destroyed()
        {
            Alive("a");
            Alive("b");
            Tick(0f, Op(OperationKind.Strike, "a", "a", "b"));
            ClaimThere("p", Only());
            Destroyed("a");
            // b has faded from the plan but stands.
            Assert.Empty(Tick(45f, Op(OperationKind.Strike, "a", "a")));
            Destroyed("b");
            Assert.Equal(TaskState.Done, Assert.Single(Tick(90f)).Task.State);
        }

        [Fact]
        public void A_target_lost_from_sight_is_removed_unpaid()
        {
            Alive("sam");
            Tick(0f, Op(OperationKind.SuppressAirDefence, "sam", "sam"));
            ClaimThere("p", Only());
            Assert.Empty(Tick(45f));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void A_partly_destroyed_target_is_kept_for_a_while_after_it_leaves_the_plan()
        {
            Alive("a");
            Alive("b");
            Tick(0f, Op(OperationKind.Interdict, "a", "a", "b"));
            Destroyed("a");
            Assert.Empty(Tick(45f));
            Assert.Single(board.Live);
            Tick(1000f);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void A_target_never_seen_to_be_there_pays_nobody()
        {
            Destroyed("factory");
            var operation = Op(OperationKind.Interdict, "factory", "factory");
            var result = Assert.Single(Tick(0f, operation));
            Assert.Empty(result.Payouts);
            // Still in the plan: not put up again.
            Assert.Empty(Tick(45f, operation));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Unknown_members_are_not_destroyed_ones()
        {
            Assert.Empty(Tick(0f, Op(OperationKind.Strike, "a", "a")));
            Assert.Empty(Tick(45f));
        }

        [Fact]
        public void One_destroyed_target_is_not_paid_as_strike_and_again_as_suppression()
        {
            Alive("sam");
            Tick(0f, Op(OperationKind.Strike, "sam", "sam"), Op(OperationKind.SuppressAirDefence, "sam", "sam"));
            foreach (var task in board.Live.ToList())
                ClaimThere("p", task);
            Destroyed("sam");
            Assert.Single(Tick(45f));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Defend_is_done_two_minutes_after_the_threat_is_gone()
        {
            facts.Owners["base"] = "us";
            Alive("tank", 3000f);
            Alive("other", 3000f);
            Tick(0f, Op(OperationKind.Defend, "base", "tank", "other"));
            ClaimThere("p", Only());
            Destroyed("tank");
            Alive("other", 20000f);
            Assert.Empty(Tick(45f));
            Assert.Empty(Tick(90f));
            var result = Assert.Single(Tick(180f));
            Assert.Equal(TaskState.Done, result.Task.State);
            Assert.Single(result.Payouts);
        }

        [Fact]
        public void A_threat_only_out_of_sight_keeps_the_defence_waiting()
        {
            facts.Owners["base"] = "us";
            Alive("tank", 3000f);
            Tick(0f, Op(OperationKind.Defend, "base", "tank"));
            Assert.Empty(Tick(300f));
            Assert.Single(board.Live);
            Assert.Empty(Tick(700f));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void A_threat_that_drives_off_unharmed_pays_nobody()
        {
            facts.Owners["base"] = "us";
            Alive("tank", 3000f);
            Tick(0f, Op(OperationKind.Defend, "base", "tank"));
            ClaimThere("p", Only());
            Alive("tank", 20000f);
            Assert.Empty(Tick(45f));
            Assert.Empty(Tick(200f));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Defend_fails_when_the_base_or_the_unit_is_lost()
        {
            facts.Owners["base"] = "us";
            Alive("tank", 3000f);
            Alive("hq");
            Tick(0f, Op(OperationKind.Defend, "base", "tank"), Op(OperationKind.Defend, "hq", "tank"));
            facts.Owners["base"] = "them";
            Destroyed("hq");
            var results = Tick(45f);
            Assert.Equal(2, results.Count);
            Assert.All(results, r => Assert.Equal(TaskState.Failed, r.Task.State));
        }

        [Fact]
        public void A_new_threat_to_a_defended_base_is_a_new_task()
        {
            facts.Owners["base"] = "us";
            Alive("a", 3000f);
            var first = Op(OperationKind.Defend, "base", "a");
            Tick(0f, first);
            Destroyed("a");
            Tick(45f, first);
            Assert.Single(Tick(180f, first));
            Assert.Empty(Tick(225f, first));
            Assert.Empty(board.Live);

            Alive("b", 3000f);
            Tick(270f, Op(OperationKind.Defend, "base", "b"));
            Assert.Single(board.Live);
        }

        [Fact]
        public void Recon_is_done_only_by_a_look_after_the_task_was_put_up()
        {
            facts.Looked["base"] = 5f;
            var operation = Op(OperationKind.Recon, "base");
            Tick(10f, operation);
            Assert.Empty(Tick(55f, operation));
            facts.Looked["base"] = 60f;
            Assert.Equal(TaskState.Done, Assert.Single(Tick(100f)).Task.State);
        }

        [Fact]
        public void Rearm_is_done_when_the_waiting_units_are_served_but_not_when_they_die()
        {
            Alive("a", waiting: true);
            Alive("b", waiting: true);
            Tick(0f, Op(OperationKind.Rearm, "field:1", "a"), Op(OperationKind.Rearm, "field:2", "b"));
            Alive("a");
            Destroyed("b");
            var result = Assert.Single(Tick(45f));
            Assert.Equal("field:1", result.Task.TargetId);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Repair_is_done_when_no_repairable_damage_is_left_on_our_site()
        {
            facts.Owners["base"] = "us";
            facts.Owners["lost"] = "us";
            Destroyed("h1", true);
            Destroyed("h2", true);
            Destroyed("x", true);
            var operation = Op(OperationKind.Repair, "base", "h1", "h2");
            Tick(0f, operation, Op(OperationKind.Repair, "lost", "x"));
            Alive("h1");
            facts.Owners["lost"] = "them";
            Assert.Empty(Tick(45f, operation));
            Destroyed("h2");
            var result = Assert.Single(Tick(90f));
            Assert.Equal("base", result.Task.TargetId);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Kills_count_for_member_tasks_and_for_bases_close_by()
        {
            Tick(0f, Op(OperationKind.Strike, "a", "a", "b"), Op(OperationKind.Capture, "base"),
                Op(OperationKind.Recon, "r"));
            board.Credit("p", RewardKind.Kill, "b", new MapPoint(100f, 0f), 2f, 1f);
            board.Credit("q", RewardKind.Kill, "z", new MapPoint(100f, 0f), 2f, 1f);
            board.Credit("q", RewardKind.Kill, "a", new MapPoint(50000f, 0f), 6f, 1f);

            facts.Owners["base"] = "us";
            var captured = Assert.Single(Tick(45f, Op(OperationKind.Strike, "a", "a", "b")));
            Assert.Equal(new[] { "p", "q" }, captured.Payouts.Select(p => p.Player));
            Alive("a");
            Alive("b");
            Tick(90f, Op(OperationKind.Strike, "a", "a", "b"));
            Destroyed("a");
            Destroyed("b");
            var struck = Assert.Single(Tick(135f));
            Assert.Equal(TaskType.Strike, struck.Task.Type);
            var shares = struck.Payouts.ToDictionary(p => p.Player, p => p.Amount);
            Assert.Equal(shares["p"] * 3f, shares["q"], 3);
        }

        [Theory]
        [InlineData(RewardKind.Recon, OperationKind.Recon)]
        [InlineData(RewardKind.Supply, OperationKind.Rearm)]
        [InlineData(RewardKind.Repair, OperationKind.Repair)]
        [InlineData(RewardKind.Jamming, OperationKind.SuppressAirDefence)]
        public void Other_rewards_count_for_their_own_type_close_by(RewardKind kind, OperationKind operation)
        {
            Tick(0f, Op(operation, "t", "t"), Op(OperationKind.Capture, "far"));
            var task = board.Live.Single(t => t.TargetId == "t");
            var target = kind == RewardKind.Jamming ? "t" : null;
            Assert.Equal(0, board.Credit("p", kind, null, new MapPoint(90000f, 0f), 1f, 1f));
            Assert.Equal(0, board.Credit("p", kind, null, null, 1f, 1f));
            var credited = board.Credit("p", kind, target, new MapPoint(500f, 0f), 1f, 1f);
            Assert.Equal(1, credited);
            Assert.NotNull(task);
        }

        [Fact]
        public void A_capture_reward_counts_for_that_base_only()
        {
            Tick(0f, Op(OperationKind.Capture, "a"), Op(OperationKind.Capture, "b"));
            Assert.Equal(1, board.Credit("p", RewardKind.Capture, "b", null, 10f, 1f));
        }

        [Fact]
        public void Being_there_counts_once_for_recon()
        {
            var operation = Op(OperationKind.Recon, "base");
            Tick(0f, operation);
            board.Presence("p", new MapPoint(1000f, 0f), 1f);
            board.Presence("p", new MapPoint(1000f, 0f), 2f);
            board.Presence("far", new MapPoint(9000f, 0f), 2f);
            board.Credit("q", RewardKind.Recon, null, new MapPoint(0f, 0f), 1f, 3f);
            facts.Looked["base"] = 4f;
            var shares = Assert.Single(Tick(45f)).Payouts;
            Assert.Equal(new[] { "p", "q" }, shares.Select(p => p.Player));
            Assert.Equal(shares[0].Amount, shares[1].Amount);
        }

        [Fact]
        public void A_claim_alone_never_pays()
        {
            facts.Owners["base"] = "them";
            var operation = Op(OperationKind.Capture, "base");
            Tick(0f, operation);
            board.Claim("far", Only().Id, 0f);
            board.Presence("far", new MapPoint(3500f, 0f), 1f);
            board.Claim("near", Only().Id, 0f);
            board.Presence("near", new MapPoint(2500f, 0f), 1f);
            // There, but before claiming.
            board.Presence("early", new MapPoint(0f, 0f), 1f);
            board.Claim("early", Only().Id, 2f);
            // There, then gave the claim up and took it again.
            board.Claim("dropped", Only().Id, 0f);
            board.Presence("dropped", new MapPoint(0f, 0f), 1f);
            board.Unclaim("dropped", Only().Id);
            board.Claim("dropped", Only().Id, 2f);
            facts.Owners["base"] = "us";
            var result = Assert.Single(Tick(45f));
            Assert.Equal("near", Assert.Single(result.Payouts).Player);
        }

        [Fact]
        public void A_rebuilt_target_pays_again()
        {
            var operation = Op(OperationKind.Interdict, "factory", "factory");
            Alive("factory");
            Tick(0f, operation);
            board.Credit("p", RewardKind.Kill, "factory", null, 5f, 10f);
            Destroyed("factory", true);
            Assert.Single(Tick(45f));
            Tick(90f);
            Alive("factory");
            Tick(1000f, operation);
            board.Credit("p", RewardKind.Kill, "factory", null, 5f, 1010f);
            Destroyed("factory", true);
            Assert.Single(Assert.Single(Tick(1045f)).Payouts);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Rearm_is_done_per_batch_while_new_units_keep_arriving(bool claimed)
        {
            Alive("u0", waiting: true);
            Tick(0f, Op(OperationKind.Rearm, "base", "u0"));
            if (claimed)
                ClaimThere("p", Only());
            var done = new List<TaskResult>();
            for (var i = 1; i < 6; i++)
            {
                board.Credit("p", RewardKind.Supply, "u" + (i - 1), new MapPoint(0f, 0f), 3f, i * 45f - 1f);
                Alive("u" + (i - 1));
                Alive("u" + i, waiting: true);
                done.AddRange(Tick(i * 45f, Op(OperationKind.Rearm, "base", "u" + i)));
                if (claimed && board.Live.Count > 0)
                    ClaimThere("p", Only(), i * 45f);
            }
            Assert.Equal(5, done.Count);
            Assert.All(done, r => Assert.Equal("p", Assert.Single(r.Payouts).Player));
        }

        [Fact]
        public void A_batch_waits_for_its_own_units_only()
        {
            Alive("a", waiting: true);
            Alive("b", waiting: true);
            Tick(0f, Op(OperationKind.Rearm, "base", "a", "b"));
            ClaimThere("p", Only());
            Alive("a");
            Alive("c", waiting: true);
            Assert.Empty(Tick(45f, Op(OperationKind.Rearm, "base", "b", "c")));
            Alive("b");
            Assert.Single(Tick(90f, Op(OperationKind.Rearm, "base", "c")));
            Assert.Single(board.Live);
        }

        [Fact]
        public void A_member_seen_elsewhere_is_no_longer_required()
        {
            foreach (var unit in new[] { "a", "b", "c", "x" })
                Alive(unit, seen: true);
            Tick(0f, Op(OperationKind.Interdict, "a", "a", "b", "c", "x"));
            Alive("x", 9000f, seen: true);
            Tick(45f, Op(OperationKind.Interdict, "a", "a", "b", "c"));
            foreach (var unit in new[] { "a", "b", "c" })
                Destroyed(unit);
            Assert.Equal(TaskState.Done, Assert.Single(Tick(90f)).Task.State);
        }

        [Theory]
        // Faded from view, though it has in fact driven off.
        [InlineData(9000f, false, true)]
        // Seen, but still with the target.
        [InlineData(1000f, true, true)]
        // Seen far off, but the target is no longer in the plan: it may have moved as a whole.
        [InlineData(9000f, true, false)]
        public void A_member_is_otherwise_still_required(float x, bool seen, bool listed)
        {
            Alive("a");
            Alive("x");
            Tick(0f, Op(OperationKind.Interdict, "a", "a", "x"));
            Alive("x", x, seen: seen);
            var rest = listed ? new[] { Op(OperationKind.Interdict, "a", "a") } : new Operation[0];
            Tick(45f, rest);
            Destroyed("a");
            Assert.Empty(Tick(90f, rest));
        }

        [Fact]
        public void Pay_is_calibrated_and_never_negative()
        {
            var pay = TaskPay.For(2f, 1.5f, 0.5f);
            Assert.Equal(9f, pay.Score);
            Assert.Equal(4.5f, pay.Allocation);
            Assert.Equal(0f, TaskPay.For(2f, -1f, 1f).Score);
            Assert.Equal(0f, TaskPay.For(float.NaN, 1f, 1f).Score);
            Assert.Equal(0f, TaskPay.For(2f, 1f, -1f).Allocation);
        }
    }
}
