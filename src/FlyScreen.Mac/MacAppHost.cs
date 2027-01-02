using System.Collections.Concurrent;
using FlyScreen.Helpers;
using FlyScreen.Mac.Audio;
using FlyScreen.Mac.Helpers;
using FlyScreen.Mac.Input;
using FlyScreen.Mac.LockInput;
using FlyScreen.Mac.Native;
using FlyScreen.Mac.Permissions;
using FlyScreen.Mac.ScreenExtend;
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

namespace FlyScreen.Mac;

/// <summary>
/// macOS 侧组装：设置、连接、发现、被控注入。不依赖 Avalonia，便于测试。
/// </summary>
public sealed class MacAppHost : IAsyncDisposable
{
    private static MacAppHost? _instance;
    private int _started;

    public static MacAppHost Instance => _instance ?? throw new InvalidOperationException("MacAppHost 未创建");

    public static MacAppHost EnsureCreated()
    {
        if (_instance != null) return _instance;
        _instance = new MacAppHost();
        return _instance;
    }

    public AppSettings Settings { get; }
    public ConnectionManager Connections { get; }
    public FileTransferService Transfers { get; }
    public MacInputInjector Injector { get; }
    public MacInputCapture Capture { get; }
    /// <summary>在 Windows 上跑 Mac 程序时的穿屏钩子。真机 macOS 仍走 <see cref="Capture"/>。</summary>
    public WindowsEdgeInputRouter? WindowsEdge { get; private set; }
    public LayoutSyncHelper LayoutSync { get; }
    public BehaviorSyncHelper BehaviorSync { get; }
    public RemoteBindingSyncHelper RemoteBindingSync { get; }
    public SecurityKeySyncHelper SecurityKeySync { get; }
    public DisplayInfoService DisplayInfo { get; }
    public ScreenExtendService ScreenExtend { get; }
    public BrowserProjectionGateway BrowserGateway { get; } = new();
    /// <summary>设备管理投影：Host 源机隐私屏保。</summary>
    public ProjectionHostPrivacy HostPrivacy { get; } = new();
    public FlyScreen.Mac.ScreenExtend.MacProjectionHost Projection { get; }
    private readonly ProjectionAudioBridge _projectionAudio;
    public EdgeFileDragService EdgeDrag { get; }
    public ScreenSaverBlockService ScreenSaverBlock { get; }
    /// <summary>本机使用状态心跳（空闲时长 + 锁屏）广播，供「阻止其他机器屏保」聚合判定。</summary>
    public ActivityBeaconService ActivityBeacon { get; }
    /// <summary>macOS 上始终可跟手读指针；未授辅助功能时引导设置，仍尝试跟手放下。</summary>
    public bool CanFollowEdgeFileDrag => AccessibilityPermission.IsMacOS;

    private FlyScreen.ToolSdk.ISharedDevicesRuntime? _sharedDevices;

    public void OfferEdgeFileDrag(IReadOnlyList<string> paths, int exitSide)
    {
        if (_receivingRemote)
        {
            lock (_remoteDragGate)
                _remoteDragPaths = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            return;
        }

        IEdgeDragPointer? follow = AccessibilityPermission.IsMacOS
            ? new MacEdgeDragPointer(Injector)
            : null;
        if (AccessibilityPermission.IsMacOS && !AccessibilityPermission.IsTrusted())
        {
            try { AccessibilityPermission.OpenSystemSettings(); } catch { /* ignore */ }
        }

        EdgeDrag.OfferFromEdge(paths, exitSide, follow);
    }

    private string[] CaptureOfferPaths()
    {
        if (OperatingSystem.IsWindows())
            return WindowsShellDragPaths.CaptureForOffer();
        lock (_remoteDragGate)
            return _remoteDragPaths.ToArray();
    }

