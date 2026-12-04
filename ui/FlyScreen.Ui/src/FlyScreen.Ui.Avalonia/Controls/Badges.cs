using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>状态徽标，对标 WPF Badge（扩展 CornerRadius）。</summary>
[PseudoClasses(":primary", ":secondary", ":info", ":success", ":caution", ":danger", ":light", ":dark", ":transparent")]
public class Badge : ContentControl, IAppearanceControl
{
    public static readonly StyledProperty<ControlAppearance> AppearanceProperty =
        AvaloniaProperty.Register<Badge, ControlAppearance>(nameof(Appearance), ControlAppearance.Primary);

    public Badge()
    {
        AppearancePseudoClasses.Apply(PseudoClasses, Appearance);
    }

    public ControlAppearance Appearance
    {
        get => GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AppearanceProperty)
            AppearancePseudoClasses.Apply(PseudoClasses, Appearance);
    }
}

public enum InfoBadgeSeverity
{
    Attention,
    Informational,
    Success,
    Caution,
    Critical
}

/// <summary>信息徽标，对标 WPF InfoBadge。</summary>
[PseudoClasses(":attention", ":informational", ":success", ":caution", ":critical")]
public class InfoBadge : TemplatedControl, IIconControl
{
    public static readonly StyledProperty<string> ValueProperty =
        AvaloniaProperty.Register<InfoBadge, string>(nameof(Value), string.Empty);

    public static readonly StyledProperty<InfoBadgeSeverity> SeverityProperty =
        AvaloniaProperty.Register<InfoBadge, InfoBadgeSeverity>(nameof(Severity), InfoBadgeSeverity.Informational);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<InfoBadge, object?>(nameof(Icon));

    public InfoBadge()
    {
        UpdateSeverity();
    }

    public string Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public InfoBadgeSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeverityProperty)
            UpdateSeverity();
    }

    private void UpdateSeverity()
    {
        PseudoClasses.Set(":attention", Severity == InfoBadgeSeverity.Attention);
        PseudoClasses.Set(":informational", Severity == InfoBadgeSeverity.Informational);
        PseudoClasses.Set(":success", Severity == InfoBadgeSeverity.Success);
        PseudoClasses.Set(":caution", Severity == InfoBadgeSeverity.Caution);
        PseudoClasses.Set(":critical", Severity == InfoBadgeSeverity.Critical);
    }
}
