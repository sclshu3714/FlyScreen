using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

public class TreeGridHeader
{
    public string Title { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public double Width { get; set; } = 120;
}

public class TreeGridItem : AvaloniaObject
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<TreeGridItem, object?>(nameof(Header));

    public static readonly StyledProperty<IDictionary?> ValuesProperty =
        AvaloniaProperty.Register<TreeGridItem, IDictionary?>(nameof(Values));

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<TreeGridItem, bool>(nameof(IsExpanded));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public IDictionary? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public ObservableCollection<TreeGridItem> Items { get; } = new();
}

/// <summary>树表：HC 无对应；表头区分 + 行底部分割线 + 主题悬停。</summary>
public class TreeGrid : Border
{
    public static readonly StyledProperty<ObservableCollection<TreeGridHeader>?> HeadersProperty =
        AvaloniaProperty.Register<TreeGrid, ObservableCollection<TreeGridHeader>?>(nameof(Headers));

    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal, MinHeight = 32 };
    private readonly Border _headerBorder = new();
    private readonly StackPanel _body = new();
    private readonly ObservableCollection<TreeGridItem> _items = new();
    private readonly List<WeakReference<Border>> _rows = new();

    public TreeGrid()
    {
        Headers = new ObservableCollection<TreeGridHeader>();
        Headers.CollectionChanged += (_, _) => Rebuild();
        _items.CollectionChanged += OnItemsChanged;

        _headerBorder.Child = _header;
        var root = new DockPanel();
        DockPanel.SetDock(_headerBorder, Dock.Top);
        root.Children.Add(_headerBorder);
        root.Children.Add(new ScrollViewer
        {
            Content = _body,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });
        Child = root;

        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            ApplyChrome();
            Rebuild();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

    public ObservableCollection<TreeGridHeader>? Headers
    {
        get => GetValue(HeadersProperty);
        set => SetValue(HeadersProperty, value);
    }

    public ObservableCollection<TreeGridItem> Items => _items;

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme)
    {
        ApplyChrome();
        RefreshHeaderColors();
        RefreshVisibleRows();
    }

    private void ApplyChrome()
    {
        Background = Brush("FillSecondaryBrush");
        BorderBrush = Brush("StrokePrimaryBrush");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(6);
        _headerBorder.Background = Brush("ListViewHeaderBackgroundBrush");
        _headerBorder.BorderBrush = Brush("ListViewGridLineBrush");
        _headerBorder.BorderThickness = new Thickness(0, 0, 0, 1);
    }

    private void RefreshHeaderColors()
    {
        var fg = Brush("ListViewHeaderForegroundBrush");
        foreach (var tb in _header.Children.OfType<TextBlock>())
            tb.Foreground = fg;
    }

    private void Rebuild()
    {
        _header.Children.Clear();
        _body.Children.Clear();
        _rows.Clear();

        var fg = Brush("ListViewHeaderForegroundBrush");
        _header.Children.Add(new Border { Width = 22 });
        _header.Children.Add(new TextBlock
        {
            Text = "名称",
            MinWidth = 120,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            Foreground = fg
        });
        foreach (var h in Headers ?? Enumerable.Empty<TreeGridHeader>())
        {
            _header.Children.Add(new TextBlock
            {
                Text = h.Title,
                Width = h.Width,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeight.SemiBold,
                Foreground = fg
            });
        }

        foreach (var item in _items)
            _body.Children.Add(BuildRow(item, 0));
    }

    private Control BuildRow(TreeGridItem item, int depth)
    {
        var panel = new StackPanel();
        var row = new Border
        {
            BorderBrush = ListRowChrome.GridLine(this),
            BorderThickness = new Thickness(0, 0, 0, 1),
            MinHeight = 44,
            Padding = new Thickness(6, 0)
        };
        _rows.Add(new WeakReference<Border>(row));

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var expander = new Button
        {
            Width = 22,
            Content = item.Items.Count > 0 ? (item.IsExpanded ? "▾" : "▸") : " ",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(depth * 19, 0, 0, 0)
        };
        expander.Click += (_, _) =>
        {
            if (item.Items.Count == 0) return;
            item.IsExpanded = !item.IsExpanded;
            Rebuild();
        };
        line.Children.Add(expander);
        line.Children.Add(new TextBlock
        {
            Text = item.Header?.ToString() ?? string.Empty,
            MinWidth = 120,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ListRowChrome.Foreground(this, selected: false)
        });
        foreach (var h in Headers ?? Enumerable.Empty<TreeGridHeader>())
        {
            object? v = null;
            if (!string.IsNullOrEmpty(h.Group) && item.Values is not null && item.Values.Contains(h.Group))
                v = item.Values[h.Group];
            line.Children.Add(new TextBlock
            {
                Text = v?.ToString() ?? string.Empty,
                Width = h.Width,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = ListRowChrome.Foreground(this, selected: false)
            });
        }

        row.Child = line;
        ListRowChrome.WireHover(row, () => ApplyRowChrome(row));
        ApplyRowChrome(row);
        panel.Children.Add(row);
        if (item.IsExpanded)
        {
            foreach (var child in item.Items)
                panel.Children.Add(BuildRow(child, depth + 1));
        }
        return panel;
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

    private void ApplyRowChrome(Border border)
    {
        var hovered = ListRowChrome.GetIsHovered(border);
        border.Background = ListRowChrome.Background(this, hovered);
        border.BorderBrush = ListRowChrome.GridLine(this);
        if (border.Child is not Panel panel) return;
        ListRowChrome.ApplyLabels(panel.Children.OfType<TextBlock>(), this, selected: false);
    }

    private IBrush Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return Brushes.Gray;
    }
}
