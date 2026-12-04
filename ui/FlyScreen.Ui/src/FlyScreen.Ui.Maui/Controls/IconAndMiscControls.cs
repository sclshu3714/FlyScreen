using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>GraphicsView 圆弧，支持 StartAngle / EndAngle / SweepAngle。</summary>
public class Arc : GraphicsView
{
    public static readonly BindableProperty StartAngleProperty =
        BindableProperty.Create(nameof(StartAngle), typeof(double), typeof(Arc), 0d, propertyChanged: Changed);
    public static readonly BindableProperty EndAngleProperty =
        BindableProperty.Create(nameof(EndAngle), typeof(double), typeof(Arc), 90d, propertyChanged: Changed);
    public static readonly BindableProperty SweepAngleProperty =
        BindableProperty.Create(nameof(SweepAngle), typeof(double), typeof(Arc), double.NaN, propertyChanged: Changed);
    public static readonly BindableProperty StrokeProperty =
        BindableProperty.Create(nameof(Stroke), typeof(Color), typeof(Arc), Colors.DodgerBlue, propertyChanged: Changed);
    public static readonly BindableProperty StrokeThicknessProperty =
        BindableProperty.Create(nameof(StrokeThickness), typeof(double), typeof(Arc), 2d, propertyChanged: Changed);

    private readonly ArcDrawable _drawable = new();
    public Arc() => Drawable = _drawable;
    public double StartAngle { get => (double)GetValue(StartAngleProperty); set => SetValue(StartAngleProperty, value); }
    public double EndAngle { get => (double)GetValue(EndAngleProperty); set => SetValue(EndAngleProperty, value); }
    public double SweepAngle { get => (double)GetValue(SweepAngleProperty); set => SetValue(SweepAngleProperty, value); }
    public Color Stroke { get => (Color)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    private static void Changed(BindableObject bindable, object oldValue, object newValue)
    {
        var arc = (Arc)bindable;
        arc._drawable.Start = (float)arc.StartAngle;
        arc._drawable.Sweep = (float)(double.IsNaN(arc.SweepAngle) ? arc.EndAngle - arc.StartAngle : arc.SweepAngle);
        arc._drawable.Stroke = arc.Stroke;
        arc._drawable.Thickness = (float)arc.StrokeThickness;
        arc.Invalidate();
    }

    private sealed class ArcDrawable : IDrawable
    {
        public float Start, Sweep, Thickness = 2;
        public Color Stroke = Colors.DodgerBlue;
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            var radiusX = Math.Max(0, (dirtyRect.Width - Thickness) / 2);
            var radiusY = Math.Max(0, (dirtyRect.Height - Thickness) / 2);
            if (radiusX <= 0 || radiusY <= 0 || Math.Abs(Sweep) < .01) return;
            var center = dirtyRect.Center;
            var steps = Math.Max(2, (int)(Math.Abs(Sweep) / 3));
            var path = new PathF();
            for (var i = 0; i <= steps; i++)
            {
                var rad = (Start + Sweep * i / steps - 90) * MathF.PI / 180;
                var x = center.X + radiusX * MathF.Cos(rad);
                var y = center.Y + radiusY * MathF.Sin(rad);
                if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            canvas.StrokeColor = Stroke;
            canvas.StrokeSize = Thickness;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawPath(path);
        }
    }
}

/// <summary>支持圆角裁剪的 MAUI 图片。</summary>
public class Image : Border
{
    public static readonly BindableProperty SourceProperty =
        BindableProperty.Create(nameof(Source), typeof(ImageSource), typeof(Image), propertyChanged: Changed);
    public static readonly BindableProperty AspectProperty =
        BindableProperty.Create(nameof(Aspect), typeof(Aspect), typeof(Image), Aspect.AspectFit, propertyChanged: Changed);
    private readonly Microsoft.Maui.Controls.Image _image = new();

    public Image()
    {
        StrokeThickness = 0;
        Content = _image;
    }

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Aspect Aspect { get => (Aspect)GetValue(AspectProperty); set => SetValue(AspectProperty, value); }
    private static void Changed(BindableObject bindable, object oldValue, object newValue)
    {
        var image = (Image)bindable;
        image._image.Source = image.Source;
        image._image.Aspect = image.Aspect;
    }
}

public class ImageIcon : Border
{
    public static readonly BindableProperty SourceProperty =
        BindableProperty.Create(nameof(Source), typeof(ImageSource), typeof(ImageIcon), propertyChanged: Changed);
    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(ImageIcon), 16d, propertyChanged: Changed);
    private readonly Microsoft.Maui.Controls.Image _image = new() { Aspect = Aspect.AspectFit };

    public ImageIcon()
    {
        StrokeThickness = 0;
        Content = _image;
        Update();
    }

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double IconSize { get => (double)GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }
    private static void Changed(BindableObject bindable, object oldValue, object newValue) => ((ImageIcon)bindable).Update();
    private void Update() { _image.Source = Source; WidthRequest = HeightRequest = IconSize; }
}

public class FontIcon : Label
{
    public static readonly BindableProperty GlyphProperty =
        BindableProperty.Create(nameof(Glyph), typeof(string), typeof(FontIcon), string.Empty, propertyChanged: Changed);
    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(FontIcon), 16d, propertyChanged: Changed);

    public FontIcon()
    {
        // MAUI 单字体名；系统无 Fluent Icons 时再回退到 MDL2 需在平台侧处理
        FontFamily = "Segoe Fluent Icons";
        HorizontalTextAlignment = TextAlignment.Center;
        VerticalTextAlignment = TextAlignment.Center;
    }

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public double IconSize { get => (double)GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }
    private static void Changed(BindableObject bindable, object oldValue, object newValue)
    {
        var icon = (FontIcon)bindable;
        icon.Text = icon.Glyph;
        icon.FontSize = icon.IconSize;
    }
}

/// <summary>
/// MAUI 托盘占位。移动平台没有系统托盘；桌面宿主可监听属性并接入平台原生托盘服务。
/// </summary>
public class NotifyIcon : BindableObject, IDisposable
{
    public static readonly BindableProperty ShowInTrayProperty = BindableProperty.Create(nameof(ShowInTray), typeof(bool), typeof(NotifyIcon));
    public static readonly BindableProperty TooltipTextProperty = BindableProperty.Create(nameof(TooltipText), typeof(string), typeof(NotifyIcon), string.Empty);
    public static readonly BindableProperty IconProperty = BindableProperty.Create(nameof(Icon), typeof(object), typeof(NotifyIcon));
    public static readonly BindableProperty MenuProperty = BindableProperty.Create(nameof(Menu), typeof(object), typeof(NotifyIcon));
    public bool ShowInTray { get => (bool)GetValue(ShowInTrayProperty); set => SetValue(ShowInTrayProperty, value); }
    public string TooltipText { get => (string)GetValue(TooltipTextProperty); set => SetValue(TooltipTextProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public object? Menu { get => GetValue(MenuProperty); set => SetValue(MenuProperty, value); }
    public event EventHandler? Clicked;
    public void RaiseClicked() => Clicked?.Invoke(this, EventArgs.Empty);
    public void Dispose() => GC.SuppressFinalize(this);
}
