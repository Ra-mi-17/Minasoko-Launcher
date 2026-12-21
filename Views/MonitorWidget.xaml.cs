using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using MinasokoLauncher.Services;

namespace MinasokoLauncher.Views
{
    public partial class MonitorWidget : UserControl, IWidget
    {
        private class DriveView
        {
            public string Name { get; set; }
            public double Percent { get; set; }
            public string PercentText => $"{Percent:0}%";
            public string FreeText { get; set; }
            public string Tip { get; set; }
        }

        private HardwareMonitor _monitor;
        private Timer _timer;
        private int _busy;
        private string _driveKey;
        private string _gpuName = "GPU";
        private string _gpuTip;

        public MonitorWidget()
        {
            InitializeComponent();
            Loaded += (s, e) => Start();
        }

        private void Start()
        {
            if (_timer != null) return;
            // 計測はバックグラウンドスレッドで (PerformanceCounter の初期化が遅いことがあるため)
            _timer = new Timer(_ => Tick(), null, 0, 1000);
        }

        private void Tick()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (_monitor == null)
                {
                    _monitor = new HardwareMonitor();
                    var cpu = _monitor.CpuName; var gpu = _monitor.GpuName;
                    var status = _monitor.GpuStatus;
                    Dispatcher.BeginInvoke(new Action(() => { CpuCard.ToolTip = cpu; _gpuName = gpu; SetGpuTip(status); }));
                    return; // 初回は差分の基準値を取るだけ
                }
                var s = _monitor.Sample();
                Dispatcher.BeginInvoke(new Action(() => Render(s)));
            }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private void Render(HardwareSample s)
        {
            CpuValue.Text = $"{s.CpuPercent:0}%";
            CpuClock.Text = s.CpuGHz > 0 ? $"  {s.CpuGHz:0.00} GHz" : "";
            CpuChart.Push(s.CpuPercent);

            if (double.IsNaN(s.GpuPercent))
            {
                GpuValue.Text = "取得不可";
                GpuChart.Push(0);
            }
            else
            {
                GpuValue.Text = $"{s.GpuPercent:0}%";
                GpuChart.Push(s.GpuPercent);
            }
            SetGpuTip(double.IsNaN(s.GpuPercent) ? s.GpuStatus ?? "不明なエラー" : null);

            MemValue.Text = $"{s.MemPercent:0}%";
            MemDetail.Text = $"  {s.MemUsed / 1073741824.0:0.0} / {s.MemTotal / 1073741824.0:0.0} GB";
            MemChart.Push(s.MemPercent);

            NetDown.Text = "↓ " + FormatRate(s.NetDownBps);
            NetUp.Text = "↑ " + FormatRate(s.NetUpBps);
            NetChart.Push(s.NetDownBps, s.NetUpBps);

            // ドライブ一覧は値が変わったときだけ差し替え
            string key = string.Join("|", s.Drives.Select(d => $"{d.Name}:{d.Used / (1 << 24)}"));
            if (key != _driveKey)
            {
                _driveKey = key;
                DriveList.ItemsSource = s.Drives.Select(d => new DriveView
                {
                    Name = d.Name,
                    Percent = d.Percent,
                    FreeText = $"空き {ProcessService.FormatBytes(d.Total - d.Used)}",
                    Tip = $"{d.Name} {d.Label}\n使用 {ProcessService.FormatBytes(d.Used)} / {ProcessService.FormatBytes(d.Total)}",
                }).ToList();
            }
        }

        /// <summary>GPU 欄のツールチップ。取得できないときは理由を出す (表示中に消えないよう、変わったときだけ差し替え)</summary>
        private void SetGpuTip(string error)
        {
            string tip = error == null
                ? _gpuName
                : $"{_gpuName}\n\n使用率を取得できません:\n{error}\n\n{HardwareMonitor.GpuRetrySamples} 秒ごとに再試行します。詳細は error.log に記録されています。";
            if (tip == _gpuTip) return;
            _gpuTip = tip;
            GpuCard.ToolTip = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
        }

        private static string FormatRate(double bytesPerSec)
        {
            if (bytesPerSec < 1024) return $"{bytesPerSec:0} B/s";
            if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024:0.0} KB/s";
            return $"{bytesPerSec / 1048576:0.0} MB/s";
        }

        public IEnumerable<Control> GetMenuItems() => Array.Empty<Control>();

        public void OnSettingsChanged() { }

        public void Dispose()
        {
            _timer?.Dispose();
            _timer = null;
            _monitor?.Dispose();
        }
    }
}
