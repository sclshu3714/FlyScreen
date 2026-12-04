using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Gallery.Pages;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Themes;
using FlyScreen.Ui.Typography;
using Microsoft.Win32;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery;

public partial class MainWindow : FluentWindow
{
    private readonly List<DemoPageInfo> _pages;
    private readonly List<(Fui.Button Button, string Key)> _railItems = new();
    private string _activeKey = "Home";
    private GalleryNavLayout _navLayout = GalleryNavLayout.Fluent;

    private static readonly (string Key, string Title, Symbol Icon)[] RailDefs =
    [
        ("Home", "首页", Symbol.Home),
        ("基础", "基础", Symbol.Keyboard),
        ("表面", "表面", Symbol.Programs),
        ("列表", "列表", Symbol.List),
        ("导航", "导航", Symbol.Menu),
        ("反馈", "反馈", Symbol.Message),
        ("图标", "图标", Symbol.Placeholder),
        ("Shell", "Shell", Symbol.Computer)
    ];

    public MainWindow()
    {
        InitializeComponent();
        SurfaceOpacity = 1.0;
        _pages = DemoPageCatalog.Discover().Where(p => p.Implemented).ToList();
        ApplyNavLayout();
        NavigateHome();
        UpdateThemeButton();
        ThemeService.Changed += (_, _) => Dispatcher.Invoke(UpdateThemeButton);
    }

    private void OnCycleNavLayout(object sender, RoutedEventArgs e)
    {
        _navLayout = _navLayout switch
        {
            GalleryNavLayout.Fluent => GalleryNavLayout.Expanded,
            GalleryNavLayout.Expanded => GalleryNavLayout.Compact,
            _ => GalleryNavLayout.Fluent
        };
        ApplyNavLayout();
        HighlightRail(_activeKey);
    }

    private void ApplyNavLayout()
    {
        NavColumn.Width = new GridLength(_navLayout switch
        {
            GalleryNavLayout.Expanded => 200,
            GalleryNavLayout.Compact => 56,
            _ => 88
        });

        BuildRail();
        BuildFooterButtons();
    }

    private string NavButtonStyleKey => _navLayout switch
    {
        GalleryNavLayout.Expanded => "GalleryNavButtonExpandedStyle",
        GalleryNavLayout.Compact => "GalleryNavButtonCompactStyle",
        _ => "GalleryNavButtonStyle"
    };

    private void BuildRail()
    {
        NavRail.Children.Clear();
        _railItems.Clear();
        var style = (Style)FindResource(NavButtonStyleKey);

        foreach (var (key, title, icon) in RailDefs)
        {
            var btn = new Fui.Button
            {
                Style = style,
                ToolTip = title,
                Content = CreateNavContent(title, icon)
            };
            btn.Click += (_, _) => OnRailClick(key);
            _railItems.Add((btn, key));
            NavRail.Children.Add(btn);
        }
    }

    private void BuildFooterButtons()
    {
        var style = (Style)FindResource(NavButtonStyleKey);
        var layoutTip = _navLayout switch
        {
            GalleryNavLayout.Expanded => "当前：水平图标+文字 → 切换到仅图标",
            GalleryNavLayout.Compact => "当前：仅图标 → 切换到上下布局",
            _ => "当前：上下布局 → 切换到水平图标+文字"
        };

        NavLayoutToggle.Style = style;
        NavLayoutToggle.ToolTip = layoutTip;
        NavLayoutToggle.Content = CreateNavContent("布局", Symbol.Menu);

        NavHelp.Style = style;
        NavHelp.ToolTip = "帮助";
        NavHelp.Content = CreateNavContent("帮助", Symbol.Help);
    }

    private FrameworkElement CreateNavContent(string title, Symbol icon)
    {
        var iconEl = new SymbolIcon
        {
            Symbol = icon,
            FontSize = _navLayout == GalleryNavLayout.Compact ? 20 : 22,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = _navLayout == GalleryNavLayout.Expanded
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Center
        };

        return _navLayout switch
        {
            GalleryNavLayout.Expanded => new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    iconEl,
                    new Fui.TextBlock
                    {
                        Text = title,
                        FontTypography = FontTypography.Body,
                        Margin = new Thickness(12, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            },
            GalleryNavLayout.Compact => iconEl,
            _ => new StackPanel
            {
                Children =
                {
                    iconEl,
                    new Fui.TextBlock
                    {
                        Text = title,
                        FontTypography = FontTypography.Caption,
                        Margin = new Thickness(0, 4, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            }
        };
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

        PageTitle.Text = key;
        ContentFrame.Navigate(new CategoryPage(key, _pages.Where(p => p.Category == key).ToList(), OpenDemo));
    }

    private void HighlightRail(string key)
    {
        foreach (var (btn, k) in _railItems)
            btn.Tag = k == key ? "Selected" : null;

        NavHelp.Tag = key == "Help" ? "Selected" : null;
        NavLayoutToggle.Tag = null;
    }

    private void NavigateHome()
    {
        _activeKey = "Home";
        PageTitle.Text = "Dashboard";
        ContentFrame.Navigate(new HomePage(_pages, OpenDemo));
        HighlightRail("Home");
    }

    public void OpenDemo(DemoPageInfo info)
    {
        _activeKey = info.Category;
        HighlightRail(info.Category);
        PageTitle.Text = info.Title;
        ContentFrame.Navigate(Activator.CreateInstance(info.PageType));
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var q = SearchBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(q))
        {
            OnRailClick(_activeKey);
            return;
        }

        var hits = _pages.Where(p =>
            p.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            p.Category.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        PageTitle.Text = $"搜索：{q}";
        ContentFrame.Navigate(new CategoryPage("搜索", hits, OpenDemo));
    }

    private void OnFooterNav(object sender, RoutedEventArgs e)
    {
        _activeKey = "Help";
        HighlightRail("Help");
        PageTitle.Text = "帮助";
        ContentFrame.Navigate(new HelpPage());
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        ThemeService.Toggle(this);
        UpdateThemeButton();
    }

    private void OnPickWallpaper(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "图像|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件|*.*",
            Title = "选择窗体背景图"
        };
        if (dlg.ShowDialog(this) != true) return;

        ThemeService.SetWallpaper(dlg.FileName);
        if (ThemeService.Current != ApplicationTheme.Wallpaper)
            ThemeService.Apply(ApplicationTheme.Wallpaper, this);
        WallpaperSource = ThemeService.WallpaperImage;
        UpdateThemeButton();
    }

    private void UpdateThemeButton()
    {
        ThemeToggle.Content = ThemeService.Current switch
        {
            ApplicationTheme.Light => "深色",
            ApplicationTheme.Dark => "背景图",
            ApplicationTheme.Wallpaper => "浅色",
            _ => "主题"
        };
    }
}
