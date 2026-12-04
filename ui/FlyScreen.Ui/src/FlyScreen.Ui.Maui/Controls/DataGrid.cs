using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public enum DataGridColumnKind
{
    Text,
    CheckBox
}

public class DataGridColumn
{
    public string Header { get; set; } = string.Empty;
    public string Binding { get; set; } = string.Empty;
    public double Width { get; set; } = 100;
    public DataGridColumnKind Kind { get; set; } = DataGridColumnKind.Text;
}

/// <summary>MAUI DataGrid：表头区分 + 行分割线 + 可选行号。</summary>
public class DataGrid : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(DataGrid),
            propertyChanged: (_, _, _) => { });

    public static readonly BindableProperty ShowRowNumberProperty =
        BindableProperty.Create(nameof(ShowRowNumber), typeof(bool), typeof(DataGrid), false);

    private readonly Grid _header = new();
    private readonly Border _headerHost = new() { StrokeThickness = 0 };
    private readonly CollectionView _list = new();
    private readonly ObservableCollection<DataGridColumn> _columns = new();
    private readonly List<WeakReference<Border>> _rows = new();

    public DataGrid()
    {
        StrokeThickness = 1;
        Padding = new Thickness(6);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        _headerHost.Content = _header;
        var root = new VerticalStackLayout { Spacing = 0 };
        root.Children.Add(_headerHost);
        root.Children.Add(_list);
        Content = root;

        _columns.CollectionChanged += (_, _) => Rebuild();
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            // 仅刷新表头色；行色靠模板内主题令牌 + 悬停回调，避免整表闪烁
            RebuildHeaderOnly();
            RefreshVisibleRows();
        };
        ApplyChrome();
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set
        {
            SetValue(ItemsSourceProperty, value);
            Rebuild();
        }
    }

    public bool ShowRowNumber
    {
        get => (bool)GetValue(ShowRowNumberProperty);
        set
        {
            SetValue(ShowRowNumberProperty, value);
            Rebuild();
        }
    }

    public ObservableCollection<DataGridColumn> Columns => _columns;

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray);
        BackgroundColor = ThemeColors.Get("FillSecondary", ThemeColors.Get("CardBackground", Colors.White));
        _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground", ThemeColors.Get("Layer", Colors.White));
        _headerHost.Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray));
        _headerHost.StrokeThickness = 1;
    }

    private void RebuildHeaderOnly()
    {
        foreach (var child in _header.Children.OfType<Label>())
            child.TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary", Colors.Black));
    }

    private void Rebuild()
    {
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        var col = 0;
        if (ShowRowNumber)
        {
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            var num = HeaderLabel("#", 40);
            Grid.SetColumn(num, col++);
            _header.Children.Add(num);
        }

        foreach (var c in _columns)
        {
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            var label = HeaderLabel(c.Header, c.Width);
            Grid.SetColumn(label, col++);
            _header.Children.Add(label);
        }

        var columns = _columns.ToList();
        var showNum = ShowRowNumber;
        _list.ItemTemplate = new DataTemplate(() => BuildRow(columns, showNum));
        _list.ItemsSource = ItemsSource;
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
        foreach (var label in layout.Children.OfType<Label>())
            label.TextColor = ListRowChrome.Foreground(selected: false);
    }

    private static Label HeaderLabel(string text, double width) => new()
    {
        Text = text,
        WidthRequest = width,
        FontAttributes = FontAttributes.Bold,
        FontSize = 12,
        TextColor = ThemeColors.Get("ListViewHeaderForeground", ThemeColors.Get("TextPrimary")),
        Padding = new Thickness(12, 8),
        VerticalTextAlignment = TextAlignment.Center
    };

    private View BuildRow(IReadOnlyList<DataGridColumn> columns, bool showNum)
    {
        var grid = new Grid();
        var border = new Border
        {
            Stroke = ThemeColors.Get("ListViewGridLine", ThemeColors.Get("StrokeSecondary", Colors.LightGray)),
            StrokeThickness = 1,
            MinimumHeightRequest = 44,
            Padding = new Thickness(0),
            Content = grid
        };
        border.BindingContextChanged += (_, _) =>
        {
            _rows.RemoveAll(w => !w.TryGetTarget(out _));
            if (!_rows.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, border)))
                _rows.Add(new WeakReference<Border>(border));
            ApplyRowChrome(border);
        };
        ListRowChrome.WireHover(border, () => ApplyRowChrome(border));
        ApplyRowChrome(border);

        var col = 0;
        if (showNum)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            var idx = new Label
            {
                Padding = new Thickness(8, 0),
                VerticalTextAlignment = TextAlignment.Center,
                TextColor = ThemeColors.Get("TextSecondary", ThemeColors.Get("TextPrimary"))
            };
            border.BindingContextChanged += (_, _) =>
            {
                if (ItemsSource is IEnumerable list)
                {
                    var i = 0;
                    foreach (var item in list)
                    {
                        if (Equals(item, border.BindingContext))
                        {
                            idx.Text = (i + 1).ToString();
                            break;
                        }
                        i++;
                    }
                }
            };
            Grid.SetColumn(idx, col++);
            grid.Children.Add(idx);
        }

        foreach (var c in columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            View cell;
            if (c.Kind == DataGridColumnKind.CheckBox)
            {
                var chk = new CheckBox { IsEnabled = false, VerticalOptions = LayoutOptions.Center };
                var path = c.Binding;
                border.BindingContextChanged += (_, _) =>
                {
                    chk.BindingContext = border.BindingContext;
                    chk.IsChecked = ResolveBool(border.BindingContext, path);
                };
                cell = chk;
            }
            else
            {
                var label = new Label
                {
                    Padding = new Thickness(12, 8),
                    VerticalTextAlignment = TextAlignment.Center,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    TextColor = ThemeColors.Get("TextPrimary")
                };
                var path = c.Binding;
                border.BindingContextChanged += (_, _) =>
                    label.Text = ResolveMember(border.BindingContext, path);
                cell = label;
            }
            Grid.SetColumn(cell, col++);
            grid.Children.Add(cell);
        }

        return border;
    }

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        return item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)
            ?.GetValue(item)?.ToString() ?? string.Empty;
    }

    private static bool ResolveBool(object? item, string? member)
    {
        if (item is null || string.IsNullOrEmpty(member)) return false;
        var v = item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)
            ?.GetValue(item);
        return v is true;
    }
}
