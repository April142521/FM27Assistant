using System;
using System.Collections.Generic;
using System.IO;
using FM27Assistant;
using Xunit;

namespace TacticCore.Tests
{
    public class PlayerGrowthTests
    {
        private static ObservedPlayerCa P(int uid, int ca, int pa, bool loanIn = false, bool trial = false, bool fail = false)
        {
            return new ObservedPlayerCa
            {
                PersonUid = uid,
                Name = $"Player_{uid}",
                CurrentAbility = ca,
                PotentialAbility = pa,
                IsLoanIn = loanIn,
                IsTrialIn = trial,
                ReadFailed = fail
            };
        }

        [Fact]
        public void FirstScan_InitializesBaselines_ExcludesLoansAndTrialists_NoBoost()
        {
            var file = new PlayerGrowthStateFile();
            var st = PlayerGrowthCore.GetOrCreateTeamState(file, 100);

            var res = PlayerGrowthCore.EvaluateScan(st, 739000, new[]
            {
                P(1, 100, 140),
                P(2, 110, 150, loanIn: true),
                P(3, 95, 130, trial: true)
            }, excludeLoans: true);

            Assert.Equal(1, res.EligibleCount);
            Assert.Equal(2, res.ExcludedLoanOrTrialCount);
            Assert.Equal(1, res.NewBaselinesAdded);
            Assert.Empty(res.Boosts);
            Assert.True(st.ActiveBaselines.ContainsKey(1));
            Assert.False(st.ActiveBaselines.ContainsKey(2));
            Assert.False(st.ActiveBaselines.ContainsKey(3));
        }

        [Fact]
        public void NaturalGrowth_DoublesGain_RespectsPaCap_AndIgnoresDecline()
        {
            var st = new TeamGrowthState { TeamUid = 100 };
            PlayerGrowthCore.EvaluateScan(st, 739000, new[]
            {
                P(1, 100, 140), // will grow +2 -> target 104
                P(2, 138, 140), // will grow +1 to 139, +1 extra hits PA cap 140
                P(3, 139, 140), // will grow +1 to 140 (at PA cap) -> no extra
                P(4, 130, 140)  // veteran declines to 128 -> baseline syncs down, no boost
            });

            var res = PlayerGrowthCore.EvaluateScan(st, 739007, new[]
            {
                P(1, 102, 140),
                P(2, 139, 140),
                P(3, 140, 140),
                P(4, 128, 140)
            });

            Assert.Equal(2, res.Boosts.Count);

            var b1 = Assert.Single(res.Boosts, b => b.PersonUid == 1);
            Assert.Equal(2, b1.NaturalDelta);
            Assert.Equal(2, b1.ExtraDelta);
            Assert.Equal(104, b1.TargetCa);

            var b2 = Assert.Single(res.Boosts, b => b.PersonUid == 2);
            Assert.Equal(1, b2.NaturalDelta);
            Assert.Equal(1, b2.ExtraDelta);
            Assert.Equal(140, b2.TargetCa);

            Assert.Equal(140, st.ActiveBaselines[3]);
            Assert.Equal(128, st.ActiveBaselines[4]);

            // Commit writes -> subsequent scan with same CA produces 0 boosts (no feedback loop!)
            PlayerGrowthCore.CommitBoostResult(st, 739007, 1, 102, 104, succeeded: true);
            PlayerGrowthCore.CommitBoostResult(st, 739007, 2, 139, 140, succeeded: true);

            var res2 = PlayerGrowthCore.EvaluateScan(st, 739014, new[]
            {
                P(1, 104, 140),
                P(2, 140, 140),
                P(3, 140, 140),
                P(4, 128, 140)
            });
            Assert.Empty(res2.Boosts);
        }

        [Fact]
        public void RosterChurn_LoanOutAndReturn_RebaselinesWithoutFalseBoost()
        {
            var st = new TeamGrowthState { TeamUid = 100 };
            PlayerGrowthCore.EvaluateScan(st, 739000, new[] { P(1, 100, 150), P(2, 110, 150) });

            // Player 2 leaves (loaned out / demoted / sold), Player 3 joins newly
            var rLeave = PlayerGrowthCore.EvaluateScan(st, 739007, new[] { P(1, 100, 150), P(3, 120, 160) });
            Assert.Equal(1, rLeave.RemovedCount);
            Assert.Equal(1, rLeave.NewBaselinesAdded);
            Assert.False(st.ActiveBaselines.ContainsKey(2));
            Assert.Equal(120, st.ActiveBaselines[3]);
            Assert.Empty(rLeave.Boosts);

            // Player 2 returns later at CA 115 -> must only re-baseline, NOT boost +5!
            var rReturn = PlayerGrowthCore.EvaluateScan(st, 739100, new[] { P(1, 100, 150), P(2, 115, 150), P(3, 120, 160) });
            Assert.Empty(rReturn.Boosts);
            Assert.Equal(115, st.ActiveBaselines[2]);
        }

