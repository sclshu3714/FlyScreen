using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Host;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Pages;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.AppMaui.Presentation.Network;
using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Ui.Icons;
using System.Collections.ObjectModel;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;
using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;

namespace FlyScreen.AppMaui;

public partial class MainPage : FlyScreen.Ui.Maui.Controls.FluentWindow, IWallpaperHost, FlyScreen.AppMaui.Presentation.Network.IConnectionConfigHost
{
    internal readonly MauiAppHost _host;
    internal ObservableCollection<DiscoveredPeer> _discovery = [];
    internal readonly ObservableCollection<DeviceInventoryItem> _deviceInventory = [];
    /// <summary>历史设备页的行（全部发现过、已合并去重）。</summary>
    internal readonly ObservableCollection<DeviceInventoryItem> _deviceHistory = [];
    internal string _networkSubPage = "conn"; // conn | devices | history
    internal int _discoveryRefreshQueued;
    internal readonly FlyBreadcrumbBar _networkBreadcrumb = CreateBreadcrumb();
    /// <summary>帮助页内的胶囊导航（帮助 / 日志 / 关于），日志与关于已并入帮助页。</summary>
    internal readonly FlyBreadcrumbBar _helpBreadcrumb = CreateBreadcrumb();
    internal string _helpSubPage = "help"; // help | log | about
    internal bool _helpBreadcrumbWired;
    /// <summary>设置页内的胶囊导航（高级 / 安全），两页已并入设置页。</summary>
    internal readonly FlyBreadcrumbBar _settingsBreadcrumb = CreateBreadcrumb();

    /// <summary>胶囊导航统一外观：无边框外形、※ 自定义分隔、激活项底部短线、落 4 字宽。</summary>
    internal static FlyBreadcrumbBar CreateBreadcrumb() => new()
    {
        ChipShape = FlyScreen.Ui.Navigation.CapsuleChipShape.Borderless,
        Separator = FlyScreen.Ui.Navigation.CapsuleSeparatorStyle.Custom,
        SeparatorText = "※",
        SeparatorSpacing = 5,
        ChipWidthChars = 4,
        ShowIdleStroke = false
    };
    internal string _settingsSubPage = "settings"; // settings | advanced | secure
    internal bool _settingsBreadcrumbWired;
    /// <summary>当前 PageTools.ToolsWorkspaceHost.Content 对应的工具 Id（目录切换时用于保留画中画等浮窗）。</summary>
    internal bool _networkBreadcrumbWired;
    internal int _pageIndex;
    internal bool _initialPageChosen;
    internal SettingsSnapshot? _settingsBaseline;
    internal bool _syncingLayoutSeg;
    internal int _devFilterIndex;
    internal IDispatcherTimer? _statusTimer;
    internal bool _compactLayout;
    internal bool _navOpen;
    internal MauiUiMetrics _ui = MauiUiProfile.Desktop();
    internal const double CompactWidthBreakpoint = MauiUiProfile.CompactWidthBreakpoint;
    internal static readonly Color LogRowNormalBg = Colors.Transparent;
    internal bool _openProgramLog;
    internal UserProgram? _progMoreTarget;
    internal bool _hostWired;
    internal bool _uiPrepared;
    internal bool _a11yInjectUpdating;
#if ANDROID
    internal bool _a11yInjectWired;
#endif
    internal bool _notifyInjectUpdating;
    internal int _a11yRefreshGen;
    internal bool _pageAlive = true;
    internal bool _optionsScrollHooked;
    internal bool _edgeCrossTipWidthHooked;

    // 具名委托，便于 Unloaded 时反订阅，避免关闭窗体后断线回调再上主线程崩溃
    internal Action<string>? _onStatusMessage;
    internal Action<string>? _onProjectionNotice;
    internal Action? _onAppLogChanged;
    internal Action<string>? _onLayoutSynced;
    internal Action<string>? _onBehaviorSynced;
    internal Action<string>? _onRemoteBindingSynced;
    internal Action<string>? _onSecurityKeySynced;
    internal Action<IReadOnlyList<DiscoveredPeer>>? _onPeersUpdated;
    internal Action? _onConnectionEndpointsChanged;
    internal Action<string, bool, bool>? _onPeerLinkChanged;
    internal Action? _onToolModuleStateChanged;

