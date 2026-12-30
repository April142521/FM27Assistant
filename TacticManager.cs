using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FM27Assistant.TacticCore;

namespace FM27Assistant
{
    /// <summary>
    /// Module E Controller: orchestrates SquadReader -> background Task.Run(TacticEvolver.Evolve)
    /// -> Top 3 UI preview -> TacticWriter clean-slate apply -> persisted state for Module D XI protection.
    /// </summary>
    internal static class TacticManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "tactic_config.txt");
        private static readonly string StatePath = Path.Combine(Plugin.DataDir, "evolved_tactic_state.json");
        private static readonly string ReportPath = Path.Combine(Plugin.LogDir, "tactic_report.txt");
        private static readonly string SchemaPath = Path.Combine(Plugin.LogDir, "tactic_schema.txt");

        public static bool AllowAsymmetric = true;
        public static bool IncludeYouthAndReserves = true;
        public static bool UseMetaEngine = true;
        public static bool PickXiOnApply = true;
        public static bool PreserveEvolvedXiOnSkip = true;
        public static int TargetTacticSlot = 1; // 1..3

        public static SquadSnapshot LastSnapshot;
        public static EvolutionResult LastResult;
        public static int SelectedCandidateIndex = 0;
        public static EvolvedTacticState ActiveSavedState;

        public static string Status = "Ready. Click EVOLVE BEST TACTICS to analyze club squad.";

        private static Task<EvolutionResult> _evolveTask;
        private static SquadSnapshot _pendingSnap;
        private static int _seedOffset = 0;
        private static bool _schemaDumped = false;

        public static bool IsBusy => SquadReader.IsBusy || TacticWriter.IsBusy || (_evolveTask != null && !_evolveTask.IsCompleted);

        public static void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                foreach (var raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line.StartsWith("#")) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "AllowAsymmetric") bool.TryParse(v, out AllowAsymmetric);
                    else if (k == "IncludeYouthAndReserves") bool.TryParse(v, out IncludeYouthAndReserves);
                    else if (k == "UseMetaEngine") bool.TryParse(v, out UseMetaEngine);
                    else if (k == "PickXiOnApply") bool.TryParse(v, out PickXiOnApply);
                    else if (k == "PreserveEvolvedXiOnSkip") bool.TryParse(v, out PreserveEvolvedXiOnSkip);
                    else if (k == "TargetTacticSlot" && int.TryParse(v, out int sl)) TargetTacticSlot = Math.Max(1, Math.Min(3, sl));
                }
            }
            catch { }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Tactic Evolver Config");
                sb.AppendLine($"AllowAsymmetric={AllowAsymmetric}");
                sb.AppendLine($"IncludeYouthAndReserves={IncludeYouthAndReserves}");
                sb.AppendLine($"UseMetaEngine={UseMetaEngine}");
                sb.AppendLine($"PickXiOnApply={PickXiOnApply}");
                sb.AppendLine($"PreserveEvolvedXiOnSkip={PreserveEvolvedXiOnSkip}");
                sb.AppendLine($"TargetTacticSlot={TargetTacticSlot}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static void LoadSavedPlan()
        {
            ActiveSavedState = EvolvedTacticStore.LoadState(StatePath);
            if (ActiveSavedState != null)
            {
                Plugin.Logger?.LogInfo($"[TacticManager] Loaded persisted evolved plan: Team={ActiveSavedState.TeamUid}, IP={ActiveSavedState.IpFormation}, OOP={ActiveSavedState.OopFormation}");
                // Preload cached squad snapshot from disk so Match 1 after restart avoids cold 16-prop read timeouts
                try
                {
                    string snapPath = Path.Combine(Plugin.LogDir, "squad_snapshot.json");
                    var cachedSnap = EvolvedTacticStore.LoadSnapshot(snapPath);
                    if (cachedSnap != null && cachedSnap.FirstTeamUid == ActiveSavedState.TeamUid && cachedSnap.Players != null && cachedSnap.Players.Count >= 11)
                    {
                        LastSnapshot = cachedSnap;
                        Plugin.Logger?.LogInfo($"[TacticManager] Preloaded cached squad snapshot ({cachedSnap.Players.Count} players) for Team={cachedSnap.FirstTeamUid}");
                    }
                }
                catch { }
            }
        }

        public static void StartEvolve(bool reRollSeed = false)
        {
            if (IsBusy)
            {
                Status = "Busy: wait for current operation to finish.";
                return;
            }

            if (!_schemaDumped)
            {
                _schemaDumped = true;
                FMProtocol.DumpTeamTacticSchema(SchemaPath);
            }

            if (reRollSeed) _seedOffset++;
            int seed = 20261225 + _seedOffset * 7919;

            // If Re-Rolling and we already have a fresh snapshot for this team, evolve immediately without re-reading bindings!
            if (reRollSeed && LastSnapshot != null && LastSnapshot.FirstTeamUid == Plugin.CurrentTeamUid && LastSnapshot.Players.Count >= 11)
            {
                LaunchEvolutionTask(LastSnapshot, seed);
                return;
            }

            Status = "Scanning club squads (First Team" + (IncludeYouthAndReserves ? " + U21/U18" : "") + ")...";
            SquadReader.CaptureClubSquad(IncludeYouthAndReserves, (snap, err) =>
            {
                if (snap == null || !string.IsNullOrEmpty(err))
                {
                    Status = "Squad read failed: " + (err ?? "unknown error");
                    return;
                }
                LastSnapshot = snap;
                LaunchEvolutionTask(snap, seed);
            });
        }

        private static void LaunchEvolutionTask(SquadSnapshot snap, int seed)
        {
            Status = $"Evolving dual-phase tactics for {snap.Players.Count} players...";
            _pendingSnap = snap;
            var opts = new EvolutionOptions
            {
                AllowAsymmetric = AllowAsymmetric,
                IncludeYouthAndReserves = IncludeYouthAndReserves,
                UseMetaEngine = UseMetaEngine,
                Seed = seed
            };
            _evolveTask = Task.Run(() => TacticEvolver.Evolve(snap, opts));
        }

        public static void Tick(float now)
        {
            // Invalidate cached squad & evolution preview automatically if the manager switched clubs
            if (!IsBusy && Plugin.CurrentTeamUid > 0 && LastSnapshot != null && LastSnapshot.FirstTeamUid != Plugin.CurrentTeamUid)
            {
                LastSnapshot = null;
                LastResult = null;
                SelectedCandidateIndex = 0;
                Status = "Club changed - click EVOLVE BEST TACTICS to scan your new squad.";
            }

            if (_evolveTask == null || !_evolveTask.IsCompleted) return;

            var task = _evolveTask;
            var snap = _pendingSnap;
            _evolveTask = null;
            _pendingSnap = null;

            if (task.IsFaulted)
            {
                string msg = task.Exception?.GetBaseException()?.Message ?? "evolution error";
                Status = "Evolve error: " + msg;
                Plugin.Logger?.LogError($"[TacticManager] Evolve faulted: {task.Exception}");
                return;
            }

            LastResult = task.Result;
            SelectedCandidateIndex = 0;

            if (LastResult == null || LastResult.TopCandidates.Count == 0)
            {
                Status = "No valid tactics found: " + (LastResult?.DiagnosticNote ?? "");
                return;
            }

            var top = LastResult.TopCandidates[0];
            Status = $"Evolved Top {LastResult.TopCandidates.Count} in {LastResult.ElapsedMs}ms! Best: {top.SummaryLine}";
            Plugin.Logger?.LogInfo($"[TacticManager] {Status} ({LastResult.DiagnosticNote})");

            // Auto-export full Chinese/English report to logs/tactic_report.txt
            ExportFullReport(silent: true);
        }

        public static EvolvedTactic GetSelectedCandidate()
        {
            if (LastResult == null || LastResult.TopCandidates == null || LastResult.TopCandidates.Count == 0)
                return null;
            int idx = Math.Max(0, Math.Min(LastResult.TopCandidates.Count - 1, SelectedCandidateIndex));
            return LastResult.TopCandidates[idx];
        }

        public static void ApplySelectedCandidate()
        {
            if (IsBusy)
            {
                Status = "Busy: wait for current operation to finish.";
                return;
            }
            var cand = GetSelectedCandidate();
            if (cand == null)
            {
                Status = "Run EVOLVE BEST TACTICS first.";
                return;
            }
            if (LastSnapshot == null || LastSnapshot.FirstTeamUid != Plugin.CurrentTeamUid)
            {
                Status = "Club changed - click EVOLVE BEST TACTICS for your current team first.";
                return;
            }

            Status = $"Applying #{cand.Rank} to Slot {TargetTacticSlot}...";
            TacticWriter.ApplyEvolvedTactic(cand, LastSnapshot, TargetTacticSlot, IncludeYouthAndReserves, PickXiOnApply, (ok, msg, liveState) =>
            {
                Status = msg;
                if (ok)
                {
                    ActiveSavedState = liveState ?? EvolvedTacticState.FromEvolved(cand, Plugin.CurrentClubUid, Plugin.CurrentTeamUid, TargetTacticSlot);
                    try
                    {
                        EvolvedTacticStore.SaveState(StatePath, ActiveSavedState);
                        Plugin.Logger?.LogInfo($"[TacticManager] Saved evolved_tactic_state.json for Team={ActiveSavedState.TeamUid}");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[TacticManager] SaveState err: {ex.Message}");
                    }
                }
            });
        }

        public static void ExportFullReport(bool silent = false)
        {
            if (LastResult == null)
            {
                if (!silent) Status = "Nothing to export yet — click EVOLVE first.";
                return;
            }
            try
            {
                string txt = TacticReportFormatter.FormatReport(LastSnapshot, LastResult);
                File.WriteAllText(ReportPath, txt, Encoding.UTF8);
                if (!silent) Status = $"Exported bilingual report -> {Path.GetFileName(ReportPath)}";
                Plugin.Logger?.LogInfo($"[TacticManager] Exported tactic report -> {ReportPath}");
            }
            catch (Exception ex)
            {
                if (!silent) Status = "Export failed: " + ex.Message;
            }
        }
    }
}
