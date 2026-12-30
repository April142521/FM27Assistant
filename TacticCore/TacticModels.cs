using System;
using System.Collections.Generic;

namespace FM27Assistant.TacticCore
{
    /// <summary>
    /// Exact numeric mirror of FM.UI.Formation (60 active formations; excludes NotInUse and sentinels).
    /// </summary>
    public enum FmFormation : int
    {
        NotSet = 0,
        Formation532WB = 2,
        Formation442 = 3,
        Formation433DMWide = 4,
        Formation424Wide = 5,
        Formation352 = 6,
        Formation442DiamondNarrow = 7,
        Formation451 = 8,
        Formation343 = 9,
        Formation3412 = 10,
        Formation3421 = 11,
        Formation4321Narrow = 12,
        Formation4312Narrow = 14,
        Formation541DiamondWB = 15,
        Formation4411 = 16,
        Formation4231Narrow = 18,
        Formation41311DMNarrow = 19,
        Formation4132DMNarrow = 20,
        Formation4231Wide = 21,
        Formation4222DM = 22,
        Formation4332DMWide = 23,
        Formation4222DMNarrow = 24,
        Formation31312DM = 25,
        Formation433DMNarrow = 26,
        Formation4321DMNarrow = 27,
        Formation424DMWide = 28,
        Formation4231DMWide = 29,
        Formation5122DMWB = 30,
        Formation3421DM = 31,
        Formation4141DM = 32,
        Formation44112DM = 33,
        Formation3232DM = 34,
        Formation343DMWide = 35,
        Formation433Narrow = 36,
        Formation424 = 37,
        Formation541 = 38,
        Formation4123Narrow = 39,
        Formation4231DMNarrow = 40,
        Formation5212WB = 41,
        Formation5122DMNarrow = 42,
        Formation235 = 43,
        Formation244 = 44,
        Formation325 = 45,
        Formation334 = 46,
        Formation523Narrow = 47,
        Formation4141DMAsymmetricAMR = 50,
        Formation4240DMWide = 51,
        Formation4132DM = 52,
        Formation4141DMAsymmetricAML = 53,
        Formation4231DM = 54,
        Formation42310DM = 55,
        Formation5131DMWB = 56,
        Formation541DM = 57,
        Formation5410DM = 58,
        Formation5221WB = 59,
        Formation3142DM = 60,
        Formation523WBWide = 61,
        Formation4222AMNarrow = 62,
        Formation343DMNarrow = 63,
        Formation5212DMWB = 64,
        Formation3241 = 65
    }

    /// <summary>
    /// Exact numeric mirror of FM.UI.FMPositionHelper.PositionID (24 on-pitch positions).
    /// </summary>
    public enum FmPositionId : int
    {
        None = 0,
        GK = 1,
        DR = 2,
        DCR = 3,
        DC = 4,
        DCL = 5,
        DL = 6,
        WBR = 7,
        DMR = 8,
        DMC = 9,
        DML = 10,
        WBL = 11,
        MR = 12,
        MCR = 13,
        MC = 14,
        MCL = 15,
        ML = 16,
        AMR = 17,
        AMCR = 18,
        AMC = 19,
        AMCL = 20,
        AML = 21,
        STR = 22,
        ST = 23,
        STL = 24
    }

