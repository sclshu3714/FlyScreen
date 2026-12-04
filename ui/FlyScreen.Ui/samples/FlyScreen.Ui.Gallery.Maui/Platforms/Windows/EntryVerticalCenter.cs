using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinVerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment;

namespace FlyScreen.Ui.Gallery.Maui;

/// <summary>
/// WinUI TextBox 模板垂直居中（仅改平台视图，不写 Entry 属性，避免 Mapper 递归）。
/// </summary>
internal static class EntryVerticalCenter
{
    public static void Register()
    {
        EntryHandler.Mapper.AppendToMapping("FlyScreen.Gallery.VerticalCenter", (handler, _) =>
        {
            if (handler.PlatformView is not TextBox textBox)
                return;

            void Apply()
            {
                textBox.VerticalContentAlignment = WinVerticalAlignment.Center;
                foreach (var fe in Enumerate(textBox))
                {
                    if (fe.Name is "ContentElement" or "PlaceholderTextContentPresenter")
                        fe.VerticalAlignment = WinVerticalAlignment.Center;
                }
            }

            if (textBox.Tag is "FlyVCenter")
            {
                Apply();
                return;
            }

            textBox.Tag = "FlyVCenter";
            if (textBox.IsLoaded)
                Apply();
            else
                textBox.Loaded += (_, _) => Apply();
            textBox.SizeChanged += (_, _) => Apply();
        });
    }

    private static IEnumerable<FrameworkElement> Enumerate(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe)
                yield return fe;
            foreach (var nested in Enumerate(child))
                yield return nested;
        }
    }
}
