using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FlyScreen.Ui.Controls;

/// <summary>按切分结果构建左/中/右单元格条；竖线用通高 Rectangle。</summary>
internal static class FrozenColumnCells
{
    public static bool ShowsVertical(GridLinesVisibility v) =>
        v is GridLinesVisibility.Vertical or GridLinesVisibility.All;

    public static bool ShowsHorizontal(GridLinesVisibility v) =>
        v is GridLinesVisibility.Horizontal or GridLinesVisibility.All;

    private static Brush StrokeBrush() =>
        TryBrush("StrokeSecondaryBrush") ?? Brushes.Gray;

    private static Brush HeaderForegroundBrush() =>
        TryBrush("TextSecondaryBrush") ?? Brushes.Gray;

    private static Brush? TryBrush(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as Brush;

    public static FrameworkElement BuildHeaderStrip(
        IList headers,
        int start,
        int count,
        Func<object, string> titleSelector,
        Func<object, double> widthSelector,
        GridLinesVisibility gridLines = GridLinesVisibility.None,
        bool trailingSeparator = false)
    {
        var cells = new List<(FrameworkElement Element, double Width, ColumnAlignment Alignment)>();
        for (var i = start; i < start + count && i < headers.Count; i++)
        {
            var h = headers[i]!;
            var align = h is TreeGridHeader th ? th.HeaderAlignment : ColumnAlignment.Left;
            cells.Add((new TextBlock
            {
                Text = titleSelector(h),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Foreground = HeaderForegroundBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Padding = new Thickness(12, 8, 12, 8)
            }, widthSelector(h), align));
        }

        return BuildStripGrid(cells, ShowsVertical(gridLines), trailingSeparator);
    }

    public static FrameworkElement BuildGridViewHeaderStrip(
        IList columns,
        int start,
        int count,
        GridLinesVisibility gridLines = GridLinesVisibility.None,
        bool trailingSeparator = false)
    {
        var cells = new List<(FrameworkElement Element, double Width, ColumnAlignment Alignment)>();
        for (var i = start; i < start + count && i < columns.Count; i++)
        {
            if (columns[i] is not System.Windows.Controls.GridViewColumn col) continue;
            var align = col is GridViewColumn fly ? fly.HeaderAlignment : ColumnAlignment.Left;
            var presenter = new ContentPresenter
            {
                Content = col.Header,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 8, 12, 8)
            };
            TextElement.SetFontWeight(presenter, FontWeights.Bold);
            TextElement.SetFontSize(presenter, 12);
            TextElement.SetForeground(presenter,
                TryBrush("ListViewHeaderForegroundBrush") ?? HeaderForegroundBrush());
            cells.Add((presenter, ResolveWidth(col), align));
        }

        return BuildStripGrid(cells, ShowsVertical(gridLines), trailingSeparator);
    }

    public static FrameworkElement BuildGridViewCellStrip(
        object? item,
        IList columns,
        int start,
        int count,
        GridLinesVisibility gridLines = GridLinesVisibility.None,
        bool trailingSeparator = false)
    {
        var cells = new List<(FrameworkElement Element, double Width, ColumnAlignment Alignment)>();
        for (var i = start; i < start + count && i < columns.Count; i++)
        {
            if (columns[i] is not System.Windows.Controls.GridViewColumn col) continue;
            var text = ResolveCellText(item, col);
            var set = col is GridViewColumn fly ? fly.ContentAlignment : ColumnAlignment.Auto;
            object? sample = null;
            if (item is not null && col.DisplayMemberBinding is Binding { Path.Path: { Length: > 0 } path })
                sample = item.GetType().GetProperty(path)?.GetValue(item);
            var align = ResolveAutoContent(set, sample);
            cells.Add((new TextBlock
            {
                Text = text,
                Padding = new Thickness(12, 8, 12, 8),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            }, ResolveWidth(col), align));
        }

        return BuildStripGrid(cells, ShowsVertical(gridLines), trailingSeparator);
    }

