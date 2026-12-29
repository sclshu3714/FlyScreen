using Avalonia.Controls.Primitives;
using UiTextBlock = FlyScreen.Ui.Avalonia.Controls.TextBlock;

namespace FlyScreen.DesktopUi.Helpers;

/// <summary>页面说明：标题旁帮助按钮弹出，不再占列表上方高度。</summary>
internal static class PageHintHelp
{
    public static void Show(Popup? popup, UiTextBlock? body, params string?[] parts)
    {
        if (popup == null || body == null) return;
        body.Text = Join(parts);
        popup.IsOpen = true;
    }

    public static string Join(params string?[] parts)
    {
        var bits = parts
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim());
        return string.Join("\n\n", bits);
    }
}
