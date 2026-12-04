namespace FlyScreen.Ui.Maui.Controls;

/// <summary>输入控件共用：文本 / 水印垂直居中。</summary>
public static class FlyInput
{
    /// <summary>配置单行 Entry：字号、透明底、垂直居中。</summary>
    public static Entry Configure(Entry entry, bool numeric = false)
    {
        entry.BackgroundColor = Colors.Transparent;
        entry.VerticalOptions = LayoutOptions.Fill;
        entry.HorizontalOptions = LayoutOptions.Fill;
        entry.VerticalTextAlignment = TextAlignment.Center;
        entry.HorizontalTextAlignment = TextAlignment.Start;
        entry.FontSize = 14;
        // MAUI 不支持 CSS 式字体回退列表，留空走系统默认（Win 上多为 Segoe UI）
        entry.FontFamily = null;
        entry.Margin = new Thickness(0);
        if (numeric)
            entry.Keyboard = Keyboard.Numeric;
        return entry;
    }

    /// <summary>
    /// 保留扩展点。WinUI 模板垂直居中由宿主按本机 MAUI 版本注册
    /// （见 Gallery <c>Platforms/Windows/EntryVerticalCenter</c>），
    /// 类库不访问 <c>IEntryHandler.PlatformView</c>，避免 MAUI 8/10 签名不一致。
    /// </summary>
    public static MauiAppBuilder UseFlyScreenInputHandlers(this MauiAppBuilder builder) => builder;
}
