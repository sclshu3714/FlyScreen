using System.Globalization;
using Avalonia;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>开关，对标 WPF ToggleSwitch。</summary>
public class ToggleSwitch : global::Avalonia.Controls.ToggleSwitch
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.ToggleSwitch);
}

/// <summary>复选框，对标 WPF CheckBox。</summary>
public class CheckBox : global::Avalonia.Controls.CheckBox
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.CheckBox);

    public CheckBox()
    {
        MinHeight = 32;
    }
}

/// <summary>带圆角外观的下拉框。</summary>
public class ComboBox : global::Avalonia.Controls.ComboBox
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.ComboBox);

    public ComboBox()
    {
        MinHeight = 32;
        CornerRadius = new CornerRadius(6);
    }

    protected override global::Avalonia.Controls.Control CreateContainerForItemOverride(
        object? item,
        int index,
        object? recycleKey) => new ComboBoxItem();
}

/// <summary>带可选图标的下拉项。</summary>
public class ComboBoxItem : global::Avalonia.Controls.ComboBoxItem, IIconControl
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.ComboBoxItem);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<ComboBoxItem, object?>(nameof(Icon));

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
}

/// <summary>日历日期选择器，对标 WPF CalendarDatePicker。</summary>
public class CalendarDatePicker : global::Avalonia.Controls.CalendarDatePicker
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.CalendarDatePicker);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<CalendarDatePicker, string>(nameof(PlaceholderText), string.Empty);

    public CalendarDatePicker()
    {
        MinHeight = 32;
        CornerRadius = new CornerRadius(6);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlaceholderTextProperty)
            Watermark = PlaceholderText;
    }
}

/// <summary>时间选择器，对标 WPF TimePicker。</summary>
public class TimePicker : global::Avalonia.Controls.TimePicker
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.TimePicker);

    public const string Clock12Hour = "12HourClock";
    public const string Clock24Hour = "24HourClock";

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<TimePicker, bool>(nameof(IsDropDownOpen));

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<TimePicker, string>(nameof(PlaceholderText), string.Empty);

    public static readonly DirectProperty<TimePicker, string> DisplayTextProperty =
        AvaloniaProperty.RegisterDirect<TimePicker, string>(
            nameof(DisplayText), picker => picker.DisplayText);

    private string _displayText = string.Empty;

    public TimePicker()
    {
        MinHeight = 32;
        CornerRadius = new CornerRadius(6);
        UpdateDisplayText();
    }

    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public string DisplayText
    {
        get => _displayText;
        private set => SetAndRaise(DisplayTextProperty, ref _displayText, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedTimeProperty || change.Property == ClockIdentifierProperty)
            UpdateDisplayText();
    }

    private void UpdateDisplayText()
    {
        DisplayText = SelectedTime is { } time
            ? DateTime.Today.Add(time).ToString(
                string.Equals(ClockIdentifier, Clock12Hour, StringComparison.OrdinalIgnoreCase)
                    ? "h:mm tt"
                    : "HH:mm",
                CultureInfo.CurrentCulture)
            : string.Empty;
    }
}
