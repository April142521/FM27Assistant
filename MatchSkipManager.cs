using System;
using System.IO;
using System.Text;
using FM.GamePlugin;
using FM.UI;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Module D: Spacebar Auto-Instant-Result &amp; Default "Do Not Use Match Plan" (-1)
    /// - Intercepts Spacebar Continue / Submit Team on the Pre-Match Team Selection screen
    ///   and automatically triggers Instant Result with Match Plan = -1 ("不使用比赛计划").
    /// - Optionally runs Quick Pick (EventFmxQuickPick) right before skipping so injuries/suspensions
    ///   never block continuous Spacebar progression.
    /// - Defaults/forces "不使用比赛计划" (-1) when opening or confirming Instant Result manually.
    /// </summary>
    internal static class MatchSkipManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "match_skip_config.txt");

        public static bool SpacebarAutoSkipEnabled = true;
        public static bool AutoQuickPickEnabled = true;
        public static bool ForceNoMatchPlanEnabled = true;

        public static ContinueManagerModule LiveContinueManager;
        public static TacticReference LatestTacticRef;
        public static string Status = "Ready. Press Spacebar on Pre-Match screen to Auto-Skip!";

        private static float _lastSkipTriggerAt = -10f;
        private static bool _skipInFlight = false;
        private static bool _sawInstantResultEvent = false;
        private static bool _sawConfirmTeamEvent = false;
        private static int _matchesSkippedCount = 0;

        public static int MatchesSkippedCount => _matchesSkippedCount;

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
                    if (k == "SpacebarAutoSkip") bool.TryParse(v, out SpacebarAutoSkipEnabled);
                    else if (k == "AutoQuickPick") bool.TryParse(v, out AutoQuickPickEnabled);
                    else if (k == "ForceNoMatchPlan") bool.TryParse(v, out ForceNoMatchPlanEnabled);
                }
            }
            catch { }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Match Skip Config");
                sb.AppendLine($"SpacebarAutoSkip={SpacebarAutoSkipEnabled}");
                sb.AppendLine($"AutoQuickPick={AutoQuickPickEnabled}");
                sb.AppendLine($"ForceNoMatchPlan={ForceNoMatchPlanEnabled}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static void ObserveTacticRef(InteropReference r)
        {
            if (r == null) return;
            try
            {
                var tr = r.TryCast<TacticReference>();
                if (tr != null)
                {
                    LatestTacticRef = tr;
                }
            }
            catch { }
        }

        public static void OnInstantResultEventObserved()
        {
            _sawInstantResultEvent = true;
        }

        public static void OnConfirmTeamSelectionObserved()
        {
            _sawConfirmTeamEvent = true;
        }

        public static TypedValue BuildNoMatchPlanPayload()
        {
            return FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("不使用比赛计划", -1));
        }

        public static TacticReference ResolveTacticRef(TacticReference preferred = null)
        {
            if (preferred != null)
            {
                LatestTacticRef = preferred;
                return preferred;
            }
            if (LatestTacticRef != null) return LatestTacticRef;
            if (Plugin.SessionGuid > 0 && Plugin.CurrentTeamUid > 0)
                return FMProtocol.BuildTeamTacticRef(Plugin.SessionGuid, Plugin.CurrentTeamUid, 1);
            return null;
        }

        /// <summary>
        /// Checks whether FM27 is currently parked on the Pre-Match Team Selection screen
        /// waiting for the player to submit lineup / start match.
        /// </summary>
        public static bool IsOnPreMatchScreen(ContinueManagerModule cm)
        {
            if (cm == null) return false;
            try
            {
                if (cm.IsPreMatchTeamSelectionInFront()) return true;
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Triggers an Instant Result skip using "Do Not Use Match Plan" (-1).
        /// Optionally runs Quick Pick first to clear any injured/suspended gaps.
        /// </summary>
        public static bool TriggerInstantResultSkip(ContinueManagerModule cm = null, TacticReference tacticRef = null, string source = "Manual")
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (_skipInFlight || (now - _lastSkipTriggerAt) < 2.2f)
            {
                return true; // Swallow repeated Spacebar taps while skip is already running!
            }

            cm = cm ?? LiveContinueManager;
            if (cm != null)
            {
                try
                {
                    if (cm.m_isProcessingInstantResult)
                    {
                        Status = "Instant Result already processing...";
                        return true;
                    }
                }
                catch { }
            }

            var resolvedTactic = ResolveTacticRef(tacticRef);
            if (resolvedTactic == null)
            {
                Status = "Wait: TeamTactic not ready (open Pre-Match screen first).";
                return false;
            }

            _lastSkipTriggerAt = now;
            _skipInFlight = true;
            _sawInstantResultEvent = false;
            _sawConfirmTeamEvent = false;

            Action dispatchInstantResult = () =>
            {
                try
                {
                    var noPlanData = BuildNoMatchPlanPayload();
                    bool usedUiModule = false;

                    try
                    {
                        var irEvt = new InstantResultEvent();
                        irEvt.TacticReference = resolvedTactic;
                        irEvt.DataToSend = noPlanData;
                        ContinueManagerModule.ProcessInstantResult(irEvt);
                        usedUiModule = true;
                        Plugin.Logger?.LogInfo($"[MatchSkip] ({source}) Called ContinueManagerModule.ProcessInstantResult (No Match Plan -1)!");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[MatchSkip] ProcessInstantResult threw, will fallback to raw events: {ex.Message}");
                    }

                    // Safety net 1: verify EventFmxRequestInstantResult fired; if not, send raw protocol events directly!
                    BindChannelClient.Delay(usedUiModule ? 0.45f : 0.05f, () =>
                    {
                        try
                        {
                            if (!_sawInstantResultEvent && Plugin.LiveInterop != null)
                            {
                                Plugin.Logger?.LogInfo($"[MatchSkip] ({source}) Direct fallback: sending EventFmxRequestInstantResult(-1) + EventFmxConfirmTeamSelection!");
                                Plugin.LiveInterop.SendEvent(
                                    (uint)InteropEventIDs.EventFmxRequestInstantResult,
                                    resolvedTactic,
                                    noPlanData);

                                BindChannelClient.Delay(0.40f, () =>
                                {
                                    SendConfirmIfNeeded(cm, resolvedTactic, source + "-Direct");
                                });
                            }
                            else
                            {
                                // Safety net 2: if FM27 didn't auto-confirm team selection within 1.8s, confirm it cleanly!
                                BindChannelClient.Delay(1.80f, () =>
                                {
                                    SendConfirmIfNeeded(cm, resolvedTactic, source + "-AutoConfirm");
                                });
                            }
                        }
                        catch (Exception ex)
                        {
                            Plugin.Logger?.LogWarning($"[MatchSkip] Direct fallback err: {ex.Message}");
                        }
                        finally
                        {
                            _matchesSkippedCount++;
                            Status = $"Auto-Skipped match #{_matchesSkippedCount} (No Match Plan)!";
                            BindChannelClient.Delay(1.6f, () => { _skipInFlight = false; });
                        }
                    });
                }
                catch (Exception ex)
                {
                    _skipInFlight = false;
                    Status = "Auto-Skip err: " + ex.Message;
                    Plugin.Logger?.LogError($"[MatchSkip] Trigger err: {ex}");
                }
            };

            if (AutoQuickPickEnabled && Plugin.LiveInterop != null)
            {
                // Module E integration: preserve evolved healthy XI and only swap injured/suspended/tired slots!
                var saved = TacticManager.ActiveSavedState;
                bool useEvolvedProtection =
                    TacticManager.PreserveEvolvedXiOnSkip &&
                    saved != null &&
                    saved.TeamUid > 0 &&
                    saved.TeamUid == Plugin.CurrentTeamUid &&
                    saved.Slots != null &&
                    saved.Slots.Length >= 11 &&
                    !SquadReader.IsBusy &&
                    !TacticWriter.IsBusy;

                if (useEvolvedProtection)
                {
                    Status = $"({source}) Checking fitness to protect Evolved XI...";
                    bool finished = false;
                    Action executeSafeFallbackQuickPick = () =>
                    {
                        try
                        {
                            // Protect XI is ON: NEVER call EventFmxQuickPick (which wipes the entire evolved XI!).
                            // Use EventFmxQuickPickUnpickedOnly so only missing slots & bench seats are filled.
                            Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxQuickPickUnpickedOnly, resolvedTactic, FMProtocol.DynBool(true));
                            Plugin.Logger?.LogInfo($"[MatchSkip] ({source}) Safe fallback EventFmxQuickPickUnpickedOnly(true) before Instant Result (preserving picked XI).");
                            BindChannelClient.Delay(0.35f, dispatchInstantResult);
                        }
                        catch { dispatchInstantResult(); }
                    };
                    Action runFallbackQuickPick = () =>
                    {
                        if (finished) return;
                        finished = true;
                        executeSafeFallbackQuickPick();
                    };

                    var cachedSnap = (TacticManager.LastSnapshot != null && TacticManager.LastSnapshot.FirstTeamUid == Plugin.CurrentTeamUid)
                        ? TacticManager.LastSnapshot
                        : null;

                    // Safety timeout so Spacebar skip NEVER hangs even if a binding read stalls
                    BindChannelClient.Delay(cachedSnap != null ? 8.5f : 12.0f, runFallbackQuickPick);

                    SquadReader.CaptureMatchdayAvailability(cachedSnap, TacticManager.IncludeYouthAndReserves, (liveSnap, err) =>
                    {
                        if (finished) return;
                        if (liveSnap == null || !string.IsNullOrEmpty(err))
                        {
                            Plugin.Logger?.LogWarning($"[MatchSkip] Matchday availability read failed ({err}), falling back to UnpickedOnly.");
                            runFallbackQuickPick();
                            return;
                        }

                        // Use 65% threshold so normal 2-match-week tiredness (68%-79%) keeps core starters on the pitch;
                        // only genuinely injured, suspended, heavy-fatigue, or <65% exhausted starters are rotated.
                        var res = TacticCore.MatchdayLineupResolver.Resolve(saved, liveSnap, TacticManager.IncludeYouthAndReserves, minConditionPct: 65);
                        if (!res.Valid)
                        {
                            Plugin.Logger?.LogInfo("[MatchSkip] Saved evolved plan not applicable for current squad, falling back to UnpickedOnly.");
                            runFallbackQuickPick();
                            return;
                        }

                        finished = true;
                        Status = $"({source}) Protected XI ({res.PreservedCount}/11 kept, {res.SwappedCount} subbed) -> Skipping...";
                        Plugin.Logger?.LogInfo($"[MatchSkip] ({source}) Evolved XI Protection: kept={res.PreservedCount}, swapped={res.SwappedCount}" +
                            (res.SwapNotes.Count > 0 ? " | " + string.Join("; ", res.SwapNotes) : ""));

                        TacticWriter.ApplyMatchdayLineupOnly(resolvedTactic, res.StarterUids, (ok, msg) =>
                        {
                            if (!ok)
                            {
                                Plugin.Logger?.LogWarning($"[MatchSkip] ApplyMatchdayLineupOnly failed ({msg}), falling back to UnpickedOnly.");
                                executeSafeFallbackQuickPick();
                                return;
                            }
                            BindChannelClient.Delay(0.25f, dispatchInstantResult);
                        }, liveSnap);
                    }, isCancelled: () => finished);
                }
                else
                {
                    try
                    {
                        Status = $"({source}) Quick-Picking XI -> Instant Result (No Plan)...";
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxQuickPick,
                            resolvedTactic,
                            FMProtocol.DynBool(true));
                        Plugin.Logger?.LogInfo($"[MatchSkip] ({source}) Sent EventFmxQuickPick(true) before Instant Result.");
                        BindChannelClient.Delay(0.35f, dispatchInstantResult);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[MatchSkip] QuickPick err: {ex.Message}");
                        dispatchInstantResult();
                    }
                }
            }
            else
            {
                Status = $"({source}) Skipping match (No Match Plan)...";
                dispatchInstantResult();
            }

            return true;
        }

        private static void SendConfirmIfNeeded(ContinueManagerModule cm, TacticReference tacticRef, string tag)
        {
            if (_sawConfirmTeamEvent) return;
            try
            {
                if (cm != null)
                {
                    var ce = new ConfirmTeamSelectionEvent();
                    ce.TacticReference = tacticRef;
                    ce.UsingInstantResult = true;
                    ce.TeamSelectionCancelled = false;
                    cm.ProcessConfirmTeamSelection(ce);
                    Plugin.Logger?.LogInfo($"[MatchSkip] ({tag}) Called ProcessConfirmTeamSelection(UsingInstantResult=true).");
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[MatchSkip] ({tag}) ProcessConfirmTeamSelection err: {ex.Message}");
            }

            try
            {
                if (Plugin.LiveInterop != null)
                {
                    var confirm = FMProtocol.BuildConfirmTeamSelectionPayload(usingInstantResult: true, cancelled: false);
                    Plugin.LiveInterop.SendEvent(
                        (uint)InteropEventIDs.EventFmxConfirmTeamSelection,
                        tacticRef,
                        FMProtocol.DynRef(confirm));
                    Plugin.Logger?.LogInfo($"[MatchSkip] ({tag}) Sent direct EventFmxConfirmTeamSelection(UsingInstantResult=true).");
                }
            }
            catch (Exception ex2)
            {
                Plugin.Logger?.LogWarning($"[MatchSkip] ({tag}) Direct ConfirmTeamSelection err: {ex2.Message}");
            }
        }
    }
}
