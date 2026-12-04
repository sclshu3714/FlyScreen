using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum DataGridColumnKind
{
    Text,
    CheckBox
}

public class DataGridColumnDef
{
    public string Header { get; set; } = string.Empty;
    public string Binding { get; set; } = string.Empty;
    public double Width { get; set; } = 100;
    public DataGridColumnKind Kind { get; set; } = DataGridColumnKind.Text;
}

/// <summary>Avalonia DataGrid（自研）：表头区分 + 行分割线 + 行号 + 主题悬停。</summary>
public class DataGrid : Border
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<DataGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<bool> ShowRowNumberProperty =
        AvaloniaProperty.Register<DataGrid, bool>(nameof(ShowRowNumber));

    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal, MinHeight = 32 };
    private readonly Border _headerBorder = new();
    private readonly ItemsControl _list = new();
    private readonly ObservableCollection<DataGridColumnDef> _columns = new();
    private readonly List<WeakReference<Border>> _rows = new();

    public DataGrid()
    {
        _headerBorder.Child = _header;
        var root = new DockPanel();
        DockPanel.SetDock(_headerBorder, Dock.Top);
        root.Children.Add(_headerBorder);
        root.Children.Add(new ScrollViewer
        {
            Content = _list,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });
        Child = root;

        _columns.CollectionChanged += (_, _) => Rebuild();
        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            ApplyChrome();
            Rebuild();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public bool ShowRowNumber
    {
        get => GetValue(ShowRowNumberProperty);
        set => SetValue(ShowRowNumberProperty, value);
    }

    public ObservableCollection<DataGridColumnDef> Columns => _columns;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty || change.Property == ShowRowNumberProperty)
            Rebuild();
    }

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
        _rows.Clear();
        var fg = Brush("ListViewHeaderForegroundBrush");
        if (ShowRowNumber)
        {
            _header.Children.Add(new TextBlock
            {
                Text = "#",
                Width = 40,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0),
                Foreground = fg
            });
        }

        foreach (var c in _columns)
        {
            _header.Children.Add(new TextBlock
            {
                Text = c.Header,
                Width = c.Width,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                Foreground = fg
            });
        }

        var columns = _columns.ToList();
        var showNum = ShowRowNumber;
        var items = Materialize(ItemsSource);
        _list.ItemsSource = items;
        _list.ItemTemplate = new FuncDataTemplate<object>((item, _) =>
        {
            var row = new Border
            {
                BorderBrush = ListRowChrome.GridLine(this),
                BorderThickness = new Thickness(0, 0, 0, 1),
                MinHeight = 44
            };
            _rows.Add(new WeakReference<Border>(row));

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            if (showNum)
            {
                var idx = items.IndexOf(item) + 1;
                line.Children.Add(new TextBlock
                {
                    Text = idx.ToString(),
                    Width = 40,
                    Margin = new Thickness(8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ListRowChrome.Foreground(this, selected: false)
                });
            }

            foreach (var c in columns)
            {
                if (c.Kind == DataGridColumnKind.CheckBox)
                {
                    line.Children.Add(new CheckBox
                    {
                        IsChecked = ResolveBool(item, c.Binding),
                        IsEnabled = false,
                        Width = c.Width,
                        Margin = new Thickness(12, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    line.Children.Add(new TextBlock
                    {
                        Text = ResolveMember(item, c.Binding),
                        Width = c.Width,
                        Margin = new Thickness(12, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Foreground = ListRowChrome.Foreground(this, selected: false)
                    });
                }
            }

            row.Child = line;
            ListRowChrome.WireHover(row, () => ApplyRowChrome(row));
            ApplyRowChrome(row);
            return row;
        }, true);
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

    private static List<object?> Materialize(IEnumerable? source)
    {
        var list = new List<object?>();
        if (source is null) return list;
        foreach (var item in source) list.Add(item);
        return list;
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
        return item.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)
            ?.GetValue(item) is true;
    }

    private IBrush Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return Brushes.Gray;
    }
}
