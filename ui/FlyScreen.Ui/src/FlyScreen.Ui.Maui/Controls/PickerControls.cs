using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// 日期选择：对标 WPF CalendarDatePicker。
/// 不继承 MAUI DatePicker，避免库与宿主 MAUI 主版本不一致时出现 Date 签名 MissingMethodException。
/// </summary>
public class CalendarDatePicker : Border
{
    public static readonly BindableProperty SelectedDateProperty =
        BindableProperty.Create(nameof(SelectedDate), typeof(DateTime?), typeof(CalendarDatePicker), null,
            BindingMode.TwoWay, propertyChanged: OnSelectedDateChanged);

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(CalendarDatePicker), string.Empty,
            propertyChanged: (b, _, _) => ((CalendarDatePicker)b).RefreshText());

    public static readonly BindableProperty IsCalendarOpenProperty =
        BindableProperty.Create(nameof(IsCalendarOpen), typeof(bool), typeof(CalendarDatePicker), false,
            BindingMode.TwoWay, propertyChanged: OnCalendarOpenChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CalendarDatePicker),
            new CornerRadius(6), propertyChanged: (b, _, n) =>
                ((CalendarDatePicker)b).StrokeShape = new RoundRectangle { CornerRadius = (CornerRadius)n });

    public static readonly BindableProperty FormatProperty =
        BindableProperty.Create(nameof(Format), typeof(string), typeof(CalendarDatePicker),
            CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern,
            propertyChanged: (b, _, _) => ((CalendarDatePicker)b).RefreshText());

    private readonly Label _label = new()
    {
        VerticalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.NoWrap,
        HorizontalOptions = LayoutOptions.Fill
    };
    private readonly DatePicker _picker = new()
    {
        Opacity = 0.01,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill
    };
    private bool _syncing;

    public CalendarDatePicker()
    {
        HeightRequest = 32;
        MinimumHeightRequest = 32;
        Padding = new Thickness(12, 6);
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) };

        // 透明原生 DatePicker 叠在标签上，承接系统日历；外观由外框 + Label 呈现
        var grid = new Grid();
        grid.Add(_label);
        grid.Add(_picker);
        Content = grid;

        _picker.DateSelected += (_, e) =>
        {
            if (_syncing) return;
            SelectedDate = e.NewDate.Date;
            IsCalendarOpen = false;
        };
        _picker.Focused += (_, _) => SetValue(IsCalendarOpenProperty, true);
        _picker.Unfocused += (_, _) => SetValue(IsCalendarOpenProperty, false);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            IsCalendarOpen = true;
            _picker.Focus();
        };
        _label.GestureRecognizers.Add(tap);

        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        RefreshText();
        SyncPickerDate(SelectedDate);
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

    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    private static void OnSelectedDateChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (CalendarDatePicker)bindable;
        picker.SyncPickerDate(newValue as DateTime?);
        picker.RefreshText();
    }

    private static void OnCalendarOpenChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (CalendarDatePicker)bindable;
        if ((bool)newValue)
            picker._picker.Focus();
        else
            picker._picker.Unfocus();
    }

    private void SyncPickerDate(DateTime? date)
    {
        _syncing = true;
        try
        {
            // 通过 SetValue 写 Date，避免直接调用可能因 MAUI 8/10 签名不一致而 MissingMethod 的 set_Date
            if (date is { } d)
                _picker.SetValue(DatePicker.DateProperty, d.Date);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshText()
    {
        if (SelectedDate is { } date)
        {
            _label.Text = date.ToString(Format, CultureInfo.CurrentCulture);
            _label.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        }
        else
        {
            _label.Text = string.IsNullOrEmpty(PlaceholderText) ? " " : PlaceholderText;
            _label.TextColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        }
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.White);
        Stroke = ThemeColors.Get("ControlStroke", Colors.LightGray);
        RefreshText();
    }
}

/// <summary>
/// 时间选择：对标 WPF TimePicker。组合壳 + 原生 TimePicker，规避宿主 MAUI 版本 API 漂移。
/// </summary>
public class TimePicker : Border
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
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(TimePicker), string.Empty,
            propertyChanged: (b, _, _) => ((TimePicker)b).UpdateDisplay());

    public static readonly BindableProperty DisplayTextProperty =
        BindableProperty.Create(nameof(DisplayText), typeof(string), typeof(TimePicker), string.Empty);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(TimePicker),
            new CornerRadius(6), propertyChanged: (b, _, n) =>
                ((TimePicker)b).StrokeShape = new RoundRectangle { CornerRadius = (CornerRadius)n });

    private readonly Label _label = new()
    {
        VerticalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.NoWrap,
        HorizontalOptions = LayoutOptions.Fill
    };
    private readonly Microsoft.Maui.Controls.TimePicker _picker = new()
    {
        Opacity = 0.01,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill
    };
    private bool _syncing;

    public TimePicker()
    {
        HeightRequest = 32;
        MinimumHeightRequest = 32;
        Padding = new Thickness(12, 6);
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) };

        var grid = new Grid();
        grid.Add(_label);
        grid.Add(_picker);
        Content = grid;

        _picker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Microsoft.Maui.Controls.TimePicker.Time) || _syncing)
                return;
            SelectedTime = ReadPickerTime();
            UpdateDisplay();
        };
        _picker.Focused += (_, _) => SetValue(IsDropDownOpenProperty, true);
        _picker.Unfocused += (_, _) => SetValue(IsDropDownOpenProperty, false);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            IsDropDownOpen = true;
            _picker.Focus();
        };
        _label.GestureRecognizers.Add(tap);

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
        picker.SyncPickerTime(newValue as TimeSpan?);
        picker.UpdateDisplay();
    }

    private static void OnDropDownOpenChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var picker = (TimePicker)bindable;
        if ((bool)newValue)
            picker._picker.Focus();
        else
            picker._picker.Unfocus();
    }

    private void SyncPickerTime(TimeSpan? time)
    {
        _syncing = true;
        try
        {
            if (time is { } t)
                _picker.SetValue(Microsoft.Maui.Controls.TimePicker.TimeProperty, t);
        }
        finally
        {
            _syncing = false;
        }
    }

    private TimeSpan? ReadPickerTime()
    {
        var value = _picker.GetValue(Microsoft.Maui.Controls.TimePicker.TimeProperty);
        return value as TimeSpan? ?? (value is TimeSpan ts ? ts : null);
    }

    private void UpdateDisplay()
    {
        var format = Is12Hour ? "h:mm tt" : "HH:mm";
        if (SelectedTime is { } time)
        {
            DisplayText = DateTime.Today.Add(time).ToString(format, CultureInfo.CurrentCulture);
            _label.Text = DisplayText;
            _label.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        }
        else
        {
            DisplayText = string.Empty;
            _label.Text = string.IsNullOrEmpty(PlaceholderText) ? " " : PlaceholderText;
            _label.TextColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        }
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.White);
        Stroke = ThemeColors.Get("ControlStroke", Colors.LightGray);
        UpdateDisplay();
    }
}
