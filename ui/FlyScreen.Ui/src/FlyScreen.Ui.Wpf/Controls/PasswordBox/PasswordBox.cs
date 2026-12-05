using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 密码框：占位符、眼睛显示/隐藏、隐藏态下末位字符短暂可见后掩码。
/// 对标 WPF-UI PasswordBox（基于 TextBox 伪装）。
/// </summary>
public class PasswordBox : TextBox
{
    private const double DefaultPeekSeconds = 1.0;

    private readonly DispatcherTimer _peekTimer;
    private Button? _revealButton;
    private bool _isUpdating;
    private int _caretToRestore = -1;

    static PasswordBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PasswordBox),
            new FrameworkPropertyMetadata(typeof(PasswordBox)));
    }

    public PasswordBox()
    {
        _peekTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(DefaultPeekSeconds) };
        _peekTimer.Tick += OnPeekTimerTick;
        DataObject.AddPastingHandler(this, OnPaste);
    }

    public static readonly DependencyProperty PasswordProperty =
        DependencyProperty.Register(nameof(Password), typeof(string), typeof(PasswordBox),
            new FrameworkPropertyMetadata(string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPasswordChanged));

    public static readonly DependencyProperty PasswordCharProperty =
        DependencyProperty.Register(nameof(PasswordChar), typeof(char), typeof(PasswordBox),
            new PropertyMetadata('*', OnPasswordCharChanged));

    public static readonly DependencyProperty IsPasswordRevealedProperty =
        DependencyProperty.Register(nameof(IsPasswordRevealed), typeof(bool), typeof(PasswordBox),
            new PropertyMetadata(false, OnIsPasswordRevealedChanged));

    public static readonly DependencyProperty RevealButtonEnabledProperty =
        DependencyProperty.Register(nameof(RevealButtonEnabled), typeof(bool), typeof(PasswordBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty PeekDurationProperty =
        DependencyProperty.Register(nameof(PeekDuration), typeof(TimeSpan), typeof(PasswordBox),
            new PropertyMetadata(TimeSpan.FromSeconds(DefaultPeekSeconds), OnPeekDurationChanged));

    public static readonly DependencyProperty ShowPasswordTipProperty =
        DependencyProperty.Register(nameof(ShowPasswordTip), typeof(string), typeof(PasswordBox),
            new PropertyMetadata(string.Empty, OnTipChanged));

    public static readonly DependencyProperty HidePasswordTipProperty =
        DependencyProperty.Register(nameof(HidePasswordTip), typeof(string), typeof(PasswordBox),
            new PropertyMetadata(string.Empty, OnTipChanged));

    public static readonly RoutedEvent PasswordChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(PasswordChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PasswordBox));

    /// <summary>真实密码（非掩码）。</summary>
    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    /// <summary>掩码字符，默认 <c>*</c>。</summary>
    public char PasswordChar
    {
        get => (char)GetValue(PasswordCharProperty);
        set => SetValue(PasswordCharProperty, value);
    }

    /// <summary>是否明文显示整段密码。</summary>
    public bool IsPasswordRevealed
    {
        get => (bool)GetValue(IsPasswordRevealedProperty);
        set => SetValue(IsPasswordRevealedProperty, value);
    }

    /// <summary>是否显示右侧眼睛按钮。</summary>
    public bool RevealButtonEnabled
    {
        get => (bool)GetValue(RevealButtonEnabledProperty);
        set => SetValue(RevealButtonEnabledProperty, value);
    }

    /// <summary>隐藏态下，最新输入字符保持可见的时长。</summary>
    public TimeSpan PeekDuration
    {
        get => (TimeSpan)GetValue(PeekDurationProperty);
        set => SetValue(PeekDurationProperty, value);
    }

    /// <summary>掩码态眼睛按钮提示（对标 SecurePasswordBox.ShowPasswordTip）。</summary>
    public string ShowPasswordTip
    {
        get => (string)GetValue(ShowPasswordTipProperty);
        set => SetValue(ShowPasswordTipProperty, value ?? string.Empty);
    }

    /// <summary>明文态眼睛按钮提示（对标 SecurePasswordBox.HidePasswordTip）。</summary>
    public string HidePasswordTip
    {
        get => (string)GetValue(HidePasswordTipProperty);
        set => SetValue(HidePasswordTipProperty, value ?? string.Empty);
    }

    /// <summary>与 SecurePasswordBox.IsRevealed 同义。</summary>
    public bool IsRevealed
    {
        get => IsPasswordRevealed;
        set => IsPasswordRevealed = value;
    }

    /// <summary>与 SecurePasswordBox.Placeholder 同义（映射 PlaceholderText）。</summary>
    public string Placeholder
    {
        get => PlaceholderText;
        set => PlaceholderText = value ?? string.Empty;
    }

    /// <summary>聚焦输入区（对标 SecurePasswordBox.FocusInput）。</summary>
    public void FocusInput()
    {
        Focus();
        CaretIndex = Text?.Length ?? 0;
    }

    public event RoutedEventHandler PasswordChanged
    {
        add => AddHandler(PasswordChangedEvent, value);
        remove => RemoveHandler(PasswordChangedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        if (_revealButton is not null)
            _revealButton.Click -= OnRevealClick;

        base.OnApplyTemplate();

        _revealButton = GetTemplateChild("PART_RevealButton") as Button;
        if (_revealButton is not null)
        {
            _revealButton.Click += OnRevealClick;
            UpdateRevealButton();
        }

        SyncDisplayFromPassword(peekLast: false, caret: Text?.Length ?? 0);
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        if (IsPasswordRevealed || _isUpdating)
        {
            base.OnPreviewTextInput(e);
            return;
        }

        e.Handled = true;
        if (string.IsNullOrEmpty(e.Text))
            return;

        InsertText(e.Text);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (IsPasswordRevealed || _isUpdating)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        switch (e.Key)
        {
            case Key.Back:
                e.Handled = true;
                HandleBackspace();
                return;
            case Key.Delete:
                e.Handled = true;
                HandleDelete();
                return;
            case Key.Space:
                e.Handled = true;
                InsertText(" ");
                return;
            case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
            case Key.X when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        if (_isUpdating)
            return;

        if (IsPasswordRevealed)
        {
            var text = Text ?? string.Empty;
            if (!string.Equals(Password, text, StringComparison.Ordinal))
            {
                SetCurrentValue(PasswordProperty, text);
                RaiseEvent(new RoutedEventArgs(PasswordChangedEvent));
            }
        }

        base.OnTextChanged(e);
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (IsPasswordRevealed)
            return;

        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText) &&
            !e.DataObject.GetDataPresent(DataFormats.Text))
        {
            e.CancelCommand();
            return;
        }

        var raw = (e.DataObject.GetData(DataFormats.UnicodeText) ??
                   e.DataObject.GetData(DataFormats.Text)) as string;
        e.CancelCommand();
        if (!string.IsNullOrEmpty(raw))
            InsertText(raw);
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        IsPasswordRevealed = !IsPasswordRevealed;
        Focus();
        RestoreCaret(Text?.Length ?? 0);
    }

    private void InsertText(string text)
    {
        var password = Password ?? string.Empty;
        var start = Math.Clamp(SelectionStart, 0, password.Length);
        var length = Math.Clamp(SelectionLength, 0, password.Length - start);

        if (length > 0)
            password = password.Remove(start, length);

        password = password.Insert(start, text);
        SetPasswordInternal(password, peekLast: true, caret: start + text.Length);
    }

    private void HandleBackspace()
    {
        var password = Password ?? string.Empty;
        if (password.Length == 0)
            return;

        var start = Math.Clamp(SelectionStart, 0, password.Length);
        var length = Math.Clamp(SelectionLength, 0, password.Length - start);

        if (length > 0)
        {
            password = password.Remove(start, length);
            SetPasswordInternal(password, peekLast: false, caret: start);
            return;
        }

        if (start <= 0)
            return;

        password = password.Remove(start - 1, 1);
        SetPasswordInternal(password, peekLast: false, caret: start - 1);
    }

    private void HandleDelete()
    {
        var password = Password ?? string.Empty;
        if (password.Length == 0)
            return;

        var start = Math.Clamp(SelectionStart, 0, password.Length);
        var length = Math.Clamp(SelectionLength, 0, password.Length - start);

        if (length > 0)
        {
            password = password.Remove(start, length);
            SetPasswordInternal(password, peekLast: false, caret: start);
            return;
        }

        if (start >= password.Length)
            return;

        password = password.Remove(start, 1);
        SetPasswordInternal(password, peekLast: false, caret: start);
    }

    private void SetPasswordInternal(string password, bool peekLast, int caret)
    {
        if (!string.Equals(Password, password, StringComparison.Ordinal))
        {
            _isUpdating = true;
            try
            {
                SetCurrentValue(PasswordProperty, password);
            }
            finally
            {
                _isUpdating = false;
            }
        }

        SyncDisplayFromPassword(peekLast, caret);
        RaiseEvent(new RoutedEventArgs(PasswordChangedEvent));
    }

    private void SyncDisplayFromPassword(bool peekLast, int? caret = null)
    {
        _peekTimer.Stop();
        var password = Password ?? string.Empty;
        var desiredCaret = caret ?? (_caretToRestore >= 0 ? _caretToRestore : CaretIndex);
        _caretToRestore = -1;

        string display;
        if (IsPasswordRevealed)
        {
            display = password;
        }
        else if (peekLast && password.Length > 0)
        {
            display = password.Length == 1
                ? password
                : new string(PasswordChar, password.Length - 1) + password[^1];
        }
        else
        {
            display = password.Length == 0 ? string.Empty : new string(PasswordChar, password.Length);
        }

        _isUpdating = true;
        try
        {
            if (!string.Equals(Text, display, StringComparison.Ordinal))
                Text = display;
        }
        finally
        {
            _isUpdating = false;
        }

        RestoreCaret(Math.Clamp(desiredCaret, 0, display.Length));

        if (peekLast && !IsPasswordRevealed && password.Length > 0)
        {
            // 掩码刷新时仍落在同一光标，避免 1 秒后跳到 0
            _caretToRestore = Math.Clamp(desiredCaret, 0, password.Length);
            _peekTimer.Interval = PeekDuration <= TimeSpan.Zero
                ? TimeSpan.FromSeconds(DefaultPeekSeconds)
                : PeekDuration;
            _peekTimer.Start();
        }
    }

    private void RestoreCaret(int caret)
    {
        caret = Math.Clamp(caret, 0, Text?.Length ?? 0);
        // Text 赋值会全选；立刻 Select 清掉选区，并在布局后再钉一次光标
        Select(caret, 0);
        Dispatcher.BeginInvoke(() =>
        {
            if (_isUpdating)
                return;
            Select(Math.Clamp(caret, 0, Text?.Length ?? 0), 0);
        }, DispatcherPriority.Input);
    }

    private void UpdateRevealButton()
    {
        if (_revealButton is null)
            return;

        _revealButton.ShowContent = false;
        _revealButton.Icon = new SymbolIcon(IsPasswordRevealed ? Symbol.EyeOff : Symbol.EyeOpen)
        {
            FontSize = 14
        };
        var tip = IsPasswordRevealed
            ? (string.IsNullOrEmpty(HidePasswordTip) ? "隐藏密码" : HidePasswordTip)
            : (string.IsNullOrEmpty(ShowPasswordTip) ? "显示密码" : ShowPasswordTip);
        _revealButton.ToolTip = tip;
        _revealButton.Appearance = ControlAppearance.Transparent;
    }

    private void OnPeekTimerTick(object? sender, EventArgs e)
    {
        _peekTimer.Stop();
        if (IsPasswordRevealed)
            return;

        var caret = _caretToRestore >= 0 ? _caretToRestore : CaretIndex;
        SyncDisplayFromPassword(peekLast: false, caret: caret);
    }

    private static void OnPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box || box._isUpdating)
            return;

        if (box.IsPasswordRevealed &&
            string.Equals(box.Text, box.Password, StringComparison.Ordinal))
            return;

        box.SyncDisplayFromPassword(peekLast: false, caret: box.Password?.Length ?? 0);
    }

    private static void OnPasswordCharChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PasswordBox { IsPasswordRevealed: false } box)
            box.SyncDisplayFromPassword(peekLast: false, caret: box.CaretIndex);
    }

    private static void OnIsPasswordRevealedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box)
            return;

        box.UpdateRevealButton();
        box.SyncDisplayFromPassword(peekLast: false, caret: box.Password?.Length ?? 0);
    }

    private static void OnPeekDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PasswordBox box && e.NewValue is TimeSpan span && span > TimeSpan.Zero)
            box._peekTimer.Interval = span;
    }

    private static void OnTipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PasswordBox box)
            box.UpdateRevealButton();
    }
}
