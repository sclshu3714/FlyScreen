using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>对标 HandyControl GridViewAttach：ListView 表头高度。</summary>
public static class GridViewAttach
{
    public static readonly DependencyProperty ColumnHeaderHeightProperty =
        DependencyProperty.RegisterAttached(
            "ColumnHeaderHeight", typeof(double), typeof(GridViewAttach),
            new PropertyMetadata(0d));

    public static void SetColumnHeaderHeight(DependencyObject element, double value) =>
        element.SetValue(ColumnHeaderHeightProperty, value);

    public static double GetColumnHeaderHeight(DependencyObject element) =>
        (double)element.GetValue(ColumnHeaderHeightProperty);
}
