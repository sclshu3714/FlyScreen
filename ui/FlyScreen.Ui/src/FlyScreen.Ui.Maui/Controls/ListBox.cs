using System.Collections;
using FlyScreen.Ui.Controls;
using Microsoft.Maui.Controls.Shapes;
using SharedListBoxSize = FlyScreen.Ui.Controls.ListBoxSize;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// MAUI 列表框。HandyControl 式卡片项 + 主题色板。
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
            SharedListBoxSize.Default, propertyChanged: OnItemsChanged);

    public static readonly BindableProperty ItemCornerRadiusProperty =
        BindableProperty.Create(nameof(ItemCornerRadius), typeof(double), typeof(ListBox), 4d);

    private readonly CollectionView _list = new();
    private bool _syncing;

    public ListBox()
    {
        StrokeThickness = 1;
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("CardBackground");
        Padding = new Thickness(2, 2, 2, 0);
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) };
        Content = _list;

        _list.SelectionChanged += OnCollectionSelectionChanged;
        ThemeService.Changed += (_, _) => ApplyChrome();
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
        Stroke = ThemeColors.Get("StrokePrimary");
        BackgroundColor = ThemeColors.Get("CardBackground");
        RebuildTemplate();
    }

    private static void OnItemsChanged(BindableObject b, object o, object n)
    {
        if (b is ListBox list)
        {
            list._list.ItemsSource = list.ItemsSource;
            list._list.SelectionMode = list.SelectionMode;
            list.RebuildTemplate();
        }
    }

    private static void OnSelectedChanged(BindableObject b, object o, object n)
    {
        if (b is ListBox { _syncing: false } list)
        {
            list._syncing = true;
            list._list.SelectedItem = n;
            list._syncing = false;
        }
    }

    private void OnCollectionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SelectedItem = _list.SelectedItem;
        SelectedItemsSource = _list.SelectedItems?.Cast<object>().ToArray();
        _syncing = false;
        RebuildTemplate();
    }

    private void RebuildTemplate()
    {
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

            border.BindingContextChanged += (_, _) => UpdateItemChrome(border, label);
            return border;
        });

        // 选中态变化后刷新可见项
        if (_list.ItemsSource is not null)
            _list.ItemsSource = ItemsSource;
    }

    private void UpdateItemChrome(Border border, Label label)
    {
        var selected = Equals(border.BindingContext, SelectedItem)
                       || (SelectedItemsSource?.Cast<object>().Contains(border.BindingContext) ?? false);
        if (selected)
        {
            border.BackgroundColor = ThemeColors.Get("Accent");
            label.TextColor = ThemeColors.Get("TextOnAccent", Colors.White);
        }
        else
        {
            border.BackgroundColor = ThemeColors.Get("CardBackground");
            label.TextColor = ThemeColors.Get("TextPrimary");
        }
    }
}
