using System;
using System.IO;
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

namespace FM27TrainingScheduler
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.april142521.fm27trainingscheduler";
        public const string PluginName = "FM27 Training Scheduler";
        public const string PluginVersion = "1.0.0";

        internal static ManualLogSource Logger;
        internal static Bindings LiveBindings;
        internal static GameInteropSubsystem LiveInterop;

        internal static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Sports Interactive", "Football Manager 27", "FM27TrainingScheduler");
        internal static readonly string LogDir = Path.Combine(DataDir, "logs");

        // Live session context sourced strictly from 3 persistent GameReference subscriptions
        internal static int SessionGuid = 0;
        internal static int HumanUid = 0;
        internal static int CurrentTeamUid = 0;
        internal static InteropReference LiveHumanRef;
        internal static InteropReference LiveFirstTeamRef;

        internal static bool HasGameDate = false;
        internal static GameDate LatestGameDate;
        internal static string LatestGameDateStr = "Detecting...";

        private static bool _gamePropsResolved = false;
        private static string _mgrPropName = "GameCurrentManager";
        private static string _teamPropName = "GameCurrentManagerClubTeam";
        private static string _datePropName = null;

        private static bool _gameSubsCreated = false;
        private static BindChannelClient.PinHandle _mgrPin;
        private static BindChannelClient.PinHandle _teamPin;
        private static BindChannelClient.PinHandle _datePin;

        private static float _nextSubsystemScan = 0f;
        private static float _nextSubRetry = 0f;

        public override void Load()
        {
            Logger = Log;
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(LogDir);

            SmartScheduleManager.LoadConfig();

            // Startup-only Harmony postfixes (each executes once at boot — zero per-frame hook overhead)
            var harmony = new Harmony(PluginGuid);
            try
            {
                var initMethod = AccessTools.Method(typeof(BindingSubsystem), nameof(BindingSubsystem.Initialise));
                if (initMethod != null)
                {
                    harmony.Patch(initMethod, postfix: new HarmonyMethod(typeof(StartupHooks), nameof(StartupHooks.OnBindingSubsystemInit)));
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"BindingSubsystem.Initialise patch skipped (will use GameSubsystems fallback): {ex.Message}");
            }

            try
            {
                var initMethod = AccessTools.Method(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.Initialise));
                if (initMethod != null)
                {
                    harmony.Patch(initMethod, postfix: new HarmonyMethod(typeof(StartupHooks), nameof(StartupHooks.OnGameInteropInit)));
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"GameInteropSubsystem.Initialise patch skipped (will use GameSubsystems fallback): {ex.Message}");
            }

            // Capture immediately if subsystems already initialized before plugin Load()
            TryAcquireSubsystems();

            try
            {
                ClassInjector.RegisterTypeInIl2Cpp<SchedulerHost>();
                ClassInjector.RegisterTypeInIl2Cpp<SchedulerOverlayGui>();

                var go = new GameObject("FM27TrainingSchedulerHost");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;

                var host = go.AddComponent<SchedulerHost>();
                var gui = go.AddComponent<SchedulerOverlayGui>();
                SchedulerHost.GuiComponent = gui;
                gui.enabled = SchedulerHost.Visible;

                Logger.LogInfo($"{PluginName} v{PluginVersion} loaded (F6 Sync, F9 Toggle UI).");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to initialize scheduler host/UI: {ex}");
            }
        }

        internal static void Tick(float now)
        {
            if ((LiveBindings == null || LiveInterop == null) && now >= _nextSubsystemScan)
            {
                _nextSubsystemScan = now + 1.0f;
                TryAcquireSubsystems();
            }

            if (LiveBindings != null && LiveInterop != null && !_gameSubsCreated && now >= _nextSubRetry)
            {
                _nextSubRetry = now + 1.0f;
                EnsureGameSubscriptions();
            }
        }

        internal static void TryAcquireSubsystems()
        {
            if (LiveBindings != null && LiveInterop != null) return;
            try
            {
                var list = GameSubsystems.s_subsystems;
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    var sub = list[i];
                    if (sub == null) continue;
                    if (LiveBindings == null)
                    {
                        var b = sub.TryCast<Bindings>();
                        if (b != null)
                        {
                            LiveBindings = b;
                            Logger?.LogInfo("[Init] Acquired Bindings via GameSubsystems fallback.");
                        }
                    }
                    if (LiveInterop == null)
                    {
                        var gi = sub.TryCast<GameInteropSubsystem>();
                        if (gi != null)
                        {
                            LiveInterop = gi;
                            Logger?.LogInfo("[Init] Acquired GameInteropSubsystem via GameSubsystems fallback.");
                        }
                    }
                    if (LiveBindings != null && LiveInterop != null) break;
                }
            }
            catch (Exception ex)
            {
                Logger?.LogWarning($"[Init] GameSubsystems scan err: {ex.Message}");
            }
        }

        private static GameReference GetGameReference()
        {
            try
            {
                var gr = GameReference.GetInstance();
                if (gr != null) return gr;
            }
            catch { }
            try
            {
                if (GameReference.Instance != null) return GameReference.Instance;
            }
            catch { }
            return null;
        }

        private static bool ResolveGameReferencePropsOnce()
        {
            if (_gamePropsResolved) return true;

            try
            {
                var props = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                GameReference.GetPropertiesInternal(props);
                if (props.Count == 0) return false;

                int bestDateScore = 0;
                string bestDateProp = null;

                for (int i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    string raw = p.ToString();
                    int colon = raw.IndexOf(':');
                    string cleanName = (colon > 0 ? raw.Substring(0, colon) : raw).Trim();
                    if (string.IsNullOrEmpty(cleanName)) continue;

                    var ctxs = new Il2CppSystem.Collections.Generic.List<ContextID>();
                    GameReference.GetContextsInternal(p.ID, ctxs);
                    if (ctxs.Count > 0) continue;

                    if (p.ID == FMProtocol.PropGameCurrentManager ||
                        string.Equals(cleanName, "GameCurrentManager", StringComparison.OrdinalIgnoreCase))
                    {
                        _mgrPropName = cleanName;
                    }
                    else if (p.ID == FMProtocol.PropGameCurrentManagerClubTeam ||
                             string.Equals(cleanName, "GameCurrentManagerClubTeam", StringComparison.OrdinalIgnoreCase))
                    {
                        _teamPropName = cleanName;
                    }

                    string pLow = cleanName.ToLowerInvariant();
                    int namePrio = 0;
                    if (pLow == "currentgamedate") namePrio = 6;
                    else if (pLow == "currentdate") namePrio = 5;
                    else if (pLow == "gamedate") namePrio = 4;
                    else if (pLow == "date") namePrio = 3;
                    else if (pLow == "currenttime" || pLow == "datetime" || pLow == "gamedatetime") namePrio = 2;
                    else if (pLow.Contains("date") &&
                             !pLow.Contains("earliest") && !pLow.Contains("latest") && !pLow.Contains("transfer") &&
                             !pLow.Contains("window") && !pLow.Contains("deadline") && !pLow.Contains("next") &&
                             !pLow.Contains("last") && !pLow.Contains("end") && !pLow.Contains("start") &&
                             !pLow.Contains("season") && !pLow.Contains("expiry") && !pLow.Contains("holiday") &&
                             !pLow.Contains("return") && !pLow.Contains("birth") && !pLow.Contains("save") &&
                             !pLow.Contains("match") && !pLow.Contains("fixture"))
                    {
                        namePrio = 1;
                    }

                    if (namePrio > 0)
                    {
                        var kind = GameReference.GetPropertyTypeInternal(p.ID);
                        string typeName = kind.Type != null ? kind.Type.Name : "";
                        int score = namePrio + (string.Equals(typeName, "GameDate", StringComparison.OrdinalIgnoreCase) ? 10 : 0);
                        if (score > bestDateScore)
                        {
                            bestDateScore = score;
                            bestDateProp = cleanName;
                        }
                    }
                }

                _datePropName = bestDateProp;
                _gamePropsResolved = true;
                Logger?.LogInfo($"[Init] GameReference props: mgr={_mgrPropName}, team={_teamPropName}, date={_datePropName ?? "<none>"}");
                return true;
            }
            catch (Exception ex)
            {
                Logger?.LogWarning($"[Init] GameReference introspection err: {ex.Message}");
                return false;
            }
        }

        private static void EnsureGameSubscriptions()
        {
            if (_gameSubsCreated || LiveBindings == null || LiveInterop == null) return;
            var gameRef = GetGameReference();
            if (gameRef == null) return;

            if (!ResolveGameReferencePropsOnce()) return;
            _gameSubsCreated = true;

            _mgrPin = BindChannelClient.OpenPersistent(gameRef, _mgrPropName, ApplyManagerValue);
            _teamPin = BindChannelClient.OpenPersistent(gameRef, _teamPropName, ApplyTeamValue);
            if (!string.IsNullOrEmpty(_datePropName))
                _datePin = BindChannelClient.OpenPersistent(gameRef, _datePropName, ApplyDateValue);
        }

        internal static void RefreshContextFromPins()
        {
            if (_mgrPin != null) ApplyManagerValue(_mgrPin.ReadCurrent());
            if (_teamPin != null) ApplyTeamValue(_teamPin.ReadCurrent());
            if (_datePin != null) ApplyDateValue(_datePin.ReadCurrent());
        }

        private static void ApplyManagerValue(TypedValue tv)
        {
            var r = FMProtocol.TryExtractInteropRef(tv);
            if (r == null)
            {
                if (HumanUid > 0)
                    ResetSessionContext();
                return;
            }
            LiveHumanRef = r;
            if (r.TryGetValue(FMProtocol.KeyGuid, out int g) && g > 0) SessionGuid = g;
            if (r.TryGetValue(FMProtocol.KeyDref, out int h) && h > 0) HumanUid = h;
        }

        private static void ApplyTeamValue(TypedValue tv)
        {
            var r = FMProtocol.TryExtractInteropRef(tv);
            if (r == null)
            {
                if (CurrentTeamUid > 0)
                    ResetSessionContext();
                return;
            }
            LiveFirstTeamRef = r;
            if (r.TryGetValue(FMProtocol.KeyGuid, out int g) && g > 0) SessionGuid = g;
            if (r.TryGetValue(FMProtocol.KeyDref, out int t) && t > 0) CurrentTeamUid = t;
        }

        private static void ApplyDateValue(TypedValue tv)
        {
            if (!FMProtocol.TryExtractGameDate(tv, out var gd)) return;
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

        private static void ResetSessionContext()
        {
            HumanUid = 0;
            CurrentTeamUid = 0;
            LiveHumanRef = null;
            LiveFirstTeamRef = null;
            HasGameDate = false;
            LatestGameDate = default;
            LatestGameDateStr = "Detecting...";
            SmartScheduleManager.ResetAutoBaseline();
        }

        public static GameDate GetMondayOf(GameDate gd)
        {
            var dt = GameDate.ToDateTime(gd);
            int dow = (int)dt.DayOfWeek;
            int diff = (dow - 1 + 7) % 7;
            var monday = dt.AddDays(-diff);
            // Strip time-of-day bits so m_packedDate stays invariant across the entire week
            return new GameDate(new Il2CppSystem.DateTime(monday.Year, monday.Month, monday.Day));
        }

        internal static bool IsSessionReady(out string err)
        {
            if (LiveInterop == null || LiveBindings == null)
            {
                err = "Subsystems not ready yet.";
                return false;
            }
            RefreshContextFromPins();
            if (SessionGuid <= 0 || HumanUid <= 0 || CurrentTeamUid <= 0)
            {
                err = "Wait: load a save first.";
                return false;
            }
            if (!HasGameDate)
            {
                err = "Game date not detected yet.";
                return false;
            }
            err = null;
            return true;
        }
    }

    internal static class StartupHooks
    {
        internal static void OnBindingSubsystemInit(BindingSubsystem __instance)
        {
            if (Plugin.LiveBindings == null && __instance != null)
            {
                Plugin.LiveBindings = __instance;
                Plugin.Logger?.LogInfo("[Init] Captured Bindings from BindingSubsystem.Initialise.");
            }
        }

        internal static void OnGameInteropInit(GameInteropSubsystem __instance)
        {
            if (Plugin.LiveInterop == null && __instance != null)
            {
                Plugin.LiveInterop = __instance;
                Plugin.Logger?.LogInfo("[Init] Captured GameInteropSubsystem from GameInteropSubsystem.Initialise.");
            }
        }
    }
}
