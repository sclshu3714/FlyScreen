using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

public sealed class NullToVisibilityConverter : IValueConverter
{
    public static NullToVisibilityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StringNullOrEmptyToVisibilityConverter : IValueConverter
{
    public static StringNullOrEmptyToVisibilityConverter Instance { get; } = new(collapseWhenEmpty: true);
    public static StringNullOrEmptyToVisibilityConverter InverseInstance { get; } = new(collapseWhenEmpty: false);

    private readonly bool _collapseWhenEmpty;

    private StringNullOrEmptyToVisibilityConverter(bool collapseWhenEmpty) =>
        _collapseWhenEmpty = collapseWhenEmpty;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var empty = value is null || (value is string s && string.IsNullOrWhiteSpace(s));
        var collapse = _collapseWhenEmpty ? empty : !empty;
        return collapse ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>供 XAML {x:Static BooleanToVisibilityConverter} 使用。</summary>
public static class BooleanToVisibilityConverter
{
    public static System.Windows.Controls.BooleanToVisibilityConverter Instance { get; } = new();
}

/// <summary>对标 HandyControl TreeViewItemMarginConverter：按层级缩进。</summary>
public sealed class TreeViewItemMarginConverter : IValueConverter
{
    public static TreeViewItemMarginConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var left = 0.0;
        DependencyObject? element = value as DependencyObject;
        while (element is not null and not System.Windows.Controls.TreeView)
        {
            element = VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element);
            if (element is System.Windows.Controls.TreeViewItem)
                left += 19.0;
        }

        return new Thickness(left, 0, 0, 0);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>下拉项展示文本：优先 Content / Text / Name / Title / Label，否则原值（ToString）。</summary>
public sealed class ComboBoxItemTextConverter : IValueConverter
{
    public static ComboBoxItemTextConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
            return null;
        if (value is string s)
            return s;
        if (value is System.Windows.Controls.ContentControl cc)
            return cc.Content;

        var type = value.GetType();
        foreach (var name in new[] { "Content", "Text", "Name", "Title", "Label", "DisplayName" })
        {
            var prop = type.GetProperty(name);
            if (prop?.CanRead == true && prop.GetIndexParameters().Length == 0)
            {
                var v = prop.GetValue(value);
                if (v is not null)
                    return v;
            }
        }

        return value;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 从数据项安全取出 Icon（IIconControl / 反射 Icon 属性），无则 null。
/// 用于 ItemsSource 为枚举等无 Icon 类型时避免 {Binding Icon} 报错。
/// </summary>
public sealed class ItemIconConverter : IValueConverter
{
    public static ItemIconConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || value == DependencyProperty.UnsetValue)
            return null;
        if (value is IIconControl iconControl)
            return iconControl.Icon;
        // ComboBoxItem 等已是容器时 SelectedItem 即为自身
        var prop = value.GetType().GetProperty("Icon");
        if (prop?.CanRead == true && prop.GetIndexParameters().Length == 0)
            return prop.GetValue(value);
        return null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>将 object Icon 转为 <see cref="Symbol"/>，供模板内 SymbolIcon 绑定（避免 Converter 里 new UIElement）。</summary>
public sealed class ObjectToSymbolConverter : IValueConverter
{
    public static ObjectToSymbolConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is Symbol symbol)
            return symbol;
        if (value is SymbolIcon { Symbol: var fromIcon })
            return fromIcon;
        // 整项传入时尝试取 Icon
        var icon = ItemIconConverter.Instance.Convert(value, targetType, parameter, culture);
        if (!ReferenceEquals(icon, value))
        {
            if (icon is Symbol s)
                return s;
            if (icon is SymbolIcon { Symbol: var nested })
                return nested;
        }

        return Symbol.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Icon 是否显示：null / Symbol.Empty 折叠。可绑 Icon 值，也可绑整项（经 ItemIconConverter）。</summary>
public sealed class IconVisibilityConverter : IValueConverter
{
    public static IconVisibilityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // 绑定失败 / 无 Icon：必须 Collapsed，否则固定宽高会继续占位
        if (value is null ||
            value == DependencyProperty.UnsetValue ||
            value == Binding.DoNothing)
            return Visibility.Collapsed;

        // 整项（枚举 / POCO / IIconControl）：先抽 Icon
        if (value is not Symbol && value is not SymbolIcon && value is not UIElement)
        {
            var extracted = ItemIconConverter.Instance.Convert(value, typeof(object), parameter, culture);
            if (extracted is null)
                return Visibility.Collapsed;
            value = extracted;
        }

        if (value is Symbol symbol)
            return symbol == Symbol.Empty ? Visibility.Collapsed : Visibility.Visible;
        if (value is SymbolIcon { Symbol: var iconSymbol })
            return iconSymbol == Symbol.Empty ? Visibility.Collapsed : Visibility.Visible;
        if (value is UIElement)
            return Visibility.Visible;
        return Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
