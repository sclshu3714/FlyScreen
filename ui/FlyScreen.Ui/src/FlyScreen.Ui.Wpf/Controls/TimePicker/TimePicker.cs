using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>时间选择器，对标 WPF-UI TimePicker。</summary>
[TemplatePart(Name = "PART_Button", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_Popup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_Hour", Type = typeof(ComboBox))]
[TemplatePart(Name = "PART_Minute", Type = typeof(ComboBox))]
[TemplatePart(Name = "PART_Period", Type = typeof(ComboBox))]
public class TimePicker : System.Windows.Controls.Control
{
    public const string Clock12Hour = "12HourClock";
    public const string Clock24Hour = "24HourClock";

    private System.Windows.Controls.Button? _button;
    private ComboBox? _hour;
    private ComboBox? _minute;
    private ComboBox? _period;
    private bool _syncing;

    static TimePicker()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TimePicker),
            new FrameworkPropertyMetadata(typeof(TimePicker)));
    }

    public static readonly DependencyProperty SelectedTimeProperty =
        DependencyProperty.Register(nameof(SelectedTime), typeof(TimeSpan?), typeof(TimePicker),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedTimeChanged));

    public static readonly DependencyProperty ClockIdentifierProperty =
        DependencyProperty.Register(nameof(ClockIdentifier), typeof(string), typeof(TimePicker),
            new PropertyMetadata(Clock24Hour, OnClockIdentifierChanged));

    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(TimePicker),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(TimePicker),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DisplayTextProperty =
        DependencyProperty.Register(nameof(DisplayText), typeof(string), typeof(TimePicker),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(TimePicker),
            new PropertyMetadata(new CornerRadius(6)));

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

    public override void OnApplyTemplate()
    {
        if (_button is not null)
            _button.Click -= OnButtonClick;
        DetachCombo(_hour);
        DetachCombo(_minute);
        DetachCombo(_period);

        base.OnApplyTemplate();

        _button = GetTemplateChild("PART_Button") as System.Windows.Controls.Button;
        _hour = GetTemplateChild("PART_Hour") as ComboBox;
        _minute = GetTemplateChild("PART_Minute") as ComboBox;
        _period = GetTemplateChild("PART_Period") as ComboBox;

        if (_button is not null)
            _button.Click += OnButtonClick;

        PopulateCombos();
        AttachCombo(_hour);
        AttachCombo(_minute);
        AttachCombo(_period);
        SyncCombosFromTime();
        UpdateDisplay();
    }

    private void OnButtonClick(object sender, RoutedEventArgs e) =>
        IsDropDownOpen = !IsDropDownOpen;

    private void AttachCombo(ComboBox? box)
    {
        if (box is not null)
            box.SelectionChanged += OnComboChanged;
    }

    private void DetachCombo(ComboBox? box)
    {
        if (box is not null)
            box.SelectionChanged -= OnComboChanged;
    }

    private void PopulateCombos()
    {
        if (_hour is not null)
        {
            _hour.Items.Clear();
            if (Is12Hour)
            {
                for (var h = 1; h <= 12; h++)
                    _hour.Items.Add(h.ToString("00", CultureInfo.InvariantCulture));
            }
            else
            {
                for (var h = 0; h < 24; h++)
                    _hour.Items.Add(h.ToString("00", CultureInfo.InvariantCulture));
            }
        }

        if (_minute is not null)
        {
            _minute.Items.Clear();
            for (var m = 0; m < 60; m++)
                _minute.Items.Add(m.ToString("00", CultureInfo.InvariantCulture));
        }

        if (_period is not null)
        {
            if (Is12Hour)
            {
                _period.Visibility = Visibility.Visible;
                _period.Items.Clear();
                _period.Items.Add("AM");
                _period.Items.Add("PM");
            }
            else
            {
                _period.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void OnComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _hour?.SelectedItem is null || _minute?.SelectedItem is null)
            return;
        if (!int.TryParse(_hour.SelectedItem.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour))
            return;
        if (!int.TryParse(_minute.SelectedItem.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var minute))
            return;

        var hour24 = hour;
        if (Is12Hour)
        {
            var period = _period?.SelectedItem?.ToString() ?? "AM";
            hour24 = hour % 12;
            if (string.Equals(period, "PM", StringComparison.OrdinalIgnoreCase))
                hour24 += 12;
        }

        SelectedTime = new TimeSpan(hour24, minute, 0);
        UpdateDisplay();
    }

    private static void OnSelectedTimeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TimePicker picker)
        {
            picker.SyncCombosFromTime();
            picker.UpdateDisplay();
        }
    }

    private static void OnClockIdentifierChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TimePicker picker)
        {
            picker.PopulateCombos();
            picker.SyncCombosFromTime();
            picker.UpdateDisplay();
        }
    }

    private void SyncCombosFromTime()
    {
        if (_hour is null || _minute is null)
            return;

        _syncing = true;
        var time = SelectedTime ?? TimeSpan.Zero;
        if (Is12Hour)
        {
            var hour24 = time.Hours;
            var period = hour24 >= 12 ? "PM" : "AM";
            var hour12 = hour24 % 12;
            if (hour12 == 0)
                hour12 = 12;
            _hour.SelectedItem = hour12.ToString("00", CultureInfo.InvariantCulture);
            if (_period is not null)
                _period.SelectedItem = period;
        }
        else
        {
            _hour.SelectedItem = time.Hours.ToString("00", CultureInfo.InvariantCulture);
        }

        _minute.SelectedItem = time.Minutes.ToString("00", CultureInfo.InvariantCulture);
        _syncing = false;
    }

    private void UpdateDisplay()
    {
        DisplayText = SelectedTime is { } t
            ? DateTime.Today.Add(t).ToString(Is12Hour ? "h:mm tt" : "HH:mm", CultureInfo.CurrentCulture)
            : string.Empty;
    }

    private bool Is12Hour =>
        string.Equals(ClockIdentifier, Clock12Hour, StringComparison.OrdinalIgnoreCase);
}