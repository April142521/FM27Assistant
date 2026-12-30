using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FM27Assistant
{
    public sealed class ObservedPlayerCa
    {
        public int PersonUid { get; set; }
        public string Name { get; set; } = "";
        public int CurrentAbility { get; set; }
        public int PotentialAbility { get; set; }
        public bool IsLoanIn { get; set; }
        public bool IsTrialIn { get; set; }
        public bool ReadFailed { get; set; }
    }

    public sealed class CaBoostPlan
    {
        public int PersonUid { get; set; }
        public string Name { get; set; } = "";
        public int PrevCa { get; set; }
        public int ObservedCa { get; set; }
        public int NaturalDelta { get; set; }
        public int ExtraDelta { get; set; }
        public int TargetCa { get; set; }
        public int PotentialAbility { get; set; }
    }

    public sealed class CaBaselineSnapshot
    {
        public int GameDateDays { get; set; }
        public Dictionary<int, int> Baselines { get; set; } = new Dictionary<int, int>();
    }

    public sealed class TeamGrowthState
    {
        public int TeamUid { get; set; }
        public int LastScanDateDays { get; set; }
        public Dictionary<int, int> ActiveBaselines { get; set; } = new Dictionary<int, int>();
        public List<CaBaselineSnapshot> Snapshots { get; set; } = new List<CaBaselineSnapshot>();
    }

    public sealed class PlayerGrowthStateFile
    {
        public int Version { get; set; } = 1;
        public Dictionary<int, TeamGrowthState> Teams { get; set; } = new Dictionary<int, TeamGrowthState>();
    }

    public sealed class GrowthScanResult
    {
        public int TeamUid { get; set; }
        public int GameDateDays { get; set; }
        public int EligibleCount { get; set; }
        public int ExcludedLoanOrTrialCount { get; set; }
        public int ReadFailedCount { get; set; }
        public int NewBaselinesAdded { get; set; }
        public int RemovedCount { get; set; }
        public int SkippedSuspiciousCount { get; set; }
        public bool RolledBack { get; set; }
        public List<CaBoostPlan> Boosts { get; set; } = new List<CaBoostPlan>();
        public List<string> ExcludedNames { get; set; } = new List<string>();
    }

    /// <summary>
    /// Pure deterministic engine for First-Team 2x CA growth tracking.
    /// Zero Unity/IL2CPP dependencies so every edge case (roster churn, loan exclusion,
    /// PA capping, manual IGE edits, S/L date rollback, transient read timeouts) is unit-tested.
    /// </summary>
    public static class PlayerGrowthCore
    {
        public const int MaxSnapshotsPerTeam = 16;

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static TeamGrowthState GetOrCreateTeamState(PlayerGrowthStateFile file, int teamUid)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            if (file.Teams == null) file.Teams = new Dictionary<int, TeamGrowthState>();
            if (!file.Teams.TryGetValue(teamUid, out var st) || st == null)
            {
                st = new TeamGrowthState { TeamUid = teamUid };
                file.Teams[teamUid] = st;
            }
            if (st.ActiveBaselines == null) st.ActiveBaselines = new Dictionary<int, int>();
            if (st.Snapshots == null) st.Snapshots = new List<CaBaselineSnapshot>();
            return st;
        }

        public static bool ShouldAutoScan(TeamGrowthState teamState, int todayDateDays, int scanIntervalDays = 7)
        {
            if (todayDateDays <= 0) return false;
            if (teamState == null || teamState.LastScanDateDays <= 0 ||
                teamState.ActiveBaselines == null || teamState.ActiveBaselines.Count == 0)
            {
                return true;
            }
            if (todayDateDays < teamState.LastScanDateDays)
            {
                return true; // Save/Load date rollback detected
            }
            int interval = Math.Max(1, scanIntervalDays);
            return (todayDateDays - teamState.LastScanDateDays) >= interval;
        }

        public static int ComputeMaxNaturalDelta(int daysElapsed)
        {
            if (daysElapsed <= 0) return 6;
            int scaled = (daysElapsed / 5) + 4;
            if (scaled < 6) return 6;
            if (scaled > 15) return 15;
            return scaled;
        }

        /// <summary>
        /// Evaluates a first-team scan and returns exact CA boost instructions.
        /// Note: for boosted players, ActiveBaselines keeps prevCa until CommitBoostResult() confirms the IGE write.
        /// </summary>
        public static GrowthScanResult EvaluateScan(
            TeamGrowthState teamState,
            int todayDateDays,
            IReadOnlyList<ObservedPlayerCa> observedPlayers,
            bool excludeLoans = true,
            int extraPercent = 100)
        {
            if (teamState == null) throw new ArgumentNullException(nameof(teamState));
            if (teamState.ActiveBaselines == null) teamState.ActiveBaselines = new Dictionary<int, int>();
            if (teamState.Snapshots == null) teamState.Snapshots = new List<CaBaselineSnapshot>();

            var result = new GrowthScanResult
            {
                TeamUid = teamState.TeamUid,
                GameDateDays = todayDateDays
            };

            if (observedPlayers == null || observedPlayers.Count == 0)
                return result;

            // 1. Save/Load date rollback recovery
            if (todayDateDays > 0 && teamState.LastScanDateDays > 0 && todayDateDays < teamState.LastScanDateDays)
            {
                result.RolledBack = true;
                teamState.Snapshots.RemoveAll(s => s == null || s.GameDateDays > todayDateDays);
                if (teamState.Snapshots.Count > 0)
                {
                    teamState.Snapshots.Sort((a, b) => a.GameDateDays.CompareTo(b.GameDateDays));
                    var latest = teamState.Snapshots[teamState.Snapshots.Count - 1];
                    teamState.ActiveBaselines = latest.Baselines != null
                        ? new Dictionary<int, int>(latest.Baselines)
                        : new Dictionary<int, int>();
                    teamState.LastScanDateDays = latest.GameDateDays;
                }
                else
                {
                    teamState.ActiveBaselines.Clear();
                    teamState.LastScanDateDays = 0;
                }
            }

            int daysElapsed = (teamState.LastScanDateDays > 0 && todayDateDays > teamState.LastScanDateDays)
                ? (todayDateDays - teamState.LastScanDateDays)
                : 0;
            int maxNaturalDelta = ComputeMaxNaturalDelta(daysElapsed);

            // 2. Deduplicate current first-team roster and classify eligible / excluded / failed-read
            var rosterByUid = new Dictionary<int, ObservedPlayerCa>();
            for (int i = 0; i < observedPlayers.Count; i++)
            {
                var p = observedPlayers[i];
                if (p == null || p.PersonUid <= 0) continue;
                rosterByUid[p.PersonUid] = p;
            }

            var eligible = new List<ObservedPlayerCa>();
            var keepInBaselines = new HashSet<int>();

            foreach (var kv in rosterByUid)
            {
                var p = kv.Value;
                if (p.IsTrialIn || (excludeLoans && p.IsLoanIn))
                {
                    result.ExcludedLoanOrTrialCount++;
                    string tag = p.IsLoanIn ? "LoanIn" : "Trial";
                    result.ExcludedNames.Add($"{(string.IsNullOrEmpty(p.Name) ? $"UID {p.PersonUid}" : p.Name)} ({tag})");
                    continue; // Intentionally NOT added to keepInBaselines -> purged if previously tracked
                }

                if (p.ReadFailed || p.CurrentAbility < 1 || p.CurrentAbility > 200)
                {
                    result.ReadFailedCount++;
                    // Preserve existing baseline on transient timeout so next scan doesn't lose tracking
                    if (teamState.ActiveBaselines.ContainsKey(p.PersonUid))
                        keepInBaselines.Add(p.PersonUid);
                    continue;
                }

                keepInBaselines.Add(p.PersonUid);
                eligible.Add(p);
            }

            result.EligibleCount = eligible.Count;

            // 3. Purge departed / loaned-out / demoted / newly-excluded players from active baselines
            var toRemove = new List<int>();
            foreach (var uid in teamState.ActiveBaselines.Keys)
            {
                if (!keepInBaselines.Contains(uid))
                    toRemove.Add(uid);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                teamState.ActiveBaselines.Remove(toRemove[i]);
                result.RemovedCount++;
            }

            // 4. Evaluate CA delta for each eligible player
            eligible.Sort((a, b) => a.PersonUid.CompareTo(b.PersonUid));
            for (int i = 0; i < eligible.Count; i++)
            {
                var p = eligible[i];
                if (!teamState.ActiveBaselines.TryGetValue(p.PersonUid, out int prevCa))
                {
                    // Newly joined / promoted / returned from loan / first-time initialization
                    teamState.ActiveBaselines[p.PersonUid] = p.CurrentAbility;
                    result.NewBaselinesAdded++;
                    continue;
                }

                int delta = p.CurrentAbility - prevCa;
                if (delta <= 0)
                {
                    // Unchanged or natural aging decline -> sync baseline downward, never interfere
                    teamState.ActiveBaselines[p.PersonUid] = p.CurrentAbility;
                    continue;
                }

                if (delta > maxNaturalDelta)
                {
                    // Suspicious jump (e.g., manual IGE edit while plugin was off) -> accept baseline, do not boost
                    teamState.ActiveBaselines[p.PersonUid] = p.CurrentAbility;
                    result.SkippedSuspiciousCount++;
                    continue;
                }

                int cap = (p.PotentialAbility >= 1 && p.PotentialAbility <= 200) ? p.PotentialAbility : 200;
                if (p.CurrentAbility >= cap)
                {
                    teamState.ActiveBaselines[p.PersonUid] = p.CurrentAbility;
                    continue;
                }

                int extra = (delta * extraPercent + 50) / 100;
                int targetCa = Math.Min(cap, p.CurrentAbility + extra);
                if (targetCa > p.CurrentAbility)
                {
                    result.Boosts.Add(new CaBoostPlan
                    {
                        PersonUid = p.PersonUid,
                        Name = string.IsNullOrEmpty(p.Name) ? $"Player_{p.PersonUid}" : p.Name,
                        PrevCa = prevCa,
                        ObservedCa = p.CurrentAbility,
                        NaturalDelta = delta,
                        ExtraDelta = targetCa - p.CurrentAbility,
                        TargetCa = targetCa,
                        PotentialAbility = cap
                    });
                }
                else
                {
                    teamState.ActiveBaselines[p.PersonUid] = p.CurrentAbility;
                }
            }

            if (todayDateDays > 0)
            {
                teamState.LastScanDateDays = todayDateDays;
                UpsertSnapshot(teamState, todayDateDays);
            }

            return result;
        }

        /// <summary>
        /// Updates active baseline and current date snapshot after an IGE boost write finishes.
        /// On failure, baseline advances to observedCa so a disabled IGE doesn't cause infinite retries.
        /// </summary>
        public static void CommitBoostResult(TeamGrowthState teamState, int todayDateDays, int personUid, int observedCa, int writtenCa, bool succeeded)
        {
            if (teamState == null || personUid <= 0) return;
            if (teamState.ActiveBaselines == null) teamState.ActiveBaselines = new Dictionary<int, int>();

            int committed = succeeded ? writtenCa : observedCa;
            if (committed >= 1 && committed <= 200)
            {
                teamState.ActiveBaselines[personUid] = committed;
                if (todayDateDays > 0)
                    UpsertSnapshot(teamState, todayDateDays);
            }
        }

        /// <summary>
        /// Called when the user manually edits a player's CA via the official IGE UI,
        /// so the plugin will not mistake the manual jump for natural training growth.
        /// </summary>
        public static bool RecordManualCaEdit(TeamGrowthState teamState, int personUid, int newCa)
        {
            if (teamState == null || personUid <= 0 || newCa < 1 || newCa > 200) return false;
            if (teamState.ActiveBaselines == null || !teamState.ActiveBaselines.ContainsKey(personUid))
                return false;

            teamState.ActiveBaselines[personUid] = newCa;
            if (teamState.LastScanDateDays > 0)
                UpsertSnapshot(teamState, teamState.LastScanDateDays);
            return true;
        }

        private static void UpsertSnapshot(TeamGrowthState teamState, int dateDays)
        {
            if (teamState.Snapshots == null) teamState.Snapshots = new List<CaBaselineSnapshot>();
            CaBaselineSnapshot existing = null;
            for (int i = 0; i < teamState.Snapshots.Count; i++)
            {
                if (teamState.Snapshots[i] != null && teamState.Snapshots[i].GameDateDays == dateDays)
                {
                    existing = teamState.Snapshots[i];
                    break;
                }
            }

            var copy = new Dictionary<int, int>(teamState.ActiveBaselines);
            if (existing != null)
            {
                existing.Baselines = copy;
            }
            else
            {
                teamState.Snapshots.Add(new CaBaselineSnapshot
                {
                    GameDateDays = dateDays,
                    Baselines = copy
                });
            }

            teamState.Snapshots.Sort((a, b) => a.GameDateDays.CompareTo(b.GameDateDays));
            while (teamState.Snapshots.Count > MaxSnapshotsPerTeam)
            {
                teamState.Snapshots.RemoveAt(0);
            }
        }

        public static void SaveState(string path, PlayerGrowthStateFile state)
        {
            if (string.IsNullOrEmpty(path) || state == null) return;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(state, JsonOpts);
            File.WriteAllText(path, json, Encoding.UTF8);
        }

        public static PlayerGrowthStateFile LoadState(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return new PlayerGrowthStateFile();
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<PlayerGrowthStateFile>(json, JsonOpts);
                return loaded ?? new PlayerGrowthStateFile();
            }
            catch
            {
                return new PlayerGrowthStateFile();
            }
        }
    }
}
