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
            Rebuild();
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
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("FillSecondary");
        _headerHost.BackgroundColor = ThemeColors.Get("ListViewHeaderBackground");
        _headerHost.Stroke = ThemeColors.Get("ListViewGridLine");
        _headerHost.StrokeThickness = 1;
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
            Stroke = ThemeColors.Get("ListViewGridLine"),
            StrokeThickness = 1,
            MinimumHeightRequest = 44,
            Padding = new Thickness(0),
            BackgroundColor = ThemeColors.Get("CardBackground"),
            Content = grid
        };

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
