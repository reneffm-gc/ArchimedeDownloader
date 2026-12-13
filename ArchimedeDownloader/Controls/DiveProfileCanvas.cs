using System.Windows;
using System.Windows.Media;
using ArchiLog.Localization;
using ArchiLog.Models;

namespace ArchiLog.Controls;

public sealed class DiveProfileCanvas : FrameworkElement
{
    public static readonly DependencyProperty DiveProperty =
        DependencyProperty.Register(
            nameof(Dive),
            typeof(DiveRecord),
            typeof(DiveProfileCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public DiveRecord? Dive
    {
        get => (DiveRecord?)GetValue(DiveProperty);
        set => SetValue(DiveProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 20 || height <= 20)
            return;

        var backgroundBrush = new SolidColorBrush(Color.FromRgb(248, 251, 254));
        var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(210, 224, 236)), 1);
        dc.DrawRoundedRectangle(backgroundBrush, borderPen, new Rect(0.5, 0.5, width - 1, height - 1), 6, 6);

        var dive = Dive;
        if (dive is null || dive.Samples.Count == 0)
        {
            DrawCenteredMessage(dc, width, height,
                dive is null
                    ? AppStrings.Instance.ProfileSelectDiveHint
                    : AppStrings.Instance.ProfileNoSamplesHint);
            return;
        }

        const double padLeft = 48;
        const double padRight = 18;
        const double padTop = 14;
        const double padBottom = 26;

        double plotW = width - padLeft - padRight;
        double plotH = height - padTop - padBottom;
        if (plotW <= 10 || plotH <= 10)
            return;

        double maxDepth = Math.Max(dive.Samples.Max(s => s.DepthMeters), dive.MaxDepthMeters);
        if (maxDepth < 5.0) maxDepth = 5.0;
        double depthStep = maxDepth <= 15 ? 5 : maxDepth <= 40 ? 10 : 15;
        double yAxisMax = Math.Ceiling(maxDepth / depthStep) * depthStep;

        bool appendSurfaceEnd = dive.Samples[^1].DepthMeters > 0.0;
        int surfaceEndTime = appendSurfaceEnd
            ? dive.GetSurfaceEndTimeSeconds()
            : dive.Samples[^1].TimeSeconds;

        int maxTime = Math.Max(surfaceEndTime, 60);
        double maxMinutes = Math.Ceiling(maxTime / 60.0);
        double minStep = maxMinutes <= 20 ? 5 : maxMinutes <= 60 ? 10 : 15;
        double xAxisMaxSeconds = Math.Ceiling(maxMinutes / minStep) * minStep * 60.0;
        if (xAxisMaxSeconds < 60) xAxisMaxSeconds = 60;

        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(225, 234, 242)), 1);
        var axisPen = new Pen(new SolidColorBrush(Color.FromRgb(160, 178, 194)), 1);
        var labelBrush = new SolidColorBrush(Color.FromRgb(90, 108, 124));
        var typeface = new Typeface("Segoe UI");
        var culture = AppStrings.Instance.CurrentCulture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Horizontal depth grid lines
        for (double d = 0; d <= yAxisMax + 0.001; d += depthStep)
        {
            double y = padTop + (d / yAxisMax) * plotH;
            dc.DrawLine(d == 0 ? axisPen : gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));

            var text = new FormattedText(
                $"{d.ToString("0", culture)} m",
                culture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                labelBrush,
                dpi);
            dc.DrawText(text, new Point(padLeft - text.Width - 8, y - text.Height / 2));
        }

        // Vertical time grid lines
        for (double sec = 0; sec <= xAxisMaxSeconds + 0.001; sec += minStep * 60.0)
        {
            double x = padLeft + (sec / xAxisMaxSeconds) * plotW;
            dc.DrawLine(sec == 0 ? axisPen : gridPen, new Point(x, padTop), new Point(x, padTop + plotH));

            var text = new FormattedText(
                $"{(sec / 60.0).ToString("0", culture)} min",
                culture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                labelBrush,
                dpi);
            dc.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, padLeft, width - text.Width - 4), padTop + plotH + 5));
        }

        // Build profile geometry
        var points = new List<Point>(dive.Samples.Count + 2);
        if (dive.Samples[0].TimeSeconds > 0)
        {
            points.Add(new Point(padLeft, padTop));
        }

        Point maxDepthPoint = new(padLeft, padTop);
        double peakDepth = -1;

        foreach (var sample in dive.Samples)
        {
            double x = padLeft + (sample.TimeSeconds / xAxisMaxSeconds) * plotW;
            double y = padTop + (sample.DepthMeters / yAxisMax) * plotH;
            var pt = new Point(x, y);
            points.Add(pt);

            if (sample.DepthMeters > peakDepth)
            {
                peakDepth = sample.DepthMeters;
                maxDepthPoint = pt;
            }
        }

        if (appendSurfaceEnd)
        {
            double endX = padLeft + (surfaceEndTime / xAxisMaxSeconds) * plotW;
            points.Add(new Point(endX, padTop));
        }

        if (points.Count >= 2)
        {
            // Area fill under surface line
            var fillGeometry = new StreamGeometry();
            using (var ctx = fillGeometry.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, padTop), isFilled: true, isClosed: true);
                foreach (var pt in points)
                {
                    ctx.LineTo(pt, isStroked: false, isSmoothJoin: false);
                }
                ctx.LineTo(new Point(points[^1].X, padTop), isStroked: false, isSmoothJoin: false);
            }
            fillGeometry.Freeze();

            var fillBrush = new LinearGradientBrush(
                Color.FromArgb(55, 14, 116, 204),
                Color.FromArgb(145, 10, 74, 140),
                new Point(0, 0),
                new Point(0, 1));
            dc.DrawGeometry(fillBrush, null, fillGeometry);

            // Profile curve stroke
            var lineGeometry = new StreamGeometry();
            using (var ctx = lineGeometry.Open())
            {
                ctx.BeginFigure(points[0], isFilled: false, isClosed: false);
                for (int i = 1; i < points.Count; i++)
                {
                    ctx.LineTo(points[i], isStroked: true, isSmoothJoin: true);
                }
            }
            lineGeometry.Freeze();

            var linePen = new Pen(new SolidColorBrush(Color.FromRgb(12, 92, 168)), 2.2)
            {
                LineJoin = PenLineJoin.Round
            };
            dc.DrawGeometry(null, linePen, lineGeometry);

            // Max depth dot
            if (peakDepth > 0)
            {
                dc.DrawEllipse(
                    new SolidColorBrush(Color.FromRgb(220, 62, 54)),
                    new Pen(Brushes.White, 1.5),
                    maxDepthPoint,
                    4,
                    4);
            }
        }
    }

    private void DrawCenteredMessage(DrawingContext dc, double width, double height, string message)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = new FormattedText(
            message,
            AppStrings.Instance.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            12.5,
            new SolidColorBrush(Color.FromRgb(120, 136, 150)),
            dpi);
        dc.DrawText(text, new Point((width - text.Width) / 2, (height - text.Height) / 2));
    }
}
