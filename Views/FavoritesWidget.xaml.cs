using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    public class FavoriteView : INotifyPropertyChanged
    {
        public FavoriteItem Item { get; }
        public FavoriteView(FavoriteItem item) { Item = item; }

        public string DisplayName => string.IsNullOrWhiteSpace(Item.CustomName) ? Item.OriginalName : Item.CustomName;
        public string Initial => string.IsNullOrEmpty(DisplayName) ? "?" : DisplayName.Substring(0, 1).ToUpperInvariant();
        public string ToolTipText =>
            (DisplayName != Item.OriginalName ? $"{DisplayName}  (元の名前: {Item.OriginalName})" : DisplayName) + "\n" + Item.Target;

        private ImageSource _icon;
        public ImageSource Icon
        {
            get => _icon;
            set { _icon = value; Raise(nameof(Icon)); Raise(nameof(FallbackVisibility)); }
        }
        public Visibility FallbackVisibility => _icon == null ? Visibility.Visible : Visibility.Collapsed;

        public void Refresh() => Raise(string.Empty);

        private bool _isDragging;
        /// <summary>移動モードで並べ替えのためにドラッグ中か</summary>
        public bool IsDragging
        {
            get => _isDragging;
            set { _isDragging = value; Raise(nameof(IsDragging)); }
        }

        public void LoadIcon()
        {
            var item = Item;
            Task.Run(() =>
            {
                ImageSource img = null;
                if (!string.IsNullOrEmpty(item.CustomIconPath)) img = IconHelper.LoadImageFile(item.CustomIconPath);
                if (img == null && !FavoritesWidget.IsUrl(item.Target)) img = IconHelper.GetShellIconForDip(item.Target, Math.Clamp(SettingsService.Current.FavoritesIconSize, 24, 96));
                return img;
            }).ContinueWith(t => Icon = t.Result, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class AppResultView : INotifyPropertyChanged
    {
        public InstalledApp App { get; set; }
        public string Name => App.Name;
        private ImageSource _icon;
        public ImageSource Icon { get => _icon; set { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class FavoritesWidget : UserControl, IWidget
    {
        private readonly ObservableCollection<FavoriteView> _items = new ObservableCollection<FavoriteView>();
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _searchTimer;
        private List<InstalledApp> _installed;

        /// <summary>並べ替えドラッグ用のデータ形式 (アプリ内だけで使う)</summary>
        private const string FavoriteDragFormat = "MinasokoLauncher.Favorite";
        private bool _editMode;
        private FavoriteView _dragCandidate;
        private Point _dragStart;

        public FavoritesWidget()
        {
            InitializeComponent();
            Resources["TileCursor"] = Cursors.Hand;
            foreach (var f in SettingsService.Current.Favorites) _items.Add(new FavoriteView(f));
            TileList.ItemsSource = _items;
            _items.CollectionChanged += (s, e) => UpdateEmptyHint();
            UpdateEmptyHint();
            ApplyDisplayMode();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _searchTimer.Tick += async (s, e) => { _searchTimer.Stop(); await RunAppSearch(); };

            Loaded += (s, e) => { foreach (var v in _items) if (v.Icon == null) v.LoadIcon(); };
        }

        private void UpdateEmptyHint() => EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        private void ApplyDisplayMode()
        {
            var s = SettingsService.Current;
            double icon = Math.Clamp(s.FavoritesIconSize, 24, 96);
            Resources["TileIconSize"] = icon;
            Resources["TileWidth"] = s.FavoritesIconOnly ? icon + 16 : Math.Max(icon + 34, 76);
            Resources["TileNameVisibility"] = s.FavoritesIconOnly ? Visibility.Collapsed : Visibility.Visible;
        }

        private double _loadedIconSize = SettingsService.Current.FavoritesIconSize;

        public void OnSettingsChanged()
        {
            ApplyDisplayMode();
            // アイコンサイズが変わったら実ピクセルで取り直す
            if (_loadedIconSize != SettingsService.Current.FavoritesIconSize)
            {
                _loadedIconSize = SettingsService.Current.FavoritesIconSize;
                ReloadIcons();
            }
        }

        public void ReloadIcons()
        {
            foreach (var v in _items) v.LoadIcon();
        }

        // ================= 追加 =================

        public static bool IsUrl(string s) =>
            Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

        private int AddTargets(IEnumerable<string> targets)
        {
            int added = 0;
            foreach (var raw in targets)
            {
                var t = raw?.Trim().Trim('"');
                if (string.IsNullOrEmpty(t)) continue;
                string name;
                if (IsUrl(t)) { name = new Uri(t).Host; if (name.StartsWith("www.")) name = name.Substring(4); }
                else if (Directory.Exists(t)) name = new DirectoryInfo(t).Name.TrimEnd('\\', ':') is { Length: > 0 } n ? n : t;
                else if (File.Exists(t))
                {
                    var ext = Path.GetExtension(t).ToLowerInvariant();
                    name = ext is ".lnk" or ".url" or ".exe" or ".appref-ms" ? Path.GetFileNameWithoutExtension(t) : Path.GetFileName(t);
                }
                else continue;
                if (AddFavorite(t, name)) added++;
            }
            return added;
        }

        private bool AddFavorite(string target, string name)
        {
            if (_items.Any(v => v.Item.Target.Equals(target, StringComparison.OrdinalIgnoreCase)))
            {
                ShowToast($"「{name}」は既に登録されています");
                return false;
            }
            var item = new FavoriteItem { Target = target, OriginalName = name };
            SettingsService.Current.Favorites.Add(item);
            var view = new FavoriteView(item);
            _items.Add(view);
            view.LoadIcon();
            SettingsService.Save();
            return true;
        }

        private void AddFromDataObject(IDataObject data)
        {
            int added = 0;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
                added = AddTargets(files);
            else if (data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
            {
                var text = (data.GetData(DataFormats.UnicodeText) ?? data.GetData(DataFormats.Text)) as string ?? "";
                added = AddTargets(text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            }
            if (added > 0) ShowToast($"{added} 件のショートカットを追加しました");
        }

        private static bool CanAccept(IDataObject data) =>
            data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text);

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(FavoriteDragFormat))
            {
                ReorderDragOver(e);
                return;
            }
            e.Effects = CanAccept(e.Data) ? DragDropEffects.Link | DragDropEffects.Copy : DragDropEffects.None;
            if ((e.AllowedEffects & DragDropEffects.Link) != 0 && e.Effects != DragDropEffects.None) e.Effects = DragDropEffects.Link;
            else if (e.Effects != DragDropEffects.None) e.Effects = DragDropEffects.Copy;
            DropHighlight.Visibility = e.Effects != DragDropEffects.None ? Visibility.Visible : Visibility.Collapsed;
            e.Handled = true;
        }

        private void OnDragLeave(object sender, DragEventArgs e) => DropHighlight.Visibility = Visibility.Collapsed;

        private void OnDrop(object sender, DragEventArgs e)
        {
            DropHighlight.Visibility = Visibility.Collapsed;
            e.Handled = true;
            if (e.Data.GetDataPresent(FavoriteDragFormat)) return; // 並べ替えはドラッグ中に反映済み
            AddFromDataObject(e.Data);
        }

        // ================= 並べ替え (移動 / サイズ変更モード中) =================

        public void OnEditModeChanged(bool editing)
        {
            _editMode = editing;
            _dragCandidate = null;
            Resources["TileCursor"] = editing ? Cursors.SizeAll : Cursors.Hand;
        }

        private void Tile_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_editMode) return;
            _dragCandidate = (sender as FrameworkElement)?.Tag as FavoriteView;
            _dragStart = e.GetPosition(this);
        }

        private void Tile_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_editMode || _dragCandidate == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _dragCandidate = null; return; }
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            var v = _dragCandidate;
            _dragCandidate = null;
            v.IsDragging = true;
            try
            {
                DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(FavoriteDragFormat, v), DragDropEffects.Move);
            }
            finally
            {
                v.IsDragging = false;
                SaveOrder();
            }
        }

        /// <summary>ドラッグ中の項目を、マウスの下にある項目の位置へ移動する (離す前から並びが変わって見える)</summary>
        private void ReorderDragOver(DragEventArgs e)
        {
            e.Handled = true;
            DropHighlight.Visibility = Visibility.Collapsed;
            e.Effects = DragDropEffects.Move;
            if (e.Data.GetData(FavoriteDragFormat) is not FavoriteView dragged) return;
            var target = FindTileView(e.OriginalSource as DependencyObject);
            if (target == null || target == dragged) return;
            int from = _items.IndexOf(dragged), to = _items.IndexOf(target);
            if (from >= 0 && to >= 0) _items.Move(from, to);
        }

        private static FavoriteView FindTileView(DependencyObject d)
        {
            while (d != null)
            {
                if (d is FrameworkElement fe && fe.Tag is FavoriteView v) return v;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        private void SaveOrder()
        {
            SettingsService.Current.Favorites = _items.Select(x => x.Item).ToList();
            SettingsService.Save();
        }

        private void Paste()
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null || !CanAccept(data)) { ShowToast("クリップボードに追加できるファイルやURLがありません"); return; }
                AddFromDataObject(data);
            }
            catch { ShowToast("クリップボードを読み取れませんでした"); }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !AppSearch.IsKeyboardFocused)
            {
                Paste();
                e.Handled = true;
            }
        }

        private void OnBackgroundMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!AppSearch.IsMouseOver) Focus(); // Ctrl+V を受け取れるようにする
        }

        private void AddFileDialog()
        {
            var dlg = new OpenFileDialog
            {
                Title = "ショートカットに追加するファイルを選択",
                Multiselect = true,
                DereferenceLinks = false,
                Filter = "すべてのファイル (*.*)|*.*|アプリケーション (*.exe;*.lnk)|*.exe;*.lnk",
            };
            if (dlg.ShowDialog() == true)
            {
                int n = AddTargets(dlg.FileNames);
                if (n > 0) ShowToast($"{n} 件のショートカットを追加しました");
            }
        }

        private void AddFolderDialog()
        {
            var dlg = new OpenFolderDialog { Title = "ショートカットに追加するフォルダを選択", Multiselect = true };
            if (dlg.ShowDialog() == true)
            {
                int n = AddTargets(dlg.FolderNames);
                if (n > 0) ShowToast($"{n} 件のショートカットを追加しました");
            }
        }

        // ================= 起動 =================

        private void Tile_Click(object sender, MouseButtonEventArgs e)
        {
            if (_editMode) return; // 移動モード中はクリックで起動しない (並べ替え用)
            if ((sender as FrameworkElement)?.Tag is FavoriteView v) Launch(v.Item);
        }

        private void Launch(FavoriteItem item)
        {
            try
            {
                if (item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", item.Target) { UseShellExecute = true });
                    return;
                }
                if (!IsUrl(item.Target) && !File.Exists(item.Target) && !Directory.Exists(item.Target))
                {
                    ShowToast($"「{item.OriginalName}」のリンク先が見つかりません");
                    return;
                }
                var psi = new ProcessStartInfo(item.Target) { UseShellExecute = true };
                if (File.Exists(item.Target)) psi.WorkingDirectory = Path.GetDirectoryName(item.Target);
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowToast("起動できませんでした: " + ex.Message);
            }
        }

        // ================= 項目メニュー =================

        private void Tile_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not FavoriteView v) return;
            var menu = fe.ContextMenu;
            menu.Items.Clear();
            var item = v.Item;
            bool isPath = File.Exists(item.Target) || Directory.Exists(item.Target);
            int index = _items.IndexOf(v);

            menu.Items.Add(WidgetWindow.Item("開く", () => Launch(item)));
            if (isPath) menu.Items.Add(WidgetWindow.Item("ファイルの場所を開く", () => OpenLocation(item.Target)));
            menu.Items.Add(new Separator());
            menu.Items.Add(WidgetWindow.Item("名前を変更...", () => Rename(v)));
            menu.Items.Add(WidgetWindow.Item("元の名前に戻す", () => { item.CustomName = null; v.Refresh(); SettingsService.Save(); },
                enabled: !string.IsNullOrEmpty(item.CustomName)));
            menu.Items.Add(WidgetWindow.Item("アイコン画像を変更...", () => ChangeIcon(v)));
            menu.Items.Add(WidgetWindow.Item("元のアイコンに戻す", () => ResetIcon(v), enabled: !string.IsNullOrEmpty(item.CustomIconPath)));
            menu.Items.Add(new Separator());
            menu.Items.Add(WidgetWindow.Item("前へ移動", () => Move(v, -1), enabled: index > 0));
            menu.Items.Add(WidgetWindow.Item("後ろへ移動", () => Move(v, +1), enabled: index < _items.Count - 1));
            menu.Items.Add(WidgetWindow.Item("パスをコピー", () => { try { Clipboard.SetText(item.Target); } catch { } }));
            menu.Items.Add(new Separator());
            menu.Items.Add(WidgetWindow.Item("お気に入りから削除", () => Remove(v)));
        }

        private static void OpenLocation(string path)
        {
            try
            {
                if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
                else Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            catch { }
        }

        private void Rename(FavoriteView v)
        {
            var dlg = new InputDialog("名前を変更", $"元の名前: {v.Item.OriginalName}", v.DisplayName);
            if (dlg.ShowDialog() == true)
            {
                var name = dlg.Value.Trim();
                v.Item.CustomName = name.Length == 0 || name == v.Item.OriginalName ? null : name;
                v.Refresh();
                SettingsService.Save();
            }
        }

        private void ChangeIcon(FavoriteView v)
        {
            var dlg = new OpenFileDialog
            {
                Title = "アイコン画像を選択",
                Filter = "画像ファイル (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.webp|" +
                         "アイコンを含むファイル (*.exe;*.dll;*.ico)|*.exe;*.dll;*.ico|すべてのファイル (*.*)|*.*",
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                // 元画像が移動・削除されても表示できるようアプリのフォルダへコピー
                Directory.CreateDirectory(SettingsService.IconDir);
                var dest = Path.Combine(SettingsService.IconDir, $"{v.Item.Id}_{DateTime.Now.Ticks}{Path.GetExtension(dlg.FileName)}");
                File.Copy(dlg.FileName, dest, true);
                if (IconHelper.LoadImageFile(dest) == null)
                {
                    File.Delete(dest);
                    ShowToast("この画像は読み込めませんでした");
                    return;
                }
                DeleteCustomIconFile(v.Item);
                v.Item.CustomIconPath = dest;
                v.LoadIcon();
                SettingsService.Save();
            }
            catch (Exception ex) { ShowToast("アイコンを設定できませんでした: " + ex.Message); }
        }

        private void ResetIcon(FavoriteView v)
        {
            DeleteCustomIconFile(v.Item);
            v.Item.CustomIconPath = null;
            v.LoadIcon();
            SettingsService.Save();
        }

        private static void DeleteCustomIconFile(FavoriteItem item)
        {
            try
            {
                if (!string.IsNullOrEmpty(item.CustomIconPath) &&
                    item.CustomIconPath.StartsWith(SettingsService.IconDir, StringComparison.OrdinalIgnoreCase))
                    File.Delete(item.CustomIconPath);
            }
            catch { }
        }

        private void Move(FavoriteView v, int delta)
        {
            int i = _items.IndexOf(v), j = i + delta;
            if (i < 0 || j < 0 || j >= _items.Count) return;
            _items.Move(i, j);
            SettingsService.Current.Favorites = _items.Select(x => x.Item).ToList();
            SettingsService.Save();
        }

        private void Remove(FavoriteView v)
        {
            DeleteCustomIconFile(v.Item);
            _items.Remove(v);
            SettingsService.Current.Favorites.Remove(v.Item);
            SettingsService.Save();
        }

        // ================= インストール済みアプリ検索 =================

        private async void AppSearch_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_installed == null)
            {
                try { _installed = await InstalledAppsService.GetAppsAsync(); } catch { _installed = new List<InstalledApp>(); }
                if (AppSearch.Text.Length > 0) await RunAppSearch();
            }
        }

        private void AppSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (AppSearch.Text.Trim().Length == 0)
            {
                ResultPanel.Visibility = Visibility.Collapsed;
                return;
            }
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async Task RunAppSearch()
        {
            string q = AppSearch.Text.Trim();
            if (q.Length == 0) { ResultPanel.Visibility = Visibility.Collapsed; return; }
            ResultPanel.Visibility = Visibility.Visible;

            if (_installed == null)
            {
                ResultStatus.Text = "アプリ一覧を読み込み中...";
                ResultStatus.Visibility = Visibility.Visible;
                ResultList.ItemsSource = null;
                try { _installed = await InstalledAppsService.GetAppsAsync(); } catch { _installed = new List<InstalledApp>(); }
                q = AppSearch.Text.Trim();
                if (q.Length == 0) { ResultPanel.Visibility = Visibility.Collapsed; return; }
            }

            var hits = _installed
                .Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(a => a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
                .ThenBy(a => a.Name.Length)
                .Take(40)
                .Select(a => new AppResultView { App = a })
                .ToList();
            ResultList.ItemsSource = hits;
            ResultStatus.Text = "見つかりませんでした";
            ResultStatus.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var h in hits)
            {
                var target = h.App.Target;
                var icon = await Task.Run(() => IconHelper.GetShellIconForDip(target, 24));
                h.Icon = icon;
                if (!ReferenceEquals(ResultList.ItemsSource, hits)) break; // 次の検索が始まった
            }
        }

        private void AppSearch_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { AppSearch.Text = ""; e.Handled = true; }
            else if (e.Key == Key.Enter && ResultList.ItemsSource is List<AppResultView> list && list.Count > 0)
            {
                AddInstalled(list[0]);
                e.Handled = true;
            }
        }

        private void AppResult_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is AppResultView r) AddInstalled(r);
        }

        private void AddInstalled(AppResultView r)
        {
            if (AddFavorite(r.App.Target, r.App.Name)) ShowToast($"「{r.App.Name}」を追加しました");
            AppSearch.Text = "";
        }

        // ================= ウィンドウメニュー =================

        public IEnumerable<Control> GetMenuItems()
        {
            var s = SettingsService.Current;
            yield return WidgetWindow.Item("ファイルを追加...", AddFileDialog);
            yield return WidgetWindow.Item("フォルダを追加...", AddFolderDialog);
            yield return WidgetWindow.Item("貼り付け (Ctrl+V)", Paste);
            yield return new Separator();
            yield return WidgetWindow.Item("表示: アイコンと名前", () => SetMode(false), !s.FavoritesIconOnly);
            yield return WidgetWindow.Item("表示: アイコンのみ", () => SetMode(true), s.FavoritesIconOnly);
            yield return new Separator();
            yield return WidgetWindow.Item("アイコンサイズ: 小", () => SetSize(28), s.FavoritesIconSize == 28);
            yield return WidgetWindow.Item("アイコンサイズ: 中", () => SetSize(40), s.FavoritesIconSize == 40);
            yield return WidgetWindow.Item("アイコンサイズ: 大", () => SetSize(56), s.FavoritesIconSize == 56);
        }

        private static void SetMode(bool iconOnly)
        {
            SettingsService.Current.FavoritesIconOnly = iconOnly;
            SettingsService.NotifyChanged();
        }

        private static void SetSize(double size)
        {
            SettingsService.Current.FavoritesIconSize = size;
            SettingsService.NotifyChanged();
        }

        private void ShowToast(string text)
        {
            ToastText.Text = text;
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        public void Dispose()
        {
            _toastTimer.Stop();
            _searchTimer.Stop();
        }
    }
}
