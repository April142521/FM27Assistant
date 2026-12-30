using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FM.GamePlugin;
using FM.UI;
using FM27Assistant.TacticCore;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Automates 2x Current Ability (CA) growth for owned First-Team players only.
    /// - Scans strictly CurrentTeamUid::Players (excludes U21/U18, trialists, and optionally loaned-in players).
    /// - Fast zero-IGE reads via PersonReference::PlayerCurrentAbility / PlayerPotentialAbility / IsLoanIn / IsTrialIn.
    /// - Opens official IGE (EditorMode.PlayerAttributes) ONLY for players who actually gained natural CA,
    ///   verifies exact leaf path 0:1,1:0,2:0,3:1,4:0 (MaxValue==200, !IsReadOnly, PropertyValue==ObservedCa),
    ///   and writes target CA capped at PA.
    /// - Handles roster joins/departures/loan returns, club switches, manual IGE edits, and S/L date rollbacks.
    /// </summary>
    internal static class PlayerGrowthManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "player_growth_config.txt");
        private static readonly string StatePath = Path.Combine(Plugin.DataDir, "player_growth_state.json");
        private static readonly string AuditLogPath = Path.Combine(Plugin.LogDir, "player_growth_log.txt");

        public static bool Enabled = false;
        public static bool ExcludeLoans = true;
        public static int ScanIntervalDays = 7;

        public static bool IsBusy { get; private set; }
        public static string Status = "OFF (enable for 1st-team 2x CA growth).";
        public static int TotalBoostsApplied { get; private set; }
        public static int LastEligibleCount { get; private set; }
        public static int LastExcludedCount { get; private set; }

        private static readonly string[] ContainerProps = { "Sections", "SegmentedSections", "Fields", "Rows" };
        private static PlayerGrowthStateFile _state = new PlayerGrowthStateFile();
        private static float _nextAutoPollTime = 0f;
        private static int _internalWritingUid = 0;
        private static Dictionary<string, List<string>> _personPropContexts;
        private static HashSet<string> _personPropNames;
        private static bool _loggedLoanSchema = false;
        private static readonly object LogLock = new object();

        public static void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                foreach (var raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "Enabled") bool.TryParse(v, out Enabled);
                    else if (k == "ExcludeLoans") bool.TryParse(v, out ExcludeLoans);
                    else if (k == "ScanIntervalDays" && int.TryParse(v, out int d)) ScanIntervalDays = Math.Clamp(d, 1, 30);
                }
                Status = Enabled ? "2x CA Growth ON (waiting for save/date)..." : "OFF.";
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[PlayerGrowth] LoadConfig err: {ex.Message}");
            }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant First-Team 2x CA Growth Config");
                sb.AppendLine($"Enabled={Enabled}");
                sb.AppendLine($"ExcludeLoans={ExcludeLoans}");
                sb.AppendLine($"ScanIntervalDays={ScanIntervalDays}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[PlayerGrowth] SaveConfig err: {ex.Message}");
            }
        }

        public static void LoadState()
        {
            _state = PlayerGrowthCore.LoadState(StatePath);
        }

        private static void SaveState()
        {
            try { PlayerGrowthCore.SaveState(StatePath, _state); }
            catch (Exception ex) { Plugin.Logger?.LogWarning($"[PlayerGrowth] SaveState err: {ex.Message}"); }
        }

        private static void AppendAudit(string line)
        {
            try
            {
                lock (LogLock)
                {
                    File.AppendAllText(AuditLogPath, $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{TrainingManager.LatestGameDateStr}] {line}\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }

        private static int GetCurrentGameDateDays()
        {
            if (!TrainingManager.HasGameDate) return 0;
            try
            {
                var dt = GameDate.ToDateTime(TrainingManager.LatestGameDate);
                if (dt.Year < 1950 || dt.Year > 2200) return 0;
                return (int)(dt.Date.Ticks / TimeSpan.TicksPerDay);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Intercepts manual IGE CA edits from InteropHooks.OnUpdateChannelData so the plugin
        /// syncs the player's baseline and never double-boosts manual user edits.
        /// </summary>
        public static void OnEditorFieldWrite(string persistentId, uint propId, TypedValue data)
        {
            if (propId != FMProtocol.PropPropertyValue || string.IsNullOrEmpty(persistentId)) return;
            if (!persistentId.StartsWith("0:1,1:0,2:0,3:1,4:0,", StringComparison.Ordinal)) return;

            int personUid = 0;
            foreach (var pair in persistentId.Split(','))
            {
                var kv = pair.Split(':');
                if (kv.Length == 2 && uint.TryParse(kv[0], out uint k) && k == FMProtocol.KeyDbrc && int.TryParse(kv[1], out int v))
                {
                    personUid = v;
                    break;
                }
            }
            if (personUid <= 0 || personUid == _internalWritingUid) return;
            if (!FMProtocol.TryExtractInt(data, out int newCa) || newCa < 1 || newCa > 200) return;
            if (Plugin.CurrentTeamUid <= 0) return;

            var teamState = PlayerGrowthCore.GetOrCreateTeamState(_state, Plugin.CurrentTeamUid);
            if (PlayerGrowthCore.RecordManualCaEdit(teamState, personUid, newCa))
            {
                SaveState();
                AppendAudit($"[Manual IGE] UID {personUid} CA manually set to {newCa} -> baseline synced (no boost).");
                Plugin.Logger?.LogInfo($"[PlayerGrowth] Synced manual IGE CA edit for UID {personUid} -> {newCa}");
            }
        }

        public static void Tick(float realtimeNow)
        {
            if (!Enabled || IsBusy || realtimeNow < _nextAutoPollTime) return;
            _nextAutoPollTime = realtimeNow + 3.0f;

            if (StaffEditorService.IsBusy || SquadReader.IsBusy || TacticWriter.IsBusy) return;
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null ||
                Plugin.SessionGuid <= 0 || Plugin.CurrentTeamUid <= 0) return;

            int todayDays = GetCurrentGameDateDays();
            if (todayDays <= 0) return;

            var teamState = PlayerGrowthCore.GetOrCreateTeamState(_state, Plugin.CurrentTeamUid);
            if (PlayerGrowthCore.ShouldAutoScan(teamState, todayDays, ScanIntervalDays))
            {
                StartScan(manual: false);
            }
        }

        public static void StartScan(bool manual)
        {
            if (IsBusy)
            {
                if (manual) Status = "Scan already in progress...";
                return;
            }
            if (StaffEditorService.IsBusy)
            {
                Status = "Wait: StaffEditor is busy (retry shortly).";
                return;
            }
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null ||
                Plugin.SessionGuid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                Status = "Wait: Enter save (Team/Session not ready).";
                return;
            }

            TrainingManager.TryRefreshDateFromBindings();
            int todayDays = GetCurrentGameDateDays();
            if (todayDays <= 0)
            {
                Status = "Wait: Game date not detected yet.";
                return;
            }

            IsBusy = true;
            int guid = Plugin.SessionGuid;
            int teamUid = Plugin.CurrentTeamUid;
            Status = "Scanning 1st-team CA...";

            var teamRef = FMProtocol.BuildTeamRef(guid, teamUid);
            BindChannelClient.ReadProp(teamRef, "Players", tv =>
            {
                var refs = FMProtocol.ExtractInteropRefList(tv);
                var uids = new List<int>(refs.Count);
                var seen = new HashSet<int>();
                for (int i = 0; i < refs.Count; i++)
                {
                    if (refs[i] != null && refs[i].TryGetValue(FMProtocol.KeyDref, out int uid) && uid > 0 && seen.Add(uid))
                        uids.Add(uid);
                }

                if (uids.Count == 0)
                {
                    IsBusy = false;
                    Status = "Skipped scan: 0 first-team players returned.";
                    return;
                }

                var observed = new List<ObservedPlayerCa>(uids.Count);
                ReadPlayersBatch(guid, teamUid, todayDays, uids, 0, observed, manual);
            }, 2.5f);
        }

        private static Dictionary<string, List<string>> GetPersonPropContextMap()
        {
            if (_personPropContexts != null) return _personPropContexts;
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var namesSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loanProps = new List<string>();
            try
            {
                var props = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                PersonReference.GetPropertiesInternal(props);
                for (int i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    string raw = p.ToString();
                    int colon = raw.IndexOf(':');
                    string propName = colon > 0 ? raw.Substring(0, colon) : raw;
                    namesSet.Add(propName);

                    var ctxs = new Il2CppSystem.Collections.Generic.List<ContextID>();
                    PersonReference.GetContextsInternal(p.ID, ctxs);
                    if (ctxs.Count > 0)
                    {
                        var names = new List<string>(ctxs.Count);
                        for (int c = 0; c < ctxs.Count; c++)
                        {
                            string craw = ctxs[c].ToString();
                            int cc = craw.IndexOf(':');
                            names.Add(cc > 0 ? craw.Substring(0, cc) : craw);
                        }
                        map[propName] = names;
                    }

                    string low = propName.ToLowerInvariant();
                    if (low.Contains("loan") || low.Contains("trial"))
                        loanProps.Add(propName);
                }

                if (!_loggedLoanSchema)
                {
                    _loggedLoanSchema = true;
                    AppendAudit($"[Schema] PersonReference loan/trial props ({loanProps.Count}): {string.Join(", ", loanProps)}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[PlayerGrowth] GetPersonPropContextMap err: {ex.Message}");
            }
            _personPropNames = namesSet;
            _personPropContexts = map;
            return map;
        }

        private static bool HasPersonProp(string propName)
        {
            GetPersonPropContextMap();
            return _personPropNames != null && _personPropNames.Contains(propName);
        }

        private static Dictionary<string, TypedValue> BuildPersonContext(string propName, int guid, int teamUid)
        {
            var map = GetPersonPropContextMap();
            if (!map.TryGetValue(propName, out var req) || req == null || req.Count == 0)
                return null;

            var dict = new Dictionary<string, TypedValue>();
            foreach (var name in req)
            {
                string low = name.ToLowerInvariant();
                if (low.Contains("human") || low.Contains("manager"))
                {
                    if (Plugin.HumanUid > 0)
                        dict[name] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, Plugin.HumanUid));
                }
                else if (low.Contains("team"))
                {
                    if (teamUid > 0)
                        dict[name] = FMProtocol.DynInteropRef(FMProtocol.BuildTeamRef(guid, teamUid));
                }
            }
            return dict.Count > 0 ? dict : null;
        }

        private static void ReadPlayersBatch(
            int guid, int teamUid, int todayDays, List<int> uids, int offset,
            List<ObservedPlayerCa> observed, bool manual)
        {
            if (offset >= uids.Count)
            {
                EvaluateAndApply(guid, teamUid, todayDays, observed, manual);
                return;
            }

            int batch = Math.Min(6, uids.Count - offset);
            int remaining = batch;
            Status = $"Scanning 1st-team CA ({offset}/{uids.Count})...";

            for (int i = 0; i < batch; i++)
            {
                int uid = uids[offset + i];
                var personRef = FMProtocol.BuildPersonRef(guid, uid);
                ReadSinglePlayerCa(guid, teamUid, uid, personRef, obs =>
                {
                    observed.Add(obs);
                    remaining--;
                    if (remaining == 0)
                    {
                        BindChannelClient.Delay(0.02f, () =>
                            ReadPlayersBatch(guid, teamUid, todayDays, uids, offset + batch, observed, manual));
                    }
                });
            }
        }

        private static void ReadSinglePlayerCa(int guid, int teamUid, int uid, PersonReference personRef, Action<ObservedPlayerCa> onDone)
        {
            var obs = new ObservedPlayerCa { PersonUid = uid };
            bool gotCa = false;
            bool checkIsLoanIn = HasPersonProp("IsLoanIn");
            bool checkIsOnLoan = HasPersonProp("IsOnLoan");
            int left = 5 + (checkIsLoanIn ? 1 : 0) + (checkIsOnLoan ? 1 : 0);

            Action done = () =>
            {
                left--;
                if (left == 0)
                {
                    if (!gotCa || obs.CurrentAbility < 1 || obs.CurrentAbility > 200)
                        obs.ReadFailed = true;
                    onDone?.Invoke(obs);
                }
            };

            BindChannelClient.ReadPropWithContext(personRef, "Name", BuildPersonContext("Name", guid, teamUid), tv =>
            {
                string nm = FMProtocol.CleanDisplayName(FMProtocol.TryExtractString(tv));
                if (!string.IsNullOrEmpty(nm)) obs.Name = nm;
                done();
            }, 1.5f);

            BindChannelClient.ReadPropWithContext(personRef, "PlayerCurrentAbility", BuildPersonContext("PlayerCurrentAbility", guid, teamUid), tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int ca) && ca >= 1 && ca <= 200)
                {
                    obs.CurrentAbility = ca;
                    gotCa = true;
                }
                done();
            }, 1.5f);

            BindChannelClient.ReadPropWithContext(personRef, "PlayerPotentialAbility", BuildPersonContext("PlayerPotentialAbility", guid, teamUid), tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int pa) && pa >= 1 && pa <= 200)
                    obs.PotentialAbility = pa;
                done();
            }, 1.5f);

            BindChannelClient.ReadPropWithContext(personRef, "IsTrialIn", BuildPersonContext("IsTrialIn", guid, teamUid), tv =>
            {
                if (FMProtocol.TryExtractBool(tv, out bool trial) && trial)
                    obs.IsTrialIn = true;
                done();
            }, 1.5f);

            BindChannelClient.ReadPropWithContext(personRef, "PlayerStatusFlagsForTeam", BuildPersonContext("PlayerStatusFlagsForTeam", guid, teamUid), tv =>
            {
                ParseStatusFlagsForLoan(tv, obs);
                done();
            }, 1.5f);

            if (checkIsLoanIn)
            {
                BindChannelClient.ReadPropWithContext(personRef, "IsLoanIn", BuildPersonContext("IsLoanIn", guid, teamUid), tv =>
                {
                    if (FMProtocol.TryExtractBool(tv, out bool loan) && loan)
                        obs.IsLoanIn = true;
                    done();
                }, 1.5f);
            }

            if (checkIsOnLoan)
            {
                BindChannelClient.ReadPropWithContext(personRef, "IsOnLoan", BuildPersonContext("IsOnLoan", guid, teamUid), tv =>
                {
                    if (FMProtocol.TryExtractBool(tv, out bool onLoan) && onLoan)
                        obs.IsLoanIn = true;
                    done();
                }, 1.5f);
            }
        }

        private static void ParseStatusFlagsForLoan(TypedValue tv, ObservedPlayerCa obs)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var obj = tv.Get();
                if (obj == null) return;
                var dummy = new SquadPlayer { PersonUid = obs.PersonUid };

                var tvList = obj.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                if (tvList != null)
                {
                    for (int i = 0; i < tvList.Count; i++)
                        ApplyRecordStatusFlag(tvList[i]?.Get()?.TryCast<SI.Core.Record>(), dummy);
                }
                else
                {
                    var ienum = obj.TryCast<Il2CppSystem.Collections.IEnumerable>();
                    if (ienum != null)
                    {
                        var en = ienum.GetEnumerator();
                        while (en.MoveNext())
                        {
                            var item = en.Current;
                            if (item == null) continue;
                            var itemTv = item.TryCast<TypedValue>();
                            var r = itemTv != null ? itemTv.Get()?.TryCast<SI.Core.Record>() : item.TryCast<SI.Core.Record>();
                            ApplyRecordStatusFlag(r, dummy);
                        }
                    }
                }

                if (dummy.IsLoanedIn || dummy.IsLoanedOut) obs.IsLoanIn = true;
                if (dummy.IsTrialist) obs.IsTrialIn = true;
            }
            catch { }
        }

        private static void ApplyRecordStatusFlag(SI.Core.Record rec, SquadPlayer dummy)
        {
            if (rec == null) return;
            int flag = -1;
            int inelig = 0;
            string shortStr = "";
            string fullStr = "";

            var en = rec.GetEnumerator();
            while (en.MoveNext())
            {
                var kv = en.Current;
                if (kv.Value == null || kv.Value.IsNull) continue;
                if (kv.Key == FMProtocol.PropStatusFlag) FMProtocol.TryExtractInt(kv.Value, out flag);
                else if (kv.Key == FMProtocol.PropIneligibilityReason) FMProtocol.TryExtractInt(kv.Value, out inelig);
                else if (kv.Key == FMProtocol.PropStatusTitleShort) shortStr = FMProtocol.TryExtractString(kv.Value);
                else if (kv.Key == FMProtocol.PropStatusTitleFull) fullStr = FMProtocol.TryExtractString(kv.Value);
            }
            PlayerEvaluator.ApplyStatusFlag(dummy, flag, inelig, shortStr, fullStr);
        }

        private static void EvaluateAndApply(int guid, int teamUid, int todayDays, List<ObservedPlayerCa> observed, bool manual)
        {
            var teamState = PlayerGrowthCore.GetOrCreateTeamState(_state, teamUid);
            var scan = PlayerGrowthCore.EvaluateScan(teamState, todayDays, observed, excludeLoans: ExcludeLoans, extraPercent: 100);
            SaveState();

            LastEligibleCount = scan.EligibleCount;
            LastExcludedCount = scan.ExcludedLoanOrTrialCount;

            if (scan.RolledBack)
                AppendAudit($"[Rollback] Detected earlier date (S/L); restored snapshot for Team {teamUid}.");
            if (scan.NewBaselinesAdded > 0 || scan.RemovedCount > 0 || scan.SkippedSuspiciousCount > 0)
            {
                string exclInfo = scan.ExcludedNames.Count > 0 ? $" | Excl: {string.Join(", ", scan.ExcludedNames)}" : "";
                AppendAudit($"[RosterSync] Team {teamUid}: eligible={scan.EligibleCount}, excl={scan.ExcludedLoanOrTrialCount}, +new={scan.NewBaselinesAdded}, -left={scan.RemovedCount}, susp={scan.SkippedSuspiciousCount}{exclInfo}");
            }

            if (scan.Boosts.Count == 0)
            {
                IsBusy = false;
                string tag = scan.RolledBack ? "S/L sync | " : (scan.NewBaselinesAdded > 0 && scan.NewBaselinesAdded == scan.EligibleCount ? "Init base | " : "");
                Status = $"{tag}Tracked {scan.EligibleCount} (excl {scan.ExcludedLoanOrTrialCount} loans) | 0 CA gains (total:{TotalBoostsApplied})";
                Plugin.Logger?.LogInfo($"[PlayerGrowth] {Status}");
                return;
            }

            Plugin.Logger?.LogInfo($"[PlayerGrowth] {scan.Boosts.Count} player(s) gained natural CA -> applying 2x boost via IGE...");
            ProcessBoostQueue(guid, teamUid, todayDays, teamState, scan, 0, 0, 0);
        }

        private static void ProcessBoostQueue(
            int guid, int teamUid, int todayDays, TeamGrowthState teamState,
            GrowthScanResult scan, int idx, int okCount, int failCount)
        {
            if (idx >= scan.Boosts.Count)
            {
                SaveState();
                IsBusy = false;
                TotalBoostsApplied += okCount;
                string failPart = failCount > 0 ? $", {failCount} failed (IGE enabled?)" : "";
                Status = $"Boosted {okCount}/{scan.Boosts.Count}{failPart} | Tracked {scan.EligibleCount} (excl {scan.ExcludedLoanOrTrialCount}) | Total:{TotalBoostsApplied}";
                Plugin.Logger?.LogInfo($"[PlayerGrowth] {Status}");
                return;
            }

            var plan = scan.Boosts[idx];
            Status = $"2x CA: {plan.Name} {plan.ObservedCa}->{plan.TargetCa} ({idx + 1}/{scan.Boosts.Count})...";

            ApplySingleCaBoost(guid, plan, (succeeded, diag) =>
            {
                PlayerGrowthCore.CommitBoostResult(teamState, todayDays, plan.PersonUid, plan.ObservedCa, plan.TargetCa, succeeded);
                SaveState();

                if (succeeded)
                {
                    okCount++;
                    AppendAudit($"[BOOST OK] {plan.Name} (UID {plan.PersonUid}): {plan.PrevCa}->{plan.ObservedCa} (+{plan.NaturalDelta} natural) => {plan.TargetCa} (+{plan.ExtraDelta} extra, PA={plan.PotentialAbility}) | {diag}");
                }
                else
                {
                    failCount++;
                    AppendAudit($"[BOOST FAIL] {plan.Name} (UID {plan.PersonUid}): {plan.ObservedCa}->{plan.TargetCa} | {diag}");
                }

                BindChannelClient.Delay(0.10f, () =>
                    ProcessBoostQueue(guid, teamUid, todayDays, teamState, scan, idx + 1, okCount, failCount));
            });
        }

        private static void ApplySingleCaBoost(int guid, CaBoostPlan plan, Action<bool, string> onDone)
        {
            var personRef = FMProtocol.BuildPersonRef(guid, plan.PersonUid);
            var pins = new List<BindChannelClient.PinHandle>();
            bool finished = false;

            Action<bool, string> finish = (ok, diag) =>
            {
                if (finished) return;
                finished = true;
                for (int i = pins.Count - 1; i >= 0; i--)
                {
                    try { pins[i]?.Dispose(); } catch { }
                }
                pins.Clear();
                onDone?.Invoke(ok, diag);
            };

            var editorPin = BindChannelClient.OpenPinned(personRef, "Editor", tv =>
            {
                var editorRef = FMProtocol.TryExtractInteropRef(tv);
                if (editorRef == null)
                {
                    finish(false, "could not open person::Editor (IGE DLC enabled?)");
                    return;
                }

                Plugin.LiveInterop.SendEvent(
                    (uint)InteropEventIDs.EventFmxRefreshIgeProperties,
                    editorRef,
                    FMProtocol.DynInt((int)EditorMode.PlayerAttributes));

                BindChannelClient.Delay(0.40f, () =>
                    OpenPlayerAttrSectionsAndResolveCa(editorRef, pins, plan, retried: false, finish));
            }, 3.5f);

            if (editorPin != null) pins.Add(editorPin);
        }

        /// <summary>
        /// Materializes only the narrow 4-hop IGE spine to Current Ability
        /// (PlayerAttributeSections -> 0:1 -> 0:1,1:0 -> 0:1,1:0,2:0 -> 0:1,1:0,2:0,3:1 -> 0:1,1:0,2:0,3:1,4:0)
        /// because game_plugin.dll lazily instantiates EditorFieldReference leaves when parent sections are queried.
        /// </summary>
        private static void OpenPlayerAttrSectionsAndResolveCa(
            InteropReference editorRef, List<BindChannelClient.PinHandle> pins,
            CaBoostPlan plan, bool retried, Action<bool, string> finish)
        {
            var secPin = BindChannelClient.OpenPinned(editorRef, "PlayerAttributeSections", tv =>
            {
                var roots = FMProtocol.ExtractInteropRefList(tv);
                if (roots.Count == 0)
                {
                    if (!retried)
                    {
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxRefreshIgeProperties,
                            editorRef,
                            FMProtocol.DynInt((int)EditorMode.AllSections));
                        BindChannelClient.Delay(0.45f, () =>
                            OpenPlayerAttrSectionsAndResolveCa(editorRef, pins, plan, retried: true, finish));
                        return;
                    }
                    finish(false, "PlayerAttributeSections returned 0 roots");
                    return;
                }

                // Walk spine: roots[0] (0:1) -> 0:1,1:0 -> 0:1,1:0,2:0 -> 0:1,1:0,2:0,3:1 -> leaf
                string[] spinePrefixes = { "0:1,1:0,", "0:1,1:0,2:0,", "0:1,1:0,2:0,3:1," };
                StepDownCaSpine(roots[0], spinePrefixes, 0, plan, finish);
            }, 2.5f);

            if (secPin != null) pins.Add(secPin);
        }

        private static void ReadChildRefs(InteropReference parentRef, Action<List<InteropReference>> onDone)
        {
            int left = ContainerProps.Length;
            var combined = new List<InteropReference>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < ContainerProps.Length; i++)
            {
                string prop = ContainerProps[i];
                BindChannelClient.ReadProp(parentRef, prop, tv =>
                {
                    var list = FMProtocol.ExtractInteropRefList(tv);
                    for (int j = 0; j < list.Count; j++)
                    {
                        string pid = FMProtocol.SafePid(list[j]);
                        if (seen.Add(pid))
                            combined.Add(list[j]);
                    }
                    left--;
                    if (left == 0) onDone?.Invoke(combined);
                }, 1.4f);
            }
        }

        private static void StepDownCaSpine(
            InteropReference currentNode, string[] spinePrefixes, int stepIdx,
            CaBoostPlan plan, Action<bool, string> finish)
        {
            ReadChildRefs(currentNode, children =>
            {
                if (children.Count == 0)
                {
                    // Reached leaf early -> validate and write directly
                    VerifyAndWriteCaLeaf(currentNode, plan, finish);
                    return;
                }

                if (stepIdx >= spinePrefixes.Length)
                {
                    // Final hop under 0:1,1:0,2:0,3:1 -> expected leaf 0:1,1:0,2:0,3:1,4:0
                    InteropReference leaf = children[0];
                    for (int i = 0; i < children.Count; i++)
                    {
                        if (FMProtocol.SafePid(children[i]).StartsWith("0:1,1:0,2:0,3:1,4:0,", StringComparison.Ordinal))
                        {
                            leaf = children[i];
                            break;
                        }
                    }
                    VerifyAndWriteCaLeaf(leaf, plan, finish);
                    return;
                }

                string wantPrefix = spinePrefixes[stepIdx];
                InteropReference next = null;
                for (int i = 0; i < children.Count; i++)
                {
                    if (FMProtocol.SafePid(children[i]).StartsWith(wantPrefix, StringComparison.Ordinal))
                    {
                        next = children[i];
                        break;
                    }
                }

                if (next == null)
                {
                    finish(false, $"spine-miss at step {stepIdx}: expected prefix '{wantPrefix}' among {children.Count} child(ren)");
                    return;
                }

                StepDownCaSpine(next, spinePrefixes, stepIdx + 1, plan, finish);
            });
        }

        private static void VerifyAndWriteCaLeaf(InteropReference caFieldRef, CaBoostPlan plan, Action<bool, string> finish)
        {
            string name = "";
            int maxVal = -1;
            int liveVal = -1;
            bool isRo = true;
            int left = 4;

            Action check = () =>
            {
                left--;
                if (left > 0) return;

                string cleanName = FMProtocol.CleanText(name);
                string lowName = cleanName.ToLowerInvariant();
                if (maxVal != 200)
                {
                    finish(false, $"safety-abort: '{cleanName}' ({FMProtocol.SafePid(caFieldRef)}) MaxValue={maxVal} (expected 200)");
                    return;
                }
                if (isRo)
                {
                    finish(false, $"safety-abort: '{cleanName}' is ReadOnly");
                    return;
                }
                if (lowName.Contains("潜在") || lowName.Contains("potential"))
                {
                    finish(false, $"safety-abort: resolved field looks like PA ('{cleanName}')");
                    return;
                }
                if (liveVal != plan.ObservedCa)
                {
                    finish(false, $"safety-abort: '{cleanName}' live={liveVal} != observed={plan.ObservedCa}");
                    return;
                }

                _internalWritingUid = plan.PersonUid;
                BindChannelClient.WritePropDiag(caFieldRef, "PropertyValue", FMProtocol.DynInt(plan.TargetCa), diag =>
                {
                    _internalWritingUid = 0;
                    bool looksFailed = string.IsNullOrEmpty(diag) ||
                        diag.StartsWith("err:", StringComparison.OrdinalIgnoreCase) ||
                        diag.StartsWith("skip(", StringComparison.OrdinalIgnoreCase) ||
                        diag.Contains("ChannelNeverOpened") ||
                        diag.Contains("NoUpdateSeen") ||
                        diag.Contains("DirectErr:");
                    bool confirmedVal = diag != null && diag.Contains($"after=DynamicNumber({plan.TargetCa})");
                    finish(!looksFailed && confirmedVal, $"{cleanName} | {diag ?? "<empty>"}");
                });
            };

            BindChannelClient.ReadProp(caFieldRef, "Name", tv => { try { name = tv?.AsString() ?? ""; } catch { } check(); }, 1.5f);
            BindChannelClient.ReadProp(caFieldRef, "MaxValue", tv => { FMProtocol.TryExtractInt(tv, out maxVal); check(); }, 1.5f);
            BindChannelClient.ReadProp(caFieldRef, "IsReadOnly", tv => { FMProtocol.TryExtractBool(tv, out isRo); check(); }, 1.5f);
            BindChannelClient.ReadProp(caFieldRef, "PropertyValue", tv => { FMProtocol.TryExtractInt(tv, out liveVal); check(); }, 1.5f);
        }
    }
}
