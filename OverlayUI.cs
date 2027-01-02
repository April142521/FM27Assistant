using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FM27TrainingScheduler
{
    /// <summary>
    /// Lightweight update host (no OnGUI). Polls hotkeys at 25Hz and runs Win32 mouse bridge only while visible.
    /// </summary>
    public class SchedulerHost : MonoBehaviour
    {
        public SchedulerHost(IntPtr ptr) : base(ptr) { }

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
        private const int VK_F6 = 0x75;
        private const int VK_F9 = 0x78;

        internal static SchedulerOverlayGui GuiComponent;
        internal static bool Visible = true;
        internal static Rect WinRect = new Rect(24f, 95f, 360f, 205f);
        internal static Vector2 MouseGuiPos = Vector2.zero;
        internal static bool ClickPending = false;
        internal static Vector2 ClickGuiPos = Vector2.zero;

        private uint _selfPid = 0;
        private bool _posInit = false;
        private bool _f6Was = false;
        private bool _f9Was = false;
        private bool _lmbWasDown = false;
        private bool _dragging = false;
        private Vector2 _dragOffset = Vector2.zero;
        private float _nextHotkeyPoll = 0f;

        private void Awake()
        {
            _selfPid = GetCurrentProcessId();
        }

        internal static void SetVisible(bool visible)
        {
            Visible = visible;
            ClickPending = false;
            if (GuiComponent != null)
                GuiComponent.enabled = visible;
        }

        private void UpdateWin32Mouse()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            GetWindowThreadProcessId(fg, out uint fgPid);
            if (_selfPid == 0) _selfPid = GetCurrentProcessId();
            if (fgPid != _selfPid)
            {
                _dragging = false;
                _lmbWasDown = false;
                return;
            }

            if (!GetCursorPos(out POINT pt)) return;
            if (!ScreenToClient(fg, ref pt)) return;
            if (!GetClientRect(fg, out RECT rc)) return;

            int cw = rc.Right - rc.Left;
            int ch = rc.Bottom - rc.Top;
            if (cw <= 0 || ch <= 0 || Screen.width <= 0 || Screen.height <= 0) return;

            float gx = pt.X * ((float)Screen.width / cw);
            float gy = pt.Y * ((float)Screen.height / ch);
            MouseGuiPos = new Vector2(gx, gy);

            bool lmbDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            bool justPressed = lmbDown && !_lmbWasDown;
            bool justReleased = !lmbDown && _lmbWasDown;
            _lmbWasDown = lmbDown;

            // Leave right-side 28px for the title-bar hide button
            var dragRect = new Rect(WinRect.x, WinRect.y, WinRect.width - 28f, 26f);
            if (justPressed && dragRect.Contains(MouseGuiPos))
            {
                _dragging = true;
                _dragOffset = MouseGuiPos - new Vector2(WinRect.x, WinRect.y);
            }
            else if (justReleased)
            {
                _dragging = false;
            }

            if (_dragging && lmbDown)
            {
                WinRect.x = Mathf.Clamp(MouseGuiPos.x - _dragOffset.x, 0f, Math.Max(0f, Screen.width - WinRect.width));
                WinRect.y = Mathf.Clamp(MouseGuiPos.y - _dragOffset.y, 0f, Math.Max(0f, Screen.height - WinRect.height));
            }
            else if (justPressed && WinRect.Contains(MouseGuiPos))
            {
                ClickPending = true;
                ClickGuiPos = MouseGuiPos;
            }
        }

        private void Update()
        {
            if (!_posInit && Screen.width > 400)
            {
                WinRect.x = Screen.width - WinRect.width - 24f;
                WinRect.y = 95f;
                _posInit = true;
            }

            float now = Time.realtimeSinceStartup;

            if (Visible)
            {
                UpdateWin32Mouse();
            }
            else
            {
                _dragging = false;
                _lmbWasDown = false;
            }

            if (now >= _nextHotkeyPoll)
            {
                _nextHotkeyPoll = now + 0.04f;

                bool f6 = (GetAsyncKeyState(VK_F6) & 0x8000) != 0;
                if (f6 && !_f6Was) SmartScheduleManager.RunScheduleSync(SmartScheduleManager.WeeksAhead);
                _f6Was = f6;

                bool f9 = (GetAsyncKeyState(VK_F9) & 0x8000) != 0;
                if (f9 && !_f9Was) SetVisible(!Visible);
                _f9Was = f9;
            }

            Plugin.Tick(now);
            BindChannelClient.Tick(now);
            SmartScheduleManager.Tick(now);
        }
    }

    /// <summary>
    /// Dedicated IMGUI renderer. Disabled whenever hidden so Unity invokes 0 OnGUI() calls per frame.
    /// </summary>
    public class SchedulerOverlayGui : MonoBehaviour
    {
        public SchedulerOverlayGui(IntPtr ptr) : base(ptr) { }

        private bool _loggedGuiErr = false;

        private bool HitButton(Rect r, string label, Color? baseColor = null)
        {
            bool hover = r.Contains(SchedulerHost.MouseGuiPos);
            Color prev = GUI.backgroundColor;
            if (baseColor.HasValue)
            {
                Color c = baseColor.Value;
                GUI.backgroundColor = hover
                    ? new Color(Mathf.Min(1f, c.r + 0.18f), Mathf.Min(1f, c.g + 0.18f), Mathf.Min(1f, c.b + 0.18f), 1f)
                    : c;
            }
            else if (hover)
            {
                GUI.backgroundColor = new Color(0.35f, 0.62f, 0.95f, 1f);
            }

            bool legacyClick = GUI.Button(r, label);
            GUI.backgroundColor = prev;

            bool win32Click = false;
            if (SchedulerHost.ClickPending && r.Contains(SchedulerHost.ClickGuiPos))
            {
                SchedulerHost.ClickPending = false;
                win32Click = true;
            }
            return legacyClick || win32Click;
        }

        private bool HitToggle(Rect r, bool current, string label)
        {
            bool hover = r.Contains(SchedulerHost.MouseGuiPos);
            Color prev = GUI.backgroundColor;
            if (hover) GUI.backgroundColor = new Color(0.35f, 0.62f, 0.95f, 1f);
            else if (current) GUI.backgroundColor = new Color(0.18f, 0.45f, 0.30f, 1f);
            string mark = current ? "[ON] " : "[OFF] ";
            bool legacyClick = GUI.Button(r, mark + label);
            GUI.backgroundColor = prev;

            bool win32Click = false;
            if (SchedulerHost.ClickPending && r.Contains(SchedulerHost.ClickGuiPos))
            {
                SchedulerHost.ClickPending = false;
                win32Click = true;
            }
            return (legacyClick || win32Click) ? !current : current;
        }

        private void OnGUI()
        {
            if (!SchedulerHost.Visible) return;
            try
            {
                Rect wr = SchedulerHost.WinRect;
                Color prevBg = GUI.backgroundColor;

                GUI.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 0.98f);
                GUI.Box(wr, "");
                GUI.Box(wr, "");

                GUI.backgroundColor = new Color(0.16f, 0.28f, 0.45f, 1f);
                GUI.Box(new Rect(wr.x, wr.y, wr.width, 26f), $"FM27 Training Scheduler v{Plugin.PluginVersion}  [Drag | F9]");
                GUI.backgroundColor = prevBg;

                if (HitButton(new Rect(wr.x + wr.width - 26f, wr.y + 3f, 23f, 20f), "X", new Color(0.55f, 0.20f, 0.20f, 1f)))
                {
                    SchedulerHost.SetVisible(false);
                    return;
                }

                float x = wr.x + 12f;
                float w = wr.width - 24f;
                float y = wr.y + 32f;

                string ready = (Plugin.LiveInterop != null && Plugin.CurrentTeamUid > 0) ? "READY" : "Waiting";
                GUI.Label(new Rect(x, y, w, 20f), $"{ready} | Team:{Plugin.CurrentTeamUid} | Date:{Plugin.LatestGameDateStr}");
                y += 24f;

                var green = new Color(0.18f, 0.58f, 0.32f, 1f);
                if (HitButton(new Rect(x, y, w, 38f), "SYNC SCHEDULES NOW (F6)", green))
                    SmartScheduleManager.RunScheduleSync(SmartScheduleManager.WeeksAhead);
                y += 44f;

                float bw = (w - 12f) / 3f;
                bool autoNow = HitToggle(new Rect(x, y, bw, 28f), SmartScheduleManager.AutoWeeklySync, "Auto Weekly");
                if (autoNow != SmartScheduleManager.AutoWeeklySync)
                {
                    SmartScheduleManager.AutoWeeklySync = autoNow;
                    SmartScheduleManager.SaveConfig();
                    SmartScheduleManager.Status = autoNow ? "Auto Weekly ON." : "Auto Weekly OFF.";
                }

                string wksLabel = $"Weeks: {SmartScheduleManager.WeeksAhead}";
                if (HitButton(new Rect(x + bw + 6f, y, bw, 28f), wksLabel))
                {
                    SmartScheduleManager.WeeksAhead = SmartScheduleManager.WeeksAhead == 8 ? 16 : 8;
                    SmartScheduleManager.SaveConfig();
                }

                bool youthNow = HitToggle(new Rect(x + (bw + 6f) * 2f, y, bw, 28f), SmartScheduleManager.IncludeYouthTeams, "U21/U18");
                if (youthNow != SmartScheduleManager.IncludeYouthTeams)
                {
                    SmartScheduleManager.IncludeYouthTeams = youthNow;
                    SmartScheduleManager.SaveConfig();
                }
                y += 34f;

                GUI.Label(new Rect(x, y, w, 22f), SmartScheduleManager.ScheduleMatchSummary);
                y += 24f;
                GUI.Label(new Rect(x, y, w, 38f), SmartScheduleManager.Status);

                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    SchedulerHost.ClickPending = false;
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
    }
}
