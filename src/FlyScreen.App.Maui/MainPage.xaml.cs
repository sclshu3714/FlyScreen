using System.Collections.ObjectModel;
using System.Text;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.Ui.Maui;
using FlyScreen.AppMaui.Services;
using FlyScreen.Services.Messaging;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;

namespace FlyScreen.AppMaui;

public partial class MainPage : FlyScreen.Ui.Maui.Controls.FluentWindow, IWallpaperHost
{
    private readonly MauiAppHost _host;
    private ObservableCollection<DiscoveredPeer> _discovery = [];
    private readonly ObservableCollection<ConnectionEndpoint> _endpoints = [];
    private readonly ObservableCollection<DeviceInventoryItem> _deviceInventory = [];
    private string _networkSubPage = "conn";
    private int _discoveryRefreshQueued;
    private readonly FlyBreadcrumbBar _networkBreadcrumb = new();
    private readonly FlyBreadcrumbBar _toolsBreadcrumb = new();
    private bool _toolsBreadcrumbWired;
    /// <summary>当前 ToolsWorkspaceHost.Content 对应的工具 Id（目录切换时用于保留画中画等浮窗）。</summary>
    private string? _toolsWorkspaceContentToolId;
    private bool _networkBreadcrumbWired;
    private readonly ObservableCollection<MachineSlot> _slots = [];
    private int _pageIndex;
    private bool _initialPageChosen;
    private bool _twoRow = true;
    private SettingsSnapshot? _settingsBaseline;
    private bool _syncingLayoutSeg;
    private int _devFilterIndex;
    private MachineSlot? _selected;
    private IDispatcherTimer? _statusTimer;
    private const string DragSlotKey = "FlyScreen.MachineSlot";
    private MachineSlot? _nativeDragSource;
    private readonly MauiUpdateChecker _helpUpdater = new();
    private UpdateCheckResult? _helpLastCheck;
    private bool _helpUpdateReady;
    private bool _helpFixReady;
    private bool _compactLayout;
    private bool _navOpen;
    private MauiUiMetrics _ui = MauiUiProfile.Desktop();
    private const double CompactWidthBreakpoint = MauiUiProfile.CompactWidthBreakpoint;
    private string? _logProgramId;
    private string? _logProgramName;
    private int _logPageFromLatest;
    private int _logTotalPages;
    private DateTime? _logFrom;
    private DateTime? _logTo;
    private readonly ObservableCollection<LogListItem> _logItems = new();
    private static readonly Color LogRowNormalBg = Colors.Transparent;
    private bool _logStickToBottom = true;
    private bool _logFilterReady;
    private int _logKnownTotal;
    private AppLogEntry? _logWatermark;
    private bool _openProgramLog;
    private UserProgram? _progMoreTarget;
    private bool _hostWired;
    private bool _uiPrepared;
    private bool _a11yInjectUpdating;
#if ANDROID
    private bool _a11yInjectWired;
#endif
    private bool _notifyInjectUpdating;
    private int _a11yRefreshGen;
    private bool _pageAlive = true;
    private bool _optionsScrollHooked;
    private bool _edgeCrossTipWidthHooked;

    // 具名委托，便于 Unloaded 时反订阅，避免关闭窗体后断线回调再上主线程崩溃
    private Action<string>? _onStatusMessage;
    private Action<string>? _onProjectionNotice;
    private Action? _onAppLogChanged;
    private Action<string>? _onLayoutSynced;
    private Action<string>? _onBehaviorSynced;
    private Action<string>? _onRemoteBindingSynced;
    private Action<string>? _onSecurityKeySynced;
    private Action<IReadOnlyList<DiscoveredPeer>>? _onPeersUpdated;
    private Action? _onConnectionEndpointsChanged;
    private Action<string, bool, bool>? _onPeerLinkChanged;
    private Action? _onToolModuleStateChanged;
    private bool _toolUiBridgeRegistered;

    /// <summary>触控板可在空闲时调用，把重 UI 初始化提前做完。</summary>
    public bool IsUiPrepared => _uiPrepared;

    // 矩阵级拖拽：手势挂在 MachineMatrix 上，避免手指移出卡片后 Pan 被 Android 取消
    private bool _matrixInputWired;
    private MachineSlot? _matrixTouchSlot;
    private Border? _matrixTouchBorder;
    private Point _matrixTouchOrigin;
    private bool _matrixDragging;
#if WINDOWS
    /// <summary>主动结束指针捕获时忽略 CaptureLost，否则会把松手误判为取消。</summary>
    private bool _matrixPointerEnding;
    private Point _matrixLastPos;
#endif
    private bool _matrixMoved;
    private const double PanDragThreshold = 12;

    // 系统视频 PiP：把视频面挂到 RootGrid 全屏，隐藏顶栏/底栏/工具壳
    private View? _pipVideo;
    private Element? _pipVideoParent;
    private int _pipVideoIndex = -1;
    private bool _pipPhoneTopVisible;
    private bool _pipFooterVisible;
    private bool _pipSideVisible;
    private Thickness _pipMainPadding;

    public MainPage()
    {
        InitializeComponent();
        MauiAppIcons.SetIconOnly(MenuBtn, IconCodes.Menu, 18);
        MauiAppIcons.SetIconOnly(PhoneMsgBtn, IconCodes.Message, 16);
        MauiAppIcons.SetIconOnly(AddEndpointBtn, IconCodes.Add, 16);
        _host = MauiAppHost.EnsureCreated();
#if WINDOWS
        WireWindowsScreenExtendMultiTab();
#endif
        DiscoveryList.ItemsSource = _discovery;
        TransferList.ItemsSource = _host.Transfers.Items;
        TrayBtn.IsVisible = _host.Platform.SupportsTray;
        // 触控板入口：手机（及 Android 平板）按需打开，默认不进触控板页
        TouchpadBtn.IsVisible =
            DeviceInfo.Platform == DevicePlatform.Android
            && (DeviceInfo.Idiom == DeviceIdiom.Phone || DeviceInfo.Idiom == DeviceIdiom.Tablet);
        AutoStartCheck.IsEnabled = _host.Platform.SupportsAutoStart;
        ShellNav.ItemInvoked += ShellNav_ItemInvoked;
        Loaded += OnLoaded;
        SizeChanged += OnPageSizeChanged;
        Unloaded += OnUnloaded;
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        _pageAlive = false;
        _statusTimer?.Stop();
        DismissVideoPipPresentation();
        UnwireHost();
    }

    /// <summary>
    /// 预热重活（LoadUi/矩阵/文案）。触控板空闲时调用后，点「设置」只需 Push，不再卡 3–4 秒。
    /// </summary>
    public void PrepareHeavyUi()
    {
        if (_uiPrepared) return;
        Loc.SetCulture(_host.Settings.UiLanguage);
        UiWallpaperStore.ApplyThemePolicy(
            _host.Settings,
            MauiThemeService.SupportsWallpaper(_host.Settings.UiTheme),
            switchedOntoWallpaperTheme: false);
        MauiThemeService.Apply(_host.Settings.UiTheme, this, _host.Settings.UiWallpaperPath);
        LoadUi();
        ApplyLocalizedUi();
        RefreshWallpaperUi();
        RebuildMatrix();
        PlatformLabel.Text = _host.PlatformBanner;
        WireHostOnce();
        EnsureNetworkBreadcrumb();
        BindEndpointList();
        BindableLayout.SetItemsSource(DeviceInventoryList, _deviceInventory);
        if (ConnectionEndpointStore.EnsureFromBindings(_host.Settings) > 0)
            _host.Settings.Save();
        ReloadEndpointListFromSettings();
        RefreshNetworkBreadcrumb();
        RefreshNics();
        RefreshDiscovery();
        RefreshSlotStatuses();
        if (!_initialPageChosen)
        {
            _initialPageChosen = true;
            ShowPage(0);
        }
        else
            ShowPage(_pageIndex);
        var w = Width > 1 ? Width : 400;
        ApplyResponsiveLayout(w);
        _uiPrepared = true;
    }

    private void WireHostOnce()
    {
        if (_hostWired) return;
        _hostWired = true;
        _pageAlive = true;

        _onStatusMessage = msg => RunOnUi(() => StatusLabel.Text = msg);
        _onProjectionNotice = msg => RunOnUi(async () =>
        {
            try { await DisplayAlertAsync("投影", msg, "确定"); }
            catch { /* ignore */ }
        });
        _onAppLogChanged = () => RunOnUi(() =>
        {
            if (PageLog.IsVisible && IsLogLiveMode())
                RefreshLogPageLive();
        });
        _onLayoutSynced = _ => RunOnUi(() =>
        {
            // LoadUi 会重建槽位对象，必须先丢掉进行中的拖拽引用
            AbortMatrixDragVisual();
            LoadUi();
            ApplyLocalizedUi();
            RebuildMatrix();
        });
        _onBehaviorSynced = _ => RunOnUi(() =>
        {
            LoadUi();
            ApplyLocalizedUi();
        });
        _onRemoteBindingSynced = from => RunOnUi(() =>
        {
            RefreshSlotBoundRemotes();
            RebuildMatrix();
            RefreshDiscovery();
            StatusLabel.Text = $"已同步远程投影关联 ← {from}";
        });
        _onSecurityKeySynced = from => RunOnUi(() =>
        {
            KeyEntry.Password = _host.Settings.SecurityKey ?? "";
            StatusLabel.Text = $"已同步安全密钥 ← {from}";
        });
        _onPeersUpdated = _ => RunOnUi(QueueDiscoveryRefresh);
        _onConnectionEndpointsChanged = () => RunOnUi(() =>
        {
            BindEndpointList();
            QueueDiscoveryRefresh();
        });
        _onPeerLinkChanged = (_, _, _) => RunOnUi(RefreshSlotStatuses);

        _host.StatusMessage += _onStatusMessage;
        if (_onProjectionNotice != null)
            _host.ProjectionUserNotice += _onProjectionNotice;
        AppLog.Changed += _onAppLogChanged;
        _host.LayoutSyncedFromPeer += _onLayoutSynced;
        _host.BehaviorSyncedFromPeer += _onBehaviorSynced;
        _host.RemoteBindingSyncedFromPeer += _onRemoteBindingSynced;
        _host.SecurityKeySyncedFromPeer += _onSecurityKeySynced;
        // 任何路径把设置写盘后都视为新基线：控件直改设置对象（连接配置行等）不会漏判
        _host.Settings.Saved += s => _settingsBaseline = SettingsSnapshot.Capture(s);
        _host.Connections.Discovery.PeersUpdated += _onPeersUpdated;
        _host.Connections.ConnectionEndpointsChanged += _onConnectionEndpointsChanged;
        _host.Connections.PeerLinkChanged += _onPeerLinkChanged;
        _host.ScreenExtend.HostSessionReady += OnProjectionSessionChanged;
        _host.ScreenExtend.SinkSessionReady += OnProjectionSinkReady;
        _host.ScreenExtend.SessionEnded += OnProjectionSessionEnded;
        _host.ScreenExtend.RelayChanged += OnProjectionRelayChanged;
        RegisterToolUiBridge();
        WireVideoPipBridge();
        ToolService.Instance.Catalog.Changed += OnToolsCatalogChanged;
        ToolService.Instance.InstallProgress.Changed += OnToolsCatalogChanged;
        ToolService.Instance.Workspace.Changed += OnToolsWorkspaceChanged;
        _onToolModuleStateChanged = OnToolsCatalogChanged;
        foreach (var module in ToolService.Instance.Host.All)
            module.StateChanged += _onToolModuleStateChanged;
        DeviceDisplay.MainDisplayInfoChanged += OnToolsDisplayInfoChanged;

        _statusTimer = Dispatcher.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(2);
        _statusTimer.Tick += (_, _) =>
        {
            if (_pageAlive && Handler != null)
                RefreshSlotStatuses();
        };
        RefreshPhoneProjectButton();
        // 侧栏在 Expanded(200)/Fluent(88)/Compact(56) 之间切换后，SidePane 宽度与主区让位都要重算，
        // 否则折叠后仍沿用上一档宽度，图标轨挂在 200 宽的实心栏里，两侧大片空白。
        ShellNav.LayoutModeChanged += (_, _) => ApplyResponsiveLayout(Width);
        WireMessageInbox();
    }

    private void WireMessageInbox()
    {
        try { ProjectionFeatureToast.Attach(ToastOverlayHost); } catch { /* ignore */ }
        AppMessageInbox.Shared.Changed += OnMessageInboxChanged;
        AppMessageInbox.Shared.Added += OnMessageInboxAdded;
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.OpenMessages = () =>
            MainThread.BeginInvokeOnMainThread(() => _ = OpenMessagesAsync());
        Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#endif
    }

    private void OnMessageInboxChanged(int count)
        => RunOnUi(() =>
        {
            RefreshMessageBadge(count);
#if WINDOWS
            Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(count);
#endif
        });

    private void OnMessageInboxAdded(AppMessageItem item)
        => ProjectionFeatureToast.Show(_host, item);

    private void RefreshMessageBadge(int count)
    {
        if (PhoneMsgBadge == null || PhoneMsgBadgeText == null) return;
        if (count <= 0)
        {
            PhoneMsgBadge.IsVisible = false;
            return;
        }

        PhoneMsgBadgeText.Text = count > 99 ? "99+" : count.ToString();
        PhoneMsgBadge.IsVisible = true;
    }

    private async void PhoneMsg_Clicked(object? sender, EventArgs e)
        => await OpenMessagesAsync();

    private async Task OpenMessagesAsync()
    {
        await Navigation.PushModalAsync(new NavigationPage(new AppMessagePage(_host)));
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#endif
    }

    private void WireVideoPipBridge()
    {
        OsPictureInPictureBridge.PresentVideoFullscreen = PresentVideoPipPresentation;
        OsPictureInPictureBridge.DismissVideoFullscreen = DismissVideoPipPresentation;
    }

    /// <summary>
    /// 系统 PiP 前：视频面盖到 RootGrid 最上层，只藏顶栏/底栏。
    /// 勿设 MainPane.IsVisible=false（会 Unload 工具页，退出 PiP 后面包屑被清掉）。
    /// </summary>
    private bool PresentVideoPipPresentation(View video)
    {
        if (!OperatingSystem.IsAndroid()) return false;
        if (_pipVideo is not null)
            return ReferenceEquals(_pipVideo, video);

        try
        {
            _pipVideo = video;
            _pipVideoParent = video.Parent;
            _pipVideoIndex = -1;
            if (video.Parent is Layout layout)
            {
                _pipVideoIndex = layout.Children.IndexOf(video);
                layout.Children.Remove(video);
            }
            else if (video.Parent is Border border && ReferenceEquals(border.Content, video))
                border.Content = null;
            else if (video.Parent is ContentView cv && ReferenceEquals(cv.Content, video))
                cv.Content = null;
            else
            {
                _pipVideo = null;
                _pipVideoParent = null;
                return false;
            }

            _pipPhoneTopVisible = PhoneTopBar.IsVisible;
            _pipFooterVisible = FooterBar.IsVisible;
            _pipSideVisible = SidePane.IsVisible;
            _pipMainPadding = MainPane.Padding;

            PhoneTopBar.IsVisible = false;
            FooterBar.IsVisible = false;
            SidePane.IsVisible = false;
            NavScrim.IsVisible = false;
            // MainPane 保持可见：工具面包屑/工作区不卸载
            MainPane.Padding = new Thickness(0);

            video.HorizontalOptions = LayoutOptions.Fill;
            video.VerticalOptions = LayoutOptions.Fill;
            video.BackgroundColor = Colors.Black;
            Grid.SetRow(video, 0);
            Grid.SetRowSpan(video, 2);
            video.ZIndex = 200;
            RootGrid.Children.Add(video);
            return true;
        }
        catch
        {
            DismissVideoPipPresentation();
            return false;
        }
    }

    private void DismissVideoPipPresentation()
    {
        var video = _pipVideo;
        var parent = _pipVideoParent;
        var index = _pipVideoIndex;
        _pipVideo = null;
        _pipVideoParent = null;
        _pipVideoIndex = -1;

        if (video is not null)
        {
            try
            {
                if (ReferenceEquals(video.Parent, RootGrid))
                    RootGrid.Children.Remove(video);
                else if (video.Parent is Layout rootLay)
                    rootLay.Children.Remove(video);
            }
            catch { /* ignore */ }

            try
            {
                if (parent is Layout layout)
                {
                    if (layout.Children.IndexOf(video) < 0)
                    {
                        var idx = index < 0 ? layout.Children.Count : Math.Clamp(index, 0, layout.Children.Count);
                        layout.Children.Insert(idx, video);
                    }
                }
                else if (parent is Border border)
                    border.Content = video;
                else if (parent is ContentView cv)
                    cv.Content = video;
            }
            catch { /* ignore */ }

            video.ZIndex = 0;
            Grid.SetRow(video, 0);
            Grid.SetRowSpan(video, 1);
        }

        try
        {
            PhoneTopBar.IsVisible = _pipPhoneTopVisible;
            FooterBar.IsVisible = _pipFooterVisible;
            SidePane.IsVisible = _pipSideVisible;
            MainPane.IsVisible = true;
            MainPane.Padding = _pipMainPadding;
        }
        catch { /* ignore */ }

        // PiP 往返后立刻刷一次，再延迟一帧：缩窗时量宽失败的面包屑需在全屏布局后重建
        void restoreToolsNav()
        {
            try
            {
                if (PageTools.IsVisible)
                    RefreshToolsWorkspace();
            }
            catch (Exception ex)
            {
                AppLog.Warn("PiP 还原工具面包屑失败: " + ex.Message);
            }
        }

        restoreToolsNav();
        Dispatcher.Dispatch(restoreToolsNav);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), restoreToolsNav);
    }

    private void OnProjectionSessionChanged()
        => RunOnUi(() =>
        {
            RefreshPhoneProjectButton();
            OnDeviceProjectSessionEndedIfNeeded();
            RefreshDiscovery();
        });

    /// <summary>从机画面已接通。只刷新标记，不能当成会话结束去拆临时连接。</summary>
    private void OnProjectionSinkReady(string? peer)
        => RunOnUi(() =>
        {
            RememberDeviceProjectMediaPeer(peer);
            RefreshPhoneProjectButton();
            RefreshDiscovery();
        });

    private void OnProjectionSessionEnded(string? peer)
        => RunOnUi(() =>
        {
            RefreshPhoneProjectButton();
            OnDeviceProjectSessionEndedIfNeeded(peer);
            RefreshDiscovery();
        });

    /// <summary>中继建立/拆除：只刷标题栏，勿清设备管理「投影中」标记。</summary>
    private void OnProjectionRelayChanged()
        => RunOnUi(() =>
        {
            RefreshPhoneProjectButton();
            RefreshDiscovery();
        });

    private void OnToolsCatalogChanged()
        => RunOnUi(RefreshToolsPage);

    private void UnwireHost()
    {
        if (!_hostWired) return;
        _hostWired = false;

        AppMessageInbox.Shared.Changed -= OnMessageInboxChanged;
        AppMessageInbox.Shared.Added -= OnMessageInboxAdded;
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.OpenMessages = null;
#endif

        if (_onStatusMessage != null)
            _host.StatusMessage -= _onStatusMessage;
        if (_onProjectionNotice != null)
            _host.ProjectionUserNotice -= _onProjectionNotice;
        if (_onAppLogChanged != null)
            AppLog.Changed -= _onAppLogChanged;
        if (_onLayoutSynced != null)
            _host.LayoutSyncedFromPeer -= _onLayoutSynced;
        if (_onBehaviorSynced != null)
            _host.BehaviorSyncedFromPeer -= _onBehaviorSynced;
        if (_onRemoteBindingSynced != null)
            _host.RemoteBindingSyncedFromPeer -= _onRemoteBindingSynced;
        if (_onSecurityKeySynced != null)
            _host.SecurityKeySyncedFromPeer -= _onSecurityKeySynced;
        if (_onPeersUpdated != null)
            _host.Connections.Discovery.PeersUpdated -= _onPeersUpdated;
        if (_onConnectionEndpointsChanged != null)
            _host.Connections.ConnectionEndpointsChanged -= _onConnectionEndpointsChanged;
        if (_onPeerLinkChanged != null)
            _host.Connections.PeerLinkChanged -= _onPeerLinkChanged;
        _host.ScreenExtend.HostSessionReady -= OnProjectionSessionChanged;
        _host.ScreenExtend.SinkSessionReady -= OnProjectionSinkReady;
        _host.ScreenExtend.SessionEnded -= OnProjectionSessionEnded;
        _host.ScreenExtend.RelayChanged -= OnProjectionRelayChanged;
        ToolService.Instance.Catalog.Changed -= OnToolsCatalogChanged;
        ToolService.Instance.InstallProgress.Changed -= OnToolsCatalogChanged;
        ToolService.Instance.Workspace.Changed -= OnToolsWorkspaceChanged;
        if (_onToolModuleStateChanged != null)
        {
            foreach (var module in ToolService.Instance.Host.All)
                module.StateChanged -= _onToolModuleStateChanged;
            _onToolModuleStateChanged = null;
        }
        DeviceDisplay.MainDisplayInfoChanged -= OnToolsDisplayInfoChanged;

        OsPictureInPictureBridge.PresentVideoFullscreen = null;
        OsPictureInPictureBridge.DismissVideoFullscreen = null;

        _onStatusMessage = null;
        _onProjectionNotice = null;
        _onAppLogChanged = null;
        _onLayoutSynced = null;
        _onBehaviorSynced = null;
        _onRemoteBindingSynced = null;
        _onSecurityKeySynced = null;
        _onPeersUpdated = null;
        _onConnectionEndpointsChanged = null;
        _onPeerLinkChanged = null;
    }

    /// <summary>关闭窗体后平台主线程可能不可用；先判断存活再调度，并吞掉关闭期异常。</summary>
    private void RunOnUi(Action action)
    {
        if (!_pageAlive || Handler is null) return;
        try
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!_pageAlive || Handler is null) return;
                try { action(); }
                catch (ObjectDisposedException) { /* ignore */ }
                catch (InvalidOperationException) { /* ignore */ }
            });
        }
        catch (ObjectDisposedException) { /* ignore */ }
        catch (InvalidOperationException) { /* ignore */ }
    }

    private async void OnLoaded(object? sender, EventArgs e)
    {
        // 未预热则在此补齐；已预热则跳过重活，只刷新状态
        if (!_uiPrepared)
            PrepareHeavyUi();
        else
        {
            RefreshSlotStatuses();
            RefreshDiscovery();
        }

        try
        {
            await _host.StartAsync();
            StatusLabel.Text = Loc.T("Status.Listening", $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}");
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            StatusLabel.Text =
                $"网络启动失败（{ex.SocketErrorCode}）。端口可能被占用：请退出同机其它玄鸟，或更换 TCP/发现端口后点「应用」。";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"网络启动失败：{ex.Message}";
        }

        // 对齐 Win：启动即挂托盘；--autostart 时隐藏主窗（后台已连接）
        if (_host.Platform.SupportsTray)
        {
            EnsureDesktopTray();
#if WINDOWS
            if (FlyScreen.Helpers.AutoStartHelper.IsAutostartLaunch(Environment.GetCommandLineArgs()))
            {
                StatusLabel.Text =
                    Loc.T("Status.AutoStarted", $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}");
                _host.Platform.HideToBackground(
                    showMain: () => { },
                    reconnect: () => _ = _host.Connections.ReconnectNowAsync(),
                    project: () => MainThread.BeginInvokeOnMainThread(() => _ = OpenProjectionFromTrayAsync()),
                    about: () => MainThread.BeginInvokeOnMainThread(() => ShowPage(5)),
                    exit: RequestAppExit,
                    projectPhase: () => ProjectionUi.Resolve(_host.ScreenExtend),
                    toolShortcuts: BuildTrayToolShortcutActions);
            }
#endif
        }

        _statusTimer?.Start();

        if (_host.Settings.CheckUpdatesOnStartup)
            _ = CheckUpdatesOnStartupQuietAsync();

#if WINDOWS
        // 非管理员点「重置服务」后提权重启：自动继续重置
        if (WindowsElevation.HasArg(WindowsElevation.ResetGuardArg)
            && FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
            _ = RunHelpResetServiceAsync(promptElevate: false);
#endif
    }

    private async Task CheckUpdatesOnStartupQuietAsync()
    {
        try
        {
            var result = await _helpUpdater.CheckAsync().ConfigureAwait(true);
            if (result is { Success: true, UpdateAvailable: true })
            {
                StatusLabel.Text = $"发现新版本 {result.RemoteVersion}，可在「帮助」中自动更新";
                _helpLastCheck = result;
                _helpUpdateReady = true;
                RefreshHelpToolbarLabels();
            }
        }
        catch
        {
            // 静默忽略
        }
    }

    private void EnsureDesktopTray()
    {
        if (!_host.Platform.SupportsTray) return;
#if WINDOWS
        if (_host.Platform is Platforms.Windows.WindowsMauiPlatformServices winPlat)
        {
            winPlat.AfterSwitchHotkeyModeChanged = () =>
            {
                var mode = _host.Settings.SwitchHotkeyMode;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    HotF.IsChecked = mode == 0;
                    HotNum.IsChecked = mode == 1;
                    HotOff.IsChecked = mode == 2;
                });
                _ = _host.BroadcastBehaviorSyncAsync();
            };
        }
