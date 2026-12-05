using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>主壳侧栏（对标 Desktop RadioButton.nav）。</summary>
public class SideNav : Border
{
    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SideNav, int>(nameof(SelectedIndex), -1);

    public static readonly StyledProperty<SideNavItem?> SelectedItemProperty =
        AvaloniaProperty.Register<SideNav, SideNavItem?>(nameof(SelectedItem));

    private readonly StackPanel _host = new();

    public SideNav()
    {
        Width = 168;
        Padding = new Thickness(0, 16, 0, 12);
        BorderThickness = new Thickness(0, 0, 1, 0);
        Child = new ScrollViewer
        {
            Content = _host,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Items.CollectionChanged += OnItemsChanged;
        FlyTheme.Track(this, ApplyChrome);
        ApplyChrome();
    }

    public ObservableCollection<SideNavItem> Items { get; } = new();

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public SideNavItem? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public event EventHandler? SelectionChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIndexProperty || change.Property == SelectedItemProperty)
            SyncSelection(change.Property == SelectedItemProperty);
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _host.Children.Clear();
        foreach (var item in Items)
        {
            item.Owner = this;
            _host.Children.Add(item);
        }
        SyncSelection(false);
    }

    internal void Select(SideNavItem item)
    {
        var index = Items.IndexOf(item);
        if (index >= 0)
            SelectedIndex = index;
    }

    private void SyncSelection(bool fromItem)
    {
        if (fromItem && SelectedItem is not null)
        {
            var index = Items.IndexOf(SelectedItem);
            if (SelectedIndex != index)
                SelectedIndex = index;
        }

        SideNavItem? selected = null;
        for (var i = 0; i < Items.Count; i++)
        {
            var on = i == SelectedIndex;
            Items[i].IsSelected = on;
            if (on) selected = Items[i];
        }
        if (!ReferenceEquals(SelectedItem, selected))
            SetCurrentValue(SelectedItemProperty, selected);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyChrome()
    {
        Background = Brush("PaneBg") ?? Brush("LayerBrush") ?? Brushes.White;
        BorderBrush = Brush("Line") ?? Brush("StrokeSecondaryBrush") ?? Brushes.Gray;
    }

    private IBrush? Brush(string key) =>
        Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}

public class SideNavItem : Border
{
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<SideNavItem, object?>(nameof(Icon));

    public static readonly StyledProperty<string> HeaderProperty =
        AvaloniaProperty.Register<SideNavItem, string>(nameof(Header), string.Empty);

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<SideNavItem, bool>(nameof(IsSelected));

    private readonly ContentControl _iconHost = new() { Width = 22, Height = 22 };
    private readonly TextBlock _label = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private bool _hovered;

    public SideNavItem()
    {
        Height = 40;
        Margin = new Thickness(8, 2);
        Padding = new Thickness(12, 0);
        CornerRadius = new CornerRadius(8);
        Cursor = new Cursor(StandardCursorType.Hand);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_iconHost);
        row.Children.Add(_label);
        Child = row;
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                Owner?.Select(this);
                e.Handled = true;
            }
        };
        PointerEntered += (_, _) => { _hovered = true; Refresh(); };
        PointerExited += (_, _) => { _hovered = false; Refresh(); };
        FlyTheme.Track(this, Refresh);
        Refresh();
    }

    internal SideNav? Owner { get; set; }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconProperty || change.Property == HeaderProperty || change.Property == IsSelectedProperty)
            Refresh();
    }

    private void Refresh()
    {
        _iconHost.Content = Icon;
        _iconHost.IsVisible = Icon is not null;
        _label.Text = Header;
        var soft = Brush("BlueSoft") ?? Brush("AccentLightBrush") ?? Brushes.LightBlue;
        var accent = Brush("Blue") ?? Brush("AccentBrush") ?? Brushes.DodgerBlue;
        var text = Brush("Text") ?? Brush("TextPrimaryBrush") ?? Brushes.Black;
        // checked+hover 仍 BlueSoft（Desktop 规则）
        Background = IsSelected || _hovered ? soft : Brushes.Transparent;
        _label.Foreground = IsSelected ? accent : text;
    }

    private IBrush? Brush(string key) =>
        Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}
