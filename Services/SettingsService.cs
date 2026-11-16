using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace MinasokoLauncher.Services
{
    public class WindowPlacement
    {
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Visible { get; set; } = true;
    }

    public class FavoriteItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        /// <summary>起動対象 (ファイル/フォルダパス、URL、shell:AppsFolder\... など)</summary>
        public string Target { get; set; }
        /// <summary>元の名前 (変更しない)</summary>
        public string OriginalName { get; set; }
        /// <summary>ユーザーが付けた表示名 (null なら元の名前を使用)</summary>
        public string CustomName { get; set; }
        /// <summary>ユーザーが設定したアイコン画像のパス (null ならシステムアイコン)</summary>
        public string CustomIconPath { get; set; }
    }

    public class AppSettings
    {
        public bool DarkMode { get; set; } = true;
        public string ThemeId { get; set; } = "greige";
        public string FontFamily { get; set; } = "Yu Gothic UI";
        public double FontSize { get; set; } = 13;
        public double Opacity { get; set; } = 0.92;
        public bool PinToDesktop { get; set; } = true;
        public bool FavoritesIconOnly { get; set; } = false;
        public double FavoritesIconSize { get; set; } = 40;
        public bool ShowFavorites { get; set; } = true;
        public bool ShowTasks { get; set; } = true;
        public bool ShowMonitor { get; set; } = true;
        /// <summary>レイアウトごとの各機能の幅の比率 (キー: レイアウト種別)</summary>
        public Dictionary<string, List<double>> SectionWeights { get; set; } = new Dictionary<string, List<double>>();
        public List<string> SavedKeywords { get; set; } = new List<string>();
        public List<FavoriteItem> Favorites { get; set; } = new List<FavoriteItem>();
        public Dictionary<string, WindowPlacement> Windows { get; set; } = new Dictionary<string, WindowPlacement>();
    }

    public static class SettingsService
    {
        public static string DataDir { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Minasoko-Launcher");
        public static string IconDir { get; } = Path.Combine(DataDir, "icons");
        private static string FilePath => Path.Combine(DataDir, "settings.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };
        private static DispatcherTimer _saveTimer;

        public static AppSettings Current { get; private set; } = new AppSettings();

        public static event Action Changed;

        /// <summary>旧名 (MyWidgetsApp) 時代のデータフォルダ</summary>
        private static string LegacyDataDir { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyWidgetsApp");

        public static void Load()
        {
            bool migrated = MigrateLegacyData();
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(IconDir);
                if (File.Exists(FilePath))
                {
                    var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                    if (loaded != null) Current = loaded;
                }
            }
            catch
            {
                // 壊れた設定ファイルは退避して既定値で起動
                try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
                Current = new AppSettings();
            }
            Current.SavedKeywords ??= new List<string>();
            Current.Favorites ??= new List<FavoriteItem>();
            Current.Windows ??= new Dictionary<string, WindowPlacement>();
            Current.SectionWeights ??= new Dictionary<string, List<double>>();

            if (migrated)
            {
                // 差し替えアイコンのパスを新しいフォルダに付け替える
                foreach (var f in Current.Favorites)
                    if (!string.IsNullOrEmpty(f.CustomIconPath) &&
                        f.CustomIconPath.StartsWith(LegacyDataDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        f.CustomIconPath = DataDir + f.CustomIconPath.Substring(LegacyDataDir.Length);
                SaveNow();
            }
        }

        /// <summary>
        /// 旧名のデータフォルダがあり、新しいフォルダがまだ無ければ中身をコピーして引き継ぐ。
        /// 旧フォルダは念のため残しておく。
        /// </summary>
        private static bool MigrateLegacyData()
        {
            try
            {
                if (Directory.Exists(DataDir) || !Directory.Exists(LegacyDataDir)) return false;
                foreach (var dir in Directory.GetDirectories(LegacyDataDir, "*", SearchOption.AllDirectories))
                    Directory.CreateDirectory(DataDir + dir.Substring(LegacyDataDir.Length));
                Directory.CreateDirectory(DataDir);
                foreach (var file in Directory.GetFiles(LegacyDataDir, "*", SearchOption.AllDirectories))
                    File.Copy(file, DataDir + file.Substring(LegacyDataDir.Length), false);
                return true;
            }
            catch { return false; }
        }

        /// <summary>設定変更を通知し、少し待ってから保存する。</summary>
        public static void NotifyChanged()
        {
            Changed?.Invoke();
            Save();
        }

        public static void Save()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveNow(); };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        public static void SaveNow()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOptions));
                File.Move(tmp, FilePath, true);
            }
            catch { }
        }

        public static WindowPlacement GetPlacement(string id)
        {
            if (!Current.Windows.TryGetValue(id, out var p))
            {
                p = new WindowPlacement();
                Current.Windows[id] = p;
            }
            return p;
        }
    }
}
