using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AirTaskTests
    {
        private class Facts : IGameFacts
        {
            public readonly HashSet<string> Dead = new HashSet<string>();
            public readonly HashSet<string> Nuked = new HashSet<string>();
            public readonly Dictionary<string, string> Owners = new Dictionary<string, string>();
            public string Side { get { return "Blue"; } }
            public float Now { get; set; }

            public MemberFact Member(string id)
            {
                return new MemberFact
                {
                    State = Dead.Contains(id) ? MemberState.Destroyed : MemberState.Alive,
                    Nuked = Nuked.Contains(id)
                };
            }

            public string Owner(string siteId)
            {
                string owner;
                return Owners.TryGetValue(siteId, out owner) ? owner : null;
            }

            public float? LookedAt(string siteId) { return null; }
        }

        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions());
        private readonly TaskJudge judge = new TaskJudge(new JudgeOptions());
        private readonly Facts facts = new Facts();

        private static Operation Op(OperationKind kind, string target, params string[] members)
        {
            return new Operation
            {
                Kind = kind, TargetId = target, Members = members.ToList(), Score = new Score { Value = 0.5f }
            };
        }

        private static Operation Sead(string group, Operation covers)
        {
            var sead = Op(OperationKind.Sead, group, group);
            sead.Link = covers.Key;
            return sead;
        }

        private static Plan Plan(Operation main, params Operation[] air)
        {
            var plan = new Plan();
            if (main != null)
            {
                plan.MainAttack = main;
                plan.Operations.Add(main);
            }
            plan.Air.Tasks.AddRange(air);
            return plan;
        }

        private List<TaskResult> Update(Plan plan, float now)
        {
            facts.Now = now;
            return board.Update(plan, now, 1, (id, at) => id, t => judge.Judge(t, facts));
        }

        private BoardTask Task(TaskType type)
        {
            return board.Live.SingleOrDefault(t => t.Type == type);
        }

        /// <summary>A strike on a depot with a SEAD task for the air defence over it.</summary>
        private Plan Pair()
        {
            var strike = Op(OperationKind.Strike, "depot", "depot");
            return Plan(strike, Sead("sam", strike));
        }

        [Fact]
        public void The_air_tasks_are_put_up_and_a_sead_is_linked_to_what_it_covers()
        {
            var strike = Op(OperationKind.Strike, "depot", "depot");
            Update(
                Plan(strike, Sead("sam", strike), Op(OperationKind.Nuke, "works", "a", "b"),
                    Op(OperationKind.Cap, "home")),
                0f);

            Assert.Equal(Task(TaskType.Strike).Id, Task(TaskType.Sead).Link);
            Assert.Equal(Task(TaskType.Sead).Id, Task(TaskType.Strike).Link);
            Assert.Equal(0, Task(TaskType.Nuke).Link);
            Assert.NotNull(Task(TaskType.Cap));
            // The pair is paid the same.
            Assert.Equal(Task(TaskType.Strike).Reward, Task(TaskType.Sead).Reward);
        }

        [Fact]
        public void Sead_and_its_strike_are_listed_together()
        {
            var tight = new TaskBoard(new TaskBoardOptions { BaseTasks = 1 });

            tight.Update(Pair(), 0f, 0, (id, at) => id, null);

            Assert.Equal(2, tight.View("p").Tasks.Count);
        }

        [Fact]
        public void Sead_is_done_when_its_strike_is_and_the_radar_was_jammed_long_enough()
        {
            Update(Pair(), 0f);
            board.Jammed("jammer", "sam", 25f, 5f);
            board.Credit("striker", RewardKind.Kill, "depot", null, 1f, 10f);
            facts.Dead.Add("depot");

            var results = Update(Plan(null), 20f);

            var sead = Assert.Single(results, r => r.Task.Type == TaskType.Sead);
            Assert.Equal(TaskState.Done, sead.Task.State);
            Assert.Equal("jammer", Assert.Single(sead.Payouts).Player);
            var strike = Assert.Single(results, r => r.Task.Type == TaskType.Strike);
            Assert.Equal(strike.Payouts.Single().Amount, sead.Payouts.Single().Amount);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Sead_that_jammed_too_little_is_taken_off_unpaid()
        {
            Update(Pair(), 0f);
            board.Jammed("jammer", "sam", 5f, 5f);
            facts.Dead.Add("depot");

            var results = Update(Plan(null), 20f);

            Assert.DoesNotContain(results, r => r.Task.Type == TaskType.Sead);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Sead_lasts_as_long_as_its_strike()
        {
            Update(Pair(), 0f);

            // The strike is suspended: neither is in the operations, both stay.
            var paused = new Plan();
            paused.Paused.Add(Op(OperationKind.Strike, "depot"));
            Update(paused, 10f);
            Assert.NotNull(Task(TaskType.Sead));

            // Gone quietly, and the SEAD with it.
            Update(Plan(null), 20f);
            Assert.Empty(board.Live);
        }

        [Fact]
        public void Sead_no_longer_wanted_and_untouched_is_taken_off()
        {
            Update(Pair(), 0f);

            Update(Plan(Op(OperationKind.Strike, "depot", "depot")), 10f);

            Assert.Null(Task(TaskType.Sead));
            Assert.Equal(0, Task(TaskType.Strike).Link);
        }

        [Fact]
        public void A_nuclear_strike_is_done_when_a_nuclear_weapon_destroyed_the_target()
        {
            var nuke = Op(OperationKind.Nuke, "works", "a", "b", "c", "d");
            Update(Plan(null, nuke), 0f);
            board.Credit("p", RewardKind.Kill, "a", null, 1f, 5f);

            foreach (var id in new[] { "a", "b" })
            {
                facts.Dead.Add(id);
                facts.Nuked.Add(id);
            }
            var results = Update(Plan(null), 10f);

            var done = Assert.Single(results);
            Assert.Equal(TaskState.Done, done.Task.State);
            Assert.Equal("p", done.Payouts.Single().Player);
        }

        [Fact]
        public void A_target_bombed_without_a_nuclear_weapon_is_no_nuclear_strike()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Credit("p", RewardKind.Kill, "a", null, 1f, 5f);
            facts.Dead.Add("a");
            facts.Dead.Add("b");

            Assert.Empty(Update(Plan(null), 10f));
        }

        [Fact]
        public void A_claimed_nuclear_strike_is_kept_while_its_warhead_is_on_the_way()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Claim("p", Task(TaskType.Nuke).Id, 1f);

            Update(Plan(null), 10f);

            Assert.NotNull(Task(TaskType.Nuke));
        }

        [Fact]
        public void Cover_that_shot_down_an_attacker_is_done_when_it_is_no_longer_needed()
        {
            var cap = Plan(null, Op(OperationKind.Cap, "home"));
            Update(cap, 0f);
            Assert.Equal(1, board.Credit("p", RewardKind.AirKill, "jet", new MapPoint(5000f, 0f), 1f, 5f));
            Assert.Empty(Update(cap, 10f));

            var done = Assert.Single(Update(Plan(null), 20f));

            Assert.Equal(TaskState.Done, done.Task.State);
        }

        [Fact]
        public void Cover_that_nobody_needed_goes_quietly()
        {
            Update(Plan(null, Op(OperationKind.Cap, "home")), 0f);
            board.Credit("p", RewardKind.Kill, "tank", new MapPoint(5000f, 0f), 1f, 5f);

            Assert.Empty(Update(Plan(null), 20f));
            Assert.Empty(board.Live);
        }

        [Fact]
        public void A_nuclear_strike_withdrawn_for_safety_fails_and_pays_nobody()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Claim("p", Task(TaskType.Nuke).Id, 1f);
            board.Credit("p", RewardKind.Kill, "a", null, 1f, 5f);
            facts.Dead.Add("a");
            facts.Dead.Add("b");

            var failed = Assert.Single(Update(Withdrawn(), 10f));

            Assert.Equal(TaskState.Failed, failed.Task.State);
            Assert.Empty(failed.Payouts);
        }

        [Fact]
        public void A_nuclear_strike_that_destroyed_its_target_pays_although_withdrawn_in_the_same_plan()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Credit("p", RewardKind.Kill, "a", null, 1f, 5f);
            foreach (var id in new[] { "a", "b" })
            {
                facts.Dead.Add(id);
                facts.Nuked.Add(id);
            }

            var done = Assert.Single(Update(Withdrawn(), 10f));

            Assert.Equal(TaskState.Done, done.Task.State);
            Assert.Equal("p", done.Payouts.Single().Player);
        }

        [Fact]
        public void A_target_nuked_and_then_taken_before_the_next_plan_is_done()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Credit("p", RewardKind.Kill, "a", null, 1f, 5f);
            facts.Dead.Add("a");
            facts.Nuked.Add("a");
            facts.Owners["works"] = "Blue";

            var done = Assert.Single(Update(Plan(null), 10f));

            Assert.Equal(TaskState.Done, done.Task.State);
        }

        private static Plan Withdrawn()
        {
            var plan = Plan(null);
            plan.Decisions.Add(new Decision
            {
                Kind = OperationKind.Nuke, TargetId = "works", Reason = "withdrawn for safety", GivenUp = true
            });
            return plan;
        }

        [Fact]
        public void A_nuclear_strike_on_what_is_now_ours_fails()
        {
            Update(Plan(null, Op(OperationKind.Nuke, "works", "a", "b")), 0f);
            board.Claim("p", Task(TaskType.Nuke).Id, 1f);
            facts.Owners["works"] = "Blue";

            var failed = Assert.Single(Update(Plan(null), 10f));

            Assert.Equal(TaskState.Failed, failed.Task.State);
        }

        [Fact]
        public void Cover_of_a_base_that_was_lost_pays_nobody()
        {
            Update(Plan(null, Op(OperationKind.Cap, "home")), 0f);
            board.Credit("p", RewardKind.AirKill, "jet", new MapPoint(5000f, 0f), 1f, 5f);
            facts.Owners["home"] = "Red";

            var failed = Assert.Single(Update(Plan(null), 20f));

            Assert.Equal(TaskState.Failed, failed.Task.State);
            Assert.Empty(failed.Payouts);
        }

        [Fact]
        public void Jamming_stays_with_the_strike_it_was_done_for()
        {
            Update(Pair(), 0f);
            var strike = Task(TaskType.Strike);
            var sead = Task(TaskType.Sead);
            board.Jammed("jammer", "sam", 25f, 5f);
            var nuke = Op(OperationKind.Nuke, "works", "a", "b");

            // The strike is paused and the same air defence is now over a nuclear target.
            var plan = Plan(null, nuke, Sead("sam", nuke));
            plan.Paused.Add(Op(OperationKind.Strike, "depot"));
            Update(plan, 10f);

            Assert.Equal(strike.Id, sead.Link);
            Assert.Equal(sead.Id, strike.Link);
            var other = board.Live.Single(t => t.Type == TaskType.Sead && t != sead);
            Assert.Equal(Task(TaskType.Nuke).Id, other.Link);
            Assert.Equal(other.Id, Task(TaskType.Nuke).Link);
            facts.Dead.Add("depot");
            var results = Update(Plan(null, nuke), 20f);
            Assert.Equal(
                "jammer", Assert.Single(results, r => r.Task == sead).Payouts.Single().Player);
        }

        [Fact]
        public void A_strike_keeps_the_sead_somebody_is_on_when_another_air_defence_is_chosen()
        {
            Update(Pair(), 0f);
            var sead = Task(TaskType.Sead);
            board.Claim("jammer", sead.Id, 1f);
            var strike = Op(OperationKind.Strike, "depot", "depot");

            Update(Plan(strike, Sead("other", strike)), 10f);

            Assert.Same(sead, Task(TaskType.Sead));
            Assert.Equal(sead.Id, Task(TaskType.Strike).Link);
        }

        [Fact]
        public void The_new_tasks_have_labels_and_the_link_is_sent()
        {
            Update(Pair(), 0f);
            var client = new BoardClient();

            client.Receive(BoardCommands.Execute(board, "p", client.NextArgs, 1f).Message);

            var sead = client.View.Tasks.Single(t => t.Type == TaskType.Sead);
            Assert.Equal(client.View.Tasks.Single(t => t.Type == TaskType.Strike).Id, sead.Link);
            Assert.Equal("SEAD", BoardDisplay.Label(TaskType.Sead));
            Assert.Equal("NUKE", BoardDisplay.Label(TaskType.Nuke));
            Assert.Equal("CAP", BoardDisplay.Label(TaskType.Cap));
        }
    }
}
