using System;
using System.Collections.Generic;
using FM27Assistant.TacticCore;

namespace FM27Assistant.TacticCore.Tests
{
    internal static class TestSquadFactory
    {
        public static SquadPlayer MakePlayer(
            int uid,
            string name,
            int baseLevel,
            FmPositionId primaryPos,
            FmPositionId? secondaryPos = null,
            int leftFoot = 10,
            int rightFoot = 18,
            SquadTier tier = SquadTier.FirstTeam,
            int age = 24,
            Action<PlayerAttributes> tweak = null)
        {
            var a = new PlayerAttributes
            {
                Corners = baseLevel, Crossing = baseLevel, Dribbling = baseLevel, Finishing = baseLevel,
                FirstTouch = baseLevel, FreeKickTaking = baseLevel, Heading = baseLevel, LongShots = baseLevel,
                LongThrows = baseLevel, Marking = baseLevel, Passing = baseLevel, PenaltyTaking = baseLevel,
                Tackling = baseLevel, Technique = baseLevel,
                Aggression = baseLevel, Anticipation = baseLevel, Bravery = baseLevel, Composure = baseLevel,
                Concentration = baseLevel, Decisions = baseLevel, Determination = baseLevel, Flair = baseLevel,
                Leadership = baseLevel, OffTheBall = baseLevel, Positioning = baseLevel, Teamwork = baseLevel,
                Vision = baseLevel, WorkRate = baseLevel,
                Acceleration = baseLevel, Agility = baseLevel, Balance = baseLevel, JumpingReach = baseLevel,
                NaturalFitness = baseLevel, Pace = baseLevel, Stamina = baseLevel, Strength = baseLevel,
                AerialReach = baseLevel, CommandOfArea = baseLevel, Communication = baseLevel, Eccentricity = 8,
                Handling = baseLevel, Kicking = baseLevel, OneOnOnes = baseLevel, Punching = baseLevel,
                Reflexes = baseLevel, RushingOut = baseLevel, Throwing = baseLevel, GkFirstTouch = baseLevel,
                GkPassing = baseLevel,
                LeftFoot = leftFoot, RightFoot = rightFoot
            };
            tweak?.Invoke(a);

            var fam = new int[25];
            fam[(int)primaryPos] = 20;
            // Realistic neighbor familiarity for center/side positions
            if (primaryPos == FmPositionId.DC) { fam[(int)FmPositionId.DCL] = 20; fam[(int)FmPositionId.DCR] = 20; }
            if (primaryPos == FmPositionId.DCL) { fam[(int)FmPositionId.DC] = 20; fam[(int)FmPositionId.DCR] = 18; }
            if (primaryPos == FmPositionId.DCR) { fam[(int)FmPositionId.DC] = 20; fam[(int)FmPositionId.DCL] = 18; }
            if (primaryPos == FmPositionId.MC) { fam[(int)FmPositionId.MCL] = 20; fam[(int)FmPositionId.MCR] = 20; }
            if (primaryPos == FmPositionId.MCL) { fam[(int)FmPositionId.MC] = 20; fam[(int)FmPositionId.MCR] = 18; }
            if (primaryPos == FmPositionId.MCR) { fam[(int)FmPositionId.MC] = 20; fam[(int)FmPositionId.MCL] = 18; }
            if (primaryPos == FmPositionId.DMC) { fam[(int)FmPositionId.DML] = 20; fam[(int)FmPositionId.DMR] = 20; }
            if (primaryPos == FmPositionId.DML) { fam[(int)FmPositionId.DMC] = 20; fam[(int)FmPositionId.DMR] = 18; }
            if (primaryPos == FmPositionId.DMR) { fam[(int)FmPositionId.DMC] = 20; fam[(int)FmPositionId.DML] = 18; }
            if (primaryPos == FmPositionId.AMC) { fam[(int)FmPositionId.AMCL] = 20; fam[(int)FmPositionId.AMCR] = 20; }
            if (primaryPos == FmPositionId.ST) { fam[(int)FmPositionId.STL] = 20; fam[(int)FmPositionId.STR] = 20; }
            if (primaryPos == FmPositionId.STL) { fam[(int)FmPositionId.ST] = 20; fam[(int)FmPositionId.STR] = 18; }
            if (primaryPos == FmPositionId.STR) { fam[(int)FmPositionId.ST] = 20; fam[(int)FmPositionId.STL] = 18; }

            if (secondaryPos.HasValue && secondaryPos.Value != FmPositionId.None)
                fam[(int)secondaryPos.Value] = Math.Max(fam[(int)secondaryPos.Value], 16);

            return new SquadPlayer
            {
                PersonUid = uid,
                Name = name,
                Age = age,
                Tier = tier,
                SourceTeamUid = tier == SquadTier.FirstTeam ? 402673043 : (tier == SquadTier.ReserveOrU21 ? 402673044 : 402673045),
                Attrs = a,
                PositionFamiliarity = fam,
                ConditionPct = 98
            };
        }

