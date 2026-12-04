using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using AvaThickness = Avalonia.Thickness;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum ToolBarDisplayMode
{
    IconAndText,
    IconOnly,
    Auto
}

public enum ToolBarItemDock
{
    Left,
    Right
}

/// <summary>
/// 工具条：左项 | 弹性空白 | 右项 | 更多（有溢出时永远最右），对标 WPF ToolBar。
/// </summary>
public class ToolBar : Border
{
    public static readonly StyledProperty<ToolBarDisplayMode> DisplayModeProperty =
        AvaloniaProperty.Register<ToolBar, ToolBarDisplayMode>(nameof(DisplayMode), ToolBarDisplayMode.Auto);

    public static readonly StyledProperty<ControlAppearance> ButtonAppearanceProperty =
        AvaloniaProperty.Register<ToolBar, ControlAppearance>(
            nameof(ButtonAppearance), ControlAppearance.Transparent);

    public static readonly StyledProperty<bool> IsOverflowOpenProperty =
        AvaloniaProperty.Register<ToolBar, bool>(nameof(IsOverflowOpen));

    public static readonly DirectProperty<ToolBar, bool> HasOverflowProperty =
        AvaloniaProperty.RegisterDirect<ToolBar, bool>(nameof(HasOverflow), bar => bar.HasOverflow);

    public static readonly AttachedProperty<ToolBarItemDock> DockProperty =
        AvaloniaProperty.RegisterAttached<ToolBar, AvaloniaObject, ToolBarItemDock>(
            "Dock", ToolBarItemDock.Left);

    private readonly ObservableCollection<ToolBarItem> _items = new();
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly StackPanel _overflowHost = new() { Orientation = Orientation.Vertical, Spacing = 2 };
    private readonly ToggleButton _more = new()
    {
        Width = 32,
        Height = 32,
        Margin = new AvaThickness(4, 0, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
        Focusable = false
    };
    private readonly SymbolIcon _moreIcon = new()
    {
        Symbol = Symbol.ChevronDown,
        IconSize = 14,
        RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        RenderTransform = new RotateTransform(-90)
    };
    private readonly Popup _overflowPopup = new()
    {
        Placement = PlacementMode.Bottom,
        IsLightDismissEnabled = true
    };
    private bool _hasOverflow;
    private bool _relayouting;

    public ToolBar()
    {
        MinHeight = 40;
        Padding = new AvaThickness(8, 4);
        ClipToBounds = false;

        _more.Content = _moreIcon;
        _overflowPopup.PlacementTarget = _more;
        _overflowPopup.Child = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new AvaThickness(6),
            MinWidth = 160,
            Child = _overflowHost
        };

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto")
        };
        root.Children.Add(_left);
        Grid.SetColumn(_right, 2);
        root.Children.Add(_right);
        Grid.SetColumn(_more, 3);
        root.Children.Add(_more);
        Child = root;
        // Popup 需挂在可视树；作为逻辑子级附加
        LogicalChildren.Add(_overflowPopup);
        VisualChildren.Add(_overflowPopup);

