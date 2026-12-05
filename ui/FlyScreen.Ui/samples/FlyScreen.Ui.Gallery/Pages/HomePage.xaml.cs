using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

public partial class HomePage : Page
{
    private const double MinCardWidth = 200;
    private const double CardGap = 12;

    private readonly Action<DemoPageInfo> _openDemo;
    private readonly IReadOnlyList<DemoPageInfo> _pages;
    private DemoPageInfo? _featured;

    private static readonly string[] PopularTitles =
        ["Button", "NumberBox", "Card", "ListView", "DataGrid", "TabView", "NavigationView", "InfoBar"];

    public HomePage(IReadOnlyList<DemoPageInfo> pages, Action<DemoPageInfo> openDemo)
    {
        InitializeComponent();
        _pages = pages;
        _openDemo = openDemo;

        _featured = pages.FirstOrDefault(p => p.Title == "Button") ?? pages.FirstOrDefault();
        if (_featured is not null)
        {
            HeroTitle.Text = _featured.Title;
            HeroDesc.Text = $"{_featured.Category} · 查看预览、属性与示例代码";
            HeroAction.Content = $"打开 {_featured.Title}";
        }

        BuildPopular();
        BuildCategories();
        Loaded += (_, _) =>
        {
            UpdateCardColumns(PopularList);
            UpdateCardColumns(CategoryList);
        };
    }

    private void OnCardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is ItemsControl host)
            UpdateCardColumns(host);
    }

    private static void UpdateCardColumns(ItemsControl host)
    {
        host.ApplyTemplate();
        if (FindUniformGrid(host) is not { } grid)
            return;

        var available = host.ActualWidth;
        if (available <= 0)
            return;

        var cols = Math.Max(1, (int)((available + CardGap) / (MinCardWidth + CardGap)));
        if (grid.Columns != cols)
            grid.Columns = cols;
    }

    private static UniformGrid? FindUniformGrid(DependencyObject root)
    {
        if (root is UniformGrid grid)
            return grid;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindUniformGrid(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
                return found;
        }

        return null;
    }

    private void OnHeroAction(object sender, RoutedEventArgs e)
    {
        if (_featured is not null)
            _openDemo(_featured);
    }

    private void BuildPopular()
    {
        PopularList.Items.Clear();
        var items = PopularTitles
            .Select(t => _pages.FirstOrDefault(p => p.Title == t))
            .Where(p => p is not null)
            .Cast<DemoPageInfo>()
            .Take(8)
            .ToList();

        if (items.Count == 0)
            items = _pages.Take(8).ToList();

        var colors = new[] { "#4CC9F0", "#4895EF", "#4361EE", "#3A0CA3", "#7209B7", "#F72585", "#4ADE80", "#FBBF24" };

        for (var i = 0; i < items.Count; i++)
        {
            var info = items[i];
            var accent = (Color)ColorConverter.ConvertFromString(colors[i % colors.Length])!;
            var btn = CreateCard(info.Title, info.Category, accent, () => _openDemo(info));
            PopularList.Items.Add(btn);
        }
    }

    private void BuildCategories()
    {
        CategoryList.Items.Clear();
        foreach (var group in _pages.GroupBy(p => p.Category).OrderBy(g => g.Key))
        {
            var count = group.Count();
            var first = group.OrderBy(p => p.Order).First();
            var btn = CreateCard(group.Key, $"{count} 个控件",
                (Color)ColorConverter.ConvertFromString("#60A5FA")!,
                () => _openDemo(first));
            CategoryList.Items.Add(btn);
        }
    }

    private Button CreateCard(string title, string subtitle, Color accent, Action onClick)
    {
        var btn = new Fui.Button
        {
            Style = (Style)FindResource("GalleryCardButtonStyle"),
            Margin = new Thickness(0, 0, CardGap, CardGap),
            MinHeight = 120,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = BuildCardContent(title, subtitle, accent)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static FrameworkElement BuildCardContent(string title, string subtitle, Color accent)
    {
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 16),
            Children =
            {
                new Border { Width = 10, Height = 40, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(accent), Margin = new Thickness(0, 0, 4, 0) },
                new Border { Width = 10, Height = 52, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(180, accent.R, accent.G, accent.B)), Margin = new Thickness(0, 0, 4, 0) },
                new Border { Width = 10, Height = 32, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(120, accent.R, accent.G, accent.B)) }
            }
        };
        DockPanel.SetDock(bars, Dock.Top);

        var titleBlock = new Fui.TextBlock { Text = title, FontTypography = FontTypography.BodyStrong };
        var subtitleBlock = new Fui.TextBlock
        {
            Text = subtitle,
            FontTypography = FontTypography.Caption,
            Margin = new Thickness(0, 4, 0, 0)
        };

        return new DockPanel
        {
            LastChildFill = true,
            Children =
            {
                bars,
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Children = { titleBlock, subtitleBlock }
                }
            }
        };
    }
}
