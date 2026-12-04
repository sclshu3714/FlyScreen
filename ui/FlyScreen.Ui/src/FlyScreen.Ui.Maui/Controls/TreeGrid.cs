using System.Collections;
using System.Collections.ObjectModel;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public class TreeGridHeader
{
    public string Title { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public double Width { get; set; } = 120;
}

public class TreeGridItem
{
    public object? Header { get; set; }
    public IDictionary? Values { get; set; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<TreeGridItem> Items { get; } = new();
}

/// <summary>MAUI TreeGrid：表头区分 + 行分割线 + 主题悬停。</summary>
public class TreeGrid : Border
{
    private readonly Grid _header = new();
    private readonly Border _headerHost = new();
    private readonly VerticalStackLayout _body = new() { Spacing = 0 };
    private readonly ObservableCollection<TreeGridHeader> _headers = new();
    private readonly ObservableCollection<TreeGridItem> _items = new();
    private readonly List<WeakReference<Border>> _rows = new();

    public TreeGrid()
    {
        StrokeThickness = 1;
        Padding = new Thickness(6);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        _headerHost.Content = _header;
        var root = new VerticalStackLayout { Spacing = 0 };
        root.Children.Add(_headerHost);
        root.Children.Add(new ScrollView { Content = _body });
        Content = root;

        _headers.CollectionChanged += (_, _) => Rebuild();
        _items.CollectionChanged += (_, _) => Rebuild();
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            RefreshHeaderColors();
            RefreshVisibleRows();
        };
        ApplyChrome();
    }

    public ObservableCollection<TreeGridHeader> Headers => _headers;
    public ObservableCollection<TreeGridItem> Items => _items;

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("FillSecondary");
        _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground");
        _headerHost.Stroke = ThemeColors.Get("ListViewGridLine");
        _headerHost.StrokeThickness = 1;
    }

    private void RefreshHeaderColors()
    {
        foreach (var child in _header.Children.OfType<Label>())
            child.TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary"));
    }

    private void Rebuild()
    {
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        _body.Children.Clear();
        _rows.Clear();

        var col = 0;
        _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(142) });
        var name = new Label
        {
            Text = "名称",
            FontAttributes = FontAttributes.Bold,
            FontSize = 12,
            Padding = new Thickness(12, 8),
            TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary"))
        };
        Grid.SetColumn(name, col++);
        _header.Children.Add(name);
        foreach (var h in _headers)
        {
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(h.Width) });
            var label = new Label
            {
                Text = h.Title,
                WidthRequest = h.Width,
                FontAttributes = FontAttributes.Bold,
                FontSize = 12,
                Padding = new Thickness(8, 8),
                TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary"))
            };
            Grid.SetColumn(label, col++);
            _header.Children.Add(label);
        }

        foreach (var item in _items)
            AddRow(item, 0);
    }

    private void AddRow(TreeGridItem item, int depth)
    {
        var grid = new Grid { MinimumHeightRequest = 44 };
        var border = new Border
        {
            StrokeThickness = 1,
            Content = grid
        };
        _rows.Add(new WeakReference<Border>(border));

        var col = 0;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(142) });
        var title = new Label
        {
            Text = (item.Items.Count == 0 ? "  " : (item.IsExpanded ? "▾ " : "▸ ")) + (item.Header?.ToString() ?? string.Empty),
            Padding = new Thickness(6 + depth * 16, 0, 6, 0),
            VerticalTextAlignment = TextAlignment.Center
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (item.Items.Count == 0) return;
            item.IsExpanded = !item.IsExpanded;
            Rebuild();
        };
        title.GestureRecognizers.Add(tap);
        Grid.SetColumn(title, col++);
        grid.Children.Add(title);

        foreach (var h in _headers)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(h.Width) });
            object? v = null;
            if (!string.IsNullOrEmpty(h.Group) && item.Values is not null && item.Values.Contains(h.Group))
                v = item.Values[h.Group];
            var cell = new Label
            {
                Text = v?.ToString() ?? string.Empty,
                WidthRequest = h.Width,
                Padding = new Thickness(8, 0),
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            Grid.SetColumn(cell, col++);
            grid.Children.Add(cell);
        }

        ListRowChrome.WireHover(border, () => ApplyRowChrome(border));
        ApplyRowChrome(border);
        _body.Children.Add(border);
        if (item.IsExpanded)
        {
            foreach (var child in item.Items)
                AddRow(child, depth + 1);
        }
    }

    private void RefreshVisibleRows()
    {
        _rows.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var weak in _rows)
        {
            if (weak.TryGetTarget(out var border))
                ApplyRowChrome(border);
        }
    }

    private static void ApplyRowChrome(Border border)
    {
        var hovered = ListRowChrome.GetIsHovered(border);
        border.BackgroundColor = ListRowChrome.Background(selected: false, hovered);
        border.Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray));
        if (border.Content is not Layout layout) return;
        ListRowChrome.ApplyLabels(layout.Children.OfType<Label>(), selected: false);
    }
}
