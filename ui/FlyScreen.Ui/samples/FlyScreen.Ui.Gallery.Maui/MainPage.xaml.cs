using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Gallery.Maui;

public partial class MainPage : ContentPage
{
    private readonly string[] _pages =
    [
        "首页", "主题色板", "图标", "按钮", "卡片", "字体层级"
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
