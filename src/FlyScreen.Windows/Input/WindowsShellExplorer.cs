using System.Runtime.InteropServices;
using System.Text;

namespace FlyScreen.Input;

/// <summary>
/// 读资源管理器当前活动标签的选中项和文件夹。
/// Win11 多个标签共用同一个顶层 HWND，Shell.Windows() 会列出全部标签；
/// 若按 HWND 取第一个有选中项的标签，会拿到其它标签里上次复制/选中留下的文件。
/// </summary>
internal static class WindowsShellExplorer
{
    private static readonly Guid SidSTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidIShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static readonly Guid IidIOleWindow = new("00000114-0000-0000-C000-000000000046");

    public static bool TryGetSelectedPaths(IntPtr foreground, out string[] paths)
    {
        paths = [];
        if (!TryGetActiveFolderView(foreground, out var view) || view is null)
            return false;

        try
        {
            dynamic items = view.Document.SelectedItems();
            int count = items.Count;
            var list = new List<string>();
            for (var i = 0; i < count && list.Count < 500; i++)
            {
                string path = items.Item(i).Path;
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (path.StartsWith("::", StringComparison.Ordinal)) continue;
                if (IsBareDriveRelative(path)) continue;
                if (!File.Exists(path) && !Directory.Exists(path)) continue;
                if (list.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
                list.Add(path);
            }

            if (list.Count == 0) return false;
            paths = list.ToArray();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetFolderPath(IntPtr hwnd, out string path)
    {
        path = "";
        if (!TryGetActiveFolderView(hwnd, out var view) || view is null)
            return false;
        try
        {
            string folder = view.Document.Folder.Self.Path;
            if (string.IsNullOrWhiteSpace(folder) || folder.StartsWith("::", StringComparison.Ordinal))
                return false;
            path = folder;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsBareDriveRelative(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        if (p.Length < 2 || p[1] != ':' || !char.IsAsciiLetter(p[0])) return false;
        if (p.Length == 2) return true;
        return p.Length == 3 && (p[2] == '\\' || p[2] == '/');
    }

    private static bool TryGetActiveFolderView(IntPtr hwnd, out dynamic? view)
    {
        view = null;
        if (hwnd == IntPtr.Zero) return false;

        var desktop = IsDesktop(hwnd);
        var root = FindShellRoot(hwnd);
        var activeTab = FindActiveTab(root);

        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type == null) return false;
        dynamic? shell = Activator.CreateInstance(type);
        if (shell == null) return false;

        try
        {
            foreach (dynamic window in shell.Windows())
            {
                try
                {
                    long id = Convert.ToInt64(window.HWND);
                    var match = desktop
                        ? id == 0 || id == root.ToInt64()
                        : id == root.ToInt64();
                    if (!match) continue;
                    if (!desktop && !IsActiveTabWindow(window, activeTab))
                        continue;
                    view = window;
                    return true;
                }
                catch
                {
                    // 单个窗口不是文件夹就跳过
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    /// <summary>活动标签在同级 ShellTabWindowClass 里位于 Z 序顶部。</summary>
    private static IntPtr FindActiveTab(IntPtr root)
    {
        if (root == IntPtr.Zero) return IntPtr.Zero;
        var tab = FindWindowEx(root, IntPtr.Zero, "ShellTabWindowClass", null);
        if (tab == IntPtr.Zero)
            tab = FindWindowEx(root, IntPtr.Zero, "TabWindowClass", null);
        return tab;
    }

    private static bool IsActiveTabWindow(object window, IntPtr activeTab)
    {
        // 没有标签页的旧资源管理器：HWND 命中即可。
        if (activeTab == IntPtr.Zero) return true;
        if (!TryGetBrowserHwnd(window, out var browser) || browser == IntPtr.Zero)
            return false;
        return browser == activeTab
               || IsChild(browser, activeTab)
               || IsChild(activeTab, browser);
    }

    private static bool TryGetBrowserHwnd(object window, out IntPtr hwnd)
    {
        hwnd = IntPtr.Zero;
        IntPtr unk = IntPtr.Zero;
        IntPtr psp = IntPtr.Zero;
        IntPtr psb = IntPtr.Zero;
        IntPtr pole = IntPtr.Zero;
        try
        {
            unk = Marshal.GetIUnknownForObject(window);
            var iidProvider = typeof(IServiceProviderCom).GUID;
            if (Marshal.QueryInterface(unk, in iidProvider, out psp) != 0 || psp == IntPtr.Zero)
                return false;

            var provider = (IServiceProviderCom)Marshal.GetObjectForIUnknown(psp);
            var sid = SidSTopLevelBrowser;
            var iidBrowser = IidIShellBrowser;
            if (provider.QueryService(ref sid, ref iidBrowser, out psb) != 0 || psb == IntPtr.Zero)
                return false;

            var iidOle = IidIOleWindow;
            if (Marshal.QueryInterface(psb, in iidOle, out pole) != 0 || pole == IntPtr.Zero)
                return false;

            var ole = (IOleWindow)Marshal.GetObjectForIUnknown(pole);
            return ole.GetWindow(out hwnd) == 0 && hwnd != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pole != IntPtr.Zero) Marshal.Release(pole);
            if (psb != IntPtr.Zero) Marshal.Release(psb);
            if (psp != IntPtr.Zero) Marshal.Release(psp);
            if (unk != IntPtr.Zero) Marshal.Release(unk);
        }
    }

    private static IntPtr FindShellRoot(IntPtr hwnd)
    {
        var buf = new StringBuilder(64);
        for (var h = hwnd; h != IntPtr.Zero; h = GetParent(h))
        {
            buf.Clear();
            if (GetClassName(h, buf, buf.Capacity) == 0) continue;
            var name = buf.ToString();
            if (name is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW")
                return h;
        }

        return hwnd;
    }

    private static bool IsDesktop(IntPtr hwnd)
    {
        var desktop = false;
        var buf = new StringBuilder(64);
        for (var h = hwnd; h != IntPtr.Zero; h = GetParent(h))
        {
            buf.Clear();
            if (GetClassName(h, buf, buf.Capacity) == 0) continue;
            var name = buf.ToString();
            // 资源管理器里也有 SHELLDLL_DefView，不能据此当成桌面。
            if (name is "CabinetWClass" or "ExploreWClass")
                return false;
            if (name is "Progman" or "WorkerW" or "SHELLDLL_DefView")
                desktop = true;
        }

        return desktop;
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProviderCom
    {
        [PreserveSig]
        int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
    }

    [ComImport]
    [Guid("00000114-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleWindow
    {
        [PreserveSig] int GetWindow(out IntPtr phwnd);
        [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowTitle);

    [DllImport("user32.dll")]
    private static extern bool IsChild(IntPtr parent, IntPtr child);
}
