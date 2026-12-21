using System;
using System.Collections.Generic;
using System.IO;

namespace MinasokoLauncher.Services
{
    /// <summary>%APPDATA%\Minasoko-Launcher\error.log への記録 (どのスレッドからでも呼べる)</summary>
    public static class Logger
    {
        private static readonly object Sync = new object();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private static string FilePath => Path.Combine(SettingsService.DataDir, "error.log");

        public static void Error(Exception ex) => Write(ex.ToString());

        public static void Info(string message) => Write(message);

        /// <summary>同じ key のメッセージは 1 回の起動につき 1 回だけ記録する (繰り返し起きる失敗でログが膨らまないように)</summary>
        public static void Once(string key, string message)
        {
            lock (Sync) if (!Logged.Add(key)) return;
            Write(message);
        }

        private static void Write(string text)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(SettingsService.DataDir);
                    File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
                }
            }
            catch { }
        }
    }
}
