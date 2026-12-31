using System.Collections.Generic;
using System.Globalization;

namespace NOStrategicOverlay.Core
{
    // The numbers of OperationKind and Phase are on the wire.
    public enum OperationKind { Capture, Defend, Strike, SuppressAirDefence, Recon, Interdict, Rearm, Repair, Cap, Sead, Nuke }

    public enum Phase { Recon, Suppress, Prepare, Gather, Strike, Take, Move, Hold, Supply }

    /// <summary>Value x success / cost, with success kept in its factors for the log.</summary>
    public struct Score
    {
        /// <summary>Toward victory, 0 to 1.</summary>
        public float Value;
        /// <summary>Our force against the known defenders.</summary>
        public float Odds;
        /// <summary>How fresh the knowledge of the target is.</summary>
        public float Information;
        public float Travel;
        /// <summary>Known enemies along the way.</summary>
        public float Exposure;
        /// <summary>Under 1 when going in under air defences that cannot be dealt with.</summary>
        public float AirDefence;
        public float Cost;

        public float Success { get { return Odds * Information * Travel * Exposure * AirDefence; } }
        public float Total { get { return Cost > 0f ? Value * Success / Cost : 0f; } }

        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.000} = value {1:0.00} x (odds {2:0.00} x info {3:0.00} x travel {4:0.00} x path {5:0.00}"
                + " x air {6:0.00}) / cost {7:0.00}",
                Total, Value, Odds, Information, Travel, Exposure, AirDefence, Cost);
        }
    }

    /// <summary>One thing the commander wants done, and who it would send.</summary>
    public class Operation
    {
        public OperationKind Kind;
        public string TargetId;
        public MapPoint Position;
        /// <summary>For SuppressAirDefence: the target it clears the way to.</summary>
        public string For;
        public Score Score;
        /// <summary>Anti-armour strength without which it does not start, and what it would like.</summary>
        public float Minimum;
        public float Desired;
        public List<string> Units = new List<string>();
        /// <summary>
        /// What it is about, by id: enemy units for attacks and defences, units waiting for ammo, damaged
        /// buildings. Completion is judged on these.
        /// </summary>
        public List<string> Members = new List<string>();
        public Strength Assigned;
        /// <summary>For "assigned / needed": Units.Count of this many.</summary>
        public int UnitsNeeded;
        /// <summary>Display only: nothing is ordered.</summary>
        public Phase Phase;
        public Phase[] Recipe;
        /// <summary>Where an attack gathers; null if there is no safe place or none is needed.</summary>
        public MapPoint? Assembly;
        /// <summary>When the commander first chose it.</summary>
        public float Since;
        /// <summary>For Sead: the Key of the strike it covers.</summary>
        public string Link;

        public string Key { get { return Kind + ":" + TargetId; } }
    }

    public enum Verdict { Chosen, Lost, Blocked }

    /// <summary>One candidate of one tick, for the log.</summary>
    public class Decision
    {
        public OperationKind Kind;
        public string TargetId;
        /// <summary>Empty parts if it was blocked before it could be scored.</summary>
        public Score Score;
        public float Minimum;
        public Verdict Verdict;
        public string Reason;
        /// <summary>This tick is the one it was given up in.</summary>
        public bool GivenUp;
        /// <summary>An attack that does not go for want of free vehicles.</summary>
        public bool TooFew;

        public override string ToString()
        {
            return Verdict + " " + Kind + " " + TargetId + ": " + Reason + " | " + Score;
        }
    }

    public class Plan
    {
        public float Time;
        public Stance Stance;
        public PersonalityKind Personality;
        public float Balance;
        /// <summary>As PlannerOptions.SupportFirst, for the task list.</summary>
        public bool SupportFirst;
        /// <summary>Defences first, then the one main attack, recon, and support.</summary>
        public List<Operation> Operations = new List<Operation>();
        /// <summary>The attack or suppression among Operations, or null.</summary>
        public Operation MainAttack;
        /// <summary>
        /// Needed but with nobody of ours on it: defences without a free vehicle, support past MaxSupport.
        /// </summary>
        public List<Operation> Unmanned = new List<Operation>();
        /// <summary>
        /// Targets that still stand but are not being worked on: suspended, waiting for a DEAD, replaced or
        /// left out. Nothing given up is here.
        /// </summary>
        public List<Operation> Paused = new List<Operation>();
        public List<Decision> Decisions = new List<Decision>();
        /// <summary>Base id to the units kept there.</summary>
        public Dictionary<string, List<string>> Garrisons = new Dictionary<string, List<string>>();
        public List<string> Reserve = new List<string>();
        public AirPlan Air = new AirPlan();
        /// <summary>What was decided about supplies, for the log.</summary>
        public List<string> Supply = new List<string>();
        /// <summary>What the side is short of, for what leaves the depots and for convoys.</summary>
        public Demand Demand = new Demand();
    }

    /// <summary>Something of ours that needs ammunition or repair, as the logistics list has it.</summary>
    public class SupportNeed
    {
        /// <summary>Rearm or Repair.</summary>
        public OperationKind Kind;
        public string TargetId;
        public MapPoint Position;
        /// <summary>0 to 1.</summary>
        public float Urgency;
        /// <summary>The waiting units or damaged buildings.</summary>
        public List<string> Members = new List<string>();
    }

    /// <summary>Everything one side knows at one tick. Nothing else reaches the planner.</summary>
    public class PlannerInput
    {
        public string Faction;
        public float Now;
        /// <summary>GoalSolver.For(graph, Faction).</summary>
        public List<Goal> Goals = new List<Goal>();
        /// <summary>
        /// GoalSolver.For(graph, enemy), to know what to defend. Only mission goals on our own things are
        /// used, and never their positions.
        /// </summary>
        public List<Goal> EnemyGoals = new List<Goal>();
        public List<MissionSite> Sites = new List<MissionSite>();
        /// <summary>This side's, already updated for this tick.</summary>
        public SideMemory Memory;
        /// <summary>All own units, as in the SideReading.</summary>
        public List<OwnUnit> Units = new List<OwnUnit>();
        /// <summary>Unit ids the commander may not command: player or mission orders, holding.</summary>
        public HashSet<string> Busy = new HashSet<string>();
        /// <summary>This side's, already updated for this tick.</summary>
        public Geography Geography;
        public IDistanceProvider Distances;
        public IntelOptions Intel = new IntelOptions();
        public List<SupportNeed> Needs = new List<SupportNeed>();
        /// <summary>
        /// The commander attacks enemy supplies, defends its own and flies supply and repair aircraft.
        /// </summary>
        public bool Supply;
        /// <summary>Where enemy aircraft have lately been seen.</summary>
        public List<MapPoint> EnemyAircraft = new List<MapPoint>();
        /// <summary>A ground unit that waits for ammunition while no truck of ours is free, or null.</summary>
        public MapPoint? TruckNeed;
        /// <summary>Null if the commander does not direct aircraft.</summary>
        public AirForce Air;
        /// <summary>The mission's escalation level allows a nuclear weapon.</summary>
        public bool NuclearAllowed;
        /// <summary>Warheads the side has in store.</summary>
        public int Warheads;
        /// <summary>
        /// Unit id to the key of the attack at whose gathering place it has arrived, wherever it was put.
        /// </summary>
        public Dictionary<string, string> Waiting = new Dictionary<string, string>();
    }

    /// <summary>Starting values to tune. Times in seconds, distances in metres.</summary>
    public class PlannerOptions
    {
        /// <summary>Anti-armour over the known defenders needed to start an attack.</summary>
        public float AttackMargin = 1.3f;
        /// <summary>What an attack would like, and what it needs while the side only holds.</summary>
        public float DesiredMargin = 2f;
        /// <summary>Vehicles an attack or recon would like even against nothing.</summary>
        public int AttackUnits = 2;
        /// <summary>Vehicles left over after everything else go with the main attack.</summary>
        public bool SparesJoinAttack = true;
        /// <summary>A running operation is given up below this share of its minimum.</summary>
        public float AbortShare = 0.7f;
        public float DefendDesired = 1.5f;
        /// <summary>A rival must score this many times the running operation to replace it.</summary>
        public float KeepMargin = 1.25f;
        /// <summary>Attacks within this share of the best are chosen among at random.</summary>
        public float NearEqual = 0.95f;
        public float ReserveShare = 0.2f;
        /// <summary>One garrisoned base for every this many vehicles.</summary>
        public int VehiclesPerGarrison = 5;
        public float ThreatDistance = 6000f;
        /// <summary>Contact confidence that calls for a defence, and that keeps one going.</summary>
        public float ThreatConfidence = 0.2f;
        public float ThreatConfidenceKept = 0.1f;
        public float TravelScale = 900f;
        public float EmptyHalfLife = 600f;
        public float ExposurePenalty = 0.5f;
        public float AirDefencePenalty = 0.7f;
        /// <summary>Air defence inside the target's own area below this reach is just part of its garrison.</summary>
        public float LongAirRange = 8000f;
        public float Cooldown = 300f;
        /// <summary>This long with vehicles to spare before a suspended attack goes on.</summary>
        public float ResumeAfter = 180f;
        /// <summary>No other attack starts while one is suspended; after this long it is forgotten.</summary>
        public float SuspendLimit = 600f;
        public float MaxAttackSeconds = 1800f;
        public float MaxReconSeconds = 600f;
        /// <summary>
        /// This long on one air defence after another, and the drive to the current one, and an attack that
        /// can goes in under them.
        /// </summary>
        public float MaxSuppressSeconds = 1800f;
        /// <summary>This long without an attack and a holding side settles for AttackMargin.</summary>
        public float Patience = 600f;
        public int MaxRecon = 2;
        public float ReconShare = 0.3f;
        public float DefendBaseValue = 0.2f;
        public float DefendSiteValue = 0.1f;
        public float FactoryValue = 0.1f;
        public float ConvoyValue = 0.08f;
        /// <summary>A base no goal names, worth taking only while no goal can be attacked.</summary>
        public float OpportunityValue = 0.05f;
        public int ConvoySize = 3;
        public float ConvoySpread = 1500f;
        public float SupportValue = 0.1f;
        public int MaxSupport = 2;
        /// <summary>An enemy depot, dump or supply truck; a factory is worth at least this too.</summary>
        public float SupplyValue = 0.1f;
        /// <summary>A supply node is attacked even while a base no goal names could be taken.</summary>
        public bool RaidsBeforeBases;
        /// <summary>Our own depot, dump or factory under threat.</summary>
        public float DefendSupplyValue = 0.1f;
        /// <summary>Supply and repair aircraft up at once.</summary>
        public int SupportFlights = 1;
        /// <summary>This long waiting before an aircraft is put up for it.</summary>
        public float SupportFlightDelay = 90f;
        /// <summary>
        /// After one has gone up for a need the next waits this long, and one up longer no longer counts.
        /// </summary>
        public float SupportCooldown = 600f;
        /// <summary>A side with a smaller AI aircraft limit than this has one support aircraft at most.</summary>
        public int SupportManyFrom = 5;
        /// <summary>Rearm and repair jobs go to the top of the task list, under the defences.</summary>
        public bool SupportFirst;
        public float GatherRadius = 1500f;
        /// <summary>
        /// A group of air defences this strong in anti-air, or reaching this far, is jammed rather than
        /// destroyed; one being jammed stays so down to HeavyKept of the strength.
        /// </summary>
        public float HeavyAirDefence = 2f;
        public float HeavyAirReach = 15000f;
        public float HeavyKept = 0.7f;
        /// <summary>An air mission stays where it is until what it is about has moved this far.</summary>
        public float AirMove = 1500f;
        /// <summary>A base keeps its air cover this long after the threat to it has gone.</summary>
        public float CoverLinger = 120f;
        /// <summary>Enemy buildings side by side, or at a base, that are worth a nuclear weapon.</summary>
        public int NukeBuildings = 2;
        /// <summary>No nuclear strike with anything of ours this close; one that is up is withdrawn.</summary>
        public float NukeSafety = 3000f;
        /// <summary>A nuclear target outlasts the last warhead in store by this much.</summary>
        public float WarheadGrace = 600f;
        /// <summary>Aircraft wanted on each air cover, strike and DEAD mission.</summary>
        public int CapAircraft = 2;
        public int StrikeAircraft = 2;
        public int DeadAircraft = 2;
        /// <summary>This long at most with vehicles to spare in stock before they leave the depots.</summary>
        public float ReleaseHold = 120f;
        /// <summary>With this many to spare they leave at once.</summary>
        public int ReleaseSurplus = 8;
        /// <summary>The share of the starting funds that buying convoys leaves alone.</summary>
        public float ConvoyFloor = 0.5f;
        /// <summary>At least this long from one convoy bought to the next.</summary>
        public float ConvoyInterval = 300f;
        /// <summary>This long waiting for a truck before trucks are bought.</summary>
        public float ConvoyTruckDelay = 90f;
        /// <summary>Armour is bought for an attack before it is short of vehicles.</summary>
        public bool ConvoyEarly;
        /// <summary>The kinds of convoy it buys, the favourite first.</summary>
        public ConvoyKind[] ConvoyOrder =
            { ConvoyKind.AirDefence, ConvoyKind.Armour, ConvoyKind.Logistics, ConvoyKind.Mechanised };
        /// <summary>Enemy aircraft this close to an own place are a threat to it.</summary>
        public float AirWatch = 15000f;

        /// <summary>Whether long-range missiles are ever massed to get through air defences.</summary>
        public bool Saturate = true;
        /// <summary>Missiles sent for each one the defences over a target can take.</summary>
        public float SaturationMargin = 1.5f;
        /// <summary>Seconds an order to fire stands, for every launcher of it to make ready.</summary>
        public float LaunchHold = 60f;
        /// <summary>Seconds, at least, before a target is fired on again.</summary>
        public float LaunchRetry = 180f;
        /// <summary>Known vehicles this close (metres) that are worth a missile.</summary>
        public int LaunchMass = 4;
        public float LaunchMassRadius = 500f;
        /// <summary>Buildings this close (metres) make a cluster worth a nuclear warhead.</summary>
        public float LaunchClusterRadius = 2000f;
        /// <summary>The least value of an air defence worth a ballistic missile.</summary>
        public float LaunchMinValue = 5f;
        /// <summary>
        /// The most missiles sent on a defended target that is neither a building nor a ship; one that needs
        /// more to get through is left.
        /// </summary>
        public int LaunchVehicleSalvo = 8;

        /// <summary>
        /// A warship stands this share of its weapons' reach from what it covers or supports, and no farther
        /// than ShipStandoff (metres).
        /// </summary>
        public float ShipStandoffShare = 0.6f;
        public float ShipStandoff = 15000f;
        /// <summary>Over 1 keeps warships farther off both that and known enemies.</summary>
        public float ShipCaution = 1f;
        /// <summary>Kept beyond the reach of what a warship stays away from (metres).</summary>
        public float ShipMargin = 1000f;
        /// <summary>Longer reaches of enemy guns ashore and at sea are not stayed out of (metres).</summary>
        public float ShipCoastReach = 10000f;
        public float ShipSeaReach = 20000f;
        /// <summary>Between two warships' stations (metres).</summary>
        public float ShipSpacing = 600f;
        /// <summary>A warship is not moved less far than this (metres): it turns too widely.</summary>
        public float ShipLeg = 1500f;
        /// <summary>Between the places a warship may turn at on a way round land (metres).</summary>
        public float ShipGrid = 2000f;

        public PlannerOptions Copy()
        {
            return (PlannerOptions)MemberwiseClone();
        }
    }
}
