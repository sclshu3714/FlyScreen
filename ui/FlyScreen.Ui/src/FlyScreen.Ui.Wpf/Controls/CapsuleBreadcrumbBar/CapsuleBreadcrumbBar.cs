using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 胶囊段面包屑导航：胶囊芯片 + Chevron 分隔，激活态强调色。
/// 点击可点击段只切换激活焦点（类似步骤条），不移除其它胶囊。
/// </summary>
[TemplatePart(Name = "PART_Host", Type = typeof(Panel))]
public class CapsuleBreadcrumbBar : Control
{
    private Panel? _host;
    private bool _suppressRebuild;

    static CapsuleBreadcrumbBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CapsuleBreadcrumbBar),
            new FrameworkPropertyMetadata(typeof(CapsuleBreadcrumbBar)));
    }

    public CapsuleBreadcrumbBar()
    {
        Items = new ObservableCollection<CapsuleBreadcrumbSegment>();
        Items.CollectionChanged += OnItemsChanged;
    }

    public ObservableCollection<CapsuleBreadcrumbSegment> Items { get; }

    public static readonly RoutedEvent SegmentClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(SegmentClicked), RoutingStrategy.Bubble,
            typeof(EventHandler<CapsuleBreadcrumbSegmentEventArgs>), typeof(CapsuleBreadcrumbBar));

    public static readonly RoutedEvent SegmentCloseClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(SegmentCloseClicked), RoutingStrategy.Bubble,
            typeof(EventHandler<CapsuleBreadcrumbSegmentEventArgs>), typeof(CapsuleBreadcrumbBar));

    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs> SegmentClicked
    {
        add => AddHandler(SegmentClickedEvent, value);
        remove => RemoveHandler(SegmentClickedEvent, value);
    }

    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs> SegmentCloseClicked
    {
        add => AddHandler(SegmentCloseClickedEvent, value);
        remove => RemoveHandler(SegmentCloseClickedEvent, value);
    }

    /// <summary>批量替换项（对齐旧 <c>FlyBreadcrumbBar.SetItems</c>）。</summary>
    public void SetItems(IEnumerable<CapsuleBreadcrumbSegment> items)
    {
        _suppressRebuild = true;
        try
        {
            Items.Clear();
            foreach (var item in items)
                Items.Add(item);
        }
        finally
        {
            _suppressRebuild = false;
            Rebuild();
        }
    }

    /// <summary>切换激活胶囊（步骤焦点）；保留全部项，不截断。</summary>
    public void NavigateTo(CapsuleBreadcrumbSegment segment)
    {
        if (!Items.Contains(segment)) return;
        if (segment.IsActive) return;

        foreach (var item in Items)
            item.IsActive = ReferenceEquals(item, segment);
        Rebuild();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _host = GetTemplateChild("PART_Host") as Panel;
        Rebuild();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_suppressRebuild) return;
        Rebuild();
    }

    private void Rebuild()
    {
        if (_host is null) return;
        _host.Children.Clear();

        for (var i = 0; i < Items.Count; i++)
        {
            if (i > 0)
                _host.Children.Add(CreateSeparator());
            _host.Children.Add(CreateChip(Items[i]));
        }
    }

    private FrameworkElement CreateSeparator()
    {
        return new SymbolIcon(Symbol.ChevronRight)
        {
            FontSize = 10,
            Width = 10,
            Height = 12,
            Margin = new Thickness(8, 0, 8, 0),
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Foreground = TryBrush("TextSecondaryBrush", Colors.Gray)
        };
    }

    private FrameworkElement CreateChip(CapsuleBreadcrumbSegment seg)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var label = new TextBlock
        {
            Text = seg.Title,
            FontSize = 13,
            FontWeight = seg.IsActive ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = seg.IsActive
                ? TryBrush("AccentBrush", Color.FromRgb(0x25, 0x63, 0xEB))
                : TryBrush("TextPrimaryBrush", Color.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = seg.ShowClose ? new Thickness(0, 0, 4, 0) : new Thickness(0)
        };
        row.Children.Add(label);

        var chip = new Border
        {
            MinHeight = 28,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 5, seg.ShowClose ? 6 : 12, 5),
            Background = seg.IsActive
                ? TryBrush("AccentLightBrush", Color.FromRgb(0xDB, 0xEA, 0xFE))
                : Brushes.Transparent,
            BorderBrush = seg.IsActive
                ? TryBrush("AccentBrush", Color.FromRgb(0x25, 0x63, 0xEB))
                : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = seg.IsClickable ? Cursors.Hand : Cursors.Arrow,
            Child = row,
            Tag = seg,
            SnapsToDevicePixels = true,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (seg.ShowClose)
        {
            var closeIcon = new SymbolIcon(Symbol.Close)
            {
                FontSize = 10,
                Foreground = TryBrush("TextSecondaryBrush", Colors.Gray),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var close = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = closeIcon,
                Tag = "crumb-close",
                ToolTip = "关闭",
                VerticalAlignment = VerticalAlignment.Center
            };
            close.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                RaiseEvent(new CapsuleBreadcrumbSegmentEventArgs(SegmentCloseClickedEvent, this, seg));
            };
            close.MouseEnter += (_, _) =>
            {
                close.Background = TryBrush("AccentLightBrush", Color.FromRgb(0xDB, 0xEA, 0xFE));
                closeIcon.Foreground = TryBrush("AccentBrush", Color.FromRgb(0x25, 0x63, 0xEB));
            };
            close.MouseLeave += (_, _) =>
            {
                close.Background = Brushes.Transparent;
                closeIcon.Foreground = TryBrush("TextSecondaryBrush", Colors.Gray);
            };
            row.Children.Add(close);
        }

        if (seg.IsClickable)
        {
            chip.MouseLeftButtonUp += (_, e) =>
            {
                if (IsCloseHit(e.OriginalSource as DependencyObject))
                    return;
                if (!seg.IsActive)
                    NavigateTo(seg);
                RaiseEvent(new CapsuleBreadcrumbSegmentEventArgs(SegmentClickedEvent, this, seg));
                e.Handled = true;
            };
            chip.MouseEnter += (_, _) =>
            {
                if (seg.IsActive) return;
                chip.Background = TryBrush("ControlFillHoverBrush", Color.FromRgb(0xEF, 0xF6, 0xFF));
            };
            chip.MouseLeave += (_, _) =>
            {
                chip.Background = seg.IsActive
                    ? TryBrush("AccentLightBrush", Color.FromRgb(0xDB, 0xEA, 0xFE))
                    : Brushes.Transparent;
            };
        }

        return chip;
    }

    private static bool IsCloseHit(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is FrameworkElement { Tag: "crumb-close" })
                return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    private Brush TryBrush(string key, Color fallback)
    {
        if (TryFindResource(key) is Brush b)
            return b;
        return new SolidColorBrush(fallback);
    }
}

public sealed class CapsuleBreadcrumbSegmentEventArgs : RoutedEventArgs
{
    public CapsuleBreadcrumbSegmentEventArgs(RoutedEvent routedEvent, object source, CapsuleBreadcrumbSegment segment)
        : base(routedEvent, source) => Segment = segment;

    public CapsuleBreadcrumbSegment Segment { get; }
}
