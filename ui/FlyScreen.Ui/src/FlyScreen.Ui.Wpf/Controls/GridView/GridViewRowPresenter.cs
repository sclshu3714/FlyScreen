using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>行呈现器：为带 Min/MaxWidth 的 <see cref="GridViewColumn"/> 钳制列宽。</summary>
public class GridViewRowPresenter : System.Windows.Controls.GridViewRowPresenter
{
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
}
