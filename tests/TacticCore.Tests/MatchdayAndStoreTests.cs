using System;
using System.IO;
using System.Linq;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class MatchdayAndStoreTests
    {
        private static (SquadSnapshot Snap, EvolutionResult Res, EvolvedTacticState State) BuildSavedScenario()
        {
            var snap = TestSquadFactory.CreateBalancedClub(baseLevel: 13, count: 24);
            var wonderkid = TestSquadFactory.MakePlayer(999, "YouthGem", 18, FmPositionId.AML, FmPositionId.AMR,
                leftFoot: 12, rightFoot: 20, tier: SquadTier.YouthU18, age: 17);
            snap.Players.Add(wonderkid);

            var res = TacticEvolver.Evolve(snap, new EvolutionOptions { IncludeYouthAndReserves = true, Seed = 555 });
            var state = EvolvedTacticState.FromEvolved(res.TopCandidates[0], snap.ClubUid, snap.FirstTeamUid, 1);
            return (snap, res, state);
        }

        [Fact]
        public void Resolve_PreservesAll11HealthyEvolvedStarters()
        {
            var (snap, _, state) = BuildSavedScenario();

            var resolved = MatchdayLineupResolver.Resolve(state, snap, includeYouthAndReserves: true, minConditionPct: 80);

            Assert.True(resolved.Valid);
            Assert.Equal(11, resolved.PreservedCount);
            Assert.Equal(0, resolved.SwappedCount);
            for (int i = 0; i < 11; i++)
                Assert.Equal(state.Slots[i].PlayerUid, resolved.StarterUids[i]);
        }

        [Fact]
        public void Resolve_ReplacesInjuredSuspendedAndFatiguedStartersObjectively()
        {
            var (snap, _, state) = BuildSavedScenario();

            int gkUid = state.Slots[0].PlayerUid;
            int slot5Uid = state.Slots[5].PlayerUid;
            int slot9Uid = state.Slots[9].PlayerUid;

            snap.Players.First(p => p.PersonUid == gkUid).IsSuspended = true;
            snap.Players.First(p => p.PersonUid == slot5Uid).IsInjured = true;
            snap.Players.First(p => p.PersonUid == slot9Uid).ConditionPct = 68;

            var resolved = MatchdayLineupResolver.Resolve(state, snap, includeYouthAndReserves: true, minConditionPct: 80);

            Assert.True(resolved.Valid);
            Assert.Equal(8, resolved.PreservedCount);
            Assert.Equal(3, resolved.SwappedCount);
            Assert.NotEqual(gkUid, resolved.StarterUids[0]);
            Assert.Equal(102, resolved.StarterUids[0]); // Backup GK (UID 102)
            Assert.NotEqual(slot5Uid, resolved.StarterUids[5]);
            Assert.NotEqual(slot9Uid, resolved.StarterUids[9]);
            Assert.Equal(11, resolved.StarterUids.Distinct().Count());
            Assert.Equal(3, resolved.SwapNotes.Count);
        }

        [Fact]
        public void Resolve_ManualApplyMinConditionZero_KeepsPostMatchTiredStartersAndStillReplacesInjured()
        {
            var (snap, _, state) = BuildSavedScenario();

            int tiredUid = state.Slots[4].PlayerUid;
            int heavyFatigueUid = state.Slots[6].PlayerUid;
            int injuredUid = state.Slots[8].PlayerUid;

            snap.Players.First(p => p.PersonUid == tiredUid).ConditionPct = 67;
            snap.Players.First(p => p.PersonUid == heavyFatigueUid).ConditionPct = 55;
            snap.Players.First(p => p.PersonUid == heavyFatigueUid).IsHeavyFatigue = true;
            snap.Players.First(p => p.PersonUid == injuredUid).IsInjured = true;

            var resolved = MatchdayLineupResolver.Resolve(state, snap, includeYouthAndReserves: true, minConditionPct: 0);

            Assert.True(resolved.Valid);
            Assert.Equal(10, resolved.PreservedCount);
            Assert.Equal(1, resolved.SwappedCount);
            Assert.Equal(tiredUid, resolved.StarterUids[4]);
            Assert.Equal(heavyFatigueUid, resolved.StarterUids[6]);
            Assert.NotEqual(injuredUid, resolved.StarterUids[8]);
        }

        [Fact]
        public void Resolve_MultiAbsenceCascade_NeverDuplicatesPlayer_AndKeepsGkInSlot0()
        {
            var (snap, _, state) = BuildSavedScenario();

            // Disable 6 of the 11 starters AND backup GK -> tests graceful GK fallback & zero duplicate players!
            for (int i = 0; i < 6; i++)
                snap.Players.First(p => p.PersonUid == state.Slots[i].PlayerUid).IsInjured = true;
            snap.Players.First(p => p.PersonUid == 102).IsSuspended = true;

            // Add a 3rd fit GK to make sure GK slot still picks a fit GK
            var thirdGk = TestSquadFactory.MakePlayer(777, "ThirdGK", 10, FmPositionId.GK);
            snap.Players.Add(thirdGk);

            var resolved = MatchdayLineupResolver.Resolve(state, snap, includeYouthAndReserves: true, minConditionPct: 80);

            Assert.True(resolved.Valid);
            Assert.Equal(11, resolved.StarterUids.Length);
            Assert.Equal(11, resolved.StarterUids.Distinct().Count());
            Assert.Equal(777, resolved.StarterUids[0]); // Fit GK always placed in Slot 0
            Assert.DoesNotContain(resolved.StarterUids, uid => uid <= 0);
        }

        [Fact]
        public void Resolve_MismatchedTeamUid_ReturnsInvalid_AndMissingSoldStarterIsReplaced()
        {
            var (snap, _, state) = BuildSavedScenario();

            // 1. Club switch: TeamUid mismatch -> Invalid (falls back to native QuickPick)
            var otherClub = TestSquadFactory.CreateBalancedClub(12, count: 18);
            otherClub.FirstTeamUid = 99999999;
            var mismatch = MatchdayLineupResolver.Resolve(state, otherClub, includeYouthAndReserves: true);
            Assert.False(mismatch.Valid);

            // 2. Same club, but Slot 7 player was sold (missing from live squad)
            int soldUid = state.Slots[7].PlayerUid;
            snap.Players.RemoveAll(p => p.PersonUid == soldUid);
            var afterSale = MatchdayLineupResolver.Resolve(state, snap, includeYouthAndReserves: true);
            Assert.True(afterSale.Valid);
            Assert.Equal(10, afterSale.PreservedCount);
            Assert.Equal(1, afterSale.SwappedCount);
            Assert.DoesNotContain(soldUid, afterSale.StarterUids);
            Assert.Equal(11, afterSale.StarterUids.Distinct().Count());
        }

        [Fact]
        public void Store_RoundTripsStateAndSnapshotJson()
        {
            var (snap, _, state) = BuildSavedScenario();
            string dir = Path.Combine(Path.GetTempPath(), "fm27_tactic_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string statePath = Path.Combine(dir, "evolved_tactic_state.json");
                string snapPath = Path.Combine(dir, "squad_snapshot.json");

                EvolvedTacticStore.SaveState(statePath, state);
                var loadedState = EvolvedTacticStore.LoadState(statePath);
                Assert.NotNull(loadedState);
                Assert.Equal(state.ClubUid, loadedState.ClubUid);
                Assert.Equal(state.TeamUid, loadedState.TeamUid);
                Assert.Equal(state.IpFormation, loadedState.IpFormation);
                Assert.Equal(state.OopFormation, loadedState.OopFormation);
                Assert.Equal(11, loadedState.Slots.Length);
                Assert.Equal(state.Slots[3].PlayerUid, loadedState.Slots[3].PlayerUid);
                Assert.Equal(state.Slots[3].IpRole, loadedState.Slots[3].IpRole);
                Assert.Equal(state.Instructions.Mentality, loadedState.Instructions.Mentality);

                EvolvedTacticStore.SaveSnapshot(snapPath, snap);
                var loadedSnap = EvolvedTacticStore.LoadSnapshot(snapPath);
                Assert.NotNull(loadedSnap);
                Assert.Equal(snap.ClubUid, loadedSnap.ClubUid);
                Assert.Equal(snap.Players.Count, loadedSnap.Players.Count);
                Assert.Equal(snap.Players[0].Attrs.Reflexes, loadedSnap.Players[0].Attrs.Reflexes);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void ReportFormatter_OutputsBilingualChineseDetailsAndYouthTags()
        {
            var (snap, res, _) = BuildSavedScenario();
            string report = TacticReportFormatter.FormatReport(snap, res);

            Assert.Contains("FM27Assistant", report);
            Assert.Contains("有球", report);
            Assert.Contains("无球", report);
            Assert.Contains("[U18]", report);
            Assert.Contains("YouthGem", report);
            Assert.Contains("引援", report);
            Assert.Contains("#1", report);
        }
    }
}
