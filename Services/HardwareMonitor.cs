using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static MinasokoLauncher.Services.NativeMethods;

namespace MinasokoLauncher.Services
{
    public class DriveSample
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public long Total { get; set; }
        public long Used { get; set; }
        public double Percent => Total > 0 ? Used * 100.0 / Total : 0;
    }

    public class HardwareSample
    {
        public double CpuPercent;
        public double CpuGHz;
        public double GpuPercent = double.NaN;
        /// <summary>GPU 使用率を取得できないときの理由 (取得できていれば null)</summary>
        public string GpuStatus;
        public double MemPercent;
        public ulong MemUsed;
        public ulong MemTotal;
        public double NetDownBps;
        public double NetUpBps;
        public List<DriveSample> Drives = new List<DriveSample>();
    }

    /// <summary>CPU/GPU/メモリ/ストレージ/ネットワークを計測する (同一スレッドから呼ぶこと)</summary>
    public sealed class HardwareMonitor : IDisposable
    {
        public string CpuName { get; }
        public string GpuName { get; }

        private ulong _prevIdle, _prevKernel, _prevUser;
        private readonly PerformanceCounter _cpuPerf;
        private readonly double _baseMHz;

        /// <summary>GPU 使用率を取得できないときの理由 (取得できていれば null)</summary>
        public string GpuStatus { get; private set; }

        /// <summary>GPU カウンターを開けなかったとき、何回の計測ごとに開き直すか (1 回 ≒ 1 秒)</summary>
        public const int GpuRetrySamples = 30;

        private PerformanceCounterCategory _gpuCategory;
        private int _gpuRetryCount;
        private bool _gpuEverFailed;
        private Dictionary<string, CounterSample> _gpuPrev = new Dictionary<string, CounterSample>();
        private static readonly Regex GpuEngineKey = new Regex(@"luid_0x[0-9a-fA-F]+_0x[0-9a-fA-F]+_phys_\d+_eng_\d+", RegexOptions.Compiled);

        private long _prevRx, _prevTx;
        private DateTime _prevNetTime;
        private int _tick;
        private List<DriveSample> _drives = new List<DriveSample>();

        public HardwareMonitor()
        {
            CpuName = ReadRegistry(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? "CPU";
            var mhz = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")?.GetValue("~MHz");
            _baseMHz = mhz is int i ? i : 0;
            GpuName = ReadGpuName();

            try
            {
                _cpuPerf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
                _cpuPerf.NextValue();
            }
            catch { _cpuPerf = null; }

            TryOpenGpu();

            GetSystemTimes(out var idle, out var kernel, out var user);
            _prevIdle = idle.Value; _prevKernel = kernel.Value; _prevUser = user.Value;
            ReadNetTotals(out _prevRx, out _prevTx);
            _prevNetTime = DateTime.UtcNow;
            ReadGpu();
        }

        public HardwareSample Sample()
        {
            var s = new HardwareSample();

            // CPU 使用率
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                ulong di = idle.Value - _prevIdle, dk = kernel.Value - _prevKernel, du = user.Value - _prevUser;
                ulong total = dk + du; // kernel には idle が含まれる
                s.CpuPercent = total > 0 ? Math.Clamp((total - di) * 100.0 / total, 0, 100) : 0;
                _prevIdle = idle.Value; _prevKernel = kernel.Value; _prevUser = user.Value;
            }

            // CPU クロック (基本クロック × 性能比)
            try
            {
                double perf = _cpuPerf?.NextValue() ?? 0;
                s.CpuGHz = _baseMHz * (perf > 0 ? perf : 100) / 100.0 / 1000.0;
            }
            catch { s.CpuGHz = _baseMHz / 1000.0; }

            // 起動直後 (自動起動時など) はカウンターがまだ用意されていないことがあるので、開けるまで定期的に再試行
            if (_gpuCategory == null && ++_gpuRetryCount >= GpuRetrySamples)
            {
                _gpuRetryCount = 0;
                TryOpenGpu();
            }
            s.GpuPercent = ReadGpu();
            s.GpuStatus = GpuStatus;

            var mem = GetMemoryStatus();
            s.MemTotal = mem.ullTotalPhys;
            s.MemUsed = mem.ullTotalPhys - mem.ullAvailPhys;
            s.MemPercent = mem.ullTotalPhys > 0 ? s.MemUsed * 100.0 / mem.ullTotalPhys : 0;

            // ネットワーク
            var now = DateTime.UtcNow;
            ReadNetTotals(out long rx, out long tx);
            double sec = Math.Max(0.1, (now - _prevNetTime).TotalSeconds);
            s.NetDownBps = Math.Max(0, (rx - _prevRx) / sec);
            s.NetUpBps = Math.Max(0, (tx - _prevTx) / sec);
            _prevRx = rx; _prevTx = tx; _prevNetTime = now;

            // ストレージ (5秒ごと)
            if (_tick++ % 5 == 0) _drives = ReadDrives();
            s.Drives = _drives;
            return s;
        }

        private void TryOpenGpu()
        {
            try
            {
                if (PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    _gpuCategory = new PerformanceCounterCategory("GPU Engine");
                    _gpuPrev.Clear();
                }
                else
                {
                    _gpuCategory = null;
                    SetGpuError("「GPU Engine」パフォーマンスカウンターがありません。GPU ドライバーが未導入・未対応 (WDDM 2.0 未満)、" +
                                "またはパフォーマンスカウンターが無効・破損している可能性があります");
                }
            }
            catch (Exception ex)
            {
                _gpuCategory = null;
                SetGpuError($"「GPU Engine」パフォーマンスカウンターを開けません ({ex.GetType().Name}: {ex.Message})");
            }
        }

        private void SetGpuError(string reason)
        {
            GpuStatus = reason;
            _gpuEverFailed = true;
            Logger.Once("gpu:" + reason, $"GPU 使用率を取得できません: {reason} [GPU: {GpuName}]");
        }

        private double ReadGpu()
        {
            if (_gpuCategory == null) return double.NaN;
            try
            {
                var data = _gpuCategory.ReadCategory();
                InstanceDataCollection util = null;
                foreach (InstanceDataCollection c in data.Values)
                {
                    foreach (InstanceData d in c.Values)
                    {
                        if (d.Sample.CounterType == PerformanceCounterType.Timer100Ns) util = c;
                        break;
                    }
                    if (util != null) break;
                }
                if (util == null)
                {
                    // インスタンスが 1 つも無い (GPU を使っているプロセスが無い) 場合もここに来るので、カテゴリは開いたまま次回も読む
                    SetGpuError("「GPU Engine」カウンターに使用率 (Utilization Percentage) のデータがありません");
                    return double.NaN;
                }
                if (GpuStatus != null)
                {
                    GpuStatus = null;
                    if (_gpuEverFailed) Logger.Once("gpu:recovered", "GPU 使用率を取得できるようになりました (再試行で回復)");
                }

                var current = new Dictionary<string, CounterSample>();
                var perEngine = new Dictionary<string, double>();
                foreach (InstanceData d in util.Values)
                {
                    current[d.InstanceName] = d.Sample;
                    if (!_gpuPrev.TryGetValue(d.InstanceName, out var prev)) continue;
                    double v = CounterSample.Calculate(prev, d.Sample);
                    if (double.IsNaN(v) || v <= 0) continue;
                    var m = GpuEngineKey.Match(d.InstanceName);
                    string key = m.Success ? m.Value : d.InstanceName;
                    perEngine[key] = perEngine.TryGetValue(key, out var acc) ? acc + v : v;
                }
                _gpuPrev = current;
                return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
            }
            catch (Exception ex)
            {
                // 読み取りに失敗したらカテゴリを開き直すところからやり直す
                _gpuCategory = null;
                _gpuRetryCount = 0;
                SetGpuError($"「GPU Engine」カウンターの読み取りに失敗しました ({ex.GetType().Name}: {ex.Message})");
                return double.NaN;
            }
        }

        private static void ReadNetTotals(out long rx, out long tx)
        {
            rx = tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
            }
            catch { }
        }

        private static List<DriveSample> ReadDrives()
        {
            var list = new List<DriveSample>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    list.Add(new DriveSample
                    {
                        Name = d.Name.TrimEnd('\\'),
                        Label = d.VolumeLabel,
                        Total = d.TotalSize,
                        Used = d.TotalSize - d.TotalFreeSpace,
                    });
                }
                catch { }
            }
            return list;
        }

        internal static MEMORYSTATUSEX GetMemoryStatus()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
            GlobalMemoryStatusEx(ref m);
            return m;
        }

        private static string ReadRegistry(string path, string name)
        {
            try { return Registry.LocalMachine.OpenSubKey(path)?.GetValue(name) as string; }
            catch { return null; }
        }

        private static string ReadGpuName()
        {
            try
            {
                using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                if (cls == null) return "GPU";
                var names = new List<string>();
                foreach (var sub in cls.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc") is string desc && !string.IsNullOrWhiteSpace(desc)) names.Add(desc);
                }
                // 外部GPU (NVIDIA/AMD) を優先し、基本ディスプレイアダプターは後回し
                return names.OrderByDescending(n => n.Contains("NVIDIA") || n.Contains("Radeon") ? 2 : n.Contains("Microsoft") ? 0 : 1)
                            .FirstOrDefault() ?? "GPU";
            }
            catch { return "GPU"; }
        }

        public void Dispose() => _cpuPerf?.Dispose();
    }
}
