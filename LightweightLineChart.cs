using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;

namespace HardwareMonitor
{
    public class LightweightLineChart : FrameworkElement
    {
        public static readonly DependencyProperty MinValueProperty =
            DependencyProperty.Register(nameof(MinValue), typeof(float), typeof(LightweightLineChart),
                new FrameworkPropertyMetadata(0f, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MaxValueProperty =
            DependencyProperty.Register(nameof(MaxValue), typeof(float), typeof(LightweightLineChart),
                new FrameworkPropertyMetadata(100f, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GridLinesProperty =
            DependencyProperty.Register(nameof(GridLines), typeof(int), typeof(LightweightLineChart),
                new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeColorProperty =
            DependencyProperty.Register(nameof(StrokeColor), typeof(Color), typeof(LightweightLineChart),
                new FrameworkPropertyMetadata(Color.FromRgb(0, 173, 181), FrameworkPropertyMetadataOptions.AffectsRender));

        public float MinValue
        {
            get => (float)GetValue(MinValueProperty);
            set => SetValue(MinValueProperty, value);
        }

        public float MaxValue
        {
            get => (float)GetValue(MaxValueProperty);
            set => SetValue(MaxValueProperty, value);
        }

        public int GridLines
        {
            get => (int)GetValue(GridLinesProperty);
            set => SetValue(GridLinesProperty, value);
        }

        public Color StrokeColor
        {
            get => (Color)GetValue(StrokeColorProperty);
            set => SetValue(StrokeColorProperty, value);
        }

        private readonly List<float> _history = new List<float>();
        private const int MaxPoints = 60; // 显示60个点
        private DateTime _lastUpdateTime = DateTime.Now;
        private float _currentValue = 0f;

        public static readonly DependencyProperty AutoScaleProperty =
            DependencyProperty.Register(nameof(AutoScale), typeof(bool), typeof(LightweightLineChart),
                new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        public bool AutoScale
        {
            get => (bool)GetValue(AutoScaleProperty);
            set => SetValue(AutoScaleProperty, value);
        }

        public LightweightLineChart()
        {
            ClipToBounds = true;
            Loaded += (s, e) =>
            {
                CompositionTarget.Rendering -= OnRendering;
                CompositionTarget.Rendering += OnRendering;
            };
            Unloaded += (s, e) =>
            {
                CompositionTarget.Rendering -= OnRendering;
            };
        }

        public void AddValue(float value)
        {
            _currentValue = value;
            _history.Add(value);
            if (_history.Count > MaxPoints + 2)
            {
                _history.RemoveAt(0);
            }
            _lastUpdateTime = DateTime.Now;

            int targetFps = SettingsManager.Current.UiRefreshRate;
            if (targetFps <= 1) 
            {
                _currentT = 1.0; // 禁用平滑滑动，直接让最新点到达最终位置
            } 
            else 
            {
                UpdateInterpolationRatio(DateTime.Now);
            }
            
            InvalidateVisual();
        }

        public void Clear()
        {
            _history.Clear();
            InvalidateVisual();
        }

        private DateTime _lastRenderTime = DateTime.MinValue;
        private double _currentT = 0;

        private void UpdateInterpolationRatio(DateTime now)
        {
            double elapsedMs = (now - _lastUpdateTime).TotalMilliseconds;
            double interval = SettingsManager.Current.SamplingIntervalMs;
            if (interval <= 0) interval = 1000;
            _currentT = Math.Min(elapsedMs / interval, 1.0);
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            var now = DateTime.Now;
            double elapsed = (now - _lastRenderTime).TotalMilliseconds;
            int targetFps = SettingsManager.Current.UiRefreshRate;
            if (targetFps <= 1) return; // 如果是1Hz模式，完全交由AddValue控制重绘，不进行补帧插值

            if (targetFps > 60) targetFps = 60;

            double minMsPerFrame = 1000.0 / targetFps;
            // 减去微小的误差偏移量（0.5ms）以解决高精度计时器抖动导致帧率微幅偏低的问题
            if (elapsed >= minMsPerFrame - 0.5)
            {
                _lastRenderTime = now;
                if (_history.Count > 0)
                {
                    UpdateInterpolationRatio(now);
                    InvalidateVisual();
                }
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            double width = ActualWidth;
            double height = ActualHeight;

            if (width < 10 || height < 10) return;

            // 1. 绘制背景暗色框
            var backgroundBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
            backgroundBrush.Freeze();
            drawingContext.DrawRoundedRectangle(backgroundBrush, null, new Rect(0, 0, width, height), 4, 4);

            // 2. 绘制参考虚线网格线
            var gridBrush = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
            gridBrush.Freeze();
            var gridPen = new Pen(gridBrush, 0.8)
            {
                DashStyle = new DashStyle(new double[] { 4, 4 }, 0)
            };
            gridPen.Freeze();
            for (int i = 1; i < GridLines; i++)
            {
                double y = height * i / GridLines;
                drawingContext.DrawLine(gridPen, new Point(0, y), new Point(width, y));
            }

            if (_history.Count < 2) return;

            // 3. 使用由帧率控制器更新的缓存插值比例计算滑动偏移量
            double pointSpacing = width / (MaxPoints - 1);
            double xOffset = -_currentT * pointSpacing; // 向左平移

            // 4. 构建数据线路径
            var points = new List<Point>();
            
            float minVal = MinValue;
            float maxVal = MaxValue;

            if (AutoScale && _history.Count >= 2)
            {
                // 自适应量程：根据历史数据动态计算
                float dataMin = float.MaxValue;
                float dataMax = float.MinValue;
                foreach (var v in _history)
                {
                    if (v < dataMin) dataMin = v;
                    if (v > dataMax) dataMax = v;
                }
                float margin = Math.Max((dataMax - dataMin) * 0.1f, 1f);
                minVal = Math.Max(MinValue, dataMin - margin);
                maxVal = dataMax + margin;
            }
            else
            {
                // 固定量程：但若数据超出 MaxValue，动态扩大上限防止折线被压在顶边缘
                float dataMax = float.MinValue;
                foreach (var v in _history) { if (v > dataMax) dataMax = v; }
                if (dataMax > maxVal) maxVal = dataMax * 1.1f; // 超出时扩大 10%
            }

            float range = maxVal - minVal;
            if (range <= 0) range = 1;

            // 从历史数据中计算坐标。我们多绘制一个点，用来从屏幕右侧平滑滑入
            int count = _history.Count;
            for (int i = 0; i < count; i++)
            {
                // 计算横坐标。最后添加的点如果在右边界，通过减去xOffset可以在滑入时完全平滑
                double x = (MaxPoints - count + i) * pointSpacing + xOffset;
                
                // 归一化y坐标
                float val = _history[i];
                double y = height - ((val - minVal) / range) * height;
                
                // 限制在画布内 (ClipToBounds=true 已保证，但防止极端值仍加限制)
                y = Math.Max(0, Math.Min(height, y));
                points.Add(new Point(x, y));
            }

            // 5. 绘制填充渐变色区域 (Area Chart)
            var areaGeometry = new StreamGeometry();
            using (var ctx = areaGeometry.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, height), true, true);
                foreach (var pt in points)
                {
                    ctx.LineTo(pt, true, false);
                }
                ctx.LineTo(new Point(points[points.Count - 1].X, height), true, false);
            }
            areaGeometry.Freeze();

            var areaGradient = new LinearGradientBrush(
                Color.FromArgb(40, StrokeColor.R, StrokeColor.G, StrokeColor.B),
                Color.FromArgb(0, StrokeColor.R, StrokeColor.G, StrokeColor.B),
                new Point(0, 0),
                new Point(0, 1)
            );
            areaGradient.Freeze();
            drawingContext.DrawGeometry(areaGradient, null, areaGeometry);

            // 6. 绘制表面折线 (Stroke Line)
            var lineGeometry = new StreamGeometry();
            using (var ctx = lineGeometry.Open())
            {
                ctx.BeginFigure(points[0], false, false);
                for (int i = 1; i < points.Count; i++)
                {
                    ctx.LineTo(points[i], true, false);
                }
            }
            lineGeometry.Freeze();

            var strokeBrush = new SolidColorBrush(StrokeColor);
            strokeBrush.Freeze();
            var linePen = new Pen(strokeBrush, 1.5);
            linePen.Freeze();
            drawingContext.DrawGeometry(null, linePen, lineGeometry);
        }
    }
}
