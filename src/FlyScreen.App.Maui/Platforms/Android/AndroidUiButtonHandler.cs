#if ANDROID
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 控件库 <c>FlyScreen.Ui.Maui.Controls.Button</c> 是自绘 Border，点击靠 TapGestureRecognizer。
/// 放在 ScrollView 等滚动容器里时 Android 会先吃掉触摸，tap 不触发（列表内的图标按钮点不动）。
/// 这里把平台视图标成 Clickable 并挂原生 Click 兜底，实际动作仍由控件的 Clicked 统一发出。
/// </summary>
public sealed class AndroidUiButtonHandler : BorderHandler
{
    protected override void ConnectHandler(ContentViewGroup platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Clickable = true;
        platformView.Focusable = true;
        platformView.Click -= OnNativeClick;
        platformView.Click += OnNativeClick;
    }

    protected override void DisconnectHandler(ContentViewGroup platformView)
    {
        platformView.Click -= OnNativeClick;
        base.DisconnectHandler(platformView);
    }

    private void OnNativeClick(object? sender, global::System.EventArgs e)
    {
        if (VirtualView is FlyScreen.Ui.Maui.Controls.Button button)
            button.PerformClick();
    }
}
#endif