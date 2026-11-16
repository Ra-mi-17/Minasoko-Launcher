using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using static MinasokoLauncher.Services.NativeMethods;

namespace MinasokoLauncher.Services
{
    /// <summary>
    /// ウィンドウをデスクトップの最背面 (デスクトップ画面のすぐ上) に固定する。
    /// ・Alt+Tab / タスクバーに出さない (ツールウィンドウ化)
    /// ・Zオーダー変更要求を「デスクトップのすぐ上」に書き換える
    /// ・デスクトップ (Progman) をオーナーにして Win+D でも隠れないようにする
    /// ・Win+D やデスクトップのクリックでデスクトップが前面に来たら、その上に戻る
    /// </summary>
    public sealed class DesktopPinner
    {
        private readonly Window _window;
        private readonly DispatcherTimer _watchdog;
        private IntPtr _hwnd;
        private bool _enabled;
        private IntPtr _hook;
        private WinEventDelegate _hookProc; // GC に回収されないよう保持

        public DesktopPinner(Window window)
        {
            _window = window;
            _window.SourceInitialized += OnSourceInitialized;
            _window.Closed += (s, e) => Unhook();
            _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _watchdog.Tick += (s, e) => { if (_enabled && !IsAboveDesktop()) SendToBottom(); };
        }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                _enabled = value;
                if (_hwnd == IntPtr.Zero) return;
                UpdateOwner();
                if (value) { SendToBottom(); _watchdog.Start(); }
                else _watchdog.Stop();
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(_window).Handle;
            var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
            ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));

            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            UpdateOwner();

            _hookProc = OnForegroundChanged;
            _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);

            if (_enabled) { SendToBottom(); _watchdog.Start(); }
        }

        private void Unhook()
        {
            _watchdog.Stop();
            if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        }

        private void UpdateOwner()
        {
            IntPtr owner = IntPtr.Zero;
            if (_enabled) owner = FindWindow("Progman", null);
            SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, owner);
        }

        /// <summary>デスクトップ (アイコンを表示しているトップレベルウィンドウ) のすぐ上へ移動</summary>
        public void SendToBottom()
        {
            if (_hwnd == IntPtr.Zero) return;
            SetWindowPos(_hwnd, InsertAfterTarget(), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        /// <summary>デスクトップのすぐ上に入るための hWndInsertAfter を求める</summary>
        private IntPtr InsertAfterTarget()
        {
            IntPtr desk = FindDesktopWindow();
            if (desk == IntPtr.Zero) return HWND_BOTTOM;
            // desk の 1つ上のウィンドウの「後ろ」に入れる = desk のすぐ上
            IntPtr above = GetWindow(desk, GW_HWNDPREV);
            while (above == _hwnd) above = GetWindow(above, GW_HWNDPREV);
            return above == IntPtr.Zero ? HWND_TOP : above;
        }

        /// <summary>自分がデスクトップより手前にあるか</summary>
        private bool IsAboveDesktop()
        {
            IntPtr desk = FindDesktopWindow();
            if (desk == IntPtr.Zero || _hwnd == IntPtr.Zero) return true;
            for (IntPtr h = GetWindow(_hwnd, GW_HWNDNEXT); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
                if (h == desk) return true;
            return false;
        }

        /// <summary>SHELLDLL_DefView (デスクトップアイコン) を持つトップレベルウィンドウ (Progman または WorkerW)</summary>
        private static IntPtr FindDesktopWindow()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return progman;
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found != IntPtr.Zero ? found : progman;
        }

        private void OnForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (!_enabled || hwnd == IntPtr.Zero) return;
            var sb = new StringBuilder(32);
            GetClassName(hwnd, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "WorkerW" || cls == "Progman")
            {
                // デスクトップの表示アニメーションが終わってから戻る
                SendToBottom();
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                t.Tick += (s, e) => { t.Stop(); SendToBottom(); };
                t.Start();
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_enabled) return IntPtr.Zero;

            if (msg == WM_WINDOWPOSCHANGING)
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = InsertAfterTarget();
                    Marshal.StructureToPtr(pos, lParam, false);
                }
            }
            else if (msg == WM_ACTIVATE)
            {
                // アクティブ化されても前面に出ない
                _window.Dispatcher.BeginInvoke(new Action(SendToBottom));
            }
            return IntPtr.Zero;
        }
    }
}
