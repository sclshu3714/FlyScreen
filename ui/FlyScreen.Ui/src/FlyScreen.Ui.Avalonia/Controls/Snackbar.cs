using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Snackbar 宿主，对标 WPF SnackbarPresenter。</summary>
public class SnackbarPresenter : ContentControl
{
}

/// <summary>临时底部通知，对标 WPF Snackbar。</summary>
[TemplatePart("PART_CloseButton", typeof(global::Avalonia.Controls.Button))]
[PseudoClasses(":primary", ":secondary", ":info", ":success", ":caution", ":danger", ":light", ":dark", ":transparent")]
public class Snackbar : ContentControl, IAppearanceControl, IIconControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<Snackbar, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<ControlAppearance> AppearanceProperty =
        AvaloniaProperty.Register<Snackbar, ControlAppearance>(nameof(Appearance), ControlAppearance.Secondary);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<Snackbar, object?>(nameof(Icon));

    public static readonly StyledProperty<TimeSpan> TimeoutProperty =
        AvaloniaProperty.Register<Snackbar, TimeSpan>(nameof(Timeout), TimeSpan.FromSeconds(3));

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<Snackbar, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsCloseButtonEnabledProperty =
        AvaloniaProperty.Register<Snackbar, bool>(nameof(IsCloseButtonEnabled), true);

    private readonly SnackbarPresenter? _presenter;
    private DispatcherTimer? _timer;
    private TaskCompletionSource? _tcs;
    private global::Avalonia.Controls.Button? _closeButton;

    public Snackbar()
    {
        AppearancePseudoClasses.Apply(PseudoClasses, Appearance);
    }

    public Snackbar(SnackbarPresenter presenter) : this() => _presenter = presenter;

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ControlAppearance Appearance
    {
        get => GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public TimeSpan Timeout
    {
        get => GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_closeButton is not null)
            _closeButton.Click -= OnCloseClick;

        base.OnApplyTemplate(e);
        _closeButton = e.NameScope.Find<global::Avalonia.Controls.Button>("PART_CloseButton");
        if (_closeButton is not null)
            _closeButton.Click += OnCloseClick;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AppearanceProperty)
            AppearancePseudoClasses.Apply(PseudoClasses, Appearance);
    }

    public Task ShowAsync()
    {
        if (_presenter is not null)
            _presenter.Content = this;

        _tcs?.TrySetResult();
        SetCurrentValue(IsOpenProperty, true);
        _tcs = new TaskCompletionSource();
        _timer?.Stop();
        if (Timeout > TimeSpan.Zero)
        {
            _timer = new DispatcherTimer { Interval = Timeout };
            _timer.Tick += (_, _) =>
            {
                _timer?.Stop();
                Close();
            };
            _timer.Start();
        }

        return _tcs.Task;
    }

    public void Close()
    {
        _timer?.Stop();
        SetCurrentValue(IsOpenProperty, false);
        if (_presenter is not null && ReferenceEquals(_presenter.Content, this))
            _presenter.Content = null;
        _tcs?.TrySetResult();
        _tcs = null;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
