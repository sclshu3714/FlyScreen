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

/// <summary>MAUI TreeView：对标 HC 展开/选中。</summary>
public class TreeView : Border
{
    private readonly VerticalStackLayout _body = new() { Spacing = 2 };
    private readonly ObservableCollection<TreeViewItem> _items = new();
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
            Rebuild();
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
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("CardBackground");
    }

    private void Rebuild()
    {
        _body.Children.Clear();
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
            BackgroundColor = ReferenceEquals(item, _selected)
                ? ThemeColors.Get("Accent")
                : Colors.Transparent
        };
        var line = new HorizontalStackLayout { Spacing = 6 };
        var expander = new Label
        {
            Text = item.Items.Count == 0 ? " " : (item.IsExpanded ? "▾" : "▸"),
            WidthRequest = 16,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = ReferenceEquals(item, _selected)
                ? ThemeColors.Get("TextOnAccent", Colors.White)
                : ThemeColors.Get("TextPrimary")
        };
        var header = new Label
        {
            Text = item.Header?.ToString() ?? string.Empty,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = ReferenceEquals(item, _selected)
                ? ThemeColors.Get("TextOnAccent", Colors.White)
                : ThemeColors.Get("TextPrimary")
        };
        line.Children.Add(expander);
        line.Children.Add(header);
        row.Content = line;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (item.Items.Count > 0)
                item.IsExpanded = !item.IsExpanded;
            _selected = item;
            Rebuild();
        };
        row.GestureRecognizers.Add(tap);
        _body.Children.Add(row);

        if (item.IsExpanded)
        {
            foreach (var child in item.Items)
                AddItem(child, depth + 1);
        }
    }
}