#endif
        _host.Platform.EnsureTray(
            showMain: () => { },
            reconnect: () => _ = _host.Connections.ReconnectNowAsync(),
            project: () => MainThread.BeginInvokeOnMainThread(() => _ = OpenProjectionFromTrayAsync()),
            about: () => MainThread.BeginInvokeOnMainThread(() => ShowPage(5)),
            exit: RequestAppExit,
            projectPhase: () => ProjectionUi.Resolve(_host.ScreenExtend),
            toolShortcuts: BuildTrayToolShortcutActions);
    }

    private IReadOnlyList<(string Label, Action Action, byte[]? IconPng)> BuildTrayToolShortcutActions()
    {
        var list = new List<(string Label, Action Action, byte[]? IconPng)>();
        foreach (var item in TrayToolsMenu.BuildItems())
        {
            var toolId = item.ToolId;
            list.Add((item.Label, () => MainThread.BeginInvokeOnMainThread(() =>
            {
                ShowPage(9);
                var row = TrayToolsMenu.ResolveRow(toolId);
                if (row != null)
                    _ = HandleToolActionAsync(row, primary: true);
            }), TrayToolsMenu.TryGetIconPng(item.IconKey)));
        }

        return list;
    }

    /// <summary>托盘「关于」：显示关于页。</summary>
    public void ShowAboutFromTray() => ShowPage(5);

    /// <summary>托盘「投影」：与主界面投影按钮同一流程。</summary>
    public Task OpenProjectionFromTrayAsync() => RunProjectionEntryAsync();

    private static void RequestAppExit()
    {
#if WINDOWS
        Platforms.Windows.MauiCloseToTray.RequestExit();
#else
        try { ProgramService.Instance.Runner.StopAllForShutdown(); }
        catch { /* ignore */ }
        Application.Current?.Quit();
#endif
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _pageAlive = true;
        // Unloaded 会反订阅；再次显示时补回
        if (!_hostWired && _uiPrepared)
            WireHostOnce();
        // 工具模态（共享设备等）关闭后主页重现：按真宽恢复侧栏，避免弹层期间被误切成抽屉
        ApplyResponsiveLayout(Width);
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        if (!_hostWired) return;
        _statusTimer?.Start();
        RefreshSlotStatuses();
        RefreshDiscovery();
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
        => ApplyResponsiveLayout(Width);

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0) return;

        // 模态弹层期间主页常被错误量成窄宽；若此时切抽屉，关弹窗后侧栏不会自动回来
        try
        {
            if (Navigation?.ModalStack?.Count > 0)
                return;
        }
        catch
        {
            // ignore
        }

        var metrics = MauiUiProfile.Resolve(width, Height);
        _ui = metrics;
        var compact = metrics.CompactNav;
        _compactLayout = compact;

        PhoneTopBar.IsVisible = compact;
        if (!compact)
            _navOpen = false;

        // 侧栏宽度由控件库 GalleryNav 的 LayoutMode 决定（Expanded/Fluent/Compact）
        var paneWidth = ShellNav.PaneWidth;
        SidePane.WidthRequest = compact ? Math.Max(paneWidth, 240) : paneWidth;
        SidePane.IsVisible = !compact || _navOpen;
        NavScrim.IsVisible = compact && _navOpen;
        // 自定义壁纸 + 窄屏抽屉：侧栏实心，避免菜单透出主内容
        MauiThemeService.ApplyDrawerSurface(SidePane, opaque: compact && _navOpen);

        // 宽屏：主区左侧让出固定侧栏；窄屏主区全宽
        MainPane.Margin = compact ? new Thickness(0) : new Thickness(paneWidth, 0, 0, 0);
        MainPane.Padding = new Thickness(metrics.PagePad);

        ApplyUiChrome(metrics);
        ApplyPageHints(metrics);
        ApplyLayoutActionsPlacement(compact);
        ApplyOptionsPlacement(compact);
        EnsureOptionsScrollPolicy();
        ApplyXferToolbarLabels(iconOnly: compact || width < 640 || metrics.Kind == MauiUiProfileKind.PhoneLandscape);
        ApplyProgListColumns();
        ApplyXferListColumns();
        ApplyConnConfigListColumns();
        ApplyDeviceListColumns();
        if (PageTools.IsVisible)
            RefreshToolsPage();
    }

    /// <summary>顶栏 / 底栏 / 卡片边距 / 标题字号：按档位收紧，Desktop 保持原值。</summary>
    private void ApplyUiChrome(MauiUiMetrics m)
    {
        if (PhoneTopBar != null)
        {
            PhoneTopBar.HeightRequest = m.TopBarH;
            PhoneTopBar.Padding = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(2, 0, 6, 0)
                : new Thickness(4, 0, 8, 0);
        }

        if (MenuBtn != null)
        {
            MenuBtn.WidthRequest = m.TopBarBtn;
            MenuBtn.MinimumWidthRequest = m.TopBarBtn;
            MenuBtn.HeightRequest = m.TopBarBtn;
        }

        if (PhoneMsgBtn != null)
        {
            PhoneMsgBtn.WidthRequest = m.TopBarBtn;
            PhoneMsgBtn.MinimumWidthRequest = m.TopBarBtn;
            PhoneMsgBtn.HeightRequest = m.TopBarBtn;
        }

        if (PhoneMsgBtn?.Parent is Grid msgHost)
        {
            msgHost.WidthRequest = m.TopBarBtn;
            msgHost.HeightRequest = m.TopBarBtn;
        }

        if (PhoneProjectBtn != null)
            PhoneProjectBtn.HeightRequest = Math.Max(28, m.TopBarBtn - 4);

        if (PhoneTitleLabel != null)
            PhoneTitleLabel.FontSize = m.Kind == MauiUiProfileKind.PhoneLandscape ? 14 : 16;

        if (FooterBar != null)
            FooterBar.Margin = new Thickness(0, m.FooterMarginTop, 0, 0);

        foreach (var btn in new[] { ApplyBtn, ExitBtn, TrayBtn })
        {
            if (btn == null) continue;
            btn.HeightRequest = m.FooterBtnH;
            btn.MinimumWidthRequest = m.FooterMinW;
            btn.Padding = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(12, 0)
                : new Thickness(16, 0);
        }

        ApplyCardPad(PageBasic, m.CardPad);
        ApplyCardPad(PageSecurity, m.CardPad);
        ApplyCardPad(PanelConnConfig, m.CardPad);
        ApplyCardPad(PanelDeviceMgmt, m.CardPad);
        ApplyCardPad(PageTransfer, m.CardPad);
        ApplyCardPad(PagePrograms, m.CardPad);
        ApplyCardPad(PageTools, m.CardPad);
        ApplyCardPad(PageAbout, m.CardPad);
        ApplyCardPad(PageHelp, m.CardPad);

        SetTitleFont(LayoutTitleText, m.TitleFont);
        SetTitleFont(SecurityTitleText, m.TitleFont);
        SetTitleFont(ConnConfigTitleText, m.TitleFont);
        SetTitleFont(DiscoveryTitleText, m.TitleFont);
        SetTitleFont(XferTitleText, m.TitleFont);
        SetTitleFont(ProgTitleText, m.TitleFont);
        SetTitleFont(ToolsTitleText, m.TitleFont);

        if (ToolsShortcutHost != null)
        {
            // 矮屏压缩快捷栏占位，把高度让给工具列表
            ToolsShortcutHost.MinimumHeightRequest = m.Kind == MauiUiProfileKind.PhoneLandscape ? 40 : 72;
            ToolsShortcutHost.Margin = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(0, 0, 0, 4)
                : new Thickness(0, 0, 0, 12);
        }

        if (RefreshDiscoveryBtn != null)
        {
            RefreshDiscoveryBtn.HeightRequest = m.ConnBtn;
            RefreshDiscoveryBtn.WidthRequest = -1;
        }
    }

    private static void ApplyCardPad(VisualElement? host, double pad)
    {
        if (host == null) return;
        if (host is Border b)
        {
            b.Padding = pad;
            return;
        }

        if (host is not IVisualTreeElement vte) return;
        foreach (var child in vte.GetVisualChildren())
        {
            if (child is Border { StrokeThickness: >= 1 } border && border.Padding.Left >= 8)
            {
                border.Padding = new Thickness(pad);
                return;
            }
        }
    }

    private static void SetTitleFont(Label? label, double size)
    {
        if (label != null)
            label.FontSize = size;
    }

    private void ApplyPageHints(MauiUiMetrics m)
    {
        var show = m.ShowPageHints;
        SetHint(LayoutHintText, show, m.HintFont);
        SetHint(SecurityHintText, show, m.HintFont);
        SetHint(SecuritySyncHintText, show && m.Kind != MauiUiProfileKind.PhoneLandscape, m.HintFont);
        SetHint(ConnConfigHintText, show, m.HintFont);
        SetHint(DiscoveryHintText, show, m.HintFont);
        SetHint(XferHintText, show, m.HintFont);
        SetHint(ProgHintText, show, m.HintFont);
        SetHint(ToolsHintText, show, m.HintFont);
        SetHint(LogHintText, show, m.HintFont);
    }

    private static void SetHint(Label? label, bool show, double font)
    {
        if (label == null) return;
        label.IsVisible = show;
        label.FontSize = font;
    }

    /// <summary>连接配置列宽按 UiProfile（含平板 compact），不再仅限 Phone Idiom。</summary>
    private void ApplyConnConfigListColumns()
    {
        if (ConnListHeaderGrid == null || NicRowGrid == null || RefreshNicsBtn == null)
            return;

        var m = _ui;
        var dense = m.Kind != MauiUiProfileKind.Desktop;
        var typeW = m.ConnTypeCol;
        var opW = m.ConnOpCol;
        var spacing = m.ConnSpacing;
        var pad = m.ConnPad;
        var btn = m.ConnBtn;
        var gap = m.ConnGap;
        var cols = new ColumnDefinitionCollection
        {
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        };

        ConnListHeaderGrid.ColumnDefinitions = cols;
        ConnListHeaderGrid.ColumnSpacing = spacing;
        ConnListHeaderGrid.Padding = dense ? new Thickness(8, 6) : new Thickness(12, 8);

        NicRowGrid.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        };
        NicRowGrid.ColumnSpacing = spacing;
        if (NicRowBorder != null)
            NicRowBorder.Padding = pad;

        NicTitleText.FontSize = dense ? 12 : 14;
        NicTitleText.HorizontalOptions = dense ? LayoutOptions.Fill : LayoutOptions.Center;

        RefreshNicsBtn.WidthRequest = opW;
        RefreshNicsBtn.MinimumWidthRequest = dense ? opW : 28;
        RefreshNicsBtn.HeightRequest = dense ? btn : 28;

        if (AddEndpointBtn != null)
        {
            AddEndpointBtn.WidthRequest = dense ? Math.Max(32, btn + 4) : 96;
            AddEndpointBtn.HeightRequest = dense ? btn : 28;
            AddEndpointBtn.MinimumWidthRequest = dense ? btn : 28;
        }

        if (EndpointList == null) return;
        foreach (var child in EndpointList.Children)
            ApplyConnEndpointRowLayout(child, dense, typeW, opW, spacing, pad, btn, gap);
    }

    private static void ApplyConnEndpointRowLayout(
        IView child,
        bool dense,
        double typeW,
        double opW,
        double spacing,
        Thickness pad,
        double phoneBtn,
        double phoneGap)
    {
        if (child is not Border border) return;
        border.Padding = pad;
        if (border.Content is not Grid root) return;

        root.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        };
        root.ColumnSpacing = spacing;

        foreach (var el in root.Children)
        {
            if (el is Picker kindPicker && kindPicker.ClassId == "ConnKindPicker")
            {
                kindPicker.FontSize = dense ? 12 : 14;
                kindPicker.HorizontalOptions = LayoutOptions.Fill;
            }
            else if (el is Grid statusRow && statusRow.ClassId == "ConnStatusRow")
            {
                // 窄档：状态与「作为中继节点」占满整行；桌面仍贴在地址列下
                if (dense)
                {
                    Grid.SetColumn(statusRow, 0);
                    Grid.SetColumnSpan(statusRow, 3);
                }
                else
                {
                    Grid.SetColumn(statusRow, 1);
                    Grid.SetColumnSpan(statusRow, 1);
                }
            }
            else if (el is Grid opGrid && opGrid.ClassId == "ConnOpGrid")
            {
                if (dense)
                {
                    opGrid.ColumnDefinitions = new ColumnDefinitionCollection
                    {
                        new(new GridLength(phoneBtn)),
                        new(new GridLength(phoneGap)),
                        new(new GridLength(phoneBtn))
                    };
                }
                else
                {
                    opGrid.ColumnDefinitions = new ColumnDefinitionCollection
                    {
                        new(GridLength.Star),
                        new(new GridLength(6)),
                        new(GridLength.Star)
                    };
                }

                foreach (var cell in opGrid.Children)
                {
                    if (cell is not Grid cellGrid || cellGrid.ClassId != "ConnOpCell")
                        continue;
                    if (dense)
                    {
                        cellGrid.WidthRequest = phoneBtn;
                        cellGrid.HeightRequest = phoneBtn;
                    }
                    else
                    {
                        cellGrid.ClearValue(VisualElement.WidthRequestProperty);
                        cellGrid.ClearValue(VisualElement.HeightRequestProperty);
                    }

                    foreach (var inner in cellGrid.Children)
                    {
                        if (inner is not Button opBtn || opBtn.ClassId != "ConnOpBtn")
                            continue;
                        if (dense)
                        {
                            opBtn.WidthRequest = phoneBtn;
                            opBtn.HeightRequest = phoneBtn;
                            opBtn.MinimumWidthRequest = phoneBtn;
                        }
                        else
                        {
                            opBtn.ClearValue(VisualElement.WidthRequestProperty);
                            opBtn.HeightRequest = 28;
                            opBtn.MinimumWidthRequest = 28;
                        }
                    }
                }
            }
        }
    }

    /// <summary>设备管理表：按档隐藏次要列、收窄操作列。</summary>
    private void ApplyDeviceListColumns()
    {
        if (DevListHeaderGrid == null) return;
        var m = _ui;
        var cols = BuildDeviceColumns(m);
        var pad = m.Kind == MauiUiProfileKind.Desktop
            ? new Thickness(12, 8)
            : new Thickness(8, 6);

        DevListHeaderGrid.ColumnDefinitions = cols;
        DevListHeaderGrid.Padding = pad;
        if (DevColKind != null) DevColKind.IsVisible = !m.DevHideKind;
        if (DevColAddr != null) DevColAddr.IsVisible = !m.DevHideAddr;
        if (DevColStatus != null) DevColStatus.IsVisible = !m.DevHideStatus;
        if (DevColOp != null) DevColOp.IsVisible = true;

        if (DeviceInventoryList == null) return;
        foreach (var child in DeviceInventoryList.Children)
            ApplyDeviceRowColumns(child, cols, pad, m);
    }

    private static ColumnDefinitionCollection BuildDeviceColumns(MauiUiMetrics m)
    {
        if (m.Kind == MauiUiProfileKind.Desktop)
        {
            return
            [
                new(new GridLength(1.4, GridUnitType.Star)),
                new(new GridLength(70)),
                new(new GridLength(1.2, GridUnitType.Star)),
                new(new GridLength(1.6, GridUnitType.Star)),
                new(new GridLength(96))
            ];
        }

        // 名称* / 类型 / 地址 / 状态 / 操作；隐藏列宽为 0
        var kind = m.DevHideKind ? 0d : 56d;
        var addr = m.DevHideAddr ? 0d : 72d;
        var status = m.DevHideStatus ? 0d : (m.DevStatusCol > 0 ? m.DevStatusCol : 96d);
        return
        [
            new(GridLength.Star),
            new(new GridLength(kind)),
            new(new GridLength(addr)),
            new(new GridLength(status)),
            new(new GridLength(m.DevOpCol))
        ];
    }

    private static void ApplyDeviceRowColumns(IView child, ColumnDefinitionCollection cols, Thickness pad, MauiUiMetrics m)
    {
        if (child is not VerticalStackLayout stack) return;
        foreach (var part in stack.Children)
        {
            if (part is not Grid row) continue;
            row.ColumnDefinitions = CloneColumns(cols);
            row.Padding = pad.Left == 12 ? new Thickness(12, 10) : new Thickness(pad.Left, 6);
            if (row.Children.Count < 5) continue;
            if (row.Children[1] is VisualElement kind) kind.IsVisible = !m.DevHideKind;
            if (row.Children[2] is VisualElement addr) addr.IsVisible = !m.DevHideAddr;
            if (row.Children[3] is VisualElement status) status.IsVisible = !m.DevHideStatus;
        }
    }

    private static ColumnDefinitionCollection CloneColumns(ColumnDefinitionCollection src)
    {
        var copy = new ColumnDefinitionCollection();
        foreach (var c in src)
            copy.Add(new ColumnDefinition(c.Width));
        return copy;
    }

    // 方向 / 文件名 / 状态 / 操作必显；窄屏先藏大小，再藏对端；状态与操作固定窄宽
    /// <summary>WinUI CollectionView 滚动条叠在内容上，列宽计算预留沟槽避免挡住操作列。</summary>
    private const double ListScrollGutter = 18;
    private const double XferWDir = 40;
    private const double XferWStatus = 52;
    private const double XferWAction = 36;
    private const double XferWPeerPref = 72;
    private const double XferWSizePref = 56;
    private const double XferWNameMin = 64;
    private const double XferColSpacing = 4;


    private void TransferListHost_SizeChanged(object? sender, EventArgs e)
        => ApplyXferListColumns();

    private void XferToolBarHost_SizeChanged(object? sender, EventArgs e)
    {
        if (XferToolBarHost == null || Width <= 1) return;
        var forceIcon = _compactLayout || Width < 640
                        || _ui.Kind == MauiUiProfileKind.PhoneLandscape
                        || (XferToolBarHost.Width > 1 && XferToolBarHost.Width < 420);
        ApplyXferToolbarLabels(forceIcon);
    }

    /// <summary>传输按钮组：文字由控件库 ButtonGroup/Button 自适应换行，这里只刷新文案。</summary>
    private void ApplyXferToolbarLabels(bool iconOnly)
    {
        if (DirectTransferBtn == null) return;

        DirectTransferBtn.Header = Loc.T("Xfer.Direct");
        OpenInboxBtn.Header = Loc.T("Xfer.OpenInbox");
        ReceiveClipboardBtn.Header = Loc.T("Xfer.ReceiveClipboard");
        ClearTransfersBtn.Header = Loc.T("Xfer.ClearDone");

        ToolTipProperties.SetText(DirectTransferBtn, Loc.T("Xfer.Direct"));
        ToolTipProperties.SetText(OpenInboxBtn, Loc.T("Xfer.OpenInbox"));
        ToolTipProperties.SetText(ReceiveClipboardBtn, Loc.T("Xfer.ReceiveClipboard"));
        ToolTipProperties.SetText(ClearTransfersBtn, Loc.T("Xfer.ClearDone"));
    }

    /// <summary>列宽之和≈容器宽；文件名优先，不够时藏大小再藏对端；状态/操作固定。</summary>
    private void ApplyXferListColumns()
    {
        if (TransferListHost == null || TransferListHeader == null) return;

        var hostW = TransferListHost.Width;
        if (hostW < 40)
        {
            var pageW = Width > 0 ? Width : 360;
            hostW = Math.Max(240, pageW - (_compactLayout ? 48 : 168 + 48));
        }

        hostW = Math.Max(40, hostW - ListScrollGutter);

        // 必显：方向 + 状态 + 操作 + 5 段间距；余量给文件名（+可选对端/大小）
        var must = XferWDir + XferWStatus + XferWAction + XferColSpacing * 5;
        var rest = hostW - must;

        double peerW;
        double sizeW;
        double nameW;
        if (rest < XferWNameMin)
        {
            peerW = 0;
            sizeW = 0;
            nameW = Math.Max(48, rest);
        }
        else if (rest < XferWNameMin + XferWPeerPref)
        {
            // 仅文件名（+尽量一点对端也不给，保证名称）
            peerW = 0;
            sizeW = 0;
            nameW = rest;
        }
        else if (rest < XferWNameMin + XferWPeerPref + XferWSizePref)
        {
            // 有对端，藏大小
            peerW = XferWPeerPref;
            sizeW = 0;
            nameW = rest - peerW;
        }
        else
        {
            peerW = XferWPeerPref;
            sizeW = XferWSizePref;
            nameW = rest - peerW - sizeW;
        }

        var used = XferWDir + nameW + peerW + sizeW + XferWStatus + XferWAction + XferColSpacing * 5;
        if (used < hostW)
            nameW += hostW - used;
        else if (used > hostW + 0.5)
            nameW = Math.Max(48, nameW - (used - hostW));

        var widths = new[] { XferWDir, nameW, peerW, sizeW, XferWStatus, XferWAction };
        TransferListRowView.SharedColWidths = widths;

        TransferListHeader.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(widths[0])),
            new(new GridLength(widths[1])),
            new(new GridLength(widths[2])),
            new(new GridLength(widths[3])),
            new(new GridLength(widths[4])),
            new(new GridLength(widths[5])),
        };
        ColPeer.IsVisible = peerW > 1;
        ColSize.IsVisible = sizeW > 1;
        ColStatus.IsVisible = true;
        ColOption.IsVisible = true;

        foreach (var row in FindXferRows(TransferList))
            row.ApplySharedWidths();
    }

    private static IEnumerable<TransferListRowView> FindXferRows(IView? root)
    {
        if (root is TransferListRowView row)
        {
            yield return row;
            yield break;
        }
        if (root is not IVisualTreeElement vte) yield break;
        foreach (var child in vte.GetVisualChildren())
        {
            if (child is not IView v) continue;
            foreach (var r in FindXferRows(v))
                yield return r;
        }
    }

    // 勾选 / 语言 / 状态 / 操作 必显；窄屏只可隐藏大小
    private const double ProgWCheck = 32;
    private const double ProgWStatus = 56;
    private const double ProgWActions = 64; // ▶ + ⋮
    private const double ProgWLangMin = 72;
    private const double ProgWLangPref = 88;
    private const double ProgWSizePref = 56;
    private const double ProgWNameMin = 56;
    private const double ProgColSpacing = 4;

    private void ProgListHost_SizeChanged(object? sender, EventArgs e)
        => ApplyProgListColumns();

    /// <summary>列宽之和严格等于容器宽；语言不隐藏，不够宽时只藏大小。</summary>
    private void ApplyProgListColumns()
    {
        if (ProgListHost == null || ProgListHeader == null) return;

        var hostW = ProgListHost.Width;
        if (hostW < 40)
        {
            var pageW = Width > 0 ? Width : 360;
            hostW = Math.Max(260, pageW - (_compactLayout ? 48 : 168 + 48));
        }

        hostW = Math.Max(40, hostW - ListScrollGutter);

        // 必显：勾选 + 语言 + 状态 + 操作 + 间距
        var must = ProgWCheck + ProgWLangMin + ProgWStatus + ProgWActions + ProgColSpacing * 5;
        var rest = hostW - must; // 留给名称（+可选大小）及语言加宽

        double langW = ProgWLangMin;
        double sizeW;
        double nameW;
        if (rest < ProgWNameMin)
        {
            // 极窄：压缩名称，仍保留语言
            sizeW = 0;
            nameW = Math.Max(40, rest);
        }
        else if (rest < ProgWNameMin + ProgWSizePref + (ProgWLangPref - ProgWLangMin))
        {
            // 中等：隐藏大小；余量给名称，语言尽量加到 pref
            sizeW = 0;
            var extra = rest - ProgWNameMin;
            var langBoost = Math.Min(ProgWLangPref - ProgWLangMin, Math.Max(0, extra));
            langW = ProgWLangMin + langBoost;
            nameW = rest - langBoost;
        }
        else
        {
            langW = ProgWLangPref;
            sizeW = ProgWSizePref;
            nameW = rest - sizeW - (ProgWLangPref - ProgWLangMin);
        }

        var used = ProgWCheck + nameW + langW + sizeW + ProgWStatus + ProgWActions + ProgColSpacing * 5;
        if (used < hostW)
            nameW += hostW - used;
        else if (used > hostW + 0.5)
            nameW = Math.Max(40, nameW - (used - hostW));

        var widths = new[] { ProgWCheck, nameW, langW, sizeW, ProgWStatus, ProgWActions };
        ProgListRowView.SharedColWidths = widths;

        ProgListHeader.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(widths[0])),
            new(new GridLength(widths[1])),
            new(new GridLength(widths[2])),
            new(new GridLength(widths[3])),
            new(new GridLength(widths[4])),
            new(new GridLength(widths[5])),
        };
        ProgColLang.IsVisible = true;
        ProgColSize.IsVisible = sizeW > 1;
        ProgColStatus.IsVisible = true;
        ProgColActions.IsVisible = true;

        foreach (var row in FindProgRows(ProgList))
            row.ApplySharedWidths();
    }

    private static IEnumerable<ProgListRowView> FindProgRows(IView? root)
    {
        if (root is ProgListRowView row)
        {
            yield return row;
            yield break;
        }
        if (root is not IVisualTreeElement vte) yield break;
        foreach (var child in vte.GetVisualChildren())
        {
            if (child is not IView childView) continue;
            foreach (var r in FindProgRows(childView))
                yield return r;
        }
    }

    internal async Task ProgRowStartAsync(UserProgram prog)
        => await ProgRowToggleAsync(prog);

    /// <summary>行内启停切换：未运行→启动，运行中→停止；图标随状态更新。</summary>
    internal async Task ProgRowToggleAsync(UserProgram prog)
    {
        var runner = ProgramService.Instance.Runner;
        var stop = runner.IsRunning(prog.Id)
                   || prog.RuntimeStatus is ProgramStatus.Running or ProgramStatus.Stopping;
        try
        {
            if (stop) await runner.StopAsync(prog);
            else await runner.StartAsync(prog);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(stop ? Loc.T("Prog.ActStop") : Loc.T("Prog.ActStart"), ex.Message, "OK");
        }
        RefreshProgramsPage();
    }

    /// <summary>在 ⋮ 按钮旁弹出锚定菜单（非全屏 Modal）。</summary>
    internal void ProgRowMoreAsync(UserProgram prog, View anchor)
    {
        _progMoreTarget = prog;
        MauiAppIcons.SetIconButton(ProgMoreEditBtn, IconCodes.Edit, Loc.T("Prog.ActEdit"));
        MauiAppIcons.SetIconButton(ProgMoreLogBtn, IconCodes.Menu, Loc.T("Prog.ActLog"));
        MauiAppIcons.SetIconButton(ProgMoreShareBtn, IconCodes.Upload, Loc.T("Prog.ActShare"));
        MauiAppIcons.SetIconButton(ProgMoreSettingsBtn, IconCodes.Settings, Loc.T("Prog.ActSettings"));
        MauiAppIcons.SetIconButton(ProgMoreDeleteBtn, IconCodes.Close, Loc.T("Prog.ActDelete"));
        ProgMoreDeleteBtn.IsVisible = prog is not { IsBuiltin: true };

        // 先 Invisible 定位，避免 (0,0)→锚点 闪现
        ProgMoreFlyout.Opacity = 0;
        ProgMoreFlyout.TranslationX = 0;
        ProgMoreFlyout.TranslationY = 0;
        ProgMoreOverlay.IsVisible = true;
        Dispatcher.Dispatch(() =>
        {
            PositionProgMoreFlyout(anchor);
            // 再排一帧确保 Width/坐标就绪后再显示
            Dispatcher.Dispatch(() =>
            {
                PositionProgMoreFlyout(anchor);
                ProgMoreFlyout.Opacity = 1;
            });
        });
    }

    private void PositionProgMoreFlyout(View anchor)
    {
        try
        {
            var menuW = ProgMoreFlyout.Width > 1 ? ProgMoreFlyout.Width : 112;
            var menuH = ProgMoreFlyout.Height > 1 ? ProgMoreFlyout.Height : 160;
            var pageW = Width > 1 ? Width : 800;
            var pageH = Height > 1 ? Height : 600;

            var pagePos = GetAnchorInOverlay(anchor);
            // 菜单右对齐 ⋮ 按钮右缘，出现在按钮正下方
            var x = pagePos.X + Math.Max(anchor.Width, 1) - menuW;
            var y = pagePos.Y + Math.Max(anchor.Height, 1) + 4;
            if (x < 8) x = 8;
            if (x + menuW > pageW - 8) x = Math.Max(8, pageW - menuW - 8);
            if (y + menuH > pageH - 8)
                y = Math.Max(8, pagePos.Y - menuH - 4);

            ProgMoreFlyout.TranslationX = x;
            ProgMoreFlyout.TranslationY = y;
        }
        catch
        {
            ProgMoreFlyout.TranslationX = 24;
            ProgMoreFlyout.TranslationY = 120;
        }
    }

    /// <summary>锚点相对 ProgMoreOverlay 的 MAUI 坐标（DIP）。Android 用屏幕像素换算，避免 CollectionView 累加偏移错误。</summary>
    private Point GetAnchorInOverlay(View anchor)
    {
#if ANDROID
        try
        {
            if (anchor.Handler?.PlatformView is global::Android.Views.View av
                && ProgMoreOverlay.Handler?.PlatformView is global::Android.Views.View ov)
            {
                var aLoc = new int[2];
                var oLoc = new int[2];
                av.GetLocationOnScreen(aLoc);
                ov.GetLocationOnScreen(oLoc);
                var density = DeviceDisplay.MainDisplayInfo.Density;
                if (density <= 0) density = 1;
                return new Point((aLoc[0] - oLoc[0]) / density, (aLoc[1] - oLoc[1]) / density);
            }
        }
        catch { /* fall through */ }
#endif
#if WINDOWS
        try
        {
            if (anchor.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement fe
                && ProgMoreOverlay.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement overlay)
            {
                var t = fe.TransformToVisual(overlay);
                var p = t.TransformPoint(new Windows.Foundation.Point(0, 0));
                return new Point(p.X, p.Y);
            }
        }
        catch { /* fall through */ }
#endif
        double x = 0, y = 0;
        VisualElement? cur = anchor;
        while (cur != null && !ReferenceEquals(cur, ProgMoreOverlay) && cur is not Page)
        {
            x += cur.X;
            y += cur.Y;
            if (cur.Parent is ScrollView sv)
            {
                x -= sv.ScrollX;
                y -= sv.ScrollY;
            }
            cur = cur.Parent as VisualElement;
        }
        return new Point(x, y);
    }

    private void HideProgMoreFlyout()
    {
        ProgMoreOverlay.IsVisible = false;
        _progMoreTarget = null;
        ProgMoreFlyout.Opacity = 0;
        ProgMoreFlyout.TranslationX = 0;
        ProgMoreFlyout.TranslationY = 0;
    }

    private void ProgMoreOverlay_Tapped(object? sender, TappedEventArgs e)
        => HideProgMoreFlyout();

    private async void ProgMoreEdit_Clicked(object? sender, EventArgs e)
    {
        var prog = _progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await ProgRowEditAsync(prog);
    }

    private void ProgMoreLog_Clicked(object? sender, EventArgs e)
    {
        var prog = _progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) ProgRowLog(prog);
    }

    private async void ProgMoreShare_Clicked(object? sender, EventArgs e)
    {
        var prog = _progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await ProgRowShareAsync(prog);
    }

    private async void ProgMoreSettings_Clicked(object? sender, EventArgs e)
    {
        var prog = _progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await ProgRowSettingsAsync(prog);
    }

    private async void ProgMoreDelete_Clicked(object? sender, EventArgs e)
    {
        var prog = _progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await ProgRowDeleteAsync(prog);
    }

    private async Task ProgRowSettingsAsync(UserProgram prog)
    {
        try
        {
            var page = new ProgramSettingsPage(prog);
            // 与「添加程序」一致：Modal 遮罩弹层，避免 PushAsync 弹出 Shell 根页关掉主窗
            await PushModalAsync(page, withNavBar: false);
            await page.WhenClosed;
            ShowPage(8);
            RefreshProgramsPage();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Prog.ActSettings"), ex.Message, "OK");
        }
    }

    private void ApplyOptionsPlacement(bool compact)
    {
        if (OptionsBottomGrid == null || HotCard == null || SysCard == null || HotKeysGrid == null)
            return;

        if (compact)
        {
            // 快捷键 / 系统设置纵向堆叠，避免并排挤压
            OptionsBottomGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star)
            };
            Grid.SetRow(HotCard, 0);
            Grid.SetColumn(HotCard, 0);
            Grid.SetColumnSpan(HotCard, 1);
            Grid.SetRow(SysCard, 1);
            Grid.SetColumn(SysCard, 0);
            Grid.SetColumnSpan(SysCard, 1);

            // 快捷键输入改为单列：标签 Auto + 输入填满
            HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            Grid.SetRow(HotSettingsLabel, 0);
            Grid.SetColumn(HotSettingsLabel, 0);
            Grid.SetRow(HotkeySettingsEntry, 0);
            Grid.SetColumn(HotkeySettingsEntry, 1);

            Grid.SetRow(HotReconnectLabel, 1);
            Grid.SetColumn(HotReconnectLabel, 0);
            Grid.SetRow(HotkeyReconnectEntry, 1);
            Grid.SetColumn(HotkeyReconnectEntry, 1);

            Grid.SetRow(HotExitLabel, 2);
            Grid.SetColumn(HotExitLabel, 0);
            Grid.SetRow(HotkeyExitEntry, 2);
            Grid.SetColumn(HotkeyExitEntry, 1);

            Grid.SetRow(HotLockLabel, 3);
            Grid.SetColumn(HotLockLabel, 0);
            Grid.SetRow(HotkeyLockEntry, 3);
            Grid.SetColumn(HotkeyLockEntry, 1);

            if (OptionsFeatGrid != null && FeatColumn != null && BehColumn != null && EdgeCrossColumn != null)
            {
                OptionsFeatGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Star)
                };
                OptionsFeatGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new(GridLength.Auto),
                    new(GridLength.Auto),
                    new(GridLength.Auto)
                };
                OptionsFeatGrid.RowSpacing = 12;
                OptionsFeatGrid.ColumnSpacing = 0;
                Grid.SetRow(FeatColumn, 0);
                Grid.SetColumn(FeatColumn, 0);
                Grid.SetColumnSpan(FeatColumn, 1);
                Grid.SetRow(BehColumn, 1);
                Grid.SetColumn(BehColumn, 0);
                Grid.SetColumnSpan(BehColumn, 1);
                Grid.SetRow(EdgeCrossColumn, 2);
                Grid.SetColumn(EdgeCrossColumn, 0);
                Grid.SetColumnSpan(EdgeCrossColumn, 1);
            }
        }
        else
        {
            OptionsBottomGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(new GridLength(12)),
                new(240)
            };
            Grid.SetRow(HotCard, 0);
            Grid.SetColumn(HotCard, 0);
            Grid.SetColumnSpan(HotCard, 1);
            Grid.SetRow(SysCard, 0);
            Grid.SetColumn(SysCard, 2);
            Grid.SetColumnSpan(SysCard, 1);

            HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star),
                new(new GridLength(12)),
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            Grid.SetRow(HotSettingsLabel, 0);
            Grid.SetColumn(HotSettingsLabel, 0);
            Grid.SetRow(HotkeySettingsEntry, 0);
            Grid.SetColumn(HotkeySettingsEntry, 1);
            Grid.SetRow(HotReconnectLabel, 0);
            Grid.SetColumn(HotReconnectLabel, 3);
            Grid.SetRow(HotkeyReconnectEntry, 0);
            Grid.SetColumn(HotkeyReconnectEntry, 4);
            Grid.SetRow(HotExitLabel, 1);
            Grid.SetColumn(HotExitLabel, 0);
            Grid.SetRow(HotkeyExitEntry, 1);
            Grid.SetColumn(HotkeyExitEntry, 1);
            Grid.SetRow(HotLockLabel, 1);
            Grid.SetColumn(HotLockLabel, 3);
            Grid.SetRow(HotkeyLockEntry, 1);
            Grid.SetColumn(HotkeyLockEntry, 4);

            if (OptionsFeatGrid != null && FeatColumn != null && BehColumn != null && EdgeCrossColumn != null)
            {
                OptionsFeatGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Star),
                    new(GridLength.Star),
                    new(GridLength.Star)
                };
                OptionsFeatGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new(GridLength.Auto)
                };
                OptionsFeatGrid.RowSpacing = 10;
                OptionsFeatGrid.ColumnSpacing = 12;
                Grid.SetRow(FeatColumn, 0);
                Grid.SetColumn(FeatColumn, 0);
                Grid.SetColumnSpan(FeatColumn, 1);
                Grid.SetRow(BehColumn, 0);
                Grid.SetColumn(BehColumn, 1);
                Grid.SetColumnSpan(BehColumn, 1);
                Grid.SetRow(EdgeCrossColumn, 0);
                Grid.SetColumn(EdgeCrossColumn, 2);
                Grid.SetColumnSpan(EdgeCrossColumn, 1);
            }
        }
    }

    /// <summary>
    /// 工具栏固定在卡片上方；窄屏只显示图标，宽屏显示图标+文字。
    /// </summary>
    private void ApplyLayoutActionsPlacement(bool compact)
    {
        if (LayoutActions == null || MatrixBorder == null) return;

        Grid.SetRow(LayoutActions, 2);
        Grid.SetRow(MatrixBorder, 3);
        var shortH = _ui.Kind == MauiUiProfileKind.PhoneLandscape;
        LayoutActions.Margin = new Thickness(0, 0, 0, shortH ? 4 : 10);
        LayoutActions.HorizontalOptions = LayoutOptions.Fill;
        LayoutActions.ClearValue(WidthRequestProperty);

        // 工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多），不再逐个改按钮宽高
    }

    private void ApplyLayoutToolbarLabels(bool iconOnly)
    {
        if (AddMachineBtn == null) return;
        // 文案走 ToolBarItem.Header，宽度与图标折叠交给 ToolBar.DisplayMode
        AddMachineBtn.Header = Loc.T("Layout.Add");
        RemoveMachineBtn.Header = Loc.T("Layout.Remove");
        ReconnectBtn.Header = Loc.T("Layout.Reconnect");
        ToolTipProperties.SetText(AddMachineBtn, Loc.T("Layout.AddTool"));
        ToolTipProperties.SetText(RemoveMachineBtn, Loc.T("Layout.RemoveTool"));
        ToolTipProperties.SetText(ReconnectBtn, Loc.T("Layout.ReconnectTool"));
        if (TouchpadBtn != null)
            ToolTipProperties.SetText(TouchpadBtn, "触控板");
    }

    private bool _logToolsIconOnly;

    /// <summary>程序/日志工具条：由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    private void BuildToolBars()
    {
        BuildProgToolBar();
        BuildLogToolBar();
    }

    private void BuildProgToolBar()
    {
        if (ProgToolBar is null) return;

        ProgToolBar.Items.Clear();
        ProgToolBar.Items.Add(CreateToolItem(Symbol.Add, Loc.T("Prog.Add"), (_, _) => ProgAdd_Clicked(null, EventArgs.Empty)));
        ProgToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Prog.Delete"), (_, _) => ProgDelete_Clicked(null, EventArgs.Empty)));
        ProgToolBar.Items.Add(CreateToolItem(Symbol.Play, Loc.T("Prog.Start"), (_, _) => ProgStart_Clicked(null, EventArgs.Empty)));
        ProgToolBar.Items.Add(CreateToolItem(Symbol.Stop, Loc.T("Prog.Stop"), (_, _) => ProgStop_Clicked(null, EventArgs.Empty)));
    }

    private void BuildLogToolBar()
    {
        if (LogToolBar is null) return;

        LogToolBar.Items.Clear();
        LogPrevItem = CreateToolItem(Symbol.ChevronLeft, Loc.T("Log.Prev"), (_, _) => LogPrev_Clicked(null, EventArgs.Empty));
        LogNextItem = CreateToolItem(Symbol.ChevronRight, Loc.T("Log.Next"), (_, _) => LogNext_Clicked(null, EventArgs.Empty));
        LogLatestItem = CreateToolItem(Symbol.Refresh, Loc.T("Log.Latest"), (_, _) => LogLatest_Clicked(null, EventArgs.Empty));
        LogToolBar.Items.Add(LogPrevItem);
        LogToolBar.Items.Add(LogNextItem);
        LogToolBar.Items.Add(LogLatestItem);
        LogToolBar.Items.Add(CreateToolItem(Symbol.Calendar, Loc.T("Log.Date"), (_, _) => LogDate_Clicked(null, EventArgs.Empty)));
        LogToolBar.Items.Add(CreateToolItem(Symbol.Download, Loc.T("Log.Download"), (_, _) => LogDownload_Clicked(null, EventArgs.Empty)));
        LogToolBar.Items.Add(CreateToolItem(Symbol.Copy, Loc.T("Log.Copy"), (_, _) => LogCopy_Clicked(null, EventArgs.Empty)));
        LogToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Log.Clear"), (_, _) => LogClear_Clicked(null, EventArgs.Empty)));
    }

    private static FlyScreen.Ui.Maui.Controls.ToolBarItem CreateToolItem(
        Symbol symbol, string header, EventHandler? clicked)
    {
        var item = new FlyScreen.Ui.Maui.Controls.ToolBarItem { Header = header, Icon = symbol };
        if (clicked is not null)
            item.Clicked += clicked;
        return item;
    }

    private FlyScreen.Ui.Maui.Controls.ToolBarItem? LogPrevItem;
    private FlyScreen.Ui.Maui.Controls.ToolBarItem? LogNextItem;
    private FlyScreen.Ui.Maui.Controls.ToolBarItem? LogLatestItem;

    private void MenuBtn_Clicked(object? sender, EventArgs e)
    {
        _navOpen = !_navOpen;
        ApplyResponsiveLayout(Width);
    }

    private void NavScrim_Tapped(object? sender, TappedEventArgs e)
    {
        _navOpen = false;
        ApplyResponsiveLayout(Width);
    }

    private void ApplyNavButtonTexts()
    {
        BuildNavItems();
        ToolsTitleText.Text = Loc.T("Tool.Title");
        ToolsHintText.Text = Loc.T("Tool.Hint");
        if (ToolsImportBtn != null)
            ToolsImportBtn.Text = Loc.T("Tool.Import");
        LogTitleText.Text = Loc.T("Log.Title");
        RefreshToolsPage();
        EnsureLogLevelFilterItems();
        BuildToolBars();
        RefreshLogHint();
        ProgTitleText.Text = Loc.T("Prog.Title");
        ProgHintText.Text = Loc.T(
            InProcessProgramExecutor.IsMobileHost ? "Prog.HintMobile" : "Prog.Hint");
        ProgColName.Text = Loc.T("Prog.ColName");
        ProgColLang.Text = Loc.T("Prog.ColLang");
        ProgColSize.Text = Loc.T("Prog.ColSize");
        ProgColStatus.Text = Loc.T("Prog.ColStatus");
        ProgColActions.Text = Loc.T("Prog.ColActions");
    }

    private void LoadUi()
    {
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        KeyEntry.Password = s.SecurityKey ?? "";
        KeyEntry.IsRevealed = false;
        KeyEntry.StyleClass = new List<string> { "Mono" };
        _twoRow = s.TwoRow;
        ApplyLayoutModeButtons();

        WrapMouseCheck.IsChecked = s.WrapMouse;
        ShareClipboardCheck.IsChecked = s.ShareClipboard;
        TransferFileCheck.IsChecked = s.TransferFile;
        HideMouseCheck.IsChecked = s.HideMouseAtEdge;
        DrawCursorCheck.IsChecked = s.DrawMouseCursor;
        EasyMouseCheck.IsChecked = s.EasyMouse;
#if WINDOWS
        if (HelpResetServiceBtn != null)
            HelpResetServiceBtn.IsVisible = true;
#endif
        SyncNotifyInjectCheck();
        LoadEdgeCrossModeUi(s.EdgeCrossMode);
        SameSubnetCheck.IsChecked = s.SameSubnetOnly;
        ShowStatusCheck.IsChecked = s.ShowStatusMessages;
        AutoStartCheck.IsChecked = _host.Platform.SupportsAutoStart
            ? _host.Platform.GetAutoStartEnabled()
            : s.AutoStart;
        BlockSaverCheck.IsChecked = s.BlockScreenSaver;
        ReleaseAllIdleCheck.IsChecked = s.ReleaseWhenAllIdle;
        RefreshIdleActivePicker(s.IdleActiveSeconds);
        RelativeMouseCheck.IsChecked = s.MoveMouseRelatively;
        BlockCornersCheck.IsChecked = s.BlockMouseAtCorners;
        HotkeySettingsEntry.Text = s.HotkeySettings;
        HotkeyReconnectEntry.Text = s.HotkeyReconnect;
        HotkeyExitEntry.Text = s.HotkeyExit;
        HotkeyLockEntry.Text = s.HotkeyLock;
        HotF.IsChecked = s.SwitchHotkeyMode == 0;
        HotNum.IsChecked = s.SwitchHotkeyMode == 1;
        HotOff.IsChecked = s.SwitchHotkeyMode == 2;
        BindThemePicker(s.UiTheme);

        LanguagePicker.ItemsSource = Loc.Languages.ToList();
        LanguagePicker.SelectedItem = Loc.Languages.FirstOrDefault(l =>
            string.Equals(l.Code, s.UiLanguage, StringComparison.OrdinalIgnoreCase)) ?? Loc.Languages[0];

        TcpPortEntry.Text = s.TcpPort.ToString();
        UdpPortEntry.Text = s.UdpPort.ToString();
        if (ConnectionEndpointStore.EnsureFromBindings(s) > 0)
            s.Save();
        ReloadEndpointListFromSettings();

        SyncSlotsFromSettings();

        // 取差异基线：此后控件对设置对象的直接改动都能在「应用」时被检出
        _settingsBaseline = SettingsSnapshot.Capture(s);
    }

    private void ApplyLocalizedUi()
    {
        if (Application.Current?.Resources is { } rd)
        {
            rd["Str.Add"] = Loc.T("Btn.Add");
            rd["Str.Delete"] = Loc.T("Btn.Delete");
            rd["Str.DeleteTip"] = Loc.T("Tip.DeleteTransfer");
        }


        Title = Loc.T("App.Name");
        PhoneTitleLabel.Text = Loc.T("App.Name");
        ShellNav.SearchPlaceholder = Loc.T("Search.Placeholder");

        ApplyNavButtonTexts();
        HelpDocBtn.Text = Loc.T("Help.ShowDoc");
        RefreshHelpToolbarLabels();
        RefreshAboutPage();
        if (PageHelp.IsVisible)
            ShowHelpDocument();
        ApplyBtn.Text = Loc.T("Btn.Apply");
        ExitBtn.Text = Loc.T("Btn.Exit");
        TrayBtn.Text = _host.Platform.SupportsTray ? Loc.T("Btn.HideTray") : "后台运行";

        SecurityTitleText.Text = Loc.T("Sec.Title");
        KeyEntry.ShowPasswordTip = Loc.T("Sec.ShowPassword");
        KeyEntry.HidePasswordTip = Loc.T("Sec.HidePassword");
        NewKeyBtn.Text = Loc.T("Sec.NewKey");
        if (SyncKeyBtn != null) SyncKeyBtn.Text = Loc.T("Sec.SyncKey");
        SecurityHintText.Text = Loc.T("Sec.Hint");
        if (SecuritySyncHintText != null) SecuritySyncHintText.Text = Loc.T("Sec.SyncHint");
        LayoutTitleText.Text = Loc.T("Layout.Title");
        LayoutHintText.Text = Loc.T("Layout.Hint");
        ApplyLayoutActionsPlacement(_compactLayout);

        FeatTitleText.Text = Loc.T("Feat.Title");
        BehTitleText.Text = Loc.T("Beh.Title");
        WrapMouseLabel.Text = Loc.T("Opt.WrapMouse");
        ShareClipboardLabel.Text = Loc.T("Opt.ShareClipboard");
        TransferFileLabel.Text = Loc.T("Opt.TransferFile");
        HideMouseLabel.Text = Loc.T("Opt.HideMouse");
        DrawCursorLabel.Text = Loc.T("Opt.DrawCursor");
        SameSubnetLabel.Text = Loc.T("Opt.SameSubnet");
        ShowStatusLabel.Text = Loc.T("Opt.ShowStatus");
        AutoStartLabel.Text = Loc.T("Opt.AutoStart");
        BlockSaverLabel.Text = Loc.T("Opt.BlockSaver");
        ReleaseAllIdleLabel.Text = Loc.T("Opt.ReleaseAllIdle");
        IdleActiveLabel.Text = Loc.T("Opt.IdleActive");
        IdleActiveUnitLabel.Text = Loc.T("Opt.IdleActive.Unit");
        ToolTipProperties.SetText(ReleaseAllIdleLabel, Loc.T("Tip.ReleaseAllIdle"));
        ToolTipProperties.SetText(IdleActiveLabel, Loc.T("Tip.IdleActive"));
        RefreshIdleActivePicker(_host.Settings.IdleActiveSeconds);
        RelativeMouseLabel.Text = Loc.T("Opt.MoveRel");
        BlockCornersLabel.Text = Loc.T("Opt.BlockCorner");
        EasyMouseLabel.Text = Loc.T("Opt.EasyMouse");
        if (HelpResetServiceBtn != null)
        {
            HelpResetServiceBtn.Text = Loc.T("Help.ResetService");
            ToolTipProperties.SetText(HelpResetServiceBtn, Loc.T("Help.ResetService.Tip"));
        }
        NotifyInjectLabel.Text = Loc.T("Opt.NotifyInject");
        NotifyInjectTipLabel.Text = Loc.T("Opt.NotifyInjectTip");
        A11yInjectLabel.Text = Loc.T("Opt.A11yInject");
        A11yInjectTipLabel.Text = Loc.T("Opt.A11yInjectTip");
        EdgeCrossTitleText.Text = Loc.T("Opt.EdgeCrossMode");
        MauiRadioTheme.SetContent(EdgeCrossBarrierRadio, Loc.T("Opt.EdgeCross.BarrierFree"));
        MauiRadioTheme.SetContent(EdgeCrossDoubleRadio, Loc.T("Opt.EdgeCross.DoubleTap"));
        MauiRadioTheme.SetContent(EdgeCrossSpeedRadio, Loc.T("Opt.EdgeCross.SpeedBurst"));
        MauiRadioTheme.SetContent(EdgeCrossHotkeyRadio, Loc.T("Opt.EdgeCross.HotkeyOnly"));
        RefreshEdgeCrossTip();
        WireNotifyInjectUi();
        SyncNotifyInjectCheck();
        WireA11yInjectUi();
        SyncA11yInjectCheck();

        HotTitleText.Text = Loc.T("Hot.Title");
        HotSwitchText.Text = Loc.T("Hot.Switch");
        MauiRadioTheme.SetContent(HotF, Loc.T("Hot.F14"));
        MauiRadioTheme.SetContent(HotNum, Loc.T("Hot.Num"));
        MauiRadioTheme.SetContent(HotOff, Loc.T("Hot.Off"));
        HotSettingsLabel.Text = Loc.T("Hot.Settings");
        HotReconnectLabel.Text = Loc.T("Hot.Reconnect");
        HotExitLabel.Text = Loc.T("Hot.Exit");
        HotLockLabel.Text = Loc.T("Hot.Lock");

        SysTitleText.Text = Loc.T("Sys.Title");
        SysStyleLabel.Text = Loc.T("Sys.Style");
        SysLangLabel.Text = Loc.T("Sys.Language");
        if (SysWallpaperLabel != null) SysWallpaperLabel.Text = Loc.T("Sys.Wallpaper");
        if (WallpaperPickBtn != null) WallpaperPickBtn.Text = Loc.T("Sys.WallpaperPick");
        if (WallpaperClearBtn != null) WallpaperClearBtn.Text = Loc.T("Sys.WallpaperClear");
        RefreshThemePickerLabels();
        RefreshWallpaperUi();

        NicTitleText.Text = Loc.T("Net.NicTitle");
        if (NicHintText != null) NicHintText.Text = Loc.T("Net.NicHint");
        MauiAppIcons.SetIconOnly(RefreshNicsBtn, IconCodes.Refresh, 16);
        TcpPortLabel.Text = Loc.T("Net.TcpPortShort");
        UdpPortLabel.Text = Loc.T("Net.UdpPortShort");
        if (ConnConfigTitleText != null) ConnConfigTitleText.Text = Loc.T("Net.ConnConfigTitle");
        if (ConnConfigHintText != null) ConnConfigHintText.Text = Loc.T("Net.ConnConfigHint");
        if (ConnColType != null) ConnColType.Text = Loc.T("Net.Col.Type");
        if (ConnColAddr != null) ConnColAddr.Text = Loc.T("Net.Col.Address");
        if (ConnColOp != null) ConnColOp.Text = Loc.T("Net.Col.Action");
        DiscoveryTitleText.Text = Loc.T("Net.DeviceMgmtTitle");
        DiscoveryHintText.Text = Loc.T("Net.DeviceMgmtHint");
        if (RefreshDiscoveryBtn != null)
            RefreshDiscoveryBtn.Header = Loc.T("Net.RefreshDiscovery");
        if (DevFilterAll != null) DevFilterAll.Header = Loc.T("Net.Filter.All");
        if (DevFilterLocal != null) DevFilterLocal.Header = Loc.T("Net.Filter.Local");
        if (DevFilterRemote != null) DevFilterRemote.Header = Loc.T("Net.Filter.Remote");
        if (DevFilterService != null) DevFilterService.Header = Loc.T("Net.Filter.Service");
        if (DevColName != null) DevColName.Text = Loc.T("Net.Col.DeviceName");
        if (DevColKind != null) DevColKind.Text = Loc.T("Net.Col.Kind");
        if (DevColAddr != null) DevColAddr.Text = Loc.T("Net.Col.Address");
        if (DevColStatus != null) DevColStatus.Text = Loc.T("Net.Col.Status");
        if (DevColOp != null) DevColOp.Text = Loc.T("Net.Col.Action");
        RefreshNetworkBreadcrumb();

        XferTitleText.Text = Loc.T("Xfer.Title");
        XferHintText.Text = Loc.T("Xfer.Hint");
        ApplyXferToolbarLabels(_compactLayout || Width > 0 && Width < 640);
        ColDir.Text = Loc.T("Xfer.Col.Dir");
        ColName.Text = Loc.T("Xfer.Col.Name");
        ColPeer.Text = Loc.T("Xfer.Col.Peer");
        ColSize.Text = Loc.T("Xfer.Col.Size");
        ColStatus.Text = Loc.T("Xfer.Col.Status");
        ColOption.Text = Loc.T("Xfer.Col.Option");
        XferEmptyText.Text = Loc.T("Xfer.Empty");
        ApplyXferListColumns();

        foreach (var item in _host.Transfers.Items.ToList())
            item.RefreshLocalized();

        foreach (var slot in _slots)
            slot.RefreshStatus();

        foreach (var ep in _endpoints)
            ep.RefreshLocalized();
        RefreshNics();
        RefreshListeningStatusLabel();

        if (Window != null)
            Window.Title = Loc.T("App.Name");
    }

    private string ReadSelectedLanguage()
    {
        if (LanguagePicker.SelectedItem is LanguageOption opt)
            return opt.Code;
        if (LanguagePicker.ItemsSource is System.Collections.IList list
            && LanguagePicker.SelectedIndex >= 0
            && LanguagePicker.SelectedIndex < list.Count
            && list[LanguagePicker.SelectedIndex] is LanguageOption byIndex)
            return byIndex.Code;
        return string.IsNullOrWhiteSpace(_host.Settings.UiLanguage)
            ? Loc.DefaultCulture
            : _host.Settings.UiLanguage;
    }

    private void SyncSlotsFromSettings()
    {
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        var local = LocalPeerIdentity.MachineName;
        while (s.MachineSlots.Count < 4) s.MachineSlots.Add("");

        _slots.Clear();
        for (var i = 0; i < 4; i++)
        {
            var name = s.MachineSlots[i]?.Trim() ?? "";
            var env = Environment.MachineName;
            var envOk = !LocalPeerIdentity.IsBogusMachineName(env);
            var slot = new MachineSlot
            {
                Index = i,
                Name = name,
                IsLocal = string.Equals(name, local, StringComparison.OrdinalIgnoreCase)
                          || (envOk && string.Equals(name, env, StringComparison.OrdinalIgnoreCase)),
                Enabled = !string.IsNullOrWhiteSpace(name)
            };
            slot.SetLayoutHint(_twoRow);
            slot.RefreshStatus();
            _slots.Add(slot);
        }

        MachineSlot.SyncLocalLayoutIndices(_slots);
        RemoteBindingHelper.ApplyToSlots(_slots, _host.Settings);
        _selected = null;
    }

    private void RebuildMatrix()
    {
        var dragSlot = _matrixTouchSlot;
        var dragging = _matrixDragging;
#if WINDOWS
        var dragPos = _matrixLastPos;
#else
        var dragPos = _matrixTouchOrigin;
#endif

        // 与 Win UniformGrid 一致：1×4 或 2×2，卡片拉伸填满
        MachineMatrix.IsClippedToBounds = false;
        // 透明底也要能命中触摸（子卡片 InputTransparent 时事件落到矩阵）
        MachineMatrix.BackgroundColor = Colors.Transparent;
        MachineMatrix.Children.Clear();
        MachineMatrix.RowDefinitions.Clear();
        MachineMatrix.ColumnDefinitions.Clear();

        var rows = _twoRow ? 2 : 1;
        var cols = _twoRow ? 2 : 4;
        for (var r = 0; r < rows; r++)
            MachineMatrix.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        for (var c = 0; c < cols; c++)
            MachineMatrix.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        for (var i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            var border = CreateSlotCard(slot);
            // 非系统 DnD：卡片透明给矩阵，由矩阵级指针/触摸完成拖拽（否则移出卡片边界就断）
            if (!SupportsNativeDragDrop)
                border.InputTransparent = true;
            Grid.SetRow(border, i / cols);
            Grid.SetColumn(border, i % cols);
            MachineMatrix.Children.Add(border);
        }

        EnsureMatrixDragInput();

        // 状态刷新等路径重建矩阵时，把拖拽视觉挂回同一槽位的新卡片
        if (dragSlot != null)
            RestoreMatrixDragVisual(dragSlot, dragging, dragPos);
    }

    private void AbortMatrixDragVisual()
    {
        if (_matrixTouchBorder != null)
        {
            _matrixTouchBorder.TranslationX = 0;
            _matrixTouchBorder.TranslationY = 0;
            _matrixTouchBorder.Opacity = 1;
            _matrixTouchBorder.ZIndex = 0;
        }

        ClearMatrixDropTargets();
        _matrixTouchBorder = null;
        _matrixTouchSlot = null;
        _matrixDragging = false;
        _matrixMoved = false;
    }

    private void ClearMatrixDropTargets()
    {
        foreach (var s in _slots)
            s.IsDropTarget = false;
        RefreshMatrixCardChrome();
    }

    private void UpdateMatrixDropHighlight(Point pos)
    {
        if (!_matrixDragging || _matrixTouchSlot == null)
            return;

        var target = HitTestSlotAt(pos);
        if (target != null && ReferenceEquals(target, _matrixTouchSlot))
            target = null;

        var changed = false;
        foreach (var s in _slots)
        {
            var on = target != null && ReferenceEquals(s, target);
            if (s.IsDropTarget == on) continue;
            s.IsDropTarget = on;
            changed = true;
        }

        if (changed)
            RefreshMatrixCardChrome(preserveDragVisual: true);
    }

    private void RefreshMatrixCardChrome(bool preserveDragVisual = false)
    {
        foreach (var child in MachineMatrix.Children.OfType<Border>())
        {
            if (child.BindingContext is not MachineSlot slot)
                continue;
            ApplySlotCardChrome(child, slot);
        }

        if (preserveDragVisual && _matrixDragging && _matrixTouchBorder != null)
        {
            _matrixTouchBorder.Opacity = 0.88;
            _matrixTouchBorder.ZIndex = 100;
        }
    }

    private static void ApplySlotCardChrome(Border border, MachineSlot slot)
    {
        var resources = Application.Current!.Resources;
        if (slot.IsDropTarget)
        {
            border.StrokeThickness = 3;
            border.Stroke = (Color)resources["Blue"];
            border.BackgroundColor = (Color)resources["BlueSoft"];
            border.Opacity = 1;
            return;
        }

        if (slot.IsSelected)
        {
            border.StrokeThickness = 2;
            border.Stroke = (Color)resources["Blue"];
            border.BackgroundColor = (Color)resources["BlueHover"];
            border.Opacity = 1;
            return;
        }

        border.StrokeThickness = 1;
        border.Stroke = (Color)resources["Line"];
        border.BackgroundColor = slot.Enabled
            ? (Color)resources["CardBg"]
            : (Color)resources["MatrixBg"];
        border.Opacity = slot.Enabled ? 1 : 0.9;
    }

    /// <summary>鼠标悬停：仅提亮底色，不改变语义色（选中/拖拽落点优先）。</summary>
    private static void ApplySlotHoverChrome(Border border, MachineSlot slot)
    {
        if (!slot.Enabled || slot.IsSelected || slot.IsDropTarget)
            return;

        var resources = Application.Current!.Resources;
        border.BackgroundColor = resources.ContainsKey("ControlFillHover")
            ? (Color)resources["ControlFillHover"]
            : Color.FromArgb("#334155");
    }

    private void RestoreMatrixDragVisual(MachineSlot slot, bool dragging, Point pos)
    {
        _matrixTouchSlot = slot;
        _matrixTouchBorder = MachineMatrix.Children.OfType<Border>()
            .FirstOrDefault(b => ReferenceEquals(b.BindingContext, slot));
        _matrixDragging = dragging && _matrixTouchBorder != null;
        if (_matrixTouchBorder == null || !_matrixDragging)
            return;

        var dx = pos.X - _matrixTouchOrigin.X;
        var dy = pos.Y - _matrixTouchOrigin.Y;
        _matrixTouchBorder.Opacity = 0.88;
        _matrixTouchBorder.ZIndex = 100;
        _matrixTouchBorder.TranslationX = dx;
        _matrixTouchBorder.TranslationY = dy;
        StatusLabel.Text = $"拖动 {slot.DisplayName}，放到目标格松开";
    }

    private Border CreateSlotCard(MachineSlot slot)
    {
        // 与 Win 一致：默认 Margin=4；2×2 时 Margin=3；内边距由内容模板自身 Margin 承担
        var margin = _twoRow ? new Thickness(3) : new Thickness(4);
        var border = new Border
        {
            Margin = margin,
            Padding = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BindingContext = slot
        };
        ApplySlotCardChrome(border, slot);

        var statusColor = slot.IsLinkActive
            ? (Color)Application.Current!.Resources["Success"]
            : slot.IsLinkOneWay
                ? (Color)Application.Current!.Resources["Blue"]
                : (Color)Application.Current!.Resources["Muted"];

        View main;
        if (_twoRow)
        {
            // 对齐 Win MachineCard2x2：图标左 + 文字右
            var grid = new Grid
            {
                Margin = new Thickness(6, 4),
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Auto),
                    new(GridLength.Star)
                },
                ColumnSpacing = 10,
                VerticalOptions = LayoutOptions.Center
            };
            grid.Add(CreatePcIcon(), 0, 0);
            var text = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 3 };
            text.Children.Add(new Label
            {
                Text = slot.PositionLabel,
                FontSize = 11,
                TextColor = (Color)Application.Current!.Resources["Muted"],
                Margin = new Thickness(0, 0, 0, 1)
            });
            text.Children.Add(new Label
            {
                Text = slot.CardTitle,
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.TailTruncation,
                HorizontalTextAlignment = TextAlignment.Start
            });
            text.Children.Add(CreateSlotStatusView(slot, statusColor, TextAlignment.Start, new Thickness(0, 3, 0, 0)));
            if (slot.ShowHostHint)
            {
                text.Children.Add(new Label
                {
                    Text = slot.CardEdgeHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Blue"],
                    HorizontalTextAlignment = TextAlignment.Start,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                text.Children.Add(new Label
                {
                    Text = slot.CardHostHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    HorizontalTextAlignment = TextAlignment.Start,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (slot.ShowAsRemotePrimary)
                text.Children.Add(CreateRemoteMenuButton(slot));

            grid.Add(text, 1, 0);
            main = grid;
        }
        else
        {
            // 对齐 Win MachineCard1x4：位置 / 图标 / 名称 / 状态 纵向居中
            var stack = new VerticalStackLayout
            {
                Margin = new Thickness(4),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
                Spacing = 0
            };
            stack.Children.Add(new Label
            {
                Text = slot.PositionLabel,
                FontSize = 11,
                TextColor = (Color)Application.Current!.Resources["Muted"],
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
            var icon = CreatePcIcon();
            icon.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(icon);
            stack.Children.Add(new Label
            {
                Text = slot.CardTitle,
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.TailTruncation,
                HorizontalTextAlignment = TextAlignment.Center
            });
            stack.Children.Add(CreateSlotStatusView(slot, statusColor, TextAlignment.Center, new Thickness(0, 4, 0, 0)));
            if (slot.ShowHostHint)
            {
                stack.Children.Add(new Label
                {
                    Text = slot.CardEdgeHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Blue"],
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                stack.Children.Add(new Label
                {
                    Text = slot.CardHostHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (slot.ShowAsRemotePrimary)
                stack.Children.Add(CreateRemoteMenuButton(slot));

            main = stack;
        }

        // 叠层：主卡相对整卡居中；子卡贴底不挤占主卡高度
        if (slot.ShowRemoteSubCard)
        {
            var root = new Grid();
            main.VerticalOptions = LayoutOptions.Center;
            root.Add(main);
            var sub = CreateRemoteSubCard(slot);
            sub.VerticalOptions = LayoutOptions.End;
            root.Add(sub);
            border.Content = root;
        }
        else
        {
            border.Content = main;
        }
        AttachSlotGestures(border, slot);
        AttachSlotHover(border, slot);
        return border;
    }

    /// <summary>桌面端指针悬停（手机无鼠标，手势不会触发）。</summary>
    private void AttachSlotHover(Border border, MachineSlot slot)
    {
        var hover = new PointerGestureRecognizer();
        hover.PointerEntered += (_, _) =>
        {
            if (!_matrixDragging)
                ApplySlotHoverChrome(border, slot);
        };
        hover.PointerExited += (_, _) =>
        {
            if (!_matrixDragging)
                ApplySlotCardChrome(border, slot);
        };
        border.GestureRecognizers.Add(hover);
    }

    private View CreateRemoteMenuButton(MachineSlot slot)
    {
        var muted = (Color)Application.Current!.Resources["Muted"];
        var btn = new Button
        {
            Text = string.Empty,
            FontSize = 14,
            Padding = new Thickness(8, 2),
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalOptions = LayoutOptions.End,
            BackgroundColor = Colors.Transparent,
            TextColor = muted
        };
        MauiAppIcons.SetIconOnly(btn, IconCodes.More, 14);
        btn.Clicked += async (_, _) => await OpenRemoteShadowMenuAsync(slot).ConfigureAwait(true);
        return btn;
    }

    private View CreateSlotStatusView(MachineSlot slot, Color statusColor, TextAlignment align, Thickness margin)
    {
        var text = slot.ShowAsRemotePrimary ? slot.CardStatus : slot.DisplaySubtitle;
        if (!slot.ShowRetryConnect)
        {
            return new Label
            {
                Text = text,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = statusColor,
                HorizontalTextAlignment = align,
                Margin = margin
            };
        }

        var muted = (Color)Application.Current!.Resources["Muted"];
        var blue = (Color)Application.Current!.Resources["Blue"];
        var btn = new Button
        {
            Text = text,
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = muted,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            BorderColor = Colors.Transparent,
            Padding = new Thickness(4, 1),
            Margin = margin,
            HorizontalOptions = align == TextAlignment.Center ? LayoutOptions.Center : LayoutOptions.Start
        };
        // 无底无边；指针进入变蓝（悬停反馈），点击仅重试该槽位
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => btn.TextColor = blue;
        pointer.PointerExited += (_, _) => btn.TextColor = muted;
        btn.GestureRecognizers.Add(pointer);
        btn.Clicked += async (_, _) =>
        {
            var name = slot.Name?.Trim() ?? "";
            if (string.IsNullOrEmpty(name)) return;
            StatusLabel.Text = string.Format(Loc.T("Status.RetryingPeer"), name);
            try
            {
                await _host.Connections.RetryOutboundAsync(name).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                StatusLabel.Text = string.Format(Loc.T("Status.RetryPeerFail"), name, ex.Message);
            }
        };
        return btn;
    }

    private View CreateRemoteSubCard(MachineSlot slot)
    {
        var blue = (Color)Application.Current!.Resources["Blue"];
        Color blueSoft;
        if (Application.Current.Resources.TryGetValue("BlueSoft", out var soft) && soft is Color c)
            blueSoft = c;
        else
            blueSoft = blue.WithAlpha(0.15f);
        var grid = new Grid
        {
            Padding = new Thickness(8, 10),
            Margin = new Thickness(0),
            MinimumHeightRequest = 78,
            RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star),
                new(GridLength.Auto)
            }
        };
        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(GridLength.Auto)
            }
        };
        head.Add(new Label
        {
            Text = slot.ActiveRemoteStatusText,
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            TextColor = (Color)Application.Current.Resources["Success"],
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 0, 4, 0)
        }, 0, 0);
        var more = new Button
        {
            Text = string.Empty,
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = 0,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            BackgroundColor = Colors.Transparent,
            TextColor = (Color)Application.Current.Resources["Muted"]
        };
        MauiAppIcons.SetIconOnly(more, IconCodes.More, 16);
        more.Clicked += async (_, _) => await OpenRemoteShadowMenuAsync(slot).ConfigureAwait(true);
        head.Add(more, 1, 0);
        grid.Add(head, 0, 0);
        grid.Add(new Label
        {
            Text = slot.ActiveRemoteName,
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = blue,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 4, 0, 0)
        }, 0, 1);
        grid.Add(new Label
        {
            Text = slot.ActiveRemoteBindHint,
            FontSize = 9,
            TextColor = (Color)Application.Current.Resources["Muted"],
            LineBreakMode = LineBreakMode.WordWrap,
            Margin = new Thickness(0, 4, 0, 0)
        }, 0, 2);

        return new Border
        {
            Stroke = blue,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = blueSoft,
            Content = grid
        };
    }

    /// <summary>
    /// 仅 MacCatalyst 用系统拖放。
    /// WinUI 清单为 requireAdministrator（穿边钩子），提权进程下 OLE/WinUI DnD 会
    /// 「Drag start failed… elevated process」灾难性故障，故矩阵与工具→快捷栏均走指针拖拽。
    /// </summary>
    private static bool SupportsNativeDragDrop =>
        DeviceInfo.Platform == DevicePlatform.MacCatalyst;

    private void AttachSlotGestures(Border border, MachineSlot slot)
    {
        if (!SupportsNativeDragDrop)
            return; // Win / 触摸端由 EnsureMatrixDragInput 统一处理

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => OnSlotTapped(slot);
        border.GestureRecognizers.Add(tap);

        var drag = new DragGestureRecognizer();
        drag.DragStarting += (_, e) =>
        {
            var idx = _slots.IndexOf(slot);
            if (idx < 0) return;
            e.Data.Properties[DragSlotKey] = idx;
            _nativeDragSource = slot;
            SelectSlotOnly(slot);
        };
        border.GestureRecognizers.Add(drag);

        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            var src = _nativeDragSource;
            var on = src != null && !ReferenceEquals(src, slot);
            if (slot.IsDropTarget == on) return;
            foreach (var s in _slots)
                s.IsDropTarget = ReferenceEquals(s, slot) && on;
            RefreshMatrixCardChrome();
        };
        drop.DragLeave += (_, _) =>
        {
            if (!slot.IsDropTarget) return;
            slot.IsDropTarget = false;
            ApplySlotCardChrome(border, slot);
        };
        drop.Drop += (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (!TryResolveDragSourceSlot(e.Data, out var src) || src == null)
                    src = _nativeDragSource;
                if (src == null || ReferenceEquals(src, slot)) return;

                SwapSlotData(src, slot);
                SyncSlotLocalFlags();
                RefreshSlotBoundRemotes();
                SelectSlotOnly(slot);
                ClearMatrixDropTargets();
                _nativeDragSource = null;
                RebuildMatrix();
                StatusLabel.Text = "已互换位置（请点「应用」同步）";
            }
            catch (Exception ex)
            {
                AppLog.Warn("布局拖拽互换失败: " + ex.Message);
            }
            finally
            {
                _nativeDragSource = null;
                ClearMatrixDropTargets();
            }
        };
        border.GestureRecognizers.Add(drop);
    }

    private bool TryResolveDragSourceSlot(DataPackageView data, out MachineSlot? src)
    {
        src = null;
        if (!data.Properties.TryGetValue(DragSlotKey, out var obj) || obj == null)
            return false;

        switch (obj)
        {
            case int idx when idx >= 0 && idx < _slots.Count:
                src = _slots[idx];
                return true;
            case long l when l >= 0 && l < _slots.Count:
                src = _slots[(int)l];
                return true;
            case MachineSlot slot:
                src = slot;
                return true;
            case string s when int.TryParse(s, out var parsed) && parsed >= 0 && parsed < _slots.Count:
                src = _slots[parsed];
                return true;
            default:
                return false;
        }
    }

    private void EnsureMatrixDragInput()
    {
        if (SupportsNativeDragDrop || _matrixInputWired || MachineMatrix == null)
            return;
        _matrixInputWired = true;

#if ANDROID
        MachineMatrix.HandlerChanged += (_, _) => WireAndroidMatrixTouch();
        WireAndroidMatrixTouch();
#elif WINDOWS
        // 提权进程不能用 WinUI DnD；原生指针 + Capture，鼠标拖出卡片也不丢
        MachineMatrix.HandlerChanged += (_, _) => WireWindowsMatrixPointer();
        WireWindowsMatrixPointer();
#else
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            if (pos.HasValue) MatrixTouchBegan(pos.Value);
        };
        pointer.PointerMoved += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            if (pos.HasValue) MatrixTouchMoved(pos.Value);
        };
        pointer.PointerReleased += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            MatrixTouchEnded(pos ?? _matrixTouchOrigin, cancelled: false);
        };
        MachineMatrix.GestureRecognizers.Add(pointer);
