using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// DataGrid 列对齐附加属性（列名 / 内容可独立设置）。
/// 默认：列名靠左；内容 <see cref="ColumnAlignment.Auto"/>（字符串靠左、数值靠右、CheckBox 居中）。
/// </summary>
public static class DataGridColumnAssist
{
    public static readonly DependencyProperty HeaderAlignmentProperty =
        DependencyProperty.RegisterAttached(
            "HeaderAlignment",
            typeof(ColumnAlignment),
            typeof(DataGridColumnAssist),
            new PropertyMetadata(ColumnAlignment.Left, OnAlignmentChanged));

    public static readonly DependencyProperty ContentAlignmentProperty =
        DependencyProperty.RegisterAttached(
            "ContentAlignment",
            typeof(ColumnAlignment),
            typeof(DataGridColumnAssist),
            new PropertyMetadata(ColumnAlignment.Auto, OnAlignmentChanged));

    private static readonly object AssistStyleMarker = new();

    public static ColumnAlignment GetHeaderAlignment(DependencyObject obj) =>
        (ColumnAlignment)obj.GetValue(HeaderAlignmentProperty);

    public static void SetHeaderAlignment(DependencyObject obj, ColumnAlignment value) =>
        obj.SetValue(HeaderAlignmentProperty, value);

    public static ColumnAlignment GetContentAlignment(DependencyObject obj) =>
        (ColumnAlignment)obj.GetValue(ContentAlignmentProperty);

    public static void SetContentAlignment(DependencyObject obj, ColumnAlignment value) =>
        obj.SetValue(ContentAlignmentProperty, value);

