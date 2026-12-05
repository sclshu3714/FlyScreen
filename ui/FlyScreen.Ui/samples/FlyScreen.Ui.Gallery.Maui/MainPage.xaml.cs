using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Maui.Demo;
using FlyScreen.Ui.Gallery.Maui.Pages;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Typography;
using Microsoft.Maui.Controls.Shapes;
using Fui = FlyScreen.Ui.Maui.Controls;
using MauiTitleBar = Microsoft.Maui.Controls.TitleBar;

namespace FlyScreen.Ui.Gallery.Maui;

/// <summary>对标 WPF Gallery MainWindow：左侧分类图标轨 + 顶部标题/搜索 + 内容区。</summary>
public partial class MainPage : ContentPage
{
    private enum NavLayout
    {
        Fluent,
        Expanded,
        Compact
    }

    private readonly IReadOnlyList<DemoPageInfo> _pages = DemoCatalog.All;
    private readonly List<(Border Item, string Key)> _railItems = new();
    private string _activeKey = "Home";
    private NavLayout _navLayout = NavLayout.Fluent;
    private Func<View>? _currentPage;
    private Border? _helpItem;
    private Fui.Button? _themeToggle;

    public MainPage()
    {
        InitializeComponent();
        ApplyNavLayout();
        NavigateHome();
    }

    /// <summary>创建并挂到 <see cref="Window.TitleBar"/> 的系统标题栏内容（对标 WPF ui:TitleBar）。</summary>
    public MauiTitleBar CreateAppTitleBar()
    {
        _themeToggle = new Fui.Button
        {
            Text = "深色",
            Appearance = ControlAppearance.Transparent,
            Bracket = ButtonBracketKind.BottomFlared,
            BracketRadius = 5,
            BracketFlare = 8,
            BracketStrokeThickness = 0,
            Padding = new Thickness(16, 0),
            HeightRequest = 28,
            MinimumWidthRequest = 72,
            VerticalOptions = LayoutOptions.Start
        };
        _themeToggle.Clicked += OnToggleTheme;
        UpdateThemeButton();

        var titleBar = new MauiTitleBar
        {
            HeightRequest = 40,
            Title = "FlyScreen.Ui Gallery",
            BackgroundColor = ThemeColors.Get("Layer", Colors.Transparent),
            ForegroundColor = ThemeColors.Get("TextPrimary", Colors.Black),
            LeadingContent = new Fui.SymbolIcon(Symbol.Home)
            {
                IconSize = 16,
                VerticalOptions = LayoutOptions.Center,
                Margin = new Thickness(8, 0, 0, 0)
            },
            TrailingContent = _themeToggle
        };
        return titleBar;
    }

    private void ApplyNavLayout()
    {
        RootGrid.ColumnDefinitions[0].Width = new GridLength(_navLayout switch
        {
            NavLayout.Expanded => 200,
            NavLayout.Compact => 56,
            _ => 88
        });
        BuildRail();
        BuildFooter();
        HighlightRail(_activeKey);
    }

    private void BuildRail()
    {
        NavRail.Children.Clear();
        _railItems.Clear();
        foreach (var (key, title, icon) in DemoCatalog.RailDefs)
        {
            var item = CreateNavItem(title, icon, () => OnRailClick(key));
            _railItems.Add((item, key));
            NavRail.Children.Add(item);
        }
    }

    private void BuildFooter()
    {
        NavFooter.Children.Clear();
        var layout = CreateNavItem("布局", Symbol.Menu, OnCycleNavLayout);
        ToolTipProperties.SetText(layout, _navLayout switch
        {
            NavLayout.Expanded => "当前：水平图标+文字 → 切换到仅图标",
            NavLayout.Compact => "当前：仅图标 → 切换到上下布局",
            _ => "当前：上下布局 → 切换到水平图标+文字"
        });
        _helpItem = CreateNavItem("帮助", Symbol.Help, OnHelp);
        NavFooter.Children.Add(layout);
        NavFooter.Children.Add(_helpItem);
    }

