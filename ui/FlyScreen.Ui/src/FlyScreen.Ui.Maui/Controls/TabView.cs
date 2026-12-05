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
    private readonly Border _tabStripHost = new() { StrokeThickness = 0, HorizontalOptions = LayoutOptions.Fill };
    private readonly Border _moreButton = new()
    {
        WidthRequest = 28,
        HeightRequest = 28,
        StrokeThickness = 0,
        Margin = new Thickness(0, 0, 2, 4),
        VerticalOptions = LayoutOptions.End,
        IsVisible = false,
        StrokeShape = new RoundRectangle { CornerRadius = 4 }
    };
    private readonly Label _moreGlyph = new()
    {
        Text = "⋯",
        FontSize = 16,
        FontAttributes = FontAttributes.Bold,
        HorizontalTextAlignment = TextAlignment.Center,
        VerticalTextAlignment = TextAlignment.Center
    };
    private readonly Flyout _moreFlyout = new() { Placement = FlyoutPlacementMode.Bottom };
    private readonly List<TabViewItem> _overflowItems = new();
    private bool _overflowScheduled;
    private bool _isUpdatingOverflow;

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

        _moreButton.Content = _moreGlyph;
        _moreFlyout.PlacementTarget = _moreButton;
        var moreTap = new TapGestureRecognizer();
        moreTap.Tapped += (_, _) => OnMoreButtonClick();
        _moreButton.GestureRecognizers.Add(moreTap);
        ListRowChrome.WireHover(_moreButton, () => ApplyMoreChrome());

        _tabsHost.HorizontalOptions = LayoutOptions.Start;
        _tabStripHost.Content = _tabsHost;
        _tabStripHost.SizeChanged += (_, _) => ScheduleOverflowUpdate();

        var stripInner = new Grid
        {
            Padding = new Thickness(8, 4, 8, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        stripInner.Add(_tabStripHost, 0, 0);
        var addRow = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.End,
            Children = { _moreButton, _addSeparator, _addButton }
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
        SizeChanged += (_, _) => ScheduleOverflowUpdate();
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

    public void AddTab(object? content = null, string? header = null, object? icon = null)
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
        if (icon is not null)
            item.Icon = icon;

        if (WouldOverflowWithExtraTab())
            Tabs.Insert(0, item);
        else
            Tabs.Add(item);
        SelectedItem = item;
    }

    private bool WouldOverflowWithExtraTab()
    {
        if (_overflowItems.Count > 0)
            return true;

        var stripWidth = _tabStripHost.Width;
        if (stripWidth <= 1)
            return false;

        double total = 140;
        foreach (var tab in Tabs)
        {
            if (_chips.TryGetValue(tab, out var chip))
                total += MeasureChipWidth(chip);
        }

        var moreWidth = EstimateMoreButtonWidth();
        var availableWithoutMore = _moreButton.IsVisible ? stripWidth + moreWidth : stripWidth;
        return total > availableWithoutMore + 0.5;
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
                var index = Math.Clamp(Tabs.IndexOf(item), 0, _tabsHost.Children.Count);
                _tabsHost.Children.Insert(index, chip);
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

        if (e.Action == NotifyCollectionChangedAction.Move && e.NewStartingIndex >= 0 && e.NewStartingIndex < Tabs.Count)
        {
            var moved = Tabs[e.NewStartingIndex];
            if (_chips.TryGetValue(moved, out var chip))
            {
                _tabsHost.Children.Remove(chip);
                _tabsHost.Children.Insert(e.NewStartingIndex, chip);
            }
        }

        if (SelectedItem is null || !Tabs.Contains(SelectedItem))
            SelectedItem = Tabs.FirstOrDefault();
        else
            OnSelectedChanged();
        ApplyChrome();
        ScheduleOverflowUpdate();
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
        ScheduleOverflowUpdate();
    }

    private void OnSelectedChanged()
    {
        _contentHost.Content = SelectedItem?.Content;
        RefreshAllChips();
        ScheduleOverflowUpdate();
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
        ApplyMoreChrome();
    }

    private void ApplyAddChrome()
    {
        var hovered = ListRowChrome.GetIsHovered(_addButton);
        _addButton.BackgroundColor = hovered
            ? ThemeColors.Get("TabViewChromeHover", ThemeColors.Get("ControlFillHover", Colors.Transparent))
            : Colors.Transparent;
        _addGlyph.TextColor = ThemeColors.Get("TabViewIcon", ThemeColors.Get("TextSecondary", Colors.Gray));
    }

    private void ApplyMoreChrome()
    {
        var hovered = ListRowChrome.GetIsHovered(_moreButton);
        _moreButton.BackgroundColor = hovered
            ? ThemeColors.Get("TabViewChromeHover", ThemeColors.Get("ControlFillHover", Colors.Transparent))
            : Colors.Transparent;
        _moreGlyph.TextColor = ThemeColors.Get("TabViewIcon", ThemeColors.Get("TextSecondary", Colors.Gray));
    }

    private void SetMoreVisible(bool visible)
    {
        if (_moreButton.IsVisible != visible)
            _moreButton.IsVisible = visible;
    }

    private void ScheduleOverflowUpdate()
    {
        if (_overflowScheduled || _isUpdatingOverflow)
            return;
        _overflowScheduled = true;
        Dispatcher.Dispatch(() =>
        {
            _overflowScheduled = false;
            UpdateTabOverflow();
        });
    }

    private void UpdateTabOverflow()
    {
        if (_isUpdatingOverflow)
            return;

        _isUpdatingOverflow = true;
        try
        {
            var tabs = Tabs.ToList();
            if (tabs.Count == 0)
            {
                _overflowItems.Clear();
                SetMoreVisible(false);
                return;
            }

            foreach (var tab in tabs)
            {
                if (_chips.TryGetValue(tab, out var chip))
                    chip.IsVisible = true;
            }

            var widths = new List<double>(tabs.Count);
            double total = 0;
            foreach (var tab in tabs)
            {
                if (!_chips.TryGetValue(tab, out var chip))
                {
                    widths.Add(0);
                    continue;
                }

                var w = MeasureChipWidth(chip);
                widths.Add(w);
                total += w;
            }

            var stripWidth = _tabStripHost.Width;
            if (stripWidth <= 1)
            {
                SetMoreVisible(false);
                return;
            }

            var moreWidth = EstimateMoreButtonWidth();
            var availableWithoutMore = _moreButton.IsVisible ? stripWidth + moreWidth : stripWidth;
            if (total <= availableWithoutMore + 0.5)
            {
                _overflowItems.Clear();
                foreach (var tab in tabs)
                {
                    if (_chips.TryGetValue(tab, out var chip))
                        chip.IsVisible = true;
                }

                SetMoreVisible(false);
                return;
            }

            ApplyOverflowVisibility(tabs, widths, Math.Max(0, availableWithoutMore - moreWidth));
            SetMoreVisible(_overflowItems.Count > 0);
        }
        finally
        {
            _isUpdatingOverflow = false;
        }
    }

    private void ApplyOverflowVisibility(IReadOnlyList<TabViewItem> tabs, IReadOnlyList<double> widths, double available)
    {
        _overflowItems.Clear();
        double used = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            if (!_chips.TryGetValue(tab, out var chip))
                continue;
            var width = widths[i];
            if (used + width <= available + 0.5 || used < 0.5)
            {
                chip.IsVisible = true;
                used += width;
            }
            else
            {
                chip.IsVisible = false;
                _overflowItems.Add(tab);
            }
        }
    }

    private double EstimateMoreButtonWidth()
    {
        var margin = _moreButton.Margin.Left + _moreButton.Margin.Right;
        if (_moreButton.WidthRequest > 0)
            return _moreButton.WidthRequest + margin;
        return 28 + margin;
    }

    private static double MeasureChipWidth(TabChip chip)
    {
        if (chip.Width > 0)
            return chip.Width;
        var size = chip.Measure(double.PositiveInfinity, chip.HeightRequest, MeasureFlags.IncludeMargins);
        if (size.Request.Width > 0)
            return size.Request.Width;
        return chip.MinimumWidthRequest + chip.Margin.Left + chip.Margin.Right;
    }

    private void MoveTabToFront(TabViewItem item)
    {
        var index = Tabs.IndexOf(item);
        if (index <= 0)
            return;
        Tabs.Move(index, 0);
    }

    private void OnMoreButtonClick()
    {
        if (_overflowItems.Count == 0)
            return;

        var list = new VerticalStackLayout { Spacing = 2, Padding = 6 };
        foreach (var tab in _overflowItems.ToList())
        {
            var item = tab;
            var rowContent = new HorizontalStackLayout
            {
                Spacing = 8,
                VerticalOptions = LayoutOptions.Center
            };
            var icon = FlyVisuals.ToView(item.Icon);
            if (icon is not null)
            {
                icon.InputTransparent = true;
                rowContent.Children.Add(icon);
            }

            rowContent.Children.Add(new Label
            {
                Text = item.Header?.ToString() ?? "页签",
                FontSize = 13,
                TextColor = ThemeColors.Get("TextPrimary", Colors.Black),
                VerticalTextAlignment = TextAlignment.Center,
                InputTransparent = true
            });

            var row = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 4 },
                Padding = new Thickness(10, 6),
                BackgroundColor = Colors.Transparent,
                Content = rowContent
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                _moreFlyout.IsOpen = false;
                MoveTabToFront(item);
                SelectedItem = item;
                ScheduleOverflowUpdate();
            };
            row.GestureRecognizers.Add(tap);
            ListRowChrome.WireHover(row, () =>
            {
                row.BackgroundColor = ListRowChrome.GetIsHovered(row)
                    ? ThemeColors.Get("ControlFillHover", Colors.LightGray)
                    : Colors.Transparent;
            });
            list.Children.Add(row);
        }

        _moreFlyout.Content = new Border
        {
            StrokeThickness = 1,
            Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray),
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = ThemeColors.Get("PopupBackground", ThemeColors.Get("CardBackground", Colors.White)),
            Content = list
        };
        _moreFlyout.IsOpen = true;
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
                {
                    Refresh();
                    _owner.ScheduleOverflowUpdate();
                }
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
            _header.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
            _header.TextColor = selected || hovered
                ? ThemeColors.Get("TabViewHeaderForeground", ThemeColors.Get("TextPrimary", Colors.Black))
                : ThemeColors.Get("TextSecondary", Colors.Gray);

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
