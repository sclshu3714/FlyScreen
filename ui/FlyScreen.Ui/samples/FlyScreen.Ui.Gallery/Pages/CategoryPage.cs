using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

public sealed class CategoryPage : Page
{
    private const double MinCardWidth = 200;
    private const double CardGap = 12;
    private const double CardHeight = 112;

    private readonly UniformGrid _grid = new();
    private readonly ScrollViewer _scroller;

    public CategoryPage(string category, IReadOnlyList<DemoPageInfo> pages, Action<DemoPageInfo> openDemo)
    {
        Background = Brushes.Transparent;

        _scroller = new ScrollViewer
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

        foreach (var info in pages.OrderBy(p => p.Order).ThenBy(p => p.Title))
        {
            var local = info;
            var btn = new Fui.Button
            {
                Style = (Style)Application.Current.FindResource("GalleryCardButtonStyle"),
                Height = CardHeight,
                Margin = new Thickness(0, 0, CardGap, CardGap),
                HorizontalAlignment = HorizontalAlignment.Stretch,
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
            _grid.Children.Add(btn);
        }

        panel.Children.Add(_grid);
        _scroller.Content = panel;
        Content = _scroller;

        _scroller.SizeChanged += (_, _) => UpdateColumns();
        Loaded += (_, _) => UpdateColumns();
    }

    private void UpdateColumns()
    {
        var available = _scroller.ViewportWidth;
        if (available <= 0)
            available = _scroller.ActualWidth - _scroller.Padding.Left - _scroller.Padding.Right;
        if (available <= 0)
            return;

        // StackPanel 不会拉宽子项：显式设宽，UniformGrid 才能均分铺满
        if (Math.Abs(_grid.Width - available) > 0.5)
            _grid.Width = available;

        var cols = Math.Max(1, (int)((available + CardGap) / (MinCardWidth + CardGap)));
        if (_grid.Columns != cols)
            _grid.Columns = cols;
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
