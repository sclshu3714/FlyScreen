using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using WinForms = System.Windows.Forms;

namespace FlyScreen.Tray;

/// <summary>
/// 登录后在用户桌面独立 STA 线程上挂托盘。
/// 主窗 UI 线程若仍停在登录界面桌面，在那上面重建 NotifyIcon 不会出现在用户任务栏。
/// </summary>
internal sealed class InteractiveDesktopTrayHost : IDisposable
{
    private readonly object _gate = new();
    private Thread? _thread;
    private WinForms.NotifyIcon? _icon;
    private WinForms.ApplicationContext? _ctx;
    private System.Drawing.Icon? _iconImage;
    private Action? _onDoubleClick;
    private Action? _onRightClick;
    private Dispatcher? _ui;

    public void Show(System.Drawing.Icon? icon, Action onDoubleClick, Action onRightClick, Dispatcher ui)
    {
        Stop();

        _iconImage = icon;
        _onDoubleClick = onDoubleClick;
        _onRightClick = onRightClick;
        _ui = ui;

        var thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "FlyScreen.Wpf.TrayDesktop"
        };
        thread.SetApartmentState(ApartmentState.STA);
        _thread = thread;
        thread.Start();
    }

    public void Dispose() => Stop();

    private void Pump()
    {
        InteractiveDesktop.TryAttachCurrentThreadToInput();

        var ctx = new WinForms.ApplicationContext();
        var notify = new WinForms.NotifyIcon
        {
            Text = Loc.T("Tray.Tip"),
            Visible = true,
            Icon = _iconImage ?? System.Drawing.SystemIcons.Application
        };
        notify.DoubleClick += (_, _) => Post(_onDoubleClick);
        notify.MouseUp += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Right)
                Post(_onRightClick);
        };

        lock (_gate)
        {
            _ctx = ctx;
            _icon = notify;
        }

        WinForms.Application.Run(ctx);

        try { notify.Visible = false; } catch { /* ignore */ }
        try { notify.Dispose(); } catch { /* ignore */ }
        lock (_gate)
        {
            if (ReferenceEquals(_icon, notify))
                _icon = null;
            if (ReferenceEquals(_ctx, ctx))
                _ctx = null;
        }
    }

    private void Post(Action? action)
    {
        if (action == null) return;
        var ui = _ui;
        if (ui == null)
        {
            try { action(); } catch { /* ignore */ }
            return;
        }

        try { ui.BeginInvoke(action); }
        catch { /* ignore */ }
    }

    private void Stop()
    {
        WinForms.ApplicationContext? ctx;
        WinForms.NotifyIcon? icon;
        Thread? thread;
        lock (_gate)
        {
            ctx = _ctx;
            icon = _icon;
            thread = _thread;
            _ctx = null;
            _icon = null;
            _thread = null;
        }

        try { if (icon != null) icon.Visible = false; } catch { /* ignore */ }
        try { ctx?.ExitThread(); } catch { /* ignore */ }
        try { thread?.Join(1500); } catch { /* ignore */ }
    }
}
