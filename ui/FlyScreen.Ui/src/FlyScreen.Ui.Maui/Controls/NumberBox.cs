using System.Globalization;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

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

/// <summary>数字输入框，视觉对标 WPF NumberBox：右侧竖排 ChevronUp / ChevronDown。</summary>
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
            propertyChanged: (b, _, n) => ((NumberBox)b)._spin.IsVisible = (bool)n);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(NumberBox),
            new CornerRadius(6), propertyChanged: (b, _, n) =>
                ((NumberBox)b)._border.StrokeShape = new RoundRectangle { CornerRadius = (CornerRadius)n });

    public static readonly BindableProperty FormatStringProperty =
        BindableProperty.Create(nameof(FormatString), typeof(string), typeof(NumberBox), string.Empty,
            propertyChanged: (b, _, _) => ((NumberBox)b).UpdateText());

    private readonly Entry _entry = FlyInput.Configure(new Entry(), numeric: true);
    private readonly Border _border = new()
    {
        StrokeThickness = 1,
        Padding = new Thickness(4, 0),
        HeightRequest = 32,
        MinimumHeightRequest = 32,
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) }
    };
    private readonly VerticalStackLayout _spin = new()
    {
        Spacing = 0,
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(0, 0, 2, 0),
        WidthRequest = 28
    };
    private readonly Border _increase;
    private readonly Border _decrease;
    private readonly SymbolIcon _upIcon = new(Symbol.ChevronUp) { IconSize = 10 };
    private readonly SymbolIcon _downIcon = new(Symbol.ChevronDown) { IconSize = 10 };

    public NumberBox()
    {
        _increase = CreateSpinButton(_upIcon, () => ChangeValue(SmallChange));
        _decrease = CreateSpinButton(_downIcon, () => ChangeValue(-SmallChange));
        _spin.Children.Add(_increase);
        _spin.Children.Add(_decrease);

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            VerticalOptions = LayoutOptions.Fill,
            HorizontalOptions = LayoutOptions.Fill
        };
        // 与 TextBox 一致：Entry 填满 32 高壳层，文字靠 VerticalTextAlignment + Win Handler 居中
        _entry.HeightRequest = -1;
        _entry.MinimumHeightRequest = 0;
        _entry.VerticalOptions = LayoutOptions.Fill;
        _entry.HorizontalOptions = LayoutOptions.Fill;
        grid.Add(_entry, 0);
        grid.Add(_spin, 1);

        _border.Content = grid;
        Content = _border;

        _entry.Completed += (_, _) => CommitText();
        _entry.Unfocused += (_, _) =>
        {
            CommitText();
            ApplyChrome(focused: false);
        };
        _entry.Focused += (_, _) => ApplyChrome(focused: true);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => ApplyChrome(hovered: true);
        pointer.PointerExited += (_, _) => ApplyChrome(hovered: false);
        _border.GestureRecognizers.Add(pointer);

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

    private bool _hovered;
    private bool _focused;

    private static Border CreateSpinButton(SymbolIcon icon, Action onTap)
    {
        var host = new Border
        {
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            WidthRequest = 28,
            HeightRequest = 14,
            Padding = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            Content = icon,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Center
        };
        icon.HorizontalOptions = LayoutOptions.Center;
        icon.VerticalOptions = LayoutOptions.Center;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        host.GestureRecognizers.Add(tap);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            host.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
            icon.Foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        };
        pointer.PointerExited += (_, _) =>
        {
            host.BackgroundColor = Colors.Transparent;
            icon.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
        };
        pointer.PointerPressed += (_, _) =>
        {
            host.BackgroundColor = ThemeColors.Get("ControlFillPressed", Colors.Transparent);
            icon.Foreground = ThemeColors.Get("Accent", Colors.DodgerBlue);
        };
        pointer.PointerReleased += (_, _) =>
        {
            host.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
            icon.Foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        };
        host.GestureRecognizers.Add(pointer);
        return host;
    }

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

    private void ApplyChrome(bool? hovered = null, bool? focused = null)
    {
        if (hovered is { } h) _hovered = h;
        if (focused is { } f) _focused = f;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        var accent = ThemeColors.Get("Accent", Colors.DodgerBlue);
        var stroke = ThemeColors.Get("ControlStroke", Colors.Gray);
        _border.Stroke = _focused || _hovered ? accent : stroke;
        _border.BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        _entry.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _entry.PlaceholderColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        var iconColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        _upIcon.Foreground = iconColor;
        _downIcon.Foreground = iconColor;
        Opacity = IsEnabled ? 1 : 0.45;
    }

    private static void OnValueChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (NumberBox)bindable;
        box.UpdateText();
        box.ValueChanged?.Invoke(box,
            new NumberBoxValueChangedEventArgs((double?)oldValue, (double?)newValue));
    }
}
