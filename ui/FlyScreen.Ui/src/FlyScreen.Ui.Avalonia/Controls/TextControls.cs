using Avalonia;
using Avalonia.Media;
using FlyScreen.Ui.Typography;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>图标相对内容的位置。</summary>
public enum IconPlacement
{
    Left,
    Right
}

/// <summary>主题化文本，对标 WPF TextBlock。</summary>
public class TextBlock : global::Avalonia.Controls.TextBlock
{
    public static readonly StyledProperty<FontTypography> FontTypographyProperty =
        AvaloniaProperty.Register<TextBlock, FontTypography>(nameof(FontTypography), FontTypography.Body);

    public TextBlock()
    {
        ApplyTypography(FontTypography);
    }

    public FontTypography FontTypography
    {
        get => GetValue(FontTypographyProperty);
        set => SetValue(FontTypographyProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontTypographyProperty)
            ApplyTypography(FontTypography);
    }

    private void ApplyTypography(FontTypography typography)
    {
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, Microsoft YaHei UI, sans-serif");
        (FontSize, FontWeight) = typography switch
        {
            FontTypography.Caption => (12, FontWeight.Normal),
            FontTypography.BodyStrong => (14, FontWeight.SemiBold),
            FontTypography.Subtitle => (20, FontWeight.SemiBold),
            FontTypography.Title => (28, FontWeight.SemiBold),
            FontTypography.TitleLarge => (40, FontWeight.Bold),
            FontTypography.Display => (68, FontWeight.Bold),
            _ => (14, FontWeight.Normal)
        };
    }
}

/// <summary>带占位符与可选图标的文本框。</summary>
public class TextBox : global::Avalonia.Controls.TextBox
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.TextBox);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<TextBox, string>(nameof(PlaceholderText), string.Empty);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<TextBox, object?>(nameof(Icon));

    public static readonly StyledProperty<IconPlacement> IconPlacementProperty =
        AvaloniaProperty.Register<TextBox, IconPlacement>(nameof(IconPlacement), IconPlacement.Left);

    public TextBox()
    {
        MinHeight = 32;
        CornerRadius = new CornerRadius(6);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IconPlacement IconPlacement
    {
        get => GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlaceholderTextProperty)
            Watermark = PlaceholderText;
        else if (change.Property == IconProperty || change.Property == IconPlacementProperty)
        {
            // 先卸下再挂载：同一 Visual 不能同时作为左右 ContentPresenter 的子节点
            InnerLeftContent = null;
            InnerRightContent = null;
            if (Icon is null) return;
            if (IconPlacement == IconPlacement.Left)
                InnerLeftContent = Icon;
            else
                InnerRightContent = Icon;
        }
    }
}

/// <summary>支持占位符、掩码与明文切换的密码框。</summary>
public class PasswordBox : TextBox
{
    public static readonly StyledProperty<string> PasswordProperty =
        AvaloniaProperty.Register<PasswordBox, string>(nameof(Password), string.Empty);

    public static readonly StyledProperty<bool> IsPasswordRevealedProperty =
        AvaloniaProperty.Register<PasswordBox, bool>(nameof(IsPasswordRevealed));

    public static readonly StyledProperty<bool> RevealButtonEnabledProperty =
        AvaloniaProperty.Register<PasswordBox, bool>(nameof(RevealButtonEnabled), true);

    public static readonly StyledProperty<TimeSpan> PeekDurationProperty =
        AvaloniaProperty.Register<PasswordBox, TimeSpan>(nameof(PeekDuration), TimeSpan.FromSeconds(1));

    private bool _syncing;
    private char _mask = '*';

    public PasswordBox()
    {
        PasswordChar = _mask;
        TextChanged += (_, _) =>
        {
            if (_syncing)
                return;
            _syncing = true;
            SetCurrentValue(PasswordProperty, Text ?? string.Empty);
            _syncing = false;
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public string Password
    {
        get => GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    public bool IsPasswordRevealed
    {
        get => GetValue(IsPasswordRevealedProperty);
        set => SetValue(IsPasswordRevealedProperty, value);
    }

    public bool RevealButtonEnabled
    {
        get => GetValue(RevealButtonEnabledProperty);
        set => SetValue(RevealButtonEnabledProperty, value);
    }

    public TimeSpan PeekDuration
    {
        get => GetValue(PeekDurationProperty);
        set => SetValue(PeekDurationProperty, value);
    }

    public event EventHandler? PasswordChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PasswordProperty && !_syncing)
        {
            _syncing = true;
            Text = Password;
            _syncing = false;
        }
        else if (change.Property == PasswordCharProperty && !IsPasswordRevealed)
        {
            _mask = PasswordChar;
        }
        else if (change.Property == IsPasswordRevealedProperty)
        {
            PasswordChar = IsPasswordRevealed ? '\0' : _mask;
        }
    }
}

/// <summary>Avalonia 多行文本实现，提供 WPF RichTextBox 的常用外观 API。</summary>
public class RichTextBox : TextBox
{
    public RichTextBox()
    {
        AcceptsReturn = true;
        TextWrapping = TextWrapping.Wrap;
        MinHeight = 96;
        VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Top;
    }
}
