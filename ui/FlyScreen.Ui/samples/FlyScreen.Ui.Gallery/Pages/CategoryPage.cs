using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

public sealed class CategoryPage : Page
{
    public CategoryPage(string category, IReadOnlyList<DemoPageInfo> pages, Action<DemoPageInfo> openDemo)
    {
        Background = Brushes.Transparent;

        var root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(24, 8, 24, 24)
        };

        var panel = new StackPanel();
        panel.Children.Add(new Fui.TextBlock
        {
            Text = pages.Count == 0 ? "暂无控件" : $"{pages.Count} 个控件",
            FontTypography = FontTypography.Caption,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var wrap = new WrapPanel();
        foreach (var info in pages.OrderBy(p => p.Order).ThenBy(p => p.Title))
        {
            var local = info;
            var btn = new Fui.Button
            {
                Style = (Style)Application.Current.FindResource("GalleryCardButtonStyle"),
                Width = 220,
                Height = 112,
                Margin = new Thickness(0, 0, 12, 12),
                Content = new StackPanel
                {
                    Children =
                    {
                        new Fui.SymbolIcon
                        {
                            Symbol = ResolveIcon(local),
                            FontSize = 28,
                            Margin = new Thickness(0, 0, 0, 10)
                        },
                        new Fui.TextBlock
                        {
                            Text = local.Title,
                            FontTypography = FontTypography.BodyStrong
                        },
                        new Fui.TextBlock
                        {
                            Text = local.Category,
                            FontTypography = FontTypography.Caption,
                            Margin = new Thickness(0, 4, 0, 0)
                        }
                    }
                }
            };
            btn.Click += (_, _) => openDemo(local);
            wrap.Children.Add(btn);
        }

        panel.Children.Add(wrap);
        root.Content = panel;
        Content = root;
    }

    private static Symbol ResolveIcon(DemoPageInfo info)
    {
        if (!string.IsNullOrEmpty(info.Icon) && Enum.TryParse<Symbol>(info.Icon, out var parsed))
            return parsed;

        return info.Category switch
        {
            "基础" => Symbol.Keyboard,
            "表面" => Symbol.Programs,
            "列表" => Symbol.List,
            "导航" => Symbol.Menu,
            "反馈" => Symbol.Message,
            "图标" => Symbol.Placeholder,
            "Shell" => Symbol.Computer,
            _ => Symbol.Home
        };
    }
}
