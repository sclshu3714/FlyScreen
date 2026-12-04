using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public class PasswordBox : TextBox
{
    public static readonly BindableProperty PasswordProperty =
        BindableProperty.Create(nameof(Password), typeof(string), typeof(PasswordBox), string.Empty,
            BindingMode.TwoWay, propertyChanged: OnPasswordChanged);

    public static readonly BindableProperty PasswordCharProperty =
        BindableProperty.Create(nameof(PasswordChar), typeof(char), typeof(PasswordBox), '*');

    public static readonly BindableProperty IsPasswordRevealedProperty =
        BindableProperty.Create(nameof(IsPasswordRevealed), typeof(bool), typeof(PasswordBox), false,
            propertyChanged: (b, _, n) => ((PasswordBox)b).IsPassword = !(bool)n);

    public static readonly BindableProperty RevealButtonEnabledProperty =
        BindableProperty.Create(nameof(RevealButtonEnabled), typeof(bool), typeof(PasswordBox), true);

    public static readonly BindableProperty PeekDurationProperty =
        BindableProperty.Create(nameof(PeekDuration), typeof(TimeSpan), typeof(PasswordBox),
            TimeSpan.FromSeconds(1));

    private bool _syncing;

    public PasswordBox()
    {
        IsPassword = true;
        TextChanged += (_, e) =>
        {
            if (_syncing) return;
            _syncing = true;
            Password = e.NewTextValue ?? string.Empty;
            _syncing = false;
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        };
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

    public event EventHandler? PasswordChanged;

    private static void OnPasswordChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (PasswordBox)bindable;
        if (box._syncing) return;
        box._syncing = true;
        box.Text = (string?)newValue ?? string.Empty;
        box._syncing = false;
    }
}

public sealed class NumberBoxValueChangedEventArgs : EventArgs
{
    public NumberBoxValueChangedEventArgs(double? oldValue, double? newValue)
    {
        OldValue = oldValue;
        NewValue = newValue;
    }

    public double? OldValue { get; }
    public double? NewValue { get; }
}

