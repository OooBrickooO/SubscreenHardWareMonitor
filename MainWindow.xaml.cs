using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brush = System.Windows.Media.Brush;

namespace HardwareMonitor
{
    public partial class MainWindow : Window
    {
        private System.Windows.Forms.NotifyIcon _notifyIcon = null!;
        private DispatcherTimer _clockTimer = null!;
        private bool _isLoaded = false;
        private readonly Dictionary<TextBlock, double> _originalFontSizes = new();

        private readonly System.Net.Http.HttpClient _httpClient = new();
        private int _simpScheDownloadCount = 0;
        private int _simpScheUpdateCount = 0;
        private DispatcherTimer? _simpScheTimer;

        // Card dragging & resizing variables
        private bool _isDraggingCard = false;
        private bool _isResizingCard = false;
        private FrameworkElement? _draggedCard = null;
        private System.Windows.Point _dragStartMousePos;
        private double _dragStartLeft;
        private double _dragStartBottom;
        private double _dragStartWidth;
        private double _dragStartHeight;
        private ResizeEdges _activeResizeEdges = ResizeEdges.None;

        [Flags]
        private enum ResizeEdges
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        public MainWindow()
        {
            InitializeComponent();
            CheckAdministratorPrivileges();

            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;
            LocationChanged += MainWindow_LocationChanged;

            // Subscribe to Settings Update Event
            SettingsWindow.SettingsApplied += ApplySettings;

            // Register MouseLeave for all cards to clean up resize cursor
            CardCpu.MouseLeave += Card_MouseLeave;
            CardGpu.MouseLeave += Card_MouseLeave;
            CardRam.MouseLeave += Card_MouseLeave;
            CardFan.MouseLeave += Card_MouseLeave;
            CardPower.MouseLeave += Card_MouseLeave;
            CardDisk.MouseLeave += Card_MouseLeave;
            CardNetwork.MouseLeave += Card_MouseLeave;
            CardSimpSche.MouseLeave += Card_MouseLeave;
        }

        private static void CheckAdministratorPrivileges()
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            bool isAdmin = principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

            if (!isAdmin)
            {
                System.Windows.MessageBox.Show(
                    "该程序需要管理员权限以准确读取主板、CPU 温度和 GPU 功耗等硬件传感器。\n\n请尝试右键点击该程序并选择“以管理员身份运行”以获得完整体验。",
                    "权限提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning
                );
            }
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeTrayIcon();

            _clockTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _clockTimer.Tick += (s, ev) => TxtTime.Text = DateTime.Now.ToString("HH:mm:ss");
            _clockTimer.Start();

            // Check if launched by startup task scheduler
            string[] args = Environment.GetCommandLineArgs();
            bool isStartup = false;
            foreach (var arg in args)
            {
                if (arg.Equals("--startup", StringComparison.OrdinalIgnoreCase))
                {
                    isStartup = true;
                    break;
                }
            }

            if (isStartup)
            {
                // Delay 3 seconds on logon startup to allow screens/DPI settings to load
                await System.Threading.Tasks.Task.Delay(3000);
            }

            // Monitor system display changes to automatically reposition window
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;

            ApplySettings();

            MonitorEngine.Instance.MetricsUpdated += OnMetricsUpdated;
            MonitorEngine.Instance.Start();

            _isLoaded = true;
            if (SettingsManager.Current.IsStartWithWindows)
            {
                StartupManager.SetStartup(true);
            }
        }

        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        {
            ApplySettings();
        }

        private void InitializeTrayIcon()
        {
            _notifyIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Text = "Windows 硬件监测副屏",
                Visible = true
            };

            var contextMenu = new System.Windows.Forms.ContextMenuStrip();
            contextMenu.Items.Add("设置 (Settings)", null, (s, e) => OpenSettings());
            
            var clickThroughItem = new System.Windows.Forms.ToolStripMenuItem("鼠标穿透 (Click-Through)");
            clickThroughItem.Click += (s, e) => ToggleClickThrough();
            contextMenu.Items.Add(clickThroughItem);

            contextMenu.Items.Add("-");
            contextMenu.Items.Add("退出程序 (Exit)", null, (s, e) => ExitApp());

            _notifyIcon.ContextMenuStrip = contextMenu;
            _notifyIcon.DoubleClick += (s, e) => OpenSettings();

