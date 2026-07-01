using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using System.Management;

namespace HardwareMonitor
{
    public class DiskMetric
    {
        public string InstanceName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public float UsagePercent { get; set; }
        public float ReadSpeed { get; set; } // MB/s
        public float WriteSpeed { get; set; } // MB/s
        public float Temperature { get; set; }
    }

    public class FanMetric
    {
        public string Name { get; set; } = "";
        public float Value { get; set; }
    }

    public class HardwareMetrics
    {
        // CPU
        public float CpuTemp { get; set; }
        public float CpuUsage { get; set; }
        public float CpuClock { get; set; }
        public float CpuPower { get; set; }
        public float CpuVoltage { get; set; }
        public float CpuHotspot { get; set; }

        // GPU
        public float GpuTemp { get; set; }
        public float GpuUsage { get; set; }
        public float GpuVramLoad { get; set; }
        public float GpuVramUsedGb { get; set; }
        public float GpuVramTotalGb { get; set; }
        public float GpuPower { get; set; }
        public float GpuCoreClock { get; set; }
        public float GpuMemClock { get; set; }
        public float GpuVoltage { get; set; }
        public float GpuHotspot { get; set; }

        // RAM & Motherboard
        public float RamUsagePercent { get; set; }
        public float RamUsedGb { get; set; }
        public float RamTotalGb { get; set; }
        public float RamTemp { get; set; }

        // 风扇 RPM
        public float CpuFanRpm { get; set; }
        public float GpuFanRpm { get; set; }
        public float SysFanRpm { get; set; } // 系统/机箱风扇转速
        public System.Collections.Generic.List<FanMetric> MotherboardFans { get; set; } = new System.Collections.Generic.List<FanMetric>();

        // 功耗
        public float TotalPower { get; set; }

        // 存储
        public float DiskTemp { get; set; }
        public float DiskUsagePercent { get; set; }
        public float DiskReadSpeed { get; set; } // MB/s
        public float DiskWriteSpeed { get; set; } // MB/s
        public System.Collections.Generic.List<DiskMetric> Disks { get; set; } = new System.Collections.Generic.List<DiskMetric>();

        // 网络
        public float NetDownloadSpeedKbps { get; set; }
        public float NetUploadSpeedKbps { get; set; }
        public float NetMaxDownloadSpeedKbps { get; set; }
        public float NetMaxUploadSpeedKbps { get; set; }
    }

    public class MonitorEngine : IDisposable
    {
        private static readonly Lazy<MonitorEngine> _instance = new(() => new MonitorEngine());
        public static MonitorEngine Instance => _instance.Value;

        // --- Win32 Native Structs & API Signatures ---
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;