        [Fact]
        public void ManualIgeEdit_AndSuspiciousJump_AreNeverDoubled()
        {
            var st = new TeamGrowthState { TeamUid = 100 };
            PlayerGrowthCore.EvaluateScan(st, 739000, new[] { P(1, 100, 180), P(2, 100, 180) });

            // User manually edits Player 1 from 100 -> 103 via live IGE hook
            Assert.True(PlayerGrowthCore.RecordManualCaEdit(st, 1, 103));

            // Player 2 jumped +20 offline (suspicious jump > maxNaturalDelta)
            var res = PlayerGrowthCore.EvaluateScan(st, 739007, new[] { P(1, 103, 180), P(2, 120, 180) });
            Assert.Empty(res.Boosts);
            Assert.Equal(1, res.SkippedSuspiciousCount);
            Assert.Equal(103, st.ActiveBaselines[1]);
            Assert.Equal(120, st.ActiveBaselines[2]);
        }

        [Fact]
        public void SaveLoadRollback_RestoresEarlierSnapshotCleanly()
        {
            var st = new TeamGrowthState { TeamUid = 100 };
            PlayerGrowthCore.EvaluateScan(st, 739000, new[] { P(1, 100, 150) });

            // Week 2: grew 100->101, boosted to 102
            var r2 = PlayerGrowthCore.EvaluateScan(st, 739007, new[] { P(1, 101, 150) });
            Assert.Single(r2.Boosts);
            PlayerGrowthCore.CommitBoostResult(st, 739007, 1, 101, 102, succeeded: true);

            // User loads earlier save from day 739003 (CA is 101 naturally since 739000!)
            Assert.True(PlayerGrowthCore.ShouldAutoScan(st, 739003));
            var rLoad = PlayerGrowthCore.EvaluateScan(st, 739003, new[] { P(1, 101, 150) });
            Assert.True(rLoad.RolledBack);
            var b = Assert.Single(rLoad.Boosts);
            Assert.Equal(100, b.PrevCa);
            Assert.Equal(102, b.TargetCa);
        }

        [Fact]
        public void TransientReadTimeout_PreservesExistingBaseline()
        {
            var st = new TeamGrowthState { TeamUid = 100 };
            PlayerGrowthCore.EvaluateScan(st, 739000, new[] { P(1, 100, 150) });

            // Scan 2: Player 1 read timed out
            var rTimeout = PlayerGrowthCore.EvaluateScan(st, 739007, new[] { P(1, 0, 0, fail: true) });
            Assert.Equal(1, rTimeout.ReadFailedCount);
            Assert.Equal(0, rTimeout.RemovedCount);
            Assert.Equal(100, st.ActiveBaselines[1]);

            // Scan 3: Player 1 recovers at CA 101 -> still catches +1!
            var rNext = PlayerGrowthCore.EvaluateScan(st, 739014, new[] { P(1, 101, 150) });
            var b = Assert.Single(rNext.Boosts);
            Assert.Equal(102, b.TargetCa);
        }

        [Fact]
        public void StatePersistence_RoundTripsJsonAccurately()
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"fm27_growth_test_{Guid.NewGuid():N}.json");
            try
            {
                var file = new PlayerGrowthStateFile();
                var st = PlayerGrowthCore.GetOrCreateTeamState(file, 402653788);
                PlayerGrowthCore.EvaluateScan(st, 739000, new[] { P(16805671, 103, 135) });

                PlayerGrowthCore.SaveState(tmp, file);
                var loaded = PlayerGrowthCore.LoadState(tmp);
                Assert.True(loaded.Teams.ContainsKey(402653788));
                Assert.Equal(103, loaded.Teams[402653788].ActiveBaselines[16805671]);
                Assert.Single(loaded.Teams[402653788].Snapshots);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
}