#endif
    }

#if WINDOWS
    private void WireWindowsMatrixPointer()
    {
        if (MachineMatrix.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.PointerPressed -= OnWindowsMatrixPointerPressed;
        native.PointerMoved -= OnWindowsMatrixPointerMoved;
        native.PointerReleased -= OnWindowsMatrixPointerReleased;
        native.PointerCanceled -= OnWindowsMatrixPointerCanceled;
        native.PointerCaptureLost -= OnWindowsMatrixPointerCaptureLost;

        native.PointerPressed += OnWindowsMatrixPointerPressed;
        native.PointerMoved += OnWindowsMatrixPointerMoved;
        native.PointerReleased += OnWindowsMatrixPointerReleased;
        native.PointerCanceled += OnWindowsMatrixPointerCanceled;
        native.PointerCaptureLost += OnWindowsMatrixPointerCaptureLost;
    }

    private static Point ToMatrixPoint(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(native).Position;
        return new Point(p.X, p.Y);
    }

    /// <summary>以物理左键为准；WinUI 在捕获/钩子干扰下会冒虚假 Released。</summary>
    private static bool IsPhysicalLeftButtonDown()
        => (FlyScreen.Native.NativeMethods.GetAsyncKeyState(0x01) & 0x8000) != 0;

    private void FinishWindowsMatrixDrag(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.Pointer pointer,
        Point pos,
        bool cancelled)
    {
        if (_matrixPointerEnding || _matrixTouchSlot == null)
            return;

        _matrixPointerEnding = true;
        try
        {
            MatrixTouchEnded(pos, cancelled);
            try { native.ReleasePointerCapture(pointer); } catch { /* ignore */ }
        }
        finally
        {
            _matrixPointerEnding = false;
        }
    }

    private void OnWindowsMatrixPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (!e.GetCurrentPoint(native).Properties.IsLeftButtonPressed)
            return;

        native.CapturePointer(e.Pointer);
        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;
        MatrixTouchBegan(pos);
        e.Handled = true;
    }

    private void OnWindowsMatrixPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_matrixTouchSlot == null)
            return;

        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;

        // Released 被吞时，在移动中发现物理键已抬起再提交
        if (!IsPhysicalLeftButtonDown())
        {
            FinishWindowsMatrixDrag(native, e.Pointer, pos, cancelled: false);
            e.Handled = true;
            return;
        }

        MatrixTouchMoved(pos);
        e.Handled = true;
    }

    private void OnWindowsMatrixPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        // 拖拽途中的虚假 Released：物理左键仍按下则绝不提交互换
        if (IsPhysicalLeftButtonDown())
        {
            e.Handled = true;
            return;
        }

        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;
        FinishWindowsMatrixDrag(native, e.Pointer, pos, cancelled: false);
        e.Handled = true;
    }

    private void OnWindowsMatrixPointerCanceled(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        // 取消时若键仍按下，多半是捕获被抢，夺回后继续拖
        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            e.Handled = true;
            return;
        }

        FinishWindowsMatrixDrag(native, e.Pointer, ToMatrixPoint(native, e), cancelled: true);
        e.Handled = true;
    }

    private void OnWindowsMatrixPointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_matrixPointerEnding || _matrixTouchSlot == null)
            return;
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            return;
        }

        // 键已松开但只收到 CaptureLost：按最后位置提交
        FinishWindowsMatrixDrag(native, e.Pointer, _matrixLastPos, cancelled: false);
    }
