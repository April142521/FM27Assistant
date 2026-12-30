using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using FM.GamePlugin;
using FM.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;
using UnityEngine;

namespace FM27Assistant
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.april142521.fm27assistant";
        public const string PluginName = "FM27 Assistant";
        public const string PluginVersion = "0.8.1";

        internal static ManualLogSource Logger;
        internal static GameInteropSubsystem LiveInterop;
        internal static Bindings LiveBindings;

        internal static bool Recording = false;
        internal static bool LogOpenChannels = false;
        internal static int CapturedEvents = 0;
        internal static int CapturedWrites = 0;
        internal static int CapturedActions = 0;
        internal static string LastStatus = "Ready.";

        // Live session context auto-sniffed from FM27 channels/bindings
        internal static int SessionGuid = 0;
        internal static int HumanUid = 0;
        internal static int CurrentTeamUid = 0;
        internal static int CurrentClubUid = 0;
        private static bool _hasAuthoritativeTeamUid = false;

        private static float _nextCtxRefresh = 0f;
        internal static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Sports Interactive", "Football Manager 27", "FM27Assistant");
        internal static readonly string LogDir = Path.Combine(DataDir, "logs");
        internal static readonly string SpyLogPath = Path.Combine(LogDir, "spy_log_v4.txt");
        private static readonly object FileLock = new object();

        internal sealed class ChannelInfo
        {
            public Bindings.Key BindKey;
            public string RefName;
            public string PersistentId;
            public uint PropertyId;
            public string PropertyStr;
        }

        internal static readonly ConcurrentDictionary<ulong, ChannelInfo> OpenChannelMap =
            new ConcurrentDictionary<ulong, ChannelInfo>();

        public override void Load()
        {
            Logger = Log;
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(LogDir);

            TrainingManager.LoadConfig();
            SmartTrainingManager.LoadConfig();
            PlayerGrowthManager.LoadConfig();
            PlayerGrowthManager.LoadState();
            CoreTeamManager.LoadRoster();
            LoanManager.LoadConfig();
            MatchSkipManager.LoadConfig();
            TacticManager.LoadConfig();
            TacticManager.LoadSavedPlan();

            try
            {
                var harmony = new Harmony(PluginGuid);
                harmony.PatchAll(typeof(InteropHooks));
                harmony.PatchAll(typeof(ContinueHooks));
                Logger.LogInfo($"{PluginName} v{PluginVersion} loaded! Harmony hooks installed.");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to install Harmony hooks: {ex}");
            }

            try
            {
                ClassInjector.RegisterTypeInIl2Cpp<OverlayBehaviour>();
                var go = new GameObject("FM27AssistantOverlay");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.AddComponent<OverlayBehaviour>();
                Logger.LogInfo($"OverlayBehaviour v{PluginVersion} registered (F9 toggle).");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to initialize overlay: {ex}");
            }
        }

        internal static void RefreshLiveContextFromBindings(float now)
        {
            if (now < _nextCtxRefresh || LiveBindings == null) return;
            _nextCtxRefresh = now + (CurrentTeamUid > 0 ? 2.0f : 0.5f);

            try
            {
                foreach (var kv in OpenChannelMap)
                {
                    var ci = kv.Value;
                    if (ci.RefName.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (ci.PropertyId == FMProtocol.PropGameCurrentManager)
                        {
                            var bk = ci.BindKey;
                            if (LiveBindings.TryGetNode(ref bk, out var node) && node != null)
                            {
                                var r = FMProtocol.TryExtractInteropRef(node.Value);
                                if (r != null && r.TryGetValue(FMProtocol.KeyDref, out int h) && h > 0)
                                    HumanUid = h;
                            }
                        }
                        else if (ci.PropertyId == FMProtocol.PropGameCurrentManagerClubTeam)
                        {
                            var bk = ci.BindKey;
                            if (LiveBindings.TryGetNode(ref bk, out var node) && node != null)
                            {
                                var r = FMProtocol.TryExtractInteropRef(node.Value);
                                if (r != null && r.TryGetValue(FMProtocol.KeyDref, out int t) && t > 0)
                                {
                                    CurrentTeamUid = t;
                                    _hasAuthoritativeTeamUid = true;
                                }
                            }
                        }
                    }
                    else if (ci.RefName.StartsWith("TransferActivity:", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var pair in ci.PersistentId.Split(','))
                        {
                            var p = pair.Split(':');
                            if (p.Length == 2 && uint.TryParse(p[0], out uint k) && k == FMProtocol.KeyClub && int.TryParse(p[1], out int v) && v > 0)
                                CurrentClubUid = v;
                        }
                    }
                }
            }
            catch { }
        }

        internal static void SniffSessionFromRef(InteropReference r)
        {
            if (r == null) return;
            try
            {
                if (r.TryGetValue(FMProtocol.KeyGuid, out int g) && g > 0) SessionGuid = g;
                if (r.TryGetValue(FMProtocol.KeyHhum, out int h) && h > 0) HumanUid = h;
                else if (r.TryGetValue(FMProtocol.KeyPbpy, out int p) && p > 0) HumanUid = p;

                string rid = r.ID.ToString();
                if (rid.StartsWith("calendar:", StringComparison.OrdinalIgnoreCase) ||
                    rid.StartsWith("customtrainingschedule:", StringComparison.OrdinalIgnoreCase) ||
                    rid.StartsWith("teamtraining:", StringComparison.OrdinalIgnoreCase))
                {
                    // Never let opening a U21/U18 training channel overwrite authoritative First Team UID!
                    if (!_hasAuthoritativeTeamUid && CurrentTeamUid <= 0 &&
                        r.TryGetValue(FMProtocol.KeyTeam, out int t) && t > 0)
                        CurrentTeamUid = t;
                }
                else if (rid.StartsWith("igemoveperson:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_hasAuthoritativeTeamUid && CurrentTeamUid <= 0 &&
                        r.TryGetValue(FMProtocol.KeyIyrz, out int t) && t > 0)
                        CurrentTeamUid = t;
                }
                else if (rid.StartsWith("TransferActivity:", StringComparison.OrdinalIgnoreCase))
                {
                    if (r.TryGetValue(FMProtocol.KeyClub, out int c) && c > 0) CurrentClubUid = c;
                }
                else if (rid.StartsWith("TransferOfferClause:", StringComparison.OrdinalIgnoreCase))
                {
                    LoanManager.OnClauseChannelOpened(r);
                }
                else if (rid.StartsWith("TeamTactic:", StringComparison.OrdinalIgnoreCase))
                {
                    MatchSkipManager.ObserveTacticRef(r);
                }
            }
            catch { }
        }

        internal static void ToggleRecording()
        {
            Recording = !Recording;
            WriteSpyLine(Recording
                ? $"=== RECORDING STARTED (Guid={SessionGuid}, Hhum={HumanUid}, Team={CurrentTeamUid}, Club={CurrentClubUid}) ==="
                : "=== RECORDING STOPPED ===");
            LastStatus = Recording ? "Recording ON..." : "Recording stopped.";
        }

        internal static void WriteSpyLine(string line)
        {
            try
            {
                lock (FileLock)
                {
                    File.AppendAllText(SpyLogPath, $"[{System.DateTime.Now:HH:mm:ss.fff}] {line}\r\n", Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                Logger?.LogWarning($"WriteSpyLine error: {ex.Message}");
            }
        }

        internal static void ClearSpyLog()
        {
            try
            {
                lock (FileLock)
                {
                    File.WriteAllText(SpyLogPath, $"=== FM27Assistant v{PluginVersion} Spy Log {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} ===\r\n", Encoding.UTF8);
                }
                CapturedEvents = 0;
                CapturedWrites = 0;
                CapturedActions = 0;
                LastStatus = "Spy log cleared.";
            }
            catch (Exception ex)
            {
                LastStatus = "Clear failed: " + ex.Message;
            }
        }

        internal static void DumpLiveState(string tag)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"=== FM27 Live State Dump [{tag}] ({System.DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
                sb.AppendLine($"Session: Guid={SessionGuid}, Hhum={HumanUid}, Team={CurrentTeamUid}, Club={CurrentClubUid}, Date={TrainingManager.LatestGameDateStr}");
                sb.AppendLine($"LiveInterop={LiveInterop != null}, LiveBindings={LiveBindings != null}, OpenChannels={OpenChannelMap.Count}");
                sb.AppendLine();

                int dumped = 0;
                int limit = (tag == "tactic" || tag == "all") ? 2500 : 800;
                if (tag == "all")
                {
                    FMProtocol.DumpTrainingSchema(Path.Combine(LogDir, "training_schema.txt"));
                }
                foreach (var kv in OpenChannelMap)
                {
                    var ci = kv.Value;
                    string lower = (ci.RefName + " " + ci.PropertyStr).ToLowerInvariant();
                    bool interesting = tag == "all" ||
                        (tag == "tactic" && (
                            lower.Contains("squad") || lower.Contains("player") || lower.Contains("person") ||
                            lower.Contains("attr") || lower.Contains("pos") || lower.Contains("foot") ||
                            lower.Contains("tactic") || lower.Contains("form") || lower.Contains("role") ||
                            lower.Contains("inst") || lower.Contains("mental") || lower.Contains("team") ||
                            lower.Contains("club") || lower.Contains("inj") || lower.Contains("susp") ||
                            lower.Contains("cond") || lower.Contains("fit") || lower.Contains("fatig") ||
                            lower.Contains("select") || lower.Contains("pitch") || lower.Contains("lineup") ||
                            lower.Contains("phase") || lower.Contains("game"))) ||
                        (tag != "tactic" && (
                            lower.Contains("train") || lower.Contains("sched") || lower.Contains("calendar") ||
                            lower.Contains("editor") || lower.Contains("ige") || lower.Contains("move") ||
                            lower.Contains("offer") || lower.Contains("loan") || lower.Contains("transfer") ||
                            lower.Contains("staff") || lower.Contains("contract") || lower.Contains("favour") ||
                            lower.Contains("relat") || lower.Contains("job") || lower.Contains("game")));

                    if (!interesting) continue;

                    string valText = "<no-bindings>";
                    if (LiveBindings != null)
                    {
                        try
                        {
                            var bk = ci.BindKey;
                            if (LiveBindings.TryGetNode(ref bk, out var node) && node != null)
                                valText = FMProtocol.DescribeTypedValue(node.Value, 0);
                            else
                                valText = "<node-not-found>";
                        }
                        catch (Exception ex)
                        {
                            valText = $"<read-err:{ex.Message}>";
                        }
                    }

                    sb.AppendLine($"[{dumped}] {ci.RefName} [pid={ci.PersistentId}] :: {ci.PropertyStr} ({ci.PropertyId}) => {valText}");
                    if (++dumped >= limit) break;
                }

                string file = Path.Combine(LogDir, $"live_dump_{tag}_{System.DateTime.Now:HHmmss}.txt");
                File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
                LastStatus = $"Dumped {dumped} ch -> {Path.GetFileName(file)}";
                Logger.LogInfo($"Live state dumped ({dumped} channels) -> {file}");
            }
            catch (Exception ex)
            {
                LastStatus = "Dump err: " + ex.Message;
                Logger.LogError($"DumpLiveState error: {ex}");
            }
        }
    }

    internal static class InteropHooks
    {
        [HarmonyPatch(typeof(Bindings), nameof(Bindings.Update))]
        [HarmonyPrefix]
        private static void OnBindingsUpdate(Bindings __instance)
        {
            if (Plugin.LiveBindings == null) Plugin.LiveBindings = __instance;
        }

        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.OpenChannel))]
        [HarmonyPrefix]
        private static void OnOpenChannel(GameInteropSubsystem __instance, InteropReference reference, PropertyID identifier, Bindings.Key key)
        {
            if (Plugin.LiveInterop == null) Plugin.LiveInterop = __instance;
            Plugin.SniffSessionFromRef(reference);
            try
            {
                ulong k = Bindings.Key.op_Implicit(ref key);
                var info = new Plugin.ChannelInfo
                {
                    BindKey = key,
                    RefName = reference != null ? reference.ID.ToString() : "<null>",
                    PersistentId = FMProtocol.SafePid(reference),
                    PropertyId = identifier.ID,
                    PropertyStr = identifier.ToString()
                };
                Plugin.OpenChannelMap[k] = info;

                if (Plugin.Recording && Plugin.LogOpenChannels && identifier.ID != FMProtocol.PropIdleTime)
                {
                    Plugin.WriteSpyLine($"OPEN   key={k} | ref={info.RefName} [pid={info.PersistentId}] | prop={info.PropertyStr} ({info.PropertyId})");
                }

                // Default ActiveMatchPlanIndex dropdown to -1 ("Do Not Use Match Plan") whenever opened
                if (MatchSkipManager.ForceNoMatchPlanEnabled &&
                    info.PropertyStr.StartsWith("ActiveMatchPlanIndex", StringComparison.OrdinalIgnoreCase) &&
                    reference != null)
                {
                    BindChannelClient.WriteProp(reference, "ActiveMatchPlanIndex", FMProtocol.DynInt(-1));
                }
            }
            catch { }
        }

        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.CloseChannel))]
        [HarmonyPrefix]
        private static void OnCloseChannel(Bindings.Key key)
        {
            try
            {
                Plugin.OpenChannelMap.TryRemove(Bindings.Key.op_Implicit(ref key), out _);
            }
            catch { }
        }

        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.UpdateChannelData))]
        [HarmonyPrefix]
        private static void OnUpdateChannelData(GameInteropSubsystem __instance, Bindings.Key key, TypedValue data)
        {
            if (Plugin.LiveInterop == null) Plugin.LiveInterop = __instance;

            try
            {
                ulong k = Bindings.Key.op_Implicit(ref key);
                BindChannelClient.NotifyUpdateChannelSeen(k);
                if (Plugin.OpenChannelMap.TryGetValue(k, out var info))
                {
                    if (info.PropertyId == FMProtocol.PropSelectedJob)
                    {
                        var dummyRef = new IGEMovePersonReference();
                        foreach (var pair in info.PersistentId.Split(','))
                        {
                            var kv = pair.Split(':');
                            if (kv.Length == 2 && uint.TryParse(kv[0], out uint pidK) && int.TryParse(kv[1], out int pidV))
                                dummyRef.SetValue(pidK, pidV);
                        }
                        CoreTeamManager.OnSelectedJobWrite(dummyRef, data);
                    }
                    else if (info.PropertyId == FMProtocol.PropPropertyValue &&
                             info.RefName.StartsWith("editorfield:", StringComparison.OrdinalIgnoreCase))
                    {
                        PlayerGrowthManager.OnEditorFieldWrite(info.PersistentId, info.PropertyId, data);
                    }

                    if (!Plugin.Recording || info.PropertyId == FMProtocol.PropIdleTime) return;
                    string chDesc = $"{info.RefName} [pid={info.PersistentId}] :: {info.PropertyStr} ({info.PropertyId})";
                    string valDesc = FMProtocol.DescribeTypedValue(data);
                    Plugin.CapturedWrites++;
                    Plugin.WriteSpyLine($"WRITE  {chDesc} <= {valDesc}");
                }
                else if (Plugin.Recording)
                {
                    Plugin.CapturedWrites++;
                    Plugin.WriteSpyLine($"WRITE  <unknown key={k}> <= {FMProtocol.DescribeTypedValue(data)}");
                }
            }
            catch (Exception ex)
            {
                if (Plugin.Recording) Plugin.WriteSpyLine($"WRITE  <err:{ex.Message}>");
            }
        }

        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.SendEvent))]
        [HarmonyPrefix]
        private static void OnSendEvent(GameInteropSubsystem __instance, uint eventID, InteropReference objectTo, ref TypedValue data)
        {
            if (Plugin.LiveInterop == null) Plugin.LiveInterop = __instance;
            Plugin.SniffSessionFromRef(objectTo);

            try
            {
                if (eventID == (uint)InteropEventIDs.EventFmxConfirmTrainingSchedule)
                {
                    if (!SmartTrainingManager.IsBusy && !TrainingManager.IsQueueActive)
                        TrainingManager.OnManualScheduleEvent(data);
                }
                else if (eventID == (uint)InteropEventIDs.EventFmxMoveToTeam ||
                         eventID == (uint)InteropEventIDs.EventFmxMoveToTeamConfirm)
                {
                    CoreTeamManager.OnMoveToTeamEvent(objectTo, data);
                }
                else if (eventID == (uint)InteropEventIDs.EventFmxTransferOfferSelectOfferType)
                {
                    LoanManager.OnSelectOfferType(data);
                }
                else if (eventID == (uint)InteropEventIDs.EventFmxRequestInstantResult)
                {
                    MatchSkipManager.OnInstantResultEventObserved();
                    if (MatchSkipManager.ForceNoMatchPlanEnabled)
                    {
                        data = MatchSkipManager.BuildNoMatchPlanPayload();
                    }
                }
                else if (eventID == (uint)InteropEventIDs.EventFmxConfirmTeamSelection)
                {
                    MatchSkipManager.OnConfirmTeamSelectionObserved();
                }
            }
            catch { }

            if (!Plugin.Recording) return;

            try
            {
                string evtName = Enum.IsDefined(typeof(InteropEventIDs), eventID)
                    ? ((InteropEventIDs)eventID).ToString()
                    : $"Unknown({eventID})";
                string targetDesc = FMProtocol.DescribeRef(objectTo);
                string dataDesc = FMProtocol.DescribeTypedValue(data);
                Plugin.CapturedEvents++;
                Plugin.WriteSpyLine($"EVENT  {evtName} ({eventID}) -> {targetDesc} | data={dataDesc}");
            }
            catch (Exception ex)
            {
                Plugin.WriteSpyLine($"EVENT  id={eventID} <err:{ex.Message}>");
            }
        }

        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.TryGetActionHandler))]
        [HarmonyPrefix]
        private static void OnTryGetActionHandler(GameInteropSubsystem __instance, ActionID action)
        {
            if (Plugin.LiveInterop == null) Plugin.LiveInterop = __instance;
            if (!Plugin.Recording) return;

            try
            {
                Plugin.CapturedActions++;
                Plugin.WriteSpyLine($"ACTION {action} ({(uint)action})");
            }
            catch { }
        }
    }

    internal static class ContinueHooks
    {
        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.Activate))]
        [HarmonyPostfix]
        private static void OnActivate(ContinueManagerModule __instance)
        {
            MatchSkipManager.LiveContinueManager = __instance;
        }

        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.UpdateContinueState))]
        [HarmonyPostfix]
        private static void OnUpdateContinueState(ContinueManagerModule __instance)
        {
            if (MatchSkipManager.LiveContinueManager == null)
                MatchSkipManager.LiveContinueManager = __instance;
        }

        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.ProcessInstantResult))]
        [HarmonyPrefix]
        private static void OnProcessInstantResult(InstantResultEvent instantResultEvent)
        {
            if (instantResultEvent == null) return;
            try
            {
                if (instantResultEvent.TacticReference != null)
                    MatchSkipManager.LatestTacticRef = instantResultEvent.TacticReference;

                if (MatchSkipManager.ForceNoMatchPlanEnabled)
                {
                    instantResultEvent.DataToSend = MatchSkipManager.BuildNoMatchPlanPayload();
                }
            }
            catch { }
        }

        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.ProcessConfirmTeamSelection))]
        [HarmonyPrefix]
        private static bool OnProcessConfirmTeamSelection(ContinueManagerModule __instance, ConfirmTeamSelectionEvent confirmTeamSelectionEvent)
        {
            MatchSkipManager.LiveContinueManager = __instance;
            if (!MatchSkipManager.SpacebarAutoSkipEnabled || confirmTeamSelectionEvent == null)
                return true;

            try
            {
                if (confirmTeamSelectionEvent.UsingInstantResult || confirmTeamSelectionEvent.TeamSelectionCancelled)
                    return true;
                if (__instance.m_isProcessingInstantResult)
                    return true;

                if (MatchSkipManager.TriggerInstantResultSkip(__instance, confirmTeamSelectionEvent.TacticReference, "SubmitTeam"))
                    return false; // Intercept normal match entry -> run Instant Result instead!
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[ContinueHooks] OnProcessConfirmTeamSelection err: {ex.Message}");
            }
            return true;
        }

        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.ProcessCurrentContinueFlowState), new[] { typeof(ContinueGameEvent) })]
        [HarmonyPrefix]
        private static bool OnProcessContinueGame(ContinueManagerModule __instance, ContinueGameEvent evt)
        {
            MatchSkipManager.LiveContinueManager = __instance;
            if (!MatchSkipManager.SpacebarAutoSkipEnabled)
                return true;

            try
            {
                if (__instance.m_isProcessingInstantResult)
                    return true;

                if (MatchSkipManager.IsOnPreMatchScreen(__instance))
                {
                    if (MatchSkipManager.TriggerInstantResultSkip(__instance, null, "Spacebar"))
                        return false; // Spacebar on Pre-Match screen -> Instant Result (No Match Plan)!
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[ContinueHooks] OnProcessContinueGame err: {ex.Message}");
            }
            return true;
        }
    }
}
