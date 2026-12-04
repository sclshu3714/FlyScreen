using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinVerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment;

namespace FlyScreen.Ui.Gallery.Maui;

/// <summary>
/// WinUI TextBox 模板垂直居中（仅改平台视图，不写 Entry 属性，避免 Mapper 递归）。
/// 覆盖 TextBox / NumberBox / PasswordBox 等内嵌 Entry。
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
                textBox.VerticalAlignment = WinVerticalAlignment.Stretch;
                textBox.VerticalContentAlignment = WinVerticalAlignment.Center;
                textBox.MinHeight = 0;
                textBox.Padding = new Microsoft.UI.Xaml.Thickness(
                    textBox.Padding.Left,
                    0,
                    textBox.Padding.Right,
                    0);

                foreach (var fe in Enumerate(textBox))
                {
                    if (fe.Name is "ContentElement" or "PlaceholderTextContentPresenter")
                    {
                        fe.VerticalAlignment = WinVerticalAlignment.Center;
                        fe.Margin = new Microsoft.UI.Xaml.Thickness(fe.Margin.Left, 0, fe.Margin.Right, 0);
                    }
                }
            }

            if (textBox.Tag is "FlyVCenter")
            {
                Apply();
                return;
            }

            textBox.Tag = "FlyVCenter";
            void Schedule()
            {
                Apply();
                // 模板子元素有时晚于 Loaded 才生成，再排一次
                textBox.DispatcherQueue.TryEnqueue(Apply);
            }

            if (textBox.IsLoaded)
                Schedule();
            else
                textBox.Loaded += (_, _) => Schedule();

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
