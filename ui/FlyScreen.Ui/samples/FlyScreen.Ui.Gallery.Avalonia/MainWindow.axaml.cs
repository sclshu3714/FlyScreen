using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Avalonia;
using FlyScreen.Ui.Avalonia.Controls;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Theme;
using AvaApp = Avalonia.Application;
using AvaThickness = Avalonia.Thickness;
using AvaCornerRadius = Avalonia.CornerRadius;
using FuiListBox = FlyScreen.Ui.Avalonia.Controls.ListBox;
using FuiListView = FlyScreen.Ui.Avalonia.Controls.ListView;

namespace FlyScreen.Ui.Gallery.Avalonia;

public partial class MainWindow : Window
{
    private readonly (string Title, Func<Control> Factory)[] _pages;

    public MainWindow()
    {
        InitializeComponent();
        _pages =
        [
            ("首页", BuildHome),
            ("主题色板", BuildColors),
            ("SymbolIcon", BuildIcons),
            ("UiButton", BuildButtons),
            ("UiCard", BuildCards),
            ("ListBox", BuildListBox),
            ("ListView", BuildListView),
            ("Typography", BuildTypography)
        ];
        NavList.ItemsSource = _pages.Select(p => p.Title).ToList();
        NavList.SelectedIndex = 0;
    }

    private void OnNavChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex < 0) return;
        ContentHost.Content = _pages[NavList.SelectedIndex].Factory();
    }

    private void OnToggleTheme(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        ThemeService.Toggle(AvaApp.Current);
        ThemeToggle.Content = ThemeService.Current == ApplicationTheme.Dark ? "浅色" : "深色";
        if (NavList.SelectedIndex >= 0)
            ContentHost.Content = _pages[NavList.SelectedIndex].Factory();
    }

    private static Control BuildHome() => new StackPanel
    {
        Spacing = 12,
        Children =
        {
            new TextBlock
            {
                Text = "玄鸟 FlyScreen.Ui · Avalonia Gallery",
                FontSize = 28,
                FontWeight = FontWeight.Bold,
                Foreground = Brush("TextPrimaryBrush")
            },
            new TextBlock
            {
                Text = "在 Windows 上演示 Avalonia 端主题、图标与已落地控件。完整对标进度见 docs/wpfui-parity.md。",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondaryBrush")
            }
        }
    };

    private static Control BuildColors()
    {
        var panel = new WrapPanel { ItemWidth = 140, ItemHeight = 72 };
        foreach (var (key, hex) in ThemePalette.ToColorMap(ThemePalette.Get(ThemeService.Current)))
        {
            panel.Children.Add(new Border
            {
                Margin = new AvaThickness(4),
                CornerRadius = new AvaCornerRadius(8),
                Background = new SolidColorBrush(Color.Parse(hex)),
                Child = new TextBlock
                {
                    Text = key,
                    FontSize = 11,
                    Margin = new AvaThickness(8),
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Bottom
                }
            });
        }
        return panel;
    }

    private static Control BuildIcons()
    {
        var wrap = new WrapPanel();
        foreach (var symbol in Enum.GetValues<Symbol>().Where(s => s != Symbol.Empty).Take(24))
        {
            wrap.Children.Add(new StackPanel
            {
                Width = 88,
                Margin = new AvaThickness(8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new SymbolIcon { Symbol = symbol, IconSize = 28, Foreground = Brush("TextPrimaryBrush") },
                    new TextBlock
                    {
                        Text = symbol.ToString(),
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = Brush("TextSecondaryBrush")
                    }
                }
            });
        }
        return wrap;
    }

    private static Control BuildButtons()
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (ControlAppearance appearance in Enum.GetValues<ControlAppearance>())
        {
            panel.Children.Add(new UiButton
            {
                Content = appearance.ToString(),
                Appearance = appearance,
                HorizontalAlignment = HorizontalAlignment.Left,
                Icon = new SymbolIcon { Symbol = Symbol.Check, IconSize = 16, Foreground = Brushes.White }
            });
        }
        return panel;
    }

    private static Control BuildCards() => new UiCard
    {
        Content = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Card 标题", FontWeight = FontWeight.SemiBold, Foreground = Brush("TextPrimaryBrush") },
                new TextBlock { Text = "这是 Avalonia 端 UiCard 演示内容。", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondaryBrush") }
            }
        },
        Footer = new TextBlock { Text = "Footer", Opacity = 0.7, Foreground = Brush("TextSecondaryBrush") }
    };

    private static Control BuildListBox()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Item {i:00}").ToArray();
        var list = new FuiListBox
        {
            Width = 240,
            Height = 280,
            ItemsSource = names
        };
        var small = new FuiListBox
        {
            Width = 240,
            Height = 280,
            Margin = new AvaThickness(16, 0, 0, 0),
            ItemsSource = names,
            Size = FlyScreen.Ui.Controls.ListBoxSize.Small
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Children =
            {
                list,
                small,
                new TextBlock
                {
                    Text = "  ListBox 对标 HandyControl；右侧 Small。",
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new AvaThickness(16, 0, 0, 0),
                    Foreground = Brush("TextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Width = 220
                }
            }
        };
    }

    private static Control BuildListView()
    {
        var cards = new FuiListView
        {
            Width = 260,
            Height = 280,
            ItemsSource = Enumerable.Range(1, 8).Select(i => $"Card item {i:00}").ToArray()
        };

        var grid = new FuiListView
        {
            Width = 420,
            Height = 280,
            Margin = new AvaThickness(16, 0, 0, 0),
            GridLinesVisibility = FlyScreen.Ui.Controls.GridLinesVisibility.Horizontal,
            ItemsSource = Enumerable.Range(1, 12).Select(i => new
            {
                Name = $"Alpha{i:00}",
                Role = i % 2 == 0 ? "Admin" : "Editor",
                City = i % 3 == 0 ? "Shanghai" : "Beijing"
            }).ToArray()
        };
        grid.Columns.Add(new GridViewColumn { Header = "Name", Width = 120, DisplayMember = "Name" });
        grid.Columns.Add(new GridViewColumn { Header = "Role", Width = 100, DisplayMember = "Role" });
        grid.Columns.Add(new GridViewColumn { Header = "City", Width = 120, DisplayMember = "City" });

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                cards,
                grid
            }
        };
    }

    private static Control BuildTypography()
    {
        var panel = new StackPanel { Spacing = 8 };
        (string name, double size, FontWeight weight)[] items =
        [
            ("Caption", 12, FontWeight.Normal),
            ("Body", 14, FontWeight.Normal),
            ("BodyStrong", 14, FontWeight.SemiBold),
            ("Subtitle", 20, FontWeight.SemiBold),
            ("Title", 28, FontWeight.SemiBold),
            ("TitleLarge", 40, FontWeight.Bold),
            ("Display", 48, FontWeight.Bold)
        ];
        foreach (var (name, size, weight) in items)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"{name} — 玄鸟字体层级",
                FontSize = size,
                FontWeight = weight,
                Foreground = Brush("TextPrimaryBrush")
            });
        }
        return panel;
    }

    private static IBrush Brush(string key)
    {
        if (AvaApp.Current?.TryGetResource(key, AvaApp.Current.ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return Brushes.Gray;
    }
}
