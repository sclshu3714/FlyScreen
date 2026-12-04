using FlyScreen.Mac.Permissions;

namespace FlyScreen.Mac.ScreenExtend;

/// <summary>
/// ScreenCaptureKit 后端（对标 Win DXGI Desktop Duplication）。
/// <para>
/// SCStream 帧回调是 ObjC block，纯 P/Invoke 无法安全注册；需原生 <c>.m</c> 桥
///（类似社区 libscreenstream）导出 C API 后再由此接入。
/// 当前返回 null，由 <see cref="MacScreenCapture"/> 回落 <c>CGDisplayCreateImage</c>。
/// </para>
/// </summary>
internal static class MacScreenCaptureKit
{
    /// <summary>探测 ScreenCaptureKit 框架是否可加载（类存在）。流式采集仍待原生桥。</summary>
    public static bool IsFrameworkPresent
    {
        get
        {
            if (!AccessibilityPermission.IsMacOS) return false;
            try
            {
                // 轻量探测：不启动 SCStream
                return objc_getClass("SCStream") != IntPtr.Zero;
            }
            catch
            {
                return false;
            }
        }
    }

    public static MacScreenCapture.Frame? TryCapture(
        uint displayId, int jpegQuality, int maxEdge, bool drawCursor)
    {
        _ = (displayId, jpegQuality, maxEdge, drawCursor);
        // 待原生桥：SCShareableContent → SCStream → CVPixelBuffer → JPEG/VT H.264
        return null;
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr objc_getClass(string name);
}
