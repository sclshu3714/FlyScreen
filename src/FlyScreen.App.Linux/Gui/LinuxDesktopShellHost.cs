using System.Collections.ObjectModel;
using FlyScreen.DesktopUi;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.DesktopUi.Services;
using FlyScreen.DesktopUi.Shell;
using FlyScreen.Linux;
using FlyScreen.Linux.Helpers;
using FlyScreen.Linux.LockInput;
using FlyScreen.Linux.ScreenExtend;
using FlyScreen.Models;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.LinuxApp.Gui;

internal sealed class LinuxDesktopShellHost : IDesktopShellHost
{
    private readonly LinuxAppHost _host;
    private readonly AvaloniaClipboardApplySink _clipSink = new();
    private DesktopClipboardCoordinator? _clipCoord;
    private RemotePointerOverlay? _pointerOverlay;
    private readonly ScreenExtendDesktopController _screenExtendUi;

    public LinuxDesktopShellHost(LinuxAppHost host)
    {
        _host = host;
        _host.Transfers.SetClipboardSink(_clipSink);
        _clipCoord = new DesktopClipboardCoordinator(host.Settings, host.Transfers, _clipSink);
        _host.ReceivingRemoteControlChanged += OnReceivingRemote;
        _host.RemotePointerMoved += OnRemotePointer;
        _screenExtendUi = new ScreenExtendDesktopController(host.ScreenExtend)
        {
            ClipboardApply = _clipSink
        };
        _host.EdgeDrag.ConfirmConflict = EdgeDragConflictPrompt.AskAsync;
    }

    public AppSettings Settings => _host.Settings;
    public ConnectionManager Connections => _host.Connections;
    public FileTransferService Transfers => _host.Transfers;
    public ObservableCollection<TransferItem> TransferItems => _host.Transfers.Items;
    public AvaloniaClipboardApplySink ClipboardApply => _clipSink;

    public event Action<string>? StatusMessage
    {
        add => _host.StatusMessage += value;
        remove => _host.StatusMessage -= value;
    }

    public event Action<string>? LayoutSyncedFromPeer
    {
        add => _host.LayoutSyncedFromPeer += value;
        remove => _host.LayoutSyncedFromPeer -= value;
    }

    public event Action<string>? BehaviorSyncedFromPeer
    {
        add => _host.BehaviorSyncedFromPeer += value;
        remove => _host.BehaviorSyncedFromPeer -= value;
    }

    public event Action<string>? RemoteBindingSyncedFromPeer
    {
        add => _host.RemoteBindingSyncedFromPeer += value;
        remove => _host.RemoteBindingSyncedFromPeer -= value;
    }

    public event Action<string>? SecurityKeySyncedFromPeer
    {
        add => _host.SecurityKeySyncedFromPeer += value;
        remove => _host.SecurityKeySyncedFromPeer -= value;
    }

    public string PlatformStatusLine
    {
        get
        {
            var session = _host.SessionKind.ToString();
            var inj = _host.Injector.IsAvailable ? "可用" : "不可用";
            var cap = LinuxScreenCapture.DescribeBackend();
            return $"{session} · {_host.Injector.BackendName}({inj}) · 抓屏={cap} · {LocalPeerIdentity.MachineName}";
        }
    }

    public IReadOnlyList<(string Label, string Icon, Action Invoke)> PlatformActions { get; } =
        Array.Empty<(string, string, Action)>();

    public bool SupportsTray => true;
    public bool SupportsAutoStart => false;

    public void LockLocalScreen(bool turnOffDisplay = false) => LinuxScreenLock.TryLock(turnOffDisplay);

    public void UnlockLocalScreen(string password) => LinuxScreenUnlock.TryUnlock(password);

    public bool IsLocalScreenLocked => LinuxLockScreenSession.IsLocked;

    public void ShutdownLocalScreen() => LinuxScreenShutdown.TryShutdown();

    public bool IsLockInputHelperRunning => LinuxLockScreenInputHost.IsRunning;

    public bool ApplyLockInputHelper(bool wantEnabled) => LinuxLockScreenInputHost.Apply(wantEnabled);

    public string LockInputHelperTipKey => "Tip.LockInputHelper.Linux";

    public string LockInputHelperFailKey => "Status.LockInputHelper.Fail.Linux";

    public void RefreshScreenSaverBlock() => _host.ScreenSaverBlock.Refresh();

