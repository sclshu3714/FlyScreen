using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 横向换行的虚拟化面板，用于 <see cref="ItemsControl.ItemsPanel"/>。
/// 需置于可提供 <see cref="IScrollInfo"/> 的 ScrollViewer 内（如 ListBox），
/// 并设置固定 <see cref="ItemWidth"/> / <see cref="ItemHeight"/>（或首项测量）。
/// </summary>
public class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    private const double Epsilon = 0.01;
    private const double DefaultCellWidth = 96;
    private const double DefaultCellHeight = 32;

    private ItemsControl? _itemsOwner;
    private Size _itemSize = new(DefaultCellWidth, DefaultCellHeight);
    private int _itemsPerRow = 1;
    private int _rowCount;
    private readonly Dictionary<int, Rect> _itemRects = new();

    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.Register(nameof(ItemHeight), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    private IItemContainerGenerator? Generator => ItemContainerGenerator;

    private int ItemIndexFromContainer(UIElement child)
    {
        if (ItemContainerGenerator is not ItemContainerGenerator generator)
            return -1;
        return generator.IndexFromContainer(child);
    }

    #region IScrollInfo

    private ScrollViewer? _scrollOwner;
    private bool _canHorizontallyScroll;
    private bool _canVerticallyScroll = true;
    private double _offsetY;

    public bool CanVerticallyScroll { get => _canVerticallyScroll; set => _canVerticallyScroll = value; }
    public bool CanHorizontallyScroll { get => _canHorizontallyScroll; set => _canHorizontallyScroll = value; }
    public double ExtentWidth { get; private set; }
    public double ExtentHeight { get; private set; }
    public double ViewportWidth { get; private set; }
    public double ViewportHeight { get; private set; }
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offsetY;
    public ScrollViewer? ScrollOwner { get => _scrollOwner; set => _scrollOwner = value; }

    public void LineUp() => SetVerticalOffset(_offsetY - ScrollLine());
    public void LineDown() => SetVerticalOffset(_offsetY + ScrollLine());
    public void LineLeft() { }
    public void LineRight() { }
    public void PageUp() => SetVerticalOffset(_offsetY - ViewportHeight);
    public void PageDown() => SetVerticalOffset(_offsetY + ViewportHeight);
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelUp() => LineUp();
    public void MouseWheelDown() => LineDown();
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        if (double.IsNaN(offset) || double.IsInfinity(offset))
            return;
        offset = Math.Max(0, Math.Min(offset, Math.Max(0, ExtentHeight - ViewportHeight)));
        if (Math.Abs(offset - _offsetY) < Epsilon)
            return;
        _offsetY = offset;
        _scrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is not UIElement child)
            return rectangle;
        var index = ItemIndexFromContainer(child);
        if (index < 0 || !_itemRects.TryGetValue(index, out var rect))
            return rectangle;
        if (rect.Top < _offsetY)
            SetVerticalOffset(rect.Top);
        else if (rect.Bottom > _offsetY + ViewportHeight)
            SetVerticalOffset(rect.Bottom - ViewportHeight);
        return rectangle;
    }

    private double ScrollLine() => _itemSize.Height > 0 ? _itemSize.Height : DefaultCellHeight;

    private void ReportScrollInfo(Size viewport, Size extent)
    {
        ViewportWidth = viewport.Width;
        ViewportHeight = viewport.Height;
        ExtentWidth = extent.Width;
        ExtentHeight = extent.Height;
        if (_offsetY > Math.Max(0, ExtentHeight - ViewportHeight))
            _offsetY = Math.Max(0, ExtentHeight - ViewportHeight);
        _scrollOwner?.InvalidateScrollInfo();
    }

    #endregion

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        if (args.Action == NotifyCollectionChangedAction.Reset)
            _itemRects.Clear();
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _itemsOwner = ItemsControl.GetItemsOwner(this);
        if (_itemsOwner is null || _itemsOwner.Items.Count == 0)
        {
            ReportScrollInfo(CleanSize(availableSize), new Size(0, 0));
            return CleanSize(availableSize);
        }

        var itemCount = _itemsOwner.Items.Count;
        var viewport = CleanSize(availableSize);
        _itemSize = ResolveItemSize(viewport, itemCount);
        ComputeGridMetrics(ResolveContentWidth(viewport.Width, itemCount), itemCount);

        var extent = new Size(
            Math.Min(ResolveContentWidth(viewport.Width, itemCount), _itemsPerRow * _itemSize.Width),
            _rowCount * _itemSize.Height);
        ReportScrollInfo(viewport, extent);

        if (!GetIsVirtualizing(_itemsOwner))
            MeasureRange(0, itemCount - 1);
        else
            MeasureVirtualized(viewport, itemCount);

        // IScrollInfo：回报视口尺寸，Extent 走 ScrollInfo
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            var index = ItemIndexFromContainer(child);
            if (index < 0 || !_itemRects.TryGetValue(index, out var rect))
                continue;
            // 逻辑坐标 → 视口坐标
            child.Arrange(new Rect(rect.X, rect.Y - _offsetY, rect.Width, rect.Height));
        }

        return finalSize;
    }

    private static Size CleanSize(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? DefaultCellWidth * 4 : Math.Max(0, availableSize.Width),
        double.IsInfinity(availableSize.Height) ? DefaultCellHeight * 6 : Math.Max(0, availableSize.Height));

    private Size ResolveItemSize(Size availableSize, int itemCount)
    {
        var w = ItemWidth;
        var h = ItemHeight;
        if ((!double.IsNaN(w) && w > 0) && (!double.IsNaN(h) && h > 0))
            return new Size(w, h);

        if (itemCount > 0)
        {
            var measured = MeasureSampleItem(availableSize);
            if (!double.IsNaN(w) && w > 0) measured.Width = w;
            if (!double.IsNaN(h) && h > 0) measured.Height = h;
            w = measured.Width;
            h = measured.Height;
        }

        if (double.IsNaN(w) || w <= 0) w = DefaultCellWidth;
        if (double.IsNaN(h) || h <= 0) h = DefaultCellHeight;
        return new Size(w, h);
    }

    private Size MeasureSampleItem(Size availableSize)
    {
        if (Generator is not { } generator)
            return new Size(DefaultCellWidth, DefaultCellHeight);

        var pos = generator.GeneratorPositionFromIndex(0);
        using var start = generator.StartAt(pos, GeneratorDirection.Forward, true);
        if (generator.GenerateNext(out var isNew) is not UIElement child)
            return new Size(DefaultCellWidth, DefaultCellHeight);
        if (isNew)
            AddInternalChild(child);
        child.Measure(new Size(
            double.IsNaN(ItemWidth) || ItemWidth <= 0 ? availableSize.Width : ItemWidth,
            double.IsNaN(ItemHeight) || ItemHeight <= 0 ? double.PositiveInfinity : ItemHeight));
        var size = child.DesiredSize;
        try
        {
            var removePos = generator.GeneratorPositionFromIndex(0);
            if (removePos.Offset == 0 && removePos.Index >= 0)
                generator.Remove(removePos, 1);
        }
        catch (ArgumentException)
        {
            // ignore
        }

        if (InternalChildren.Count > 0)
            RemoveInternalChildRange(InternalChildren.Count - 1, 1);
        return size.Width > 0 && size.Height > 0 ? size : new Size(DefaultCellWidth, DefaultCellHeight);
    }

    private static double ResolveContentWidth(double availableWidth, int itemCount) =>
        availableWidth <= 0
            ? DefaultCellWidth * Math.Max(1, Math.Min(itemCount, 4))
            : availableWidth;

    private void ComputeGridMetrics(double contentWidth, int itemCount)
    {
        _itemsPerRow = Math.Max(1, (int)Math.Floor((contentWidth + Epsilon) / _itemSize.Width));
        _rowCount = itemCount == 0 ? 0 : (int)Math.Ceiling(itemCount / (double)_itemsPerRow);
    }

    private void MeasureVirtualized(Size availableSize, int itemCount)
    {
        var (cacheBeforePx, cacheAfterPx) = VirtualizingPanelHelpers.GetCachePixels(_itemsOwner!, _itemSize.Height);
        var firstRow = (int)Math.Floor(Math.Max(0, _offsetY - cacheBeforePx) / _itemSize.Height);
        var lastRow = (int)Math.Floor((_offsetY + availableSize.Height + cacheAfterPx - Epsilon) / _itemSize.Height);
        lastRow = Math.Max(0, Math.Min(lastRow, Math.Max(0, _rowCount - 1)));
        firstRow = Math.Max(0, Math.Min(firstRow, lastRow));

        var firstIndex = firstRow * _itemsPerRow;
        var lastIndex = Math.Min(itemCount - 1, (lastRow + 1) * _itemsPerRow - 1);
        MeasureRange(firstIndex, lastIndex);
    }

    private void MeasureRange(int firstIndex, int lastIndex)
    {
        _itemRects.Clear();
        if (Generator is not { } generator || lastIndex < firstIndex)
            return;

        var startPos = generator.GeneratorPositionFromIndex(firstIndex);
        using var start = generator.StartAt(startPos, GeneratorDirection.Forward, true);
        for (var index = firstIndex; index <= lastIndex; index++)
        {
            if (generator.GenerateNext(out var isNew) is not UIElement child)
                break;
            if (isNew)
            {
                AddInternalChild(child);
                generator.PrepareItemContainer(child);
            }

            child.Measure(new Size(_itemSize.Width, _itemSize.Height));
            _itemRects[index] = RectForIndex(index);
        }

        RemoveOutOfRangeChildren(firstIndex, lastIndex);
    }

    private Rect RectForIndex(int index)
    {
        var row = index / _itemsPerRow;
        var col = index % _itemsPerRow;
        return new Rect(col * _itemSize.Width, row * _itemSize.Height, _itemSize.Width, _itemSize.Height);
    }

    private void RemoveOutOfRangeChildren(int firstIndex, int lastIndex)
    {
        if (Generator is not { } generator)
            return;

        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            if (InternalChildren[i] is not UIElement child)
                continue;
            var itemIndex = ItemIndexFromContainer(child);
            if (itemIndex >= firstIndex && itemIndex <= lastIndex)
                continue;

            if (itemIndex >= 0)
            {
                try
                {
                    var pos = generator.GeneratorPositionFromIndex(itemIndex);
                    if (pos.Offset == 0 && pos.Index >= 0)
                        generator.Remove(pos, 1);
                }
                catch (ArgumentException)
                {
                    // 容器已与生成器脱节，仅移除可视子项
                }
            }

            RemoveInternalChildRange(i, 1);
        }
    }
}
