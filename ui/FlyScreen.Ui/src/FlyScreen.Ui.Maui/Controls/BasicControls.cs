using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Typography;

namespace FlyScreen.Ui.Maui.Controls;

public enum IconPlacement
{
    Left,
    Right
}

internal static class ControlTheme
{
    public static (Color Background, Color Foreground, Color Stroke) Get(ControlAppearance appearance) =>
        appearance switch
        {
            ControlAppearance.Secondary => (
                ThemeColors.Get("ControlFill", Colors.White),
                ThemeColors.Get("TextPrimary", Colors.Black),
                ThemeColors.Get("ControlStroke", Colors.Gray)),
            ControlAppearance.Info => Solid("Info", Colors.DodgerBlue),
            ControlAppearance.Success => Solid("Success", Colors.Green),
            ControlAppearance.Caution => Solid("Caution", Colors.Orange),
            ControlAppearance.Danger => Solid("Danger", Colors.Red),
            ControlAppearance.Light => (Colors.White, Colors.Black, Colors.White),
            ControlAppearance.Dark => (Colors.Black, Colors.White, Colors.Black),
            ControlAppearance.Transparent => (
                Colors.Transparent,
                ThemeColors.Get("TextPrimary", Colors.Black),
                Colors.Transparent),
            _ => Solid("Accent", Colors.DodgerBlue)
        };

    private static (Color, Color, Color) Solid(string key, Color fallback)
    {
        var color = ThemeColors.Get(key, fallback);
        return (color, ThemeColors.Get("TextOnAccent", Colors.White), color);
    }
}

/// <summary>主题按钮：API 与 WPF Button 的 Appearance/Icon/CornerRadius/ShowContent 对齐。</summary>
public class Button : Microsoft.Maui.Controls.Button
{
    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(Button),
            ControlAppearance.Primary, propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(Button), null,
            propertyChanged: OnVisualPropertyChanged);

    public new static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(Button),
            new CornerRadius(6), propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ShowContentProperty =
        BindableProperty.Create(nameof(ShowContent), typeof(bool), typeof(Button), true,
            propertyChanged: OnVisualPropertyChanged);

    public new static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Button), string.Empty,
            propertyChanged: OnVisualPropertyChanged);

    public Button()
    {
        MinimumHeightRequest = 32;
        Padding = new Thickness(12, 6);
        ThemeService.Changed += OnThemeChanged;
        ApplyVisuals();
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public new CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool ShowContent
    {
        get => (bool)GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    public new string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((Button)bindable).ApplyVisuals();

    private void OnThemeChanged(object? sender, FlyScreen.Ui.Appearance.ApplicationTheme theme) => ApplyVisuals();

    protected virtual void ApplyVisuals()
    {
        var (background, foreground, stroke) = ControlTheme.Get(Appearance);
        BackgroundColor = background;
        TextColor = foreground;
        BorderColor = stroke;
        BorderWidth = Appearance == ControlAppearance.Transparent ? 0 : 1;
        base.CornerRadius = (int)Math.Round(CornerRadius.TopLeft);
        base.Text = ShowContent ? Text : string.Empty;
        base.ImageSource = Icon as ImageSource;
    }
}

/// <summary>主题文本，对齐 WPF TextBlock.FontTypography。</summary>
public class TextBlock : Microsoft.Maui.Controls.Label
{
    public static readonly BindableProperty FontTypographyProperty =
        BindableProperty.Create(nameof(FontTypography), typeof(FontTypography), typeof(TextBlock),
            FontTypography.Body, propertyChanged: OnTypographyChanged);

    public TextBlock()
    {
        ThemeService.Changed += (_, _) => ApplyTypography();
        ApplyTypography();
    }

    public FontTypography FontTypography
    {
        get => (FontTypography)GetValue(FontTypographyProperty);
        set => SetValue(FontTypographyProperty, value);
    }

    private static void OnTypographyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((TextBlock)bindable).ApplyTypography();

    private void ApplyTypography()
    {
        FontFamily = "Segoe UI Variable,Segoe UI,Microsoft YaHei UI";
        (FontSize, FontAttributes, TextColor) = FontTypography switch
        {
            FontTypography.Caption => (12, FontAttributes.None, ThemeColors.Get("TextSecondary")),
            FontTypography.BodyStrong => (14, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Subtitle => (20, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Title => (28, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.TitleLarge => (40, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Display => (68, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            _ => (14, FontAttributes.None, ThemeColors.Get("TextPrimary"))
        };
    }
}

/// <summary>供 MAUI 调用方使用的 TextBlock 同义控件。</summary>
public class Label : TextBlock
{
}

/// <summary>带 WPF 同名占位符和图标 API 的输入框。</summary>
public class TextBox : Entry
{
    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(TextBox), string.Empty,
            propertyChanged: (b, _, n) => ((TextBox)b).Placeholder = (string?)n);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(TextBox));

    public static readonly BindableProperty IconPlacementProperty =
        BindableProperty.Create(nameof(IconPlacement), typeof(IconPlacement), typeof(TextBox), IconPlacement.Left);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(TextBox), new CornerRadius(6));

    public TextBox()
    {
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IconPlacement IconPlacement
    {
        get => (IconPlacement)GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        PlaceholderColor = ThemeColors.Get("TextSecondary", Colors.Gray);
    }
}

public class HyperlinkButton : Button
{
    public static readonly BindableProperty NavigateUriProperty =
        BindableProperty.Create(nameof(NavigateUri), typeof(Uri), typeof(HyperlinkButton));

    public HyperlinkButton()
    {
        Appearance = ControlAppearance.Transparent;
        Clicked += async (_, _) =>
        {
            if (NavigateUri is not null)
                await Launcher.Default.OpenAsync(NavigateUri);
        };
    }

    public Uri? NavigateUri
    {
        get => (Uri?)GetValue(NavigateUriProperty);
        set => SetValue(NavigateUriProperty, value);
    }
}

public class Anchor : HyperlinkButton
{
}

public class CheckBox : Microsoft.Maui.Controls.CheckBox
{
    public CheckBox()
    {
        ThemeService.Changed += (_, _) => Color = ThemeColors.Get("Accent");
        Color = ThemeColors.Get("Accent");
    }
}

public class ComboBox : Picker
{
    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(ComboBox), new CornerRadius(6));

    public ComboBox()
    {
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
    }
}

public class ComboBoxItem : BindableObject
{
    public static readonly BindableProperty ContentProperty =
        BindableProperty.Create(nameof(Content), typeof(object), typeof(ComboBoxItem));

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(ComboBoxItem));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public override string ToString() => Content?.ToString() ?? string.Empty;
}
