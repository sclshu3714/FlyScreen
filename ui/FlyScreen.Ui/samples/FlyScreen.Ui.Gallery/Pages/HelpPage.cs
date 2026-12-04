using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

public sealed class HelpPage : Page
{
    public HelpPage()
    {
        Background = System.Windows.Media.Brushes.Transparent;
        Content = new ScrollViewer
        {
            Padding = new Thickness(24),
            Content = new StackPanel
            {
                MaxWidth = 720,
                Children =
                {
                    Heading("帮助"),
                    Body("FlyScreen.Ui Gallery 用于演示跨平台控件库（WPF / MAUI / Avalonia）。"),
                    Heading("导航"),
                    Body("左侧图标轨按分类浏览；首页 Dashboard 展示热门控件；顶部可搜索控件名称。"),
                    Heading("主题"),
                    Body("标题栏「壁纸」选择背景图并切换到 Wallpaper 主题；「主题」在浅色 / 深色 / 背景图之间循环。"),
                    Heading("对标"),
                    Body("完整控件对标进度见仓库 docs/wpfui-parity.md。")
                }
            }
        };
    }

    private static Fui.TextBlock Heading(string text) => new()
    {
        Text = text,
        FontTypography = FontTypography.Subtitle,
        Margin = new Thickness(0, 0, 0, 8)
    };

    private static Fui.TextBlock Body(string text) => new()
    {
        Text = text,
        FontTypography = FontTypography.Body,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 20)
    };
}
