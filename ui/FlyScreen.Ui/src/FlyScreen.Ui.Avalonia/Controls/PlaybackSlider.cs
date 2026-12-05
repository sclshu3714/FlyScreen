using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum PlaybackSliderKind
{
    Seek,
    Volume
}

/// <summary>VideoWall 播放/音量条（Avalonia Slider 近似）。</summary>
public class PlaybackSlider : Slider
{
    public static readonly StyledProperty<PlaybackSliderKind> KindProperty =
        AvaloniaProperty.Register<PlaybackSlider, PlaybackSliderKind>(nameof(Kind));

    public PlaybackSlider()
    {
        ApplyKind(Kind);
        FlyTheme.Track(this, ApplyChrome);
        ApplyChrome();
    }

    public PlaybackSliderKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
            ApplyKind((PlaybackSliderKind)change.NewValue!);
    }

    private void ApplyKind(PlaybackSliderKind kind)
    {
        if (kind == PlaybackSliderKind.Volume)
        {
            Orientation = Orientation.Vertical;
            Width = 28;
            Height = 120;
            Minimum = 0;
            Maximum = 100;
        }
        else
        {
            Orientation = Orientation.Horizontal;
            Height = 16;
            Minimum = 0;
            Maximum = 1000;
        }
    }

    private void ApplyChrome()
    {
        // Avalonia Slider 前景色随主题；细轨视觉由默认模板近似
        Foreground = Application.Current?.TryGetResource("PlaybackAccentBrush", ActualThemeVariant, out var r) == true
            ? r as IBrush ?? Brushes.Cyan
            : Brushes.Cyan;
    }
}
