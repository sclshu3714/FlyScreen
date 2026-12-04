using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Controls;

/// <summary>工具条按钮显示模式。</summary>
public enum ToolBarDisplayMode
{
    /// <summary>始终图标 + 文本。</summary>
    IconAndText,

    /// <summary>始终仅图标（无图标的项仍显示文本）。</summary>
    IconOnly,

    /// <summary>
    /// 很宽：图标+文字；显示不全：隐藏文字只留图标；图标仍不全：再挤入「更多」。
    /// 主条在收窄后保持仅图标，溢出菜单内仍为图标+文字。
    /// </summary>
    Auto
}

/// <summary>
/// 工具条：组合多项基础控件，支持左/右停靠与溢出「更多」。
/// </summary>
[TemplatePart(Name = "PART_LeftHost", Type = typeof(Panel))]
[TemplatePart(Name = "PART_RightHost", Type = typeof(Panel))]
[TemplatePart(Name = "PART_MoreButton", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_OverflowPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_OverflowHost", Type = typeof(Panel))]
[ContentProperty(nameof(Items))]
public class ToolBar : Control
{
    private Panel? _leftHost;
    private Panel? _rightHost;
    private Panel? _overflowHost;
    private ToggleButton? _moreButton;
    private Popup? _overflowPopup;
    private bool _layoutScheduled;
    private bool _isRelayouting;
    private double _lastLayoutWidth = double.NaN;
    private readonly List<ToolBarItem> _ordered = new();

    static ToolBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ToolBar),
            new FrameworkPropertyMetadata(typeof(ToolBar)));
    }

    public ToolBar()
    {
        Items = new ObservableCollection<ToolBarItem>();
        Items.CollectionChanged += OnItemsChanged;
        SizeChanged += OnToolBarSizeChanged;
        Loaded += (_, _) => ScheduleLayout(force: true);
    }

    public ObservableCollection<ToolBarItem> Items { get; }

    public static readonly DependencyProperty DisplayModeProperty =
        DependencyProperty.Register(nameof(DisplayMode), typeof(ToolBarDisplayMode), typeof(ToolBar),
            new FrameworkPropertyMetadata(ToolBarDisplayMode.Auto, OnLayoutAffectingChanged));

    public static readonly DependencyProperty ButtonAppearanceProperty =
        DependencyProperty.Register(nameof(ButtonAppearance), typeof(ControlAppearance), typeof(ToolBar),
            new FrameworkPropertyMetadata(ControlAppearance.Transparent, OnAppearanceChanged));

    public static readonly DependencyProperty IsOverflowOpenProperty =
        DependencyProperty.Register(nameof(IsOverflowOpen), typeof(bool), typeof(ToolBar),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnOverflowOpenChanged));

    public static readonly DependencyProperty HasOverflowProperty =
        DependencyProperty.Register(nameof(HasOverflow), typeof(bool), typeof(ToolBar),
            new PropertyMetadata(false));

    /// <summary>附加属性：任意元素在工具条中的停靠（若直接放非 ToolBarItem 时使用）。</summary>
    public static readonly DependencyProperty DockProperty =
        DependencyProperty.RegisterAttached(
            "Dock",
            typeof(ToolBarItemDock),
            typeof(ToolBar),
            new FrameworkPropertyMetadata(ToolBarItemDock.Left));

    public ToolBarDisplayMode DisplayMode
    {
        get => (ToolBarDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    /// <summary>统一工具条按钮外观。</summary>
    public ControlAppearance ButtonAppearance
    {
        get => (ControlAppearance)GetValue(ButtonAppearanceProperty);
        set => SetValue(ButtonAppearanceProperty, value);
    }

    public bool IsOverflowOpen
    {
        get => (bool)GetValue(IsOverflowOpenProperty);
        set => SetValue(IsOverflowOpenProperty, value);
    }

    public bool HasOverflow
    {
        get => (bool)GetValue(HasOverflowProperty);
        private set => SetValue(HasOverflowProperty, value);
    }

    public static void SetDock(DependencyObject element, ToolBarItemDock value) =>
        element.SetValue(DockProperty, value);

    public static ToolBarItemDock GetDock(DependencyObject element) =>
        (ToolBarItemDock)element.GetValue(DockProperty);

    public override void OnApplyTemplate()
    {
        if (_moreButton is not null)
            _moreButton.Checked -= OnMoreChecked;
        if (_overflowPopup is not null)
            _overflowPopup.Closed -= OnPopupClosed;

        base.OnApplyTemplate();

        _leftHost = GetTemplateChild("PART_LeftHost") as Panel;
        _rightHost = GetTemplateChild("PART_RightHost") as Panel;
        _overflowHost = GetTemplateChild("PART_OverflowHost") as Panel;
        _moreButton = GetTemplateChild("PART_MoreButton") as ToggleButton;
        _overflowPopup = GetTemplateChild("PART_OverflowPopup") as Popup;

        if (_moreButton is not null)
            _moreButton.Checked += OnMoreChecked;
        if (_overflowPopup is not null)
            _overflowPopup.Closed += OnPopupClosed;

        RebuildHosts();
        ScheduleLayout(force: true);
    }

    private void OnToolBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 仅宽度变化影响溢出；高度变化多半是本控件改 ShowContent 引起，勿再入布局
        if (!e.WidthChanged)
            return;
        ScheduleLayout();
    }

    private void OnMoreChecked(object sender, RoutedEventArgs e) =>
        IsOverflowOpen = _moreButton?.IsChecked == true;

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        IsOverflowOpen = false;
        if (_moreButton is not null)
            _moreButton.IsChecked = false;
    }

    private static void OnOverflowOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToolBar bar) return;
        var open = (bool)e.NewValue!;
        if (bar._overflowPopup is not null)
            bar._overflowPopup.IsOpen = open;
        if (bar._moreButton is not null)
            bar._moreButton.IsChecked = open;
    }

    private static void OnLayoutAffectingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ToolBar bar)
            bar.ScheduleLayout(force: true);
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ToolBar bar)
            bar.ApplyAppearance();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildHosts();
        ScheduleLayout(force: true);
    }

    private void RebuildHosts()
    {
        _ordered.Clear();
        _ordered.AddRange(Items);

        _leftHost?.Children.Clear();
        _rightHost?.Children.Clear();
        _overflowHost?.Children.Clear();

        foreach (var item in Items)
        {
            DetachFromParent(item);
            item.IsInOverflow = false;
            if (item.Dock == ToolBarItemDock.Left)
                _leftHost?.Children.Add(item);
            else
                _rightHost?.Children.Add(item);
        }

        ApplyAppearance();
    }

    private static void DetachFromParent(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, element):
                decorator.Child = null;
                break;
            case ContentControl cc when ReferenceEquals(cc.Content, element):
                cc.Content = null;
                break;
        }
    }

    private void ApplyAppearance()
    {
        foreach (var item in Items)
            item.SetCurrentValue(Control.BackgroundProperty, DependencyProperty.UnsetValue);
        // 外观由 ToolBarItem 模板绑定 ToolBar.ButtonAppearance（RelativeSource）
    }

    private void ScheduleLayout(bool force = false)
    {
        if (_isRelayouting)
            return;

        if (!force && !double.IsNaN(_lastLayoutWidth) &&
            Math.Abs(ActualWidth - _lastLayoutWidth) < 0.5)
            return;

        if (_layoutScheduled)
            return;

        _layoutScheduled = true;
        Dispatcher.BeginInvoke(() =>
        {
            _layoutScheduled = false;
            Relayout();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Relayout()
    {
        if (_isRelayouting)
            return;
        if (!IsLoaded || _leftHost is null || _rightHost is null || ActualWidth <= 0)
            return;

        _isRelayouting = true;
        try
        {
            var moreWidth = MeasureMoreButtonWidth();
            var available = Math.Max(0, ActualWidth - Padding.Left - Padding.Right);

            var left = Items.Where(i => i.Dock == ToolBarItemDock.Left).ToList();
            var right = Items.Where(i => i.Dock == ToolBarItemDock.Right).ToList();

            // 复位：按 Items 原序清空再挂回主区（禁止 Add 追加，否则右区进出溢出后顺序会乱）
            foreach (var item in Items)
            {
                item.IsInOverflow = false;
                item.Visibility = Visibility.Visible;
            }

            RebuildMainHosts(left, right, includeOverflowed: true);

            switch (DisplayMode)
            {
                case ToolBarDisplayMode.IconOnly:
                    ApplyShowContent(Items, iconOnly: true);
                    OverflowUntilFits(left, right, available, moreWidth, keepIconOnly: true);
                    break;

                case ToolBarDisplayMode.IconAndText:
                    ApplyShowContent(Items, iconOnly: false);
                    OverflowUntilFits(left, right, available, moreWidth, keepIconOnly: false);
                    break;

                default: // Auto：宽→图文；不够→仅图标；仍不够→更多（主条不回切图文）
                {
                    // 1) 尽量图标+文字
                    ApplyShowContent(Items, iconOnly: false);
                    if (MeasureVisibleWidth(left, right) <= available)
                        break;

                    // 2) 显示不全：隐藏文字，只留图标
                    ApplyShowContent(Items, iconOnly: true);
                    if (MeasureVisibleWidth(left, right) <= available)
                        break;

                    // 3) 图标也排不下：挤入更多，主条继续仅图标
                    OverflowUntilFits(left, right, available, moreWidth, keepIconOnly: true);
                    break;
                }
            }

            var hasOverflow = Items.Any(i => i.IsInOverflow);
            HasOverflow = hasOverflow;
            if (!hasOverflow)
                IsOverflowOpen = false;
            if (_moreButton is not null)
                _moreButton.Visibility = hasOverflow ? Visibility.Visible : Visibility.Collapsed;

            // 主区 / 溢出区均按原序重建：右区溢出从左挤入，加宽时从左起回到原位
            RebuildMainHosts(left, right, includeOverflowed: false);
            RebuildOverflowHost();

            _lastLayoutWidth = ActualWidth;
        }
        finally
        {
            _isRelayouting = false;
        }
    }

    private void OverflowUntilFits(
        List<ToolBarItem> left,
        List<ToolBarItem> right,
        double available,
        double moreWidth,
        bool keepIconOnly)
    {
        ApplyShowContent(Items, keepIconOnly);
        UpdateLayoutPass();

        // 先看是否需要溢出：若全量已超出 available，循环挪出直到 (可见宽 + more) <= available
        while (true)
        {
            var visibleLeft = left.Where(i => !i.IsInOverflow).ToList();
            var visibleRight = right.Where(i => !i.IsInOverflow).ToList();
            var hasOverflow = Items.Any(i => i.IsInOverflow);
            var contentWidth = MeasureVisibleWidth(visibleLeft, visibleRight);

            // 尚未溢出时：若 content 已超可用宽，下一次必出 more，预算先扣 more
            var budget = hasOverflow || contentWidth > available
                ? available - moreWidth
                : available;

            if (contentWidth <= budget)
                break;

            var victim = PickOverflowVictim(visibleLeft, visibleRight);
            if (victim is null)
                break;

            victim.IsInOverflow = true;
            victim.Visibility = Visibility.Collapsed; // 暂藏，避免仍占主条宽度
            ApplyShowContent(Items.Where(i => !i.IsInOverflow), keepIconOnly);
            UpdateLayoutPass();
        }
    }

    private static ToolBarItem? PickOverflowVictim(List<ToolBarItem> visibleLeft, List<ToolBarItem> visibleRight)
    {
        if (visibleLeft.Count == 0 && visibleRight.Count == 0)
            return null;
        if (visibleLeft.Count == 0)
            return visibleRight[0]; // 右区：从左往右挤入更多
        if (visibleRight.Count == 0)
            return visibleLeft[^1]; // 左区：从右往左挤入更多

        // 混合：哪边多挤哪边；一样多挤右（右区仍从左开始）
        if (visibleLeft.Count > visibleRight.Count)
            return visibleLeft[^1];
        return visibleRight[0];
    }

    /// <summary>按 Items 原序重建左右主区，保证右区进出溢出后相对顺序不变。</summary>
    private void RebuildMainHosts(
        IReadOnlyList<ToolBarItem> left,
        IReadOnlyList<ToolBarItem> right,
        bool includeOverflowed)
    {
        _leftHost?.Children.Clear();
        _rightHost?.Children.Clear();

        if (_leftHost is not null)
        {
            foreach (var item in left)
            {
                if (!includeOverflowed && item.IsInOverflow)
                    continue;
                DetachFromParent(item);
                item.Visibility = Visibility.Visible;
                _leftHost.Children.Add(item);
            }
        }

        if (_rightHost is not null)
        {
            foreach (var item in right)
            {
                if (!includeOverflowed && item.IsInOverflow)
                    continue;
                DetachFromParent(item);
                item.Visibility = Visibility.Visible;
                _rightHost.Children.Add(item);
            }
        }
    }

    private void RebuildOverflowHost()
    {
        if (_overflowHost is null)
            return;

        _overflowHost.Children.Clear();
        foreach (var item in Items.Where(i => i.IsInOverflow))
        {
            DetachFromParent(item);
            item.ShowContent = true;
            item.Visibility = Visibility.Visible;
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

            // iconOnly：有图标则藏文本；无图标仍显示文本
            var show = !iconOnly || !item.CanCollapseToIcon;
            if (item.ShowContent != show)
                item.ShowContent = show;
            item.InvalidateMeasure();
        }
    }

    private double MeasureVisibleWidth(IEnumerable<ToolBarItem> left, IEnumerable<ToolBarItem> right)
    {
        UpdateLayoutPass();
        return left.Where(i => !i.IsInOverflow).Sum(MeasureItem)
             + right.Where(i => !i.IsInOverflow).Sum(MeasureItem);
    }

    private static double MeasureItem(ToolBarItem item)
    {
        if (item.IsInOverflow)
            return 0;

        // 强制按当前 ShowContent 重测，避免沿用收窄前的 ActualWidth
        item.InvalidateMeasure();
        item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = item.DesiredSize.Width;
        if (w < 0 || double.IsNaN(w))
            w = 0;
        return w + item.Margin.Left + item.Margin.Right;
    }

    private double MeasureMoreButtonWidth()
    {
        // 模板固定 32 宽；勿临时改 Visibility，否则会触发 SizeChanged 死循环
        if (_moreButton is null)
            return 40;
        return 32 + _moreButton.Margin.Left + _moreButton.Margin.Right;
    }

    private void UpdateLayoutPass()
    {
        _leftHost?.UpdateLayout();
        _rightHost?.UpdateLayout();
    }

}
