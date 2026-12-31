using System;

namespace NOStrategicOverlay.Core
{
    // The numbers are on the wire.
    public enum PersonalityKind { Balanced, Aggressive, Cautious, AirFocused }

    /// <summary>What the settings ask for.</summary>
    public enum PersonalityChoice { Random, Balanced, Aggressive, Cautious, AirFocused }

    /// <summary>
    /// How one side's commander leans for a mission. A personality only shifts tuning numbers; everything
    /// else about the commander is the same. Balanced is the numbers as they are.
    /// </summary>
    public static class Personality
    {
        /// <summary>Factors on the numbers of PlannerOptions and StanceOptions; 1 leaves one alone.</summary>
        private class Lean
        {
            /// <summary>AttackMargin and DesiredMargin: how much more than the defenders it takes.</summary>
            public float Margin = 1f;
            /// <summary>AttackAt: the balance of forces at which the stance turns to attack.</summary>
            public float AttackAt = 1f;
            /// <summary>Patience: how long it holds before it settles for less.</summary>
            public float Patience = 1f;
            /// <summary>DefendDesired: how much it likes to send against a threat.</summary>
            public float Defend = 1f;
            /// <summary>DefendBaseValue and DefendSiteValue.</summary>
            public float DefenceValue = 1f;
            /// <summary>ReserveShare: the strength kept back from attacks.</summary>
            public float Reserve = 1f;
            /// <summary>VehiclesPerGarrison: more means fewer bases garrisoned.</summary>
            public float PerGarrison = 1f;
            /// <summary>ReconShare.</summary>
            public float Recon = 1f;
            /// <summary>FactoryValue and ConvoyValue: the worth of targets no goal names.</summary>
            public float Targets = 1f;
            /// <summary>AirDefencePenalty: under 1 makes going in under air defences less attractive.</summary>
            public float UnderAir = 1f;
            /// <summary>More aircraft wanted on air cover, strikes and DEAD.</summary>
            public int Aircraft;
        }

        private static Lean Of(PersonalityKind kind)
        {
            switch (kind)
            {
                case PersonalityKind.Aggressive:
                    return new Lean
                    {
                        Margin = 0.92f, AttackAt = 0.9f, Patience = 0.5f, Defend = 0.9f, Reserve = 0.5f,
                        PerGarrison = 1.4f
                    };
                case PersonalityKind.Cautious:
                    return new Lean
                    {
                        Margin = 1.1f, AttackAt = 1.05f, Patience = 1.2f, Defend = 1.1f, DefenceValue = 1.25f,
                        Reserve = 1.25f, Recon = 1.3f
                    };
                case PersonalityKind.AirFocused:
                    return new Lean
                    {
                        Margin = 1.05f, Recon = 1.3f, Targets = 1.5f, UnderAir = 0.85f, Aircraft = 1
                    };
                default:
                    return null;
            }
        }

        /// <summary>The given numbers as this personality has them: a copy, or the same ones for Balanced.</summary>
        public static PlannerOptions Apply(PersonalityKind kind, PlannerOptions options)
        {
            var lean = Of(kind);
            if (lean == null)
                return options;
            var leaned = options.Copy();
            leaned.AttackMargin *= lean.Margin;
            leaned.DesiredMargin *= lean.Margin;
            leaned.Patience *= lean.Patience;
            leaned.DefendDesired *= lean.Defend;
            leaned.DefendBaseValue *= lean.DefenceValue;
            leaned.DefendSiteValue *= lean.DefenceValue;
            leaned.ReserveShare *= lean.Reserve;
            leaned.VehiclesPerGarrison = (int)Math.Round(leaned.VehiclesPerGarrison * lean.PerGarrison);
            leaned.ReconShare *= lean.Recon;
            leaned.FactoryValue *= lean.Targets;
            leaned.ConvoyValue *= lean.Targets;
            leaned.AirDefencePenalty *= lean.UnderAir;
            leaned.CapAircraft += lean.Aircraft;
            leaned.StrikeAircraft += lean.Aircraft;
            leaned.DeadAircraft += lean.Aircraft;
            return leaned;
        }

        public static StanceOptions Apply(PersonalityKind kind, StanceOptions options)
        {
            var lean = Of(kind);
            if (lean == null)
                return options;
            var leaned = options.Copy();
            leaned.AttackAt *= lean.AttackAt;
            return leaned;
        }

        /// <summary>The one asked for, or for Random the one that goes with the commander's seed.</summary>
        public static PersonalityKind Pick(PersonalityChoice choice, int seed)
        {
            switch (choice)
            {
                case PersonalityChoice.Balanced: return PersonalityKind.Balanced;
                case PersonalityChoice.Aggressive: return PersonalityKind.Aggressive;
                case PersonalityChoice.Cautious: return PersonalityKind.Cautious;
                case PersonalityChoice.AirFocused: return PersonalityKind.AirFocused;
                default:
                    // Its own numbers, apart from those the commander plays with.
                    return (PersonalityKind)new Random(seed ^ 0x3c3c).Next(
                        Enum.GetValues(typeof(PersonalityKind)).Length);
            }
        }
    }
}