    public Task StartAsync()
    {
        _host.StartGuiEdgeFileDragCapture();
        return _host.StartAsync();
    }
    public Task RestartNetworkingAsync() => _host.RestartNetworkingAsync();
    public Task ApplyNetworkingAsync(
        int previousTcpPort,
        int previousUdpPort,
        string previousNicId,
        string previousLocalIp,
        string previousSecurityKey)
        => _host.ApplyNetworkingAsync(previousTcpPort, previousUdpPort, previousNicId, previousLocalIp, previousSecurityKey);
    public Task ApplyBrowserGatewayPortAsync() => _host.BrowserGateway.ApplyConfiguredPortAsync();
    public Task BroadcastLayoutSyncAsync() => _host.BroadcastLayoutSyncAsync();
    public Task BroadcastLayoutMergeAsync() => _host.BroadcastLayoutMergeAsync();
    public Task BroadcastBehaviorSyncAsync() => _host.BroadcastBehaviorSyncAsync();
    public Task BroadcastRemoteBindingSyncAsync(string? statusHint = null)
        => _host.BroadcastRemoteBindingSyncAsync(statusHint);
    public Task<(bool Ok, string Message)> SyncSecurityKeyAsync(CancellationToken ct = default)
        => _host.SyncSecurityKeyAsync(ct);

    public ScreenExtendService ScreenExtend => _host.ScreenExtend;

    public ScreenExtendDesktopController ScreenExtendUi => _screenExtendUi;

    public bool CanStartProjection => LinuxScreenCapture.CanCapture;

    public (bool Ready, string Message) DescribeProjectionEnvironment(DisplayProjectionMode mode)
    {
        if (!LinuxScreenCapture.CanCapture)
            return (false, "无法抓屏。X11 需要 DISPLAY；Wayland 请安装 grim（或 ffmpeg+pipewire）后再试。");

        var backend = LinuxScreenCapture.DescribeBackend();
        if (mode == DisplayProjectionMode.Extend)
        {
            var secondary = LinuxScreenCapture.FindSecondary();
            if (secondary == null)
                return (false, $"抓屏后端 {backend}。没有第二块屏幕；Linux 暂不支持虚拟副屏，请用复制投影或连接显示器。");
            return (true, $"抓屏后端 {backend}。将采集副屏 {secondary.Value.Width}×{secondary.Value.Height}。");
        }

        var primary = LinuxScreenCapture.FindPrimary();
        var size = primary == null ? "" : $" {primary.Value.Width}×{primary.Value.Height}";
        return (true, $"抓屏后端 {backend}。将采集本机主屏{size}并推到所选电脑。");
    }