    /// <summary>触控板可在空闲时调用，把重 UI 初始化提前做完。</summary>
    public bool IsUiPrepared => _uiPrepared;

    // 矩阵级拖拽：手势挂在 PageBasic.MachineMatrix 上，避免手指移出卡片后 Pan 被 Android 取消
#if WINDOWS
    /// <summary>主动结束指针捕获时忽略 CaptureLost，否则会把松手误判为取消。</summary>
#endif

    // 系统视频 PiP：把视频面挂到 RootGrid 全屏，隐藏顶栏/底栏/工具壳
    internal View? _pipVideo;
    internal Element? _pipVideoParent;
    internal int _pipVideoIndex = -1;
    internal bool _pipPhoneTopVisible;
    internal bool _pipFooterVisible;
    internal bool _pipSideVisible;
    internal Thickness _pipMainPadding;

    public MainPage()
    {
        Nav = new PageNavigator(this);
        InitializeComponent();
        MauiAppIcons.SetIconOnly(MenuBtn, IconCodes.Menu, 18);
        MauiAppIcons.SetIconOnly(PhoneMsgBtn, IconCodes.Message, 16);
        _host = MauiAppHost.EnsureCreated();
        _connConfigVm = CreateConnectionConfigVm();
#if WINDOWS
        WireWindowsScreenExtendMultiTab();
#endif
        PageTransfer.BindTransferItems(_host.Transfers.Items);
        PagePrograms.BindProgramItems(ProgramService.Instance.Catalog.Items);
        TrayBtn.IsVisible = _host.Platform.SupportsTray;
        // 触控板入口：手机（及 Android 平板）按需打开，默认不进触控板页
        PageBasic.TouchpadBtn.IsVisible =
            DeviceInfo.Platform == DevicePlatform.Android
            && (DeviceInfo.Idiom == DeviceIdiom.Phone || DeviceInfo.Idiom == DeviceIdiom.Tablet);
        PageOptions.AutoStartCheck.IsEnabled = _host.Platform.SupportsAutoStart;
        // 日志、关于并进帮助页：由页内胶囊导航切换，侧栏不再单列
        MountHelpSubPages();
        // 高级、安全并进设置页：由页内胶囊导航切换，侧栏不再单列
        MountSettingsSubPages();
        ShellNav.ItemInvoked += Nav.ShellNav_ItemInvoked;
        Loaded += PageTransfer.OnLoaded;
        SizeChanged += PageTransfer.OnPageSizeChanged;
        // 内容区高度自适应：高度充足时铺满，不足时按阈值出滚动条（横屏/小窗）
        PageScroll.SizeChanged += (_, _) => ApplyPageContentHeight();
        Loaded += (_, _) => ApplyPageContentHeight();
        Unloaded += OnUnloaded;
#if ANDROID
        TrayBubbleMenu.HandlerChanged += (_, _) => ArmPhoneBubbleMenu();
        Loaded += (_, _) => ArmPhoneBubbleMenu();
#endif
    }

    /// <summary>
    /// 页面内容区最低可读高度（dip）。可视高度低于它时（手机横屏、小窗）按此高度撑开内容并显示滚动条；
    /// 高于它时内容高度正好等于可视高度——不出滚动条，页面内控件按星号行自动填满。
    /// </summary>
    internal const double PageContentMinHeight = 420;

    /// <summary>把「日志」「关于」两个页面挂进帮助页的胶囊导航宿主（帮助 &gt; 日志 &gt; 关于）。</summary>
    private void MountHelpSubPages()
    {
        PageHost.Children.Remove(PageLog);
        PageHost.Children.Remove(PageAbout);
        PageHelp.MountHelpSubPages(PageLog, PageAbout);
    }

    /// <summary>把「高级」「安全」两个页面挂进设置页的胶囊导航宿主（设置 &gt; 高级 &gt; 安全）。</summary>
    private void MountSettingsSubPages()
    {
        PageHost.Children.Remove(PageOptions);
        PageHost.Children.Remove(PageSecurity);
        PageSettings.MountSettingsSubPages(PageOptions, PageSecurity);
    }

