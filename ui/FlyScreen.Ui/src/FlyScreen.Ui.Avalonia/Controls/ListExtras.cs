using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class PageIndexChangedEventArgs : EventArgs
{
    public PageIndexChangedEventArgs(int oldValue, int newValue) { OldValue = oldValue; NewValue = newValue; }
    public int OldValue { get; }
    public int NewValue { get; }
}

public class PaginationBar : StackPanel
{
    public static readonly StyledProperty<int> PageIndexProperty =
        AvaloniaProperty.Register<PaginationBar, int>(nameof(PageIndex), 1);
    public static readonly StyledProperty<int> PageCountProperty =
        AvaloniaProperty.Register<PaginationBar, int>(nameof(PageCount), 1);
    public static readonly StyledProperty<int> PageSizeProperty =
        AvaloniaProperty.Register<PaginationBar, int>(nameof(PageSize), 10);
    public static readonly StyledProperty<int> TotalCountProperty =
        AvaloniaProperty.Register<PaginationBar, int>(nameof(TotalCount));
    public static readonly StyledProperty<int> MaxPageButtonsProperty =
        AvaloniaProperty.Register<PaginationBar, int>(nameof(MaxPageButtons), 7);
    private int _lastPageIndex = 1;
    private bool _syncing;

    public PaginationBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 2;
        Rebuild();
    }

    public int PageIndex { get => GetValue(PageIndexProperty); set => SetValue(PageIndexProperty, value); }
    public int PageCount { get => GetValue(PageCountProperty); set => SetValue(PageCountProperty, value); }
    public int PageSize { get => GetValue(PageSizeProperty); set => SetValue(PageSizeProperty, value); }
    public int TotalCount { get => GetValue(TotalCountProperty); set => SetValue(TotalCountProperty, value); }
    public int MaxPageButtons { get => GetValue(MaxPageButtonsProperty); set => SetValue(MaxPageButtonsProperty, value); }
    public event EventHandler<PageIndexChangedEventArgs>? PageIndexChanged;

    public void SyncFromTotal(int totalCount, int pageSize)
    {
        _syncing = true;
        TotalCount = Math.Max(0, totalCount);
        PageSize = Math.Max(1, pageSize);
        PageCount = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        PageIndex = Math.Clamp(PageIndex, 1, PageCount);
        _syncing = false;
        Rebuild();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PageIndexProperty && change.Property != PageCountProperty &&
            change.Property != PageSizeProperty && change.Property != TotalCountProperty &&
            change.Property != MaxPageButtonsProperty) return;
        var old = _lastPageIndex;
        var next = Math.Clamp(PageIndex, 1, Math.Max(1, PageCount));
        if (next != PageIndex) SetCurrentValue(PageIndexProperty, next);
        _lastPageIndex = next;
        Rebuild();
        if (!_syncing && change.Property == PageIndexProperty && old != next)
            PageIndexChanged?.Invoke(this, new PageIndexChangedEventArgs(old, next));
    }

    private void Rebuild()
    {
        Children.Clear();
        var prev = new Button { Content = "‹", IsEnabled = PageIndex > 1, MinWidth = 32 };
        prev.Click += (_, _) => PageIndex--;
        Children.Add(prev);
        foreach (var token in BuildPageTokens(PageIndex, Math.Max(1, PageCount), Math.Max(3, MaxPageButtons)))
        {
            if (token < 0)
            {
                Children.Add(new global::Avalonia.Controls.TextBlock { Text = "…", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
                continue;
            }
            var page = token;
            var button = new Button { Content = page.ToString(), MinWidth = 32, IsEnabled = page != PageIndex };
            button.Click += (_, _) => PageIndex = page;
            Children.Add(button);
        }
        var next = new Button { Content = "›", IsEnabled = PageIndex < PageCount, MinWidth = 32 };
        next.Click += (_, _) => PageIndex++;
        Children.Add(next);
    }

    internal static IEnumerable<int> BuildPageTokens(int current, int count, int max)
    {
        if (count <= max) { for (var i = 1; i <= count; i++) yield return i; yield break; }
        var side = Math.Max(1, (max - 3) / 2);
        var start = Math.Max(2, current - side);
        var end = Math.Min(count - 1, current + side);
        if (current <= side + 2) end = Math.Min(count - 1, max - 2);
        if (count - current <= side + 1) start = Math.Max(2, count - (max - 3));
        yield return 1;
        if (start > 2) yield return -1;
        for (var i = start; i <= end; i++) yield return i;
        if (end < count - 1) yield return -1;
        yield return count;
    }
}

public class DynamicScrollBar : ScrollBar
{
    public event EventHandler? ScrollBarInteracted;
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); ScrollBarInteracted?.Invoke(this, EventArgs.Empty); }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { base.OnPointerWheelChanged(e); ScrollBarInteracted?.Invoke(this, EventArgs.Empty); }
}

public class DynamicScrollViewer : ScrollViewer
{
    public static readonly DirectProperty<DynamicScrollViewer, bool> IsScrollingProperty =
        AvaloniaProperty.RegisterDirect<DynamicScrollViewer, bool>(nameof(IsScrolling), o => o.IsScrolling);
    private readonly DispatcherTimer _idleTimer;
    private bool _isScrolling;

    public DynamicScrollViewer()
    {
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _idleTimer.Tick += (_, _) => { _idleTimer.Stop(); IsScrolling = false; };
        ScrollChanged += (_, _) => { IsScrolling = true; _idleTimer.Stop(); _idleTimer.Start(); };
    }

    public bool IsScrolling { get => _isScrolling; private set => SetAndRaise(IsScrollingProperty, ref _isScrolling, value); }
    public event EventHandler? ScrollBarInteracted;
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ScrollBarInteracted?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>WrapPanel API 近似；Avalonia 容器复用由 ItemsControl 虚拟化策略负责。</summary>
public class VirtualizingWrapPanel : WrapPanel
{
}

public static class VirtualizingPanelHelpers
{
    public static readonly AttachedProperty<bool> IsVirtualizingProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("IsVirtualizing", true);
    public static bool GetIsVirtualizing(AvaloniaObject element) => element.GetValue(IsVirtualizingProperty);
    public static void SetIsVirtualizing(AvaloniaObject element, bool value) => element.SetValue(IsVirtualizingProperty, value);
}