    public string EdgeDropLabel
    {
        get
        {
            try
            {
                var dir = MacDropFolder.Resolve();
                var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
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
        x = y = 0;
        if (!OperatingSystem.IsMacOS()) return false;
        var pointer = new MacEdgeDragPointer(Injector);
        if (!pointer.TryRead(out var px, out var py, out _)) return false;
        var scale = 1.0;
        try
        {
            var id = CgEventNative.CGMainDisplayID();
            var bounds = CgEventNative.CGDisplayBounds(id);
            var pixels = CgEventNative.CGDisplayPixelsWide(id);
            if (bounds.Size.Width > 1)
                scale = pixels / bounds.Size.Width;
        }
        catch
        {
            scale = 1;
        }

        x = (int)Math.Round(px * scale);
        y = (int)Math.Round(py * scale);
        return true;
    }

    public event Action<string>? StatusMessage;
    public event Action<string>? LayoutSyncedFromPeer;
    public event Action<string>? BehaviorSyncedFromPeer;
    public event Action<string>? RemoteBindingSyncedFromPeer;
    public event Action<string>? SecurityKeySyncedFromPeer;

    private bool _receivingRemote;
    private readonly object _remoteDragGate = new();
    private string[] _remoteDragPaths = [];
    private readonly ConcurrentDictionary<string, RemoteKeyboardState> _injectedKeysByPeer =
        new(StringComparer.OrdinalIgnoreCase);

    private MacAppHost()
    {
        ProgramUiCompatibility.ConfigureLocalHost(ProgramHostKind.AvaloniaDesktop);
        LocalPeerIdentity.Configure(
            platform: PeerPlatform.MacOS,
            deviceClass: PeerDeviceClass.Desktop,
            caps: ProgramUiCompatibility.WithProgHost(PeerCaps.MacDesktopW1, ProgramHostKind.AvaloniaDesktop));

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
        Transfers = new FileTransferService(Settings, Connections, NullClipboardApplySink.Instance);
        Transfers.StatusMessage += PublishStatus;
        EdgeDrag = new EdgeFileDragService(Settings, Connections, Transfers, Input.MacDropFolder.Resolve);
        EdgeDrag.CaptureOfferPaths = CaptureOfferPaths;
        EdgeDrag.StatusMessage += PublishStatus;
        LayoutSync = new LayoutSyncHelper(Settings, Connections);
        LayoutSync.StatusMessage += PublishStatus;
        LayoutSync.LayoutSyncedFromPeer += peer =>
        {
            LayoutSyncedFromPeer?.Invoke(peer);
        };
        LayoutSync.KickedFromLayout += () =>
        {
            LayoutSyncedFromPeer?.Invoke(LocalPeerIdentity.MachineName);
        };
        var idleSource = new MacIdleSource();
        ScreenSaverBlock = new ScreenSaverBlockService(
            Settings, Connections, MacIdleInhibit.SetMode, () => MacLockScreenSession.IsLocked, idleSource);
        ActivityBeacon = new ActivityBeaconService(Connections, idleSource, () => MacLockScreenSession.IsLocked);
        BehaviorSync = new BehaviorSyncHelper(Settings, Connections);
        BehaviorSync.StatusMessage += PublishStatus;
        BehaviorSync.BehaviorSyncedFromPeer += peer =>
        {
            ScreenSaverBlock.Refresh();
            _ = Task.Run(() =>
            {
                try { MacLockScreenInputHost.Apply(Settings.LockScreenInputHelper); }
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
            GetLocalDisplayInfo = () => FlyScreen.Mac.ScreenExtend.MacDisplays.ReadPrimaryPayload()
        };
        Injector = new MacInputInjector();
        Capture = new MacInputCapture();
        ScreenExtend = new ScreenExtendService(Connections);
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
        Projection = new FlyScreen.Mac.ScreenExtend.MacProjectionHost(ScreenExtend, Injector);
        _projectionAudio = new ProjectionAudioBridge(ScreenExtend, new MacProjectionAudio());
        EdgeDrag.RejectPeer = peer => ScreenExtend.IsExcludedFromEdgeCross(peer);
        if (OperatingSystem.IsWindows())
        {
            WindowsEdge = new WindowsEdgeInputRouter(Settings, Connections)
            {
                EdgeFileDrag = EdgeDrag,
                EasyMouseEnabled = Settings.EasyMouse,
                IsEdgeCrossExcluded = peer => ScreenExtend.IsExcludedFromEdgeCross(peer),
                ShouldPauseEasyMouseForExtend = () => ScreenExtend.ShouldPauseLocalEasyMouse
            };
            EdgeDrag.DismissSourceDrag = WindowsEdge.DismissOsDrag;
        }
        ScreenExtend.StatusMessage += PublishStatus;
        ScreenExtend.ShouldAcceptOffer = (_, _) => true;
        ScreenExtend.OnHostRequestAsync = HandleRemoteHostRequestAsync;
        ScreenExtend.OnApplySettingsAsync = HandleProjectionSettingsUpdateAsync;
        ScreenExtend.FeatureRequestReceived += OnProjectionFeatureRequest;
        HostPrivacy.ShowOverlay = MacPrivacyHostShield.Show;
        HostPrivacy.HideOverlay = MacPrivacyHostShield.Hide;
        HostPrivacy.LockWorkstation = () =>
        {
            try { MacScreenLock.TryLock(turnOffDisplay: false); }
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
        Connections.MessageReceived += (peer, msg) => BrowserGateway.HandlePeerMessage(peer, msg);
        ScreenExtend.GetSinkDisplayInfo = () =>
        {
            var d = DisplayInfo.GetLocalDisplayInfo?.Invoke();
            return d == null ? (1920, 1080, 100) : (d.Width, d.Height, d.ScalePercent);
        };

        Connections.StatusMessage += PublishStatus;
        Connections.MessageReceived += OnPeerMessage;
        Connections.PeerLinkChanged += OnPeerLinkChangedForKeys;
        Capture.StatusChanged += PublishStatus;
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

        MacLockScreenInputHost.BindInjector(Injector);
        MacLockScreenInputHost.ConnectionsBroadcastPeerInfo = () => Connections.BroadcastLocalPeerInfoAsync();
        MacLockScreenInputHost.InitializeFromSettings(Settings.LockScreenInputHelper);
        MacLockScreenSession.EnsureStarted();
        MacLockScreenSession.Changed -= OnLocalScreenLockChanged;
        MacLockScreenSession.Changed += OnLocalScreenLockChanged;
        ScreenLockStateBroadcaster.Broadcast(Connections, MacLockScreenSession.IsLocked);
        ScreenSaverBlock.Refresh();

        RefreshCapsForPermission();
        // 钩子必须装在带消息泵的 UI 线程上，且要在 ConfigureAwait(false) 之前。
        if (WindowsEdge != null)
        {
            var ok = WindowsEdge.Start();
            PublishStatus(ok
                ? "穿屏钩子已安装。"
                : "穿屏钩子安装失败，边缘切换不可用。");
        }

        await Connections.StartAsync().ConfigureAwait(false);
        PublishStatus(AccessibilityPermission.IsTrusted()
            ? FlyScreen.Helpers.Localization.Loc.T("Status.NetworkStartedMacOk")
            : FlyScreen.Helpers.Localization.Loc.T("Status.NetworkStartedMacNoA11y"));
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

    public void RefreshCapsForPermission()
    {
        var caps = PeerCaps.MacDesktopW1.ToList();
        // Windows 上用本机钩子穿屏，不能因为没有 macOS 辅助功能授权就把 EdgeMouse 拿掉。
        if (!OperatingSystem.IsWindows() && !AccessibilityPermission.IsTrusted())
        {
            caps.Remove(PeerCaps.InjectInput);
            caps.Remove(PeerCaps.CaptureInput);
            caps.Remove(PeerCaps.EdgeMouse);
        }

        LocalPeerIdentity.Configure(
            caps: ProgramUiCompatibility.WithProgHost(caps, ProgramHostKind.AvaloniaDesktop));
    }

    private void OnPeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.MouseMove:
            {
                var p = MessageCodec.DecodeJson<MouseMovePayload>(msg.Payload);
                if (p == null) return;
                // 锁屏助手：跳过被控门闩，直接 CGEvent（锁屏壁纸/部分密码框）
                if (TryInjectViaLockHelper(p))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (p.Relative)
                {
                    var dx = p.Dx;
                    var dy = p.Dy;
                    if (WindowsEdge != null)
                        RemoteInjectPump.PostRelativeMove(dx, dy, WindowsEdge.MoveRelative);
                    else
                        RemoteInjectPump.PostRelativeMove(dx, dy, Injector.MoveRelative);
                }
                else
                {
                    var nx = p.Nx;
                    var ny = p.Ny;
                    if (WindowsEdge != null)
                        RemoteInjectPump.PostAbsoluteMove(() => WindowsEdge.MoveAbsoluteNormalized(nx, ny));
                    else
                        RemoteInjectPump.PostAbsoluteMove(() => Injector.MoveAbsoluteNormalized(nx, ny));
                }
                break;
            }
            case MessageType.MouseButton:
            {
                var p = MessageCodec.DecodeJson<MouseButtonPayload>(msg.Payload);
                if (p == null) return;
                if (MacLockScreenInputBridge.HelperEnabled && MacLockScreenSession.IsLocked
                    && MacLockScreenInputBridge.TryMouseButton(p.Button, p.Down))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (WindowsEdge != null)
                    RemoteInjectPump.PostOrdered(() => WindowsEdge.MouseButton(p));
                else
                    RemoteInjectPump.PostOrdered(() => Injector.MouseButton(p));
                break;
            }
            case MessageType.MouseWheel:
            {
                var p = MessageCodec.DecodeJson<MouseWheelPayload>(msg.Payload);
                if (p == null) return;
                if (MacLockScreenInputBridge.HelperEnabled && MacLockScreenSession.IsLocked
                    && MacLockScreenInputBridge.TryMouseWheel(p.Delta, p.Horizontal))
                    break;
                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (WindowsEdge != null)
                    RemoteInjectPump.PostOrdered(() => WindowsEdge.MouseWheel(p));
                else
                    RemoteInjectPump.PostOrdered(() => Injector.MouseWheel(p));
                break;
            }
            case MessageType.KeyEvent:
            {
                var p = MessageCodec.DecodeJson<KeyEventPayload>(msg.Payload);
                if (p == null) return;
                if (MacLockScreenInputBridge.HelperEnabled && MacLockScreenSession.IsLocked)
                {
                    if (!string.IsNullOrEmpty(p.Text)
                        ? MacLockScreenInputBridge.TryInsertText(p.Text)
                        : MacLockScreenInputBridge.TryKey(p.VirtualKey, p.Down, p.Extended))
                        break;
                }

                if (!p.Down && string.IsNullOrEmpty(p.Text))
                {
                    ObserveInjectedKey(peer, p);
                    if (WindowsEdge != null)
                        RemoteInjectPump.PostOrdered(() => WindowsEdge.Key(p));
                    else
                        RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                    break;
                }

                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (!string.IsNullOrEmpty(p.Text))
                {
                    if (WindowsEdge != null)
                        RemoteInjectPump.PostOrdered(() => WindowsEdge.Key(p));
                    else
                        RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                }
                else
                {
                    ObserveInjectedKey(peer, p);
                    if (WindowsEdge != null)
                        RemoteInjectPump.PostOrdered(() => WindowsEdge.Key(p));
                    else
                        RemoteInjectPump.PostOrdered(() => Injector.Key(p));
                }
                break;
            }
            case MessageType.SwitchFocus:
            {
                var p = MessageCodec.DecodeJson<SwitchFocusPayload>(msg.Payload);
                if (p == null) return;
                if (!IsLocalTarget(p.TargetMachine)) return;
                if (WindowsEdge != null)
                    WindowsEdge.BeginReceivingRemoteControl(p.EntryX, p.EntryY);
                else
                {
                    _receivingRemote = true;
                    var entryX = p.EntryX;
                    var entryY = p.EntryY;
                    RemoteInjectPump.PostAbsoluteMove(() => Injector.MoveAbsoluteNormalized(entryX, entryY));
                }
                break;
            }
            case MessageType.CursorOwner:
            {
                var p = MessageCodec.DecodeJson<CursorOwnerPayload>(msg.Payload);
                if (p == null) return;
                if (WindowsEdge != null)
                    WindowsEdge.OnCursorOwnerChanged(p.OwnerMachine);
                else
                    _receivingRemote = IsLocalTarget(p.OwnerMachine);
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

                MacScreenLock.TryLock(turnOff);
                break;
            }
            case MessageType.UnlockScreen:
            {
                var p = MessageCodec.DecodeJson<UnlockScreenPayload>(msg.Payload);
                if (p == null || string.IsNullOrEmpty(p.Password)) break;
                var password = p.Password;
                _ = Task.Run(() => MacScreenUnlock.TryUnlock(password));
                break;
            }
            case MessageType.ShutdownComputer:
                MacScreenShutdown.TryShutdown();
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
        if (!MacLockScreenInputBridge.HelperEnabled || !MacLockScreenSession.IsLocked)
            return false;
        return p.Relative
            ? MacLockScreenInputBridge.TryMoveRelative(p.Dx, p.Dy)
            : MacLockScreenInputBridge.TryMoveAbsoluteNormalized(p.Nx, p.Ny);
    }

    /// <summary>
    /// 与 Win/MAUI/Linux 对齐：EdgeMouse 靠 SwitchFocus；AbsPointer 可自动进入被控。
    /// </summary>
    private bool EnsureAcceptsRemoteInput(string peer)
    {
        if (WindowsEdge != null)
        {
            if (WindowsEdge.IsReceivingRemoteControl) return true;
            if (WindowsEdge.IsControllingRemote) return false;
            if (!Connections.PeerSupports(peer, PeerCaps.AbsPointer)) return false;
            WindowsEdge.BeginReceivingRemoteControl(0.5, 0.5);
            return WindowsEdge.IsReceivingRemoteControl;
        }

        if (_receivingRemote) return true;
        if (!Connections.PeerSupports(peer, PeerCaps.AbsPointer)) return false;
        _receivingRemote = true;
        return true;
    }

    private void OnPeerLinkChangedForKeys(string peer, bool outbound, bool inbound)
    {
        if (outbound || inbound) return;
        try { WindowsEdge?.OnPeerDisconnected(peer); } catch { /* ignore */ }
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
        {
            var payload = new KeyEventPayload { VirtualKey = vk, Down = down, Extended = ext };
            if (WindowsEdge != null) WindowsEdge.Key(payload);
            else Injector.Key(payload);
        });
    }

    private static string DesktopDirectory()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) return dir;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var desk = Path.Combine(home, "Desktop");
        return Directory.Exists(desk) ? desk : home;
    }

    private static bool IsLocalTarget(string? name)
        => LocalPeerIdentity.MatchesLocal(name);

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
        if (!AccessibilityPermission.IsMacOS)
            return (false, "非 macOS，不能作为远程投影主机");
        if (!MacScreenRecording.IsGranted())
        {
            MacScreenRecording.Request();
            return (false, "需要屏幕录制权限");
        }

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
        MacPrivacyHostShield.Appearance = PrivacyHostShieldStyles.Clamp(req.PrivacyHostShieldStyle);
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
        EdgeDrag.Dispose();
        WindowsEdge?.Dispose();
        Capture.Dispose();
        ScreenSaverBlock.Dispose();
        ActivityBeacon.Dispose();
        await Connections.DisposeAsync().ConfigureAwait(false);
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }
}