#endif

#if ANDROID
    private void WireAndroidMatrixTouch()
    {
        if (MachineMatrix.Handler?.PlatformView is not Android.Views.View native)
            return;
        native.Touch -= OnAndroidMatrixTouch;
        native.Touch += OnAndroidMatrixTouch;
    }

    private void OnAndroidMatrixTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev == null || sender is not Android.Views.View native)
            return;

        // MotionEvent 为像素；MAUI Bounds 为 dp
        var density = DeviceDisplay.MainDisplayInfo.Density;
        if (density <= 0) density = 1;
        var pos = new Point(ev.GetX() / density, ev.GetY() / density);

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                native.Parent?.RequestDisallowInterceptTouchEvent(true);
                MatrixTouchBegan(pos);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Move:
                MatrixTouchMoved(pos);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Up:
                native.Parent?.RequestDisallowInterceptTouchEvent(false);
                MatrixTouchEnded(pos, cancelled: false);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Cancel:
                native.Parent?.RequestDisallowInterceptTouchEvent(false);
                MatrixTouchEnded(pos, cancelled: true);
                e.Handled = true;
                break;
        }
    }
#endif

    private void MatrixTouchBegan(Point pos)
    {
        var border = HitTestBorderAt(pos);
        _matrixTouchBorder = border;
        _matrixTouchSlot = border?.BindingContext as MachineSlot;
        _matrixTouchOrigin = pos;
        _matrixDragging = false;
        _matrixMoved = false;
    }

    private void MatrixTouchMoved(Point pos)
    {
        if (_matrixTouchSlot == null)
            return;

        // 定时 RebuildMatrix 会换掉 Border；按槽位重新挂上，避免拖影突然消失
        if (_matrixTouchBorder?.Parent == null)
        {
            _matrixTouchBorder = MachineMatrix.Children.OfType<Border>()
                .FirstOrDefault(b => ReferenceEquals(b.BindingContext, _matrixTouchSlot));
            if (_matrixTouchBorder == null)
                return;
        }

        var dx = pos.X - _matrixTouchOrigin.X;
        var dy = pos.Y - _matrixTouchOrigin.Y;
        if (!_matrixDragging && (Math.Abs(dx) >= PanDragThreshold || Math.Abs(dy) >= PanDragThreshold))
        {
            _matrixDragging = true;
            _matrixMoved = true;
            SelectSlotOnly(_matrixTouchSlot);
            RefreshMatrixCardChrome(preserveDragVisual: true);
            _matrixTouchBorder.Opacity = 0.88;
            _matrixTouchBorder.ZIndex = 100;
            StatusLabel.Text = $"拖动 {_matrixTouchSlot.DisplayName}，放到目标格松开";
            try
            {
                if (Vibration.Default.IsSupported)
                    Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(18));
            }
            catch { /* ignore */ }
        }

        if (_matrixDragging)
        {
            _matrixTouchBorder.TranslationX = dx;
            _matrixTouchBorder.TranslationY = dy;
            UpdateMatrixDropHighlight(pos);
        }
    }

    private void MatrixTouchEnded(Point pos, bool cancelled)
    {
        var border = _matrixTouchBorder;
        var slot = _matrixTouchSlot;
        var wasDragging = _matrixDragging;

        if (border != null)
        {
            border.TranslationX = 0;
            border.TranslationY = 0;
            border.Opacity = 1;
            border.ZIndex = 0;
        }

        ClearMatrixDropTargets();
        _matrixTouchBorder = null;
        _matrixTouchSlot = null;
        _matrixDragging = false;

        if (slot == null)
        {
            _matrixMoved = false;
            return;
        }

        if (wasDragging && cancelled)
        {
            _matrixMoved = false;
            StatusLabel.Text = "已取消互换";
            SelectSlotOnly(slot);
            return;
        }

        if (wasDragging)
        {
            var target = HitTestSlotAt(pos);
            _matrixMoved = false;
            if (target == null || ReferenceEquals(target, slot))
            {
                StatusLabel.Text = "未放到其它格子，已取消互换";
                SelectSlotOnly(slot);
                return;
            }

            SwapSlotData(slot, target);
            SyncSlotLocalFlags();
            RefreshSlotBoundRemotes();
            SelectSlotOnly(target);
            RebuildMatrix();
            StatusLabel.Text = "已互换位置（请点「应用」同步）";
            return;
        }

        // 未拖拽：视为点击 / 双击
        if (!_matrixMoved && !cancelled)
            OnSlotTapped(slot);
        _matrixMoved = false;
    }

    private Border? HitTestBorderAt(Point pos)
    {
        foreach (var child in MachineMatrix.Children.OfType<Border>())
        {
            // 布局 Bounds（不含 Translation），用于起点与落点命中
            var b = child.Bounds;
            if (pos.X >= b.Left && pos.X <= b.Right && pos.Y >= b.Top && pos.Y <= b.Bottom)
                return child;
        }

        return null;
    }

    private MachineSlot? HitTestSlotAt(Point pos)
    {
        if (HitTestBorderAt(pos)?.BindingContext is MachineSlot hit)
            return hit;

        // Bounds 偶发未就绪时，按矩阵几何兜底（与 1×4 / 2×2 一致）
        var w = MachineMatrix.Width;
        var h = MachineMatrix.Height;
        if (w <= 0 || h <= 0 || _slots.Count == 0)
            return null;

        var cols = _twoRow ? 2 : 4;
        var rows = _twoRow ? 2 : 1;
        var col = (int)Math.Clamp(Math.Floor(pos.X * cols / w), 0, cols - 1);
        var row = (int)Math.Clamp(Math.Floor(pos.Y * rows / h), 0, rows - 1);
        var idx = row * cols + col;
        return idx >= 0 && idx < _slots.Count ? _slots[idx] : null;
    }

    private static void SwapSlotData(MachineSlot a, MachineSlot b)
    {
        (a.Name, b.Name) = (b.Name, a.Name);
        (a.Enabled, b.Enabled) = (b.Enabled, a.Enabled);
        (a.IsLocal, b.IsLocal) = (b.IsLocal, a.IsLocal);
        (a.ResolvedIp, b.ResolvedIp) = (b.ResolvedIp, a.ResolvedIp);
        (a.OutboundOk, b.OutboundOk) = (b.OutboundOk, a.OutboundOk);
        (a.InboundOk, b.InboundOk) = (b.InboundOk, a.InboundOk);
        a.RefreshStatus();
        b.RefreshStatus();
    }

    private void SyncSlotLocalFlags()
    {
        var local = LocalPeerIdentity.MachineName;
        var env = Environment.MachineName;
        var envOk = !LocalPeerIdentity.IsBogusMachineName(env);
        foreach (var s in _slots)
        {
            s.IsLocal = string.Equals(s.Name, local, StringComparison.OrdinalIgnoreCase)
                        || (envOk && string.Equals(s.Name, env, StringComparison.OrdinalIgnoreCase));
            s.Enabled = !s.IsEmpty;
            s.RefreshStatus();
        }
    }

    private void SelectSlotOnly(MachineSlot slot)
    {
        foreach (var s in _slots)
            s.IsSelected = ReferenceEquals(s, slot);
        _selected = slot;
    }

    /// <summary>简易 PC 图标，尺寸对齐 Win PcIconTemplate 40×34。</summary>
    private static View CreatePcIcon()
    {
        var screen = new Border
        {
            WidthRequest = 36,
            HeightRequest = 24,
            BackgroundColor = Color.FromArgb("#1F2937"),
            Stroke = Color.FromArgb("#111827"),
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new Border
            {
                Margin = 3,
                BackgroundColor = Color.FromArgb("#60A5FA"),
                Opacity = 0.4,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 2 }
            }
        };
        var stand = new BoxView
        {
            WidthRequest = 12,
            HeightRequest = 3,
            Color = Color.FromArgb("#6B7280"),
            HorizontalOptions = LayoutOptions.Center,
            CornerRadius = 1
        };
        return new VerticalStackLayout
        {
            WidthRequest = 40,
            HeightRequest = 34,
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Center,
            Children = { screen, stand }
        };
    }

    private void OnSlotTapped(MachineSlot slot)
    {
        // 双击移除（对齐 Win）
        if (_selected == slot && slot.CanRemove
            && Environment.TickCount64 - _lastTapTicks < 400)
        {
            RemoveSlot(slot);
            _lastTapTicks = 0;
            return;
        }

        _lastTapTicks = Environment.TickCount64;
        SelectSlotOnly(slot);
        RebuildMatrix();
        StatusLabel.Text = slot.IsEmpty
            ? "已选空位，可添加电脑"
            : $"已选 {slot.DisplayName}（按住拖到其他格子互换）";
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }

        return null;
    }

    private long _lastTapTicks;

    private void RefreshSlotStatuses()
    {
        if (!_pageAlive || Handler is null) return;
        MachineSlot.SyncLocalLayoutIndices(_slots);
        foreach (var st in _host.Connections.GetConfiguredPeerStatuses())
        {
            var slot = _slots.FirstOrDefault(s =>
                string.Equals(s.Name, st.Name, StringComparison.OrdinalIgnoreCase));
            if (slot == null) continue;
            slot.OutboundOk = st.Outbound;
            slot.InboundOk = st.Inbound;
            if (!string.IsNullOrEmpty(st.DiscoveredIp))
                slot.ResolvedIp = st.DiscoveredIp;
            slot.RefreshStatus();
        }

        // 拖拽中重建会清掉 Translation，表现为「按住一会儿拖影没了」
        if (_matrixTouchSlot != null)
            return;

        RebuildMatrix();
    }

    private void ApplyLayoutModeButtons() => SetLayoutSegIndex(_twoRow ? 1 : 0);

    /// <summary>布局模式当前项（0=1×4，1=2×2）；按钮组无 SelectedIndex，由外观态体现。</summary>
    private void SetLayoutSegIndex(int index)
    {
        if (LayoutSegOneBtn == null || LayoutSegTwoBtn == null) return;
        LayoutSegOneBtn.Appearance = index == 0 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        LayoutSegTwoBtn.Appearance = index == 1 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
    }

    private void LayoutSegOne_Clicked(object? sender, EventArgs e) => SetLayoutMode(twoRow: false);

    private void LayoutSegTwo_Clicked(object? sender, EventArgs e) => SetLayoutMode(twoRow: true);

    private void SetLayoutMode(bool twoRow)
    {
        if (_twoRow == twoRow)
        {
            SetLayoutSegIndex(twoRow ? 1 : 0);
            return;
        }
        _twoRow = twoRow;
        SetLayoutSegIndex(twoRow ? 1 : 0);
        foreach (var s in _slots) s.SetLayoutHint(_twoRow);
        MachineSlot.SyncLocalLayoutIndices(_slots);
        RebuildMatrix();
    }

    private void ShowPage(int index)
    {
        _pageIndex = index;
        PageBasic.IsVisible = index == 0;
        PageOptions.IsVisible = index == 1;
        PageNetwork.IsVisible = index == 2;
        PageTransfer.IsVisible = index == 3;
        PageSecurity.IsVisible = index == 4;
        PageAbout.IsVisible = index == 5;
        PageHelp.IsVisible = index == 6;
        PageLog.IsVisible = index == 7;
        PagePrograms.IsVisible = index == 8;
        PageTools.IsVisible = index == 9;
        if (index == 3)
        {
            ApplyXferToolbarLabels(_compactLayout || Width > 0 && Width < 640);
            Dispatcher.Dispatch(ApplyXferListColumns);
        }

        try
        {
            if (index >= 0 && index < NavOrder.Length)
                ShellNav.SelectedKey = NavOrder[index];
        }
        catch { /* ignore */ }

        // 首次显示高级页时 Android RadioButton 可能仍是 Material 深色底，显式刷一遍
        if (index == 1)
        {
            RefreshOptionsRadioChrome();
            SyncA11yInjectCheck();
            EnsureOptionsScrollPolicy();
            RelayoutOptionsPage();
            Dispatcher.Dispatch(() =>
            {
                RelayoutOptionsPage();
                UpdateOptionsScrollPolicy();
            });
        }

        if (index == 5)
            RefreshAboutPage();
        else if (index == 6)
            ShowHelpDocument();
        else if (index == 7)
        {
            if (!_openProgramLog)
            {
                _logProgramId = null;
                _logProgramName = null;
            }
            _openProgramLog = false;
            RefreshLogHint();
            RefreshLogPage();
        }
        else if (index == 8)
            RefreshProgramsPage();
        else if (index == 9)
        {
            RefreshToolsPage();
            // 抽屉收起/首次显示后主区宽度会变，补一次布局后刷新
            QueueToolsRefreshAfterLayout();
        }

        // 窄屏选中菜单后自动收起抽屉
        if (_compactLayout && _navOpen)
        {
            _navOpen = false;
            ApplyResponsiveLayout(Width);
        }
    }

    private void ShellNav_SearchQueryChanged(object? sender, FlyScreen.Ui.Navigation.GalleryNavSearchEventArgs e)
        => NavigateBySearch(e.Query);

    private void NavigateBySearch(string? query)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return;
        if (q.Contains("传输") || q.Contains("文件") || q.Contains("共享")) ShowPage(3);
        else if (q.Contains("网络") || q.Contains("发现") || q.Contains("网卡") || q.Contains("端口")) ShowPage(2);
        else if (q.Contains("高级") || q.Contains("热键") || q.Contains("选项") || q.Contains("主题")) ShowPage(1);
        else if (q.Contains("密钥") || q.Contains("安全")) ShowPage(4);
        else if (q.Contains("程序") || q.Contains("脚本") || q.Contains("python")) ShowPage(8);
        else if (q.Contains("工具") || q.Contains("共享设备") || q.Contains("摄像头") || q.Contains("麦克风") || q.Contains("扬声器")) ShowPage(9);
        else if (q.Contains("日志") || q.Contains("错误")) ShowPage(7);
        else if (q.Contains("关于") || q.Contains("版本")) ShowPage(5);
        else if (q.Contains("帮助") || q.Contains("更新") || q.Contains("诊断") || q.Contains("修复")) ShowPage(6);
        else if (q.Contains("布局") || q.Contains("基础")) ShowPage(0);
    }

    private static readonly string[] NavOrder = ["Basic", "Advanced", "Network", "Share", "Security", "About", "Help", "Log", "Programs", "Tools"];

    /// <summary>构建左侧 GalleryNav 条目（控件库，支持 Fluent/Expanded/Compact）。</summary>
    private void BuildNavItems()
    {
        if (ShellNav is null) return;

        var current = ShellNav.SelectedKey;
        ShellNav.Items.Clear();
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Basic", Loc.T("Nav.Basic"), Symbol.Home));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Network", Loc.T("Nav.Network"), Symbol.Network));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Share", Loc.T("Nav.Share"), Symbol.Share));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Security", Loc.T("Nav.Security"), Symbol.Security));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Advanced", Loc.T("Nav.Advanced"), Symbol.Advanced));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Programs", Loc.T("Nav.Programs"), Symbol.Programs));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Tools", Loc.T("Nav.Tools"), Symbol.Tools));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Log", Loc.T("Nav.Log"), Symbol.Log, footer: true));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("About", Loc.T("Btn.About"), Symbol.About, footer: true));
        ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Help", Loc.T("Btn.Help").Replace("？ ", "").Replace("? ", ""), Symbol.Help, footer: true));

        if (string.IsNullOrEmpty(current) || Array.IndexOf(NavOrder, current) < 0)
            current = "Basic";
        ShellNav.SelectedKey = current;
    }

    private void ShellNav_ItemInvoked(object? sender, FlyScreen.Ui.Navigation.GalleryNavItemEventArgs e)
    {
        if (e.Entry.CyclesLayout) return;
        var index = Array.IndexOf(NavOrder, e.Entry.Key);
        if (index >= 0)
            ShowPage(index);
    }

    private void Nav_Clicked(object? sender, EventArgs e)
    {
        var key = (sender as Button)?.CommandParameter as string ?? "";
        switch (key)
        {
            case "basic": ShowPage(0); break;
            case "advanced": ShowPage(1); break;
            case "network": ShowPage(2); break;
            case "share": ShowPage(3); break;
            case "security": ShowPage(4); break;
            case "about": ShowPage(5); break;
            case "help": ShowPage(6); break;
            case "log": ShowPage(7); break;
            case "programs": ShowPage(8); break;
            case "tools": ShowPage(9); break;
        }
    }

    // 共享设备：摄像头 + 麦克风 + 扬声器 + 分享
    private static readonly Dictionary<string, ImageSource> ToolIconCache = new(StringComparer.OrdinalIgnoreCase);

    private static ImageSource? GetToolIconImage(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey)) return null;
        var key = iconKey.Trim();
        lock (ToolIconCache)
        {
            if (ToolIconCache.TryGetValue(key, out var hit))
                return hit;
        }

        ToolBundledCatalogAssets.Ensure();
        ToolIconRegistry.EnsureFromLoadedAssemblies();
        var bytes = ToolIconRegistry.TryReadBitmapBytes(key);
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var src = ImageSource.FromStream(() => new MemoryStream(bytes));
            lock (ToolIconCache) ToolIconCache[key] = src;
            return src;
        }
        catch
        {
            return null;
        }
    }

    private const double ToolCardMinSlot = 240;
    private bool _toolsStackHooked;
    private double _toolsHostWidthTracked;
    private bool _toolsRefreshQueued;
    private int _toolsColumnsTracked;
#if WINDOWS
    /// <summary>提权 WinUI 不能用 DragGestureRecognizer；工具→快捷栏走指针命中。</summary>
    private readonly List<(Border Border, int? ReplaceIndex)> _toolShortcutDropTargets = new();
    private Border? _toolWinDragSource;
    private Border? _toolWinDragGhost;
    private ToolCardRow? _toolWinDragRow;
    private Windows.Foundation.Point _toolWinDragOrigin;
    private Windows.Foundation.Point _toolWinLastPos;
    private bool _toolWinDragging;
    private bool _toolWinPointerEnding;
    private const double ToolDragGhostSize = 40;

    private sealed class ToolWinDragTag
    {
        public required Border Border { get; init; }
        public required ToolCardRow Row { get; init; }
    }
#endif

    private void RefreshToolsPage()
    {
        if (ToolsStack == null) return;
        EnsureToolsStackLayoutHook();
        try
        {
            ToolIconRegistry.EnsureFromLoadedAssemblies();
            lock (ToolIconCache) ToolIconCache.Clear();

            var host = ResolveToolsHostWidth();
            var cols = ResolveToolColumns(host);
            _toolsColumnsTracked = cols;
            _toolsHostWidthTracked = host;

            ToolsStack.Children.Clear();
            ToolsStack.ColumnDefinitions.Clear();
            ToolsStack.RowDefinitions.Clear();
            for (var c = 0; c < cols; c++)
                ToolsStack.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            var rows = ToolCardRows.Build();
            RefreshToolsShortcuts(rows);
            var cardW = ResolveToolCardWidth(host, cols);
            for (var i = 0; i < rows.Count; i++)
            {
                var r = i / cols;
                var c = i % cols;
                while (ToolsStack.RowDefinitions.Count <= r)
                    ToolsStack.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var card = CreateToolCard(rows[i], cardW, fillWidth: true);
                Grid.SetRow(card, r);
                Grid.SetColumn(card, c);
                ToolsStack.Children.Add(card);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("刷新工具页失败: " + ex.Message);
        }

        RefreshToolsWorkspace();

        // 首次进入时宿主宽度可能尚未测到：布局后再刷一次
        if (PageTools.IsVisible && _toolsHostWidthTracked < 8)
            QueueToolsRefreshAfterLayout();
    }

    private void OnToolsWorkspaceChanged()
        => MainThread.BeginInvokeOnMainThread(RefreshToolsWorkspace);

    private void OnToolsDisplayInfoChanged(object? sender, DisplayInfoChangedEventArgs e)
    {
        if (!PageTools.IsVisible) return;
        MainThread.BeginInvokeOnMainThread(RefreshToolsPage);
    }

    private void RefreshToolsWorkspace()
    {
        if (ToolsWorkspaceNavPanel == null || ToolsScroll == null || ToolsWorkspaceHost == null)
            return;

        var ws = ToolService.Instance.Workspace;
        var hasTabs = ws.HasOpenTabs;
        ToolsHintText.IsVisible = _ui.ShowPageHints && (!hasTabs || ws.IsShowingCatalog);
        ToolsTitleText.IsVisible = !hasTabs;

        if (!_toolsBreadcrumbWired)
        {
            _toolsBreadcrumb.SegmentClicked += (_, e) =>
            {
                var seg = e.Segment;
                if (string.IsNullOrEmpty(seg.Id))
                    ToolService.Instance.Workspace.ShowCatalog();
                else
                    ToolService.Instance.Workspace.Activate(seg.Id);
            };
            _toolsBreadcrumb.SegmentCloseClicked += async (_, e) =>
            {
                var seg = e.Segment;
                if (string.IsNullOrEmpty(seg.Id)) return;
                var module = ToolService.Instance.Host.Get(seg.Id);
                if (module != null)
                    await module.StopAsync();
                else
                    ToolService.Instance.Workspace.Close(seg.Id);
                RefreshToolsPage();
            };
            _toolsBreadcrumbWired = true;
        }

        // 先从旧父级卸下，再 Clear：避免 Clear 后 Parent 残留导致 Add 失败、面包屑空白
        if (_toolsBreadcrumb.Parent is Layout oldParent)
            oldParent.Children.Remove(_toolsBreadcrumb);
        ToolsWorkspaceNavPanel.Children.Clear();
        ToolsWorkspaceNavPanel.IsVisible = true;
        if (hasTabs)
        {
            var crumbs = new List<BreadcrumbSegment>
            {
                new()
                {
                    Id = "",
                    Title = Loc.T("Tool.Workspace.Catalog"),
                    IsActive = ws.IsShowingCatalog,
                    IsClickable = true
                }
            };
            foreach (var tab in ws.OpenTabs)
            {
                var active = !ws.IsShowingCatalog
                    && string.Equals(ws.ActiveToolId, tab.ToolId, StringComparison.OrdinalIgnoreCase);
                crumbs.Add(new BreadcrumbSegment
                {
                    Id = tab.ToolId,
                    Title = tab.Title,
                    IsActive = active,
                    IsClickable = true,
                    ShowClose = true
                });
            }
            _toolsBreadcrumb.SetItems(crumbs);
            _toolsBreadcrumb.IsVisible = true;
            ToolsWorkspaceNavPanel.Children.Add(_toolsBreadcrumb);
        }

        var showCatalog = ws.IsShowingCatalog || !hasTabs;
        if (ToolsShortcutHost != null)
            ToolsShortcutHost.IsVisible = showCatalog;

        if (showCatalog)
        {
            ToolsScroll.IsVisible = true;
            ToolsWorkspaceHost.IsVisible = false;
            // 有打开页签时保留 Content：视频墙画中画等浮窗依赖工具页未卸载。
            // 全部关闭或 Content 对应工具已关时再清空。
            if (!hasTabs
                || (!string.IsNullOrEmpty(_toolsWorkspaceContentToolId)
                    && !ws.OpenTabs.Any(t =>
                        string.Equals(t.ToolId, _toolsWorkspaceContentToolId, StringComparison.OrdinalIgnoreCase))))
            {
                ToolsWorkspaceHost.Content = null;
                _toolsWorkspaceContentToolId = null;
            }
        }
        else
        {
            ToolsScroll.IsVisible = false;
            ToolsWorkspaceHost.IsVisible = true;
            var activeId = ws.ActiveToolId;
            if (string.IsNullOrEmpty(activeId))
                return;

            // 安装/ALC 加载后补扫；避免工厂未注册时 Content 一直为 null 只剩空白
            ToolService.Instance.RefreshToolUiContributors();
            View? content = null;
            try
            {
                content = ToolService.Instance.CreateWorkspaceContent(activeId) as View;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"创建工具工作区失败 {activeId}: {ex.Message}");
            }

            if (content == null)
            {
                content = new Label
                {
                    Text = Loc.T("Tool.Workspace.NoUi"),
                    Margin = new Thickness(8),
                    FontSize = 13,
                    LineBreakMode = LineBreakMode.WordWrap
                };
            }

            if (ToolsWorkspaceHost.Content == null
                || ToolsWorkspaceHost.Content.GetType() != content.GetType())
            {
                ToolsWorkspaceHost.Content = content;
            }

            _toolsWorkspaceContentToolId = activeId;
        }
    }

    private void EnsureToolsStackLayoutHook()
    {
        if (ToolsStack == null || _toolsStackHooked) return;
        _toolsStackHooked = true;
        ToolsStack.SizeChanged += (_, _) => OnToolsHostSizeChanged();
        if (ToolsScroll != null)
            ToolsScroll.SizeChanged += (_, _) => OnToolsHostSizeChanged();
    }

    private void OnToolsHostSizeChanged()
    {
        if (!PageTools.IsVisible) return;
        var w = ResolveToolsHostWidth();
        var cols = ResolveToolColumns(w);
        if (w < 8) return;
        if (Math.Abs(w - _toolsHostWidthTracked) < 12 && cols == _toolsColumnsTracked)
            return;
        _toolsHostWidthTracked = w;
        _toolsColumnsTracked = cols;
        RefreshToolsPage();
    }

    private void QueueToolsRefreshAfterLayout()
    {
        if (_toolsRefreshQueued) return;
        _toolsRefreshQueued = true;
        Dispatcher.Dispatch(async () =>
        {
            try
            {
                await Task.Delay(32);
                if (!PageTools.IsVisible) return;
                RefreshToolsPage();
            }
            finally
            {
                _toolsRefreshQueued = false;
            }
        });
    }

    private double ResolveToolsHostWidth()
    {
        if (ToolsScroll?.Width > 8) return ToolsScroll.Width;
        if (ToolsStack?.Width > 8) return ToolsStack.Width;
        if (PageTools?.Width > 8) return Math.Max(0, PageTools.Width - 32);
        if (MainPane?.Width > 8) return Math.Max(0, MainPane.Width - (_compactLayout ? 40 : 64));
        return 0;
    }

    /// <summary>手机竖屏 1 列；电脑宽度够时至少 2 列；更宽/横屏继续加列。</summary>
    private int ResolveToolColumns(double hostWidth)
    {
        if (_ui.Kind == MauiUiProfileKind.PhonePortrait)
            return 1;
        if (_ui.Kind == MauiUiProfileKind.PhoneLandscape)
            return hostWidth >= 520 ? 2 : 1;

        if (hostWidth < 40)
            return _ui.CompactNav ? 1 : 2;

        var byWidth = Math.Max(1, (int)Math.Floor(hostWidth / ToolCardMinSlot));
        // 电脑 / 平板 / 横屏：≥400 时默认至少两列
        if (hostWidth >= 400)
            return Math.Max(2, byWidth);
        return byWidth;
    }

    private double ResolveToolCardWidth(double host, int cols)
    {
        if (host < 40)
            return cols <= 1 ? 360 : ToolCardMinSlot;
        return Math.Max(140, Math.Floor(host / cols) - 12);
    }

    /// <summary>桌面（Maui-Win 等）：单击主操作、右上角三点菜单、悬停；手机：单击 + 左滑卸载。</summary>
    private View CreateToolCard(ToolCardRow row, double cardWidth, bool fillWidth)
    {
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var line = ResolveThemeColor("Line") ?? Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        // 卡片自带底色：深色主题用深底+浅字，避免浅底配浅字看不清
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var muted = Color.FromArgb(dark ? "#94A3B8" : "#6B7280");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");
        var blue = ResolveThemeColor("Blue") ?? Color.FromArgb("#2563EB");
        var blueHover = ResolveThemeColor("BlueHover") ?? Color.FromArgb(dark ? "#243447" : "#EFF6FF");
        var progressColor = ResolveThemeColor("BlueSoft") ?? Color.FromArgb(dark ? "#3B82F6" : "#93C5FD");
        var baseBg = Color.FromArgb(ResolveToolCardBgHex(row.VisualState, dark));

        var progress = new BoxView
        {
            Color = progressColor,
            Opacity = 0.55,
            InputTransparent = true,
            IsVisible = row.IsInstalling,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Fill,
            WidthRequest = Math.Max(0, cardWidth * row.InstallProgressRatio)
        };

        var hoverWash = new BoxView
        {
            Color = blueHover,
            Opacity = 0.32,
            InputTransparent = true,
            IsVisible = false
        };

        View iconContent;
        if (GetToolIconImage(row.IconKey) is { } toolIcon)
        {
            iconContent = new Image
            {
                Source = toolIcon,
                WidthRequest = 36,
                HeightRequest = 36,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
        }
        else
        {
            iconContent = MauiIcon.Create(IconCodes.Placeholder, text, 22);
        }

        var iconTile = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = subtle,
            VerticalOptions = LayoutOptions.Center,
            Content = iconContent
        };

        var titleRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label
                {
                    Text = row.Name,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = 15,
                    TextColor = text,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    VerticalOptions = LayoutOptions.Center
                },
                new Label
                {
                    Text = row.StatusText,
                    FontSize = 11,
                    TextColor = muted,
                    VerticalOptions = LayoutOptions.Center
                }
            }
        };

        var summary = new Label
        {
            Text = row.Summary,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
            TextColor = muted,
            LineBreakMode = LineBreakMode.WordWrap,
            MaxLines = 2,
            HorizontalOptions = LayoutOptions.Fill
        };

        var textCol = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
            Children = { titleRow, summary }
        };

        var moreBtn = new Button
        {
            Text = string.Empty,
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            TextColor = muted,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = 0,
            Margin = new Thickness(0, -2, 0, 0),
            VerticalOptions = LayoutOptions.Start,
            HorizontalOptions = LayoutOptions.End
        };
        MauiAppIcons.SetIconOnly(moreBtn, IconCodes.More, 16);
        ToolTipProperties.SetText(moreBtn, "更多操作");
        moreBtn.Clicked += async (_, _) => await ShowToolCardMenuAsync(moreBtn, row);

        var body = new Grid
        {
            Padding = new Thickness(12, 10, 8, 10),
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            ],
            Children = { iconTile, textCol, moreBtn }
        };
        Grid.SetColumn(iconTile, 0);
        Grid.SetColumn(textCol, 1);
        Grid.SetColumn(moreBtn, 2);
        textCol.Margin = new Thickness(12, 0, 6, 0);

        var border = new Border
        {
            HeightRequest = 104,
            Margin = new Thickness(6),
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = baseBg,
            Content = new Grid { Children = { progress, hoverWash, body } }
        };
        if (fillWidth)
        {
            border.HorizontalOptions = LayoutOptions.Fill;
            border.WidthRequest = -1;
        }
        else
        {
            border.WidthRequest = cardWidth;
            border.HorizontalOptions = LayoutOptions.Start;
        }
        // 工具卡片不显示悬停说明（状态已在卡片内展示）

        // Win 提权指针拖拽会自己处理单击，避免与 Capture/Handled 双触发
