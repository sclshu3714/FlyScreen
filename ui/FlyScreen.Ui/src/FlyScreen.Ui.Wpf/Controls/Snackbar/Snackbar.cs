using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>Snackbar 宿主，对标 WPF-UI SnackbarPresenter。</summary>
public class SnackbarPresenter : ContentControl
{
    static SnackbarPresenter()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SnackbarPresenter),
            new FrameworkPropertyMetadata(typeof(SnackbarPresenter)));
    }
}

/// <summary>临时底部通知，对标 WPF-UI Snackbar。</summary>
[TemplatePart(Name = "PART_CloseButton", Type = typeof(System.Windows.Controls.Button))]
public class Snackbar : ContentControl, IAppearanceControl, IIconControl
{
    static Snackbar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Snackbar),
            new FrameworkPropertyMetadata(typeof(Snackbar)));
    }

    private readonly SnackbarPresenter? _presenter;
    private DispatcherTimer? _timer;
    private TaskCompletionSource? _tcs;
    private System.Windows.Controls.Button? _closeButton;

    public Snackbar() { }

    public Snackbar(SnackbarPresenter presenter) => _presenter = presenter;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(Snackbar),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty AppearanceProperty =
        DependencyProperty.Register(nameof(Appearance), typeof(ControlAppearance), typeof(Snackbar),
            new PropertyMetadata(ControlAppearance.Secondary));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(Snackbar));

    public static readonly DependencyProperty TimeoutProperty =
        DependencyProperty.Register(nameof(Timeout), typeof(TimeSpan), typeof(Snackbar),
            new PropertyMetadata(TimeSpan.FromSeconds(3)));

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(Snackbar),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty IsCloseButtonEnabledProperty =
        DependencyProperty.Register(nameof(IsCloseButtonEnabled), typeof(bool), typeof(Snackbar),
            new PropertyMetadata(true));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public TimeSpan Timeout
    {
        get => (TimeSpan)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => (bool)GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    public override void OnApplyTemplate()
    {
        if (_closeButton is not null)
            _closeButton.Click -= OnCloseClick;

        base.OnApplyTemplate();
        _closeButton = GetTemplateChild("PART_CloseButton") as System.Windows.Controls.Button;
        if (_closeButton is not null)
            _closeButton.Click += OnCloseClick;
    }

    public Task ShowAsync()
    {
        if (_presenter is not null)
            _presenter.Content = this;

        IsOpen = true;
        _tcs = new TaskCompletionSource();
        _timer?.Stop();
        if (Timeout > TimeSpan.Zero)
        {
            _timer = new DispatcherTimer { Interval = Timeout };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Close();
            };
            _timer.Start();
        }

        return _tcs.Task;
    }

    public void Close()
    {
        _timer?.Stop();
        IsOpen = false;
        if (_presenter?.Content == this)
            _presenter.Content = null;
        _tcs?.TrySetResult();
        _tcs = null;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
