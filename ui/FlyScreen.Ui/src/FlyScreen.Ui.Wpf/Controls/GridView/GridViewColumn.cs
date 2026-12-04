using System.Reflection;
using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// GridView 列，对标 WPF-UI：Min/MaxWidth + 列名/内容对齐。
/// </summary>
public class GridViewColumn : System.Windows.Controls.GridViewColumn
{
    private static readonly Lazy<FieldInfo> DesiredWidthField = new(() =>
        typeof(System.Windows.Controls.GridViewColumn).GetField(
            "_desiredWidth",
            BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("The `_desiredWidth` field was not found."));

    private static readonly Lazy<MethodInfo> UpdateActualWidthMethod = new(() =>
        typeof(System.Windows.Controls.GridViewColumn).GetMethod(
            "UpdateActualWidth",
            BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("The `UpdateActualWidth` method was not found."));

    public static readonly DependencyProperty MinWidthProperty =
        DependencyProperty.Register(nameof(MinWidth), typeof(double), typeof(GridViewColumn),
            new FrameworkPropertyMetadata(0.0));

    public static readonly DependencyProperty MaxWidthProperty =
        DependencyProperty.Register(nameof(MaxWidth), typeof(double), typeof(GridViewColumn),
            new FrameworkPropertyMetadata(double.PositiveInfinity));

    public static readonly DependencyProperty HeaderAlignmentProperty =
        DependencyProperty.Register(nameof(HeaderAlignment), typeof(ColumnAlignment), typeof(GridViewColumn),
            new PropertyMetadata(ColumnAlignment.Left));

    public static readonly DependencyProperty ContentAlignmentProperty =
        DependencyProperty.Register(nameof(ContentAlignment), typeof(ColumnAlignment), typeof(GridViewColumn),
            new PropertyMetadata(ColumnAlignment.Auto));

    public double MinWidth
    {
        get => (double)GetValue(MinWidthProperty);
        set => SetValue(MinWidthProperty, value);
    }

    public double MaxWidth
    {
        get => (double)GetValue(MaxWidthProperty);
        set => SetValue(MaxWidthProperty, value);
    }

    /// <summary>列名对齐，默认靠左。</summary>
    public ColumnAlignment HeaderAlignment
    {
        get => (ColumnAlignment)GetValue(HeaderAlignmentProperty);
        set => SetValue(HeaderAlignmentProperty, value);
    }

    /// <summary>内容对齐；Auto 时字符串靠左、数值靠右。</summary>
    public ColumnAlignment ContentAlignment
    {
        get => (ColumnAlignment)GetValue(ContentAlignmentProperty);
        set => SetValue(ContentAlignmentProperty, value);
    }

    /// <summary>将内部期望宽度钳制到 MinWidth～MaxWidth。</summary>
    internal void UpdateDesiredWidth()
    {
        var currentWidth = (double)(DesiredWidthField.Value.GetValue(this)
            ?? throw new InvalidOperationException("Failed to get `_desiredWidth`."));
        var clamped = Math.Max(MinWidth, Math.Min(currentWidth, MaxWidth));
        DesiredWidthField.Value.SetValue(this, clamped);
        UpdateActualWidthMethod.Value.Invoke(this, null);
    }
}
