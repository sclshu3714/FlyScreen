using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>数字输入框，对标 WPF-UI NumberBox。</summary>
public class NumberBox : Control
{
    static NumberBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NumberBox),
            new FrameworkPropertyMetadata(typeof(NumberBox)));
    }

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double?), typeof(NumberBox),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(NumberBox),
            new PropertyMetadata(double.MinValue));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(NumberBox),
            new PropertyMetadata(double.MaxValue));

    public static readonly DependencyProperty SmallChangeProperty =
        DependencyProperty.Register(nameof(SmallChange), typeof(double), typeof(NumberBox),
            new PropertyMetadata(1d));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(NumberBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SpinButtonVisibleProperty =
        DependencyProperty.Register(nameof(SpinButtonVisible), typeof(bool), typeof(NumberBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(NumberBox),
            new PropertyMetadata(new CornerRadius(6)));

    /// <summary>显示格式（如 "0.00" / "N2"）；空则用文化默认。</summary>
    public static readonly DependencyProperty FormatStringProperty =
        DependencyProperty.Register(nameof(FormatString), typeof(string), typeof(NumberBox),
            new PropertyMetadata(string.Empty, OnFormatChanged));

    public static readonly RoutedEvent ValueChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(ValueChanged), RoutingStrategy.Bubble,
            typeof(RoutedPropertyChangedEventHandler<double?>), typeof(NumberBox));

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

    public event RoutedPropertyChangedEventHandler<double?> ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_IncreaseButton") is System.Windows.Controls.Primitives.ButtonBase inc)
            inc.Click += (_, _) => ChangeValue(SmallChange);
        if (GetTemplateChild("PART_DecreaseButton") is System.Windows.Controls.Primitives.ButtonBase dec)
            dec.Click += (_, _) => ChangeValue(-SmallChange);
        if (GetTemplateChild("PART_TextBox") is System.Windows.Controls.TextBox tb)
        {
            tb.Text = FormatValue(Value);
            tb.LostFocus += OnTextLostFocus;
            tb.KeyDown += OnTextKeyDown;
        }
    }

    private string FormatValue(double? value)
    {
        if (value is null) return string.Empty;
        return string.IsNullOrWhiteSpace(FormatString)
            ? value.Value.ToString(CultureInfo.CurrentCulture)
            : value.Value.ToString(FormatString, CultureInfo.CurrentCulture);
    }

    private void ChangeValue(double delta)
    {
        var current = Value ?? 0;
        Value = Math.Clamp(current + delta, Minimum, Maximum);
    }

    private void OnTextLostFocus(object sender, RoutedEventArgs e) => CommitText(sender);

    private void OnTextKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            CommitText(sender);
    }

    private void CommitText(object sender)
    {
        if (sender is not System.Windows.Controls.TextBox tb) return;
        if (double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v))
            Value = Math.Clamp(v, Minimum, Maximum);
        else if (string.IsNullOrWhiteSpace(tb.Text))
            Value = null;
        tb.Text = FormatValue(Value);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (NumberBox)d;
        box.RaiseEvent(new RoutedPropertyChangedEventArgs<double?>(
            (double?)e.OldValue, (double?)e.NewValue, ValueChangedEvent));
        if (box.GetTemplateChild("PART_TextBox") is System.Windows.Controls.TextBox tb)
            tb.Text = box.FormatValue(box.Value);
    }

    private static void OnFormatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumberBox box && box.GetTemplateChild("PART_TextBox") is System.Windows.Controls.TextBox tb)
            tb.Text = box.FormatValue(box.Value);
    }
}
