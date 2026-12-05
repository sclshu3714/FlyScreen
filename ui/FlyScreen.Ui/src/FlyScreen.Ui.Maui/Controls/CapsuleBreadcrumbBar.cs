using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public sealed class CapsuleBreadcrumbSegmentEventArgs : EventArgs
{
    public CapsuleBreadcrumbSegmentEventArgs(CapsuleBreadcrumbSegment segment) => Segment = segment;
    public CapsuleBreadcrumbSegment Segment { get; }
}

/// <summary>
/// 胶囊段面包屑（对标 WPF）：胶囊芯片 + Chevron 分隔；激活态 AccentLight / Accent；可 ShowClose。
/// 点击可点击段只切换激活焦点（类似步骤条），不移除其它胶囊。
/// </summary>
public class CapsuleBreadcrumbBar : HorizontalStackLayout
{
    private bool _suppressRebuild;

    public ObservableCollection<CapsuleBreadcrumbSegment> Items { get; } = new();
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentCloseClicked;

    public CapsuleBreadcrumbBar()
    {
        Spacing = 0;
        VerticalOptions = LayoutOptions.Center;
        Items.CollectionChanged += OnItemsChanged;
        ThemeService.Changed += (_, _) => Rebuild();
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

    private View CreateSeparator() =>
        new SymbolIcon(Symbol.ChevronRight)
        {
            IconSize = 10,
            WidthRequest = 10,
            HeightRequest = 12,
            Margin = new Thickness(8, 0),
            Opacity = 0.75,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
            Foreground = ThemeColors.Get("TextSecondary", Colors.Gray)
        };

    private View CreateChip(CapsuleBreadcrumbSegment seg)
    {
        var label = new Label
        {
            Text = seg.Title,
            FontSize = 13,
            FontAttributes = seg.IsActive ? FontAttributes.Bold : FontAttributes.None,
            TextColor = seg.IsActive
                ? ThemeColors.Get("Accent", Colors.DodgerBlue)
                : ThemeColors.Get("TextPrimary", Colors.Black),
            VerticalTextAlignment = TextAlignment.Center,
            Margin = seg.ShowClose ? new Thickness(0, 0, 4, 0) : new Thickness(0),
            InputTransparent = true
        };

        var row = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children = { label }
        };

        var chip = new Border
        {
            MinimumHeightRequest = 28,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(12, 5, seg.ShowClose ? 6 : 12, 5),
            StrokeThickness = 1,
            Stroke = seg.IsActive
                ? ThemeColors.Get("Accent", Colors.DodgerBlue)
                : Colors.Transparent,
            BackgroundColor = seg.IsActive
                ? ThemeColors.Get("AccentLight", Color.FromArgb("#DBEAFE"))
                : Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = row
        };

        if (seg.ShowClose)
        {
            var closeIcon = new SymbolIcon(Symbol.Close)
            {
                IconSize = 10,
                Foreground = ThemeColors.Get("TextSecondary", Colors.Gray),
                InputTransparent = true,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
            var close = new Border
            {
                WidthRequest = 18,
                HeightRequest = 18,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 4 },
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Center,
                Content = closeIcon
            };
            var closeTap = new TapGestureRecognizer();
            closeTap.Tapped += (_, _) =>
                SegmentCloseClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(seg));
            close.GestureRecognizers.Add(closeTap);
            ListRowChrome.WireHover(close, () =>
            {
                var hovered = ListRowChrome.GetIsHovered(close);
                close.BackgroundColor = hovered
                    ? ThemeColors.Get("AccentLight", Color.FromArgb("#DBEAFE"))
                    : Colors.Transparent;
                closeIcon.Foreground = hovered
                    ? ThemeColors.Get("Accent", Colors.DodgerBlue)
                    : ThemeColors.Get("TextSecondary", Colors.Gray);
            });
            ToolTipProperties.SetText(close, "关闭");
            row.Children.Add(close);
        }

        if (seg.IsClickable)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!seg.IsActive)
                    NavigateTo(seg);
                SegmentClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(seg));
            };
            chip.GestureRecognizers.Add(tap);
            ListRowChrome.WireHover(chip, () =>
            {
                if (seg.IsActive)
                {
                    chip.BackgroundColor = ThemeColors.Get("AccentLight", Color.FromArgb("#DBEAFE"));
                    return;
                }
                chip.BackgroundColor = ListRowChrome.GetIsHovered(chip)
                    ? ThemeColors.Get("ControlFillHover", Color.FromArgb("#0A000000"))
                    : Colors.Transparent;
            });
        }

        return chip;
    }
}