    /// <summary>
    /// Exact bitmask mirror of FM.UI.InPossessionRole (50 active IP roles).
    /// </summary>
    public enum FmIpRole : ulong
    {
        NoRole = 0UL,
        Goalkeeper = 1UL,
        BallPlayingGoalkeeper = 4096UL,
        NoNonsenseGoalkeeper = 9007199254740992UL,
        FullBack = 4UL,
        WingBack = 8UL,
        NoNonsenseFullBack = 68719476736UL,
        AdvancedWingBack = 274877906944UL,
        InsideWingBack = 17592186044416UL,
        InsideFullBack = 4503599627370496UL,
        PlaymakingWingBack = 36028797018963968UL,
        CentreBack = 2UL,
        AdvancedCentreBack = 16384UL,
        BallPlayingCentreBack = 16777216UL,
        NoNonsenseCentreBack = 536870912UL,
        WideCentreBack = 2251799813685248UL,
        OverlappingCentreBack = 18014398509481984UL,
        MidfieldPlaymaker = 144115188075855872UL,
        DefensiveMidfielder = 16UL,
        CentralMidfielder = 32UL,
        DeepLyingPlaymaker = 32768UL,
        BoxToBoxMidfielder = 65536UL,
        BallWinningMidfielder = 268435456UL,
        Anchor = 8589934592UL,
        HalfBack = 34359738368UL,
        Enganche = 137438953472UL,
        Regista = 549755813888UL,
        BoxToBoxPlaymaker = 70368744177664UL,
        Mezzala = 140737488355328UL,
        SegundoVolante = 1125899906842624UL,
        WideMidfielder = 64UL,
        Winger = 128UL,
        AttackingMidfielder = 512UL,
        ChannelMidfielder = 72057594037927936UL,
        AdvancedPlaymaker = 131072UL,
        InsideForward = 134217728UL,
        InsideWinger = 562949953421312UL,
        DefensiveWinger = 1073741824UL,
        FreeRole = 4294967296UL,
        WideTargetForward = 4398046511104UL,
        PlaymakingWinger = 8796093022208UL,
        WideForward = 35184372088832UL,
        WideCentralMidfielder = 281474976710656UL,
        DeepLyingForward = 1024UL,
        CentreForward = 2048UL,
        TargetForward = 262144UL,
        Poacher = 524288UL,
        CompleteForward = 1048576UL,
        ChannelForward = 2147483648UL,
        FalseNine = 1099511627776UL,
        SecondStriker = 2199023255552UL
    }

    /// <summary>
    /// Exact bitmask mirror of FM.UI.OutOfPossessionRole (39 active OOP roles).
    /// </summary>
    public enum FmOopRole : ulong
    {
        OPNoRole = 0UL,
        OPGoalkeeper = 1UL,
        OPSweeperKeeper = 2UL,
        OPLineKeeper = 4UL,
        OPCentreBack = 8UL,
        OPStoppingCentreBack = 16UL,
        OPCoveringCentreBack = 32UL,
        OPWideCentreBack = 64UL,
        OPStoppingWideCentreBack = 128UL,
        OPCoveringWideCentreBack = 256UL,
        OPFullBack = 512UL,
        OPPressingFullBack = 1024UL,
        OPHoldingFullBack = 2048UL,
        OPWingBack = 4096UL,
        OPPressingWingBack = 8192UL,
        OPHoldingWingBack = 16384UL,
        OPDefensiveMidfielder = 32768UL,
        OPDroppingDefensiveMidfielder = 65536UL,
        OPPressingDefensiveMidfielder = 131072UL,
        OPScreeningDefensiveMidfielder = 262144UL,
        OPWideCoverDefensiveMidfielder = 524288UL,
        OPCentralMidfielder = 1048576UL,
        OPPressingCentralMidfielder = 134217728UL,
        OPScreeningCentralMidfielder = 268435456UL,
        OPWideCoverCentralMidfielder = 536870912UL,
        OPAttackingMidfielder = 1073741824UL,
        OPTrackingAttackingMidfielder = 2147483648UL,
        OPCentralOutletAttackingMidfielder = 4294967296UL,
        OPSplittingOutletAttackingMidfielder = 8589934592UL,
        OPWideMidfielder = 34359738368UL,
        OPTrackingWideMidfielder = 68719476736UL,
        OPWideOutletWideMidfielder = 137438953472UL,
        OPWinger = 274877906944UL,
        OPTrackingWinger = 549755813888UL,
        OPInsideOutletWinger = 1099511627776UL,
        OPWideOutletWinger = 2199023255552UL,
        OPCentreForward = 4398046511104UL,
        OPTrackingCentreForward = 8796093022208UL,
        OPCentralOutletCentreForward = 17592186044416UL,
        OPSplittingOutletCentreForward = 35184372088832UL
    }