#if WINDOWS
        var usePointerToolDrag = row.IsInstalled && !SupportsNativeDragDrop;
#else
        const bool usePointerToolDrag = false;
#endif
        if (!usePointerToolDrag)
        {
            var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
            tap.Tapped += async (_, _) =>
            {
                // 已打开则跳转工作区；停止仍走 ⋯ 菜单
                await HandleToolActionAsync(row, primary: true);
            };
            border.GestureRecognizers.Add(tap);
        }

        if (row.IsInstalled)
        {
#if WINDOWS
            // 提权进程禁用 WinUI DnD；指针 + Capture 拖到快捷栏
            if (SupportsNativeDragDrop)
            {
                var drag = new DragGestureRecognizer();
                drag.DragStarting += (_, e) =>
                {
                    e.Data.Properties["toolId"] = row.Id;
                    e.Data.Text = row.Id;
                };
                border.GestureRecognizers.Add(drag);
            }
            else
            {
                WireWindowsToolCardDrag(border, row);
            }
#else
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, e) =>
            {
                e.Data.Properties["toolId"] = row.Id;
                e.Data.Text = row.Id;
            };
            border.GestureRecognizers.Add(drag);
#endif
        }

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            border.Stroke = blue;
            hoverWash.IsVisible = true;
        };
        pointer.PointerExited += (_, _) =>
        {
            border.Stroke = line;
            hoverWash.IsVisible = false;
        };
        border.GestureRecognizers.Add(pointer);

        // 手机无三点时仍可用左滑卸载
        if (DeviceInfo.Platform == DevicePlatform.Android
            || DeviceInfo.Platform == DevicePlatform.iOS)
        {
            var swipe = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
            swipe.Swiped += async (_, _) =>
            {
                if (!row.IsInstalled) return;
                var action = row.IsLocalProgram ? Loc.T("Tool.Remove") : Loc.T("Tool.Uninstall");
                var ok = await DisplayAlertAsync(
                    action,
                    row.Name,
                    action,
                    Loc.T("Tool.Cancel"));
                if (ok)
                    await HandleToolActionAsync(row, primary: false);
            };
            border.GestureRecognizers.Add(swipe);
        }

        return border;
    }

    private static IEnumerable<(string Text, string Action)> EnumerateToolMenuActions(ToolCardRow row)
    {
        if (row.IsLocalProgram)
        {
            if (row.CanStart)
                yield return (Loc.T("Tool.Start"), "primary");
            yield return (Loc.T("Tool.Remove"), "uninstall");
            yield break;
        }

        if (!row.IsInstalled)
        {
            yield return (Loc.T("Tool.Install"), "primary");
            yield break;
        }

        if (row.CanStart)
            yield return (Loc.T("Tool.Start"), "primary");

        foreach (var contrib in ToolService.Instance.GetMenuContributions(row))
            yield return (contrib.Label, "menu:" + contrib.ActionId);

        if (row.SecondaryEnabled || row.IsInstalled)
            yield return (Loc.T("Tool.Uninstall"), "uninstall");
    }

    /// <summary>三点按钮弹出操作菜单。</summary>
    private async Task ShowToolCardMenuAsync(View anchor, ToolCardRow row)
    {
#if WINDOWS
        if (anchor.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
        {
            var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
            foreach (var (text, action) in EnumerateToolMenuActions(row))
            {
                var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = text };
                var act = action;
                item.Click += async (_, _) => await InvokeToolMenuActionAsync(row, act);
                flyout.Items.Add(item);
            }

            flyout.ShowAt(native);
            return;
        }
#endif
        var actions = EnumerateToolMenuActions(row).Select(a => a.Text).ToArray();
        if (actions.Length == 0) return;
        var pick = await DisplayActionSheetAsync(
            row.Name,
            Loc.T("Tool.Cancel"),
            null,
            actions);
        if (string.IsNullOrEmpty(pick) || pick == Loc.T("Tool.Cancel"))
            return;
        foreach (var (text, action) in EnumerateToolMenuActions(row))
        {
            if (string.Equals(text, pick, StringComparison.Ordinal))
            {
                await InvokeToolMenuActionAsync(row, action);
                break;
            }
        }
    }

    private async Task InvokeToolMenuActionAsync(ToolCardRow row, string action)
    {
        if (action.StartsWith("menu:", StringComparison.Ordinal))
        {
            await ToolService.Instance.InvokeMenuAsync(row.Id, action["menu:".Length..]);
            RefreshToolsPage();
            return;
        }

        await HandleToolActionAsync(row, primary: action != "uninstall");
    }

    private static Color? ResolveThemeColor(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c)
            return c;
        return null;
    }

    private static string ResolveToolCardBgHex(string visualState, bool dark)
        => visualState switch
        {
            ToolVisualStates.Running => dark ? "#1E3A5F" : "#DBEAFE",
            ToolVisualStates.Installed => dark ? "#0F3D2E" : "#ECFDF5",
            ToolVisualStates.LocalProgram => dark ? "#0F3D2E" : "#ECFDF5",
            ToolVisualStates.Installing => dark ? "#243447" : "#EFF6FF",
            _ => dark ? "#1E293B" : "#F3F4F6"
        };

    private void RefreshToolsShortcuts(IReadOnlyList<ToolCardRow>? rows = null)
    {
        if (ToolsShortcutBar == null) return;
        ToolsShortcutBar.Children.Clear();
#if WINDOWS
        _toolShortcutDropTargets.Clear();
#endif
        rows ??= ToolCardRows.Build();
        var occupied = ToolService.Instance.Shortcuts.Occupied;
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var muted = Color.FromArgb(dark ? "#94A3B8" : "#6B7280");
        var line = Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");

        for (var i = 0; i < occupied.Count; i++)
        {
            var index = i;
            var id = occupied[i];
            var row = rows.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (row == null) continue;

            var border = new Border
            {
                WidthRequest = 64,
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Start
            };
            border.Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    new Border
                    {
                        WidthRequest = 40,
                        HeightRequest = 40,
                        Stroke = line,
                        StrokeThickness = 1,
                        StrokeShape = new RoundRectangle { CornerRadius = 8 },
                        BackgroundColor = subtle,
                        HorizontalOptions = LayoutOptions.Center,
                        Content = CreateToolShortcutIcon(row.IconKey, text, size: 28)
                    },
                    new Label
                    {
                        Text = row.Name,
                        FontSize = 11,
                        TextColor = text,
                        HorizontalTextAlignment = TextAlignment.Center,
                        LineBreakMode = LineBreakMode.TailTruncation,
                        MaxLines = 1
                    }
                }
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await HandleToolActionAsync(row, primary: true);
            border.GestureRecognizers.Add(tap);
#if WINDOWS
            // 对齐 Win 桌面右键移除；原先只有上滑，鼠标右键无效
            WireWindowsToolShortcutContextMenu(border, index);
#else
            var longPress = new SwipeGestureRecognizer { Direction = SwipeDirection.Up };
            longPress.Swiped += (_, _) =>
            {
                ToolService.Instance.Shortcuts.SetSlot(index, null);
                RefreshToolsShortcuts();
            };
            border.GestureRecognizers.Add(longPress);
#endif
            WireToolsShortcutDrop(border, rows, replaceIndex: index);
            ToolsShortcutBar.Children.Add(border);
        }

        if (!ToolService.Instance.Shortcuts.IsFull)
        {
            var placeholder = new Border
            {
                WidthRequest = 64,
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Start
            };
            placeholder.Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    new Border
                    {
                        WidthRequest = 40,
                        HeightRequest = 40,
                        Stroke = muted,
                        StrokeThickness = 1.5,
                        StrokeDashArray = [3, 2],
                        StrokeShape = new RoundRectangle { CornerRadius = 8 },
                        BackgroundColor = Colors.Transparent,
                        HorizontalOptions = LayoutOptions.Center
                    },
                    new Label
                    {
                        Text = Loc.T("Tool.Shortcut.DragHere"),
                        FontSize = 11,
                        TextColor = muted,
                        HorizontalTextAlignment = TextAlignment.Center
                    }
                }
            };
            WireToolsShortcutDrop(placeholder, rows, replaceIndex: null);
            ToolsShortcutBar.Children.Add(placeholder);
        }
    }

    private static View CreateToolShortcutIcon(string? iconKey, Color text, double size)
    {
        if (GetToolIconImage(iconKey) is { } toolIcon)
        {
            return new Image
            {
                Source = toolIcon,
                WidthRequest = size,
                HeightRequest = size,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
        }

        return MauiIcon.Create(IconCodes.Placeholder, text, size * 0.7);
    }

    private void WireToolsShortcutDrop(Border border, IReadOnlyList<ToolCardRow> rows, int? replaceIndex)
    {
#if WINDOWS
        if (!SupportsNativeDragDrop)
        {
            // 提权下无 OLE Drop；松手时按屏幕坐标命中此槽
            _toolShortcutDropTargets.Add((border, replaceIndex));
            return;
        }
#endif
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Copy;
        drop.Drop += (_, e) =>
        {
            if (!e.Data.Properties.TryGetValue("toolId", out var v) || v is not string toolId)
                return;
            if (!rows.Any(r => string.Equals(r.Id, toolId, StringComparison.OrdinalIgnoreCase) && r.IsInstalled))
                return;
            ApplyToolShortcutDrop(toolId, replaceIndex);
        };
        border.GestureRecognizers.Add(drop);
    }

#if WINDOWS
    private void WireWindowsToolShortcutContextMenu(Border border, int index)
    {
        border.HandlerChanged += (_, _) => AttachWindowsToolShortcutContextMenu(border, index);
        AttachWindowsToolShortcutContextMenu(border, index);
    }

    private void AttachWindowsToolShortcutContextMenu(Border border, int index)
    {
        if (border.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.Tag = index;
        native.RightTapped -= OnWindowsToolShortcutRightTapped;
        native.RightTapped += OnWindowsToolShortcutRightTapped;
    }

    private void OnWindowsToolShortcutRightTapped(
        object sender,
        Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (native.Tag is not int index)
            return;

        e.Handled = true;
        var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        var clear = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
        {
            Text = Loc.T("Tool.Shortcut.Clear")
        };
        var slotIndex = index;
        clear.Click += (_, _) =>
        {
            ToolService.Instance.Shortcuts.SetSlot(slotIndex, null);
            RefreshToolsShortcuts();
        };
        flyout.Items.Add(clear);
        var pos = e.GetPosition(native);
        flyout.ShowAt(
            native,
            new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = pos });
    }
#endif

    private void ApplyToolShortcutDrop(string toolId, int? replaceIndex)
    {
        if (replaceIndex is int idx)
            ToolService.Instance.Shortcuts.SetSlot(idx, toolId);
        else
            ToolService.Instance.Shortcuts.TryAppend(toolId);
        RefreshToolsShortcuts();
    }

#if WINDOWS
    private void WireWindowsToolCardDrag(Border border, ToolCardRow row)
    {
        border.HandlerChanged += (_, _) => AttachWindowsToolCardPointer(border, row);
        AttachWindowsToolCardPointer(border, row);
    }

    private void AttachWindowsToolCardPointer(Border border, ToolCardRow row)
    {
        if (border.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.Tag = new ToolWinDragTag { Border = border, Row = row };
        native.PointerPressed -= OnWindowsToolCardPointerPressed;
        native.PointerMoved -= OnWindowsToolCardPointerMoved;
        native.PointerReleased -= OnWindowsToolCardPointerReleased;
        native.PointerCanceled -= OnWindowsToolCardPointerCanceled;
        native.PointerCaptureLost -= OnWindowsToolCardPointerCaptureLost;

        native.PointerPressed += OnWindowsToolCardPointerPressed;
        native.PointerMoved += OnWindowsToolCardPointerMoved;
        native.PointerReleased += OnWindowsToolCardPointerReleased;
        native.PointerCanceled += OnWindowsToolCardPointerCanceled;
        native.PointerCaptureLost += OnWindowsToolCardPointerCaptureLost;
    }

    private static bool IsWinUiButtonSource(object? source)
    {
        for (var d = source as Microsoft.UI.Xaml.DependencyObject;
             d != null;
             d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
                return true;
        }

        return false;
    }

    private static bool TryGetWinElementBounds(VisualElement ve, out Rect bounds)
    {
        bounds = default;
        if (ve.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement fe)
            return false;
        if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
            return false;
        var origin = fe.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        bounds = new Rect(origin.X, origin.Y, fe.ActualWidth, fe.ActualHeight);
        return true;
    }

    private bool TryHitToolShortcut(Windows.Foundation.Point screenPos, out int? replaceIndex)
    {
        replaceIndex = null;
        foreach (var (slot, idx) in _toolShortcutDropTargets)
        {
            if (!TryGetWinElementBounds(slot, out var b))
                continue;
            if (screenPos.X >= b.Left && screenPos.X <= b.Right
                && screenPos.Y >= b.Top && screenPos.Y <= b.Bottom)
            {
                replaceIndex = idx;
                return true;
            }
        }

        // 松在快捷栏空白处：未满则追加
        if (!ToolService.Instance.Shortcuts.IsFull
            && ToolsShortcutHost != null
            && TryGetWinElementBounds(ToolsShortcutHost, out var host)
            && screenPos.X >= host.Left && screenPos.X <= host.Right
            && screenPos.Y >= host.Top && screenPos.Y <= host.Bottom)
        {
            replaceIndex = null;
            return true;
        }

        return false;
    }

    private Border CreateToolDragGhost(ToolCardRow row)
    {
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var line = ResolveThemeColor("Line") ?? Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");
        return new Border
        {
            WidthRequest = ToolDragGhostSize,
            HeightRequest = ToolDragGhostSize,
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = subtle,
            Opacity = 0.96,
            InputTransparent = true,
            Shadow = new Shadow
            {
                Brush = Colors.Black,
                Offset = new Point(0, 2),
                Radius = 6,
                Opacity = 0.28f
            },
            Content = CreateToolShortcutIcon(row.IconKey, text, size: 28)
        };
    }

    private void EnsureToolDragGhost(ToolCardRow row)
    {
        if (ToolsDragGhostLayer == null)
            return;

        if (_toolWinDragGhost == null)
        {
            _toolWinDragGhost = CreateToolDragGhost(row);
            ToolsDragGhostLayer.Children.Clear();
            ToolsDragGhostLayer.Children.Add(_toolWinDragGhost);
        }

        ToolsDragGhostLayer.IsVisible = true;
        ToolsDragGhostLayer.InputTransparent = true;
        ToolsDragGhostLayer.ZIndex = 1000;
    }

    private void MoveToolDragGhost(Windows.Foundation.Point screenPos)
    {
        if (_toolWinDragGhost == null || ToolsDragGhostLayer == null)
            return;
        if (!TryGetWinElementBounds(ToolsDragGhostLayer, out var layer))
            return;

        var x = screenPos.X - layer.X - ToolDragGhostSize / 2;
        var y = screenPos.Y - layer.Y - ToolDragGhostSize / 2;
        AbsoluteLayout.SetLayoutFlags(_toolWinDragGhost, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
        AbsoluteLayout.SetLayoutBounds(
            _toolWinDragGhost,
            new Rect(x, y, ToolDragGhostSize, ToolDragGhostSize));
    }

    private void ResetWindowsToolCardDragVisual()
    {
        if (_toolWinDragSource != null)
        {
            _toolWinDragSource.Opacity = 1;
            _toolWinDragSource = null;
        }

        if (ToolsDragGhostLayer != null)
        {
            ToolsDragGhostLayer.Children.Clear();
            ToolsDragGhostLayer.IsVisible = false;
        }

        _toolWinDragGhost = null;
    }

    private async void FinishWindowsToolCardDrag(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.Pointer pointer,
        Windows.Foundation.Point screenPos,
        bool cancelled)
    {
        if (_toolWinPointerEnding || _toolWinDragRow == null)
            return;

        _toolWinPointerEnding = true;
        var row = _toolWinDragRow;
        var wasDragging = _toolWinDragging;
        try
        {
            ResetWindowsToolCardDragVisual();
            try { native.ReleasePointerCapture(pointer); } catch { /* ignore */ }

            _toolWinDragRow = null;
            _toolWinDragging = false;

            if (cancelled || row == null)
                return;

            if (wasDragging)
            {
                if (TryHitToolShortcut(screenPos, out var replaceIndex)
                    && row.IsInstalled)
                {
                    ApplyToolShortcutDrop(row.Id, replaceIndex);
                    if (StatusLabel != null)
                        StatusLabel.Text = "已加入快捷操作";
                }
                else if (StatusLabel != null)
                {
                    StatusLabel.Text = "未放到快捷栏，已取消";
                }
                return;
            }

            // 未拖过阈值：当作单击主操作（原生指针已 Handled，Tap 不会再来）
            await HandleToolActionAsync(row, primary: true);
        }
        finally
        {
            _toolWinPointerEnding = false;
        }
    }

    private void OnWindowsToolCardPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (native.Tag is not ToolWinDragTag tag || !tag.Row.IsInstalled)
            return;
        if (!e.GetCurrentPoint(native).Properties.IsLeftButtonPressed)
            return;
        if (IsWinUiButtonSource(e.OriginalSource))
            return;

        native.CapturePointer(e.Pointer);
        var screen = e.GetCurrentPoint(null).Position;
        _toolWinDragOrigin = screen;
        _toolWinLastPos = screen;
        _toolWinDragSource = tag.Border;
        _toolWinDragRow = tag.Row;
        _toolWinDragging = false;
        e.Handled = true;
    }

    private void OnWindowsToolCardPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        var screen = e.GetCurrentPoint(null).Position;
        _toolWinLastPos = screen;

        if (!IsPhysicalLeftButtonDown())
        {
            FinishWindowsToolCardDrag(native, e.Pointer, screen, cancelled: false);
            e.Handled = true;
            return;
        }

        var dx = screen.X - _toolWinDragOrigin.X;
        var dy = screen.Y - _toolWinDragOrigin.Y;
        if (!_toolWinDragging && (Math.Abs(dx) >= PanDragThreshold || Math.Abs(dy) >= PanDragThreshold))
        {
            _toolWinDragging = true;
            if (_toolWinDragSource != null)
                _toolWinDragSource.Opacity = 0.55;
            EnsureToolDragGhost(_toolWinDragRow);
            if (StatusLabel != null)
                StatusLabel.Text = "拖到快捷操作栏松开";
        }

        if (_toolWinDragging)
            MoveToolDragGhost(screen);

        e.Handled = true;
    }

    private void OnWindowsToolCardPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        if (IsPhysicalLeftButtonDown())
        {
            e.Handled = true;
            return;
        }

        var screen = e.GetCurrentPoint(null).Position;
        _toolWinLastPos = screen;
        FinishWindowsToolCardDrag(native, e.Pointer, screen, cancelled: false);
        e.Handled = true;
    }

    private void OnWindowsToolCardPointerCanceled(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            e.Handled = true;
            return;
        }

        FinishWindowsToolCardDrag(native, e.Pointer, e.GetCurrentPoint(null).Position, cancelled: true);
        e.Handled = true;
    }

    private void OnWindowsToolCardPointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_toolWinPointerEnding || _toolWinDragRow == null)
            return;
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            return;
        }

        FinishWindowsToolCardDrag(native, e.Pointer, _toolWinLastPos, cancelled: false);
    }
#endif

    private async void ToolsImport_Clicked(object? sender, EventArgs e)
    {
        try
        {
            string? path;
#if WINDOWS
            // unpackaged / 管理员下 MAUI FilePicker 常 COMException，并弹出空警告框
            path = await MainThread.InvokeOnMainThreadAsync(() =>
                Platforms.Windows.Win32PathPicker.PickSingleFile(
                    title: Loc.T("Tool.ImportTitle"),
                    filter: "玄鸟工具包 (*.flytool)\0*.flytool\0可执行程序 (*.exe;*.bat;*.cmd)\0*.exe;*.bat;*.cmd\0所有文件 (*.*)\0*.*\0\0"));
#else
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Loc.T("Tool.ImportTitle"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.Android, new[] { "application/octet-stream", "*/*" } },
                    { DevicePlatform.iOS, new[] { "public.data" } },
                    { DevicePlatform.MacCatalyst, new[] { "public.data", "public.unix-executable" } }
                })
            });
            if (result == null) return;

            path = result.FullPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                await using var stream = await result.OpenReadAsync();
                path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), result.FileName);
                await using (var fs = File.Create(path))
                    await stream.CopyToAsync(fs);
            }
