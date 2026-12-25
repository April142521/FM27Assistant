using System;
using System.Collections.Generic;
using System.Linq;

namespace FM27Assistant.TacticCore
{
    public readonly struct PitchCoord
    {
        public readonly int Row; // 0=GK, 1=D, 2=DM/WB, 3=M, 4=AM, 5=ST
        public readonly int Col; // 0=L, 1=CL, 2=C, 3=CR, 4=R

        public PitchCoord(int row, int col)
        {
            Row = row;
            Col = col;
        }
    }

    public sealed class FormationDef
    {
        public FmFormation Id { get; }
        public string CodeName { get; }
        public string DisplayName { get; }
        public FmPositionId[] Slots { get; } // Canonical 0..10 (Slots[0] == GK)
        public bool IsAsymmetric { get; }
        public bool PassesOopDefensiveFloor { get; }

        public FormationDef(FmFormation id, string displayName, FmPositionId[] slots)
        {
            Id = id;
            CodeName = id.ToString();
            DisplayName = displayName;
            Slots = slots;
            IsAsymmetric = ComputeIsAsymmetric(slots);
            PassesOopDefensiveFloor = ComputeOopDefensiveFloor(slots);
        }

        private static bool ComputeIsAsymmetric(FmPositionId[] slots)
        {
            var coordSet = new HashSet<(int Row, int Col)>();
            for (int i = 1; i < slots.Length; i++)
            {
                var c = FormationCatalog.GetCoord(slots[i]);
                coordSet.Add((c.Row, c.Col));
            }
            foreach (var (row, col) in coordSet)
            {
                int mirrorCol = 4 - col;
                if (!coordSet.Contains((row, mirrorCol)))
                    return true;
            }
            return false;
        }

        private static bool ComputeOopDefensiveFloor(FmPositionId[] slots)
        {
            int row1Count = 0;
            int cbCount = 0;
            int wbCount = 0;
            int leftFlankDefMid = 0;
            int rightFlankDefMid = 0;
            int centralSpine = 0;

            for (int i = 1; i < slots.Length; i++)
            {
                var pos = slots[i];
                var c = FormationCatalog.GetCoord(pos);

                if (c.Row == 1) row1Count++;
                if (pos == FmPositionId.DCL || pos == FmPositionId.DC || pos == FmPositionId.DCR)
                    cbCount++;
                if (pos == FmPositionId.WBL || pos == FmPositionId.WBR)
                    wbCount++;

                if (c.Row >= 1 && c.Row <= 3)
                {
                    if (c.Col == 0) leftFlankDefMid++;
                    if (c.Col == 4) rightFlankDefMid++;
                }

                if ((c.Row == 2 || c.Row == 3) && c.Col >= 1 && c.Col <= 3)
                    centralSpine++;
            }

            bool backLineOk = row1Count >= 3 || (cbCount >= 3 && wbCount >= 2);
            return backLineOk && cbCount >= 2 && leftFlankDefMid >= 1 && rightFlankDefMid >= 1 && centralSpine >= 1;
        }
    }

    public readonly struct FormationPair
    {
        public readonly FormationDef Ip;
        public readonly FormationDef Oop;
        public readonly int MaxSlotDistance;
        public readonly int TotalSlotDistance;

        public FormationPair(FormationDef ip, FormationDef oop, int maxSlotDistance, int totalSlotDistance)
        {
            Ip = ip;
            Oop = oop;
            MaxSlotDistance = maxSlotDistance;
            TotalSlotDistance = totalSlotDistance;
        }
    }

    /// <summary>
    /// Canonical catalog of all 60 active FM27 formations and legal IP/OOP dual-phase pairings.
    /// Canonical slot order: Slot 0 = GK, Slots 1..10 ordered back-to-front, left-to-right.
    /// (Reconciled against FM27's live slot ordering during Stage 0 capture if any shape differs.)
    /// </summary>
    public static class FormationCatalog
    {
        private static readonly PitchCoord[] Coords = BuildCoords();
        private static readonly List<FormationDef> FormationsList = BuildAllFormations();
        private static readonly Dictionary<FmFormation, FormationDef> ById =
            FormationsList.ToDictionary(f => f.Id);

