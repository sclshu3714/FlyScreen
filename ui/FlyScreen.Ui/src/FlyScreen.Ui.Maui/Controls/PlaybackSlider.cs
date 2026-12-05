using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public enum PlaybackSliderKind
{
    Seek,
    Volume
}

/// <summary>VideoWall 播放/音量条（Maui 以 Slider 近似现网模板）。</summary>
public class PlaybackSlider : Slider
{
    public static readonly BindableProperty KindProperty =
        BindableProperty.Create(nameof(Kind), typeof(PlaybackSliderKind), typeof(PlaybackSlider),
            PlaybackSliderKind.Seek, propertyChanged: (b, _, n) => ((PlaybackSlider)b).ApplyKind((PlaybackSliderKind)n));

    public PlaybackSlider()
    {
        ApplyKind(Kind);
        FlyVisuals.TrackTheme(this, ApplyChrome);
        ApplyChrome();
    }

    public PlaybackSliderKind Kind
    {
        get => (PlaybackSliderKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void ApplyKind(PlaybackSliderKind kind)
    {
        if (kind == PlaybackSliderKind.Volume)
        {
            Minimum = 0;
            Maximum = 100;
            HeightRequest = 120;
            WidthRequest = 28;
        }
        else
        {
            Minimum = 0;
            Maximum = 1000;
            HeightRequest = 16;
            WidthRequest = -1;
        }
    }

    private void ApplyChrome()
    {
        MinimumTrackColor = ThemeColors.Get("PlaybackAccent", Color.FromArgb("#00D4C8"));
        MaximumTrackColor = ThemeColors.Get("PlaybackTrackBg", Color.FromArgb("#66FFFFFF"));
        ThumbColor = Colors.White;
    }
}
