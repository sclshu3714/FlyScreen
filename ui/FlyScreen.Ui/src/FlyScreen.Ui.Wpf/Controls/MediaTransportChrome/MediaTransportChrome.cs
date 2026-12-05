using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 播放器运输条壳：顶栏 / 底栏 / 内容区（对标 VideoWall 播放器 chrome）。
/// 内嵌业务自定义按钮与 <see cref="PlaybackSlider"/>。
/// </summary>
public class MediaTransportChrome : ContentControl
{
    static MediaTransportChrome()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MediaTransportChrome),
            new FrameworkPropertyMetadata(typeof(MediaTransportChrome)));
    }

    public static readonly DependencyProperty TopBarProperty =
        DependencyProperty.Register(nameof(TopBar), typeof(object), typeof(MediaTransportChrome));

    public static readonly DependencyProperty BottomBarProperty =
        DependencyProperty.Register(nameof(BottomBar), typeof(object), typeof(MediaTransportChrome));

    public static readonly DependencyProperty IsChromeVisibleProperty =
        DependencyProperty.Register(nameof(IsChromeVisible), typeof(bool), typeof(MediaTransportChrome),
            new PropertyMetadata(true));

    public object? TopBar
    {
        get => GetValue(TopBarProperty);
        set => SetValue(TopBarProperty, value);
    }

    public object? BottomBar
    {
        get => GetValue(BottomBarProperty);
        set => SetValue(BottomBarProperty, value);
    }

    public bool IsChromeVisible
    {
        get => (bool)GetValue(IsChromeVisibleProperty);
        set => SetValue(IsChromeVisibleProperty, value);
    }
}
