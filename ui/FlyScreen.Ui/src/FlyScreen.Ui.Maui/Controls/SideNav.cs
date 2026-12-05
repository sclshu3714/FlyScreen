using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>主壳侧栏（对标 SideNavBtn*）。选中用 AccentLight，不改图标色。</summary>
public class SideNav : Border
{
    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(SideNav), -1,
            BindingMode.TwoWay, propertyChanged: (b, _, _) => ((SideNav)b).OnSelectionChanged());

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(SideNavItem), typeof(SideNav), null,
            BindingMode.TwoWay, propertyChanged: (b, _, n) =>
            {
                var nav = (SideNav)b;
                var index = n is SideNavItem item ? nav.Items.IndexOf(item) : -1;
                if (nav.SelectedIndex != index)
                    nav.SelectedIndex = index;
            });

    private readonly VerticalStackLayout _host = new();

    public SideNav()
    {
        StrokeThickness = 0;
        WidthRequest = 168;
        Padding = new Thickness(0, 16, 0, 12);
        Content = new ScrollView { Content = _host, Orientation = ScrollOrientation.Vertical };
        Items.CollectionChanged += OnItemsChanged;
        FlyVisuals.TrackTheme(this, ApplyChrome);
        ApplyChrome();
    }

    public ObservableCollection<SideNavItem> Items { get; } = new();

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public SideNavItem? SelectedItem
    {
        get => (SideNavItem?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public event EventHandler? SelectionChanged;

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _host.Children.Clear();
        foreach (var item in Items)
        {
            item.Owner = this;
            _host.Children.Add(item);
        }
        OnSelectionChanged();
    }

    internal void Select(SideNavItem item)
    {
        var index = Items.IndexOf(item);
        if (index >= 0)
            SelectedIndex = index;
    }

    private void OnSelectionChanged()
    {
        SideNavItem? selected = null;
        for (var i = 0; i < Items.Count; i++)
        {
            var on = i == SelectedIndex;
            Items[i].IsSelected = on;
            if (on) selected = Items[i];
        }
        if (!ReferenceEquals(SelectedItem, selected))
            SetValue(SelectedItemProperty, selected);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyChrome()
    {
        BackgroundColor = ThemeColors.Get("PaneBg", ThemeColors.Get("Layer", Colors.White));
        Stroke = ThemeColors.Get("Line", ThemeColors.Get("StrokeSecondary", Colors.LightGray));
        StrokeThickness = 1;
        // 仅右边线：用父级布局实现时可由宿主裁；此处整体描边近似
    }
}

public class SideNavItem : Border
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(View), typeof(SideNavItem), propertyChanged: OnVisual);

    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(string), typeof(SideNavItem), "", propertyChanged: OnVisual);

    public static readonly BindableProperty IsSelectedProperty =
        BindableProperty.Create(nameof(IsSelected), typeof(bool), typeof(SideNavItem), false, propertyChanged: OnVisual);

    private readonly Grid _hit = new() { HeightRequest = 40 };
    private readonly ContentView _iconHost = new() { WidthRequest = 22, HeightRequest = 22 };
    private readonly Label _label = new() { FontSize = 13, VerticalOptions = LayoutOptions.Center };
    private readonly HorizontalStackLayout _content = new() { Spacing = 10, VerticalOptions = LayoutOptions.Center };

    public SideNavItem()
    {
        StrokeThickness = 0;
        Margin = new Thickness(8, 2);
        Padding = new Thickness(12, 0);
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 };
        HeightRequest = 40;
        _content.Children.Add(_iconHost);
        _content.Children.Add(_label);
        _hit.Children.Add(_content);
        Content = _hit;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Owner?.Select(this);
        GestureRecognizers.Add(tap);
        FlyVisuals.TrackTheme(this, Refresh);
        Refresh();
    }

    internal SideNav? Owner { get; set; }

    public View? Icon
    {
        get => (View?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    private static void OnVisual(BindableObject b, object o, object n) => ((SideNavItem)b).Refresh();

    private void Refresh()
    {
        _iconHost.Content = Icon;
        _iconHost.IsVisible = Icon is not null;
        _label.Text = Header;
        BackgroundColor = IsSelected
            ? ThemeColors.Get("BlueSoft", ThemeColors.Get("AccentLight", Color.FromArgb("#DBEAFE")))
            : Colors.Transparent;
        _label.TextColor = IsSelected
            ? ThemeColors.Get("Blue", ThemeColors.Get("Accent", Colors.DodgerBlue))
            : ThemeColors.Get("Text", ThemeColors.Get("TextPrimary", Colors.Black));
    }
}
