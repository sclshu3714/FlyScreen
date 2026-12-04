using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FlyScreen.Ui.Controls;

/// <summary>圆弧形状，对标 WPF-UI Arc。</summary>
public class Arc : Shape
{
    public static readonly DependencyProperty StartAngleProperty =
        DependencyProperty.Register(nameof(StartAngle), typeof(double), typeof(Arc),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderPropertyChanged));

    public static readonly DependencyProperty EndAngleProperty =
        DependencyProperty.Register(nameof(EndAngle), typeof(double), typeof(Arc),
            new FrameworkPropertyMetadata(90d, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderPropertyChanged));

    public static readonly DependencyProperty SweepDirectionProperty =
        DependencyProperty.Register(nameof(SweepDirection), typeof(SweepDirection), typeof(Arc),
            new FrameworkPropertyMetadata(SweepDirection.Clockwise, FrameworkPropertyMetadataOptions.AffectsRender,
                OnRenderPropertyChanged));

    static Arc()
    {
        StrokeStartLineCapProperty.OverrideMetadata(typeof(Arc),
            new FrameworkPropertyMetadata(PenLineCap.Round, OnRenderPropertyChanged));
        StrokeEndLineCapProperty.OverrideMetadata(typeof(Arc),
            new FrameworkPropertyMetadata(PenLineCap.Round, OnRenderPropertyChanged));
    }

    public double StartAngle
    {
        get => (double)GetValue(StartAngleProperty);
        set => SetValue(StartAngleProperty, value);
    }

    public double EndAngle
    {
        get => (double)GetValue(EndAngleProperty);
        set => SetValue(EndAngleProperty, value);
    }

    public SweepDirection SweepDirection
    {
        get => (SweepDirection)GetValue(SweepDirectionProperty);
        set => SetValue(SweepDirectionProperty, value);
    }

    protected override Geometry DefiningGeometry => BuildGeometry(RenderSize);

    protected override Size ArrangeOverride(Size finalSize)
    {
        InvalidateVisual();
        return base.ArrangeOverride(finalSize);
    }

    private static void OnRenderPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Arc arc)
            arc.InvalidateVisual();
    }

    private Geometry BuildGeometry(Size size)
    {
        var w = size.Width;
        var h = size.Height;
        if (w <= 0 || h <= 0)
            return Geometry.Empty;

        var thickness = StrokeThickness;
        var radiusX = Math.Max(0, (w - thickness) / 2);
        var radiusY = Math.Max(0, (h - thickness) / 2);
        var offset = thickness / 2;

        var start = PointOnEllipse(radiusX, radiusY, StartAngle);
        var end = PointOnEllipse(radiusX, radiusY, EndAngle);
        var sweep = NormalizeSweep(StartAngle, EndAngle, SweepDirection);
        if (Math.Abs(sweep) < 0.01)
            return Geometry.Empty;

        var fig = new PathFigure
        {
            StartPoint = new Point(start.X + offset, start.Y + offset),
            IsClosed = false
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(end.X + offset, end.Y + offset),
            Size = new Size(radiusX, radiusY),
            IsLargeArc = Math.Abs(sweep) > 180,
            SweepDirection = SweepDirection
        });
        return new PathGeometry(new[] { fig });
    }

    private static Point PointOnEllipse(double rx, double ry, double angleDegrees)
    {
        var rad = (angleDegrees - 90) * Math.PI / 180;
        return new Point(rx + rx * Math.Cos(rad), ry + ry * Math.Sin(rad));
    }

    private static double NormalizeSweep(double start, double end, SweepDirection direction)
    {
        var delta = end - start;
        if (direction == SweepDirection.Clockwise)
        {
            while (delta <= 0) delta += 360;
            while (delta > 360) delta -= 360;
        }
        else
        {
            while (delta >= 0) delta -= 360;
            while (delta < -360) delta += 360;
        }

        return delta;
    }
}