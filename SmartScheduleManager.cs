using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FM.GamePlugin;
using SI.Core;
using SI.Interop;
using DateTime = System.DateTime;

namespace FM27TrainingScheduler
{
    internal static class SmartScheduleManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "scheduler_config.txt");
        private static readonly string LogPath = Path.Combine(Plugin.LogDir, "scheduler_log.txt");

        public static bool AutoWeeklySync = true;
        public static int WeeksAhead = 8;
        public static bool IncludeYouthTeams = false;

        public static MatchedScheduleSet LastMatchedSchedules = new MatchedScheduleSet();
        public static string ScheduleMatchSummary = "5-Pattern: Ready (click Sync or press F6)";
        public static string Status = "Ready.";

        private sealed class TeamTarget
        {
            public int TeamUid;
            public string Label;
            public bool IsFirstTeam;
            public InteropReference TeamRef;
            public InteropReference LiveCalRef;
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
        private static bool _busy = false;
        private static float _nextDispatchTime = 0f;
        private static float _pinsIdleSince = -1f;

        private static float _nextAutoCheckTime = 0f;
        private static float _sessionReadySince = -1f;
        private static uint _lastAutoAppliedMondayPacked = 0;
        private static int _lastAutoAppliedTeamUid = 0;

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
                    if (k == "AutoWeeklySync") bool.TryParse(v, out AutoWeeklySync);
                    else if (k == "WeeksAhead" && int.TryParse(v, out int w)) WeeksAhead = Math.Clamp(w, 4, 16);
                    else if (k == "IncludeYouthTeams") bool.TryParse(v, out IncludeYouthTeams);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[Scheduler] LoadConfig err: {ex.Message}");
            }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27TrainingScheduler Config");
                sb.AppendLine($"AutoWeeklySync={AutoWeeklySync}");
                sb.AppendLine($"WeeksAhead={WeeksAhead}");
                sb.AppendLine($"IncludeYouthTeams={IncludeYouthTeams}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[Scheduler] SaveConfig err: {ex.Message}");
            }
        }

        public static void ResetAutoBaseline()
        {
            _sessionReadySince = -1f;
            _lastAutoAppliedMondayPacked = 0;
            _lastAutoAppliedTeamUid = 0;
        }

        private static void MarkAutoAppliedNow()
        {
            if (Plugin.HasGameDate)
                _lastAutoAppliedMondayPacked = Plugin.GetMondayOf(Plugin.LatestGameDate).m_packedDate;
            if (Plugin.CurrentTeamUid > 0)
                _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;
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
                            Plugin.Logger?.LogWarning($"[Scheduler] SendEvent {item.Tag} err: {ex.Message}");
                        }
                    }
                }
                return;
            }

            if (!_busy && ActivePins.Count > 0)
            {
                if (_pinsIdleSince < 0f) _pinsIdleSince = now;
                else if (now - _pinsIdleSince >= 1.5f)
                {
                    DisposeAllPins();
                    _pinsIdleSince = -1f;
                }
            }

            if (now < _nextAutoCheckTime) return;
            _nextAutoCheckTime = now + 3.0f;

            if (!AutoWeeklySync || _busy || Plugin.LiveInterop == null || Plugin.LiveBindings == null)
                return;

            Plugin.RefreshContextFromPins();
            if (Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0 || Plugin.CurrentTeamUid <= 0 || !Plugin.HasGameDate)
            {
                _sessionReadySince = -1f;
                return;
            }

            if (_sessionReadySince < 0f)
                _sessionReadySince = now;

            // Wait 8s after save load settles so we never fire mid-initialization
            if (now - _sessionReadySince < 8.0f)
                return;

            var curMonday = Plugin.GetMondayOf(Plugin.LatestGameDate);
            if (_lastAutoAppliedTeamUid == 0)
            {
                // Record baseline week on initial save load without firing immediately
                _lastAutoAppliedMondayPacked = curMonday.m_packedDate;
                _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;
                return;
            }

            bool weekChanged = curMonday.m_packedDate != _lastAutoAppliedMondayPacked;
            bool teamChanged = Plugin.CurrentTeamUid != _lastAutoAppliedTeamUid;
            if (weekChanged || teamChanged)
            {
                Plugin.Logger?.LogInfo($"[Scheduler] AutoWeekly triggered (weekChanged={weekChanged}, teamChanged={teamChanged})");
                _lastAutoAppliedMondayPacked = curMonday.m_packedDate;
                _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;
                RunScheduleSync(WeeksAhead);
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

        public static void RunScheduleSync(int weeksAhead)
        {
            if (_busy)
            {
                Status = "Busy, wait a moment...";
                return;
            }
            if (!Plugin.IsSessionReady(out string err))
            {
                Status = err;
                return;
            }

            int clampedWeeks = Math.Clamp(weeksAhead, 4, 16);
            _busy = true;
            DisposeAllPins();
            AppendLog($"=== SCHEDULE SYNC ({Plugin.LatestGameDateStr}, wks={clampedWeeks}, youth={IncludeYouthTeams}) ===");

            ResolveTargetTeams(teams =>
            {
                if (teams == null || teams.Count == 0)
                {
                    _busy = false;
                    Status = "No target teams resolved.";
                    return;
                }
                RunSmartSchedulesForTeams(teams, clampedWeeks, () => { _busy = false; });
            });
        }

        private static void PinCalendarForTeam(TeamTarget team, Action<InteropReference> onReady)
        {
            if (team.LiveCalRef != null)
            {
                onReady?.Invoke(team.LiveCalRef);
                return;
            }
            var humanRef = Plugin.LiveHumanRef ?? FMProtocol.BuildPersonRef(Plugin.SessionGuid, Plugin.HumanUid);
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

        private static void ResolveTargetTeams(Action<List<TeamTarget>> onDone)
        {
            int guid = Plugin.SessionGuid;
            int firstUid = Plugin.CurrentTeamUid;
            var firstRef = Plugin.LiveFirstTeamRef ?? FMProtocol.BuildTeamRef(guid, firstUid);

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
                int clubUid = 0;
                var clubRefObj = FMProtocol.TryExtractInteropRef(clubTv);
                if (clubRefObj != null && clubRefObj.TryGetValue(FMProtocol.KeyDref, out int resolved) && resolved > 0)
                    clubUid = resolved;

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
                                if (!list.Any(x => x.TeamUid == tUid))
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
                            // Run youth teams before First Team so First Team is always touched last
                            list.Sort((a, b) => a.IsFirstTeam.CompareTo(b.IsFirstTeam));
                            onDone?.Invoke(list);
                        }
                    }, 1.5f);
                }
            }, 1.5f);
        }

        private static void RunSmartSchedulesForTeams(List<TeamTarget> teams, int weeksAhead, Action onDone)
        {
            Status = "Materializing training calendar...";
            var discoveryTeam = teams.FirstOrDefault(t => t.IsFirstTeam) ?? teams[0];
            PinCalendarForTeam(discoveryTeam, liveCalRef =>
            {
                if (liveCalRef == null)
                {
                    Status = "Calendar not ready yet (open Training once).";
                    AppendLog("[Schedules] ABORT: person::TrainingCalendar returned null.");
                    onDone?.Invoke();
                    return;
                }

                Status = "Discovering imported custom schedules...";
                DiscoverCustomSchedules(liveCalRef, entries =>
                {
                    var matched = ScheduleCore.MatchCustomSchedules(entries);
                    LastMatchedSchedules = matched;
                    ScheduleMatchSummary = matched.FormatCompactSummary();

                    var rawNames = entries.Select(e => $"#{e.UniqueId}:{e.Name}");
                    AppendLog($"[Schedules] Discovered {entries.Count} verified custom schedules: {string.Join(" | ", rawNames)}");
                    AppendLog($"[Schedules] {ScheduleMatchSummary}");

                    if (!matched.HasAny)
                    {
                        Status = "0 custom schedules matched! Load .fmf in Training.";
                        AppendLog("[Schedules] ABORT: 0 verified IsCustomSchedule entries matched (0 events sent).");
                        onDone?.Invoke();
                        return;
                    }

                    ProcessNextTeamSchedule(teams, 0, weeksAhead, matched, 0, onDone);
                });
            });
        }

        private static void DiscoverCustomSchedules(InteropReference calRef, Action<List<CustomScheduleEntry>> onDone)
        {
            var ddCtx = new Dictionary<string, TypedValue>
            {
                ["Date"] = FMProtocol.DynGameDate(Plugin.LatestGameDate)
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
                            string disp = FMProtocol.TryGetRecValue(r, FMProtocol.PropDisplayValue, out var dTv)
                                ? FMProtocol.TryExtractString(dTv) : "";
                            int pv = FMProtocol.TryGetRecValue(r, FMProtocol.PropPropertyValue, out var pTv) && FMProtocol.TryExtractInt(pTv, out int v)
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
                    ["Date"] = FMProtocol.DynGameDate(Plugin.LatestGameDate)
                };

                BindChannelClient.ReadPropWithContext(calRef, "TrainingSchedules", ctx, tv =>
                {
                    var customOnly = new List<CustomScheduleEntry>();
                    foreach (var r in FMProtocol.ExtractRecords(tv))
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
            if (FMProtocol.TryGetRecValue(r, FMProtocol.PropIsCustomSchedule, out var icTv))
                FMProtocol.TryExtractBool(icTv, out isCustom);

            int uid = 0;
            if (FMProtocol.TryGetRecValue(r, FMProtocol.PropEventData, out var edTv))
            {
                var edRec = edTv?.Get()?.TryCast<SI.Core.Record>();
                if (edRec != null)
                {
                    if (FMProtocol.TryGetRecValue(edRec, FMProtocol.PropUniqueId, out var uTv))
                        FMProtocol.TryExtractInt(uTv, out uid);
                    if (FMProtocol.TryGetRecValue(edRec, FMProtocol.PropPusc, out var pTv) && FMProtocol.TryExtractBool(pTv, out bool pusc))
                        isCustom = isCustom || pusc;
                }
            }

            if (!isCustom || uid <= 0 || uid >= 100000) return null;

            string name = FMProtocol.TryGetRecValue(r, FMProtocol.PropName, out var nTv)
                ? FMProtocol.TryExtractString(nTv) : "";
            if (string.IsNullOrWhiteSpace(name)) return null;

            return new CustomScheduleEntry { UniqueId = uid, Name = name };
        }

        private static void ProcessNextTeamSchedule(
            List<TeamTarget> teams, int teamIdx, int weeksAhead,
            MatchedScheduleSet matched, int totalApplied, Action onDone)
        {
            if (teamIdx >= teams.Count)
            {
                Status = $"SmartSched OK ({teams.Count}t): queued {totalApplied} wks.";
                AppendLog($"[Schedules] Done: queued={totalApplied}");
                onDone?.Invoke();
                return;
            }

            var team = teams[teamIdx];
            Status = $"Scanning {team.Label} fixtures...";

            PinCalendarForTeam(team, liveCalRef =>
            {
                if (liveCalRef == null)
                {
                    AppendLog($"[Schedules:{team.Label}] Skip: TrainingCalendar returned null.");
                    ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, matched, totalApplied, onDone);
                    return;
                }

                int gamesPlayed = -1;
                var fixtureBriefs = new List<FixtureBrief>();
                var officialDates = new HashSet<DateTime>();

                int pending = 3;
                Action fixturesReady = () =>
                {
                    pending--;
                    if (pending > 0) return;

                    foreach (var fb in fixtureBriefs)
                    {
                        if (officialDates.Contains(fb.Date.Date))
                            fb.IsFriendly = false;
                        else if (gamesPlayed == 0 && officialDates.Count > 0 && fb.Date.Date < officialDates.Min())
                            fb.IsFriendly = true;
                    }

                    if (!team.IsFirstTeam && fixtureBriefs.Count == 0)
                    {
                        AppendLog($"[Schedules:{team.Label} Team={team.TeamUid}] Skip: 0 fixtures found.");
                        ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, matched, totalApplied, onDone);
                        return;
                    }

                    DateTime curDt = ToSysDate(Plugin.LatestGameDate);
                    int effectiveGamesPlayed = gamesPlayed < 0 ? 1 : gamesPlayed;
                    var plan = ScheduleCore.PlanWeeklySchedules(
                        curDt, weeksAhead, null, fixtureBriefs, effectiveGamesPlayed, matched, forceReapply: true);

                    int appliedHere = 0;
                    float now = UnityEngine.Time.realtimeSinceStartup;

                    AppendLog($"[Schedules:{team.Label} Team={team.TeamUid}] GamesPlayed={effectiveGamesPlayed}, FixturesFound={fixtureBriefs.Count} (league={officialDates.Count}), Planned={plan.Count}");
                    foreach (var p in plan)
                    {
                        if (p.TargetScheduleId <= 0 || p.TargetScheduleId >= 100000) continue;

                        AppendLog($"  APPLY {p.WeekMonday:yyyy-MM-dd} [{ScheduleCore.PatternShortLabel(p.Pattern)} | {p.MatchCount}M: {p.MatchDaysSummary}] -> #{p.TargetScheduleId} ({p.TargetScheduleName})");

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
                        MarkAutoAppliedNow();

                    ProcessNextTeamSchedule(teams, teamIdx + 1, weeksAhead, matched, totalApplied + appliedHere, onDone);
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

            var recs = FMProtocol.ExtractRecords(tv);
            foreach (var rec in recs)
            {
                if (FMProtocol.TryGetRecValue(rec, FMProtocol.PropFixture, out var fxTv))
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
