using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Maui.Controls;
using FlyScreen.Ui.Theme;
using FuiListBox = FlyScreen.Ui.Maui.Controls.ListBox;
using FuiListView = FlyScreen.Ui.Maui.Controls.ListView;

namespace FlyScreen.Ui.Gallery.Maui;

public partial class MainPage : ContentPage
{
    private readonly string[] _pages =
    [
        "首页", "主题色板", "图标", "按钮", "卡片", "ListBox", "ListView", "字体层级"
    ];

    public MainPage()
    {
        InitializeComponent();
        NavList.ItemsSource = _pages;
        NavList.SelectedItem = _pages[0];
        ShowPage(_pages[0]);
    }

    private void OnToggleTheme(object? sender, EventArgs e)
    {
        ThemeService.Toggle(ThemeResources.Apply);
        ThemeBtn.Text = ThemeService.Current == ApplicationTheme.Dark ? "浅色" : "深色";
        if (NavList.SelectedItem is string page)
            ShowPage(page);
    }

    private void OnNavChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is string page)
            ShowPage(page);
    }

    private void ShowPage(string page)
    {
        ContentHost.Children.Clear();
        switch (page)
        {
            case "主题色板":
                ShowColors();
                break;
            case "图标":
                ShowIcons();
                break;
            case "按钮":
                ShowButtons();
                break;
            case "卡片":
                ShowCards();
                break;
            case "ListBox":
                ShowListBox();
                break;
            case "ListView":
                ShowListView();
                break;
            case "字体层级":
                ShowTypography();
                break;
            default:
                ContentHost.Children.Add(new Label
                {
                    Text = "玄鸟 FlyScreen.Ui · MAUI Gallery",
                    FontSize = 28,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = ColorOf("TextPrimary")
                });
                ContentHost.Children.Add(new Label
                {
                    Text = "在 Windows 上演示 MAUI 端主题令牌、图标目录与基础控件样式。对标表见 docs/wpfui-parity.md。",
                    TextColor = ColorOf("TextSecondary")
                });
                break;
        }
    }

    private void ShowColors()
    {
        var flex = new FlexLayout
        {
            Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap,
            JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Start
        };
        foreach (var (key, hex) in ThemeService.GetColorMap())
        {
            flex.Children.Add(new Border
            {
                WidthRequest = 130,
                HeightRequest = 64,
                Margin = 4,
                Padding = 8,
                BackgroundColor = Color.FromArgb(hex),
                StrokeThickness = 0,
                Content = new Label
                {
                    Text = key,
                    FontSize = 11,
                    TextColor = Colors.White,
                    VerticalOptions = LayoutOptions.End
                }
            });
        }
        ContentHost.Children.Add(flex);
    }

    private void ShowIcons()
    {
        foreach (var symbol in Enum.GetValues<Symbol>().Where(s => s != Symbol.Empty).Take(20))
        {
            ContentHost.Children.Add(new Label
            {
                Text = $"{symbol}: {IconCodesLike(symbol)}",
                FontSize = 13,
                TextColor = ColorOf("TextPrimary")
            });
        }
    }

    private static string IconCodesLike(Symbol symbol)
    {
        var path = SymbolGlyph.GetPath(symbol);
        return path.Length > 40 ? path[..40] + "…" : path;
    }

    private void ShowButtons()
    {
        foreach (ControlAppearance appearance in Enum.GetValues<ControlAppearance>())
        {
            var btn = new Button
            {
                Text = appearance.ToString(),
                Margin = new Thickness(0, 0, 0, 8),
                BackgroundColor = appearance switch
                {
                    ControlAppearance.Secondary => ColorOf("ControlFill"),
                    ControlAppearance.Success => ColorOf("Success"),
                    ControlAppearance.Caution => ColorOf("Caution"),
                    ControlAppearance.Danger => ColorOf("Danger"),
                    ControlAppearance.Transparent => Colors.Transparent,
                    _ => ColorOf("Accent")
                },
                TextColor = appearance is ControlAppearance.Secondary or ControlAppearance.Transparent
                    ? ColorOf("TextPrimary")
                    : Colors.White
            };
            ContentHost.Children.Add(btn);
        }
    }

    private void ShowCards()
    {
        ContentHost.Children.Add(new Border
        {
            BackgroundColor = ColorOf("CardBackground"),
            Stroke = ColorOf("StrokeSecondary"),
            StrokeThickness = 1,
            Padding = 16,
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Label { Text = "Card 标题", FontAttributes = FontAttributes.Bold, TextColor = ColorOf("TextPrimary") },
                    new Label { Text = "MAUI 端卡片表面演示（主题令牌驱动）。", TextColor = ColorOf("TextSecondary") }
                }
            }
        });
    }

    private void ShowListBox()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Item {i:00}").ToArray();
        ContentHost.Children.Add(new Label
        {
            Text = "ListBox 对标 HandyControl：圆角项、Accent 选中；右侧 Small。",
            TextColor = ColorOf("TextSecondary")
        });
        ContentHost.Children.Add(new HorizontalStackLayout
        {
            Spacing = 16,
            Children =
            {
                new FuiListBox
                {
                    WidthRequest = 220,
                    HeightRequest = 280,
                    ItemsSource = names
                },
                new FuiListBox
                {
                    WidthRequest = 220,
                    HeightRequest = 280,
                    ItemsSource = names,
                    Size = FlyScreen.Ui.Controls.ListBoxSize.Small
                }
            }
        });
    }

    private void ShowListView()
    {
        ContentHost.Children.Add(new Label
        {
            Text = "Default 卡片列表 + GridView 多列（主题表头/行态）。",
            TextColor = ColorOf("TextSecondary")
        });

        var cards = new FuiListView
        {
            WidthRequest = 240,
            HeightRequest = 260,
            ItemsSource = Enumerable.Range(1, 8).Select(i => $"Card item {i:00}").ToArray()
        };

        var grid = new FuiListView
        {
            WidthRequest = 400,
            HeightRequest = 260,
            GridLinesVisibility = FlyScreen.Ui.Controls.GridLinesVisibility.Horizontal,
            ItemsSource = Enumerable.Range(1, 10).Select(i => new DemoRow(
                $"Alpha{i:00}",
                i % 2 == 0 ? "Admin" : "Editor",
                i % 3 == 0 ? "Shanghai" : "Beijing")).ToArray()
        };
        grid.Columns.Add(new GridViewColumn { Header = "Name", Width = 120, DisplayMember = "Name" });
        grid.Columns.Add(new GridViewColumn { Header = "Role", Width = 100, DisplayMember = "Role" });
        grid.Columns.Add(new GridViewColumn { Header = "City", Width = 120, DisplayMember = "City" });

        ContentHost.Children.Add(new HorizontalStackLayout
        {
            Spacing = 16,
            Children = { cards, grid }
        });
    }

    private sealed record DemoRow(string Name, string Role, string City);

    private void ShowTypography()
    {
        (string name, double size)[] items =
        [
            ("Caption", 12), ("Body", 14), ("Subtitle", 20), ("Title", 28), ("TitleLarge", 40), ("Display", 48)
        ];
        foreach (var (name, size) in items)
        {
            ContentHost.Children.Add(new Label
            {
                Text = $"{name} — 玄鸟字体层级",
                FontSize = size,
                TextColor = ColorOf("TextPrimary")
            });
        }
    }

    private static Color ColorOf(string key)
    {
        if (Microsoft.Maui.Controls.Application.Current?.Resources.TryGetValue(key, out var value) == true)
        {
            if (value is Color c) return c;
            if (value is string hex) return Color.FromArgb(hex);
        }
        return Colors.Gray;
    }
}
