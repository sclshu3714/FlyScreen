using System.Windows;
using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.Input;
using FlyScreen.LockInput;
using FlyScreen.Models;
using FlyScreen.ScreenExtend;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Input;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.ToolSdk;
using FlyScreen.WebGateway;

namespace FlyScreen.Services;

public sealed class AppHost : IAsyncDisposable
{
    public static AppHost Instance { get; private set; } = null!;

    public AppSettings Settings { get; }
    public ConnectionManager Connections { get; }
    public InputRouter Input { get; }
    public FileTransferService Transfers { get; }
    public EdgeFileDragService EdgeDrag { get; }
    public ClipboardMonitor Clipboard { get; }
    public ScreenExtendService ScreenExtend { get; }
    public ScreenExtendController ScreenExtendUi { get; }
    public BrowserProjectionGateway BrowserGateway { get; } = new();
    /// <summary>设备管理投影：Host 源机隐私屏保。</summary>
    public ProjectionHostPrivacy HostPrivacy { get; } = new();

    public event Action<string>? StatusMessage;

    /// <summary>最近一条状态条文案（已按状态条口径截断）。UI 订阅事件后可先回放，避免后台先起网络时事件错过订阅。</summary>
    public string LastStatus { get; private set; } = "";

    /// <summary>底部第一行平台横幅：平台 · 机型 · 机器名，与 MAUI 端两行状态条对齐。</summary>
    public string PlatformBanner { get; }

    /// <summary>投影冲突/被拒等需弹窗提示。</summary>
    public event Action<string>? ProjectionUserNotice;
    /// <summary>收到对端布局并已写入设置（UI 需刷新矩阵）。</summary>
    public event Action<string>? LayoutSyncedFromPeer;
    /// <summary>收到对端功能/行为并已写入设置（UI 需刷新选项）。</summary>
    public event Action<string>? BehaviorSyncedFromPeer;
    /// <summary>收到对端远程绑定/连接配置并已写入设置（UI 需刷新子卡与设备管理）。</summary>
    public event Action<string>? RemoteBindingSyncedFromPeer;
    /// <summary>收到对端安全密钥并已写入设置（UI 需刷新密钥框）。</summary>
    public event Action<string>? SecurityKeySyncedFromPeer;

