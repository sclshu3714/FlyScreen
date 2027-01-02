using System.Collections.Concurrent;
using FlyScreen.Helpers;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Input;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.ToolSdk;
#if WINDOWS
using FlyScreen.WebGateway;
#endif
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;

namespace FlyScreen.AppMaui.Services;

/// <summary>
/// MAUI 跨平台业务宿主。Windows 兑现 DesktopFull；Android 兑现 AndroidMobile。
/// 不引用、不修改 FlyScreen.App.Windows。
/// </summary>
public sealed class MauiAppHost : IAsyncDisposable
{
    private static MauiAppHost? _instance;
    private int _started;
    private int _networkStarted;
    private IMauiPlatformServices _platform = NullMauiPlatformServices.Instance;
#if ANDROID
    private Platforms.Android.AndroidSharedDevicesProviderMedia? _sharedDevicesProviderMedia;
#elif WINDOWS
    private FlyScreen.SharedDevices.WindowsSharedDevicesProviderMedia? _sharedDevicesProviderMedia;
#endif
    private ISharedDevicesRuntime? _sharedDevices;
    private ProjectionDisplayChoice _lastProjectionChoice = new();
    private readonly ConcurrentDictionary<string, RemoteKeyboardState> _injectedKeysByPeer =
        new(StringComparer.OrdinalIgnoreCase);

    public static MauiAppHost Instance =>
        _instance ?? throw new InvalidOperationException("MauiAppHost 未创建");

    public static MauiAppHost EnsureCreated()
    {
        if (_instance != null) return _instance;
        _instance = new MauiAppHost();
        return _instance;
    }

    public AppSettings Settings { get; }
    public ConnectionManager Connections { get; }
    public LayoutSyncHelper LayoutSync { get; }
    public BehaviorSyncHelper BehaviorSync { get; }
    public RemoteBindingSyncHelper RemoteBindingSync { get; }
    public SecurityKeySyncHelper SecurityKeySync { get; }
    public DisplayInfoService DisplayInfo { get; }
    public FileTransferService Transfers { get; }
    public EdgeFileDragService EdgeDrag { get; }
    public ScreenExtendService ScreenExtend { get; }
#if WINDOWS
    public BrowserProjectionGateway BrowserGateway { get; } = new();
#endif
    /// <summary>设备管理投影：Host 源机隐私屏保（当前仅 Windows Host 生效）。</summary>
    public ProjectionHostPrivacy HostPrivacy { get; } = new();
    public ScreenSaverBlockService ScreenSaverBlock { get; }
    /// <summary>本机使用状态心跳（空闲时长 + 锁屏）广播，供「阻止其他机器屏保」聚合判定。</summary>
    public ActivityBeaconService ActivityBeacon { get; }
    public IMauiPlatformServices Platform => _platform;

    public event Action<string>? StatusMessage;

    /// <summary>最近一条状态条文案（已按状态条口径截断）。UI 订阅事件后可先回放，避免后台先起网络时事件错过订阅。</summary>
    public string LastStatus { get; private set; } = "";

    /// <summary>投影冲突/被拒等需弹窗提示。</summary>
    public event Action<string>? ProjectionUserNotice;
    public event Action<string>? LayoutSyncedFromPeer;
    public event Action<string>? BehaviorSyncedFromPeer;
    public event Action<string>? RemoteBindingSyncedFromPeer;
    public event Action<string>? SecurityKeySyncedFromPeer;

    public string PlatformBanner { get; }