#endif
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            var plan = ToolService.Instance.AnalyzeImport(path);
            if (!plan.Ok)
            {
                await DisplayAlertAsync(Loc.T("Tool.ImportTitle"),
                    string.IsNullOrWhiteSpace(plan.Message) ? "无法导入所选文件" : plan.Message, "OK");
                return;
            }

            var overwrite = true;
            if (plan.HasConflict)
            {
                overwrite = await DisplayAlertAsync(
                    Loc.T("Tool.ImportTitle"),
                    string.Format(Loc.T("Tool.ImportOverwrite"), plan.DisplayName),
                    Loc.T("Tool.Overwrite"),
                    Loc.T("Tool.Discard"));
                if (!overwrite)
                {
                    StatusLabel.Text = Loc.T("Tool.ImportDiscarded");
                    return;
                }
            }

            var r = await ToolService.Instance.CommitImportAsync(plan, overwrite);
            StatusLabel.Text = r.Message;
            if (!r.Success)
            {
                await DisplayAlertAsync(Loc.T("Tool.ImportTitle"),
                    string.IsNullOrWhiteSpace(r.Message) ? "导入失败" : r.Message, "OK");
            }
            RefreshToolsPage();
        }
        catch (Exception ex)
        {
            var msg = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            await DisplayAlertAsync(Loc.T("Tool.ImportTitle"), msg, "OK");
        }
    }

    private void RegisterToolUiBridge()
    {
        if (_toolUiBridgeRegistered) return;
        _toolUiBridgeRegistered = true;
        FlyScreen.AppMaui.Tools.Ui.ToolUiBootstrap.RegisterAll(() => Navigation);
    }

    private async Task HandleToolActionAsync(ToolCardRow row, bool primary, bool fromMenu = false)
    {
        try
        {
            if (row.IsLocalProgram)
            {
                if (primary)
                {
                    var (ok, message) = ToolService.Instance.LaunchLocalProgram(row.Id);
                    if (!string.IsNullOrWhiteSpace(message))
                        StatusLabel.Text = message;
                    if (!ok && !string.IsNullOrWhiteSpace(message))
                        await DisplayAlertAsync(Loc.T("Tool.Title"), message, "OK");
                }
                else
                {
                    var r = ToolService.Instance.RemoveLocalProgram(row.Id);
                    StatusLabel.Text = r.Message;
                    RefreshToolsPage();
                }
                return;
            }

            if (!row.IsInstalled && primary)
            {
                if (row.IsInstalling) return;
                var r = await ToolService.Instance.InstallAsync(row.Id);
                if (r.Success)
                    StatusLabel.Text = r.Message;
                else
                    await DisplayAlertAsync(Loc.T("Tool.Install"), r.Message, "OK");
                RefreshToolsPage();
                return;
            }

            if (!primary && row.IsInstalled)
            {
                var r = await ToolService.Instance.UninstallAsync(row.Id);
                if (r.Success)
                    StatusLabel.Text = r.Message;
                else
                    await DisplayAlertAsync(Loc.T("Tool.Install"), r.Message, "OK");
                RefreshToolsPage();
                return;
            }

            if (primary)
            {
                var (ok, message) = await ToolService.Instance.PrimaryAsync(row, fromMenu);
                if (!string.IsNullOrWhiteSpace(message))
                    StatusLabel.Text = message;
                if (!ok && !string.IsNullOrWhiteSpace(message))
                    await DisplayAlertAsync(Loc.T("Tool.Title"), message, "OK");
                RefreshToolsPage();
            }
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Tool.Title"), ex.Message, "OK");
        }
    }

    private void RefreshProgramsPage()
    {
        var svc = ProgramService.Instance;
        foreach (var p in svc.Catalog.Items)
        {
            svc.Catalog.RefreshSize(p);
            svc.Runner.SyncStatus(p);
        }
        ProgList.ItemsSource = null;
        ProgList.ItemsSource = svc.Catalog.Items;
        Dispatcher.Dispatch(() => ApplyProgListColumns());
    }

    private IEnumerable<UserProgram> SelectedPrograms()
        => ProgramService.Instance.Catalog.Items.Where(p => p.IsSelected);

    private void ProgSelectAll_Changed(object? sender, CheckedChangedEventArgs e)
    {
        foreach (var p in ProgramService.Instance.Catalog.Items)
            p.IsSelected = e.Value;
    }

    private Task PushModalAsync(Page page, bool withNavBar = false)
    {
        MauiThemeService.ApplyToDialog(page);
        if (!withNavBar)
        {
            // 遮罩弹层：页底透明，半透明由 MauiDialogShell 内 BoxView 绘制
            page.BackgroundColor = Colors.Transparent;
            return Navigation.PushModalAsync(page, animated: true);
        }

        // 有顶栏：标题只出现在 NavigationPage（少数全页流程）
        var winBg = page.BackgroundColor;
        if (Application.Current?.Resources.TryGetValue("WinBg", out var bg) == true && bg is Color c)
            winBg = c;
        var shell = new NavigationPage(page)
        {
            BarBackgroundColor = winBg,
            BarTextColor = Application.Current?.Resources.TryGetValue("Text", out var t) == true && t is Color tc
                ? tc
                : Colors.Black,
            BackgroundColor = winBg
        };
        return Navigation.PushModalAsync(shell, animated: true);
    }

    private async Task<UiConfirmChoice> ShowConfirmAsync(ConfirmPage page)
    {
        // ConfirmPage 已 PrepareOverlayPage；页底保持透明
        page.BackgroundColor = Colors.Transparent;
        await Navigation.PushModalAsync(page, animated: true);
        return await page.Result;
    }

    private async void ProgAdd_Clicked(object? sender, EventArgs e)
    {
        var page = new ProgramAddPage();
        // 遮罩居中卡（对齐 Win 独立对话框），不用 NavigationPage
        await PushModalAsync(page, withNavBar: false);
        var ok = await page.Result;
        ShowPage(8);
        if (!ok) return;
        try
        {
            var prog = ProgramService.Instance.Catalog.Create(
                page.ProgramName, page.SelectedLanguage, page.NamespaceValue, page.FileNameValue, page.SelectedUiKind);
            RefreshProgramsPage();
            var folder = ProgramService.Instance.Catalog.GetFolder(prog);
            await DisplayAlertAsync(
                Loc.T("Prog.Add"),
                Loc.T("Prog.CreatedExternalDev", prog.Name, folder),
                "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Prog.Add"), ex.Message, "OK");
        }
    }

    private async void ProgDelete_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await DisplayAlertAsync(Loc.T("Prog.Delete"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        if (!await DisplayAlertAsync(Loc.T("Prog.Delete"), Loc.T("Prog.ConfirmDelete"), "OK", "Cancel"))
            return;
        await ProgramService.Instance.Runner.DeleteManyAsync(list);
        RefreshProgramsPage();
    }

    private async void ProgStart_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await DisplayAlertAsync(Loc.T("Prog.Start"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        await ProgramService.Instance.Runner.StartManyAsync(list);
        RefreshProgramsPage();
    }

    private async void ProgStop_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await DisplayAlertAsync(Loc.T("Prog.Stop"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        await ProgramService.Instance.Runner.StopManyAsync(list);
        RefreshProgramsPage();
    }

    private async void ProgRowStart_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowToggleAsync(prog);
    }

    private void ProgRowMore_Clicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not UserProgram prog) return;
        ProgRowMoreAsync(prog, btn);
    }

    private async void ProgRowEdit_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowEditAsync(prog);
    }

    private async Task ProgRowEditAsync(UserProgram prog)
    {
        var page = new ProgramEditorPage(prog);
        // 全页 Modal（保持 WinBg，勿走 PushModalAsync 的透明遮罩逻辑）
        await Navigation.PushModalAsync(page, animated: true);
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        await page.WhenClosed;
        ShowPage(8);
        RefreshProgramsPage();
    }

    private async void ProgRowDelete_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowDeleteAsync(prog);
    }

    private async Task ProgRowDeleteAsync(UserProgram prog)
    {
        if (prog.IsBuiltin
            || string.Equals(prog.Id, BuiltinPrograms.GenericSwipeId, StringComparison.OrdinalIgnoreCase))
        {
            await DisplayAlertAsync(Loc.T("Prog.ActDelete"), Loc.T("Prog.BuiltinNoDelete"), "OK");
            return;
        }
        if (!await DisplayAlertAsync(Loc.T("Prog.ActDelete"), Loc.T("Prog.ConfirmDelete"), "OK", "Cancel"))
            return;
        try { await ProgramService.Instance.Runner.DeleteAsync(prog); }
        catch (Exception ex) { await DisplayAlertAsync(Loc.T("Prog.ActDelete"), ex.Message, "OK"); }
        RefreshProgramsPage();
    }

    private void ProgRowLog_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        ProgRowLog(prog);
    }

    private void ProgRowLog(UserProgram prog)
    {
        _logProgramId = prog.Id;
        _logProgramName = prog.Name;
        _logPageFromLatest = 0;
        _openProgramLog = true;
        ShowPage(7);
    }

    private async void ProgRowShare_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowShareAsync(prog);
    }

    private async Task ProgRowShareAsync(UserProgram prog)
    {
        var share = ProgramShareService.Current;
        if (share == null)
        {
            await DisplayAlertAsync(Loc.T("Prog.ActShare"), Loc.T("Prog.ShareNone"), "OK");
            return;
        }

        try
        {
            var result = await share.ShareAsync(prog);
            var text = result.Reachable == 0
                ? Loc.T("Prog.ShareNone")
                : string.Format(Loc.T("Prog.ShareSent"), result.Sent);
            await DisplayAlertAsync(Loc.T("Prog.ActShare"), text, "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Prog.ActShare"), ex.Message, "OK");
        }
    }

    private void RefreshLogHint()
    {
        var baseHint = string.IsNullOrEmpty(_logProgramName)
            ? Loc.T("Log.Hint")
            : string.Format(Loc.T("Prog.LogFilter"), _logProgramName);
        LogHintText.Text = baseHint + " " + Loc.T("Log.SelectTip");
    }

    private AppLogLevelFilter CurrentLogLevelFilter()
    {
        return LogLevelFilter.SelectedIndex switch
        {
            1 => AppLogLevelFilter.Debug,
            2 => AppLogLevelFilter.Info,
            3 => AppLogLevelFilter.Warn,
            4 => AppLogLevelFilter.Error,
            _ => AppLogLevelFilter.All
        };
    }

    private void EnsureLogLevelFilterItems()
    {
        var selected = CurrentLogLevelFilter();
        _logFilterReady = false;
        LogLevelFilter.Items.Clear();
        LogLevelFilter.Items.Add(Loc.T("Log.LevelAll"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelDebug"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelInfo"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelWarn"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelError"));
        LogLevelFilter.SelectedIndex = selected switch
        {
            AppLogLevelFilter.Debug => 1,
            AppLogLevelFilter.Info => 2,
            AppLogLevelFilter.Warn => 3,
            AppLogLevelFilter.Error => 4,
            _ => 0
        };
        _logFilterReady = true;
        if (LogList.ItemsSource != _logItems)
            LogList.ItemsSource = _logItems;
    }

    private void ApplyLogPageChrome(AppLogPage page)
    {
        _logPageFromLatest = page.PageFromLatest;
        _logTotalPages = page.TotalPages;
        _logKnownTotal = page.TotalCount;
        LogPageText.Text = FormatLogPageText(page.TotalCount, page.PageFromLatest, page.TotalPages);
        LogPrevItem?.IsEnabled = page.HasOlder;
        LogNextItem?.IsEnabled = page.HasNewer;
        LogLatestItem?.IsEnabled = page.HasNewer || _logFrom != null || _logTo != null;
    }

    private string FormatLogPageText(int totalCount, int pageFromLatest, int totalPages)
    {
        if (totalCount == 0)
            return Loc.T("Log.Empty");
        if (_logFrom != null || _logTo != null)
        {
            var from = _logFrom ?? DateTime.MinValue;
            var to = _logTo ?? DateTime.MaxValue;
            return pageFromLatest == 0
                ? string.Format(Loc.T("Log.PageDateLatest"), from, to, totalCount)
                : string.Format(Loc.T("Log.PageDate"), from, to, pageFromLatest + 1, totalPages, totalCount);
        }
        return pageFromLatest == 0
            ? string.Format(Loc.T("Log.PageLatest"), totalCount)
            : string.Format(Loc.T("Log.Page"), pageFromLatest + 1, totalPages, totalCount);
    }

    private bool IsLogLiveMode()
        => _logPageFromLatest == 0 && _logFrom == null && _logTo == null;

    private void ReplaceLogItems(IReadOnlyList<AppLogEntry> items)
    {
        _logItems.Clear();
        foreach (var e in items)
            _logItems.Add(new LogListItem(e));
    }

    /// <summary>日志工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    private void ScrollLogToEnd()
    {
        if (_logItems.Count == 0) return;
        try
        {
            LogList.ScrollTo(_logItems[^1], position: ScrollToPosition.End, animate: false);
        }
        catch
        {
            // CollectionView 尚未布局完成时忽略
        }
    }

    private bool LogItemsSameTail(IReadOnlyList<AppLogEntry> items)
    {
        if (_logItems.Count != items.Count) return false;
        if (items.Count == 0) return true;
        return ReferenceEquals(_logItems[0].Entry, items[0])
               && ReferenceEquals(_logItems[^1].Entry, items[^1]);
    }

    private void RefreshLogPageLive()
    {
        if (!IsLogLiveMode()) return;
        var level = CurrentLogLevelFilter();
        var stick = _logStickToBottom;
        var delta = AppLog.DeltaSince(
            _logWatermark, level, _logProgramId, _logProgramName, AppLog.DefaultPageSize,
            _logFrom, _logTo);
        var uiChanged = false;

        if (delta.Reset)
        {
            uiChanged = !LogItemsSameTail(delta.Items);
            if (uiChanged)
                ReplaceLogItems(delta.Items);
            _logWatermark = _logItems.Count > 0 ? _logItems[^1].Entry : null;
            if (uiChanged)
                _logKnownTotal = Math.Max(_logKnownTotal, _logItems.Count);
        }
        else if (delta.Items.Count > 0)
        {
            foreach (var e in delta.Items)
                _logItems.Add(new LogListItem(e));
            _logWatermark = _logItems[^1].Entry;
            _logKnownTotal = Math.Max(_logKnownTotal + delta.Items.Count, _logItems.Count);
            uiChanged = true;
        }
        else
            return;

        if (!uiChanged)
            return;

        LogPageText.Text = FormatLogPageText(_logKnownTotal, 0, _logTotalPages);
        LogPrevItem?.IsEnabled = _logKnownTotal > AppLog.DefaultPageSize || _logTotalPages > 1;
        LogNextItem?.IsEnabled = false;
        LogLatestItem?.IsEnabled = false;

        _logStickToBottom = stick;
        if (stick)
            ScrollLogToEnd();
    }

    private void RefreshLogPage()
    {
        var level = CurrentLogLevelFilter();
        var page = AppLog.GetPage(
            _logPageFromLatest,
            AppLog.DefaultPageSize,
            level,
            _logProgramId,
            _logProgramName,
            _logFrom,
            _logTo);
        ApplyLogPageChrome(page);
        if (page.PageFromLatest == 0 && IsLogLiveMode())
        {
            var delta = AppLog.DeltaSince(
                null, level, _logProgramId, _logProgramName, AppLog.DefaultPageSize, _logFrom, _logTo);
            if (delta.Items.Count > 0)
                ReplaceLogItems(delta.Items);
            else
                ReplaceLogItems(page.Items);
            // 始终记下尾部水印；DeltaSince 用 SameEntry 兜底，避免每条日志 Reset 整表
            _logWatermark = _logItems.Count > 0 ? _logItems[^1].Entry : null;
            _logStickToBottom = true;
            ScrollLogToEnd();
        }
        else
        {
            ReplaceLogItems(page.Items);
            _logWatermark = null;
            _logStickToBottom = page.PageFromLatest == 0;
            if (_logStickToBottom)
                ScrollLogToEnd();
        }
    }

    private void LogRow_Tapped(object? sender, TappedEventArgs e)
    {
        // sender 可能是 GestureRecognizer 或 Border
        var item = (sender as BindableObject)?.BindingContext as LogListItem
                   ?? ((sender as TapGestureRecognizer)?.Parent as BindableObject)?.BindingContext as LogListItem;
        if (item == null) return;
        item.IsSelected = !item.IsSelected;
    }

    private void LogList_Scrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        _logStickToBottom = e.LastVisibleItemIndex >= Math.Max(0, _logItems.Count - 3);
    }

    private void LogFilter_Changed(object? sender, EventArgs e)
    {
        if (!_logFilterReady) return;
        _logPageFromLatest = 0;
        if (PageLog.IsVisible)
            RefreshLogPage();
    }

    private void LogPrev_Clicked(object? sender, EventArgs e)
    {
        _logPageFromLatest++;
        RefreshLogPage();
    }

    private void LogNext_Clicked(object? sender, EventArgs e)
    {
        if (_logPageFromLatest > 0)
            _logPageFromLatest--;
        RefreshLogPage();
    }

    private void LogLatest_Clicked(object? sender, EventArgs e)
    {
        _logFrom = null;
        _logTo = null;
        _logPageFromLatest = 0;
        RefreshLogPage();
    }

    private async void LogDate_Clicked(object? sender, EventArgs e)
    {
        var page = new LogDateRangePage(_logFrom, _logTo);
        // LogDateRangePage 已 PrepareOverlayPage（壳外全透明）
        await Navigation.PushModalAsync(page).ConfigureAwait(true);
        // 模态关闭后读取结果
        if (page.Result == LogDateRangePage.ResultKind.Cancel) return;
        if (page.Result == LogDateRangePage.ResultKind.Clear)
        {
            _logFrom = null;
            _logTo = null;
        }
        else
        {
            _logFrom = page.From;
            _logTo = page.To;
        }
        _logPageFromLatest = 0;
        RefreshLogPage();
    }

    private void LogClear_Clicked(object? sender, EventArgs e)
    {
        AppLog.Clear();
        _logPageFromLatest = 0;
        _logTotalPages = 0;
        _logKnownTotal = 0;
        _logFrom = null;
        _logTo = null;
        _logWatermark = null;
        _logItems.Clear();
        LogPageText.Text = Loc.T("Log.Empty");
        LogPrevItem?.IsEnabled = false;
        LogNextItem?.IsEnabled = false;
        LogLatestItem?.IsEnabled = false;
    }

    private async void LogCopy_Clicked(object? sender, EventArgs e)
    {
        var selected = _logItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusLabel.Text = Loc.T("Log.CopyEmpty");
            return;
        }

        var text = string.Join(Environment.NewLine, selected.Select(i => i.Display));
        try
        {
            await Clipboard.Default.SetTextAsync(text).ConfigureAwait(true);
            StatusLabel.Text = string.Format(Loc.T("Log.CopyOk"), selected.Count);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = ex.Message;
        }
    }

    private async void LogDownload_Clicked(object? sender, EventArgs e)
    {
        var text = AppLog.FormatExport(
            CurrentLogLevelFilter(),
            _logProgramId,
            _logProgramName,
            _logFrom,
            _logTo);
        if (string.IsNullOrEmpty(text))
        {
            await DisplayAlertAsync(Loc.T("Log.Download"), Loc.T("Log.DownloadEmpty"), "OK");
            return;
        }

        var fileName = AppLog.SuggestExportFileName();
        try
        {
#if ANDROID
            var saved = await TrySaveLogToAndroidDownloadsAsync(fileName, text).ConfigureAwait(true);
            if (saved != null)
            {
                await DisplayAlertAsync(Loc.T("Log.Download"),
                    string.Format(Loc.T("Log.DownloadOk"), saved), "OK");
                return;
            }
#endif
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(false)).ConfigureAwait(true);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = Loc.T("Log.Download"),
                File = new ShareFile(path, "text/plain")
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Log.Download"),
                string.Format(Loc.T("Log.DownloadFail"), ex.Message), "OK");
        }
    }

#if ANDROID
    private static async Task<string?> TrySaveLogToAndroidDownloadsAsync(string fileName, string text)
    {
        try
        {
            var activity = Platform.CurrentActivity;
            var resolver = activity?.ContentResolver;
            if (resolver == null) return null;

            if (!OperatingSystem.IsAndroidVersionAtLeast(29))
                return null;

            var values = new Android.Content.ContentValues();
            values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
            values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "text/plain");
            values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath,
                Android.OS.Environment.DirectoryDownloads);

            var collection = Android.Provider.MediaStore.Downloads.ExternalContentUri;
            if (collection == null) return null;
            var uri = resolver.Insert(collection, values);
            if (uri == null) return null;

            await using var stream = resolver.OpenOutputStream(uri);
            if (stream == null) return null;
            var bytes = Encoding.UTF8.GetBytes(text);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            return System.IO.Path.Combine(Android.OS.Environment.DirectoryDownloads ?? "Download", fileName);
        }
        catch
        {
            return null;
        }
    }
#endif

    /// <summary>手机端高级选项：通知/无障碍注入（Android 完整能力；iOS 通知本地提示，无障碍受系统限制）。</summary>
    private static bool SupportsPhoneInjectUi()
        => DeviceInfo.Platform == DevicePlatform.Android
           || DeviceInfo.Platform == DevicePlatform.iOS;

    private void WireNotifyInjectUi()
    {
        NotifyInjectRow.IsVisible = SupportsPhoneInjectUi();
        if (!NotifyInjectRow.IsVisible) return;
        if (DeviceInfo.Platform == DevicePlatform.iOS)
            NotifyInjectTipLabel.Text = Loc.T("Opt.NotifyInjectTip.iOS");
    }

    private void SyncNotifyInjectCheck()
    {
        if (!NotifyInjectRow.IsVisible) return;
        _notifyInjectUpdating = true;
        try { NotifyInjectCheck.IsChecked = _host.Settings.NotificationInject; }
        finally { _notifyInjectUpdating = false; }
    }

    private async void NotifyInject_Changed(object? sender, CheckedChangedEventArgs e)
    {
        // 仅改通知注入；不影响无障碍注入勾选/服务状态
        if (_notifyInjectUpdating || !SupportsPhoneInjectUi()) return;
        var want = e.Value;
        _host.Settings.NotificationInject = want;
        _host.Settings.Save();

#if ANDROID
        if (want && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            try
            {
                var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
                if (status != PermissionStatus.Granted)
                    status = await Permissions.RequestAsync<Permissions.PostNotifications>();
                if (status != PermissionStatus.Granted)
                    StatusLabel.Text = "未授予通知权限：系统可能不显示保活通知";
            }
            catch { /* ignore */ }
        }

        Platforms.Android.AndroidProgramWakeLock.RefreshNotificationInject(want);
        StatusLabel.Text = want
            ? "已开启通知注入：有子程序运行时将显示前台通知"
            : "已关闭通知注入：不再使用通知保活";
#elif IOS && !MACCATALYST
        if (want)
        {
            var granted = await Platforms.iOS.IosProgramNotifyHelper.RequestPermissionAsync();
            if (!granted)
                StatusLabel.Text = "未授予通知权限：系统可能不显示运行通知";
        }

        Platforms.iOS.IosProgramNotifyHelper.RefreshNotificationInject(want);
        StatusLabel.Text = want
            ? "已开启通知注入：有子程序运行时将显示本地通知"
            : "已关闭通知注入：不再显示运行通知";
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>勾选无障碍时顺带打开通知注入（可再单独取消；取消不影响无障碍）。</summary>
    private void EnsureNotificationInjectOnFromA11y()
    {
        if (!SupportsPhoneInjectUi()) return;
        if (_host.Settings.NotificationInject && NotifyInjectCheck.IsChecked == true)
            return;
        _host.Settings.NotificationInject = true;
        _host.Settings.Save();
        _notifyInjectUpdating = true;
        try { NotifyInjectCheck.IsChecked = true; }
        finally { _notifyInjectUpdating = false; }
#if ANDROID
        Platforms.Android.AndroidProgramWakeLock.RefreshNotificationInject(true);
        _ = RequestNotifyPermissionQuietAsync();
#elif IOS && !MACCATALYST
        Platforms.iOS.IosProgramNotifyHelper.RefreshNotificationInject(true);
        _ = Platforms.iOS.IosProgramNotifyHelper.RequestPermissionAsync();
#endif
    }

#if ANDROID
    private static async Task RequestNotifyPermissionQuietAsync()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted)
                await Permissions.RequestAsync<Permissions.PostNotifications>();
        }
        catch { /* ignore */ }
    }
#endif

    private void WireA11yInjectUi()
    {
        A11yInjectRow.IsVisible = SupportsPhoneInjectUi();
        if (!A11yInjectRow.IsVisible) return;

        if (DeviceInfo.Platform == DevicePlatform.iOS)
        {
            A11yInjectTipLabel.Text = Loc.T("Opt.A11yInjectTip.iOS");
            return;
        }

#if ANDROID
        if (_a11yInjectWired) return;
        _a11yInjectWired = true;
        Platforms.Android.FlyScreenInputAccessibilityService.EnsureSettingsWatch();
        Platforms.Android.FlyScreenInputAccessibilityService.EnabledChanged += () =>
            MainThread.BeginInvokeOnMainThread(SyncA11yInjectCheck);
#endif
    }

    private void SyncA11yInjectCheck()
    {
        if (!A11yInjectRow.IsVisible) return;
        _a11yInjectUpdating = true;
        try
        {
#if ANDROID
            // 只跟服务是否真的在跑。系统里开关还在、服务已停止时取消勾选。
            A11yInjectCheck.IsChecked = Platforms.Android.FlyScreenInputAccessibilityService.IsConnected;
#else
            // iOS 无跨应用注入服务，保持未勾选
            A11yInjectCheck.IsChecked = false;
#endif
        }
        finally
        {
            _a11yInjectUpdating = false;
        }
    }

    /// <summary>从系统设置返回时可调用，刷新无障碍勾选状态。绑定可能略晚，补两次。</summary>
    public void RefreshA11yInjectFromResume()
    {
        SyncA11yInjectCheck();
        var gen = ++_a11yRefreshGen;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () =>
        {
            if (gen == _a11yRefreshGen) SyncA11yInjectCheck();
        });
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1200), () =>
        {
            if (gen == _a11yRefreshGen) SyncA11yInjectCheck();
        });
    }

    private async void A11yInject_Changed(object? sender, CheckedChangedEventArgs e)
    {
        if (_a11yInjectUpdating || !SupportsPhoneInjectUi()) return;

#if ANDROID
        var wantOn = e.Value;
        var connected = Platforms.Android.FlyScreenInputAccessibilityService.IsConnected;
        var listed = Platforms.Android.FlyScreenInputAccessibilityService.IsListedInSecureSettings();

        if (wantOn)
        {
            // 开启无障碍时自动勾选通知注入；之后可单独取消通知，不牵动无障碍
            EnsureNotificationInjectOnFromA11y();
            if (connected) return;
            // 设置里已开但未连上：仍引导去设置重新开关
            var go = await DisplayAlertAsync(
                Loc.T("Opt.A11yInjectOpenTitle"),
                Loc.T("Opt.A11yInjectOpenBody"),
                Loc.T("Opt.A11yInjectGo"),
                Loc.T("Opt.A11yInjectLater"));
            if (go)
                Platforms.Android.FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
            // 未真正连上前：设置已开则保持勾选，否则弹回
            SyncA11yInjectCheck();
            return;
        }

        // 关闭无障碍：不改动通知注入勾选。停用是异步的，成功时等服务断开再刷新，避免马上被旧状态勾回去。
        if (connected)
        {
            if (!Platforms.Android.FlyScreenInputAccessibilityService.TryDisableSelf())
                SyncA11yInjectCheck();
            return;
        }

        if (listed)
            Platforms.Android.FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
        SyncA11yInjectCheck();
#elif IOS && !MACCATALYST
        if (e.Value)
        {
            await DisplayAlertAsync(
                Loc.T("Opt.A11yInjectOpenTitle"),
                Loc.T("Opt.A11yInjectOpenBody.iOS"),
                "确定");
            SyncA11yInjectCheck();
        }
#else
        await Task.CompletedTask;
#endif
    }

    private void NewKey_Clicked(object? sender, EventArgs e)
    {
        KeyEntry.Password = AppSettings.GenerateKey();
        KeyEntry.IsRevealed = true;
    }

    private async void SyncKey_Clicked(object? sender, EventArgs e)
    {
        var prevKey = _host.Settings.SecurityKey ?? "";
        _host.Settings.SecurityKey = (KeyEntry.Password ?? "").Trim();
        _host.Settings.Save();
        var (ok, msg) = await _host.SyncSecurityKeyAsync();
        if (ok)
        {
            await _host.ApplyNetworkingAsync(
                _host.Settings.TcpPort,
                _host.Settings.UdpPort,
                _host.Settings.PreferredNicId ?? "",
                _host.Settings.PreferredLocalIp ?? "",
                prevKey);
        }
        StatusLabel.Text = msg;
    }

    private async void Apply_Clicked(object? sender, EventArgs e)
    {
        _ = int.TryParse(TcpPortEntry.Text, out var tcp);
        _ = int.TryParse(UdpPortEntry.Text, out var udp);
        if (tcp <= 0) tcp = 15155;
        if (udp <= 0) udp = 15156;

        // 必须先采 prev，再写偏好网卡；否则 ApplyNetworking 永远认为网卡未变、不重绑监听
        var prevTcp = _host.Settings.TcpPort;
        var prevUdp = _host.Settings.UdpPort;
        var prevNic = _host.Settings.PreferredNicId ?? "";
        var prevIp = _host.Settings.PreferredLocalIp ?? "";
        var prevKey = _host.Settings.SecurityKey ?? "";

        // 基线在界面加载时取（控件会直接把设置对象改掉），最迟也要在所有写入之前取
        var snapshot = _settingsBaseline ?? SettingsSnapshot.Capture(_host.Settings);

        if (NicPicker.SelectedItem is NicInfo nic)
        {
            _host.Settings.PreferredNicId = nic.Id;
            _host.Settings.PreferredLocalIp = nic.IPv4;
        }

        _host.Settings.ConnectionEndpoints = _endpoints.ToList();

        var switchMode = HotF.IsChecked == true ? 0 : HotNum.IsChecked == true ? 1 : 2;
        var prevTheme = _host.Settings.UiTheme;
        var theme = ThemePicker.SelectedItem is ThemeListItem ti
            ? ti.Id
            : MauiThemeService.Light;
        var lang = ReadSelectedLanguage();

        var prevSlots = _host.Settings.MachineSlots.ToList();
        var newSlots = _slots.Select(s => s.Name).ToList();
        var prevSet = new HashSet<string>(
            LayoutSlotMerge.NonEmptyNames(prevSlots), StringComparer.OrdinalIgnoreCase);
        var newSet = new HashSet<string>(
            LayoutSlotMerge.NonEmptyNames(newSlots), StringComparer.OrdinalIgnoreCase);
        var removedAny = prevSet.Any(n => !newSet.Contains(n));
        var layoutMerge = !removedAny && newSet.Count >= prevSet.Count;

        var wantAutoStart = AutoStartCheck.IsChecked == true;
        using (var batch = _host.Settings.BeginBatchSave())
        {
            _host.ApplyFromUi(
            KeyEntry.Password ?? "",
            newSlots,
            _twoRow,
            tcp,
            udp,
            WrapMouseCheck.IsChecked == true,
            ShareClipboardCheck.IsChecked == true,
            TransferFileCheck.IsChecked == true,
            EasyMouseCheck.IsChecked == true,
            SameSubnetCheck.IsChecked == true,
            HideMouseCheck.IsChecked == true,
            DrawCursorCheck.IsChecked == true,
            ShowStatusCheck.IsChecked == true,
            wantAutoStart,
            BlockSaverCheck.IsChecked == true,
            ReleaseAllIdleCheck.IsChecked == true,
            ReadIdleActiveSeconds(),
            RelativeMouseCheck.IsChecked == true,
            BlockCornersCheck.IsChecked == true,
            switchMode,
            HotkeySettingsEntry.Text,
            HotkeyLockEntry.Text,
            HotkeyReconnectEntry.Text,
            HotkeyExitEntry.Text,
            theme,
            lang,
            ReadEdgeCrossModeUi());

            Loc.SetCulture(lang);
            UiWallpaperStore.ApplyThemePolicy(
                _host.Settings,
                MauiThemeService.SupportsWallpaper(theme),
                switchedOntoWallpaperTheme: !MauiThemeService.SupportsWallpaper(prevTheme)
                    && MauiThemeService.SupportsWallpaper(theme));
            _host.Settings.Save();
        }

        // 差异检测：只重刷真正变化的部分，避免每次「应用」都把主线程铺满
        var change = snapshot.Diff(_host.Settings);
        if (change == SettingsChange.None)
        {
            StatusLabel.Text = "设置已是最新：即时生效项（如作为中继节点）在勾选时已自动保存并生效，无需再应用";
            return;
        }

        if (change.Has(SettingsChange.Appearance))
        {
            MauiThemeService.Apply(theme, this, _host.Settings.UiWallpaperPath);
            RefreshWallpaperUi();
        }

        ApplyResponsiveLayout(Width);

        if (change.Has(SettingsChange.Language))
        {
            LoadUi();
            ApplyLocalizedUi();
            if (PageTools.IsVisible)
                RefreshToolsPage();
            // 本地化会改 Radio 文案；再强制字色（含延迟，避免 WinUI 仍用旧主题前景）
            RefreshOptionsRadioChrome();
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), RefreshOptionsRadioChrome);
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), RefreshOptionsRadioChrome);
        }

        RebuildMatrix();

        if (change.Has(SettingsChange.Layout))
        {
            if (layoutMerge)
                await _host.BroadcastLayoutMergeAsync();
            else
                await _host.BroadcastLayoutSyncAsync();
        }
        // 默认保持连接；仅端口/网卡/密钥/连接配置变化才重新评估对端
        if (change.Has(SettingsChange.Networking)
            || change.Has(SettingsChange.SecurityKey)
            || change.Has(SettingsChange.Endpoints))
            await _host.ApplyNetworkingAsync(prevTcp, prevUdp, prevNic, prevIp, prevKey);
        if (_host.Platform.SupportsAutoStart
            && _host.Platform.GetAutoStartEnabled() != wantAutoStart)
        {
            StatusLabel.Text = wantAutoStart
                ? "开机自启设置失败（需权限创建计划任务）"
                : "关闭开机自启失败";
        }
        else
            StatusLabel.Text = Loc.T("Sys.Applied");

        if (change.Has(SettingsChange.Behavior))
            await _host.BroadcastBehaviorSyncAsync();
    }

    public async Task OpenProjectionDialogAsync()
    {
        if (_host.ScreenExtend.IsRelaying)
        {
            await HandleProjectionTitleClickAsync();
            return;
        }

        if (_host.ScreenExtend.IsActive
            && _host.ScreenExtend.Role == FlyScreen.Services.ScreenExtend.ScreenExtendRole.Sink)
        {
            await DisplayAlertAsync(
                "投影",
                FlyScreen.Services.ScreenExtend.ScreenExtendConflict.DescribeLocalBusy(
                    FlyScreen.Services.ScreenExtend.ScreenExtendRole.Sink,
                    _host.ScreenExtend.Peer),
                "确定");
            return;
        }

        // 无 NavigationPage，避免系统顶栏白条；页内自定义标题 + 居中卡片
        await Navigation.PushModalAsync(new ProjectionDialogPage(_host), animated: true);
#if WINDOWS
        // Modal 会重置 WinUI 标题栏模板为浅色默认 → 跟刷，避免左右两截
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
    }

    private void PhoneProject_Clicked(object? sender, EventArgs e)
        => _ = RunProjectionEntryAsync();

    /// <summary>标题栏投影按钮入口（Maui-Win 原生标题栏回调）。</summary>
    public Task HandleProjectionTitleClickAsync() => RunProjectionEntryAsync();

    /// <summary>主界面 / 托盘投影入口：进行中则停止，中继确认停止，接收中则提示，否则弹窗。</summary>
    private async Task RunProjectionEntryAsync()
    {
        try
        {
            if (_host.ScreenExtend.IsRelaying)
            {
                var page = new ConfirmPage(
                    Loc.T("ProjUi.Relay.StopTitle"),
                    Loc.T("ProjUi.Relay.StopConfirm"),
                    Loc.T("ProjUi.Relay.StopPrimary"),
                    secondaryText: null);
                var choice = await ShowConfirmAsync(page).ConfigureAwait(true);
                if (choice != UiConfirmChoice.Primary) return;
                await _host.StopProjectionAsync();
                OnDeviceProjectSessionEndedIfNeeded();
                RefreshPhoneProjectButton();
                RefreshDiscovery();
                return;
            }

            if (_host.ScreenExtend.IsActive
                && _host.ScreenExtend.Role == FlyScreen.Services.ScreenExtend.ScreenExtendRole.Host)
            {
                await _host.StopProjectionAsync();
                RefreshPhoneProjectButton();
                return;
            }

            await OpenProjectionDialogAsync();
            RefreshPhoneProjectButton();
        }
        catch
        {
            /* ignore */
        }
    }

    private void RefreshPhoneProjectButton()
    {
        if (PhoneProjectBtn == null) return;
        var phase = ProjectionUi.Resolve(_host.ScreenExtend);
        var chrome = ProjectionUi.Title(phase);
        MauiAppIcons.SetIconButton(PhoneProjectBtn, chrome.IconCode, ProjectionUi.FormatLine(chrome), 16, 3);
        PhoneProjectBtn.Appearance = chrome.Emphasized
            ? FlyScreen.Ui.Appearance.ControlAppearance.SoftPrimary
            : FlyScreen.Ui.Appearance.ControlAppearance.Secondary;
        ToolTipProperties.SetText(PhoneProjectBtn,
            phase == ProjectionUiPhase.Relaying
                ? ProjectionUi.RelayTooltip(_host.ScreenExtend)
                : chrome.Tooltip);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.Refresh();
#endif
    }

    /// <summary>
    /// Maui-Win：内容放得下时禁用高级页滚动，避免滚轮橡皮筋「微压缩」；
    /// 窗口过矮仍允许纵向滚动。手机端保持默认可滚。
    /// </summary>
    private void EnsureOptionsScrollPolicy()
    {
        if (PageOptions == null) return;
        if (!_optionsScrollHooked)
        {
            _optionsScrollHooked = true;
            PageOptions.SizeChanged += (_, _) => UpdateOptionsScrollPolicy();
            PageOptions.HandlerChanged += (_, _) => Dispatcher.Dispatch(UpdateOptionsScrollPolicy);
            if (OptionsContentRoot != null)
                OptionsContentRoot.SizeChanged += (_, _) => UpdateOptionsScrollPolicy();
            // 默认先关滚动，布局后再按需打开（矮屏/手机始终允许滚）
            PageOptions.Orientation = ScrollOrientation.Neither;
        }

        UpdateOptionsScrollPolicy();
    }

    private void UpdateOptionsScrollPolicy()
    {
        if (PageOptions == null) return;
        var viewport = PageOptions.Height;
        // ScrollView 给子级无限高，* 行撑不开；用视口高度作最小高，功能卡才能填满
        if (OptionsContentRoot != null && viewport > 1
            && _ui.Kind == MauiUiProfileKind.Desktop)
            OptionsContentRoot.MinimumHeightRequest = viewport;
        else if (OptionsContentRoot != null)
            OptionsContentRoot.ClearValue(VisualElement.MinimumHeightRequestProperty);

        var contentH = OptionsContentRoot?.Height ?? 0;
        var forceScroll = _ui.Kind is MauiUiProfileKind.PhoneLandscape or MauiUiProfileKind.PhonePortrait
                          || _ui.Kind == MauiUiProfileKind.Tablet;
        var needScroll = PageOptions.IsVisible
                         && viewport > 1
                         && (forceScroll || contentH > viewport + 2);
        // 手机/平板：高级页始终可竖滚，避免矮屏裁切
        if (forceScroll && PageOptions.IsVisible)
            needScroll = true;

        PageOptions.Orientation = needScroll ? ScrollOrientation.Vertical : ScrollOrientation.Neither;
#if WINDOWS
        if (PageOptions.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
        {
            sv.VerticalScrollMode = needScroll
                ? Microsoft.UI.Xaml.Controls.ScrollMode.Enabled
                : Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.VerticalScrollBarVisibility = needScroll
                ? Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Auto
                : Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.IsScrollInertiaEnabled = needScroll;
        }
#endif
    }

    private void LoadEdgeCrossModeUi(int mode)
    {
        EdgeCrossBarrierRadio.IsChecked = mode is < 1 or > 3;
        EdgeCrossDoubleRadio.IsChecked = mode == 1;
        EdgeCrossSpeedRadio.IsChecked = mode == 2;
        EdgeCrossHotkeyRadio.IsChecked = mode == 3;
        RefreshEdgeCrossTip();
    }

    private int ReadEdgeCrossModeUi()
    {
        if (EdgeCrossDoubleRadio.IsChecked == true) return 1;
        if (EdgeCrossSpeedRadio.IsChecked == true) return 2;
        if (EdgeCrossHotkeyRadio.IsChecked == true) return 3;
        return 0;
    }

    /// <summary>「空闲判定」下拉预设（秒）。</summary>
    private static readonly int[] IdleActiveOptions = [60, 120, 300, 600];

    /// <summary>重建「空闲判定」选择项（语言切换或加载设置时），并选中 <paramref name="seconds"/>。</summary>
    private void RefreshIdleActivePicker(int seconds)
    {
        var target = IdleBlockPolicy.ClampActiveIdleSeconds(seconds);
        var items = IdleActiveOptions.ToList();
        if (!items.Contains(target)) items.Add(target);
        items.Sort();

        IdleActivePicker.ItemsSource = items;
        IdleActivePicker.SelectedItem = target;
    }

    private int ReadIdleActiveSeconds()
        => IdleActivePicker.SelectedItem is int seconds
            ? IdleBlockPolicy.ClampActiveIdleSeconds(seconds)
            : IdleBlockPolicy.DefaultActiveIdleSeconds;

    private void EdgeCrossMode_Changed(object? sender, CheckedChangedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: not true }) return;
        RefreshEdgeCrossTip();
    }

    private void EnsureEdgeCrossTipWidthHook()
    {
        if (_edgeCrossTipWidthHooked) return;
        _edgeCrossTipWidthHooked = true;
        if (EdgeCrossColumn != null)
            EdgeCrossColumn.SizeChanged += (_, _) => ConstrainEdgeCrossTipWidth();
        if (OptionsFeatGrid != null)
            OptionsFeatGrid.SizeChanged += (_, _) => ConstrainEdgeCrossTipWidth();
        if (EdgeCrossTipText != null)
            EdgeCrossTipText.HandlerChanged += (_, _) => ConstrainEdgeCrossTipWidth();
    }

    /// <summary>
    /// Maui-Win Label 在 VerticalStack 里常按无限宽测量，WordWrap 无效；
    /// 必须把列宽写进 WidthRequest，并同步原生 TextBlock.TextWrapping。
    /// </summary>
    private void ConstrainEdgeCrossTipWidth()
    {
        if (EdgeCrossTipText == null) return;
        EnsureEdgeCrossTipWidthHook();

        double w = 0;
        if (EdgeCrossColumn is { Width: > 1 })
            w = EdgeCrossColumn.Width;
        else if (OptionsFeatGrid is { Width: > 1 })
            w = (OptionsFeatGrid.Width - OptionsFeatGrid.ColumnSpacing * 2) / 3.0;

        if (w < 8)
            return;

        // 略留余量，避免贴边裁切
        var tipW = Math.Max(40, w - 2);
        if (Math.Abs(EdgeCrossTipText.WidthRequest - tipW) > 0.5)
            EdgeCrossTipText.WidthRequest = tipW;

        EdgeCrossTipText.LineBreakMode = LineBreakMode.WordWrap;
        EdgeCrossTipText.MaxLines = 8;

#if WINDOWS
        if (EdgeCrossTipText.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBlock tb)
        {
            tb.TextWrapping = Microsoft.UI.Xaml.TextWrapping.WrapWholeWords;
            tb.Width = tipW;
            tb.MaxWidth = tipW;
        }
#endif
        EdgeCrossTipText.InvalidateMeasure();
    }

    private void RefreshEdgeCrossTip()
    {
        if (EdgeCrossTipText == null) return;
        var key = ReadEdgeCrossModeUi() switch
        {
            1 => "Tip.EdgeCross.DoubleTap",
            2 => "Tip.EdgeCross.SpeedBurst",
            3 => "Tip.EdgeCross.HotkeyOnly",
            _ => "Tip.EdgeCross.BarrierFree"
        };
        EdgeCrossTipText.Text = Loc.T(key);
        ConstrainEdgeCrossTipWidth();
    }

    /// <summary>高级页显隐后强制重测：穿边说明换行、快捷键行高。</summary>
    private void RelayoutOptionsPage()
    {
        EnsureEdgeCrossTipWidthHook();
        RefreshEdgeCrossTip();
        HotSwitchRow?.InvalidateMeasure();
        HotCard?.InvalidateMeasure();
        EdgeCrossColumn?.InvalidateMeasure();
        OptionsContentRoot?.InvalidateMeasure();
        PageOptions?.InvalidateMeasure();
#if WINDOWS
        // 列宽往往在下一帧才稳定，连补两帧
        foreach (var ms in new[] { 16, 50 })
        {
            var delay = ms;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), () =>
            {
                if (PageOptions?.IsVisible != true) return;
                ConstrainEdgeCrossTipWidth();
                HotSwitchRow?.InvalidateMeasure();
                OptionsContentRoot?.InvalidateMeasure();
                UpdateOptionsScrollPolicy();
            });
        }