            public ulong ToULong()
            {
                return ((ulong)dwHighDateTime << 32) | dwLowDateTime;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        // --- Class Fields ---
        private Computer? _computer;
        private CancellationTokenSource? _cts;
        private Task? _pollTask;
        private readonly object _metricsLock = new object();
        private HardwareMetrics _latestMetrics = new HardwareMetrics();

        // Cached WMI Disk Models
        private System.Collections.Generic.Dictionary<int, string>? _cachedWmiDisks;

        // CPU Usage Calculation State
        private ulong _prevIdleTime;
        private ulong _prevKernelTime;
        private ulong _prevUserTime;

        // CPU Frequency Performance Counter
        private PerformanceCounter? _cpuFreqCounter;

        // Disk Speed Performance Counters (cached by Physical Disk instance name)
        private readonly System.Collections.Generic.Dictionary<string, (PerformanceCounter Read, PerformanceCounter Write)> _physicalDiskCounters = new();

        // Network Speed Calculation State
        private readonly System.Collections.Generic.Dictionary<string, (long Rx, long Tx)> _prevNetStats = new();
        private DateTime _prevNetTime = DateTime.MinValue;

        // 30s Max tracking
        private readonly System.Collections.Generic.List<(DateTime Time, float Dl, float Ul)> _netSpeedHistory = new();

        public event Action<HardwareMetrics>? MetricsUpdated;

        public HardwareMetrics LatestMetrics
        {
            get
            {
                lock (_metricsLock)
                {
                    return _latestMetrics;
                }
            }
        }

        private MonitorEngine()
        {
            InitializeComputer();
            InitializePerformanceCounters();
        }

        private void InitializePerformanceCounters()
        {
            try
            {
                _cpuFreqCounter = new PerformanceCounter("Processor Information", "Processor Frequency", "_Total");
                _cpuFreqCounter.NextValue();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to initialize CPU Frequency Performance Counter: {ex.Message}");
                _cpuFreqCounter = null;
            }
        }

        private void UpdateDiskCounters()
        {
            var selected = SettingsManager.Current.SelectedPhysicalDisks;
            if (selected == null) return;

            // Remove cached counters that are no longer selected
            var toRemove = new System.Collections.Generic.List<string>();
            foreach (var key in _physicalDiskCounters.Keys)
            {
                if (!selected.Contains(key))
                {
                    toRemove.Add(key);
                }
            }
            foreach (var key in toRemove)
            {
                if (_physicalDiskCounters.TryGetValue(key, out var pair))
                {
                    try { pair.Read?.Dispose(); } catch { }
                    try { pair.Write?.Dispose(); } catch { }
                    _physicalDiskCounters.Remove(key);
                }
            }

            // Add new counters
            foreach (var disk in selected)
            {
                if (!_physicalDiskCounters.ContainsKey(disk))
                {
                    try
                    {
                        var read = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", disk);
                        read.NextValue();
                        var write = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", disk);
                        write.NextValue();
                        _physicalDiskCounters[disk] = (read, write);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to create disk counter for {disk}: {ex.Message}");
                    }
                }
            }
        }

        private float CalculateCpuUsage()
        {
            if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
            {
                return 0;
            }

            ulong currentIdle = idleTime.ToULong();
            ulong currentKernel = kernelTime.ToULong();
            ulong currentUser = userTime.ToULong();

            if (_prevIdleTime == 0 && _prevKernelTime == 0 && _prevUserTime == 0)
            {
                _prevIdleTime = currentIdle;
                _prevKernelTime = currentKernel;
                _prevUserTime = currentUser;
                return 0;
            }

            ulong idleDiff = currentIdle - _prevIdleTime;
            ulong kernelDiff = currentKernel - _prevKernelTime;
            ulong userDiff = currentUser - _prevUserTime;

            _prevIdleTime = currentIdle;
            _prevKernelTime = currentKernel;
            _prevUserTime = currentUser;

            ulong systemTimeDiff = kernelDiff + userDiff;
            if (systemTimeDiff == 0) return 0;

            double usage = 100.0 * (1.0 - (double)idleDiff / systemTimeDiff);
            if (usage < 0) usage = 0;
            if (usage > 100) usage = 100;

            return (float)usage;
        }

        private System.Collections.Generic.List<string> ParseDriveLetters(string instanceName)
        {
            var letters = new System.Collections.Generic.List<string>();
            var parts = instanceName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                if (part.Length == 2 && part[1] == ':')
                {
                    letters.Add(part + "\\");
                }
            }
            return letters;
        }

        private string GetDiskDisplayName(string instanceName)
        {
            var parts = instanceName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                var index = parts[0];
                var letters = new System.Collections.Generic.List<string>();
                for (int i = 1; i < parts.Length; i++)
                {
                    letters.Add(parts[i]);
                }
                if (letters.Count > 0)
                {
                    return $"磁盘 {index} ({string.Join(" ", letters)})";
                }
                return $"磁盘 {index}";
            }
            return instanceName;
        }