    private BehaviorSyncHelper? _behaviorSync;
    private RemoteBindingSyncHelper? _remoteBindingSync;
    private LayoutSyncHelper? _layoutSync;
    private SecurityKeySyncHelper? _securityKeySync;
    private FlyScreen.SharedDevices.WindowsSharedDevicesProviderMedia? _sharedDevicesProviderMedia;
    private DisplayInfoService? _displayInfo;
    private ISharedDevicesRuntime? _sharedDevices;
    /// <summary>对端注入到本机仍处于 Down 的按键（断线时本地补 KeyUp）。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, RemoteKeyboardState> _injectedKeysByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    public ScreenSaverBlockService ScreenSaverBlock { get; }
    /// <summary>本机使用状态心跳（空闲时长 + 锁屏）广播，供「阻止其他机器屏保」聚合判定。</summary>
    public ActivityBeaconService ActivityBeacon { get; }
    /// <summary>网络启动幂等位：监听/UDP 发现只起一次，避免 OnLoaded 再次进入时 StopAsync 把刚起的网络重启掉。</summary>
    private int _networkStarted;
    private AppHost()
    {
        ProgramUiCompatibility.ConfigureLocalHost(ProgramHostKind.WinWpf);
        LocalPeerIdentity.Configure(
            caps: ProgramUiCompatibility.WithProgHost(PeerCaps.DesktopFull, ProgramHostKind.WinWpf));
        PlatformBanner = $"{LocalPeerIdentity.Platform} · {LocalPeerIdentity.DeviceClass} · {LocalPeerIdentity.MachineName}";
        Settings = AppSettings.Load();
        // 须在 AttachSharedDevices / Bundled 探测打日志之前，否则会按默认 zh-CN 写入
        FlyScreen.Helpers.Localization.Loc.SetCulture(Settings.UiLanguage);
        Settings.EnsureLocalMachineSlot();
        Settings.Save();
        Connections = new ConnectionManager(Settings);
        ProgramShareService.Attach(Connections);
        FlyScreen.Services.Tools.ToolService.Instance.AttachExecutableIconExtractor(
            new FlyScreen.Tools.WindowsToolExecutableIconExtractor());
        FlyScreen.Services.Tools.ToolService.Instance.AttachSharedDevices(Connections, Settings);
        TryWireSharedDevices();
        FlyScreen.Services.Tools.ToolService.Instance.Host.ModulesChanged += TryWireSharedDevices;
        FlyScreen.Services.Tools.ToolService.Instance.AttachColorSampler(new FlyScreen.Tools.WinScreenColorSampler());
        Input = new InputRouter(Settings, Connections);
        Transfers = new FileTransferService(Settings, Connections, new WindowsClipboardApplySink());
        EdgeDrag = new EdgeFileDragService(Settings, Connections, Transfers, WindowsDropFolder.Resolve);
        EdgeDrag.ConfirmConflict = ConfirmEdgeDragConflict;
        EdgeDrag.StatusMessage += PublishStatus;
        EdgeDrag.CueChanged += OnEdgeDragCue;
        Input.EdgeFileDrag = EdgeDrag;
        EdgeDrag.CaptureOfferPaths = WindowsDragPaths.CaptureForOffer;
        EdgeDrag.DismissSourceDrag = () =>
        {
            EdgeFileDragCapture.DismissLocalDrag();
            EdgeFileDragCapture.Disarm();
        };
        Clipboard = new ClipboardMonitor(Settings, Transfers);
        ScreenExtend = new ScreenExtendService(Connections);
        EdgeDrag.RejectPeer = peer => ScreenExtend.IsExcludedFromEdgeCross(peer);
        ScreenExtendUi = new ScreenExtendController(ScreenExtend, Dispatcher.CurrentDispatcher);
        HostPrivacy.ShowOverlay = PrivacyHostShieldHost.Show;
        HostPrivacy.HideOverlay = PrivacyHostShieldHost.Hide;
        HostPrivacy.LockWorkstation = () =>
        {
            try { WindowsScreenLock.TryLock(turnOffDisplay: false); }
            catch { /* ignore */ }
        };
        ScreenExtend.StatusMessage += PublishStatus;
        ScreenExtend.UserNotice += OnProjectionUserNotice;
        ScreenExtend.OnHostRequestAsync = HandleRemoteHostRequestAsync;
        ScreenExtend.OnApplySettingsAsync = HandleProjectionSettingsUpdateAsync;
        ScreenExtend.FeatureRequestReceived += OnProjectionFeatureRequest;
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
        Input.IsEdgeCrossExcluded = peer => ScreenExtend.IsExcludedFromEdgeCross(peer);
        Input.ShouldPauseEasyMouseForExtend = () => ScreenExtend.ShouldPauseLocalEasyMouse;
        ScreenExtend.SessionEnded += peer =>
        {
            try { HostPrivacy.OnHostSessionEnded(); } catch { /* ignore */ }
            try { Input.EasyMouseEnabled = Settings.EasyMouse; } catch { /* ignore */ }
            // 投影会话结束后清掉「投影中」标记，避免穿边仍指向远程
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
        // 从机收流时由 ShouldPauseEasyMouseForExtend 暂停穿边；主机仅 IsEdgeCrossExcluded 摘除 Sink。
        // 勿永久关掉 EasyMouseEnabled（否则会话异常结束时穿边会一直失效）
        Input.TryHandleLocalFilePasteHotkey = () => Clipboard.TryHandlePasteHotkey();
        Input.PrefetchRemoteFilesForLikelyPaste = () => Clipboard.PrefetchForLikelyPaste();
        var idleSource = new WindowsIdleSource();
        ScreenSaverBlock = new ScreenSaverBlockService(
            Settings, Connections, WindowsIdleInhibit.SetMode, () => LockScreenSession.IsLocked, idleSource,
            isProjectingHost: () => ScreenExtend.Role == ScreenExtendRole.Host);
        ActivityBeacon = new ActivityBeaconService(Connections, idleSource, () => LockScreenSession.IsLocked);
        _behaviorSync = new BehaviorSyncHelper(Settings, Connections);
        _behaviorSync.StatusMessage += PublishStatus;
        _behaviorSync.BehaviorSyncedFromPeer += from =>
        {
            Input.EasyMouseEnabled = Settings.EasyMouse;
            Input.RefreshEdgeCrossFromSettings();
            ScreenSaverBlock.Refresh();
            // 先 Apply 锁屏助手，再通知 UI，避免勾选仍显示旧服务状态
            _ = Task.Run(() =>
            {
                try { LockScreenInputHost.Apply(Settings.LockScreenInputHelper); }
                catch { /* ignore */ }
                try { BehaviorSyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
            });
        };
        _remoteBindingSync = new RemoteBindingSyncHelper(Settings, Connections);
        _remoteBindingSync.StatusMessage += PublishStatus;
        _remoteBindingSync.RemoteBindingSyncedFromPeer += from =>
        {
            try { RemoteBindingSyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
        };
        _layoutSync = new LayoutSyncHelper(Settings, Connections);
        _layoutSync.StatusMessage += PublishStatus;
        _layoutSync.LayoutSyncedFromPeer += from =>
        {
            // 只刷新 UI；由 MaintainLoop 补连/剪枝，避免整网重启导致状态来回闪
            RestoreCursorIfLayoutSolo();
            try { LayoutSyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
        };
        _layoutSync.KickedFromLayout += () =>
        {
            // 被踢出布局、断开前：先恢复本机光标
            Input.RestoreCursorWhenLeavingCluster();
            try { LayoutSyncedFromPeer?.Invoke(LocalPeerIdentity.MachineName); } catch { /* ignore */ }
        };
        _securityKeySync = new SecurityKeySyncHelper(Settings, Connections, Connections.Discovery);
        _securityKeySync.StatusMessage += PublishStatus;
        _securityKeySync.SecurityKeyAppliedFromPeer += (from, _key) =>
        {
            try { SecurityKeySyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
            _ = RestartNetworkingAsync();
        };
        _displayInfo = new DisplayInfoService(Connections)
        {
            GetLocalDisplayInfo = () => FlyScreen.ScreenExtend.DisplayModeHelper.ToDisplayInfoPayload()
        };

        Connections.StatusMessage += PublishStatus;
        Transfers.StatusMessage += PublishStatus;
        Connections.MessageReceived += OnPeerMessage;
        Connections.MessageReceived += (peer, msg) => BrowserGateway.HandlePeerMessage(peer, msg);
        Connections.PeerLinkChanged += OnPeerLinkChangedForKeys;

        // 鼠标回到本机：文件挂占位启用粘贴（粘贴时再传）；内联仍后台拉取
        Input.ControlTargetChanged += peer =>
        {
            if (peer == null)
                Clipboard.ArmRemoteClipboardForPaste();
        };

        // 文件：仅焦点在本机时挂虚拟占位（避免抢对端操作时的剪贴板）
        Transfers.RemoteFilesAnnounced += () =>
        {
            if (Input.IsFocusOnLocalMachine)
                Clipboard.ArmRemoteClipboardForPaste();
        };
        // 内联（文本/截图）：宣告后立即拉取写入，避免穿边后再拉与粘贴竞态
        Transfers.RemoteInlineAnnounced += () => Clipboard.PrefetchRemoteInline();
    }

    /// <summary>共享设备可为未安装；安装/卸载后经 ModulesChanged 再挂接硬件。</summary>
    private void TryWireSharedDevices()
    {
        var sd = FlyScreen.Services.Tools.ToolService.Instance.GetToolService<ISharedDevicesRuntime>();
        if (sd == null)
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
            WinSharedDevicesCamera.Unregister();
            try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
            _sharedDevicesProviderMedia = null;
            _sharedDevices = null;
            return;
        }

        if (!ReferenceEquals(sd, _sharedDevices))
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
            WinSharedDevicesCamera.Unregister();
            _sharedDevices = sd;
            sd.StatusMessage += PublishStatus;
        }

        // 同实例也重新挂硬件：卸载再装后 ALC 新服务必须再 Attach
        sd.AttachHardware(new FlyScreen.SharedDevices.WindowsSharedDevicesHardware());
        sd.AttachAudioEngine(new FlyScreen.ScreenExtend.WindowsProjectionAudio("共享扬声器"));
        WinSharedDevicesCamera.Register();
        try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
        _sharedDevicesProviderMedia = new FlyScreen.SharedDevices.WindowsSharedDevicesProviderMedia(sd);
    }

    private static Task<EdgeDragConflictAction> ConfirmEdgeDragConflict(EdgeDragConflictRequest request)
        => EdgeDragConflictPrompt.AskAsync(request);

    private void OnEdgeDragCue(EdgeDragCue? cue)
    {
        if (cue == null || cue.Count <= 0)
            EdgeFileDragCue.Hide();
        else
            EdgeFileDragCue.Show(cue.Count, cue.Names, WindowsDropFolder.Resolve);
    }

    private Action<string> ReportProjectionStatus(IProgress<string>? progress)
        => message =>
        {
            PublishStatus(message);
            progress?.Report(message);
        };

    private void PublishStatus(string message)
    {
        AppLog.RecordStatus(message);
        var text = AppLog.ForStatusBar(message);
        LastStatus = text;
        if (!Settings.ShowStatusMessages) return;
        StatusMessage?.Invoke(text);
    }

    private void OnProjectionUserNotice(string message)
    {
        PublishStatus(message);
        try { ProjectionUserNotice?.Invoke(message); } catch { /* ignore */ }
    }

    public static AppHost EnsureCreated()
    {
        Instance ??= new AppHost();
        return Instance;
    }

    /// <summary>
    /// 仅起纯网络（防火墙规则 + TCP 监听 + UDP 发现），不依赖窗口/UI 线程。
    /// 由 OnStartup 后台调用，保证登录前（预登录实例）网络已起来；幂等，重复调用不重启网络。
    /// </summary>
    public async Task StartNetworkAsync()
    {
        if (System.Threading.Interlocked.Exchange(ref _networkStarted, 1) == 1)
            return;

        // 尽早登记崩溃兜底 arm（不依赖 UI 就绪），并清掉上一班次脱管标记
        try { LockScreenInputHost.ArmAppWatchBestEffort(); } catch { /* ignore */ }

        await EnsureWindowsFirewallAsync().ConfigureAwait(false);
        await Connections.StartAsync().ConfigureAwait(false);
        PublishStatus(FlyScreen.Helpers.Localization.Loc.T(
            "Status.Listening", $"{Connections.BindIp}:{Settings.TcpPort}"));
    }

    public async Task StartAsync()
    {
        // 网络可能已在 OnStartup 后台先起；这里确保起来即可，不重复 Stop+Start。
        await StartNetworkAsync().ConfigureAwait(false);

        // 上次扩展投影异常退出：补 /internal 收拢仅电脑屏幕
        try
        {
            await FlyScreen.ScreenExtend.DisplayTopologyGuard.TryRecoverOrphanedExtendAsync()
                .ConfigureAwait(false);
        }
        catch { /* ignore */ }

        LockScreenInputHost.ConnectionsBroadcastPeerInfo = () => Connections.BroadcastLocalPeerInfoAsync();
        LockScreenInputHost.InitializeFromSettings(Settings.LockScreenInputHelper);
        LockScreenSession.EnsureStarted();
        LockScreenSession.Changed -= OnLocalScreenLockChanged;
        LockScreenSession.Changed += OnLocalScreenLockChanged;
        ScreenLockStateBroadcaster.Broadcast(Connections, LockScreenSession.IsLocked);
        ScreenSaverBlock.Refresh();

        // Input.Start 会拉起独立 STA 泵线程安装 LL 钩子；仍从 UI 线程调用，避免启动序错乱。
        // 钩子不再挂在 WPF UI 线程上，避免 UI 忙碌时被系统静默卸钩、拖文件穿不过去。
        var easy = Settings.EasyMouse;
        var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        await dispatcher.InvokeAsync(() =>
        {
            Input.EasyMouseEnabled = easy;
            Input.Start();
        }).Task.ConfigureAwait(false);
    }

    /// <summary>强制整网重启（Stop+Start）。仅端口/网卡/密钥等监听参数变更时使用。</summary>
    public async Task RestartNetworkingAsync()
    {
        Settings.Save();
        await EnsureWindowsFirewallAsync().ConfigureAwait(false);
        await Connections.StartAsync().ConfigureAwait(false);
    }

    private async Task EnsureWindowsFirewallAsync()
    {
        try
        {
            var (_, msg) = await new ConnectionDiagnostics(this).EnsureListenRulesAsync().ConfigureAwait(false);
            PublishStatus(msg);
        }
        catch (Exception ex)
        {
            PublishStatus(FlyScreen.Helpers.Localization.Loc.T("Status.FirewallConfigFail", ex.Message));
        }
    }

    /// <summary>
    /// 应用设置后的网络侧：默认保持现有连接，只剪枝并补连；
    /// 仅当 TCP/UDP 端口、网卡/绑定 IP、安全密钥变化时才整网重启。
    /// </summary>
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

    /// <summary>
    /// 开始投影：按所选本机屏采集推流。不驱动 Win+P；
    /// 仅当采集源为「新建虚拟屏」时才创建 VDD，停止时再收拢。
    /// </summary>
    public async Task<ProjectionStartResult> StartProjectionAsync(
        ProjectionTarget? target,
        DisplayProjectionMode mode,
        ProjectionDisplayChoice? display = null,
        bool audioSync = false,
        bool remoteControl = false,
        IProgress<string>? progress = null)
    {
        mode = DisplayProjectionModeInfo.ClampForPicker((int)mode);
        progress?.Report("① 校验投影目标…");
        if (target == null)
            return ProjectionStartResult.Fail("请选择目标");

        string peer;
        var browser = target.Kind == ProjectionTargetKind.Browser;
        if (browser)
        {
            peer = BrowserProjectionHub.PeerName;
            if (string.IsNullOrWhiteSpace(Settings.SecurityKey))
                return ProjectionStartResult.Fail("请先设置安全密码，浏览器观看必须输入安全密码");
        }
        else if (target.Kind == ProjectionTargetKind.Peer)
        {
            peer = target.Id.Trim();
            if (string.IsNullOrEmpty(peer))
                return ProjectionStartResult.Fail("请选择目标电脑");
            if (!Connections.IsPeerReachable(peer)
                && !Connections.GetPeerStatus(peer).Bidirectional)
                return ProjectionStartResult.Fail($"「{peer}」未连接，无法投影");
            // 本机作 Host：已连通且可作 Sink 即可（含信令/远程直连）；勿再挡 IsLayoutIneligiblePeer
            if (!ScreenExtendTargets.IsEligiblePeer(Connections, peer))
                return ProjectionStartResult.Fail($"「{peer}」不是可投影的电脑/大屏");
            Settings.ScreenExtendPeer = peer;
        }
        else
        {
            // 真副屏：采集该屏；接收端取最近一台双向电脑
            peer = (Settings.ScreenExtendPeer ?? "").Trim();
            if (string.IsNullOrEmpty(peer) || !Connections.GetPeerStatus(peer).Bidirectional)
            {
                peer = ScreenExtendTargets.ListEligible(Connections).FirstOrDefault() ?? "";
            }

            if (string.IsNullOrEmpty(peer))
                return ProjectionStartResult.Fail("已选本机副屏，但仍需至少一台双向已连接电脑作为接收端");
        }

        var sameHostPeer = ScreenExtend.Role == ScreenExtendRole.Host
            && (browser
                ? ScreenExtend.IsBrowserHost
                : string.Equals(ScreenExtend.Peer, peer, StringComparison.OrdinalIgnoreCase));
        if (browser && ScreenExtend.Role == ScreenExtendRole.Host && !ScreenExtend.IsBrowserHost)
            sameHostPeer = true;
        if (ScreenExtend.IsActive && !sameHostPeer)
        {
            return ProjectionStartResult.Fail(
                ScreenExtendConflict.DescribeLocalBusy(ScreenExtend.Role, ScreenExtend.Peer));
        }

        var choice = ResolveDisplayChoice(mode, display, peer);
        // 扩展：HostPrimary 只表示分辨率模板；纠正语义避免与采集屏混淆
        if (mode == DisplayProjectionMode.Extend
            && choice.Source == ProjectionDisplaySource.HostPrimary)
            choice.Source = ProjectionDisplaySource.TargetPeer;
        // 扩展强制虚拟新建；复制不得带 virtual-new（旧记忆钳制）
        choice.CaptureMonitorKey = ProjectionCaptureMonitor.ClampForMode(
            mode, choice.CaptureMonitorKey);

        Settings.ScreenExtendProjectionMode = (int)mode;
        ProjectionDisplayPresets.WriteRemembered(Settings, choice, audioSync, remoteControl);
        Settings.Save();
        ScreenExtendUi.SetProjectionMode(mode);
        ScreenExtendUi.SetDisplayChoice(choice);
        ScreenExtend.SetHostDisplayState(
            choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);

        var needsVirtual = ProjectionCaptureMonitor.NeedsVirtualDisplay(choice.CaptureMonitorKey);
        if (needsVirtual)
            FlyScreen.ScreenExtend.DisplayTopologyGuard.CaptureIfEmpty();

        if (needsVirtual)
        {
            progress?.Report("② 检查虚拟屏环境（驱动/控制台）…");
            var (ready, detail) = await FlyScreen.ScreenExtend.MttVddEnvironment.CheckExtendReadyAsync()
                .ConfigureAwait(false);
            if (!ready)
                return ProjectionStartResult.NeedRepair(detail);

            progress?.Report("③ 创建虚拟显示通道…");
            var layoutSide = target.Kind == ProjectionTargetKind.Peer
                ? LayoutPeerDirection.Resolve(
                    Settings.MachineSlots,
                    Settings.TwoRow,
                    LocalPeerIdentity.MachineName,
                    peer,
                    Environment.MachineName)
                : LayoutEdgeSide.Unknown;
            var (dispOk, dispInfo) = await ScreenExtendUi.EnsureHostDisplayAsync(layoutSide: layoutSide)
                .ConfigureAwait(false);
            if (!dispOk)
            {
                var canRepair = FlyScreen.ScreenExtend.MttVddEnvironment.IsProductInstalled()
                    || FlyScreen.ScreenExtend.MttVddInstaller.HasAnyControlExecutable();
                return canRepair
                    ? ProjectionStartResult.NeedRepair(dispInfo ?? "无法创建虚拟屏")
                    : ProjectionStartResult.Fail(dispInfo ?? "无法创建虚拟屏");
            }
            PublishStatus($"投影：虚拟屏已就绪 {dispInfo}"
                          + (layoutSide == LayoutEdgeSide.Unknown
                              ? ""
                              : $"，方位={layoutSide}"));
        }
        else
        {
            progress?.Report("② 绑定采集显示器…");
            var (bindOk, bindInfo) = await ScreenExtendUi.EnsureHostDisplayAsync().ConfigureAwait(false);
            if (!bindOk)
                return ProjectionStartResult.Fail(bindInfo ?? "无法绑定采集显示器");
            PublishStatus($"投影：采集 {bindInfo} → {peer}");
        }

        if (browser && ScreenExtend.Role == ScreenExtendRole.Host)
        {
            var (bok, berr) = ScreenExtend.StartBrowserHost(
                choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl, securityKey: Settings.SecurityKey);
            if (!bok)
                return ProjectionStartResult.Fail(berr ?? "发起浏览器投影失败");
            try
            {
                await ConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(
                    FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(Settings)).ConfigureAwait(false);
                await BrowserGateway.StartHostAsync(ScreenExtend, Connections, Settings, ReportProjectionStatus(progress))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return ProjectionStartResult.Fail("无法开启浏览器投影：" + ex.Message);
            }
            progress?.Report("⑤ 投影已开始");
            return ProjectionStartResult.BrowserSuccess(Settings);
        }

        if (sameHostPeer
            && ScreenExtend.AudioSync == audioSync
            && ScreenExtend.RemoteControl == remoteControl)
        {
            // 模式/分辨率已更新：重拉采集，避免复制↔扩展切换后仍抓旧目标
            try { ScreenExtend.NotifyHostSessionReady(); } catch { /* ignore */ }
            progress?.Report("⑤ 投影已开始");
            PublishStatus($"投影：已更新为「{DisplayProjectionModeInfo.Label(mode)}」→ {peer}");
            return ProjectionStartResult.Success();
        }

        if (ScreenExtend.IsActive)
        {
            if (!sameHostPeer)
            {
                return ProjectionStartResult.Fail(
                    ScreenExtendConflict.DescribeLocalBusy(ScreenExtend.Role, ScreenExtend.Peer));
            }

            await ScreenExtend.StopAsync("retarget").ConfigureAwait(false);
        }

        progress?.Report(browser ? "④ 开启浏览器投影…" : "④ 向目标发起投影会话…");
        if (browser)
        {
            var (bok, berr) = ScreenExtend.StartBrowserHost(
                choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl, securityKey: Settings.SecurityKey);
            if (!bok)
                return ProjectionStartResult.Fail(berr ?? "发起浏览器投影失败");
            try
            {
                await ConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(
                    FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(Settings)).ConfigureAwait(false);
                await BrowserGateway.StartHostAsync(ScreenExtend, Connections, Settings, ReportProjectionStatus(progress))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return ProjectionStartResult.Fail("无法开启浏览器投影：" + ex.Message);
            }
            progress?.Report("⑤ 投影已开始");
            return ProjectionStartResult.BrowserSuccess(Settings);
        }

        var (ok, err) = await ScreenExtend.StartHostAsync(
                peer, choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl)
            .ConfigureAwait(false);
        if (!ok)
            return ProjectionStartResult.Fail(err ?? "发起投影失败");

        progress?.Report("⑤ 投影已开始");
        PublishStatus(
            $"投影：已向 {peer} 发起（{DisplayProjectionModeInfo.Label(mode)} · {choice.ResolutionLabel} @{choice.ScaleLabel}"
            + (audioSync ? " · 声音同步" : "")
            + (remoteControl ? " · 远程控制" : "")
            + "）");
        return ProjectionStartResult.Success();
    }

    private ProjectionDisplayChoice ResolveDisplayChoice(
        DisplayProjectionMode mode,
        ProjectionDisplayChoice? display,
        string peer)
    {
        var rememberedMonitor = (Settings.ScreenExtendCaptureMonitor ?? "").Trim();
        if (display != null && display.Width > 0 && display.Height > 0)
        {
            display.ScalePercent = ProjectionDisplayPresets.ClampScale(
                display.ScalePercent > 0 ? display.ScalePercent : 100);
            if (string.IsNullOrWhiteSpace(display.CaptureMonitorKey))
                display.CaptureMonitorKey = rememberedMonitor;
            return display;
        }

        if (mode == DisplayProjectionMode.Clone)
        {
            var local = GetLocalDisplayInfo();
            return new ProjectionDisplayChoice
            {
                Source = ProjectionDisplaySource.HostPrimary,
                Width = local.Width,
                Height = local.Height,
                ScalePercent = local.ScalePercent,
                RefreshHz = local.RefreshHz,
                CaptureMonitorKey = string.IsNullOrEmpty(rememberedMonitor)
                    ? ProjectionCaptureMonitor.Primary
                    : rememberedMonitor
            };
        }

        // 扩展：尽量用已缓存设置或本机主屏作占位；Accept 后可按 TargetPeer 再精调
        if (Settings.ScreenExtendWidth > 0 && Settings.ScreenExtendHeight > 0
            && Settings.ScreenExtendDisplaySource == (int)ProjectionDisplaySource.Custom)
        {
            return new ProjectionDisplayChoice
            {
                Source = ProjectionDisplaySource.Custom,
                Width = Settings.ScreenExtendWidth,
                Height = Settings.ScreenExtendHeight,
                ScalePercent = ProjectionDisplayPresets.ClampScale(
                    Settings.ScreenExtendScalePercent > 0 ? Settings.ScreenExtendScalePercent : 100),
                CaptureMonitorKey = rememberedMonitor
            };
        }

        var primary = GetLocalDisplayInfo();
        return new ProjectionDisplayChoice
        {
            Source = ProjectionDisplaySource.TargetPeer,
            Width = primary.Width,
            Height = primary.Height,
            ScalePercent = primary.ScalePercent,
            CaptureMonitorKey = rememberedMonitor,
            RefreshHz = primary.RefreshHz
        };
    }

    public async Task StopProjectionAsync()
    {
        // 纯中继时 Role/Peer 为空，IsActive=false；仍须 TearDownRelay 通知投影端停推
        if (ScreenExtend.IsActive || ScreenExtend.IsRelaying)
            await ScreenExtend.StopAsync("stopped").ConfigureAwait(false);
        await BrowserGateway.StopHostAsync().ConfigureAwait(false);
        // ReleaseHostDisplay 内：释放 VDD → /internal 收回窗口 → 恢复主屏快照
        await ScreenExtendUi.ReleaseHostDisplayAsync().ConfigureAwait(false);
        PublishStatus("投影：已停止");
    }

    /// <summary>投影中途热更画面参数：更新采集 choice 并重拉推流，不断开。</summary>
    private Task<(bool Ok, string? Error)> HandleProjectionSettingsUpdateAsync(
        ScreenExtendSettingsUpdatePayload update, CancellationToken ct)
    {
        try
        {
            var choice = ScreenExtendUi.DisplayChoice.Clone();
            ProjectionSettingsHotUpdate.ApplyToChoice(choice, update);
            ScreenExtendUi.SetDisplayChoice(choice);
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

    /// <summary>主窗消息中心：同意/拒绝投影功能申请。</summary>
    public Task<(bool Ok, string? Error)> RespondProjectionFeatureAsync(
        AppMessageItem item, bool accepted, string? reason = null)
    {
        if (item.Kind != AppMessageKind.ProjectionFeatureRequest
            || string.IsNullOrWhiteSpace(item.Peer)
            || string.IsNullOrWhiteSpace(item.RequestId))
            return Task.FromResult<(bool, string?)>((false, "无效申请"));

        return ScreenExtend.RespondFeatureAsync(
            item.Peer!,
            item.RequestId!,
            item.SessionId ?? "",
            item.Feature,
            accepted,
            reason);
    }

    /// <summary>
    /// 远程影子投影：对端请本机作为 Host 向 Sink 推流。
    /// 仅采集主屏 JPEG，不改本机 DisplaySwitch（避免把「远程电脑」桌面切成复制模式）。
    /// </summary>
    private async Task<(bool Ok, string? Error)> HandleRemoteHostRequestAsync(
        string fromPeer,
        ScreenExtendHostRequestPayload req,
        CancellationToken ct)
    {
        var sink = string.IsNullOrWhiteSpace(req.SinkPeer) ? fromPeer : req.SinkPeer.Trim();
        var (mediaPeer, finalSink, routeErr) = await ProjectionHostRequestMedia.ResolveAsync(
            Connections, sink, req.RelayPeer, ct).ConfigureAwait(false);
        if (routeErr != null)
            return (false, routeErr);
        var sinkIsLocal = string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);

        var local = GetLocalDisplayInfo();
        var choice = new ProjectionDisplayChoice
        {
            Source = ProjectionDisplaySource.HostPrimary,
            Width = req.PreferredWidth > 0 ? req.PreferredWidth : local.Width,
            Height = req.PreferredHeight > 0 ? req.PreferredHeight : local.Height,
            ScalePercent = local.ScalePercent > 0 ? local.ScalePercent : 100,
            RefreshHz = local.RefreshHz > 0 ? local.RefreshHz : 60,
            Fps = req.Fps > 0 ? req.Fps : ProjectionDisplayPresets.DefaultFps,
            // 0=原画，禁止再落回「标准」
            JpegQuality = ProjectionDisplayPresets.ClampJpegQuality(req.JpegQuality),
            CropBlackBars = req.CropBlackBars
        };
        ScreenExtendUi.SetProjectionMode(DisplayProjectionMode.Clone);
        ScreenExtendUi.SetDisplayChoice(choice);
        ScreenExtend.SetHostDisplayState(
            choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);
        PrivacyHostShieldHost.Appearance = PrivacyHostShieldStyles.Clamp(req.PrivacyHostShieldStyle);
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
            ScreenExtendUi.SetProjectionMode(DisplayProjectionMode.Clone);
            ScreenExtendUi.SetDisplayChoice(choice);
            ScreenExtend.SetHostDisplayState(
                choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);
            try { ScreenExtend.NotifyHostSessionReady(); } catch { /* ignore */ }
            return (true, null);
        }

        // 勿 waitForAccept：回执需尽快返回；Accept/推流在消息循环异步完成，否则易超时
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
        if (ok)
            PublishStatus(finalSink == null
                ? $"投影：复制主屏 → {mediaPeer}（应 {fromPeer} 请求）"
                : $"投影：复制主屏 → {finalSink} 经 {mediaPeer}（应 {fromPeer} 请求）");
        else
        {
            HostPrivacy.CancelRequest();
            if (!sinkIsLocal)
            {
                try { await Connections.ReleaseAdHocPeerAsync(sink).ConfigureAwait(false); } catch { /* ignore */ }
                if (finalSink != null)
                    try { await Connections.ReleaseAdHocPeerAsync(mediaPeer).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
        return (ok, err);
    }

    public async Task<(bool Ok, string Message)> RepairProjectionEnvironmentAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        // 全局会话：弹窗关闭不中断；重复调用附着同一任务
        var result = await FlyScreen.ScreenExtend.MttVddRepairSession
            .RunOrAttachAsync(progress, ct).ConfigureAwait(false);
        SyncMttInstallFlag();
        return result;
    }

    public bool IsProjectionEnvironmentRepairing
        => FlyScreen.ScreenExtend.MttVddRepairSession.IsRunning;

    public string ProjectionEnvironmentRepairStatus
        => FlyScreen.ScreenExtend.MttVddRepairSession.Status;

    public async Task<(bool Ok, string Message)> UninstallProjectionEnvironmentAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (ScreenExtend.IsActive)
            await StopProjectionAsync().ConfigureAwait(false);
        var result = await FlyScreen.ScreenExtend.MttVddInstaller.TryUninstallAsync(progress, ct)
            .ConfigureAwait(false);
        SyncMttInstallFlag();
        return result;
    }

    public bool IsMttInstalledByApp
    {
        get
        {
            SyncMttInstallFlag();
            return FlyScreen.ScreenExtend.MttVddInstallRecord.IsInstalledByApp;
        }
    }

    private void SyncMttInstallFlag()
    {
        var byApp = FlyScreen.ScreenExtend.MttVddInstallRecord.IsInstalledByApp;
        if (Settings.MttVddInstalledByApp == byApp) return;
        Settings.MttVddInstalledByApp = byApp;
        Settings.Save();
    }

    private void OnPeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.MouseMove:
            {
                // EdgeMouse 须 SwitchFocus；AbsPointer（手机触控板）可自动进入被控
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseMovePayload>(msg.Payload);
                if (p == null) return;
                // 键鼠注入优先，不在此路径做剪贴板/磁盘 I/O（避免卡鼠标）
                if (p.Relative)
                {
                    var dx = p.Dx;
                    var dy = p.Dy;
                    RemoteInjectPump.PostRelativeMove(dx, dy, InputInjector.MoveRelative);
                }
                else
                {
                    var nx = p.Nx;
                    var ny = p.Ny;
                    RemoteInjectPump.PostAbsoluteMove(() => InputInjector.MoveAbsoluteNormalized(nx, ny));
                }
                break;
            }
            case MessageType.MouseButton:
            {
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseButtonPayload>(msg.Payload);
                if (p == null) return;
                RemoteInjectPump.PostOrdered(() => InputInjector.MouseButton(p));
                break;
            }
            case MessageType.MouseWheel:
            {
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseWheelPayload>(msg.Payload);
                if (p == null) return;
                RemoteInjectPump.PostOrdered(() => InputInjector.MouseWheel(p));
                break;
            }
            case MessageType.KeyEvent:
            {
                var p = MessageCodec.DecodeJson<KeyEventPayload>(msg.Payload);
                if (p == null) return;
                // KeyUp 允许在离边/断线补发时注入，勿因未在被控而丢弃或重新 BeginReceiving
                if (!p.Down && string.IsNullOrEmpty(p.Text))
                {
                    ObserveInjectedKey(peer, p);
                    RemoteInjectPump.PostOrdered(() => InputInjector.Key(p));
                    break;
                }
                if (!EnsureAcceptsRemoteInput(peer)) return;
                if (!string.IsNullOrEmpty(p.Text))
                {
                    var text = p.Text;
                    RemoteInjectPump.PostOrdered(() => InputInjector.InsertText(text));
                }
                else
                {
                    ObserveInjectedKey(peer, p);
                    RemoteInjectPump.PostOrdered(() => InputInjector.Key(p));
                }
                break;
            }
            case MessageType.SwitchFocus:
            {
                var p = MessageCodec.DecodeJson<SwitchFocusPayload>(msg.Payload);
                if (p == null) return;
                if (IsLocalMachineName(p.TargetMachine))
                {
                    // 对端鼠标进入本机：显示光标；剪贴板占位由 ControlTargetChanged 触发
                    Input.BeginReceivingRemoteControl(p.EntryX, p.EntryY);
                }
                break;
            }
            case MessageType.CursorOwner:
            {
                var p = MessageCodec.DecodeJson<CursorOwnerPayload>(msg.Payload);
                if (p == null) return;
                Input.OnCursorOwnerChanged(p.OwnerMachine);
                break;
            }
            case MessageType.CompositionSelect:
            {
                var p = MessageCodec.DecodeJson<CompositionSelectPayload>(msg.Payload);
                Input.HandleCompositionSelect(peer, p);
                break;
            }
            case MessageType.CompositionCancel:
            {
                // 手机点空白 / 切应用 → 取消本机组字
                Input.HandleCompositionCancel(peer);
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

                WindowsScreenLock.TryLock(turnOff);
                break;
            }
            case MessageType.UnlockScreen:
            {
                var p = MessageCodec.DecodeJson<UnlockScreenPayload>(msg.Payload);
                if (p == null || string.IsNullOrEmpty(p.Password)) break;
                // 屏保退出 + 唤醒登录页含等待，勿堵消息泵
                var password = p.Password;
                _ = Task.Run(() => WindowsScreenUnlock.TryUnlock(password));
                break;
            }
            case MessageType.ShutdownComputer:
                WindowsScreenShutdown.TryShutdown();
                break;
            // LayoutSync 由 LayoutSyncHelper 处理
        }
    }

    private void OnLocalScreenLockChanged(bool locked)
    {
        ScreenLockStateBroadcaster.Broadcast(Connections, locked);
        try { ActivityBeacon.SendNow(); } catch { /* ignore */ }
        try { ScreenSaverBlock.Refresh(); } catch { /* ignore */ }
    }

    /// <summary>
    /// EdgeMouse 依赖 SwitchFocus；手机 AbsPointer 可能未发 SwitchFocus，
    /// 在本机未控远端时自动进入被控，避免触控板键鼠被静默丢弃。
    /// </summary>
    private bool EnsureAcceptsRemoteInput(string peer)
    {
        if (Input.IsReceivingRemoteControl) return true;
        if (Input.IsControllingRemote) return false;
        if (!Connections.PeerSupports(peer, PeerCaps.AbsPointer)) return false;
        Input.BeginReceivingRemoteControl(0.5, 0.5);
        return Input.IsReceivingRemoteControl;
    }

    private void OnPeerLinkChangedForKeys(string peer, bool outbound, bool inbound)
    {
        if (outbound || inbound) return;
        try { Input.OnPeerDisconnected(peer); } catch { /* ignore */ }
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
            InputInjector.Key(new KeyEventPayload
            {
                VirtualKey = vk,
                Down = down,
                Extended = ext
            });
        });
    }

