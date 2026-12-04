using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FlyScreen.Ui.Controls;

/// <summary>环形进度，对标 WPF-UI ProgressRing（不确定 / 确定进度）。</summary>
[TemplatePart(Name = "PART_DeterminateArc", Type = typeof(Path))]
public class ProgressRing : Control
{
    private Path? _arc;

    static ProgressRing()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ProgressRing),
            new FrameworkPropertyMetadata(typeof(ProgressRing)));
    }

    public static readonly DependencyProperty IsIndeterminateProperty =
        DependencyProperty.Register(nameof(IsIndeterminate), typeof(bool), typeof(ProgressRing),
            new PropertyMetadata(true, OnVisualChanged));

    /// <summary>确定进度 0–100。</summary>
    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(nameof(Progress), typeof(double), typeof(ProgressRing),
            new PropertyMetadata(0d, OnVisualChanged));

    public bool IsIndeterminate
    {
        get => (bool)GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _arc = GetTemplateChild("PART_DeterminateArc") as Path;
        UpdateDeterminateArc();
        SizeChanged += (_, _) => UpdateDeterminateArc();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ProgressRing ring)
            ring.UpdateDeterminateArc();
    }

    private void UpdateDeterminateArc()
    {
        if (_arc is null || IsIndeterminate) return;
        var w = ActualWidth > 0 ? ActualWidth : Width;
        var h = ActualHeight > 0 ? ActualHeight : Height;
        if (w <= 0 || h <= 0) return;

        var thickness = 3.0;
        var radius = Math.Min(w, h) / 2 - thickness;
        var center = new Point(w / 2, h / 2);
        var pct = Math.Clamp(Progress, 0, 100) / 100.0;
        if (pct <= 0)
        {
            _arc.Data = Geometry.Empty;
            return;
        }

        var angle = pct * 360;
        var start = new Point(center.X, center.Y - radius);
        var rad = (angle - 90) * Math.PI / 180;
        var end = new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
        var large = angle > 180;

        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            IsLargeArc = large,
            SweepDirection = SweepDirection.Clockwise
        });
        _arc.Data = new PathGeometry(new[] { fig });
    }
}
