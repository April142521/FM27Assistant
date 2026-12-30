using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FM.GamePlugin;
using SI.Core;

namespace FM27Assistant
{
    internal sealed class CoreStaffMember
    {
        public int PersonUid;
        public int JobId;
        public string JobName;
        public string Note;
    }

    internal static class CoreTeamManager
    {
        private static readonly string RosterPath = Path.Combine(Plugin.DataDir, "core_team.txt");
        private static readonly string ConfigPath = Path.Combine(Plugin.DataDir, "core_team_config.txt");

        public static readonly List<CoreStaffMember> Roster = new List<CoreStaffMember>();
        public static bool SmartLearnEnabled = true;
        public static bool AutoGuardEnabled = false;
        public static string Status = "Move staff with IGE to auto-register them!";

        // Captured from last IGE Move interaction
        public static int LastMovedStaffUid = 0;
        public static int LastSelectedJobId = 0;
        public static string LastSelectedJobName = "";

        private struct SummonTask
        {
            public CoreStaffMember Member;
            public bool ThenMaxAndLock;
            public bool FullMax;
        }

        private static readonly ConcurrentQueue<SummonTask> SummonQueue = new ConcurrentQueue<SummonTask>();
        private static float _nextSummonTime = 0f;
        private static int _summonedCount = 0;
        private static int _summonTotal = 0;
        private static bool _suppressSmartLearn = false;

        // Auto-guard state
        private static int _lastGuardedTeamUid = 0;
        private static uint _lastGuardMondayPacked = 0;
        private static float _nextGuardPollTime = 0f;
        private static readonly HashSet<int> AntiPoachAttemptedThisWeek = new HashSet<int>();

