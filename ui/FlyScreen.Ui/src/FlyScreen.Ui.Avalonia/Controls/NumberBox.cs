using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Icons;
using AvaThickness = Avalonia.Thickness;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class NumberBoxValueChangedEventArgs(double? oldValue, double? newValue) : EventArgs
{
    public double? OldValue { get; } = oldValue;
    public double? NewValue { get; } = newValue;
}

/// <summary>数字输入框，视觉对标 WPF NumberBox：右侧竖排 ChevronUp / ChevronDown。</summary>
public class NumberBox : Border
{
    public static readonly StyledProperty<double?> ValueProperty =
        AvaloniaProperty.Register<NumberBox, double?>(nameof(Value));

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(Minimum), double.MinValue);

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(Maximum), double.MaxValue);

    public static readonly StyledProperty<double> SmallChangeProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(SmallChange), 1d);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<NumberBox, string>(nameof(PlaceholderText), string.Empty);

    public static readonly StyledProperty<bool> SpinButtonVisibleProperty =
        AvaloniaProperty.Register<NumberBox, bool>(nameof(SpinButtonVisible), true);

    public static readonly StyledProperty<string> FormatStringProperty =
        AvaloniaProperty.Register<NumberBox, string>(nameof(FormatString), string.Empty);

    private readonly TextBox _entry = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new AvaThickness(0),
        Padding = new AvaThickness(4, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Stretch
    };
    private readonly StackPanel _spin = new()
    {
        Orientation = Orientation.Vertical,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new AvaThickness(0, 0, 2, 0),
        Width = 28
    };
    private readonly RepeatButton _increase = CreateSpinButton(Symbol.ChevronUp);
    private readonly RepeatButton _decrease = CreateSpinButton(Symbol.ChevronDown);
    private bool _syncing;

    public NumberBox()
    {
        MinHeight = 32;
        Height = 32;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new AvaThickness(1);
        ClipToBounds = true;

        _spin.Children.Add(_increase);
        _spin.Children.Add(_decrease);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        grid.Children.Add(_entry);
        Grid.SetColumn(_spin, 1);
        grid.Children.Add(_spin);
        Child = grid;

        _increase.Click += (_, _) => ChangeValue(SmallChange);
        _decrease.Click += (_, _) => ChangeValue(-SmallChange);
        _entry.LostFocus += (_, _) => CommitText();
        _entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitText();
                e.Handled = true;
            }
        };

        PropertyChanged += OnOwnPropertyChanged;
        FlyTheme.Track(this, ApplyTheme);
        UpdateText();
        UpdatePlaceholder();
        UpdateSpinVisibility();
    }

    public double? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double SmallChange
    {
        get => GetValue(SmallChangeProperty);
        set => SetValue(SmallChangeProperty, value);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool SpinButtonVisible
    {
        get => GetValue(SpinButtonVisibleProperty);
        set => SetValue(SpinButtonVisibleProperty, value);
    }

    public string FormatString
    {
        get => GetValue(FormatStringProperty);
        set => SetValue(FormatStringProperty, value);
    }

    public event EventHandler<NumberBoxValueChangedEventArgs>? ValueChanged;

    private static RepeatButton CreateSpinButton(Symbol symbol)
    {
        var icon = new SymbolIcon { Symbol = symbol, IconSize = 10 };
        return new RepeatButton
        {
            Content = icon,
            Width = 28,
            Height = 14,
            Padding = new AvaThickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new AvaThickness(0),
            Focusable = false,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
    }

    private void OnOwnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ValueProperty)
        {
            var old = e.GetOldValue<double?>();
            if (!_syncing)
            {
                UpdateText();
                ValueChanged?.Invoke(this, new NumberBoxValueChangedEventArgs(old, Value));
            }
        }
        else if (e.Property == FormatStringProperty)
            UpdateText();
        else if (e.Property == PlaceholderTextProperty)
            UpdatePlaceholder();
        else if (e.Property == SpinButtonVisibleProperty)
            UpdateSpinVisibility();
        else if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty)
            ApplyTheme();
    }

    private void ChangeValue(double delta) =>
        Value = Math.Clamp((Value ?? 0) + delta, Minimum, Maximum);

    private void CommitText()
    {
        if (string.IsNullOrWhiteSpace(_entry.Text))
            Value = null;
        else if (double.TryParse(_entry.Text, System.Globalization.NumberStyles.Float,
                     System.Globalization.CultureInfo.CurrentCulture, out var value))
            Value = Math.Clamp(value, Minimum, Maximum);
        UpdateText();
    }

    private void UpdateText()
    {
        _syncing = true;
        _entry.Text = Value is null
            ? string.Empty
            : string.IsNullOrWhiteSpace(FormatString)
                ? Value.Value.ToString(System.Globalization.CultureInfo.CurrentCulture)
                : Value.Value.ToString(FormatString, System.Globalization.CultureInfo.CurrentCulture);
        _syncing = false;
    }

    private void UpdatePlaceholder() => _entry.Watermark = PlaceholderText;

    private void UpdateSpinVisibility() => _spin.IsVisible = SpinButtonVisible;

    private void ApplyTheme()
    {
        IBrush Brush(string key, IBrush fallback) =>
            Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true && v is IBrush b
                ? b
                : fallback;

        Background = Brush("ControlFillBrush", Brushes.Transparent);
        BorderBrush = IsPointerOver || IsKeyboardFocusWithin
            ? Brush("AccentBrush", Brushes.DodgerBlue)
            : Brush("ControlStrokeBrush", Brushes.Gray);
        _entry.Foreground = Brush("TextPrimaryBrush", Brushes.Black);
    }
}