#endif
    }

    /// <summary>
    /// 主题切换或进入高级页：强制 RadioButton 字色/背景与资源 Text 一致。
    /// WinUI 上 DynamicResource 常不刷新 Radio；Android 首次可见也会吃到 Material 深色底。
    /// </summary>
    private void RefreshOptionsRadioChrome()
        => MauiThemeService.RefreshRadioButtonsInVisualTree(this);

    private async void Reconnect_Clicked(object? sender, EventArgs e)
    {
        if (_host.Connections.NeedsListenRebind())
            await _host.RestartNetworkingAsync();
        else
            await _host.Connections.ReconnectNowAsync();
        StatusLabel.Text = "正在重新连接…";
    }

    private async void OpenTouchpad_Clicked(object? sender, EventArgs e)
    {
        if (_selected == null || _selected.IsEmpty)
        {
            StatusLabel.Text = "请先在布局中选中要控制的电脑";
            return;
        }

        if (_selected.IsLocal)
        {
            StatusLabel.Text = "请选择一台非本机的电脑再打开触控板";
            return;
        }

        var peer = (_selected.Name ?? "").Trim();
        if (string.IsNullOrEmpty(peer))
        {
            StatusLabel.Text = "所选槽位无效";
            return;
        }

        if (!_host.Connections.GetPeerStatus(peer).AnyAlive)
        {
            StatusLabel.Text = $"「{peer}」未连接，请先点「刷新」或检查密钥/网络";
            return;
        }

        try
        {
            TouchpadBtn.IsEnabled = false;
            var page = new PhoneTouchpadPage(peer);
            // Shell 内 Push；若无 Shell 则用页内 Navigation
            var nav = Shell.Current?.Navigation ?? Navigation;
            await nav.PushAsync(page, animated: true);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"打开触控板失败：{ex.Message}";
        }
        finally
        {
            TouchpadBtn.IsEnabled = true;
        }
    }

    private void RefreshNics_Clicked(object? sender, EventArgs e) => RefreshNics();

    private void RefreshNics()
    {
        var nics = NicService.ListSelectableIpv4Nics().ToList();
        NicPicker.ItemsSource = nics;
        NicPicker.ItemDisplayBinding = new Binding(nameof(NicInfo.ShortDisplay));
        var preferred = NicService.ResolvePreferred(_host.Settings.PreferredNicId, _host.Settings.PreferredLocalIp);
        NicPicker.SelectedItem = preferred != null
            ? nics.FirstOrDefault(n => n.Id == preferred.Id && n.IPv4 == preferred.IPv4) ?? nics.FirstOrDefault()
            : nics.FirstOrDefault();
    }

    private void RefreshListeningStatusLabel()
    {
        var endpoint = $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}";
        var text = StatusLabel.Text ?? "";
        if (text.Contains(endpoint, StringComparison.Ordinal)
            || text.Contains(_host.Connections.BindIp, StringComparison.Ordinal))
            StatusLabel.Text = Loc.T("Status.Listening", endpoint);
    }

    private async void RefreshDiscovery_Clicked(object? sender, EventArgs e)
    {
        StatusLabel.Text = Loc.T("Net.RefreshDiscovery");
        try
        {
            await RevalidateEndpointsAsync().ConfigureAwait(true);
            await _host.Connections.RefreshDiscoveryProbeAsync().ConfigureAwait(true);
        }
        catch
        {
            // 探测失败仍刷新清单
        }

        RefreshDiscovery();
        StatusLabel.Text = Loc.T("Net.DeviceMgmtTitle") + " · " + Loc.T("Net.RefreshDiscovery");
    }

    private void RefreshDiscovery()
    {
        foreach (var slot in _slots.Where(s => s.Enabled && !s.IsLocal))
        {
            var ip = _host.Connections.Discovery.FindIp(slot.Name);
            if (ip != null) slot.ResolvedIp = ip;
        }

        var items = DeviceInventoryBuilder.Build(
            _host.Connections.Discovery.GetPeers(),
            _slots.ToList(),
            _endpoints.ToList(),
            _host.Settings.RemoteBindings,
            LocalPeerIdentity.MachineName,
            CollectDeviceProjectingPeers(),
            _host.Connections.LocalAnnounceIp,
            _host.Connections.BuildPeerPathContext());

        var filter = _devFilterIndex switch
        {
            2 => DeviceInventoryItem.KindRemote,
            3 => DeviceInventoryItem.KindService,
            1 => DeviceInventoryItem.KindLocal,
            _ => (int?)null
        };

        // 内容未变则跳过 Clear/Add，避免闪烁与点击落空；WinUI 勿反复替换 ItemsSource
        var filtered = filter is int kind
            ? items.Where(i => i.Kind == kind).ToList()
            : items;
        DeviceInventoryItem.ReplaceIfChanged(_deviceInventory, filtered);
        if (!ReferenceEquals(BindableLayout.GetItemsSource(DeviceInventoryList), _deviceInventory))
            BindableLayout.SetItemsSource(DeviceInventoryList, _deviceInventory);
        // BindableLayout 重建行后按当前档位收窄列
        Dispatcher.Dispatch(ApplyDeviceListColumns);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            LocalPeerIdentity.MachineName,
            Environment.MachineName
        };
        foreach (var s in _slots)
            if (!string.IsNullOrWhiteSpace(s.Name)) used.Add(s.Name);

        var peers = _host.Connections.Discovery.GetPeers()
            .Where(p => !string.IsNullOrWhiteSpace(p.MachineName) && !used.Contains(p.MachineName))
            .ToList();
        _discovery = new ObservableCollection<DiscoveredPeer>(peers);
        if (DiscoveryList != null)
            DiscoveryList.ItemsSource = _discovery;
    }

    private void EnsureNetworkBreadcrumb()
    {
        if (_networkBreadcrumbWired || NetworkBreadcrumbHost == null) return;
        NetworkBreadcrumbHost.Children.Clear();
        NetworkBreadcrumbHost.Children.Add(_networkBreadcrumb);
        _networkBreadcrumb.SegmentClicked += (_, e) =>
        {
            var seg = e.Segment;
            if (seg.Id is "network" or "conn")
                ShowNetworkSubPage("conn");
            else if (seg.Id == "devices")
                ShowNetworkSubPage("devices");
        };
        _networkBreadcrumbWired = true;
    }

    private void RefreshNetworkBreadcrumb()
    {
        EnsureNetworkBreadcrumb();
        var onDevices = _networkSubPage == "devices";
        _networkBreadcrumb.SetItems(
        [
            new BreadcrumbSegment { Id = "network", Title = Loc.T("Nav.Network"), IsActive = false, IsClickable = true },
            new BreadcrumbSegment { Id = "conn", Title = Loc.T("Net.ConnConfigTitle"), IsActive = !onDevices, IsClickable = true },
            new BreadcrumbSegment { Id = "devices", Title = Loc.T("Net.DeviceMgmtTitle"), IsActive = onDevices, IsClickable = true }
        ]);
    }

    private void ShowNetworkSubPage(string page)
    {
        _networkSubPage = page == "devices" ? "devices" : "conn";
        if (PanelConnConfig != null)
            PanelConnConfig.IsVisible = _networkSubPage == "conn";
        if (PanelDeviceMgmt != null)
            PanelDeviceMgmt.IsVisible = _networkSubPage == "devices";
        RefreshNetworkBreadcrumb();
        // 先切面板再排队刷清单，避免网卡枚举堵在点击同步路径上
        if (_networkSubPage == "devices")
            QueueDiscoveryRefresh();
    }

    private void DevFilter_Clicked(object? sender, EventArgs e)
    {
        var index = sender switch
        {
            _ when ReferenceEquals(sender, DevFilterLocal) => 1,
            _ when ReferenceEquals(sender, DevFilterRemote) => 2,
            _ when ReferenceEquals(sender, DevFilterService) => 3,
            _ => 0
        };
        SetDeviceFilter(index);
    }

    /// <summary>设备筛选当前项（0 全部 / 1 本地 / 2 远程 / 3 服务）。</summary>
    private void SetDeviceFilter(int index)
    {
        _devFilterIndex = index;
        var map = new[] { DevFilterAll, DevFilterLocal, DevFilterRemote, DevFilterService };
        for (var i = 0; i < map.Length; i++)
        {
            if (map[i] is { } btn)
                btn.Appearance = i == index ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        }
        if (IsLoaded) QueueDiscoveryRefresh();
    }

    private void QueueDiscoveryRefresh()
    {
        if (Interlocked.Exchange(ref _discoveryRefreshQueued, 1) != 0)
            return;
        // 让出当前点击帧，面板先可见再刷
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1), () =>
        {
            Interlocked.Exchange(ref _discoveryRefreshQueued, 0);
            RefreshDiscovery();
        });
    }

    private void ReloadEndpointListFromSettings()
    {
        var s = _host.Settings;
        s.EnsureCollections();
        var before = s.ConnectionEndpoints.Count;
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);
        if (s.ConnectionEndpoints.Count != before)
            s.Save();
        _endpoints.Clear();
        foreach (var ep in s.ConnectionEndpoints)
            _endpoints.Add(ep);
        BindEndpointList();
    }

    private void BindEndpointList()
    {
        if (EndpointList == null) return;
        BindableLayout.SetItemsSource(EndpointList, null);
        BindableLayout.SetItemsSource(EndpointList, _endpoints);
        // 模板生成后再收窄手机列宽
        Dispatcher.Dispatch(() => ApplyConnConfigListColumns());
    }

    private void PersistEndpoints(bool saveFile = true)
    {
        var s = _host.Settings;
        s.EnsureCollections();
        s.ConnectionEndpoints = _endpoints.ToList();
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);
        _endpoints.Clear();
        foreach (var ep in s.ConnectionEndpoints)
            _endpoints.Add(ep);
        if (saveFile)
            s.Save();
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
    }

    private void AddEndpoint_Clicked(object? sender, EventArgs e)
    {
        _endpoints.Add(new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote });
        PersistEndpoints();
        BindEndpointList();
        StatusLabel.Text = Loc.T("Net.EndpointAdded");
    }

    private void EndpointKind_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (sender is not Picker { IsLoaded: true, BindingContext: ConnectionEndpoint ep } picker)
            return;
        if (picker.SelectedIndex < 0) return;
        var kind = picker.SelectedIndex switch
        {
            1 => ConnectionEndpoint.KindRelay,
            2 => ConnectionEndpoint.KindDisabled,
            _ => ConnectionEndpoint.KindRemote
        };
        ApplyEndpointKindChange(ep, kind);
    }

    private void ApplyEndpointKindChange(ConnectionEndpoint ep, int kind)
    {
        var prev = ep.Kind;
        if (prev == kind) return;

        ep.Kind = kind;
        if (kind == ConnectionEndpoint.KindDisabled)
        {
            ep.ApplyDisabledLocalState();
            _ = _host.Connections.ReleaseRelayEndpointAsync(ep.Id);
        }
        else if (prev == ConnectionEndpoint.KindRelay)
        {
            DropRelayRegistration(ep);
        }

        PersistEndpoints();
        if (kind == ConnectionEndpoint.KindDisabled || prev == ConnectionEndpoint.KindRelay)
            RefreshDiscovery();
    }

    private void RelayNode_CheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (sender is not CheckBox { IsLoaded: true, BindingContext: ConnectionEndpoint ep } box) return;
        if (ep.ActAsRelayNode == box.IsChecked) return;
        ep.ActAsRelayNode = box.IsChecked;
        try { _host.Settings.Save(); } catch { /* ignore */ }
        _host.Connections.NotifyRelayNodeOptionChanged(ep);
    }

    /// <summary>离开服务类型或删除配置：拆掉注册长连接，信令服务随即离线。</summary>
    private void DropRelayRegistration(ConnectionEndpoint ep)
    {
        ep.ClearVerification();
        ep.LastError = "";
        ep.State = ConnectionEndpoint.StateDisconnected;
        _ = _host.Connections.ReleaseRelayEndpointAsync(ep.Id);
    }

    private int ReadUiTcpPort()
        => int.TryParse(TcpPortEntry?.Text, out var p) && p is > 0 and <= 65535
            ? p
            : (_host.Settings.TcpPort > 0 ? _host.Settings.TcpPort : 15155);

    private async void TestEndpoint_Clicked(object? sender, EventArgs e)
    {
        var ep = ResolveEndpointFromButton(sender);
        if (ep == null) return;
        await TestEndpointAsync(ep).ConfigureAwait(true);
    }

    /// <summary>
    /// 连接配置表格里的操作按钮是控件库的 ui:Button（Border 派生），
    /// 直接用 <c>sender as Button</c> 永远为 null，必须按控件库类型取。
    /// </summary>
    private static ConnectionEndpoint? ResolveEndpointFromButton(object? sender)
        => sender switch
        {
            FlyScreen.Ui.Maui.Controls.Button ui => (ui.CommandParameter ?? ui.BindingContext) as ConnectionEndpoint,
            Button native => (native.CommandParameter ?? native.BindingContext) as ConnectionEndpoint,
            _ => null
        };

    private async Task RevalidateEndpointsAsync()
    {
        foreach (var ep in _endpoints.ToList())
        {
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            await TestEndpointAsync(ep, updateStatusBar: false).ConfigureAwait(true);
        }
    }

    private async Task TestEndpointAsync(ConnectionEndpoint ep, bool updateStatusBar = true)
    {
        if (ep.Kind == ConnectionEndpoint.KindDisabled) return;

        if (updateStatusBar)
            StatusLabel.Text = Loc.T("Net.TestingEndpoint");

        bool ok;
        string message;
        if (ep.Kind == ConnectionEndpoint.KindRelay)
        {
            var relay = await _host.Connections.ConnectRelayEndpointAsync(ep).ConfigureAwait(true);
            ok = relay.Ok;
            message = relay.Message;
        }
        else
        {
            var result = await ConnectionEndpointProbe.TestAsync(ep, ReadUiTcpPort()).ConfigureAwait(true);
            ok = result.Ok;
            message = result.Message;
            if (result.Ok)
            {
                ep.LastError = "";
                ep.LastRttMs = result.RttMs;
                ep.DiscoveredDevices = [];
                ep.VerifiedPeerName = result.VerifiedPeerName?.Trim() ?? "";
                ep.State = ConnectionEndpoint.StateConnected;
            }
            else
            {
                ep.ClearVerification();
                ep.LastError = result.Message;
                ep.State = ConnectionEndpoint.StateError;
            }
        }

        PersistEndpoints();
        if (updateStatusBar)
            StatusLabel.Text = ok ? $"{Loc.T("Net.TestOk")}: {message}" : $"{Loc.T("Net.TestFail")}: {message}";
        BindEndpointList();
        RefreshDiscovery();
    }

    private void DeleteEndpoint_Clicked(object? sender, EventArgs e)
    {
        var ep = ResolveEndpointFromButton(sender);
        if (ep == null) return;
        DropRelayRegistration(ep);
        _endpoints.Remove(ep);
        PersistEndpoints();
        BindEndpointList();
        RefreshDiscovery();
    }

    private void DevicePrimaryAction_Clicked(object? sender, EventArgs e)
        => RunDevicePrimaryAction(ResolveDeviceInventoryItem(sender));

    private void DevicePrimaryAction_Tapped(object? sender, TappedEventArgs e)
        => RunDevicePrimaryAction(ResolveDeviceInventoryItem(sender));

    private void DeviceSecondaryAction_Clicked(object? sender, EventArgs e)
        => RunDeviceSecondaryAction(ResolveDeviceInventoryItem(sender));

    private void DeviceSecondaryAction_Tapped(object? sender, TappedEventArgs e)
        => RunDeviceSecondaryAction(ResolveDeviceInventoryItem(sender));

    private static DeviceInventoryItem? ResolveDeviceInventoryItem(object? sender)
    {
        if (sender is TapGestureRecognizer tap)
        {
            if (tap.CommandParameter is DeviceInventoryItem fromParam)
                return fromParam;
            if (tap.Parent is BindableObject { BindingContext: DeviceInventoryItem fromParent })
                return fromParent;
        }

        if (sender is Button btn)
        {
            if (btn.CommandParameter is DeviceInventoryItem fromCmd)
                return fromCmd;
            if (btn.BindingContext is DeviceInventoryItem fromBtn)
                return fromBtn;
        }

        if (sender is BindableObject { BindingContext: DeviceInventoryItem fromBo })
            return fromBo;

        if (sender is Element el)
        {
            for (var n = el; n != null; n = n.Parent)
            {
                if (n.BindingContext is DeviceInventoryItem item)
                    return item;
            }
        }

        return null;
    }

    private void RunDevicePrimaryAction(DeviceInventoryItem? item)
    {
        if (item == null) return;
        switch (item.Kind)
        {
            case DeviceInventoryItem.KindLocal:
                // 布局中的其它电脑：与远程/服务一样，请对端作 Host 推到所选 Sink
                if (!item.IsLocalMachine && item.LayoutSlotIndex >= 0)
                {
                    _ = ToggleDeviceProjectAsync(item);
                    break;
                }

                if (item.LayoutSlotIndex >= 0)
                {
                    ShowPage(0);
                    if (item.LayoutSlotIndex < _slots.Count)
                    {
                        foreach (var s in _slots) s.IsSelected = false;
                        _slots[item.LayoutSlotIndex].IsSelected = true;
                        _selected = _slots[item.LayoutSlotIndex];
                    }
                    StatusLabel.Text = string.Format(Loc.T("Net.LocatedSlot"), item.LayoutPositionLabel);
                }
                else if (item.Peer != null)
                    TryAddPeer(item.Peer.MachineName);
                break;
            case DeviceInventoryItem.KindRemote:
            case DeviceInventoryItem.KindService:
                _ = ToggleDeviceProjectAsync(item);
                break;
        }
    }

    private void RunDeviceSecondaryAction(DeviceInventoryItem? item)
    {
        if (item == null) return;
        if (item.Kind == DeviceInventoryItem.KindLocal && item.LayoutSlotIndex >= 0 && !item.IsLocalMachine)
        {
            var slot = _slots.ElementAtOrDefault(item.LayoutSlotIndex);
            if (slot != null) RemoveSlot(slot);
        }
        else if (item.Kind is DeviceInventoryItem.KindRemote or DeviceInventoryItem.KindService)
            _ = PromptUnbindDeviceAsync(item);
    }

    private readonly HashSet<string> _deviceMgmtProjectRemotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _deviceMgmtMediaToRemote =
        new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyCollection<string> CollectDeviceProjectingPeers()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _deviceMgmtProjectRemotes)
        {
            var t = (n ?? "").Trim();
            if (t.Length > 0) set.Add(t);
        }

        foreach (var p in _host.ScreenExtend.GetSinkProjectingPeers())
        {
            var t = (p ?? "").Trim();
            if (t.Length > 0) set.Add(t);
        }

        if (_host.ScreenExtend.TryGetRelayPeers(out var upstream, out _)
            && !string.IsNullOrWhiteSpace(upstream))
            set.Add(upstream.Trim());

        return set;
    }

    private bool IsDeviceProjectingPeer(string remote)
        => CollectDeviceProjectingPeers().Contains(remote);

    private void RememberDeviceProjectMediaPeer(string? mediaPeer)
    {
        var media = (mediaPeer ?? "").Trim();
        if (media.Length == 0 || _deviceMgmtMediaToRemote.ContainsKey(media)) return;
        foreach (var remote in _deviceMgmtProjectRemotes)
        {
            if (_deviceMgmtMediaToRemote.Values.Any(v =>
                    string.Equals(v, remote, StringComparison.OrdinalIgnoreCase)))
                continue;
            _deviceMgmtMediaToRemote[media] = remote;
            return;
        }
    }

    private void ClearDeviceProjectRemoteAlias(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        _deviceMgmtProjectRemotes.Remove(peer);
        if (_deviceMgmtMediaToRemote.TryGetValue(peer, out var logical))
        {
            _deviceMgmtMediaToRemote.Remove(peer);
            _deviceMgmtProjectRemotes.Remove(logical);
            _ = _host.Connections.ReleaseAdHocPeerAsync(logical);
        }

        foreach (var key in _deviceMgmtMediaToRemote
                     .Where(kv => string.Equals(kv.Value, peer, StringComparison.OrdinalIgnoreCase))
                     .Select(kv => kv.Key)
                     .ToList())
            _deviceMgmtMediaToRemote.Remove(key);
    }

    private void OnDeviceProjectSessionEndedIfNeeded(string? peer = null)
    {
        if (_host.ScreenExtend.IsRelaying) return;

        if (!string.IsNullOrWhiteSpace(peer))
        {
            ClearDeviceProjectRemoteAlias(peer);
            _ = _host.Connections.ReleaseAdHocPeerAsync(peer);
            return;
        }

        // Host/Sink 仍有会话时不要整表清
        if (_host.ScreenExtend.IsActive || _host.ScreenExtend.GetSinkPeers().Count > 0) return;

        foreach (var item in _deviceInventory.Where(i => i.IsProjecting).ToList())
            _ = _host.Connections.ReleaseAdHocPeerAsync(item.Name);
        foreach (var n in _deviceMgmtProjectRemotes.ToList())
            _ = _host.Connections.ReleaseAdHocPeerAsync(n);
        _deviceMgmtProjectRemotes.Clear();
        _deviceMgmtMediaToRemote.Clear();
    }

    private async Task ToggleDeviceProjectAsync(DeviceInventoryItem item)
    {
        var remote = (item.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(remote)) return;

        if (item.IsProjecting || IsDeviceProjectingPeer(remote))
        {
            try
            {
                await _host.ScreenExtend.RequestPeerEndHostAsync(remote).ConfigureAwait(true);
                await _host.ScreenExtend.StopSessionAsync(remote, "device-mgmt-stop").ConfigureAwait(true);
            }
            catch { /* ignore */ }
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            RefreshDiscovery();
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectStopped"), remote);
            return;
        }

        if (_host.ScreenExtend.IsRelaying)
        {
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), "本机正在中继投影，请先结束");
            RefreshDiscovery();
            return;
        }

        IReadOnlyList<RemoteBindingHelper.LayoutTarget> BuildTargets(bool relayOn)
        {
            var cands = ProjectionRoutePolicy.ListSinkCandidatesForHost(
                _host.Connections, remote, relayOn);
            return cands.Select(c => new RemoteBindingHelper.LayoutTarget(
                c.PeerName,
                c.Label,
                c.ViaOperatorRelay ? "relay" : "")).ToList();
        }

        var relayOn = _host.Settings.ProjectionOperatorRelay;
        var targets = BuildTargets(relayOn);
        if (targets.Count == 0 && !relayOn)
            targets = BuildTargets(true);
        if (targets.Count == 0)
        {
            StatusLabel.Text = "无可达接收端";
            return;
        }

        var page = new RemoteProjectDialogPage(
            remote, targets, LocalPeerIdentity.MachineName, _host.Settings, BuildTargets);
        await Navigation.PushModalAsync(page).ConfigureAwait(true);
        var choice = await page.WaitAsync().ConfigureAwait(true);
        if (choice == null || string.IsNullOrWhiteSpace(choice.DeviceId)) return;

        choice.WriteRemembered(_host.Settings);
        _host.Settings.Save();

        var sink = choice.DeviceId.Trim();
        if (string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase)
            || _slots.FirstOrDefault(s =>
                   string.Equals(s.Name, sink, StringComparison.OrdinalIgnoreCase))?.IsLocal == true)
            sink = LocalPeerIdentity.MachineName;

        var route = ProjectionRoutePolicy.ResolveRoute(
            _host.Connections, remote, sink, choice.OperatorRelay);
        if (route.Kind == ProjectionRouteKind.None)
        {
            StatusLabel.Text = "所选接收端当前不可达";
            return;
        }
        var relayPeer = route.Kind == ProjectionRouteKind.ViaOperatorRelay
            ? (route.RelayPeer ?? LocalPeerIdentity.MachineName)
            : null;

        try
        {
            StatusLabel.Text = Loc.T("Remote.Projecting") + " · " + remote;
            await _host.Connections.EnsureAdHocPeerAsync(remote).ConfigureAwait(true);
            var st = _host.Connections.GetPeerStatus(remote);
            if (!st.AnyAlive && !st.Bidirectional
                && string.IsNullOrWhiteSpace(_host.Connections.FindRelayNodeForServicePeer(remote)))
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                StatusLabel.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
                return;
            }

            var (ok, err) = await _host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                sink,
                preferredWidth: choice.Width,
                preferredHeight: choice.Height,
                fps: choice.Fps,
                remoteControl: true,
                jpegQuality: choice.JpegQuality,
                relayPeer: relayPeer,
                privacyHostShield: choice.PrivacyHostShield,
                privacyHostShieldStyle: choice.PrivacyHostShieldStyle).ConfigureAwait(true);
            if (!ok)
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                ClearDeviceProjectRemoteAlias(remote);
                StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                RefreshDiscovery();
                return;
            }

            _deviceMgmtProjectRemotes.Add(remote);
            RefreshDiscovery();
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), "操作超时或已取消");
            RefreshDiscovery();
        }
        catch (Exception ex)
        {
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), ex.Message);
            RefreshDiscovery();
        }
    }

    private async Task PromptUnbindDeviceAsync(DeviceInventoryItem item)
    {
        var page = new ConfirmPage(
            Loc.T("Net.BindTitle"),
            string.Format(Loc.T("Net.UnbindConfirm"), item.Name),
            Loc.T("Dlg.Ok"));
        var choice = await ShowConfirmAsync(page).ConfigureAwait(true);
        if (choice != UiConfirmChoice.Primary) return;

        RemoteBindingHelper.Unbind(_host.Settings, item);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RebuildMatrix();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        _ = _host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
        StatusLabel.Text = string.Format(Loc.T("Net.UnbindDone"), item.Name);
    }

    private void RefreshSlotBoundRemotes()
        => RemoteBindingHelper.ApplyToSlots(_slots, _host.Settings);

    private async Task OpenRemoteShadowMenuAsync(MachineSlot slot)
    {
        if (!slot.HasActiveRemote) return;
        var options = new List<string>();
        if (slot.CanSwitchRemote)
            options.Add(Loc.T("Remote.Switch"));
        options.Add(Loc.T("Remote.Rebind"));
        options.Add(slot.ActiveRemoteIsProjecting ? Loc.T("Remote.StopProject") : Loc.T("Remote.Project"));

        var choice = await DisplayActionSheetAsync(
            slot.ActiveRemoteName,
            Loc.T("Dlg.Cancel"),
            null,
            options.ToArray()).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        if (choice == Loc.T("Remote.Switch"))
            await PromptSwitchRemoteAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.Rebind"))
            await PromptRebindRemoteAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.Project"))
            await StartRemoteProjectAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.StopProject"))
            await StopRemoteProjectAsync(slot).ConfigureAwait(true);
    }

    private async Task PromptSwitchRemoteAsync(MachineSlot slot)
    {
        if (slot.ActiveRemoteIsProjecting)
        {
            StatusLabel.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        var pool = RemoteBindingHelper.ListPool(_host.Settings, slot.Name);
        if (pool.Count <= 1) return;

        var labels = pool.Select(b =>
        {
            var mode = b.Mode == RemoteBinding.ModeP2P ? "P2P" : "中转";
            var mark = string.Equals(b.RemoteId, slot.ActiveRemoteId, StringComparison.OrdinalIgnoreCase) ? "● " : "○ ";
            var rtt = b.RttMs is int ms ? $" {ms}ms" : "";
            return $"{mark}{b.RemoteName}  [{mode}]{rtt}";
        }).ToArray();

        var choice = await DisplayActionSheetAsync(
            Loc.T("Remote.SwitchTitle"),
            Loc.T("Dlg.Cancel"),
            null,
            labels).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        var idx = Array.IndexOf(labels, choice);
        if (idx < 0 || idx >= pool.Count) return;
        var pick = pool[idx];
        if (!RemoteBindingHelper.SetActive(_host.Settings, slot.Name, pick.RemoteId))
        {
            StatusLabel.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RebuildMatrix();
        _ = _host.BroadcastRemoteBindingSyncAsync();
        StatusLabel.Text = string.Format(Loc.T("Remote.Switched"), pick.RemoteName);
    }

    private async Task PromptRebindRemoteAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(_host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(_host.Settings, slot.Name);
        if (binding == null) return;

        if (binding.State == RemoteBinding.StateProjecting)
            await StopRemoteProjectAsync(slot).ConfigureAwait(true);

        var targets = RemoteBindingHelper.ListLayoutTargets(_slots);
        if (targets.Count == 0)
        {
            StatusLabel.Text = Loc.T("Net.BindNoLayout");
            return;
        }

        var labels = targets.Select(t => t.Label).ToArray();
        var choice = await DisplayActionSheetAsync(
            Loc.T("Net.BindTitle"),
            Loc.T("Dlg.Cancel"),
            null,
            labels).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        var selected = targets.FirstOrDefault(t => t.Label == choice);
        if (string.IsNullOrWhiteSpace(selected.DeviceId)) return;
        if (string.Equals(selected.DeviceId, binding.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))
            return;

        RemoteBindingHelper.Rebind(_host.Settings, binding, selected.DeviceId);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RebuildMatrix();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        _ = _host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
        StatusLabel.Text = string.Format(Loc.T("Remote.Rebound"), binding.RemoteName, selected.Label);
    }

    private async Task StartRemoteProjectAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(_host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(_host.Settings, slot.Name);
        if (binding == null) return;

        await _host.Connections.RefreshConfiguredPeersAsync().ConfigureAwait(true);
        var remote = binding.RemoteName.Trim();
        var st = _host.Connections.GetPeerStatus(remote);
        if (!st.AnyAlive && !st.Bidirectional)
        {
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
            return;
        }

        var sink = binding.BoundLocalDeviceId.Trim();
        var localSlot = _slots.FirstOrDefault(s =>
            string.Equals(s.Name, sink, StringComparison.OrdinalIgnoreCase));
        if (localSlot?.IsLocal == true
            || string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            sink = LocalPeerIdentity.MachineName;
        try
        {
            var remembered = RemoteProjectChoice.FromSettings(_host.Settings, sink);
            var (ok, err) = await _host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                sink,
                preferredWidth: remembered.Width,
                preferredHeight: remembered.Height,
                fps: remembered.Fps,
                remoteControl: true,
                jpegQuality: remembered.JpegQuality,
                privacyHostShield: remembered.PrivacyHostShield,
                privacyHostShieldStyle: remembered.PrivacyHostShieldStyle).ConfigureAwait(true);
            if (!ok)
            {
                StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                return;
            }

            RemoteBindingHelper.SetProjecting(_host.Settings, binding, true);
            _host.Settings.Save();
            RefreshSlotBoundRemotes();
            RebuildMatrix();
            _ = _host.BroadcastRemoteBindingSyncAsync();
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"),
                ex is OperationCanceledException or TaskCanceledException ? "操作超时或已取消" : ex.Message);
        }
    }

    private async Task StopRemoteProjectAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(_host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(_host.Settings, slot.Name);
        if (binding == null) return;

        var remote = binding.RemoteName.Trim();
        var sink = binding.BoundLocalDeviceId.Trim();
        try
        {
            if (_host.ScreenExtend.IsActive)
                await _host.StopProjectionAsync().ConfigureAwait(true);
            else
                await _host.ScreenExtend.RequestPeerEndHostAsync(remote, sink).ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }

        RemoteBindingHelper.SetProjecting(_host.Settings, binding, false);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RebuildMatrix();
        _ = _host.BroadcastRemoteBindingSyncAsync();
        StatusLabel.Text = string.Format(Loc.T("Remote.ProjectStopped"), binding.RemoteName);
    }

    private void AddPeer_Clicked(object? sender, EventArgs e)
    {
        RefreshDiscovery();
        if (_discovery.Count == 0)
        {
            ShowPage(2);
            ShowNetworkSubPage("devices");
            StatusLabel.Text = "暂无新发现的电脑，请先刷新发现";
            return;
        }

        TryAddPeer(_discovery[0].MachineName);
    }

    private void RemovePeer_Clicked(object? sender, EventArgs e)
    {
        if (_selected == null || !_selected.CanRemove)
        {
            StatusLabel.Text = "请先选中一台可移除的对端电脑";
            return;
        }

        RemoveSlot(_selected);
    }

    private void RemoveSlot(MachineSlot slot)
    {
        var name = slot.Name;
        slot.Name = "";
        slot.IsLocal = false;
        slot.Enabled = false;
        slot.OutboundOk = false;
        slot.InboundOk = false;
        slot.RefreshStatus();
        _selected = null;
        PersistSlotsFromUi();
        if (!string.IsNullOrWhiteSpace(name))
            _host.Connections.ClearLayoutJoin(name);
        RebuildMatrix();
        RefreshDiscovery();
        StatusLabel.Text = string.IsNullOrWhiteSpace(name) ? "已移除" : $"已移除 {name}";
        if (!string.IsNullOrWhiteSpace(name))
            _ = RemovePeerAndSyncAsync(name);
    }

    private async Task RemovePeerAndSyncAsync(string name)
    {
        try
        {
            await _host.Connections.DropPeerAsync(name);
            await _host.BroadcastLayoutSyncAsync();
            await _host.Connections.PruneUnconfiguredLinksAsync();
        }
        catch
        {
            // ignore
        }
    }

    private void TryAddPeer(string name)
    {
        if (_host.Connections.IsLayoutIneligiblePeer(name))
        {
            StatusLabel.Text = $"{name} 是远程设备，不能加入电脑布局；请在设备管理中投影";
            return;
        }

        if (_slots.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusLabel.Text = $"{name} 已在布局中";
            return;
        }

        var empty = _slots.FirstOrDefault(s => s.IsEmpty);
        if (empty == null)
        {
            StatusLabel.Text = "没有空的机器槽位，请先移除一台电脑。";
            return;
        }

        empty.Name = name;
        empty.Enabled = true;
        empty.IsLocal = false;
        empty.RefreshStatus();
        PersistSlotsFromUi();
        _host.Connections.ArmLayoutJoin(name);
        RebuildMatrix();
        StatusLabel.Text = $"已添加 {name}，正在连接";
        RefreshDiscovery();
        ShowPage(0);
        _ = ConnectAddedPeerAsync();
    }

    private void PersistSlotsFromUi()
    {
        var slots = _slots.Select(s => s.Name?.Trim() ?? "").ToList();
        while (slots.Count < 4) slots.Add("");
        _host.Settings.MachineSlots = slots;
        _host.Settings.EnsureLocalMachineSlot();
        _host.Settings.Save();
    }

    private async Task ConnectAddedPeerAsync()
    {
        try
        {
            await _host.BroadcastLayoutMergeAsync();
            await _host.Connections.ReconnectNowAsync();
        }
        catch
        {
            // 密钥不一致时由连接层提示
        }
    }

    private async void DirectTransfer_Clicked(object? sender, EventArgs e)
    {
        var page = new DirectTransferPage(_host);
        // 与添加程序等同用 MauiDialogShell 遮罩卡，标题只在壳顶栏一次
        await PushModalAsync(page, withNavBar: false);
        if (await page.Result)
            ShowPage(3);
    }

    private async void OpenInbox_Clicked(object? sender, EventArgs e)
    {
        var dir = _host.Transfers.InboxDirectory;
        try
        {
            Directory.CreateDirectory(dir);
#if WINDOWS
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
#elif ANDROID
            // 优先打开下载/XuanNiao（文件管理可直接看）；失败则提示路径
            var ok = false;
            try
            {
                var parent = Directory.GetParent(dir)?.FullName ?? dir;
                await Launcher.Default.OpenAsync(new OpenFileRequest
                {
                    File = new ReadOnlyFile(Directory.Exists(parent) ? parent : dir)
                });
                ok = true;
            }
            catch { /* fall through */ }

            if (!ok)
            {
                await DisplayAlertAsync(
                    Loc.T("Xfer.OpenInbox"),
                    $"请在文件管理中打开：\n下载/XuanNiao/Inbox\n\n{dir}",
                    "OK");
            }
#else
            await Launcher.Default.OpenAsync(new OpenFileRequest { File = new ReadOnlyFile(dir) });
#endif
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(Loc.T("Xfer.OpenInbox"), $"{dir}\n{ex.Message}", "OK");
        }
    }

    private async void ReceiveClipboardFiles_Clicked(object? sender, EventArgs e)
    {
        if (!_host.Transfers.HasRemotePendingFiles)
        {
            StatusLabel.Text = Loc.T("Xfer.NoPendingClipboard");
            return;
        }

        StatusLabel.Text = Loc.T("Xfer.ReceivingClipboard");
        try
        {
            var files = await _host.Transfers.PullRemoteFilesForPasteAsync().ConfigureAwait(true);
            StatusLabel.Text = files is { Count: > 0 }
                ? string.Format(Loc.T("Xfer.ReceivedClipboard"), files.Count)
                : Loc.T("Xfer.ReceiveClipboardFail");
        }
        catch (Exception ex)
        {
            StatusLabel.Text = ex.Message;
        }
    }

    private async void ClearTransfers_Clicked(object? sender, EventArgs e)
    {
        var hasReceive = _host.Transfers.Items.ToList().Any(i =>
            i.Direction == TransferDirection.Receive
            && i.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled);
        if (!hasReceive)
        {
            _host.Transfers.ClearCompleted(deleteReceiveFiles: false);
            return;
        }

        var choice = await ShowConfirmAsync(ConfirmPage.ForTransferDelete(
            Loc.T("Xfer.ConfirmClearTitle"),
            Loc.T("Xfer.ConfirmClearReceive")));
        if (choice == UiConfirmChoice.Cancel) return;
        _host.Transfers.ClearCompleted(deleteReceiveFiles: choice == UiConfirmChoice.Primary);
    }

    private void TransferFileName_Tapped(object? sender, TappedEventArgs e)
    {
        TransferItem? item = e.Parameter as TransferItem
            ?? (sender as BindableObject)?.BindingContext as TransferItem;
        if (item != null)
            RevealTransferPath(item);
    }

    internal void RevealTransferPath(TransferItem item)
    {
        if (!FlyScreen.Helpers.PathReveal.TryReveal(item.FullPath, out var error))
            StatusLabel.Text = string.IsNullOrWhiteSpace(error) ? "无法打开所在文件夹" : error;
    }

    private async void DeleteTransfer_Clicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: TransferItem item }) return;
        await DeleteTransferAsync(item);
    }

    internal async Task DeleteTransferAsync(TransferItem item)
    {
        if (item.State is TransferState.Queued or TransferState.Transferring)
        {
            _host.Transfers.RemoveItem(item, deleteCache: true);
            return;
        }

        if (item.Direction != TransferDirection.Receive)
        {
            _host.Transfers.RemoveItem(item, deleteCache: false);
            return;
        }

        var choice = await ShowConfirmAsync(ConfirmPage.ForTransferDelete(
            Loc.T("Xfer.ConfirmDeleteTitle"),
            Loc.T("Xfer.ConfirmDeleteReceive")));
        if (choice == UiConfirmChoice.Cancel) return;
        _host.Transfers.RemoveItem(item, deleteCache: choice == UiConfirmChoice.Primary);
    }

    private void Tray_Clicked(object? sender, EventArgs e)
    {
        EnsureDesktopTray();
        _host.Platform.HideToBackground(
            showMain: () => { },
            reconnect: () => _ = _host.Connections.ReconnectNowAsync(),
            project: () => MainThread.BeginInvokeOnMainThread(() => _ = OpenProjectionFromTrayAsync()),
            about: () => MainThread.BeginInvokeOnMainThread(() => ShowPage(5)),
            exit: RequestAppExit,
            projectPhase: () => ProjectionUi.Resolve(_host.ScreenExtend),
            toolShortcuts: BuildTrayToolShortcutActions);
    }

    private void RefreshAboutPage()
    {
        AboutTitleText.Text = Loc.T("About.Title");
        AboutBodyHost.Children.Clear();
        var linkColor = Colors.DodgerBlue;
        if (Application.Current?.Resources.TryGetValue("Blue", out var blue) == true)
        {
            if (blue is Color c) linkColor = c;
            else if (blue is SolidColorBrush scb) linkColor = scb.Color;
        }

        foreach (var para in AboutDocument.Build(AppVersionDisplay.Current))
        {
            if (para.Spans.Count == 0)
            {
                AboutBodyHost.Children.Add(new BoxView { HeightRequest = 8, Color = Colors.Transparent });
                continue;
            }

            var fs = new FormattedString();
            foreach (var span in para.Spans)
            {
                if (!string.IsNullOrEmpty(span.Url))
                {
                    var url = span.Url;
                    var s = new Span
                    {
                        Text = span.Text,
                        TextColor = linkColor,
                        TextDecorations = TextDecorations.Underline,
                        FontSize = 13
                    };
                    s.GestureRecognizers.Add(new TapGestureRecognizer
                    {
                        Command = new Command(async () =>
                        {
                            try { await Launcher.Default.OpenAsync(url); }
                            catch { /* ignore */ }
                        })
                    });
                    fs.Spans.Add(s);
                }
                else
                {
                    fs.Spans.Add(new Span
                    {
                        Text = span.Text,
                        FontSize = 13,
                        FontAttributes = para.IsHeading ? FontAttributes.Bold : FontAttributes.None
                    });
                }
            }

            AboutBodyHost.Children.Add(new Label
            {
                FormattedText = fs,
                LineBreakMode = LineBreakMode.WordWrap
            });
        }
    }

    private void RefreshHelpToolbarLabels()
    {
        HelpUpdateBtn.Text = _helpUpdateReady ? Loc.T("Help.ApplyUpdate") : Loc.T("Help.CheckUpdate");
        HelpDiagBtn.Text = _helpFixReady ? Loc.T("Help.DiagFix") : Loc.T("Help.DiagCheck");
        if (HelpResetServiceBtn != null)
            HelpResetServiceBtn.Text = Loc.T("Help.ResetService");
        HelpUpdateBtn.Appearance = _helpUpdateReady ? FlyScreen.Ui.Appearance.ControlAppearance.Primary : FlyScreen.Ui.Appearance.ControlAppearance.SoftPrimary;
        HelpDiagBtn.Appearance = _helpFixReady ? FlyScreen.Ui.Appearance.ControlAppearance.Primary : FlyScreen.Ui.Appearance.ControlAppearance.SoftCaution;
    }

    private void HelpDoc_Clicked(object? sender, EventArgs e) => ShowHelpDocument();

    private async void HelpUpdate_Clicked(object? sender, EventArgs e)
    {
        if (_helpUpdateReady)
            await ApplyHelpUpdateAsync();
        else
            await CheckHelpUpdateAsync();
    }

    private async void HelpDiag_Clicked(object? sender, EventArgs e)
    {
        if (_helpFixReady)
            await FixHelpDiagAsync();
        else
            await CheckHelpDiagAsync();
    }

    private async void HelpResetService_Clicked(object? sender, EventArgs e)
    {
#if WINDOWS
        await RunHelpResetServiceAsync(promptElevate: true).ConfigureAwait(true);
#else
        await DisplayAlertAsync(Loc.T("Help.Title"), Loc.T("Help.ResetService.Fail"), "OK");
#endif
    }

