using Avalonia;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class NumberBoxValueChangedEventArgs(double? oldValue, double? newValue) : EventArgs
{
    public double? OldValue { get; } = oldValue;
    public double? NewValue { get; } = newValue;
}

/// <summary>数字输入框，对标 WPF NumberBox。</summary>
public class NumberBox : global::Avalonia.Controls.NumericUpDown
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.NumericUpDown);

    public new static readonly StyledProperty<double?> ValueProperty =
        AvaloniaProperty.Register<NumberBox, double?>(nameof(Value));

    public new static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(Minimum), double.MinValue);

    public new static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(Maximum), double.MaxValue);

    public static readonly StyledProperty<double> SmallChangeProperty =
        AvaloniaProperty.Register<NumberBox, double>(nameof(SmallChange), 1d);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<NumberBox, string>(nameof(PlaceholderText), string.Empty);

    public static readonly StyledProperty<bool> SpinButtonVisibleProperty =
        AvaloniaProperty.Register<NumberBox, bool>(nameof(SpinButtonVisible), true);

    private bool _syncing;

    public NumberBox()
    {
        MinHeight = 32;
        CornerRadius = new CornerRadius(6);
        ClipValueToMinMax = true;
        SyncNativeProperties();
    }

    public new double? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public new double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public new double Maximum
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

    public new event EventHandler<NumberBoxValueChangedEventArgs>? ValueChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (_syncing)
            return;

        if (change.Property == ValueProperty)
        {
            var oldValue = change.OldValue as double?;
            SyncNativeProperties();
            ValueChanged?.Invoke(this, new NumberBoxValueChangedEventArgs(oldValue, Value));
        }
        else if (change.Property == MinimumProperty ||
                 change.Property == MaximumProperty ||
                 change.Property == SmallChangeProperty ||
                 change.Property == PlaceholderTextProperty ||
                 change.Property == SpinButtonVisibleProperty)
        {
            SyncNativeProperties();
        }
        else if (change.Property == global::Avalonia.Controls.NumericUpDown.ValueProperty)
        {
            _syncing = true;
            SetCurrentValue(ValueProperty, base.Value is { } value ? (double)value : null);
            _syncing = false;
        }
    }

    private void SyncNativeProperties()
    {
        _syncing = true;
        base.Minimum = ToDecimal(Minimum);
        base.Maximum = ToDecimal(Maximum);
        Increment = Math.Max(0, ToDecimal(Math.Abs(SmallChange)));
        base.Value = Value is { } value ? ToDecimal(Math.Clamp(value, Minimum, Maximum)) : null;
        Watermark = PlaceholderText;
        ShowButtonSpinner = SpinButtonVisible;
        _syncing = false;
    }

    private static decimal ToDecimal(double value)
    {
        if (double.IsNaN(value))
            return 0;
        if (value >= (double)decimal.MaxValue)
            return decimal.MaxValue;
        if (value <= (double)decimal.MinValue)
            return decimal.MinValue;
        return (decimal)value;
    }
}
