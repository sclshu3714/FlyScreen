using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>主题化进度条，对标 WPF ProgressBar（Value / IsIndeterminate / CornerRadius）。</summary>
public class ProgressBar : global::Avalonia.Controls.ProgressBar
{
}

/// <summary>环形进度，对标 WPF ProgressRing（不确定 / 确定进度 0–100）。</summary>
[TemplatePart("PART_IndeterminateArc", typeof(Arc))]
[TemplatePart("PART_DeterminateArc", typeof(Arc))]
[PseudoClasses(":indeterminate")]
public class ProgressRing : TemplatedControl
{
    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<ProgressRing, bool>(nameof(IsIndeterminate), true);

    /// <summary>确定进度 0–100。</summary>
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(Progress));

    private Arc? _indeterminateArc;
    private Arc? _determinateArc;

    public ProgressRing()
    {
        PseudoClasses.Set(":indeterminate", IsIndeterminate);
    }

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _indeterminateArc = e.NameScope.Find<Arc>("PART_IndeterminateArc");
        _determinateArc = e.NameScope.Find<Arc>("PART_DeterminateArc");
        UpdateArcs();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsIndeterminateProperty || change.Property == ProgressProperty)
            UpdateArcs();
    }

    private void UpdateArcs()
    {
        PseudoClasses.Set(":indeterminate", IsIndeterminate);
        var sweep = Math.Clamp(Progress, 0, 100) / 100.0 * 360;
        if (_indeterminateArc is not null)
            _indeterminateArc.IsVisible = IsIndeterminate;
        if (_determinateArc is not null)
        {
            _determinateArc.IsVisible = !IsIndeterminate && sweep > 0;
            // 满圈 360° 起止点重合会退化为空几何
            _determinateArc.SweepAngle = Math.Min(sweep, 359.99);
        }
    }
}
