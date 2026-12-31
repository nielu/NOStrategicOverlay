using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>One operation, or target, in the commander's brief.</summary>
    public class BriefLine
    {
        public OperationKind Kind;
        public string TargetId;
        public string Name;
        public MapPoint Position;
        public Phase Phase;
        public int Assigned;
        public int Needed;
    }

    /// <summary>What the CMD tab says of one side's commander, made from its plan.</summary>
    public class CommanderBrief
    {
        public const int MaxNow = 8;
        /// <summary>As many as there are phases: no recipe is longer.</summary>
        public const int MaxSteps = 9;

        public PersonalityKind Personality;
        /// <summary>
        /// The main attack's target, or the one a suppression clears the way to, with the main attack's phase
        /// and strength; null without a main attack.
        /// </summary>
        public BriefLine Intent;
        /// <summary>The main attack's recipe; Intent.Phase is where it stands.</summary>
        public List<Phase> Steps = new List<Phase>();
        /// <summary>The main attack, then defences, then recon.</summary>
        public List<BriefLine> Now = new List<BriefLine>();
        public BriefLine Next;

        public static CommanderBrief From(Plan plan, Func<string, MapPoint, string> name)
        {
            var brief = new CommanderBrief { Personality = plan.Personality };
            var main = plan.MainAttack;
            Operation cleared = null;
            if (main != null)
            {
                if (main.For != null)
                    cleared = Attacks(plan).FirstOrDefault(o => o.TargetId == main.For);
                var aim = cleared ?? main;
                brief.Intent = Line(aim.Kind, aim.TargetId, aim.Position, main, name);
                if (main.Recipe != null)
                    brief.Steps.AddRange(main.Recipe.Take(MaxSteps));
                brief.Now.Add(Line(main, name));
            }
            brief.Now.AddRange(plan.Operations
                .Where(o => o != main && o.Kind == OperationKind.Defend)
                .Concat(plan.Operations.Where(o => o != main && o.Kind == OperationKind.Recon))
                .Take(MaxNow - brief.Now.Count).Select(o => Line(o, name)));

            var next = main != null && main.For != null ? cleared : Weighed(plan, main);
            if (next != null)
                brief.Next = Line(next, name);
            return brief;
        }

        /// <summary>The best other attack the commander weighed whose place is known, or null.</summary>
        private static Operation Weighed(Plan plan, Operation main)
        {
            var attacks = Attacks(plan).ToList();
            return plan.Decisions
                .Where(d => Attack(d.Kind) && d.Verdict != Verdict.Chosen && !d.GivenUp && d.Score.Total > 0f
                    && (main == null || d.TargetId != main.TargetId))
                .OrderByDescending(d => d.Score.Total).ThenBy(d => d.TargetId, StringComparer.Ordinal)
                .Select(d => attacks.FirstOrDefault(o => o.Kind == d.Kind && o.TargetId == d.TargetId))
                .FirstOrDefault(o => o != null);
        }

        private static IEnumerable<Operation> Attacks(Plan plan)
        {
            return plan.Operations.Concat(plan.Paused).Concat(plan.Unmanned).Where(o => Attack(o.Kind));
        }

        private static bool Attack(OperationKind kind)
        {
            return kind == OperationKind.Capture || kind == OperationKind.Strike || kind == OperationKind.Interdict;
        }

        private static BriefLine Line(Operation operation, Func<string, MapPoint, string> name)
        {
            return Line(operation.Kind, operation.TargetId, operation.Position, operation, name);
        }

        private static BriefLine Line(
            OperationKind kind, string targetId, MapPoint position, Operation by,
            Func<string, MapPoint, string> name)
        {
            return new BriefLine
            {
                Kind = kind, TargetId = targetId, Position = position, Name = name(targetId, position),
                Phase = by.Phase, Assigned = by.Units.Count, Needed = by.UnitsNeeded
            };
        }

        /// <summary>Differs exactly when what is shown does.</summary>
        internal string Signature()
        {
            var parts = new List<string>
            {
                Personality.ToString(), Target(Intent), Intent == null ? "" : BriefDisplay.Steps(this), Target(Next)
            };
            parts.AddRange(Now.Select(l => Target(l) + "\u001f" + BriefDisplay.Detail(l)));
            return string.Join("\u001d", parts.ToArray());
        }

        /// <summary>The position in whole metres, as a client is sent it.</summary>
        private static string Target(BriefLine line)
        {
            return line == null ? "" : string.Join("\u001f", new[]
            {
                line.Kind.ToString(), line.TargetId, line.Name,
                Math.Round(line.Position.X).ToString(CultureInfo.InvariantCulture),
                Math.Round(line.Position.Z).ToString(CultureInfo.InvariantCulture)
            });
        }
    }

    /// <summary>How the brief is put into short words.</summary>
    public static class BriefDisplay
    {
        public static string Title(CommanderBrief brief, Stance stance)
        {
            var personality = brief.Personality == PersonalityKind.AirFocused
                ? "AIR FOCUSED" : brief.Personality.ToString().ToUpperInvariant();
            return personality + " \u00b7 " + PlanView.Label(stance);
        }

        /// <summary>The recipe with the current step in brackets.</summary>
        public static string Steps(CommanderBrief brief)
        {
            return string.Join(" \u203a ", brief.Steps.Select(
                p => brief.Intent != null && p == brief.Intent.Phase
                    ? "[" + PlanView.Label(p) + "]" : PlanView.Label(p)).ToArray());
        }

        /// <summary>What is to be done to a target.</summary>
        public static string Aim(OperationKind kind)
        {
            return kind == OperationKind.SuppressAirDefence ? PlanView.Label(kind) : kind.ToString();
        }

        public static string Label(BriefLine line)
        {
            return PlanView.Label(line.Kind);
        }

        /// <summary>The phase, and "assigned/needed" for what needs vehicles.</summary>
        public static string Detail(BriefLine line)
        {
            var phase = PlanView.Label(line.Phase);
            return line.Needed > 0 ? phase + " " + line.Assigned + "/" + line.Needed : phase;
        }
    }
}