    /// <summary>
    /// Exact numeric mirror of FM.UI.TacticMentalities.
    /// </summary>
    public enum FmMentality : int
    {
        None = 0,
        VeryDefensive = 1,
        Defensive = 2,
        Cautious = 3,
        Balanced = 4,
        Positive = 5,
        Attacking = 6,
        VeryAttacking = 7
    }

    /// <summary>
    /// Exact numeric mirror of FM.UI.TacticTeamInstructions.
    /// </summary>
    public enum FmTeamInstruction : int
    {
        Invalid = -1,
        Formation = 0,
        PassingDirectness = 1,
        PassingVerticality = 2,
        AttackingTransition = 3,
        TeamWidth = 4,
        CreativeFreedom = 5,
        PlayForSetPieces = 6,
        TimeWasting = 7,
        LineOfEngagement = 8,
        DefensiveLine = 9,
        PressingTrigger = 10,
        DefensiveTransition = 11,
        Tackling = 12,
        TacticalStyle = 13,
        Mentality = 14,
        DefensiveLineBehaviour = 15,
        GoalkeeperDistributionTarget = 16,
        GoalkeeperDistributionSpeed = 17,
        Patience = 18,
        Dribbling = 19,
        PassReception = 20,
        Tempo = 21,
        CrossEngagement = 22,
        PreventShortGKDistribution = 23,
        BuildUpStrategy = 24,
        PressingTrap = 25,
        CrossingStyle = 26,
        ShotsFromDistance = 27,
        SupportingRuns = 28,
        GoalKicks = 29,
        ProgressThrough = 30,
        SupportingRunsSecondary = 31,
        GoalkeeperUpForAttackingSetPieces = 32,
        SupportingRunsCombined = 100
    }

    /// <summary>
    /// Exact uint ID mirror of FM.UI.TacticTeamInstructionOptions.
    /// </summary>
    public enum FmTeamInstructionOption : uint
    {
        None = 0u,
        PassingStyleMuchShorter = 1985571685u,
        PassingStyleShorter = 1146434657u,
        PassingDirectnessNone = 1483944022u,
        PassingStyleMoreDirect = 2019653698u,
        PassingStyleMuchMoreDirect = 1867543624u,

        MuchLowerTempo = 1498756423u,
        LowerTempo = 1311996258u,
        TempoNone = 1496610426u,
        HigherTempo = 1345339954u,
        MuchHigherTempo = 543778113u,

        WasteTimeLessOften = 1315850041u,
        WasteTimeStandard = 1329030726u,
        WasteTimeMoreOften = 1733973351u,

        AttackTransitionCounter = 1734436950u,
        AttackingTransitionNone = 846284410u,
        AttackTransitionHoldShape = 1450726497u,

        SetupMuchNarrowerInPossession = 1716541542u,
        SetupNarrowerInPossession = 1111652208u,
        TeamWidthNone = 1951095402u,
        SetupWiderInPossession = 1244744824u,
        SetupMuchWiderInPossession = 1347573861u,

        PlayForSetPieces = 896626297u,
        PlayForSetPiecesNone = 1869829494u,
        GoalkeeperUpForAttackingSetPieces = 1968654134u,
        GoalkeeperUpForAttackingSetPiecesNone = 1466265977u,

        BeMoreExpressive = 1297429358u,
        CreativeFreedomNone = 1934574368u,
        BeMoreDisciplined = 1752052821u,

        PlayThroughPress = 1365857100u,
        BuildUpStrategyNone = 1732331848u,
        BypassPress = 1702379875u,

        GoalKicksShort = 1730167140u,
        GoalKicksNone = 1248478788u,
        GoalKicksLong = 1749839698u,

        GKDistributionPaceSlow = 1936095309u,
        GKDistributionPaceNone = 842232368u,
        GKDistributionPaceQuick = 1380137303u,

        GKDistributionTargetNone = 1398290509u,
        SupportingRunsCombinedBalanced = 1951347788u,

        RunAtDefence = 1313559094u,
        DribblingNone = 1480870768u,
        DribbleLess = 946684999u,

