using Microsoft.Maui.Layouts;

namespace FlyScreen.Ui.Maui.Controls;

public sealed class PageIndexChangedEventArgs : EventArgs
{
    public PageIndexChangedEventArgs(int oldValue, int newValue) { OldValue = oldValue; NewValue = newValue; }
    public int OldValue { get; }
    public int NewValue { get; }
}

public class PaginationBar : HorizontalStackLayout
{
    public static readonly BindableProperty PageIndexProperty =
        BindableProperty.Create(nameof(PageIndex), typeof(int), typeof(PaginationBar), 1, BindingMode.TwoWay, propertyChanged: Changed);
    public static readonly BindableProperty PageCountProperty =
        BindableProperty.Create(nameof(PageCount), typeof(int), typeof(PaginationBar), 1, propertyChanged: Changed);
    public static readonly BindableProperty PageSizeProperty =
        BindableProperty.Create(nameof(PageSize), typeof(int), typeof(PaginationBar), 10, propertyChanged: Changed);
    public static readonly BindableProperty TotalCountProperty =
        BindableProperty.Create(nameof(TotalCount), typeof(int), typeof(PaginationBar), 0, propertyChanged: Changed);
    public static readonly BindableProperty MaxPageButtonsProperty =
        BindableProperty.Create(nameof(MaxPageButtons), typeof(int), typeof(PaginationBar), 7, propertyChanged: Changed);
    private int _lastPageIndex = 1;
    private bool _syncing;

    public PaginationBar()
    {
        Spacing = 2;
        Rebuild();
    }

    public int PageIndex { get => (int)GetValue(PageIndexProperty); set => SetValue(PageIndexProperty, value); }
    public int PageCount { get => (int)GetValue(PageCountProperty); set => SetValue(PageCountProperty, value); }
    public int PageSize { get => (int)GetValue(PageSizeProperty); set => SetValue(PageSizeProperty, value); }
    public int TotalCount { get => (int)GetValue(TotalCountProperty); set => SetValue(TotalCountProperty, value); }
    public int MaxPageButtons { get => (int)GetValue(MaxPageButtonsProperty); set => SetValue(MaxPageButtonsProperty, value); }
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

    private static void Changed(BindableObject bindable, object oldValue, object newValue)
    {
        var bar = (PaginationBar)bindable;
        var old = bar._lastPageIndex;
        var next = Math.Clamp(bar.PageIndex, 1, Math.Max(1, bar.PageCount));
        if (next != bar.PageIndex) bar.PageIndex = next;
        bar._lastPageIndex = next;
        bar.Rebuild();
        if (!bar._syncing && old != next) bar.PageIndexChanged?.Invoke(bar, new PageIndexChangedEventArgs(old, next));
    }

    private void Rebuild()
    {
        Children.Clear();
        var prev = new Microsoft.Maui.Controls.Button { Text = "‹", IsEnabled = PageIndex > 1, WidthRequest = 34, Padding = 0 };
        prev.Clicked += (_, _) => PageIndex--;
        Children.Add(prev);
        foreach (var token in BuildPageTokens(PageIndex, Math.Max(1, PageCount), Math.Max(3, MaxPageButtons)))
        {
            if (token < 0) { Children.Add(new Label { Text = "…", VerticalTextAlignment = TextAlignment.Center }); continue; }
            var page = token;
            var button = new Button { Text = page.ToString(), IsEnabled = page != PageIndex, Padding = new Thickness(8, 4), MinimumWidthRequest = 34 };
            button.Clicked += (_, _) => PageIndex = page;
            Children.Add(button);
        }
        var next = new Microsoft.Maui.Controls.Button { Text = "›", IsEnabled = PageIndex < PageCount, WidthRequest = 34, Padding = 0 };
        next.Clicked += (_, _) => PageIndex++;
        Children.Add(next);
    }

    private static IEnumerable<int> BuildPageTokens(int current, int count, int max)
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

/// <summary>MAUI Slider 实现的动态滚动条近似。</summary>
public class DynamicScrollBar : Slider
{
    public event EventHandler? ScrollBarInteracted;
    public DynamicScrollBar()
    {
        DragStarted += (_, _) => ScrollBarInteracted?.Invoke(this, EventArgs.Empty);
        ValueChanged += (_, _) => ScrollBarInteracted?.Invoke(this, EventArgs.Empty);
    }
}

public class DynamicScrollViewer : ScrollView
{
    private CancellationTokenSource? _idle;
    public static readonly BindableProperty IsScrollingProperty =
        BindableProperty.Create(nameof(IsScrolling), typeof(bool), typeof(DynamicScrollViewer), false, defaultBindingMode: BindingMode.OneWayToSource);
    public bool IsScrolling { get => (bool)GetValue(IsScrollingProperty); private set => SetValue(IsScrollingProperty, value); }
    public event EventHandler? ScrollBarInteracted;

    public DynamicScrollViewer()
    {
        Scrolled += async (_, _) =>
        {
            IsScrolling = true;
            ScrollBarInteracted?.Invoke(this, EventArgs.Empty);
            _idle?.Cancel();
            var cts = _idle = new CancellationTokenSource();
            try
            {
                await Task.Delay(180, cts.Token);
                IsScrolling = false;
            }
            catch (OperationCanceledException) { }
        };
    }
}

/// <summary>MAUI FlexLayout 实现的换行面板；平台不提供独立虚拟化 Panel。</summary>
public class VirtualizingWrapPanel : FlexLayout
{
    public static readonly BindableProperty ItemWidthProperty =
        BindableProperty.Create(nameof(ItemWidth), typeof(double), typeof(VirtualizingWrapPanel), double.NaN, propertyChanged: Changed);
    public static readonly BindableProperty ItemHeightProperty =
        BindableProperty.Create(nameof(ItemHeight), typeof(double), typeof(VirtualizingWrapPanel), double.NaN, propertyChanged: Changed);

    public VirtualizingWrapPanel()
    {
        Direction = FlexDirection.Row;
        Wrap = FlexWrap.Wrap;
        AlignItems = FlexAlignItems.Start;
    }

    public double ItemWidth { get => (double)GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    public double ItemHeight { get => (double)GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }

    protected override void OnChildAdded(Element child)
    {
        base.OnChildAdded(child);
        ApplySize(child as VisualElement);
    }

    private static void Changed(BindableObject bindable, object oldValue, object newValue)
    {
        var panel = (VirtualizingWrapPanel)bindable;
        foreach (var child in panel.Children) panel.ApplySize(child as VisualElement);
    }

    private void ApplySize(VisualElement? child)
    {
        if (child is null) return;
        if (!double.IsNaN(ItemWidth)) child.WidthRequest = ItemWidth;
        if (!double.IsNaN(ItemHeight)) child.HeightRequest = ItemHeight;
    }
}

public static class VirtualizingPanelHelpers
{
    public static readonly BindableProperty IsVirtualizingProperty =
        BindableProperty.CreateAttached("IsVirtualizing", typeof(bool), typeof(VirtualizingPanelHelpers), true);
    public static bool GetIsVirtualizing(BindableObject element) => (bool)element.GetValue(IsVirtualizingProperty);
    public static void SetIsVirtualizing(BindableObject element, bool value) => element.SetValue(IsVirtualizingProperty, value);
}
