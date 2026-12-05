using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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
    private readonly List<(GalleryNavItem Item, string Key)> _railItems = new();
    private string _activeKey = "Home";
    private NavLayout _navLayout = NavLayout.Fluent;
    private Func<Control>? _currentPage;
    private GalleryNavItem? _layoutToggle;
    private GalleryNavItem? _helpButton;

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
            var item = CreateNavItem(title, icon);
            item.Clicked += () => OnRailClick(key);
            _railItems.Add((item, key));
            NavRail.Children.Add(item);
        }
    }

    private void BuildFooter()
    {
        NavFooter.Children.Clear();
        _layoutToggle = CreateNavItem("布局", Symbol.Menu);
        ToolTip.SetTip(_layoutToggle, _navLayout switch
        {
            NavLayout.Expanded => "当前：水平图标+文字 → 切换到仅图标",
            NavLayout.Compact => "当前：仅图标 → 切换到上下布局",
            _ => "当前：上下布局 → 切换到水平图标+文字"
        });
        _layoutToggle.Clicked += OnCycleNavLayout;
        _helpButton = CreateNavItem("帮助", Symbol.Help);
        _helpButton.Clicked += OnHelp;
        NavFooter.Children.Add(_layoutToggle);
        NavFooter.Children.Add(_helpButton);
    }

    /// <summary>
    /// 对标 WPF GalleryNavButtonStyle：自绘圆角条，不用 Fui.Button/Fluent 模板，
    /// 避免 ContentPresenter 拉伸导致图标与文字视觉错位。
    /// </summary>
    private GalleryNavItem CreateNavItem(string title, Symbol icon)
    {
        var iconEl = new Fui.SymbolIcon
        {
            Symbol = icon,
            IconSize = _navLayout == NavLayout.Compact ? 20 : 22,
            Foreground = ThemeBrush("TextPrimaryBrush") ?? Brushes.Black,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        Control content = _navLayout switch
        {
            NavLayout.Expanded => new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 0,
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
            NavLayout.Compact => iconEl,
            _ => new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 0,
                Children =
                {
                    iconEl,
                    new Fui.TextBlock
                    {
                        Text = title,
                        FontTypography = FontTypography.Caption,
                        Margin = new Thickness(0, 4, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center
                    }
                }
            }
        };

        return new GalleryNavItem(content, _navLayout);
    }

    private void HighlightRail(string key)
    {
        foreach (var (item, k) in _railItems)
            item.IsSelected = k == key;
        if (_helpButton is not null)
            _helpButton.IsSelected = key == "Help";
        if (_layoutToggle is not null)
            _layoutToggle.IsSelected = false;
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

    /// <summary>对标 WPF GalleryNavButtonStyle 的圆角命中区（Gallery 本地，不进控件库）。</summary>
    private sealed class GalleryNavItem : Border
    {
        private bool _selected;
        private bool _hover;

        public GalleryNavItem(Control content, NavLayout layout)
        {
            Child = content;
            CornerRadius = new CornerRadius(10);
            Margin = new Thickness(0, 2);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            Cursor = new Cursor(StandardCursorType.Hand);
            Padding = layout switch
            {
                NavLayout.Expanded => new Thickness(12, 10),
                NavLayout.Compact => new Thickness(8, 12),
                _ => new Thickness(6, 10)
            };
            Background = Brushes.Transparent;

            PointerEntered += (_, _) =>
            {
                _hover = true;
                ApplyChrome();
            };
            PointerExited += (_, _) =>
            {
                _hover = false;
                ApplyChrome();
            };
            PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                Clicked?.Invoke();
                e.Handled = true;
            };
        }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                ApplyChrome();
            }
        }

        public Action? Clicked { get; set; }

        private void ApplyChrome()
        {
            if (_selected)
            {
                Background = Res("AccentLightBrush") ?? Res("ControlFillHoverBrush") ?? Brushes.Transparent;
                return;
            }

            Background = _hover
                ? Res("ControlFillHoverBrush") ?? Brushes.Transparent
                : Brushes.Transparent;
        }

        private static IBrush? Res(string key) => ThemeBrush(key);
    }

    private static IBrush? ThemeBrush(string key)
    {
        if (AvaApp.Current?.TryGetResource(key, AvaApp.Current.ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }
}