    internal void EnsureSettingsBreadcrumb()
    {
        if (_settingsBreadcrumbWired || PageSettings.SettingsBreadcrumbHost == null)
            return;

        PageSettings.SettingsBreadcrumbHost.Children.Clear();
        PageSettings.SettingsBreadcrumbHost.Children.Add(_settingsBreadcrumb);
        _settingsBreadcrumb.SegmentClicked += (_, e) =>
        {
            var id = e.Segment.Id;
            Nav.ShowSettingsPage(id is "secure" or "advanced" or "settings" ? id : "settings");
        };
        _settingsBreadcrumbWired = true;
    }

    internal void RefreshSettingsBreadcrumb()
    {
        EnsureSettingsBreadcrumb();
        if (!_settingsBreadcrumbWired)
            return;

        var page = _settingsSubPage;
        _settingsBreadcrumb.SetItems(
        [
            new BreadcrumbSegment
            {
                Id = "settings",
                Title = Loc.T("Nav.Settings"),
                IsActive = page == "settings",
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "advanced",
                Title = Loc.T("Nav.Advanced"),
                IsActive = page == "advanced",
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "secure",
                Title = Loc.T("Nav.Security"),
                IsActive = page == "secure",
                IsClickable = true
            }
        ]);
    }

    /// <summary>设置页切换子页后由页视图回调：刷新面包屑与子页内容。</summary>
    internal void OnSettingsSubPageShown(string subPage)
    {
        RefreshSettingsBreadcrumb();
        if (subPage == "secure")
        {
            PageSecurity.KeyEntry.IsRevealed = false;
            return;
        }

        if (subPage == "settings")
        {
            PageSettings.RefreshSettingsRadioChrome();
            PageSettings.ApplyHotkeyPlacement(_compactLayout);
            return;
        }

        // 高级页：首次显示刷一遍 Android 单选底，再补布局与滚动归零
        PageOptions.RefreshOptionsRadioChrome();
        PageTransfer.SyncA11yInjectCheck();
        PageOptions.EnsureOptionsScrollPolicy();
        PageOptions.RelayoutOptionsPage();
        Dispatcher.Dispatch(() =>
        {
            PageOptions.RelayoutOptionsPage();
            PageOptions.UpdateOptionsScrollPolicy();
            PageOptions.ScrollOptionsToTop();
        });
        foreach (var ms in new[] { 200, 450 })
        {
            var delay = ms;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), () =>
            {
                if (IsSettingsAdvancedActive) PageOptions.ScrollOptionsToTop();
            });
        }
    }

    /// <summary>当前是否停在设置页的「高级」子页。</summary>
    internal bool IsSettingsAdvancedActive => PageSettings.IsVisible && _settingsSubPage == "advanced";

    /// <summary>当前是否停在帮助页的「日志」子页（决定日志实时刷新是否追加）。</summary>
    internal bool IsHelpLogActive => PageHelp.IsVisible && _helpSubPage == "log";

    internal void EnsureHelpBreadcrumb()    {
        if (_helpBreadcrumbWired || PageHelp.HelpBreadcrumbHost == null)
            return;

        PageHelp.HelpBreadcrumbHost.Children.Clear();
        PageHelp.HelpBreadcrumbHost.Children.Add(_helpBreadcrumb);
        _helpBreadcrumb.SegmentClicked += (_, e) =>
        {
            var id = e.Segment.Id;
            Nav.ShowHelpPage(id is "log" or "about" ? id : "help");
        };
        _helpBreadcrumbWired = true;
    }

    internal void RefreshHelpBreadcrumb()
    {
        EnsureHelpBreadcrumb();
        if (!_helpBreadcrumbWired)
            return;

        var page = _helpSubPage;
        _helpBreadcrumb.SetItems(
        [
            new BreadcrumbSegment
            {
                Id = "help",
                Title = Loc.T("Btn.Help").Replace("？ ", "").Replace("? ", ""),
                IsActive = page == "help",
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "log",
                Title = Loc.T("Nav.Log"),
                IsActive = page == "log",
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "about",
                Title = Loc.T("Btn.About"),
                IsActive = page == "about",
                IsClickable = true
            }
        ]);
    }

    internal void ApplyPageContentHeight()
    {
        var avail = PageScroll?.Height ?? 0;
        if (avail <= 1)
            return;

        var compact = avail < PageContentMinHeight;
        var target = compact ? PageContentMinHeight : avail;
        if (Math.Abs(PageHost.HeightRequest - target) > 0.5)
            PageHost.HeightRequest = target;

        var bar = compact ? ScrollBarVisibility.Always : ScrollBarVisibility.Never;
        if (PageScroll.VerticalScrollBarVisibility != bar)
            PageScroll.VerticalScrollBarVisibility = bar;

        if (!compact && PageScroll.ScrollY > 0.5)
            _ = PageScroll.ScrollToAsync(0, 0, false);
    }

