using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Appearance;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>分段切换条（对标 SegBtn / SegBtnActive）。</summary>
public sealed class SegmentedControl : Border
{
    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(SegmentedControl), -1,
            BindingMode.TwoWay, propertyChanged: OnSelectedIndexChanged);

    public static readonly BindableProperty ItemsProperty =
        BindableProperty.Create(nameof(Items), typeof(ObservableCollection<SegmentedControlItem>), typeof(SegmentedControl),
            defaultValueCreator: _ => new ObservableCollection<SegmentedControlItem>(),
            propertyChanged: OnItemsChanged);

    private readonly HorizontalStackLayout _host = new() { Spacing = 0 };
    private ObservableCollection<SegmentedControlItem>? _hooked;

    public event EventHandler? SelectionChanged;

    public SegmentedControl()
    {
        StrokeThickness = 1;
        Padding = new Thickness(2);
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        Content = _host;
        Hook(Items);
        Loaded += (_, _) => ApplyChrome();
        FlyVisuals.TrackTheme(this, ApplyChrome);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public ObservableCollection<SegmentedControlItem> Items
    {
        get => (ObservableCollection<SegmentedControlItem>)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    private void ApplyChrome()
    {
        Stroke = ThemeColors.Get("ControlStroke", Colors.Gray);
        BackgroundColor = Colors.Transparent;
        Rebuild();
    }

    private void Hook(ObservableCollection<SegmentedControlItem>? items)
    {
        if (_hooked != null)
            _hooked.CollectionChanged -= OnCollectionChanged;
        _hooked = items;
        if (_hooked != null)
            _hooked.CollectionChanged += OnCollectionChanged;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        _host.Children.Clear();
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var index = i;
            item.Appearance = i == SelectedIndex ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
            item.HeightRequest = 32;
            item.MinimumWidthRequest = 56;
            item.Clicked -= ItemClicked;
            item.Clicked += ItemClicked;
            void ItemClicked(object? s, EventArgs e) => SelectedIndex = index;
            _host.Children.Add(item);
        }
    }

    private static void OnSelectedIndexChanged(BindableObject b, object o, object n)
    {
        if (b is not SegmentedControl control) return;
        control.Rebuild();
        control.SelectionChanged?.Invoke(control, EventArgs.Empty);
    }

    private static void OnItemsChanged(BindableObject b, object o, object n)
    {
        if (b is not SegmentedControl control) return;
        control.Hook(n as ObservableCollection<SegmentedControlItem>);
        control.Rebuild();
    }
}

/// <summary>分段项。</summary>
public sealed class SegmentedControlItem : Button
{
    public SegmentedControlItem()
    {
        Appearance = ControlAppearance.Secondary;
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12, 0);
        Margin = new Thickness(0);
        HeightRequest = 32;
        MinimumHeightRequest = 32;
        MinimumWidthRequest = 56;
    }
}