        public static SquadSnapshot CreateBalancedClub(int baseLevel, int paceBonus = 0, int staminaBonus = 0, int techBonus = 0, int count = 24)
        {
            int Clamp(int v) => Math.Max(1, Math.Min(20, v));
            Action<PlayerAttributes> mod = a =>
            {
                a.Pace = Clamp(a.Pace + paceBonus);
                a.Acceleration = Clamp(a.Acceleration + paceBonus);
                a.Stamina = Clamp(a.Stamina + staminaBonus);
                a.WorkRate = Clamp(a.WorkRate + staminaBonus);
                a.Passing = Clamp(a.Passing + techBonus);
                a.FirstTouch = Clamp(a.FirstTouch + techBonus);
                a.Vision = Clamp(a.Vision + techBonus);
                a.Technique = Clamp(a.Technique + techBonus);
            };

            var players = new List<SquadPlayer>
            {
                MakePlayer(101, "GK1", baseLevel + 1, FmPositionId.GK, null, 10, 18, tweak: mod),
                MakePlayer(102, "GK2", baseLevel - 2, FmPositionId.GK, null, 10, 18, tweak: mod),
                MakePlayer(103, "DL1", baseLevel + 1, FmPositionId.DL, FmPositionId.WBL, 19, 8, tweak: mod),
                MakePlayer(104, "DR1", baseLevel + 1, FmPositionId.DR, FmPositionId.WBR, 8, 19, tweak: mod),
                MakePlayer(105, "CB1", baseLevel + 2, FmPositionId.DCL, FmPositionId.DC, 16, 12, tweak: mod),
                MakePlayer(106, "CB2", baseLevel + 2, FmPositionId.DCR, FmPositionId.DC, 10, 18, tweak: mod),
                MakePlayer(107, "CB3", baseLevel, FmPositionId.DC, FmPositionId.DMC, 10, 18, tweak: mod),
                MakePlayer(108, "DM1", baseLevel + 2, FmPositionId.DMC, FmPositionId.MC, 12, 18, tweak: mod),
                MakePlayer(109, "DM2", baseLevel + 1, FmPositionId.DML, FmPositionId.MCL, 16, 14, tweak: mod),
                MakePlayer(110, "MC1", baseLevel + 2, FmPositionId.MC, FmPositionId.AMC, 12, 18, tweak: mod),
                MakePlayer(111, "MC2", baseLevel + 1, FmPositionId.MCR, FmPositionId.DMR, 10, 18, tweak: mod),
                MakePlayer(112, "AMC1", baseLevel + 2, FmPositionId.AMC, FmPositionId.MC, 14, 18, tweak: mod),
                MakePlayer(113, "AML1", baseLevel + 2, FmPositionId.AML, FmPositionId.ML, 9, 19, tweak: mod),
                MakePlayer(114, "AMR1", baseLevel + 2, FmPositionId.AMR, FmPositionId.MR, 19, 9, tweak: mod),
                MakePlayer(115, "ST1", baseLevel + 3, FmPositionId.ST, FmPositionId.AMC, 12, 19, tweak: mod),
                MakePlayer(116, "ST2", baseLevel, FmPositionId.ST, FmPositionId.AML, 18, 12, tweak: mod),
                MakePlayer(117, "DL2", baseLevel - 2, FmPositionId.DL, FmPositionId.ML, 18, 8, tweak: mod),
                MakePlayer(118, "DR2", baseLevel - 2, FmPositionId.DR, FmPositionId.MR, 8, 18, tweak: mod),
                MakePlayer(119, "CB4", baseLevel - 2, FmPositionId.DC, null, 10, 18, tweak: mod),
                MakePlayer(120, "MC3", baseLevel - 2, FmPositionId.MC, FmPositionId.DMC, 12, 18, tweak: mod),
                MakePlayer(121, "ML1", baseLevel - 1, FmPositionId.ML, FmPositionId.AML, 18, 10, tweak: mod),
                MakePlayer(122, "MR1", baseLevel - 1, FmPositionId.MR, FmPositionId.AMR, 10, 18, tweak: mod),
                MakePlayer(123, "U21_Mid", baseLevel - 3, FmPositionId.MC, null, 12, 18, SquadTier.ReserveOrU21, 19, tweak: mod),
                MakePlayer(124, "U18_Def", baseLevel - 3, FmPositionId.DC, null, 10, 18, SquadTier.YouthU18, 17, tweak: mod)
            };

            while (players.Count < count)
            {
                int id = 200 + players.Count;
                players.Add(MakePlayer(id, "Squad_" + id, Math.Max(4, baseLevel - 4), FmPositionId.MC, null, 10, 18, SquadTier.ReserveOrU21, 20, tweak: mod));
            }

            return new SquadSnapshot
            {
                ClubUid = 50350544,
                FirstTeamUid = 402673043,
                ClubName = "Test Club",
                CapturedAtIso = "2026-12-25T00:00:00Z",
                Players = players
            };
        }

