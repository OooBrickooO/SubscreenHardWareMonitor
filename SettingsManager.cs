using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HardwareMonitor
{
    public class ElementPosition
    {
        public double Left { get; set; } = 10;
        public double Bottom { get; set; } = 10;
        public double Width { get; set; } = 495;
        public double Height { get; set; } = 280;
        public double FontSize { get; set; } = 12; // 默认字体大小
    }

    public class HardwareWarningSettings
    {
        public bool Enabled { get; set; } = false;
        // Temperature thresholds: [Blue/Green Boundary, Green/Yellow Boundary, Yellow/Red Boundary]
        public float[] TempThresholds { get; set; } = new float[] { 40f, 80f, 90f };
        // Usage thresholds: [Blue/Green Boundary, Green/Yellow Boundary, Yellow/Red Boundary]
        public float[] UsageThresholds { get; set; } = new float[] { 20f, 80f, 90f };
    }

    public class MetricSettings
    {
        // Warnings
        public HardwareWarningSettings CpuWarning { get; set; } = new HardwareWarningSettings();
        public HardwareWarningSettings GpuWarning { get; set; } = new HardwareWarningSettings();
        public HardwareWarningSettings RamWarning { get; set; } = new HardwareWarningSettings();
        public HardwareWarningSettings DiskWarning { get; set; } = new HardwareWarningSettings { TempThresholds = new float[] { 40f, 55f, 65f } };

        // CPU
        public bool CpuEnabled { get; set; } = true;
        public bool CpuFreqEnabled { get; set; } = true;
        public bool CpuUsageEnabled { get; set; } = true;
        public bool CpuTempEnabled { get; set; } = true;
        public bool CpuVoltageEnabled { get; set; } = false; // 已确认数据不可靠，默认禁用
        public bool CpuHotspotEnabled { get; set; } = true;

        // GPU
        public bool GpuEnabled { get; set; } = true;
        public bool GpuFreqEnabled { get; set; } = true;
        public bool GpuUsageEnabled { get; set; } = true;
        public bool GpuTempEnabled { get; set; } = true;
        public bool GpuVoltageEnabled { get; set; } = true;
        public bool GpuHotspotEnabled { get; set; } = true;
        public bool GpuVramFreqEnabled { get; set; } = true;
        public bool GpuVramUsageEnabled { get; set; } = true;

        // RAM & Fan
        public bool RamEnabled { get; set; } = true;
        public bool RamUsageEnabled { get; set; } = true;
        public bool RamTempEnabled { get; set; } = true;
        public bool FanRpmEnabled { get; set; } = true;

        // Disk
        public bool DiskEnabled { get; set; } = false;
        public bool DiskUsageEnabled { get; set; } = true;
        public bool DiskTempEnabled { get; set; } = true;
        public bool DiskSpeedEnabled { get; set; } = true;

        // Net
        public bool NetworkEnabled { get; set; } = false;
        public bool NetworkSpeedEnabled { get; set; } = true;

        // SimpSche
        public bool SimpScheEnabled { get; set; } = false;

        // Common
        public bool TotalPowerEnabled { get; set; } = true;
        public bool ChartEnabled { get; set; } = true;
        public bool ProgressBarEnabled { get; set; } = true;

        // Independent switches for chart/progress bar
        public bool CpuTempChartEnabled { get; set; } = true;
        public bool CpuClockChartEnabled { get; set; } = true;
        public bool CpuPowerChartEnabled { get; set; } = true;
        public bool CpuBarEnabled { get; set; } = true;
        public bool GpuTempChartEnabled { get; set; } = true;
        public bool GpuClockChartEnabled { get; set; } = true;
        public bool GpuPowerChartEnabled { get; set; } = true;
        public bool GpuBarEnabled { get; set; } = true;
        public bool RamBarEnabled { get; set; } = true;
        public bool TotalPowerChartEnabled { get; set; } = true;
        public bool DiskChartEnabled { get; set; } = true;
        public bool NetworkChartEnabled { get; set; } = true;
        public double DiskChartHeight { get; set; } = 80;
        public double DiskScrollHeight { get; set; } = 45; // -1 代表自适应，正数代表固定高度
    }

    public class AppSettings
    {
        public int SamplingIntervalMs { get; set; } = 1000;
        public int UiRefreshRate { get; set; } = 60; // 1-60 FPS
        public double OffsetPowerW { get; set; } = 82.0;
        public double CardCornerRadius { get; set; } = 8.0; // 圆角曲率自适应设置
        public string LayoutMode { get; set; } = "Portrait"; // Portrait (515x1920) or Landscape (1920x515)
        
        public string ThemeMode { get; set; } = "System"; // System, Dark, Light
        public string AccentColor { get; set; } = "#00ADB5"; // Hex value for color customization
        
        public bool IsCustomLayout { get; set; } = false; // 是否开启自定义布局 Canvas
        public bool IsLayoutLocked { get; set; } = false;  // 是否锁定拖拽
        
        public bool IsClickThrough { get; set; } = false;
        public bool IsAlwaysOnTop { get; set; } = false;
        public bool IsStartWithWindows { get; set; } = false;
        public double WindowX { get; set; } = 100;
        public double WindowY { get; set; } = 100;
        public double WindowOpacity { get; set; } = 0.85;

        public string TargetScreenDeviceName { get; set; } = "";
        public string WindowSizeMode { get; set; } = "Preset"; // AutoFit, Preset, Custom
        public double CustomWindowWidth { get; set; } = 1920;
        public double CustomWindowHeight { get; set; } = 515;
        
        public MetricSettings Metrics { get; set; } = new MetricSettings();
        
        // 各个模块在 Canvas 中的坐标 (左下角为原点进行定位)
        public Dictionary<string, ElementPosition> LayoutPositions { get; set; } = new Dictionary<string, ElementPosition>();

        public List<string> SelectedPhysicalDisks { get; set; } = new List<string>();
    }

    public static class SettingsManager
    {
        private static readonly string SettingsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HardwareMonitor副屏",
            "settings.json"
        );

        public static AppSettings Current { get; private set; } = new AppSettings();

        static SettingsManager()
        {
            Load();
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    string json = File.ReadAllText(SettingsFilePath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null)
                    {
                        Current = settings;
                        if (Current.Metrics == null)
                        {
                            Current.Metrics = new MetricSettings();
                        }
                        if (Current.Metrics.DiskChartHeight <= 0)
                        {
                            Current.Metrics.DiskChartHeight = 80;
                        }
                        if (Current.Metrics.DiskScrollHeight <= 0 && Current.Metrics.DiskScrollHeight != -1)
                        {
                            Current.Metrics.DiskScrollHeight = 45;
                        }
                        EnsureDefaultSelectedDisks(Current);
                        EnsureDefaultLayoutPositions(Current);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load settings: {ex.Message}");
            }

            Current = new AppSettings();
            EnsureDefaultSelectedDisks(Current);
            EnsureDefaultLayoutPositions(Current);
        }

        private static void EnsureDefaultSelectedDisks(AppSettings settings)
        {
            if (settings.SelectedPhysicalDisks == null)
            {
                settings.SelectedPhysicalDisks = new List<string>();
            }

            if (settings.SelectedPhysicalDisks.Count == 0)
            {
                try
                {
                    var category = new System.Diagnostics.PerformanceCounterCategory("PhysicalDisk");
                    var instances = category.GetInstanceNames();
                    var list = new List<string>();
                    foreach (var inst in instances)
                    {
                        if (inst != "_Total")
                        {
                            list.Add(inst);
                        }
                    }
                    list.Sort();
                    settings.SelectedPhysicalDisks.AddRange(list);
                }
                catch
                {
                    settings.SelectedPhysicalDisks.Add("0 C:");
                }
            }
        }

        private static void EnsureDefaultLayoutPositions(AppSettings settings)
        {
            if (settings.LayoutPositions == null)
            {
                settings.LayoutPositions = new Dictionary<string, ElementPosition>();
            }

            string[] cards = new[] { "CardCpu", "CardGpu", "CardRam", "CardFan", "CardPower", "CardDisk", "CardNetwork", "CardSimpSche" };
            double initialBottom = 1600; // 默认垂直排版初始高度（底部起算，从高到低排列）
            
            foreach (var card in cards)
            {
                if (!settings.LayoutPositions.ContainsKey(card))
                {
                    settings.LayoutPositions[card] = new ElementPosition
                    {
                        Left = 10,
                        Bottom = initialBottom,
                        Width = 495,
                        Height = card == "CardSimpSche" ? 120 : 280,
                        FontSize = 12
                    };
                    initialBottom -= card == "CardSimpSche" ? 135 : 295; // 间距 15 像素
                }
                else
                {
                    // 兼容旧版本 settings.json 缺失 FontSize 反序列化为 0 的情况
                    if (settings.LayoutPositions[card].FontSize <= 0)
                    {
                        settings.LayoutPositions[card].FontSize = 12;
                    }
                }
            }
        }

        public static void ResetToDefault()
        {
            Current = new AppSettings();
            EnsureDefaultSelectedDisks(Current);
            EnsureDefaultLayoutPositions(Current);
            Save();
        }

        public static void Save()
        {
            try
            {
                string? directory = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(Current, options);
                File.WriteAllText(SettingsFilePath, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
            }
        }
    }
}