#if ANDROID
    private PhoneTrayBubble? _phoneTray;
    protected override void OnAppearing()
    {
        base.OnAppearing();
        ArmPhoneBubbleMenu();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DisarmPhoneBubbleMenu();
    }

    /// <summary>
    /// 挂上「空白处长按」识别：回调坐标以本菜单控件的 dip 为准（和点击位置重合）。
    /// </summary>
    internal void ArmPhoneBubbleMenu()
    {
        // 菜单控件还没摸到平台 View 时退回页面根 View（两者铺满同一区域）
        var view = TrayBubbleMenu.Handler?.PlatformView as global::Android.Views.View
                   ?? Handler?.PlatformView as global::Android.Views.View;
        if (view == null) return;
        Platforms.Android.AndroidBubbleLongPressHub.Arm(view, ShowPhoneBubbleMenu, ActivatePhoneBubbleMenu);
    }

    internal void DisarmPhoneBubbleMenu()
        => Platforms.Android.AndroidBubbleLongPressHub.Arm(null, null);

    private void ShowPhoneBubbleMenu(double x, double y)
    {
        if (!_pageAlive) return;

        // 投影 / 对话框等模态页在上面时，不弹全局菜单
        var nav = Shell.Current?.Navigation ?? Navigation;
        if (nav?.ModalStack.Count > 0) return;

        try
        {
            _phoneTray ??= new PhoneTrayBubble(TrayBubbleMenu, () => PhoneTrayMenu.Build(_host, this));
            // 手指还在按着：先不吃触摸，抬手后再接管（见 PhoneTrayBubble.Open 注释）
            _phoneTray.Open(x, y, interactive: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"气泡托盘菜单打开失败：{ex.Message}");
        }
    }

    private void ActivatePhoneBubbleMenu() => _phoneTray?.Activate();