        ProgressThroughNone = 1800754547u,

        PassingReceptionIntoSpace = 1987666283u,
        PassReceptionNone = 1196126273u,
        PassingReceptionIntoFeet = 1817268034u,

        WorkBallIntoBox = 1196903216u,
        PatienceNone = 1364668513u,
        HitEarlyCrosses = 844190326u,

        ShotsFromDistanceNone = 1951290700u,

        CrossingNone = 1817334343u,
        LowCrosses = 542589235u,
        FloatCrosses = 1649964405u,
        WhippedCrosses = 1850439286u,

        LineOfEngagementHigh = 2033537859u,
        LineOfEngagementMid = 1196979288u,
        LineOfEngagementLow = 927550517u,

        DefensiveLineMuchHigher = 1735747406u,
        DefensiveLineHigherDefensiveLine = 1329018200u,
        DefensiveLineStandard = 894978671u,
        DefensiveLineDeeper = 807423041u,
        DefensiveLineMuchDeeper = 2003456321u,

        HoldLine = 825575765u,
        DefensiveLineSecondaryStandard = 1397124971u,
        DropOff = 1466132292u,

        PressingIntensityMuchLower = 1500664391u,
        PressingIntensityLower = 1985168495u,
        PressingIntensityNone = 1313689463u,
        PressingIntensityHigher = 2000905329u,
        PressingIntensityMuchHigher = 1450268022u,

        DefenceTransitionCounterpress = 928473934u,
        DefensiveTransitionNone = 1396068403u,
        DefenceTransitionRegroup = 2001753209u,

        GetStuckIn = 1498428227u,
        TacklingNone = 1297249398u,
        StayOnFeet = 896480825u,

        PreventShortGKDistribution = 1748587383u,
        PreventShortGKDistributionNone = 1667524405u,

        PressingTrapNone = 844782149u,
        CrossEngagementNone = 1097682775u
    }

    public enum SquadTier
    {
        FirstTeam = 0,
        ReserveOrU21 = 1,
        YouthU18 = 2
    }

    public sealed class PlayerAttributes
    {
        // Technical (14)
        public int Corners { get; set; } = 10;
        public int Crossing { get; set; } = 10;
        public int Dribbling { get; set; } = 10;
        public int Finishing { get; set; } = 10;
        public int FirstTouch { get; set; } = 10;
        public int FreeKickTaking { get; set; } = 10;
        public int Heading { get; set; } = 10;
        public int LongShots { get; set; } = 10;
        public int LongThrows { get; set; } = 10;
        public int Marking { get; set; } = 10;
        public int Passing { get; set; } = 10;
        public int PenaltyTaking { get; set; } = 10;
        public int Tackling { get; set; } = 10;
        public int Technique { get; set; } = 10;

        // Mental (14)
        public int Aggression { get; set; } = 10;
        public int Anticipation { get; set; } = 10;
        public int Bravery { get; set; } = 10;
        public int Composure { get; set; } = 10;
        public int Concentration { get; set; } = 10;
        public int Decisions { get; set; } = 10;
        public int Determination { get; set; } = 10;
        public int Flair { get; set; } = 10;
        public int Leadership { get; set; } = 10;
        public int OffTheBall { get; set; } = 10;
        public int Positioning { get; set; } = 10;
        public int Teamwork { get; set; } = 10;
        public int Vision { get; set; } = 10;
        public int WorkRate { get; set; } = 10;

        // Physical (8)
        public int Acceleration { get; set; } = 10;
        public int Agility { get; set; } = 10;
        public int Balance { get; set; } = 10;
        public int JumpingReach { get; set; } = 10;
        public int NaturalFitness { get; set; } = 10;
        public int Pace { get; set; } = 10;
        public int Stamina { get; set; } = 10;
        public int Strength { get; set; } = 10;

