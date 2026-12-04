using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Fluent 按钮，对标 WPF Button（Appearance + Icon）。</summary>
public class Button : global::Avalonia.Controls.Button, IAppearanceControl, IIconControl
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.Button);

    public static readonly StyledProperty<ControlAppearance> AppearanceProperty =
        AvaloniaProperty.Register<Button, ControlAppearance>(nameof(Appearance), ControlAppearance.Primary);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<Button, object?>(nameof(Icon));

    public static readonly StyledProperty<bool> ShowContentProperty =
        AvaloniaProperty.Register<Button, bool>(nameof(ShowContent), true);

    private bool _updatingContent;
    private object? _logicalContent;
    private StackPanel? _compositeContent;
    private ContentControl? _iconHost;
    private ContentControl? _contentHost;

    public Button()
    {
        MinHeight = 32;
        Padding = new Thickness(12, 6);
        CornerRadius = new CornerRadius(6);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        AttachedToVisualTree += (_, _) =>
        {
            ApplyAppearance();
            RebuildContent();
        };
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

    public bool ShowContent
    {
        get => GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ContentProperty && !_updatingContent)
            _logicalContent = change.NewValue;

        if (change.Property == AppearanceProperty)
            ApplyAppearance();
        else if (change.Property == IconProperty ||
                 change.Property == ShowContentProperty ||
                 (change.Property == ContentProperty && !_updatingContent))
            RebuildContent();
    }

    private void ApplyAppearance()
    {
        var foreground = Resource("TextPrimaryBrush", Brushes.Black);
        var accent = Resource("AccentBrush", Brushes.DodgerBlue);

        (Background, Foreground, BorderBrush) = Appearance switch
        {
            ControlAppearance.Secondary =>
                (Resource("ControlFillBrush", Brushes.Transparent), foreground,
                    Resource("ControlStrokeBrush", Brushes.Gray)),
            ControlAppearance.Info =>
                (Resource("InfoBrush", accent), Brushes.White, Resource("InfoBrush", accent)),
            ControlAppearance.Success =>
                (Resource("SuccessBrush", Brushes.Green), Brushes.White, Resource("SuccessBrush", Brushes.Green)),
            ControlAppearance.Caution =>
                (Resource("CautionBrush", Brushes.Orange), Brushes.White, Resource("CautionBrush", Brushes.Orange)),
            ControlAppearance.Danger =>
                (Resource("DangerBrush", Brushes.Red), Brushes.White, Resource("DangerBrush", Brushes.Red)),
            ControlAppearance.Light =>
                (Brushes.White, Brushes.Black, Resource("ControlStrokeBrush", Brushes.LightGray)),
            ControlAppearance.Dark =>
                (Brushes.Black, Brushes.White, Brushes.Black),
            ControlAppearance.Transparent =>
                (Brushes.Transparent, foreground, Brushes.Transparent),
            _ => (accent, Resource("TextOnAccentBrush", Brushes.White), accent)
        };
        BorderThickness = new Thickness(1);
    }

    private void RebuildContent()
    {
        if (_updatingContent)
            return;

        _updatingContent = true;
        try
        {
            if (Icon is null)
            {
                if (_iconHost is not null)
                    _iconHost.Content = null;
                if (_contentHost is not null)
                    _contentHost.Content = null;
                Content = ShowContent ? _logicalContent : null;
                return;
            }

            Content = null;
            _iconHost ??= new ContentControl();
            _contentHost ??= new ContentControl
            {
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _compositeContent ??= new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { _iconHost, _contentHost }
            };
            _compositeContent.Spacing = ShowContent && _logicalContent is not null ? 8 : 0;
            _iconHost.Content = Icon;
            if (ShowContent && _logicalContent is not null)
                _contentHost.Content = _logicalContent;
            else
                _contentHost.Content = null;
            Content = _compositeContent;
        }
        finally
        {
            _updatingContent = false;
        }
    }

    private static IBrush Resource(string key, IBrush fallback)
    {
        var app = Application.Current;
        return app?.TryGetResource(key, app.ActualThemeVariant, out var value) == true &&
               value is IBrush brush
            ? brush
            : fallback;
    }
}