    public static FrameworkElement BuildValueStrip(
        IList headers,
        IDictionary? values,
        int start,
        int count,
        Func<object, string> groupSelector,
        Func<object, double> widthSelector,
        object? firstColumnHeaderContent = null,
        GridLinesVisibility gridLines = GridLinesVisibility.None,
        bool trailingSeparator = false)
    {
        var cells = new List<(FrameworkElement Element, double Width, ColumnAlignment Alignment)>();
        for (var i = start; i < start + count && i < headers.Count; i++)
        {
            var h = headers[i]!;
            var width = widthSelector(h);
            var set = h is TreeGridHeader th ? th.ContentAlignment : ColumnAlignment.Auto;
            FrameworkElement child;
            object? sample = null;
            if (i == 0 && firstColumnHeaderContent is not null)
            {
                child = new ContentPresenter
                {
                    Content = firstColumnHeaderContent,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 4, 0)
                };
            }
            else
            {
                var group = groupSelector(h);
                if (values is not null && values.Contains(group))
                    sample = values[group];
                var text = sample is not null
                    ? Convert.ToString(sample, CultureInfo.CurrentCulture) ?? string.Empty
                    : string.Empty;
                child = new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Padding = new Thickness(4, 0, 4, 0)
                };
            }

            cells.Add((child, width, ResolveAutoContent(set, sample)));
        }

        return BuildStripGrid(cells, ShowsVertical(gridLines), trailingSeparator);
    }

    private static FrameworkElement BuildStripGrid(
        IReadOnlyList<(FrameworkElement Element, double Width, ColumnAlignment Alignment)> cells,
        bool verticalLines,
        bool trailingSeparator)
    {
        var grid = new Grid { SnapsToDevicePixels = true };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var col = 0;
        for (var i = 0; i < cells.Count; i++)
        {
            var (element, width, alignment) = cells[i];
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            ApplyAlignment(element, alignment);
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(element, col);
            grid.Children.Add(element);
            col++;

            var needLine = verticalLines && (i < cells.Count - 1 || trailingSeparator);
            if (!needLine)
                continue;

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            var line = new Rectangle
            {
                Width = 1,
                Fill = StrokeBrush(),
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Center,
                SnapsToDevicePixels = true
            };
            Grid.SetColumn(line, col);
            grid.Children.Add(line);
            col++;
        }

        return grid;
    }

    public static void ApplyAlignment(FrameworkElement element, ColumnAlignment alignment)
    {
        var resolved = alignment == ColumnAlignment.Auto ? ColumnAlignment.Left : alignment;
        var h = DataGridColumnAssist.MapHorizontal(resolved);
        var t = DataGridColumnAssist.MapText(resolved);
        element.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (element is TextBlock tb)
        {
            tb.TextAlignment = t;
        }
        else if (element is Control control)
        {
            control.HorizontalContentAlignment = h;
            control.HorizontalAlignment = h;
        }
        else
        {
            element.HorizontalAlignment = h;
        }
    }

    public static ColumnAlignment ResolveAutoContent(ColumnAlignment set, object? sampleValue)
    {
        if (set != ColumnAlignment.Auto)
            return set;
        if (sampleValue is null)
            return ColumnAlignment.Left;
        return DataGridColumnAssist.IsNumericType(sampleValue.GetType())
            ? ColumnAlignment.Right
            : ColumnAlignment.Left;
    }

    public static double SumWidths(IList columns, int start, int count, Func<object, double> widthSelector)
    {
        double sum = 0;
        for (var i = start; i < start + count && i < columns.Count; i++)
            sum += widthSelector(columns[i]!);
        return sum;
    }

    public static double ResolveWidth(System.Windows.Controls.GridViewColumn col)
    {
        if (col.ActualWidth > 0)
            return col.ActualWidth;
        if (!double.IsNaN(col.Width) && !double.IsInfinity(col.Width) && col.Width > 0)
            return col.Width;
        return 120;
    }

    private static string ResolveCellText(object? item, System.Windows.Controls.GridViewColumn col)
    {
        if (item is null) return string.Empty;
        if (col.DisplayMemberBinding is Binding binding && !string.IsNullOrEmpty(binding.Path?.Path))
        {
            var prop = item.GetType().GetProperty(binding.Path.Path);
            if (prop is not null)
                return Convert.ToString(prop.GetValue(item), CultureInfo.CurrentCulture) ?? string.Empty;
        }

        return item.ToString() ?? string.Empty;
    }
}