        private static readonly IReadOnlyList<FormationPair> LegalPairsAll = BuildLegalPairs(allowAsymmetric: true);
        private static readonly IReadOnlyList<FormationPair> LegalPairsSym = BuildLegalPairs(allowAsymmetric: false);

        public static IReadOnlyList<FormationDef> AllFormations => FormationsList;

        public static PitchCoord GetCoord(FmPositionId pos)
        {
            int idx = (int)pos;
            if (idx <= 0 || idx >= Coords.Length) return new PitchCoord(0, 2);
            return Coords[idx];
        }

        public static int GridDistance(FmPositionId a, FmPositionId b)
        {
            var ca = GetCoord(a);
            var cb = GetCoord(b);
            return Math.Abs(ca.Row - cb.Row) + Math.Abs(ca.Col - cb.Col);
        }

        public static FormationDef Get(FmFormation id)
        {
            return ById.TryGetValue(id, out var def) ? def : null;
        }

        public static IReadOnlyList<FormationPair> GetLegalPairs(bool allowAsymmetric)
        {
            return allowAsymmetric ? LegalPairsAll : LegalPairsSym;
        }

        public static bool IsCanonicalPairLegal(FormationDef ip, FormationDef oop)
        {
            return TryEvaluatePair(ip, oop, out _, out _);
        }

        private static bool TryEvaluatePair(FormationDef ip, FormationDef oop, out int maxDist, out int totalDist)
        {
            maxDist = 0;
            totalDist = 0;
            if (ip == null || oop == null) return false;
            if (!oop.PassesOopDefensiveFloor) return false;
            if (ip.Slots[0] != FmPositionId.GK || oop.Slots[0] != FmPositionId.GK) return false;

            for (int i = 1; i < 11; i++)
            {
                var a = GetCoord(ip.Slots[i]);
                var b = GetCoord(oop.Slots[i]);
                int dRow = Math.Abs(a.Row - b.Row);
                int dCol = Math.Abs(a.Col - b.Col);
                int manhattan = dRow + dCol;
                if (dRow > 2 || dCol > 1 || manhattan > 2)
                    return false;

                if (manhattan > maxDist) maxDist = manhattan;
                totalDist += manhattan;
            }
            return true;
        }

        private static IReadOnlyList<FormationPair> BuildLegalPairs(bool allowAsymmetric)
        {
            var result = new List<FormationPair>();
            foreach (var ip in FormationsList)
            {
                if (!allowAsymmetric && ip.IsAsymmetric) continue;
                foreach (var oop in FormationsList)
                {
                    if (!allowAsymmetric && oop.IsAsymmetric) continue;
                    if (TryEvaluatePair(ip, oop, out int maxD, out int totD))
                        result.Add(new FormationPair(ip, oop, maxD, totD));
                }
            }
            return result;
        }

        private static PitchCoord[] BuildCoords()
        {
            var arr = new PitchCoord[25];
            arr[(int)FmPositionId.GK] = new PitchCoord(0, 2);

            arr[(int)FmPositionId.DL] = new PitchCoord(1, 0);
            arr[(int)FmPositionId.DCL] = new PitchCoord(1, 1);
            arr[(int)FmPositionId.DC] = new PitchCoord(1, 2);
            arr[(int)FmPositionId.DCR] = new PitchCoord(1, 3);
            arr[(int)FmPositionId.DR] = new PitchCoord(1, 4);

            arr[(int)FmPositionId.WBL] = new PitchCoord(2, 0);
            arr[(int)FmPositionId.DML] = new PitchCoord(2, 1);
            arr[(int)FmPositionId.DMC] = new PitchCoord(2, 2);
            arr[(int)FmPositionId.DMR] = new PitchCoord(2, 3);
            arr[(int)FmPositionId.WBR] = new PitchCoord(2, 4);

            arr[(int)FmPositionId.ML] = new PitchCoord(3, 0);
            arr[(int)FmPositionId.MCL] = new PitchCoord(3, 1);
            arr[(int)FmPositionId.MC] = new PitchCoord(3, 2);
            arr[(int)FmPositionId.MCR] = new PitchCoord(3, 3);
            arr[(int)FmPositionId.MR] = new PitchCoord(3, 4);

            arr[(int)FmPositionId.AML] = new PitchCoord(4, 0);
            arr[(int)FmPositionId.AMCL] = new PitchCoord(4, 1);
            arr[(int)FmPositionId.AMC] = new PitchCoord(4, 2);
            arr[(int)FmPositionId.AMCR] = new PitchCoord(4, 3);
            arr[(int)FmPositionId.AMR] = new PitchCoord(4, 4);

            arr[(int)FmPositionId.STL] = new PitchCoord(5, 1);
            arr[(int)FmPositionId.ST] = new PitchCoord(5, 2);
            arr[(int)FmPositionId.STR] = new PitchCoord(5, 3);
            return arr;
        }

