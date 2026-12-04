using System.Windows;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>复选框，对标 WPF-UI CheckBox。</summary>
public class CheckBox : ToggleButton
{
    static CheckBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CheckBox),
            new FrameworkPropertyMetadata(typeof(CheckBox)));
    }
}