/// <summary>可空数字输入框，支持格式化和增减按钮。</summary>
public class NumberBox : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double?), typeof(NumberBox), null,
            BindingMode.TwoWay, propertyChanged: OnValueChanged);

    public static readonly BindableProperty MinimumProperty =
        BindableProperty.Create(nameof(Minimum), typeof(double), typeof(NumberBox), double.MinValue);

    public static readonly BindableProperty MaximumProperty =
        BindableProperty.Create(nameof(Maximum), typeof(double), typeof(NumberBox), double.MaxValue);

    public static readonly BindableProperty SmallChangeProperty =
        BindableProperty.Create(nameof(SmallChange), typeof(double), typeof(NumberBox), 1d);

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(NumberBox), string.Empty,
            propertyChanged: (b, _, n) => ((NumberBox)b)._entry.Placeholder = (string?)n);

    public static readonly BindableProperty SpinButtonVisibleProperty =
        BindableProperty.Create(nameof(SpinButtonVisible), typeof(bool), typeof(NumberBox), true,
            propertyChanged: (b, _, n) => ((NumberBox)b).SetSpinVisibility((bool)n));

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(NumberBox),
            new CornerRadius(6), propertyChanged: (b, _, n) => ((NumberBox)b).SetCornerRadius((CornerRadius)n));

    public static readonly BindableProperty FormatStringProperty =
        BindableProperty.Create(nameof(FormatString), typeof(string), typeof(NumberBox), string.Empty,
            propertyChanged: (b, _, _) => ((NumberBox)b).UpdateText());

    private readonly Entry _entry = new() { Keyboard = Keyboard.Numeric };
    private readonly Microsoft.Maui.Controls.Button _decrease = new() { Text = "−", Padding = 0, WidthRequest = 32 };
    private readonly Microsoft.Maui.Controls.Button _increase = new() { Text = "+", Padding = 0, WidthRequest = 32 };
    private readonly Border _border;

    public NumberBox()
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        grid.Children.Add(_entry);
        Grid.SetColumn(_decrease, 1);
        Grid.SetColumn(_increase, 2);
        grid.Children.Add(_decrease);
        grid.Children.Add(_increase);

        _border = new Border
        {
            StrokeThickness = 1,
            Padding = 0,
            Content = grid,
            StrokeShape = new RoundRectangle { CornerRadius = CornerRadius }
        };
        Content = _border;

        _decrease.Clicked += (_, _) => ChangeValue(-SmallChange);
        _increase.Clicked += (_, _) => ChangeValue(SmallChange);
        _entry.Completed += (_, _) => CommitText();
        _entry.Unfocused += (_, _) => CommitText();
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdateText();
    }

    public double? Value
    {
        get => (double?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double SmallChange
    {
        get => (double)GetValue(SmallChangeProperty);
        set => SetValue(SmallChangeProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool SpinButtonVisible
    {
        get => (bool)GetValue(SpinButtonVisibleProperty);
        set => SetValue(SpinButtonVisibleProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public string FormatString
    {
        get => (string)GetValue(FormatStringProperty);
        set => SetValue(FormatStringProperty, value);
    }

    public event EventHandler<NumberBoxValueChangedEventArgs>? ValueChanged;

    private void ChangeValue(double delta) => Value = Math.Clamp((Value ?? 0) + delta, Minimum, Maximum);

    private void CommitText()
    {
        if (string.IsNullOrWhiteSpace(_entry.Text))
            Value = null;
        else if (double.TryParse(_entry.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value))
            Value = Math.Clamp(value, Minimum, Maximum);
        UpdateText();
    }

    private void UpdateText() =>
        _entry.Text = Value is null
            ? string.Empty
            : string.IsNullOrWhiteSpace(FormatString)
                ? Value.Value.ToString(CultureInfo.CurrentCulture)
                : Value.Value.ToString(FormatString, CultureInfo.CurrentCulture);

    private void SetSpinVisibility(bool visible)
    {
        _decrease.IsVisible = visible;
        _increase.IsVisible = visible;
    }

    private void SetCornerRadius(CornerRadius radius) =>
        _border.StrokeShape = new RoundRectangle { CornerRadius = radius };

    private void ApplyTheme()
    {
        _border.Stroke = ThemeColors.Get("ControlStroke", Colors.Gray);
        _border.BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        _entry.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _entry.PlaceholderColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        _decrease.TextColor = _increase.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _decrease.BackgroundColor = _increase.BackgroundColor = Colors.Transparent;
    }

    private static void OnValueChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (NumberBox)bindable;
        box.UpdateText();
        box.ValueChanged?.Invoke(box,
            new NumberBoxValueChangedEventArgs((double?)oldValue, (double?)newValue));
    }
}

public class ToggleSwitch : Grid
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

    private readonly Switch _switch = new();
    private readonly Microsoft.Maui.Controls.Label _label = new() { VerticalTextAlignment = TextAlignment.Center };
    private bool _syncing;

    public ToggleSwitch()
    {
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        Children.Add(_switch);
        Grid.SetColumn(_label, 1);
        Children.Add(_label);
        _switch.Toggled += (_, e) =>
        {
            if (_syncing) return;
            IsChecked = e.Value;
            Toggled?.Invoke(this, e);
        };
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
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

    public event EventHandler<ToggledEventArgs>? Toggled;

    private static void OnCheckedChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var toggle = (ToggleSwitch)bindable;
        toggle._syncing = true;
        toggle._switch.IsToggled = (bool?)newValue == true;
        toggle._syncing = false;
        toggle.UpdateContent();
    }

    private void UpdateContent() => _label.Text =
        (IsChecked == true ? OnContent : OffContent)?.ToString() ?? string.Empty;

    private void ApplyTheme()
    {
        _switch.OnColor = ThemeColors.Get("Accent");
        _label.TextColor = ThemeColors.Get("TextPrimary");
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
