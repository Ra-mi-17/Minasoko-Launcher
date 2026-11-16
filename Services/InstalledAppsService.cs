using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MinasokoLauncher.Services
{
    public class InstalledApp
    {
        public string Name { get; set; }
        /// <summary>shell:AppsFolder\{AppID} 形式の起動パス</summary>
        public string Target { get; set; }
    }

    /// <summary>スタートメニューの「すべてのアプリ」(shell:AppsFolder) を列挙する。</summary>
    public static class InstalledAppsService
    {
        private static Task<List<InstalledApp>> _loading;

        public static Task<List<InstalledApp>> GetAppsAsync(bool refresh = false)
        {
            if (_loading == null || refresh || _loading.IsFaulted) _loading = LoadAsync();
            return _loading;
        }

        private static Task<List<InstalledApp>> LoadAsync()
        {
            var tcs = new TaskCompletionSource<List<InstalledApp>>();
            var thread = new Thread(() =>
            {
                try { tcs.SetResult(Enumerate()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            return tcs.Task;
        }

        private static List<InstalledApp> Enumerate()
        {
            var list = new List<InstalledApp>();
            try
            {
                var shellType = Type.GetTypeFromProgID("Shell.Application");
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name;
                    string path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    // ID が実ファイルのパスの場合はそのまま起動できる
                    bool isFile = Path.IsPathRooted(path) && (File.Exists(path) || Directory.Exists(path));
                    list.Add(new InstalledApp { Name = name, Target = isFile ? path : @"shell:AppsFolder\" + path });
                }
            }
            catch { }

            if (list.Count == 0) list.AddRange(EnumerateStartMenuShortcuts());

            return list
                .GroupBy(a => a.Name + "|" + a.Target, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>フォールバック: スタートメニューの .lnk を列挙</summary>
        private static IEnumerable<InstalledApp> EnumerateStartMenuShortcuts()
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            };
            foreach (var root in roots)
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).ToList(); }
                catch { continue; }
                foreach (var f in files)
                    yield return new InstalledApp { Name = Path.GetFileNameWithoutExtension(f), Target = f };
            }
        }
    }
}