        private int GetDiskIndex(string instanceName)
        {
            var parts = instanceName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && int.TryParse(parts[0], out var idx))
            {
                return idx;
            }
            return -1;
        }

        private void GetPhysicalDiskSpace(System.Collections.Generic.List<string> drives, out float usagePercent)
        {
            usagePercent = 0;
            long totalSize = 0;
            long totalFree = 0;

            foreach (var drivePath in drives)
            {
                try
                {
                    var drive = new DriveInfo(drivePath);
                    if (drive.IsReady)
                    {
                        totalSize += drive.TotalSize;
                        totalFree += drive.TotalFreeSpace;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to get drive space for {drivePath}: {ex.Message}");
                }
            }

            if (totalSize > 0)
            {
                usagePercent = (float)(((double)(totalSize - totalFree) / totalSize) * 100.0);
            }
        }

        private void CalculateNetworkSpeed(out float downloadSpeedKbps, out float uploadSpeedKbps)
        {
            downloadSpeedKbps = 0;
            uploadSpeedKbps = 0;

            try
            {
                DateTime now = DateTime.Now;
                double elapsedSeconds = 0;
                if (_prevNetTime != DateTime.MinValue)
                {
                    elapsedSeconds = (now - _prevNetTime).TotalSeconds;
                }

                float maxDl = 0;
                float maxUl = 0;

                var interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (var ni in interfaces)
                {
                    if (ni.OperationalStatus == OperationalStatus.Up &&
                        ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    {
                        try
                        {
                            var stats = ni.GetIPv4Statistics();
                            long rx = stats.BytesReceived;
                            long tx = stats.BytesSent;

                            if (elapsedSeconds > 0.1 && _prevNetStats.TryGetValue(ni.Id, out var prev))
                            {
                                long rxDiff = rx - prev.Rx;
                                long txDiff = tx - prev.Tx;

                                if (rxDiff >= 0 && txDiff >= 0)
                                {
                                    float dl = (float)((rxDiff / 1024.0) / elapsedSeconds);
                                    float ul = (float)((txDiff / 1024.0) / elapsedSeconds);

                                    // Aggregate by taking the max instead of sum to avoid VPN double-counting
                                    if (dl > maxDl) maxDl = dl;
                                    if (ul > maxUl) maxUl = ul;
                                }
                            }
                            _prevNetStats[ni.Id] = (rx, tx);
                        }
                        catch { }
                    }
                }

                downloadSpeedKbps = maxDl;
                uploadSpeedKbps = maxUl;
                _prevNetTime = now;

                // Track 30s peak
                _netSpeedHistory.Add((now, downloadSpeedKbps, uploadSpeedKbps));
                _netSpeedHistory.RemoveAll(x => (now - x.Time).TotalSeconds > 30);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to calculate network speed: {ex.Message}");
            }
        }

        private void InitializeComputer()
        {
            try
            {
                _computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = true,
                    IsStorageEnabled = true,
                    IsNetworkEnabled = true,
                    IsMotherboardEnabled = true,
                    IsControllerEnabled = true
                };
                _computer.Open();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to open Computer monitoring: {ex.Message}");
            }
        }

        public void ClearWmiDiskCache()
        {
            _cachedWmiDisks = null;
        }

        public void Start()
        {
            if (_pollTask != null && !_pollTask.IsCompleted) return;

            _cts = new CancellationTokenSource();
            _pollTask = Task.Run(() => PollLoop(_cts.Token));
            Debug.WriteLine("MonitorEngine started.");
        }

        public void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                try
                {
                    _pollTask?.Wait(2000);
                }
                catch (AggregateException) { }
                _cts.Dispose();
                _cts = null;
            }
            Debug.WriteLine("MonitorEngine stopped.");
        }

        private async Task PollLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    UpdateMetrics();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error updating metrics: {ex.Message}");
                }

                int delay = SettingsManager.Current.SamplingIntervalMs;
                if (delay < 100) delay = 100; // 最低采样间隔 100ms

                try
                {
                    await Task.Delay(delay, token);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }

        private System.Collections.Generic.Dictionary<int, string> GetWmiDiskModels()
        {
            var mapping = new System.Collections.Generic.Dictionary<int, string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Index, Model FROM Win32_DiskDrive"))
                {
                    foreach (var obj in searcher.Get())
                    {
                        if (obj["Index"] != null && obj["Model"] != null)
                        {
                            int index = Convert.ToInt32(obj["Index"]);
                            string model = obj["Model"].ToString() ?? "";
                            mapping[index] = model;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to query Win32_DiskDrive via WMI: {ex.Message}");
            }
            return mapping;
        }

        private bool IsModelMatch(string name1, string name2)
        {
            if (string.IsNullOrEmpty(name1) || string.IsNullOrEmpty(name2)) return false;
            string clean1 = name1.Replace(" ", "").ToLowerInvariant();
            string clean2 = name2.Replace(" ", "").ToLowerInvariant();
            return clean1.Contains(clean2) || clean2.Contains(clean1);
        }

        private bool IsRealTemperatureSensor(ISensor sensor)
        {
            if (sensor.SensorType != SensorType.Temperature) return false;
            string name = sensor.Name ?? "";
            
            // Filter out threshold/limit sensors
            if (name.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Critical", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Limit", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Threshold", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Max", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Min", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Shut Down", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Failure", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Target", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        private void UpdateMetrics()
        {
            var newMetrics = new HardwareMetrics();

            // 1. 独立运行的自研 Native / OS 指标采集（Bypass LHM）
            newMetrics.CpuUsage = CalculateCpuUsage();

            var memStatus = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(memStatus))
            {
                newMetrics.RamUsagePercent = memStatus.dwMemoryLoad;
                newMetrics.RamTotalGb = memStatus.ullTotalPhys / (1024.0f * 1024.0f * 1024.0f);
                newMetrics.RamUsedGb = (memStatus.ullTotalPhys - memStatus.ullAvailPhys) / (1024.0f * 1024.0f * 1024.0f);
            }

            CalculateNetworkSpeed(out float dl, out float ul);
            newMetrics.NetDownloadSpeedKbps = dl;
            newMetrics.NetUploadSpeedKbps = ul;
            
            float maxDl30s = 0;
            float maxUl30s = 0;
            foreach (var record in _netSpeedHistory)
            {
                if (record.Dl > maxDl30s) maxDl30s = record.Dl;
                if (record.Ul > maxUl30s) maxUl30s = record.Ul;
            }
            newMetrics.NetMaxDownloadSpeedKbps = maxDl30s;
            newMetrics.NetMaxUploadSpeedKbps = maxUl30s;

            UpdateDiskCounters();
            var selectedDisks = SettingsManager.Current.SelectedPhysicalDisks;
            
            // Query WMI disk drive information to map LHM storage to physical disk indices
            // Cache this to avoid calling the slow synchronous WMI query every second
            if (_cachedWmiDisks == null)
            {
                _cachedWmiDisks = GetWmiDiskModels();
            }
            var wmiDisks = _cachedWmiDisks;
            var storageTemps = new System.Collections.Generic.Dictionary<int, float>();
            var usedLhmHardware = new System.Collections.Generic.HashSet<string>();

            // 2. 遍历 LHM 获取温度、频率、电压等传感器信息
            if (_computer != null)
            {
                // First update all LHM hardware
                foreach (var hardware in _computer.Hardware)
                {
                    try
                    {
                        hardware.Update();
                        foreach (var subHardware in hardware.SubHardware)
                        {
                            subHardware.Update();
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error updating hardware {hardware.Name}: {ex.Message}");
                    }
                }

                // Map WMI disks to LHM storage hardware
                foreach (var wmiDisk in wmiDisks)
                {
                    int wmiIndex = wmiDisk.Key;
                    string wmiModel = wmiDisk.Value;

                    IHardware? matchedLhm = null;
                    foreach (var hw in _computer.Hardware)
                    {
                        if (hw.HardwareType == HardwareType.Storage && !usedLhmHardware.Contains(hw.Identifier?.ToString() ?? ""))
                        {
                            if (IsModelMatch(hw.Name, wmiModel))
                            {
                                matchedLhm = hw;
                                break;
                            }
                        }
                    }

                    if (matchedLhm != null)
                    {
                        usedLhmHardware.Add(matchedLhm.Identifier?.ToString() ?? "");

                        float maxTemp = 0;
                        foreach (var sensor in matchedLhm.Sensors)
                        {
                            if (IsRealTemperatureSensor(sensor) && sensor.Value.HasValue)
                            {
                                if (sensor.Value.Value > maxTemp)
                                    maxTemp = sensor.Value.Value;
                            }
                        }
                        foreach (var sub in matchedLhm.SubHardware)
                        {
                            foreach (var sensor in sub.Sensors)
                            {
                                if (IsRealTemperatureSensor(sensor) && sensor.Value.HasValue)
                                {
                                    if (sensor.Value.Value > maxTemp)
                                        maxTemp = sensor.Value.Value;
                                }
                            }
                        }

                        if (maxTemp > 0)
                        {
                            storageTemps[wmiIndex] = maxTemp;
                        }
                    }
                }

                // Fallback for any unmapped LHM storage hardware using LHM ID suffix
                foreach (var hw in _computer.Hardware)
                {
                    if (hw.HardwareType == HardwareType.Storage && !usedLhmHardware.Contains(hw.Identifier?.ToString() ?? ""))
                    {
                        int lhmIndex = -1;
                        var idStr = hw.Identifier?.ToString() ?? "";
                        var lastSlash = idStr.LastIndexOf('/');
                        if (lastSlash >= 0 && lastSlash < idStr.Length - 1)
                        {
                            int.TryParse(idStr.Substring(lastSlash + 1), out lhmIndex);
                        }
                        if (lhmIndex >= 0 && !storageTemps.ContainsKey(lhmIndex))
                        {
                            float maxTemp = 0;
                            foreach (var sensor in hw.Sensors)
                            {
                                if (IsRealTemperatureSensor(sensor) && sensor.Value.HasValue)
                                {
                                    if (sensor.Value.Value > maxTemp)
                                        maxTemp = sensor.Value.Value;
                                }
                            }
                            foreach (var sub in hw.SubHardware)
                            {
                                foreach (var sensor in sub.Sensors)
                                {
                                    if (IsRealTemperatureSensor(sensor) && sensor.Value.HasValue)
                                    {
                                        if (sensor.Value.Value > maxTemp)
                                            maxTemp = sensor.Value.Value;
                                    }
                                }
                            }
                            if (maxTemp > 0)
                            {
                                storageTemps[lhmIndex] = maxTemp;
                            }
                        }
                    }
                }

                // Parse other hardware types (CPU, GPU, Memory, Motherboard)
                foreach (var hardware in _computer.Hardware)
                {
                    switch (hardware.HardwareType)
                    {
                        case HardwareType.Cpu:
                            ParseCpu(hardware, newMetrics);
                            break;
                        case HardwareType.GpuNvidia:
                        case HardwareType.GpuAmd:
                        case HardwareType.GpuIntel:
                            ParseGpu(hardware, newMetrics);
                            break;
                        case HardwareType.Memory:
                            ParseMemory(hardware, newMetrics);
                            break;
                        case HardwareType.Motherboard:
                            ParseMotherboard(hardware, newMetrics);
                            break;
                    }
                }
            }

            // 3. 多物理硬盘数据组装
            float totalReadSpeed = 0;
            float totalWriteSpeed = 0;
            float maxDiskTemp = 0;
            float totalUsagePercent = 0;
            int validDiskCount = 0;

            foreach (var disk in selectedDisks)
            {
                var metric = new DiskMetric { InstanceName = disk };
                metric.DisplayName = GetDiskDisplayName(disk);

                float readSpeed = 0;
                float writeSpeed = 0;
                if (_physicalDiskCounters.TryGetValue(disk, out var pair))
                {
                    try { readSpeed = pair.Read.NextValue() / (1024.0f * 1024.0f); } catch { }
                    try { writeSpeed = pair.Write.NextValue() / (1024.0f * 1024.0f); } catch { }
                }
                metric.ReadSpeed = readSpeed;
                metric.WriteSpeed = writeSpeed;
                totalReadSpeed += readSpeed;
                totalWriteSpeed += writeSpeed;

                var drives = ParseDriveLetters(disk);
                GetPhysicalDiskSpace(drives, out var usage);
                metric.UsagePercent = usage;
                totalUsagePercent += usage;
                validDiskCount++;

                int diskIndex = GetDiskIndex(disk);
                if (diskIndex >= 0 && storageTemps.TryGetValue(diskIndex, out var temp))
                {
                    metric.Temperature = temp;
                    if (temp > maxDiskTemp) maxDiskTemp = temp;
                }
                else
                {
                    metric.Temperature = 0;
                }

                newMetrics.Disks.Add(metric);
            }

            // legacy 字段填充，保证兼容
            newMetrics.DiskReadSpeed = totalReadSpeed;
            newMetrics.DiskWriteSpeed = totalWriteSpeed;
            newMetrics.DiskUsagePercent = validDiskCount > 0 ? totalUsagePercent / validDiskCount : 0;
            newMetrics.DiskTemp = maxDiskTemp;

            // 估算整机功耗
            newMetrics.TotalPower = newMetrics.CpuPower + newMetrics.GpuPower + (float)SettingsManager.Current.OffsetPowerW;

            lock (_metricsLock)
            {
                _latestMetrics = newMetrics;
            }

            MetricsUpdated?.Invoke(newMetrics);
        }

        private void ParseCpu(IHardware cpu, HardwareMetrics metrics)
        {
            float totalCoreTemp = 0;
            int coreTempCount = 0;

            float fallbackTemp = 0;
            float maxCoreClock = 0; // 取所有核心最高频率（反映睿频）
            float fallbackClock = 0;
            float fallbackPower = 0;

            foreach (var sensor in cpu.Sensors)
            {
                if (sensor.Value == null) continue;

                if (sensor.SensorType == SensorType.Temperature)
                {
                    if (fallbackTemp == 0) fallbackTemp = sensor.Value.Value;

                    if (sensor.Name.Contains("Core (Average)", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.CpuTemp = sensor.Value.Value;
                    }
                    else if (sensor.Name.Contains("CPU Package", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.CpuHotspot = sensor.Value.Value;
                        if (metrics.CpuTemp == 0) metrics.CpuTemp = sensor.Value.Value;
                    }
                    else if (sensor.Name.Contains("Core #", StringComparison.OrdinalIgnoreCase))
                    {
                        totalCoreTemp += sensor.Value.Value;
                        coreTempCount++;
                    }
                }
                else if (sensor.SensorType == SensorType.Power)
                {
                    if (fallbackPower == 0) fallbackPower = sensor.Value.Value;

                    if (sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.CpuPower = sensor.Value.Value;
                    }
                }
                else if (sensor.SensorType == SensorType.Clock)
                {
                    float val = sensor.Value.Value;
                    if (fallbackClock == 0) fallbackClock = val;

                    // 记录所有核心中的最高频率，以体现睿频
                    if (sensor.Name.Contains("Core #", StringComparison.OrdinalIgnoreCase) ||
                        sensor.Name.Contains("CPU Core", StringComparison.OrdinalIgnoreCase) ||
                        sensor.Name.Contains("Core Clock", StringComparison.OrdinalIgnoreCase) ||
                        sensor.Name.Contains("CPU Clock", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val > maxCoreClock) maxCoreClock = val;
                    }
                }
                // CPU 电压：已移除
            }

            // --- 后备逻辑 (Fallbacks) ---

            // CPU 温度
            if (metrics.CpuTemp == 0)
            {
                if (coreTempCount > 0) metrics.CpuTemp = totalCoreTemp / coreTempCount;
                else metrics.CpuTemp = fallbackTemp;
            }

            // CPU 热点温度
            if (metrics.CpuHotspot == 0)
            {
                metrics.CpuHotspot = metrics.CpuTemp + 5.0f; // 估算热点偏置
            }

            // CPU 功率
            if (metrics.CpuPower == 0)
            {
                metrics.CpuPower = fallbackPower;
            }

            // CPU 频率：优先用 LHM 中各核心最高值（睿频），后备用性能计数器（只报标称频率）
            if (maxCoreClock > 0)
            {
                metrics.CpuClock = maxCoreClock;
            }
            else if (_cpuFreqCounter != null)
            {
                try
                {
                    float freq = _cpuFreqCounter.NextValue();
                    if (freq > 0) metrics.CpuClock = freq;
                }
                catch { }
            }
            if (metrics.CpuClock == 0)
            {
                metrics.CpuClock = fallbackClock;
            }
        }

        private void ParseGpu(IHardware gpu, HardwareMetrics metrics)
        {
            foreach (var sensor in gpu.Sensors)
            {
                if (sensor.Value == null) continue;

                if (sensor.SensorType == SensorType.Temperature)
                {
                    if (sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuTemp = sensor.Value.Value;
                    }
                    else if (sensor.Name.Contains("GPU Hotspot", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuHotspot = sensor.Value.Value;
                    }
                }
                else if (sensor.SensorType == SensorType.Load)
                {
                    if (sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuUsage = sensor.Value.Value;
                    }
                    else if (sensor.Name.Contains("GPU Memory", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuVramLoad = sensor.Value.Value;
                    }
                }
                else if (sensor.SensorType == SensorType.Power && 
                         (sensor.Name.Contains("GPU Package", StringComparison.OrdinalIgnoreCase) || 
                          sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                          sensor.Name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase) ||
                          sensor.Name.Contains("GPU Draw", StringComparison.OrdinalIgnoreCase)))
                {
                    metrics.GpuPower = sensor.Value.Value;
                }
                else if (sensor.SensorType == SensorType.Clock)
                {
                    if (sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuCoreClock = sensor.Value.Value;
                    }
                    else if (sensor.Name.Contains("GPU Memory", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuMemClock = sensor.Value.Value;
                    }
                }
                else if (sensor.SensorType == SensorType.Voltage && sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                {
                    metrics.GpuVoltage = sensor.Value.Value;
                }
                else if (sensor.SensorType == SensorType.SmallData)
                {
                    if (sensor.Name.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuVramUsedGb = sensor.Value.Value / 1024.0f; // MB to GB
                    }
                    else if (sensor.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase))
                    {
                        metrics.GpuVramTotalGb = sensor.Value.Value / 1024.0f;
                    }
                }
                else if (sensor.SensorType == SensorType.Fan && sensor.Name.Contains("GPU Fan", StringComparison.OrdinalIgnoreCase))
                {
                    metrics.GpuFanRpm = sensor.Value.Value;
                }
            }

            if (metrics.GpuHotspot == 0)
            {
                metrics.GpuHotspot = metrics.GpuTemp + 8.0f; // 估算热点
            }

            if (metrics.GpuVramTotalGb > 0 && metrics.GpuVramUsedGb > 0 && metrics.GpuVramLoad == 0)
            {
                metrics.GpuVramLoad = (metrics.GpuVramUsedGb / metrics.GpuVramTotalGb) * 100.0f;
            }
        }

        private void ParseMemory(IHardware memory, HardwareMetrics metrics)
        {
            foreach (var sensor in memory.Sensors)
            {
                if (sensor.Value == null) continue;

                if (IsRealTemperatureSensor(sensor))
                {
                    if (sensor.Value.Value > metrics.RamTemp)
                    {
                        metrics.RamTemp = sensor.Value.Value;
                    }
                }
            }
        }

        private void ParseMotherboard(IHardware motherboard, HardwareMetrics metrics)
        {
            metrics.MotherboardFans.Clear();
            int cpuFanCount = 0;
            int chassisFanCount = 0;

            // 遍历主板及其子硬件（如 SuperIO 芯片）以获取风扇转速
            void ScanMotherboardSensors(IHardware hw)
            {
                foreach (var sensor in hw.Sensors)
                {
                    if (sensor.Value == null) continue;

                    if (sensor.SensorType == SensorType.Fan)
                    {
                        float val = sensor.Value.Value;
                        if (val > 0)
                        {
                            string name = sensor.Name ?? "";
                            bool isCpuFan = name.Contains("CPU", StringComparison.OrdinalIgnoreCase) || 
                                            (name.Equals("Fan #1", StringComparison.OrdinalIgnoreCase) && cpuFanCount == 0);
                            
                            string displayName;
                            if (isCpuFan)
                            {
                                cpuFanCount++;
                                displayName = cpuFanCount > 1 ? $"CPU风扇{cpuFanCount}" : "CPU风扇";
                                if (metrics.CpuFanRpm == 0)
                                {
                                    metrics.CpuFanRpm = val;
                                }
                            }
                            else
                            {
                                chassisFanCount++;
                                displayName = $"机箱风扇{chassisFanCount}";
                                if (metrics.SysFanRpm == 0)
                                {
                                    metrics.SysFanRpm = val;
                                }
                            }

                            metrics.MotherboardFans.Add(new FanMetric
                            {
                                Name = displayName,
                                Value = val
                            });
                        }
                    }
                }
                foreach (var sub in hw.SubHardware)
                {
                    sub.Update();
                    ScanMotherboardSensors(sub);
                }
            }

            ScanMotherboardSensors(motherboard);
        }

        public void Dispose()
        {
            Stop();
            try
            {
                _computer?.Close();
            }
            catch { }

            try
            {
                _cpuFreqCounter?.Dispose();
            }
            catch { }

            foreach (var pair in _physicalDiskCounters.Values)
            {
                try { pair.Read?.Dispose(); } catch { }
                try { pair.Write?.Dispose(); } catch { }
            }
            _physicalDiskCounters.Clear();
        }
    }
}
