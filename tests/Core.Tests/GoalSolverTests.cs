using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class GoalSolverTests
    {
        private const string Us = "Boscali";
        private const string Them = "Primeva";

        private static ObjectiveNode Node(
            string id, ObjectiveKind kind, string faction = Us, NodeStatus status = NodeStatus.Running,
            CompleteMode mode = CompleteMode.All, float share = 0f, params string[] targets)
        {
            return new ObjectiveNode
            {
                Id = id,
                Kind = kind,
                Faction = faction,
                Status = status,
                Mode = mode,
                Share = share,
                Targets = targets.Select(t => new MissionTarget { Id = t }).ToList()
            };
        }

        private static List<MissionLink> To(params string[] ids)
        {
            return ids.Select(i => new MissionLink { Id = i }).ToList();
        }

        private static ObjectiveNode Victory(string id = "win", string faction = Us)
        {
            var node = Node(id, ObjectiveKind.Wait, faction, NodeStatus.NotStarted);
            node.Ends = EndKind.Victory;
            return node;
        }

        private static List<Goal> Solve(params ObjectiveNode[] nodes)
        {
            return GoalSolver.For(new MissionGraph { Nodes = nodes.ToList() }, Us);
        }

        private static Goal Of(List<Goal> goals, string target)
        {
            return goals.Single(g => g.TargetId == target);
        }

        [Fact]
        public void SoleTargetThatWinsIsTheMostValuable()
        {
            var capital = Node("capital", ObjectiveKind.Capture, mode: CompleteMode.Any, targets: "Pathara");
            capital.Starts = To("win");

            var goal = Assert.Single(Solve(capital, Victory()));

            Assert.Equal(GoalKind.Capture, goal.Kind);
            Assert.Equal("capital", goal.ObjectiveId);
            Assert.Equal(1f, goal.Value);
            Assert.Equal(1, goal.Steps);
            Assert.False(goal.Uncertain);
        }

        [Fact]
        public void MoreStepsToVictoryIsWorthLess()
        {
            var near = Node("near", ObjectiveKind.Destroy, targets: "a");
            near.Starts = To("win");
            var far = Node("far", ObjectiveKind.Destroy, targets: "b");
            far.Starts = To("next");
            var next = Node("next", ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: "c");
            next.Starts = To("win");

            var goals = Solve(near, far, next, Victory());

            Assert.Equal(2, Of(goals, "b").Steps);
            Assert.True(Of(goals, "a").Value > Of(goals, "b").Value);
            // Not running yet, so not something to do now.
            Assert.DoesNotContain(goals, g => g.TargetId == "c");
        }

        [Fact]
        public void OneOfSeveralIsWorthLessThanASoleRequirement()
        {
            var sole = Node("sole", ObjectiveKind.Destroy, targets: "a");
            sole.Starts = To("win");
            var any = Node("any", ObjectiveKind.Destroy, mode: CompleteMode.Any, targets: new[] { "b", "c" });
            any.Starts = To("win");

            var goals = Solve(sole, any, Victory());

            Assert.True(Of(goals, "a").Value > Of(goals, "b").Value);
        }

        [Fact]
        public void TargetsAlreadyDoneReduceWhatIsLeftAndAreNotGoals()
        {
            var most = Node("most", ObjectiveKind.Capture, mode: CompleteMode.Some, share: 0.75f,
                targets: new[] { "a", "b", "c", "d" });
            most.Targets[0].Done = true;
            most.Targets[1].Done = true;
            most.Starts = To("win");

            var goals = Solve(most, Victory());

            Assert.Equal(new[] { "c", "d" }, goals.Select(g => g.TargetId).OrderBy(x => x));
            Assert.All(goals, g => Assert.Equal(1, g.Steps));
        }

        [Fact]
        public void TargetPositionsAreCarriedOver()
        {
            var node = Node("n", ObjectiveKind.Destroy, targets: "a");
            node.Targets[0].Position = new MapPoint(3f, 4f);
            node.Starts = To("win");

            Assert.Equal(4f, Solve(node, Victory())[0].Position.Value.Z);
        }

        [Fact]
        public void CompleteObjectivesAreNotWalked()
        {
            var done = Node("done", ObjectiveKind.Destroy, status: NodeStatus.Complete, targets: "a");
            done.Starts = To("win");

            Assert.Empty(Solve(done, Victory()));
        }

        [Fact]
        public void StartingAnObjectiveThatAlreadyRunsDoesNotAdvanceIt()
        {
            var feeder = Node("feeder", ObjectiveKind.Destroy, targets: "a");
            feeder.Starts = To("running");
            var running = Node("running", ObjectiveKind.Destroy, targets: "b");
            running.Starts = To("win");

            var goals = Solve(feeder, running, Victory());

            Assert.Equal("b", Assert.Single(goals).TargetId);
        }

        [Fact]
        public void CountingTowardsAnotherObjectiveAdvancesItsPath()
        {
            var one = Node("one", ObjectiveKind.Destroy, targets: "a");
            var two = Node("two", ObjectiveKind.Destroy, targets: "b");
            var both = Node("both", ObjectiveKind.CompleteOther, status: NodeStatus.NotStarted,
                targets: new[] { "one", "two" });
            one.Starts = To("both");
            both.Starts = To("win");

            var goals = Solve(one, two, both, Victory());

            Assert.Equal(new[] { "a", "b" }, goals.Select(g => g.TargetId).OrderBy(x => x));
            Assert.All(goals, g => Assert.Equal(2, g.Steps));
        }

        [Fact]
        public void AStoppedObjectiveCountsForTheCounter()
        {
            var capture = Node("capture", ObjectiveKind.Capture, targets: "Base");
            capture.Stops = To("factories");
            var factories = Node("factories", ObjectiveKind.Destroy, targets: new[] { "a", "b", "c" });
            var counter = Node("counter", ObjectiveKind.CompleteOther, targets: "factories");
            counter.Starts = To("win");

            var goals = Solve(capture, factories, counter, Victory());

            Assert.Equal(1, Of(goals, "Base").Steps);
            Assert.Equal(3, Of(goals, "a").Steps);
        }

        [Fact]
        public void CompletingAnotherObjectiveIsAShortcut()
        {
            var factories = Node("factories", ObjectiveKind.Destroy, targets: new[] { "a", "b", "c" });
            factories.Starts = To("win");
            var capture = Node("capture", ObjectiveKind.Capture, targets: "Spaceport");
            capture.Completes = To("factories");

            var goals = Solve(factories, capture, Victory());

            Assert.Equal(1, Of(goals, "Spaceport").Steps);
            Assert.True(Of(goals, "Spaceport").Value > Of(goals, "a").Value);
        }

        [Fact]
        public void HigherTiersOfTheSameTargetsOnlyCostTheDifference()
        {
            var units = new[] { "a", "b", "c", "d" };
            var first = Node("first", ObjectiveKind.Destroy, mode: CompleteMode.Some, share: 0.25f, targets: units);
            first.Starts = To("second");
            var second = Node("second", ObjectiveKind.Destroy, status: NodeStatus.NotStarted,
                mode: CompleteMode.Some, share: 0.5f, targets: units);
            second.Starts = To("win");

            Assert.All(Solve(first, second, Victory()), g => Assert.Equal(2, g.Steps));
        }

        [Fact]
        public void CyclesEnd()
        {
            var a = Node("a", ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: "x");
            a.Starts = To("b");
            a.Completes = To("b");
            var b = Node("b", ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: "y");
            b.Starts = To("a");
            b.Completes = To("a");
            var c = Node("c", ObjectiveKind.Destroy, targets: "z");
            c.Starts = To("a");
            var loop = Node("loop", ObjectiveKind.CompleteOther, targets: "loop");

            Assert.Empty(Solve(a, b, c, loop, Victory()));

            b.Starts = To("a", "win");
            Assert.Equal("z", Assert.Single(Solve(a, b, c, loop, Victory())).TargetId);
        }

        [Fact]
        public void ARandomLinkMakesThePathUncertain()
        {
            var node = Node("n", ObjectiveKind.Destroy, targets: "a");
            node.Starts = new List<MissionLink> { new MissionLink { Id = "win", Random = true } };

            Assert.True(Solve(node, Victory())[0].Uncertain);
        }

        [Fact]
        public void ASurePathBeatsAnEquallyShortRandomOne()
        {
            var node = Node("n", ObjectiveKind.Destroy, targets: "a");
            node.Starts = new List<MissionLink>
            {
                new MissionLink { Id = "win", Random = true },
                new MissionLink { Id = "other" }
            };

            Assert.False(Solve(node, Victory(), Victory("other"))[0].Uncertain);
        }

        [Fact]
        public void AnUnknownObjectiveOnThePathMakesItUncertain()
        {
            var node = Node("n", ObjectiveKind.Destroy, targets: "a");
            node.Starts = To("odd");
            var odd = Node("odd", ObjectiveKind.Unknown, status: NodeStatus.NotStarted);
            odd.Starts = To("win");

            var goal = Assert.Single(Solve(node, odd, Victory()));

            Assert.True(goal.Uncertain);
            Assert.Equal(2, goal.Steps);
        }

        [Fact]
        public void UnspawnedTargetsAreNotGoals()
        {
            var any = Node("any", ObjectiveKind.Destroy, mode: CompleteMode.Any, targets: new[] { "a", "b" });
            any.Targets[1].Missing = true;
            any.Starts = To("win");

            var goal = Assert.Single(Solve(any, Victory()));

            Assert.Equal("a", goal.TargetId);
            Assert.True(goal.Uncertain);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnlyTargetsThatWillNeverSpawnBlockARunningObjective(bool omitted)
        {
            var all = Node("all", ObjectiveKind.Destroy, targets: new[] { "a", "b" });
            all.Targets[1].Missing = true;
            all.Targets[1].Omitted = omitted;
            all.Starts = To("win");

            var goals = Solve(all, Victory());

            if (omitted)
            {
                Assert.Empty(goals);
                return;
            }
            var goal = Assert.Single(goals);
            Assert.Equal("a", goal.TargetId);
            Assert.Equal(2, goal.Steps);
            Assert.True(goal.Uncertain);
        }

        // The outcome that starts the second phase is the one that spawns its targets.
        private static List<Goal> TwoPhases(bool omitted)
        {
            var first = Node("first", ObjectiveKind.Destroy, targets: "x");
            first.Starts = To("second");
            var second = Node("second", ObjectiveKind.Destroy, status: NodeStatus.NotStarted,
                targets: new[] { "w1", "w2" });
            foreach (var target in second.Targets)
            {
                target.Missing = true;
                target.Omitted = omitted;
            }
            second.Starts = To("win");
            return Solve(first, second, Victory());
        }

        [Fact]
        public void TargetsThatSpawnWithALaterPhaseKeepThePath()
        {
            var goal = Assert.Single(TwoPhases(omitted: false));

            Assert.Equal("x", goal.TargetId);
            Assert.Equal(3, goal.Steps);
            Assert.True(goal.Uncertain);
        }

        [Fact]
        public void TargetsThatWillNeverSpawnBlockThePath()
        {
            Assert.Empty(TwoPhases(omitted: true));
        }

        [Theory]
        [InlineData(ObjectiveKind.Wait)]
        [InlineData(ObjectiveKind.None)]
        [InlineData(ObjectiveKind.CompleteOther)]
        public void EnemyObjectivesThatCompleteOnTheirOwnAreWalked(ObjectiveKind kind)
        {
            var capture = Node("capture", ObjectiveKind.Capture, targets: "Capital");
            capture.Starts = To("lost");
            var lost = Node("lost", kind, Them, NodeStatus.NotStarted,
                targets: kind == ObjectiveKind.CompleteOther ? new[] { "capture" } : new string[0]);
            lost.Ends = EndKind.Defeat;

            Assert.Equal("Capital", Assert.Single(Solve(capture, lost)).TargetId);
        }

        // Destroy x and z both count for a counter that only destroying y starts.
        private static List<Goal> CounterStartedElsewhere(bool started)
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            var b = Node("b", ObjectiveKind.Destroy, targets: "z");
            var p = Node("p", ObjectiveKind.Destroy, targets: "y");
            if (started)
                p.Starts = To("counter");
            var counter = Node("counter", ObjectiveKind.CompleteOther, status: NodeStatus.NotStarted,
                mode: CompleteMode.Any, targets: new[] { "a", "b" });
            counter.Starts = To("win");
            return Solve(a, b, p, counter, Victory());
        }

        [Fact]
        public void CountingCostsStartingTheCounter()
        {
            var goals = CounterStartedElsewhere(started: true);

            Assert.Equal(2, Of(goals, "x").Steps);
            Assert.Equal(2, Of(goals, "z").Steps);
            Assert.Equal(2, Of(goals, "y").Steps);
        }

        [Fact]
        public void ACounterThatNothingStartsIsNoPath()
        {
            Assert.Empty(CounterStartedElsewhere(started: false));
        }

        [Fact]
        public void TheObjectiveThatStartsTheCounterIsNotCountedTwice()
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            var b = Node("b", ObjectiveKind.Destroy, targets: "z");
            b.Starts = To("counter");
            var counter = Node("counter", ObjectiveKind.CompleteOther, status: NodeStatus.NotStarted,
                targets: new[] { "a", "b" });
            counter.Starts = To("win");

            Assert.All(Solve(a, b, counter, Victory()), g => Assert.Equal(2, g.Steps));
        }

        [Fact]
        public void StoppingTheOtherHalfOfACounterWinsOutright()
        {
            var a = Node("a", ObjectiveKind.Capture, targets: "Base");
            a.Stops = To("b");
            var b = Node("b", ObjectiveKind.Destroy, targets: new[] { "x", "y", "z" });
            var counter = Node("counter", ObjectiveKind.CompleteOther, targets: new[] { "a", "b" });
            counter.Starts = To("win");

            var goals = Solve(a, b, counter, Victory());

            Assert.Equal(1, Of(goals, "Base").Steps);
            Assert.Equal(4, Of(goals, "x").Steps);
        }

        [Fact]
        public void StoppingAnObjectiveThatIsAlreadyCompleteCountsNothing()
        {
            var a = Node("a", ObjectiveKind.Capture, targets: "Base");
            a.Stops = To("b");
            var b = Node("b", ObjectiveKind.Destroy, status: NodeStatus.Complete, targets: "x");
            var e = Node("e", ObjectiveKind.Destroy, targets: "plant");
            var counter = Node("counter", ObjectiveKind.CompleteOther, targets: new[] { "b", "e" });
            counter.Starts = To("win");

            Assert.Equal("plant", Assert.Single(Solve(a, b, e, counter, Victory())).TargetId);
        }

        [Fact]
        public void ARandomStopMakesThePathUncertain()
        {
            var a = Node("a", ObjectiveKind.Capture, targets: "Base");
            a.Stops = new List<MissionLink> { new MissionLink { Id = "b", Random = true } };
            var b = Node("b", ObjectiveKind.Destroy, targets: new[] { "x", "y" });
            var counter = Node("counter", ObjectiveKind.CompleteOther, targets: "b");
            counter.Starts = To("win");

            var goals = Solve(a, b, counter, Victory());

            Assert.True(Of(goals, "Base").Uncertain);
            Assert.False(Of(goals, "x").Uncertain);
        }

        [Theory]
        [InlineData(ObjectiveKind.Capture)]
        [InlineData(ObjectiveKind.Spot)]
        [InlineData(ObjectiveKind.Reach)]
        [InlineData(ObjectiveKind.Score)]
        public void ObjectivesThatNeedAFactionNeverCompleteWithoutOne(ObjectiveKind kind)
        {
            var node = Node("n", kind, "", targets: "a");
            node.Starts = To("win");
            var feeder = Node("feeder", ObjectiveKind.Destroy, targets: "b");
            node.Status = NodeStatus.NotStarted;
            feeder.Starts = To("n");

            Assert.Empty(Solve(node, feeder, Victory()));
        }

        [Fact]
        public void OurOwnUnitsAreNotGoals()
        {
            // The enemy's objective to destroy our HQ starts our last stand.
            var theirs = Node("theirs", ObjectiveKind.Destroy, Them, targets: "OurHQ");
            theirs.Targets[0].Owner = Us;
            theirs.Starts = To("last");
            var last = Node("last", ObjectiveKind.Capture, status: NodeStatus.NotStarted, targets: "Base");
            last.Starts = To("win");

            Assert.Empty(Solve(theirs, last, Victory()));
        }

        [Fact]
        public void OurOwnUnitsAreLeftOutOfAMixedObjective()
        {
            var any = Node("any", ObjectiveKind.Destroy, mode: CompleteMode.Any, targets: new[] { "ours", "theirs" });
            any.Targets[0].Owner = Us;
            any.Targets[1].Owner = Them;
            any.Starts = To("win");

            Assert.Equal("theirs", Assert.Single(Solve(any, Victory())).TargetId);
        }

        [Fact]
        public void ALaterTargetCountsButIsNotAGoalYet()
        {
            var route = Node("route", ObjectiveKind.Reach, targets: new[] { "p1", "p2" });
            route.Targets[1].Later = true;
            route.Starts = To("win");

            var goal = Assert.Single(Solve(route, Victory()));

            Assert.Equal("p1", goal.TargetId);
            Assert.Equal(2, goal.Steps);
        }

        // Destroyed early still counts when its turn comes, and one strike can take several.
        [Fact]
        public void EveryTargetLeftToDestroyIsAGoalEvenWhenCountedInOrder()
        {
            var row = Node("row", ObjectiveKind.Destroy, targets: new[] { "a", "b" });
            row.Targets[1].Later = true;
            row.Starts = To("win");

            Assert.Equal(new[] { "a", "b" }, Solve(row, Victory()).Select(g => g.TargetId));
        }

        private static List<MissionTarget> Remaining(bool inOrder, params string[] remaining)
        {
            var targets = new[] { "a", "b", "c" }.Select(t => new MissionTarget { Id = t }).ToList();
            targets[0].Missing = true;
            targets[0].Omitted = true;
            TargetRules.MarkRemaining(targets, remaining, inOrder);
            return targets;
        }

        [Fact]
        public void WhatTheGameNoLongerListsIsDoneEvenIfItIsGone()
        {
            var targets = Remaining(false, "b", "c");

            Assert.Equal(new[] { true, false, false }, targets.Select(t => t.Done));
            Assert.False(targets[0].Missing);
            Assert.False(targets[0].Omitted);
            Assert.DoesNotContain(targets, t => t.Later);
        }

        [Fact]
        public void InOrderTheOnesBeforeTheCurrentAreDoneAndTheRestAreLater()
        {
            var targets = Remaining(true, "b");

            Assert.Equal(new[] { true, false, false }, targets.Select(t => t.Done));
            Assert.Equal(new[] { false, false, true }, targets.Select(t => t.Later));
        }

        [Fact]
        public void DestroyingWhatDefeatsTheEnemyWins()
        {
            var lose = Node("lose", ObjectiveKind.Destroy, Them, targets: "hq");
            lose.Ends = EndKind.Defeat;

            Assert.Equal("hq", Assert.Single(Solve(lose)).TargetId);
        }

        [Fact]
        public void TheEnemysObjectivesAreNotOurGoals()
        {
            var theirs = Node("theirs", ObjectiveKind.Capture, Them, targets: "Ours");
            theirs.Starts = To("win");
            var theirDestroy = Node("theirDestroy", ObjectiveKind.Destroy, Them, targets: "ourUnit");
            theirDestroy.Ends = EndKind.Victory;

            Assert.Empty(Solve(theirs, theirDestroy, Victory(faction: Them)));
        }

        private static MissionSite Site(string id, SiteKind kind, string owner, bool known = false)
        {
            var site = new MissionSite { Id = id, Kind = kind, Owner = owner, Capturable = true };
            if (known)
                site.KnownTo.Add(Us);
            return site;
        }

        [Fact]
        public void WithoutAPathTheGoalsAreCaptureDestroyAndHold()
        {
            var graph = new MissionGraph
            {
                Nodes = { Node("score", ObjectiveKind.Score) },
                Sites =
                {
                    Site("enemyBase", SiteKind.Airbase, Them),
                    Site("neutralBase", SiteKind.Airbase, ""),
                    Site("ownBase", SiteKind.Airbase, Us),
                    Site("knownFactory", SiteKind.FactorySite, Them, known: true),
                    Site("unseenFactory", SiteKind.FactorySite, Them),
                    Site("ownFactory", SiteKind.FactorySite, Us, known: true),
                    new MissionSite { Id = "uncapturable", Kind = SiteKind.Airbase, Owner = Them }
                }
            };

            var goals = GoalSolver.For(graph, Us);

            Assert.Equal(
                new[] { "Capture enemyBase", "Capture neutralBase", "Destroy knownFactory", "Hold ownBase" },
                goals.Select(g => g.Kind + " " + g.TargetId));
            Assert.All(goals, g => Assert.Null(g.ObjectiveId));
        }

        /// <summary>A counter over our running objective "a", not started yet.</summary>
        private static ObjectiveNode LaterCounter()
        {
            var counter = Node("counter", ObjectiveKind.CompleteOther, status: NodeStatus.NotStarted, targets: "a");
            counter.Starts = To("win");
            return counter;
        }

        [Fact]
        public void ARandomLinkOnTheWayToStartingACounterMakesItUncertain()
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            a.Starts = new List<MissionLink> { new MissionLink { Id = "s", Random = true } };
            var s = Node("s", ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: "y");
            s.Starts = To("counter");

            var goal = Assert.Single(Solve(a, s, LaterCounter(), Victory()));

            Assert.Equal(2, goal.Steps);
            Assert.True(goal.Uncertain);
        }

        [Fact]
        public void ACounterCanBeStartedByAnObjectiveThatIsOnlyEverCompletedByAnother()
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            var k = Node("k", ObjectiveKind.Destroy, targets: "kx");
            k.Completes = To("p");
            var p = Node("p", ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: "px");
            p.Starts = To("counter");

            var goals = Solve(a, k, p, LaterCounter(), Victory());

            Assert.Equal(2, Of(goals, "x").Steps);
            Assert.Equal(2, Of(goals, "kx").Steps);
        }

        [Fact]
        public void CompletingTheStarterOfACounterStartsIt()
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            a.Completes = To("p");
            var p = Node("p", ObjectiveKind.Destroy, targets: new[] { "p1", "p2", "p3" });
            p.Starts = To("counter");

            Assert.Equal(1, Of(Solve(a, p, LaterCounter(), Victory()), "x").Steps);
        }

        [Fact]
        public void AStarterThatIsStoppedOnTheWayStartsNothing()
        {
            var a = Node("a", ObjectiveKind.Destroy, targets: "x");
            a.Stops = To("p");
            var p = Node("p", ObjectiveKind.Destroy, targets: "y");
            p.Starts = To("counter");

            var goal = Assert.Single(Solve(a, p, LaterCounter(), Victory()));

            Assert.Equal("y", goal.TargetId);
        }

        [Fact]
        public void ADenseGraphIsSolvedQuickly()
        {
            // Thirty objectives that could all start each other, though nothing ever does.
            var ids = Enumerable.Range(0, 30).Select(i => "n" + i).ToArray();
            var graph = new List<ObjectiveNode> { Node("a", ObjectiveKind.Destroy, targets: "x"), LaterCounter(), Victory() };
            foreach (var id in ids)
            {
                var node = Node(id, ObjectiveKind.Destroy, status: NodeStatus.NotStarted, targets: id + "x");
                node.Starts = To(ids.Where(o => o != id).Concat(new[] { "counter" }).ToArray());
                graph.Add(node);
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.Empty(Solve(graph.ToArray()));
            // Room for a slow or busy machine: a search that tries every order would take hours.
            Assert.True(watch.ElapsedMilliseconds < 20000, watch.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void AnObjectiveTheGameCannotCompleteIsNoPathOfItsOwn()
        {
            var never = Node("never", ObjectiveKind.Never, status: NodeStatus.NotStarted, targets: "a");
            never.Starts = To("win");
            var feeder = Node("feeder", ObjectiveKind.Destroy, targets: "c");
            feeder.Starts = To("never");

            Assert.Empty(Solve(feeder, never, Victory()));

            var other = Node("other", ObjectiveKind.Destroy, targets: "b");
            other.Completes = To("never");
            Assert.Equal("b", Assert.Single(Solve(never, other, Victory())).TargetId);
        }

        // A trimmed copy of the shape of a real escalation mission: capture tiers that get easier as
        // critical targets fall, a capital each, and one WaitSeconds per side that ends the game.
        private static MissionGraph Escalation()
        {
            var bases = new[] { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8" };
            var graph = new MissionGraph();
            foreach (var side in new[] { Us, Them })
            {
                var s = side.Substring(0, 1);
                var capital = Node(s + "capital", ObjectiveKind.Capture, side, mode: CompleteMode.Any,
                    targets: s + "Capital");
                capital.Starts = To(s + "end");

                var tierHigh = Node(s + "tier75", ObjectiveKind.Capture, side, mode: CompleteMode.Some,
                    share: 0.75f, targets: bases);
                var tierLow = Node(s + "tier50", ObjectiveKind.Capture, side, NodeStatus.NotStarted,
                    CompleteMode.Some, 0.5f, bases);
                tierHigh.Starts = To(s + "end");
                tierLow.Starts = To(s + "end");

                var criticals = new[] { s + "enrich", s + "factories" };
                var counter1 = Node(s + "crit1", ObjectiveKind.CompleteOther, side, NodeStatus.NotStarted,
                    CompleteMode.Some, 0.5f, criticals);
                var counter2 = Node(s + "crit2", ObjectiveKind.CompleteOther, side, NodeStatus.NotStarted,
                    CompleteMode.All, 0f, criticals);
                counter1.Starts = To(s + "tier50", s + "crit2");
                counter1.Stops = To(s + "tier75");
                counter2.Starts = To(s + "end");

                var enrich = Node(s + "enrich", ObjectiveKind.Destroy, side, mode: CompleteMode.Any,
                    targets: s + "Plant");
                var factories = Node(s + "factories", ObjectiveKind.Destroy, side,
                    targets: new[] { s + "F1", s + "F2", s + "F3" });
                enrich.Starts = To(s + "crit1");
                factories.Starts = To(s + "crit1");

                var spaceport = Node(s + "spaceport", ObjectiveKind.Capture, side, mode: CompleteMode.Any,
                    targets: s + "Spaceport");
                spaceport.Completes = To(s + "factories");

                var end = Victory(s + "end", side);
                end.Stops = To(s + "tier50", s + "crit1", s + "crit2");

                graph.Nodes.AddRange(new[]
                    { capital, tierHigh, tierLow, counter1, counter2, enrich, factories, spaceport, end });
            }
            // Three of the bases are ours and four theirs already.
            foreach (var node in graph.Nodes.Where(n => n.Id.Contains("tier")))
            {
                foreach (var target in node.Targets)
                {
                    var index = System.Array.IndexOf(bases, target.Id);
                    target.Done = node.Faction == Us ? index < 3 : index >= 4;
                }
            }
            return graph;
        }

        [Fact]
        public void EscalationMissionPutsTheEnemyCapitalFirst()
        {
            var goals = GoalSolver.For(Escalation(), Us);

            Assert.Equal("BCapital", goals[0].TargetId);
            Assert.Equal(1f, goals[0].Value);
            // Three of the five missing bases reach the 75 % tier (6 of 8).
            Assert.Equal(3, Of(goals, "B4").Steps);
            // The spaceport completes the factory objective: one step, then the other critical target.
            Assert.Equal(2, Of(goals, "BSpaceport").Steps);
            Assert.Contains(goals, g => g.TargetId == "BPlant" && g.Kind == GoalKind.Destroy);
            Assert.True(Of(goals, "BPlant").Value > Of(goals, "BF1").Value);
            Assert.DoesNotContain(goals, g => g.TargetId.StartsWith("P") || g.TargetId == "B1");
        }

        [Fact]
        public void EscalationMissionSolvesTheOtherSideToo()
        {
            var goals = GoalSolver.For(Escalation(), Them);

            Assert.Equal("PCapital", goals[0].TargetId);
            Assert.Equal(new[] { "B1", "B2", "B3", "B4" },
                goals.Where(g => g.TargetId.StartsWith("B")).Select(g => g.TargetId).OrderBy(x => x));
        }
    }
}
