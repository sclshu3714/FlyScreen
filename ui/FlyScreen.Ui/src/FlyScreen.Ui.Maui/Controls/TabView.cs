using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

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

/// <summary>页签项：Header / Icon / IsClosable，内容走 Content。</summary>
public class TabViewItem : ContentView
{
    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(object), typeof(TabViewItem));
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(TabViewItem));
    public static readonly BindableProperty IsClosableProperty =
        BindableProperty.Create(nameof(IsClosable), typeof(bool), typeof(TabViewItem), true);

    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsClosable { get => (bool)GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }
    public event EventHandler? CloseRequested;
    public void RequestClose()
    {
        if (IsClosable) CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// 向日葵式 TabView：条带 + 圆角顶页签 + 内嵌关闭 + 新增，主题令牌 TabView*。
/// </summary>
public class TabView : Border
{
    public static readonly BindableProperty CanAddTabsProperty =
        BindableProperty.Create(nameof(CanAddTabs), typeof(bool), typeof(TabView), true,
            propertyChanged: (b, _, _) => ((TabView)b).ApplyChrome());
    public static readonly BindableProperty CanReorderTabsProperty =
        BindableProperty.Create(nameof(CanReorderTabs), typeof(bool), typeof(TabView), true);
    public static readonly BindableProperty CloseButtonOverlayModeProperty =
        BindableProperty.Create(nameof(CloseButtonOverlayMode), typeof(TabViewCloseButtonOverlayMode), typeof(TabView),
            TabViewCloseButtonOverlayMode.Auto,
            propertyChanged: (b, _, _) => ((TabView)b).RefreshAllChips());
    public static readonly BindableProperty CloseButtonPositionProperty =
        BindableProperty.Create(nameof(CloseButtonPosition), typeof(TabViewCloseButtonPosition), typeof(TabView),
            TabViewCloseButtonPosition.Right,
            propertyChanged: (b, _, _) => ((TabView)b).RefreshAllChips());
    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(TabViewItem), typeof(TabView),
            defaultBindingMode: BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((TabView)b).OnSelectedChanged());

    private readonly Border _strip = new() { StrokeThickness = 0, HeightRequest = 36 };
    private readonly HorizontalStackLayout _tabsHost = new() { Spacing = 0, VerticalOptions = LayoutOptions.End };
    private readonly BoxView _addSeparator = new() { WidthRequest = 1, HeightRequest = 18, Margin = new Thickness(6, 0, 4, 4), VerticalOptions = LayoutOptions.End };
    private readonly Border _addButton = new()
    {
        WidthRequest = 28,
        HeightRequest = 28,
        StrokeThickness = 0,
        Margin = new Thickness(0, 0, 4, 4),
        VerticalOptions = LayoutOptions.End,
        StrokeShape = new RoundRectangle { CornerRadius = 4 }
    };
    private readonly ContentView _contentHost = new();
    private readonly Dictionary<TabViewItem, TabChip> _chips = new();
    private readonly Label _addGlyph = new()
    {
        Text = "+",
        FontSize = 16,
        FontAttributes = FontAttributes.Bold,
        HorizontalTextAlignment = TextAlignment.Center,
        VerticalTextAlignment = TextAlignment.Center
    };

    public TabView()
    {
        StrokeThickness = 0;
        Padding = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 0 };

        _addButton.Content = _addGlyph;
        var addTap = new TapGestureRecognizer();
        addTap.Tapped += (_, _) => AddTab();
        _addButton.GestureRecognizers.Add(addTap);
        ListRowChrome.WireHover(_addButton, () => ApplyAddChrome());

        var stripInner = new Grid
        {
            Padding = new Thickness(8, 4, 8, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        var scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _tabsHost,
            VerticalOptions = LayoutOptions.End
        };
        stripInner.Add(scroll, 0, 0);
        var addRow = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.End,
            Children = { _addSeparator, _addButton }
        };
        stripInner.Add(addRow, 1, 0);
        _strip.Content = stripInner;

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        root.Add(_strip, 0, 0);
        root.Add(_contentHost, 0, 1);
        Content = root;

        Tabs.CollectionChanged += OnTabsChanged;
        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            RefreshAllChips();
        };
        ApplyChrome();
    }

    public ObservableCollection<TabViewItem> Tabs { get; } = new();
    public bool CanAddTabs { get => (bool)GetValue(CanAddTabsProperty); set => SetValue(CanAddTabsProperty, value); }
    public bool CanReorderTabs { get => (bool)GetValue(CanReorderTabsProperty); set => SetValue(CanReorderTabsProperty, value); }
    public TabViewCloseButtonOverlayMode CloseButtonOverlayMode
    {
        get => (TabViewCloseButtonOverlayMode)GetValue(CloseButtonOverlayModeProperty);
        set => SetValue(CloseButtonOverlayModeProperty, value);
    }
    public TabViewCloseButtonPosition CloseButtonPosition
    {
        get => (TabViewCloseButtonPosition)GetValue(CloseButtonPositionProperty);
        set => SetValue(CloseButtonPositionProperty, value);
    }
    public TabViewItem? SelectedItem { get => (TabViewItem?)GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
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
                       Content = FlyVisuals.ToView(content)
                   };
        Tabs.Add(item);
        SelectedItem = item;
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
        BackgroundColor = ThemeColors.Get("TabViewContentBackground", ThemeColors.Get("Background", Colors.White));
        _strip.BackgroundColor = ThemeColors.Get("TabViewStripBackground", ThemeColors.Get("FillSecondary", Colors.LightGray));
        _contentHost.BackgroundColor = ThemeColors.Get("TabViewContentBackground", ThemeColors.Get("Background", Colors.White));
        _addSeparator.Color = ThemeColors.Get("TabViewSeparator", ThemeColors.Get("StrokeSecondary", Colors.Gray));
        _addSeparator.IsVisible = CanAddTabs;
        _addButton.IsVisible = CanAddTabs;
        ApplyAddChrome();
    }

    private void ApplyAddChrome()
    {
        var hovered = ListRowChrome.GetIsHovered(_addButton);
        _addButton.BackgroundColor = hovered
            ? ThemeColors.Get("TabViewChromeHover", ThemeColors.Get("ControlFillHover", Colors.Transparent))
            : Colors.Transparent;
        _addGlyph.TextColor = ThemeColors.Get("TabViewIcon", ThemeColors.Get("TextSecondary", Colors.Gray));
    }

    private void RefreshAllChips()
    {
        foreach (var chip in _chips.Values)
            chip.Refresh();
    }

    internal void Select(TabViewItem item) => SelectedItem = item;

    /// <summary>单个页签芯片：选中 / 悬停 / 关闭。</summary>
    private sealed class TabChip : Border
    {
        private readonly TabViewItem _item;
        private readonly TabView _owner;
        private readonly Label _header = new()
        {
            FontSize = 12,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 0, 8, 0), IsVisible = false };
        private readonly Border _close = new()
        {
            WidthRequest = 18,
            HeightRequest = 18,
            StrokeThickness = 0,
            VerticalOptions = LayoutOptions.Center,
            StrokeShape = new RoundRectangle { CornerRadius = 3 }
        };
        private readonly Label _closeGlyph = new()
        {
            Text = "×",
            FontSize = 13,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };
        private readonly Grid _row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            VerticalOptions = LayoutOptions.Center
        };
        private readonly HorizontalStackLayout _content = new()
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center
        };

        public TabChip(TabViewItem item, TabView owner)
        {
            _item = item;
            _owner = owner;
            HeightRequest = 28;
            MinimumWidthRequest = 120;
            Margin = new Thickness(0, 0, 4, 0);
            Padding = new Thickness(10, 0, 6, 0);
            StrokeThickness = 0;
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6, 6, 0, 0) };
            VerticalOptions = LayoutOptions.End;

            _close.Content = _closeGlyph;
            var closeTap = new TapGestureRecognizer();
            closeTap.Tapped += (_, _) => _item.RequestClose();
            _close.GestureRecognizers.Add(closeTap);
            ListRowChrome.WireHover(_close, Refresh);

            _content.Children.Add(_iconHost);
            _content.Children.Add(_header);
            _row.Add(_content);
            _row.Add(_close);
            Content = _row;

            var selectTap = new TapGestureRecognizer();
            selectTap.Tapped += (_, _) => _owner.Select(_item);
            GestureRecognizers.Add(selectTap);
            ListRowChrome.WireHover(this, Refresh);

            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(TabViewItem.Header) or nameof(TabViewItem.Icon) or nameof(TabViewItem.IsClosable))
                    Refresh();
            };
            Refresh();
        }

        public void Refresh()
        {
            var selected = ReferenceEquals(_owner.SelectedItem, _item);
            var hovered = ListRowChrome.GetIsHovered(this);
            var closeHovered = ListRowChrome.GetIsHovered(_close);

            BackgroundColor = selected
                ? ThemeColors.Get("TabViewItemActive", ThemeColors.Get("CardBackground", Colors.White))
                : hovered
                    ? ThemeColors.Get("TabViewItemHover", ThemeColors.Get("ControlFillHover", Colors.LightGray))
                    : ThemeColors.Get("TabViewItemInactive", ThemeColors.Get("ControlFill", Colors.WhiteSmoke));

            _header.Text = _item.Header?.ToString() ?? string.Empty;
            _header.TextColor = ThemeColors.Get("TabViewHeaderForeground", ThemeColors.Get("TextPrimary", Colors.Black));

            var icon = FlyVisuals.ToView(_item.Icon);
            _iconHost.Content = icon;
            _iconHost.IsVisible = icon is not null;

            var showClose = _item.IsClosable && _owner.CloseButtonOverlayMode switch
            {
                TabViewCloseButtonOverlayMode.OnPointerOver => selected || hovered,
                _ => true
            };
            _close.IsVisible = showClose;

            if (_owner.CloseButtonPosition == TabViewCloseButtonPosition.Left)
            {
                Grid.SetColumn(_close, 0);
                Grid.SetColumn(_content, 1);
                Grid.SetColumnSpan(_content, 2);
                _close.Margin = new Thickness(0, 0, 8, 0);
            }
            else
            {
                Grid.SetColumn(_close, 2);
                Grid.SetColumn(_content, 0);
                Grid.SetColumnSpan(_content, 2);
                _close.Margin = new Thickness(8, 0, 0, 0);
            }

            _close.BackgroundColor = closeHovered
                ? ThemeColors.Get("TabViewCloseHover", ThemeColors.Get("ControlFillHover", Colors.Transparent))
                : Colors.Transparent;
            _closeGlyph.TextColor = closeHovered
                ? ThemeColors.Get("TabViewHeaderForeground", ThemeColors.Get("TextPrimary", Colors.Black))
                : ThemeColors.Get("TabViewIcon", ThemeColors.Get("TextSecondary", Colors.Gray));
        }
    }
}
