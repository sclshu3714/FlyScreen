using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>播放条形态：进度 Seek / 竖向音量。</summary>
public enum PlaybackSliderKind
{
    Seek,
    Volume
}

/// <summary>
/// VideoWall 播放/音量条（对标现网 PlaybackSeekSlider / PlaybackVolumeVerticalSlider）。
/// Seek：IsMoveToPointEnabled=False，避免吞掉 Preview 导致无法精确拖动。
/// </summary>
public class PlaybackSlider : Slider
{
    static PlaybackSlider()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PlaybackSlider),
            new FrameworkPropertyMetadata(typeof(PlaybackSlider)));
    }

    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(nameof(Kind), typeof(PlaybackSliderKind), typeof(PlaybackSlider),
            new PropertyMetadata(PlaybackSliderKind.Seek, OnKindChanged));

    public PlaybackSliderKind Kind
    {
        get => (PlaybackSliderKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public PlaybackSlider()
    {
        ApplyKindDefaults(Kind);
    }

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PlaybackSlider slider)
            slider.ApplyKindDefaults((PlaybackSliderKind)e.NewValue);
    }

    private void ApplyKindDefaults(PlaybackSliderKind kind)
    {
        if (kind == PlaybackSliderKind.Volume)
        {
            Orientation = Orientation.Vertical;
            Width = 28;
            Height = 120;
            Minimum = 0;
            Maximum = 100;
            IsMoveToPointEnabled = true;
            Focusable = false;
        }
        else
        {
            Orientation = Orientation.Horizontal;
            Height = 16;
            Minimum = 0;
            Maximum = 1000;
            IsMoveToPointEnabled = false;
            Focusable = false;
        }
    }
}
