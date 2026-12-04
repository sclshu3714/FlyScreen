using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Avalonia Fluent 按钮（Appearance + Icon）。</summary>
public class UiButton : Button
{
    public static readonly StyledProperty<ControlAppearance> AppearanceProperty =
        AvaloniaProperty.Register<UiButton, ControlAppearance>(nameof(Appearance), ControlAppearance.Primary);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<UiButton, object?>(nameof(Icon));

    public UiButton()
    {
        MinHeight = 32;
        Padding = new Thickness(12, 6);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == AppearanceProperty || e.Property == IconProperty || e.Property == ContentProperty)
                Rebuild();
        };
        AttachedToVisualTree += (_, _) => Rebuild();
    }

    public ControlAppearance Appearance
    {
        get => GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    private void Rebuild()
    {
        var app = Application.Current;
        IBrush Fg(string key, IBrush fallback) =>
            app?.TryGetResource(key, app.ActualThemeVariant, out var v) == true && v is IBrush b ? b : fallback;

        (Background, Foreground, BorderBrush) = Appearance switch
        {
            ControlAppearance.Secondary => (Fg("ControlFillBrush", Brushes.White), Fg("TextPrimaryBrush", Brushes.Black), Fg("ControlStrokeBrush", Brushes.Gray)),
            ControlAppearance.Success => (Fg("SuccessBrush", Brushes.Green), Brushes.White, Fg("SuccessBrush", Brushes.Green)),
            ControlAppearance.Caution => (Fg("CautionBrush", Brushes.Orange), Brushes.White, Fg("CautionBrush", Brushes.Orange)),
            ControlAppearance.Danger => (Fg("DangerBrush", Brushes.Red), Brushes.White, Fg("DangerBrush", Brushes.Red)),
            ControlAppearance.Transparent => (Brushes.Transparent, Fg("TextPrimaryBrush", Brushes.Black), Brushes.Transparent),
            _ => (Fg("AccentBrush", Brushes.DodgerBlue), Brushes.White, Fg("AccentBrush", Brushes.DodgerBlue))
        };
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);

        if (Icon is Control icon)
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    icon,
                    new TextBlock { Text = Content?.ToString() ?? string.Empty, VerticalAlignment = VerticalAlignment.Center }
                }
            };
        }
    }
}
