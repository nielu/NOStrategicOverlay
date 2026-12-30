using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace NOStrategicOverlay.Core.Tests
{
    public class AdvisorScheduleTests
    {
        private static string Take(AdvisorSchedule schedule, float now, float tick = 45f)
        {
            var work = schedule.Next(now, tick);
            return work.Step == AdvisorStep.None ? "" : work.Step + " " + work.Side;
        }

        private static AdvisorSchedule Started(out float now)
        {
            var schedule = new AdvisorSchedule();
            Assert.Equal("", Take(schedule, 0f));
            now = AdvisorSchedule.FirstDelay;
            Assert.Equal("ReadMission 0", Take(schedule, now));
            return schedule;
        }

        [Fact]
        public void EveryStepHasItsOwnFrameAndGoalsComeBeforeAnyPlan()
        {
            float now;
            var schedule = Started(out now);
            schedule.SetSides(2);

            var steps = Enumerable.Range(0, 9).Select(i => Take(schedule, now)).ToArray();

            Assert.Equal(new[]
            {
                "Goals 0", "Goals 1", "Read 0", "Geography 0", "Plan 0", "Read 1", "Geography 1", "Plan 1", ""
            }, steps);
        }

        [Fact]
        public void TheNextTickStartsAfterTickSecondsFromTheLastStart()
        {
            float now;
            var schedule = Started(out now);

            Assert.Equal("", Take(schedule, now + 44f));
            Assert.Equal("ReadMission 0", Take(schedule, now + 45f));
        }

        [Fact]
        public void ATickIsNeverShorterThanTheMinimum()
        {
            var schedule = new AdvisorSchedule();
            Take(schedule, 0f, 1f);
            Assert.Equal("ReadMission 0", Take(schedule, AdvisorSchedule.FirstDelay, 1f));

            Assert.Equal("", Take(schedule, AdvisorSchedule.FirstDelay + 9f, 1f));
            Assert.Equal("ReadMission 0", Take(schedule, AdvisorSchedule.FirstDelay + 10f, 1f));
        }

        [Fact]
        public void ResetDropsTheRestAndWaitsAgain()
        {
            float now;
            var schedule = Started(out now);
            schedule.SetSides(2);

            schedule.Reset();

            Assert.Equal("", Take(schedule, now));
            Assert.Equal("ReadMission 0", Take(schedule, now + AdvisorSchedule.FirstDelay));
        }
    }

    public class AdvisorSessionTests
    {
        private readonly object mission = new object();

        private AdvisorSession Running(string faction)
        {
            var session = new AdvisorSession();
            Assert.True(session.Restarts(mission, 1.0, faction, 10f));
            return session;
        }

        [Fact]
        public void TheSameMissionAndSideGoOn()
        {
            Assert.False(Running("BDF").Restarts(mission, 1.0, "BDF", 11f));
        }

        [Fact]
        public void AnotherMissionOrARestartStartsOver()
        {
            Assert.True(Running("BDF").Restarts(new object(), 1.0, "BDF", 11f));
            Assert.True(Running("BDF").Restarts(mission, 2.0, "BDF", 11f));
            Assert.True(Running("BDF").Restarts(mission, 1.0, "BDF", 1f));
        }

        [Fact]
        public void ChangingSideStartsOverEvenByWayOfNoSide()
        {
            var session = Running("BDF");

            Assert.False(session.Restarts(mission, 1.0, null, 11f));
            Assert.True(session.Restarts(mission, 1.0, "PALA", 12f));
        }

        [Fact]
        public void PickingTheFirstSideIsNotAChange()
        {
            Assert.False(Running(null).Restarts(mission, 1.0, "BDF", 11f));
        }

        [Fact]
        public void ResetForgetsTheMission()
        {
            var session = Running("BDF");
            session.Reset();

            Assert.True(session.Restarts(mission, 1.0, "BDF", 11f));
        }
    }

    public class TimingLogTests
    {
        [Fact]
        public void EachStepOnceAndThenOnlyWhenSlow()
        {
            var log = new TimingLog();

            Assert.True(log.ShouldLog("goals", 2));
            Assert.False(log.ShouldLog("goals", 2));
            Assert.True(log.ShouldLog("read", 2));
            Assert.True(log.ShouldLog("goals", 31));
            log.Reset();
            Assert.True(log.ShouldLog("goals", 2));
        }
    }

    public class SupportNeedsTests
    {
        private static readonly List<MissionSite> Sites = new List<MissionSite>
        {
            new MissionSite { Id = "Karst", Kind = SiteKind.Airbase, Owner = "BDF", Position = new MapPoint(0, 0) },
            new MissionSite { Id = "Olis", Kind = SiteKind.Airbase, Owner = "PALA", Position = new MapPoint(20000, 0) }
        };

        private static RearmWait Waiting(float x, bool served = false)
        {
            return new RearmWait { Position = new MapPoint(x, 0), Served = served };
        }

        private static List<SupportNeed> From(List<RearmWait> rearm, List<DamagedSite> damaged = null)
        {
            return SupportNeeds.From(rearm, damaged ?? new List<DamagedSite>(), Sites, "BDF", 2000f);
        }

        [Fact]
        public void UnitsWaitingAtAnOwnSiteAreOneNeedThere()
        {
            var need = Assert.Single(From(new List<RearmWait> { Waiting(100), Waiting(200, true) }));

            Assert.Equal(OperationKind.Rearm, need.Kind);
            Assert.Equal("Karst", need.TargetId);
            Assert.Equal(0.3f, need.Urgency, 3);
        }

        [Fact]
        public void UnitsAwayFromOwnSitesAreGroupedWhereTheyStand()
        {
            var needs = From(new List<RearmWait> { Waiting(20000), Waiting(20100), Waiting(40000) });

            Assert.Equal(2, needs.Count);
            Assert.All(needs, n => Assert.StartsWith(SupportNeeds.FieldPrefix, n.TargetId));
            Assert.Equal(20000f, needs[0].Position.X);
        }

        [Fact]
        public void DamageIsOneRepairNeedForEachSiteAndUrgencyStopsAtOne()
        {
            var damaged = new List<DamagedSite>
            {
                new DamagedSite { Id = "Karst", Position = new MapPoint(0, 0), Count = 9 },
                new DamagedSite { Id = "Whole", Count = 0 }
            };

            var need = Assert.Single(From(new List<RearmWait>(), damaged));

            Assert.Equal(OperationKind.Repair, need.Kind);
            Assert.Equal(1f, need.Urgency);
        }
    }

    public class PlanViewTests
    {
        private static Operation Op(OperationKind kind, string target, int assigned = 0, int needed = 0)
        {
            return new Operation
            {
                Kind = kind, TargetId = target, Phase = Phase.Gather, UnitsNeeded = needed,
                Units = Enumerable.Range(0, assigned).Select(i => "u" + i).ToList()
            };
        }

        [Fact]
        public void FiveAreShownAndTheMainAttackIsAmongThem()
        {
            var plan = new Plan();
            for (var i = 0; i < 6; i++)
                plan.Operations.Add(Op(OperationKind.Defend, "d" + i));
            plan.MainAttack = Op(OperationKind.Capture, "a");
            plan.Operations.Add(plan.MainAttack);

            var shown = PlanView.Shown(plan).Select(o => o.TargetId).ToArray();

            Assert.Equal(new[] { "d0", "d1", "d2", "d3", "a" }, shown);
        }

        [Fact]
        public void TheStateIsThePhaseAndAssignedOverNeeded()
        {
            Assert.Equal("GATHER 3/5", PlanView.State(Op(OperationKind.Capture, "a", 3, 5)));
            Assert.Equal("GATHER", PlanView.State(Op(OperationKind.Rearm, "a")));
            Assert.Equal("ATTACK", PlanView.Label(OperationKind.Capture));
            Assert.Equal("AIR DEF", PlanView.Label(OperationKind.SuppressAirDefence));
        }

        [Fact]
        public void TargetsGetAMarkAndSoDoesTheAssemblyPoint()
        {
            var attack = Op(OperationKind.Capture, "Olis", 3, 5);
            attack.Position = new MapPoint(1000, 0);
            attack.Assembly = new MapPoint(500, 0);
            var plan = new Plan { MainAttack = attack };
            plan.Operations.Add(attack);
            plan.Operations.Add(Op(OperationKind.Repair, "Karst"));

            var marks = CommandMarks.From(plan, (id, at) => id + " name", "PALA ");

            Assert.Equal(2, marks.Count);
            Assert.Equal("PALA ATTACK", marks[0].Word);
            Assert.Equal("3/5", marks[0].Value);
            Assert.False(marks[0].Assembly);
            Assert.True(marks[1].Assembly);
            Assert.Equal("PALA GATHER", marks[1].Word);
            Assert.Equal(500f, marks[1].Position.X);
        }

        private static SiteLabel Base(string id, float x)
        {
            return new SiteLabel { Id = id, Kind = SiteKind.Airbase, Name = id, Position = new MapPoint(x, 0) };
        }

        private static CommandMark Mark(string id, float x, bool assembly = false)
        {
            return new CommandMark
            {
                TargetId = id, Position = new MapPoint(x, 0), Word = "ATTACK", Value = "1/2", Name = id,
                Assembly = assembly
            };
        }

        [Fact]
        public void AMarkGoesToItsOwnTagElseToTheTagBesideIt()
        {
            var labels = new List<SiteLabel> { Base("a", 0), Base("b", 300) };

            CommandMarks.Apply(labels, new[] { Mark("b", 0), Mark("unit", 100) });

            Assert.Equal(2, labels.Count);
            Assert.Equal("ATTACK", Assert.Single(labels[1].Commands).Word);
            Assert.Equal(ChipStyle.Command, Assert.Single(labels[0].Commands).Style);
        }

        [Fact]
        public void AMarkWithNoTagNearAndAnAssemblyPointGetTheirOwn()
        {
            var labels = new List<SiteLabel> { Base("a", 0) };

            CommandMarks.Apply(labels, new[] { Mark("far", 9000), Mark("a", 0, true) });

            Assert.Equal(3, labels.Count);
            Assert.Empty(labels[0].Commands);
            Assert.All(labels.Skip(1), l => Assert.Equal(SiteKind.Field, l.Kind));
            Assert.Equal(3, labels.Select(l => l.Kind + ":" + l.Id).Distinct().Count());
        }

        [Fact]
        public void AnAssemblyLabelGivesWayToEveryOtherTag()
        {
            var labels = new List<SiteLabel> { Base("a", 0) };

            CommandMarks.Apply(labels, new[] { Mark("a", 0, true), Mark("far", 9000) });

            var assembly = labels[1];
            Assert.True(assembly.GivesWay);
            Assert.All(labels.Where(l => l != assembly), l => Assert.False(l.GivesWay));
            // An idle enemy base has the lowest priority a site can have: 0.
            Assert.True(assembly.Priority < 0);
        }

        [Fact]
        public void ACommandChipIsOnTheTagWithoutRepeatingTheRearmNote()
        {
            var label = Base("a", 0);
            label.Requests.Add(new SiteRequest { Kind = RequestKind.Rearm, Count = 2, Served = 1 });
            label.Commands.Add(new Chip { Style = ChipStyle.Command, Icon = Glyph.Ammo, Word = "X" });

            var head = TagContent.Full(label, DetailLevel.Regional, "a").Head;

            Assert.Equal(2, head.Count(t => t.Kind == TokenKind.Chip));
            Assert.Single(head, t => t.Kind == TokenKind.Note);
        }
    }

    public class PlanLogTests
    {
        private static Plan Sample(float value, string reason, int units = 1)
        {
            var score = new Score
            {
                Value = value, Odds = 1f, Information = 1f, Travel = 1f, Exposure = 1f, AirDefence = 1f, Cost = 1f
            };
            var plan = new Plan { Time = 100f, Stance = Stance.Attack, Balance = 1.5f };
            plan.Operations.Add(new Operation
            {
                Kind = OperationKind.Capture, TargetId = "Olis", Score = score, UnitsNeeded = 2,
                Units = Enumerable.Range(0, units).Select(i => "u" + i).ToList()
            });
            plan.Decisions.Add(new Decision
            {
                Kind = OperationKind.Capture, TargetId = "Olis", Score = score, Verdict = Verdict.Chosen,
                Reason = reason
            });
            foreach (var id in new[] { "s1", "s2" })
            {
                plan.Decisions.Add(new Decision
                {
                    Kind = OperationKind.Strike, TargetId = id, Verdict = Verdict.Blocked, Reason = "not spotted"
                });
            }
            return plan;
        }

        [Fact]
        public void TheSignatureIgnoresScoresAndTheNumbersInReasons()
        {
            Assert.Equal(
                PlanLog.Signature(Sample(0.5f, "given up 45 s ago")),
                PlanLog.Signature(Sample(0.4f, "given up 90 s ago")));
            Assert.NotEqual(
                PlanLog.Signature(Sample(0.5f, "main attack")), PlanLog.Signature(Sample(0.5f, "needed")));
            Assert.NotEqual(
                PlanLog.Signature(Sample(0.5f, "main attack")), PlanLog.Signature(Sample(0.5f, "main attack", 2)));
        }

        [Fact]
        public void TheLinesHaveTheScorePartsAndUnscoredBlocksShareALine()
        {
            var lines = PlanLog.Lines(Sample(0.5f, "main attack"), "BDF", (id, at) => id);

            Assert.Contains("BDF", lines[0]);
            Assert.Contains("Attack", lines[0]);
            Assert.Contains(lines, l => l.Contains("Chosen Capture Olis") && l.Contains("value 0.50"));
            Assert.Single(lines, l => l.Contains("s1") && l.Contains("s2") && l.Contains("not spotted"));
        }
    }
}