#if WINDOWS
    private async Task RunHelpResetServiceAsync(bool promptElevate)
    {
        if (!FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
        {
            if (!promptElevate) return;
            var go = await DisplayAlertAsync(
                Loc.T("Help.ResetService.NeedAdminTitle"),
                Loc.T("Help.ResetService.NeedAdmin"),
                "确定",
                "取消").ConfigureAwait(true);
            if (!go) return;

            try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
            FlyScreen.AppMaui.WinUI.App.ReleaseSingleInstanceForRelaunch();
            if (!WindowsElevation.TryStartElevatedSelf(WindowsElevation.ResetGuardArg))
            {
                FlyScreen.AppMaui.WinUI.App.TryReacquireSingleInstance();
                var msg = Loc.T("Help.ResetService.ElevateCancelled");
                StatusLabel.Text = msg;
                ShowHelpLog(msg);
                return;
            }

            RequestAppExit();
            return;
        }

        SetHelpBusy(true);
        try
        {
            StatusLabel.Text = Loc.T("Help.ResetService.Working");
            ShowHelpLog(Loc.T("Help.ResetService.Working"));
            var ok = await Task.Run(FlyScreen.LockInput.LockScreenInputHost.ResetGuardService)
                .ConfigureAwait(true);
            var s = _host.Settings;
            var actual = ok && FlyScreen.LockInput.LockScreenInputBridge.HelperEnabled;
            if (s.LockScreenInputHelper != actual)
            {
                s.LockScreenInputHelper = actual;
                s.Save();
            }

            try { _ = _host.Connections.BroadcastLocalPeerInfoAsync(); } catch { /* ignore */ }
            await _host.BroadcastBehaviorSyncAsync().ConfigureAwait(true);

            if (actual)
            {
                var msg = Loc.T("Help.ResetService.Ok");
                StatusLabel.Text = msg;
                ShowHelpLog(msg);
                AppLog.Info(msg);
            }
            else
            {
                var detail = FlyScreen.LockInput.LockScreenInputServiceControl.LastError;
                var msg = string.IsNullOrWhiteSpace(detail)
                    ? Loc.T("Help.ResetService.Fail")
                    : $"{Loc.T("Help.ResetService.Fail")}：{detail}";
                StatusLabel.Text = msg;
                ShowHelpLog(msg);
                AppLog.Warn(msg);
            }
        }
        finally
        {
            SetHelpBusy(false);
        }
    }
#endif

    private async Task CheckHelpUpdateAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingUpdate"));
            var result = await _helpUpdater.CheckAsync().ConfigureAwait(true);
            _helpLastCheck = result;
            _helpUpdateReady = result is { Success: true, UpdateAvailable: true };
            RefreshHelpToolbarLabels();
            if (result.Success && result.UpdateAvailable)
            {
                var notes = string.IsNullOrWhiteSpace(result.ReleaseNotes)
                    ? result.Message
                    : $"版本 {result.RemoteVersion}\n\n{result.ReleaseNotes}";
                ShowHelpLog(notes);
            }
            else if (result.Success)
                ShowHelpLog(string.IsNullOrWhiteSpace(result.Message) ? Loc.T("Help.NoUpdate") : result.Message);
            else
                ShowHelpLog(result.Message);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private async Task ApplyHelpUpdateAsync()
    {
        if (_helpLastCheck is not { Success: true, UpdateAvailable: true })
        {
            _helpUpdateReady = false;
            RefreshHelpToolbarLabels();
            ShowHelpLog(Loc.T("Help.NeedCheckFirst"));
            return;
        }

        if (string.IsNullOrWhiteSpace(_helpLastCheck.AssetDownloadUrl))
        {
            var url = string.IsNullOrWhiteSpace(_helpLastCheck.ReleaseUrl)
                ? MauiUpdateChecker.ReleasesUrl
                : _helpLastCheck.ReleaseUrl;
            ShowHelpLog(_helpLastCheck.Message + "\n\n" + url + "\n" + MauiUpdateChecker.GiteeReleasesUrl);
            try { await Launcher.Default.OpenAsync(url); } catch { /* ignore */ }
            return;
        }

        var ok = await DisplayAlertAsync(
            Loc.T("Help.ConfirmUpdateTitle"),
            string.Format(Loc.T("Help.ConfirmUpdate"),
                _helpLastCheck.RemoteVersion,
                _helpLastCheck.AssetName ?? Loc.T("Help.AssetUnnamed")),
            "是", "否");
        if (!ok) return;

        SetHelpBusy(true);
        HelpUpdateProgressBar.IsVisible = true;
        HelpUpdateProgressBar.Progress = 0;
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (p.Percent >= 0)
                        HelpUpdateProgressBar.Progress = Math.Clamp(p.Percent / 100.0, 0, 1);
                    if (!string.IsNullOrWhiteSpace(p.Message))
                        ShowHelpLog(p.Message);
                });
            });
            var apply = await MauiUpdateInstaller.DownloadAndApplyAsync(_helpLastCheck, progress)
                .ConfigureAwait(true);
            ShowHelpLog(apply.Message);
            if (apply.ShouldExit)
            {
                ShowHelpLog(Loc.T("Help.Restarting"));
                await Task.Delay(400).ConfigureAwait(true);
                RequestAppExit();
                Environment.Exit(0);
                return;
            }
        }
        catch (Exception ex)
        {
            ShowHelpLog(ex.Message);
        }
        finally
        {
            HelpUpdateProgressBar.IsVisible = false;
            HelpUpdateProgressBar.Progress = 0;
            SetHelpBusy(false);
        }
    }

    private async Task CheckHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingConn"));
            var diag = new MauiConnectionDiagnostics(_host);
            var report = await diag.CheckAsync().ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is MauiDiagnosticLevel.Error or MauiDiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            var text = report.FormatText();
            if (!_helpFixReady)
                text += "\n\n" + Loc.T("Help.NoProblems");
            ShowHelpLog(text);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private async Task FixHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            var diag = new MauiConnectionDiagnostics(_host);
            var progress = new Progress<string>(s =>
                MainThread.BeginInvokeOnMainThread(() => ShowHelpLog(s)));
            var report = await diag.FixAsync(progress).ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is MauiDiagnosticLevel.Error or MauiDiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            ShowHelpLog(report.FormatText());
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private void SetHelpBusy(bool busy)
    {
        HelpDocBtn.IsEnabled = !busy;
        HelpUpdateBtn.IsEnabled = !busy;
        HelpDiagBtn.IsEnabled = !busy;
        if (HelpResetServiceBtn != null)
            HelpResetServiceBtn.IsEnabled = !busy;
    }

    private void ShowHelpDocument()
    {
        HelpUpdateProgressBar.IsVisible = false;
        HelpContent.Children.Clear();
        HelpContent.Children.Add(HelpDocTitle(Loc.T("Help.Doc.Title")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.Intro")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Quick")));
        AddHelpNumbered(Loc.T("Help.Doc.Q1"), Loc.T("Help.Doc.Q2"), Loc.T("Help.Doc.Q3"),
            Loc.T("Help.Doc.Q4"), Loc.T("Help.Doc.Q5"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Clip")));
        AddHelpBullets(Loc.T("Help.Doc.C1"), Loc.T("Help.Doc.C2"), Loc.T("Help.Doc.C3"),
            Loc.T("Help.Doc.C4"), Loc.T("Help.Doc.C5"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Opts")));
        AddHelpBullets(Loc.T("Help.Doc.O1"), Loc.T("Help.Doc.O2"), Loc.T("Help.Doc.O3"),
            Loc.T("Help.Doc.O4"), Loc.T("Help.Doc.O5"), Loc.T("Help.Doc.O6"), Loc.T("Help.Doc.O7"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Hot")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H1")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H2")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Net")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.N1")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.N2")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Update")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.U1")));
        HelpContent.Children.Add(HelpPara(MauiUpdateChecker.ReleasesUrl));
        HelpContent.Children.Add(HelpPara(MauiUpdateChecker.GiteeReleasesUrl));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Diag")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.D1")));
    }

    private void ShowHelpLog(string text)
    {
        HelpContent.Children.Clear();
        foreach (var line in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            HelpContent.Children.Add(HelpLogLine(line));
    }

    private static Label HelpDocTitle(string t) => new()
    {
        Text = t,
        FontSize = 18,
        FontAttributes = FontAttributes.Bold,
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static Label HelpHeading(string t) => new()
    {
        Text = t,
        FontSize = 15,
        FontAttributes = FontAttributes.Bold,
        Margin = new Thickness(0, 12, 0, 4)
    };

    private static Label HelpPara(string t) => new()
    {
        Text = t,
        FontSize = 13,
        TextColor = (Color)Application.Current!.Resources["Muted"],
        LineBreakMode = LineBreakMode.WordWrap
    };

    private static Label HelpLogLine(string t) => new()
    {
        Text = t,
        FontSize = 13,
        // 勿设 FontFamily=Consolas：Maui-Win 未打包会探测 Assets/Fonts/*.ttf 并刷 relative URI 错
        StyleClass = new List<string> { "Mono" },
        LineBreakMode = LineBreakMode.WordWrap
    };

    private void AddHelpNumbered(params string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
            HelpContent.Children.Add(HelpPara($"{i + 1}. {lines[i]}"));
    }

    private void AddHelpBullets(params string[] lines)
    {
        foreach (var line in lines)
            HelpContent.Children.Add(HelpPara("· " + line));
    }

    private void Exit_Clicked(object? sender, EventArgs e)
        => RequestAppExit();

    /// <summary>
    /// 日志行：点选切换选中高亮（无复选框）。
    /// Win CollectionView Multiple 会画平台勾选框，故用 SelectionMode=None + 自绘背景。
    /// </summary>
#if WINDOWS
    private void WireWindowsScreenExtendMultiTab()
    {
        if (_host.Platform is not Platforms.Windows.WindowsMauiPlatformServices win)
            return;
        var ui = win.ScreenExtendUi;
        if (ui == null) return;
        ui.ListAddablePeers = () => ProjectionAddTargets.List(
            _host.Connections,
            _host.Connections.Discovery.GetPeers().Select(p => p.MachineName),
            _host.ScreenExtend.GetSinkPeers());
        ui.StartExtraProjection = async remote =>
        {
            var choice = RemoteProjectChoice.FromSettings(_host.Settings, LocalPeerIdentity.MachineName);
            await _host.Connections.EnsureAdHocPeerAsync(remote).ConfigureAwait(true);
            var (ok, err) = await _host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                LocalPeerIdentity.MachineName,
                preferredWidth: choice.Width,
                preferredHeight: choice.Height,
                fps: choice.Fps,
                remoteControl: true,
                jpegQuality: choice.JpegQuality,
                privacyHostShield: choice.PrivacyHostShield,
                privacyHostShieldStyle: choice.PrivacyHostShieldStyle).ConfigureAwait(true);
            if (!ok)
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                StatusLabel.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
            }
        };
    }
#endif

    private void BindThemePicker(string? selectedId)
    {
        var items = MauiThemeService.Options
            .Select(t => new ThemeListItem(t.Id, Loc.T(t.DisplayLocKey)))
            .ToList();
        ThemePicker.ItemsSource = items;
        ThemePicker.SelectedItem = items.FirstOrDefault(i =>
                                       string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                                   ?? items.FirstOrDefault();
    }

    private void RefreshThemePickerLabels()
    {
        var id = ThemePicker.SelectedItem is ThemeListItem cur ? cur.Id : MauiThemeService.Current;
        BindThemePicker(id);
    }

    private void ThemePicker_SelectedIndexChanged(object? sender, EventArgs e)
        => RefreshWallpaperUi();

    private void RefreshWallpaperUi()
    {
        if (WallpaperPanel == null || WallpaperPathText == null) return;
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti ? ti.Id : MauiThemeService.Current;
        WallpaperPanel.IsVisible = MauiThemeService.SupportsWallpaper(themeId);
        var name = UiWallpaperStore.DisplayName(_host.Settings.UiWallpaperPath);
        WallpaperPathText.Text = string.IsNullOrEmpty(name) ? Loc.T("Sys.WallpaperNone") : name;
        // 面板显隐后重测高级页高度，避免 Win 禁用滚动时底部按钮落在裁切区外
        Dispatcher.Dispatch(() =>
        {
            OptionsContentRoot?.InvalidateMeasure();
            EnsureOptionsScrollPolicy();
        });
    }

    public void ApplyWallpaper(string? absolutePath)
    {
        // 壁纸交给控件库 FluentWindow（WallpaperSource + SurfaceOpacity 衬底），端内不再自绘图层
        if (!string.IsNullOrWhiteSpace(absolutePath) && File.Exists(absolutePath))
        {
            try
            {
                WallpaperSource = ImageSource.FromFile(absolutePath);
                return;
            }
            catch { /* fall through */ }
        }

        WallpaperSource = null;
    }

    private async void WallpaperPick_Clicked(object? sender, EventArgs e)
    {
        try
        {
            string? path;
#if WINDOWS
            // 与工具导入一致：unpackaged / 管理员下 MAUI FilePicker 常 COMException
            path = await MainThread.InvokeOnMainThreadAsync(() =>
                Platforms.Windows.Win32PathPicker.PickSingleFile(
                    title: Loc.T("Sys.Wallpaper"),
                    filter: "图片 (*.jpg;*.jpeg;*.png;*.bmp;*.webp)\0*.jpg;*.jpeg;*.png;*.bmp;*.webp\0所有文件 (*.*)\0*.*\0\0"));
#else
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Loc.T("Sys.Wallpaper"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.Android] = ["image/*"],
                    [DevicePlatform.iOS] = ["public.image"],
                    [DevicePlatform.MacCatalyst] = ["public.image"]
                })
            });
            path = result?.FullPath;
#endif
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            var rel = UiWallpaperStore.Import(path, out var err);
            if (rel == null)
            {
                StatusLabel.Text = string.Format(Loc.T("Sys.WallpaperImportFail"), err ?? "");
                return;
            }

            _host.Settings.UiWallpaperPath = rel;
            _host.Settings.UiWallpaperCleared = false;
            _host.Settings.Save();
            RefreshWallpaperUi();
            // 下拉已选自定义但未点「应用」时，Current 可能仍是淡色；以选择器为准立即预览
            var themeId = ThemePicker.SelectedItem is ThemeListItem ti
                ? ti.Id
                : MauiThemeService.Current;
            if (MauiThemeService.SupportsWallpaper(themeId))
                MauiThemeService.Apply(themeId, this, _host.Settings.UiWallpaperPath);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = string.Format(Loc.T("Sys.WallpaperImportFail"), ex.Message);
        }
    }

    private void WallpaperClear_Clicked(object? sender, EventArgs e)
    {
        _host.Settings.UiWallpaperPath = "";
        _host.Settings.UiWallpaperCleared = true;
        UiWallpaperStore.ClearFiles();
        _host.Settings.Save();
        RefreshWallpaperUi();
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti
            ? ti.Id
            : MauiThemeService.Current;
        MauiThemeService.Apply(themeId, this, null);
    }

    private sealed record ThemeListItem(string Id, string Display);

    private sealed class LogListItem(AppLogEntry entry) : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isSelected;

        public AppLogEntry Entry { get; } = entry;
        public string TimeText => Entry.TimeText;
        public string LevelText => Entry.LevelText;
        public string Message => Entry.Message;
        public AppLogLevel Level => Entry.Level;
        public string Display => Entry.Display;
        public Color RowBg
        {
            get
            {
                if (!_isSelected) return LogRowNormalBg;
                var dark = MauiThemeService.IsDark(MauiThemeService.Current);
                if (Application.Current?.Resources.TryGetValue("BlueSoft", out var v) == true && v is Color c)
                    return c;
                return Color.FromArgb(dark ? "#1E3A5F" : "#DBEAFE");
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsSelected)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(RowBg)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}



