using System.Collections.Concurrent;
using FlyScreen.Helpers;
using FlyScreen.Linux.Audio;
using FlyScreen.Linux.Environment;
using FlyScreen.Linux.Helpers;
using FlyScreen.Linux.Input;
using FlyScreen.Linux.LockInput;
using FlyScreen.Linux.ScreenExtend;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Input;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.WebGateway;

namespace FlyScreen.Linux;

/// <summary>
/// Linux 业务宿主：GUI / CLI / Daemon 共用。不依赖 Avalonia。
/// </summary>
public sealed class LinuxAppHost : IAsyncDisposable
{
    private static LinuxAppHost? _instance;
    private int _started;

    public static LinuxAppHost Instance => _instance ?? throw new InvalidOperationException("LinuxAppHost 未创建");

    public static LinuxAppHost EnsureCreated()
    {
        if (_instance != null) return _instance;
        _instance = new LinuxAppHost();
        return _instance;
    }

    public AppSettings Settings { get; }
    public ConnectionManager Connections { get; }
    public FileTransferService Transfers { get; }
    public LinuxSessionKind SessionKind { get; }
    public ILinuxInputInjector Injector { get; private set; }
    public LayoutSyncHelper LayoutSync { get; }
    public BehaviorSyncHelper BehaviorSync { get; }
    public RemoteBindingSyncHelper RemoteBindingSync { get; }
    public SecurityKeySyncHelper SecurityKeySync { get; }
    public DisplayInfoService DisplayInfo { get; }
    public ScreenExtendService ScreenExtend { get; }
    public BrowserProjectionGateway BrowserGateway { get; } = new();
    /// <summary>设备管理投影：Host 源机隐私屏保。</summary>
    public ProjectionHostPrivacy HostPrivacy { get; } = new();
    public LinuxProjectionHost Projection { get; }
    private readonly ProjectionAudioBridge _projectionAudio;
    public EdgeFileDragService EdgeDrag { get; }
    public ScreenSaverBlockService ScreenSaverBlock { get; }
    /// <summary>本机使用状态心跳（空闲时长 + 锁屏）广播，供「阻止其他机器屏保」聚合判定。</summary>
    public ActivityBeaconService ActivityBeacon { get; }
    public bool CanFollowEdgeFileDrag => Injector is X11InputInjector x11 && x11.IsAvailable;

    private FlyScreen.ToolSdk.ISharedDevicesRuntime? _sharedDevices;
    private LinuxXdndEdgeCapture? _xdndEdge;

    public void OfferEdgeFileDrag(IReadOnlyList<string> paths, int exitSide)
    {
        // 被控时出边由控制端判定：只记下路径，等对方 Pull，避免本机自己穿边跟手。
        if (_receivingRemote)
        {
            lock (_remoteDragGate)
                _remoteDragPaths = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            return;
        }

        // Wayland 已在工厂层优先挂 XWayland(X11)；有 X11 即可完整跟手
        IEdgeDragPointer? follow = Injector is X11InputInjector x11 && x11.IsAvailable
            ? new X11EdgeDragPointer(x11)
            : null;
        EdgeDrag.OfferFromEdge(paths, exitSide, follow);
    }

    private string[] CaptureOfferPaths()
    {
        lock (_remoteDragGate)
            return _remoteDragPaths.ToArray();
    }

    /// <summary>GUI 启动后挂 X11 贴边 XDND 条。无头进程不创建窗口。</summary>
    public void StartGuiEdgeFileDragCapture()
    {
        if (_xdndEdge != null) return;
        _xdndEdge = LinuxXdndEdgeCapture.TryStart(OfferEdgeFileDrag, () => EdgeDrag.IsActive);
        if (_xdndEdge == null) return;
        EdgeDrag.ActiveChanged += OnEdgeDragActiveForXdnd;
    }

    private void OnEdgeDragActiveForXdnd(bool active) => _xdndEdge?.SetHidden(active);

