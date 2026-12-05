using System.Collections.Specialized;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>分段切换条（对标 SegBtn / SegBtnActive）。</summary>
public sealed class SegmentedControl : Border
{
    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SegmentedControl, int>(nameof(SelectedIndex), -1);

    public static readonly DirectProperty<SegmentedControl, AvaloniaList<SegmentedControlItem>> ItemsProperty =
        AvaloniaProperty.RegisterDirect<SegmentedControl, AvaloniaList<SegmentedControlItem>>(
            nameof(Items), o => o.Items, (o, v) => o.Items = v);

    private readonly StackPanel _host = new() { Orientation = Orientation.Horizontal, Spacing = 0 };
    private AvaloniaList<SegmentedControlItem> _items = new();

    public event EventHandler? SelectionChanged;

    public SegmentedControl()
    {
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(2);
        Child = _host;
        _items.CollectionChanged += (_, _) => Rebuild();
        AttachedToVisualTree += (_, _) =>
        {
            BorderBrush = Resource("ControlStrokeBrush", Brushes.Gray);
            Rebuild();
        };
        FlyTheme.Track(this, () =>
        {
            BorderBrush = Resource("ControlStrokeBrush", Brushes.Gray);
            Rebuild();
        });
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public AvaloniaList<SegmentedControlItem> Items
    {
        get => _items;
        set
        {
            if (ReferenceEquals(_items, value)) return;
            _items.CollectionChanged -= OnItemsChanged;
            _items = value ?? new AvaloniaList<SegmentedControlItem>();
            _items.CollectionChanged += OnItemsChanged;
            RaisePropertyChanged(ItemsProperty, _items, _items);
            Rebuild();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIndexProperty)
        {
            Rebuild();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        _host.Children.Clear();
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var index = i;
            item.Appearance = i == SelectedIndex ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
            item.Height = 32;
            item.MinWidth = 56;
            item.Click -= ItemClick;
            item.Click += ItemClick;
            void ItemClick(object? s, RoutedEventArgs e) => SelectedIndex = index;
            _host.Children.Add(item);
        }
    }

    private IBrush Resource(string key, IBrush fallback)
        => this.TryGetResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback;
}

/// <summary>分段项。</summary>
public sealed class SegmentedControlItem : Button
{
    public SegmentedControlItem()
    {
        Appearance = ControlAppearance.Secondary;
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12, 0);
        Height = 32;
        MinHeight = 32;
        MinWidth = 56;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
    }
}