        // Goalkeeping (13)
        public int AerialReach { get; set; } = 10;
        public int CommandOfArea { get; set; } = 10;
        public int Communication { get; set; } = 10;
        public int Eccentricity { get; set; } = 10;
        public int Handling { get; set; } = 10;
        public int Kicking { get; set; } = 10;
        public int OneOnOnes { get; set; } = 10;
        public int Punching { get; set; } = 10;
        public int Reflexes { get; set; } = 10;
        public int RushingOut { get; set; } = 10;
        public int Throwing { get; set; } = 10;
        public int GkFirstTouch { get; set; } = 10;
        public int GkPassing { get; set; } = 10;

        // Footedness (1..20)
        public int LeftFoot { get; set; } = 10;
        public int RightFoot { get; set; } = 18;
    }

    public sealed class SquadPlayer
    {
        public int PersonUid { get; set; }
        public string Name { get; set; } = "";
        public int Age { get; set; } = 23;
        public SquadTier Tier { get; set; } = SquadTier.FirstTeam;
        public int SourceTeamUid { get; set; }
        public PlayerAttributes Attrs { get; set; } = new PlayerAttributes();
        public int[] PositionFamiliarity { get; set; } = new int[25];

        public bool IsInjured { get; set; }
        public int InjuryDaysRemaining { get; set; }
        public bool IsSuspended { get; set; }
        public int ConditionPct { get; set; } = 100;
        public bool IsHeavyFatigue { get; set; }

        public bool IsLoanedIn { get; set; }
        public bool IsLoanedOut { get; set; }
        public bool IsTrialist { get; set; }
        public bool IsTransferListed { get; set; }
        public bool IsLeaving { get; set; }
        public bool IsIneligible { get; set; }

        public int GetFamiliarity(FmPositionId pos)
        {
            int idx = (int)pos;
            if (PositionFamiliarity == null || idx <= 0 || idx >= PositionFamiliarity.Length)
                return 0;
            return PositionFamiliarity[idx];
        }

        public string TierTag()
        {
            if (Tier == SquadTier.ReserveOrU21) return "[U21]";
            if (Tier == SquadTier.YouthU18) return "[U18]";
            return "";
        }
    }

    public sealed class SquadSnapshot
    {
        public int ClubUid { get; set; }
        public int FirstTeamUid { get; set; }
        public string ClubName { get; set; } = "";
        public string CapturedAtIso { get; set; } = "";
        public List<SquadPlayer> Players { get; set; } = new List<SquadPlayer>();
    }

    public sealed class EvolutionOptions
    {
        public bool AllowAsymmetric { get; set; } = true;
        public bool IncludeYouthAndReserves { get; set; } = true;
        public bool UseMetaEngine { get; set; } = true;
        public int Seed { get; set; } = 20261225;
        public int Generations { get; set; } = 35;
        public int PopulationSize { get; set; } = 60;
        public int InjuryExcludeDays { get; set; } = 28;
    }

    public sealed class TeamInstructionPlan
    {
        public FmMentality Mentality { get; set; } = FmMentality.Positive;
        public Dictionary<FmTeamInstruction, FmTeamInstructionOption> Options { get; set; } =
            new Dictionary<FmTeamInstruction, FmTeamInstructionOption>();

        public FmTeamInstructionOption Get(FmTeamInstruction key, FmTeamInstructionOption fallback = FmTeamInstructionOption.None)
        {
            return Options != null && Options.TryGetValue(key, out var val) ? val : fallback;
        }

        public TeamInstructionPlan Clone()
        {
            var copy = new TeamInstructionPlan { Mentality = Mentality };
            if (Options != null)
            {
                foreach (var kv in Options)
                    copy.Options[kv.Key] = kv.Value;
            }
            return copy;
        }
    }

    public sealed class EvolvedSlot
    {
        public int SlotIndex { get; set; }
        public int PlayerUid { get; set; }
        public string PlayerName { get; set; } = "";
        public SquadTier PlayerTier { get; set; }
        public FmPositionId IpPos { get; set; }
        public FmPositionId OopPos { get; set; }
        public FmIpRole IpRole { get; set; }
        public FmOopRole OopRole { get; set; }
        public double IpEff { get; set; }
        public double OopEff { get; set; }
        public double CombinedEff { get; set; }
        public int IpFamiliarity { get; set; }
        public int OopFamiliarity { get; set; }
        public string MetaAttrsTag { get; set; } = "";
    }