        _items.CollectionChanged += OnItemsChanged;
        _more.IsCheckedChanged += (_, _) => IsOverflowOpen = _more.IsChecked == true;
        PropertyChanged += OnOwnPropertyChanged;
        SizeChanged += (_, _) => Relayout();
        AttachedToVisualTree += (_, _) =>
        {
            ApplyChrome();
            Relayout();
        };
    }

    public ObservableCollection<ToolBarItem> Items => _items;

    public ToolBarDisplayMode DisplayMode
    {
        get => GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    public ControlAppearance ButtonAppearance
    {
        get => GetValue(ButtonAppearanceProperty);
        set => SetValue(ButtonAppearanceProperty, value);
    }

    public bool IsOverflowOpen
    {
        get => GetValue(IsOverflowOpenProperty);
        set => SetValue(IsOverflowOpenProperty, value);
    }

    public bool HasOverflow
    {
        get => _hasOverflow;
        private set => SetAndRaise(HasOverflowProperty, ref _hasOverflow, value);
    }

    public static void SetDock(AvaloniaObject element, ToolBarItemDock value) =>
        element.SetValue(DockProperty, value);

    public static ToolBarItemDock GetDock(AvaloniaObject element) =>
        element.GetValue(DockProperty);

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Relayout();

    private void OnOwnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DisplayModeProperty || e.Property == ButtonAppearanceProperty)
            Relayout();
        else if (e.Property == IsOverflowOpenProperty)
        {
            var open = IsOverflowOpen && HasOverflow;
            _overflowPopup.IsOpen = open;
            _more.IsChecked = open;
            _moreIcon.RenderTransform = new RotateTransform(open ? 0 : -90);
        }
    }

    private const double ItemSpacing = 4;
    private const double MoreSlotWidth = 36;

    private void Relayout()
    {
        if (_relayouting) return;
        _relayouting = true;
        try
        {
            foreach (var item in _items)
            {
                item.Appearance = ButtonAppearance;
                item.IsInOverflow = false;
                if (item.Header is not null && item.Content is null)
                    item.Content = item.Header;
            }

            var left = _items.Where(i => i.Dock != ToolBarItemDock.Right && GetDock(i) != ToolBarItemDock.Right).ToList();
            var right = _items.Where(i => i.Dock == ToolBarItemDock.Right || GetDock(i) == ToolBarItemDock.Right).ToList();

            var width = Bounds.Width > 0 ? Bounds.Width : (Width > 0 ? Width : 0);
            var available = width > 0
                ? Math.Max(0, width - Padding.Left - Padding.Right)
                : 0;

            if (available <= 0)
            {
                ApplyShowContent(_items, iconOnly: false);
                RebuildMainHosts(left, right, includeOverflowed: true);
                _overflowHost.Children.Clear();
                HasOverflow = false;
                _more.IsVisible = false;
                IsOverflowOpen = false;
                ApplyChrome();
                return;
            }

            switch (DisplayMode)
            {
                case ToolBarDisplayMode.IconOnly:
                    ApplyShowContent(_items, iconOnly: true);
                    OverflowUntilFits(left, right, available, keepIconOnly: true);
                    break;
                case ToolBarDisplayMode.IconAndText:
                    ApplyShowContent(_items, iconOnly: false);
                    OverflowUntilFits(left, right, available, keepIconOnly: false);
                    break;
                default:
                    ApplyShowContent(_items, iconOnly: false);
                    if (MeasureContentWidth(left, right) > available)
                    {
                        ApplyShowContent(_items, iconOnly: true);
                        if (MeasureContentWidth(left, right) > available)
                            OverflowUntilFits(left, right, available, keepIconOnly: true);
                    }
                    break;
            }

            var hasOverflow = _items.Any(i => i.IsInOverflow);
            HasOverflow = hasOverflow;
            _more.IsVisible = hasOverflow;
            if (!hasOverflow)
                IsOverflowOpen = false;

            RebuildMainHosts(left, right, includeOverflowed: false);
            RebuildOverflowHost();
            ApplyChrome();
        }
        finally
        {
            _relayouting = false;
        }
    }

    private void OverflowUntilFits(
        List<ToolBarItem> left,
        List<ToolBarItem> right,
        double available,
        bool keepIconOnly)
    {
        ApplyShowContent(_items, keepIconOnly);
        while (true)
        {
            var visibleLeft = left.Where(i => !i.IsInOverflow).ToList();
            var visibleRight = right.Where(i => !i.IsInOverflow).ToList();
            var contentWidth = MeasureContentWidth(visibleLeft, visibleRight);
            var hasOverflow = _items.Any(i => i.IsInOverflow);
            var budget = hasOverflow || contentWidth > available
                ? available - MoreSlotWidth
                : available;
            if (contentWidth <= budget)
                break;
            var victim = PickOverflowVictim(visibleLeft, visibleRight);
            if (victim is null)
                break;
            victim.IsInOverflow = true;
            ApplyShowContent(_items.Where(i => !i.IsInOverflow), keepIconOnly);
        }
    }

    private static ToolBarItem? PickOverflowVictim(List<ToolBarItem> visibleLeft, List<ToolBarItem> visibleRight)
    {
        if (visibleLeft.Count == 0 && visibleRight.Count == 0)
            return null;
        if (visibleLeft.Count == 0)
            return visibleRight[0];
        if (visibleRight.Count == 0)
            return visibleLeft[^1];
        if (visibleLeft.Count > visibleRight.Count)
            return visibleLeft[^1];
        return visibleRight[0];
    }

    private void RebuildMainHosts(
        IReadOnlyList<ToolBarItem> left,
        IReadOnlyList<ToolBarItem> right,
        bool includeOverflowed)
    {
        _left.Children.Clear();
        _right.Children.Clear();
        foreach (var item in left)
        {
            if (!includeOverflowed && item.IsInOverflow)
                continue;
            _left.Children.Add(item);
        }
        foreach (var item in right)
        {
            if (!includeOverflowed && item.IsInOverflow)
                continue;
            _right.Children.Add(item);
        }
    }

    private void RebuildOverflowHost()
    {
        _overflowHost.Children.Clear();
        foreach (var item in _items.Where(i => i.IsInOverflow))
        {
            item.ShowContent = true;
            _overflowHost.Children.Add(item);
        }
    }

    private static void ApplyShowContent(IEnumerable<ToolBarItem> items, bool iconOnly)
    {
        foreach (var item in items)
        {
            if (item.IsInOverflow)
            {
                item.ShowContent = true;
                continue;
            }
            item.ShowContent = !iconOnly || item.Icon is null;
        }
    }

    private static double MeasureContentWidth(IEnumerable<ToolBarItem> left, IEnumerable<ToolBarItem> right)
    {
        var items = left.Concat(right).Where(i => !i.IsInOverflow).ToList();
        if (items.Count == 0)
            return 0;
        return items.Sum(i => EstimateItemWidth(i, i.ShowContent)) + ItemSpacing * (items.Count - 1);
    }

    private static double EstimateItemWidth(ToolBarItem item, bool showContent)
    {
        const double padX = 24;
        const double iconSlot = 24;
        if (!showContent && item.Icon is not null)
            return 40;
        var text = item.Header?.ToString() ?? item.Content?.ToString() ?? string.Empty;
        var textW = EstimateTextWidth(text);
        var iconW = item.Icon is null ? 0 : iconSlot;
        return Math.Max(40, padX + iconW + (showContent ? textW : 0));
    }

    private static double EstimateTextWidth(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;
        double w = 0;
        foreach (var c in text)
            w += c is >= '\u2E80' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' ? 14 : 8;
        return w;
    }

    private void ApplyChrome()
    {
        IBrush Brush(string key, IBrush fallback) =>
            Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true && v is IBrush b
                ? b
                : fallback;

        Background = Brush("LayerBrush", Brushes.Transparent);
        BorderBrush = Brush("StrokeSecondaryBrush", Brushes.Gray);
        BorderThickness = new AvaThickness(0, 0, 0, 1);
        if (_overflowPopup.Child is Border popupBorder)
        {
            popupBorder.Background = Brush("PopupBackgroundBrush", Brushes.White);
            popupBorder.BorderBrush = Brush("StrokePrimaryBrush", Brushes.Gray);
            popupBorder.BorderThickness = new AvaThickness(1);
        }
    }
}

/// <summary>工具条项：图标、标题与命令。</summary>
public class ToolBarItem : Button
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<ToolBarItem, object?>(nameof(Header));

    public static readonly StyledProperty<ToolBarItemDock> DockProperty =
        AvaloniaProperty.Register<ToolBarItem, ToolBarItemDock>(nameof(Dock), ToolBarItemDock.Left);

    public static readonly StyledProperty<bool> IsInOverflowProperty =
        AvaloniaProperty.Register<ToolBarItem, bool>(nameof(IsInOverflow));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public ToolBarItemDock Dock
    {
        get => GetValue(DockProperty);
        set => SetValue(DockProperty, value);
    }

    public bool IsInOverflow
    {
        get => GetValue(IsInOverflowProperty);
        internal set => SetValue(IsInOverflowProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderProperty && Header is not null)
            Content = Header;
        else if (change.Property == DockProperty)
            ToolBar.SetDock(this, Dock);
    }
}