    public async Task<(bool Ok, string? Message)> StartProjectionAsync(
        ProjectionTarget? target,
        DisplayProjectionMode mode,
        bool audioSync = false,
        bool cropBlackBars = false,
        bool remoteControl = false)
    {
        mode = DisplayProjectionModeInfo.ClampForPicker((int)mode);
        if (!LinuxScreenCapture.CanCapture)
            return (false, "当前会话无法抓屏（需要 X11 或 Wayland+grim/ffmpeg）");

        if (target == null)
            return (false, "请选择投影目标");
        if (target.Kind == ProjectionTargetKind.Browser)
        {
            if (string.IsNullOrWhiteSpace(_host.Settings.SecurityKey))
                return (false, "请先设置安全密码，浏览器观看必须输入安全密码");
            var local = LinuxScreenCapture.FindPrimary();
            _host.Projection.Configure(DisplayProjectionMode.Clone, new ProjectionDisplayChoice
            {
                Source = ProjectionDisplaySource.HostPrimary,
                Width = local?.Width ?? 1920,
                Height = local?.Height ?? 1080,
                ScalePercent = 100
            }, LayoutEdgeSide.Unknown);
            _host.Projection.ReleaseExtend();
            var (bok, berr) = ScreenExtend.StartBrowserHost(
                local?.Width ?? 1920, local?.Height ?? 1080, 12, audioSync, remoteControl, _host.Settings.SecurityKey);
            if (!bok) return (false, berr ?? "发起浏览器投影失败");
            await _host.BrowserGateway.StartHostAsync(ScreenExtend, _host.Connections, _host.Settings, null)
                .ConfigureAwait(false);
            return (true, BrowserProjectionUrls.StartedHint);
        }

        if (target.Kind != ProjectionTargetKind.Peer || string.IsNullOrWhiteSpace(target.Id))
            return (false, "请选择一台双向已连接的电脑");

        var peer = target.Id.Trim();
        if (!_host.Connections.IsPeerReachable(peer)
            && !_host.Connections.GetPeerStatus(peer).Bidirectional)
            return (false, $"「{peer}」未连接，无法投影");
        if (!ScreenExtendTargets.IsEligiblePeer(_host.Connections, peer))
            return (false, $"「{peer}」不是可投影的电脑");

        var sameHostPeer = ScreenExtend.Role == ScreenExtendRole.Host
            && string.Equals(ScreenExtend.Peer, peer, StringComparison.OrdinalIgnoreCase);
        if (ScreenExtend.IsActive && !sameHostPeer)
            return (false, ScreenExtendConflict.DescribeLocalBusy(ScreenExtend.Role, ScreenExtend.Peer));

        var choice = new ProjectionDisplayChoice
        {
            Source = Enum.IsDefined(typeof(ProjectionDisplaySource), _host.Settings.ScreenExtendDisplaySource)
                ? (ProjectionDisplaySource)_host.Settings.ScreenExtendDisplaySource
                : ProjectionDisplaySource.HostPrimary,
            Width = _host.Settings.ScreenExtendWidth,
            Height = _host.Settings.ScreenExtendHeight,
            ScalePercent = ProjectionDisplayPresets.ClampScale(
                _host.Settings.ScreenExtendScalePercent > 0 ? _host.Settings.ScreenExtendScalePercent : 100),
            Fps = ProjectionDisplayPresets.RememberedFps(_host.Settings),
            JpegQuality = ProjectionDisplayPresets.RememberedJpegQuality(_host.Settings),
            CropBlackBars = cropBlackBars
        };
        if (mode == DisplayProjectionMode.Clone && choice.Source == ProjectionDisplaySource.TargetPeer)
            choice.Source = ProjectionDisplaySource.HostPrimary;

        _host.Settings.ScreenExtendProjectionMode = (int)mode;
        _host.Settings.ScreenExtendPeer = peer;
        ProjectionDisplayPresets.WriteRemembered(_host.Settings, choice, audioSync, remoteControl);
        _host.Settings.Save();

        var side = LayoutPeerDirection.Resolve(
            _host.Settings.MachineSlots,
            _host.Settings.TwoRow,
            LocalPeerIdentity.MachineName,
            peer,
            Environment.MachineName);
        _host.Projection.Configure(mode, choice, side);

        if (ScreenExtend.IsActive)
            await ScreenExtend.StopAsync("retarget").ConfigureAwait(false);

        if (mode == DisplayProjectionMode.Extend)
        {
            var (ready, detail) = _host.Projection.PrepareExtend();
            if (!ready)
                return (false, detail ?? "无法准备扩展屏幕");
        }
        else
        {
            _host.Projection.ReleaseExtend();
        }

        var primary = LinuxScreenCapture.FindPrimary();
        var (ok, err) = await ScreenExtend.StartHostAsync(
                peer,
                choice.Width > 0 ? choice.Width : (primary?.Width ?? 1920),
                choice.Height > 0 ? choice.Height : (primary?.Height ?? 1080),
                choice.Fps,
                audioSync,
                remoteControl)
            .ConfigureAwait(false);
        if (!ok)
        {
            _host.Projection.ReleaseExtend();
            return (false, err ?? "发起投影失败");
        }

        var audioNote = audioSync ? "。采集期间本机扬声器静音，停止后恢复" : "";
        return (true, $"已向 {peer} 发起{DisplayProjectionModeInfo.Label(mode)}投影{audioNote}");
    }

    public async Task StopProjectionAsync()
    {
        // 纯中继时 IsActive=false，仍须拆除中继并通知投影端停推
        if (ScreenExtend.IsActive || ScreenExtend.IsRelaying)
            await ScreenExtend.StopAsync("stopped").ConfigureAwait(false);
        await _host.BrowserGateway.StopHostAsync().ConfigureAwait(false);
    }

    public bool GetAutoStartEnabled() => false;
    public void SetAutoStartEnabled(bool enabled) { }

    public bool CanFollowEdgeFileDrag => _host.CanFollowEdgeFileDrag;

    public void OfferEdgeFileDrag(IReadOnlyList<string> paths, int exitSide)
        => _host.OfferEdgeFileDrag(paths, exitSide);

    public event Action<bool>? EdgeFileDragActiveChanged
    {
        add => _host.EdgeDrag.ActiveChanged += value;
        remove => _host.EdgeDrag.ActiveChanged -= value;
    }

    public event Action<EdgeDragCue?>? EdgeDragCueChanged
    {
        add => _host.EdgeDrag.CueChanged += value;
        remove => _host.EdgeDrag.CueChanged -= value;
    }

    public bool TryGetEdgeDragPointer(out int x, out int y)
        => _host.TryGetPointerPixels(out x, out y);

    public string EdgeDragDropLabel => _host.EdgeDropLabel;

    private void OnReceivingRemote(bool active)
    {
        if (!_host.Settings.DrawMouseCursor)
        {
            _pointerOverlay?.SetActive(false);
            return;
        }

        _pointerOverlay ??= new RemotePointerOverlay();
        _pointerOverlay.SetActive(active);
    }

    private void OnRemotePointer(double nx, double ny)
    {
        if (!_host.Settings.DrawMouseCursor) return;
        _pointerOverlay ??= new RemotePointerOverlay();
        if (!_pointerOverlay.IsVisible)
            _pointerOverlay.SetActive(true);
        _pointerOverlay.MoveNormalized(nx, ny);
    }
}
