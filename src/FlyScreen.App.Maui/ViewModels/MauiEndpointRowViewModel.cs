using FlyScreen.AppMaui.Helpers;
using FlyScreen.Models;
using FlyScreen.AppMaui.Presentation.Network;
using FlyScreen.Ui.Icons;

namespace FlyScreen.AppMaui.ViewModels;

/// <summary>
/// MAUI 端的连接配置行：在共享行视图模型上补两个 ImageSource，
/// 让 DataTemplate 直接绑定图标（模板里不声明转换器，避免取不到页面级资源）。
/// </summary>
public sealed class MauiEndpointRowViewModel : EndpointRowViewModel
{
    public MauiEndpointRowViewModel(ConnectionEndpoint ep) : base(ep)
    {
        TestIconSource = MauiAppIcons.CreateThemedIcon(IconCodes.Bolt, "Blue");
        WakeIconSource = MauiAppIcons.CreateThemedIcon(IconCodes.Power, "Success");
        DeleteIconSource = MauiAppIcons.CreateThemedIcon(IconCodes.Minus, "Warn");
    }

    public ImageSource? TestIconSource { get; }

    /// <summary>WOL 唤醒钮。</summary>
    public ImageSource? WakeIconSource { get; }

    public ImageSource? DeleteIconSource { get; }
}
