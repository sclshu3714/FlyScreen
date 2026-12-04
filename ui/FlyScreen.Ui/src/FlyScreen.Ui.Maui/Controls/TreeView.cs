using System.Collections.ObjectModel;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public class TreeViewItem
{
    public object? Header { get; set; }
    public object? Icon { get; set; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<TreeViewItem> Items { get; } = new();
}

/// <summary>MAUI TreeView：对标 HC 展开/选中；悬停与主题色；选中不整树重建。</summary>
public class TreeView : Border
{
    private readonly VerticalStackLayout _body = new() { Spacing = 2 };
    private readonly ObservableCollection<TreeViewItem> _items = new();
    private readonly Dictionary<TreeViewItem, Border> _rowMap = new();
    private TreeViewItem? _selected;
    private bool _small;

    public TreeView()
    {
        StrokeThickness = 1;
        Padding = new Thickness(2, 2, 2, 0);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        Content = new ScrollView { Content = _body };
        _items.CollectionChanged += (_, _) => Rebuild();
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            RefreshAllRows();
        };
        ApplyChrome();
    }

    public ObservableCollection<TreeViewItem> Items => _items;

    public bool IsSmall
    {
        get => _small;
        set
        {
            _small = value;
            Rebuild();
        }
    }

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray);
        BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
    }

    private void Rebuild()
    {
        _body.Children.Clear();
        _rowMap.Clear();
        foreach (var item in _items)
            AddItem(item, 0);
    }

    private void AddItem(TreeViewItem item, int depth)
    {
        var row = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10 + depth * 19, 0, 10, 0),
            MinimumHeightRequest = _small ? 24 : 32,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) },
            BindingContext = item
        };
        var line = new HorizontalStackLayout { Spacing = 6 };
        var expander = new Label
        {
            Text = item.Items.Count == 0 ? " " : (item.IsExpanded ? "▾" : "▸"),
            WidthRequest = 16,
            VerticalTextAlignment = TextAlignment.Center
        };
        var header = new Label
        {
            Text = item.Header?.ToString() ?? string.Empty,
            VerticalTextAlignment = TextAlignment.Center
        };
        line.Children.Add(expander);
        line.Children.Add(header);
        row.Content = line;

        var expandTap = new TapGestureRecognizer();
        expandTap.Tapped += (_, _) =>
        {
            if (item.Items.Count == 0) return;
            item.IsExpanded = !item.IsExpanded;
            Rebuild();
        };
        expander.GestureRecognizers.Add(expandTap);

        var selectTap = new TapGestureRecognizer();
        selectTap.Tapped += (_, _) =>
        {
            _selected = item;
            RefreshAllRows();
        };
        header.GestureRecognizers.Add(selectTap);
        row.GestureRecognizers.Add(selectTap);

        ListRowChrome.WireHover(row, () => ApplyRow(row, item));
        _rowMap[item] = row;
        ApplyRow(row, item);
        _body.Children.Add(row);

        if (item.IsExpanded)
        {
            foreach (var child in item.Items)
                AddItem(child, depth + 1);
        }
    }

    private void RefreshAllRows()
    {
        foreach (var (item, row) in _rowMap)
            ApplyRow(row, item);
    }

    private void ApplyRow(Border row, TreeViewItem item)
    {
        var selected = ReferenceEquals(item, _selected);
        var hovered = ListRowChrome.GetIsHovered(row);
        row.BackgroundColor = ListRowChrome.Background(selected, hovered);
        if (row.Content is HorizontalStackLayout line)
            ListRowChrome.ApplyLabels(line.Children.OfType<Label>(), selected);
    }
}
