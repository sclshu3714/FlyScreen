using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>密码框，对标 WPF PasswordBox：右侧 Eye 揭示按钮 + 同款输入壳。</summary>
public class PasswordBox : TextBox
{
    public static readonly BindableProperty PasswordProperty =
        BindableProperty.Create(nameof(Password), typeof(string), typeof(PasswordBox), string.Empty,
            BindingMode.TwoWay, propertyChanged: OnPasswordChanged);

    public static readonly BindableProperty PasswordCharProperty =
        BindableProperty.Create(nameof(PasswordChar), typeof(char), typeof(PasswordBox), '*');

    public static readonly BindableProperty IsPasswordRevealedProperty =
        BindableProperty.Create(nameof(IsPasswordRevealed), typeof(bool), typeof(PasswordBox), false,
            propertyChanged: (b, _, _) => ((PasswordBox)b).ApplyReveal());

    public static readonly BindableProperty RevealButtonEnabledProperty =
        BindableProperty.Create(nameof(RevealButtonEnabled), typeof(bool), typeof(PasswordBox), true,
            propertyChanged: (b, _, n) =>
            {
                var box = (PasswordBox)b;
                if (box._reveal is not null)
                    box._reveal.IsVisible = (bool)n;
            });

    public static readonly BindableProperty PeekDurationProperty =
        BindableProperty.Create(nameof(PeekDuration), typeof(TimeSpan), typeof(PasswordBox),
            TimeSpan.FromSeconds(1));

    public static readonly BindableProperty ShowPasswordTipProperty =
        BindableProperty.Create(nameof(ShowPasswordTip), typeof(string), typeof(PasswordBox), string.Empty);

    public static readonly BindableProperty HidePasswordTipProperty =
        BindableProperty.Create(nameof(HidePasswordTip), typeof(string), typeof(PasswordBox), string.Empty);

    private readonly Border _reveal;
    private readonly SymbolIcon _eye = new(Symbol.EyeOpen) { IconSize = 14 };
    private bool _syncing;
    private CancellationTokenSource? _peekCts;

    public PasswordBox()
    {
        HeightRequest = 36;
        MinimumHeightRequest = 36;
        EntryControl.IsPassword = true;
        EntryControl.TextChanged += (_, e) =>
        {
            if (_syncing) return;
            _syncing = true;
            Password = e.NewTextValue ?? string.Empty;
            _syncing = false;
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        };

        _reveal = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            Margin = new Thickness(2, 0, 0, 0),
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            VerticalOptions = LayoutOptions.Center,
            Content = _eye
        };
        _eye.HorizontalOptions = LayoutOptions.Center;
        _eye.VerticalOptions = LayoutOptions.Center;

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await ToggleRevealAsync();
        _reveal.GestureRecognizers.Add(tap);

        AddTrailing(_reveal);
        ApplyReveal();
    }

    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    public char PasswordChar
    {
        get => (char)GetValue(PasswordCharProperty);
        set => SetValue(PasswordCharProperty, value);
    }

    public bool IsPasswordRevealed
    {
        get => (bool)GetValue(IsPasswordRevealedProperty);
        set => SetValue(IsPasswordRevealedProperty, value);
    }

    public bool RevealButtonEnabled
    {
        get => (bool)GetValue(RevealButtonEnabledProperty);
        set => SetValue(RevealButtonEnabledProperty, value);
    }

    public TimeSpan PeekDuration
    {
        get => (TimeSpan)GetValue(PeekDurationProperty);
        set => SetValue(PeekDurationProperty, value);
    }

    public string ShowPasswordTip
    {
        get => (string)GetValue(ShowPasswordTipProperty);
        set => SetValue(ShowPasswordTipProperty, value ?? string.Empty);
    }

    public string HidePasswordTip
    {
        get => (string)GetValue(HidePasswordTipProperty);
        set => SetValue(HidePasswordTipProperty, value ?? string.Empty);
    }

    /// <summary>与 SecurePasswordBox.IsRevealed 同义。</summary>
    public bool IsRevealed
    {
        get => IsPasswordRevealed;
        set => IsPasswordRevealed = value;
    }

    /// <summary>与 SecurePasswordBox.Placeholder 同义。</summary>
    public string Placeholder
    {
        get => PlaceholderText;
        set => PlaceholderText = value ?? string.Empty;
    }

    public event EventHandler? PasswordChanged;

    public void FocusInput() => EntryControl.Focus();

    private async Task ToggleRevealAsync()
    {
        if (!RevealButtonEnabled) return;
        IsPasswordRevealed = !IsPasswordRevealed;
        if (!IsPasswordRevealed) return;

        _peekCts?.Cancel();
        _peekCts = new CancellationTokenSource();
        var token = _peekCts.Token;
        try
        {
            await Task.Delay(PeekDuration, token);
            if (!token.IsCancellationRequested)
                IsPasswordRevealed = false;
        }
        catch (TaskCanceledException)
        {
            // ignored
        }
    }

    private void ApplyReveal()
    {
        // TextBox 基类构造里会调 ApplyTheme→此处；此时派生构造体尚未执行，_reveal 可能仍为 null
        EntryControl.IsPassword = !IsPasswordRevealed;
        if (_eye is not null)
        {
            _eye.Symbol = IsPasswordRevealed ? Symbol.EyeOff : Symbol.EyeOpen;
            _eye.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
        }
        if (_reveal is not null)
            _reveal.IsVisible = RevealButtonEnabled;
    }

    protected override void ApplyTheme()
    {
        base.ApplyTheme();
        ApplyReveal();
    }

    private static void OnPasswordChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (PasswordBox)bindable;
        if (box._syncing) return;
        box._syncing = true;
        box.Text = (string?)newValue ?? string.Empty;
        box._syncing = false;
    }
}
