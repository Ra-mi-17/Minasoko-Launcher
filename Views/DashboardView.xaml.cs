using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    /// <summary>
    /// お気に入り・タスク管理・ハードウェアモニターを1つのウィンドウにまとめたビュー。
    /// ウィンドウ幅に応じて 横3列 / 上下2段 / 縦積み を自動で切り替える。
    /// 移動 / サイズ変更モード中は区切り線をドラッグして各機能の幅を変えられる。
    /// </summary>
    public partial class DashboardView : UserControl, IWidget
    {
        private class Section
        {
            public Border Border;
            public double MinWidth;
            /// <summary>横並び時の既定の幅の比率</summary>
            public double ColumnWeight;
            /// <summary>縦積み時の高さの比率</summary>
            public double RowWeight;
        }

        private const double Gap = 16;               // 区切り線の左右(上下)の余白
        private const double SplitterWidth = Gap * 2 + 1;
        private const double MinColumnWidth = 170;   // ドラッグで縮められる下限

        private readonly Section _fav, _tasks, _mon;
        private readonly List<GridSplitter> _splitters = new List<GridSplitter>();
        /// <summary>現在のレイアウトで幅を変えられる列 (保存用)</summary>
        private readonly List<ColumnDefinition> _resizableColumns = new List<ColumnDefinition>();
        private string _layoutKey;
        private bool _editing;

        public DashboardView()
        {
            InitializeComponent();
            _fav = new Section { Border = FavSection, MinWidth = 300, ColumnWeight = 1.25, RowWeight = 0.8 };
            _tasks = new Section { Border = TaskSection, MinWidth = 290, ColumnWeight = 1.1, RowWeight = 1.2 };
            _mon = new Section { Border = MonSection, MinWidth = 250, ColumnWeight = 0.95, RowWeight = 1.1 };
            SizeChanged += (s, e) => ArrangeSections();
            Loaded += (s, e) => ArrangeSections(force: true);
        }

        private List<Section> VisibleSections()
        {
            var s = SettingsService.Current;
            var list = new List<Section>();
            if (s.ShowFavorites) list.Add(_fav);
            if (s.ShowTasks) list.Add(_tasks);
            if (s.ShowMonitor) list.Add(_mon);
            return list;
        }

        private void ArrangeSections(bool force = false)
        {
            var visible = VisibleSections();
            double width = ActualWidth;
            double rowMin = visible.Sum(x => x.MinWidth) + SplitterWidth * Math.Max(0, visible.Count - 1);

            string mode;
            if (visible.Count <= 1 || width >= rowMin) mode = "row";
            else if (visible.Count == 3 && width >= _tasks.MinWidth + _mon.MinWidth + SplitterWidth) mode = "split";
            else mode = "stack";

            string key = mode + "|" + string.Join(",", visible.Select(v => v.Border.Name));
            if (!force && key == _layoutKey) return;
            _layoutKey = key;

            // いったんリセット
            var g = LayoutRoot;
            foreach (var sp in _splitters) g.Children.Remove(sp);
            _splitters.Clear();
            _resizableColumns.Clear();
            g.RowDefinitions.Clear();
            g.ColumnDefinitions.Clear();
            foreach (var sec in new[] { _fav, _tasks, _mon })
            {
                sec.Border.Visibility = visible.Contains(sec) ? Visibility.Visible : Visibility.Collapsed;
                sec.Border.BorderThickness = new Thickness(0);
                sec.Border.Padding = new Thickness(0);
                Grid.SetRow(sec.Border, 0);
                Grid.SetColumn(sec.Border, 0);
                Grid.SetRowSpan(sec.Border, 1);
                Grid.SetColumnSpan(sec.Border, 1);
            }
            AllHiddenHint.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            switch (mode)
            {
                case "row":
                {
                    // 横一列: [お気に入り | タスク | モニター]
                    var weights = LoadWeights(key, visible.Select(v => v.ColumnWeight).ToList());
                    for (int i = 0; i < visible.Count; i++)
                    {
                        if (i > 0) AddSplitter(g.ColumnDefinitions.Count, 0);
                        var col = AddResizableColumn(weights[i]);
                        Grid.SetColumn(visible[i].Border, g.ColumnDefinitions.IndexOf(col));
                    }
                    break;
                }

                case "split":
                {
                    // 上: お気に入り (横幅いっぱい) / 下: タスク | モニター
                    g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.75, GridUnitType.Star), MinHeight = 150 });
                    g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star) });
                    var weights = LoadWeights(key, new List<double> { _tasks.ColumnWeight, _mon.ColumnWeight });
                    AddResizableColumn(weights[0]);
                    AddSplitter(1, 1);
                    AddResizableColumn(weights[1]);

                    Grid.SetColumnSpan(_fav.Border, 3);
                    _fav.Border.BorderThickness = new Thickness(0, 0, 0, 1);
                    _fav.Border.Padding = new Thickness(0, 0, 0, Gap * 0.75);

                    Grid.SetRow(_tasks.Border, 1);
                    _tasks.Border.Padding = new Thickness(0, Gap * 0.75, 0, 0);

                    Grid.SetRow(_mon.Border, 1);
                    Grid.SetColumn(_mon.Border, 2);
                    _mon.Border.Padding = new Thickness(0, Gap * 0.75, 0, 0);
                    break;
                }

                default:
                    // 縦積み (幅はウィンドウいっぱい)
                    for (int i = 0; i < visible.Count; i++)
                    {
                        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(visible[i].RowWeight, GridUnitType.Star), MinHeight = 140 });
                        var b = visible[i].Border;
                        Grid.SetRow(b, i);
                        b.BorderThickness = new Thickness(0, i > 0 ? 1 : 0, 0, 0);
                        b.Padding = new Thickness(0, i > 0 ? Gap * 0.75 : 0, 0, i < visible.Count - 1 ? Gap * 0.75 : 0);
                    }
                    break;
            }
        }

        private ColumnDefinition AddResizableColumn(double weight)
        {
            var col = new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star), MinWidth = MinColumnWidth };
            LayoutRoot.ColumnDefinitions.Add(col);
            _resizableColumns.Add(col);
            return col;
        }

        private void AddSplitter(int column, int row)
        {
            LayoutRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SplitterWidth) });
            var sp = new GridSplitter
            {
                Style = (Style)Resources["SectionSplitter"],
                IsEnabled = _editing,
            };
            Grid.SetColumn(sp, column);
            Grid.SetRow(sp, row);
            sp.DragCompleted += Splitter_DragCompleted;
            LayoutRoot.Children.Add(sp);
            _splitters.Add(sp);
        }

        private static List<double> LoadWeights(string key, List<double> defaults)
        {
            if (SettingsService.Current.SectionWeights.TryGetValue(key, out var saved) &&
                saved != null && saved.Count == defaults.Count && saved.All(w => w > 0 && !double.IsNaN(w)))
                return saved;
            return defaults;
        }

        private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            // ドラッグ後の実際の幅を比率として保存 (ウィンドウサイズを変えても比率を維持)
            double total = _resizableColumns.Sum(c => c.ActualWidth);
            if (total <= 0 || _layoutKey == null) return;
            var weights = _resizableColumns.Select(c => Math.Round(c.ActualWidth / total * 3, 4)).ToList();
            for (int i = 0; i < _resizableColumns.Count; i++)
                _resizableColumns[i].Width = new GridLength(weights[i], GridUnitType.Star);
            SettingsService.Current.SectionWeights[_layoutKey] = weights;
            SettingsService.Save();
        }

        private void ResetWidths()
        {
            if (_layoutKey != null) SettingsService.Current.SectionWeights.Remove(_layoutKey);
            SettingsService.Save();
            ArrangeSections(force: true);
        }

        // ---------------- IWidget ----------------

        public IEnumerable<Control> GetMenuItems()
        {
            // 右クリックした場所の機能のメニューを先頭に出す
            IWidget target = Fav.IsMouseOver ? Fav : Tasks.IsMouseOver ? Tasks : Monitor.IsMouseOver ? Monitor : null;
            if (target != null)
            {
                bool any = false;
                foreach (var c in target.GetMenuItems()) { any = true; yield return c; }
                if (any) yield return new Separator();
            }

            var s = SettingsService.Current;
            yield return WidgetWindow.Item("表示: お気に入り", () => { s.ShowFavorites = !s.ShowFavorites; SettingsService.NotifyChanged(); }, s.ShowFavorites);
            yield return WidgetWindow.Item("表示: タスク管理", () => { s.ShowTasks = !s.ShowTasks; SettingsService.NotifyChanged(); }, s.ShowTasks);
            yield return WidgetWindow.Item("表示: ハードウェアモニター", () => { s.ShowMonitor = !s.ShowMonitor; SettingsService.NotifyChanged(); }, s.ShowMonitor);
            yield return WidgetWindow.Item("各機能の幅を元に戻す", ResetWidths,
                enabled: _layoutKey != null && s.SectionWeights.ContainsKey(_layoutKey));
        }

        public void OnEditModeChanged(bool editing)
        {
            _editing = editing;
            foreach (var sp in _splitters) sp.IsEnabled = editing;
        }

        public void OnSettingsChanged()
        {
            Fav.OnSettingsChanged();
            Tasks.OnSettingsChanged();
            Monitor.OnSettingsChanged();
            ArrangeSections();
        }

        public void OnDpiChanged() => Fav.ReloadIcons();

        public void Dispose()
        {
            Fav.Dispose();
            Tasks.Dispose();
            Monitor.Dispose();
        }
    }
}
