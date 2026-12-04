using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Avalonia;
using FlyScreen.Ui.Gallery.Avalonia.Demo;
using FlyScreen.Ui.Gallery.Avalonia.Pages;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Avalonia.Controls;
using AvaApp = Avalonia.Application;

namespace FlyScreen.Ui.Gallery.Avalonia;

/// <summary>对标 WPF Gallery MainWindow：FluentWindow 标题栏 + 左侧分类轨 + 内容区。</summary>
public partial class MainWindow : Fui.FluentWindow
{
    private enum NavLayout
    {
        Fluent,
        Expanded,
        Compact
    }

    private readonly IReadOnlyList<DemoPageInfo> _pages = DemoCatalog.All;
    private readonly List<(Fui.Button Button, string Key)> _railItems = new();
    private string _activeKey = "Home";
    private NavLayout _navLayout = NavLayout.Fluent;
    private Func<Control>? _currentPage;
    private Fui.Button? _layoutToggle;
    private Fui.Button? _helpButton;

    public MainWindow()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => OnSearchChanged();
        ThemeToggle.Click += (_, _) => OnToggleTheme();
        ApplyNavLayout();
        NavigateHome();
        UpdateThemeButton();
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
            var btn = CreateNavButton(title, icon);
            btn.Click += (_, _) => OnRailClick(key);
            _railItems.Add((btn, key));
            NavRail.Children.Add(btn);
        }
    }

    private void BuildFooter()
    {
        NavFooter.Children.Clear();
        _layoutToggle = CreateNavButton("布局", Symbol.Menu);
        ToolTip.SetTip(_layoutToggle, _navLayout switch
        {
            NavLayout.Expanded => "当前：水平图标+文字 → 切换到仅图标",
            NavLayout.Compact => "当前：仅图标 → 切换到上下布局",
            _ => "当前：上下布局 → 切换到水平图标+文字"
        });
        _layoutToggle.Click += (_, _) => OnCycleNavLayout();
        _helpButton = CreateNavButton("帮助", Symbol.Help);
        _helpButton.Click += (_, _) => OnHelp();
        NavFooter.Children.Add(_layoutToggle);
        NavFooter.Children.Add(_helpButton);
    }

    private Fui.Button CreateNavButton(string title, Symbol icon)
    {
        var symbol = new Fui.SymbolIcon
        {
            Symbol = icon,
            IconSize = _navLayout == NavLayout.Compact ? 20 : 22,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = _navLayout == NavLayout.Expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center
        };
        Control content = _navLayout switch
        {
            NavLayout.Expanded => new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    symbol,
                    new Fui.TextBlock { Text = title, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                }
            },
            NavLayout.Compact => symbol,
            _ => new StackPanel
            {
                Children =
                {
                    symbol,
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

        var btn = new Fui.Button
        {
            Appearance = ControlAppearance.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = _navLayout == NavLayout.Expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Padding = _navLayout == NavLayout.Fluent ? new Thickness(4, 10) : new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            Content = content
        };
        ToolTip.SetTip(btn, title);
        return btn;
    }

    private void HighlightRail(string key)
    {
        foreach (var (btn, k) in _railItems)
            btn.Appearance = k == key ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        if (_helpButton is not null)
            _helpButton.Appearance = key == "Help" ? ControlAppearance.Secondary : ControlAppearance.Transparent;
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

    private void OnSearchChanged()
    {
        var q = SearchBox.Text?.Trim() ?? "";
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

    private void Show(Func<Control> factory)
    {
        _currentPage = factory;
        ContentHost.Content = factory();
    }

    private void OnToggleTheme()
    {
        ThemeService.Toggle(AvaApp.Current);
        UpdateThemeButton();
        // Fui 控件在附加时解析主题刷，切换后重建导航与当前页
        ApplyNavLayout();
        if (_currentPage is not null)
            ContentHost.Content = _currentPage();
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
