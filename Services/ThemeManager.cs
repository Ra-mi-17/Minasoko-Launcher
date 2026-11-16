using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace MinasokoLauncher.Services
{
    public class ThemeDefinition
    {
        public string Id { get; init; }
        public string Name { get; init; }
        /// <summary>背景に混ぜる色相 (0-360)</summary>
        public double BaseHue { get; init; }
        /// <summary>背景の彩度 (0-1)</summary>
        public double BaseSat { get; init; }
        public Color Accent { get; init; }
        public Color Accent2 { get; init; }
    }

    /// <summary>テーマ1つ×モード1つ分の色セット</summary>
    public class ThemePalette
    {
        public Color Background;
        public Color Text;
        public Color SubText;
        public Color Muted;
        public Color Accent;
        public Color Accent2;
        public Color Danger;
        public Color OnAccent;
    }

    public static class ThemeManager
    {
        public static IReadOnlyList<ThemeDefinition> Themes { get; } = new List<ThemeDefinition>
        {
            T("greige",     "グレージュ",          35, .10, "#A89080", "#8C9A92"),
            T("sage",       "セージグリーン",      100, .10, "#8A9A7B", "#B59A7A"),
            T("dustyrose",  "ダスティローズ",      350, .12, "#B48A8E", "#8E9AAE"),
            T("mauve",      "モーブ",              300, .08, "#9C8496", "#A3A08A"),
            T("smokyblue",  "スモーキーブルー",    210, .12, "#7F95AA", "#B39B85"),
            T("terracotta", "テラコッタ",           20, .14, "#B47E68", "#7E9A94"),
            T("olive",      "オリーブ",             65, .12, "#9A9468", "#9A7F86"),
            T("lavender",   "ラベンダーアッシュ",  260, .10, "#958DB0", "#A9A28A"),
            T("mocha",      "モカ",                 25, .16, "#9E8170", "#8A9098"),
            T("slate",      "スレート",            215, .06, "#7D8794", "#A2958A"),
            T("champagne",  "シャンパンゴールド",  45, .14, "#B8A27A", "#8E949E"),
            T("teal",       "ティールミスト",      180, .10, "#6F9A98", "#B08E86"),
            T("burgundy",   "バーガンディ",        345, .10, "#9A6670", "#8C9AA0"),
            T("navy",       "インクネイビー",      225, .14, "#6F7FA3", "#B7A27F"),
            T("pistachio",  "ピスタチオ",           85, .12, "#A0AE86", "#A98E9C"),
            T("charcoal",   "チャコールゴールド",  30, .03, "#B39B6E", "#8C9BA6"),
            T("ash",        "アッシュグレー",        0, .00, "#9A9EA3", "#B39A8E"),
            T("blush",      "ブラッシュベージュ",  15, .18, "#C29A8E", "#9AA6A0"),
            T("forest",     "フォレスト",          150, .08, "#6E8C7A", "#B39A78"),
            T("plum",       "プラム",              320, .10, "#8E6E86", "#8EA0A0"),
        };

        private static ThemeDefinition T(string id, string name, double hue, double sat, string accent, string accent2) =>
            new ThemeDefinition
            {
                Id = id, Name = name, BaseHue = hue, BaseSat = sat,
                Accent = (Color)ColorConverter.ConvertFromString(accent),
                Accent2 = (Color)ColorConverter.ConvertFromString(accent2),
            };

        public static ThemeDefinition Find(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];

        public static ThemePalette BuildPalette(ThemeDefinition t, bool dark)
        {
            var p = new ThemePalette();
            if (dark)
            {
                p.Background = Hsl(t.BaseHue, t.BaseSat * 0.9, 0.115);
                p.Text = Hsl(t.BaseHue, t.BaseSat * 0.6, 0.91);
                p.SubText = Hsl(t.BaseHue, t.BaseSat * 0.6, 0.68);
                p.Muted = Hsl(t.BaseHue, t.BaseSat * 0.5, 0.48);
                p.Accent = AdjustLightness(t.Accent, +0.08);
                p.Accent2 = AdjustLightness(t.Accent2, +0.06);
                p.Danger = Color.FromRgb(0xC9, 0x7F, 0x7A);
            }
            else
            {
                p.Background = Hsl(t.BaseHue, t.BaseSat * 1.2, 0.952);
                p.Text = Hsl(t.BaseHue, t.BaseSat * 0.9, 0.19);
                p.SubText = Hsl(t.BaseHue, t.BaseSat * 0.7, 0.42);
                p.Muted = Hsl(t.BaseHue, t.BaseSat * 0.5, 0.62);
                p.Accent = AdjustLightness(t.Accent, -0.06);
                p.Accent2 = AdjustLightness(t.Accent2, -0.06);
                p.Danger = Color.FromRgb(0xB0, 0x5F, 0x5A);
            }
            p.OnAccent = Luminance(p.Accent) > 0.5 ? Hsl(t.BaseHue, 0.2, 0.12) : Colors.White;
            return p;
        }

        /// <summary>現在の設定をアプリ全体のリソースに反映する。</summary>
        public static void Apply()
        {
            var s = SettingsService.Current;
            var p = BuildPalette(Find(s.ThemeId), s.DarkMode);
            var r = Application.Current.Resources;
            double op = Math.Clamp(s.Opacity, 0.2, 1.0);

            r["BgBrush"] = Brush(p.Background, op);
            r["SurfaceBrush"] = Brush(p.Background, 1);
            r["CardBrush"] = Brush(p.Text, s.DarkMode ? 0.055 : 0.045);
            r["CardHoverBrush"] = Brush(p.Text, s.DarkMode ? 0.11 : 0.085);
            r["LineBrush"] = Brush(p.Text, s.DarkMode ? 0.12 : 0.11);
            r["GridBrush"] = Brush(p.Text, s.DarkMode ? 0.07 : 0.07);
            r["TextBrush"] = Brush(p.Text, 1);
            r["SubTextBrush"] = Brush(p.SubText, 1);
            r["MutedBrush"] = Brush(p.Muted, 1);
            r["AccentBrush"] = Brush(p.Accent, 1);
            r["AccentSoftBrush"] = Brush(p.Accent, s.DarkMode ? 0.22 : 0.18);
            r["Accent2Brush"] = Brush(p.Accent2, 1);
            r["Accent2SoftBrush"] = Brush(p.Accent2, s.DarkMode ? 0.22 : 0.18);
            r["DangerBrush"] = Brush(p.Danger, 1);
            r["DangerSoftBrush"] = Brush(p.Danger, 0.16);
            r["OnAccentBrush"] = Brush(p.OnAccent, 1);
            r["IconPlateBrush"] = Brush(Mix(p.Background, p.Text, s.DarkMode ? 0.10 : 0.07), 1);
            r["AccentColor"] = p.Accent;
            r["Accent2Color"] = p.Accent2;

            r["AppFont"] = new FontFamily(string.IsNullOrWhiteSpace(s.FontFamily) ? "Yu Gothic UI" : s.FontFamily);
            r["AppFontSize"] = Math.Clamp(s.FontSize, 10, 20);
            r["AppFontSizeSmall"] = Math.Clamp(s.FontSize, 10, 20) - 2;
            r["AppFontSizeLarge"] = Math.Clamp(s.FontSize, 10, 20) + 9;
        }

        public static SolidColorBrush Brush(Color c, double alpha)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        // ---- color helpers ----

        public static Color Hsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            s = Math.Clamp(s, 0, 1);
            l = Math.Clamp(l, 0, 1);
            double r, g, b;
            if (s == 0) { r = g = b = l; }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                double pp = 2 * l - q;
                r = HueToRgb(pp, q, h + 1.0 / 3);
                g = HueToRgb(pp, q, h);
                b = HueToRgb(pp, q, h - 1.0 / 3);
            }
            return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        public static void ToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (max == min) { h = s = 0; return; }
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
        }

        public static Color AdjustLightness(Color c, double delta)
        {
            ToHsl(c, out var h, out var s, out var l);
            return Hsl(h, s, l + delta);
        }

        public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
    }
}
