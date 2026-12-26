using System.Runtime.InteropServices;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>托盘：对齐 WPF NotifyIcon（打开 / 重连 / 投影 / 关于 / 退出 + 双击打开）。右键用自定义直角菜单。</summary>
public sealed class MauiTrayService : IDisposable
{
    private const int NimAdd = 0x00000000;
    private const int NimDelete = 0x00000002;
    private const int NifMessage = 0x00000001;
    private const int NifIcon = 0x00000002;
    private const int NifTip = 0x00000004;
    private const int WmApp = 0x8000;
    private const int CallbackMsg = WmApp + 1;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint LrDefaultSize = 0x00000040;

    private IntPtr _hwnd;
    private IntPtr _icon;
    private bool _ownIcon;
    private WndProc? _proc;
    private Action? _show;
    private Action? _reconnect;
    private Action? _project;
    private Action? _about;
    private Action? _exit;
    private Func<ProjectionUiPhase>? _projectPhase;
    private Func<IReadOnlyList<(string Label, Action Action)>>? _switchMachines;
    private Func<(string Label, Action Toggle)>? _switchDisable;
    private Func<IReadOnlyList<(string Label, Action Action, byte[]? IconPng)>>? _toolShortcuts;
    private Func<IReadOnlyList<(string Label, Action Action)>>? _lockMachines;
    private Func<Action>? _lockAll;
    private Func<IReadOnlyList<(string Label, Action Action)>>? _unlockMachines;
    private Func<Action>? _unlockAll;
    private Func<IReadOnlyList<(string Label, Action Action)>>? _shutdownMachines;
    private Func<Action>? _shutdownAll;
    private Func<bool>? _lockTurnOffDisplay;
    private Action<bool>? _onLockTurnOffDisplayChanged;
    private bool _added;
    private uint _taskbarCreatedMsg;
    private Thread? _pumpThread;
    private int _pumpNativeTid;
    private readonly ManualResetEventSlim _pumpReady = new(false);

    public void Ensure(
        Action show,
        Action reconnect,
        Action project,
        Action about,
        Action exit,
        Func<ProjectionUiPhase>? projectPhase = null,
        Func<IReadOnlyList<(string Label, Action Action)>>? switchMachines = null,
        Func<(string Label, Action Toggle)>? switchDisable = null,
        Func<IReadOnlyList<(string Label, Action Action, byte[]? IconPng)>>? toolShortcuts = null,
        Func<IReadOnlyList<(string Label, Action Action)>>? lockMachines = null,
        Func<Action>? lockAll = null,
        Func<IReadOnlyList<(string Label, Action Action)>>? unlockMachines = null,
        Func<Action>? unlockAll = null,
        Func<IReadOnlyList<(string Label, Action Action)>>? shutdownMachines = null,
        Func<Action>? shutdownAll = null,
        Func<bool>? lockTurnOffDisplay = null,
        Action<bool>? onLockTurnOffDisplayChanged = null)
    {
        _show = show;
        _reconnect = reconnect;
        _project = project;
        _about = about;
        _exit = exit;
        _projectPhase = projectPhase;
        _switchMachines = switchMachines;
        _switchDisable = switchDisable;
        _toolShortcuts = toolShortcuts;
        _lockMachines = lockMachines;
        _lockAll = lockAll;
        _unlockMachines = unlockMachines;
        _unlockAll = unlockAll;
        _shutdownMachines = shutdownMachines;
        _shutdownAll = shutdownAll;
        _lockTurnOffDisplay = lockTurnOffDisplay;
        _onLockTurnOffDisplayChanged = onLockTurnOffDisplayChanged;
        if (_hwnd != IntPtr.Zero) return;

        _proc ??= WndProcImpl;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandle(null),
            lpszClassName = "FlyScreenMauiTray"
        };
        RegisterClassEx(ref wc);
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        _hwnd = CreateWindowEx(0, "FlyScreenMauiTray", "FlyScreenTray", 0,
            0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, wc.hInstance, IntPtr.Zero);

