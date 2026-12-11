using System.Collections.Concurrent;
using System.Security.Cryptography;
using FlyScreen.Ui.Icons;
using SkiaSharp;

namespace FlyScreen.MauiCompat;

/// <summary>
/// Theme Path → <see cref="ImageSource"/>（供 <see cref="Button.ImageSource"/>）。
/// 控件库只提供 Path 图标，按钮位图渲染由本兼容层承担；
/// 配合 <see cref="IconDisplaySizeProperty"/>：由平台 ButtonHandler 约束原生 Image 边长。
/// </summary>
public static class MauiIconImage
{
    private const float ViewBox = 24f;
    private static readonly ConcurrentDictionary<string, byte[]> PngCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, ImageSource> SourceCache = new(StringComparer.Ordinal);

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
        // 必须复用同一个 ImageSource。每次 new FromStream 都会取消上一轮加载，
        // WinUI 把 TaskCanceledException 记成 “Unable to load image stream”。
        return SourceCache.GetOrAdd(key, _ => CreateSource(png));
    }

    public static void ApplyToButton(
        Button button,
        string iconCode,
        Color fill,
        double iconSize = 16,
        string? label = null,
        double spacing = 3)
    {
        var text = label ?? string.Empty;
        if (!string.Equals(button.Text, text, StringComparison.Ordinal))
            button.Text = text;
        fill = NormalizeFill(button, fill);
        SetIconDisplaySize(button, iconSize);
        var iconOnly = string.IsNullOrWhiteSpace(text);
        // 纯图标勿留 Spacing / 左右 Padding：否则 SoftBlueBtn 的 14/88 会把图标永久挤左
        var gap = iconOnly ? 0 : spacing;
        var layout = new Button.ButtonContentLayout(
            Button.ButtonContentLayout.ImagePosition.Left, gap);
        // 布局先于图片：后改 ContentLayout 会拆掉正在加载的 Image，同样触发取消。
        if (button.ContentLayout.Position != layout.Position
            || Math.Abs(button.ContentLayout.Spacing - layout.Spacing) > 0.01)
            button.ContentLayout = layout;
        if (iconOnly
            && (button.Padding.Left != 0 || button.Padding.Top != 0
                || button.Padding.Right != 0 || button.Padding.Bottom != 0))
            button.Padding = new Thickness(0);
        // SoftBlueBtn/NormalBtn 默认 MinWidth=88，纯图标方钮会被拉宽且图标贴左；有明确边长时压到同宽
        if (iconOnly
            && button.WidthRequest > 0
            && button.MinimumWidthRequest > button.WidthRequest)
            button.MinimumWidthRequest = button.WidthRequest;
        var source = Create(iconCode, fill, iconSize);
        if (!ReferenceEquals(button.ImageSource, source))
            button.ImageSource = source;
    }

    /// <summary>
    /// Windows 走文件源。StreamImageSource 在按钮尚未挂上视觉树、或同一帧被再次赋值时会被取消，
    /// 框架会把这次取消打成加载失败。文件源由 BitmapImage 同步挂上，没有这条取消路径。
    /// </summary>
    private static ImageSource CreateSource(byte[] png)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FlyScreen",
                    "icon-cache");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, Convert.ToHexString(SHA256.HashData(png)) + ".png");
                if (!File.Exists(path))
                {
                    var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllBytes(tmp, png);
                    try
                    {
                        File.Move(tmp, path, overwrite: true);
                    }
                    catch
                    {
                        try { File.Delete(tmp); } catch { /* ignore */ }
                        if (!File.Exists(path)) throw;
                    }
                }

                return ImageSource.FromFile(path);
            }
            catch
            {
                /* 落到内存流 */
            }
        }

        return ImageSource.FromStream(() => new MemoryStream(png));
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