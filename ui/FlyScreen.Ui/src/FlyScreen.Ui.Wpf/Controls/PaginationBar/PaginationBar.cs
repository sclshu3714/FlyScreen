using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

/// <summary>底部分页条：页码胶囊 + 左右翻页，供 ListView / DataGrid / TreeGrid 挂接。</summary>
[TemplatePart(Name = "PART_PagesHost", Type = typeof(Panel))]
[TemplatePart(Name = "PART_PrevButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_NextButton", Type = typeof(System.Windows.Controls.Button))]
public class PaginationBar : Control
{
    private Panel? _pagesHost;
    private System.Windows.Controls.Button? _prev;
    private System.Windows.Controls.Button? _next;
    private bool _updating;

    static PaginationBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PaginationBar),
            new FrameworkPropertyMetadata(typeof(PaginationBar)));
    }

    public static readonly DependencyProperty PageIndexProperty =
        DependencyProperty.Register(nameof(PageIndex), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingChanged));

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(1, OnPagingChanged));

    public static readonly DependencyProperty PageSizeProperty =
        DependencyProperty.Register(nameof(PageSize), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(10, OnPagingChanged));

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(0, OnPagingChanged));

    public static readonly DependencyProperty MaxPageButtonsProperty =
        DependencyProperty.Register(nameof(MaxPageButtons), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(7, OnPagingChanged));

    public static readonly RoutedEvent PageIndexChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(PageIndexChanged), RoutingStrategy.Bubble,
            typeof(RoutedPropertyChangedEventHandler<int>), typeof(PaginationBar));

    public int PageIndex
    {
        get => (int)GetValue(PageIndexProperty);
        set => SetValue(PageIndexProperty, value);
    }

    public int PageCount
    {
        get => (int)GetValue(PageCountProperty);
        set => SetValue(PageCountProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public int TotalCount
    {
        get => (int)GetValue(TotalCountProperty);
        set => SetValue(TotalCountProperty, value);
    }

    public int MaxPageButtons
    {
        get => (int)GetValue(MaxPageButtonsProperty);
        set => SetValue(MaxPageButtonsProperty, value);
    }

    public event RoutedPropertyChangedEventHandler<int> PageIndexChanged
    {
        add => AddHandler(PageIndexChangedEvent, value);
        remove => RemoveHandler(PageIndexChangedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        if (_prev is not null) _prev.Click -= OnPrevClick;
        if (_next is not null) _next.Click -= OnNextClick;

        base.OnApplyTemplate();

        _pagesHost = GetTemplateChild("PART_PagesHost") as Panel;
        _prev = GetTemplateChild("PART_PrevButton") as System.Windows.Controls.Button;
        _next = GetTemplateChild("PART_NextButton") as System.Windows.Controls.Button;
        if (_prev is not null) _prev.Click += OnPrevClick;
        if (_next is not null) _next.Click += OnNextClick;
        Rebuild();
    }

    /// <summary>根据总数与页大小重算页数并夹紧当前页。</summary>
    public void SyncFromTotal(int totalCount, int pageSize)
    {
        _updating = true;
        try
        {
            TotalCount = Math.Max(0, totalCount);
            PageSize = Math.Max(1, pageSize);
            var pages = TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);
            PageCount = Math.Max(1, pages);
            if (PageIndex > PageCount) PageIndex = PageCount;
            if (PageIndex < 1) PageIndex = 1;
        }
        finally
        {
            _updating = false;
        }

        Rebuild();
    }

    private static void OnPagingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PaginationBar bar || bar._updating) return;
        if (e.Property == PageIndexProperty)
        {
            var old = e.OldValue is int oi ? oi : 1;
            var neu = e.NewValue is int ni ? ni : 1;
            neu = Math.Clamp(neu, 1, Math.Max(1, bar.PageCount));
            if (neu != (int)e.NewValue)
            {
                bar._updating = true;
                try { bar.PageIndex = neu; }
                finally { bar._updating = false; }
            }

            bar.RaiseEvent(new RoutedPropertyChangedEventArgs<int>(old, neu, PageIndexChangedEvent));
        }

        bar.Rebuild();
    }

    private void OnPrevClick(object sender, RoutedEventArgs e)
    {
        if (PageIndex > 1) PageIndex--;
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (PageIndex < PageCount) PageIndex++;
    }

    private void Rebuild()
    {
        if (_pagesHost is null) return;
        _pagesHost.Children.Clear();

        var count = Math.Max(1, PageCount);
        var index = Math.Clamp(PageIndex, 1, count);
        if (_prev is not null) _prev.IsEnabled = index > 1;
        if (_next is not null) _next.IsEnabled = index < count;

        foreach (var token in BuildPageTokens(index, count, Math.Max(3, MaxPageButtons)))
        {
            if (token < 0)
            {
                _pagesHost.Children.Add(new TextBlock
                {
                    Text = "…",
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 4, 0),
                    Foreground = TryFindResource("TextSecondaryBrush") as System.Windows.Media.Brush
                });
                continue;
            }

            var page = token;
            var isCurrent = page == index;
            var btn = new Button
            {
                Content = page.ToString(),
                MinWidth = 32,
                MinHeight = 28,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(6),
                Appearance = isCurrent ? ControlAppearance.Primary : ControlAppearance.Transparent,
                Tag = page
            };
            btn.Click += (_, _) => PageIndex = page;
            _pagesHost.Children.Add(btn);
        }
    }

    /// <summary>生成页码序列；负数表示省略号。</summary>
    internal static IEnumerable<int> BuildPageTokens(int current, int pageCount, int maxButtons)
    {
        if (pageCount <= maxButtons)
        {
            for (var i = 1; i <= pageCount; i++) yield return i;
            yield break;
        }

        var side = Math.Max(1, (maxButtons - 3) / 2);
        var start = Math.Max(2, current - side);
        var end = Math.Min(pageCount - 1, current + side);
        if (current - 1 <= side + 1) end = Math.Min(pageCount - 1, maxButtons - 2);
        if (pageCount - current <= side + 1) start = Math.Max(2, pageCount - (maxButtons - 3));

        yield return 1;
        if (start > 2) yield return -1;
        for (var i = start; i <= end; i++) yield return i;
        if (end < pageCount - 1) yield return -1;
        yield return pageCount;
    }
}