    private MauiAppHost()
    {
#if ANDROID
        // 须在 Load/EnsureLocalMachineSlot 之前：否则会把 localhost 写入槽位
        LocalPeerIdentity.SetMachineNameResolver(
            Platforms.Android.AndroidDeviceIdentity.ResolveFriendlyName);
        NicService.PreferredIpv4Hint = Platforms.Android.AndroidNetworkBootstrap.TryGetWifiIpv4;
#endif
        var (platform, deviceClass, hostKind, caps) = DetectIdentity();
        ProgramUiCompatibility.ConfigureLocalHost(hostKind);
        LocalPeerIdentity.Configure(platform: platform, deviceClass: deviceClass, caps: caps);
        ProgramUiHost.Register(new MauiProgramUiHost());
        PlatformBanner = $"{platform} · {deviceClass} · {LocalPeerIdentity.MachineName}";

        Settings = AppSettings.Load();
        // 须在 AttachSharedDevices / Bundled 探测打日志之前，否则会按默认 zh-CN 写入
        FlyScreen.Helpers.Localization.Loc.SetCulture(Settings.UiLanguage);
        Settings.EnsureLocalMachineSlot();
        Settings.Save(); // 持久化 localhost → 真实设备名 迁移
        Connections = new ConnectionManager(Settings);
        ProgramShareService.Attach(Connections);
        BundledFlyToolsSeeder.EnsureAsync().GetAwaiter().GetResult();
#if WINDOWS
        FlyScreen.Services.Tools.ToolService.Instance.AttachExecutableIconExtractor(
            new FlyScreen.Tools.WindowsToolExecutableIconExtractor());
#endif
        FlyScreen.Services.Tools.ToolService.Instance.AttachSharedDevices(Connections, Settings);
        TryWireSharedDevices();
        FlyScreen.Services.Tools.ToolService.Instance.Host.ModulesChanged += TryWireSharedDevices;
#if WINDOWS
        FlyScreen.Services.Tools.ToolService.Instance.AttachColorSampler(new FlyScreen.Tools.WinScreenColorSampler());
#endif
        var sink = new MauiClipboardApplySink();
        Transfers = new FileTransferService(Settings, Connections, sink);
#if ANDROID
        Transfers.FileReceiveFinalized += Platforms.Android.AndroidReceivedFiles.OnFinalized;
#endif
        EdgeDrag = new EdgeFileDragService(Settings, Connections, Transfers, ResolveEdgeDropDirectory);
        EdgeDrag.ConfirmConflict = ConfirmEdgeDragConflict;
        EdgeDrag.StatusMessage += PublishStatus;
        ScreenExtend = new ScreenExtendService(Connections);
        EdgeDrag.RejectPeer = peer => ScreenExtend.IsExcludedFromEdgeCross(peer);
        ScreenExtend.StatusMessage += PublishStatus;
        ScreenExtend.UserNotice += OnProjectionUserNotice;
        ScreenExtend.OnHostRequestAsync = HandleRemoteHostRequestAsync;
        ScreenExtend.OnApplySettingsAsync = HandleProjectionSettingsUpdateAsync;
        ScreenExtend.FeatureRequestReceived += OnProjectionFeatureRequest;
#if WINDOWS
        HostPrivacy.ShowOverlay = FlyScreen.ScreenExtend.PrivacyHostShieldHost.Show;
        HostPrivacy.HideOverlay = FlyScreen.ScreenExtend.PrivacyHostShieldHost.Hide;
        HostPrivacy.LockWorkstation = () =>
        {
            try { FlyScreen.Helpers.WindowsScreenLock.TryLock(turnOffDisplay: false); }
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
#endif
        ScreenExtend.SessionEnded += peer =>
        {
#if WINDOWS
            try { HostPrivacy.OnHostSessionEnded(); } catch { /* ignore */ }
#endif
            try
            {
                if (RemoteBindingHelper.ClearAllProjecting(Settings))
                {
                    Settings.Save();
                    _ = BroadcastRemoteBindingSyncAsync();
                }
            }
            catch { /* ignore */ }
#if WINDOWS
            _ = BrowserGateway.StopHostAsync();
#endif
        };
#if WINDOWS
        BrowserGateway.Attach(ScreenExtend, Connections, Settings, PublishStatus);
#endif
#if !WINDOWS && !ANDROID
        // iOS / MacCatalyst 等：尚无 Sink 播放器
        ScreenExtend.ShouldAcceptOffer = (_, _) => false;
#endif
        // Android：Sink 由 AndroidScreenExtendSinkController 接管 ShouldAcceptOffer
        LayoutSync = new LayoutSyncHelper(Settings, Connections);
        LayoutSync.StatusMessage += PublishStatus;
        LayoutSync.LayoutSyncedFromPeer += peer =>
        {
            // 只通知 UI；MaintainLoop 负责补连/剪枝，避免反复 Restart 闪烁
            RestoreCursorIfLayoutSolo();
            LayoutSyncedFromPeer?.Invoke(peer);
        };
        LayoutSync.KickedFromLayout += () =>
        {
            _platform.RestoreCursorWhenLeavingCluster();
            LayoutSyncedFromPeer?.Invoke(LocalPeerIdentity.MachineName);
        };
#if WINDOWS
        var idleSource = new FlyScreen.Helpers.WindowsIdleSource();
        ScreenSaverBlock = new ScreenSaverBlockService(
            Settings, Connections, FlyScreen.Helpers.WindowsIdleInhibit.SetMode,
            () => FlyScreen.LockInput.LockScreenSession.IsLocked, idleSource,
            isProjectingHost: () => ScreenExtend.Role == ScreenExtendRole.Host);
        ActivityBeacon = new ActivityBeaconService(
            Connections, idleSource, () => FlyScreen.LockInput.LockScreenSession.IsLocked);
#else
        // 手机端无法采样空闲：心跳不发包，对端按「未锁即视为在用途」回落
        ScreenSaverBlock = new ScreenSaverBlockService(Settings, Connections, static _ => { });
        ActivityBeacon = new ActivityBeaconService(Connections, NullIdleSource.Instance);
#endif
        BehaviorSync = new BehaviorSyncHelper(Settings, Connections);
        BehaviorSync.StatusMessage += PublishStatus;
        BehaviorSync.BehaviorSyncedFromPeer += peer =>
        {
            _platform.SetEasyMouse(Settings.EasyMouse);
            ScreenSaverBlock.Refresh();
#if WINDOWS
            _ = Task.Run(() =>
            {
                try { FlyScreen.LockInput.LockScreenInputHost.Apply(Settings.LockScreenInputHelper); }
                catch { /* ignore */ }
                try { BehaviorSyncedFromPeer?.Invoke(peer); } catch { /* ignore */ }
            });
#else
            BehaviorSyncedFromPeer?.Invoke(peer);
#endif
            // 行为同步不重启网络，避免打断已有连接与扩展屏等会话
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
        DisplayInfo = new DisplayInfoService(Connections);
#if WINDOWS
        DisplayInfo.GetLocalDisplayInfo = () => FlyScreen.ScreenExtend.DisplayModeHelper.ToDisplayInfoPayload();
#endif
        Connections.StatusMessage += PublishStatus;
        Transfers.StatusMessage += PublishStatus;
        Connections.MessageReceived += OnPeerMessage;
#if WINDOWS
        Connections.MessageReceived += (peer, msg) => BrowserGateway.HandlePeerMessage(peer, msg);
#endif
        Connections.PeerLinkChanged += OnPeerLinkChangedForKeys;

        // 内联（文本/截图）：宣告后立即拉取写入，避免穿边后再拉与粘贴竞态
        Transfers.RemoteInlineAnnounced += () => _platform.PrefetchRemoteInline();
        // 文件：仅焦点在本机时挂虚拟占位
        Transfers.RemoteFilesAnnounced += () =>
        {
            if (_platform.IsFocusOnLocalMachine)
                _platform.ArmRemoteClipboardForPaste();
        };
    }

    private static async Task<EdgeDragConflictAction> ConfirmEdgeDragConflict(EdgeDragConflictRequest request)
    {
        if (request.Conflicts.Count == 0) return EdgeDragConflictAction.Proceed;
#if WINDOWS
        // WinUI 主线程上 TaskDialog 常静默失败/返回怪码，表现成 Win→Maui「拖不过去」。
        // 与 WPF 端自绘对话框同目标：必须能真正弹出让用户选。
        return await MainThread.InvokeOnMainThreadAsync(() =>
            FlyScreen.Input.EdgeDragConflictDialog.AskMessageBox(request)).ConfigureAwait(false);
#else
        var page = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page == null) return EdgeDragConflictAction.Replace;
        var one = request.Conflicts.Count == 1;
        var dest = string.IsNullOrWhiteSpace(request.Directory) ? "收件箱" : Path.GetFileName(
            request.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var source = string.IsNullOrWhiteSpace(request.SourceFolder) ? "对端" : request.SourceFolder;
        var title = $"正在将 {Math.Max(request.TotalCount, request.Conflicts.Count)} 个项目从 {source} 复制到 {dest}";
        var instruction = one
            ? $"目标已包含一个名为“{request.Conflicts[0]}”的文件"
            : $"目标已包含 {request.Conflicts.Count} 个同名项目";
        while (true)
        {
            var choice = await page.DisplayActionSheetAsync(
                title + "\n" + instruction,
                "取消",
                null,
                "替换目标中的文件",
                one ? "跳过该文件" : "跳过这些文件",
                "比较两个文件的信息").ConfigureAwait(true);
            if (choice == "替换目标中的文件") return EdgeDragConflictAction.Replace;
            if (choice is "跳过该文件" or "跳过这些文件") return EdgeDragConflictAction.Skip;
            if (choice == "比较两个文件的信息")
            {
                await page.DisplayAlertAsync("比较两个文件的信息", BuildAndroidCompare(request), "关闭")
                    .ConfigureAwait(true);
                continue;
            }

            return EdgeDragConflictAction.Cancel;
        }
#endif
    }

#if !WINDOWS
    private static string BuildAndroidCompare(EdgeDragConflictRequest request)
    {
        var lines = new List<string>();
        foreach (var name in request.Conflicts.Take(8))
        {
            lines.Add(name);
            var src = request.SourceItems.FirstOrDefault(i =>
                string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            lines.Add("  正在复制：" + (src == null
                ? "未知"
                : src.IsDirectory
                    ? "文件夹"
                    : src.Size >= 0 ? $"{src.Size} 字节" : "未知"));
            try
            {
                var path = Path.Combine(request.Directory, name);
                if (File.Exists(path))
                    lines.Add($"  已有文件：{new FileInfo(path).Length} 字节");
                else if (Directory.Exists(path))
                    lines.Add("  已有：文件夹");
                else
                    lines.Add("  已有：未知");
            }
            catch
            {
                lines.Add("  已有：未知");
            }
        }

        return string.Join("\n", lines);
    }
#endif

    private string ResolveEdgeDropDirectory()
    {
#if WINDOWS
        return FlyScreen.Input.WindowsDropFolder.Resolve();
#else
        return Transfers.InboxDirectory;
#endif
    }

    /// <summary>由 MauiProgram / 平台启动代码注入 Windows/Android 实现。</summary>
    public void AttachPlatform(IMauiPlatformServices platform)
    {
        _platform.StopDesktopInput();
        _platform.StopClipboardMonitor();
        _platform.DisposeTray();
        _platform = platform ?? NullMauiPlatformServices.Instance;
        Transfers.SetClipboardSink(_platform.ClipboardSink);
        _platform.AttachEdgeFileDrag(EdgeDrag);
        _platform.ControlTargetChanged += peer =>
        {
            if (peer == null)
                _platform.ArmRemoteClipboardForPaste();
        };

        // 对齐 Win App：按设置同步开机自启（关闭则再清一次残留任务）
        // 启动期只做 EnsureRegistered：不得按「当前 exe」重写登记，否则 WPF / MAUI 互相抢自启；
        // 要把自启指到当前版本，必须由用户在界面上主动开关（走 SetAutoStartEnabled）。
        if (_platform.SupportsAutoStart)
        {
#if WINDOWS
            FlyScreen.Helpers.AutoStartHelper.EnsureRegistered(Settings.AutoStart);
#else
            _platform.SetAutoStartEnabled(Settings.AutoStart);
#endif
            var actual = _platform.GetAutoStartEnabled();
            if (Settings.AutoStart != actual)
            {
                Settings.AutoStart = actual;
                Settings.Save();
            }
        }

#if WINDOWS
        // 登录前会话宿主登录后让位；若本进程已是用户实例，只重接托盘和穿边
        var args = Environment.GetCommandLineArgs();
        if (FlyScreen.Helpers.AutoStartHelper.IsPrelogonLaunch(args))
        {
            FlyScreen.Helpers.ConsoleSessionWatcher.WhenLoggedOn(() =>
            {
                MainThread.BeginInvokeOnMainThread(() => _ = YieldPrelogonToUserAppAsync());
                // 主线程泵不动时也必须退出，释放单实例，否则登录计划任务拉起的主程序会立刻退出。
                _ = Task.Run(async () =>
                {
                    try { await Task.Delay(2500).ConfigureAwait(false); }
                    catch { /* ignore */ }
                    try { Environment.Exit(0); } catch { /* ignore */ }
                });
            });
        }
        else if (!FlyScreen.Helpers.ConsoleSessionWatcher.IsCurrentSessionLoggedOn())
        {
            FlyScreen.Helpers.ConsoleSessionWatcher.WhenLoggedOn(() =>
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _platform.RefreshTrayAfterLogon();
                    _platform.RestartDesktopInputAfterLogon();
                    FlyScreen.Services.AppLog.Info("用户已登录：界面继续以同一进程在线");
                }));
        }
#endif
    }

    private static (string Platform, string DeviceClass, ProgramHostKind HostKind, string[] Caps) DetectIdentity()
    {
#if WINDOWS
        const ProgramHostKind host = ProgramHostKind.MauiWindows;
        return (PeerPlatform.Windows, PeerDeviceClass.Desktop, host,
            ProgramUiCompatibility.WithProgHost(PeerCaps.DesktopFull, host));
#elif ANDROID
        const ProgramHostKind host = ProgramHostKind.MauiMobile;
        var caps = ProgramUiCompatibility.WithProgHost(PeerCaps.AndroidMobile, host);
        return DeviceInfo.Idiom == DeviceIdiom.Tablet
            ? (PeerPlatform.Android, PeerDeviceClass.Tablet, host, caps)
            : (PeerPlatform.Android, PeerDeviceClass.Phone, host, caps);
#elif MACCATALYST
        const ProgramHostKind host = ProgramHostKind.MauiMacCatalyst;
        return (PeerPlatform.MacOS, PeerDeviceClass.Desktop, host,
            ProgramUiCompatibility.WithProgHost(PeerCaps.MacDesktopW1, host));
#elif IOS
        const ProgramHostKind host = ProgramHostKind.MauiMobile;
        return (PeerPlatform.MacOS, PeerDeviceClass.Phone, host,
            ProgramUiCompatibility.WithProgHost(PeerCaps.AndroidMobile, host));
#else
        return ("Unknown", PeerDeviceClass.Unknown, ProgramHostKind.Unknown, PeerCaps.AndroidMobile);
#endif
    }

    private void TryWireSharedDevices()
    {
        var sd = FlyScreen.Services.Tools.ToolService.Instance.GetToolService<ISharedDevicesRuntime>();
        if (sd == null)
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
#if ANDROID || WINDOWS
            try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
            _sharedDevicesProviderMedia = null;
#endif
            _sharedDevices = null;
            return;
        }

        if (!ReferenceEquals(sd, _sharedDevices))
        {
            if (_sharedDevices != null)
                _sharedDevices.StatusMessage -= PublishStatus;
#if ANDROID || WINDOWS
            try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
            _sharedDevicesProviderMedia = null;
#endif
            _sharedDevices = sd;
            sd.StatusMessage += PublishStatus;
        }

        // 同实例也重新挂硬件：工具 ALC 重载后管理页才能枚举到本机设备
#if ANDROID
        sd.AttachHardware(new Platforms.Android.AndroidSharedDevicesHardware());
        sd.AttachAudioEngine(new Platforms.Android.AndroidProjectionAudio());
        try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
        _sharedDevicesProviderMedia = new Platforms.Android.AndroidSharedDevicesProviderMedia(sd);
#elif WINDOWS
        sd.AttachHardware(new FlyScreen.SharedDevices.WindowsSharedDevicesHardware());
        sd.AttachAudioEngine(new FlyScreen.ScreenExtend.WindowsProjectionAudio("共享扬声器"));
        Platforms.Windows.MauiWindowsSharedDevicesCamera.Register();
        try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
        _sharedDevicesProviderMedia = new FlyScreen.SharedDevices.WindowsSharedDevicesProviderMedia(sd);
#endif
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

    /// <summary>
    /// 仅起纯网络（监听/UDP 发现 + 防火墙规则），不依赖页面/UI 线程；幂等。
    /// 可在 host 初始化后后台先调，保证登录前预登录实例网络已起来。
    /// </summary>
    public async Task StartNetworkAsync()
    {
        if (Interlocked.Exchange(ref _networkStarted, 1) == 1)
            return;
#if ANDROID
        Platforms.Android.AndroidNetworkBootstrap.EnsureMulticastLock();
#endif
        Settings.EnsureLocalMachineSlot();
#if WINDOWS
        // 尽早登记崩溃兜底 arm（不依赖页面就绪），并清掉上一班次脱管标记
        try { FlyScreen.LockInput.LockScreenInputHost.ArmAppWatchBestEffort(); } catch { /* ignore */ }
        // 预登录实例可能走不到完整 StartAsync。锁屏助手必须在连网前就绪。
        try
        {
            FlyScreen.LockInput.LockScreenInputHost.ConnectionsBroadcastPeerInfo =
                () => Connections.BroadcastLocalPeerInfoAsync();
            FlyScreen.LockInput.LockScreenInputHost.InitializeFromSettings(Settings.LockScreenInputHelper);
        }
        catch { /* 助手失败不挡启动 */ }
#endif
#if WINDOWS
        try
        {
            var fw = await MauiConnectionDiagnostics.EnsureListenRulesAsync(
                    Settings.TcpPort,
                    Settings.UdpPort,
                    FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(Settings))
                .ConfigureAwait(false);
            PublishStatus(fw.Message);
        }
        catch (Exception ex)
        {
            PublishStatus(FlyScreen.Helpers.Localization.Loc.T("Status.FirewallConfigFail", ex.Message));
        }
#endif
        await Connections.StartAsync().ConfigureAwait(false);
    }

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;

        await StartNetworkAsync().ConfigureAwait(false);

#if WINDOWS
        // 上次扩展投影异常退出：补 /internal 收拢仅电脑屏幕
        try
        {
            await FlyScreen.ScreenExtend.DisplayTopologyGuard.TryRecoverOrphanedExtendAsync()
                .ConfigureAwait(false);
        }
        catch { /* ignore */ }

        FlyScreen.LockInput.LockScreenInputHost.ConnectionsBroadcastPeerInfo =
            () => Connections.BroadcastLocalPeerInfoAsync();
        FlyScreen.LockInput.LockScreenInputHost.InitializeFromSettings(Settings.LockScreenInputHelper);
        FlyScreen.LockInput.LockScreenSession.EnsureStarted();
        FlyScreen.LockInput.LockScreenSession.Changed -= OnLocalScreenLockChanged;
        FlyScreen.LockInput.LockScreenSession.Changed += OnLocalScreenLockChanged;
        ScreenLockStateBroadcaster.Broadcast(Connections, FlyScreen.LockInput.LockScreenSession.IsLocked);
#endif
        ScreenSaverBlock.Refresh();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_platform.SupportsDesktopInput)
            {
                _platform.SetEasyMouse(Settings.EasyMouse);
                _platform.StartDesktopInput();
            }