        private static FormationDef F(FmFormation id, string display,
            FmPositionId s1, FmPositionId s2, FmPositionId s3, FmPositionId s4, FmPositionId s5,
            FmPositionId s6, FmPositionId s7, FmPositionId s8, FmPositionId s9, FmPositionId s10)
        {
            return new FormationDef(id, display, new[]
            {
                FmPositionId.GK, s1, s2, s3, s4, s5, s6, s7, s8, s9, s10
            });
        }

        private static List<FormationDef> BuildAllFormations()
        {
            const FmPositionId DL = FmPositionId.DL, DCL = FmPositionId.DCL, DC = FmPositionId.DC, DCR = FmPositionId.DCR, DR = FmPositionId.DR;
            const FmPositionId WBL = FmPositionId.WBL, DML = FmPositionId.DML, DMC = FmPositionId.DMC, DMR = FmPositionId.DMR, WBR = FmPositionId.WBR;
            const FmPositionId ML = FmPositionId.ML, MCL = FmPositionId.MCL, MC = FmPositionId.MC, MCR = FmPositionId.MCR, MR = FmPositionId.MR;
            const FmPositionId AML = FmPositionId.AML, AMCL = FmPositionId.AMCL, AMC = FmPositionId.AMC, AMCR = FmPositionId.AMCR, AMR = FmPositionId.AMR;
            const FmPositionId STL = FmPositionId.STL, ST = FmPositionId.ST, STR = FmPositionId.STR;

            return new List<FormationDef>
            {
                // Back-5 / WingBack systems
                F(FmFormation.Formation532WB, "5-3-2 WB",             WBL, DCL, DC, DCR, WBR, MCL, MC, MCR, STL, STR),
                F(FmFormation.Formation541DiamondWB, "5-4-1 Diamond WB", WBL, DCL, DC, DCR, WBR, DMC, MCL, MCR, AMC, ST),
                F(FmFormation.Formation5122DMWB, "5-1-2-2 DM WB",     WBL, DCL, DC, DCR, WBR, DMC, MCL, MCR, STL, STR),
                F(FmFormation.Formation541, "5-4-1",                  DL,  DCL, DC, DCR, DR,  ML,  MCL, MCR, MR,  ST),
                F(FmFormation.Formation5212WB, "5-2-1-2 WB",          WBL, DCL, DC, DCR, WBR, MCL, MCR, AMC, STL, STR),
                F(FmFormation.Formation5122DMNarrow, "5-1-2-2 DM Narrow", DL, DCL, DC, DCR, DR, DMC, MCL, MCR, STL, STR),
                F(FmFormation.Formation523Narrow, "5-2-3 Narrow",     DL,  DCL, DC, DCR, DR,  MCL, MCR, STL, ST,  STR),
                F(FmFormation.Formation5131DMWB, "5-1-3-1 DM WB",     WBL, DCL, DC, DCR, WBR, DMC, MCL, MC,  MCR, ST),
                F(FmFormation.Formation541DM, "5-4-1 DM",             DL,  DCL, DC, DCR, DR,  ML,  DML, DMR, MR,  ST),
                F(FmFormation.Formation5410DM, "5-4-1-0 DM",          DL,  DCL, DC, DCR, DR,  ML,  DML, DMR, MR,  AMC),
                F(FmFormation.Formation5221WB, "5-2-2-1 WB",          WBL, DCL, DC, DCR, WBR, MCL, MCR, AMCL, AMCR, ST),
                F(FmFormation.Formation523WBWide, "5-2-3 WB Wide",    WBL, DCL, DC, DCR, WBR, MCL, MCR, AML, ST,  AMR),
                F(FmFormation.Formation5212DMWB, "5-2-1-2 DM WB",     WBL, DCL, DC, DCR, WBR, DML, DMR, AMC, STL, STR),

                // Back-3 systems
                F(FmFormation.Formation352, "3-5-2",                  ML,  DCL, DC, DCR, MR,  MCL, MC,  MCR, STL, STR),
                F(FmFormation.Formation343, "3-4-3",                  ML,  DCL, DC, DCR, MR,  MCL, MCR, STL, ST,  STR),
                F(FmFormation.Formation3412, "3-4-1-2",               ML,  DCL, DC, DCR, MR,  MCL, MCR, AMC, STL, STR),
                F(FmFormation.Formation3421, "3-4-2-1",               ML,  DCL, DC, DCR, MR,  MCL, MCR, AMCL, AMCR, ST),
                F(FmFormation.Formation31312DM, "3-1-3-1-2 DM",       ML,  DCL, DC, DCR, MR,  DMC, MC,  AMC, STL, STR),
                F(FmFormation.Formation3421DM, "3-4-2-1 DM",          WBL, DCL, DC, DCR, WBR, DML, DMR, AMCL, AMCR, ST),
                F(FmFormation.Formation3232DM, "3-2-3-2 DM",          ML,  DCL, DC, DCR, MR,  DML, DMR, MC,  STL, STR),
                F(FmFormation.Formation343DMWide, "3-4-3 DM Wide",    WBL, DCL, DC, DCR, WBR, DML, DMR, AML, ST,  AMR),
                F(FmFormation.Formation325, "3-2-5",                  AML, DCL, DC, DCR, AMR, DML, DMR, AMCL, ST,  AMCR),
                F(FmFormation.Formation334, "3-3-4",                  AML, DCL, DC, DCR, AMR, DML, DMC, DMR, STL, STR),
                F(FmFormation.Formation3142DM, "3-1-4-2 DM",          ML,  DCL, DC, DCR, MR,  DMC, MCL, MCR, STL, STR),
                F(FmFormation.Formation343DMNarrow, "3-4-3 DM Narrow",WBL, DCL, DC, DCR, WBR, DML, DMR, STL, ST,  STR),
                F(FmFormation.Formation3241, "3-2-4-1",               ML,  DCL, DC, DCR, MR,  DML, DMR, AMCL, AMCR, ST),

                // Back-4 systems (consistent canonical slot order: DL, DCL, DCR, DR, then midfield/wing/attack)
                F(FmFormation.Formation442, "4-4-2",                  DL,  DCL, DCR, DR,  MCL, MCR, ML,  MR,  STL, STR),
                F(FmFormation.Formation433DMWide, "4-3-3 DM Wide",    DL,  DCL, DCR, DR,  DMC, MCL, MCR, AML, ST,  AMR),
                F(FmFormation.Formation424Wide, "4-2-4 Wide",         DL,  DCL, DCR, DR,  MCL, MCR, AML, AMR, STL, STR),
                F(FmFormation.Formation442DiamondNarrow, "4-4-2 Diamond Narrow", DL, DCL, DCR, DR, DMC, MCL, MCR, AMC, STL, STR),
                F(FmFormation.Formation451, "4-5-1",                  DL,  DCL, DCR, DR,  MCL, MC,  MCR, ML,  ST,  MR),
                F(FmFormation.Formation4321Narrow, "4-3-2-1 Narrow",  DL,  DCL, DCR, DR,  MCL, MC,  MCR, AMCL, ST, AMCR),
                F(FmFormation.Formation4312Narrow, "4-3-1-2 Narrow",  DL,  DCL, DCR, DR,  MCL, MC,  MCR, AMC, STL, STR),
                F(FmFormation.Formation4411, "4-4-1-1",               DL,  DCL, DCR, DR,  MCL, MCR, ML,  MR,  AMC, ST),
                F(FmFormation.Formation4231Narrow, "4-2-3-1 Narrow",  DL,  DCL, DCR, DR,  MCL, MCR, AMCL, AMC, AMCR, ST),
                F(FmFormation.Formation41311DMNarrow, "4-1-3-1-1 DM", DL,  DCL, DCR, DR,  DMC, MCL, MC,  MCR, AMC, ST),
                F(FmFormation.Formation4132DMNarrow, "4-1-3-2 DM Narrow", DL, DCL, DCR, DR, DMC, MCL, MC, MCR, STL, STR),
                F(FmFormation.Formation4231Wide, "4-2-3-1 Wide",      DL,  DCL, DCR, DR,  MCL, MCR, AML, AMR, AMC, ST),
                F(FmFormation.Formation4222DM, "4-2-2-2 DM",          DL,  DCL, DCR, DR,  DML, DMR, ML,  MR,  STL, STR),
                F(FmFormation.Formation4332DMWide, "4-3-3 2DM Wide",  DL,  DCL, DCR, DR,  DML, DMR, MC,  AML, ST,  AMR),
                F(FmFormation.Formation4222DMNarrow, "4-2-2-2 DM Narrow", DL, DCL, DCR, DR, DML, DMR, AMCL, AMCR, STL, STR),
                F(FmFormation.Formation433DMNarrow, "4-3-3 DM Narrow",DL,  DCL, DCR, DR,  DMC, MCL, MCR, STL, ST,  STR),
                F(FmFormation.Formation4321DMNarrow, "4-3-2-1 DM Narrow", DL, DCL, DCR, DR, DML, DMC, DMR, AMCL, ST, AMCR),
                F(FmFormation.Formation424DMWide, "4-2-4 DM Wide",    DL,  DCL, DCR, DR,  DML, DMR, AML, AMR, STL, STR),
                F(FmFormation.Formation4231DMWide, "4-2-3-1 DM Wide", DL,  DCL, DCR, DR,  DML, DMR, AML, AMR, AMC, ST),
                F(FmFormation.Formation4141DM, "4-1-4-1 DM",          DL,  DCL, DCR, DR,  DMC, MCL, MCR, ML,  ST,  MR),
                F(FmFormation.Formation44112DM, "4-4-1-1 2DM",        DL,  DCL, DCR, DR,  DML, DMR, ML,  MR,  AMC, ST),
                F(FmFormation.Formation433Narrow, "4-3-3 Narrow",     DL,  DCL, DCR, DR,  MCL, MC,  MCR, STL, ST,  STR),
                F(FmFormation.Formation424, "4-2-4",                  DL,  DCL, DCR, DR,  MCL, MCR, ML,  MR,  STL, STR),
                F(FmFormation.Formation4123Narrow, "4-1-2-3 Narrow",  DL,  DCL, DCR, DR,  DMC, MCL, MCR, AMCL, ST, AMCR),
                F(FmFormation.Formation4231DMNarrow, "4-2-3-1 DM Narrow", DL, DCL, DCR, DR, DML, DMR, AMCL, AMC, AMCR, ST),
                F(FmFormation.Formation4141DMAsymmetricAMR, "4-1-4-1 DM Asym AMR", DL, DCL, DCR, DR, DMC, MCL, MCR, ML, ST, AMR),
                F(FmFormation.Formation4240DMWide, "4-2-4-0 DM Wide", DL,  DCL, DCR, DR,  DML, DMR, AML, AMR, AMCL, AMCR),
                F(FmFormation.Formation4132DM, "4-1-3-2 DM",          DL,  DCL, DCR, DR,  DMC, MC,  ML,  MR,  STL, STR),
                F(FmFormation.Formation4141DMAsymmetricAML, "4-1-4-1 DM Asym AML", DL, DCL, DCR, DR, DMC, MCL, MCR, AML, ST, MR),
                F(FmFormation.Formation4231DM, "4-2-3-1 DM",          DL,  DCL, DCR, DR,  DML, DMR, ML,  MR,  AMC, ST),
                F(FmFormation.Formation42310DM, "4-2-3-1-0 DM",       DL,  DCL, DCR, DR,  DML, DMR, ML,  MR,  MC,  AMC),
                F(FmFormation.Formation4222AMNarrow, "4-2-2-2 AM Narrow", DL, DCL, DCR, DR, MCL, MCR, AMCL, AMCR, STL, STR),

                // Ultra-attacking IP-only Back-2 shapes (rejected automatically in OOP by defensive floor)
                F(FmFormation.Formation235, "2-3-5",                  AML, DCL, DCR, AMR, DML, DMC, DMR, AMCL, ST, AMCR),
                F(FmFormation.Formation244, "2-4-4",                  WBL, DCL, DCR, WBR, DML, DMR, AML, AMR, STL, STR)
            };
        }
    }
}