    /// <summary>把布局里误写成身份键的显示名修回机器名。</summary>
    public bool RepairLayoutSlotDisplayNames()
        => _layoutSync?.RepairSlotDisplayNames() ?? false;

    /// <summary>本机修改布局后权威替换广播（移除电脑）。</summary>
    public Task BroadcastLayoutSyncAsync()
    {
        var task = _layoutSync?.BroadcastReplaceAsync() ?? Task.CompletedTask;
        RestoreCursorIfLayoutSolo();
        return task;
    }

    /// <summary>添加电脑后并集广播，对端自动合并集群（最多 4 台）。</summary>
    public Task BroadcastLayoutMergeAsync()
        => _layoutSync?.BroadcastMergeAsync() ?? Task.CompletedTask;

    /// <summary>本机修改高级「功能 / 行为」后广播给已连接对端。</summary>
    public Task BroadcastBehaviorSyncAsync()
        => _behaviorSync?.BroadcastAsync() ?? Task.CompletedTask;

    public Task BroadcastRemoteBindingSyncAsync(string? statusHint = null)
        => _remoteBindingSync?.BroadcastAsync(statusHint) ?? Task.CompletedTask;

    /// <summary>把当前安全密钥同步到布局内设备（TCP 仅布局已连接；UDP 全网卡广播 + 布局内地址单播）。</summary>
    public Task<(bool Ok, string Message)> SyncSecurityKeyAsync(CancellationToken ct = default)
        => _securityKeySync?.SyncCurrentKeyAsync(ct)
           ?? Task.FromResult((false, "安全密钥同步未初始化"));

