using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MinasokoLauncher.Services.NativeMethods;

namespace MinasokoLauncher.Services
{
    public static class IconHelper
    {
        private static readonly ConcurrentDictionary<string, ImageSource> Cache = new ConcurrentDictionary<string, ImageSource>();

        /// <summary>
        /// ファイル・フォルダ・ショートカット・shell:AppsFolder\... のアイコンを取得 (透過対応)。
        /// どのスレッドからでも呼べる (返り値は Freeze 済み)。
        /// </summary>
        public static ImageSource GetShellIcon(string parsingName, int size = 64) => GetShellIconCore(parsingName, size, false, 1.0);

        /// <summary>画面の拡大率 (例: 125% なら 1.25)。ウィンドウ表示時に設定される。</summary>
        public static double DpiScale { get; set; } = 1.0;

        /// <summary>
        /// 表示サイズ (DIP) に対してデバイスピクセル等倍のアイコンを取得する。
        /// 拡大縮小によるにじみ・ジャギーを避けるため、実ピクセルサイズで生成し DPI 情報を付与する。
        /// </summary>
        public static ImageSource GetShellIconForDip(string parsingName, double dip)
        {
            double scale = DpiScale;
            int px = Math.Max(16, (int)Math.Round(dip * scale));
            return GetShellIconCore(parsingName, px, true, px / dip);
        }

        private static ImageSource GetShellIconCore(string parsingName, int size, bool exact, double pixelScale)
        {
            if (string.IsNullOrWhiteSpace(parsingName)) return null;
            string key = parsingName + "|" + size + (exact ? "x" : "");
            if (Cache.TryGetValue(key, out var cached)) return cached;

            ImageSource result = null;
            IntPtr hbmp = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
                if (factory != null)
                {
                    int flags = exact ? SIIGBF_RESIZETOFIT : SIIGBF_BIGGERSIZEOK;
                    int hr = factory.GetImage(new SIZE(size, size), SIIGBF_ICONONLY | flags, out hbmp);
                    if (hr != 0) hr = factory.GetImage(new SIZE(size, size), flags, out hbmp);
                    // 一部のアプリ (shell:AppsFolder の項目など) は等倍指定に対応しないため、大きめの画像で取り直す
                    if (hr != 0 && exact)
                    {
                        hr = factory.GetImage(new SIZE(size, size), SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbmp);
                        if (hr != 0) hr = factory.GetImage(new SIZE(size, size), SIIGBF_BIGGERSIZEOK, out hbmp);
                    }
                    if (hr == 0 && hbmp != IntPtr.Zero) result = HBitmapToSource(hbmp, pixelScale);
                    Marshal.ReleaseComObject(factory);
                }
            }
            catch { }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            }

            if (result != null) Cache[key] = result;
            return result;
        }

        public static void ClearCache() => Cache.Clear();

        public static void Invalidate(string parsingName)
        {
            foreach (var k in Cache.Keys)
                if (k.StartsWith(parsingName + "|", StringComparison.OrdinalIgnoreCase)) Cache.TryRemove(k, out _);
        }

        private static BitmapSource HBitmapToSource(IntPtr hbmp, double pixelScale)
        {
            if (GetObject(hbmp, Marshal.SizeOf<BITMAP>(), out var bm) == 0) return null;
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // トップダウンで取得
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            };
            var pixels = new byte[w * h * 4];
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(hdc, hbmp, 0, (uint)h, pixels, ref bi, 0) == 0) return null;
            }
            finally { ReleaseDC(IntPtr.Zero, hdc); }

            // アルファを持たない古いアイコンは不透明として扱う
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { hasAlpha = true; break; }
            if (!hasAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

            // 乗算済みアルファでない (色 > アルファ の画素がある) 場合はストレートアルファとして扱う
            bool premultiplied = true;
            for (int i = 0; i < pixels.Length && premultiplied; i += 4)
            {
                byte a = pixels[i + 3];
                if (pixels[i] > a || pixels[i + 1] > a || pixels[i + 2] > a) premultiplied = false;
            }
            var format = premultiplied ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
            var src = BitmapSource.Create(w, h, 96 * pixelScale, 96 * pixelScale, format, null, pixels, w * 4);
            src.Freeze();
            return src;
        }

        /// <summary>ユーザー指定の画像ファイルを読み込む (ファイルをロックしない)。</summary>
        public static ImageSource LoadImageFile(string path, int decodeSize = 128)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    return GetShellIcon(path, decodeSize);

                var bmp = new BitmapImage();
                using (var fs = File.OpenRead(path))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = decodeSize;
                    bmp.StreamSource = fs;
                    bmp.EndInit();
                }
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }
    }
}
