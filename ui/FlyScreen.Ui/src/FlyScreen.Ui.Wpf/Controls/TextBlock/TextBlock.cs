using System.Windows;
using System.Windows.Media;
using FlyScreen.Ui.Typography;

namespace FlyScreen.Ui.Controls;

/// <summary>主题化文本，对标 WPF-UI TextBlock（FontTypography）。</summary>
public class TextBlock : System.Windows.Controls.TextBlock
{
    private static readonly FontFamily UiFont =
        new("Segoe UI Variable, Segoe UI, Microsoft YaHei UI, sans-serif");

    static TextBlock()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TextBlock),
            new FrameworkPropertyMetadata(typeof(TextBlock)));
    }

    public static readonly DependencyProperty FontTypographyProperty =
        DependencyProperty.Register(nameof(FontTypography), typeof(FontTypography), typeof(TextBlock),
            new PropertyMetadata(FontTypography.Body, OnTypographyChanged));

    public FontTypography FontTypography
    {
        get => (FontTypography)GetValue(FontTypographyProperty);
        set => SetValue(FontTypographyProperty, value);
    }

    public TextBlock()
    {
        ApplyTypography(FontTypography.Body);
    }

    private static void OnTypographyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock block && e.NewValue is FontTypography typography)
            block.ApplyTypography(typography);
    }

    private void ApplyTypography(FontTypography typography)
    {
        FontFamily = UiFont;

        switch (typography)
        {
            case FontTypography.Caption:
                FontSize = 12;
                FontWeight = FontWeights.Normal;
                SetThemeForeground("TextSecondaryBrush");
                break;
            case FontTypography.BodyStrong:
                FontSize = 14;
                FontWeight = FontWeights.SemiBold;
                SetThemeForeground("TextPrimaryBrush");
                break;
            case FontTypography.Subtitle:
                FontSize = 20;
                FontWeight = FontWeights.SemiBold;
                SetThemeForeground("TextPrimaryBrush");
                break;
            case FontTypography.Title:
                FontSize = 28;
                FontWeight = FontWeights.SemiBold;
                SetThemeForeground("TextPrimaryBrush");
                break;
            case FontTypography.TitleLarge:
                FontSize = 40;
                FontWeight = FontWeights.Bold;
                SetThemeForeground("TextPrimaryBrush");
                break;
            case FontTypography.Display:
                FontSize = 68;
                FontWeight = FontWeights.Bold;
                SetThemeForeground("TextPrimaryBrush");
                break;
            default:
                FontSize = 14;
                FontWeight = FontWeights.Normal;
                SetThemeForeground("TextPrimaryBrush");
                break;
        }
    }

    private void SetThemeForeground(string brushKey)
    {
        // 保留 XAML/代码显式设置的 Foreground（如 Hero 白字）
        if (ReadLocalValue(ForegroundProperty) != DependencyProperty.UnsetValue &&
            ReadLocalValue(ForegroundProperty) is not System.Windows.DynamicResourceExtension)
            return;

        SetResourceReference(ForegroundProperty, brushKey);
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        ApplyTypography(FontTypography);
    }
}