    public sealed class BenchedStarInfo
    {
        public int PlayerUid { get; set; }
        public string Name { get; set; } = "";
        public SquadTier Tier { get; set; }
        public int IntrinsicRank { get; set; }
        public double BestScore { get; set; }
        public string Reason { get; set; } = "";
    }

    public sealed class RecruitmentGap
    {
        public FmPositionId TargetPos { get; set; }
        public string ProfileSummary { get; set; } = "";
        public double CurrentWeakestScore { get; set; }
        public double EstimatedGain { get; set; }
    }

    public sealed class EvolvedTactic
    {
        public int Rank { get; set; }
        public FmFormation IpFormation { get; set; }
        public FmFormation OopFormation { get; set; }
        public EvolvedSlot[] Slots { get; set; } = new EvolvedSlot[11];
        public TeamInstructionPlan Instructions { get; set; } = new TeamInstructionPlan();

        public double TotalScore { get; set; }
        public double StarterEffScore { get; set; }
        public double StarPreservationScore { get; set; }
        public double StructureSynergyScore { get; set; }
        public double TiFitScore { get; set; }
        public double AvgStarterFitPct { get; set; }
        public int StarsOnPitch { get; set; }
        public int TotalTrackedStars { get; set; }
        public int YouthPromotedCount { get; set; }
        public bool UsedMetaEngine { get; set; } = true;
        public int LowFamiliarityCount { get; set; }

        public List<BenchedStarInfo> BenchedStars { get; set; } = new List<BenchedStarInfo>();
        public List<RecruitmentGap> RecruitmentGaps { get; set; } = new List<RecruitmentGap>();
        public string SummaryLine { get; set; } = "";
    }

    public sealed class EvolvedTacticState
    {
        public int ClubUid { get; set; }
        public int TeamUid { get; set; }
        public int TacticSlot { get; set; } = 1;
        public bool UseMetaEngine { get; set; } = true;
        public FmFormation IpFormation { get; set; }
        public FmFormation OopFormation { get; set; }
        public EvolvedSlot[] Slots { get; set; } = new EvolvedSlot[11];
        public TeamInstructionPlan Instructions { get; set; } = new TeamInstructionPlan();
        public string SavedAtIso { get; set; } = "";

        public static EvolvedTacticState FromEvolved(EvolvedTactic tactic, int clubUid, int teamUid, int slot)
        {
            var copySlots = new EvolvedSlot[11];
            for (int i = 0; i < 11 && tactic.Slots != null && i < tactic.Slots.Length; i++)
            {
                var s = tactic.Slots[i];
                if (s == null) continue;
                copySlots[i] = new EvolvedSlot
                {
                    SlotIndex = s.SlotIndex,
                    PlayerUid = s.PlayerUid,
                    PlayerName = s.PlayerName,
                    PlayerTier = s.PlayerTier,
                    IpPos = s.IpPos,
                    OopPos = s.OopPos,
                    IpRole = s.IpRole,
                    OopRole = s.OopRole,
                    IpEff = s.IpEff,
                    OopEff = s.OopEff,
                    CombinedEff = s.CombinedEff,
                    IpFamiliarity = s.IpFamiliarity,
                    OopFamiliarity = s.OopFamiliarity,
                    MetaAttrsTag = s.MetaAttrsTag
                };
            }
            return new EvolvedTacticState
            {
                ClubUid = clubUid,
                TeamUid = teamUid,
                TacticSlot = slot,
                UseMetaEngine = tactic.UsedMetaEngine,
                IpFormation = tactic.IpFormation,
                OopFormation = tactic.OopFormation,
                Slots = copySlots,
                Instructions = tactic.Instructions != null ? tactic.Instructions.Clone() : new TeamInstructionPlan(),
                SavedAtIso = DateTime.UtcNow.ToString("o")
            };
        }
    }
}
