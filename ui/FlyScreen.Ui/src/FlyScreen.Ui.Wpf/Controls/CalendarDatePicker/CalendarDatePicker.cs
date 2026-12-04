using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace FlyScreen.Ui.Controls;

/// <summary>日历日期选择器，对标 WPF-UI CalendarDatePicker。</summary>
[TemplatePart(Name = "PART_CalendarButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_CalendarPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_Calendar", Type = typeof(System.Windows.Controls.Calendar))]
[TemplatePart(Name = "PART_DisplayTextBox", Type = typeof(TextBox))]
public class CalendarDatePicker : System.Windows.Controls.Control
{
    private System.Windows.Controls.Calendar? _calendar;
    private TextBox? _displayTextBox;
    private bool _syncingDate;
    private bool _ignoreCalendarSelection;

    static CalendarDatePicker()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CalendarDatePicker),
            new FrameworkPropertyMetadata(typeof(CalendarDatePicker)));
    }

    public static readonly DependencyProperty SelectedDateProperty =
        DependencyProperty.Register(nameof(SelectedDate), typeof(DateTime?), typeof(CalendarDatePicker),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnSelectedDateChanged));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(CalendarDatePicker),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsCalendarOpenProperty =
        DependencyProperty.Register(nameof(IsCalendarOpen), typeof(bool), typeof(CalendarDatePicker),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnIsCalendarOpenChanged));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(CalendarDatePicker),
            new PropertyMetadata(new CornerRadius(6)));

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

    public override void OnApplyTemplate()
    {
        if (_calendar is not null)
            _calendar.SelectedDatesChanged -= OnCalendarSelectedDatesChanged;
        if (GetTemplateChild("PART_CalendarButton") is System.Windows.Controls.Button oldBtn)
            oldBtn.Click -= OnCalendarButtonClick;

        base.OnApplyTemplate();

        _calendar = GetTemplateChild("PART_Calendar") as System.Windows.Controls.Calendar;
        _displayTextBox = GetTemplateChild("PART_DisplayTextBox") as TextBox;

        if (_calendar is not null)
        {
            _calendar.SelectedDatesChanged += OnCalendarSelectedDatesChanged;
            SyncCalendarFromSelectedDate();
        }

        if (GetTemplateChild("PART_CalendarButton") is System.Windows.Controls.Button btn)
            btn.Click += OnCalendarButtonClick;

        UpdateDisplayText();
    }

    private void OnCalendarButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsCalendarOpen)
        {
            SetCurrentValue(IsCalendarOpenProperty, false);
            return;
        }

        // 打开瞬间 Calendar 会同步 SelectedDate 并触发 SelectedDatesChanged，需短暂忽略以免立刻关掉
        _ignoreCalendarSelection = true;
        SetCurrentValue(IsCalendarOpenProperty, true);
        Dispatcher.BeginInvoke(() => _ignoreCalendarSelection = false, DispatcherPriority.Loaded);
    }

    private static void OnIsCalendarOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CalendarDatePicker picker || e.NewValue is not true)
            return;
        picker._ignoreCalendarSelection = true;
        picker.SyncCalendarFromSelectedDate();
        picker.Dispatcher.BeginInvoke(() => picker._ignoreCalendarSelection = false, DispatcherPriority.Loaded);
    }

    private void OnCalendarSelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingDate || _ignoreCalendarSelection || !IsCalendarOpen)
            return;
        if (e.AddedItems.Count == 0)
            return;
        if (_calendar?.SelectedDate is not DateTime date)
            return;

        _syncingDate = true;
        try
        {
            SetCurrentValue(SelectedDateProperty, date.Date);
        }
        finally
        {
            _syncingDate = false;
        }

        UpdateDisplayText();
        SetCurrentValue(IsCalendarOpenProperty, false);
    }

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CalendarDatePicker picker)
            return;
        picker.SyncCalendarFromSelectedDate();
        picker.UpdateDisplayText();
    }

    private void SyncCalendarFromSelectedDate()
    {
        if (_calendar is null)
            return;
        var date = SelectedDate;
        if (_calendar.SelectedDate == date)
            return;

        _syncingDate = true;
        try
        {
            _calendar.SelectedDate = date;
            if (date is { } d)
                _calendar.DisplayDate = d;
        }
        finally
        {
            _syncingDate = false;
        }
    }

    private void UpdateDisplayText()
    {
        if (_displayTextBox is null)
            return;
        _displayTextBox.Text = SelectedDate is { } date
            ? date.ToString("d", CultureInfo.CurrentCulture)
            : string.Empty;
    }
}