        public static void LoadRoster()
        {
            Roster.Clear();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (var raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                    {
                        var line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (eq <= 0 || line.StartsWith("#")) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        if (k == "SmartLearn") bool.TryParse(v, out SmartLearnEnabled);
                        else if (k == "AutoGuard") bool.TryParse(v, out AutoGuardEnabled);
                    }
                }

                if (!File.Exists(RosterPath)) return;
                foreach (var raw in File.ReadAllLines(RosterPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    var parts = line.Split('|');
                    if (parts.Length >= 3 &&
                        int.TryParse(parts[0].Trim(), out int uid) &&
                        int.TryParse(parts[1].Trim(), out int jobId))
                    {
                        Roster.Add(new CoreStaffMember
                        {
                            PersonUid = uid,
                            JobId = jobId,
                            JobName = parts[2].Trim(),
                            Note = parts.Length >= 4 ? parts[3].Trim() : ""
                        });
                    }
                }
                Status = Roster.Count > 0 ? $"Loaded {Roster.Count} core staff." : "No core staff registered yet.";
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"CoreTeamManager.LoadRoster error: {ex.Message}");
            }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Core Team Config");
                sb.AppendLine($"SmartLearn={SmartLearnEnabled}");
                sb.AppendLine($"AutoGuard={AutoGuardEnabled}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static void SaveRoster()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Core Staff Roster: PersonUID | JobID(Pcjo) | JobName | Note");
                foreach (var m in Roster)
                {
                    sb.AppendLine($"{m.PersonUid}|{m.JobId}|{m.JobName}|{m.Note}");
                }
                File.WriteAllText(RosterPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"CoreTeamManager.SaveRoster error: {ex.Message}");
            }
        }

        public static void OnSelectedJobWrite(SI.Interop.InteropReference targetRef, TypedValue data)
        {
            if (_suppressSmartLearn) return;
            try
            {
                if (targetRef != null && targetRef.TryGetValue(FMProtocol.KeyPers, out int staffUid) && staffUid > 0)
                {
                    LastMovedStaffUid = staffUid;
                }

                var rec = data?.Get()?.TryCast<SI.Core.Record>();
                if (rec == null) return;

                if (rec.ContainsKey(FMProtocol.PropDisplayValue))
                {
                    string disp = FMProtocol.CleanText(rec[FMProtocol.PropDisplayValue]?.AsString());
                    if (!string.IsNullOrEmpty(disp))
                        LastSelectedJobName = disp;
                }

                if (rec.ContainsKey(FMProtocol.PropPropertyValue))
                {
                    var ptvl = rec[FMProtocol.PropPropertyValue]?.Get()?.TryCast<SI.Core.Record>();
                    if (ptvl != null && ptvl.ContainsKey(FMProtocol.PropPcjo))
                    {
                        if (FMProtocol.TryExtractInt(ptvl[FMProtocol.PropPcjo], out int jobId))
                        {
                            LastSelectedJobId = jobId;
                            Plugin.Logger?.LogInfo($"[CoreTeam] Observed job select: staff={LastMovedStaffUid}, job={LastSelectedJobName} ({jobId})");
                        }
                    }
                }
            }
            catch { }
        }

        public static void OnMoveToTeamEvent(SI.Interop.InteropReference targetRef, TypedValue data)
        {
            if (_suppressSmartLearn) return;
            try
            {
                int staffUid = LastMovedStaffUid;
                if (targetRef != null && targetRef.TryGetValue(FMProtocol.KeyPers, out int uid) && uid > 0)
                    staffUid = uid;

                int jobId = LastSelectedJobId;
                var rec = data?.Get()?.TryCast<SI.Core.Record>();
                if (rec != null && rec.ContainsKey(FMProtocol.PropPcjo))
                {
                    if (FMProtocol.TryExtractInt(rec[FMProtocol.PropPcjo], out int j))
                        jobId = j;
                }

                if (staffUid > 0 && jobId > 0)
                {
                    LastMovedStaffUid = staffUid;
                    LastSelectedJobId = jobId;
                    if (SmartLearnEnabled)
                    {
                        UpsertStaff(staffUid, jobId, string.IsNullOrEmpty(LastSelectedJobName) ? $"Job#{jobId}" : LastSelectedJobName);
                    }
                }
            }
            catch { }
        }

        public static void UpsertStaff(int personUid, int jobId, string jobName)
        {
            CoreStaffMember existing = null;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].PersonUid == personUid) { existing = Roster[i]; break; }
            }
            if (existing != null)
            {
                existing.JobId = jobId;
                existing.JobName = jobName;
            }
            else
            {
                Roster.Add(new CoreStaffMember
                {
                    PersonUid = personUid,
                    JobId = jobId,
                    JobName = jobName,
                    Note = $"UID:{personUid}"
                });
            }
            SaveRoster();

            // Warn if 2+ core staff share the same unique role (e.g. Job=20 Assistant Manager),
            // which causes FM27 to sack the previous holder on Summon!
            int sameJobCount = 0;
            for (int i = 0; i < Roster.Count; i++)
                if (Roster[i].JobId == jobId) sameJobCount++;

            Status = sameJobCount > 1
                ? $"Registered UID {personUid} ({jobName})! WARN: {sameJobCount} staff share Job={jobId}!"
                : $"Registered UID {personUid} ({jobName}, job={jobId})!";
            Plugin.Logger?.LogInfo($"[CoreTeam] {Status}");
        }

        public static void RemoveStaffAt(int index)
        {
            if (index < 0 || index >= Roster.Count) return;
            var removed = Roster[index];
            Roster.RemoveAt(index);
            SaveRoster();
            Status = $"Removed UID {removed.PersonUid}.";
        }

        public static void EnqueueSummonAll(bool alsoMaxAndLock = false, bool fullMax = true)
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
            if (Roster.Count == 0)
            {
                Status = "Roster empty! Move staff with IGE first to learn.";
                return;
            }

            while (SummonQueue.TryDequeue(out _)) { }
            for (int i = 0; i < Roster.Count; i++)
            {
                SummonQueue.Enqueue(new SummonTask
                {
                    Member = Roster[i],
                    ThenMaxAndLock = alsoMaxAndLock,
                    FullMax = fullMax
                });
            }
            _summonedCount = 0;
            _summonTotal = Roster.Count;
            _nextSummonTime = 0f;
            _lastGuardedTeamUid = Plugin.CurrentTeamUid;
            Status = alsoMaxAndLock
                ? $"Summoning + Max/Locking {_summonTotal} staff -> Team {Plugin.CurrentTeamUid}..."
                : $"Summoning {_summonTotal} staff -> Team {Plugin.CurrentTeamUid}...";
            Plugin.Logger?.LogInfo($"[CoreTeam] {Status}");
        }

        public static void EnqueueMaxAndLockAll(bool fullMax = true)
        {
            if (Roster.Count == 0)
            {
                Status = "Roster empty!";
                return;
            }
            for (int i = 0; i < Roster.Count; i++)
            {
                var uid = Roster[i].PersonUid;
                StaffEditorService.EnqueueMakeover(uid, fullMax, msg => { Status = msg; });
            }
            Status = fullMax
                ? $"Queued FULL MAX (20/200/£0/10yr/Loyalty) for {Roster.Count} staff..."
                : $"Queued Contract/Loyalty Lock for {Roster.Count} staff...";
        }

        public static void Tick(float realtimeNow)
        {
            // 1. Drain Summon Queue
            if (Plugin.LiveInterop != null && realtimeNow >= _nextSummonTime && SummonQueue.TryDequeue(out var task))
            {
                _nextSummonTime = realtimeNow + 0.55f;
                var member = task.Member;

                Action doMoveAndMaybeMax = () =>
                {
                    try
                    {
                        var moveRef = FMProtocol.BuildIgeMovePersonRef(
                            Plugin.SessionGuid,
                            Plugin.HumanUid,
                            member.PersonUid,
                            Plugin.CurrentTeamUid);

                        var confirmPayload = FMProtocol.BuildMoveToTeamConfirmPayload(
                            moveRef,
                            Plugin.CurrentTeamUid,
                            member.JobId);

                        _suppressSmartLearn = true;
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxMoveToTeamConfirm,
                            moveRef,
                            FMProtocol.DynRef(confirmPayload));
                        _suppressSmartLearn = false;

                        _summonedCount++;
                        Status = SummonQueue.IsEmpty
                            ? $"Summoned all {_summonedCount} core staff OK!"
                            : $"Summoning {_summonedCount}/{_summonTotal}: UID {member.PersonUid}...";
                        Plugin.Logger?.LogInfo($"[CoreTeam] Summoned UID={member.PersonUid}, Job={member.JobId} -> Team={Plugin.CurrentTeamUid}");

                        if (task.ThenMaxAndLock)
                        {
                            // Wait 0.4s after move so new club contract exists before IGE edits it!
                            BindChannelClient.Delay(0.45f, () =>
                            {
                                StaffEditorService.EnqueueMakeover(member.PersonUid, task.FullMax, msg => { Status = msg; });
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        _suppressSmartLearn = false;
                        Plugin.Logger?.LogError($"[CoreTeam] Summon failed for UID {member.PersonUid}: {ex}");
                        Status = $"Summon err (UID {member.PersonUid}): {ex.Message}";
                    }
                };

                // Smart Duplicate-Summon Guard: if staff is ALREADY at our club, skip MoveToTeamConfirm
                // so FM27 never fires & re-hires them (which creates fake "sacked/terminated" news!).
                if (Plugin.CurrentClubUid > 0 && Plugin.LiveBindings != null)
                {
                    var pref = FMProtocol.BuildPersonRef(Plugin.SessionGuid, member.PersonUid);
                    BindChannelClient.ReadProp(pref, "Club", tv =>
                    {
                        var clubRef = FMProtocol.TryExtractInteropRef(tv);
                        int staffClubUid = 0;
                        if (clubRef != null) clubRef.TryGetValue(FMProtocol.KeyDref, out staffClubUid);

                        if (staffClubUid > 0 && staffClubUid == Plugin.CurrentClubUid)
                        {
                            _summonedCount++;
                            Plugin.Logger?.LogInfo($"[CoreTeam] UID {member.PersonUid} already at Club {Plugin.CurrentClubUid} -> skipped MoveToTeam!");
                            Status = $"UID {member.PersonUid} already in club (skip move).";
                            if (task.ThenMaxAndLock)
                                StaffEditorService.EnqueueMakeover(member.PersonUid, task.FullMax, msg => { Status = msg; });
                        }
                        else
                        {
                            doMoveAndMaybeMax();
                        }
                    }, 1.5f);
                }
                else
                {
                    doMoveAndMaybeMax();
                }
            }

            // 2. Auto-Guard: Follow on Club Switch + Weekly Anti-Poach Contract Check
            if (AutoGuardEnabled && Roster.Count > 0 && realtimeNow >= _nextGuardPollTime)
            {
                _nextGuardPollTime = realtimeNow + 4.0f;

                if (Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0 || Plugin.CurrentTeamUid <= 0) return;

                // Club Switch Detection: instantly bring entire Core Team to the new club & lock contracts!
                if (_lastGuardedTeamUid > 0 && Plugin.CurrentTeamUid != _lastGuardedTeamUid && SummonQueue.IsEmpty)
                {
                    Plugin.Logger?.LogInfo($"[CoreTeam] AutoGuard detected club change: {_lastGuardedTeamUid} -> {Plugin.CurrentTeamUid}! Summoning & locking all core staff.");
                    EnqueueSummonAll(alsoMaxAndLock: true, fullMax: false);
                    return;
                }
                if (_lastGuardedTeamUid == 0)
                {
                    _lastGuardedTeamUid = Plugin.CurrentTeamUid;
                }

                // Weekly Anti-Poach Guard: check each core staff member's club via Bindings; if poached, summon right back!
                if (TrainingManager.HasGameDate && SummonQueue.IsEmpty && !StaffEditorService.IsBusy)
                {
                    uint mondayPacked = TrainingManager.GetMondayOf(TrainingManager.LatestGameDate).m_packedDate;
                    if (mondayPacked != 0 && mondayPacked != _lastGuardMondayPacked)
                    {
                        _lastGuardMondayPacked = mondayPacked;
                        AntiPoachAttemptedThisWeek.Clear();
                        RunAntiPoachCheck();
                    }
                }
            }
        }

        private static void RunAntiPoachCheck()
        {
            if (Plugin.CurrentClubUid <= 0 || Plugin.LiveBindings == null) return;
            Plugin.Logger?.LogInfo($"[CoreTeam] AutoGuard weekly anti-poach check for {Roster.Count} staff (Club={Plugin.CurrentClubUid})...");

            for (int i = 0; i < Roster.Count; i++)
            {
                var member = Roster[i];
                if (AntiPoachAttemptedThisWeek.Contains(member.PersonUid)) continue;
                var pref = FMProtocol.BuildPersonRef(Plugin.SessionGuid, member.PersonUid);
                BindChannelClient.ReadProp(pref, "Club", tv =>
                {
                    if (tv == null) return; // Timeout/unknown prop: do NOT false-trigger rescue
                    var clubRef = FMProtocol.TryExtractInteropRef(tv);
                    int staffClubUid = 0;
                    if (clubRef != null) clubRef.TryGetValue(FMProtocol.KeyDref, out staffClubUid);

                    if (staffClubUid != Plugin.CurrentClubUid)
                    {
                        if (!AntiPoachAttemptedThisWeek.Add(member.PersonUid)) return;
                        Plugin.Logger?.LogWarning($"[CoreTeam] ANTI-POACH TRIGGERED! UID {member.PersonUid} is at club {staffClubUid} != {Plugin.CurrentClubUid}. Pulling back!");
                        SummonQueue.Enqueue(new SummonTask
                        {
                            Member = member,
                            ThenMaxAndLock = true,
                            FullMax = false
                        });
                        Status = $"Anti-Poach: rescued UID {member.PersonUid}!";
                    }
                }, 2.0f);
            }
        }
    }
}
