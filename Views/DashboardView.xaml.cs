using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    /// <summary>
    /// お気に入り・タスク管理・ハードウェアモニターを1つのウィンドウにまとめたビュー。
    /// 配置は設定の Layout (ツリー) に従い、入れ子のグリッドとして組み立てる。
    /// 移動 / サイズ変更モード中は
    ///   ・区切り線をドラッグして幅・高さを変更
    ///   ・各機能の「配置を変更」つまみをドラッグして、別の機能の上下左右 (または中央 = 入れ替え) へ移動
    /// ができる。
    /// </summary>
    public partial class DashboardView : UserControl, IWidget
    {
        /// <summary>1つの機能を包む入れ物 (配置変更のつまみとドロップ先の表示を重ねる)</summary>
        private class SectionHost
        {
            public string Id;
            public string Name;
            public Grid Host;
            public Border Content;
            public Border Handle;
            public Border Drop;
            public TextBlock DropText;
        }

        /// <summary>組み立てた分割グリッド 1 つ分の情報 (区切り線ドラッグ後の比率保存用)</summary>
        private class SplitInfo
        {
            public LayoutNode Node;
            /// <summary>表示中の子ごとの行 / 列と、ツリー上の子の番号</summary>
            public List<(DefinitionBase Def, int Index)> Defs = new List<(DefinitionBase, int)>();
        }

        private const string SectionDragFormat = "MinasokoLauncher.Section";
        private const double ColumnGap = 16 * 2 + 1;  // 左右に並んだ機能の間 (余白 + 線)
        private const double RowGap = 12 * 2 + 1;     // 上下に並んだ機能の間
        private const double MinSectionWidth = 170;
        private const double MinSectionHeight = 120;
        /// <summary>この範囲 (比率) の内側にドロップしたら入れ替え</summary>
        private const double SwapZone = 0.3;

        private readonly Dictionary<string, SectionHost> _hosts = new Dictionary<string, SectionHost>();
        private readonly List<GridSplitter> _splitters = new List<GridSplitter>();
        private bool _editing;
        private string _visibleKey;

        private static AppSettings S => SettingsService.Current;

        public DashboardView()
        {
            InitializeComponent();

            // XAML で置いた 3 つの機能を、コードで組み立てる入れ物に移す
            LayoutRoot.Children.Clear();
            // つまみはタイトル行の空いている側に置く (タスク管理は右端にメモリ使用率があるので中央)
            AddHost(LayoutTree.Fav, "お気に入り", FavSection, HorizontalAlignment.Right);
            AddHost(LayoutTree.Tasks, "タスク管理", TaskSection, HorizontalAlignment.Center);
            AddHost(LayoutTree.Mon, "ハードウェアモニター", MonSection, HorizontalAlignment.Right);

            Loaded += (s, e) =>
            {
                EnsureLayout();
                Rebuild();
            };
        }

        private static bool IsShown(string id) => id switch
        {
            LayoutTree.Fav => S.ShowFavorites,
            LayoutTree.Tasks => S.ShowTasks,
            _ => S.ShowMonitor,
        };

        private static string VisibleKey() => string.Join(",", LayoutTree.AllSections.Where(IsShown));

        // ================= 配置ツリーの用意 =================

        /// <summary>
        /// 保存された配置が無い (旧バージョンからの更新直後など) ときは、旧バージョンの自動レイアウトと
        /// 同じ見た目になる配置を作る。旧バージョンで調整した幅の比率も引き継ぐ。
        /// </summary>
        private void EnsureLayout()
        {
            if (LayoutTree.IsValid(S.Layout)) return;
            double width = ActualWidth > 0 ? ActualWidth : Math.Max(0, SettingsService.GetPlacement(App.MainId).Width - 28);
            string mode = AutoMode(width);
            S.Layout = LayoutTree.Preset(mode, LegacyWeights(mode));
            SettingsService.Save();
        }

        /// <summary>旧バージョンと同じ判定: 幅に応じて 横3列 / 上下2段 / 縦積み</summary>
        private static string AutoMode(double width)
        {
            var mins = new Dictionary<string, double> { [LayoutTree.Fav] = 300, [LayoutTree.Tasks] = 290, [LayoutTree.Mon] = 250 };
            var visible = LayoutTree.AllSections.Where(IsShown).ToList();
            double rowMin = visible.Sum(v => mins[v]) + ColumnGap * Math.Max(0, visible.Count - 1);
            if (visible.Count <= 1 || width >= rowMin) return "row";
            if (visible.Count == 3 && width >= mins[LayoutTree.Tasks] + mins[LayoutTree.Mon] + ColumnGap) return "split";
            return "stack";
        }

        /// <summary>旧バージョンで保存された「各機能の幅」(3 機能すべて表示していた場合のみ)</summary>
        private static List<double> LegacyWeights(string mode)
        {
            if (!(S.ShowFavorites && S.ShowTasks && S.ShowMonitor)) return null;
            return S.SectionWeights.TryGetValue(mode + "|FavSection,TaskSection,MonSection", out var w) ? w : null;
        }

        // ================= 組み立て =================

        private void Rebuild()
        {
            _visibleKey = VisibleKey();
            foreach (var h in _hosts.Values)
                if (h.Host.Parent is Panel p) p.Children.Remove(h.Host);
            _splitters.Clear();
            LayoutRoot.Children.Clear();

            var root = S.Layout != null ? Build(S.Layout) : null;
            if (root != null) LayoutRoot.Children.Add(root);
            AllHiddenHint.Visibility = root == null ? Visibility.Visible : Visibility.Collapsed;
            UpdateHandles();
        }

        private FrameworkElement Build(LayoutNode node)
        {
            if (node.IsLeaf)
                return IsShown(node.Section) && _hosts.TryGetValue(node.Section, out var h) ? h.Host : null;

            var items = new List<(FrameworkElement El, LayoutNode Child, int Index)>();
            for (int i = 0; i < node.Children.Count; i++)
            {
                var el = Build(node.Children[i]);
                if (el != null) items.Add((el, node.Children[i], i));
            }
            if (items.Count == 0) return null;
            if (items.Count == 1) return items[0].El; // ほかが非表示なら分割は不要

            bool vertical = node.Vertical;
            var grid = new Grid();
            var info = new SplitInfo { Node = node };
            for (int k = 0; k < items.Count; k++)
            {
                if (k > 0) AddSplitter(grid, vertical, info);
                int pos = vertical ? grid.RowDefinitions.Count : grid.ColumnDefinitions.Count;
                var star = new GridLength(node.Weights[items[k].Index], GridUnitType.Star);
                DefinitionBase def;
                if (vertical)
                {
                    var rd = new RowDefinition { Height = star, MinHeight = MinHeightOf(items[k].Child) };
                    grid.RowDefinitions.Add(rd);
                    Grid.SetRow(items[k].El, pos);
                    def = rd;
                }
                else
                {
                    var cd = new ColumnDefinition { Width = star, MinWidth = MinWidthOf(items[k].Child) };
                    grid.ColumnDefinitions.Add(cd);
                    Grid.SetColumn(items[k].El, pos);
                    def = cd;
                }
                Grid.SetRow(items[k].El, vertical ? pos : 0);
                Grid.SetColumn(items[k].El, vertical ? 0 : pos);
                grid.Children.Add(items[k].El);
                info.Defs.Add((def, items[k].Index));
            }
            return grid;
        }

        private void AddSplitter(Grid grid, bool vertical, SplitInfo info)
        {
            var sp = new GridSplitter
            {
                Style = (Style)Resources[vertical ? "SectionSplitterV" : "SectionSplitterH"],
                IsEnabled = _editing,
            };
            if (vertical)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowGap) });
                Grid.SetRow(sp, grid.RowDefinitions.Count - 1);
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnGap) });
                Grid.SetColumn(sp, grid.ColumnDefinitions.Count - 1);
            }
            sp.DragCompleted += (s, e) => SaveWeights(info, vertical);
            grid.Children.Add(sp);
            _splitters.Add(sp);
        }

        /// <summary>この部分に必要な最小の幅 (表示中の機能だけで計算)</summary>
        private static double MinWidthOf(LayoutNode n)
        {
            if (n.IsLeaf) return MinSectionWidth;
            var mins = n.Children.Where(c => LayoutTree.HasVisible(c, IsShown)).Select(MinWidthOf).ToList();
            if (mins.Count == 0) return 0;
            return n.Vertical ? mins.Max() : mins.Sum() + ColumnGap * (mins.Count - 1);
        }

        private static double MinHeightOf(LayoutNode n)
        {
            if (n.IsLeaf) return MinSectionHeight;
            var mins = n.Children.Where(c => LayoutTree.HasVisible(c, IsShown)).Select(MinHeightOf).ToList();
            if (mins.Count == 0) return 0;
            return n.Vertical ? mins.Sum() + RowGap * (mins.Count - 1) : mins.Max();
        }

        /// <summary>区切り線をドラッグし終えたら、実際の大きさを比率として保存 (ウィンドウサイズを変えても比率を維持)</summary>
        private static void SaveWeights(SplitInfo info, bool vertical)
        {
            var sizes = info.Defs.Select(d => d.Def is ColumnDefinition c ? c.ActualWidth : ((RowDefinition)d.Def).ActualHeight).ToList();
            double total = sizes.Sum();
            if (total <= 0) return;
            // 非表示の機能の比率はそのまま残すため、表示中の機能の比率の合計を変えないように配分する
            double sum = info.Defs.Sum(d => info.Node.Weights[d.Index]);
            for (int k = 0; k < info.Defs.Count; k++)
            {
                double w = Math.Max(0.0001, Math.Round(sizes[k] / total * sum, 4));
                info.Node.Weights[info.Defs[k].Index] = w;
                var star = new GridLength(w, GridUnitType.Star);
                if (info.Defs[k].Def is ColumnDefinition cd) cd.Width = star;
                else ((RowDefinition)info.Defs[k].Def).Height = star;
            }
            SettingsService.Save();
        }

        private void ApplyLayout(LayoutNode layout)
        {
            S.Layout = layout;
            SettingsService.Save();
            Rebuild();
        }

        // ================= 機能の入れ物と、配置変更のドラッグ＆ドロップ =================

        private void AddHost(string id, string name, Border content, HorizontalAlignment handleAlignment)
        {
            var h = new SectionHost { Id = id, Name = name, Content = content };
            var grid = new Grid { AllowDrop = true, Background = Brushes.Transparent };
            grid.Children.Add(content);

            // ドロップ先の表示 (どこに入るかを半透明の四角で示す)
            h.DropText = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8),
            };
            h.DropText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            h.Drop = new Border
            {
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.5),
                Child = h.DropText,
            };
            h.Drop.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            h.Drop.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            grid.Children.Add(h.Drop);

            // 配置変更のつまみ (移動 / サイズ変更モード中だけ表示)
            var grip = new Path
            {
                Data = Geometry.Parse("M0,0 h2 v2 h-2z M4,0 h2 v2 h-2z M0,4 h2 v2 h-2z M4,4 h2 v2 h-2z M0,8 h2 v2 h-2z M4,8 h2 v2 h-2z"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            grip.SetResourceReference(Shape.FillProperty, "OnAccentBrush");
            var label = new TextBlock { Text = "配置を変更", VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
            label.SetResourceReference(TextBlock.FontSizeProperty, "AppFontSizeSmall");
            h.Handle = new Border
            {
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = handleAlignment,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -2, 0, 0),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 3, 12, 3),
                Cursor = Cursors.SizeAll,
                ToolTip = $"「{name}」をドラッグして、ほかの機能の上下左右に置くと配置を変えられます\n中央に置くと位置を入れ替えます",
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { grip, label } },
            };
            h.Handle.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            h.Handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; StartSectionDrag(h); };
            grid.Children.Add(h.Handle);

            grid.PreviewDragEnter += (s, e) => SectionDragOver(h, e);
            grid.PreviewDragOver += (s, e) => SectionDragOver(h, e);
            grid.PreviewDragLeave += (s, e) => SectionDragLeave(h, e);
            grid.PreviewDrop += (s, e) => SectionDrop(h, e);
            // 中の機能が受け付けないもの (タスク管理にファイルを落とすなど) は「置けない」表示にする
            grid.DragOver += (s, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };

            h.Host = grid;
            _hosts[id] = h;
        }

        private void UpdateHandles()
        {
            bool canMove = _editing && LayoutTree.AllSections.Count(IsShown) >= 2;
            foreach (var h in _hosts.Values) h.Handle.Visibility = canMove ? Visibility.Visible : Visibility.Collapsed;
        }

        private void StartSectionDrag(SectionHost h)
        {
            h.Content.Opacity = 0.4;
            try
            {
                DragDrop.DoDragDrop(h.Handle, new DataObject(SectionDragFormat, h.Id), DragDropEffects.Move);
            }
            finally
            {
                h.Content.Opacity = 1;
                foreach (var x in _hosts.Values) x.Drop.Visibility = Visibility.Collapsed;
            }
        }

        private static DockSide SideAt(FrameworkElement el, Point p)
        {
            double w = Math.Max(1, el.ActualWidth), hgt = Math.Max(1, el.ActualHeight);
            double rx = p.X / w, ry = p.Y / hgt;
            if (rx > SwapZone && rx < 1 - SwapZone && ry > SwapZone && ry < 1 - SwapZone) return DockSide.Swap;
            double left = rx, right = 1 - rx, top = ry, bottom = 1 - ry;
            double min = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
            return min == left ? DockSide.Left : min == right ? DockSide.Right : min == top ? DockSide.Top : DockSide.Bottom;
        }

        private void SectionDragOver(SectionHost h, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(SectionDragFormat)) return;
            e.Handled = true;
            string src = e.Data.GetData(SectionDragFormat) as string;
            foreach (var x in _hosts.Values) if (x != h) x.Drop.Visibility = Visibility.Collapsed;
            if (src == null || src == h.Id)
            {
                e.Effects = DragDropEffects.None;
                h.Drop.Visibility = Visibility.Collapsed;
                return;
            }
            e.Effects = DragDropEffects.Move;

            var side = SideAt(h.Host, e.GetPosition(h.Host));
            var d = h.Drop;
            double halfW = h.Host.ActualWidth / 2, halfH = h.Host.ActualHeight / 2;
            d.Width = double.NaN; d.Height = double.NaN;
            d.HorizontalAlignment = HorizontalAlignment.Stretch;
            d.VerticalAlignment = VerticalAlignment.Stretch;
            string srcName = _hosts.TryGetValue(src, out var sh) ? sh.Name : "";
            switch (side)
            {
                case DockSide.Left: d.HorizontalAlignment = HorizontalAlignment.Left; d.Width = halfW; h.DropText.Text = $"「{srcName}」を左に配置"; break;
                case DockSide.Right: d.HorizontalAlignment = HorizontalAlignment.Right; d.Width = halfW; h.DropText.Text = $"「{srcName}」を右に配置"; break;
                case DockSide.Top: d.VerticalAlignment = VerticalAlignment.Top; d.Height = halfH; h.DropText.Text = $"「{srcName}」を上に配置"; break;
                case DockSide.Bottom: d.VerticalAlignment = VerticalAlignment.Bottom; d.Height = halfH; h.DropText.Text = $"「{srcName}」を下に配置"; break;
                default: h.DropText.Text = $"「{srcName}」と入れ替え"; break;
            }
            d.Visibility = Visibility.Visible;
        }

        private static void SectionDragLeave(SectionHost h, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(SectionDragFormat)) return;
            // 中の要素の間を移動しただけ (まだ入れ物の内側) なら消さない
            var p = e.GetPosition(h.Host);
            if (p.X > 0 && p.Y > 0 && p.X < h.Host.ActualWidth && p.Y < h.Host.ActualHeight) return;
            h.Drop.Visibility = Visibility.Collapsed;
        }

        private void SectionDrop(SectionHost h, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(SectionDragFormat)) return;
            e.Handled = true;
            foreach (var x in _hosts.Values) x.Drop.Visibility = Visibility.Collapsed;
            string src = e.Data.GetData(SectionDragFormat) as string;
            if (src == null || src == h.Id || S.Layout == null) return;
            var side = SideAt(h.Host, e.GetPosition(h.Host));
            ApplyLayout(LayoutTree.Move(S.Layout, src, h.Id, side));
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

            var presets = new MenuItem { Header = "配置を選ぶ" };
            presets.Items.Add(WidgetWindow.Item("横に 3 列", () => ApplyLayout(LayoutTree.Preset("row"))));
            presets.Items.Add(WidgetWindow.Item("上にお気に入り / 下に 2 列", () => ApplyLayout(LayoutTree.Preset("split"))));
            presets.Items.Add(WidgetWindow.Item("縦に 3 段", () => ApplyLayout(LayoutTree.Preset("stack"))));
            presets.Items.Add(new Separator());
            presets.Items.Add(WidgetWindow.Item("ウィンドウの大きさに合わせて選ぶ", () => ApplyLayout(LayoutTree.Preset(AutoMode(ActualWidth)))));
            yield return presets;
        }

        public void OnEditModeChanged(bool editing)
        {
            _editing = editing;
            foreach (var sp in _splitters) sp.IsEnabled = editing;
            UpdateHandles();
            Fav.OnEditModeChanged(editing);
        }

        public void OnSettingsChanged()
        {
            Fav.OnSettingsChanged();
            Tasks.OnSettingsChanged();
            Monitor.OnSettingsChanged();
            if (IsLoaded && VisibleKey() != _visibleKey) Rebuild();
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