        public static SquadSnapshot CreateFourStrikerZeroWingerSquad()
        {
            var players = new List<SquadPlayer>
            {
                MakePlayer(1, "GK1", 13, FmPositionId.GK),
                MakePlayer(2, "GK2", 9, FmPositionId.GK),
                MakePlayer(3, "DL1", 11, FmPositionId.DL, FmPositionId.WBL, 18, 8),
                MakePlayer(4, "DR1", 11, FmPositionId.DR, FmPositionId.WBR, 8, 18),
                MakePlayer(5, "CB1", 13, FmPositionId.DCL, FmPositionId.DC),
                MakePlayer(6, "CB2", 13, FmPositionId.DCR, FmPositionId.DC),
                MakePlayer(7, "CB3", 10, FmPositionId.DC),
                MakePlayer(8, "DM1", 13, FmPositionId.DMC, FmPositionId.MC),
                MakePlayer(9, "MC1", 14, FmPositionId.MCL, FmPositionId.AMC),
                MakePlayer(10, "MC2", 14, FmPositionId.MCR, FmPositionId.DMC),
                MakePlayer(11, "AMC1", 15, FmPositionId.AMC, FmPositionId.MC),
                // 4 world-class strikers, ZERO natural wingers!
                MakePlayer(12, "StarST1", 18, FmPositionId.ST, null, 12, 19),
                MakePlayer(13, "StarST2", 17, FmPositionId.ST, FmPositionId.AMC, 18, 12),
                MakePlayer(14, "StarST3", 17, FmPositionId.ST, null, 12, 19),
                MakePlayer(15, "StarST4", 16, FmPositionId.ST, null, 12, 18),
                MakePlayer(16, "BackupDL", 8, FmPositionId.DL, null, 18, 8),
                MakePlayer(17, "BackupDR", 8, FmPositionId.DR, null, 8, 18),
                MakePlayer(18, "BackupMC", 9, FmPositionId.MC)
            };
            return new SquadSnapshot { ClubUid = 1, FirstTeamUid = 10, ClubName = "4-ST No-Winger FC", Players = players };
        }

        public static SquadSnapshot CreateThreeEliteCbWingbackSquad()
        {
            var players = new List<SquadPlayer>
            {
                MakePlayer(1, "GK1", 14, FmPositionId.GK),
                MakePlayer(2, "EliteCB1", 18, FmPositionId.DCL, FmPositionId.DC, 18, 10),
                MakePlayer(3, "EliteCB2", 18, FmPositionId.DC, FmPositionId.DCL, 12, 18),
                MakePlayer(4, "EliteCB3", 18, FmPositionId.DCR, FmPositionId.DC, 10, 18),
                MakePlayer(5, "EliteWBL", 17, FmPositionId.WBL, FmPositionId.ML, 19, 8),
                MakePlayer(6, "EliteWBR", 17, FmPositionId.WBR, FmPositionId.MR, 8, 19),
                MakePlayer(7, "DM1", 15, FmPositionId.DML, FmPositionId.MCL),
                MakePlayer(8, "DM2", 15, FmPositionId.DMR, FmPositionId.MCR),
                MakePlayer(9, "AMC1", 16, FmPositionId.AMC, FmPositionId.AMCL),
                MakePlayer(10, "ST1", 16, FmPositionId.STL, FmPositionId.ST),
                MakePlayer(11, "ST2", 15, FmPositionId.STR, FmPositionId.ST),
                MakePlayer(12, "WeakWingerL", 8, FmPositionId.AML, FmPositionId.ML),
                MakePlayer(13, "WeakWingerR", 8, FmPositionId.AMR, FmPositionId.MR),
                MakePlayer(14, "WeakFB1", 8, FmPositionId.DL),
                MakePlayer(15, "WeakFB2", 8, FmPositionId.DR),
                MakePlayer(16, "SubMC", 11, FmPositionId.MC),
                MakePlayer(17, "SubCB", 11, FmPositionId.DC)
            };
            return new SquadSnapshot { ClubUid = 2, FirstTeamUid = 20, ClubName = "3-CB Wingback FC", Players = players };
        }

        public static SquadSnapshot CreateSlowCbLowerLeagueSquad()
        {
            var snap = CreateBalancedClub(baseLevel: 9, paceBonus: 0, staminaBonus: -2, techBonus: -2, count: 20);
            snap.ClubName = "Slow Semi-Pro FC";
            foreach (var p in snap.Players)
            {
                if (p.GetFamiliarity(FmPositionId.DC) >= 15 || p.GetFamiliarity(FmPositionId.DCL) >= 15 || p.GetFamiliarity(FmPositionId.DCR) >= 15)
                {
                    p.Attrs.Pace = 7;
                    p.Attrs.Acceleration = 7;
                }
                p.Attrs.Stamina = 8;
                p.Attrs.WorkRate = 9;
                p.Attrs.Passing = 8;
                p.Attrs.FirstTouch = 8;
                p.Attrs.Vision = 7;
            }
            return snap;
        }
    }
}