        _icon = LoadAppIcon();
        if (_icon == IntPtr.Zero)
            _icon = LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        else
            _ownIcon = true;

        AddNotifyIcon();
    }

    /// <summary>
    /// 重新挂一次托盘图标（窗口与回调不动）：登录前拉起时图标挂在登录界面的外壳上，
    /// 用户登录后外壳重建，必须再 Shell_NotifyIcon(Add) 一次才会出现在用户任务栏。
    /// </summary>
    public void Refresh()
    {
        if (_hwnd == IntPtr.Zero)
            return;

        RemoveNotifyIcon();
        AddNotifyIcon();
    }

    /// <summary>
    /// 登录后把托盘窗口挪到用户桌面线程。旧窗口若建在登录界面桌面上，只 Refresh 不会出现在用户任务栏。
    /// </summary>
    public void RecreateOnInteractiveDesktop()
    {
        if (_show == null)
            return;

        StopPump();
        DestroyTrayWindow();

        _pumpReady.Reset();
        var thread = new Thread(PumpMain)
        {
            IsBackground = true,
            Name = "FlyScreen.Maui.TrayDesktop"
        };
        thread.SetApartmentState(ApartmentState.STA);
        _pumpThread = thread;
        thread.Start();
        _pumpReady.Wait(3000);
    }

    public void Dispose()
    {
        StopPump();
        DestroyTrayWindow();
        _pumpReady.Dispose();
    }

    private void PumpMain()
    {
        InteractiveDesktop.TryAttachCurrentThreadToInput();
        _pumpNativeTid = (int)GetCurrentThreadId();
        try
        {
            Ensure(
                _show!,
                _reconnect ?? (() => { }),
                _project ?? (() => { }),
                _about ?? (() => { }),
                _exit ?? (() => { }),
                _projectPhase,
                _switchMachines,
                _switchDisable,
                _toolShortcuts,
                _lockMachines,
                _lockAll,
                _unlockMachines,
                _unlockAll,
                _shutdownMachines,
                _shutdownAll,
                _lockTurnOffDisplay,
                _onLockTurnOffDisplayChanged);
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            _pumpReady.Set();

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch
        {
            _pumpReady.Set();
        }
        finally
        {
            DestroyTrayWindow();
            _pumpNativeTid = 0;
        }
    }

    private void StopPump()
    {
        var tid = _pumpNativeTid;
        var thread = _pumpThread;
        _pumpThread = null;
        if (tid != 0)
        {
            try { PostThreadMessage(tid, 0x0012, IntPtr.Zero, IntPtr.Zero); } catch { /* WM_QUIT */ }
        }

        if (thread != null && thread.IsAlive && !thread.Join(1500))
        {
            // 泵线程未退出时仍继续拆旧窗口，避免登录后托盘一直挂在旧桌面
        }

        _pumpNativeTid = 0;
    }

    private void DestroyTrayWindow()
    {
        RemoveNotifyIcon();

        if (_ownIcon && _icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
            _ownIcon = false;
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private void AddNotifyIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = BuildData(Loc.T("Tray.Tip"));
        _added = Shell_NotifyIcon(NimAdd, ref data);
    }

    private void RemoveNotifyIcon()
    {
        if (!_added || _hwnd == IntPtr.Zero)
        {
            _added = false;
            return;
        }

        var data = BuildData("");
        Shell_NotifyIcon(NimDelete, ref data);
        _added = false;
    }

    private static IntPtr LoadAppIcon()
    {
        foreach (var path in CandidateIconPaths())
        {
            if (!File.Exists(path)) continue;
            var h = LoadImage(IntPtr.Zero, path, ImageIcon, 0, 0, LrLoadFromFile | LrDefaultSize);
            if (h != IntPtr.Zero) return h;
        }

        return IntPtr.Zero;
    }

    private static IEnumerable<string> CandidateIconPaths()
    {
        var baseDir = AppContext.BaseDirectory;
        // 优先 Assets：带透明通道的手绘 ico；根目录 appicon.ico 可能是 MauiIcon 生成的实心底
        yield return Path.Combine(baseDir, "Assets", "appicon.ico");
        yield return Path.Combine(baseDir, "Resources", "AppIcon", "appicon.ico");
        yield return Path.Combine(baseDir, "appicon.ico");
    }

    private NotifyIconData BuildData(string tip)
    {
        return new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = CallbackMsg,
            hIcon = _icon,
            szTip = tip
        };
    }

    private void ShowContextMenu()
    {
        IReadOnlyList<(string Label, Action Action)>? machines = null;
        try { machines = _switchMachines?.Invoke(); } catch { /* ignore */ }
        string? disableLabel = null;
        Action? onToggle = null;
        try
        {
            if (_switchDisable != null)
            {
                var d = _switchDisable();
                disableLabel = d.Label;
                onToggle = d.Toggle;
            }
        }
        catch { /* ignore */ }

        IReadOnlyList<(string Label, Action Action, byte[]? IconPng)>? tools = null;
        try { tools = _toolShortcuts?.Invoke(); } catch { /* ignore */ }

        IReadOnlyList<(string Label, Action Action)>? locks = null;
        try { locks = _lockMachines?.Invoke(); } catch { /* ignore */ }
        Action? onLockAll = null;
        try { onLockAll = _lockAll?.Invoke(); } catch { /* ignore */ }
        IReadOnlyList<(string Label, Action Action)>? unlocks = null;
        try { unlocks = _unlockMachines?.Invoke(); } catch { /* ignore */ }
        Action? onUnlockAll = null;
        try { onUnlockAll = _unlockAll?.Invoke(); } catch { /* ignore */ }
        IReadOnlyList<(string Label, Action Action)>? shutdowns = null;
        try { shutdowns = _shutdownMachines?.Invoke(); } catch { /* ignore */ }
        Action? onShutdownAll = null;
        try { onShutdownAll = _shutdownAll?.Invoke(); } catch { /* ignore */ }

        var turnOff = false;
        try { turnOff = _lockTurnOffDisplay?.Invoke() == true; } catch { /* ignore */ }

        MauiTrayPopup.ShowNearCursor(
            onOpen: () => _show?.Invoke(),
            onReconnect: () => _reconnect?.Invoke(),
            onProject: () => _project?.Invoke(),
            projectPhase: _projectPhase?.Invoke() ?? ProjectionUiPhase.Idle,
            onAbout: () => _about?.Invoke(),
            onExit: () => _exit?.Invoke(),
            switchMachines: machines,
            disableLabel: disableLabel,
            onToggleDisable: onToggle,
            toolShortcuts: tools,
            lockMachines: locks,
            onLockAll: onLockAll,
            unlockMachines: unlocks,
            onUnlockAll: onUnlockAll,
            shutdownMachines: shutdowns,
            onShutdownAll: onShutdownAll,
            lockTurnOffDisplay: turnOff,
            onLockTurnOffDisplayChanged: v =>
            {
                try { _onLockTurnOffDisplayChanged?.Invoke(v); } catch { /* ignore */ }
            });
    }

    private IntPtr WndProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            AddNotifyIcon();
            return IntPtr.Zero;
        }

        if (msg == CallbackMsg)
        {
            var mouse = lParam.ToInt32() & 0xFFFF;
            if (mouse is WmLButtonDblClk)
                MainThread.BeginInvokeOnMainThread(() => _show?.Invoke());
            else if (mouse is WmRButtonUp or WmContextMenu)
                MainThread.BeginInvokeOnMainThread(ShowContextMenu);
            return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out NativeMsg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out NativeMsg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMsg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMsg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(int idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }
}