    public string EdgeDropLabel
    {
        get
        {
            try
            {
                var dir = LinuxDropFolder.Resolve();
                var desk = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrWhiteSpace(desk)
                    && string.Equals(Path.GetFullPath(dir), Path.GetFullPath(desk), StringComparison.OrdinalIgnoreCase))
                    return "桌面";
                return Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                       is { Length: > 0 } name
                    ? name
                    : dir;
            }
            catch
            {
                return "桌面";
            }
        }
    }

    public bool TryGetPointerPixels(out int x, out int y)
    {
        if (Injector is X11InputInjector x11 && x11.TryReadPointer(out x, out y, out _, out _, out _))
            return true;
        x = y = 0;
        return false;
    }

    public event Action<string>? StatusMessage;
    public event Action<string>? LayoutSyncedFromPeer;
    public event Action<string>? BehaviorSyncedFromPeer;
    public event Action<string>? RemoteBindingSyncedFromPeer;
    public event Action<string>? SecurityKeySyncedFromPeer;
    /// <summary>被远程控制时指针归一化坐标更新（供 GUI 软件光标）。</summary>
    public event Action<double, double>? RemotePointerMoved;
    /// <summary>是否处于「被对端操控本机」状态。</summary>
    public event Action<bool>? ReceivingRemoteControlChanged;

    private bool _receivingRemote;
    private readonly object _remoteDragGate = new();
    private string[] _remoteDragPaths = [];
    private readonly ConcurrentDictionary<string, RemoteKeyboardState> _injectedKeysByPeer =
        new(StringComparer.OrdinalIgnoreCase);

    private LinuxAppHost()
    {
        SessionKind = LinuxRuntimeEnvironment.DetectSessionKind();
        Injector = LinuxInputFactory.Create(SessionKind);

        ProgramUiCompatibility.ConfigureLocalHost(ProgramHostKind.AvaloniaDesktop);
        LocalPeerIdentity.Configure(
            platform: PeerPlatform.Linux,
            deviceClass: SessionKind == LinuxSessionKind.Headless
                ? PeerDeviceClass.Unknown
                : PeerDeviceClass.Desktop,
            caps: ProgramUiCompatibility.WithProgHost(
                LinuxInputFactory.CapsFor(SessionKind, Injector),
                ProgramHostKind.AvaloniaDesktop));

        Settings = AppSettings.Load();
        // 须在 AttachSharedDevices / Bundled 探测打日志之前，否则会按默认 zh-CN 写入
        FlyScreen.Helpers.Localization.Loc.SetCulture(Settings.UiLanguage);
        Settings.EnsureLocalMachineSlot();
        Settings.Save();
        Connections = new ConnectionManager(Settings);
        ProgramShareService.Attach(Connections);
        FlyScreen.Services.Tools.ToolService.Instance.AttachSharedDevices(Connections, Settings);
        TryWireSharedDevices();
        FlyScreen.Services.Tools.ToolService.Instance.Host.ModulesChanged += TryWireSharedDevices;
        // GUI 启动后可 SetClipboardSink；CLI 默认空实现（直传仍落 Inbox）
        Transfers = new FileTransferService(Settings, Connections, NullClipboardApplySink.Instance);
        Transfers.StatusMessage += PublishStatus;
        EdgeDrag = new EdgeFileDragService(Settings, Connections, Transfers, LinuxDropFolder.Resolve);
        EdgeDrag.CaptureOfferPaths = CaptureOfferPaths;
        EdgeDrag.StatusMessage += PublishStatus;
        LayoutSync = new LayoutSyncHelper(Settings, Connections);
        LayoutSync.StatusMessage += PublishStatus;
        LayoutSync.LayoutSyncedFromPeer += peer =>
        {
            if (LayoutSlotMerge.IsOnlyLocal(Settings.MachineSlots, LocalPeerIdentity.MachineName))
                Injector.EnsureCursorVisible();
            LayoutSyncedFromPeer?.Invoke(peer);
        };
        LayoutSync.KickedFromLayout += () =>
        {
            Injector.EnsureCursorVisible();
            LayoutSyncedFromPeer?.Invoke(LocalPeerIdentity.MachineName);
        };
        var idleSource = new LinuxIdleSource();
        ScreenSaverBlock = new ScreenSaverBlockService(
            Settings, Connections, LinuxIdleInhibit.SetMode, () => LinuxLockScreenSession.IsLocked, idleSource);
        ActivityBeacon = new ActivityBeaconService(Connections, idleSource, () => LinuxLockScreenSession.IsLocked);
        BehaviorSync = new BehaviorSyncHelper(Settings, Connections);
        BehaviorSync.StatusMessage += PublishStatus;
        BehaviorSync.BehaviorSyncedFromPeer += peer =>
        {
            ScreenSaverBlock.Refresh();
            _ = Task.Run(() =>
            {
                try { LinuxLockScreenInputHost.Apply(Settings.LockScreenInputHelper); }
                catch { /* ignore */ }
                try { BehaviorSyncedFromPeer?.Invoke(peer); } catch { /* ignore */ }
            });
        };
        RemoteBindingSync = new RemoteBindingSyncHelper(Settings, Connections);
        RemoteBindingSync.StatusMessage += PublishStatus;
        RemoteBindingSync.RemoteBindingSyncedFromPeer += peer =>
        {
            try { RemoteBindingSyncedFromPeer?.Invoke(peer); } catch { /* ignore */ }
        };
        SecurityKeySync = new SecurityKeySyncHelper(Settings, Connections, Connections.Discovery);
        SecurityKeySync.StatusMessage += PublishStatus;
        SecurityKeySync.SecurityKeyAppliedFromPeer += (from, _key) =>
        {
            try { SecurityKeySyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
            _ = RestartNetworkingAsync();
        };
        DisplayInfo = new DisplayInfoService(Connections)
        {
            GetLocalDisplayInfo = ReadLocalDisplayInfo
        };
        ScreenExtend = new ScreenExtendService(Connections);
        Projection = new LinuxProjectionHost(ScreenExtend, Injector);
        _projectionAudio = new ProjectionAudioBridge(ScreenExtend, new LinuxProjectionAudio());
        EdgeDrag.RejectPeer = peer => ScreenExtend.IsExcludedFromEdgeCross(peer);
        ScreenExtend.GetSinkDisplayInfo = () =>
        {
            var d = DisplayInfo.GetLocalDisplayInfo?.Invoke();
            return d == null ? (1920, 1080, 100) : (d.Width, d.Height, d.ScalePercent);
        };
        ScreenExtend.GetHostVideoCodecs = () =>
        {
            var flags = ScreenExtendVideoCodecFlags.Jpeg;
            if (FlyScreen.H264.PlatformH264Encoder.IsSupported)
                flags |= ScreenExtendVideoCodecFlags.H264;
            return flags;
        };
        ScreenExtend.GetSinkVideoCodecs = () =>
        {
            var flags = ScreenExtendVideoCodecFlags.Jpeg;
            if (FlyScreen.H264.PlatformH264Decoder.IsSupported)
                flags |= ScreenExtendVideoCodecFlags.H264;
            return flags;
        };
        ScreenExtend.StatusMessage += PublishStatus;
        ScreenExtend.ShouldAcceptOffer = (_, _) => true;
        ScreenExtend.OnHostRequestAsync = HandleRemoteHostRequestAsync;
        ScreenExtend.OnApplySettingsAsync = HandleProjectionSettingsUpdateAsync;
        ScreenExtend.FeatureRequestReceived += OnProjectionFeatureRequest;
        HostPrivacy.ShowOverlay = LinuxPrivacyHostShield.Show;
        HostPrivacy.HideOverlay = LinuxPrivacyHostShield.Hide;
        HostPrivacy.LockWorkstation = () =>
        {
            try { LinuxScreenLock.TryLock(turnOffDisplay: false); }
            catch { /* ignore */ }
        };
        ScreenExtend.PrivacyHostShieldChanged += on =>
        {
            if (on) HostPrivacy.Enable();
            else HostPrivacy.DismissWithoutLock();
        };
        ScreenExtend.HostSessionReady += () =>
        {
            HostPrivacy.OnHostSessionReady();
            if (HostPrivacy.IsActive)
                ScreenExtend.SetHostPrivacyShieldState(true);
        };
        ScreenExtend.SessionEnded += peer =>
        {
            try { HostPrivacy.OnHostSessionEnded(); } catch { /* ignore */ }
            try
            {
                if (RemoteBindingHelper.ClearAllProjecting(Settings))
                {
                    Settings.Save();
                    _ = BroadcastRemoteBindingSyncAsync();
                }
            }
            catch { /* ignore */ }
            _ = BrowserGateway.StopHostAsync();
        };
        BrowserGateway.Attach(ScreenExtend, Connections, Settings, PublishStatus);
        Connections.StatusMessage += PublishStatus;
        Connections.MessageReceived += OnPeerMessage;
        Connections.MessageReceived += (peer, msg) => BrowserGateway.HandlePeerMessage(peer, msg);
        Connections.PeerLinkChanged += OnPeerLinkChangedForKeys;
    }

    private void TryWireSharedDevices()
    {
        var sd = FlyScreen.Services.Tools.ToolService.Instance.GetToolService<FlyScreen.ToolSdk.ISharedDevicesRuntime>();
        if (sd == null)
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
            _sharedDevices = null;
            return;
        }

        if (!ReferenceEquals(sd, _sharedDevices))
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
            _sharedDevices = sd;
            sd.StatusMessage += PublishStatus;
        }

        sd.AttachHardware(FlyScreen.ToolSdk.DefaultSharedDevicesHardware.Instance);
    }

    private void PublishStatus(string message)
    {
        AppLog.RecordStatus(message);
        if (!Settings.ShowStatusMessages) return;
        StatusMessage?.Invoke(AppLog.ForStatusBar(message));
    }

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;

        LinuxLockScreenInputHost.ConnectionsBroadcastPeerInfo = () => Connections.BroadcastLocalPeerInfoAsync();
        LinuxLockScreenInputHost.InitializeFromSettings(Settings.LockScreenInputHelper);
        LinuxLockScreenSession.EnsureStarted();
        LinuxLockScreenSession.Changed -= OnLocalScreenLockChanged;
        LinuxLockScreenSession.Changed += OnLocalScreenLockChanged;
        ScreenLockStateBroadcaster.Broadcast(Connections, LinuxLockScreenSession.IsLocked);
        ScreenSaverBlock.Refresh();

        RefreshCaps();
        await Connections.StartAsync().ConfigureAwait(false);
        PublishStatus(FlyScreen.Helpers.Localization.Loc.T(
            "Status.NetworkStartedLinux",
            LinuxRuntimeEnvironment.Describe(),
            Injector.BackendName,
            Injector.IsAvailable
                ? FlyScreen.Helpers.Localization.Loc.T("Status.Available")
                : FlyScreen.Helpers.Localization.Loc.T("Status.Unavailable")));
    }

    public async Task RestartNetworkingAsync()
    {
        Settings.Save();
        await Connections.StartAsync().ConfigureAwait(false);
    }

    public async Task ApplyNetworkingAsync(
        int previousTcpPort,
        int previousUdpPort,
        string previousNicId,
        string previousLocalIp,
        string previousSecurityKey)
    {
        Settings.Save();
        var needRestart =
            previousTcpPort != Settings.TcpPort
            || previousUdpPort != Settings.UdpPort
            || !string.Equals(previousNicId ?? "", Settings.PreferredNicId ?? "", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(previousLocalIp ?? "", Settings.PreferredLocalIp ?? "", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(previousSecurityKey ?? "", Settings.SecurityKey ?? "", StringComparison.Ordinal)
            || Connections.NeedsListenRebind();

        var keyChanged = !string.Equals(previousSecurityKey ?? "", Settings.SecurityKey ?? "", StringComparison.Ordinal);

        if (needRestart || !Connections.IsRunning)
            await Connections.StartAsync().ConfigureAwait(false);
        else
        {
            await Connections.RefreshConfiguredPeersAsync().ConfigureAwait(false);
            if (keyChanged)
                await Connections.RelayHub.RebindRoomKeyAsync(Settings, default).ConfigureAwait(false);
        }
    }

    public Task BroadcastLayoutSyncAsync() => LayoutSync.BroadcastReplaceAsync();

    public Task BroadcastLayoutMergeAsync() => LayoutSync.BroadcastMergeAsync();

    public Task BroadcastBehaviorSyncAsync() => BehaviorSync.BroadcastAsync();

    public Task BroadcastRemoteBindingSyncAsync(string? statusHint = null)
        => RemoteBindingSync.BroadcastAsync(statusHint);

    public Task<(bool Ok, string Message)> SyncSecurityKeyAsync(CancellationToken ct = default)
        => SecurityKeySync.SyncCurrentKeyAsync(ct);

    public void RefreshCaps()
    {
        if (SessionKind == LinuxSessionKind.X11 && !Injector.IsAvailable)
        {
            if (Injector is IDisposable old)
                old.Dispose();
            Injector = LinuxInputFactory.Create(SessionKind);
        }

        LocalPeerIdentity.Configure(
            caps: ProgramUiCompatibility.WithProgHost(
                LinuxInputFactory.CapsFor(SessionKind, Injector),
                ProgramHostKind.AvaloniaDesktop));
    }

    public void ApplySettingsFrom(string securityKey, IReadOnlyList<string> slots)
    {
        var key = (securityKey ?? "").Trim();
        if (key.Length > 0)
            Settings.SecurityKey = key;
        Settings.MachineSlots = slots.Select(s => s.Trim()).ToList();
        while (Settings.MachineSlots.Count < 4)
            Settings.MachineSlots.Add("");
        Settings.EnsureLocalMachineSlot();
        Settings.Save();
    }

    private void OnPeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.MouseMove:
            {
                var p = MessageCodec.DecodeJson<MouseMovePayload>(msg.Payload);
                if (p == null) return;
                // 锁屏助手：跳过被控门闩，直接 uinput（登录界面也能收到）
                if (TryInjectViaLockHelper(p))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (p.Relative)
                {
                    var dx = p.Dx;
                    var dy = p.Dy;
                    RemoteInjectPump.PostRelativeMove(dx, dy, (rdx, rdy) =>
                    {
                        Injector.MoveRelative(rdx, rdy);
                        if (Injector.TryGetPointerNormalized(out var nx, out var ny))
                            RemotePointerMoved?.Invoke(nx, ny);
                    });
                }
                else
                {
                    var nx = p.Nx;
                    var ny = p.Ny;
                    RemoteInjectPump.PostAbsoluteMove(() =>
                    {
                        Injector.MoveAbsoluteNormalized(nx, ny);
                        RemotePointerMoved?.Invoke(nx, ny);
                    });
                }
                break;
            }
            case MessageType.MouseButton:
            {
                var p = MessageCodec.DecodeJson<MouseButtonPayload>(msg.Payload);
                if (p == null) return;
                if (LinuxLockScreenInputBridge.HelperEnabled && LinuxLockScreenSession.IsLocked
                    && LinuxLockScreenInputBridge.TryMouseButton(p.Button, p.Down))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                RemoteInjectPump.PostOrdered(() => Injector.MouseButton(p));
                break;
            }
            case MessageType.MouseWheel:
            {
                var p = MessageCodec.DecodeJson<MouseWheelPayload>(msg.Payload);
                if (p == null) return;
                if (LinuxLockScreenInputBridge.HelperEnabled && LinuxLockScreenSession.IsLocked
                    && LinuxLockScreenInputBridge.TryMouseWheel(p.Delta, p.Horizontal))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                RemoteInjectPump.PostOrdered(() => Injector.MouseWheel(p));
                break;
            }
            case MessageType.KeyEvent:
            {
                var p = MessageCodec.DecodeJson<KeyEventPayload>(msg.Payload);
                if (p == null) return;
                if (LinuxLockScreenInputBridge.HelperEnabled && LinuxLockScreenSession.IsLocked)
                {
                    if (!string.IsNullOrEmpty(p.Text)
                        ? LinuxLockScreenInputBridge.TryInsertText(p.Text)
                        : LinuxLockScreenInputBridge.TryKey(p.VirtualKey, p.Down, p.Extended))
                        break;
                }

                if (!p.Down && string.IsNullOrEmpty(p.Text))
                {
                    ObserveInjectedKey(peer, p);
                    RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                    break;
                }

                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (!string.IsNullOrEmpty(p.Text))
                    RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                else
                {
                    ObserveInjectedKey(peer, p);
                    RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                }
                break;
            }
            case MessageType.SwitchFocus:
            {
                var p = MessageCodec.DecodeJson<SwitchFocusPayload>(msg.Payload);
                if (p == null) return;
                if (!IsLocalTarget(p.TargetMachine)) return;
                Injector.EnsureCursorVisible();
                SetReceivingRemote(true);
                var entryX = p.EntryX;
                var entryY = p.EntryY;
                RemoteInjectPump.PostAbsoluteMove(() =>
                {
                    Injector.MoveAbsoluteNormalized(entryX, entryY);
                    RemotePointerMoved?.Invoke(entryX, entryY);
                });
                break;
            }
            case MessageType.CursorOwner:
            {
                var p = MessageCodec.DecodeJson<CursorOwnerPayload>(msg.Payload);
                if (p == null) return;
                if (IsLocalTarget(p.OwnerMachine))
                {
                    Injector.EnsureCursorVisible();
                    SetReceivingRemote(true);
                }
                else
                {
                    SetReceivingRemote(false);
                }
                break;
            }
            case MessageType.LockScreen:
            {
                var turnOff = false;
                if (msg.Payload is { Length: > 0 })
                {
                    try
                    {
                        var lockPayload = MessageCodec.DecodeJson<LockScreenPayload>(msg.Payload);
                        turnOff = lockPayload?.TurnOffDisplay == true;
                    }
                    catch { /* 旧端空/非法载荷 */ }
                }

                LinuxScreenLock.TryLock(turnOff);
                break;
            }
            case MessageType.UnlockScreen:
            {
                var p = MessageCodec.DecodeJson<UnlockScreenPayload>(msg.Payload);
                if (p == null || string.IsNullOrEmpty(p.Password)) break;
                var password = p.Password;
                _ = Task.Run(() => LinuxScreenUnlock.TryUnlock(password));
                break;
            }
            case MessageType.ShutdownComputer:
                LinuxScreenShutdown.TryShutdown();
                break;
        }
    }

    private void OnLocalScreenLockChanged(bool locked)
    {
        ScreenLockStateBroadcaster.Broadcast(Connections, locked);
        try { ActivityBeacon.SendNow(); } catch { /* ignore */ }
        try { ScreenSaverBlock.Refresh(); } catch { /* ignore */ }
    }

    private static bool TryInjectViaLockHelper(MouseMovePayload p)
    {
        if (!LinuxLockScreenInputBridge.HelperEnabled || !LinuxLockScreenSession.IsLocked)
            return false;
        return p.Relative
            ? LinuxLockScreenInputBridge.TryMoveRelative(p.Dx, p.Dy)
            : LinuxLockScreenInputBridge.TryMoveAbsoluteNormalized(p.Nx, p.Ny);
    }

    /// <summary>
    /// 与 Win/MAUI 对齐：EdgeMouse 靠 SwitchFocus；AbsPointer（手机触控板）可自动进入被控。
    /// </summary>
    private bool EnsureAcceptsRemoteInput(string peer)
    {
        if (_receivingRemote) return true;
        if (!Connections.PeerSupports(peer, PeerCaps.AbsPointer)) return false;
        SetReceivingRemote(true);
        return _receivingRemote;
    }

    private void OnPeerLinkChangedForKeys(string peer, bool outbound, bool inbound)
    {
        if (outbound || inbound) return;
        FlushInjectedKeysFrom(peer);
    }

    private void ObserveInjectedKey(string peer, KeyEventPayload p)
    {
        if (string.IsNullOrWhiteSpace(peer) || p.VirtualKey == 0) return;
        var state = _injectedKeysByPeer.GetOrAdd(peer.Trim(), _ => new RemoteKeyboardState());
        state.Observe(p.VirtualKey, p.Down, p.Extended);
    }

    private void FlushInjectedKeysFrom(string peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        if (!_injectedKeysByPeer.TryRemove(peer.Trim(), out var state))
            return;
        state.Flush((vk, down, ext) =>
            Injector.Key(new KeyEventPayload { VirtualKey = vk, Down = down, Extended = ext }));
    }

    private static string DesktopDirectory()
    {
        var dir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) return dir;
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        var desk = Path.Combine(home, "Desktop");
        return Directory.Exists(desk) ? desk : home;
    }

    private static bool IsLocalTarget(string? name)
        => LocalPeerIdentity.MatchesLocal(name);

    private void SetReceivingRemote(bool value)
    {
        if (_receivingRemote == value) return;
        _receivingRemote = value;
        if (!value)
        {
            lock (_remoteDragGate) _remoteDragPaths = [];
        }
        if (value) Injector.EnsureCursorVisible();
        ReceivingRemoteControlChanged?.Invoke(value);
    }

    private static DisplayInfoPayload ReadLocalDisplayInfo()
    {
        var primary = LinuxScreenCapture.FindPrimary();
        if (primary != null)
        {
            return new DisplayInfoPayload
            {
                Width = primary.Value.Width,
                Height = primary.Value.Height,
                ScalePercent = 100,
                RefreshHz = 60
            };
        }

        return new DisplayInfoPayload
        {
            Width = 1920,
            Height = 1080,
            ScalePercent = 100,
            RefreshHz = 60
        };
    }

    private Task<(bool Ok, string? Error)> HandleProjectionSettingsUpdateAsync(
        ScreenExtendSettingsUpdatePayload update, CancellationToken ct)
    {
        try
        {
            var choice = Projection.CurrentChoice;
            ProjectionSettingsHotUpdate.ApplyToChoice(choice, update);
            Projection.Configure(Projection.Mode, choice, LayoutEdgeSide.Unknown);
            ScreenExtend.SetHostDisplayState(
                choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);
            ScreenExtend.NotifyHostSessionReady();
            return Task.FromResult<(bool, string?)>((true, null));
        }
        catch (Exception ex)
        {
            return Task.FromResult<(bool, string?)>((false, ex.Message));
        }
    }

    private void OnProjectionFeatureRequest(string peer, ScreenExtendFeatureRequestPayload req)
        => AppMessageInbox.Shared.Add(ProjectionSettingsHotUpdate.ToInboxItem(peer, req));

    public Task<(bool Ok, string? Error)> RespondProjectionFeatureAsync(
        AppMessageItem item, bool accepted, string? reason = null)
    {
        if (item.Kind != AppMessageKind.ProjectionFeatureRequest
            || string.IsNullOrWhiteSpace(item.Peer)
            || string.IsNullOrWhiteSpace(item.RequestId))
            return Task.FromResult<(bool, string?)>((false, "无效申请"));
        return ScreenExtend.RespondFeatureAsync(
            item.Peer!, item.RequestId!, item.SessionId ?? "", item.Feature, accepted, reason);
    }

    /// <summary>远程影子投影：对端请本机 Host 推流。</summary>
    private async Task<(bool Ok, string? Error)> HandleRemoteHostRequestAsync(
        string fromPeer,
        ScreenExtendHostRequestPayload req,
        CancellationToken ct)
    {
        if (!LinuxScreenCapture.CanCapture)
            return (false, "当前 Linux 会话无法抓屏（需要 X11 或 Wayland+grim/ffmpeg）");

        var sink = string.IsNullOrWhiteSpace(req.SinkPeer) ? fromPeer : req.SinkPeer.Trim();
        var (mediaPeer, finalSink, routeErr) = await ProjectionHostRequestMedia.ResolveAsync(
            Connections, sink, req.RelayPeer, ct).ConfigureAwait(false);
        if (routeErr != null)
            return (false, routeErr);

        var d = DisplayInfo.GetLocalDisplayInfo?.Invoke();
        var choice = new ProjectionDisplayChoice
        {
            Source = ProjectionDisplaySource.HostPrimary,
            Width = req.PreferredWidth > 0 ? req.PreferredWidth : (d?.Width ?? 1920),
            Height = req.PreferredHeight > 0 ? req.PreferredHeight : (d?.Height ?? 1080),
            ScalePercent = d?.ScalePercent > 0 ? d.ScalePercent : 100,
            Fps = req.Fps > 0 ? req.Fps : ProjectionDisplayPresets.DefaultFps,
            // 0=原画，禁止再落回「标准」
            JpegQuality = ProjectionDisplayPresets.ClampJpegQuality(req.JpegQuality)
        };
        Projection.Configure(DisplayProjectionMode.Clone, choice, LayoutEdgeSide.Unknown);
        Projection.ReleaseExtend();
        LinuxPrivacyHostShield.Appearance = PrivacyHostShieldStyles.Clamp(req.PrivacyHostShieldStyle);
        HostPrivacy.SetRequested(req.PrivacyHostShield);

        if (ScreenExtend.IsActive)
        {
            var same = ScreenExtend.Role == ScreenExtendRole.Host
                       && string.Equals(ScreenExtend.Peer, mediaPeer, StringComparison.OrdinalIgnoreCase);
            if (!same)
            {
                HostPrivacy.CancelRequest();
                return (false, ScreenExtendConflict.DescribeLocalBusy(ScreenExtend.Role, ScreenExtend.Peer));
            }
            Projection.Configure(DisplayProjectionMode.Clone, choice, LayoutEdgeSide.Unknown);
            try { ScreenExtend.NotifyHostSessionReady(); } catch { /* ignore */ }
            return (true, null);
        }

        var (ok, err) = await ScreenExtend.StartHostAsync(
                mediaPeer,
                choice.Width,
                choice.Height,
                fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: req.AudioSync,
                remoteControl: req.RemoteControl,
                ct: ct,
                finalSinkPeer: finalSink)
            .ConfigureAwait(false);
        if (!ok)
            HostPrivacy.CancelRequest();
        return (ok, err);
    }

    public async ValueTask DisposeAsync()
    {
        try { ProgramService.Instance.Runner.StopAllForShutdown(); }
        catch { /* ignore */ }
        LayoutSync.Detach();
        BehaviorSync.Detach();
        RemoteBindingSync.Detach();
        SecurityKeySync.Dispose();
        DisplayInfo.Dispose();
        _projectionAudio.Dispose();
        Projection.Dispose();
        ScreenExtend.Dispose();
        EdgeDrag.ActiveChanged -= OnEdgeDragActiveForXdnd;
        try { _xdndEdge?.Dispose(); } catch { /* ignore */ }
        _xdndEdge = null;
        EdgeDrag.Dispose();
        ScreenSaverBlock.Dispose();
        ActivityBeacon.Dispose();
        if (Injector is IDisposable d)
            d.Dispose();
        await Connections.DisposeAsync().ConfigureAwait(false);
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }
}
