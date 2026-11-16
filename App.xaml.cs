using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MinasokoLauncher.Services;
using MinasokoLauncher.Views;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace MinasokoLauncher
{
    public partial class App : Application
    {
        public static bool IsShuttingDown { get; private set; }

        /// <summary>ウィジェット定義: ID, 表示名, 既定サイズ</summary>
        private static readonly (string Id, string Name, double W, double H)[] WidgetDefs =
        {
            ("main", "Minasoko-Launcher", 1000, 580),
        };

        private readonly Dictionary<string, WidgetWindow> _windows = new Dictionary<string, WidgetWindow>();
        private Mutex _mutex;
        private Forms.NotifyIcon _tray;
        private SettingsWindow _settingsWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, "MinasokoLauncher_SingleInstance_8F3A", out bool created);
            if (!created)
            {
                MessageBox.Show("Minasoko-Launcher は既に起動しています。\nタスクトレイのアイコンから操作できます。", "Minasoko-Launcher");
                Shutdown();
                return;
            }

            base.OnStartup(e);
            DispatcherUnhandledException += (s, ex) => { LogError(ex.Exception); ex.Handled = true; };

            SettingsService.Load();
            StartupManager.MigrateLegacy();
            using (var g = Drawing.Graphics.FromHwnd(IntPtr.Zero)) IconHelper.DpiScale = g.DpiX / 96.0;
            ThemeManager.Apply();
            SettingsService.Changed += () =>
            {
                ThemeManager.Apply();
                foreach (var w in _windows.Values) w.ApplySettings();
                UpdateTrayIcon();
            };

            foreach (var def in WidgetDefs)
                if (SettingsService.GetPlacement(def.Id).Visible) ShowWidget(def.Id);

            CreateTray();
            if (e.Args.Contains("--settings")) OpenSettings();
        }

        /// <summary>予期しないエラーを %APPDATA%\Minasoko-Launcher\error.log に記録</summary>
        public static void LogError(Exception ex)
        {
            try
            {
                System.IO.Directory.CreateDirectory(SettingsService.DataDir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(SettingsService.DataDir, "error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}");
            }
            catch { }
        }

        // ---------------- widgets ----------------

        public void ShowWidget(string id)
        {
            var p = SettingsService.GetPlacement(id);
            p.Visible = true;
            if (_windows.TryGetValue(id, out var existing))
            {
                existing.Show();
                existing.SendToBottom();
                SettingsService.Save();
                return;
            }

            var def = WidgetDefs.First(d => d.Id == id);
            UIElementFactory(id, out var content);
            var win = new WidgetWindow(id, def.Name, content);
            if (!IsOnScreen(p, def.W, def.H)) PlaceDefault(id, p);
            win.Left = p.Left;
            win.Top = p.Top;
            win.Width = p.Width > 0 ? p.Width : def.W;
            win.Height = p.Height > 0 ? p.Height : def.H;
            win.Closed += (s, e) =>
            {
                (content as IWidget)?.Dispose();
                _windows.Remove(id);
                // エクスプローラー再起動などで外部から破棄された場合は作り直す
                if (!IsShuttingDown && !win.ClosedByUser)
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    t.Tick += (s2, e2) => { t.Stop(); if (!IsShuttingDown) ShowWidget(id); };
                    t.Start();
                }
            };
            _windows[id] = win;
            win.Show();
            SettingsService.Save();
        }

        public void HideWidget(string id)
        {
            SettingsService.GetPlacement(id).Visible = false;
            if (_windows.TryGetValue(id, out var w)) w.Hide();
            SettingsService.Save();
        }

        public bool IsWidgetVisible(string id) => _windows.TryGetValue(id, out var w) && w.IsVisible;

        public const string MainId = "main";

        public static IEnumerable<(string Id, string Name)> Widgets => WidgetDefs.Select(d => (d.Id, d.Name));

        private static void UIElementFactory(string id, out FrameworkElement content)
        {
            content = new DashboardView();
        }

        public void ResetPositions()
        {
            foreach (var def in WidgetDefs)
            {
                var p = SettingsService.GetPlacement(def.Id);
                p.Width = def.W;
                p.Height = def.H;
                PlaceDefault(def.Id, p);
                if (_windows.TryGetValue(def.Id, out var w))
                {
                    w.Left = p.Left; w.Top = p.Top; w.Width = p.Width; w.Height = p.Height;
                }
            }
            SettingsService.Save();
        }

        private static void PlaceDefault(string id, WindowPlacement p)
        {
            var wa = SystemParameters.WorkArea;
            double right = wa.Right - 20;
            foreach (var def in WidgetDefs)
            {
                double w = def.Id == id && p.Width > 0 ? p.Width : def.W;
                if (def.Id == id)
                {
                    p.Left = right - w;
                    p.Top = wa.Top + 20;
                    return;
                }
                right -= w + 14;
            }
        }

        private static bool IsOnScreen(WindowPlacement p, double w, double h)
        {
            if (double.IsNaN(p.Left) || double.IsNaN(p.Top)) return false;
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var r = new Rect(p.Left, p.Top, p.Width > 0 ? p.Width : w, p.Height > 0 ? p.Height : h);
            r.Intersect(vs);
            return !r.IsEmpty && r.Width > 60 && r.Height > 40;
        }

        // ---------------- settings ----------------

        public void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow();
                _settingsWindow.Closed += (s, e) => _settingsWindow = null;
                _settingsWindow.Show();
            }
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
        }

        public void ExitApp()
        {
            IsShuttingDown = true;
            foreach (var w in _windows.Values.ToList()) w.Close();
            SettingsService.SaveNow();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsShuttingDown = true;
            SettingsService.SaveNow();
            _tray?.Dispose();
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }

        // ---------------- tray ----------------

        private void CreateTray()
        {
            _tray = new Forms.NotifyIcon { Text = "Minasoko-Launcher", Visible = true };
            UpdateTrayIcon();
            var menu = new Forms.ContextMenuStrip();
            menu.Opening += (s, e) =>
            {
                menu.Items.Clear();
                menu.Items.Add("設定...", null, (s2, e2) => OpenSettings());
                menu.Items.Add(new Forms.ToolStripSeparator());
                var show = new Forms.ToolStripMenuItem("ウィンドウを表示") { Checked = IsWidgetVisible(MainId) };
                show.Click += (s2, e2) => { if (IsWidgetVisible(MainId)) HideWidget(MainId); else ShowWidget(MainId); };
                menu.Items.Add(show);
                menu.Items.Add("ウィンドウの位置とサイズをリセット", null, (s2, e2) => ResetPositions());
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("終了", null, (s2, e2) => ExitApp());
                e.Cancel = false;
            };
            menu.Items.Add("..."); // Opening を発火させるためのダミー
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => OpenSettings();
        }

        private void UpdateTrayIcon()
        {
            if (_tray == null) return;
            var p = ThemeManager.BuildPalette(ThemeManager.Find(SettingsService.Current.ThemeId), SettingsService.Current.DarkMode);
            var old = _tray.Icon;
            _tray.Icon = CreateIcon(p.Accent, p.Accent2);
            if (old != null) { NativeMethods.DestroyIcon(old.Handle); old.Dispose(); }
        }

        /// <summary>4つの角丸タイルのトレイアイコンを描画</summary>
        public static Drawing.Icon CreateIcon(System.Windows.Media.Color a, System.Windows.Media.Color b, int size = 32)
        {
            using var bmp = new Drawing.Bitmap(size, size);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var ca = Drawing.Color.FromArgb(a.R, a.G, a.B);
                var cb = Drawing.Color.FromArgb(b.R, b.G, b.B);
                float gap = size * 0.08f, cell = (size - gap * 3) / 2f;
                void Tile(float x, float y, Drawing.Color c)
                {
                    using var path = RoundRect(x, y, cell, cell, cell * 0.32f);
                    using var br = new Drawing.SolidBrush(c);
                    g.FillPath(br, path);
                }
                Tile(gap, gap, ca);
                Tile(gap * 2 + cell, gap, cb);
                Tile(gap, gap * 2 + cell, cb);
                Tile(gap * 2 + cell, gap * 2 + cell, ca);
            }
            return Drawing.Icon.FromHandle(bmp.GetHicon());
        }

        private static Drawing.Drawing2D.GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new Drawing.Drawing2D.GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
