using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using VisualTreeAttachmentEventArgs = Avalonia.VisualTreeAttachmentEventArgs;

namespace FlyScreen.Ui.Avalonia.Controls;

public class UiCard : ContentControl
{
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<UiCard, object?>(nameof(Footer));

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        ApplyChrome();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ApplyChrome();
    }

    private void ApplyChrome()
    {
        var app = Application.Current;
        if (app?.TryGetResource("CardBackgroundBrush", app.ActualThemeVariant, out var bg) == true && bg is IBrush brush)
            Background = brush;
        if (app?.TryGetResource("StrokeSecondaryBrush", app.ActualThemeVariant, out var stroke) == true && stroke is IBrush sb)
            BorderBrush = sb;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(16);
    }
}
