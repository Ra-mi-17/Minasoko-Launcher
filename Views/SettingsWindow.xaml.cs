using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    public partial class SettingsWindow : Window
    {
        private class ThemeSwatch
        {
            public ThemeDefinition Def { get; set; }
            public string Name => Def.Name;
            public Brush Bg { get; set; }
            public Brush Card { get; set; }
            public Brush Text { get; set; }
            public Brush Accent { get; set; }
            public Brush Accent2 { get; set; }
            public Brush Ring { get; set; }
            public Visibility CheckVisibility { get; set; }
        }

        private class FontEntry
        {
            public string Source { get; set; }
            public string Display { get; set; }
            public FontFamily Family { get; set; }
        }

        private class WidgetEntry
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public bool Visible { get; set; }
        }

        private readonly List<FontEntry> _fonts;
        private bool _init = true;

        private static AppSettings S => SettingsService.Current;

        public SettingsWindow()
        {
            InitializeComponent();

            LightRadio.IsChecked = !S.DarkMode;
            DarkRadio.IsChecked = S.DarkMode;
            OpacitySlider.Value = S.Opacity;
            OpacityText.Text = $"{S.Opacity * 100:0}%";
            FontSizeSlider.Value = S.FontSize;
            FontSizeText.Text = $"{S.FontSize:0} pt";
            PinCheck.IsChecked = S.PinToDesktop;
            StartupCheck.IsChecked = StartupManager.IsEnabled;
            VersionText.Text = $"Minasoko-Launcher  v{typeof(App).Assembly.GetName().Version?.ToString(3)}";

            // フォント一覧のスクロールでページ全体がスクロールしないようにする
            FontList.RequestBringIntoView += (s, e) => e.Handled = true;
            _fonts = LoadFonts();
            FilterFonts("");
            UpdateCurrentFont();

            WidgetToggles.ItemsSource = new List<WidgetEntry>
            {
                new WidgetEntry { Id = "fav", Name = "お気に入り・ショートカット", Visible = S.ShowFavorites },
                new WidgetEntry { Id = "tasks", Name = "タスク管理 (お掃除)", Visible = S.ShowTasks },
                new WidgetEntry { Id = "mon", Name = "ハードウェアモニター", Visible = S.ShowMonitor },
            };

            BuildThemes();
            UpdateIcon();
            SettingsService.Changed += OnSettingsChanged;
            Closed += (s, e) => SettingsService.Changed -= OnSettingsChanged;
            _init = false;
        }

        private void OnSettingsChanged()
        {
            BuildThemes();
            UpdateIcon();
            PinCheck.IsChecked = S.PinToDesktop;
        }

        private void UpdateIcon()
        {
            var p = ThemeManager.BuildPalette(ThemeManager.Find(S.ThemeId), S.DarkMode);
            using var icon = App.CreateIcon(p.Accent, p.Accent2, 48);
            var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            NativeMethods.DestroyIcon(icon.Handle);
            AppIcon.Source = src;
            Icon = src;
        }

        // ---------------- mode & theme ----------------

        private void Mode_Checked(object sender, RoutedEventArgs e)
        {
            if (_init) return;
            S.DarkMode = DarkRadio.IsChecked == true;
            SettingsService.NotifyChanged();
        }

        private void BuildThemes()
        {
            ThemeHeader.Text = $"カラーテーマ  ·  {(S.DarkMode ? "ダーク" : "ライト")} ({ThemeManager.Themes.Count} 種類 × 2 モード)";
            ThemeList.ItemsSource = ThemeManager.Themes.Select(t =>
            {
                var p = ThemeManager.BuildPalette(t, S.DarkMode);
                bool selected = t.Id == S.ThemeId;
                return new ThemeSwatch
                {
                    Def = t,
                    Bg = ThemeManager.Brush(p.Background, 1),
                    Card = ThemeManager.Brush(p.Text, 0.10),
                    Text = ThemeManager.Brush(p.Text, 1),
                    Accent = ThemeManager.Brush(p.Accent, 1),
                    Accent2 = ThemeManager.Brush(p.Accent2, 1),
                    Ring = selected ? ThemeManager.Brush(p.Accent, 1) : ThemeManager.Brush(p.Text, 0.08),
                    CheckVisibility = selected ? Visibility.Visible : Visibility.Collapsed,
                };
            }).ToList();
        }

        private void Theme_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is ThemeSwatch sw)
            {
                S.ThemeId = sw.Def.Id;
                SettingsService.NotifyChanged();
            }
        }

        private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_init) return;
            S.Opacity = Math.Round(e.NewValue, 2);
            OpacityText.Text = $"{S.Opacity * 100:0}%";
            SettingsService.NotifyChanged();
        }

        // ---------------- fonts ----------------

        private static List<FontEntry> LoadFonts()
        {
            var ja = XmlLanguage.GetLanguage("ja-jp");
            var list = new List<FontEntry>();
            foreach (var f in Fonts.SystemFontFamilies)
            {
                try
                {
                    string source = f.Source;
                    string display = f.FamilyNames.TryGetValue(ja, out var jn) ? jn : source;
                    if (display != source && !display.Contains(source)) display = $"{display}  ({source})";
                    list.Add(new FontEntry { Source = source, Display = display, Family = f });
                }
                catch { }
            }
            return list.GroupBy(x => x.Source).Select(g => g.First())
                       .OrderBy(x => x.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private void FilterFonts(string q)
        {
            var items = string.IsNullOrWhiteSpace(q)
                ? _fonts
                : _fonts.Where(f => f.Display.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            bool wasInit = _init;
            _init = true;
            FontList.ItemsSource = items;
            FontList.SelectedItem = items.FirstOrDefault(f => f.Source == S.FontFamily);
            if (FontList.SelectedItem != null) FontList.ScrollIntoView(FontList.SelectedItem);
            _init = wasInit;
        }

        private void FontSearch_TextChanged(object sender, TextChangedEventArgs e) => FilterFonts(FontSearch.Text.Trim());

        private void FontList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_init || FontList.SelectedItem is not FontEntry f) return;
            S.FontFamily = f.Source;
            UpdateCurrentFont();
            SettingsService.NotifyChanged();
        }

        private void UpdateCurrentFont()
        {
            var f = _fonts.FirstOrDefault(x => x.Source == S.FontFamily);
            CurrentFont.Text = f?.Display ?? S.FontFamily;
        }

        private void FontSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_init) return;
            S.FontSize = e.NewValue;
            FontSizeText.Text = $"{S.FontSize:0} pt";
            SettingsService.NotifyChanged();
        }

        // ---------------- behaviour ----------------

        private void Pin_Click(object sender, RoutedEventArgs e)
        {
            S.PinToDesktop = PinCheck.IsChecked == true;
            SettingsService.NotifyChanged();
        }

        private void Startup_Click(object sender, RoutedEventArgs e)
        {
            StartupManager.IsEnabled = StartupCheck.IsChecked == true;
            StartupCheck.IsChecked = StartupManager.IsEnabled;
        }

        private void WidgetToggle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.Tag is string id)
            {
                bool on = cb.IsChecked == true;
                if (id == "fav") S.ShowFavorites = on;
                else if (id == "tasks") S.ShowTasks = on;
                else S.ShowMonitor = on;
                SettingsService.NotifyChanged();
            }
        }

        private void ResetPositions_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ResetPositions();

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start("explorer.exe", $"\"{SettingsService.DataDir}\""); } catch { }
        }

        private void Exit_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ExitApp();

        // ---------------- window chrome ----------------

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
