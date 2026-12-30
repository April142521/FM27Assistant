using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FM.GamePlugin;
using FM.UI;
using FM27Assistant.TacticCore;
using SI.Core;
using SI.Interop;
using DateTime = System.DateTime;

namespace FM27Assistant
{
    /// <summary>
    /// Plan B (v0.8.0) Smart Training Suite:
    /// 1. Fixture-aware weekly schedule matcher (auto-matches the 5 custom schedules: PreSeason, 0M, Wed, Sat, Wed+Sat).
    /// 2. 5-tier Team Training Intensity auto-manager (0, 0, 0, 3, 3 = No Work x3, Double Intensity x2).
    /// 3. Individual Training Focus auto-manager (outfield Pace/Accel&lt;19 -&gt; Quickness then Endurance/Resistance; GK -&gt; Shot Stopping).
    /// 4. Optional 5.Tactic position training alignment for Starting XI players with IP familiarity &lt; 16.
    /// Supports both First Team and Reserve/U21/U18 youth teams with strict C++ controller pinning and read-before-write gates.
    /// </summary>
    internal static class SmartTrainingManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "smart_training_config.txt");
        private static readonly string LogPath = Path.Combine(Plugin.LogDir, "smart_training_log.txt");

        // User-configurable toggles
        public static bool SmartScheduleEnabled = true;
        public static bool IncludeYouthTeams = false;
        public static bool AutoIntensityEnabled = true;
        public static bool AutoFocusEnabled = true;
        public static bool AlignPositionWithTactic = true;

        // Live UI status strings
        public static MatchedScheduleSet LastMatchedSchedules = new MatchedScheduleSet();
        public static string ScheduleMatchSummary = "Smart 5-Pattern: Ready (click Sync to auto-discover)";
        public static string IndividualStatus = "Intensity/Focus: Ready.";

        private sealed class TeamTarget
        {
            public int TeamUid;
            public string Label;
            public bool IsFirstTeam;
            public TeamReference TeamRef;
            public InteropReference LiveCalRef;
            public InteropReference LiveTrainingRef;
        }

        private sealed class QueuedEvent
        {
            public float NotBefore;
            public float MinGapAfter;
            public uint EventId;
            public InteropReference Target;
            public TypedValue Payload;
            public string Tag;
        }

        private static readonly Queue<QueuedEvent> DispatchQueue = new Queue<QueuedEvent>();
        private static readonly List<BindChannelClient.PinHandle> ActivePins = new List<BindChannelClient.PinHandle>();
        private static Dictionary<string, List<string>> _ptPropContexts;
        private static bool _ptSchemaLogged = false;
        private static bool _busy = false;
        private static float _nextDispatchTime = 0f;
        private static float _pinsIdleSince = -1f;

        public static bool IsBusy => _busy || DispatchQueue.Count > 0;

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
                    if (k == "SmartScheduleEnabled") bool.TryParse(v, out SmartScheduleEnabled);
                    else if (k == "IncludeYouthTeams") bool.TryParse(v, out IncludeYouthTeams);
                    else if (k == "AutoIntensityEnabled") bool.TryParse(v, out AutoIntensityEnabled);
                    else if (k == "AutoFocusEnabled") bool.TryParse(v, out AutoFocusEnabled);
                    else if (k == "AlignPositionWithTactic") bool.TryParse(v, out AlignPositionWithTactic);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[SmartTrain] LoadConfig err: {ex.Message}");
            }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Smart Training Config");
                sb.AppendLine($"SmartScheduleEnabled={SmartScheduleEnabled}");
                sb.AppendLine($"IncludeYouthTeams={IncludeYouthTeams}");
                sb.AppendLine($"AutoIntensityEnabled={AutoIntensityEnabled}");
                sb.AppendLine($"AutoFocusEnabled={AutoFocusEnabled}");
                sb.AppendLine($"AlignPositionWithTactic={AlignPositionWithTactic}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[SmartTrain] SaveConfig err: {ex.Message}");
            }
        }

        public static void Tick(float now)
        {
            if (DispatchQueue.Count > 0 && Plugin.LiveInterop != null)
            {
                _pinsIdleSince = -1f;
                if (now >= _nextDispatchTime)
                {
                    var item = DispatchQueue.Peek();
                    if (now >= item.NotBefore)
                    {
                        DispatchQueue.Dequeue();
                        try
                        {
                            AppendLog($"[SEND] {item.Tag}");
                            Plugin.LiveInterop.SendEvent(item.EventId, item.Target, item.Payload);
                            _nextDispatchTime = now + item.MinGapAfter;
                        }
                        catch (Exception ex)
                        {
                            AppendLog($"[ERR] SendEvent {item.Tag}: {ex.Message}");
                            Plugin.Logger?.LogWarning($"[SmartTrain] SendEvent {item.Tag} err: {ex.Message}");
                        }
                    }
                }
                return;
            }

            // Release pinned Calendar/TeamTraining/PlayerTraining controllers safely 1.5s after all dispatches finish
            if (!_busy && ActivePins.Count > 0)
            {
                if (_pinsIdleSince < 0f) _pinsIdleSince = now;
                else if (now - _pinsIdleSince >= 1.5f)
                {
                    DisposeAllPins();
                    _pinsIdleSince = -1f;
                }
            }
        }

        private static void DisposeAllPins()
        {
            for (int i = 0; i < ActivePins.Count; i++)
            {
                try { ActivePins[i]?.Dispose(); } catch { }
            }
            ActivePins.Clear();
        }

        private static Dictionary<string, List<string>> GetPlayerTrainingContextMap()
        {
            if (_ptPropContexts != null) return _ptPropContexts;
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var props = new Il2CppSystem.Collections.Generic.List<SI.Bindable.Reference.Core.PropertyID>();
                PlayerTrainingReference.GetPropertiesInternal(props);
                var diagParts = new List<string>();
                for (int i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    string raw = p.ToString();
                    int colon = raw.IndexOf(':');
                    string propName = colon > 0 ? raw.Substring(0, colon) : raw;

                    var ctxs = new Il2CppSystem.Collections.Generic.List<SI.Bindable.Reference.Core.ContextID>();
                    PlayerTrainingReference.GetContextsInternal(p.ID, ctxs);
                    var names = new List<string>(ctxs.Count);
                    for (int c = 0; c < ctxs.Count; c++)
                    {
                        string craw = ctxs[c].ToString();
                        int cc = craw.IndexOf(':');
                        names.Add(cc > 0 ? craw.Substring(0, cc) : craw);
                    }
                    if (names.Count > 0) map[propName] = names;
                    if (propName.Contains("Focus") || propName.Contains("Position") || propName.Contains("Intensity") || propName.Contains("OOP"))
                        diagParts.Add($"{propName}[{string.Join(",", names)}]");
                }
                if (!_ptSchemaLogged)
                {
                    _ptSchemaLogged = true;
                    AppendLog($"[Schema] PlayerTrainingReference ({props.Count} props): {string.Join(" | ", diagParts)}");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[Schema] PlayerTrainingReference err: {ex.Message}");
            }
            _ptPropContexts = map;
            return map;
        }

        private static bool TryBuildPlayerTrainingContexts(
            string propName, int guid, int teamUid, int personUid,
            out Dictionary<string, TypedValue> dict, out string unknownCtx)
        {
            dict = null;
            unknownCtx = null;
            var map = GetPlayerTrainingContextMap();
            if (!map.TryGetValue(propName, out var req) || req == null || req.Count == 0)
                return true;

            var built = new Dictionary<string, TypedValue>();
            foreach (var name in req)
            {
                string low = name.ToLowerInvariant();
                if (low == "human" || low == "judge" || low.Contains("human") || low.Contains("manager") || low.Contains("judge"))
                    built[name] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, Plugin.HumanUid));
                else if (low == "team" || low.Contains("team"))
                    built[name] = FMProtocol.DynInteropRef(FMProtocol.BuildTeamRef(guid, teamUid));
                else if (low == "person" || low.Contains("player"))
                    built[name] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, personUid));
                else if (low.Contains("date"))
                    built[name] = FMProtocol.DynGameDate(TrainingManager.LatestGameDate);
                else if (low.Contains("tactic"))
                    built[name] = FMProtocol.DynInteropRef(FMProtocol.BuildTeamTacticRef(guid, teamUid, 1));
                else
                {
                    // NEVER guess a TypedValue for an unknown ContextID (can crash native game_plugin.dll!)
                    unknownCtx = name;
                    return false;
                }
            }
            dict = built.Count > 0 ? built : null;
            return true;
        }

        private static void PinCalendarForTeam(TeamTarget team, Action<InteropReference> onReady)
        {
            if (team.LiveCalRef != null)
            {
                onReady?.Invoke(team.LiveCalRef);
                return;
            }
            var humanRef = FMProtocol.BuildPersonRef(Plugin.SessionGuid, Plugin.HumanUid);
            var ctx = new Dictionary<string, TypedValue>
            {
                ["team"] = FMProtocol.DynInteropRef(team.TeamRef)
            };
            var pin = BindChannelClient.OpenPinnedWithContext(humanRef, "TrainingCalendar", ctx, tv =>
            {
                var calRef = FMProtocol.TryExtractInteropRef(tv);
                team.LiveCalRef = calRef;
                onReady?.Invoke(calRef);
            }, 2.5f);
            if (pin != null) ActivePins.Add(pin);
        }

        private static void PinTeamTrainingForTeam(TeamTarget team, Action<InteropReference> onReady)
        {
            if (team.LiveTrainingRef != null)
            {
                onReady?.Invoke(team.LiveTrainingRef);
                return;
            }
            var humanRef = FMProtocol.BuildPersonRef(Plugin.SessionGuid, Plugin.HumanUid);
            var ctx = new Dictionary<string, TypedValue>
            {
                ["human"] = FMProtocol.DynInteropRef(humanRef)
            };
            var pin = BindChannelClient.OpenPinnedWithContext(team.TeamRef, "TeamTraining", ctx, tv =>
            {
                var ttRef = FMProtocol.TryExtractInteropRef(tv);
                team.LiveTrainingRef = ttRef;
                onReady?.Invoke(ttRef);
            }, 2.5f);
            if (pin != null) ActivePins.Add(pin);
        }

        private static bool CheckSessionReady(out string err)
        {
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null)
            {
                err = "Interop/Bindings not ready.";
                return false;
            }
            if (Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                err = "Wait: Enter save (Guid/Hhum/Team not ready).";
                return false;
            }
            TrainingManager.TryRefreshDateFromBindings();
            if (!TrainingManager.HasGameDate)
            {
                err = "Date not detected yet! Open Training once.";
                return false;
            }
            err = null;
            return true;
        }

        // =========================================================================
        // Public Entrypoints
        // =========================================================================

        public static void RunFullSmartSync(int weeksAhead = 8, bool forceReapplySchedules = false)
        {
            if (_busy)
            {
                TrainingManager.Status = "SmartTrain busy, wait a moment...";
                return;
            }
            if (!CheckSessionReady(out string err))
            {
                TrainingManager.Status = err;
                IndividualStatus = err;
                return;
            }

            _busy = true;
            DisposeAllPins();
            AppendLog($"=== FULL SMART SYNC ({TrainingManager.LatestGameDateStr}, youth={IncludeYouthTeams}) ===");
            ResolveTargetTeams(teams =>
            {
                if (teams == null || teams.Count == 0)
                {
                    _busy = false;
                    TrainingManager.Status = "No target teams resolved.";
                    return;
                }

                Action step3Individual = () =>
                {
                    if (AutoFocusEnabled || AlignPositionWithTactic)
                    {
                        RunIndividualForTeams(teams, 0, 0, 0, 0, () => { _busy = false; });
                    }
                    else
                    {
                        _busy = false;
                    }
                };

                Action step2Intensity = () =>
                {
                    if (AutoIntensityEnabled)
                    {
                        RunIntensityForTeams(teams, 0, 0, () => step3Individual());
                    }
                    else
                    {
                        step3Individual();
                    }
                };

                if (SmartScheduleEnabled)
                {
                    RunSmartSchedulesForTeams(teams, weeksAhead, forceReapplySchedules, () => step2Intensity());
                }
                else
                {
                    step2Intensity();
                }
            });
        }

        public static void RunAutoMaintainCycle(int weeksAhead)
        {
            if (_busy || PlayerGrowthManager.IsBusy || StaffEditorService.IsBusy || TacticManager.IsBusy) return;
            if (!CheckSessionReady(out _)) return;

            if (!SmartScheduleEnabled)
            {
                TrainingManager.EnqueueApplyWeeks(weeksAhead, false);
                if (AutoIntensityEnabled || AutoFocusEnabled || AlignPositionWithTactic)
                    RunFullSmartSync(weeksAhead, false);
                return;
            }

            RunFullSmartSync(weeksAhead, forceReapplySchedules: false);
        }

        public static void RunSmartScheduleSync(int weeksAhead = 8, bool forceReapply = false)
        {
            if (_busy)
            {
                TrainingManager.Status = "SmartTrain busy, wait a moment...";
                return;
            }
            if (!CheckSessionReady(out string err))
            {
                TrainingManager.Status = err;
                return;
            }

            _busy = true;
            DisposeAllPins();
            AppendLog($"=== SMART SCHEDULE SYNC ({TrainingManager.LatestGameDateStr}, wks={weeksAhead}, force={forceReapply}, youth={IncludeYouthTeams}) ===");
            ResolveTargetTeams(teams =>
            {
                if (teams == null || teams.Count == 0)
                {
                    _busy = false;
                    TrainingManager.Status = "No target teams resolved.";
                    return;
                }
                RunSmartSchedulesForTeams(teams, weeksAhead, forceReapply, () => { _busy = false; });
            });
        }

        public static void RunIntensitySync()
        {
            if (_busy)
            {
                IndividualStatus = "SmartTrain busy, wait a moment...";
                return;
            }
            if (!CheckSessionReady(out string err))
            {
                IndividualStatus = err;
                return;
            }

            _busy = true;
            DisposeAllPins();
            AppendLog($"=== 5-TIER INTENSITY SYNC ({TrainingManager.LatestGameDateStr}, youth={IncludeYouthTeams}) ===");
            ResolveTargetTeams(teams =>
            {
                if (teams == null || teams.Count == 0)
                {
                    _busy = false;
                    IndividualStatus = "No target teams resolved.";
                    return;
                }
                RunIntensityForTeams(teams, 0, 0, () => { _busy = false; });
            });
        }

        public static void RunIndividualTrainingSync()
        {
            if (_busy)
            {
                IndividualStatus = "SmartTrain busy, wait a moment...";
                return;
            }
            if (!CheckSessionReady(out string err))
            {
                IndividualStatus = err;
                return;
            }

            _busy = true;
            DisposeAllPins();
            AppendLog($"=== INDIVIDUAL TRAINING SYNC ({TrainingManager.LatestGameDateStr}, youth={IncludeYouthTeams}, alignPos={AlignPositionWithTactic}) ===");
            ResolveTargetTeams(teams =>
            {
                if (teams == null || teams.Count == 0)
                {
                    _busy = false;
                    IndividualStatus = "No target teams resolved.";
                    return;
                }
                RunIndividualForTeams(teams, 0, 0, 0, 0, () => { _busy = false; });
            });
        }

        // =========================================================================
        // Team Discovery (First Team + Optional U21/Reserve + U18)
        // =========================================================================

        internal static int ResolveFirstTeamUid()
        {
            if (Plugin.LiveBindings != null)
            {
                try
                {
                    foreach (var kv in Plugin.OpenChannelMap)
                    {
                        var ci = kv.Value;
                        if (ci == null || ci.PropertyId != FMProtocol.PropGameCurrentManagerClubTeam) continue;
                        var bk = ci.BindKey;
                        if (Plugin.LiveBindings.TryGetNode(ref bk, out var node) && node != null)
                        {
                            var tr = FMProtocol.TryExtractInteropRef(node.Value);
                            if (tr != null && tr.TryGetValue(FMProtocol.KeyDref, out int tUid) && tUid > 0)
                                return tUid;
                        }
                    }
                }
                catch { }
            }
            return Plugin.CurrentTeamUid;
        }

        private static void ResolveTargetTeams(Action<List<TeamTarget>> onDone)
        {
            int guid = Plugin.SessionGuid;
            int firstUid = ResolveFirstTeamUid();
            var firstRef = FMProtocol.BuildTeamRef(guid, firstUid);

            var list = new List<TeamTarget>
            {
                new TeamTarget
                {
                    TeamUid = firstUid,
                    Label = "1st",
                    IsFirstTeam = true,
                    TeamRef = firstRef
                }
            };

            if (!IncludeYouthTeams)
            {
                onDone?.Invoke(list);
                return;
            }

            BindChannelClient.ReadProp(firstRef, "Club", clubTv =>
            {
                int clubUid = Plugin.CurrentClubUid;
                var clubRefObj = FMProtocol.TryExtractInteropRef(clubTv);
                if (clubRefObj != null && clubRefObj.TryGetValue(FMProtocol.KeyDref, out int resolved) && resolved > 0)
                {
                    clubUid = resolved;
                    Plugin.CurrentClubUid = resolved;
                }

                if (clubUid <= 0)
                {
                    onDone?.Invoke(list);
                    return;
                }

                var clubRef = FMProtocol.BuildClubRef(guid, clubUid);
                var youthProps = new (string Prop, string Label)[]
                {
                    ("HighestLevelYouthTeam", "U21"),
                    ("SecondHighestLevelYouthTeam", "U18"),
                    ("YouthTeam3", "Youth3")
                };

                int pending = youthProps.Length;
                foreach (var yp in youthProps)
                {
                    string lbl = yp.Label;
                    BindChannelClient.ReadProp(clubRef, yp.Prop, tv =>
                    {
                        try
                        {
                            var tref = FMProtocol.TryExtractInteropRef(tv);
                            if (tref != null && tref.TryGetValue(FMProtocol.KeyDref, out int tUid) && tUid > 0)
                            {
                                bool exists = list.Any(x => x.TeamUid == tUid);
                                if (!exists)
                                {
                                    list.Add(new TeamTarget
                                    {
                                        TeamUid = tUid,
                                        Label = lbl,
                                        IsFirstTeam = false,
                                        TeamRef = FMProtocol.BuildTeamRef(guid, tUid)
                                    });
                                }
                            }
                        }
                        catch { }

                        pending--;
                        if (pending == 0)
                        {
                            // Process youth teams BEFORE First Team so First Team is always the final team context touched
                            list.Sort((a, b) => a.IsFirstTeam.CompareTo(b.IsFirstTeam));
                            onDone?.Invoke(list);
                        }
                    }, 1.5f);
                }
            }, 1.5f);
        }

        // =========================================================================
        // Pillar 1: Custom Schedule Auto-Discovery & Smart Fixture-Aware Scheduling
        // =========================================================================

        private static void RunSmartSchedulesForTeams(List<TeamTarget> teams, int weeksAhead, bool forceReapply, Action onDone)
        {
            TrainingManager.Status = "Materializing training calendar...";
            var discoveryTeam = teams.FirstOrDefault(t => t.IsFirstTeam) ?? teams[0];
            PinCalendarForTeam(discoveryTeam, liveCalRef =>
            {
                if (liveCalRef == null)
                {
                    TrainingManager.Status = "Calendar not ready yet (open Training once).";
                    AppendLog("[Schedules] ABORT: person::TrainingCalendar returned null.");
                    onDone?.Invoke();
                    return;
                }

                TrainingManager.Status = "Discovering imported custom schedules...";
                DiscoverCustomSchedules(liveCalRef, entries =>
                {
                    var matched = SmartTrainingCore.MatchCustomSchedules(entries);
                    LastMatchedSchedules = matched;
                    ScheduleMatchSummary = matched.FormatCompactSummary();

                    var rawNames = entries.Select(e => $"#{e.UniqueId}:{e.Name}");
                    AppendLog($"[Schedules] Discovered {entries.Count} verified custom schedules: {string.Join(" | ", rawNames)}");
                    AppendLog($"[Schedules] {ScheduleMatchSummary}");

                    if (!matched.HasAny)
                    {
                        TrainingManager.Status = "0 custom schedules matched! Load .fmf in Training -> Custom Schedules.";
                        AppendLog("[Schedules] ABORT: 0 verified IsCustomSchedule entries matched (safe abort, 0 events sent).");
                        onDone?.Invoke();
                        return;
                    }

                    ProcessNextTeamSchedule(teams, 0, weeksAhead, forceReapply, matched, 0, onDone);
                });
            });
        }

        private static void DiscoverCustomSchedules(InteropReference calRef, Action<List<CustomScheduleEntry>> onDone)
        {
            var ddCtx = new Dictionary<string, TypedValue>
            {
                ["Date"] = FMProtocol.DynGameDate(TrainingManager.LatestGameDate)
            };
            BindChannelClient.ReadPropWithContext(calRef, "TrainingScheduleCategoryDropdown", ddCtx, ddTv =>
            {
                int customCatId = 7;
                TypedValue customCatRawItem = null;
                var catSummaries = new List<string>();

                try
                {
                    var obj = ddTv?.Get();
                    var tvList = obj?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                    if (tvList != null)
                    {
                        for (int i = 0; i < tvList.Count; i++)
                        {
                            var itemTv = tvList[i];
                            var r = itemTv?.Get()?.TryCast<SI.Core.Record>();
                            if (r == null) continue;
                            string disp = SquadReader.TryGetRecValue(r, FMProtocol.PropDisplayValue, out var dTv)
                                ? FMProtocol.TryExtractString(dTv) : "";
                            int pv = SquadReader.TryGetRecValue(r, FMProtocol.PropPropertyValue, out var pTv) && FMProtocol.TryExtractInt(pTv, out int v)
                                ? v : -1;
                            catSummaries.Add($"{pv}:{disp}");
                            if (pv >= 0 && (disp.Contains("定制") || disp.ToLowerInvariant().Contains("custom")))
                            {
                                customCatId = pv;
                                customCatRawItem = itemTv;
                            }
                        }
                    }
                }
                catch { }

                AppendLog($"[Schedules] CategoryDropdown ({catSummaries.Count}): {string.Join(", ", catSummaries)} -> chosenCat={(customCatRawItem != null ? customCatId.ToString() : "NONE")}");

                if (customCatRawItem == null)
                {
                    onDone?.Invoke(new List<CustomScheduleEntry>());
                    return;
                }

                var ctx = new Dictionary<string, TypedValue>
                {
                    ["TrainingScheduleCategory"] = customCatRawItem,
                    ["Date"] = FMProtocol.DynGameDate(TrainingManager.LatestGameDate)
                };

                BindChannelClient.ReadPropWithContext(calRef, "TrainingSchedules", ctx, tv =>
                {
                    var customOnly = new List<CustomScheduleEntry>();
                    foreach (var r in SquadReader.ExtractRecords(tv))
                    {
                        var entry = ParseVerifiedCustomScheduleFromRecord(r);
                        if (entry != null) customOnly.Add(entry);
                    }
                    onDone?.Invoke(customOnly);
                }, 2.2f);
            }, 2.0f);
        }

        private static CustomScheduleEntry ParseVerifiedCustomScheduleFromRecord(SI.Core.Record r)
        {
            if (r == null) return null;

            bool isCustom = false;
            if (SquadReader.TryGetRecValue(r, FMProtocol.PropIsCustomSchedule, out var icTv))
                FMProtocol.TryExtractBool(icTv, out isCustom);

            int uid = 0;
            if (SquadReader.TryGetRecValue(r, FMProtocol.PropEventData, out var edTv))
            {
                var edRec = edTv?.Get()?.TryCast<SI.Core.Record>();
                if (edRec != null)
                {
                    if (SquadReader.TryGetRecValue(edRec, FMProtocol.PropUniqueId, out var uTv))
                        FMProtocol.TryExtractInt(uTv, out uid);
                    if (SquadReader.TryGetRecValue(edRec, FMProtocol.PropPusc, out var pTv) && FMProtocol.TryExtractBool(pTv, out bool pusc))
                        isCustom = isCustom || pusc;
                }
            }

            if (!isCustom || uid <= 0 || uid >= 100000) return null;

            string name = SquadReader.TryGetRecValue(r, FMProtocol.PropName, out var nTv)
                ? FMProtocol.TryExtractString(nTv) : "";
            if (string.IsNullOrWhiteSpace(name)) return null;

            return new CustomScheduleEntry { UniqueId = uid, Name = name };
        }

        private static void ProcessNextTeamSchedule(
            List<TeamTarget> teams, int teamIdx, int weeksAhead, bool forceReapply,
            MatchedScheduleSet matched, int totalApplied, Action onDone)
        {
            if (teamIdx >= teams.Count)
            {
                TrainingManager.Status = $"SmartSched OK ({teams.Count}t): queued {totalApplied} wks.";
                AppendLog($"[Schedules] Done: queued={totalApplied}");
                onDone?.Invoke();
                return;
            }

            var team = teams[teamIdx];
            TrainingManager.Status = $"Scanning {team.Label} fixtures...";

            PinCalendarForTeam(team, liveCalRef =>
            {
                if (liveCalRef == null)
                {
                    AppendLog($"[Schedules:{team.Label}] Skip: TrainingCalendar returned null.");
                    ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, forceReapply, matched, totalApplied, onDone);
                    return;
                }

                // Pure FixtureList + RemainingLeagueFixtures + GamesPlayedThisSeason (zero MonthIndex/TrainingScheduleWeeks!)
                int gamesPlayed = -1;
                var fixtureBriefs = new List<FixtureBrief>();
                var officialDates = new HashSet<DateTime>();

                int pending = 3;
                Action fixturesReady = () =>
                {
                    pending--;
                    if (pending > 0) return;

                    // Any date present in RemainingLeagueFixtures is guaranteed official; when GamesPlayed==0,
                    // fixtures NOT in RemainingLeagueFixtures before first official league date are treated as friendlies.
                    foreach (var fb in fixtureBriefs)
                    {
                        if (officialDates.Contains(fb.Date.Date))
                            fb.IsFriendly = false;
                        else if (gamesPlayed == 0 && officialDates.Count > 0 && fb.Date.Date < officialDates.Min())
                            fb.IsFriendly = true;
                    }

                    // For youth teams with 0 fixtures discovered, skip blind schedule writes
                    if (!team.IsFirstTeam && fixtureBriefs.Count == 0)
                    {
                        AppendLog($"[Schedules:{team.Label} Team={team.TeamUid}] Skip: 0 fixtures found.");
                        ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, forceReapply, matched, totalApplied, onDone);
                        return;
                    }

                    DateTime curDt = ToSysDate(TrainingManager.LatestGameDate);
                    int effectiveGamesPlayed = gamesPlayed < 0 ? 1 : gamesPlayed;
                    var plan = SmartTrainingCore.PlanWeeklySchedules(
                        curDt, weeksAhead, null, fixtureBriefs, effectiveGamesPlayed, matched, forceReapply: true);

                    int appliedHere = 0;
                    float now = UnityEngine.Time.realtimeSinceStartup;

                    AppendLog($"[Schedules:{team.Label} Team={team.TeamUid}] GamesPlayed={effectiveGamesPlayed}, FixturesFound={fixtureBriefs.Count} (league={officialDates.Count}), Planned={plan.Count}");
                    foreach (var p in plan)
                    {
                        if (p.TargetScheduleId <= 0 || p.TargetScheduleId >= 100000) continue;

                        AppendLog($"  APPLY {p.WeekMonday:yyyy-MM-dd} [{SmartTrainingCore.PatternShortLabel(p.Pattern)} | {p.MatchCount}M: {p.MatchDaysSummary}] -> #{p.TargetScheduleId} ({p.TargetScheduleName})");

                        var wkGd = ToGameDate(p.WeekMonday);
                        var payload = FMProtocol.BuildApplyTrainingSchedulePayload(wkGd, p.TargetScheduleId, isCustom: true);
                        DispatchQueue.Enqueue(new QueuedEvent
                        {
                            NotBefore = now,
                            MinGapAfter = 0.05f,
                            EventId = (uint)InteropEventIDs.EventFmxConfirmTrainingSchedule,
                            Target = liveCalRef,
                            Payload = FMProtocol.DynRef(payload),
                            Tag = $"Sched[{team.Label} {p.WeekMonday:MM-dd}->#{p.TargetScheduleId}]"
                        });
                        appliedHere++;
                    }

                    if (team.IsFirstTeam)
                        TrainingManager.MarkAutoAppliedNow();

                    ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, forceReapply, matched, totalApplied + appliedHere, onDone);
                };

                BindChannelClient.ReadProp(team.TeamRef, "GamesPlayedThisSeason", tv =>
                {
                    if (FMProtocol.TryExtractInt(tv, out int gp) && gp >= 0) gamesPlayed = gp;
                    fixturesReady();
                }, 1.8f);

                var fxCtx = new Dictionary<string, TypedValue>
                {
                    ["PreviousAmount"] = FMProtocol.DynInt(2),
                    ["FutureAmount"] = FMProtocol.DynInt(32),
                    ["FixturePadding"] = FMProtocol.DynInt(0),
                    ["YearIndex"] = FMProtocol.DynInt(0)
                };
                BindChannelClient.ReadPropWithContext(team.TeamRef, "FixtureList", fxCtx, tv =>
                {
                    ExtractFixtureRefsToBriefs(tv, fixtureBriefs, markOfficial: false, officialDates);
                    fixturesReady();
                }, 2.0f);

                BindChannelClient.ReadProp(team.TeamRef, "RemainingLeagueFixtures", tv =>
                {
                    ExtractFixtureRefsToBriefs(tv, fixtureBriefs, markOfficial: true, officialDates);
                    fixturesReady();
                }, 1.8f);
            });
        }

        private static void ExtractFixtureRefsToBriefs(TypedValue tv, List<FixtureBrief> outFixtures, bool markOfficial, HashSet<DateTime> officialDates)
        {
            var refs = FMProtocol.ExtractInteropRefList(tv);
            foreach (var r in refs)
            {
                if (r == null) continue;
                if (TryDecodePackedDateFromFixtureRef(r, out DateTime dt))
                {
                    if (markOfficial) officialDates.Add(dt.Date);
                    outFixtures.Add(new FixtureBrief
                    {
                        Date = dt.Date,
                        IsFriendly = false,
                        CompetitionName = markOfficial ? "League" : "FixtureList"
                    });
                }
            }

            var recs = SquadReader.ExtractRecords(tv);
            foreach (var rec in recs)
            {
                if (SquadReader.TryGetRecValue(rec, FMProtocol.PropFixture, out var fxTv))
                {
                    var fxRef = FMProtocol.TryExtractInteropRef(fxTv);
                    if (fxRef != null && TryDecodePackedDateFromFixtureRef(fxRef, out DateTime dt))
                    {
                        if (markOfficial) officialDates.Add(dt.Date);
                        outFixtures.Add(new FixtureBrief
                        {
                            Date = dt.Date,
                            IsFriendly = false,
                            CompetitionName = markOfficial ? "League" : "TeamFixture"
                        });
                    }
                }
            }
        }

        private static bool TryDecodePackedDateFromFixtureRef(InteropReference r, out DateTime dt)
        {
            dt = DateTime.MinValue;
            try
            {
                if (!r.TryGetValue(FMProtocol.PropFixtureDate, out int packed) || packed <= 0)
                    return false;
                uint u = (uint)packed;
                int yr = (int)(u >> 17);
                int doy = (int)((u >> 8) & 0x1FFu);
                if (yr < 2000 || yr > 2200 || doy < 1 || doy > 366) return false;
                dt = new DateTime(yr, 1, 1).AddDays(doy - 1);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // =========================================================================
        // Pillar 2: 5-Tier Team Training Intensity Auto-Manager (0, 0, 0, 3, 3)
        // =========================================================================

        private static void RunIntensityForTeams(List<TeamTarget> teams, int teamIdx, int totalUpdated, Action onDone)
        {
            if (teamIdx >= teams.Count)
            {
                IndividualStatus = $"5-Tier Intensity OK ({teams.Count}t, {totalUpdated} bands sent).";
                AppendLog($"[Intensity] Done: sent {totalUpdated} band(s) across {teams.Count} team(s).");
                onDone?.Invoke();
                return;
            }

            var team = teams[teamIdx];
            IndividualStatus = $"Setting {team.Label} 5-tier intensity...";

            PinTeamTrainingForTeam(team, liveTtRef =>
            {
                if (liveTtRef == null)
                {
                    AppendLog($"[Intensity:{team.Label} Team={team.TeamUid}] Skip: team::TeamTraining returned null.");
                    RunIntensityForTeams(teams, teamIdx + 1, totalUpdated, onDone);
                    return;
                }

                // Read current bands ONLY if FM27 UI already has an open channel (never synthesize ConditionRange context!)
                var currentByBand = TryReadExistingIntensityFromOpenChannels(liveTtRef);

                int updatedHere = 0;
                float now = UnityEngine.Time.realtimeSinceStartup;
                for (int band = 0; band < 5; band++)
                {
                    int target = SmartTrainingCore.OptimalIntensityByCondition[band];
                    if (currentByBand.TryGetValue(band, out int cur) && cur == target)
                        continue;

                    string label = target >= 0 && target < SmartTrainingCore.IntensityDisplayLabels.Length
                        ? SmartTrainingCore.IntensityDisplayLabels[target] : "";
                    var payload = FMProtocol.BuildSetTrainingIntensityPayload(band, target, label);
                    DispatchQueue.Enqueue(new QueuedEvent
                    {
                        NotBefore = now + 0.15f,
                        MinGapAfter = 0.08f,
                        EventId = (uint)InteropEventIDs.EventFmxSetTrainingIntensity,
                        Target = liveTtRef,
                        Payload = FMProtocol.DynRef(payload),
                        Tag = $"Intensity[{team.Label} band={band}->{target}({label})]"
                    });
                    updatedHere++;
                }

                AppendLog($"[Intensity:{team.Label} Team={team.TeamUid}] cachedBands={currentByBand.Count}, queued={updatedHere}");
                RunIntensityForTeams(teams, teamIdx + 1, totalUpdated + updatedHere, onDone);
            });
        }

        private static Dictionary<int, int> TryReadExistingIntensityFromOpenChannels(InteropReference liveTtRef)
        {
            var result = new Dictionary<int, int>();
            if (Plugin.LiveBindings == null || liveTtRef == null) return result;
            try
            {
                string targetPid = FMProtocol.SafePid(liveTtRef);
                foreach (var kv in Plugin.OpenChannelMap)
                {
                    var ci = kv.Value;
                    if (ci == null || ci.PersistentId != targetPid) continue;
                    if (string.IsNullOrEmpty(ci.PropertyStr) || !ci.PropertyStr.StartsWith("TrainingIntensitySettingsForConditionRanges", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var bk = ci.BindKey;
                    if (Plugin.LiveBindings.TryGetNode(ref bk, out var node) && node != null)
                    {
                        foreach (var r in SquadReader.ExtractRecords(node.Value))
                        {
                            if (SquadReader.TryGetRecValue(r, FMProtocol.PropCondition, out var cTv) &&
                                FMProtocol.TryExtractInt(cTv, out int cond) &&
                                SquadReader.TryGetRecValue(r, FMProtocol.PropIndividualTrainingIntensity, out var iTv) &&
                                FMProtocol.TryExtractInt(iTv, out int curInt))
                            {
                                result[cond] = curInt;
                            }
                        }
                        if (result.Count > 0) break;
                    }
                }
            }
            catch { }
            return result;
        }

        // =========================================================================
        // Pillar 3 & 4: Individual Training Focus & 5.Tactic Position Alignment
        // =========================================================================

        private static void RunIndividualForTeams(
            List<TeamTarget> teams, int teamIdx, int totalScanned, int totalFocusUpdates, int totalPosUpdates, Action onDone)
        {
            if (teamIdx >= teams.Count)
            {
                IndividualStatus = $"IndTrain OK ({teams.Count}t, {totalScanned}p): focus={totalFocusUpdates}, pos={totalPosUpdates}";
                AppendLog($"[Individual] Done: teams={teams.Count}, scanned={totalScanned}, focusUpdated={totalFocusUpdates}, posUpdated={totalPosUpdates}");
                onDone?.Invoke();
                return;
            }

            // Introspect PlayerTrainingReference contexts once so AdditionalFocus / TrainingPosition always pass exact required contexts
            GetPlayerTrainingContextMap();

            var team = teams[teamIdx];
            IndividualStatus = $"Reading {team.Label} training squad...";

            var tacticAlignMap = new Dictionary<int, EvolvedSlot>();
            if (team.IsFirstTeam && AlignPositionWithTactic &&
                TacticManager.ActiveSavedState != null &&
                TacticManager.ActiveSavedState.TeamUid == team.TeamUid &&
                TacticManager.ActiveSavedState.Slots != null)
            {
                foreach (var sl in TacticManager.ActiveSavedState.Slots)
                {
                    if (SmartTrainingCore.ShouldAlignPositionTraining(sl))
                        tacticAlignMap[sl.PlayerUid] = sl;
                }
            }

            PinTeamTrainingForTeam(team, liveTtRef =>
            {
                if (liveTtRef == null)
                {
                    AppendLog($"[Individual:{team.Label} Team={team.TeamUid}] Skip: team::TeamTraining returned null.");
                    RunIndividualForTeams(teams, teamIdx + 1, totalScanned, totalFocusUpdates, totalPosUpdates, onDone);
                    return;
                }

                BindChannelClient.ReadProp(liveTtRef, "TrainingSquad", sqTv =>
                {
                    var personRefs = FMProtocol.ExtractInteropRefList(sqTv);
                    if (personRefs.Count == 0)
                    {
                        BindChannelClient.ReadProp(team.TeamRef, "Players", pTv =>
                        {
                            var fallbackRefs = FMProtocol.ExtractInteropRefList(pTv);
                            ProcessTeamPlayersBatch(team, fallbackRefs, 0, tacticAlignMap, totalScanned, totalFocusUpdates, totalPosUpdates,
                                (s, f, p) => RunIndividualForTeams(teams, teamIdx + 1, s, f, p, onDone));
                        }, 2.0f);
                        return;
                    }

                    ProcessTeamPlayersBatch(team, personRefs, 0, tacticAlignMap, totalScanned, totalFocusUpdates, totalPosUpdates,
                        (s, f, p) => RunIndividualForTeams(teams, teamIdx + 1, s, f, p, onDone));
                }, 2.2f);
            });
        }

        private static void ProcessTeamPlayersBatch(
            TeamTarget team,
            List<InteropReference> personRefs,
            int startIdx,
            Dictionary<int, EvolvedSlot> tacticAlignMap,
            int scannedAcc, int focusAcc, int posAcc,
            Action<int, int, int> onTeamDone)
        {
            if (startIdx >= personRefs.Count)
            {
                onTeamDone?.Invoke(scannedAcc, focusAcc, posAcc);
                return;
            }

            const int BatchSize = 5;
            int end = Math.Min(startIdx + BatchSize, personRefs.Count);
            int remaining = end - startIdx;
            IndividualStatus = $"Scanning {team.Label} players {end}/{personRefs.Count}...";

            int guid = Plugin.SessionGuid;

            for (int i = startIdx; i < end; i++)
            {
                var rawRef = personRefs[i];
                int pUid = 0;
                if (rawRef != null) rawRef.TryGetValue(FMProtocol.KeyDref, out pUid);
                if (pUid <= 0)
                {
                    remaining--;
                    if (remaining == 0)
                        BindChannelClient.Delay(0.03f, () => ProcessTeamPlayersBatch(team, personRefs, end, tacticAlignMap, scannedAcc, focusAcc, posAcc, onTeamDone));
                    continue;
                }

                bool logDiag = (i == 0);
                var pRef = FMProtocol.BuildPersonRef(guid, pUid);
                tacticAlignMap.TryGetValue(pUid, out var alignSlot);

                ReadAndSyncSinglePlayer(team, pUid, pRef, alignSlot, logDiag, (didFocus, didPos) =>
                {
                    scannedAcc++;
                    if (didFocus) focusAcc++;
                    if (didPos) posAcc++;

                    remaining--;
                    if (remaining == 0)
                    {
                        BindChannelClient.Delay(0.05f, () =>
                            ProcessTeamPlayersBatch(team, personRefs, end, tacticAlignMap, scannedAcc, focusAcc, posAcc, onTeamDone));
                    }
                });
            }
        }

        private static void ReadAndSyncSinglePlayer(
            TeamTarget team, int pUid, PersonReference pRef, EvolvedSlot alignSlot, bool logDiag,
            Action<bool, bool> onPlayerDone)
        {
            int guid = Plugin.SessionGuid;
            int hhum = Plugin.HumanUid;

            string playerName = $"UID_{pUid}";
            var attrs = new PlayerAttributes();
            var posFam = new int[25];
            InteropReference ptRef = null;
            BindChannelClient.PinHandle ptPin = null;

            int pending = 4;
            Action stage1Done = () =>
            {
                pending--;
                if (pending > 0) return;

                if (ptRef == null)
                {
                    if (logDiag) AppendLog($"[Diag:{team.Label}] {playerName} (UID {pUid}): person::PlayerTraining returned NULL");
                    ptPin?.Dispose();
                    onPlayerDone?.Invoke(false, false);
                    return;
                }

                var targetPtRef = ptRef;
                bool needPosRead = alignSlot != null && AlignPositionWithTactic;
                int stage2Pending = (AutoFocusEnabled ? 1 : 0) + (needPosRead ? 1 : 0);
                if (stage2Pending == 0)
                {
                    ptPin?.Dispose();
                    onPlayerDone?.Invoke(false, false);
                    return;
                }

                SI.Core.Record focusRec = null;
                SI.Core.Record posRec = null;
                string rawFocusDiag = "";

                Action stage2Done = () =>
                {
                    stage2Pending--;
                    if (stage2Pending > 0) return;

                    bool didFocus = false;
                    bool didPos = false;
                    bool justTookControl = false;
                    float now = UnityEngine.Time.realtimeSinceStartup;

                    if (logDiag)
                    {
                        AppendLog($"[Diag:{team.Label}] {playerName} (UID {pUid}) Pace={attrs.Pace} Acc={attrs.Acceleration} Sta={attrs.Stamina} Jump={attrs.JumpingReach} | focusRec={(focusRec != null ? "OK" : "NULL")} raw={rawFocusDiag}");
                    }

                    if (AutoFocusEnabled && focusRec != null)
                    {
                        bool canEdit = SquadReader.TryGetRecValue(focusRec, FMProtocol.PropCanEdit, out var ceTv) && FMProtocol.TryExtractBool(ceTv, out bool ce) && ce;
                        bool avail = SquadReader.TryGetRecValue(focusRec, FMProtocol.PropAvailable, out var avTv) && FMProtocol.TryExtractBool(avTv, out bool av) && av;
                        bool humanCtrl = SquadReader.TryGetRecValue(focusRec, FMProtocol.PropHumanControlled, out var hcTv) && FMProtocol.TryExtractBool(hcTv, out bool hc) && hc;

                        if (canEdit && avail)
                        {
                            int curFocusId = SmartTrainingCore.FocusNone;
                            if (SquadReader.TryGetRecValue(focusRec, FMProtocol.PropIndividualTrainingType, out var curTv))
                            {
                                var curRec = curTv?.Get()?.TryCast<SI.Core.Record>();
                                if (curRec != null && SquadReader.TryGetRecValue(curRec, FMProtocol.PropSortValue, out var svTv))
                                    FMProtocol.TryExtractInt(svTv, out curFocusId);
                            }

                            var availMap = new Dictionary<int, string>();
                            if (SquadReader.TryGetRecValue(focusRec, FMProtocol.PropPossibleIndividualTrainingTypes, out var possTv))
                            {
                                foreach (var pr in SquadReader.ExtractRecords(possTv))
                                {
                                    if (SquadReader.TryGetRecValue(pr, FMProtocol.PropSortValue, out var svTv) &&
                                        FMProtocol.TryExtractInt(svTv, out int fid))
                                    {
                                        string fn = SquadReader.TryGetRecValue(pr, FMProtocol.PropName, out var fnTv)
                                            ? FMProtocol.TryExtractString(fnTv) : SmartTrainingCore.FocusDefaultName(fid);
                                        availMap[fid] = fn;
                                    }
                                }
                            }

                            int gkFam = posFam[(int)FmPositionId.GK];
                            int maxOut = 0;
                            for (int k = 1; k < posFam.Length; k++) if (posFam[k] > maxOut) maxOut = posFam[k];
                            bool isGk = availMap.ContainsKey(SmartTrainingCore.FocusGkShotStopping) || (gkFam >= 15 && gkFam >= maxOut);

                            var decision = SmartTrainingCore.DecideIndividualFocus(
                                isGk,
                                attrs.Pace, attrs.Acceleration, attrs.Stamina,
                                attrs.JumpingReach, attrs.Strength, attrs.Agility, attrs.Balance,
                                availMap.Count > 0 ? (IReadOnlyCollection<int>)availMap.Keys : null);

                            if (logDiag)
                                AppendLog($"[Diag:{team.Label}] {playerName}: canEdit={canEdit} avail={avail} humanCtrl={humanCtrl} curFocus={curFocusId} availOpts={availMap.Count} isGk={isGk} -> target={decision.FocusId} ({decision.Reason})");

                            if (decision.FocusId > 0 && decision.FocusId != curFocusId)
                            {
                                string dispName = availMap.TryGetValue(decision.FocusId, out var dn) && !string.IsNullOrEmpty(dn)
                                    ? dn : SmartTrainingCore.FocusDefaultName(decision.FocusId);

                                if (humanCtrl)
                                {
                                    var payload = FMProtocol.BuildPlayerTrainingFocusPayload(focusRec, decision.FocusId, dispName);
                                    DispatchQueue.Enqueue(new QueuedEvent
                                    {
                                        NotBefore = now,
                                        MinGapAfter = 0.08f,
                                        EventId = (uint)InteropEventIDs.EventFmxPlayerTrainingFocusChanged,
                                        Target = targetPtRef,
                                        Payload = FMProtocol.DynRef(payload),
                                        Tag = $"Focus[{team.Label} {playerName}: {curFocusId}->{decision.FocusId}({dispName})]"
                                    });
                                }
                                else
                                {
                                    var tcPayload = FMProtocol.BuildTakeControlPlayerFocusPayload(targetPtRef, decision.FocusId);
                                    DispatchQueue.Enqueue(new QueuedEvent
                                    {
                                        NotBefore = now,
                                        MinGapAfter = 0.10f,
                                        EventId = (uint)InteropEventIDs.EventFmxTakeControlThisPlayerTraining,
                                        Target = targetPtRef,
                                        Payload = FMProtocol.DynRef(tcPayload),
                                        Tag = $"TakeCtrl+Focus[{team.Label} {playerName}: {curFocusId}->{decision.FocusId}({dispName})]"
                                    });
                                    justTookControl = true;
                                }

                                AppendLog($"[Focus:{team.Label}] {playerName} (UID {pUid}, GK={isGk}) {curFocusId} -> {decision.FocusId} ({dispName}) | {decision.Reason} | ctrl={(humanCtrl ? "human" : "takeover")}");
                                didFocus = true;
                            }
                        }
                    }

                    if (needPosRead && posRec != null && alignSlot != null)
                    {
                        bool canEdit = SquadReader.TryGetRecValue(posRec, FMProtocol.PropCanEdit, out var ceTv) && FMProtocol.TryExtractBool(ceTv, out bool ce) && ce;
                        bool humanCtrl = SquadReader.TryGetRecValue(posRec, FMProtocol.PropHumanControlled, out var hcTv) && FMProtocol.TryExtractBool(hcTv, out bool hc) && hc;

                        if (canEdit && (humanCtrl || justTookControl))
                        {
                            uint targetMask = SmartTrainingCore.ToTrainingPositionMask(alignSlot.IpPos);
                            ulong targetRole = (ulong)alignSlot.IpRole;

                            uint curPos = 0;
                            if (SquadReader.TryGetRecValue(posRec, FMProtocol.PropNewPosition, out var cpTv) && FMProtocol.TryExtractInt(cpTv, out int cpInt) && cpInt > 0)
                                curPos = (uint)cpInt;

                            ulong curRole = 0;
                            if (SquadReader.TryGetRecValue(posRec, FMProtocol.PropNewRole, out var crTv))
                                FMProtocol.TryExtractULong(crTv, out curRole);

                            bool posAllowed = false;
                            if (SquadReader.TryGetRecValue(posRec, FMProtocol.PropPossibleTrainingPositions, out var ppTv))
                            {
                                foreach (var pr in SquadReader.ExtractRecords(ppTv))
                                {
                                    if (SquadReader.TryGetRecValue(pr, FMProtocol.PropPosition, out var pmTv) &&
                                        FMProtocol.TryExtractInt(pmTv, out int pm) && (uint)pm == targetMask)
                                    {
                                        posAllowed = true;
                                        break;
                                    }
                                }
                            }

                            if (posAllowed && (curPos != targetMask || curRole != targetRole))
                            {
                                var payload = FMProtocol.BuildPlayerTrainingPositionPayload(posRec, targetMask, targetRole, alignSlot.IpRole.ToString());
                                DispatchQueue.Enqueue(new QueuedEvent
                                {
                                    NotBefore = justTookControl ? now + 0.45f : now,
                                    MinGapAfter = 0.08f,
                                    EventId = (uint)InteropEventIDs.EventFmxPlayerTrainingPositionChanged,
                                    Target = targetPtRef,
                                    Payload = FMProtocol.DynRef(payload),
                                    Tag = $"PosAlign[{playerName}: {curPos}/{curRole}->{alignSlot.IpPos}({targetMask})/{alignSlot.IpRole}]"
                                });
                                AppendLog($"[PosAlign:1st] {playerName} (UID {pUid}, IpFam={alignSlot.IpFamiliarity}<16) pos {curPos}/{curRole} -> {alignSlot.IpPos}({targetMask})/{alignSlot.IpRole}");
                                didPos = true;
                            }
                        }
                    }

                    // Keep ptPin alive until queued events finish if we queued an event; otherwise dispose immediately!
                    if ((didFocus || didPos) && ptPin != null)
                        ActivePins.Add(ptPin);
                    else
                        ptPin?.Dispose();

                    onPlayerDone?.Invoke(didFocus, didPos);
                };

                if (AutoFocusEnabled)
                {
                    if (TryBuildPlayerTrainingContexts("AdditionalFocus", guid, team.TeamUid, pUid, out var fCtx, out string unkF))
                    {
                        BindChannelClient.ReadPropWithContext(targetPtRef, "AdditionalFocus", fCtx, tv =>
                        {
                            focusRec = tv?.Get()?.TryCast<SI.Core.Record>();
                            if (logDiag && focusRec == null)
                            {
                                rawFocusDiag = FMProtocol.DescribeTypedValue(tv, 0);
                                if (rawFocusDiag.Length > 160) rawFocusDiag = rawFocusDiag.Substring(0, 160) + "...";
                            }
                            stage2Done();
                        }, 1.8f);
                    }
                    else
                    {
                        if (logDiag) AppendLog($"[Diag:{team.Label}] Skip AdditionalFocus: unknown required ctx '{unkF}'");
                        stage2Done();
                    }
                }

                if (needPosRead)
                {
                    if (TryBuildPlayerTrainingContexts("TrainingPosition", guid, team.TeamUid, pUid, out var pCtx, out string unkP))
                    {
                        BindChannelClient.ReadPropWithContext(targetPtRef, "TrainingPosition", pCtx, tv =>
                        {
                            posRec = tv?.Get()?.TryCast<SI.Core.Record>();
                            stage2Done();
                        }, 1.8f);
                    }
                    else
                    {
                        if (logDiag) AppendLog($"[Diag:{team.Label}] Skip TrainingPosition: unknown required ctx '{unkP}'");
                        stage2Done();
                    }
                }
            };

            BindChannelClient.ReadProp(pRef, "Name", tv =>
            {
                string nm = FMProtocol.CleanDisplayName(FMProtocol.TryExtractString(tv));
                if (!string.IsNullOrEmpty(nm)) playerName = nm;
                stage1Done();
            }, 1.5f);

            var posCtx = SquadReader.BuildPersonContexts("PositionAptitudeList", guid, team.TeamUid);
            BindChannelClient.ReadPropWithContext(pRef, "PositionAptitudeList", posCtx, tv =>
            {
                SquadReader.ParsePositions(tv, posFam);
                stage1Done();
            }, 1.5f);

            var physCtx = SquadReader.BuildPersonContexts("AttributesPhysical", guid, team.TeamUid);
            BindChannelClient.ReadPropWithContext(pRef, "AttributesPhysical", physCtx, tv =>
            {
                SquadReader.ParseAttributeList(tv, attrs, false);
                stage1Done();
            }, 1.5f);

            // Pin PlayerTraining open while reading AdditionalFocus / TrainingPosition so C++ doesn't drop the sub-controller
            var ptCtx = new Dictionary<string, TypedValue>
            {
                ["human"] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, hhum)),
                ["team"] = FMProtocol.DynInteropRef(team.TeamRef)
            };
            ptPin = BindChannelClient.OpenPinnedWithContext(pRef, "PlayerTraining", ptCtx, tv =>
            {
                ptRef = FMProtocol.TryExtractInteropRef(tv);
                stage1Done();
            }, 1.8f);
        }

        private static DateTime ToSysDate(GameDate gd)
        {
            var d = GameDate.ToDateTime(gd);
            return new DateTime(d.Year, d.Month, d.Day);
        }

        private static GameDate ToGameDate(DateTime dt)
        {
            return new GameDate(new Il2CppSystem.DateTime(dt.Year, dt.Month, dt.Day));
        }

        private static void AppendLog(string line)
        {
            try
            {
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}";
                File.AppendAllText(LogPath, entry, Encoding.UTF8);
            }
            catch { }
        }
    }
}
