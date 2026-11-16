using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace MinasokoLauncher.Controls
{
    /// <summary>
    /// 軽量な時系列エリアチャート。最大2系列。
    /// Max が 0 以下の場合は自動スケール。
    /// </summary>
    public class SparkChart : FrameworkElement
    {
        public const int Capacity = 60;

        private readonly List<double> _a = new List<double>();
        private readonly List<double> _b = new List<double>();

        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
            nameof(Stroke), typeof(Brush), typeof(SparkChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty Stroke2Property = DependencyProperty.Register(
            nameof(Stroke2), typeof(Brush), typeof(SparkChart), new FrameworkPropertyMetadata(Brushes.DarkGray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
            nameof(GridBrush), typeof(Brush), typeof(SparkChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MaxProperty = DependencyProperty.Register(
            nameof(Max), typeof(double), typeof(SparkChart), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
        public Brush Stroke2 { get => (Brush)GetValue(Stroke2Property); set => SetValue(Stroke2Property, value); }
        public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
        public double Max { get => (double)GetValue(MaxProperty); set => SetValue(MaxProperty, value); }

        public void Push(double a, double b = double.NaN)
        {
            _a.Add(double.IsNaN(a) ? 0 : a);
            if (_a.Count > Capacity) _a.RemoveAt(0);
            if (!double.IsNaN(b))
            {
                _b.Add(b);
                if (_b.Count > Capacity) _b.RemoveAt(0);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 2 || h <= 2) return;

            // 透明な背景 (ヒットテスト用) + 補助線
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (GridBrush != null)
            {
                var pen = new Pen(GridBrush, 1);
                pen.Freeze();
                for (int i = 1; i <= 3; i++)
                {
                    double y = Math.Round(h * i / 4) + 0.5;
                    dc.DrawLine(pen, new Point(0, y), new Point(w, y));
                }
            }

            double max = Max;
            if (max <= 0)
            {
                max = 1;
                foreach (var v in _a) max = Math.Max(max, v);
                foreach (var v in _b) max = Math.Max(max, v);
                max *= 1.15;
            }

            if (_b.Count > 1) DrawSeries(dc, _b, Stroke2, max, w, h);
            if (_a.Count > 1) DrawSeries(dc, _a, Stroke, max, w, h);
        }

        private static void DrawSeries(DrawingContext dc, List<double> values, Brush stroke, double max, double w, double h)
        {
            double step = w / (Capacity - 1);
            double x0 = w - step * (values.Count - 1);
            const double pad = 2;
            double Y(double v) => pad + (h - pad * 2) * (1 - Math.Clamp(v / max, 0, 1));

            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var ctx = line.Open())
            using (var actx = area.Open())
            {
                ctx.BeginFigure(new Point(x0, Y(values[0])), false, false);
                actx.BeginFigure(new Point(x0, h), true, true);
                actx.LineTo(new Point(x0, Y(values[0])), false, false);
                for (int i = 1; i < values.Count; i++)
                {
                    var pt = new Point(x0 + step * i, Y(values[i]));
                    ctx.LineTo(pt, true, true);
                    actx.LineTo(pt, false, false);
                }
                actx.LineTo(new Point(w, h), false, false);
            }
            line.Freeze();
            area.Freeze();

            var color = (stroke as SolidColorBrush)?.Color ?? Colors.Gray;
            var fill = new LinearGradientBrush(
                Color.FromArgb(70, color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B), 90);
            fill.Freeze();
            var pen = new Pen(stroke, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();

            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, pen, line);
            // 最新値のマーカー
            var last = new Point(w - 0.5, Y(values[^1]));
            dc.DrawEllipse(stroke, null, new Point(Math.Min(last.X, w - 3), last.Y), 2.6, 2.6);
        }
    }
}
