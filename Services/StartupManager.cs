using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace MyWidgetsApp.Services
{
    /// <summary>Windows ログオン時の自動起動 (HKCU\...\Run)</summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "MyWidgetsApp";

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
    }
}
