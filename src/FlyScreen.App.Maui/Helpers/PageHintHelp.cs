namespace FlyScreen.AppMaui.Helpers;

/// <summary>页面说明：标题旁帮助按钮弹出，不再占列表上方高度。</summary>
internal static class PageHintHelp
{
    public static async Task ShowAsync(MainPage? host, string? title, params string?[] parts)
    {
        if (host == null) return;
        await host.ShowAlertAsync(title ?? "", Join(parts), "确定");
    }

    public static string Join(params string?[] parts)
    {
        var bits = parts
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim());
        return string.Join("\n\n", bits);
    }
}
