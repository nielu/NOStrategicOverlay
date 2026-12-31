using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NOStrategicOverlay.Core;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class CommanderBriefTests
    {
        private static readonly Phase[] Recipe = { Phase.Recon, Phase.Suppress, Phase.Gather, Phase.Strike };

        private static string Name(string id, MapPoint at)
        {
            return "name of " + id;
        }

        private static Operation Op(OperationKind kind, string target, Phase phase = Phase.Gather, float x = 100f)
        {
            return new Operation
            {
                Kind = kind, TargetId = target, Position = new MapPoint(x, 200f), Phase = phase, Recipe = Recipe
            };
        }

        private static Plan PlanOf(Operation main, params Operation[] others)
        {
            var plan = new Plan { Stance = Stance.Attack, MainAttack = main };
            plan.Operations.AddRange(others);
            if (main != null)
                plan.Operations.Add(main);
            return plan;
        }

        private static Decision Weighed(
            OperationKind kind, string target, float value, Verdict verdict = Verdict.Lost, bool givenUp = false)
        {
            return new Decision
            {
                Kind = kind, TargetId = target, Verdict = verdict, GivenUp = givenUp,
                Score = new Score
                {
                    Value = value, Odds = 1f, Information = 1f, Travel = 1f, Exposure = 1f, AirDefence = 1f,
                    Cost = 1f
                }
            };
        }

        private static CommanderBrief From(Plan plan)
        {
            return CommanderBrief.From(plan, Name);
        }

        [Fact]
        public void The_intent_is_the_main_attack_and_its_recipe()
        {
            var main = Op(OperationKind.Capture, "karst", Phase.Gather);
            main.Units = new List<string> { "a" };
            main.UnitsNeeded = 3;
            var plan = PlanOf(main);
            plan.Personality = PersonalityKind.Cautious;

            var brief = From(plan);

            Assert.Equal(PersonalityKind.Cautious, brief.Personality);
            Assert.Equal(OperationKind.Capture, brief.Intent.Kind);
            Assert.Equal("karst", brief.Intent.TargetId);
            Assert.Equal("name of karst", brief.Intent.Name);
            Assert.Equal(100f, brief.Intent.Position.X);
            Assert.Equal(Phase.Gather, brief.Intent.Phase);
            Assert.Equal(1, brief.Intent.Assigned);
            Assert.Equal(3, brief.Intent.Needed);
            Assert.Equal(Recipe, brief.Steps);
        }

        [Fact]
        public void A_suppression_is_told_as_the_target_it_clears_the_way_to()
        {
            var main = Op(OperationKind.SuppressAirDefence, "sam", Phase.Gather);
            main.For = "karst";
            var plan = PlanOf(main);
            plan.Paused.Add(Op(OperationKind.Strike, "karst", x: 900f));
            plan.Decisions.Add(Weighed(OperationKind.Capture, "other", 0.9f));

            var brief = From(plan);

            Assert.Equal(OperationKind.Strike, brief.Intent.Kind);
            Assert.Equal("karst", brief.Intent.TargetId);
            Assert.Equal(900f, brief.Intent.Position.X);
            Assert.Equal(Phase.Gather, brief.Intent.Phase);
            Assert.Equal(Recipe, brief.Steps);
            Assert.Equal("karst", brief.Next.TargetId);
            Assert.Equal(OperationKind.Strike, brief.Next.Kind);
        }

        [Fact]
        public void A_suppression_whose_target_is_not_in_the_plan_is_told_as_itself()
        {
            var main = Op(OperationKind.SuppressAirDefence, "sam");
            main.For = "gone";

            var brief = From(PlanOf(main));

            Assert.Equal(OperationKind.SuppressAirDefence, brief.Intent.Kind);
            Assert.Equal("sam", brief.Intent.TargetId);
            Assert.Null(brief.Next);
        }

        [Fact]
        public void Without_a_main_attack_there_is_no_intent()
        {
            var brief = From(PlanOf(null, Op(OperationKind.Defend, "base")));

            Assert.Null(brief.Intent);
            Assert.Empty(brief.Steps);
            Assert.Null(brief.Next);
        }

        [Fact]
        public void Now_is_the_main_attack_then_defences_then_recon()
        {
            var main = Op(OperationKind.SuppressAirDefence, "sam");
            var plan = PlanOf(
                main, Op(OperationKind.Defend, "badlands", Phase.Hold), Op(OperationKind.Recon, "j5", Phase.Recon),
                Op(OperationKind.Rearm, "r"), Op(OperationKind.Repair, "p"), Op(OperationKind.Cap, "c"));
            plan.Unmanned.Add(Op(OperationKind.Defend, "nobody"));

            var now = From(plan).Now;

            Assert.Equal(new[] { "sam", "badlands", "j5" }, now.Select(l => l.TargetId));
            Assert.Equal(Phase.Hold, now[1].Phase);
        }

        [Fact]
        public void Now_is_no_longer_than_its_limit_and_keeps_the_main_attack()
        {
            var defences = Enumerable.Range(0, 20).Select(i => Op(OperationKind.Defend, "d" + i)).ToArray();

            var now = From(PlanOf(Op(OperationKind.Capture, "karst"), defences)).Now;

            Assert.Equal(CommanderBrief.MaxNow, now.Count);
            Assert.Equal("karst", now[0].TargetId);
        }

        [Fact]
        public void Next_is_the_best_other_attack_it_weighed()
        {
            var plan = PlanOf(Op(OperationKind.Capture, "karst"));
            foreach (var target in new[] { "karst", "chosen", "givenUp", "zero", "sam", "base", "low", "best" })
                plan.Paused.Add(Op(OperationKind.Capture, target));
            plan.Paused.Add(Op(OperationKind.SuppressAirDefence, "sam"));
            plan.Paused.Add(Op(OperationKind.Defend, "base"));
            plan.Decisions.AddRange(new[]
            {
                Weighed(OperationKind.Capture, "karst", 1f),
                Weighed(OperationKind.Capture, "chosen", 0.99f, Verdict.Chosen),
                Weighed(OperationKind.Capture, "givenUp", 0.98f, Verdict.Blocked, true),
                Weighed(OperationKind.Capture, "zero", 0f),
                Weighed(OperationKind.SuppressAirDefence, "sam", 0.97f),
                Weighed(OperationKind.Defend, "base", 0.96f),
                Weighed(OperationKind.Capture, "nowhere", 0.95f),
                Weighed(OperationKind.Capture, "low", 0.2f),
                Weighed(OperationKind.Capture, "best", 0.5f, Verdict.Blocked)
            });

            var next = From(plan).Next;

            Assert.Equal("best", next.TargetId);
            Assert.Equal("name of best", next.Name);
        }

        [Fact]
        public void The_commander_puts_its_personality_on_the_plan()
        {
            var commander = new Commander(
                new PlannerOptions(), new StanceOptions(), 1, PersonalityKind.AirFocused);
            var scenario = new CommanderScenario();
            var memory = new SideMemory();

            var plan = commander.Tick(new PlannerInput
            {
                Faction = "Blue", Memory = memory,
                Geography = Geography.Build(
                    "Blue", scenario.Units, memory.Contacts, scenario.Sites, 0f, new IntelOptions(),
                    new GeographyOptions())
            });

            Assert.Equal(PersonalityKind.AirFocused, plan.Personality);
        }

        [Fact]
        public void The_board_carries_the_brief_and_counts_only_what_shows()
        {
            var board = new TaskBoard(new TaskBoardOptions());
            Assert.Null(board.View(null).Brief);
            var main = Op(OperationKind.Capture, "karst");
            var plan = PlanOf(main);
            plan.Paused.Add(Op(OperationKind.Capture, "other"));
            plan.Decisions.Add(Weighed(OperationKind.Capture, "other", 0.5f));
            // No tasks at all: only what the brief shows can change the revision.
            var empty = new Plan { Stance = Stance.Attack };
            Action update = () => board.Update(empty, 0f, 0, Name, null, plan);

            update();
            Assert.Equal("karst", board.View(null).Brief.Intent.TargetId);
            var revision = board.Revision;
            update();
            // Neither a score nor a move too small to tell shows.
            plan.Decisions[0] = Weighed(OperationKind.Capture, "other", 0.6f);
            main.Position = new MapPoint(100.2f, 200f);
            update();
            Assert.Equal(revision, board.Revision);

            Action<Action> shows = change =>
            {
                var before = board.Revision;
                change();
                update();
                Assert.True(board.Revision > before);
            };
            shows(() => plan.Personality = PersonalityKind.Aggressive);
            shows(() => main.Phase = Phase.Strike);
            // Vehicles show only once some are needed.
            var unneeded = board.Revision;
            main.Units = new List<string> { "a" };
            update();
            Assert.Equal(unneeded, board.Revision);
            shows(() => main.UnitsNeeded = 2);
            shows(() => main.Units = new List<string> { "a", "b" });
            shows(() => plan.Decisions.Clear());
            shows(() => main.Recipe = new[] { Phase.Gather, Phase.Strike });
            shows(() => plan.MainAttack = null);
        }

        [Fact]
        public void Without_a_plan_of_its_own_the_brief_is_told_from_the_tasks_plan()
        {
            var board = new TaskBoard(new TaskBoardOptions());

            board.Update(PlanOf(Op(OperationKind.Capture, "karst")), 0f, 0, Name, null);

            Assert.Equal("karst", board.View(null).Brief.Intent.TargetId);
        }

        private static BoardView Fetch(TaskBoard board, out int pages)
        {
            var client = new BoardClient();
            pages = 0;
            PollResult result;
            do
            {
                var reply = BoardCommands.Execute(board, "x", client.NextArgs, 0f);
                Assert.True(Encoding.UTF8.GetByteCount(reply.Message) < 1200);
                result = client.Receive(reply.Message);
                pages++;
            }
            while (result == PollResult.More);
            Assert.Equal(PollResult.Updated, result);
            return client.View;
        }

        [Fact]
        public void The_brief_arrives_as_the_host_has_it()
        {
            var board = new TaskBoard(new TaskBoardOptions());
            var main = Op(OperationKind.Capture, "karst|\n%");
            main.Units = new List<string> { "a" };
            main.UnitsNeeded = 3;
            var plan = PlanOf(main, Op(OperationKind.Defend, "base", Phase.Hold, -12345.6f));
            plan.Personality = PersonalityKind.Cautious;
            plan.Paused.Add(Op(OperationKind.Interdict, "convoy"));
            plan.Decisions.Add(Weighed(OperationKind.Interdict, "convoy", 0.5f));
            board.Update(plan, 0f, 1, Name, null);

            int pages;
            var view = Fetch(board, out pages);

            var brief = view.Brief;
            Assert.Equal(PersonalityKind.Cautious, brief.Personality);
            Assert.Equal(Recipe, brief.Steps);
            Assert.Equal("karst|\n%", brief.Intent.TargetId);
            Assert.Equal("name of karst|\n%", brief.Intent.Name);
            Assert.Equal(Phase.Gather, brief.Intent.Phase);
            Assert.Equal(1, brief.Intent.Assigned);
            Assert.Equal(3, brief.Intent.Needed);
            Assert.Equal(2, brief.Now.Count);
            Assert.Equal(OperationKind.Defend, brief.Now[1].Kind);
            Assert.Equal(-12346f, brief.Now[1].Position.X);
            Assert.Equal(200f, brief.Now[1].Position.Z);
            Assert.Equal(OperationKind.Interdict, brief.Next.Kind);
            Assert.Equal(board.View("x").Tasks.Count, view.Tasks.Count);
        }

        [Fact]
        public void A_board_with_no_brief_arrives_with_none()
        {
            int pages;
            Assert.Null(Fetch(new TaskBoard(new TaskBoardOptions()), out pages).Brief);
        }

        [Fact]
        public void A_brief_with_long_names_is_cut_and_paged()
        {
            var board = new TaskBoard(new TaskBoardOptions());
            var awkward = new string('|', 500);
            var defences = Enumerable.Range(0, 20)
                .Select(i => Op(OperationKind.Defend, awkward + i)).ToArray();
            var main = Op(OperationKind.SuppressAirDefence, awkward + "sam");
            main.For = awkward + "karst";
            var plan = PlanOf(main, defences);
            plan.Paused.Add(Op(OperationKind.Capture, awkward + "karst"));
            board.Update(plan, 0f, 50, (id, at) => new string('ź', 300), null);

            int pages;
            var view = Fetch(board, out pages);

            Assert.True(pages > 1);
            Assert.Equal(CommanderBrief.MaxNow, view.Brief.Now.Count);
            Assert.StartsWith("źź", view.Brief.Next.Name);
            Assert.Equal(48, view.Brief.Next.Name.Length);
            Assert.Equal(board.View("x").Tasks.Count, view.Tasks.Count);
        }

        [Fact]
        public void A_malformed_or_oversized_brief_is_refused()
        {
            const string Head = "nso4|1|0|1|1|";
            const string Header = "B|0|0,3|";
            const string Line = "N|0|3|1|2|10|20|name|id|";
            Func<string[], PollResult> receive = lines =>
                new BoardClient().Receive(Head + lines.Length + "\n" + string.Join("\n", lines));

            Assert.Equal(PollResult.Updated, receive(new[] { Header, Line }));
            Assert.Equal(PollResult.Updated, receive(new[] { "B|0||" }));
            var bad = new[]
            {
                new[] { Line },
                new[] { Header, Header },
                new[] { Header, Line.Replace("N|", "I|"), Line.Replace("N|", "I|") },
                new[] { Header, Line.Replace("N|", "X|"), Line.Replace("N|", "X|") },
                new[] { Header }.Concat(Enumerable.Repeat(Line, CommanderBrief.MaxNow + 1)).ToArray(),
                new[] { "B|9|0|" },
                new[] { "B|0|99|" },
                new[] { "B|0|0,,1|" },
                new[] { "B|0|" + string.Join(",", Enumerable.Repeat("0", CommanderBrief.MaxSteps + 1)) + "|" },
                new[] { "B|0|0" },
                new[] { Header, "Q|0|3|1|2|10|20|name|id|" },
                new[] { Header, "N|99|3|1|2|10|20|name|id|" },
                new[] { Header, "N|0|99|1|2|10|20|name|id|" },
                new[] { Header, "N|0|3|-1|2|10|20|name|id|" },
                new[] { Header, "N|0|3|1|2|NaN|20|name|id|" },
                new[] { Header, "N|0|3|1|2|10|20|name|" },
                new[] { Header, Line + "more|" }
            };
            foreach (var lines in bad)
                Assert.NotEqual(PollResult.Updated, receive(lines));
        }

        [Fact]
        public void A_second_brief_on_a_later_page_is_refused()
        {
            var client = new BoardClient();
            Assert.Equal(PollResult.More, client.Receive("nso4|1|0|2|1|1\nB|0||"));
            Assert.Equal(PollResult.Invalid, client.Receive("nso4|1|1|2|1|1\nB|0||"));
            Assert.Null(client.View);
        }

        [Fact]
        public void The_brief_is_put_into_short_words()
        {
            var brief = new CommanderBrief { Personality = PersonalityKind.AirFocused };
            Assert.Equal("AIR FOCUSED \u00b7 ATTACK", BriefDisplay.Title(brief, Stance.Attack));
            Assert.Equal("", BriefDisplay.Steps(brief));

            brief.Intent = new BriefLine { Phase = Phase.Gather };
            brief.Steps.AddRange(Recipe);
            Assert.Equal("RECON \u203a SUPPRESS \u203a [GATHER] \u203a STRIKE", BriefDisplay.Steps(brief));

            Assert.Equal("Capture", BriefDisplay.Aim(OperationKind.Capture));
            Assert.Equal("Strike", BriefDisplay.Aim(OperationKind.Strike));
            Assert.Equal("Interdict", BriefDisplay.Aim(OperationKind.Interdict));
            Assert.Equal("DEAD", BriefDisplay.Aim(OperationKind.SuppressAirDefence));

            var line = new BriefLine { Kind = OperationKind.SuppressAirDefence, Phase = Phase.Gather };
            Assert.Equal("DEAD", BriefDisplay.Label(line));
            Assert.Equal("GATHER", BriefDisplay.Detail(line));
            line.Assigned = 3;
            line.Needed = 7;
            Assert.Equal("GATHER 3/7", BriefDisplay.Detail(line));
        }
    }
}
