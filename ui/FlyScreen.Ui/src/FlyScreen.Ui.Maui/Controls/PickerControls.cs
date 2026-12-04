using System.Globalization;

namespace FlyScreen.Ui.Maui.Controls;

public class CalendarDatePicker : Microsoft.Maui.Controls.DatePicker
{
    public static readonly BindableProperty SelectedDateProperty =
        BindableProperty.Create(nameof(SelectedDate), typeof(DateTime?), typeof(CalendarDatePicker), null,
            BindingMode.TwoWay, propertyChanged: OnSelectedDateChanged);

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(CalendarDatePicker), string.Empty);

    public static readonly BindableProperty IsCalendarOpenProperty =
        BindableProperty.Create(nameof(IsCalendarOpen), typeof(bool), typeof(CalendarDatePicker), false,
            BindingMode.TwoWay, propertyChanged: OnCalendarOpenChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CalendarDatePicker),
            new CornerRadius(6));

    private bool _syncing;

    public CalendarDatePicker()
    {
        Format = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern;
        DateSelected += (_, e) =>
        {
            if (_syncing) return;
            SelectedDate = e.NewDate.Date;
        };
        Focused += (_, _) => SetValue(IsCalendarOpenProperty, true);
        Unfocused += (_, _) => SetValue(IsCalendarOpenProperty, false);
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool IsCalendarOpen
    {
        get => (bool)GetValue(IsCalendarOpenProperty);
        set => SetValue(IsCalendarOpenProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private static void OnSelectedDateChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (CalendarDatePicker)bindable;
        if (newValue is not DateTime date) return;
        picker._syncing = true;
        picker.Date = date.Date;
        picker._syncing = false;
    }

    private static void OnCalendarOpenChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (CalendarDatePicker)bindable;
        if ((bool)newValue)
            picker.Focus();
        else
            picker.Unfocus();
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
    }
}

public class TimePicker : Microsoft.Maui.Controls.TimePicker
{
    public const string Clock12Hour = "12HourClock";
    public const string Clock24Hour = "24HourClock";

    public static readonly BindableProperty SelectedTimeProperty =
        BindableProperty.Create(nameof(SelectedTime), typeof(TimeSpan?), typeof(TimePicker), null,
            BindingMode.TwoWay, propertyChanged: OnSelectedTimeChanged);

    public static readonly BindableProperty ClockIdentifierProperty =
        BindableProperty.Create(nameof(ClockIdentifier), typeof(string), typeof(TimePicker), Clock24Hour,
            propertyChanged: (b, _, _) => ((TimePicker)b).UpdateDisplay());

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(TimePicker), false,
            BindingMode.TwoWay, propertyChanged: OnDropDownOpenChanged);

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(TimePicker), string.Empty);

    public static readonly BindableProperty DisplayTextProperty =
        BindableProperty.Create(nameof(DisplayText), typeof(string), typeof(TimePicker), string.Empty);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(TimePicker), new CornerRadius(6));

    private bool _syncing;

    public TimePicker()
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Time) || _syncing) return;
            SelectedTime = Time;
            UpdateDisplay();
        };
        Focused += (_, _) => SetValue(IsDropDownOpenProperty, true);
        Unfocused += (_, _) => SetValue(IsDropDownOpenProperty, false);
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdateDisplay();
    }

    public TimeSpan? SelectedTime
    {
        get => (TimeSpan?)GetValue(SelectedTimeProperty);
        set => SetValue(SelectedTimeProperty, value);
    }

    public string ClockIdentifier
    {
        get => (string)GetValue(ClockIdentifierProperty);
        set => SetValue(ClockIdentifierProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public string DisplayText
    {
        get => (string)GetValue(DisplayTextProperty);
        private set => SetValue(DisplayTextProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private bool Is12Hour =>
        string.Equals(ClockIdentifier, Clock12Hour, StringComparison.OrdinalIgnoreCase);

    private static void OnSelectedTimeChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (TimePicker)bindable;
        if (newValue is TimeSpan time)
        {
            picker._syncing = true;
            picker.Time = time;
            picker._syncing = false;
        }
        picker.UpdateDisplay();
    }

    private static void OnDropDownOpenChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (TimePicker)bindable;
        if ((bool)newValue)
            picker.Focus();
        else
            picker.Unfocus();
    }

    private void UpdateDisplay()
    {
        Format = Is12Hour ? "h:mm tt" : "HH:mm";
        DisplayText = SelectedTime is { } time
            ? DateTime.Today.Add(time).ToString(Format, CultureInfo.CurrentCulture)
            : string.Empty;
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
    }
}
