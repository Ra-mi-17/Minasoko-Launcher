using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace MinasokoLauncher.Services
{
    /// <summary>Windows ログオン時の自動起動 (HKCU\...\Run)</summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Minasoko-Launcher";

        private static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;

        public static bool IsEnabled
        {
            get
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                    return k?.GetValue(ValueName) is string v && v.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                    if (value) k.SetValue(ValueName, $"\"{ExePath}\"");
                    else k.DeleteValue(ValueName, false);
                }
                catch { }
            }
        }

        /// <summary>
        /// 自動起動がオンのまま新しいバージョンの exe を別の場所に置いて起動した場合、
        /// 登録先を今起動している exe に付け替える (古い exe が起動され続けないように)。
        /// </summary>
        public static void RefreshPath()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (k?.GetValue(ValueName) is string v && !string.IsNullOrEmpty(ExePath) &&
                    !v.Contains(ExePath, StringComparison.OrdinalIgnoreCase))
                    k.SetValue(ValueName, $"\"{ExePath}\"");
            }
            catch { }
        }

        /// <summary>旧名 (MyWidgetsApp) で自動起動が登録されていたら、新しい名前とこの exe で登録し直す</summary>
        public static void MigrateLegacy()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (k?.GetValue("MyWidgetsApp") == null) return;
                k.DeleteValue("MyWidgetsApp", false);
                k.SetValue(ValueName, $"\"{ExePath}\"");
            }
            catch { }
        }
    }
}
