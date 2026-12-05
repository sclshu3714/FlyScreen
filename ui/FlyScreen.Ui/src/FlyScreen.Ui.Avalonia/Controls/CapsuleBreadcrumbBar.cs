using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class CapsuleBreadcrumbSegmentEventArgs : EventArgs
{
    public CapsuleBreadcrumbSegmentEventArgs(CapsuleBreadcrumbSegment segment) => Segment = segment;
    public CapsuleBreadcrumbSegment Segment { get; }
}

/// <summary>
/// 胶囊段面包屑（对标 WPF）：胶囊芯片 + Chevron 分隔；激活态 AccentLight / Accent；可 ShowClose。
/// 点击可点击段只切换激活焦点（类似步骤条），不移除其它胶囊。
/// </summary>
public class CapsuleBreadcrumbBar : StackPanel
{
    private bool _suppressRebuild;

    public ObservableCollection<CapsuleBreadcrumbSegment> Items { get; } = new();
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentCloseClicked;

    public CapsuleBreadcrumbBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 0;
        VerticalAlignment = VerticalAlignment.Center;
        Items.CollectionChanged += OnItemsChanged;
        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            Rebuild();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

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

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme) => Rebuild();

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_suppressRebuild) return;
        Rebuild();
    }

    private void Rebuild()
    {
        Children.Clear();
        for (var i = 0; i < Items.Count; i++)
        {
            if (i > 0)
                Children.Add(CreateSeparator());
            Children.Add(CreateChip(Items[i]));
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

    private Control CreateSeparator() =>
        new SymbolIcon
        {
            Symbol = Symbol.ChevronRight,
            IconSize = 10,
            Width = 10,
            Height = 12,
            Margin = new Thickness(8, 0),
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray
        };

    private Control CreateChip(CapsuleBreadcrumbSegment seg)
    {
        var label = new global::Avalonia.Controls.TextBlock
        {
            Text = seg.Title,
            FontSize = 13,
            FontWeight = seg.IsActive ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = seg.IsActive
                ? Brush("AccentBrush") ?? Brushes.DodgerBlue
                : Brush("TextPrimaryBrush") ?? Brushes.Black,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = seg.ShowClose ? new Thickness(0, 0, 4, 0) : new Thickness(0),
            IsHitTestVisible = false
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { label }
        };

        var chip = new Border
        {
            MinHeight = 28,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 5, seg.ShowClose ? 6 : 12, 5),
            // 始终 1px 边框，未激活透明，避免选中时高度跳动
            BorderThickness = new Thickness(1),
            BorderBrush = seg.IsActive
                ? Brush("AccentBrush") ?? Brushes.DodgerBlue
                : Brushes.Transparent,
            Background = seg.IsActive
                ? Brush("AccentLightBrush") ?? new SolidColorBrush(Color.Parse("#DBEAFE"))
                : Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = seg.IsClickable ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Child = row
        };

        if (seg.ShowClose)
        {
            var closeIcon = new SymbolIcon
            {
                Symbol = Symbol.Close,
                IconSize = 10,
                Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var close = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
                Child = closeIcon
            };
            ToolTip.SetTip(close, "关闭");
            ListRowChrome.WireHover(close, () =>
            {
                var hovered = ListRowChrome.GetIsHovered(close);
                close.Background = hovered
                    ? Brush("AccentLightBrush") ?? new SolidColorBrush(Color.Parse("#DBEAFE"))
                    : Brushes.Transparent;
                closeIcon.Foreground = hovered
                    ? Brush("AccentBrush") ?? Brushes.DodgerBlue
                    : Brush("TextSecondaryBrush") ?? Brushes.Gray;
            });
            close.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(close).Properties.IsLeftButtonPressed) return;
                SegmentCloseClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(seg));
                e.Handled = true;
            };
            row.Children.Add(close);
        }

        if (seg.IsClickable)
        {
            ListRowChrome.WireHover(chip, () =>
            {
                if (seg.IsActive)
                {
                    chip.Background = Brush("AccentLightBrush") ?? new SolidColorBrush(Color.Parse("#DBEAFE"));
                    return;
                }
                chip.Background = ListRowChrome.GetIsHovered(chip)
                    ? Brush("ControlFillHoverBrush") ?? Brushes.Transparent
                    : Brushes.Transparent;
            });
            chip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
                if (e.Source is Visual v && IsCloseHit(v)) return;
                if (!seg.IsActive)
                    NavigateTo(seg);
                SegmentClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(seg));
                e.Handled = true;
            };
        }

        return chip;
    }

    private static bool IsCloseHit(Visual? visual)
    {
        while (visual is not null)
        {
            if (visual is Border { Child: SymbolIcon { Symbol: Symbol.Close } })
                return true;
            visual = visual.GetVisualParent();
        }
        return false;
    }

    private IBrush? Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }
}
