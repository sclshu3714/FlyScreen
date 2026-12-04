#if WINDOWS
using FlyScreen.Ui.Theme.Maui.Icons;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WinButton = Microsoft.UI.Xaml.Controls.Button;
using WinImage = Microsoft.UI.Xaml.Controls.Image;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>WinUI Button 的 Image 按位图像素会偏大；强制为 Theme 逻辑边长，并在 ImageOpened 后再刷一次。</summary>
internal static class MauiButtonIconSize
{
    public static void Hook(Button button, WinButton native)
    {
        Apply(button, native);
        native.Loaded -= OnLoaded;
        native.Loaded += OnLoaded;
        native.SizeChanged -= OnSizeChanged;
        native.SizeChanged += OnSizeChanged;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Apply(button, native);
            HookImages(button, native);
        }

        void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply(button, native);
    }

    public static void Apply(Button button, WinButton native)
    {
        var size = MauiIconImage.GetIconDisplaySize(button);
        if (size <= 0) return;

        void Constrain(DependencyObject node)
        {
            if (node is WinImage img)
            {
                img.Width = size;
                img.Height = size;
                img.MaxWidth = size;
                img.MaxHeight = size;
                img.MinWidth = size;
                img.MinHeight = size;
                img.Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform;
                img.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
                img.Margin = new Microsoft.UI.Xaml.Thickness(0);
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
                Constrain(VisualTreeHelper.GetChild(node, i));
        }

        try
        {
            if (native.Content is DependencyObject content)
                Constrain(content);
            Constrain(native);
        }
        catch
        {
            /* ignore */
        }
    }

    private static void HookImages(Button button, WinButton native)
    {
        void Walk(DependencyObject node)
        {
            if (node is WinImage img)
            {
                img.ImageOpened -= OnOpened;
                img.ImageOpened += OnOpened;
                if (img.Source is BitmapImage bi)
                {
                    bi.ImageOpened -= OnBmpOpened;
                    bi.ImageOpened += OnBmpOpened;
                }
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }

        void OnOpened(object sender, RoutedEventArgs e) => Apply(button, native);
        void OnBmpOpened(object sender, RoutedEventArgs e) => Apply(button, native);

        try
        {
            if (native.Content is DependencyObject content)
                Walk(content);
            Walk(native);
        }
        catch
        {
            /* ignore */
        }
    }
}
#endif
