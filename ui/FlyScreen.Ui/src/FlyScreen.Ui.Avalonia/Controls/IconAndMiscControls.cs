using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>可绑定起止角度的圆弧。</summary>
public class Arc : Control
{
    public static readonly StyledProperty<double> StartAngleProperty =
        AvaloniaProperty.Register<Arc, double>(nameof(StartAngle));
    public static readonly StyledProperty<double> EndAngleProperty =
        AvaloniaProperty.Register<Arc, double>(nameof(EndAngle), 90d);
    public static readonly StyledProperty<double> SweepAngleProperty =
        AvaloniaProperty.Register<Arc, double>(nameof(SweepAngle), 90d);
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<Arc, IBrush?>(nameof(Stroke), Brushes.DodgerBlue);
    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<Arc, double>(nameof(StrokeThickness), 2d);
    public static readonly StyledProperty<SweepDirection> SweepDirectionProperty =
        AvaloniaProperty.Register<Arc, SweepDirection>(nameof(SweepDirection), SweepDirection.Clockwise);

    static Arc() => AffectsRender<Arc>(StartAngleProperty, EndAngleProperty, SweepAngleProperty, StrokeProperty, StrokeThicknessProperty, SweepDirectionProperty);

    public double StartAngle { get => GetValue(StartAngleProperty); set => SetValue(StartAngleProperty, value); }
    public double EndAngle { get => GetValue(EndAngleProperty); set => SetValue(EndAngleProperty, value); }
    public double SweepAngle { get => GetValue(SweepAngleProperty); set => SetValue(SweepAngleProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public SweepDirection SweepDirection { get => GetValue(SweepDirectionProperty); set => SetValue(SweepDirectionProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || Stroke is null || StrokeThickness <= 0) return;
        var sweep = Math.Abs(SweepAngle - 90d) > .001 ? SweepAngle : NormalizeSweep(StartAngle, EndAngle, SweepDirection);
        if (Math.Abs(sweep) < .01) return;
        sweep = Math.Clamp(sweep, -359.99, 359.99);
        var radiusX = Math.Max(0, (Bounds.Width - StrokeThickness) / 2);
        var radiusY = Math.Max(0, (Bounds.Height - StrokeThickness) / 2);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var start = PointOnEllipse(center, radiusX, radiusY, StartAngle);
        var end = PointOnEllipse(center, radiusX, radiusY, StartAngle + sweep);
        var geometry = new StreamGeometry();
        using (var gc = geometry.Open())
        {
            gc.BeginFigure(start, false);
            gc.ArcTo(end, new Size(radiusX, radiusY), 0, Math.Abs(sweep) > 180,
                sweep >= 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            gc.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Stroke, StrokeThickness, lineCap: PenLineCap.Round), geometry);
    }

    private static Point PointOnEllipse(Point center, double rx, double ry, double degrees)
    {
        var radians = (degrees - 90) * Math.PI / 180;
        return new Point(center.X + rx * Math.Cos(radians), center.Y + ry * Math.Sin(radians));
    }

    private static double NormalizeSweep(double start, double end, SweepDirection direction)
    {
        var delta = end - start;
        if (direction == SweepDirection.Clockwise) { while (delta <= 0) delta += 360; }
        else { while (delta >= 0) delta -= 360; }
        return delta;
    }
}

/// <summary>支持圆角裁剪的图片。</summary>
public class Image : Border
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<Image, IImage?>(nameof(Source));
    public static readonly StyledProperty<Stretch> StretchProperty =
        AvaloniaProperty.Register<Image, Stretch>(nameof(Stretch), Stretch.Uniform);
    private readonly global::Avalonia.Controls.Image _image = new();

    public Image()
    {
        Child = _image;
        ClipToBounds = true;
    }

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Stretch Stretch { get => GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) _image.Source = Source;
        else if (change.Property == StretchProperty) _image.Stretch = Stretch;
    }
}

public class ImageIcon : Border
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<ImageIcon, IImage?>(nameof(Source));
    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<ImageIcon, double>(nameof(IconSize), 16d);
    private readonly global::Avalonia.Controls.Image _image = new() { Stretch = Stretch.Uniform };

    public ImageIcon()
    {
        Child = _image;
        ClipToBounds = true;
        Update();
    }

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double IconSize { get => GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == IconSizeProperty) Update();
    }

    private void Update() { _image.Source = Source; Width = Height = IconSize; }
}

public class FontIcon : global::Avalonia.Controls.TextBlock
{
    public static readonly StyledProperty<string> GlyphProperty =
        AvaloniaProperty.Register<FontIcon, string>(nameof(Glyph), string.Empty);
    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<FontIcon, double>(nameof(IconSize), 16d);

    public FontIcon()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        TextAlignment = TextAlignment.Center;
    }

    public string Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public double IconSize { get => GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty) Text = Glyph;
        else if (change.Property == IconSizeProperty) FontSize = IconSize;
    }
}

/// <summary>
/// Avalonia 托盘图标适配器。通过反射使用当前 Avalonia 平台的 TrayIcon，
/// 在不支持托盘的平台上保持无操作。
/// </summary>
public class NotifyIcon : AvaloniaObject, IDisposable
{
    public static readonly StyledProperty<bool> ShowInTrayProperty =
        AvaloniaProperty.Register<NotifyIcon, bool>(nameof(ShowInTray));
    public static readonly StyledProperty<string> TooltipTextProperty =
        AvaloniaProperty.Register<NotifyIcon, string>(nameof(TooltipText), string.Empty);
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<NotifyIcon, object?>(nameof(Icon));
    public static readonly StyledProperty<object?> MenuProperty =
        AvaloniaProperty.Register<NotifyIcon, object?>(nameof(Menu));
    private object? _tray;

    public NotifyIcon() => PropertyChanged += (_, _) => Sync();
    public bool ShowInTray { get => GetValue(ShowInTrayProperty); set => SetValue(ShowInTrayProperty, value); }
    public string TooltipText { get => GetValue(TooltipTextProperty); set => SetValue(TooltipTextProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public object? Menu { get => GetValue(MenuProperty); set => SetValue(MenuProperty, value); }

    private void Sync()
    {
        var type = Type.GetType("Avalonia.Controls.TrayIcon, Avalonia.Controls");
        if (type is null) return;
        _tray ??= Activator.CreateInstance(type);
        Set(type, "IsVisible", ShowInTray);
        Set(type, "ToolTipText", TooltipText);
        Set(type, "Icon", Icon);
        Set(type, "Menu", Menu);
    }

    private void Set(Type type, string name, object? value)
    {
        var property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
        if (property?.CanWrite == true && (value is null || property.PropertyType.IsInstanceOfType(value)))
            property.SetValue(_tray, value);
    }

    public void Dispose()
    {
        if (_tray is IDisposable disposable) disposable.Dispose();
        _tray = null;
        GC.SuppressFinalize(this);
    }
}