    private static void OnAlignmentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGridColumn column)
            return;
        // 附加属性变化时列可能尚未挂到 DataGrid；由 DataGrid.RefreshColumnPresentation 统一刷
        if (FindOwningGrid(column) is { } grid)
            Apply(column, grid, ResolveItemType(grid));
    }

    public static void ApplyAll(System.Windows.Controls.DataGrid grid)
    {
        var itemType = ResolveItemType(grid);
        foreach (var column in grid.Columns)
            Apply(column, grid, itemType);
    }

    public static void Apply(DataGridColumn column, System.Windows.Controls.DataGrid grid, Type? itemType = null)
    {
        itemType ??= ResolveItemType(grid);
        ApplyHeader(column, grid);
        ApplyContent(column, grid as DataGrid, itemType);
    }

    public static ColumnAlignment ResolveContentAlignment(DataGridColumn column, Type? itemType)
    {
        var set = GetContentAlignment(column);
        if (set != ColumnAlignment.Auto)
            return set;

        if (column is DataGridCheckBoxColumn)
            return ColumnAlignment.Center;

        if (column is DataGridBoundColumn bound &&
            bound.Binding is Binding { Path.Path: { Length: > 0 } path } &&
            itemType is not null)
        {
            var prop = itemType.GetProperty(path);
            if (prop is not null && IsNumericType(prop.PropertyType))
                return ColumnAlignment.Right;
        }

        return ColumnAlignment.Left;
    }

    public static bool IsNumericType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(byte) || type == typeof(sbyte) ||
               type == typeof(short) || type == typeof(ushort) ||
               type == typeof(int) || type == typeof(uint) ||
               type == typeof(long) || type == typeof(ulong) ||
               type == typeof(float) || type == typeof(double) ||
               type == typeof(decimal) || type == typeof(nint) || type == typeof(nuint);
    }

    public static HorizontalAlignment MapHorizontal(ColumnAlignment alignment) => alignment switch
    {
        ColumnAlignment.Center => HorizontalAlignment.Center,
        ColumnAlignment.Right => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left
    };

    public static TextAlignment MapText(ColumnAlignment alignment) => alignment switch
    {
        ColumnAlignment.Center => TextAlignment.Center,
        ColumnAlignment.Right => TextAlignment.Right,
        _ => TextAlignment.Left
    };

    private static void ApplyHeader(DataGridColumn column, System.Windows.Controls.DataGrid grid)
    {
        var align = MapHorizontal(GetHeaderAlignment(column));
        var basedOn = grid.ColumnHeaderStyle;
        var style = basedOn is not null
            ? new Style(typeof(DataGridColumnHeader), basedOn)
            : new Style(typeof(DataGridColumnHeader));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, align));
        MarkAssistStyle(style);
        column.HeaderStyle = style;
    }

    private static void ApplyContent(DataGridColumn column, DataGrid? grid, Type? itemType)
    {
        var resolved = ResolveContentAlignment(column, itemType);

        switch (column)
        {
            case DataGridTextColumn text:
                text.ElementStyle = BuildTextBlockStyle(resolved, grid?.TextColumnElementStyle);
                text.EditingElementStyle = BuildTextBoxStyle(resolved, grid?.TextColumnEditingElementStyle);
                break;
            case DataGridCheckBoxColumn check:
                check.ElementStyle = BuildCheckStyle(resolved, grid?.CheckBoxColumnElementStyle);
                check.EditingElementStyle = BuildCheckStyle(resolved, grid?.CheckBoxColumnEditingElementStyle);
                break;
            case DataGridComboBoxColumn combo:
                combo.ElementStyle = BuildFrameworkStyle(typeof(ComboBox), resolved, grid?.ComboBoxColumnElementStyle);
                combo.EditingElementStyle = BuildFrameworkStyle(typeof(ComboBox), resolved, grid?.ComboBoxColumnEditingElementStyle);
                break;
        }
    }

    // DataGrid 列生成的是系统 TextBlock/TextBox；本命名空间另有 Fui.TextBlock，必须写全名
    private static Style BuildTextBlockStyle(ColumnAlignment alignment, Style? basedOn)
    {
        var target = typeof(System.Windows.Controls.TextBlock);
        var style = basedOn is not null && basedOn.TargetType == target
            ? new Style(target, basedOn)
            : new Style(target);
        style.Setters.Add(new Setter(System.Windows.Controls.TextBlock.TextAlignmentProperty, MapText(alignment)));
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        MarkAssistStyle(style);
        return style;
    }

    private static Style BuildTextBoxStyle(ColumnAlignment alignment, Style? basedOn)
    {
        var target = typeof(System.Windows.Controls.TextBox);
        var style = basedOn is not null && basedOn.TargetType == target
            ? new Style(target, basedOn)
            : new Style(target);
        style.Setters.Add(new Setter(System.Windows.Controls.TextBox.TextAlignmentProperty, MapText(alignment)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, MapHorizontal(alignment)));
        MarkAssistStyle(style);
        return style;
    }

    private static Style BuildCheckStyle(ColumnAlignment alignment, Style? basedOn)
    {
        var target = typeof(System.Windows.Controls.CheckBox);
        var style = basedOn is not null && basedOn.TargetType == target
            ? new Style(target, basedOn)
            : new Style(target);
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, MapHorizontal(alignment)));
        style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        MarkAssistStyle(style);
        return style;
    }

    private static Style BuildFrameworkStyle(Type target, ColumnAlignment alignment, Style? basedOn)
    {
        var style = basedOn is not null && basedOn.TargetType == target
            ? new Style(target, basedOn)
            : new Style(target);
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, MapHorizontal(alignment)));
        MarkAssistStyle(style);
        return style;
    }

    private static void MarkAssistStyle(Style style) =>
        style.Resources[AssistStyleMarker] = true;

    private static System.Windows.Controls.DataGrid? FindOwningGrid(DataGridColumn column)
    {
        // DataGridOwner 对外部程序集不可见，用反射只读
        var prop = typeof(DataGridColumn).GetProperty("DataGridOwner",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        return prop?.GetValue(column) as System.Windows.Controls.DataGrid;
    }

    private static Type? ResolveItemType(System.Windows.Controls.DataGrid? grid)
    {
        if (grid is null) return null;
        if (grid.ItemsSource is System.Collections.IEnumerable enumerable)
        {
            foreach (var item in enumerable)
                return item?.GetType();
        }

        if (grid.Items.Count > 0)
            return grid.Items[0]?.GetType();

        return null;
    }
}
