using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Theme.Maui.Icons;
#if ANDROID
using Microsoft.Maui.Platform;
#endif

namespace FlyScreen.Ui.Maui;

/// <summary>ButtonHelper 的原生绘制。只由本库注册的映射调用。</summary>
internal static class ButtonChrome
{
    public static void Apply(Button button)
    {
        if (button.Handler?.PlatformView == null) return;
        if (ButtonHelper.GetIcon(button) == null) return;
#if WINDOWS || MAUI_WINDOWS
        if (button.Handler.PlatformView is Microsoft.UI.Xaml.Controls.Button native)
            ApplyWindows(button, native);
#elif ANDROID
        ApplyAndroid(button, button.Handler.PlatformView);
#endif
    }

#if WINDOWS || MAUI_WINDOWS
    private static void ApplyWindows(Button button, Microsoft.UI.Xaml.Controls.Button native)
    {
        var icon = ButtonHelper.GetIcon(button);
        if (icon == null || !MauiIcon.TryGetPathData(icon, out var data)) return;

        var showText = ButtonHelper.ShowsText(button);
        var (position, spacing) = ButtonContentLayout.Parse(ButtonHelper.GetContentLayout(button));
        var fill = ResolveFill(button);

        var geometry = WinUiPathGeometry.Parse(data);
        if (geometry == null) return;
        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geometry,
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
            Width = ThemeMetrics.IconSize,
            Height = ThemeMetrics.IconSize,
            Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWindows(fill)),
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center
        };
        var text = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = showText ? button.Text ?? "" : "",
            FontSize = button.FontSize > 0 ? button.FontSize : ThemeMetrics.FontSizeBody,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            Foreground = native.Foreground,
            Visibility = showText
                ? Microsoft.UI.Xaml.Visibility.Visible
                : Microsoft.UI.Xaml.Visibility.Collapsed
        };

        var vertical = position is ButtonIconPosition.Top or ButtonIconPosition.Bottom;
        var panel = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = vertical
                ? Microsoft.UI.Xaml.Controls.Orientation.Vertical
                : Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Spacing = spacing,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };
        if (position is ButtonIconPosition.Right or ButtonIconPosition.Bottom)
        {
            panel.Children.Add(text);
            panel.Children.Add(path);
        }
        else
        {
            panel.Children.Add(path);
            panel.Children.Add(text);
        }

        native.Content = panel;
        native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center;
        native.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
    }

    private static global::Windows.UI.Color ToWindows(Color color)
        => global::Windows.UI.Color.FromArgb(
            (byte)(color.Alpha * 255),
            (byte)(color.Red * 255),
            (byte)(color.Green * 255),
            (byte)(color.Blue * 255));
#endif

#if ANDROID
    private static void ApplyAndroid(Button button, object platformView)
    {
        if (platformView is not Google.Android.Material.Button.MaterialButton native) return;
        var icon = ButtonHelper.GetIcon(button);
        if (icon == null || !MauiIcon.TryGetPathData(icon, out var data)) return;

        var showText = ButtonHelper.ShowsText(button);
        var (position, spacing) = ButtonContentLayout.Parse(ButtonHelper.GetContentLayout(button));
        var fill = ResolveFill(button);
        var density = native.Resources?.DisplayMetrics?.Density ?? 1f;
        var size = (int)System.Math.Ceiling(ThemeMetrics.IconSize * density);

        native.Icon = new GeometryIconDrawable(data, fill, size);
        native.IconSize = size;
        native.IconPadding = showText ? (int)System.Math.Ceiling(spacing * density) : 0;
        native.IconGravity = position is ButtonIconPosition.Right or ButtonIconPosition.Bottom
            ? Google.Android.Material.Button.MaterialButton.IconGravityTextEnd
            : Google.Android.Material.Button.MaterialButton.IconGravityTextStart;
        native.IconTint = Android.Content.Res.ColorStateList.ValueOf(fill.ToPlatform());
        if (!showText)
            native.Text = "";
    }

    private sealed class GeometryIconDrawable : Android.Graphics.Drawables.Drawable
    {
        private readonly Android.Graphics.Path _path;
        private readonly Android.Graphics.Paint _paint;
        private readonly int _size;

        public GeometryIconDrawable(string data, Color fill, int size)
        {
            _size = size;
            _path = AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(data)
                    ?? new Android.Graphics.Path();
            var matrix = new Android.Graphics.Matrix();
            matrix.SetScale(size / 24f, size / 24f);
            _path.Transform(matrix);
            _paint = new Android.Graphics.Paint(Android.Graphics.PaintFlags.AntiAlias)
            {
                Color = fill.ToPlatform()
            };
            _paint.SetStyle(Android.Graphics.Paint.Style.Fill);
        }

        public override void Draw(Android.Graphics.Canvas canvas) => canvas.DrawPath(_path, _paint);
        public override int IntrinsicWidth => _size;
        public override int IntrinsicHeight => _size;
        public override void SetAlpha(int alpha) => _paint.Alpha = alpha;
        public override void SetColorFilter(Android.Graphics.ColorFilter? colorFilter) => _paint.SetColorFilter(colorFilter);
        public override int Opacity => (int)Android.Graphics.Format.Translucent;
    }
#endif

    private static Color ResolveFill(Button button)
    {
        var icon = ButtonHelper.GetIconColor(button);
        if (icon is { Alpha: > 0.05f }) return icon;
        return button.TextColor;
    }
}