    /// <summary>查询对端主屏分辨率/缩放（投影弹窗默认值）。</summary>
    public Task<DisplayInfoPayload?> QueryPeerDisplayAsync(string peer, CancellationToken ct = default)
        => _displayInfo?.QueryPeerAsync(peer, ct: ct) ?? Task.FromResult<DisplayInfoPayload?>(null);

    public DisplayInfoPayload GetLocalDisplayInfo()
        => FlyScreen.ScreenExtend.DisplayModeHelper.ToDisplayInfoPayload();

    /// <summary>布局仅剩本机时恢复可见光标（移除对端 / 同步后调用）。</summary>
    public void RestoreCursorIfLayoutSolo()
    {
        if (LayoutSlotMerge.IsOnlyLocal(Settings.MachineSlots, LocalPeerIdentity.MachineName))
            Input.RestoreCursorWhenLeavingCluster();
    }

    private static bool IsLocalMachineName(string? name)
        => LocalPeerIdentity.MatchesLocal(name);

    /// <summary>登录前会话宿主让位：不写主动退出，以便随后拉起用户主程序。</summary>
    public bool SkipDisarmOnDispose { get; set; }

    public async ValueTask DisposeAsync()
    {
        if (!SkipDisarmOnDispose)
        {
            try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
        }
        try { ProgramService.Instance.Runner.StopAllForShutdown(); }
        catch { /* ignore */ }
        try { await StopProjectionAsync().ConfigureAwait(false); }
        catch { /* ignore */ }

        _layoutSync?.Detach();
        _layoutSync = null;
        _behaviorSync?.Detach();
        _behaviorSync = null;
        _remoteBindingSync?.Detach();
        _remoteBindingSync = null;
        _securityKeySync?.Dispose();
        _securityKeySync = null;
        _displayInfo?.Dispose();
        _displayInfo = null;
        WinSharedDevicesCamera.Unregister();
        try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
        _sharedDevicesProviderMedia = null;
        ScreenExtendUi.Dispose();
        ScreenExtend.Dispose();
        Clipboard.Dispose();
        EdgeDrag.Dispose();
        Input.Dispose();
        ScreenSaverBlock.Dispose();
        ActivityBeacon.Dispose();
        await Connections.DisposeAsync().ConfigureAwait(false);
        Settings.Save();
    }
}
