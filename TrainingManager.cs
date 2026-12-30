using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FM.GamePlugin;
using SI.Bindable;
using SI.Core;

namespace FM27Assistant
{
    internal static class TrainingManager
    {
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "training_config.txt");

        // Default: Zergos v5 Part-Time (#1, #2). Switchable to Realistic (#1..#5) or any custom UniqueIds
        public static string RotationText = "1,2";
        public static bool AutoMaintainEnabled = false;
        public static int AutoAheadWeeks = 8;

        // Live detected game date & last seen manual schedule
        public static bool HasGameDate = false;
        public static GameDate LatestGameDate;
        public static string LatestGameDateStr = "Detecting...";
        public static int LastSeenScheduleId = 0;
        public static string Status = "Ready.";

        // Background apply queue (throttled so we send 2 weeks per frame, never choking C++ queue)
        private struct PendingWeekApply
        {
            public GameDate WeekMonday;
            public int ScheduleId;
            public int TeamUid;
        }

        private static readonly ConcurrentQueue<PendingWeekApply> ApplyQueue = new ConcurrentQueue<PendingWeekApply>();
        private static uint _lastAutoAppliedMondayPacked = 0;
        private static int _lastAutoAppliedTeamUid = 0;
        private static float _nextDateScanTime = 0f;
        private static float _sessionReadySince = -1f;
        private static int _totalQueuedInBatch = 0;
        private static int _totalSentInBatch = 0;

