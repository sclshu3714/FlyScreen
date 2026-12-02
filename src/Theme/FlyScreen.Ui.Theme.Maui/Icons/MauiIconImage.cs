using System.Collections.Concurrent;
using FlyScreen.Ui.Theme.Icons;
using SkiaSharp;

namespace FlyScreen.Ui.Theme.Maui.Icons;

/// <summary>
/// Theme Path → <see cref="ImageSource"/>（供 <see cref="Button.ImageSource"/>）。
/// 配合 <see cref="IconDisplaySizeProperty"/>：由平台 ButtonHandler 约束原生 Image 边长。
/// </summary>
public static class MauiIconImage
{
    private const float ViewBox = 24f;
    private static readonly ConcurrentDictionary<string, byte[]> PngCache = new(StringComparer.Ordinal);

    public static readonly BindableProperty IconDisplaySizeProperty =
        BindableProperty.CreateAttached(
            "IconDisplaySize",
            typeof(double),
            typeof(MauiIconImage),
            0d);

    public static double GetIconDisplaySize(BindableObject obj)
        => (double)obj.GetValue(IconDisplaySizeProperty);

    public static void SetIconDisplaySize(BindableObject obj, double value)
        => obj.SetValue(IconDisplaySizeProperty, value);

    public static ImageSource Create(string iconCode, Color fill, double size = 16)
    {
        var density = 1.0;
        try
        {
            density = DeviceDisplay.MainDisplayInfo.Density;
            if (double.IsNaN(density) || density < 1) density = 1;
        }
        catch { density = 1; }

        // 至少 2x，细线图标（Minus）在 1x 下容易被抗锯齿抹掉
        var px = Math.Max(24, (int)Math.Ceiling(size * Math.Max(2.0, density)));
        var key = $"{iconCode}\0{ToArgb(fill):X8}\0{px}";
        var png = PngCache.GetOrAdd(key, _ => RenderPng(iconCode, fill, px));
        return ImageSource.FromStream(() => new MemoryStream(png));
    }

    public static void ApplyToButton(
        Button button,
        string iconCode,
        Color fill,
        double iconSize = 16,
        string? label = null,
        double spacing = 3)
    {
        button.Text = label ?? string.Empty;
        fill = NormalizeFill(button, fill);
        SetIconDisplaySize(button, iconSize);
        button.ImageSource = Create(iconCode, fill, iconSize);
        button.ContentLayout = new Button.ButtonContentLayout(
            Button.ButtonContentLayout.ImagePosition.Left, spacing);
        try { button.Handler?.UpdateValue(nameof(Button.ImageSource)); }
        catch { /* ignore */ }
    }

    /// <summary>避免 TextColor 未解析成黑/透明时烤出看不见的图标。</summary>
    public static Color NormalizeFill(Button button, Color fill)
    {
        if (fill.Alpha < 0.05)
            return TryResource("Text") ?? Colors.White;

        var lum = 0.2126 * fill.Red + 0.7152 * fill.Green + 0.0722 * fill.Blue;
        var bg = button.BackgroundColor;
        var bgLum = bg.Alpha < 0.05
            ? 0.1
            : 0.2126 * bg.Red + 0.7152 * bg.Green + 0.0722 * bg.Blue;
        // 深色底 + 近黑字 → 当未解析，改用主题 Text
        if (bgLum < 0.35 && lum < 0.2)
            return TryResource("Text") ?? Colors.White;
        return fill;
    }

    private static Color? TryResource(string key)
    {
        try
        {
            if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c && c.Alpha > 0.05)
                return c;
        }
        catch { /* ignore */ }
        return null;
    }

    private static byte[] RenderPng(string iconCode, Color fill, int px)
    {
        var data = IconCatalog.GetPath(iconCode);
        using var bitmap = new SKBitmap(px, px, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        if (!string.IsNullOrWhiteSpace(data))
        {
            using var path = SKPath.ParseSvgPathData(data);
            if (path is { IsEmpty: false })
            {
                // 留边，避免贴边裁切；细线图标再描边加粗
                const float pad = 2f;
                var scale = (px - pad * 2) / ViewBox;
                canvas.Translate(pad, pad);
                canvas.Scale(scale);
                var sk = ToSk(fill);
                using (var fillPaint = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                    Color = sk
                })
                    canvas.DrawPath(path, fillPaint);

                using var strokePaint = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.25f,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round,
                    Color = sk
                };
                canvas.DrawPath(path, strokePaint);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var dataPng = image.Encode(SKEncodedImageFormat.Png, 100);
        return dataPng.ToArray();
    }

    private static SKColor ToSk(Color c)
        => new(
            (byte)Math.Clamp((int)Math.Round(c.Red * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Green * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Blue * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Alpha * 255), 0, 255));

    private static uint ToArgb(Color c)
        => ((uint)(byte)Math.Clamp((int)Math.Round(c.Alpha * 255), 0, 255) << 24)
           | ((uint)(byte)Math.Clamp((int)Math.Round(c.Red * 255), 0, 255) << 16)
           | ((uint)(byte)Math.Clamp((int)Math.Round(c.Green * 255), 0, 255) << 8)
           | (uint)(byte)Math.Clamp((int)Math.Round(c.Blue * 255), 0, 255);
}
