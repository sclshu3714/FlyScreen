using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 数据表格。严格 HandyControl DataGrid：卡片行/单元格；列样式经 DataGridAttach 注入。
/// </summary>
[StyleTypedProperty(Property = nameof(CheckBoxColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.CheckBox))]
[StyleTypedProperty(Property = nameof(CheckBoxColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.CheckBox))]
[StyleTypedProperty(Property = nameof(ComboBoxColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.ComboBox))]
[StyleTypedProperty(Property = nameof(ComboBoxColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.ComboBox))]
[StyleTypedProperty(Property = nameof(TextColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.TextBlock))]
[StyleTypedProperty(Property = nameof(TextColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.TextBox))]
public class DataGrid : System.Windows.Controls.DataGrid
{
    static DataGrid()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DataGrid),
            new FrameworkPropertyMetadata(typeof(DataGrid)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(DataGrid),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public static readonly DependencyProperty CheckBoxColumnElementStyleProperty =
        DependencyProperty.Register(nameof(CheckBoxColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty CheckBoxColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(CheckBoxColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty ComboBoxColumnElementStyleProperty =
        DependencyProperty.Register(nameof(ComboBoxColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty ComboBoxColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(ComboBoxColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty TextColumnElementStyleProperty =
        DependencyProperty.Register(nameof(TextColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty TextColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(TextColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Style? CheckBoxColumnElementStyle
    {
        get => (Style?)GetValue(CheckBoxColumnElementStyleProperty);
        set => SetValue(CheckBoxColumnElementStyleProperty, value);
    }

    public Style? CheckBoxColumnEditingElementStyle
    {
        get => (Style?)GetValue(CheckBoxColumnEditingElementStyleProperty);
        set => SetValue(CheckBoxColumnEditingElementStyleProperty, value);
    }

    public Style? ComboBoxColumnElementStyle
    {
        get => (Style?)GetValue(ComboBoxColumnElementStyleProperty);
        set => SetValue(ComboBoxColumnElementStyleProperty, value);
    }

    public Style? ComboBoxColumnEditingElementStyle
    {
        get => (Style?)GetValue(ComboBoxColumnEditingElementStyleProperty);
        set => SetValue(ComboBoxColumnEditingElementStyleProperty, value);
    }

    public Style? TextColumnElementStyle
    {
        get => (Style?)GetValue(TextColumnElementStyleProperty);
        set => SetValue(TextColumnElementStyleProperty, value);
    }

    public Style? TextColumnEditingElementStyle
    {
        get => (Style?)GetValue(TextColumnEditingElementStyleProperty);
        set => SetValue(TextColumnEditingElementStyleProperty, value);
    }
}
