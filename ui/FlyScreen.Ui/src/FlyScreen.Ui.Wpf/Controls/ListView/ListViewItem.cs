using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// ListView 表格行容器：GridViewRowPresenter / 固定列 FrozenColumnsHost。
/// </summary>
[TemplatePart(Name = "PART_FrozenRow", Type = typeof(FrozenColumnsHost))]
public class ListViewItem : System.Windows.Controls.ListViewItem
{
    private FrozenColumnsHost? _frozenRow;

    static ListViewItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListViewItem),
            new FrameworkPropertyMetadata(typeof(ListViewItem)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListViewItem),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _frozenRow = GetTemplateChild("PART_FrozenRow") as FrozenColumnsHost;
        if (_frozenRow is not null)
        {
            var list = FindListView();
            if (list is not null)
            {
                _frozenRow.SetBinding(FrozenColumnsHost.HorizontalOffsetProperty, new Binding(nameof(ListView.HorizontalOffset))
                {
                    Source = list,
                    Mode = BindingMode.OneWay
                });
                _frozenRow.ShowHorizontalScrollBar = false;
            }
        }

        RebuildFrozenCells();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        RebuildFrozenCells();
    }

    private ListView? FindListView()
    {
        DependencyObject? p = this;
        while (p is not null)
        {
            if (p is ListView lv) return lv;
            p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p);
        }

        return ItemsControl.ItemsControlFromItemContainer(this) as ListView;
    }

    internal void RefreshFrozenCells() => RebuildFrozenCells();

    private void RebuildFrozenCells()
    {
        if (_frozenRow is null) return;
        var list = FindListView();
        if (list?.View is not System.Windows.Controls.GridView gv)
        {
            _frozenRow.LeftContent = _frozenRow.MiddleContent = _frozenRow.RightContent = null;
            return;
        }

        var cols = gv.Columns;
        var split = FrozenColumns.Split(cols.Count, list.LeftFrozenColumnCount, list.RightFrozenColumnCount);
        var lines = list.GridLinesVisibility;
        var item = Content;
        _frozenRow.LeftContent = split.LeftCount > 0
            ? FrozenColumnCells.BuildGridViewCellStrip(item, cols, 0, split.LeftCount, lines)
            : null;
        _frozenRow.MiddleContent = split.MiddleCount > 0
            ? FrozenColumnCells.BuildGridViewCellStrip(item, cols, split.MiddleStart, split.MiddleCount, lines)
            : null;
        _frozenRow.RightContent = split.RightCount > 0
            ? FrozenColumnCells.BuildGridViewCellStrip(item, cols, split.RightStart, split.RightCount, lines)
            : null;
        _frozenRow.ExtentWidth = FrozenColumnCells.SumWidths(cols, split.MiddleStart, split.MiddleCount,
            c => FrozenColumnCells.ResolveWidth((System.Windows.Controls.GridViewColumn)c));
        _frozenRow.ApplySectionDividers(
            FrozenColumnCells.ShowsVertical(lines),
            split.LeftCount > 0,
            split.MiddleCount > 0,
            split.RightCount > 0);

        Margin = new Thickness(0);
        // 固定列条自带 12,8 内边距；行容器不再叠加
        Padding = new Thickness(0);

        if (FrozenColumnCells.ShowsHorizontal(lines))
        {
            BorderBrush = TryFindResource("ListViewGridLineBrush") as Brush
                          ?? TryFindResource("StrokeSecondaryBrush") as Brush
                          ?? System.Windows.Media.Brushes.Gray;
            BorderThickness = new Thickness(0, 0, 0, 1);
        }
        else
        {
            BorderThickness = new Thickness(0);
        }
    }
}
