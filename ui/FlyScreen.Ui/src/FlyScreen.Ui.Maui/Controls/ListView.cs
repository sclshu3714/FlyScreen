using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using FlyScreen.Ui.Controls;
using Microsoft.Maui.Controls.Shapes;
using SharedGridLines = FlyScreen.Ui.Controls.GridLinesVisibility;
using SharedViewState = FlyScreen.Ui.Controls.ListViewViewState;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// MAUI 列表视图。Default=卡片列表；GridView=表头+多列行。
/// </summary>
public class ListView : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(ListView),
            propertyChanged: OnItemsChanged);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(ListView),
            defaultBindingMode: BindingMode.TwoWay, propertyChanged: OnSelectedChanged);

    public static readonly BindableProperty ViewStateProperty =
        BindableProperty.Create(nameof(ViewState), typeof(SharedViewState), typeof(ListView),
            SharedViewState.Default, propertyChanged: (_, _, _) => { });

    public static readonly BindableProperty GridLinesVisibilityProperty =
        BindableProperty.Create(nameof(GridLinesVisibility), typeof(SharedGridLines), typeof(ListView),
            SharedGridLines.None, propertyChanged: OnItemsChanged);

    private readonly VerticalStackLayout _root = new() { Spacing = 0 };
    private readonly Border _headerHost = new() { StrokeThickness = 0, Padding = 0 };
    private readonly Grid _header = new() { Padding = 0 };
    private readonly CollectionView _list = new();
    private readonly ObservableCollection<GridViewColumn> _columns = new();
    private bool _syncing;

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

        _columns.CollectionChanged += OnColumnsChanged;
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

    public SharedViewState ViewState
    {
        get => (SharedViewState)GetValue(ViewStateProperty);
        set => SetValue(ViewStateProperty, value);
    }

    public SharedGridLines GridLinesVisibility
    {
        get => (SharedGridLines)GetValue(GridLinesVisibilityProperty);
        set => SetValue(GridLinesVisibilityProperty, value);
    }

    public ObservableCollection<GridViewColumn> Columns => _columns;

    private void ApplyChrome()
    {
        var grid = ViewState == SharedViewState.GridView || _columns.Count > 0;
        Stroke = ThemeColors.Get(grid ? "ListViewGridLine" : "StrokePrimary");
        BackgroundColor = ThemeColors.Get(grid ? "Background" : "FillSecondary");
        Padding = grid ? new Thickness(0) : new Thickness(6);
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

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ViewState = _columns.Count > 0 ? SharedViewState.GridView : SharedViewState.Default;
        ApplyChrome();
        Rebuild();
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
        var grid = ViewState == SharedViewState.GridView || _columns.Count > 0;
        _headerHost.IsVisible = grid;
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();

        if (grid)
        {
            _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground");
            _headerHost.Stroke = ThemeColors.Get("ListViewGridLine");
            _headerHost.StrokeThickness = ShowsHorizontal() ? 1 : 0;
            var col = 0;
            foreach (var c in _columns)
            {
                _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
                var label = new Label
                {
                    Text = c.Header ?? string.Empty,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = 12,
                    TextColor = ThemeColors.Get("ListViewHeaderForeground"),
                    Padding = new Thickness(12, 8),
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
            Padding = new Thickness(6, 0),
            Margin = new Thickness(0, 0, 0, 4),
            MinimumHeightRequest = 44,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) }
        };
        var label = new Label { VerticalTextAlignment = TextAlignment.Center };
        label.SetBinding(Label.TextProperty, ".");
        border.Content = label;
        border.BindingContextChanged += (_, _) =>
        {
            var selected = Equals(border.BindingContext, SelectedItem);
            border.BackgroundColor = selected
                ? ThemeColors.Get("Accent")
                : ThemeColors.Get("CardBackground");
            label.TextColor = selected
                ? ThemeColors.Get("TextOnAccent", Colors.White)
                : ThemeColors.Get("TextPrimary");
        };
        return border;
    }

    private View BuildGridRow(IReadOnlyList<GridViewColumn> columns)
    {
        var grid = new Grid { Padding = 0 };
        var border = new Border
        {
            StrokeThickness = ShowsHorizontal() ? 1 : 0,
            Stroke = ThemeColors.Get("ListViewGridLine"),
            Padding = 0,
            Content = grid
        };

        var col = 0;
        foreach (var c in columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            var label = new Label
            {
                Padding = new Thickness(12, 8),
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = ThemeColors.Get("TextPrimary")
            };
            var member = c.DisplayMember;
            label.BindingContextChanged += (_, _) =>
            {
                label.Text = ResolveMember(label.BindingContext, member);
            };
            // 同步外层 BindingContext
            border.BindingContextChanged += (_, _) => label.BindingContext = border.BindingContext;
            Grid.SetColumn(label, col++);
            grid.Children.Add(label);
        }

        border.BindingContextChanged += (_, _) =>
        {
            var selected = Equals(border.BindingContext, SelectedItem);
            border.BackgroundColor = selected
                ? ThemeColors.Get("ListViewRowSelected")
                : Colors.Transparent;
        };

        return border;
    }

    private bool ShowsHorizontal() =>
        GridLinesVisibility is SharedGridLines.Horizontal or SharedGridLines.All;

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        var prop = item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return prop?.GetValue(item)?.ToString() ?? string.Empty;
    }
}
