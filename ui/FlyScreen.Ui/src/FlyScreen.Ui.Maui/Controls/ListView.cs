using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using Microsoft.Maui.Controls.Shapes;
using SharedListBoxSize = FlyScreen.Ui.Controls.ListBoxSize;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>MAUI ListView：HandyControl 卡片行；Columns 非空时显示表头多列。</summary>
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
            SharedListBoxSize.Default, propertyChanged: OnItemsChanged);

    private readonly VerticalStackLayout _root = new() { Spacing = 0 };
    private readonly Border _headerHost = new() { StrokeThickness = 0, Padding = 0 };
    private readonly Grid _header = new() { Padding = 0 };
    private readonly CollectionView _list = new();
    private readonly ObservableCollection<GridViewColumn> _columns = new();
    private bool _syncing;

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

        _columns.CollectionChanged += (_, _) => Rebuild();
        _list.SelectionMode = SelectionMode.Single;
        _list.SelectionChanged += OnCollectionSelectionChanged;
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            Rebuild();
        };
        ApplyChrome();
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
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("FillSecondary");
        Padding = new Thickness(6);
    }

    private static void OnItemsChanged(BindableObject b, object o, object n)
    {
        if (b is ListView lv)
        {
            lv._list.ItemsSource = lv.ItemsSource;
            lv.Rebuild();
        }
    }

    private static void OnSelectedChanged(BindableObject b, object o, object n)
    {
        if (b is ListView { _syncing: false } lv)
        {
            lv._syncing = true;
            lv._list.SelectedItem = n;
            lv._syncing = false;
            lv.Rebuild();
        }
    }

    private void OnCollectionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SelectedItem = _list.SelectedItem;
        _syncing = false;
        Rebuild();
    }

    private void Rebuild()
    {
        var grid = _columns.Count > 0;
        _headerHost.IsVisible = grid;
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();

        if (grid)
        {
            _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground");
            _headerHost.Stroke = ThemeColors.Get("ListViewGridLine");
            _headerHost.StrokeThickness = 1;
            var col = 0;
            foreach (var c in _columns)
            {
                _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
                var label = new Label
                {
                    Text = c.Header ?? string.Empty,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = IsSmall ? 11 : 12,
                    TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary")),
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

        _list.ItemsSource = ItemsSource;
    }

    private View BuildCardItem()
    {
        var border = new Border
        {
            Padding = RowPadding,
            Margin = new Thickness(0),
            MinimumHeightRequest = RowMinHeight,
            Stroke = ThemeColors.Get("ListViewGridLine"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0) }
        };
        var label = new Label { VerticalTextAlignment = TextAlignment.Center };
        label.SetBinding(Label.TextProperty, ".");
        border.Content = label;
        border.BindingContextChanged += (_, _) => ApplySelection(border, label);
        return border;
    }

    private View BuildGridRow(IReadOnlyList<GridViewColumn> columns)
    {
        var grid = new Grid { Padding = 0 };
        var border = new Border
        {
            Stroke = ThemeColors.Get("ListViewGridLine"),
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
            border.BindingContextChanged += (_, _) =>
            {
                label.BindingContext = border.BindingContext;
                ApplySelection(border, label);
            };
            Grid.SetColumn(label, col++);
            grid.Children.Add(label);
        }

        return border;
    }

    private void ApplySelection(Border border, Label label)
    {
        var selected = Equals(border.BindingContext, SelectedItem);
        border.BackgroundColor = selected
            ? ThemeColors.Get("Accent")
            : ThemeColors.Get("CardBackground");
        label.TextColor = selected
            ? ThemeColors.Get("TextOnAccent", Colors.White)
            : ThemeColors.Get("TextPrimary");
    }

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        var prop = item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return prop?.GetValue(item)?.ToString() ?? string.Empty;
    }
}
