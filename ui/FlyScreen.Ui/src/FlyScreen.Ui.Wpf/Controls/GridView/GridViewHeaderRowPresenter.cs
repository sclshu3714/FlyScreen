using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>表头行呈现器：钳制列宽，并为拖拽指示条套主题模板。</summary>
public class GridViewHeaderRowPresenter : System.Windows.Controls.GridViewHeaderRowPresenter
{
    public GridViewHeaderRowPresenter()
    {
        Loaded += OnLoaded;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        ClampColumns();
        return base.ArrangeOverride(arrangeSize);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        ClampColumns();
        return base.MeasureOverride(constraint);
    }

    private void ClampColumns()
    {
        if (Columns is null) return;
        foreach (var column in Columns.OfType<GridViewColumn>())
            column.UpdateDesiredWidth();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var indicatorField = typeof(System.Windows.Controls.GridViewHeaderRowPresenter)
            .GetField("_indicator", BindingFlags.NonPublic | BindingFlags.Instance);
        if (indicatorField?.GetValue(this) is not Separator indicator)
        {
            Debug.WriteLine("GridViewHeaderRowPresenter: _indicator not found.");
            return;
        }

        indicator.Margin = new Thickness(0);
        indicator.Width = 3;
        if (TryFindResource("FlyGridViewHeaderRowIndicatorTemplate") is ControlTemplate template)
            indicator.Template = template;
    }
}
