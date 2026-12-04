using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>自绘开关，对标 WPF ToggleSwitch：40×20 轨道 + 16 拇指。</summary>
public class ToggleSwitch : HorizontalStackLayout
{
    public static readonly BindableProperty IsCheckedProperty =
        BindableProperty.Create(nameof(IsChecked), typeof(bool?), typeof(ToggleSwitch), false,
            BindingMode.TwoWay, propertyChanged: OnCheckedChanged);

    public static readonly BindableProperty OffContentProperty =
        BindableProperty.Create(nameof(OffContent), typeof(object), typeof(ToggleSwitch), null,
            propertyChanged: (b, _, _) => ((ToggleSwitch)b).UpdateContent());

    public static readonly BindableProperty OnContentProperty =
        BindableProperty.Create(nameof(OnContent), typeof(object), typeof(ToggleSwitch), null,
            propertyChanged: (b, _, _) => ((ToggleSwitch)b).UpdateContent());

    public static readonly BindableProperty ContentProperty =
        BindableProperty.Create(nameof(Content), typeof(object), typeof(ToggleSwitch), null,
            propertyChanged: (b, _, _) => ((ToggleSwitch)b).UpdateContent());

    private readonly Border _track = new()
    {
        WidthRequest = 40,
        HeightRequest = 20,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 10 },
        VerticalOptions = LayoutOptions.Center
    };
    private readonly BoxView _thumb = new()
    {
        WidthRequest = 16,
        HeightRequest = 16,
        CornerRadius = 8,
        Color = Colors.White,
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(2, 0, 0, 0),
        HorizontalOptions = LayoutOptions.Start
    };
    private readonly ContentView _labelHost = new()
    {
        Margin = new Thickness(8, 0, 0, 0),
        VerticalOptions = LayoutOptions.Center
    };

    public ToggleSwitch()
    {
        Spacing = 0;
        _track.Content = _thumb;
        Children.Add(_track);
        Children.Add(_labelHost);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            IsChecked = IsChecked != true;
            Toggled?.Invoke(this, new ToggledEventArgs(IsChecked == true));
        };
        GestureRecognizers.Add(tap);
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdateThumb();
        UpdateContent();
    }

    public bool? IsChecked
    {
        get => (bool?)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public object? OffContent
    {
        get => GetValue(OffContentProperty);
        set => SetValue(OffContentProperty, value);
    }

    public object? OnContent
    {
        get => GetValue(OnContentProperty);
        set => SetValue(OnContentProperty, value);
    }

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public event EventHandler<ToggledEventArgs>? Toggled;

    private static void OnCheckedChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var toggle = (ToggleSwitch)bindable;
        toggle.UpdateThumb();
        toggle.UpdateContent();
    }

    private void UpdateThumb()
    {
        var on = IsChecked == true;
        _thumb.HorizontalOptions = on ? LayoutOptions.End : LayoutOptions.Start;
        _thumb.Margin = on ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
        ApplyTheme();
    }

    private void UpdateContent()
    {
        var content = Content ?? (IsChecked == true ? OnContent : OffContent);
        _labelHost.Content = FlyVisuals.ToView(content) ??
            (content is null ? null : new Microsoft.Maui.Controls.Label
            {
                Text = content.ToString(),
                VerticalTextAlignment = TextAlignment.Center,
                TextColor = ThemeColors.Get("TextPrimary", Colors.Black)
            });
    }

    private void ApplyTheme()
    {
        _track.BackgroundColor = IsChecked == true
            ? ThemeColors.Get("Accent", Colors.DodgerBlue)
            : ThemeColors.Get("FillTertiary", ThemeColors.Get("ControlFill", Colors.LightGray));
    }
}

/// <summary>MAUI Editor 版本的 RichTextBox。</summary>
public class RichTextBox : Editor
{
    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(RichTextBox), string.Empty,
            propertyChanged: (b, _, n) => ((RichTextBox)b).Placeholder = (string?)n);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(RichTextBox), new CornerRadius(6));

    public RichTextBox()
    {
        AutoSize = EditorAutoSizeOption.TextChanges;
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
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
