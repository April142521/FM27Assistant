using System;
using System.Collections.Generic;
using System.Linq;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class PlayerEvaluatorTests
    {
        [Fact]
        public void All24Positions_HaveLegalIpAndOopRoles_AndAll89RolesHaveMetadata()
        {
            for (int i = 1; i <= 24; i++)
            {
                var pos = (FmPositionId)i;
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(pos);
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(pos);
                Assert.NotEmpty(ipRoles);
                Assert.NotEmpty(oopRoles);
            }

            var sampleAttrs = new PlayerAttributes();
            foreach (var ip in Enum.GetValues<FmIpRole>().Where(r => r != FmIpRole.NoRole))
            {
                var meta = RoleWeightCatalog.GetIpMeta(ip);
                Assert.NotNull(meta);
                Assert.False(string.IsNullOrWhiteSpace(meta.ShortName));
                Assert.False(string.IsNullOrWhiteSpace(meta.ZhName));
                double score = meta.ScoreFn(sampleAttrs);
                Assert.InRange(score, 0.0, 100.0);
            }

            foreach (var oop in Enum.GetValues<FmOopRole>().Where(r => r != FmOopRole.OPNoRole))
            {
                var meta = RoleWeightCatalog.GetOopMeta(oop);
                Assert.NotNull(meta);
                Assert.False(string.IsNullOrWhiteSpace(meta.ShortName));
                Assert.False(string.IsNullOrWhiteSpace(meta.ZhName));
                double score = meta.ScoreFn(sampleAttrs);
                Assert.InRange(score, 0.0, 100.0);
            }
        }

        [Fact]
        public void PosFactor_MatchesExactSpecTable_AndForbidsGkOutfieldSwap()
        {
            Assert.Equal(1.00, PlayerEvaluator.GetPosFactor(20, false, FmPositionId.ST), 4);
            Assert.Equal(1.00, PlayerEvaluator.GetPosFactor(18, false, FmPositionId.ST), 4);
            Assert.Equal(0.95, PlayerEvaluator.GetPosFactor(15, false, FmPositionId.ST), 4);
            Assert.Equal(0.87, PlayerEvaluator.GetPosFactor(12, false, FmPositionId.ST), 4);
            Assert.Equal(0.74, PlayerEvaluator.GetPosFactor(9, false, FmPositionId.ST), 4);
            Assert.Equal(0.58, PlayerEvaluator.GetPosFactor(5, false, FmPositionId.ST), 4);
            Assert.Equal(0.35, PlayerEvaluator.GetPosFactor(1, false, FmPositionId.ST), 4);

            // Hard forbidden GK <-> Outfield
            Assert.Equal(0.0, PlayerEvaluator.GetPosFactor(20, true, FmPositionId.ST), 4);
            Assert.Equal(0.0, PlayerEvaluator.GetPosFactor(20, false, FmPositionId.GK), 4);
            Assert.Equal(1.00, PlayerEvaluator.GetPosFactor(20, true, FmPositionId.GK), 4);
        }

        [Fact]
        public void FootMod_RewardsInvertedRightFootAtAml_AndSameFootWinger()
        {
            var rightFootAml = TestSquadFactory.MakePlayer(1, "RightFootAML", 14, FmPositionId.AML, null, leftFoot: 6, rightFoot: 20);
            var leftFootAml = TestSquadFactory.MakePlayer(2, "LeftFootAML", 14, FmPositionId.AML, null, leftFoot: 20, rightFoot: 6);

            double rfInside = PlayerEvaluator.EvaluateIpRole(rightFootAml, FmPositionId.AML, FmIpRole.InsideForward);
            double lfInside = PlayerEvaluator.EvaluateIpRole(leftFootAml, FmPositionId.AML, FmIpRole.InsideForward);
            Assert.True(rfInside > lfInside, $"Expected right-footed AML InsideForward ({rfInside}) > left-footed ({lfInside})");

            double lfWinger = PlayerEvaluator.EvaluateIpRole(leftFootAml, FmPositionId.AML, FmIpRole.Winger);
            double rfWinger = PlayerEvaluator.EvaluateIpRole(rightFootAml, FmPositionId.AML, FmIpRole.Winger);
            Assert.True(lfWinger > rfWinger, $"Expected left-footed AML Winger ({lfWinger}) > right-footed ({rfWinger})");
        }

        [Fact]
        public void BuildEligiblePool_DeduplicatesPersonUidAcrossFirstTeamAndU21()
        {
            var snap = TestSquadFactory.CreateBalancedClub(12, count: 18);
            var dupU21 = TestSquadFactory.MakePlayer(115, "ST1", 15, FmPositionId.ST, null, tier: SquadTier.ReserveOrU21);
            snap.Players.Add(dupU21);

            var pool = PlayerEvaluator.BuildEligiblePool(snap, new EvolutionOptions { IncludeYouthAndReserves = true });
            var matches = pool.Outfielders.Where(p => p.Source.PersonUid == 115).ToList();
            Assert.Single(matches);
            Assert.Equal(SquadTier.FirstTeam, matches[0].Source.Tier);
        }

        [Fact]
        public void BuildEligiblePool_Enforces28DayCutoff_LoanRules_AndYouthToggle()
        {
            var snap = TestSquadFactory.CreateBalancedClub(12, count: 22);
            var shortInj = TestSquadFactory.MakePlayer(501, "ShortKnock", 14, FmPositionId.MC);
            shortInj.IsInjured = true;
            shortInj.InjuryDaysRemaining = 21;

            var longInj = TestSquadFactory.MakePlayer(502, "AclTear", 16, FmPositionId.MC);
            longInj.IsInjured = true;
            longInj.InjuryDaysRemaining = 60;

            var loanIn = TestSquadFactory.MakePlayer(503, "LoanInStar", 15, FmPositionId.ST);
            loanIn.IsLoanedIn = true;

            var loanOut = TestSquadFactory.MakePlayer(504, "LoanedOut", 15, FmPositionId.ST);
            loanOut.IsLoanedOut = true;

            var trialist = TestSquadFactory.MakePlayer(505, "TrialGuy", 15, FmPositionId.ST);
            trialist.IsTrialist = true;

            snap.Players.AddRange(new[] { shortInj, longInj, loanIn, loanOut, trialist });

            var withYouth = PlayerEvaluator.BuildEligiblePool(snap, new EvolutionOptions { IncludeYouthAndReserves = true });
            Assert.Contains(withYouth.Outfielders, p => p.Source.PersonUid == 501);
            Assert.DoesNotContain(withYouth.Outfielders, p => p.Source.PersonUid == 502);
            Assert.Contains(withYouth.Outfielders, p => p.Source.PersonUid == 503);
            Assert.DoesNotContain(withYouth.Outfielders, p => p.Source.PersonUid == 504);
            Assert.DoesNotContain(withYouth.Outfielders, p => p.Source.PersonUid == 505);
            Assert.Contains(withYouth.Outfielders, p => p.Source.Tier == SquadTier.YouthU18);

            var noYouth = PlayerEvaluator.BuildEligiblePool(snap, new EvolutionOptions { IncludeYouthAndReserves = false });
            Assert.DoesNotContain(noYouth.Outfielders, p => p.Source.Tier != SquadTier.FirstTeam);
        }

        [Fact]
        public void BuildEligiblePool_CrisisSquadTriggersDeterministicFallback()
        {
            var players = new List<SquadPlayer>();
            // Only 1 GK who has a 45-day injury
            var injGk = TestSquadFactory.MakePlayer(1, "InjGK", 12, FmPositionId.GK);
            injGk.IsInjured = true;
            injGk.InjuryDaysRemaining = 45;
            players.Add(injGk);

            // 10 healthy outfielders
            for (int i = 0; i < 10; i++)
                players.Add(TestSquadFactory.MakePlayer(10 + i, "Fit_" + i, 11, FmPositionId.MC));

            // 2 transfer-listed (priority 1 fallback)
            for (int i = 0; i < 2; i++)
            {
                var tl = TestSquadFactory.MakePlayer(30 + i, "Listed_" + i, 12, FmPositionId.DC);
                tl.IsTransferListed = true;
                players.Add(tl);
            }

            // 3 >28d injured (priority 2 fallback: shortest recovery first -> 35d & 60d before 90d)
            int[] days = { 90, 35, 60 };
            for (int i = 0; i < days.Length; i++)
            {
                var inj = TestSquadFactory.MakePlayer(40 + i, "LongInj_" + days[i], 13, FmPositionId.ST);
                inj.IsInjured = true;
                inj.InjuryDaysRemaining = days[i];
                players.Add(inj);
            }

            var snap = new SquadSnapshot { ClubUid = 9, FirstTeamUid = 99, Players = players };
            var pool = PlayerEvaluator.BuildEligiblePool(snap, new EvolutionOptions());

            Assert.True(pool.UsedFallback);
            Assert.Single(pool.Goalkeepers);
            Assert.Equal(1, pool.Goalkeepers[0].Source.PersonUid);
            Assert.Equal(14, pool.Outfielders.Count);
            Assert.Contains(pool.Outfielders, p => p.Source.PersonUid == 30);
            Assert.Contains(pool.Outfielders, p => p.Source.PersonUid == 31);
            Assert.Contains(pool.Outfielders, p => p.Source.PersonUid == 41); // 35d
            Assert.Contains(pool.Outfielders, p => p.Source.PersonUid == 42); // 60d
            Assert.DoesNotContain(pool.Outfielders, p => p.Source.PersonUid == 40); // 90d not needed
        }

        [Fact]
        public void EvaluatePlayer_ZeroFamiliarityDoesNotProduceNaN()
        {
            var blank = new SquadPlayer
            {
                PersonUid = 777,
                Name = "GreyRegen",
                Attrs = new PlayerAttributes(),
                PositionFamiliarity = new int[25] // all 0!
            };
            var snap = TestSquadFactory.CreateBalancedClub(10, count: 16);
            snap.Players.Add(blank);

            var pool = PlayerEvaluator.BuildEligiblePool(snap, new EvolutionOptions());
            var ev = pool.Outfielders.First(p => p.Source.PersonUid == 777);
            Assert.False(double.IsNaN(ev.BestScore));
            Assert.True(ev.BestScore >= 0.0);
            Assert.NotEqual(FmPositionId.None, ev.BestPosition);
        }

        [Fact]
        public void LegalIpRoles_ExcludeRetiredFm27DefensiveIpRoles()
        {
            var retired = new[]
            {
                FmIpRole.Anchor,
                FmIpRole.BallWinningMidfielder,
                FmIpRole.DefensiveWinger
            };

            for (int i = 1; i <= 24; i++)
            {
                var pos = (FmPositionId)i;
                var legal = RoleWeightCatalog.GetLegalIpRoles(pos);
                foreach (var r in retired)
                {
                    Assert.DoesNotContain(r, legal);
                }
            }
        }

        [Fact]
        public void ApplyAttributeById_MapsGoalkeeperZeroOneTwoAndOutfieldIdsAccurately()
        {
            var attrs = new PlayerAttributes();
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 0, 17, "Aerial Reach", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 1, 16, "Command of Area", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 2, 15, "Communication", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 3, 4, "Eccentricity", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 4, 18, "Handling", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 6, 19, "Reflexes", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 10, 14, "One on Ones", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 18, 13, "Passing", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 23, 12, "First Touch", true));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 39, 11, "Acceleration", false));
            Assert.True(PlayerEvaluator.ApplyAttributeById(attrs, 46, 20, "Natural Fitness", false));

            Assert.Equal(17, attrs.AerialReach);
            Assert.Equal(16, attrs.CommandOfArea);
            Assert.Equal(15, attrs.Communication);
            Assert.Equal(4, attrs.Eccentricity);
            Assert.Equal(18, attrs.Handling);
            Assert.Equal(19, attrs.Reflexes);
            Assert.Equal(14, attrs.OneOnOnes);
            Assert.Equal(13, attrs.Passing);
            Assert.Equal(13, attrs.GkPassing);
            Assert.Equal(12, attrs.FirstTouch);
            Assert.Equal(12, attrs.GkFirstTouch);
            Assert.Equal(11, attrs.Acceleration);
            Assert.Equal(20, attrs.NaturalFitness);
        }

        [Fact]
        public void ApplyStatusFlag_LoanListedFlag7_DoesNotMarkTransferListed()
        {
            var loanListed = new SquadPlayer { PersonUid = 16788168, Name = "Margetson" };
            PlayerEvaluator.ApplyStatusFlag(loanListed, flag: 7, ineligReason: 0, shortStr: "租借", fullStr: "挂牌租借");
            Assert.False(loanListed.IsTransferListed, "Loan-listed player (StatusFlag=7) must NOT be excluded as transfer-listed");
            Assert.False(loanListed.IsLoanedOut);

            var loanListedEn = new SquadPlayer { PersonUid = 2, Name = "LoanListedEn" };
            PlayerEvaluator.ApplyStatusFlag(loanListedEn, flag: 7, ineligReason: 0, shortStr: "Loa", fullStr: "Listed for Loan");
            Assert.False(loanListedEn.IsTransferListed);

            var transferListed = new SquadPlayer { PersonUid = 3, Name = "TransferListed" };
            PlayerEvaluator.ApplyStatusFlag(transferListed, flag: 5, ineligReason: 0, shortStr: "挂牌", fullStr: "挂牌出售");
            Assert.True(transferListed.IsTransferListed);

            var transferListedText = new SquadPlayer { PersonUid = 4, Name = "TransferListedText" };
            PlayerEvaluator.ApplyStatusFlag(transferListedText, flag: -1, ineligReason: 0, shortStr: "Lst", fullStr: "Transfer Listed");
            Assert.True(transferListedText.IsTransferListed);
        }

        [Fact]
        public void MetaEngine_PrioritizesPaceAccelStaminaJumping_OverCapped12TechnicalAttrs()
        {
            var metaMonster = TestSquadFactory.MakePlayer(1, "MetaMonster", 11, FmPositionId.MC);
            metaMonster.Attrs.Pace = 16;
            metaMonster.Attrs.Acceleration = 16;
            metaMonster.Attrs.Stamina = 16;
            metaMonster.Attrs.JumpingReach = 16;
            metaMonster.Attrs.Anticipation = 14;
            metaMonster.Attrs.Passing = 11;
            metaMonster.Attrs.FirstTouch = 11;
            metaMonster.Attrs.Technique = 11;
            metaMonster.Attrs.Vision = 11;

            var slowPlaymaker = TestSquadFactory.MakePlayer(2, "SlowPlaymaker", 12, FmPositionId.MC);
            slowPlaymaker.Attrs.Pace = 10;
            slowPlaymaker.Attrs.Acceleration = 10;
            slowPlaymaker.Attrs.Stamina = 10;
            slowPlaymaker.Attrs.JumpingReach = 8;
            slowPlaymaker.Attrs.Passing = 18;
            slowPlaymaker.Attrs.FirstTouch = 18;
            slowPlaymaker.Attrs.Technique = 18;
            slowPlaymaker.Attrs.Vision = 17;
            slowPlaymaker.Attrs.Decisions = 16;
            slowPlaymaker.Attrs.Teamwork = 17;
            slowPlaymaker.Attrs.Flair = 18;

            double metaMonsterScore = PlayerEvaluator.EvaluateIpRole(metaMonster, FmPositionId.MC, FmIpRole.CentralMidfielder, useMetaEngine: true);
            double slowPlaymakerScore = PlayerEvaluator.EvaluateIpRole(slowPlaymaker, FmPositionId.MC, FmIpRole.CentralMidfielder, useMetaEngine: true);
            Assert.True(metaMonsterScore > slowPlaymakerScore + 8.0,
                $"Meta engine must strongly prefer physical monster ({metaMonsterScore:F1}) over slow technical playmaker ({slowPlaymakerScore:F1})");

            // Verify ceiling-12 property on ComputeOutfieldMetaScore: raising the 12 floor attrs from 12 -> 20 adds 0.0
            var base12 = new PlayerAttributes
            {
                Passing = 12, FirstTouch = 12, Technique = 12, Tackling = 12,
                Marking = 12, Positioning = 12, Heading = 12, Crossing = 12,
                OffTheBall = 12, Teamwork = 12, Bravery = 12, Aggression = 12, Flair = 12
            };
            var capped20 = new PlayerAttributes
            {
                Passing = 20, FirstTouch = 20, Technique = 20, Tackling = 20,
                Marking = 20, Positioning = 20, Heading = 20, Crossing = 20,
                OffTheBall = 20, Teamwork = 20, Bravery = 20, Aggression = 20, Flair = 20
            };
            var dropped6 = new PlayerAttributes
            {
                Passing = 6, FirstTouch = 6, Technique = 6, Tackling = 6,
                Marking = 6, Positioning = 6, Heading = 6, Crossing = 6,
                OffTheBall = 6, Teamwork = 6, Bravery = 6, Aggression = 6
            };
            double s12 = RoleWeightCatalog.ComputeOutfieldMetaScore(base12);
            double s20 = RoleWeightCatalog.ComputeOutfieldMetaScore(capped20);
            double s6 = RoleWeightCatalog.ComputeOutfieldMetaScore(dropped6);
            Assert.Equal(s12, s20, 6);
            Assert.True(s12 > s6 + 1.5, $"Floor attrs below 12 should still penalize ({s12:F2} vs {s6:F2})");
        }

        [Fact]
        public void MetaEngine_PaceOutweighsAccel_AndBalancedPaceAccelBeatsLopsided()
        {
            var highPace = new PlayerAttributes { Pace = 17, Acceleration = 12 };
            var highAccel = new PlayerAttributes { Pace = 12, Acceleration = 17 };
            Assert.True(RoleWeightCatalog.ComputeOutfieldMetaScore(highPace) > RoleWeightCatalog.ComputeOutfieldMetaScore(highAccel));

            var balanced14 = new PlayerAttributes { Pace = 14, Acceleration = 14 };
            var lopsided16_10 = new PlayerAttributes { Pace = 16, Acceleration = 10 };
            var lopsided10_16 = new PlayerAttributes { Pace = 10, Acceleration = 16 };
            Assert.True(RoleWeightCatalog.ComputeOutfieldMetaScore(balanced14) > RoleWeightCatalog.ComputeOutfieldMetaScore(lopsided16_10));
            Assert.True(RoleWeightCatalog.ComputeOutfieldMetaScore(balanced14) > RoleWeightCatalog.ComputeOutfieldMetaScore(lopsided10_16));
        }

        [Fact]
        public void MetaPosFactor_EnforcesCriticalAttackIp_AndRelaxesOopAndDefenderFlex()
        {
            // ST / AMC IP must penalize low familiarity heavily
            Assert.Equal(1.00, PlayerEvaluator.GetIpPosFactor(16, false, FmPositionId.ST, useMetaEngine: true), 4);
            Assert.True(PlayerEvaluator.GetIpPosFactor(1, false, FmPositionId.ST, useMetaEngine: true) <= 0.50);
            Assert.True(PlayerEvaluator.GetIpPosFactor(1, false, FmPositionId.AMC, useMetaEngine: true) <= 0.50);

            // Defender & Midfield single makeshift is much gentler; floor at 12 is 1.00
            Assert.Equal(1.00, PlayerEvaluator.GetIpPosFactor(12, false, FmPositionId.DC, useMetaEngine: true), 4);
            Assert.Equal(1.00, PlayerEvaluator.GetIpPosFactor(12, false, FmPositionId.DMC, useMetaEngine: true), 4);
            Assert.True(PlayerEvaluator.GetIpPosFactor(1, false, FmPositionId.DL, useMetaEngine: true) >= 0.85);

            // Forward / Winger OOP familiarity is virtually penalty-free
            Assert.True(PlayerEvaluator.GetOopPosFactor(1, false, FmPositionId.ST, useMetaEngine: true) >= 0.96);
            Assert.True(PlayerEvaluator.GetOopPosFactor(1, false, FmPositionId.ML, useMetaEngine: true) >= 0.96);
            Assert.True(PlayerEvaluator.GetOopPosFactor(1, false, FmPositionId.AMR, useMetaEngine: true) >= 0.96);

            // GK <-> Outfield remains strictly 0.0
            Assert.Equal(0.0, PlayerEvaluator.GetIpPosFactor(20, true, FmPositionId.ST, useMetaEngine: true), 4);
            Assert.Equal(0.0, PlayerEvaluator.GetOopPosFactor(20, false, FmPositionId.GK, useMetaEngine: true), 4);
        }
    }
}
