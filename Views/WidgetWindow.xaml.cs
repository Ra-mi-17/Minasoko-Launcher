using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MyWidgetsApp.Services;

namespace MyWidgetsApp.Views
{
    /// <summary>ウィジェットの中身が実装するインターフェース</summary>
    public interface IWidget : IDisposable
    {
        /// <summary>ウィンドウの右クリックメニューに追加する項目</summary>
        IEnumerable<Control> GetMenuItems();
        /// <summary>設定が変わったとき</summary>
        void OnSettingsChanged();
        /// <summary>画面の拡大率が変わったとき</summary>
        void OnDpiChanged() { }
        /// <summary>移動 / サイズ変更モードの切り替え</summary>
        void OnEditModeChanged(bool editing) { }
    }

    public partial class WidgetWindow : Window
    {
        public string WidgetId { get; }
        public string WidgetName { get; }
        public bool ClosedByUser { get; private set; }

        private readonly DesktopPinner _pinner;
        private readonly FrameworkElement _content;
        private bool _editMode;

        public WidgetWindow(string id, string name, FrameworkElement content)
        {
            InitializeComponent();
            WidgetId = id;
            WidgetName = name;
            Title = "MyWidgetsApp - " + name;
            _content = content;
            Host.Content = content;

            _pinner = new DesktopPinner(this) { Enabled = SettingsService.Current.PinToDesktop };

            Root.ContextMenu = new ContextMenu();
            Root.ContextMenuOpening += (s, e) => BuildMenu();

            LocationChanged += (s, e) => SavePlacement();
            SizeChanged += (s, e) => SavePlacement();
            Loaded += (s, e) => _pinner.SendToBottom();
            DpiChanged += (s, e) =>
            {
                // 拡大率の違うモニターへ移動したらアイコンを実ピクセルで取り直す
                IconHelper.DpiScale = e.NewDpi.DpiScaleX;
                IconHelper.ClearCache();
                ProcessService.ClearInfoCache();
                (_content as IWidget)?.OnDpiChanged();
            };
        }

        public void SendToBottom() => _pinner.SendToBottom();

        public void ApplySettings()
        {
            _pinner.Enabled = SettingsService.Current.PinToDesktop;
            (_content as IWidget)?.OnSettingsChanged();
        }

        private void SavePlacement()
        {
            if (!IsLoaded || WindowState != WindowState.Normal) return;
            var p = SettingsService.GetPlacement(WidgetId);
            p.Left = Left; p.Top = Top; p.Width = ActualWidth; p.Height = ActualHeight;
            SettingsService.Save();
        }

        // ---------------- context menu ----------------

        private void BuildMenu()
        {
            var app = (App)Application.Current;
            var menu = Root.ContextMenu;
            menu.Items.Clear();

            menu.Items.Add(Item(_editMode ? "移動モードを終了" : "ウィンドウを移動 / サイズ変更", () => SetEditMode(!_editMode), _editMode));
            menu.Items.Add(new Separator());

            if (_content is IWidget w)
            {
                bool any = false;
                foreach (var c in w.GetMenuItems()) { menu.Items.Add(c); any = true; }
                if (any) menu.Items.Add(new Separator());
            }

            menu.Items.Add(Item("最背面に固定", () =>
            {
                SettingsService.Current.PinToDesktop = !SettingsService.Current.PinToDesktop;
                SettingsService.NotifyChanged();
            }, SettingsService.Current.PinToDesktop));
            menu.Items.Add(Item("ウィンドウを隠す (トレイから再表示)", () => app.HideWidget(WidgetId)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("設定...", app.OpenSettings));
            menu.Items.Add(Item("終了", app.ExitApp));
        }

        public static MenuItem Item(string header, Action onClick, bool isChecked = false, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsChecked = isChecked, IsEnabled = enabled };
            mi.Click += (s, e) => onClick();
            return mi;
        }

        // ---------------- edit (move / resize) mode ----------------

        public void SetEditMode(bool on)
        {
            _editMode = on;
            var v = on ? Visibility.Visible : Visibility.Collapsed;
            EditBar.Visibility = v;
            EditOutline.Visibility = v;
            ResizeGrip.Visibility = v;
            (_content as IWidget)?.OnEditModeChanged(on);
            if (!on) _pinner.SendToBottom();
        }

        private void EditBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_editMode || e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
            _pinner.SendToBottom();
        }

        private void DoneButton_Click(object sender, RoutedEventArgs e) => SetEditMode(false);

        private void ResizeGrip_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Width = Math.Max(MinWidth, Width + e.HorizontalChange);
            Height = Math.Max(MinHeight, Height + e.VerticalChange);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_editMode && e.Key == Key.Escape) { SetEditMode(false); e.Handled = true; }
            base.OnKeyDown(e);
        }
    }
}
