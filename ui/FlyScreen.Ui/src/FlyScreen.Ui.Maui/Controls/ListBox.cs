using System.Collections;
using FlyScreen.Ui.Controls;
using Microsoft.Maui.Controls.Shapes;
using SharedListBoxSize = FlyScreen.Ui.Controls.ListBoxSize;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// MAUI 列表框。HandyControl 式卡片项 + 主题色板（悬停 / 选中不重建模板）。
/// </summary>
public class ListBox : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(ListBox),
            propertyChanged: OnItemsChanged);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(ListBox),
            defaultBindingMode: BindingMode.TwoWay, propertyChanged: OnSelectedChanged);

    public static readonly BindableProperty SelectedItemsSourceProperty =
        BindableProperty.Create(nameof(SelectedItemsSource), typeof(IList), typeof(ListBox),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly BindableProperty SelectionModeProperty =
        BindableProperty.Create(nameof(SelectionMode), typeof(SelectionMode), typeof(ListBox),
            SelectionMode.Single, propertyChanged: OnItemsChanged);

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(SharedListBoxSize), typeof(ListBox),
            SharedListBoxSize.Default, propertyChanged: OnStructureChanged);

    public static readonly BindableProperty ItemCornerRadiusProperty =
        BindableProperty.Create(nameof(ItemCornerRadius), typeof(double), typeof(ListBox), 4d,
            propertyChanged: OnStructureChanged);

    private readonly CollectionView _list = new();
    private readonly List<WeakReference<Border>> _rows = new();
    private bool _syncing;
    private bool _templateReady;

    public ListBox()
    {
        StrokeThickness = 1;
        Padding = new Thickness(2, 2, 2, 0);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        Content = _list;
        _list.SelectionChanged += OnCollectionSelectionChanged;
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            RefreshAllRows();
        };
        ApplyChrome();
        EnsureTemplate();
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

    public IList? SelectedItemsSource
    {
        get => (IList?)GetValue(SelectedItemsSourceProperty);
        set => SetValue(SelectedItemsSourceProperty, value);
    }

    public SelectionMode SelectionMode
    {
        get => (SelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public SharedListBoxSize Size
    {
        get => (SharedListBoxSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double ItemCornerRadius
    {
        get => (double)GetValue(ItemCornerRadiusProperty);
        set => SetValue(ItemCornerRadiusProperty, value);
    }

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray);
        BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
    }

    private static void OnItemsChanged(BindableObject b, object o, object n)
    {
        if (b is not ListBox list) return;
        list._list.ItemsSource = list.ItemsSource;
        list._list.SelectionMode = list.SelectionMode;
        list.EnsureTemplate();
    }

    private static void OnStructureChanged(BindableObject b, object o, object n)
    {
        if (b is not ListBox list) return;
        list._templateReady = false;
        list.EnsureTemplate();
        list._list.ItemsSource = list.ItemsSource;
    }

    private static void OnSelectedChanged(BindableObject b, object o, object n)
    {
        if (b is not ListBox { _syncing: false } list) return;
        list._syncing = true;
        list._list.SelectedItem = n;
        list._syncing = false;
        list.RefreshAllRows();
    }

    private void OnCollectionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SelectedItem = _list.SelectedItem;
        SelectedItemsSource = _list.SelectedItems?.Cast<object>().ToArray();
        _syncing = false;
        // 只刷新行色，禁止 RebuildTemplate（会导致闪烁）
        RefreshAllRows();
    }

    private void EnsureTemplate()
    {
        if (_templateReady) return;
        _templateReady = true;

        var minHeight = Size == SharedListBoxSize.Small ? 24 : 32;
        var pad = Size == SharedListBoxSize.Small ? new Thickness(6, 0) : new Thickness(10, 0);
        var radius = ItemCornerRadius;

        _list.ItemTemplate = new DataTemplate(() =>
        {
            var border = new Border
            {
                Padding = pad,
                Margin = new Thickness(0, 0, 0, 2),
                MinimumHeightRequest = minHeight,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(radius) }
            };
            var label = new Label
            {
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            label.SetBinding(Label.TextProperty, ".");
            border.Content = label;

            border.BindingContextChanged += (_, _) =>
            {
                TrackRow(border);
                ApplyRow(border, label);
            };
            ListRowChrome.WireHover(border, () => ApplyRow(border, label));
            return border;
        });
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
            if (!weak.TryGetTarget(out var border)) continue;
            if (border.Content is Label label)
                ApplyRow(border, label);
        }
    }

    private void ApplyRow(Border border, Label label)
    {
        var selected = IsSelected(border.BindingContext);
        var hovered = ListRowChrome.GetIsHovered(border);
        border.BackgroundColor = ListRowChrome.Background(selected, hovered, selectionActive: true);
        label.TextColor = ListRowChrome.Foreground(selected);
    }

    private bool IsSelected(object? item) =>
        Equals(item, SelectedItem)
        || (SelectedItemsSource?.Cast<object>().Contains(item) ?? false);
}
