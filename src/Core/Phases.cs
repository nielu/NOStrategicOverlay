using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// Each operation's recipe, where it stands in it and where it gathers. Display only: nothing is
    /// ordered in this step.
    /// </summary>
    internal static class Phases
    {
        public static void Describe(Situation situation, Candidate candidate, Operation operation, Force force)
        {
            operation.Recipe = Recipe(situation, candidate);
            operation.Phase = operation.Recipe[0];
            switch (candidate.Kind)
            {
                case OperationKind.Recon:
                case OperationKind.Rearm:
                case OperationKind.Repair:
                    return;
                case OperationKind.Defend:
                    var there = force.Units.Any(
                        u => Situation.Distance(u.Position, candidate.Position) <= candidate.Radius);
                    operation.Phase = there ? Phase.Hold : Phase.Move;
                    return;
                default:
                    operation.Assembly = situation.Input.Geography.AssemblyPoint(
                        candidate.Position, Scoring.Centre(force.Units));
                    operation.Phase = Current(
                        situation.Options, candidate, operation.Assembly, force, situation.Input.Waiting);
                    return;
            }
        }

        private static Phase Current(
            PlannerOptions options, Candidate candidate, MapPoint? assembly, Force force,
            Dictionary<string, string> waiting)
        {
            var there = force.Units
                .Where(u => Situation.Distance(u.Position, candidate.Position) <= candidate.Radius).ToList();
            if (candidate.NeedsCapture && there.Any(u => u.Strength.Capture > 0f))
                return Phase.Take;
            // Once it has set off it does not turn round to gather again.
            if (candidate.Left)
                return Phase.Strike;
            // One that has left the assembly point for the target is still with the group.
            var reach = assembly.HasValue
                ? Situation.Distance(assembly.Value, candidate.Position) + options.GatherRadius : 0f;
            // With no safe place left on the way there is nowhere to wait: the group is committed.
            var gathered = force.Units
                .Where(u => !assembly.HasValue || there.Contains(u) || Waits(waiting, u, candidate.Key)
                    || Situation.Distance(u.Position, candidate.Position) <= reach)
                .Sum(u => u.Strength.AntiArmour);
            var enough = gathered > 0f && gathered >= candidate.Minimum - 0.001f;
            return enough ? Phase.Strike : Phase.Gather;
        }

        private static bool Waits(Dictionary<string, string> waiting, OwnUnit unit, string key)
        {
            string on;
            return waiting.TryGetValue(unit.Id, out on) && on == key;
        }

        private static Phase[] Recipe(Situation situation, Candidate candidate)
        {
            switch (candidate.Kind)
            {
                case OperationKind.Recon:
                    return new[] { Phase.Recon };
                case OperationKind.Defend:
                    return new[] { Phase.Move, Phase.Hold };
                case OperationKind.Rearm:
                case OperationKind.Repair:
                    return new[] { Phase.Supply };
                case OperationKind.Capture:
                    return new[] { Phase.Recon, Phase.Prepare, Phase.Gather, Phase.Strike, Phase.Take, Phase.Hold };
                case OperationKind.Strike:
                    if (Proposer.Covering(situation, candidate).Any())
                        return new[] { Phase.Recon, Phase.Suppress, Phase.Gather, Phase.Strike };
                    return new[] { Phase.Gather, Phase.Strike };
                default:
                    return new[] { Phase.Gather, Phase.Strike };
            }
        }
    }
}
