#if ANDROID
using Android.Views.Accessibility;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// AccessibilityNodeInfo 释放兼容：API 33+ 的 <c>Recycle</c> 已是空操作，必须 <c>Dispose</c>
/// 才能释放 .NET 侧持有的 JNI 全局引用；否则脚本高频遍历全树会把引用表打满，
/// 表现为运行一段时间后整机输入/界面全部卡死（只能重启 App）。
/// </summary>
internal static class AndroidA11yNodes
{
    public static AccessibilityNodeInfo? ObtainCopy(AccessibilityNodeInfo? node)
    {
        if (node == null) return null;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            return new AccessibilityNodeInfo(node);
#pragma warning disable CA1422 // Obtain：API33+ 弃用，低版本必须池化
        return AccessibilityNodeInfo.Obtain(node);
#pragma warning restore CA1422
    }

    /// <summary>释放节点。API 33+ 走 Dispose（Recycle 为空操作）；低版本先归还池再 Dispose。</summary>
    public static void RecycleQuiet(AccessibilityNodeInfo? node)
    {
        if (node == null) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            try { node.Dispose(); } catch { /* ignore */ }
            return;
        }
#pragma warning disable CA1422 // Recycle：API33+ 弃用为空操作，低版本须归还池
        try { node.Recycle(); } catch { /* ignore */ }
#pragma warning restore CA1422
        try { node.Dispose(); } catch { /* ignore */ }
    }

    /// <summary>窗口对象同样是 JNI 包装，遍历完必须释放（原来整段遍历从头到尾没释放过）。</summary>
    public static void RecycleQuiet(AccessibilityWindowInfo? window)
    {
        if (window == null) return;
        try { window.Dispose(); } catch { /* ignore */ }
    }

    /// <summary>节点文本。</summary>
    public static string? TextOf(AccessibilityNodeInfo? node) => node?.Text;

    /// <summary>节点 ContentDescription。</summary>
    public static string? DescOf(AccessibilityNodeInfo? node) => node?.ContentDescription;

    /// <summary>节点包名。</summary>
    public static string? PackageOf(AccessibilityNodeInfo? node) => node?.PackageName;
}
#endif