#endif


    internal void OnUnloaded(object? sender, EventArgs e)
    {
        _pageAlive = false;
        _statusTimer?.Stop();
        PageTransfer.DismissVideoPipPresentation();
        PageTransfer.UnwireHost();
    }

    /// <summary>
    /// 预热重活（Nav.LoadUi/矩阵/文案）。触控板空闲时调用后，点「设置」只需 Push，不再卡 3–4 秒。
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
        Nav.LoadUi();
        Nav.ApplyLocalizedUi();
        PageSettings.RefreshWallpaperUi();
        PageBasic.RebuildMatrix();
        PlatformLabel.Text = _host.PlatformBanner;
        PageTransfer.WireHostOnce();
        PageNetwork.EnsureNetworkBreadcrumb();
        BindableLayout.SetItemsSource(PageNetwork.DeviceInventoryList, _deviceInventory);
        if (ConnectionEndpointStore.EnsureFromBindings(_host.Settings) > 0)
            _host.Settings.Save();
        _connConfigVm.Load();
        PageNetwork.RefreshNetworkBreadcrumb();
        PageNetwork.RefreshDiscovery();
        PageBasic.RefreshSlotStatuses();
        if (!_initialPageChosen)
        {
            _initialPageChosen = true;
            Nav.ShowPage(0);
        }
        else
            Nav.ShowPage(_pageIndex);
        var w = Width > 1 ? Width : 400;
        PageBasic.ApplyResponsiveLayout(w);
        _uiPrepared = true;
    }

    internal PageNavigator Nav { get; }

    // —— 宿主门面：页视图只通过这里访问服务、状态栏与对话框 ——
    internal ConnectionConfigViewModel _connConfigVm = null!;

    internal ConnectionConfigViewModel CreateConnectionConfigVm()
    {
        var vm = new ConnectionConfigViewModel(this)
        {
            RowFactory = ep => new MauiEndpointRowViewModel(ep)
        };
        PageNetwork.ConnConfigView.BindingContext = vm;
        return vm;
    }

    /// <summary>当前连接配置端点（唯一真源是页视图模型的行集合）。</summary>
    internal IReadOnlyList<ConnectionEndpoint> Endpoints => _connConfigVm.Rows.Select(r => r.Ep).ToList();

    AppSettings IConnectionConfigHost.Settings => _host.Settings;

    IReadOnlyList<NicInfo> IConnectionConfigHost.LoadNics()
        => NicService.ListSelectableIpv4Nics().ToList();

    NicInfo? IConnectionConfigHost.ResolvePreferredNic(IReadOnlyList<NicInfo> nics)
    {
        var preferred = NicService.ResolvePreferred(_host.Settings.PreferredNicId, _host.Settings.PreferredLocalIp);
        return preferred is null
            ? null
            : nics.FirstOrDefault(n => n.Id == preferred.Id && n.IPv4 == preferred.IPv4) ?? nics.FirstOrDefault();
    }

    void IConnectionConfigHost.SelectNic(NicInfo? nic)
    {
        if (nic is null) return;
        _host.Settings.PreferredNicId = nic.Id;
        _host.Settings.PreferredLocalIp = nic.IPv4;
        try { _host.Settings.Save(); } catch { /* ignore */ }
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
    }

    void IConnectionConfigHost.Save(AppSettings settings)
    {
        try { settings.Save(); } catch { /* ignore */ }
    }

    void IConnectionConfigHost.ApplyRelayNode(bool enabled)
    {
        try { _host.Connections.NotifyRelayNodeOptionChanged(); } catch { /* ignore */ }
    }

    void IConnectionConfigHost.ReleaseRelayEndpoint(string endpointId)
        => _ = _host.Connections.ReleaseRelayEndpointAsync(endpointId);

    Task IConnectionConfigHost.TestEndpointAsync(ConnectionEndpoint endpoint, bool updateStatusBar)
        => PageNetwork.TestEndpointAsync(endpoint, updateStatusBar);

    Task IConnectionConfigHost.WakeEndpointAsync(ConnectionEndpoint endpoint, bool updateStatusBar)
        => PageNetwork.WakeEndpointAsync(endpoint, updateStatusBar);

    void IConnectionConfigHost.RefreshDiscovery() => PageNetwork.RefreshDiscovery();

    void IConnectionConfigHost.RefreshDiscoveryProbeHosts()
    {
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
    }

    int IConnectionConfigHost.ReadTcpPort()
        => _host.Settings.TcpPort > 0 ? _host.Settings.TcpPort : 15155;

    void IConnectionConfigHost.ApplyPorts(int tcpPort, int udpPort, int browserPort)
    {
        var prevBrowser = _host.Settings.BrowserPort;
        _host.Settings.TcpPort = tcpPort;
        _host.Settings.UdpPort = udpPort;
        if (browserPort is > 0 and <= 65535)
            _host.Settings.BrowserPort = browserPort;
        try { _host.Settings.Save(); } catch { /* ignore */ }
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
#if WINDOWS
        if (prevBrowser != _host.Settings.BrowserPort)
        {
            var port = FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(_host.Settings);
            _ = Task.Run(async () =>
            {
                try
                {
                    await MauiConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(port).ConfigureAwait(false);
                }
                catch { /* ignore */ }
                try { await _host.BrowserGateway.ApplyConfiguredPortAsync().ConfigureAwait(false); }
                catch { /* ignore */ }
            });
        }
#endif
    }

    void IConnectionConfigHost.SetStatus(string text) => StatusMarquee.Text = text;

    void IConnectionConfigHost.Post(Action action) => Dispatcher.Dispatch(action);

    // ---- 页视图宿主门面：页逻辑在 Views/Pages 内，只经这些成员与主页面交互 ----

    internal MauiAppHost Services => _host;

    internal bool IsAlive => _pageAlive;

    internal MauiUiMetrics Ui => _ui;

    internal bool CompactLayout => _compactLayout;

    internal double MainPaneWidth => MainPane?.Width ?? 0;

    internal Task<string?> ActionSheetAsync(string title, string cancel, params string[] buttons) =>
        DisplayActionSheetAsync(title, cancel, null, buttons);

    internal void SetStatusText(string text) => StatusMarquee.Text = text;

    internal Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        DisplayAlertAsync(title, message, accept, cancel);

    internal Task NotifyAsync(string title, string message) => DisplayAlertAsync(title, message, "OK");

    internal Task<string?> ShowActionSheetAsync(string title, string cancel, string? destruction, params string[] buttons) =>
        DisplayActionSheetAsync(title, cancel, destruction, buttons);

    internal Task<bool> ShowAlertAsync(string title, string message, string accept, string cancel) =>
        DisplayAlertAsync(title, message, accept, cancel);

    internal Task ShowAlertAsync(string title, string message, string cancel) =>
        DisplayAlertAsync(title, message, cancel);

    internal void RequestExit() => TransferPageView.RequestAppExit();

    internal void ApplyTheme(string themeId, string? wallpaperPath) =>
        MauiThemeService.Apply(themeId, this, wallpaperPath);

    internal void EnsureOptionsScrollPolicyHost() => PageOptions.EnsureOptionsScrollPolicy();

    internal ProgramsPageView ProgramsHost => PagePrograms;

    internal LogPageView LogHost => PageLog;

    internal bool OpenProgramLog { get => _openProgramLog; set => _openProgramLog = value; }

    // —— 桌面壳层：托盘、退出、壁纸背景 ——
    internal void Tray_Clicked(object? sender, EventArgs e)
    {
        PageTransfer.EnsureDesktopTray();
        _host.Platform.HideToBackground(
            showMain: () => { },
            reconnect: () => _ = _host.Connections.ReconnectNowAsync(),
            project: () => MainThread.BeginInvokeOnMainThread(() => _ = PageTransfer.OpenProjectionFromTrayAsync()),
            about: () => MainThread.BeginInvokeOnMainThread(() => Nav.ShowPage(5)),
            exit: TransferPageView.RequestAppExit,
            projectPhase: () => ProjectionUi.Resolve(_host.ScreenExtend),
            toolShortcuts: PageTransfer.BuildTrayToolShortcutActions);
    }


    internal void Exit_Clicked(object? sender, EventArgs e)
        => TransferPageView.RequestAppExit();

    /// <summary>
    /// 日志行：点选切换选中高亮（无复选框）。
    /// Win CollectionView Multiple 会画平台勾选框，故用 SelectionMode=None + 自绘背景。
    /// </summary>
