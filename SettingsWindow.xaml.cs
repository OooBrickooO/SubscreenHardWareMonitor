using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HardwareMonitor
{
    public partial class SettingsWindow : Window
    {
        public static event Action? SettingsApplied;

        private readonly string _originalSettingsJson = "";
        private bool _isSaved = false;
        private bool _isInitializing = true;

        public SettingsWindow()
        {
            InitializeComponent();
            
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };
                _originalSettingsJson = System.Text.Json.JsonSerializer.Serialize(SettingsManager.Current, options);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to backup settings: {ex.Message}");
            }

            LoadSettingsToUI();
            _isInitializing = false;

            // Hook up logical tree event listeners for live updates
            HookUpEventsLogical(this);
        }

        private void LoadSettingsToUI()
        {
            var settings = SettingsManager.Current;

            // --- 常规设置 ---
            if (settings.LayoutMode == "Landscape") RadioLandscape.IsChecked = true;
            else RadioPortrait.IsChecked = true;

            SliderOpacity.Value = settings.WindowOpacity;
            TxtOpacityValue.Text = $"{(int)(settings.WindowOpacity * 100)}%";
            ChkAlwaysOnTop.IsChecked = settings.IsAlwaysOnTop;
            ChkClickThrough.IsChecked = settings.IsClickThrough;
            ChkStartWithWindows.IsChecked = settings.IsStartWithWindows;

            // Populate ComboScreen with all available monitors
            ComboScreen.Items.Clear();
            var screens = System.Windows.Forms.Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var scr = screens[i];
                var name = $"屏幕 {i + 1} ({(scr.Primary ? "主" : "副")}, {scr.Bounds.Width}x{scr.Bounds.Height})";
                var item = new ComboBoxItem
                {
                    Content = name,
                    Tag = scr.DeviceName
                };
                ComboScreen.Items.Add(item);
                if (scr.DeviceName == settings.TargetScreenDeviceName)
                {
                    ComboScreen.SelectedItem = item;
                }
            }
            if (ComboScreen.SelectedItem == null && ComboScreen.Items.Count > 0)
            {
                var point = new System.Drawing.Point((int)settings.WindowX, (int)settings.WindowY);
                var currentScr = System.Windows.Forms.Screen.FromPoint(point) ?? System.Windows.Forms.Screen.PrimaryScreen;
                foreach (ComboBoxItem item in ComboScreen.Items)
                {
                    if (item.Tag?.ToString() == currentScr?.DeviceName)
                    {
                        ComboScreen.SelectedItem = item;
                        break;
                    }
                }
                if (ComboScreen.SelectedItem == null)
                {
                    ComboScreen.SelectedIndex = 0;
                }
            }

            // Sizing Mode selection
            foreach (ComboBoxItem item in ComboSizeMode.Items)
            {
                if (item.Tag?.ToString() == settings.WindowSizeMode)
                {
                    ComboSizeMode.SelectedItem = item;
                    break;
                }
            }
            if (ComboSizeMode.SelectedItem == null) ComboSizeMode.SelectedIndex = 1; // Default to Preset

            TxtCustomWidth.Text = settings.CustomWindowWidth.ToString("F0");
            TxtCustomHeight.Text = settings.CustomWindowHeight.ToString("F0");
            GridCustomSize.Visibility = (settings.WindowSizeMode == "Custom") ? Visibility.Visible : Visibility.Collapsed;

            TxtInterval.Text = settings.SamplingIntervalMs.ToString();
            TxtUiRefresh.Text = settings.UiRefreshRate.ToString();
            TxtPowerOffset.Text = settings.OffsetPowerW.ToString();
            TxtCardCornerRadius.Text = settings.CardCornerRadius.ToString();

            // Theme Mode selection
            foreach (ComboBoxItem item in ComboTheme.Items)
            {
                if (item.Tag?.ToString() == settings.ThemeMode)
                {
                    ComboTheme.SelectedItem = item;
                    break;
                }
            }
            if (ComboTheme.SelectedItem == null) ComboTheme.SelectedIndex = 0;

            // Accent Color selection
            bool presetFound = false;
            foreach (ComboBoxItem item in ComboAccentPreset.Items)
            {
                if (item.Tag?.ToString() == settings.AccentColor)
                {
                    ComboAccentPreset.SelectedItem = item;
                    presetFound = true;
                    break;
                }
            }

            if (presetFound)
            {
                GridCustomColor.Visibility = Visibility.Collapsed;
            }
            else
            {
                foreach (ComboBoxItem item in ComboAccentPreset.Items)
                {
                    if (item.Tag?.ToString() == "Custom")
                    {
                        ComboAccentPreset.SelectedItem = item;
                        break;
                    }
                }
                GridCustomColor.Visibility = Visibility.Visible;
                TxtCustomColor.Text = settings.AccentColor;
            }

            // --- 指标开关 ---
            // CPU
            ChkCpu.IsChecked = settings.Metrics.CpuEnabled;
            ChkCpuFreq.IsChecked = settings.Metrics.CpuFreqEnabled;
            ChkCpuUsage.IsChecked = settings.Metrics.CpuUsageEnabled;
            ChkCpuTemp.IsChecked = settings.Metrics.CpuTempEnabled;
            // CPU Voltage monitoring removed
            ChkCpuHotspot.IsChecked = settings.Metrics.CpuHotspotEnabled;
            ChkCpuTempChart.IsChecked = settings.Metrics.CpuTempChartEnabled;
            ChkCpuClockChart.IsChecked = settings.Metrics.CpuClockChartEnabled;
            ChkCpuPowerChart.IsChecked = settings.Metrics.CpuPowerChartEnabled;
            ChkCpuBar.IsChecked = settings.Metrics.CpuBarEnabled;
            ChkCpuWarningColor.IsChecked = settings.Metrics.CpuWarning.Enabled;

            // GPU
            ChkGpu.IsChecked = settings.Metrics.GpuEnabled;
            ChkGpuFreq.IsChecked = settings.Metrics.GpuFreqEnabled;
            ChkGpuUsage.IsChecked = settings.Metrics.GpuUsageEnabled;
            ChkGpuTemp.IsChecked = settings.Metrics.GpuTempEnabled;
            ChkGpuVoltage.IsChecked = settings.Metrics.GpuVoltageEnabled;
            ChkGpuHotspot.IsChecked = settings.Metrics.GpuHotspotEnabled;
            ChkGpuVramFreq.IsChecked = settings.Metrics.GpuVramFreqEnabled;
            ChkGpuVramUsage.IsChecked = settings.Metrics.GpuVramUsageEnabled;
            ChkGpuTempChart.IsChecked = settings.Metrics.GpuTempChartEnabled;
            ChkGpuClockChart.IsChecked = settings.Metrics.GpuClockChartEnabled;
            ChkGpuPowerChart.IsChecked = settings.Metrics.GpuPowerChartEnabled;
            ChkGpuBar.IsChecked = settings.Metrics.GpuBarEnabled;
            ChkGpuWarningColor.IsChecked = settings.Metrics.GpuWarning.Enabled;

            // RAM, Disk, Net & Common
            ChkRam.IsChecked = settings.Metrics.RamEnabled;
            ChkRamTemp.IsChecked = settings.Metrics.RamTempEnabled;
            ChkRamBar.IsChecked = settings.Metrics.RamBarEnabled;
            ChkRamWarningColor.IsChecked = settings.Metrics.RamWarning.Enabled;

            ChkDisk.IsChecked = settings.Metrics.DiskEnabled;
            PopulateDiskSelectionPanel();
            UpdateDiskSelectionPanelVisibility();
            ChkDiskSpeed.IsChecked = settings.Metrics.DiskSpeedEnabled;
            ChkDiskChart.IsChecked = settings.Metrics.DiskChartEnabled;
            ChkDiskWarningColor.IsChecked = settings.Metrics.DiskWarning.Enabled;
            TxtDiskChartHeight.Text = settings.Metrics.DiskChartHeight.ToString("F0");
            TxtDiskScrollHeight.Text = settings.Metrics.DiskScrollHeight.ToString("F0");
            UpdateDiskHeightAdjustVisibility();

            ChkNetwork.IsChecked = settings.Metrics.NetworkEnabled;
            ChkNetworkSpeed.IsChecked = settings.Metrics.NetworkSpeedEnabled;
            ChkNetworkChart.IsChecked = settings.Metrics.NetworkChartEnabled;
            ChkFan.IsChecked = settings.Metrics.FanRpmEnabled;
            ChkTotalPower.IsChecked = settings.Metrics.TotalPowerEnabled;
            ChkTotalPowerChart.IsChecked = settings.Metrics.TotalPowerChartEnabled;
            ChkSimpSche.IsChecked = settings.Metrics.SimpScheEnabled;

            // --- 自定义坐标 ---
            ChkCustomLayout.IsChecked = settings.IsCustomLayout;
            ChkLayoutLocked.IsChecked = settings.IsLayoutLocked;
            UpdateLayoutInputStates();

            LoadCoordinates(settings.LayoutPositions);
        }

        public void LoadCoordinates(Dictionary<string, ElementPosition> positions)
        {
            if (positions.TryGetValue("CardCpu", out var cpu)) { TxtCpuX.Text = cpu.Left.ToString("F0"); TxtCpuY.Text = cpu.Bottom.ToString("F0"); TxtCpuW.Text = cpu.Width.ToString("F0"); TxtCpuH.Text = cpu.Height.ToString("F0"); TxtCpuFontSize.Text = cpu.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardGpu", out var gpu)) { TxtGpuX.Text = gpu.Left.ToString("F0"); TxtGpuY.Text = gpu.Bottom.ToString("F0"); TxtGpuW.Text = gpu.Width.ToString("F0"); TxtGpuH.Text = gpu.Height.ToString("F0"); TxtGpuFontSize.Text = gpu.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardRam", out var ram)) { TxtRamX.Text = ram.Left.ToString("F0"); TxtRamY.Text = ram.Bottom.ToString("F0"); TxtRamW.Text = ram.Width.ToString("F0"); TxtRamH.Text = ram.Height.ToString("F0"); TxtRamFontSize.Text = ram.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardFan", out var fan)) { TxtFanX.Text = fan.Left.ToString("F0"); TxtFanY.Text = fan.Bottom.ToString("F0"); TxtFanW.Text = fan.Width.ToString("F0"); TxtFanH.Text = fan.Height.ToString("F0"); TxtFanFontSize.Text = fan.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardPower", out var pwr)) { TxtPowerX.Text = pwr.Left.ToString("F0"); TxtPowerY.Text = pwr.Bottom.ToString("F0"); TxtPowerW.Text = pwr.Width.ToString("F0"); TxtPowerH.Text = pwr.Height.ToString("F0"); TxtPowerFontSize.Text = pwr.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardDisk", out var disk)) { TxtDiskX.Text = disk.Left.ToString("F0"); TxtDiskY.Text = disk.Bottom.ToString("F0"); TxtDiskW.Text = disk.Width.ToString("F0"); TxtDiskH.Text = disk.Height.ToString("F0"); TxtDiskFontSize.Text = disk.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardNetwork", out var net)) { TxtNetX.Text = net.Left.ToString("F0"); TxtNetY.Text = net.Bottom.ToString("F0"); TxtNetW.Text = net.Width.ToString("F0"); TxtNetH.Text = net.Height.ToString("F0"); TxtNetFontSize.Text = net.FontSize.ToString("F0"); }
            if (positions.TryGetValue("CardSimpSche", out var simpsche)) { TxtSimpScheX.Text = simpsche.Left.ToString("F0"); TxtSimpScheY.Text = simpsche.Bottom.ToString("F0"); TxtSimpScheW.Text = simpsche.Width.ToString("F0"); TxtSimpScheH.Text = simpsche.Height.ToString("F0"); TxtSimpScheFontSize.Text = simpsche.FontSize.ToString("F0"); }
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }

        private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtOpacityValue != null) TxtOpacityValue.Text = $"{(int)(e.NewValue * 100)}%";
        }

        private void ChkCustomLayout_Changed(object sender, RoutedEventArgs e)
        {
            if (ChkCustomLayout != null)
            {
                UpdateLayoutInputStates();

                if (ChkCustomLayout.IsChecked == true)
                {
                    var settings = SettingsManager.Current;
                    // If switching to custom layout from automatic layout
                    if (!settings.IsCustomLayout)
                    {
                        var mainWin = System.Windows.Application.Current.MainWindow as MainWindow;
                        if (mainWin != null)
                        {
                            var currentActualPositions = new Dictionary<string, ElementPosition>();
                            
                            var cardList = new List<(string Name, FrameworkElement Card)>
                            {
                                ("CardCpu", mainWin.CardCpu),
                                ("CardGpu", mainWin.CardGpu),
                                ("CardRam", mainWin.CardRam),
                                ("CardFan", mainWin.CardFan),
                                ("CardPower", mainWin.CardPower),
                                ("CardDisk", mainWin.CardDisk),
                                ("CardNetwork", mainWin.CardNetwork),
                                ("CardSimpSche", mainWin.CardSimpSche)
                            };

                            foreach (var item in cardList)
                            {
                                var card = item.Card;
                                if (card != null)
                                {
                                    double left = Canvas.GetLeft(card);
                                    if (double.IsNaN(left)) left = 0;
                                    double bottom = Canvas.GetBottom(card);
                                    if (double.IsNaN(bottom)) bottom = 0;
                                    double width = card.Width;
                                    if (double.IsNaN(width)) width = card.ActualWidth;
                                    double height = card.Height;
                                    if (double.IsNaN(height)) height = card.ActualHeight;

                                    currentActualPositions[item.Name] = new ElementPosition
                                    {
                                        Left = left,
                                        Bottom = bottom,
                                        Width = width,
                                        Height = height,
                                        FontSize = settings.LayoutPositions.TryGetValue(item.Name, out var existingPos) ? existingPos.FontSize : 12
                                    };
                                }
                            }
                            LoadCoordinates(currentActualPositions);
                        }
                    }
                }
            }
        }

        private void UpdateLayoutInputStates()
        {
            if (ChkCustomLayout == null) return;
            
            bool customLayoutEnabled = ChkCustomLayout.IsChecked == true;
            
            var coordTextBoxes = new[]
            {
                TxtCpuX, TxtCpuY, TxtCpuW, TxtCpuH,
                TxtGpuX, TxtGpuY, TxtGpuW, TxtGpuH,
                TxtRamX, TxtRamY, TxtRamW, TxtRamH,
                TxtPowerX, TxtPowerY, TxtPowerW, TxtPowerH,
                TxtDiskX, TxtDiskY, TxtDiskW, TxtDiskH,
                TxtNetX, TxtNetY, TxtNetW, TxtNetH,
                TxtFanX, TxtFanY, TxtFanW, TxtFanH,
                TxtSimpScheX, TxtSimpScheY, TxtSimpScheW, TxtSimpScheH
            };
            
            foreach (var tb in coordTextBoxes)
            {
                if (tb != null)
                {
                    tb.IsEnabled = customLayoutEnabled;
                }
            }

            var fontTextBoxes = new[]
            {
                TxtCpuFontSize, TxtGpuFontSize, TxtRamFontSize,
                TxtPowerFontSize, TxtDiskFontSize, TxtNetFontSize, TxtFanFontSize,
                TxtSimpScheFontSize
            };
            
            foreach (var tb in fontTextBoxes)
            {
                if (tb != null)
                {
                    tb.IsEnabled = true;
                }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void HookUpEventsLogical(object parent)
        {
            if (parent is DependencyObject depObj)
            {
                if (depObj == PanelDiskSelection) return;

                if (depObj is System.Windows.Controls.CheckBox cb)
                {
                    cb.Click += (s, e) => LiveUpdate();
                }
                else if (depObj is System.Windows.Controls.RadioButton rb)
                {
                    rb.Click += (s, e) => LiveUpdate();
                }
                else if (depObj is System.Windows.Controls.ComboBox combo)
                {
                    combo.SelectionChanged += (s, e) => LiveUpdate();
                }
                else if (depObj is System.Windows.Controls.Slider slider)
                {
                    slider.ValueChanged += (s, e) => LiveUpdate();
                }
                else if (depObj is System.Windows.Controls.TextBox tb)
                {
                    tb.TextChanged += (s, e) => LiveUpdate();
                }

                foreach (var child in LogicalTreeHelper.GetChildren(depObj))
                {
                    HookUpEventsLogical(child);
                }
            }
        }

        private void LiveUpdate()
        {
            if (_isInitializing) return;
            if (ApplyUiSettingsToMemory(false))
            {
                SettingsApplied?.Invoke();
            }
        }

        private bool ApplyUiSettingsToMemory(bool showErrors)
        {
            // 校验基础输入
            if (!int.TryParse(TxtInterval.Text, out int interval) || interval < 100 || interval > 10000)
            {
                if (showErrors) System.Windows.MessageBox.Show("采样间隔必须是 100 到 10000 毫秒之间的整数。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!int.TryParse(TxtUiRefresh.Text, out int uiRefresh) || uiRefresh < 1 || uiRefresh > 60)
            {
                if (showErrors) System.Windows.MessageBox.Show("UI 刷新率必须是 1 到 60 FPS 之间的整数。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!double.TryParse(TxtPowerOffset.Text, out double powerOffset) || powerOffset < 0 || powerOffset > 1000)
            {
                if (showErrors) System.Windows.MessageBox.Show("功耗偏置必须是 0 到 1000 瓦特之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!double.TryParse(TxtCardCornerRadius.Text, out double cardCornerRadius) || cardCornerRadius < 0 || cardCornerRadius > 20)
            {
                if (showErrors) System.Windows.MessageBox.Show("圆角半径必须是 0 到 20 之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!double.TryParse(TxtDiskChartHeight.Text, out double diskChartHeight) || diskChartHeight < 30 || diskChartHeight > 200)
            {
                if (showErrors) System.Windows.MessageBox.Show("磁盘折线图高度必须是 30 到 200 之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!double.TryParse(TxtDiskScrollHeight.Text, out double diskScrollHeight) || (diskScrollHeight < 30 || diskScrollHeight > 300) && diskScrollHeight != -1)
            {
                if (showErrors) System.Windows.MessageBox.Show("磁盘分区滚动总高必须是 30 到 300 之间的数值，或为 -1（表示自适应）。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            double customWidth = 1920;
            double customHeight = 515;
            if (ComboSizeMode.SelectedItem is ComboBoxItem sizeItem && sizeItem.Tag?.ToString() == "Custom")
            {
                if (!double.TryParse(TxtCustomWidth.Text, out customWidth) || customWidth < 100 || customWidth > 10000)
                {
                    if (showErrors) System.Windows.MessageBox.Show("自定义宽度必须是 100 到 10000 之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                if (!double.TryParse(TxtCustomHeight.Text, out customHeight) || customHeight < 100 || customHeight > 10000)
                {
                    if (showErrors) System.Windows.MessageBox.Show("自定义高度必须是 100 到 10000 之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }

            // 读取主题模式
            string themeMode = "System";
            if (ComboTheme.SelectedItem is ComboBoxItem themeItem)
            {
                themeMode = themeItem.Tag?.ToString() ?? "System";
            }

            // 读取并校验主题色
            string accentColor = "#00ADB5";
            if (ComboAccentPreset.SelectedItem is ComboBoxItem accentItem)
            {
                string tag = accentItem.Tag?.ToString() ?? "Custom";
                if (tag == "Custom")
                {
                    string customColorHex = TxtCustomColor.Text.Trim();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(customColorHex, @"^#[0-9a-fA-F]{6}$"))
                    {
                        if (showErrors) System.Windows.MessageBox.Show("自定义主题色格式必须为 # 开头的 6 位十六进制色值，例如 #00ADB5", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                    accentColor = customColorHex;
                }
                else
                {
                    accentColor = tag;
                }
            }

            // 校验字号大小 (限制 5 - 40 范围)
            if (!IsValidFontSize(TxtCpuFontSize.Text, out double cpuFs) ||
                !IsValidFontSize(TxtGpuFontSize.Text, out double gpuFs) ||
                !IsValidFontSize(TxtRamFontSize.Text, out double ramFs) ||
                !IsValidFontSize(TxtFanFontSize.Text, out double fanFs) ||
                !IsValidFontSize(TxtPowerFontSize.Text, out double powerFs) ||
                !IsValidFontSize(TxtDiskFontSize.Text, out double diskFs) ||
                !IsValidFontSize(TxtNetFontSize.Text, out double netFs) ||
                !IsValidFontSize(TxtSimpScheFontSize.Text, out double simpScheFs))
            {
                if (showErrors) System.Windows.MessageBox.Show("所有卡片的字号必须是 5 到 40 之间的数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            // 保存坐标字典
            var tempPositions = new Dictionary<string, ElementPosition>();
            try
            {
                tempPositions["CardCpu"] = ParseElementPosition(TxtCpuX.Text, TxtCpuY.Text, TxtCpuW.Text, TxtCpuH.Text, cpuFs);
                tempPositions["CardGpu"] = ParseElementPosition(TxtGpuX.Text, TxtGpuY.Text, TxtGpuW.Text, TxtGpuH.Text, gpuFs);
                tempPositions["CardRam"] = ParseElementPosition(TxtRamX.Text, TxtRamY.Text, TxtRamW.Text, TxtRamH.Text, ramFs);
                tempPositions["CardFan"] = ParseElementPosition(TxtFanX.Text, TxtFanY.Text, TxtFanW.Text, TxtFanH.Text, fanFs);
                tempPositions["CardPower"] = ParseElementPosition(TxtPowerX.Text, TxtPowerY.Text, TxtPowerW.Text, TxtPowerH.Text, powerFs);
                tempPositions["CardDisk"] = ParseElementPosition(TxtDiskX.Text, TxtDiskY.Text, TxtDiskW.Text, TxtDiskH.Text, diskFs);
                tempPositions["CardNetwork"] = ParseElementPosition(TxtNetX.Text, TxtNetY.Text, TxtNetW.Text, TxtNetH.Text, netFs);
                tempPositions["CardSimpSche"] = ParseElementPosition(TxtSimpScheX.Text, TxtSimpScheY.Text, TxtSimpScheW.Text, TxtSimpScheH.Text, simpScheFs);
            }
            catch (Exception ex)
            {
                if (showErrors) System.Windows.MessageBox.Show($"卡片坐标或长宽输入有误，请确保全部为正数。{ex.Message}", "坐标输入错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            var settings = SettingsManager.Current;

            // --- 应用 ---
            settings.LayoutMode = RadioLandscape.IsChecked == true ? "Landscape" : "Portrait";
            settings.WindowOpacity = SliderOpacity.Value;
            settings.IsAlwaysOnTop = ChkAlwaysOnTop.IsChecked == true;
            settings.IsClickThrough = ChkClickThrough.IsChecked == true;
            settings.IsStartWithWindows = ChkStartWithWindows.IsChecked == true;
            settings.SamplingIntervalMs = interval;
            settings.UiRefreshRate = uiRefresh;
            settings.OffsetPowerW = powerOffset;
            settings.CardCornerRadius = cardCornerRadius;
            settings.ThemeMode = themeMode;
            settings.AccentColor = accentColor;

            if (ComboScreen.SelectedItem is ComboBoxItem selectedScreen)
            {
                settings.TargetScreenDeviceName = selectedScreen.Tag?.ToString() ?? "";
            }
            if (ComboSizeMode.SelectedItem is ComboBoxItem selectedSizeMode)
            {
                settings.WindowSizeMode = selectedSizeMode.Tag?.ToString() ?? "Preset";
            }
            settings.CustomWindowWidth = customWidth;
            settings.CustomWindowHeight = customHeight;

            // 自定义画布
            settings.IsCustomLayout = ChkCustomLayout.IsChecked == true;
            settings.IsLayoutLocked = ChkLayoutLocked.IsChecked == true;
            settings.LayoutPositions = tempPositions;

            // 指标控制
            settings.Metrics.CpuEnabled = ChkCpu.IsChecked == true;
            settings.Metrics.CpuFreqEnabled = ChkCpuFreq.IsChecked == true;
            settings.Metrics.CpuUsageEnabled = ChkCpuUsage.IsChecked == true;
            settings.Metrics.CpuTempEnabled = ChkCpuTemp.IsChecked == true;
            settings.Metrics.CpuVoltageEnabled = false; // CPU Voltage: Force disabled
            settings.Metrics.CpuHotspotEnabled = ChkCpuHotspot.IsChecked == true;
            settings.Metrics.CpuTempChartEnabled = ChkCpuTempChart.IsChecked == true;
            settings.Metrics.CpuClockChartEnabled = ChkCpuClockChart.IsChecked == true;
            settings.Metrics.CpuPowerChartEnabled = ChkCpuPowerChart.IsChecked == true;
            settings.Metrics.CpuBarEnabled = ChkCpuBar.IsChecked == true;
            settings.Metrics.CpuWarning.Enabled = ChkCpuWarningColor.IsChecked == true;

            settings.Metrics.GpuEnabled = ChkGpu.IsChecked == true;
            settings.Metrics.GpuFreqEnabled = ChkGpuFreq.IsChecked == true;
            settings.Metrics.GpuUsageEnabled = ChkGpuUsage.IsChecked == true;
            settings.Metrics.GpuTempEnabled = ChkGpuTemp.IsChecked == true;
            settings.Metrics.GpuVoltageEnabled = ChkGpuVoltage.IsChecked == true;
            settings.Metrics.GpuHotspotEnabled = ChkGpuHotspot.IsChecked == true;
            settings.Metrics.GpuVramFreqEnabled = ChkGpuVramFreq.IsChecked == true;
            settings.Metrics.GpuVramUsageEnabled = ChkGpuVramUsage.IsChecked == true;
            settings.Metrics.GpuTempChartEnabled = ChkGpuTempChart.IsChecked == true;
            settings.Metrics.GpuClockChartEnabled = ChkGpuClockChart.IsChecked == true;
            settings.Metrics.GpuPowerChartEnabled = ChkGpuPowerChart.IsChecked == true;
            settings.Metrics.GpuBarEnabled = ChkGpuBar.IsChecked == true;
            settings.Metrics.GpuWarning.Enabled = ChkGpuWarningColor.IsChecked == true;

            settings.Metrics.RamEnabled = ChkRam.IsChecked == true;
            settings.Metrics.RamTempEnabled = ChkRamTemp.IsChecked == true;
            settings.Metrics.RamBarEnabled = ChkRamBar.IsChecked == true;
            settings.Metrics.RamWarning.Enabled = ChkRamWarningColor.IsChecked == true;

            settings.Metrics.DiskEnabled = ChkDisk.IsChecked == true;
            settings.Metrics.DiskSpeedEnabled = ChkDiskSpeed.IsChecked == true;
            settings.Metrics.DiskChartEnabled = ChkDiskChart.IsChecked == true;
            settings.Metrics.DiskWarning.Enabled = ChkDiskWarningColor.IsChecked == true;
            settings.Metrics.DiskChartHeight = diskChartHeight;
            settings.Metrics.DiskScrollHeight = diskScrollHeight;

            settings.Metrics.NetworkEnabled = ChkNetwork.IsChecked == true;
            settings.Metrics.NetworkSpeedEnabled = ChkNetworkSpeed.IsChecked == true;
            settings.Metrics.NetworkChartEnabled = ChkNetworkChart.IsChecked == true;
            settings.Metrics.FanRpmEnabled = ChkFan.IsChecked == true;
            settings.Metrics.TotalPowerEnabled = ChkTotalPower.IsChecked == true;
            settings.Metrics.TotalPowerChartEnabled = ChkTotalPowerChart.IsChecked == true;
            settings.Metrics.SimpScheEnabled = ChkSimpSche.IsChecked == true;

            var selectedDisks = new List<string>();
            if (PanelDiskSelection != null)
            {
                foreach (var child in PanelDiskSelection.Children)
                {
                    if (child is System.Windows.Controls.CheckBox cb && cb.IsChecked == true && cb.Tag is string diskInst)
                    {
                        selectedDisks.Add(diskInst);
                    }
                }
            }
            if (selectedDisks.Count == 0 && PanelDiskSelection != null && PanelDiskSelection.Children.Count > 0)
            {
                if (PanelDiskSelection.Children[0] is System.Windows.Controls.CheckBox cb && cb.Tag is string diskInst)
                {
                    selectedDisks.Add(diskInst);
                    cb.IsChecked = true;
                }
            }
            settings.SelectedPhysicalDisks = selectedDisks;

            return true;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (ApplyUiSettingsToMemory(true))
            {
                _isSaved = true;
                SettingsManager.Save();
                StartupManager.SetStartup(SettingsManager.Current.IsStartWithWindows);
                SettingsApplied?.Invoke();
                Close();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            if (!_isSaved)
            {
                // Restore settings from backup
                try
                {
                    var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
                    var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(_originalSettingsJson, options);
                    if (restored != null)
                    {
                        // Copy values to keep the singleton reference
                        CopySettings(restored, SettingsManager.Current);
                        SettingsApplied?.Invoke();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to revert settings: {ex.Message}");
                }
            }
        }

        private void CopySettings(AppSettings source, AppSettings target)
        {
            target.SamplingIntervalMs = source.SamplingIntervalMs;
            target.UiRefreshRate = source.UiRefreshRate;
            target.OffsetPowerW = source.OffsetPowerW;
            target.CardCornerRadius = source.CardCornerRadius;
            target.LayoutMode = source.LayoutMode;
            target.ThemeMode = source.ThemeMode;
            target.AccentColor = source.AccentColor;
            target.IsCustomLayout = source.IsCustomLayout;
            target.IsLayoutLocked = source.IsLayoutLocked;
            target.IsClickThrough = source.IsClickThrough;
            target.IsAlwaysOnTop = source.IsAlwaysOnTop;
            target.IsStartWithWindows = source.IsStartWithWindows;
            target.WindowX = source.WindowX;
            target.WindowY = source.WindowY;
            target.WindowOpacity = source.WindowOpacity;

            target.TargetScreenDeviceName = source.TargetScreenDeviceName;
            target.WindowSizeMode = source.WindowSizeMode;
            target.CustomWindowWidth = source.CustomWindowWidth;
            target.CustomWindowHeight = source.CustomWindowHeight;
            
            // Metrics
            target.Metrics.CpuEnabled = source.Metrics.CpuEnabled;
            target.Metrics.CpuFreqEnabled = source.Metrics.CpuFreqEnabled;
            target.Metrics.CpuUsageEnabled = source.Metrics.CpuUsageEnabled;
            target.Metrics.CpuTempEnabled = source.Metrics.CpuTempEnabled;
            target.Metrics.CpuVoltageEnabled = source.Metrics.CpuVoltageEnabled;
            target.Metrics.CpuHotspotEnabled = source.Metrics.CpuHotspotEnabled;
            target.Metrics.CpuTempChartEnabled = source.Metrics.CpuTempChartEnabled;
            target.Metrics.CpuClockChartEnabled = source.Metrics.CpuClockChartEnabled;
            target.Metrics.CpuPowerChartEnabled = source.Metrics.CpuPowerChartEnabled;
            target.Metrics.CpuBarEnabled = source.Metrics.CpuBarEnabled;
            
            target.Metrics.GpuEnabled = source.Metrics.GpuEnabled;
            target.Metrics.GpuFreqEnabled = source.Metrics.GpuFreqEnabled;
            target.Metrics.GpuUsageEnabled = source.Metrics.GpuUsageEnabled;
            target.Metrics.GpuTempEnabled = source.Metrics.GpuTempEnabled;
            target.Metrics.GpuVoltageEnabled = source.Metrics.GpuVoltageEnabled;
            target.Metrics.GpuHotspotEnabled = source.Metrics.GpuHotspotEnabled;
            target.Metrics.GpuVramFreqEnabled = source.Metrics.GpuVramFreqEnabled;
            target.Metrics.GpuVramUsageEnabled = source.Metrics.GpuVramUsageEnabled;
            target.Metrics.GpuTempChartEnabled = source.Metrics.GpuTempChartEnabled;
            target.Metrics.GpuClockChartEnabled = source.Metrics.GpuClockChartEnabled;
            target.Metrics.GpuPowerChartEnabled = source.Metrics.GpuPowerChartEnabled;
            target.Metrics.GpuBarEnabled = source.Metrics.GpuBarEnabled;
            
            target.Metrics.RamEnabled = source.Metrics.RamEnabled;
            target.Metrics.RamUsageEnabled = source.Metrics.RamUsageEnabled;
            target.Metrics.RamTempEnabled = source.Metrics.RamTempEnabled;
            target.Metrics.RamBarEnabled = source.Metrics.RamBarEnabled;
            target.Metrics.FanRpmEnabled = source.Metrics.FanRpmEnabled;
            
            target.Metrics.DiskEnabled = source.Metrics.DiskEnabled;
            target.Metrics.DiskUsageEnabled = source.Metrics.DiskUsageEnabled;
            target.Metrics.DiskTempEnabled = source.Metrics.DiskTempEnabled;
            target.Metrics.DiskSpeedEnabled = source.Metrics.DiskSpeedEnabled;
            target.Metrics.DiskChartEnabled = source.Metrics.DiskChartEnabled;
            target.Metrics.DiskChartHeight = source.Metrics.DiskChartHeight;
            target.Metrics.DiskScrollHeight = source.Metrics.DiskScrollHeight;
            
            target.Metrics.NetworkEnabled = source.Metrics.NetworkEnabled;
            target.Metrics.NetworkSpeedEnabled = source.Metrics.NetworkSpeedEnabled;
            target.Metrics.NetworkChartEnabled = source.Metrics.NetworkChartEnabled;
            
            target.Metrics.TotalPowerEnabled = source.Metrics.TotalPowerEnabled;
            target.Metrics.TotalPowerChartEnabled = source.Metrics.TotalPowerChartEnabled;
            target.Metrics.ChartEnabled = source.Metrics.ChartEnabled;
            target.Metrics.ProgressBarEnabled = source.Metrics.ProgressBarEnabled;
            target.Metrics.SimpScheEnabled = source.Metrics.SimpScheEnabled;
            
            // Copy warning settings
            CopyWarningSettings(source.Metrics.CpuWarning, target.Metrics.CpuWarning);
            CopyWarningSettings(source.Metrics.GpuWarning, target.Metrics.GpuWarning);
            CopyWarningSettings(source.Metrics.RamWarning, target.Metrics.RamWarning);
            CopyWarningSettings(source.Metrics.DiskWarning, target.Metrics.DiskWarning);

            target.SelectedPhysicalDisks = new List<string>(source.SelectedPhysicalDisks);
            target.LayoutPositions = new Dictionary<string, ElementPosition>();
            foreach (var kvp in source.LayoutPositions)
            {
                target.LayoutPositions[kvp.Key] = new ElementPosition
                {
                    Left = kvp.Value.Left,
                    Bottom = kvp.Value.Bottom,
                    Width = kvp.Value.Width,
                    Height = kvp.Value.Height,
                    FontSize = kvp.Value.FontSize
                };
            }
        }

        private void CopyWarningSettings(HardwareWarningSettings source, HardwareWarningSettings target)
        {
            target.Enabled = source.Enabled;
            if (source.TempThresholds != null)
            {
                target.TempThresholds = (float[])source.TempThresholds.Clone();
            }
            if (source.UsageThresholds != null)
            {
                target.UsageThresholds = (float[])source.UsageThresholds.Clone();
            }
        }

        private void ComboAccentPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GridCustomColor == null || ComboAccentPreset == null) return;

            if (ComboAccentPreset.SelectedItem is ComboBoxItem selectedItem)
            {
                if (selectedItem.Tag?.ToString() == "Custom")
                {
                    GridCustomColor.Visibility = Visibility.Visible;
                }
                else
                {
                    GridCustomColor.Visibility = Visibility.Collapsed;
                }
            }

            LiveUpdate();
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            var result = System.Windows.MessageBox.Show(
                "确定要恢复所有设置（包括卡片布局与主题色）为初始默认值吗？该操作将直接应用并保存。",
                "恢复默认设置",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                _isSaved = true;
                SettingsManager.ResetToDefault();
                StartupManager.SetStartup(SettingsManager.Current.IsStartWithWindows);
                LoadSettingsToUI();
                SettingsApplied?.Invoke();
                System.Windows.MessageBox.Show("已恢复初始设定并保存。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            }
        }

        private ElementPosition ParseElementPosition(string xStr, string yStr, string wStr, string hStr, double fontSize)
        {
            if (!double.TryParse(xStr, out double x) || x < 0) x = 10;
            if (!double.TryParse(yStr, out double y) || y < 0) y = 10;
            if (!double.TryParse(wStr, out double w) || w <= 0) w = 300;
            if (!double.TryParse(hStr, out double h) || h <= 0) h = 250;

            return new ElementPosition { Left = x, Bottom = y, Width = w, Height = h, FontSize = fontSize };
        }

        private bool IsValidFontSize(string text, out double value)
        {
            return double.TryParse(text, out value) && value >= 5 && value <= 40;
        }

        private void ChkDisk_CheckedChanged(object sender, RoutedEventArgs e)
        {
            UpdateDiskSelectionPanelVisibility();
            UpdateDiskHeightAdjustVisibility();
        }

        private void ChkDiskChart_Changed(object sender, RoutedEventArgs e)
        {
            UpdateDiskHeightAdjustVisibility();
        }

        private void UpdateDiskHeightAdjustVisibility()
        {
            if (GridDiskHeightAdjust != null && ChkDisk != null && ChkDiskChart != null)
            {
                GridDiskHeightAdjust.Visibility = (ChkDisk.IsChecked == true && ChkDiskChart.IsChecked == true)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        private void UpdateDiskSelectionPanelVisibility()
        {
            if (BorderDiskSelection != null && HeaderDiskSelection != null && ChkDisk != null)
            {
                var visibility = ChkDisk.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                HeaderDiskSelection.Visibility = visibility;
                BorderDiskSelection.Visibility = visibility;
            }
        }

        private void PopulateDiskSelectionPanel()
        {
            if (PanelDiskSelection == null) return;
            PanelDiskSelection.Children.Clear();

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

                var settings = SettingsManager.Current;
                foreach (var disk in list)
                {
                    var cb = new System.Windows.Controls.CheckBox
                    {
                        Content = GetDiskDisplayLabel(disk),
                        Tag = disk,
                        IsChecked = settings.SelectedPhysicalDisks.Contains(disk),
                        Margin = new Thickness(0, 4, 15, 4)
                    };
                    cb.Click += (s, e) => LiveUpdate();
                    PanelDiskSelection.Children.Add(cb);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error populating disk selection: {ex.Message}");
            }
        }

        private string GetDiskDisplayLabel(string instanceName)
        {
            var parts = instanceName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                var index = parts[0];
                var letters = new List<string>();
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

        private void ComboSizeMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GridCustomSize == null || ComboSizeMode == null) return;

            if (ComboSizeMode.SelectedItem is ComboBoxItem selectedItem)
            {
                if (selectedItem.Tag?.ToString() == "Custom")
                {
                    GridCustomSize.Visibility = Visibility.Visible;
                }
                else
                {
                    GridCustomSize.Visibility = Visibility.Collapsed;
                }
            }

            LiveUpdate();
        }
    }
}
