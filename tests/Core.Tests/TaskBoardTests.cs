using System;
using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class TaskBoardTests
    {
        private readonly TaskBoard board = new TaskBoard(new TaskBoardOptions());
        private readonly Dictionary<string, TaskVerdict> verdicts = new Dictionary<string, TaskVerdict>();

        private static Operation Op(OperationKind kind, string target, float value = 0.5f)
        {
            return new Operation
            {
                Kind = kind, TargetId = target, Position = new MapPoint(100f, 200f),
                Score = new Score { Value = value }
            };
        }

        private static Plan PlanOf(params Operation[] operations)
        {
            return new Plan { Stance = Stance.Attack, Operations = operations.ToList() };
        }

        private List<TaskResult> Update(Plan plan, float now = 0f, int players = 1)
        {
            return board.Update(plan, now, players, (id, at) => "name of " + id, task =>
            {
                TaskVerdict verdict;
                return verdicts.TryGetValue(task.TargetId, out verdict) ? verdict : TaskVerdict.Unmet;
            });
        }

        private BoardTask Task(string target)
        {
            return board.Live.Single(t => t.TargetId == target);
        }

        [Fact]
        public void Operations_become_tasks_with_their_display_values()
        {
            var operation = Op(OperationKind.SuppressAirDefence, "sam");
            operation.Recipe = new[] { Phase.Gather, Phase.Strike };
            operation.Phase = Phase.Strike;
            operation.Units = new List<string> { "a", "b" };
            operation.UnitsNeeded = 5;
            Update(PlanOf(operation, Op(OperationKind.Interdict, "depot")), 10f);

            var task = Task("sam");
            Assert.Equal(TaskType.Dead, task.Type);
            Assert.Equal(TaskType.Strike, Task("depot").Type);
            Assert.Equal("name of sam", task.Name);
            Assert.Equal(100f, task.Position.X);
            Assert.Equal(TaskState.Open, task.State);
            Assert.Equal(2, task.PhaseStep);
            Assert.Equal(2, task.PhaseCount);
            Assert.Equal(2, task.Assigned);
            Assert.Equal(5, task.Needed);
            Assert.Equal(10f, task.Since);
            Assert.Equal(Stance.Attack, board.Stance);
        }

        [Fact]
        public void A_task_keeps_its_id_while_its_operation_lasts_and_ids_are_not_reused()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a")));
            var first = Task("a").Id;
            Update(PlanOf(Op(OperationKind.Capture, "a")), 30f);
            Assert.Equal(first, Task("a").Id);

            Assert.Empty(Update(PlanOf(), 60f));
            Assert.Empty(board.Live);
            Update(PlanOf(Op(OperationKind.Capture, "a")), 90f);
            Assert.NotEqual(first, Task("a").Id);
        }

        [Fact]
        public void A_vanished_operation_whose_goal_is_met_is_done_and_lingers()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a")));
            verdicts["a"] = TaskVerdict.Done;

            var result = Assert.Single(Update(PlanOf(), 30f));
            Assert.Equal(TaskState.Done, result.Task.State);
            Assert.Empty(result.Payouts);
            Assert.Empty(board.Live);
            Assert.Equal(TaskState.Done, Assert.Single(board.View("p").Tasks).State);

            Update(PlanOf(), 100f);
            Assert.Empty(board.View("p").Tasks);
        }

        [Fact]
        public void A_waiting_task_outlives_its_operation()
        {
            Update(PlanOf(Op(OperationKind.Defend, "a")));
            verdicts["a"] = TaskVerdict.Waiting;
            Assert.Empty(Update(PlanOf(), 30f));
            Assert.Single(board.Live);
            verdicts["a"] = TaskVerdict.Done;
            Assert.Single(Update(PlanOf(), 150f));
        }

        [Fact]
        public void A_closed_task_is_not_reopened_while_its_operation_stays()
        {
            var plan = PlanOf(Op(OperationKind.Defend, "a"));
            Update(plan);
            verdicts["a"] = TaskVerdict.Failed;
            Assert.Equal(TaskState.Failed, Assert.Single(Update(plan, 30f)).Task.State);
            Assert.Empty(Update(plan, 60f));
            Assert.Empty(board.Live);

            verdicts.Clear();
            Update(PlanOf(), 90f);
            Update(plan, 120f);
            Assert.Single(board.Live);
        }

        [Fact]
        public void A_fresh_need_reopens_a_closed_key_as_a_new_task()
        {
            var plan = PlanOf(Op(OperationKind.Defend, "a"));
            Update(plan);
            var first = Task("a").Id;
            verdicts["a"] = TaskVerdict.Done;
            Update(plan, 30f);
            Assert.Empty(Update(plan, 60f));
            Assert.Empty(board.Live);

            verdicts["a"] = TaskVerdict.Waiting;
            Assert.Empty(Update(plan, 90f));
            Assert.NotEqual(first, Task("a").Id);
        }

        [Fact]
        public void Unmanned_needs_are_tasks_and_paused_ones_only_keep_theirs()
        {
            var plan = PlanOf();
            plan.Unmanned.Add(Op(OperationKind.Defend, "a"));
            plan.Paused.Add(Op(OperationKind.Capture, "never"));
            Update(plan);
            Assert.Equal("a", Assert.Single(board.Live).TargetId);
        }

        [Fact]
        public void Claiming_again_does_not_put_off_the_expiry()
        {
            var plan = PlanOf(Op(OperationKind.Capture, "a"));
            Update(plan);
            var id = Task("a").Id;
            board.Claim("x", id, 0f);
            board.Claim("y", id, 0f);
            Assert.True(board.Claim("x", id, 500f));
            board.Unclaim("y", id);
            Assert.True(board.Claim("y", id, 500f));
            Update(plan, 601f);
            Assert.Empty(Task("a").Claimants);

            // Once it has lapsed a claim is a new one.
            board.Claim("x", id, 700f);
            Update(plan, 1299f);
            Assert.Single(Task("a").Claimants);

            // Held past its time with no tick in between, it is still the old one.
            board.Claim("x", id, 1400f);
            Update(plan, 1401f);
            Assert.Empty(Task("a").Claimants);
        }

        /// <summary>A side with a base to take that it has looked at, and a claimed, worked-on task.</summary>
        private BoardTask Attacking(out CommanderScenario world, Func<BoardTask, TaskVerdict> judge = null)
        {
            world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Vehicles(6, 0f);
            world.Capture("near", 0.5f);
            world.Look("near");
            Follow(world, 0f, judge);
            var task = board.Live.Single(t => t.Type == TaskType.Capture);
            board.Claim("p", task.Id, 1f);
            board.Contribute("p", task.Id, 5f, 2f);
            return task;
        }

        private List<TaskResult> Follow(
            CommanderScenario world, float now, Func<BoardTask, TaskVerdict> judge = null)
        {
            return board.Update(world.Tick(now), now, 1, (id, at) => id, judge);
        }

        private static List<Contact> Raid(CommanderScenario world, float now)
        {
            world.EnemyCapture("home", 1f);
            return Enumerable.Range(0, 6).Select(i => world.Enemy("t" + i, 4000f, lastSeen: now)).ToList();
        }

        [Fact]
        public void A_suspended_attack_keeps_its_task()
        {
            CommanderScenario world;
            var task = Attacking(out world);
            var raiders = Raid(world, 45f);
            Follow(world, 45f);
            Assert.Same(task, board.Live.Single(t => t.Type == TaskType.Capture));
            raiders.ForEach(r => world.Contacts.Remove(r));
            Follow(world, 90f);
            Follow(world, 225f);
            Assert.Same(task, board.Live.Single(t => t.Type == TaskType.Capture));
            Assert.Equal(new[] { "p" }, task.Claimants);
        }

        [Fact]
        public void A_suspended_task_can_still_be_done()
        {
            CommanderScenario world = null;
            Func<BoardTask, TaskVerdict> judge = t => t.Type == TaskType.Capture
                && world.Sites.Single(s => s.Id == t.TargetId).Owner == "Blue" ? TaskVerdict.Done : TaskVerdict.Unmet;
            var task = Attacking(out world, judge);
            Raid(world, 45f);
            Follow(world, 45f, judge);
            world.Sites.Single(s => s.Id == "near").Owner = "Blue";

            var result = Assert.Single(Follow(world, 90f, judge), r => r.Task == task);
            Assert.Equal(TaskState.Done, task.State);
            Assert.Equal("p", Assert.Single(result.Payouts).Player);
        }

        [Fact]
        public void An_attack_waiting_for_a_DEAD_keeps_its_task_and_so_does_the_DEAD()
        {
            CommanderScenario world;
            var task = Attacking(out world);
            var sam = world.Enemy("sam", 20000f, 6000f, strength: 0f, airRange: 10000f, lastSeen: 45f);
            Follow(world, 45f);
            var dead = board.Live.Single(t => t.Type == TaskType.Dead);
            Assert.Same(task, board.Live.Single(t => t.Type == TaskType.Capture));
            board.Claim("q", dead.Id, 46f);

            // The attack goes in under it: the site is still there to be destroyed.
            world.Options.MaxSuppressSeconds = 0f;
            sam.LastSeen = 500f;
            Follow(world, 500f);
            Assert.Same(dead, board.Live.Single(t => t.Type == TaskType.Dead));
            Assert.Same(task, board.Live.Single(t => t.Type == TaskType.Capture));

            world.Contacts.Remove(sam);
            // Long enough for the side to forget it.
            Follow(world, 100000f);
            Assert.DoesNotContain(board.Live, t => t.Type == TaskType.Dead);
        }

        [Fact]
        public void Every_support_need_keeps_its_task()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Vehicles(2, 0f);
            var urgencies = new[] { 0.6f, 0.4f, 0.2f };
            for (var i = 0; i < 3; i++)
            {
                world.Needs.Add(new SupportNeed
                {
                    Kind = OperationKind.Rearm, TargetId = "n" + i, Urgency = urgencies[i]
                });
            }
            Follow(world, 0f);
            var task = Task("n1");
            world.Needs[2].Urgency = 0.6f;
            Follow(world, 45f);
            Assert.Same(task, Task("n1"));
            Assert.Equal(3, board.Live.Count(t => t.Type == TaskType.Rearm));
        }

        [Theory]
        [InlineData(false, TaskType.Recon)]
        [InlineData(true, TaskType.Rearm)]
        public void Supply_jobs_can_be_listed_ahead_of_the_rest(bool supportFirst, TaskType first)
        {
            var world = new CommanderScenario();
            world.Options.SupportFirst = supportFirst;
            world.Site("home", "Blue", 0f);
            world.Site("near", "Red", 20000f);
            world.Capture("near", 0.5f);
            world.Vehicles(2, 0f);
            world.Needs.Add(new SupportNeed { Kind = OperationKind.Rearm, TargetId = "n0", Urgency = 0.5f });

            Follow(world, 0f);

            Assert.Equal(first, board.View(null).Tasks[0].Type);
        }

        [Fact]
        public void A_defence_with_no_free_vehicle_is_still_a_task()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Vehicles(3, 0f);
            world.EnemyCapture("home", 1f);
            var enemies = new List<Contact> { world.Enemy("t0", 4000f), world.Enemy("t1", 4000f) };
            Follow(world, 0f);
            var task = board.Live.Single(t => t.Type == TaskType.Defend);

            world.Units.Clear();
            enemies.ForEach(e => e.LastSeen = 45f);
            Follow(world, 45f);
            Assert.Same(task, board.Live.Single(t => t.Type == TaskType.Defend));
            Assert.Equal(0, task.Assigned);

            // And one that never had vehicles is put up too.
            var other = new TaskBoard(new TaskBoardOptions());
            other.Update(world.Tick(90f), 90f, 1, (id, at) => id, null);
            Assert.Contains(other.Live, t => t.Type == TaskType.Defend && t.TargetId == "home");
        }

        [Fact]
        public void An_operation_given_up_fails_its_task()
        {
            Update(PlanOf(Op(OperationKind.SuppressAirDefence, "sam")));
            var plan = PlanOf();
            plan.Decisions.Add(new Decision
            {
                Kind = OperationKind.SuppressAirDefence, TargetId = "sam", GivenUp = true
            });
            Assert.Equal(TaskState.Failed, Assert.Single(Update(plan, 30f)).Task.State);
        }

        [Fact]
        public void The_planner_marks_only_the_moment_of_giving_up()
        {
            var world = new CommanderScenario();
            world.Site("base", "Red", 3000f);
            world.Vehicles(5, 0f);
            world.Capture("base", 1f);
            world.Look("base");
            world.Options.MaxAttackSeconds = 100f;

            Assert.DoesNotContain(world.Tick(0f).Decisions, d => d.GivenUp);
            var given = world.Tick(2000f).Decisions.Single(d => d.GivenUp);
            Assert.Equal("base", given.TargetId);
            Assert.DoesNotContain(world.Tick(2030f).Decisions, d => d.GivenUp);
        }

        [Fact]
        public void The_reward_follows_type_and_goal_value()
        {
            var options = new TaskBoardOptions();
            options.Rewards[TaskType.Capture] = 10f;
            var other = new TaskBoard(options);
            other.Update(PlanOf(
                Op(OperationKind.Capture, "a", 1f), Op(OperationKind.Capture, "b", 0f),
                Op(OperationKind.Capture, "c", float.NaN)), 0f, 1, (id, at) => id, null);
            Assert.Equal(new[] { 15f, 5f, 5f }, other.Live.Select(t => t.Reward));
        }

        [Fact]
        public void The_bonus_is_shared_by_weight_among_contributors()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a", 0.5f)));
            var id = Task("a").Id;
            board.Claim("idle", id, 0f);
            board.Contribute("x", id, 1f, 1f);
            board.Contribute("y", id, 2f, 2f);
            board.Contribute("y", id, 1f, 3f);
            board.Contribute("z", id, -1f, 3f);
            board.Contribute("z", id, float.NaN, 3f);
            verdicts["a"] = TaskVerdict.Done;

            var result = Assert.Single(Update(PlanOf(), 30f));
            Assert.Equal(new[] { "x", "y" }, result.Payouts.Select(p => p.Player));
            Assert.Equal(0.75f, result.Payouts[0].Amount, 3);
            Assert.Equal(2.25f, result.Payouts[1].Amount, 3);
        }

        [Fact]
        public void Without_contributors_the_claimants_share_and_without_those_nobody()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a", 0.5f)));
            var id = Task("a").Id;
            board.Claim("x", id, 0f);
            board.Claim("y", id, 0f);
            board.Claim("dead", id, 0f);
            foreach (var player in new[] { "x", "y", "dead" })
                board.Presence(player, new MapPoint(100f, 200f), 0f);
            board.Release("dead");
            verdicts["a"] = TaskVerdict.Done;

            var result = Assert.Single(Update(PlanOf(), 30f));
            Assert.Equal(new[] { "x", "y" }, result.Payouts.Select(p => p.Player));
            Assert.All(result.Payouts, p => Assert.Equal(1.5f, p.Amount, 3));
        }

        [Fact]
        public void Death_drops_claims_only_and_leaving_drops_contributions_too()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a", 0.5f)));
            var id = Task("a").Id;
            board.Contribute("died", id, 1f, 0f);
            board.Contribute("left", id, 1f, 0f);
            board.Claim("died", id, 0f);
            board.Claim("left", id, 0f);
            board.Release("died");
            board.Leave("left");
            Assert.Empty(Task("a").Claimants);
            Assert.Equal(TaskState.Open, Task("a").State);
            verdicts["a"] = TaskVerdict.Done;
            Assert.Equal("died", Assert.Single(Assert.Single(Update(PlanOf(), 30f)).Payouts).Player);
        }

        [Fact]
        public void A_claim_expires_after_ten_minutes_without_contribution()
        {
            var plan = PlanOf(Op(OperationKind.Capture, "a"));
            Update(plan);
            var id = Task("a").Id;
            Assert.True(board.Claim("x", id, 0f));
            Assert.True(board.Claim("y", id, 0f));
            Assert.Equal(TaskState.Claimed, Task("a").State);
            board.Contribute("y", id, 1f, 500f);

            Update(plan, 599f);
            Assert.Equal(2, Task("a").Claimants.Count);
            Update(plan, 601f);
            Assert.Equal(new[] { "y" }, Task("a").Claimants);
            Update(plan, 1101f);
            Assert.Empty(Task("a").Claimants);
        }

        [Fact]
        public void Claims_need_a_player_and_a_listed_task()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a")));
            var id = Task("a").Id;
            Assert.False(board.Claim(null, id, 0f));
            Assert.False(board.Claim("", id, 0f));
            Assert.False(board.Claim("x", id + 100, 0f));
            Assert.False(board.Unclaim("x", id));
            Assert.True(board.Claim("x", id, 0f));
            Assert.True(board.Unclaim("x", id));
            board.Contribute(null, id, 1f, 0f);
            board.Release(null);
            board.Leave(null);
        }

        [Fact]
        public void Listing_is_paced_by_players_with_some_variety()
        {
            var plan = PlanOf(
                Op(OperationKind.Defend, "d1"), Op(OperationKind.Defend, "d2"), Op(OperationKind.Defend, "d3"),
                Op(OperationKind.Defend, "d4"), Op(OperationKind.Defend, "d5"), Op(OperationKind.Capture, "c"),
                Op(OperationKind.Recon, "r"), Op(OperationKind.Rearm, "s"));
            Update(plan, 0f, 1);
            Assert.Equal(new[] { "d1", "c", "r", "s" }, Listed());
            Assert.Equal(8, board.Live.Count);
            Update(plan, 30f, 3);
            Assert.Equal(new[] { "d1", "d2", "d3", "c", "r", "s" }, Listed());
            Assert.False(board.Claim("x", Task("d5").Id, 30f));
        }

        [Fact]
        public void Claimed_tasks_stay_listed()
        {
            var plan = PlanOf(
                Op(OperationKind.Defend, "d1"), Op(OperationKind.Defend, "d2"), Op(OperationKind.Defend, "d3"));
            Update(plan, 0f, 0);
            foreach (var task in board.Live.ToList())
                Assert.True(board.Claim("x", task.Id, 0f));
            var more = PlanOf(new[] { Op(OperationKind.Capture, "c") }.Concat(plan.Operations).ToArray());
            Update(more, 30f, 0);
            Assert.Equal(new[] { "d1", "d2", "d3" }, Listed());
        }

        private string[] Listed()
        {
            return board.View("x").Tasks.Select(t => t.TargetId).ToArray();
        }

        [Fact]
        public void The_view_says_who_claimed()
        {
            Update(PlanOf(Op(OperationKind.Capture, "a")));
            board.Claim("x", Task("a").Id, 0f);
            var mine = Assert.Single(board.View("x").Tasks);
            var other = Assert.Single(board.View("y").Tasks);
            Assert.True(mine.Mine);
            Assert.False(other.Mine);
            Assert.Equal(1, other.Claims);
        }

        [Fact]
        public void The_revision_changes_only_when_the_board_does()
        {
            var plan = PlanOf(Op(OperationKind.Capture, "a"));
            Update(plan);
            var revision = board.Revision;
            Assert.True(revision > 0);
            Update(plan, 30f);
            Assert.Equal(revision, board.Revision);

            var id = Task("a").Id;
            board.Claim("x", id, 30f);
            Assert.NotEqual(revision, board.Revision);
            revision = board.Revision;
            board.Unclaim("x", id);
            board.Claim("y", id, 30f);
            Assert.True(board.Revision > revision);
        }
    }
}