            contextMenu.Opening += (s, e) =>
            {
                clickThroughItem.Checked = SettingsManager.Current.IsClickThrough;
            };
        }

        private void MainWindow_LocationChanged(object? sender, EventArgs e)
        {
            if (!_isLoaded || WindowState != WindowState.Normal) return;

            if (!SettingsManager.Current.IsClickThrough)
            {
                SettingsManager.Current.WindowX = Left;
                SettingsManager.Current.WindowY = Top;
            }
        }

        private void ApplySettings()
        {
            var settings = SettingsManager.Current;

            // Clear MonitorEngine's cached WMI disk models when settings are applied
            MonitorEngine.Instance.ClearWmiDiskCache();

            // 1. Theme and Accent Color
            App.ApplyThemeAndAccent();

            // Set chart stroke colors dynamically using accent color from settings
            Color accentColor;
            try
            {
                accentColor = (Color)ColorConverter.ConvertFromString(settings.AccentColor);
            }
            catch
            {
                accentColor = Color.FromRgb(0, 173, 181);
            }

            ChartCpuTemp.StrokeColor = accentColor;
            ChartCpuClock.StrokeColor = accentColor;
            ChartCpuPower.StrokeColor = accentColor;
            ChartGpuTemp.StrokeColor = accentColor;
            ChartGpuClock.StrokeColor = accentColor;
            ChartGpuPower.StrokeColor = accentColor;
            ChartTotalPower.StrokeColor = accentColor;
            ChartDiskTemp.StrokeColor = accentColor;
            ChartNetSpeed.StrokeColor = accentColor;

            // Apply customizable CornerRadius
            var cardRadius = new CornerRadius(settings.CardCornerRadius);
            CardCpu.CornerRadius = cardRadius;
            CardGpu.CornerRadius = cardRadius;
            CardRam.CornerRadius = cardRadius;
            CardFan.CornerRadius = cardRadius;
            CardPower.CornerRadius = cardRadius;
            CardDisk.CornerRadius = cardRadius;
            CardNetwork.CornerRadius = cardRadius;
            MainBorder.CornerRadius = new CornerRadius(settings.CardCornerRadius + 4);

            // Record original font sizes of TextBlocks in the window if not already done
            if (_originalFontSizes.Count == 0)
            {
                RecordOriginalFontSizes(this);
            }

            // Scale font sizes based on settings
            foreach (var key in settings.LayoutPositions.Keys)
            {
                FrameworkElement? card = null;
                if (key == "CardCpu") card = CardCpu;
                else if (key == "CardGpu") card = CardGpu;
                else if (key == "CardRam") card = CardRam;
                else if (key == "CardFan") card = CardFan;
                else if (key == "CardPower") card = CardPower;
                else if (key == "CardDisk") card = CardDisk;
                else if (key == "CardNetwork") card = CardNetwork;
                else if (key == "CardSimpSche") card = CardSimpSche;

                if (card != null && settings.LayoutPositions.TryGetValue(key, out var pos))
                {
                    ScaleCardFontSizes(card, pos.FontSize);
                }
            }

            // 2. Transparency, Topmost, and Click-Through
            Opacity = settings.WindowOpacity;
            Topmost = settings.IsAlwaysOnTop;
            NativeMethods.SetClickThrough(this, settings.IsClickThrough);
            MenuClickThrough.IsChecked = settings.IsClickThrough;

            // 3. Set window size and position depending on size mode and target screen
            UpdateWindowPositionAndSize();

            // 4. Toggle main card Visibilities
            CardCpu.Visibility = settings.Metrics.CpuEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardGpu.Visibility = settings.Metrics.GpuEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardRam.Visibility = settings.Metrics.RamEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardFan.Visibility = settings.Metrics.FanRpmEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardPower.Visibility = settings.Metrics.TotalPowerEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardDisk.Visibility = settings.Metrics.DiskEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardNetwork.Visibility = settings.Metrics.NetworkEnabled ? Visibility.Visible : Visibility.Collapsed;
            CardSimpSche.Visibility = settings.Metrics.SimpScheEnabled ? Visibility.Visible : Visibility.Collapsed;

            if (settings.Metrics.SimpScheEnabled)
            {
                if (_simpScheTimer == null)
                {
                    StartSimpScheDownloadCountTimer();
                }
            }
            else
            {
                if (_simpScheTimer != null)
                {
                    _simpScheTimer.Stop();
                    _simpScheTimer = null;
                }
            }

            // 5. Toggle Sub-metrics Panel Visibilities
            // CPU
            PanelCpuFreq.Visibility = settings.Metrics.CpuFreqEnabled ? Visibility.Visible : Visibility.Collapsed;
            // CPU voltage monitoring removed
            PanelCpuPower.Visibility = settings.Metrics.CpuEnabled ? Visibility.Visible : Visibility.Collapsed; // CPU card total power
            TxtCpuHotspot.Visibility = settings.Metrics.CpuHotspotEnabled ? Visibility.Visible : Visibility.Collapsed;

            // GPU
            PanelGpuFreq.Visibility = settings.Metrics.GpuFreqEnabled ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuVramFreq.Visibility = settings.Metrics.GpuVramFreqEnabled ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuVoltage.Visibility = settings.Metrics.GpuVoltageEnabled ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuFan.Visibility = settings.Metrics.FanRpmEnabled ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuPower.Visibility = settings.Metrics.GpuEnabled ? Visibility.Visible : Visibility.Collapsed; // GPU Power
            PanelGpuVramUsage.Visibility = settings.Metrics.GpuVramUsageEnabled ? Visibility.Visible : Visibility.Collapsed;
            TxtGpuHotspot.Visibility = settings.Metrics.GpuHotspotEnabled ? Visibility.Visible : Visibility.Collapsed;

            // RAM
            PanelRamTemp.Visibility = settings.Metrics.RamTempEnabled ? Visibility.Visible : Visibility.Collapsed;

            // Disk & Net
            PanelNetworkSpeed.Visibility = settings.Metrics.NetworkSpeedEnabled ? Visibility.Visible : Visibility.Collapsed;

            // Cpu Charts visibility and column auto-resizing
            bool cpuTempChartVis = settings.Metrics.CpuTempChartEnabled;
            bool cpuClockChartVis = settings.Metrics.CpuClockChartEnabled;
            bool cpuPowerChartVis = settings.Metrics.CpuPowerChartEnabled;
            bool cpuAnyChartVis = cpuTempChartVis || cpuClockChartVis || cpuPowerChartVis;

            GridCpuCharts.Visibility = cpuAnyChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelCpuTempChart.Visibility = cpuTempChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelCpuClockChart.Visibility = cpuClockChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelCpuPowerChart.Visibility = cpuPowerChartVis ? Visibility.Visible : Visibility.Collapsed;

            ColCpuTempChart.Width = cpuTempChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ColCpuClockChart.Width = cpuClockChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ColCpuPowerChart.Width = cpuPowerChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

            // Gpu Charts visibility and column auto-resizing
            bool gpuTempChartVis = settings.Metrics.GpuTempChartEnabled;
            bool gpuClockChartVis = settings.Metrics.GpuClockChartEnabled;
            bool gpuPowerChartVis = settings.Metrics.GpuPowerChartEnabled;
            bool gpuAnyChartVis = gpuTempChartVis || gpuClockChartVis || gpuPowerChartVis;

            GridGpuCharts.Visibility = gpuAnyChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuTempChart.Visibility = gpuTempChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuClockChart.Visibility = gpuClockChartVis ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuPowerChart.Visibility = gpuPowerChartVis ? Visibility.Visible : Visibility.Collapsed;

            ColGpuTempChart.Width = gpuTempChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ColGpuClockChart.Width = gpuClockChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ColGpuPowerChart.Width = gpuPowerChartVis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

            ChartTotalPower.Visibility = settings.Metrics.TotalPowerChartEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (settings.Metrics.DiskEnabled) 
            {
                bool chartVisible = settings.Metrics.DiskChartEnabled;
                ChartDiskTemp.Visibility = chartVisible ? Visibility.Visible : Visibility.Collapsed;
                
                double chartHeight = settings.Metrics.DiskChartHeight;
                double scrollHeight = settings.Metrics.DiskScrollHeight;
                
                if (RowDiskPartitions != null && RowDiskChart != null && ScrollDiskPartitions != null)
                {
                    if (chartVisible)
                    {
                        ChartDiskTemp.Height = chartHeight;
                        
                        if (scrollHeight == -1) // 自适应
                        {
                            RowDiskPartitions.Height = new GridLength(1, GridUnitType.Star);
                            RowDiskChart.Height = GridLength.Auto;
                            ScrollDiskPartitions.MaxHeight = double.PositiveInfinity;
                        }
                        else // 固定高度
                        {
                            RowDiskPartitions.Height = GridLength.Auto;
                            RowDiskChart.Height = new GridLength(1, GridUnitType.Star);
                            ScrollDiskPartitions.MaxHeight = scrollHeight;
                        }
                    }
                    else
                    {
                        RowDiskPartitions.Height = new GridLength(1, GridUnitType.Star);
                        RowDiskChart.Height = new GridLength(0);
                        ScrollDiskPartitions.MaxHeight = double.PositiveInfinity;
                    }
                }
            }
            if (settings.Metrics.NetworkEnabled) 
                ChartNetSpeed.Visibility = settings.Metrics.NetworkChartEnabled ? Visibility.Visible : Visibility.Collapsed;

            BarCpuUsage.Visibility = settings.Metrics.CpuBarEnabled ? Visibility.Visible : Visibility.Collapsed;
            PanelGpuBars.Visibility = settings.Metrics.GpuBarEnabled ? Visibility.Visible : Visibility.Collapsed;
            BarRamUsage.Visibility = settings.Metrics.RamBarEnabled ? Visibility.Visible : Visibility.Collapsed;

            // 6. Apply layout layout engine (Auto Grid vs Custom Canvas)
            ArrangeLayout();

            // 7. Save current states
            SettingsManager.Save();
        }

        private void ArrangeLayout()
        {
            var settings = SettingsManager.Current;

            // 提取所有启用的卡片
            var enabledCards = new List<FrameworkElement>();
            if (settings.Metrics.CpuEnabled) enabledCards.Add(CardCpu);
            if (settings.Metrics.GpuEnabled) enabledCards.Add(CardGpu);
            if (settings.Metrics.RamEnabled) enabledCards.Add(CardRam);
            if (settings.Metrics.FanRpmEnabled) enabledCards.Add(CardFan);
            if (settings.Metrics.TotalPowerEnabled) enabledCards.Add(CardPower);
            if (settings.Metrics.DiskEnabled) enabledCards.Add(CardDisk);
            if (settings.Metrics.NetworkEnabled) enabledCards.Add(CardNetwork);
            if (settings.Metrics.SimpScheEnabled) enabledCards.Add(CardSimpSche);

            if (enabledCards.Count == 0) return;

            // Parse accent color for custom layout outline
            Color accentColor;
            try
            {
                accentColor = (Color)ColorConverter.ConvertFromString(settings.AccentColor);
            }
            catch
            {
                accentColor = Color.FromRgb(0, 173, 181);
            }

            bool canDrag = settings.IsCustomLayout && !settings.IsLayoutLocked;
            var dragCursor = canDrag ? Cursors.SizeAll : Cursors.Arrow;
            var borderBrush = canDrag 
                ? new SolidColorBrush(Color.FromArgb(180, accentColor.R, accentColor.G, accentColor.B)) 
                : (Brush)FindResource("CardBorderBrush");

            foreach (var card in enabledCards)
            {
                card.Cursor = dragCursor;
                if (card is Border border)
                {
                    border.BorderBrush = borderBrush;
                }
            }

            if (settings.IsCustomLayout)
            {
                // 自定义画布布局方式
                foreach (var card in enabledCards)
                {
                    string name = card.Name;
                    if (settings.LayoutPositions.TryGetValue(name, out var pos))
                    {
                        Canvas.SetLeft(card, pos.Left);
                        Canvas.SetBottom(card, pos.Bottom);
                        card.Width = pos.Width;
                        card.Height = pos.Height;
                    }
                }
            }
            else
            {
                // 自动等分排版模式
                double canvasWidth = MainCanvas.ActualWidth;
                double canvasHeight = MainCanvas.ActualHeight;

                // 如果窗体还没有加载完成，ActualWidth 会是 0。使用预估大小防止重叠。
                if (canvasWidth < 10) canvasWidth = settings.LayoutMode == "Landscape" ? 1900 : 495;
                if (canvasHeight < 10) canvasHeight = settings.LayoutMode == "Landscape" ? 450 : 1850;

                double padding = 5;
                double spacing = 12;
                int count = enabledCards.Count;

                if (settings.LayoutMode == "Landscape")
                {
                    // 横放布局：X 轴水平排布，Y 轴底部拉伸
                    double cardWidth = (canvasWidth - padding * 2 - (count - 1) * spacing) / count;
                    double cardHeight = canvasHeight - padding * 2;

                    for (int i = 0; i < count; i++)
                    {
                        var card = enabledCards[i];
                        Canvas.SetLeft(card, padding + i * (cardWidth + spacing));
                        Canvas.SetBottom(card, padding);
                        card.Width = cardWidth;
                        card.Height = cardHeight;
                    }
                }
                else
                {
                    // 竖放布局：Y 轴垂直排布，X 轴两边拉伸
                    double cardWidth = canvasWidth - padding * 2;
                    
                    double totalWeight = 0;
                    foreach (var card in enabledCards)
                    {
                        totalWeight += GetCardLayoutWeight(card, settings);
                    }

                    double availableHeight = canvasHeight - padding * 2 - (count - 1) * spacing;
                    double currentBottom = padding;

                    for (int i = count - 1; i >= 0; i--)
                    {
                        var card = enabledCards[i];
                        double weight = GetCardLayoutWeight(card, settings);
                        double cardHeight = (weight / totalWeight) * availableHeight;

                        Canvas.SetLeft(card, padding);
                        Canvas.SetBottom(card, currentBottom);
                        card.Width = cardWidth;
                        card.Height = cardHeight;

                        currentBottom += cardHeight + spacing;
                    }
                }
            }
        }

        // --- MOUSE CARD DRAGGING HANDLERS ---
        private ResizeEdges GetActiveResizeEdges(FrameworkElement card, System.Windows.Point pos)
        {
            ResizeEdges edges = ResizeEdges.None;
            const double borderThickness = 8.0;

            if (pos.X <= borderThickness)
                edges |= ResizeEdges.Left;
            else if (pos.X >= card.ActualWidth - borderThickness)
                edges |= ResizeEdges.Right;

            if (pos.Y <= borderThickness)
                edges |= ResizeEdges.Top;
            else if (pos.Y >= card.ActualHeight - borderThickness)
                edges |= ResizeEdges.Bottom;

            return edges;
        }

        private System.Windows.Input.Cursor GetCursorForEdges(ResizeEdges edges)
        {
            if (edges.HasFlag(ResizeEdges.Left) && edges.HasFlag(ResizeEdges.Top))
                return Cursors.SizeNWSE;
            if (edges.HasFlag(ResizeEdges.Right) && edges.HasFlag(ResizeEdges.Bottom))
                return Cursors.SizeNWSE;
            if (edges.HasFlag(ResizeEdges.Left) && edges.HasFlag(ResizeEdges.Bottom))
                return Cursors.SizeNESW;
            if (edges.HasFlag(ResizeEdges.Right) && edges.HasFlag(ResizeEdges.Top))
                return Cursors.SizeNESW;
            if (edges.HasFlag(ResizeEdges.Left) || edges.HasFlag(ResizeEdges.Right))
                return Cursors.SizeWE;
            if (edges.HasFlag(ResizeEdges.Top) || edges.HasFlag(ResizeEdges.Bottom))
                return Cursors.SizeNS;

            return Cursors.SizeAll;
        }

        private List<FrameworkElement> GetOtherActiveCards(FrameworkElement currentCard)
        {
            var list = new List<FrameworkElement>();
            var settings = SettingsManager.Current;
            if (settings.Metrics.CpuEnabled && CardCpu != currentCard) list.Add(CardCpu);
            if (settings.Metrics.GpuEnabled && CardGpu != currentCard) list.Add(CardGpu);
            if (settings.Metrics.RamEnabled && CardRam != currentCard) list.Add(CardRam);
            if (settings.Metrics.FanRpmEnabled && CardFan != currentCard) list.Add(CardFan);
            if (settings.Metrics.TotalPowerEnabled && CardPower != currentCard) list.Add(CardPower);
            if (settings.Metrics.DiskEnabled && CardDisk != currentCard) list.Add(CardDisk);
            if (settings.Metrics.NetworkEnabled && CardNetwork != currentCard) list.Add(CardNetwork);
            if (settings.Metrics.SimpScheEnabled && CardSimpSche != currentCard) list.Add(CardSimpSche);
            return list;
        }

        private double SnapX(double proposedLeft, double width, List<FrameworkElement> otherCards)
        {
            double bestLeft = proposedLeft;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;

            double proposedRight = proposedLeft + width;
            double canvasWidth = MainCanvas.ActualWidth;

            // 1. Snap to canvas borders
            double diff = Math.Abs(proposedLeft - 0);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestLeft = 0;
            }
            diff = Math.Abs(proposedRight - canvasWidth);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestLeft = canvasWidth - width;
            }

            // 2. Snap to other cards
            foreach (var other in otherCards)
            {
                double oLeft = Canvas.GetLeft(other);
                if (double.IsNaN(oLeft)) oLeft = 0;
                double oWidth = other.ActualWidth;
                double oRight = oLeft + oWidth;

                diff = Math.Abs(proposedLeft - oLeft);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oLeft;
                }
                diff = Math.Abs(proposedLeft - oRight);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oRight;
                }
                diff = Math.Abs(proposedRight - oLeft);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oLeft - width;
                }
                diff = Math.Abs(proposedRight - oRight);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oRight - width;
                }

                // Snap with gap
                diff = Math.Abs(proposedLeft - (oRight + gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oRight + gap;
                }
                diff = Math.Abs(proposedRight - (oLeft - gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oLeft - gap - width;
                }
            }

            if (minDiff <= threshold)
                return bestLeft;
            return proposedLeft;
        }

        private double SnapY(double proposedBottom, double height, List<FrameworkElement> otherCards)
        {
            double bestBottom = proposedBottom;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;

            double proposedTop = proposedBottom + height;
            double canvasHeight = MainCanvas.ActualHeight;

            // 1. Snap to canvas borders
            double diff = Math.Abs(proposedBottom - 0);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestBottom = 0;
            }
            diff = Math.Abs(proposedTop - canvasHeight);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestBottom = canvasHeight - height;
            }

            // 2. Snap to other cards
            foreach (var other in otherCards)
            {
                double oBottom = Canvas.GetBottom(other);
                if (double.IsNaN(oBottom)) oBottom = 0;
                double oHeight = other.ActualHeight;
                double oTop = oBottom + oHeight;

                diff = Math.Abs(proposedBottom - oBottom);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oBottom;
                }
                diff = Math.Abs(proposedBottom - oTop);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oTop;
                }
                diff = Math.Abs(proposedTop - oBottom);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oBottom - height;
                }
                diff = Math.Abs(proposedTop - oTop);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oTop - height;
                }

                // Snap with gap
                diff = Math.Abs(proposedBottom - (oTop + gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oTop + gap;
                }
                diff = Math.Abs(proposedTop - (oBottom - gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oBottom - gap - height;
                }
            }

            if (minDiff <= threshold)
                return bestBottom;
            return proposedBottom;
        }

        private double SnapLeftEdge(double proposedLeft, double right, List<FrameworkElement> otherCards)
        {
            double bestLeft = proposedLeft;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;

            double diff = Math.Abs(proposedLeft - 0);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestLeft = 0;
            }

            foreach (var other in otherCards)
            {
                double oLeft = Canvas.GetLeft(other);
                if (double.IsNaN(oLeft)) oLeft = 0;
                double oWidth = other.ActualWidth;
                double oRight = oLeft + oWidth;

                diff = Math.Abs(proposedLeft - oLeft);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oLeft;
                }
                diff = Math.Abs(proposedLeft - oRight);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oRight;
                }
                diff = Math.Abs(proposedLeft - (oRight + gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestLeft = oRight + gap;
                }
            }

            if (minDiff <= threshold)
                return bestLeft;
            return proposedLeft;
        }

        private double SnapRightEdge(double proposedRight, double left, List<FrameworkElement> otherCards)
        {
            double bestRight = proposedRight;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;
            double canvasWidth = MainCanvas.ActualWidth;

            double diff = Math.Abs(proposedRight - canvasWidth);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestRight = canvasWidth;
            }

            foreach (var other in otherCards)
            {
                double oLeft = Canvas.GetLeft(other);
                if (double.IsNaN(oLeft)) oLeft = 0;
                double oWidth = other.ActualWidth;
                double oRight = oLeft + oWidth;

                diff = Math.Abs(proposedRight - oLeft);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestRight = oLeft;
                }
                diff = Math.Abs(proposedRight - oRight);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestRight = oRight;
                }
                diff = Math.Abs(proposedRight - (oLeft - gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestRight = oLeft - gap;
                }
            }

            if (minDiff <= threshold)
                return bestRight;
            return proposedRight;
        }

        private double SnapBottomEdge(double proposedBottom, double top, List<FrameworkElement> otherCards)
        {
            double bestBottom = proposedBottom;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;

            double diff = Math.Abs(proposedBottom - 0);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestBottom = 0;
            }

            foreach (var other in otherCards)
            {
                double oBottom = Canvas.GetBottom(other);
                if (double.IsNaN(oBottom)) oBottom = 0;
                double oHeight = other.ActualHeight;
                double oTop = oBottom + oHeight;

                diff = Math.Abs(proposedBottom - oBottom);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oBottom;
                }
                diff = Math.Abs(proposedBottom - oTop);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oTop;
                }
                diff = Math.Abs(proposedBottom - (oTop + gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestBottom = oTop + gap;
                }
            }

            if (minDiff <= threshold)
                return bestBottom;
            return proposedBottom;
        }

        private double SnapTopEdge(double proposedTop, double bottom, List<FrameworkElement> otherCards)
        {
            double bestTop = proposedTop;
            double minDiff = double.MaxValue;
            const double threshold = 8.0;
            const double gap = 12.0;
            double canvasHeight = MainCanvas.ActualHeight;

            double diff = Math.Abs(proposedTop - canvasHeight);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestTop = canvasHeight;
            }

            foreach (var other in otherCards)
            {
                double oBottom = Canvas.GetBottom(other);
                if (double.IsNaN(oBottom)) oBottom = 0;
                double oHeight = other.ActualHeight;
                double oTop = oBottom + oHeight;

                diff = Math.Abs(proposedTop - oBottom);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestTop = oBottom;
                }
                diff = Math.Abs(proposedTop - oTop);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestTop = oTop;
                }
                diff = Math.Abs(proposedTop - (oBottom - gap));
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestTop = oBottom - gap;
                }
            }

            if (minDiff <= threshold)
                return bestTop;
            return proposedTop;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var settings = SettingsManager.Current;
            if (settings.IsCustomLayout && !settings.IsLayoutLocked)
            {
                var card = sender as FrameworkElement;
                if (card == null) return;

                var mousePosInCard = e.GetPosition(card);
                var edges = GetActiveResizeEdges(card, mousePosInCard);

                _draggedCard = card;
                _dragStartMousePos = e.GetPosition(MainCanvas);

                _dragStartLeft = Canvas.GetLeft(_draggedCard);
                if (double.IsNaN(_dragStartLeft)) _dragStartLeft = 0;

                _dragStartBottom = Canvas.GetBottom(_draggedCard);
                if (double.IsNaN(_dragStartBottom)) _dragStartBottom = 0;

                _dragStartWidth = _draggedCard.Width;
                if (double.IsNaN(_dragStartWidth)) _dragStartWidth = _draggedCard.ActualWidth;

                _dragStartHeight = _draggedCard.Height;
                if (double.IsNaN(_dragStartHeight)) _dragStartHeight = _draggedCard.ActualHeight;

                if (edges != ResizeEdges.None)
                {
                    _isResizingCard = true;
                    _isDraggingCard = false;
                    _activeResizeEdges = edges;
                }
                else
                {
                    _isDraggingCard = true;
                    _isResizingCard = false;
                    _activeResizeEdges = ResizeEdges.None;
                }

                _draggedCard.CaptureMouse();
                e.Handled = true;
            }
        }

        private void Card_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            var card = sender as FrameworkElement;
            if (card == null) return;

            var settings = SettingsManager.Current;
            if (!settings.IsCustomLayout || settings.IsLayoutLocked)
            {
                card.Cursor = Cursors.Arrow;
                return;
            }

            if (_isDraggingCard && _draggedCard == card)
            {
                var currentMousePos = e.GetPosition(MainCanvas);
                double dx = currentMousePos.X - _dragStartMousePos.X;
                double dy = _dragStartMousePos.Y - currentMousePos.Y; // 屏幕 Y 向下，Bottom 向上

                double proposedLeft = _dragStartLeft + dx;
                double proposedBottom = _dragStartBottom + dy;

                var otherCards = GetOtherActiveCards(_draggedCard);

                // Apply snapping
                double snappedLeft = SnapX(proposedLeft, _draggedCard.Width, otherCards);
                double snappedBottom = SnapY(proposedBottom, _draggedCard.Height, otherCards);

                // Boundary checks
                double canvasWidth = MainCanvas.ActualWidth;
                double canvasHeight = MainCanvas.ActualHeight;
                if (canvasWidth > 0)
                    snappedLeft = Math.Max(0, Math.Min(canvasWidth - _draggedCard.Width, snappedLeft));
                if (canvasHeight > 0)
                    snappedBottom = Math.Max(0, Math.Min(canvasHeight - _draggedCard.Height, snappedBottom));

                Canvas.SetLeft(_draggedCard, snappedLeft);
                Canvas.SetBottom(_draggedCard, snappedBottom);

                // Sync to settings
                string name = _draggedCard.Name;
                if (SettingsManager.Current.LayoutPositions.TryGetValue(name, out var pos))
                {
                    pos.Left = snappedLeft;
                    pos.Bottom = snappedBottom;
                }

                // Sync to SettingsWindow if open
                foreach (Window win in System.Windows.Application.Current.Windows)
                {
                    if (win is SettingsWindow sw)
                    {
                        sw.LoadCoordinates(SettingsManager.Current.LayoutPositions);
                    }
                }

                e.Handled = true;
            }
            else if (_isResizingCard && _draggedCard == card)
            {
                var currentMousePos = e.GetPosition(MainCanvas);
                double dx = currentMousePos.X - _dragStartMousePos.X;
                double dy = _dragStartMousePos.Y - currentMousePos.Y; // 屏幕 Y 向下，Bottom 向上

                double canvasWidth = MainCanvas.ActualWidth;
                double canvasHeight = MainCanvas.ActualHeight;

                double newLeft = Canvas.GetLeft(_draggedCard);
                double newBottom = Canvas.GetBottom(_draggedCard);
                double newWidth = _draggedCard.Width;
                double newHeight = _draggedCard.Height;

                const double minWidth = 100.0;
                const double minHeight = 60.0;

                var otherCards = GetOtherActiveCards(_draggedCard);

                // Handle horizontal resizing
                if (_activeResizeEdges.HasFlag(ResizeEdges.Left))
                {
                    double rFixed = _dragStartLeft + _dragStartWidth;
                    double proposedLeft = _dragStartLeft + dx;
                    proposedLeft = Math.Max(0, proposedLeft);
                    
                    double snappedLeft = SnapLeftEdge(proposedLeft, rFixed, otherCards);
                    if (rFixed - snappedLeft < minWidth)
                        snappedLeft = rFixed - minWidth;

                    newLeft = snappedLeft;
                    newWidth = rFixed - newLeft;
                }
                else if (_activeResizeEdges.HasFlag(ResizeEdges.Right))
                {
                    double proposedRight = _dragStartLeft + _dragStartWidth + dx;
                    if (canvasWidth > 0)
                        proposedRight = Math.Min(canvasWidth, proposedRight);

                    double snappedRight = SnapRightEdge(proposedRight, _dragStartLeft, otherCards);
                    if (snappedRight - _dragStartLeft < minWidth)
                        snappedRight = _dragStartLeft + minWidth;

                    newWidth = snappedRight - _dragStartLeft;
                }

                // Handle vertical resizing
                if (_activeResizeEdges.HasFlag(ResizeEdges.Bottom))
                {
                    double tFixed = _dragStartBottom + _dragStartHeight;
                    double proposedBottom = _dragStartBottom + dy;
                    proposedBottom = Math.Max(0, proposedBottom);

                    double snappedBottom = SnapBottomEdge(proposedBottom, tFixed, otherCards);
                    if (tFixed - snappedBottom < minHeight)
                        snappedBottom = tFixed - minHeight;

                    newBottom = snappedBottom;
                    newHeight = tFixed - newBottom;
                }
                else if (_activeResizeEdges.HasFlag(ResizeEdges.Top))
                {
                    double proposedTop = _dragStartBottom + _dragStartHeight + dy;
                    if (canvasHeight > 0)
                        proposedTop = Math.Min(canvasHeight, proposedTop);

                    double snappedTop = SnapTopEdge(proposedTop, _dragStartBottom, otherCards);
                    if (snappedTop - _dragStartBottom < minHeight)
                        snappedTop = _dragStartBottom + minHeight;

                    newHeight = snappedTop - _dragStartBottom;
                }

                // Apply updates to the card
                _draggedCard.Width = newWidth;
                _draggedCard.Height = newHeight;
                Canvas.SetLeft(_draggedCard, newLeft);
                Canvas.SetBottom(_draggedCard, newBottom);

                // Sync to settings
                string name = _draggedCard.Name;
                if (SettingsManager.Current.LayoutPositions.TryGetValue(name, out var pos))
                {
                    pos.Left = newLeft;
                    pos.Bottom = newBottom;
                    pos.Width = newWidth;
                    pos.Height = newHeight;
                }

                // Sync to SettingsWindow if open
                foreach (Window win in System.Windows.Application.Current.Windows)
                {
                    if (win is SettingsWindow sw)
                    {
                        sw.LoadCoordinates(SettingsManager.Current.LayoutPositions);
                    }
                }

                e.Handled = true;
            }
            else
            {
                // Hover edge cursor check
                var mousePosInCard = e.GetPosition(card);
                var edges = GetActiveResizeEdges(card, mousePosInCard);
                card.Cursor = GetCursorForEdges(edges);
            }
        }

        private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((_isDraggingCard || _isResizingCard) && _draggedCard != null)
            {
                _isDraggingCard = false;
                _isResizingCard = false;
                _activeResizeEdges = ResizeEdges.None;
                _draggedCard.ReleaseMouseCapture();

                // 拖动/缩放完毕，持久化保存
                SettingsManager.Save();
                
                // 恢复 cursor 状态
                var settings = SettingsManager.Current;
                bool canDrag = settings.IsCustomLayout && !settings.IsLayoutLocked;
                var mousePosInCard = e.GetPosition(_draggedCard);
                var edges = GetActiveResizeEdges(_draggedCard, mousePosInCard);
                _draggedCard.Cursor = (canDrag && edges != ResizeEdges.None) ? GetCursorForEdges(edges) : (canDrag ? Cursors.SizeAll : Cursors.Arrow);

                _draggedCard = null;
                e.Handled = true;
            }
        }

        private void Card_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_isDraggingCard && !_isResizingCard)
            {
                if (sender is FrameworkElement card)
                {
                    var settings = SettingsManager.Current;
                    bool canDrag = settings.IsCustomLayout && !settings.IsLayoutLocked;
                    card.Cursor = canDrag ? Cursors.SizeAll : Cursors.Arrow;
                }
            }
        }

        // --- CONTEXT MENU EVENTS ---
        private void ContextMenu_Settings_Click(object sender, RoutedEventArgs e)
        {
            OpenSettings();
        }

        private void ContextMenu_ClickThrough_Click(object sender, RoutedEventArgs e)
        {
            ToggleClickThrough();
        }

        private void ContextMenu_Exit_Click(object sender, RoutedEventArgs e)
        {
            ExitApp();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            // 窗体尺寸变动时重新调整卡片大小
            ArrangeLayout();
        }

        private Brush GetWarningColorBrush(float value, HardwareWarningSettings config, bool isTemp)
        {
            Color baseColor;
            if (!config.Enabled)
            {
                var brush = FindResource("AccentBrush") as SolidColorBrush;
                baseColor = brush?.Color ?? Color.FromRgb(0, 173, 181);
            }
            else
            {
                float[] thresholds = isTemp ? config.TempThresholds : config.UsageThresholds;
                if (thresholds == null || thresholds.Length < 3)
                {
                    var brush = FindResource("AccentBrush") as SolidColorBrush;
                    baseColor = brush?.Color ?? Color.FromRgb(0, 173, 181);
                }
                else
                {
                    if (value < thresholds[0])
                        baseColor = (Color)ColorConverter.ConvertFromString("#3498DB"); // Blue
                    else if (value < thresholds[1])
                        baseColor = (Color)ColorConverter.ConvertFromString("#2ECC71"); // Green
                    else if (value < thresholds[2])
                        baseColor = (Color)ColorConverter.ConvertFromString("#F1C40F"); // Yellow
                    else
                        baseColor = (Color)ColorConverter.ConvertFromString("#E74C3C"); // Red
                }
            }

            if (isTemp)
            {
                return new SolidColorBrush(baseColor);
            }
            else
            {
                var gradient = new LinearGradientBrush(
                    baseColor,
                    Color.FromArgb(140, baseColor.R, baseColor.G, baseColor.B),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(1, 0)
                );
                gradient.Freeze();
                return gradient;
            }
        }

        // --- METRICS UPDATE HANDLER ---
        private void OnMetricsUpdated(HardwareMetrics metrics)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                var s = SettingsManager.Current;

                // 1. CPU Card
                if (s.Metrics.CpuEnabled)
                {
                    TxtCpuTemp.Text = $"{metrics.CpuTemp:F0} °C";
                    TxtCpuTemp.Foreground = GetWarningColorBrush(metrics.CpuTemp, s.Metrics.CpuWarning, true);

                    TxtCpuUsageVal.Text = $"占用: {metrics.CpuUsage:F1}%";
                    BarCpuUsage.Value = metrics.CpuUsage;
                    BarCpuUsage.Foreground = GetWarningColorBrush(metrics.CpuUsage, s.Metrics.CpuWarning, false);

                    if (s.Metrics.CpuFreqEnabled) TxtCpuClock.Text = $"{metrics.CpuClock:F0} MHz";
                    // CPU voltage removed
                    if (s.Metrics.CpuEnabled) TxtCpuPower.Text = $"{metrics.CpuPower:F1} W";

                    if (s.Metrics.CpuHotspotEnabled) TxtCpuHotspot.Text = $"Hotspot: {metrics.CpuHotspot:F0}°C";

                    if (s.Metrics.CpuTempChartEnabled) ChartCpuTemp.AddValue(metrics.CpuTemp);
                    if (s.Metrics.CpuClockChartEnabled) ChartCpuClock.AddValue(metrics.CpuClock);
                    if (s.Metrics.CpuPowerChartEnabled) ChartCpuPower.AddValue(metrics.CpuPower);
                }

                // 2. GPU Card
                if (s.Metrics.GpuEnabled)
                {
                    TxtGpuTemp.Text = $"{metrics.GpuTemp:F0} °C";
                    TxtGpuTemp.Foreground = GetWarningColorBrush(metrics.GpuTemp, s.Metrics.GpuWarning, true);

                    TxtGpuUsageVal.Text = $"核心占用: {metrics.GpuUsage:F1}%";
                    BarGpuUsage.Value = metrics.GpuUsage;
                    BarGpuUsage.Foreground = GetWarningColorBrush(metrics.GpuUsage, s.Metrics.GpuWarning, false);
                    
                    float vramUsagePercent = metrics.GpuVramTotalGb > 0 ? (metrics.GpuVramUsedGb / metrics.GpuVramTotalGb) * 100f : 0f;
                    TxtGpuVramUsagePercentVal.Text = $"显存占用: {vramUsagePercent:F1}%";
                    BarGpuVramUsage.Value = vramUsagePercent;
                    BarGpuVramUsage.Foreground = GetWarningColorBrush(vramUsagePercent, s.Metrics.GpuWarning, false);

                    if (s.Metrics.GpuFreqEnabled) TxtGpuClock.Text = $"{metrics.GpuCoreClock:F0} MHz";
                    if (s.Metrics.GpuVramFreqEnabled) TxtGpuVramClock.Text = $"{metrics.GpuMemClock:F0} MHz";
                    if (s.Metrics.GpuVoltageEnabled) TxtGpuVoltage.Text = $"{metrics.GpuVoltage:F2} V";
                    if (s.Metrics.FanRpmEnabled) TxtGpuFan.Text = $"{metrics.GpuFanRpm:F0} RPM";
                    if (s.Metrics.GpuEnabled) TxtGpuPower.Text = $"{metrics.GpuPower:F1} W";
                    if (s.Metrics.GpuVramUsageEnabled) TxtGpuVramVal.Text = $"{metrics.GpuVramUsedGb:F1}/{Math.Max(metrics.GpuVramTotalGb, 1.0f):F0} GB";
                    if (s.Metrics.GpuHotspotEnabled) TxtGpuHotspot.Text = $"Hotspot: {metrics.GpuHotspot:F0}°C";

                    if (s.Metrics.GpuTempChartEnabled) ChartGpuTemp.AddValue(metrics.GpuTemp);
                    if (s.Metrics.GpuClockChartEnabled) ChartGpuClock.AddValue(metrics.GpuCoreClock);
                    if (s.Metrics.GpuPowerChartEnabled) ChartGpuPower.AddValue(metrics.GpuPower);
                }

                // 3. RAM Card
                if (s.Metrics.RamEnabled)
                {
                    TxtRamUsageVal.Text = $"占用: {metrics.RamUsagePercent:F1}%";
                    TxtRamUsedTotal.Text = $"{metrics.RamUsedGb:F1}/{metrics.RamTotalGb:F1} GB";
                    BarRamUsage.Value = metrics.RamUsagePercent;
                    BarRamUsage.Foreground = GetWarningColorBrush(metrics.RamUsagePercent, s.Metrics.RamWarning, false);

                    if (s.Metrics.RamTempEnabled && metrics.RamTemp > 0)
                    {
                        PanelRamTemp.Visibility = Visibility.Visible;
                        TxtRamTemp.Text = $"{metrics.RamTemp:F1} °C";
                        TxtRamTemp.Foreground = GetWarningColorBrush(metrics.RamTemp, s.Metrics.RamWarning, true);
                    }
                    else
                    {
                        PanelRamTemp.Visibility = Visibility.Collapsed;
                    }
                }

                // 3a. Fan Card (独立于 CPU 卡)
                if (s.Metrics.FanRpmEnabled)
                {
                    UpdateFansUI(PanelAllFans, metrics, s);
                }

                // 4. Power Card
                if (s.Metrics.TotalPowerEnabled)
                {
                    TxtTotalPowerVal.Text = $"{metrics.TotalPower:F1} W";
                    TxtPowerCpu.Text = $"{metrics.CpuPower:F1} W";
                    TxtPowerGpu.Text = $"{metrics.GpuPower:F1} W";
                    TxtPowerOffset.Text = $"{s.OffsetPowerW:F1} W";

                    if (s.Metrics.TotalPowerChartEnabled)
                    {
                        ChartTotalPower.AddValue(metrics.TotalPower);
                    }
                }

                // 5. Disk Card
                if (s.Metrics.DiskEnabled)
                {
                    TxtDiskTemp.Text = metrics.DiskTemp > 0 ? $"{metrics.DiskTemp:F0} °C" : "";
                    TxtDiskTemp.Foreground = GetWarningColorBrush(metrics.DiskTemp, s.Metrics.DiskWarning, true);
                    TxtDiskTemp.Visibility = s.Metrics.DiskTempEnabled && metrics.DiskTemp > 0 ? Visibility.Visible : Visibility.Collapsed;

                    UpdateDiskRowsUI(PanelDiskPartitions, metrics.Disks, s);

                    if (s.Metrics.DiskChartEnabled)
                    {
                        ChartDiskTemp.AddValue(metrics.DiskReadSpeed + metrics.DiskWriteSpeed);
                    }
                }

                // 6. Network Card
                if (s.Metrics.NetworkEnabled)
                {
                    TxtNetDownload.Text = FormatNetSpeed(metrics.NetDownloadSpeedKbps);
                    if (s.Metrics.NetworkSpeedEnabled)
                    {
                        TxtNetDownloadSpeed.Text = FormatNetSpeed(metrics.NetDownloadSpeedKbps);
                        TxtNetUpload.Text = FormatNetSpeed(metrics.NetUploadSpeedKbps);
                        TxtNetMaxDownload.Text = FormatNetSpeed(metrics.NetMaxDownloadSpeedKbps);
                        TxtNetMaxUpload.Text = FormatNetSpeed(metrics.NetMaxUploadSpeedKbps);
                    }

                    if (s.Metrics.NetworkChartEnabled)
                    {
                        ChartNetSpeed.AddValue(metrics.NetDownloadSpeedKbps);
                    }
                }
            }));
        }

        private double GetCardLayoutWeight(FrameworkElement card, AppSettings settings)
        {
            if (card == CardCpu)
            {
                double w = 0.8;
                bool cpuChartVisible = settings.Metrics.CpuTempChartEnabled || settings.Metrics.CpuClockChartEnabled || settings.Metrics.CpuPowerChartEnabled;
                if (cpuChartVisible) w += 0.4;
                return w;
            }
            if (card == CardGpu)
            {
                double w = 0.9;
                bool gpuChartVisible = settings.Metrics.GpuTempChartEnabled || settings.Metrics.GpuClockChartEnabled || settings.Metrics.GpuPowerChartEnabled;
                if (gpuChartVisible) w += 0.4;
                return w;
            }
            if (card == CardRam)
            {
                double w = 0.7;
                if (!settings.Metrics.RamBarEnabled) w -= 0.2;
                return w;
            }
            if (card == CardPower)
            {
                double w = 0.7;
                if (settings.Metrics.TotalPowerChartEnabled) w += 0.6;
                return w;
            }
            if (card == CardDisk)
            {
                double w = 0.5;
                if (settings.Metrics.DiskChartEnabled) w += 0.4;
                return w;
            }
            if (card == CardNetwork)
            {
                double w = 0.7;
                if (settings.Metrics.NetworkChartEnabled) w += 0.6;
                return w;
            }
            if (card == CardFan)
            {
                return 0.75; // 增加风扇卡片比重，确保多行风扇能完整显示不被裁剪
            }
            if (card == CardSimpSche)
            {
                return 0.5;
            }
            return 1.5;
        }

        private string FormatNetSpeed(float speedKBps)
        {
            float speedMbps = speedKBps * 8.0f / 1024.0f;
            if (speedKBps >= 1024.0f)
            {
                return $"{speedKBps / 1024.0f:F1} MB/s ({speedMbps:F1} Mbps)";
            }
            return $"{speedKBps:F0} KB/s ({speedMbps:F1} Mbps)";
        }

        private void MainBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!SettingsManager.Current.IsClickThrough && e.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        }

        private void ToggleClickThrough()
        {
            var settings = SettingsManager.Current;
            settings.IsClickThrough = !settings.IsClickThrough;
            SettingsManager.Save();
            ApplySettings();
        }

        private void OpenSettings()
        {
            foreach (Window win in System.Windows.Application.Current.Windows)
            {
                if (win is SettingsWindow)
                {
                    win.Activate();
                    return;
                }
            }

            var settingsWindow = new SettingsWindow();
            settingsWindow.Show();
        }

        private void ExitApp()
        {
            Close();
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            SettingsWindow.SettingsApplied -= ApplySettings;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            _clockTimer?.Stop();
            if (_simpScheTimer != null)
            {
                _simpScheTimer.Stop();
                _simpScheTimer = null;
            }
            MonitorEngine.Instance.Dispose();
            
            SettingsManager.Save();
            
            System.Windows.Application.Current.Shutdown();
        }

        private void RecordOriginalFontSizes(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBlock tb)
                {
                    if (!_originalFontSizes.ContainsKey(tb))
                    {
                        _originalFontSizes[tb] = tb.FontSize;
                    }
                }
                else if (child is DependencyObject depObj)
                {
                    RecordOriginalFontSizes(depObj);
                }
            }
        }

        private void ScaleCardFontSizes(FrameworkElement card, double targetFontSize)
        {
            double ratio = targetFontSize / 12.0;
            if (ratio <= 0) ratio = 1.0;
            ScaleTextBlockFontSizes(card, ratio);
        }

        private void ScaleTextBlockFontSizes(DependencyObject parent, double ratio)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBlock tb)
                {
                    if (_originalFontSizes.TryGetValue(tb, out double originalSize))
                    {
                        tb.FontSize = originalSize * ratio;
                    }
                }
                else if (child is DependencyObject depObj)
                {
                    ScaleTextBlockFontSizes(depObj, ratio);
                }
            }
        }

        private void UpdateDiskRowsUI(StackPanel panel, System.Collections.Generic.List<DiskMetric> disks, AppSettings settings)
        {
            if (panel.Children.Count != disks.Count)
            {
                panel.Children.Clear();
                foreach (var disk in disks)
                {
                    var diskRow = CreateDiskRow(disk, settings);
                    panel.Children.Add(diskRow);
                }
            }
            else
            {
                for (int i = 0; i < disks.Count; i++)
                {
                    var border = panel.Children[i] as Border;
                    if (border != null)
                    {
                        UpdateDiskRowData(border, disks[i], settings);
                    }
                }
            }
        }

        private Border CreateDiskRow(DiskMetric disk, AppSettings settings)
        {
            var border = new Border
            {
                Margin = new Thickness(0, 4, 0, 8),
                Tag = disk.InstanceName
            };

            var mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Disk Name and Temp
            var headerGrid = new Grid();
            
            double diskFontSize = settings.LayoutPositions.TryGetValue("CardDisk", out var pos) ? pos.FontSize : 12;
            double ratio = diskFontSize / 12.0;
            if (ratio <= 0) ratio = 1.0;

            var txtName = new TextBlock
            {
                Text = disk.DisplayName,
                Style = (Style)FindResource("TitleTextStyle"),
                FontSize = 12 * ratio
            };
            _originalFontSizes[txtName] = 12.0;

            var txtTemp = new TextBlock
            {
                Text = disk.Temperature > 0 ? $"{disk.Temperature:F0} °C" : "",
                Style = (Style)FindResource("ValueTextStyle"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Visibility = settings.Metrics.DiskTempEnabled && disk.Temperature > 0 ? Visibility.Visible : Visibility.Collapsed,
                FontSize = 11.5 * ratio
            };
            _originalFontSizes[txtTemp] = 11.5;

            headerGrid.Children.Add(txtName);
            headerGrid.Children.Add(txtTemp);
            Grid.SetRow(headerGrid, 0);
            mainGrid.Children.Add(headerGrid);

            // Row 1: Space Usage % & Read/Write Speeds
            var footerGrid = new Grid();
            var txtUsage = new TextBlock
            {
                Text = settings.Metrics.DiskUsageEnabled ? $"已用空间: {disk.UsagePercent:F1}%" : "",
                Style = (Style)FindResource("LabelTextStyle"),
                FontSize = 10 * ratio
            };
            _originalFontSizes[txtUsage] = 10.0;

            var speedPanel = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Visibility = settings.Metrics.DiskSpeedEnabled ? Visibility.Visible : Visibility.Collapsed
            };
            var dlLabel = new TextBlock
            {
                Text = "读:",
                Style = (Style)FindResource("LabelTextStyle"),
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 11 * ratio
            };
            _originalFontSizes[dlLabel] = 11.0;

            var dlSpeed = new TextBlock
            {
                Text = $"{disk.ReadSpeed:F2} MB/s",
                Style = (Style)FindResource("ValueTextStyle"),
                FontSize = 10 * ratio,
                Margin = new Thickness(2, 0, 8, 0)
            };
            _originalFontSizes[dlSpeed] = 10.0;

            var ulLabel = new TextBlock
            {
                Text = "写:",
                Style = (Style)FindResource("LabelTextStyle"),
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 11 * ratio
            };
            _originalFontSizes[ulLabel] = 11.0;

            var ulSpeed = new TextBlock
            {
                Text = $"{disk.WriteSpeed:F2} MB/s",
                Style = (Style)FindResource("ValueTextStyle"),
                FontSize = 10 * ratio,
                Margin = new Thickness(2, 0, 0, 0)
            };
            _originalFontSizes[ulSpeed] = 10.0;
            speedPanel.Children.Add(dlLabel);
            speedPanel.Children.Add(dlSpeed);
            speedPanel.Children.Add(ulLabel);
            speedPanel.Children.Add(ulSpeed);

            footerGrid.Children.Add(txtUsage);
            footerGrid.Children.Add(speedPanel);
            Grid.SetRow(footerGrid, 1);
            mainGrid.Children.Add(footerGrid);

            border.Child = mainGrid;
            return border;
        }

        private void UpdateDiskRowData(Border border, DiskMetric disk, AppSettings settings)
        {
            var mainGrid = border.Child as Grid;
            if (mainGrid == null) return;

            // Row 0: Header
            var headerGrid = mainGrid.Children[0] as Grid;
            if (headerGrid != null)
            {
                var txtName = headerGrid.Children[0] as TextBlock;
                if (txtName != null) txtName.Text = disk.DisplayName;

                var txtTemp = headerGrid.Children[1] as TextBlock;
                if (txtTemp != null)
                {
                    txtTemp.Text = disk.Temperature > 0 ? $"{disk.Temperature:F0} °C" : "";
                    txtTemp.Foreground = GetWarningColorBrush(disk.Temperature, settings.Metrics.DiskWarning, true);
                    txtTemp.Visibility = settings.Metrics.DiskTempEnabled && disk.Temperature > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            // Row 1: Footer
            var footerGrid = mainGrid.Children[1] as Grid;
            if (footerGrid != null)
            {
                var txtUsage = footerGrid.Children[0] as TextBlock;
                if (txtUsage != null)
                {
                    txtUsage.Text = settings.Metrics.DiskUsageEnabled ? $"已用空间: {disk.UsagePercent:F1}%" : "";
                }

                var speedPanel = footerGrid.Children[1] as StackPanel;
                if (speedPanel != null)
                {
                    speedPanel.Visibility = settings.Metrics.DiskSpeedEnabled ? Visibility.Visible : Visibility.Collapsed;
                    if (speedPanel.Children.Count >= 4)
                    {
                        var dlSpeed = speedPanel.Children[1] as TextBlock;
                        if (dlSpeed != null) dlSpeed.Text = $"{disk.ReadSpeed:F2} MB/s";

                        var ulSpeed = speedPanel.Children[3] as TextBlock;
                        if (ulSpeed != null) ulSpeed.Text = $"{disk.WriteSpeed:F2} MB/s";
                    }
                }
            }
        }

        private void UpdateFansUI(WrapPanel panel, HardwareMetrics metrics, AppSettings settings)
        {
            var fans = new List<(string Name, float Value)>();
            foreach (var fan in metrics.MotherboardFans)
            {
                fans.Add((fan.Name, fan.Value));
            }
            if (metrics.GpuFanRpm > 0)
            {
                fans.Add(("GPU风扇", metrics.GpuFanRpm));
            }

            if (fans.Count == 0)
            {
                panel.Children.Clear();
                var txtEmpty = new TextBlock
                {
                    Text = "未检测到活跃风扇",
                    Style = (Style)FindResource("LabelTextStyle"),
                    Margin = new Thickness(0, 10, 0, 0)
                };
                panel.Children.Add(txtEmpty);
                return;
            }

            // Sync UI items
            if (panel.Children.Count != fans.Count || (panel.Children.Count > 0 && panel.Children[0] is TextBlock))
            {
                panel.Children.Clear();
                foreach (var fan in fans)
                {
                    var fanItem = CreateFanItem(fan.Name, fan.Value);
                    panel.Children.Add(fanItem);
                }
            }
            else
            {
                for (int i = 0; i < fans.Count; i++)
                {
                    var border = panel.Children[i] as Border;
                    if (border != null)
                    {
                        UpdateFanItemData(border, fans[i].Name, fans[i].Value);
                    }
                }
            }
        }

        private Border CreateFanItem(string name, float value)
        {
            var r = Math.Max(SettingsManager.Current.CardCornerRadius - 3.0, 3.0);
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(0.8),
                CornerRadius = new CornerRadius(r),
                Padding = new Thickness(7, 4, 7, 4),
                Width = 110,
                Margin = new Thickness(0, 3, 8, 3)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            double fanFontSize = SettingsManager.Current.LayoutPositions.TryGetValue("CardFan", out var pos) ? pos.FontSize : 12;
            double ratio = fanFontSize / 12.0;
            if (ratio <= 0) ratio = 1.0;

            var txtName = new TextBlock
            {
                Text = AbbreviateFanName(name),
                Style = (Style)FindResource("LabelTextStyle"),
                FontSize = 9.0 * ratio,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _originalFontSizes[txtName] = 9.0;
            Grid.SetColumn(txtName, 0);

            var txtVal = new TextBlock
            {
                Text = $"{value:F0} RPM",
                Style = (Style)FindResource("ValueTextStyle"),
                FontSize = 10.0 * ratio,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            _originalFontSizes[txtVal] = 10.0;
            Grid.SetColumn(txtVal, 1);

            grid.Children.Add(txtName);
            grid.Children.Add(txtVal);
            border.Child = grid;

            return border;
        }

        private void UpdateFanItemData(Border border, string name, float value)
        {
            var r = Math.Max(SettingsManager.Current.CardCornerRadius - 3.0, 3.0);
            border.CornerRadius = new CornerRadius(r);

            var grid = border.Child as Grid;
            if (grid != null && grid.Children.Count >= 2)
            {
                var txtName = grid.Children[0] as TextBlock;
                if (txtName != null) txtName.Text = AbbreviateFanName(name);

                var txtVal = grid.Children[1] as TextBlock;
                if (txtVal != null) txtVal.Text = $"{value:F0} RPM";
            }
        }

        private string AbbreviateFanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";

            // Lowercase and trim for parsing
            string lower = name.ToLower().Trim();

            // Extract trailing digits if any
            string digits = "";
            for (int i = name.Length - 1; i >= 0; i--)
            {
                if (char.IsDigit(name[i]))
                {
                    digits = name[i] + digits;
                }
                else
                {
                    break;
                }
            }

            if (lower.Contains("cpu")) return "CPU";
            if (lower.Contains("gpu") || lower.Contains("显卡")) return "GPU";
            if (lower.Contains("pump") || lower.Contains("水泵") || lower.Contains("水冷")) return "PUMP" + digits;
            if (lower.Contains("chassis") || lower.Contains("机箱") || lower.Contains("cha")) return "CHA" + digits;
            if (lower.Contains("system") || lower.Contains("系统") || lower.Contains("sys")) return "SYS" + digits;
            if (lower.Contains("aux") || lower.Contains("辅助")) return "AUX" + digits;

            // Fallback: strip "风扇" and "fan"
            string clean = name.Replace("风扇", "").Replace("Fan", "").Replace("fan", "").Trim();
            if (clean.Length > 6)
            {
                clean = clean.Substring(0, 6);
            }
            return clean;
        }

        private void UpdateWindowPositionAndSize()
        {
            var settings = SettingsManager.Current;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            System.Windows.Forms.Screen? targetScreen = null;
            if (!string.IsNullOrEmpty(settings.TargetScreenDeviceName))
            {
                foreach (var scr in System.Windows.Forms.Screen.AllScreens)
                {
                    if (scr.DeviceName == settings.TargetScreenDeviceName)
                    {
                        targetScreen = scr;
                        break;
                    }
                }
            }

            if (targetScreen == null)
            {
                var point = new System.Drawing.Point((int)settings.WindowX, (int)settings.WindowY);
                targetScreen = System.Windows.Forms.Screen.FromPoint(point) ?? System.Windows.Forms.Screen.PrimaryScreen;
            }

            if (targetScreen == null) return;

            if (settings.WindowSizeMode == "AutoFit")
            {
                var bounds = targetScreen.Bounds;
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }
            else
            {
                double targetWidth = 1920;
                double targetHeight = 515;

                if (settings.WindowSizeMode == "Custom")
                {
                    targetWidth = settings.CustomWindowWidth;
                    targetHeight = settings.CustomWindowHeight;
                }
                else // Preset
                {
                    if (settings.LayoutMode == "Landscape")
                    {
                        targetWidth = 1920;
                        targetHeight = 515;
                    }
                    else
                    {
                        targetWidth = 515;
                        targetHeight = 1920;
                    }
                }

                Width = targetWidth;
                Height = targetHeight;

                Left = settings.WindowX;
                Top = settings.WindowY;
            }
        }

        private void StartSimpScheDownloadCountTimer()
        {
            _simpScheTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(5)
            };
            _simpScheTimer.Tick += async (s, e) => await FetchSimpScheDownloadCountAsync();
            _simpScheTimer.Start();

            _ = FetchSimpScheDownloadCountAsync();
        }

        private async System.Threading.Tasks.Task FetchSimpScheDownloadCountAsync()
        {
            if (!SettingsManager.Current.Metrics.SimpScheEnabled) return;

            try
            {
                string url = "https://www.lingflame.cn/";
                string html = await _httpClient.GetStringAsync(url);

                var downloadMatch = System.Text.RegularExpressions.Regex.Match(html, @"id=""download-count""[^>]*>(?<count>\d+)");
                var updateMatch = System.Text.RegularExpressions.Regex.Match(html, @"id=""update-count""[^>]*>(?<count>\d+)");

                int downloadCount = 0;
                int updateCount = 0;

                if (downloadMatch.Success)
                {
                    int.TryParse(downloadMatch.Groups["count"].Value, out downloadCount);
                }
                if (updateMatch.Success)
                {
                    int.TryParse(updateMatch.Groups["count"].Value, out updateCount);
                }

                _simpScheDownloadCount = downloadCount;
                _simpScheUpdateCount = updateCount;

                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    TxtSimpScheDownloads.Text = $"总下载量：{downloadCount}";
                    TxtSimpScheUpdates.Text = $"更新下载量：{updateCount}";
                }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to fetch SimpSche download count: {ex.Message}");
            }
        }
    }
}