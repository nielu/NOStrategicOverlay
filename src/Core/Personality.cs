using System;

namespace NOStrategicOverlay.Core
{
    // The numbers are on the wire: new ones go at the end.
    public enum PersonalityKind
    {
        Balanced, Aggressive, Cautious, AirFocused, Raider, Fortress, Methodical, Gambler, Quartermaster
    }

    /// <summary>What the settings ask for.</summary>
    public enum PersonalityChoice
    {
        Random, Balanced, Aggressive, Cautious, AirFocused, Raider, Fortress, Methodical, Gambler, Quartermaster
    }

    /// <summary>What can be asked for each side, and how it is named.</summary>
    public static class CommanderChoices
    {
        public const string Boscali = "Boscali";
        public const string Primeva = "Primeva";

        public static readonly PersonalityChoice[] All =
            (PersonalityChoice[])Enum.GetValues(typeof(PersonalityChoice));

        public static string Label(PersonalityChoice choice)
        {
            return "Commander: " + (choice == PersonalityChoice.AirFocused ? "Air Focused" : choice.ToString());
        }

        /// <summary>The choice for this side; Random for one there is no setting for.</summary>
        public static PersonalityChoice For(string faction, PersonalityChoice boscali, PersonalityChoice primeva)
        {
            return faction == Boscali ? boscali : faction == Primeva ? primeva : PersonalityChoice.Random;
        }
    }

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
            /// <summary>SupplyValue: the worth of enemy depots, dumps and supply trucks.</summary>
            public float Supplies = 1f;
            /// <summary>RaidsBeforeBases.</summary>
            public bool Raids;
            /// <summary>DefendSupplyValue: the worth of our own.</summary>
            public float OwnSupplies = 1f;
            /// <summary>More supply and repair aircraft, and how long waiting before one.</summary>
            public int SupportFlights;
            public float SupportDelay = 1f;
            /// <summary>AirDefencePenalty: under 1 makes going in under air defences less attractive.</summary>
            public float UnderAir = 1f;
            /// <summary>More aircraft wanted on air cover, strikes and DEAD.</summary>
            public int Aircraft;
            /// <summary>ExposurePenalty: under 1 takes ways past known enemies more readily.</summary>
            public float Exposure = 1f;
            /// <summary>MaxSuppressSeconds: how long air defences are worked on before going in under them.</summary>
            public float Suppress = 1f;
            /// <summary>HeavyAirDefence and HeavyAirReach: under 1 jams smaller air defences.</summary>
            public float Heavy = 1f;
            /// <summary>NearEqual: under 1 picks among more of the good targets at random.</summary>
            public float NearEqual = 1f;
            /// <summary>SupportValue: what a rearm or repair job pays.</summary>
            public float SupportValue = 1f;
            /// <summary>Rearm and repair jobs near the top of the task list.</summary>
            public bool SupportFirst;
            /// <summary>ReleaseHold: how long vehicles to spare wait to leave together; 0 does not wait.</summary>
            public float Hold = 1f;
            /// <summary>ConvoyFloor: under 1 spends deeper into the funds.</summary>
            public float Floor = 1f;
            /// <summary>ConvoyInterval.</summary>
            public float BuyEvery = 1f;
            /// <summary>ConvoyTruckDelay.</summary>
            public float TruckDelay = 1f;
            /// <summary>ConvoyEarly.</summary>
            public bool BuyEarly;
            /// <summary>ConvoyOrder, or null to leave it.</summary>
            public ConvoyKind[] Convoys;
            /// <summary>Saturate: defended targets are left until the defences are gone.</summary>
            public bool WaitsForSuppression;
            /// <summary>SaturationMargin, or 0 to leave it.</summary>
            public float Saturation;
            /// <summary>AirWatch.</summary>
            public float AirWatch = 1f;
            /// <summary>ShipCaution.</summary>
            public float Ships = 1f;
        }

        private static readonly ConvoyKind[] ArmourFirst =
            { ConvoyKind.Armour, ConvoyKind.Mechanised, ConvoyKind.AirDefence, ConvoyKind.Logistics };

        private static readonly ConvoyKind[] AirDefenceFirst =
            { ConvoyKind.AirDefence, ConvoyKind.Logistics, ConvoyKind.Armour, ConvoyKind.Mechanised };

        private static readonly ConvoyKind[] MechanisedFirst =
            { ConvoyKind.Mechanised, ConvoyKind.Armour, ConvoyKind.AirDefence, ConvoyKind.Logistics };

        private static readonly ConvoyKind[] LogisticsFirst =
            { ConvoyKind.Logistics, ConvoyKind.AirDefence, ConvoyKind.Armour, ConvoyKind.Mechanised };

        private static Lean Of(PersonalityKind kind)
        {
            switch (kind)
            {
                case PersonalityKind.Aggressive:
                    return new Lean
                    {
                        Margin = 0.92f, AttackAt = 0.9f, Patience = 0.5f, Defend = 0.9f, Reserve = 0.5f,
                        PerGarrison = 1.4f, Hold = 0f, Floor = 0.7f, BuyEvery = 0.67f, BuyEarly = true,
                        Convoys = ArmourFirst, Saturation = 1f, Ships = 0.7f
                    };
                case PersonalityKind.Cautious:
                    return new Lean
                    {
                        Margin = 1.1f, AttackAt = 1.05f, Patience = 1.2f, Defend = 1.1f, DefenceValue = 1.25f,
                        Reserve = 1.25f, Recon = 1.3f, Hold = 1.5f, Floor = 1.3f, BuyEvery = 1.4f,
                        Convoys = AirDefenceFirst, AirWatch = 2f, WaitsForSuppression = true, Ships = 1.35f
                    };
                case PersonalityKind.AirFocused:
                    return new Lean
                    {
                        Margin = 1.05f, Recon = 1.3f, Targets = 1.5f, UnderAir = 0.85f, Aircraft = 1,
                        Convoys = AirDefenceFirst, AirWatch = 1.5f
                    };
                case PersonalityKind.Raider:
                    return new Lean
                    {
                        Targets = 3f, Supplies = 4f, Raids = true, Exposure = 0.6f, Defend = 0.9f, PerGarrison = 1.4f,
                        Floor = 0.8f, BuyEvery = 0.8f, Convoys = MechanisedFirst
                    };
                case PersonalityKind.Fortress:
                    return new Lean
                    {
                        Margin = 1.2f, AttackAt = 1.1f, Patience = 1.5f, Defend = 1.2f, DefenceValue = 1.6f,
                        Reserve = 1.5f, PerGarrison = 0.6f, OwnSupplies = 2.2f, Hold = 2.5f, Floor = 1.2f,
                        Convoys = AirDefenceFirst, AirWatch = 2f, Ships = 1.4f
                    };
                case PersonalityKind.Methodical:
                    return new Lean
                    {
                        Margin = 1.05f, Recon = 1.6f, UnderAir = 0.7f, Suppress = 1.5f, Heavy = 0.6f,
                        Hold = 2.5f, Floor = 1.2f, BuyEvery = 1.4f, Convoys = AirDefenceFirst, AirWatch = 1.5f,
                        WaitsForSuppression = true
                    };
                case PersonalityKind.Gambler:
                    return new Lean
                    {
                        Margin = 0.8f, AttackAt = 0.85f, Patience = 0.4f, Reserve = 0f, PerGarrison = 2f,
                        NearEqual = 0.75f, Hold = 0f, Floor = 0.4f, BuyEvery = 0.6f, BuyEarly = true,
                        Convoys = ArmourFirst, Saturation = 1f, Ships = 0.6f
                    };
                case PersonalityKind.Quartermaster:
                    return new Lean
                    {
                        Margin = 1.1f, Patience = 1.2f, Reserve = 1.25f, SupportValue = 4f, SupportFirst = true,
                        Supplies = 1.75f, OwnSupplies = 2f, SupportFlights = 1, SupportDelay = 0f,
                        Floor = 0.8f, BuyEvery = 0.8f, TruckDelay = 0f, Convoys = LogisticsFirst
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
            leaned.SupplyValue *= lean.Supplies;
            leaned.DefendSupplyValue *= lean.OwnSupplies;
            leaned.RaidsBeforeBases |= lean.Raids;
            leaned.SupportFlights += lean.SupportFlights;
            leaned.SupportFlightDelay *= lean.SupportDelay;
            leaned.AirDefencePenalty *= lean.UnderAir;
            leaned.CapAircraft += lean.Aircraft;
            leaned.StrikeAircraft += lean.Aircraft;
            leaned.DeadAircraft += lean.Aircraft;
            leaned.ExposurePenalty *= lean.Exposure;
            leaned.MaxSuppressSeconds *= lean.Suppress;
            leaned.HeavyAirDefence *= lean.Heavy;
            leaned.HeavyAirReach *= lean.Heavy;
            leaned.NearEqual *= lean.NearEqual;
            leaned.SupportValue *= lean.SupportValue;
            leaned.SupportFirst |= lean.SupportFirst;
            leaned.ReleaseHold *= lean.Hold;
            leaned.ConvoyFloor *= lean.Floor;
            leaned.ConvoyInterval *= lean.BuyEvery;
            leaned.ConvoyTruckDelay *= lean.TruckDelay;
            leaned.ConvoyEarly |= lean.BuyEarly;
            leaned.ConvoyOrder = lean.Convoys ?? leaned.ConvoyOrder;
            leaned.AirWatch *= lean.AirWatch;
            leaned.ShipCaution *= lean.Ships;
            leaned.Saturate &= !lean.WaitsForSuppression;
            if (lean.Saturation > 0f)
                leaned.SaturationMargin = lean.Saturation;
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
            // The choices after Random are the kinds, in their order.
            if (choice != PersonalityChoice.Random)
                return (PersonalityKind)((int)choice - 1);
            // Its own numbers, apart from those the commander plays with.
            return (PersonalityKind)new Random(seed ^ 0x3c3c).Next(
                Enum.GetValues(typeof(PersonalityKind)).Length);
        }
    }
}
