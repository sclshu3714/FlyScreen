using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error
}

/// <summary>内联通知条，对标 WPF InfoBar。</summary>
[TemplatePart("PART_CloseButton", typeof(global::Avalonia.Controls.Button))]
[PseudoClasses(":informational", ":success", ":warning", ":error")]
public class InfoBar : ContentControl, IIconControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<InfoBar, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> MessageProperty =
        AvaloniaProperty.Register<InfoBar, string>(nameof(Message), string.Empty);

    public static readonly StyledProperty<InfoBarSeverity> SeverityProperty =
        AvaloniaProperty.Register<InfoBar, InfoBarSeverity>(nameof(Severity));

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsOpen), true, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsClosable), true);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<InfoBar, object?>(nameof(Icon));

    public static readonly DirectProperty<InfoBar, Symbol> SeveritySymbolProperty =
        AvaloniaProperty.RegisterDirect<InfoBar, Symbol>(nameof(SeveritySymbol), o => o.SeveritySymbol);

    private global::Avalonia.Controls.Button? _closeButton;
    private Symbol _severitySymbol = Symbol.Info;

    public InfoBar()
    {
        UpdateSeverity();
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public InfoBarSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsClosable
    {
        get => GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>未设置 <see cref="Icon"/> 时模板显示的严重级别图标。</summary>
    public Symbol SeveritySymbol
    {
        get => _severitySymbol;
        private set => SetAndRaise(SeveritySymbolProperty, ref _severitySymbol, value);
    }

    public Symbol ResolveDefaultSymbol() => Severity switch
    {
        InfoBarSeverity.Success => Symbol.Success,
        InfoBarSeverity.Warning => Symbol.Warning,
        InfoBarSeverity.Error => Symbol.Error,
        _ => Symbol.Info
    };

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
        if (change.Property == SeverityProperty)
            UpdateSeverity();
    }

    private void UpdateSeverity()
    {
        PseudoClasses.Set(":informational", Severity == InfoBarSeverity.Informational);
        PseudoClasses.Set(":success", Severity == InfoBarSeverity.Success);
        PseudoClasses.Set(":warning", Severity == InfoBarSeverity.Warning);
        PseudoClasses.Set(":error", Severity == InfoBarSeverity.Error);
        SeveritySymbol = ResolveDefaultSymbol();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetCurrentValue(IsOpenProperty, false);
    }
}
