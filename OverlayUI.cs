using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace FM27Assistant
{
    public class OverlayBehaviour : MonoBehaviour
    {
        public OverlayBehaviour(IntPtr ptr) : base(ptr) { }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private const int VK_LBUTTON = 0x01;
        private const int VK_F5 = 0x74;
        private const int VK_F6 = 0x75;
        private const int VK_F7 = 0x76;
        private const int VK_F8 = 0x77;
        private const int VK_F9 = 0x78;
        private const int VK_F10 = 0x79;

        private uint _selfPid = 0;
        private bool _visible = true;
        private bool _f5Was, _f6Was, _f7Was, _f8Was, _f9Was, _f10Was;
        private bool _lmbWasDown = false;
        private bool _clickPending = false;
        private Vector2 _mouseGuiPos = Vector2.zero;
        private Vector2 _clickGuiPos = Vector2.zero;
        private bool _dragging = false;
        private Vector2 _dragOffset = Vector2.zero;

        private bool _posInit = false;
        private bool _loggedGuiErr = false;
        private int _activeTab = 0; // 0=Train, 1=Team, 2=Loan, 3=Match, 4=Tactic, 5=Dev

        private Rect _winRect = new Rect(24, 90, 475, 535);

        private void Awake()
        {
            _selfPid = GetCurrentProcessId();
        }

        private bool UpdateWin32Mouse()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            GetWindowThreadProcessId(fg, out uint fgPid);
            if (_selfPid == 0) _selfPid = GetCurrentProcessId();
            if (fgPid != _selfPid)
            {
                _dragging = false;
                _lmbWasDown = false;
                return false;
            }

            if (!GetCursorPos(out POINT pt)) return false;
            if (!ScreenToClient(fg, ref pt)) return false;
            if (!GetClientRect(fg, out RECT rc)) return false;

            int cw = rc.Right - rc.Left;
            int ch = rc.Bottom - rc.Top;
            if (cw <= 0 || ch <= 0 || Screen.width <= 0 || Screen.height <= 0) return false;

            float gx = pt.X * ((float)Screen.width / cw);
            float gy = pt.Y * ((float)Screen.height / ch);
            _mouseGuiPos = new Vector2(gx, gy);

            bool lmbDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            bool justPressed = lmbDown && !_lmbWasDown;
            bool justReleased = !lmbDown && _lmbWasDown;
            _lmbWasDown = lmbDown;

            if (_visible)
            {
                var headerRect = new Rect(_winRect.x, _winRect.y, _winRect.width, 26f);
                if (justPressed && headerRect.Contains(_mouseGuiPos))
                {
                    _dragging = true;
                    _dragOffset = _mouseGuiPos - new Vector2(_winRect.x, _winRect.y);
                }
                else if (justReleased)
                {
                    _dragging = false;
                }

                if (_dragging && lmbDown)
                {
                    _winRect.x = Mathf.Clamp(_mouseGuiPos.x - _dragOffset.x, 0, Math.Max(0, Screen.width - _winRect.width));
                    _winRect.y = Mathf.Clamp(_mouseGuiPos.y - _dragOffset.y, 0, Math.Max(0, Screen.height - _winRect.height));
                }
                else if (justPressed && _winRect.Contains(_mouseGuiPos))
                {
                    _clickPending = true;
                    _clickGuiPos = _mouseGuiPos;
                }
            }

            return true;
        }

        private void Update()
        {
            if (!_posInit && Screen.width > 450)
            {
                _winRect.x = Screen.width - _winRect.width - 24;
                _winRect.y = 95;
                _posInit = true;
            }

            UpdateWin32Mouse();

            bool f5 = (GetAsyncKeyState(VK_F5) & 0x8000) != 0;
            if (f5 && !_f5Was) MatchSkipManager.TriggerInstantResultSkip(null, null, "Hotkey-F5");
            _f5Was = f5;

            bool f6 = (GetAsyncKeyState(VK_F6) & 0x8000) != 0;
            if (f6 && !_f6Was)
            {
                if (SmartTrainingManager.SmartScheduleEnabled)
                    SmartTrainingManager.RunFullSmartSync(TrainingManager.AutoAheadWeeks, forceReapplySchedules: false);
                else
                    TrainingManager.EnqueueApplyWeeks(8, false);
            }
            _f6Was = f6;

            bool f7 = (GetAsyncKeyState(VK_F7) & 0x8000) != 0;
            if (f7 && !_f7Was) CoreTeamManager.EnqueueSummonAll(alsoMaxAndLock: true, fullMax: true);
            _f7Was = f7;

            bool f8 = (GetAsyncKeyState(VK_F8) & 0x8000) != 0;
            if (f8 && !_f8Was) Plugin.ToggleRecording();
            _f8Was = f8;

            bool f9 = (GetAsyncKeyState(VK_F9) & 0x8000) != 0;
            if (f9 && !_f9Was) _visible = !_visible;
            _f9Was = f9;

            bool f10 = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
            if (f10 && !_f10Was) Plugin.DumpLiveState("hotkey");
            _f10Was = f10;

            float now = Time.realtimeSinceStartup;
            Plugin.RefreshLiveContextFromBindings(now);
            BindChannelClient.Tick(now);
            TrainingManager.Tick(now);
            SmartTrainingManager.Tick(now);
            PlayerGrowthManager.Tick(now);
            CoreTeamManager.Tick(now);
            LoanManager.Tick(now);
            TacticManager.Tick(now);
        }

        private bool HitButton(Rect r, string label, Color? baseColor = null)
        {
            bool hover = r.Contains(_mouseGuiPos);
            Color prev = GUI.backgroundColor;
            if (baseColor.HasValue)
            {
                Color c = baseColor.Value;
                GUI.backgroundColor = hover ? new Color(Mathf.Min(1f, c.r + 0.18f), Mathf.Min(1f, c.g + 0.18f), Mathf.Min(1f, c.b + 0.18f), 1f) : c;
            }
            else if (hover)
            {
                GUI.backgroundColor = new Color(0.35f, 0.62f, 0.95f, 1f);
            }

            bool legacyClick = GUI.Button(r, label);
            GUI.backgroundColor = prev;

            bool win32Click = false;
            if (_clickPending && r.Contains(_clickGuiPos))
            {
                _clickPending = false;
                win32Click = true;
            }
            return legacyClick || win32Click;
        }

        private bool HitToggle(Rect r, bool current, string label)
        {
            bool hover = r.Contains(_mouseGuiPos);
            Color prev = GUI.backgroundColor;
            if (hover) GUI.backgroundColor = new Color(0.35f, 0.62f, 0.95f, 1f);
            else if (current) GUI.backgroundColor = new Color(0.18f, 0.45f, 0.30f, 1f);
            string mark = current ? "[ON]  " : "[OFF] ";
            bool legacyClick = GUI.Button(r, mark + label);
            GUI.backgroundColor = prev;

            bool win32Click = false;
            if (_clickPending && r.Contains(_clickGuiPos))
            {
                _clickPending = false;
                win32Click = true;
            }
            return (legacyClick || win32Click) ? !current : current;
        }

        private void OnGUI()
        {
            if (!_visible) return;
            try
            {
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 0.98f);
                GUI.Box(_winRect, "");
                GUI.Box(_winRect, "");
                GUI.Box(_winRect, "");

                GUI.backgroundColor = new Color(0.16f, 0.28f, 0.45f, 1f);
                GUI.Box(new Rect(_winRect.x, _winRect.y, _winRect.width, 26f), $"FM27 Assistant v{Plugin.PluginVersion}  [Drag | F9 Hide]");
                GUI.backgroundColor = prevBg;

                float x = _winRect.x + 12f;
                float w = _winRect.width - 24f;
                float y = _winRect.y + 32f;

                string ready = (Plugin.LiveInterop != null && Plugin.CurrentTeamUid > 0) ? "READY" : "Waiting";
                GUI.Label(new Rect(x, y, w, 20f), $"{ready} | Team:{Plugin.CurrentTeamUid} Club:{Plugin.CurrentClubUid} Mgr:{Plugin.HumanUid}");
                y += 20f;
                GUI.Label(new Rect(x, y, w, 20f), $"Date: {TrainingManager.LatestGameDateStr} | RPC:{BindChannelClient.ActiveCount}");
                y += 24f;

                // 6 Tabs
                float tw = (w - 20f) / 6f;
                DrawTabBtn(new Rect(x, y, tw, 28f), "1.Train", 0);
                DrawTabBtn(new Rect(x + (tw + 4f), y, tw, 28f), "2.Team", 1);
                DrawTabBtn(new Rect(x + (tw + 4f) * 2f, y, tw, 28f), "3.Loan", 2);
                DrawTabBtn(new Rect(x + (tw + 4f) * 3f, y, tw, 28f), "4.Match", 3);
                DrawTabBtn(new Rect(x + (tw + 4f) * 4f, y, tw, 28f), "5.Tactic", 4);
                DrawTabBtn(new Rect(x + (tw + 4f) * 5f, y, tw, 28f), "6.Dev", 5);
                y += 36f;

                if (_activeTab == 0) DrawTrainingTab(x, y, w);
                else if (_activeTab == 1) DrawCoreTeamTab(x, y, w);
                else if (_activeTab == 2) DrawLoanTab(x, y, w);
                else if (_activeTab == 3) DrawMatchSkipTab(x, y, w);
                else if (_activeTab == 4) DrawTacticTab(x, y, w);
                else DrawSpyTab(x, y, w);

                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    _clickPending = false;
                }
            }
            catch (Exception ex)
            {
                if (!_loggedGuiErr)
                {
                    _loggedGuiErr = true;
                    Plugin.Logger?.LogError($"OnGUI error: {ex}");
                }
            }
        }

        private void DrawTabBtn(Rect r, string label, int tabIdx)
        {
            Color? col = _activeTab == tabIdx ? new Color(0.20f, 0.50f, 0.85f, 1f) : (Color?)null;
            if (HitButton(r, label, col))
                _activeTab = tabIdx;
        }

        private void DrawTrainingTab(float x, float y, float w)
        {
            float hw = (w - 8f) * 0.5f;
            var green = new Color(0.18f, 0.58f, 0.32f, 1f);
            var blue = new Color(0.18f, 0.48f, 0.78f, 1f);

            // --- Section 1: One-Click Meta Training Autopilot ---
            if (SmartTrainingManager.SmartScheduleEnabled)
            {
                if (HitButton(new Rect(x, y, w, 40f), "ONE-CLICK SMART TRAINING SYNC (F6)", green))
                    SmartTrainingManager.RunFullSmartSync(TrainingManager.AutoAheadWeeks, forceReapplySchedules: false);
                y += 46f;

                bool autoNow = HitToggle(new Rect(x, y, hw, 24f), TrainingManager.AutoMaintainEnabled, "Auto Weekly Sync");
                if (autoNow != TrainingManager.AutoMaintainEnabled)
                {
                    TrainingManager.AutoMaintainEnabled = autoNow;
                    TrainingManager.SaveConfig();
                    TrainingManager.Status = autoNow ? "Auto Weekly Sync ON!" : "Auto Weekly Sync OFF.";
                }

                bool youthOn = HitToggle(new Rect(x + hw + 8f, y, hw, 24f), SmartTrainingManager.IncludeYouthTeams, "Include U21/U18");
                if (youthOn != SmartTrainingManager.IncludeYouthTeams)
                {
                    SmartTrainingManager.IncludeYouthTeams = youthOn;
                    SmartTrainingManager.SaveConfig();
                }
                y += 28f;

                GUI.Label(new Rect(x, y, w, 20f), "5-Pat Schedules + 0/0/0/2x/2x Intensity + Spd/GK Focus");
                y += 20f;
                GUI.Label(new Rect(x, y, w, 20f), SmartTrainingManager.ScheduleMatchSummary);
                y += 20f;
                GUI.Label(new Rect(x, y, w, 22f), TrainingManager.Status);
                y += 22f;
                GUI.Label(new Rect(x, y, w, 24f), SmartTrainingManager.IndividualStatus);
                y += 28f;
            }
            else
            {
                GUI.Label(new Rect(x, y, w, 20f), $"Classic Rotation: [{TrainingManager.RotationText}] (Last:{TrainingManager.LastSeenScheduleId})");
                y += 22f;

                float qw = (w - 18f) * 0.25f;
                if (HitButton(new Rect(x, y, qw, 26f), "1,2"))
                {
                    TrainingManager.RotationText = "1,2";
                    TrainingManager.SaveConfig();
                }
                if (HitButton(new Rect(x + (qw + 6f), y, qw, 26f), "1..5"))
                {
                    TrainingManager.RotationText = "1,2,3,4,5";
                    TrainingManager.SaveConfig();
                }
                if (HitButton(new Rect(x + (qw + 6f) * 2f, y, qw, 26f), "+Last"))
                {
                    if (TrainingManager.LastSeenScheduleId > 0)
                    {
                        TrainingManager.RotationText = string.Join(",", TrainingManager.ParseRotationIds()) + "," + TrainingManager.LastSeenScheduleId;
                        TrainingManager.SaveConfig();
                    }
                    else TrainingManager.Status = "Apply 1 schedule manually first.";
                }
                if (HitButton(new Rect(x + (qw + 6f) * 3f, y, qw, 26f), "=Last"))
                {
                    if (TrainingManager.LastSeenScheduleId > 0)
                    {
                        TrainingManager.RotationText = TrainingManager.LastSeenScheduleId.ToString();
                        TrainingManager.SaveConfig();
                    }
                    else TrainingManager.Status = "Apply 1 schedule manually first.";
                }
                y += 32f;

                if (HitButton(new Rect(x, y, hw, 32f), "Apply 8 Wks (F6)", green))
                    TrainingManager.EnqueueApplyWeeks(8, false);
                if (HitButton(new Rect(x + hw + 8f, y, hw, 32f), "Apply 52 Wks (1 Yr)", green))
                    TrainingManager.EnqueueApplyWeeks(52, false);
                y += 38f;

                bool autoNow = HitToggle(new Rect(x, y, w, 24f), TrainingManager.AutoMaintainEnabled, "Auto Weekly Maintain");
                if (autoNow != TrainingManager.AutoMaintainEnabled)
                {
                    TrainingManager.AutoMaintainEnabled = autoNow;
                    TrainingManager.SaveConfig();
                }
                y += 28f;

                GUI.Label(new Rect(x, y, w, 30f), TrainingManager.Status);
                y += 34f;
            }

            // --- Section 2: First-Team 2x CA Growth (IGE) ---
            GUI.Label(new Rect(x, y, w, 20f), "---- First-Team 2x CA Growth (IGE) ----");
            y += 22f;

            bool caOn = HitToggle(new Rect(x, y, hw, 24f), PlayerGrowthManager.Enabled, "2x CA Growth");
            if (caOn != PlayerGrowthManager.Enabled)
            {
                PlayerGrowthManager.Enabled = caOn;
                PlayerGrowthManager.SaveConfig();
                PlayerGrowthManager.Status = caOn ? "2x CA Growth ON! Syncing 1st team..." : "2x CA Growth OFF.";
                if (caOn) PlayerGrowthManager.StartScan(manual: true);
            }

            bool exclLoan = HitToggle(new Rect(x + hw + 8f, y, hw, 24f), PlayerGrowthManager.ExcludeLoans, "Exclude Loans");
            if (exclLoan != PlayerGrowthManager.ExcludeLoans)
            {
                PlayerGrowthManager.ExcludeLoans = exclLoan;
                PlayerGrowthManager.SaveConfig();
                if (PlayerGrowthManager.Enabled) PlayerGrowthManager.StartScan(manual: true);
            }
            y += 28f;

            if (HitButton(new Rect(x, y, w, 28f), "Sync 1st-Team CA Now (Auto Weekly)", blue))
                PlayerGrowthManager.StartScan(manual: true);
            y += 32f;

            GUI.Label(new Rect(x, y, w, 40f), PlayerGrowthManager.Status);
            y += 44f;

            // --- Compact Footer Toggles ---
            bool alignPos = HitToggle(new Rect(x, y, hw, 22f), SmartTrainingManager.AlignPositionWithTactic, "Align Tactic Pos");
            if (alignPos != SmartTrainingManager.AlignPositionWithTactic)
            {
                SmartTrainingManager.AlignPositionWithTactic = alignPos;
                SmartTrainingManager.SaveConfig();
            }

            bool classicMode = HitToggle(new Rect(x + hw + 8f, y, hw, 22f), !SmartTrainingManager.SmartScheduleEnabled, "Classic ID Mode");
            if (classicMode == SmartTrainingManager.SmartScheduleEnabled)
            {
                SmartTrainingManager.SmartScheduleEnabled = !classicMode;
                SmartTrainingManager.SaveConfig();
            }
        }

        private void DrawCoreTeamTab(float x, float y, float w)
        {
            float hw = (w - 8f) * 0.5f;

            bool sl = HitToggle(new Rect(x, y, hw, 26f), CoreTeamManager.SmartLearnEnabled, "Smart Learn");
            if (sl != CoreTeamManager.SmartLearnEnabled) { CoreTeamManager.SmartLearnEnabled = sl; CoreTeamManager.SaveConfig(); }

            bool ag = HitToggle(new Rect(x + hw + 8f, y, hw, 26f), CoreTeamManager.AutoGuardEnabled, "Auto-Guard");
            if (ag != CoreTeamManager.AutoGuardEnabled)
            {
                CoreTeamManager.AutoGuardEnabled = ag;
                CoreTeamManager.SaveConfig();
                CoreTeamManager.Status = ag ? "Auto-Guard ON (Follow club + Anti-Poach)!" : "Auto-Guard OFF.";
            }
            y += 32f;

            var orange = new Color(0.80f, 0.44f, 0.14f, 1f);
            if (HitButton(new Rect(x, y, w, 34f), $"SUMMON + MAX & LOCK ALL ({CoreTeamManager.Roster.Count}) [F7]", orange))
            {
                CoreTeamManager.EnqueueSummonAll(alsoMaxAndLock: true, fullMax: true);
            }
            y += 40f;

            var blue = new Color(0.20f, 0.45f, 0.72f, 1f);
            if (HitButton(new Rect(x, y, hw, 28f), "Summon Only", blue))
                CoreTeamManager.EnqueueSummonAll(alsoMaxAndLock: false, fullMax: false);

            var purple = new Color(0.55f, 0.25f, 0.68f, 1f);
            if (HitButton(new Rect(x + hw + 8f, y, hw, 28f), "Max & Lock Only", purple))
                CoreTeamManager.EnqueueMaxAndLockAll(fullMax: true);
            y += 34f;

            GUI.Label(new Rect(x, y, w, 20f), $"Registered Core Staff ({CoreTeamManager.Roster.Count}):");
            y += 22f;

            int showMax = Math.Min(CoreTeamManager.Roster.Count, 6);
            for (int i = 0; i < showMax; i++)
            {
                var m = CoreTeamManager.Roster[i];
                GUI.Label(new Rect(x, y, w - 58f, 22f), $"{i + 1}. UID {m.PersonUid} | Job={m.JobId} ({m.JobName})");
                if (HitButton(new Rect(x + w - 54f, y, 54f, 20f), "Del"))
                {
                    CoreTeamManager.RemoveStaffAt(i);
                    break;
                }
                y += 23f;
            }
            if (CoreTeamManager.Roster.Count > showMax)
            {
                GUI.Label(new Rect(x, y, w, 20f), $"...+{CoreTeamManager.Roster.Count - showMax} more in core_team.txt");
            }

            float bottomY = _winRect.y + _winRect.height - 76f;
            string st = StaffEditorService.IsBusy ? StaffEditorService.Status : CoreTeamManager.Status;
            GUI.Label(new Rect(x, bottomY, w, 66f), st);
        }

        private void DrawLoanTab(float x, float y, float w)
        {
            float hw = (w - 8f) * 0.5f;

            bool az = HitToggle(new Rect(x, y, w, 26f), LoanManager.AutoZeroTermsEnabled,
                "Auto-Zero Loan Terms (£0 fee & 0% wage on Loan tab)");
            if (az != LoanManager.AutoZeroTermsEnabled) { LoanManager.AutoZeroTermsEnabled = az; LoanManager.SaveConfig(); }
            y += 32f;

            bool aa = HitToggle(new Rect(x, y, hw, 26f), LoanManager.AutoApproveEnabled, "Auto-Approve");
            if (aa != LoanManager.AutoApproveEnabled) { LoanManager.AutoApproveEnabled = aa; LoanManager.SaveConfig(); }

            bool af = HitToggle(new Rect(x + hw + 8f, y, hw, 26f), LoanManager.AllowFringeIfOnlyOption, "Allow Fringe");
            if (af != LoanManager.AllowFringeIfOnlyOption) { LoanManager.AllowFringeIfOnlyOption = af; LoanManager.SaveConfig(); }
            y += 34f;

            var blue = new Color(0.20f, 0.48f, 0.75f, 1f);
            if (HitButton(new Rect(x, y, hw, 32f), "Zero Loan Terms Now", blue))
                LoanManager.ZeroCurrentLoanOfferTerms();

            if (HitButton(new Rect(x + hw + 8f, y, hw, 32f), "Scan Loan Offers", blue))
                LoanManager.ScanOpenLoanOffers();
            y += 38f;

            var green = new Color(0.18f, 0.58f, 0.32f, 1f);
            if (HitButton(new Rect(x, y, w, 34f), $"APPROVE BEST LOANS NOW ({LoanManager.LastScannedOffers.Count} found)", green))
                LoanManager.ApproveBestLoansNow();
            y += 40f;

            int show = Math.Min(LoanManager.LastScannedOffers.Count, 5);
            for (int i = 0; i < show; i++)
            {
                var o = LoanManager.LastScannedOffers[i];
                GUI.Label(new Rect(x, y, w, 22f), $"#{o.OfferIndex} P:{o.PlayerUid} [{o.Score}pt] {o.PlayingTime} {o.Duration}");
                y += 22f;
            }

            float bottomY = _winRect.y + _winRect.height - 64f;
            GUI.Label(new Rect(x, bottomY, w, 54f), LoanManager.Status);
        }

        private void DrawMatchSkipTab(float x, float y, float w)
        {
            bool sp = HitToggle(new Rect(x, y, w, 28f), MatchSkipManager.SpacebarAutoSkipEnabled,
                "Spacebar Auto-Skip Match (Instant Result on Pre-Match)");
            if (sp != MatchSkipManager.SpacebarAutoSkipEnabled)
            {
                MatchSkipManager.SpacebarAutoSkipEnabled = sp;
                MatchSkipManager.SaveConfig();
                MatchSkipManager.Status = sp ? "Spacebar Auto-Skip ON!" : "Spacebar Auto-Skip OFF (play manually).";
            }
            y += 34f;

            bool qp = HitToggle(new Rect(x, y, w, 28f), MatchSkipManager.AutoQuickPickEnabled,
                "Auto-QuickPick XI Before Skip (clears injuries/bans)");
            if (qp != MatchSkipManager.AutoQuickPickEnabled)
            {
                MatchSkipManager.AutoQuickPickEnabled = qp;
                MatchSkipManager.SaveConfig();
            }
            y += 34f;

            bool np = HitToggle(new Rect(x, y, w, 28f), MatchSkipManager.ForceNoMatchPlanEnabled,
                "Default/Force 'Do Not Use Match Plan' (-1)");
            if (np != MatchSkipManager.ForceNoMatchPlanEnabled)
            {
                MatchSkipManager.ForceNoMatchPlanEnabled = np;
                MatchSkipManager.SaveConfig();
            }
            y += 34f;

            bool prot = HitToggle(new Rect(x, y, w, 28f), TacticManager.PreserveEvolvedXiOnSkip,
                "Protect Evolved XI on Skip (replace injured/tired only)");
            if (prot != TacticManager.PreserveEvolvedXiOnSkip)
            {
                TacticManager.PreserveEvolvedXiOnSkip = prot;
                TacticManager.SaveConfig();
            }
            y += 38f;

            var green = new Color(0.18f, 0.58f, 0.32f, 1f);
            if (HitButton(new Rect(x, y, w, 36f), "SKIP MATCH NOW (No Match Plan) [F5]", green))
            {
                MatchSkipManager.TriggerInstantResultSkip(null, null, "Button");
            }
            y += 42f;

            bool preMatch = MatchSkipManager.IsOnPreMatchScreen(MatchSkipManager.LiveContinueManager);
            string planState = (TacticManager.ActiveSavedState != null && TacticManager.ActiveSavedState.TeamUid == Plugin.CurrentTeamUid)
                ? "Evolved XI Active" : "Standard QuickPick";
            GUI.Label(new Rect(x, y, w, 22f), $"Pre-Match: {(preMatch ? "YES" : "No")} | Skipped: {MatchSkipManager.MatchesSkippedCount} | {planState}");
            y += 22f;
            GUI.Label(new Rect(x, y, w, 22f), $"ContinueMgr: {(MatchSkipManager.LiveContinueManager != null ? "Linked" : "Waiting")} | TacticRef: {(MatchSkipManager.LatestTacticRef != null ? "OK" : "Auto")}");
            y += 26f;

            GUI.Label(new Rect(x, y, w, 66f), MatchSkipManager.Status);
        }

        private void DrawTacticTab(float x, float y, float w)
        {
            float hw = (w - 8f) * 0.5f;
            float tw = (w - 12f) / 3f;

            bool asym = HitToggle(new Rect(x, y, hw, 24f), TacticManager.AllowAsymmetric, "Allow Asymmetric");
            if (asym != TacticManager.AllowAsymmetric) { TacticManager.AllowAsymmetric = asym; TacticManager.SaveConfig(); }

            bool youth = HitToggle(new Rect(x + hw + 8f, y, hw, 24f), TacticManager.IncludeYouthAndReserves, "Youth U21/U18");
            if (youth != TacticManager.IncludeYouthAndReserves) { TacticManager.IncludeYouthAndReserves = youth; TacticManager.SaveConfig(); }
            y += 29f;

            bool prot = HitToggle(new Rect(x, y, tw, 24f), TacticManager.PreserveEvolvedXiOnSkip, "Protect XI");
            if (prot != TacticManager.PreserveEvolvedXiOnSkip) { TacticManager.PreserveEvolvedXiOnSkip = prot; TacticManager.SaveConfig(); }

            bool meta = HitToggle(new Rect(x + tw + 6f, y, tw, 24f), TacticManager.UseMetaEngine, "FM27 Meta");
            if (meta != TacticManager.UseMetaEngine) { TacticManager.UseMetaEngine = meta; TacticManager.SaveConfig(); }

            if (HitButton(new Rect(x + (tw + 6f) * 2f, y, tw, 24f), $"Slot: {TacticManager.TargetTacticSlot} (Click)"))
            {
                TacticManager.TargetTacticSlot = (TacticManager.TargetTacticSlot % 3) + 1;
                TacticManager.SaveConfig();
            }
            y += 30f;

            var blue = new Color(0.18f, 0.50f, 0.80f, 1f);
            float mainW = w - 92f;
            if (HitButton(new Rect(x, y, mainW, 34f), "EVOLVE BEST TACTICS (Free Dual-Phase)", blue))
                TacticManager.StartEvolve(reRollSeed: false);
            if (HitButton(new Rect(x + mainW + 6f, y, 86f, 34f), "Re-Roll"))
                TacticManager.StartEvolve(reRollSeed: true);
            y += 40f;

            var res = TacticManager.LastResult;
            if (res != null && res.TopCandidates != null && res.TopCandidates.Count > 0)
            {
                int count = Math.Min(3, res.TopCandidates.Count);
                for (int i = 0; i < count; i++)
                {
                    var c = res.TopCandidates[i];
                    Color? col = TacticManager.SelectedCandidateIndex == i ? new Color(0.22f, 0.56f, 0.34f, 1f) : (Color?)null;
                    if (HitButton(new Rect(x + (tw + 6f) * i, y, tw, 26f), $"#{c.Rank} ({c.TotalScore:F1})", col))
                        TacticManager.SelectedCandidateIndex = i;
                }
                y += 32f;

                var sel = TacticManager.GetSelectedCandidate();
                if (sel != null)
                {
                    var ipDef = TacticCore.FormationCatalog.Get(sel.IpFormation);
                    var oopDef = TacticCore.FormationCatalog.Get(sel.OopFormation);
                    GUI.Label(new Rect(x, y, w, 20f), $"IP: {ipDef?.DisplayName ?? sel.IpFormation.ToString()}  |  OOP: {oopDef?.DisplayName ?? sel.OopFormation.ToString()}");
                    y += 20f;
                    GUI.Label(new Rect(x, y, w, 20f), $"Stars: {sel.StarsOnPitch}/{sel.TotalTrackedStars} | Youth: {sel.YouthPromotedCount} | Fit: {sel.AvgStarterFitPct:F1}% | {(sel.UsedMetaEngine ? "Meta" : "Classic")} | {sel.Instructions.Mentality}");
                    y += 20f;

                    string tiLine1 = $"Def: {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.DefensiveLine))} / {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.PressingTrigger))} / {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.DefensiveTransition))}";
                    string tiLine2 = $"Atk: {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.PassingDirectness))} / {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.Tempo))} / {ShortOpt(sel.Instructions.Get(TacticCore.FmTeamInstruction.CrossingStyle))}";
                    GUI.Label(new Rect(x, y, w, 20f), tiLine1);
                    y += 19f;
                    GUI.Label(new Rect(x, y, w, 20f), tiLine2);
                    y += 21f;

                    string diag1 = sel.BenchedStars.Count > 0
                        ? $"Benched: #{sel.BenchedStars[0].IntrinsicRank} UID {sel.BenchedStars[0].PlayerUid} ({sel.BenchedStars[0].BestScore:F0}) - see report"
                        : "Benched: None (all top stars starting!)";
                    string diag2 = sel.RecruitmentGaps.Count > 0
                        ? $"Gap: {sel.RecruitmentGaps[0].ProfileSummary} ({sel.RecruitmentGaps[0].CurrentWeakestScore:F0})"
                        : "";
                    GUI.Label(new Rect(x, y, w, 20f), diag1);
                    y += 19f;
                    if (!string.IsNullOrEmpty(diag2))
                    {
                        GUI.Label(new Rect(x, y, w, 20f), diag2);
                        y += 21f;
                    }
                }
            }
            else
            {
                GUI.Label(new Rect(x, y, w, 60f), "No evolved tactics yet.\nClick EVOLVE BEST TACTICS to scan First Team + U21/U18\nand synthesize Top 3 winning dual-phase tactics.");
                y += 140f;
            }

            float actY = _winRect.y + _winRect.height - 104f;
            var orange = new Color(0.82f, 0.46f, 0.14f, 1f);
            if (HitButton(new Rect(x, actY, w - 118f, 34f), $"APPLY TO SLOT {TacticManager.TargetTacticSlot}", orange))
                TacticManager.ApplySelectedCandidate();
            if (HitButton(new Rect(x + w - 112f, actY, 112f, 34f), "Export Report"))
                TacticManager.ExportFullReport(silent: false);

            float stY = _winRect.y + _winRect.height - 64f;
            string st = SquadReader.IsBusy ? SquadReader.Status : (TacticWriter.IsBusy ? TacticWriter.Status : TacticManager.Status);
            GUI.Label(new Rect(x, stY, w, 56f), st);
        }

        private static string ShortOpt(TacticCore.FmTeamInstructionOption opt)
        {
            string s = opt.ToString();
            if (s.EndsWith("None") || s == "None") return "Std";
            return s
                .Replace("DefensiveLine", "")
                .Replace("PressingIntensity", "Press:")
                .Replace("DefenceTransition", "")
                .Replace("PassingStyle", "")
                .Replace("Crosses", "Cross");
        }

        private void DrawSpyTab(float x, float y, float w)
        {
            float hw = (w - 8f) * 0.5f;

            GUI.Label(new Rect(x, y, w, 20f), $"OpenCh:{Plugin.OpenChannelMap.Count} | Evt:{Plugin.CapturedEvents} Wr:{Plugin.CapturedWrites} Act:{Plugin.CapturedActions}");
            y += 24f;

            Color recCol = Plugin.Recording
                ? new Color(0.85f, 0.22f, 0.22f, 1f)
                : new Color(0.20f, 0.58f, 0.30f, 1f);
            string recLabel = Plugin.Recording ? "[STOP] Deep Record ON (F8)" : "[START] Deep Record (F8)";
            if (HitButton(new Rect(x, y, w, 32f), recLabel, recCol))
                Plugin.ToggleRecording();
            y += 38f;

            if (HitButton(new Rect(x, y, hw, 30f), "Dump: Squad/Tactic"))
            {
                Plugin.WriteSpyLine(">>> MARK + DUMP: SQUAD/TACTIC <<<");
                Plugin.DumpLiveState("tactic");
            }
            if (HitButton(new Rect(x + hw + 8f, y, hw, 30f), "Dump: Loan/Offer"))
            {
                Plugin.WriteSpyLine(">>> MARK + DUMP: LOAN <<<");
                Plugin.DumpLiveState("loan");
            }
            y += 36f;

            bool logOpen = HitToggle(new Rect(x, y, w, 26f), Plugin.LogOpenChannels, "Log OpenChannels (enable for protocol capture)");
            if (logOpen != Plugin.LogOpenChannels) Plugin.LogOpenChannels = logOpen;
            y += 32f;

            if (HitButton(new Rect(x, y, hw, 30f), "Dump All Ch (F10)"))
                Plugin.DumpLiveState("all");
            if (HitButton(new Rect(x + hw + 8f, y, hw, 30f), "Clear Spy Log"))
                Plugin.ClearSpyLog();
            y += 40f;

            GUI.Label(new Rect(x, y, w, 64f), Plugin.LastStatus);
        }
    }
}
