using System;
using System.Collections.Generic;
using System.Linq;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class TacticEvolverTests
    {
        [Fact]
        public void Evolve_IsDeterministic_AndCompletesUnder500Ms()
        {
            var snap = TestSquadFactory.CreateBalancedClub(baseLevel: 13, paceBonus: 1, staminaBonus: 1, techBonus: 1, count: 35);
            var opts = new EvolutionOptions { Seed = 20261225, AllowAsymmetric = true, IncludeYouthAndReserves = true };

            // Warmup JIT once
            TacticEvolver.Evolve(snap, opts);

            var r1 = TacticEvolver.Evolve(snap, opts);
            var r2 = TacticEvolver.Evolve(snap, opts);

            Assert.Equal(3, r1.TopCandidates.Count);
            Assert.Equal(3, r2.TopCandidates.Count);
            Assert.True(r1.ElapsedMs < 500, $"Expected <500ms, took {r1.ElapsedMs}ms");
            Assert.Equal(16, TacticEvolver.EvolvedTiAxes.Length);

            var pairKeys = new HashSet<(FmFormation, FmFormation)>();
            for (int c = 0; c < 3; c++)
            {
                var t1 = r1.TopCandidates[c];
                var t2 = r2.TopCandidates[c];
                Assert.Equal(t1.IpFormation, t2.IpFormation);
                Assert.Equal(t1.OopFormation, t2.OopFormation);
                Assert.Equal(t1.TotalScore, t2.TotalScore, 6);
                Assert.Equal(t1.Instructions.Mentality, t2.Instructions.Mentality);

                Assert.True(pairKeys.Add((t1.IpFormation, t1.OopFormation)), "Top 3 candidates must have distinct IP/OOP formation pairs");
                Assert.Equal(11, t1.Slots.Length);
                Assert.Equal(FmPositionId.GK, t1.Slots[0].IpPos);
                Assert.Equal(11, t1.Slots.Select(s => s.PlayerUid).Distinct().Count());
            }
        }

        [Fact]
        public void Evolve_FourStrikerZeroWingerSquad_RespectsDefensiveFloor_AndReportsBenchedStarAndGap()
        {
            var snap = TestSquadFactory.CreateFourStrikerZeroWingerSquad();
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 77 });

            Assert.NotEmpty(res.TopCandidates);
            var best = res.TopCandidates[0];
            var oopDef = FormationCatalog.Get(best.OopFormation);
            Assert.True(oopDef.PassesOopDefensiveFloor, "OOP formation must always satisfy defensive floor");

            // At least 2 of the 4 world-class strikers must start
            int starStarters = best.Slots.Count(s => s.PlayerUid >= 12 && s.PlayerUid <= 15);
            Assert.True(starStarters >= 2, $"Expected >=2 star strikers starting, got {starStarters}");

            // If any of the 4 star strikers is benched, BenchedStars must report them with a non-empty reason
            if (starStarters < 4)
            {
                Assert.NotEmpty(best.BenchedStars);
                Assert.All(best.BenchedStars, b => Assert.False(string.IsNullOrWhiteSpace(b.Reason)));
            }

            Assert.NotEmpty(best.RecruitmentGaps);
        }

        [Fact]
        public void Evolve_ThreeEliteCbAndWingbacksSquad_EmergesThreeOrFiveBack()
        {
            var snap = TestSquadFactory.CreateThreeEliteCbWingbackSquad();
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 99 });

            Assert.NotEmpty(res.TopCandidates);
            var best = res.TopCandidates[0];

            int ipCbCount = best.Slots.Count(s => s.IpPos == FmPositionId.DCL || s.IpPos == FmPositionId.DC || s.IpPos == FmPositionId.DCR);
            int oopCbCount = best.Slots.Count(s => s.OopPos == FmPositionId.DCL || s.OopPos == FmPositionId.DC || s.OopPos == FmPositionId.DCR);
            Assert.True(ipCbCount >= 3 || oopCbCount >= 3,
                $"Expected 3-CB/5-back formation for 3-elite-CB squad, got IP={best.IpFormation} OOP={best.OopFormation}");

            // All 3 elite CBs (UIDs 2,3,4) and both elite WBs (UIDs 5,6) should start
            var starterUids = best.Slots.Select(s => s.PlayerUid).ToHashSet();
            Assert.Contains(2, starterUids);
            Assert.Contains(3, starterUids);
            Assert.Contains(4, starterUids);
            Assert.Contains(5, starterUids);
            Assert.Contains(6, starterUids);
        }

        [Fact]
        public void Evolve_SlowCbLowStaminaLowerLeagueSquad_AvoidsSuicidalHighLineAndMaxPress()
        {
            var snap = TestSquadFactory.CreateSlowCbLowerLeagueSquad();
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 101 });

            var best = res.TopCandidates[0];
            var defLine = best.Instructions.Get(FmTeamInstruction.DefensiveLine);
            var press = best.Instructions.Get(FmTeamInstruction.PressingTrigger);
            var buildUp = best.Instructions.Get(FmTeamInstruction.BuildUpStrategy);
            var freedom = best.Instructions.Get(FmTeamInstruction.CreativeFreedom);

            Assert.False(
                defLine == FmTeamInstructionOption.DefensiveLineMuchHigher &&
                press == FmTeamInstructionOption.PressingIntensityMuchHigher,
                $"Slow semi-pro squad must not use suicidal MuchHigher line + MuchHigher press");

            Assert.False(
                buildUp == FmTeamInstructionOption.PlayThroughPress &&
                freedom == FmTeamInstructionOption.BeMoreExpressive,
                $"Low-technique semi-pro squad must not use PlayThroughPress + BeMoreExpressive");
        }

        [Fact]
        public void Evolve_ElitePhysicalTechnicalSquad_UnlocksProactiveAttackingPressing()
        {
            var snap = TestSquadFactory.CreateBalancedClub(baseLevel: 16, paceBonus: 2, staminaBonus: 2, techBonus: 2, count: 24);
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 202 });

            var best = res.TopCandidates[0];
            Assert.True(best.Instructions.Mentality == FmMentality.Positive || best.Instructions.Mentality == FmMentality.Attacking,
                $"Expected Positive/Attacking mentality for elite squad, got {best.Instructions.Mentality}");

            var loe = best.Instructions.Get(FmTeamInstruction.LineOfEngagement);
            var defLine = best.Instructions.Get(FmTeamInstruction.DefensiveLine);
            Assert.True(
                loe == FmTeamInstructionOption.LineOfEngagementHigh ||
                defLine == FmTeamInstructionOption.DefensiveLineHigherDefensiveLine ||
                defLine == FmTeamInstructionOption.DefensiveLineMuchHigher,
                $"Expected proactive pressing/line for elite squad, got LOE={loe}, DefLine={defLine}");

            Assert.Equal(FmTeamInstructionOption.DefenceTransitionCounterpress,
                best.Instructions.Get(FmTeamInstruction.DefensiveTransition));
        }

        [Fact]
        public void Evolve_HiddenU18Wonderkid_GetsPromotedIntoStartingXI()
        {
            var snap = TestSquadFactory.CreateBalancedClub(baseLevel: 11, count: 22);
            // Add a generational 17yo U18 winger far stronger than senior wingers
            var wonderkid = TestSquadFactory.MakePlayer(999, "Wonderkid_U18", 18, FmPositionId.AML, FmPositionId.AMR,
                leftFoot: 12, rightFoot: 20, tier: SquadTier.YouthU18, age: 17);
            snap.Players.Add(wonderkid);

            var withYouth = TacticEvolver.Evolve(snap, new EvolutionOptions { IncludeYouthAndReserves = true, Seed = 303 });
            var bestWith = withYouth.TopCandidates[0];
            Assert.Contains(bestWith.Slots, s => s.PlayerUid == 999 && s.PlayerTier == SquadTier.YouthU18);
            Assert.True(bestWith.YouthPromotedCount >= 1);

            var noYouth = TacticEvolver.Evolve(snap, new EvolutionOptions { IncludeYouthAndReserves = false, Seed = 303 });
            Assert.DoesNotContain(noYouth.TopCandidates[0].Slots, s => s.PlayerUid == 999);
        }

        [Fact]
        public void Evolve_CrisisTinySquad_DoesNotCrash_AndKeepsGkInSlot0()
        {
            var players = new List<SquadPlayer>
            {
                TestSquadFactory.MakePlayer(1, "OnlyGK", 10, FmPositionId.GK)
            };
            players[0].IsInjured = true;
            players[0].InjuryDaysRemaining = 50; // Forces GK fallback!

            for (int i = 0; i < 10; i++)
                players.Add(TestSquadFactory.MakePlayer(10 + i, "Fit_" + i, 10, (FmPositionId)(2 + (i % 10))));

            var listed = TestSquadFactory.MakePlayer(99, "ListedFallback", 11, FmPositionId.DC);
            listed.IsTransferListed = true;
            players.Add(listed);

            var snap = new SquadSnapshot { ClubUid = 7, FirstTeamUid = 70, ClubName = "Crisis FC", Players = players };
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 404 });

            Assert.NotEmpty(res.TopCandidates);
            var best = res.TopCandidates[0];
            Assert.Equal(11, best.Slots.Length);
            Assert.Equal(1, best.Slots[0].PlayerUid);
            Assert.Equal(FmPositionId.GK, best.Slots[0].IpPos);
            Assert.Equal(11, best.Slots.Select(s => s.PlayerUid).Distinct().Count());
        }

        [Fact]
        public void Evolve_Top3Candidates_AlwaysHaveDistinctShapeSignatures()
        {
            var snap = TestSquadFactory.CreateBalancedClub(baseLevel: 14, count: 28);
            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { Seed = 515 });

            Assert.Equal(3, res.TopCandidates.Count);
            var sigs = new HashSet<(string, string)>();
            foreach (var c in res.TopCandidates)
            {
                var ipSig = FormationCatalog.Get(c.IpFormation).ShapeSignature;
                var oopSig = FormationCatalog.Get(c.OopFormation).ShapeSignature;
                Assert.True(sigs.Add((ipSig, oopSig)),
                    $"Duplicate shape signature in Top 3: {c.IpFormation}({ipSig}) / {c.OopFormation}({oopSig})");
            }
        }
    }
}
