using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class TabViewItemClosingEventArgs : EventArgs
{
    public TabViewItemClosingEventArgs(TabViewItem item) => TabItem = item;
    public TabViewItem TabItem { get; }
    public bool Cancel { get; set; }
}

public sealed class TabViewItemAddingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
    public object? Item { get; set; }
    public TabViewItem? TabItem { get; set; }
}

/// <summary>页签项：Header / Icon / IsClosable。</summary>
public class TabViewItem : ContentControl
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<TabViewItem, object?>(nameof(Header));
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<TabViewItem, object?>(nameof(Icon));
    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<TabViewItem, bool>(nameof(IsClosable), true);

    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsClosable { get => GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }
    public event EventHandler? CloseRequested;
    public void RequestClose()
    {
        if (IsClosable) CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>向日葵式 TabView：条带 + 圆角顶页签 + 内嵌关闭 + 新增，主题令牌 TabView*。</summary>
public class TabView : Border
{
    public static readonly StyledProperty<bool> CanAddTabsProperty =
        AvaloniaProperty.Register<TabView, bool>(nameof(CanAddTabs), true);
    public static readonly StyledProperty<bool> CanReorderTabsProperty =
        AvaloniaProperty.Register<TabView, bool>(nameof(CanReorderTabs), true);
    public static readonly StyledProperty<TabViewCloseButtonOverlayMode> CloseButtonOverlayModeProperty =
        AvaloniaProperty.Register<TabView, TabViewCloseButtonOverlayMode>(nameof(CloseButtonOverlayMode), TabViewCloseButtonOverlayMode.Auto);
    public static readonly StyledProperty<TabViewCloseButtonPosition> CloseButtonPositionProperty =
        AvaloniaProperty.Register<TabView, TabViewCloseButtonPosition>(nameof(CloseButtonPosition), TabViewCloseButtonPosition.Right);
    public static readonly StyledProperty<TabViewItem?> SelectedItemProperty =
        AvaloniaProperty.Register<TabView, TabViewItem?>(nameof(SelectedItem));

    private readonly Border _strip = new() { Height = 36 };
    private readonly StackPanel _tabsHost = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _addSeparator = new() { Width = 1, Height = 18, Margin = new Thickness(6, 0, 4, 4), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _addButton = new()
    {
        Width = 28,
        Height = 28,
        Margin = new Thickness(0, 0, 4, 4),
        CornerRadius = new CornerRadius(4),
        VerticalAlignment = VerticalAlignment.Bottom,
        Cursor = new Cursor(StandardCursorType.Hand)
    };
    private readonly ContentControl _contentHost = new();
    private readonly Dictionary<TabViewItem, TabChip> _chips = new();
    private readonly global::Avalonia.Controls.TextBlock _addGlyph = new()
    {
        Text = "+",
        FontSize = 16,
        FontWeight = FontWeight.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private bool _addHovered;

    public TabView()
    {
        _addButton.Child = _addGlyph;
        _addButton.PointerEntered += (_, _) => { _addHovered = true; ApplyAddChrome(); };
        _addButton.PointerExited += (_, _) => { _addHovered = false; ApplyAddChrome(); };
        _addButton.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_addButton).Properties.IsLeftButtonPressed)
            {
                AddTab();
                e.Handled = true;
            }
        };

        var stripInner = new DockPanel { Margin = new Thickness(8, 4, 8, 0) };
        var addRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom,
            Children = { _addSeparator, _addButton }
        };
        DockPanel.SetDock(addRow, Dock.Right);
        stripInner.Children.Add(addRow);
        stripInner.Children.Add(new ScrollViewer
        {
            Content = _tabsHost,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Bottom
        });
        _strip.Child = stripInner;

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*")
        };
        root.Children.Add(_strip);
        Grid.SetRow(_contentHost, 1);
        root.Children.Add(_contentHost);
        Child = root;

        Tabs.CollectionChanged += OnTabsChanged;
        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            ApplyChrome();
            RefreshAllChips();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
        ApplyChrome();
    }

    public ObservableCollection<TabViewItem> Tabs { get; } = new();
    public bool CanAddTabs { get => GetValue(CanAddTabsProperty); set => SetValue(CanAddTabsProperty, value); }
    public bool CanReorderTabs { get => GetValue(CanReorderTabsProperty); set => SetValue(CanReorderTabsProperty, value); }
    public TabViewCloseButtonOverlayMode CloseButtonOverlayMode
    {
        get => GetValue(CloseButtonOverlayModeProperty);
        set => SetValue(CloseButtonOverlayModeProperty, value);
    }
    public TabViewCloseButtonPosition CloseButtonPosition
    {
        get => GetValue(CloseButtonPositionProperty);
        set => SetValue(CloseButtonPositionProperty, value);
    }
    public TabViewItem? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public event EventHandler<TabViewItemClosingEventArgs>? TabClosing;
    public event EventHandler<TabViewItemAddingEventArgs>? TabAdding;

    public void AddTab(object? content = null, string? header = null)
    {
        if (!CanAddTabs) return;
        var args = new TabViewItemAddingEventArgs();
        TabAdding?.Invoke(this, args);
        if (args.Cancel) return;
        var item = args.TabItem
                   ?? args.Item as TabViewItem
                   ?? new TabViewItem
                   {
                       Header = header ?? $"Tab {Tabs.Count + 1}",
                       Content = content
                   };
        Tabs.Add(item);
        SelectedItem = item;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty)
            OnSelectedChanged();
        else if (change.Property == CanAddTabsProperty)
            ApplyChrome();
        else if (change.Property == CloseButtonOverlayModeProperty || change.Property == CloseButtonPositionProperty)
            RefreshAllChips();
    }

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme)
    {
        ApplyChrome();
        RefreshAllChips();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (var item in e.OldItems.OfType<TabViewItem>())
            {
                item.CloseRequested -= OnCloseRequested;
                if (_chips.Remove(item, out var chip))
                    _tabsHost.Children.Remove(chip);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (var item in e.NewItems.OfType<TabViewItem>())
            {
                item.CloseRequested += OnCloseRequested;
                var chip = new TabChip(item, this);
                _chips[item] = chip;
                _tabsHost.Children.Add(chip);
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _tabsHost.Children.Clear();
            _chips.Clear();
            foreach (var item in Tabs)
            {
                item.CloseRequested -= OnCloseRequested;
                item.CloseRequested += OnCloseRequested;
                var chip = new TabChip(item, this);
                _chips[item] = chip;
                _tabsHost.Children.Add(chip);
            }
        }

        if (SelectedItem is null || !Tabs.Contains(SelectedItem))
            SelectedItem = Tabs.FirstOrDefault();
        else
            OnSelectedChanged();
        ApplyChrome();
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        if (sender is not TabViewItem item) return;
        var args = new TabViewItemClosingEventArgs(item);
        TabClosing?.Invoke(this, args);
        if (args.Cancel) return;
        var index = Tabs.IndexOf(item);
        Tabs.Remove(item);
        if (ReferenceEquals(SelectedItem, item))
            SelectedItem = Tabs.Count == 0 ? null : Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
    }

    private void OnSelectedChanged()
    {
        _contentHost.Content = SelectedItem?.Content;
        RefreshAllChips();
    }

    private void ApplyChrome()
    {
        Background = Brush("TabViewContentBackgroundBrush") ?? Brush("BackgroundBrush") ?? Brushes.White;
        _strip.Background = Brush("TabViewStripBackgroundBrush") ?? Brush("FillSecondaryBrush") ?? Brushes.LightGray;
        _contentHost.Background = Brush("TabViewContentBackgroundBrush") ?? Brush("BackgroundBrush") ?? Brushes.White;
        _addSeparator.Background = Brush("TabViewSeparatorBrush") ?? Brush("StrokeSecondaryBrush") ?? Brushes.Gray;
        _addSeparator.IsVisible = CanAddTabs;
        _addButton.IsVisible = CanAddTabs;
        ApplyAddChrome();
    }

    private void ApplyAddChrome()
    {
        _addButton.Background = _addHovered
            ? Brush("TabViewChromeHoverBrush") ?? Brush("ControlFillHoverBrush") ?? Brushes.Transparent
            : Brushes.Transparent;
        _addGlyph.Foreground = Brush("TabViewIconBrush") ?? Brush("TextSecondaryBrush") ?? Brushes.Gray;
    }

    private void RefreshAllChips()
    {
        foreach (var chip in _chips.Values)
            chip.Refresh();
    }

    internal void Select(TabViewItem item) => SelectedItem = item;

    private IBrush? Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }

    private sealed class TabChip : Border
    {
        private readonly TabViewItem _item;
        private readonly TabView _owner;
        private readonly global::Avalonia.Controls.TextBlock _header = new()
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        private readonly ContentControl _iconHost = new() { Margin = new Thickness(0, 0, 8, 0), IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _close = new()
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(3),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center
        };
        private readonly global::Avalonia.Controls.TextBlock _closeGlyph = new()
        {
            Text = "×",
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        private readonly DockPanel _row = new();
        private readonly StackPanel _content = new()
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        private bool _hovered;
        private bool _closeHovered;

        public TabChip(TabViewItem item, TabView owner)
        {
            _item = item;
            _owner = owner;
            Height = 28;
            MinWidth = 120;
            Margin = new Thickness(0, 0, 4, 0);
            Padding = new Thickness(10, 0, 6, 0);
            CornerRadius = new CornerRadius(6, 6, 0, 0);
            VerticalAlignment = VerticalAlignment.Bottom;
            Cursor = new Cursor(StandardCursorType.Hand);

            _close.Child = _closeGlyph;
            _close.PointerEntered += (_, _) => { _closeHovered = true; Refresh(); };
            _close.PointerExited += (_, _) => { _closeHovered = false; Refresh(); };
            _close.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(_close).Properties.IsLeftButtonPressed)
                {
                    _item.RequestClose();
                    e.Handled = true;
                }
            };

            _content.Children.Add(_iconHost);
            _content.Children.Add(_header);
            _row.Children.Add(_close);
            _row.Children.Add(_content);
            Child = _row;

            PointerEntered += (_, _) => { _hovered = true; Refresh(); };
            PointerExited += (_, _) => { _hovered = false; Refresh(); };
            PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if (_close.IsPointerOver) return;
                _owner.Select(_item);
                e.Handled = true;
            };

            item.PropertyChanged += (_, e) =>
            {
                if (e.Property == TabViewItem.HeaderProperty || e.Property == TabViewItem.IconProperty ||
                    e.Property == TabViewItem.IsClosableProperty)
                    Refresh();
            };
            Refresh();
        }

        public void Refresh()
        {
            var selected = ReferenceEquals(_owner.SelectedItem, _item);
            Background = selected
                ? _owner.Brush("TabViewItemActiveBrush") ?? _owner.Brush("CardBackgroundBrush") ?? Brushes.White
                : _hovered
                    ? _owner.Brush("TabViewItemHoverBrush") ?? _owner.Brush("ControlFillHoverBrush") ?? Brushes.LightGray
                    : _owner.Brush("TabViewItemInactiveBrush") ?? _owner.Brush("LayerAltBrush") ?? Brushes.WhiteSmoke;

            _header.Text = _item.Header?.ToString() ?? string.Empty;
            _header.Foreground = _owner.Brush("TabViewHeaderForegroundBrush") ?? _owner.Brush("TextPrimaryBrush") ?? Brushes.Black;

            _iconHost.Content = _item.Icon;
            _iconHost.IsVisible = _item.Icon is not null;

            var showClose = _item.IsClosable && _owner.CloseButtonOverlayMode switch
            {
                TabViewCloseButtonOverlayMode.OnPointerOver => selected || _hovered,
                _ => true
            };
            _close.IsVisible = showClose;
            if (_owner.CloseButtonPosition == TabViewCloseButtonPosition.Left)
            {
                DockPanel.SetDock(_close, Dock.Left);
                _close.Margin = new Thickness(0, 0, 8, 0);
            }
            else
            {
                DockPanel.SetDock(_close, Dock.Right);
                _close.Margin = new Thickness(8, 0, 0, 0);
            }

            _close.Background = _closeHovered
                ? _owner.Brush("TabViewCloseHoverBrush") ?? _owner.Brush("ControlFillPressedBrush") ?? Brushes.Transparent
                : Brushes.Transparent;
            _closeGlyph.Foreground = _closeHovered
                ? _owner.Brush("TabViewHeaderForegroundBrush") ?? _owner.Brush("TextPrimaryBrush") ?? Brushes.Black
                : _owner.Brush("TabViewIconBrush") ?? _owner.Brush("TextSecondaryBrush") ?? Brushes.Gray;
        }
    }
}
