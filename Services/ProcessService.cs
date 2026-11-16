using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using static MinasokoLauncher.Services.NativeMethods;

namespace MinasokoLauncher.Services
{
    /// <summary>同じ実行ファイル名のプロセスをまとめたもの</summary>
    public class ProcessGroup
    {
        public string Name { get; set; }
        public string Title { get; set; }
        public string ExePath { get; set; }
        public string Description { get; set; }
        public System.Windows.Media.ImageSource Icon { get; set; }
        public int Count { get; set; }
        public long WorkingSet { get; set; }
        public bool IsApp { get; set; }
        public double MemoryPercent { get; set; }
        public List<int> Pids { get; set; } = new List<int>();
    }

    public class ProcessSnapshot
    {
        public List<ProcessGroup> Apps { get; set; } = new List<ProcessGroup>();
        public List<ProcessGroup> Background { get; set; } = new List<ProcessGroup>();
        public List<ProcessGroup> All { get; set; } = new List<ProcessGroup>();
    }

    public static class ProcessService
    {
        /// <summary>終了するとシステムが不安定になるため一覧から除外するプロセス</summary>
        private static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
            "lsaiso", "svchost", "fontdrvhost", "dwm", "Memory Compression", "Secure System", "explorer",
            "sihost", "ctfmon", "conhost", "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg",
            "LsaIso", "spoolsv", "WUDFHost", "dllhost", "taskhostw", "StartMenuExperienceHost",
            "ShellExperienceHost", "SearchHost", "TextInputHost", "RuntimeBroker",
        };

        private static readonly string SelfName = Process.GetCurrentProcess().ProcessName;

        public static ProcessSnapshot TakeSnapshot()
        {
            var windows = GetAppWindows();
            ulong totalPhys = HardwareMonitor.GetMemoryStatus().ullTotalPhys;
            if (totalPhys == 0) totalPhys = 1;

            var groups = new Dictionary<string, ProcessGroup>(StringComparer.OrdinalIgnoreCase);
            Process[] procs;
            try { procs = Process.GetProcesses(); } catch { return new ProcessSnapshot(); }

            foreach (var p in procs)
            {
                try
                {
                    string name = p.ProcessName;
                    if (Protected.Contains(name) || name.Equals(SelfName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!groups.TryGetValue(name, out var g))
                    {
                        g = new ProcessGroup { Name = name };
                        groups[name] = g;
                    }
                    g.Count++;
                    g.WorkingSet += p.WorkingSet64;
                    g.Pids.Add(p.Id);
                    if (windows.TryGetValue(p.Id, out var title))
                    {
                        g.IsApp = true;
                        if (string.IsNullOrEmpty(g.Title)) g.Title = title;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            foreach (var g in groups.Values)
                g.MemoryPercent = g.WorkingSet * 100.0 / totalPhys;
            foreach (var g in groups.Values.OrderByDescending(x => x.WorkingSet).Take(40)) FillInfo(g);

            var all = groups.Values.OrderByDescending(g => g.WorkingSet).ToList();
            return new ProcessSnapshot
            {
                All = all,
                Apps = all.Where(g => g.IsApp).Take(5).ToList(),
                Background = all.Where(g => !g.IsApp).Take(5).ToList(),
            };
        }

        /// <summary>タスク一覧でのアイコン表示サイズ (DIP)</summary>
        public const double IconSizeDip = 24;

        public static void ClearInfoCache() { lock (InfoCache) InfoCache.Clear(); }

        private static readonly Dictionary<string, (string Path, string Desc, System.Windows.Media.ImageSource Icon)> InfoCache =
            new Dictionary<string, (string, string, System.Windows.Media.ImageSource)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>実行ファイルのパス・説明・アイコンを取得 (プロセス名ごとにキャッシュ)</summary>
        public static void FillInfo(ProcessGroup g)
        {
            (string Path, string Desc, System.Windows.Media.ImageSource Icon) info;
            bool cached;
            lock (InfoCache) cached = InfoCache.TryGetValue(g.Name, out info);
            if (!cached)
            {
                string path = null;
                foreach (var pid in g.Pids)
                {
                    path = GetExePath(pid);
                    if (path != null) break;
                }
                string desc = null;
                System.Windows.Media.ImageSource icon = null;
                if (path != null)
                {
                    try { desc = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { }
                    icon = IconHelper.GetShellIconForDip(path, IconSizeDip);
                }
                info = (path, desc, icon);
                // パスが取れなかったもの (権限不足) も再試行しないようキャッシュ
                lock (InfoCache) InfoCache[g.Name] = info;
            }
            g.ExePath = info.Path;
            g.Description = info.Desc;
            g.Icon = info.Icon;
        }

        private static string GetExePath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>タスクバーに出るような可視トップレベルウィンドウを持つ PID → タイトル</summary>
        private static Dictionary<int, string> GetAppWindows()
        {
            var result = new Dictionary<int, string>();
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
                if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
                if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
                int len = GetWindowTextLength(hwnd);
                if (len == 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(hwnd, sb, sb.Capacity);
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (!result.ContainsKey((int)pid)) result[(int)pid] = sb.ToString();
                return true;
            }, IntPtr.Zero);
            return result;
        }

        /// <summary>グループ内のプロセスをすべて終了する。戻り値: 終了できなかった数</summary>
        public static int Kill(ProcessGroup group)
        {
            int failed = 0;
            foreach (var pid in group.Pids)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.ProcessName.Equals(group.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill();
                }
                catch (ArgumentException) { /* 既に終了済み */ }
                catch { failed++; }
            }
            return failed;
        }

        public static string FormatBytes(double bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (bytes >= 1024 && i < units.Length - 1) { bytes /= 1024; i++; }
            return i <= 1 ? $"{bytes:0} {units[i]}" : $"{bytes:0.0} {units[i]}";
        }
    }
}