#if WINDOWS
    internal void WireWindowsScreenExtendMultiTab()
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
                StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
            }
        };
    }
#endif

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
    // ---- XAML 事件转发（壳层控件的事件实现在壳层/页视图内，这里只做接线） ----
    internal void MenuBtn_Clicked(object? sender, EventArgs e) => Nav.MenuBtn_Clicked(sender, e);
    internal void NavScrim_Tapped(object? sender, TappedEventArgs e) => Nav.NavScrim_Tapped(sender, e);
    internal void ShellNav_SearchQueryChanged(object? sender, FlyScreen.Ui.Navigation.GalleryNavSearchEventArgs e) => Nav.ShellNav_SearchQueryChanged(sender, e);
    internal void Apply_Clicked(object? sender, EventArgs e) => PageOptions.Apply_Clicked(sender, e);
    internal void PhoneProject_Clicked(object? sender, EventArgs e) => PageOptions.PhoneProject_Clicked(sender, e);
    internal void PhoneMsg_Clicked(object? sender, EventArgs e) => PageTransfer.PhoneMsg_Clicked(sender, e);
    internal void ProgMoreOverlay_Tapped(object? sender, TappedEventArgs e) => PagePrograms.ProgMoreOverlay_Tapped(sender, e);
    internal void ProgMoreEdit_Clicked(object? sender, EventArgs e) => PagePrograms.ProgMoreEdit_Clicked(sender, e);
    internal void ProgMoreLog_Clicked(object? sender, EventArgs e) => PagePrograms.ProgMoreLog_Clicked(sender, e);
    internal void ProgMoreShare_Clicked(object? sender, EventArgs e) => PagePrograms.ProgMoreShare_Clicked(sender, e);
    internal void ProgMoreSettings_Clicked(object? sender, EventArgs e) => PagePrograms.ProgMoreSettings_Clicked(sender, e);
    internal void ProgMoreDelete_Clicked(object? sender, EventArgs e) => PagePrograms.ProgMoreDelete_Clicked(sender, e);
}
