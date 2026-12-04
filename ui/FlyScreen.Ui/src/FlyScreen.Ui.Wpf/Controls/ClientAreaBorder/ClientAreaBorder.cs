using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 自定义 Chrome 窗口在最大化时用于补偿非客户区边距的边框容器，对标 WPF-UI ClientAreaBorder。
/// </summary>
public class ClientAreaBorder : Border
{
    private Window? _window;

    /// <summary>最大化时用于内边距的非客户区厚度（DIP）。</summary>
    public static Thickness WindowChromeNonClientFrameThickness => ComputeNonClientFrameThickness();

    protected override void OnVisualParentChanged(DependencyObject? oldParent)
    {
        base.OnVisualParentChanged(oldParent);

        if (_window is not null)
        {
            _window.StateChanged -= OnWindowStateChanged;
            _window = null;
        }

        _window = Window.GetWindow(this);
        if (_window is not null)
            _window.StateChanged += OnWindowStateChanged;

        ApplyPadding();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => ApplyPadding();

    private void ApplyPadding()
    {
        if (_window is null) return;
        var padding = _window.WindowState == WindowState.Maximized
            ? WindowChromeNonClientFrameThickness
            : default(Thickness);
        SetCurrentValue(PaddingProperty, padding);
    }

    private static Thickness ComputeNonClientFrameThickness()
    {
        var resize = SystemParameters.WindowResizeBorderThickness;
        var border = SystemParameters.BorderWidth;

        static double Edge(double a, double b)
        {
            var sum = a + b;
            return sum > 0 ? sum : 8;
        }

        return new Thickness(
            Edge(resize.Left, border),
            Edge(resize.Top, border),
            Edge(resize.Right, border),
            Edge(resize.Bottom, border));
    }
}