        public static bool IsQueueActive => !ApplyQueue.IsEmpty;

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
                    if (k == "Rotation") RotationText = v;
                    else if (k == "AutoMaintain") bool.TryParse(v, out AutoMaintainEnabled);
                    else if (k == "AutoAheadWeeks" && int.TryParse(v, out int w)) AutoAheadWeeks = Math.Clamp(w, 2, 52);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"TrainingManager.LoadConfig error: {ex.Message}");
            }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Auto Training Config");
                sb.AppendLine($"Rotation={RotationText}");
                sb.AppendLine($"AutoMaintain={AutoMaintainEnabled}");
                sb.AppendLine($"AutoAheadWeeks={AutoAheadWeeks}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"TrainingManager.SaveConfig error: {ex.Message}");
            }
        }

        public static int[] ParseRotationIds()
        {
            var list = new List<int>();
            if (!string.IsNullOrWhiteSpace(RotationText))
            {
                foreach (var part in RotationText.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(part.Trim(), out int id) && id > 0)
                        list.Add(id);
                }
            }
            if (list.Count == 0) list.Add(1);
            return list.ToArray();
        }

        public static void OnManualScheduleEvent(TypedValue data)
        {
            if (data == null || data.IsNull) return;
            try
            {
                var rec = data.Get()?.TryCast<SI.Core.Record>();
                if (rec == null) return;

                if (!HasGameDate && rec.ContainsKey(FMProtocol.PropDate) && FMProtocol.TryExtractGameDate(rec[FMProtocol.PropDate], out var gd))
                {
                    UpdateGameDate(gd, "calendar-event");
                }

                if (rec.ContainsKey(FMProtocol.PropEventData))
                {
                    var edRec = rec[FMProtocol.PropEventData]?.Get()?.TryCast<SI.Core.Record>();
                    if (edRec != null && edRec.ContainsKey(FMProtocol.PropUniqueId))
                    {
                        if (FMProtocol.TryExtractInt(edRec[FMProtocol.PropUniqueId], out int uid))
                        {
                            LastSeenScheduleId = uid;
                            Status = $"Detected manual schedule UniqueId={uid}";
                        }
                    }
                }
            }
            catch { }
        }

        public static void UpdateGameDate(GameDate gd, string source)
        {
            if (gd.m_packedDate == 0) return;
            try
            {
                var dt = GameDate.ToDateTime(gd);
                if (dt.Year < 2000 || dt.Year > 2200) return;
                LatestGameDate = gd;
                HasGameDate = true;
                LatestGameDateStr = $"{dt.Year:0000}-{dt.Month:00}-{dt.Day:00} ({dt.DayOfWeek})";
            }
            catch { }
        }

        public static GameDate GetMondayOf(GameDate gd)
        {
            var dt = GameDate.ToDateTime(gd);
            int dow = (int)dt.DayOfWeek; // Sunday=0, Monday=1..Saturday=6
            int diff = (dow - 1 + 7) % 7;
            var monday = dt.AddDays(-diff);
            // Strip time-of-day bits so m_packedDate is invariant across every hour/minute of the same week
            return new GameDate(new Il2CppSystem.DateTime(monday.Year, monday.Month, monday.Day));
        }

        public static void MarkAutoAppliedNow()
        {
            if (HasGameDate)
                _lastAutoAppliedMondayPacked = GetMondayOf(LatestGameDate).m_packedDate;
            int firstUid = SmartTrainingManager.ResolveFirstTeamUid();
            if (firstUid > 0)
                _lastAutoAppliedTeamUid = firstUid;
        }

        public static void EnqueueApplyWeeks(int weekCount, bool startFromNextWeek = false)
        {
            if (Plugin.LiveInterop == null)
            {
                Status = "Error: Interop not ready.";
                return;
            }
            if (Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                Status = "Wait: Enter save (Guid/Hhum/Team not ready).";
                return;
            }

            TryRefreshDateFromBindings();
            if (!HasGameDate)
            {
                Status = "Date not detected yet! Open Training Calendar once.";
                return;
            }

            var ids = ParseRotationIds();
            var baseMonday = GetMondayOf(LatestGameDate);
            var baseDt = GameDate.ToDateTime(baseMonday);

            // Deterministic rotation index based on absolute week number so consecutive runs align seamlessly
            int epochWeek = (int)(baseDt.Ticks / (TimeSpan.TicksPerDay * 7));
            int startOffset = startFromNextWeek ? 1 : 0;

            while (ApplyQueue.TryDequeue(out _)) { }
            _totalSentInBatch = 0;
            _totalQueuedInBatch = weekCount;

            for (int i = 0; i < weekCount; i++)
            {
                var wkDt = baseDt.AddDays(7 * (i + startOffset));
                var wkGd = new GameDate(wkDt);
                int idx = ((epochWeek + i + startOffset) % ids.Length + ids.Length) % ids.Length;
                ApplyQueue.Enqueue(new PendingWeekApply
                {
                    WeekMonday = wkGd,
                    ScheduleId = ids[idx],
                    TeamUid = Plugin.CurrentTeamUid
                });
            }

            _lastAutoAppliedMondayPacked = baseMonday.m_packedDate;
            _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;

            var startDt = baseDt.AddDays(7 * startOffset);
            Status = $"Queued {weekCount} wks from {startDt.Year:0000}-{startDt.Month:00}-{startDt.Day:00} (IDs: {string.Join(",", ids)})";
            Plugin.Logger?.LogInfo($"[Training] {Status}");
        }

        public static void Tick(float realtimeNow)
        {
            // 1. Drain throttled queue (2 weeks per frame so engine stays smooth)
            if (ApplyQueue.Count > 0 && Plugin.LiveInterop != null)
            {
                int sentThisFrame = 0;
                while (sentThisFrame < 2 && ApplyQueue.TryDequeue(out var item))
                {
                    try
                    {
                        var calRef = FMProtocol.BuildCalendarRef(
                            Plugin.SessionGuid,
                            Plugin.HumanUid,
                            item.TeamUid,
                            1);
                        var payload = FMProtocol.BuildApplyTrainingSchedulePayload(
                            item.WeekMonday,
                            item.ScheduleId,
                            true);

                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxConfirmTrainingSchedule,
                            calRef,
                            FMProtocol.DynRef(payload));

                        _totalSentInBatch++;
                        sentThisFrame++;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogError($"[Training] SendEvent failed: {ex}");
                        Status = "Apply error: " + ex.Message;
                        while (ApplyQueue.TryDequeue(out _)) { }
                        break;
                    }
                }

                if (ApplyQueue.Count == 0 && _totalSentInBatch > 0)
                {
                    Status = $"Applied {_totalSentInBatch}/{_totalQueuedInBatch} weeks OK!";
                    Plugin.Logger?.LogInfo($"[Training] {Status}");
                }
            }

            // 2. Periodically refresh live game date & run auto-maintain if enabled
            if (realtimeNow >= _nextDateScanTime)
            {
                _nextDateScanTime = realtimeNow + 2.5f;
                TryRefreshDateFromBindings();

                if (AutoMaintainEnabled && HasGameDate && ApplyQueue.Count == 0 &&
                    Plugin.SessionGuid > 0 && Plugin.HumanUid > 0 && Plugin.CurrentTeamUid > 0)
                {
                    if (_sessionReadySince < 0f)
                        _sessionReadySince = realtimeNow;

                    // Wait 8s after save load settles so we never fire mid-scene-initialization
                    if (realtimeNow - _sessionReadySince < 8.0f)
                        return;

                    var curMonday = GetMondayOf(LatestGameDate);
                    // On initial save load (_lastAutoAppliedTeamUid == 0), record current week as baseline
                    // so AutoMaintain fires on actual week transitions / club switches, never mid-save-load.
                    if (_lastAutoAppliedTeamUid == 0)
                    {
                        _lastAutoAppliedMondayPacked = curMonday.m_packedDate;
                        _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;
                        return;
                    }

                    bool weekChanged = curMonday.m_packedDate != _lastAutoAppliedMondayPacked;
                    bool teamChanged = Plugin.CurrentTeamUid != _lastAutoAppliedTeamUid;
                    if (weekChanged || teamChanged)
                    {
                        if (SmartTrainingManager.IsBusy || PlayerGrowthManager.IsBusy || StaffEditorService.IsBusy || TacticManager.IsBusy)
                            return;
                        Plugin.Logger?.LogInfo($"[Training] AutoMaintain triggered (weekChanged={weekChanged}, teamChanged={teamChanged}, smart={SmartTrainingManager.SmartScheduleEnabled})");
                        _lastAutoAppliedMondayPacked = curMonday.m_packedDate;
                        _lastAutoAppliedTeamUid = Plugin.CurrentTeamUid;
                        if (SmartTrainingManager.SmartScheduleEnabled || SmartTrainingManager.AutoIntensityEnabled || SmartTrainingManager.AutoFocusEnabled)
                            SmartTrainingManager.RunAutoMaintainCycle(AutoAheadWeeks);
                        else
                            EnqueueApplyWeeks(AutoAheadWeeks, false);
                    }
                }
                else if (Plugin.CurrentTeamUid <= 0)
                {
                    _sessionReadySince = -1f;
                }
            }
        }

        public static void TryRefreshDateFromBindings()
        {
            if (Plugin.LiveBindings == null) return;
            try
            {
                int bestPriority = 0;
                GameDate bestDate = default;
                string bestProp = null;

                foreach (var kv in Plugin.OpenChannelMap)
                {
                    var ci = kv.Value;
                    if (ci == null || !ci.RefName.StartsWith("game:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ci.PropertyId == FMProtocol.PropIdleTime || string.IsNullOrEmpty(ci.PropertyStr)) continue;

                    int colon = ci.PropertyStr.IndexOf(':');
                    string clean = (colon > 0 ? ci.PropertyStr.Substring(0, colon) : ci.PropertyStr).Trim();
                    string pLow = clean.ToLowerInvariant();

                    int prio = 0;
                    if (pLow == "currentgamedate" || pLow == "currentdate" || pLow == "date" || pLow == "gamedate")
                        prio = 3;
                    else if (pLow == "currenttime" || pLow == "datetime" || pLow == "gamedatetime")
                        prio = 2;
                    else if (pLow.Contains("date") &&
                             !pLow.Contains("earliest") && !pLow.Contains("latest") && !pLow.Contains("transfer") &&
                             !pLow.Contains("window") && !pLow.Contains("deadline") && !pLow.Contains("next") &&
                             !pLow.Contains("last") && !pLow.Contains("end") && !pLow.Contains("start") &&
                             !pLow.Contains("season") && !pLow.Contains("expiry") && !pLow.Contains("holiday") &&
                             !pLow.Contains("return") && !pLow.Contains("birth") && !pLow.Contains("save") &&
                             !pLow.Contains("match") && !pLow.Contains("fixture"))
                        prio = 1;

                    if (prio <= bestPriority) continue;

                    var bk = ci.BindKey;
                    if (Plugin.LiveBindings.TryGetNode(ref bk, out var node) && node != null &&
                        FMProtocol.TryExtractGameDate(node.Value, out var gd))
                    {
                        bestPriority = prio;
                        bestDate = gd;
                        bestProp = clean;
                        if (bestPriority == 3) break;
                    }
                }

                if (bestPriority > 0)
                {
                    UpdateGameDate(bestDate, "game-binding:" + bestProp);
                }
            }
            catch { }
        }
    }
}
