using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using Microsoft.Maui.Controls.Shapes;
using SharedListBoxSize = FlyScreen.Ui.Controls.ListBoxSize;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>MAUI ListView：HandyControl 卡片行；Columns 非空时显示表头多列。选中/悬停不重建模板。</summary>
public class ListView : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(ListView),
            propertyChanged: OnItemsChanged);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(ListView),
            defaultBindingMode: BindingMode.TwoWay, propertyChanged: OnSelectedChanged);

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(SharedListBoxSize), typeof(ListView),
            SharedListBoxSize.Default, propertyChanged: OnStructureChanged);

    private readonly VerticalStackLayout _root = new() { Spacing = 0 };
    private readonly Border _headerHost = new() { StrokeThickness = 0, Padding = 0 };
    private readonly Grid _header = new() { Padding = 0 };
    private readonly CollectionView _list = new();
    private readonly ObservableCollection<GridViewColumn> _columns = new();
    private readonly List<WeakReference<Border>> _rows = new();
    private bool _syncing;
    private bool _structureReady;

    private bool IsSmall => Size == SharedListBoxSize.Small;
    private double RowMinHeight => IsSmall ? 24 : 44;
    private Thickness RowPadding => IsSmall ? new Thickness(6, 2) : new Thickness(6, 0);
    private Thickness HeaderCellPadding => IsSmall ? new Thickness(8, 4) : new Thickness(12, 8);

    public ListView()
    {
        StrokeThickness = 1;
        Padding = new Thickness(6);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        Content = _root;
        _headerHost.Content = _header;
        _root.Children.Add(_headerHost);
        _root.Children.Add(_list);
        _headerHost.IsVisible = false;

        _columns.CollectionChanged += (_, _) =>
        {
            _structureReady = false;
            RebuildStructure();
        };
        _list.SelectionMode = SelectionMode.Single;
        _list.SelectionChanged += OnCollectionSelectionChanged;
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            RefreshHeaderChrome();
            RefreshAllRows();
        };
        ApplyChrome();
        RebuildStructure();
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public ObservableCollection<GridViewColumn> Columns => _columns;

    public SharedListBoxSize Size
    {
        get => (SharedListBoxSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray);
        BackgroundColor = ThemeColors.Get("FillSecondary", ThemeColors.Get("CardBackground", Colors.White));
        Padding = new Thickness(6);
    }

    private static void OnItemsChanged(BindableObject b, object o, object n)
    {
        if (b is not ListView lv) return;
        lv.RebuildStructure();
        lv._list.ItemsSource = lv.ItemsSource;
    }

    private static void OnStructureChanged(BindableObject b, object o, object n)
    {
        if (b is not ListView lv) return;
        lv._structureReady = false;
        lv.RebuildStructure();
        lv._list.ItemsSource = lv.ItemsSource;
    }

    private static void OnSelectedChanged(BindableObject b, object o, object n)
    {
        if (b is not ListView { _syncing: false } lv) return;
        lv._syncing = true;
        lv._list.SelectedItem = n;
        lv._syncing = false;
        lv.RefreshAllRows();
    }

    private void OnCollectionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SelectedItem = _list.SelectedItem;
        _syncing = false;
        RefreshAllRows();
    }

    private void RebuildStructure()
    {
        if (_structureReady && _list.ItemTemplate is not null)
        {
            RefreshHeaderChrome();
            return;
        }

        _structureReady = true;
        var grid = _columns.Count > 0;
        _headerHost.IsVisible = grid;
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        RefreshHeaderChrome();

        if (grid)
        {
            var col = 0;
            foreach (var c in _columns)
            {
                _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
                var label = new Label
                {
                    Text = c.Header ?? string.Empty,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = IsSmall ? 11 : 12,
                    Padding = HeaderCellPadding,
                    VerticalTextAlignment = TextAlignment.Center
                };
                Grid.SetColumn(label, col++);
                _header.Children.Add(label);
            }

            var columns = _columns.ToList();
            _list.ItemTemplate = new DataTemplate(() => BuildGridRow(columns));
        }
        else
        {
            _list.ItemTemplate = new DataTemplate(BuildCardItem);
        }
    }

    private void RefreshHeaderChrome()
    {
        if (_columns.Count == 0) return;
        _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground", ThemeColors.Get("Layer", Colors.White));
        _headerHost.Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray));
        _headerHost.StrokeThickness = 1;
        foreach (var child in _header.Children.OfType<Label>())
            child.TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary", Colors.Black));
    }

    private View BuildCardItem()
    {
        var border = new Border
        {
            Padding = RowPadding,
            Margin = new Thickness(0),
            MinimumHeightRequest = RowMinHeight,
            Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray)),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0) }
        };
        var label = new Label { VerticalTextAlignment = TextAlignment.Center };
        label.SetBinding(Label.TextProperty, ".");
        border.Content = label;
        border.BindingContextChanged += (_, _) =>
        {
            TrackRow(border);
            ApplyRow(border);
        };
        ListRowChrome.WireHover(border, () => ApplyRow(border));
        return border;
    }

    private View BuildGridRow(IReadOnlyList<GridViewColumn> columns)
    {
        var grid = new Grid { Padding = 0 };
        var border = new Border
        {
            Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray)),
            StrokeThickness = 1,
            Margin = new Thickness(0),
            MinimumHeightRequest = RowMinHeight,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0) },
            Padding = RowPadding,
            Content = grid
        };

        var col = 0;
        foreach (var c in columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            var label = new Label
            {
                Padding = new Thickness(6, 0),
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            var member = c.DisplayMember;
            label.BindingContextChanged += (_, _) =>
                label.Text = ResolveMember(label.BindingContext, member);
            Grid.SetColumn(label, col++);
            grid.Children.Add(label);
        }

        border.BindingContextChanged += (_, _) =>
        {
            foreach (var label in grid.Children.OfType<Label>())
                label.BindingContext = border.BindingContext;
            TrackRow(border);
            ApplyRow(border);
        };
        ListRowChrome.WireHover(border, () => ApplyRow(border));
        return border;
    }

    private void TrackRow(Border border)
    {
        _rows.RemoveAll(w => !w.TryGetTarget(out _));
        if (_rows.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, border)))
            return;
        _rows.Add(new WeakReference<Border>(border));
    }

    private void RefreshAllRows()
    {
        _rows.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var weak in _rows)
        {
            if (weak.TryGetTarget(out var border))
                ApplyRow(border);
        }
    }

    private void ApplyRow(Border border)
    {
        var selected = Equals(border.BindingContext, SelectedItem);
        var hovered = ListRowChrome.GetIsHovered(border);
        border.BackgroundColor = ListRowChrome.Background(selected, hovered);
        border.Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray));

        IEnumerable<Label> labels = border.Content switch
        {
            Label one => new[] { one },
            Layout layout => layout.Children.OfType<Label>(),
            _ => Array.Empty<Label>()
        };
        ListRowChrome.ApplyLabels(labels, selected);
    }

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        var prop = item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return prop?.GetValue(item)?.ToString() ?? string.Empty;
    }
}