            _platform.StartClipboardMonitor();
        });
        PublishStatus(FlyScreen.Helpers.Localization.Loc.T("Status.NetworkStarted", PlatformBanner, Connections.BindIp));
    }

    /// <summary>强制整网重启（Stop+Start）。仅端口/网卡/密钥等监听参数变更时使用。</summary>
    public async Task RestartNetworkingAsync()
    {
        Settings.Save();
#if WINDOWS
        try
        {
            var fw = await MauiConnectionDiagnostics.EnsureListenRulesAsync(
                    Settings.TcpPort,
                    Settings.UdpPort,
                    FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(Settings))
                .ConfigureAwait(false);
            PublishStatus(fw.Message);
        }
        catch (Exception ex)
        {
            PublishStatus(FlyScreen.Helpers.Localization.Loc.T("Status.FirewallConfigFail", ex.Message));
        }
#endif
        await Connections.StartAsync().ConfigureAwait(false);
        _platform.SetEasyMouse(Settings.EasyMouse);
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

        _platform.SetEasyMouse(Settings.EasyMouse);
    }

    public Task<DisplayInfoPayload?> QueryPeerDisplayAsync(string peer, CancellationToken ct = default)
        => DisplayInfo.QueryPeerAsync(peer, ct: ct);

    public DisplayInfoPayload? TryGetLocalDisplayInfo()
    {
#if WINDOWS
        return FlyScreen.ScreenExtend.DisplayModeHelper.ToDisplayInfoPayload();
#elif ANDROID
        try
        {
            var d = DeviceDisplay.MainDisplayInfo;
            var density = d.Density <= 0 ? 1 : d.Density;
            return new DisplayInfoPayload
            {
                Width = Math.Max(1, (int)d.Width),
                Height = Math.Max(1, (int)d.Height),
                ScalePercent = (int)Math.Round(density * 100),
                RefreshHz = d.RefreshRate > 1 ? (int)Math.Round(d.RefreshRate) : 60
            };
        }
        catch
        {
            return null;
        }
#else
        return null;
#endif
    }

    public async Task<ProjectionStartResult> StartProjectionAsync(
        ProjectionTarget? target,
        DisplayProjectionMode mode,
        ProjectionDisplayChoice? display = null,
        bool audioSync = false,
        bool remoteControl = false,
        IProgress<string>? progress = null)
    {
#if !WINDOWS && !ANDROID
        await Task.CompletedTask;
        return ProjectionStartResult.Fail("当前平台不支持发起投影");
#else
#if ANDROID
        // 手机仅复制；扩展需虚拟副屏，Android 不做
        mode = DisplayProjectionMode.Clone;
#else
        mode = DisplayProjectionModeInfo.ClampForPicker((int)mode);
#endif
        progress?.Report("① 校验投影目标…");
        if (target == null)
            return ProjectionStartResult.Fail("请选择目标");

        string peer;
        var browser = target.Kind == ProjectionTargetKind.Browser;
        if (browser)
        {
#if !WINDOWS
            return ProjectionStartResult.Fail("当前平台不支持浏览器投影");
#else
            peer = BrowserProjectionHub.PeerName;
            if (string.IsNullOrWhiteSpace(Settings.SecurityKey))
                return ProjectionStartResult.Fail("请先设置安全密码，浏览器观看必须输入安全密码");
#endif
        }
        else if (target.Kind == ProjectionTargetKind.Peer)
        {
            peer = target.Id.Trim();
            if (string.IsNullOrEmpty(peer))
                return ProjectionStartResult.Fail("请选择目标电脑");
            if (!Connections.IsPeerReachable(peer)
                && !Connections.GetPeerStatus(peer).Bidirectional)
                return ProjectionStartResult.Fail($"「{peer}」未连接，无法投影");
            if (!ScreenExtendTargets.IsEligiblePeer(Connections, peer))
                return ProjectionStartResult.Fail($"「{peer}」不支持投影接收");
            Settings.ScreenExtendPeer = peer;
        }
        else
        {
#if ANDROID
            return ProjectionStartResult.Fail("手机端请选择一台已连接的电脑作为投影目标");
#else
            peer = (Settings.ScreenExtendPeer ?? "").Trim();
            if (string.IsNullOrEmpty(peer) || !Connections.GetPeerStatus(peer).Bidirectional)
                peer = ScreenExtendTargets.ListEligible(Connections).FirstOrDefault() ?? "";
            if (string.IsNullOrEmpty(peer))
                return ProjectionStartResult.Fail("已选本机副屏，但仍需至少一台双向已连接电脑作为接收端");
#endif
        }

        var sameHostPeer = ScreenExtend.Role == ScreenExtendRole.Host
            && (browser
                ? ScreenExtend.IsBrowserHost
                : string.Equals(ScreenExtend.Peer, peer, StringComparison.OrdinalIgnoreCase));
        if (browser && ScreenExtend.Role == ScreenExtendRole.Host)
            sameHostPeer = true;
        if (ScreenExtend.IsActive && !sameHostPeer)
        {
            return ProjectionStartResult.Fail(
                ScreenExtendConflict.DescribeLocalBusy(ScreenExtend.Role, ScreenExtend.Peer));
        }

        var choice = display ?? new ProjectionDisplayChoice
        {
            Source = mode == DisplayProjectionMode.Clone
                ? ProjectionDisplaySource.HostPrimary
                : ProjectionDisplaySource.TargetPeer,
            Width = 1920,
            Height = 1080,
            ScalePercent = 100
        };
        if (choice.Width <= 0 || choice.Height <= 0)
        {
            var local = TryGetLocalDisplayInfo();
            if (local != null)
            {
                choice.Width = local.Width;
                choice.Height = local.Height;
                choice.ScalePercent = local.ScalePercent;
                choice.RefreshHz = local.RefreshHz;
            }
        }

        choice.ScalePercent = ProjectionDisplayPresets.ClampScale(
            choice.ScalePercent > 0 ? choice.ScalePercent : 100);
        // 扩展：HostPrimary 只表示分辨率模板；纠正语义避免与采集屏混淆
        if (mode == DisplayProjectionMode.Extend
            && choice.Source == ProjectionDisplaySource.HostPrimary)
            choice.Source = ProjectionDisplaySource.TargetPeer;
        // 扩展强制虚拟新建；复制不得带 virtual-new（旧记忆钳制）
        if (string.IsNullOrWhiteSpace(choice.CaptureMonitorKey))
            choice.CaptureMonitorKey = Settings.ScreenExtendCaptureMonitor;
        choice.CaptureMonitorKey = ProjectionCaptureMonitor.ClampForMode(
            mode, choice.CaptureMonitorKey);

        Settings.ScreenExtendProjectionMode = (int)mode;
        ProjectionDisplayPresets.WriteRemembered(Settings, choice, audioSync, remoteControl);
        Settings.Save();
        Platform.SetScreenExtendProjectionMode(mode);
        Platform.SetScreenExtendDisplayChoice(choice);
        _lastProjectionChoice = choice.Clone();
        ScreenExtend.SetHostDisplayState(
            choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);

#if WINDOWS
        var needsVirtual = ProjectionCaptureMonitor.NeedsVirtualDisplay(choice.CaptureMonitorKey);
        if (needsVirtual)
            FlyScreen.ScreenExtend.DisplayTopologyGuard.CaptureIfEmpty();

        if (needsVirtual)
        {
            progress?.Report("② 检查虚拟屏环境（安装就绪）…");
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
            var (dispOk, dispInfo) = await Platform.EnsureScreenExtendHostDisplayAsync(layoutSide)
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
            var (bindOk, bindInfo) = await Platform.EnsureScreenExtendHostDisplayAsync(LayoutEdgeSide.Unknown)
                .ConfigureAwait(false);
            if (!bindOk)
                return ProjectionStartResult.Fail(bindInfo ?? "无法绑定采集显示器");
            PublishStatus($"投影：采集 {bindInfo} → {peer}");
        }
#endif

#if ANDROID
        progress?.Report("② 申请屏幕录制…");
        // 须先拿到系统录屏授权并启动采集，再发 Offer（Accept 后即可推帧）
        var (capOk, capErr) = await Platform.PrepareScreenExtendCaptureAsync().ConfigureAwait(false);
        if (!capOk)
            return ProjectionStartResult.Fail(capErr ?? "屏幕录制授权失败");
#endif

#if WINDOWS
        if (browser && ScreenExtend.Role == ScreenExtendRole.Host)
        {
            var (bok, berr) = ScreenExtend.StartBrowserHost(
                choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl, securityKey: Settings.SecurityKey);
            if (!bok)
                return ProjectionStartResult.Fail(berr ?? "发起浏览器投影失败");
            try
            {
                await MauiConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(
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
#endif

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
#if WINDOWS
        if (browser)
        {
            var (bok, berr) = ScreenExtend.StartBrowserHost(
                choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl, securityKey: Settings.SecurityKey);
            if (!bok)
                return ProjectionStartResult.Fail(berr ?? "发起浏览器投影失败");
            try
            {
                await MauiConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(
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
#endif
        var (ok, err) = await ScreenExtend.StartHostAsync(
                peer, choice.Width, choice.Height, fps: choice.Fps > 0 ? choice.Fps : 12,
                audioSync: audioSync, remoteControl: remoteControl)
            .ConfigureAwait(false);
        if (!ok)
        {
#if ANDROID
            await Platform.ReleaseScreenExtendHostDisplayAsync().ConfigureAwait(false);
#endif
            return ProjectionStartResult.Fail(err ?? "发起投影失败");
        }

        progress?.Report("⑤ 投影已开始");
        PublishStatus(
            $"投影：已向 {peer} 发起（{DisplayProjectionModeInfo.Label(mode)} · {choice.ResolutionLabel} @{choice.ScaleLabel}"
            + (audioSync ? " · 声音同步" : "")
            + (remoteControl ? " · 远程控制" : "")
            + (choice.CropBlackBars ? " · 去黑边" : "")
            + "）");
        return ProjectionStartResult.Success();
#endif
    }

    public async Task StopProjectionAsync()
    {
#if WINDOWS || ANDROID
        // 纯中继时 Role/Peer 为空，IsActive=false；仍须 TearDownRelay 通知投影端停推
        if (ScreenExtend.IsActive || ScreenExtend.IsRelaying)
            await ScreenExtend.StopAsync("stopped").ConfigureAwait(false);
#if WINDOWS
        await BrowserGateway.StopHostAsync().ConfigureAwait(false);
#endif
        await Platform.ReleaseScreenExtendHostDisplayAsync().ConfigureAwait(false);
#if WINDOWS
        PublishStatus("投影：已停止（已切回仅电脑屏幕）");
#else
        PublishStatus("投影：已停止");
#endif
#else
        await Task.CompletedTask;
#endif
    }

    private Task<(bool Ok, string? Error)> HandleProjectionSettingsUpdateAsync(
        ScreenExtendSettingsUpdatePayload update, CancellationToken ct)
    {
        try
        {
            var choice = _lastProjectionChoice.Clone();
            ProjectionSettingsHotUpdate.ApplyToChoice(choice, update);
            Platform.SetScreenExtendDisplayChoice(choice);
            _lastProjectionChoice = choice.Clone();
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

    /// <summary>远程影子投影：对端请本机 Host 推流（不改 DisplaySwitch）。</summary>
    private async Task<(bool Ok, string? Error)> HandleRemoteHostRequestAsync(
        string fromPeer,
        ScreenExtendHostRequestPayload req,
        CancellationToken ct)
    {
#if !WINDOWS && !ANDROID
        await Task.CompletedTask;
        return (false, "当前平台不支持作为远程投影主机");
#else
        var sink = string.IsNullOrWhiteSpace(req.SinkPeer) ? fromPeer : req.SinkPeer.Trim();
        var (mediaPeer, finalSink, routeErr) = await ProjectionHostRequestMedia.ResolveAsync(
            Connections, sink, req.RelayPeer, ct).ConfigureAwait(false);
        if (routeErr != null)
            return (false, routeErr);
        var sinkIsLocal = string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);

#if ANDROID
        var (capOk, capErr) = await Platform.PrepareScreenExtendCaptureAsync(ct).ConfigureAwait(false);
        if (!capOk)
            return (false, capErr ?? "屏幕录制授权失败");
#endif

        var local = TryGetLocalDisplayInfo();
        var choice = new ProjectionDisplayChoice
        {
            Source = ProjectionDisplaySource.HostPrimary,
            Width = req.PreferredWidth > 0 ? req.PreferredWidth : (local?.Width ?? 1920),
            Height = req.PreferredHeight > 0 ? req.PreferredHeight : (local?.Height ?? 1080),
            ScalePercent = local?.ScalePercent > 0 ? local.ScalePercent : 100,
            RefreshHz = local?.RefreshHz > 0 ? local.RefreshHz : 60,
            Fps = req.Fps > 0 ? req.Fps : ProjectionDisplayPresets.DefaultFps,
            // 0=原画，禁止再落回「标准」
            JpegQuality = ProjectionDisplayPresets.ClampJpegQuality(req.JpegQuality),
            CropBlackBars = req.CropBlackBars
        };
        Platform.SetScreenExtendProjectionMode(DisplayProjectionMode.Clone);
        Platform.SetScreenExtendDisplayChoice(choice);
        _lastProjectionChoice = choice.Clone();
        ScreenExtend.SetHostDisplayState(
            choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);
#if WINDOWS
        // PrivacyHostShieldHost 在 FlyScreen.Windows（仅 windows TFM 引用），Android 无隐私屏保
        FlyScreen.ScreenExtend.PrivacyHostShieldHost.Appearance =
            PrivacyHostShieldStyles.Clamp(req.PrivacyHostShieldStyle);
#endif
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
            Platform.SetScreenExtendProjectionMode(DisplayProjectionMode.Clone);
            Platform.SetScreenExtendDisplayChoice(choice);
            _lastProjectionChoice = choice.Clone();
            ScreenExtend.SetHostDisplayState(
                choice.Width, choice.Height, choice.Fps, choice.JpegQuality, choice.CropBlackBars);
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
        {
            HostPrivacy.CancelRequest();
            if (!sinkIsLocal)
                try { await Connections.ReleaseAdHocPeerAsync(sink).ConfigureAwait(false); } catch { /* ignore */ }
            if (finalSink != null)
                try { await Connections.ReleaseAdHocPeerAsync(mediaPeer).ConfigureAwait(false); } catch { /* ignore */ }
#if ANDROID
            await Platform.ReleaseScreenExtendHostDisplayAsync().ConfigureAwait(false);
#endif
        }
        else
            PublishStatus(finalSink == null
                ? $"投影：复制主屏 → {mediaPeer}（应 {fromPeer} 请求）"
                : $"投影：复制主屏 → {finalSink} 经 {mediaPeer}（应 {fromPeer} 请求）");
        return (ok, err);
#endif
    }

    public async Task<(bool Ok, string Message)> RepairProjectionEnvironmentAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
#if WINDOWS
        var result = await FlyScreen.ScreenExtend.MttVddRepairSession
            .RunOrAttachAsync(progress, ct).ConfigureAwait(false);
        SyncMttInstallFlag();
        return result;
#else
        await Task.CompletedTask;
        return (false, "仅 Windows 支持");
#endif
    }

    public bool IsProjectionEnvironmentRepairing
#if WINDOWS
        => FlyScreen.ScreenExtend.MttVddRepairSession.IsRunning;
#else
        => false;
#endif

    public string ProjectionEnvironmentRepairStatus
#if WINDOWS
        => FlyScreen.ScreenExtend.MttVddRepairSession.Status;
#else
        => "";
#endif

    public async Task<(bool Ok, string Message)> UninstallProjectionEnvironmentAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
#if WINDOWS
        if (ScreenExtend.IsActive)
            await StopProjectionAsync().ConfigureAwait(false);
        var result = await FlyScreen.ScreenExtend.MttVddInstaller.TryUninstallAsync(progress, ct)
            .ConfigureAwait(false);
        SyncMttInstallFlag();
        return result;
#else
        await Task.CompletedTask;
        return (false, "仅 Windows 支持");
#endif
    }

    public bool IsMttInstalledByApp
    {
        get
        {
#if WINDOWS
            SyncMttInstallFlag();
            return FlyScreen.ScreenExtend.MttVddInstallRecord.IsInstalledByApp;
#else
            return false;
#endif
        }
    }

#if WINDOWS
    private void SyncMttInstallFlag()
    {
        var byApp = FlyScreen.ScreenExtend.MttVddInstallRecord.IsInstalledByApp;
        if (Settings.MttVddInstalledByApp == byApp) return;
        Settings.MttVddInstalledByApp = byApp;
        Settings.Save();
    }
#endif


    public Task BroadcastLayoutSyncAsync() => LayoutSync.BroadcastReplaceAsync();

    public Task BroadcastLayoutMergeAsync() => LayoutSync.BroadcastMergeAsync();

    public Task BroadcastBehaviorSyncAsync() => BehaviorSync.BroadcastAsync();

    public Task BroadcastRemoteBindingSyncAsync(string? statusHint = null)
        => RemoteBindingSync.BroadcastAsync(statusHint);

    public Task<(bool Ok, string Message)> SyncSecurityKeyAsync(CancellationToken ct = default)
        => SecurityKeySync.SyncCurrentKeyAsync(ct);

    /// <summary>布局仅剩本机时恢复可见光标。</summary>
    public void RestoreCursorIfLayoutSolo()
    {
        if (LayoutSlotMerge.IsOnlyLocal(Settings.MachineSlots, LocalPeerIdentity.MachineName))
            _platform.RestoreCursorWhenLeavingCluster();
    }

    public void ApplyFromUi(
        string securityKey,
        IReadOnlyList<string> slots,
        bool twoRow,
        int tcpPort,
        int udpPort,
        bool wrapMouse,
        bool shareClipboard,
        bool transferFile,
        bool easyMouse,
        bool sameSubnet,
        bool hideMouseAtEdge = true,
        bool drawMouseCursor = true,
        bool showStatusMessages = true,
        bool autoStart = false,
        bool blockScreenSaver = true,
        bool releaseWhenAllIdle = true,
        int idleActiveSeconds = FlyScreen.Services.Idle.IdleBlockPolicy.DefaultActiveIdleSeconds,
        bool moveMouseRelatively = false,
        bool blockMouseAtCorners = false,
        int switchHotkeyMode = 0,
        string? hotkeySettings = null,
        string? hotkeyLock = null,
        string? hotkeyReconnect = null,
        string? hotkeyExit = null,
        string? uiTheme = null,
        string? uiLanguage = null,
        int edgeCrossMode = 0,
        IReadOnlyList<string>? slotIds = null)
    {
        var uiKey = (securityKey ?? "").Trim();
        // 界面未装入时保留已保存密钥；空串不得覆盖，更不得因此重新生成
        if (uiKey.Length > 0 || string.IsNullOrWhiteSpace(Settings.SecurityKey))
            Settings.SecurityKey = uiKey;
        var newSlotNames = slots.Select(s => s.Trim()).ToList();
        while (newSlotNames.Count < 4) newSlotNames.Add("");
        // 身份列跟着重算：同名两台各自绑定各自的设备 Id，交换格位也不会串
        Settings.ReplaceLayoutSlots(newSlotNames, slotIds);
        Settings.TwoRow = twoRow;
        Settings.TcpPort = tcpPort;
        Settings.UdpPort = udpPort;
        Settings.WrapMouse = wrapMouse;
        Settings.ShareClipboard = shareClipboard;
        Settings.TransferFile = transferFile;
        Settings.EasyMouse = easyMouse;
        // 0 无障碍 / 1 双击 / 2 极速 / 3 快捷键（与 BehaviorSyncHelper、Win 端一致）
        Settings.EdgeCrossMode = edgeCrossMode is >= 0 and <= 3 ? edgeCrossMode : 0;
        Settings.SameSubnetOnly = sameSubnet;
        Settings.HideMouseAtEdge = hideMouseAtEdge;
        Settings.DrawMouseCursor = drawMouseCursor;
        Settings.ShowStatusMessages = showStatusMessages;
        // 开机自启以计划任务/登录前登记的真实状态为准，不能先把 Settings.AutoStart 写成勾选值。
        // 先写再比较会让「Settings.AutoStart != autoStart」永远为假，开关根本不会落到 schtasks。
        Settings.BlockScreenSaver = blockScreenSaver;
        Settings.ReleaseWhenAllIdle = releaseWhenAllIdle;
        Settings.IdleActiveSeconds = FlyScreen.Services.Idle.IdleBlockPolicy.ClampActiveIdleSeconds(idleActiveSeconds);
        Settings.MoveMouseRelatively = moveMouseRelatively;
        Settings.BlockMouseAtCorners = blockMouseAtCorners;
        FlyScreen.Helpers.TraySwitchMenu.ApplyMode(Settings, switchHotkeyMode);
        if (hotkeySettings != null) Settings.HotkeySettings = hotkeySettings;
        if (hotkeyLock != null) Settings.HotkeyLock = hotkeyLock;
        if (hotkeyReconnect != null) Settings.HotkeyReconnect = hotkeyReconnect;
        if (hotkeyExit != null) Settings.HotkeyExit = hotkeyExit;
        if (!string.IsNullOrWhiteSpace(uiTheme)) Settings.UiTheme = uiTheme;
        if (!string.IsNullOrWhiteSpace(uiLanguage)) Settings.UiLanguage = uiLanguage;
        Settings.EnsureLocalMachineSlot();

        if (_platform.SupportsAutoStart)
        {
            _platform.ClearAutoStartLastError();
            var actual = _platform.GetAutoStartEnabled();
            if (actual != autoStart)
            {
                if (!_platform.SetAutoStartEnabled(autoStart))
                    AppLog.Warn($"开机自启：界面请求{(autoStart ? "开启" : "关闭")}未成功（{_platform.GetAutoStartLastError()}）");
            }

            // 写失败或成功都以真实状态落盘，避免「取消了但下次又被写回」
            Settings.AutoStart = _platform.GetAutoStartEnabled();
        }
        else
        {
            Settings.AutoStart = autoStart;
        }

        Settings.Save();
        _platform.SetEasyMouse(easyMouse);
        ScreenSaverBlock.Refresh();
        RestoreCursorIfLayoutSolo();
    }

    private void OnPeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.MouseMove:
            {
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseMovePayload>(msg.Payload);
                if (p == null) return;
                if (p.Relative)
                {
                    var dx = p.Dx;
                    var dy = p.Dy;
                    RemoteInjectPump.PostRelativeMove(dx, dy, _platform.InjectMouseMoveRelative);
                }
                else
                {
                    var nx = p.Nx;
                    var ny = p.Ny;
                    RemoteInjectPump.PostAbsoluteMove(() => _platform.InjectMouseMoveAbsolute(nx, ny));
                }
                break;
            }
            case MessageType.MouseButton:
            {
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseButtonPayload>(msg.Payload);
                if (p == null) return;
                RemoteInjectPump.PostOrdered(() => _platform.InjectMouseButton(p.Button, p.Down));
                break;
            }
            case MessageType.MouseWheel:
            {
                if (!EnsureAcceptsRemoteInput(peer)) return;
                var p = MessageCodec.DecodeJson<MouseWheelPayload>(msg.Payload);
                if (p == null) return;
                RemoteInjectPump.PostOrdered(() => _platform.InjectMouseWheel(p.Delta, p.Horizontal));
                break;
            }
            case MessageType.KeyEvent:
            {
                var p = MessageCodec.DecodeJson<KeyEventPayload>(msg.Payload);
                if (p == null) return;
                if (!string.IsNullOrEmpty(p.Text))
                {
                    if (!EnsureAcceptsRemoteInput(peer)) return;
                    var text = p.Text;
                    RemoteInjectPump.PostOrdered(() => _platform.InjectText(text));
                    break;
                }

                if (p.Down)
                {
                    // 按下被门闩拒：不记账，对应的抬起同样丢弃（两端对称，避免粘键/误松键）
                    if (!EnsureAcceptsRemoteInput(peer)) return;
                    ObserveInjectedKey(peer, p);
                    var vk = p.VirtualKey;
                    var extended = p.Extended;
                    RemoteInjectPump.PostOrdered(() => _platform.InjectKey(vk, true, extended));
                    break;
                }

                // 抬起：只对确实注入过按下的键生效，避免把对端物理按住的键抬掉
                if (!WasInjectedDown(peer, p.VirtualKey)) return;
                ObserveInjectedKey(peer, p);
                {
                    var vk = p.VirtualKey;
                    var extended = p.Extended;
                    RemoteInjectPump.PostOrdered(() => _platform.InjectKey(vk, false, extended));
                }
                break;
            }
            case MessageType.CompositionUpdate:
            {
                // 组字浮层：尽量进入被控，但不因门闩丢掉拼音/候选（编辑器页尤甚）
                _ = EnsureAcceptsRemoteInput(peer);
                var p = MessageCodec.DecodeJson<CompositionUpdatePayload>(msg.Payload);
                if (p == null) return;
                RemoteCompositionOverlay.Show(peer, p);
                break;
            }
            case MessageType.CompositionCancel:
            {
                RemoteCompositionOverlay.Hide();
                break;
            }
            case MessageType.TextInput:
            {
                var p = MessageCodec.DecodeJson<TextInputPayload>(msg.Payload);
                if (p == null || string.IsNullOrEmpty(p.Text)) return;
                RemoteCompositionOverlay.Hide();
                // InjectText 内部优先写入程序编辑器 sink，不依赖 AcceptsRemoteInput
                _ = EnsureAcceptsRemoteInput(peer);
                _platform.InjectText(p.Text);
                break;
            }
            case MessageType.SwitchFocus:
            {
                var p = MessageCodec.DecodeJson<SwitchFocusPayload>(msg.Payload);
                if (p == null) return;
                // BeginReceiving 在触控板屏蔽态会直接拒绝，不进入被控
                if (IsLocalName(p.TargetMachine))
                    _platform.BeginReceivingRemoteControl(p.EntryX, p.EntryY);
                break;
            }
            case MessageType.CursorOwner:
            {
                var p = MessageCodec.DecodeJson<CursorOwnerPayload>(msg.Payload);
                if (p == null) return;
                _platform.OnCursorOwnerChanged(p.OwnerMachine);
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

                LockLocalScreen(turnOff);
                break;
            }
            case MessageType.UnlockScreen:
            {
                var p = MessageCodec.DecodeJson<UnlockScreenPayload>(msg.Payload);
                if (p == null || string.IsNullOrEmpty(p.Password)) break;
                var password = p.Password;
                _ = Task.Run(() => UnlockLocalScreen(password));
                break;
            }
            case MessageType.ShutdownComputer:
                ShutdownLocalScreen();
                break;
        }
    }

    /// <summary>本机锁屏（托盘 / 对端 LockScreen）。非桌面端空操作。</summary>
    public void LockLocalScreen(bool turnOffDisplay = false)
    {
#if WINDOWS
        FlyScreen.Helpers.WindowsScreenLock.TryLock(turnOffDisplay);
#endif
    }

    /// <summary>本机解锁（托盘全部解锁 / 对端 UnlockScreen）。非桌面端空操作。</summary>
    public void UnlockLocalScreen(string password)
    {
#if WINDOWS
        FlyScreen.Helpers.WindowsScreenUnlock.TryUnlock(password);
#endif
    }

    /// <summary>本机关机（托盘全部关机 / 对端 ShutdownComputer）。非桌面端空操作。</summary>
    public void ShutdownLocalScreen()
    {
#if WINDOWS
        FlyScreen.Helpers.WindowsScreenShutdown.TryShutdown();
#endif
    }

#if WINDOWS
    private void OnLocalScreenLockChanged(bool locked)
    {
        ScreenLockStateBroadcaster.Broadcast(Connections, locked);
        try { ActivityBeacon.SendNow(); } catch { /* ignore */ }
        try { ScreenSaverBlock.Refresh(); } catch { /* ignore */ }
    }
#endif

    /// <summary>
    /// 桌面 EdgeMouse 须 SwitchFocus；手机 AbsPointer 可能漏发 SwitchFocus，
    /// 在本机未控远端时自动进入被控，避免触控板键鼠被静默丢弃。
    /// </summary>
    private bool EnsureAcceptsRemoteInput(string peer)
    {
        if (_platform.AcceptsRemoteInput) return true;
        // 手机无桌面钩子，但仍可自动进入被控以收组字/TextInput（旧逻辑直接 return false 会丢候选）
        if (!_platform.IsFocusOnLocalMachine) return false;
        if (!Connections.PeerSupports(peer, PeerCaps.AbsPointer)
            && _platform.SupportsDesktopInput)
            return false;
        try
        {
            _platform.BeginReceivingRemoteControl(0.5, 0.5);
        }
        catch
        {
            return false;
        }
        return _platform.AcceptsRemoteInput;
    }

    private void OnPeerLinkChangedForKeys(string peer, bool outbound, bool inbound)
    {
        if (outbound || inbound) return;
        try { _platform.OnPeerDisconnected(peer); } catch { /* ignore */ }
        FlushInjectedKeysFrom(peer);
    }

    private void ObserveInjectedKey(string peer, KeyEventPayload p)
    {
        if (string.IsNullOrWhiteSpace(peer) || p.VirtualKey == 0) return;
        var state = _injectedKeysByPeer.GetOrAdd(peer.Trim(), _ => new RemoteKeyboardState());
        state.Observe(p.VirtualKey, p.Down, p.Extended);
    }

    private bool WasInjectedDown(string peer, ushort vk)
    {
        if (string.IsNullOrWhiteSpace(peer) || vk == 0) return false;
        return _injectedKeysByPeer.TryGetValue(peer.Trim(), out var state) && state.IsDown(vk);
    }

    private void FlushInjectedKeysFrom(string peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        if (!_injectedKeysByPeer.TryRemove(peer.Trim(), out var state))
            return;
        state.Flush((vk, down, ext) => _platform.InjectKey(vk, down, ext));
    }

    private static bool IsLocalName(string? name)
        => LocalPeerIdentity.MatchesLocal(name);

    /// <summary>登录前会话宿主让位：不写主动退出，以便随后拉起用户主程序。</summary>
    public bool SkipDisarmOnDispose { get; set; }

#if WINDOWS
    private async Task YieldPrelogonToUserAppAsync()
    {
        try
        {
            SkipDisarmOnDispose = true;
            FlyScreen.Services.AppLog.Info("用户已登录：登录前会话宿主退出，改由当前用户身份的主程序接管");
            await DisposeAsync().ConfigureAwait(true);
        }
        catch { /* ignore */ }

        try { Application.Current?.Quit(); }
        catch { /* ignore */ }
        try { Environment.Exit(0); } catch { /* ignore */ }
    }
#endif

    public async ValueTask DisposeAsync()
    {
#if WINDOWS
        if (!SkipDisarmOnDispose)
        {
            try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
        }
#endif
        try { ProgramService.Instance.Runner.StopAllForShutdown(); }
        catch { /* ignore */ }
        try { await StopProjectionAsync().ConfigureAwait(false); }
        catch { /* ignore */ }

        _platform.StopClipboardMonitor();
        _platform.StopDesktopInput();
        _platform.DisposeTray();
#if WINDOWS
        if (_platform is Platforms.Windows.WindowsMauiPlatformServices winPlat)
        {
            try { winPlat.DisposeScreenExtendUi(); } catch { /* ignore */ }
        }
#endif
#if ANDROID || WINDOWS
#if WINDOWS
        Platforms.Windows.MauiWindowsSharedDevicesCamera.Unregister();
#endif
        try { _sharedDevicesProviderMedia?.Dispose(); } catch { /* ignore */ }
        _sharedDevicesProviderMedia = null;
#endif
        ScreenExtend.Dispose();
        EdgeDrag.Dispose();
        LayoutSync.Detach();
        BehaviorSync.Detach();
        RemoteBindingSync.Detach();
        SecurityKeySync.Dispose();
        DisplayInfo.Dispose();
        ScreenSaverBlock.Dispose();
        ActivityBeacon.Dispose();
        await Connections.DisposeAsync().ConfigureAwait(false);
        Settings.Save();
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }
}
