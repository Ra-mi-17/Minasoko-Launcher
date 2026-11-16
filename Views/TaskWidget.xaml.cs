using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    public class ProcessRow : INotifyPropertyChanged
    {
        public ProcessGroup Group { get; private set; }
        public string Name { get; private set; }
        public System.Windows.Media.ImageSource Icon { get; private set; }
        public string Sub { get; private set; }
        public Visibility SubVisibility => string.IsNullOrEmpty(Sub) ? Visibility.Collapsed : Visibility.Visible;
        public string MemText { get; private set; }
        public string PercentText { get; private set; }
        public GridLength BarFill { get; private set; }
        public GridLength BarRest { get; private set; }

        public void Update(ProcessGroup g, double maxPercent)
        {
            Group = g;
            bool hasDesc = !string.IsNullOrEmpty(g.Description);
            Name = hasDesc ? g.Description : g.Name;
            Icon = g.Icon;
            var parts = new List<string>();
            if (hasDesc) parts.Add(g.Name + ".exe");
            if (!string.IsNullOrEmpty(g.Title) && !g.Title.Equals(Name, StringComparison.OrdinalIgnoreCase)) parts.Add(g.Title);
            if (g.Count > 1) parts.Add($"{g.Count} プロセス");
            Sub = string.Join("  ·  ", parts);
            MemText = ProcessService.FormatBytes(g.WorkingSet);
            PercentText = $"{g.MemoryPercent:0.0}%";
            double r = maxPercent > 0 ? Math.Clamp(g.MemoryPercent / maxPercent, 0.02, 1) : 0.02;
            BarFill = new GridLength(r, GridUnitType.Star);
            BarRest = new GridLength(1 - r + 0.0001, GridUnitType.Star);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class TaskWidget : UserControl, IWidget
    {
        private const int MaxKeywords = 10;

        private readonly ObservableCollection<ProcessRow> _apps = new ObservableCollection<ProcessRow>();
        private readonly ObservableCollection<ProcessRow> _bg = new ObservableCollection<ProcessRow>();
        private readonly ObservableCollection<ProcessRow> _search = new ObservableCollection<ProcessRow>();
        private readonly ObservableCollection<string> _keywords;
        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _toastTimer;
        private ProcessSnapshot _snapshot = new ProcessSnapshot();
        private bool _refreshing;

        public TaskWidget()
        {
            InitializeComponent();
            AppList.ItemsSource = _apps;
            BgList.ItemsSource = _bg;
            SearchList.ItemsSource = _search;
            _keywords = new ObservableCollection<string>(SettingsService.Current.SavedKeywords.Take(MaxKeywords));
            KeywordList.ItemsSource = _keywords;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += async (s, e) => await RefreshAsync();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };

            Loaded += async (s, e) => { _timer.Start(); await RefreshAsync(); };
        }

        private async Task RefreshAsync()
        {
            if (_refreshing) return;
            _refreshing = true;
            try
            {
                _snapshot = await Task.Run(ProcessService.TakeSnapshot);
                var mem = HardwareMonitor.GetMemoryStatus();
                MemSummary.Text = $"メモリ使用率 {mem.dwMemoryLoad}%";
                Render();
            }
            catch { }
            finally { _refreshing = false; }
        }

        private void Render()
        {
            string q = SearchBox.Text.Trim();
            if (q.Length == 0)
            {
                TopPanel.Visibility = Visibility.Visible;
                SearchPanel.Visibility = Visibility.Collapsed;
                double max = _snapshot.All.FirstOrDefault()?.MemoryPercent ?? 1;
                Sync(_apps, _snapshot.Apps, max);
                Sync(_bg, _snapshot.Background, max);
            }
            else
            {
                TopPanel.Visibility = Visibility.Collapsed;
                SearchPanel.Visibility = Visibility.Visible;
                var hits = _snapshot.All.Where(g =>
                    g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (g.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (g.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
                SearchHeader.Text = $"検索結果  ·  {hits.Count} 件";
                NoResult.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                Sync(_search, hits, hits.FirstOrDefault()?.MemoryPercent ?? 1);
            }
        }

        /// <summary>行オブジェクトを再利用して更新 (クリック中の行が消えないように)</summary>
        private static void Sync(ObservableCollection<ProcessRow> rows, List<ProcessGroup> groups, double max)
        {
            for (int i = 0; i < groups.Count; i++)
            {
                if (i >= rows.Count) rows.Add(new ProcessRow());
                rows[i].Update(groups[i], max);
            }
            while (rows.Count > groups.Count) rows.RemoveAt(rows.Count - 1);
        }

        private async void Kill_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not ProcessRow row || row.Group == null) return;
            var g = row.Group;
            int failed = await Task.Run(() => ProcessService.Kill(g));
            ShowToast(failed == 0
                ? $"「{g.Name}」を終了しました"
                : $"「{g.Name}」の一部 ({failed}) を終了できませんでした (権限不足の可能性があります)");
            await Task.Delay(300);
            await RefreshAsync();
        }

        private void ShowToast(string text)
        {
            ToastText.Text = text;
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ---------------- search & keywords ----------------

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Render();

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) SearchBox.Text = "";
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) SaveKeyword_Click(null, null);
        }

        private void SaveKeyword_Click(object sender, RoutedEventArgs e)
        {
            string q = SearchBox.Text.Trim();
            if (q.Length == 0) { ShowToast("検索欄にキーワードを入力してから ☆ を押してください"); return; }
            if (_keywords.Any(k => k.Equals(q, StringComparison.OrdinalIgnoreCase))) { ShowToast("このキーワードは保存済みです"); return; }
            if (_keywords.Count >= MaxKeywords) { ShowToast($"保存できるキーワードは {MaxKeywords} 個までです (× で削除できます)"); return; }
            _keywords.Add(q);
            SaveKeywords();
        }

        private void Keyword_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string k)
            {
                SearchBox.Text = SearchBox.Text == k ? "" : k; // 同じチップをもう一度押すと解除
                SearchBox.CaretIndex = SearchBox.Text.Length;
            }
        }

        private void KeywordRemove_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is string k)
            {
                _keywords.Remove(k);
                SaveKeywords();
            }
        }

        private void SaveKeywords()
        {
            SettingsService.Current.SavedKeywords = _keywords.ToList();
            SettingsService.Save();
        }

        public IEnumerable<Control> GetMenuItems()
        {
            yield return WidgetWindow.Item("今すぐ更新", async () => await RefreshAsync());
            yield return WidgetWindow.Item("保存キーワードをすべて削除", () => { _keywords.Clear(); SaveKeywords(); }, enabled: _keywords.Count > 0);
        }

        public void OnSettingsChanged() { }

        public void Dispose()
        {
            _timer.Stop();
            _toastTimer.Stop();
        }
    }
}