    private Border CreateNavItem(string title, Symbol icon, Action onClick)
    {
        var symbol = new Fui.SymbolIcon(icon)
        {
            IconSize = _navLayout == NavLayout.Compact ? 20 : 22,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = _navLayout == NavLayout.Expanded ? LayoutOptions.Start : LayoutOptions.Center
        };
        View content = _navLayout switch
        {
            NavLayout.Expanded => new HorizontalStackLayout
            {
                Spacing = 12,
                Children = { symbol, new Fui.TextBlock { Text = title, VerticalOptions = LayoutOptions.Center } }
            },
            NavLayout.Compact => symbol,
            _ => new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    symbol,
                    new Fui.TextBlock { Text = title, FontTypography = FontTypography.Caption, HorizontalOptions = LayoutOptions.Center }
                }
            }
        };

        var item = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = _navLayout == NavLayout.Fluent ? new Thickness(4, 10) : new Thickness(10, 8),
            BackgroundColor = Colors.Transparent,
            Content = content
        };
        ToolTipProperties.SetText(item, title);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onClick();
        item.GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            if (item.BackgroundColor == Colors.Transparent)
                item.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
        };
        pointer.PointerExited += (_, _) => HighlightRail(_activeKey);
        item.GestureRecognizers.Add(pointer);
        return item;
    }

    private void HighlightRail(string key)
    {
        var selected = ThemeColors.Get("ControlFill", Colors.LightGray);
        foreach (var (item, k) in _railItems)
            item.BackgroundColor = k == key ? selected : Colors.Transparent;
        foreach (var child in NavFooter.Children.OfType<Border>())
            child.BackgroundColor = ReferenceEquals(child, _helpItem) && key == "Help" ? selected : Colors.Transparent;
    }

    private void OnCycleNavLayout()
    {
        _navLayout = _navLayout switch
        {
            NavLayout.Fluent => NavLayout.Expanded,
            NavLayout.Expanded => NavLayout.Compact,
            _ => NavLayout.Fluent
        };
        ApplyNavLayout();
    }

    private void OnRailClick(string key)
    {
        _activeKey = key;
        HighlightRail(key);
        if (key == "Home")
        {
            NavigateHome();
            return;
        }
        OpenCategory(key);
    }

    private void OpenCategory(string key)
    {
        _activeKey = key;
        HighlightRail(key);
        PageTitle.Text = key;
        var pages = _pages.Where(p => p.Category == key).ToList();
        Show(() => GalleryPages.Category(pages, OpenDemo));
    }

    private void NavigateHome()
    {
        _activeKey = "Home";
        HighlightRail("Home");
        PageTitle.Text = "Dashboard";
        Show(() => GalleryPages.Home(_pages, OpenDemo, OpenCategory));
    }

    private void OpenDemo(DemoPageInfo info)
    {
        _activeKey = info.Category;
        HighlightRail(info.Category);
        PageTitle.Text = info.Title;
        Show(info.Create);
    }

    private void OnHelp()
    {
        _activeKey = "Help";
        HighlightRail("Help");
        PageTitle.Text = "帮助";
        Show(GalleryPages.Help);
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var q = e.NewTextValue?.Trim() ?? "";
        if (string.IsNullOrEmpty(q))
        {
            if (_activeKey == "Help") OnHelp();
            else OnRailClick(_activeKey);
            return;
        }

        var hits = _pages.Where(p =>
            p.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            p.Category.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        PageTitle.Text = $"搜索：{q}";
        Show(() => GalleryPages.Category(hits, OpenDemo));
    }

    private void Show(Func<View> factory)
    {
        _currentPage = factory;
        ContentHost.Content = factory();
    }

    private void OnToggleTheme(object? sender, EventArgs e)
    {
        ThemeService.Toggle(ThemeResources.Apply);
        UpdateThemeButton();
        if (Window?.TitleBar is MauiTitleBar titleBar)
        {
            titleBar.BackgroundColor = ThemeColors.Get("Layer", Colors.Transparent);
            titleBar.ForegroundColor = ThemeColors.Get("TextPrimary", Colors.Black);
        }
        // 演示页的表面色在构建时取自当前色板，切换后重建导航与当前页
        ApplyNavLayout();
        if (_currentPage is not null)
            ContentHost.Content = _currentPage();
    }

    private void UpdateThemeButton()
    {
        if (_themeToggle is null) return;
        _themeToggle.Text = ThemeService.Current switch
        {
            ApplicationTheme.Light => "深色",
            ApplicationTheme.Dark => "背景图",
            ApplicationTheme.Wallpaper => "浅色",
            _ => "主题"
        };
    }
}
