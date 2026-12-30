using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    /// <summary>Commander, board and judge together over several ticks, as the host runs them.</summary>
    public class TaskPipelineTests
    {
        private class Facts : IGameFacts
        {
            public readonly HashSet<string> Dead = new HashSet<string>();
            public string Side { get { return "Blue"; } }
            public float Now { get; set; }

            public MemberFact Member(string id)
            {
                return new MemberFact { State = Dead.Contains(id) ? MemberState.Destroyed : MemberState.Alive };
            }

            public string Owner(string siteId) { return null; }
            public float? LookedAt(string siteId) { return null; }
        }

        [Fact]
        public void A_cluster_strike_stays_one_task_when_its_named_target_dies_first()
        {
            var world = new CommanderScenario();
            world.Site("home", "Blue", 0f);
            world.Vehicles(6, 0f);
            world.Enemy("radar", 20000f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Enemy("depot", 20300f, 6000f, strength: 0f, kind: UnitClass.Building);
            world.Destroy("radar", 0.2f);
            world.Destroy("depot", 0.1f);
            var facts = new Facts();
            var board = new TaskBoard(new TaskBoardOptions());
            var judge = new TaskJudge(new JudgeOptions());
            var results = new List<TaskResult>();
            var ids = new HashSet<int>();

            for (var now = 0f; now <= 360f; now += 45f)
            {
                var kill = now == 45f ? "radar" : now == 270f ? "depot" : null;
                if (kill != null)
                {
                    board.Credit(kill == "radar" ? "p" : "q", RewardKind.Kill, kill, null, 5f, now);
                    facts.Dead.Add(kill);
                    world.Contacts.RemoveAll(c => c.Id == kill);
                    world.Goals.RemoveAll(g => g.TargetId == kill);
                }
                facts.Now = now;
                results.AddRange(board.Update(
                    world.Tick(now), now, 4, (id, at) => id, task => judge.Judge(task, facts)));
                ids.UnionWith(board.Live.Where(t => t.Type == TaskType.Strike).Select(t => t.Id));
            }

            var result = Assert.Single(results, r => r.Task.Type == TaskType.Strike);
            Assert.Equal(TaskState.Done, result.Task.State);
            Assert.Equal(new[] { "p", "q" }, result.Payouts.Select(p => p.Player));
            Assert.Single(ids);
        }
    }
}
