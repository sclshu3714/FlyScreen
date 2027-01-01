using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using Controls = FlyScreen.Ui.Controls;
using FluentWindow = FlyScreen.Ui.Controls.FluentWindow;
using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Tray;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Theme;
using GalleryNavEntry = FlyScreen.Ui.Navigation.GalleryNavEntry;
using GalleryNavItemRoutedEventArgs = FlyScreen.Ui.Controls.GalleryNavItemRoutedEventArgs;
using Media = System.Windows.Media;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinForms = System.Windows.Forms;

namespace FlyScreen;

public partial class MainWindow : FluentWindow
{
    private static readonly Uri AppIconUri = new("pack://application:,,,/Assets/wlogo_tu.ico");

    private readonly AppHost _host;
    private readonly ObservableCollection<MachineSlot> _slots = [];
    /// <summary>槽位链路状态低频自愈：链路可能由对端先建立，事件名对不上时卡片会长期停在「未连接」。</summary>
    private DispatcherTimer? _slotStatusTimer;
    private readonly ObservableCollection<ConnectionEndpoint> _endpoints = [];
    private readonly ObservableCollection<DeviceInventoryItem> _deviceInventory = [];
    /// <summary>历史设备页的行（全部发现过、已合并去重）。</summary>
    private readonly ObservableCollection<DeviceInventoryItem> _deviceHistory = [];
    private string _networkSubPage = "conn"; // conn | devices | history
    private readonly Controls.FlyBreadcrumbBar _networkBreadcrumb = CreateBreadcrumb();
    private readonly Controls.FlyBreadcrumbBar _toolsBreadcrumb = CreateBreadcrumb();
    private bool _toolsBreadcrumbWired;
    /// <summary>帮助页内的胶囊导航（帮助 / 日志 / 关于），日志与关于已并入帮助页。</summary>
    private readonly Controls.FlyBreadcrumbBar _helpBreadcrumb = CreateBreadcrumb();
    private bool _helpBreadcrumbWired;
    private string _helpSubPage = "help"; // help | log | about
    /// <summary>设置页内的胶囊导航（设置 / 高级 / 安全），高级与安全已并入设置页。</summary>
    private readonly Controls.FlyBreadcrumbBar _settingsBreadcrumb = CreateBreadcrumb();

    /// <summary>胶囊导航统一外观：无边框外形、※ 自定义分隔、激活项底部短线、落 4 字宽。</summary>
    private static Controls.FlyBreadcrumbBar CreateBreadcrumb() => new()
    {
        ChipShape = FlyScreen.Ui.Navigation.CapsuleChipShape.Borderless,
        Separator = FlyScreen.Ui.Navigation.CapsuleSeparatorStyle.Custom,
        SeparatorText = "※",
        SeparatorSpacing = 5,
        ChipWidthChars = 4,
        ShowIdleStroke = false
    };
    private bool _settingsBreadcrumbWired;
    private string _settingsSubPage = "settings"; // settings | advanced | secure
    /// <summary>当前 PageTools.ToolsWorkspaceHost.Content 对应的工具 Id（目录切换时用于保留画中画等浮窗）。</summary>
    private string? _toolsWorkspaceContentToolId;
    private int _discoveryRefreshQueued;
    private bool _refreshDiscoveryRunning;
    private bool _refreshDiscoveryPending;
    private bool _refreshDiscoveryScheduled;
    /// <summary>界面加载时的设置快照：用于「应用」差异检测（控件可能直接改设置对象）。</summary>
    private SettingsSnapshot? _settingsBaseline;
    private WinForms.NotifyIcon? _tray;
    private System.Drawing.Icon? _trayIcon;
    private FlyScreen.Tray.InteractiveDesktopTrayHost? _desktopTray;
    private DispatcherTimer? _trayAfterLogonRetry;
    private System.Windows.Point _dragStart;
    private MachineSlot? _dragSlot;
    private FrameworkElement? _dragContainer;
    private Border? _dragBorder;
    private System.Windows.Media.TranslateTransform? _dragTransform;
    private bool _dragActive;
    private bool _syncingNav;
    private readonly GitHubUpdateService _helpUpdater = new();
    private UpdateCheckResult? _helpLastCheck;
    private bool _helpUpdateReady;
    private bool _helpFixReady;
    private string _helpShownText = "";
    private bool _optionsFeatStacked;
    private string? _logProgramId;
    private string? _logProgramName;
    private bool _openProgramLog;
    private int _logPageFromLatest;
    private int _logTotalPages;
    private DateTime? _logFrom;
    private DateTime? _logTo;
    private readonly ObservableCollection<AppLogEntry> _logItems = new();
    private bool _logStickToBottom = true;
    private bool _logFilterReady;
    private int _logKnownTotal;
    private AppLogEntry? _logWatermark;

    public MainWindow()
    {
        InitializeComponent();
        // 日志、关于并进帮助页：由页内胶囊导航切换，侧栏不再单列
        MountHelpSubPages();
        // 高级、安全并进设置页：由页内胶囊导航切换，侧栏不再单列
        MountSettingsSubPages();
        ToolIconImageFactory.ClearCache();
        ToolIconRegistry.EnsureFromLoadedAssemblies();
        ApplyWindowIcon();
        _host = AppHost.EnsureCreated();
        _host.ScreenExtendUi.ListAddablePeers = () => ProjectionAddTargets.List(
            _host.Connections,
            _host.Connections.Discovery.GetPeers().Select(p => p.MachineName),
            _host.ScreenExtend.GetSinkPeers());
        _host.ScreenExtendUi.StartExtraProjection = async remote =>
        {
            var choice = RemoteProjectChoice.FromSettings(_host.Settings, LocalPeerIdentity.MachineName);
            await _host.Connections.EnsureAdHocPeerAsync(remote).ConfigureAwait(true);
            var (ok, err) = await _host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote, LocalPeerIdentity.MachineName,
                preferredWidth: choice.Width, preferredHeight: choice.Height,
                fps: choice.Fps, remoteControl: true, jpegQuality: choice.JpegQuality)
                .ConfigureAwait(true);
            if (!ok)
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
            }
        };
        // 开机自启：先藏主窗再挂托盘，避免未渲染完的黑块闪一下/卡住
        if (AutoStartHelper.IsAutostartLaunch(Environment.GetCommandLineArgs()))
        {
            ShowInTaskbar = false;
            Visibility = System.Windows.Visibility.Hidden;
            WindowState = WindowState.Minimized;
        }
        Loaded += OnLoaded;
        // 登录前实例可能走不到 OnLoaded。让位和托盘必须在构造时就绪，否则登录后仍是 SYSTEM 进程、没有托盘。
        EnsureStartupHosted();
        Closing += OnClosing;
        SourceInitialized += (_, _) =>
        {
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                FlyScreen.WinApi.WindowsAppUserModel.ApplyToWindow(
                    helper.Handle,
                    FlyScreen.WinApi.WindowsAppUserModel.MainAppId,
                    FlyScreen.WinApi.WindowsAppUserModel.MainDisplayName,
                    System.IO.Path.Combine("Assets", "wlogo_tu.ico"),
                    "wlogo_tu.ico");
                ApplyWindowRoundedShadow();
            }
            catch
            {
                // 任务栏显示名 / DWM 圆角失败不挡主窗
            }
        };
        }

    private bool _titleProjectHovered;

    private void TitleProject_Click(object sender, RoutedEventArgs e)
        => _ = OpenProjectionFromUiAsync();

    private void TitleMsg_Click(object sender, RoutedEventArgs e)
    {
        var win = new AppMessageWindow(_host) { Owner = this };
        win.ShowDialog();
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
    }

    private void WireMessageInbox()
    {
        AppMessageInbox.Shared.Changed += count =>
            Dispatcher.BeginInvoke(() => RefreshMessageBadge(count));
        AppMessageInbox.Shared.Added += item =>
            Dispatcher.BeginInvoke(() => ProjectionFeatureToastWindow.ShowFor(this, _host, item));
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
    }

    private void RefreshMessageBadge(int count)
    {
        if (TitleMsgBadge == null || TitleMsgBadgeText == null) return;
        if (count <= 0)
        {
            TitleMsgBadge.Visibility = Visibility.Collapsed;
            return;
        }

        TitleMsgBadgeText.Text = count > 99 ? "99+" : count.ToString();
        TitleMsgBadge.Visibility = Visibility.Visible;
    }

    /// <summary>标题栏 / 托盘「投影」：与主界面同一流程（进行中则停止，中继确认停止，接收中则提示，否则弹窗）。</summary>
    private async Task OpenProjectionFromUiAsync()
    {
        if (_host.ScreenExtend.IsRelaying)
        {
            var confirm = ConfirmDialog.Show(this,
                Loc.T("ProjUi.Relay.StopTitle"),
                Loc.T("ProjUi.Relay.StopConfirm"),
                Loc.T("ProjUi.Relay.StopPrimary"),
                secondaryText: null);
            if (confirm != UiConfirmChoice.Primary) return;
            await _host.StopProjectionAsync();
            OnDeviceProjectSessionEnded();
            RefreshTitleProjectButton();
            return;
        }

        if (_host.ScreenExtend.IsActive && _host.ScreenExtend.Role == ScreenExtendRole.Host)
        {
            await _host.StopProjectionAsync();
            RefreshTitleProjectButton();
            return;
        }

        if (_host.ScreenExtend.IsActive && _host.ScreenExtend.Role == ScreenExtendRole.Sink)
        {
            MessageBox.Show(this,
                ScreenExtendConflict.DescribeLocalBusy(
                    ScreenExtendRole.Sink, _host.ScreenExtend.Peer),
                "投影", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ShowFromTray();
        var dlg = new ProjectionDialog(_host) { Owner = this };
        dlg.ShowDialog();
        RefreshTitleProjectButton();
    }

    private void EnsureTitleProjectHoverHooks()
    {
        if (TitleProjectBtn == null || TitleProjectBtn.Tag as string == "projHover") return;
        TitleProjectBtn.Tag = "projHover";
        TitleProjectBtn.MouseEnter += (_, _) =>
        {
            _titleProjectHovered = true;
            RefreshTitleProjectButton();
        };
        TitleProjectBtn.MouseLeave += (_, _) =>
        {
            _titleProjectHovered = false;
            RefreshTitleProjectButton();
        };
    }

    private void RefreshTitleProjectButton()
    {
        if (TitleProjectBtn == null) return;
        EnsureTitleProjectHoverHooks();
        var phase = ProjectionUi.Resolve(_host.ScreenExtend);
        var chrome = ProjectionUi.Title(phase, _titleProjectHovered);
        TitleProjectBtn.ToolTip = phase == ProjectionUiPhase.Relaying
            ? ProjectionUi.RelayTooltip(_host.ScreenExtend)
            : chrome.Tooltip;
        TitleProjectBtn.Width = chrome.SuggestedWidth;
        TitleProjectBtn.Padding = new Thickness(8, 0, 8, 0);
        TitleProjectBtn.Foreground = TryFindResource(chrome.Emphasized ? "Blue" : "Text") as System.Windows.Media.Brush
            ?? System.Windows.Media.Brushes.Black;
        TitleProjectBtn.Content = BuildProjectionTitleContent(chrome);
    }

    private System.Windows.Controls.StackPanel BuildProjectionTitleContent(ProjectionUiChrome chrome)
    {
        var fg = TitleProjectBtn.Foreground;
        var icon = WpfIcon.Create(chrome.IconCode, fg, 14);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 5, 0);
        var label = new System.Windows.Controls.TextBlock
        {
            Text = chrome.Label,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 11,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(label);
        return row;
    }

    private void ApplyWindowIcon()
    {
        var icon = AppIconImage.Load();
        if (icon == null) return;
        Icon = icon;
        if (TitleBarLogo != null)
            TitleBarLogo.Source = icon;
    }

    private void TitleMin_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void TitleMax_Click(object sender, RoutedEventArgs e)
        => ToggleMaximize();

    private void TitleClose_Click(object sender, RoutedEventArgs e)
        => Close();

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        // 标题栏系统键与窗口描边由控件库 FluentWindow / TitleBar 内建维护
        ApplyWindowRoundedShadow();
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void UpdateTitleMaxGlyph()
    {
        // 已交由控件库 TitleBar 处理窗口最大化/还原图标
    }

    /// <summary>Win11 DWM 圆角 + 投影（GlassFrameThickness=0 时补阴影）。</summary>
    private void ApplyWindowRoundedShadow()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            Native.NativeMethods.ApplyWindowRoundedShadow(hwnd, WindowState == WindowState.Maximized);
        }
        catch
        {
            // Win10 / 旧 DWM 无圆角属性时忽略
        }
    }
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var s = _host.Settings;
        var prevTcp = s.TcpPort;
        var prevUdp = s.UdpPort;
        var prevBrowser = s.BrowserPort;
        var prevNic = s.PreferredNicId ?? "";
        var prevIp = s.PreferredLocalIp ?? "";
        var prevKey = s.SecurityKey ?? "";

        _pendingAutoStart = null;
        var applyWatch = System.Diagnostics.Stopwatch.StartNew();
        var change = ApplySettingsFromUi();
        AppLog.Info($"[Apply] UI 提交 {applyWatch.ElapsedMilliseconds} ms，变化：{change}");

        if (change == SettingsChange.None && s.BrowserPort == prevBrowser)
        {
            // 连接配置行（含「作为中继节点」）等控件是即时生效并即时落盘，走到这里说明确实没有待应用的改动
            StatusText.Text = "设置已是最新：即时生效项（如作为中继节点）在勾选时已自动保存并生效，无需再应用";
            AppLog.Info($"[Apply] 无变化，耗时 {applyWatch.ElapsedMilliseconds} ms");
            return;
        }

        await ApplyBrowserGatewayPortIfChangedAsync(prevBrowser);
        if (change == SettingsChange.None)
        {
            _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);
            StatusText.Text = Loc.T("Sys.Applied");
            AppLog.Info($"[Apply] 仅浏览器端口变化，耗时 {applyWatch.ElapsedMilliseconds} ms");
            return;
        }

        // 只有布局/行为/连接项真的变了才广播；否则不再惊动整组
        if (change.Has(SettingsChange.Layout))
            await _host.BroadcastLayoutSyncAsync();

        // 默认保持连接；仅端口/网卡/密钥/连接配置变化才重新评估对端
        if (change.Has(SettingsChange.Networking)
            || change.Has(SettingsChange.SecurityKey)
            || change.Has(SettingsChange.Endpoints))
            await _host.ApplyNetworkingAsync(prevTcp, prevUdp, prevNic, prevIp, prevKey);

        SyncSlotLocalFlags();

        string? autoStatus = null;
        if (_pendingAutoStart is { } wantAuto)
            autoStatus = await ApplyAutoStartAsync(wantAuto, change.Has(SettingsChange.AutoStart)).ConfigureAwait(true);

        if (change.Has(SettingsChange.Behavior))
            await _host.BroadcastBehaviorSyncAsync();

        // 广播过程会补写修订号等字段，重新取基线，避免下次误判为「有变化」
        _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);

        StatusText.Text = autoStatus ?? Loc.T("Sys.Applied");
        AppLog.Info($"[Apply] 总耗时 {applyWatch.ElapsedMilliseconds} ms（变化：{change}）");
    }

    private void OnLayoutSyncedFromPeer(string from)
    {
        Dispatcher.Invoke(() =>
        {
            ApplyLayoutFromSettings();
            _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);
            StatusText.Text = $"已同步布局 ← {from}";
        });
    }

    private void OnBehaviorSyncedFromPeer(string from)
    {
        Dispatcher.Invoke(() =>
        {
            ApplyBehaviorFromSettings();
            // 对端推来的行为值不是本机改动，刷新基线，避免下次「应用」把它当成本机修改再推回去
            _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);
            StatusText.Text = $"已同步功能与行为 ← {from}";
        });
    }

    private void OnRemoteBindingSyncedFromPeer(string from)
    {
        Dispatcher.Invoke(() =>
        {
            RefreshSlotBoundRemotes();
            RefreshDiscovery();
            _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);
            StatusText.Text = $"已同步远程投影关联 ← {from}";
        });
    }

    private void SyncRemoteBindingsToPeers(string? hint = null)
        => _ = _host.BroadcastRemoteBindingSyncAsync(hint);

    private void OnSecurityKeySyncedFromPeer(string from)
    {
        Dispatcher.Invoke(() =>
        {
            SetSecurityKey(_host.Settings.SecurityKey ?? "");
            StatusText.Text = $"已同步安全密钥 ← {from}";
        });
    }

    /// <summary>用设置中的功能/行为选项刷新高级页 UI（对端同步时调用）。</summary>
    private void ApplyBehaviorFromSettings()
    {
        var s = _host.Settings;
        PageOptions.WrapMouseCheck.IsChecked = s.WrapMouse;
        PageOptions.ShareClipboardCheck.IsChecked = s.ShareClipboard;
        PageOptions.TransferFileCheck.IsChecked = s.TransferFile;
        PageOptions.HideMouseCheck.IsChecked = s.HideMouseAtEdge;
        PageOptions.DrawCursorCheck.IsChecked = s.DrawMouseCursor;
        PageOptions.SameSubnetCheck.IsChecked = s.SameSubnetOnly;
        PageOptions.ShowStatusCheck.IsChecked = s.ShowStatusMessages;
        PageOptions.BlockSaverCheck.IsChecked = s.BlockScreenSaver;
        PageOptions.MoveRelCheck.IsChecked = s.MoveMouseRelatively;
        PageOptions.BlockCornerCheck.IsChecked = s.BlockMouseAtCorners;
        PageOptions.EasyMouseCheck.IsChecked = s.EasyMouse;
        LoadEdgeCrossModeUi(s.EdgeCrossMode);
        RefreshGameModeUi(s.GameMode);
        // 穿边模式与切换快捷键都由对端同步而来：单选必须跟着设置走，否则下次「应用」会把旧值推回去
        ApplySwitchHotkeyRadiosFromSettings();
        _host.Input.EasyMouseEnabled = s.EasyMouse;
        _host.Input.RefreshEdgeCrossFromSettings();
    }

    /// <summary>「空闲判定」下拉预设（秒）。</summary>
    private static readonly int[] IdleActiveOptions = [60, 120, 300, 600];

    /// <summary>重建「空闲判定」下拉项（语言切换或加载设置时），并选中 <paramref name="seconds"/>。</summary>
    private void RefreshIdleActiveCombo(int seconds)
    {
        var target = IdleBlockPolicy.ClampActiveIdleSeconds(seconds);
        PageOptions.IdleActiveCombo.Items.Clear();
        foreach (var option in IdleActiveOptions)
            PageOptions.IdleActiveCombo.Items.Add(BuildIdleActiveItem(option));
        if (Array.IndexOf(IdleActiveOptions, target) < 0)
            PageOptions.IdleActiveCombo.Items.Add(BuildIdleActiveItem(target));

        foreach (var item in PageOptions.IdleActiveCombo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is int sec && sec == target)
            {
                PageOptions.IdleActiveCombo.SelectedItem = item;
                return;
            }
        }

        PageOptions.IdleActiveCombo.SelectedIndex = 0;
    }

    private static ComboBoxItem BuildIdleActiveItem(int seconds)
        => new() { Content = Loc.T("Idle.Seconds", seconds), Tag = seconds };

    private int ReadIdleActiveSeconds()
        => PageOptions.IdleActiveCombo.SelectedItem is ComboBoxItem { Tag: int seconds }
            ? IdleBlockPolicy.ClampActiveIdleSeconds(seconds)
            : IdleBlockPolicy.DefaultActiveIdleSeconds;

    /// <summary>用设置中的 MachineSlots / TwoRow 刷新矩阵 UI（对端同步时调用）。</summary>
    private SettingsChange ApplySettingsFromUi()
    {
        var s = _host.Settings;
        // 基线在「界面加载时」取：连接配置行等控件会直接改设置对象本身，
        // 若等到点应用才取基线，这些改动会被判成「无变化」而漏掉。
        var snapshot = _settingsBaseline ?? SettingsSnapshot.Capture(s);
        using var batch = s.BeginBatchSave();
        ApplySecurityKeyFromUi(s);
        s.TwoRow = _layoutSegIndex == 1;
        s.WrapMouse = PageOptions.WrapMouseCheck.IsChecked == true;
        s.ShareClipboard = PageOptions.ShareClipboardCheck.IsChecked == true;
        s.TransferFile = PageOptions.TransferFileCheck.IsChecked == true;
        s.HideMouseAtEdge = PageOptions.HideMouseCheck.IsChecked == true;
        s.DrawMouseCursor = PageOptions.DrawCursorCheck.IsChecked == true;
        s.SameSubnetOnly = PageOptions.SameSubnetCheck.IsChecked == true;
        s.ShowStatusMessages = PageOptions.ShowStatusCheck.IsChecked == true;
        s.BlockScreenSaver = PageOptions.BlockSaverCheck.IsChecked == true;
        s.ReleaseWhenAllIdle = PageOptions.ReleaseAllIdleCheck.IsChecked == true;
        s.IdleActiveSeconds = ReadIdleActiveSeconds();
        s.MoveMouseRelatively = PageOptions.MoveRelCheck.IsChecked == true;
        s.BlockMouseAtCorners = PageOptions.BlockCornerCheck.IsChecked == true;
        s.EasyMouse = PageOptions.EasyMouseCheck.IsChecked == true;
        s.EdgeCrossMode = ReadEdgeCrossModeUi();
        // 先落地穿边/键鼠，再处理后台自启（schtasks 不可挡 UI）
        _host.Input.EasyMouseEnabled = s.EasyMouse;
        _host.Input.RefreshEdgeCrossFromSettings();
        _host.ScreenSaverBlock.Refresh();

        var wantAutoStart = PageOptions.AutoStartCheck.IsChecked == true;
        s.AutoStart = wantAutoStart;
        TraySwitchMenu.ApplyMode(s, PageSettings.HotNum.IsChecked == true ? 1 : PageSettings.HotOff.IsChecked == true ? 2 : 0);
        s.HotkeySettings = PageSettings.HkSettings.Text.Trim();
        s.HotkeyReconnect = PageSettings.HkReconnect.Text.Trim();
        s.HotkeyExit = PageSettings.HkExit.Text.Trim();
        s.HotkeyLock = PageSettings.HkLock.Text.Trim();
        if (int.TryParse(PageNetwork.TcpPortBox.Text, out var tcp)) s.TcpPort = tcp;
        if (int.TryParse(PageNetwork.UdpPortBox.Text, out var udp)) s.UdpPort = udp;
        if (int.TryParse(PageNetwork.BrowserPortBox?.Text, out var browser)
            && browser is > 0 and <= 65535
            && browser != s.TcpPort
            && browser != s.UdpPort)
            s.BrowserPort = browser;

        if (PageNetwork.NicCombo.SelectedItem is NicInfo nic)
        {
            s.PreferredNicId = nic.Id;
            s.PreferredLocalIp = nic.IPv4;
        }

        // 附加连接配置：仅本机。界面行尚未装载时不要把已保存端点写没
        if (_endpoints.Count > 0 || s.ConnectionEndpoints.Count == 0)
            s.ConnectionEndpoints = _endpoints.ToList();

        if (PageSettings.LanguageCombo.SelectedItem is LanguageOption lang)
            s.UiLanguage = lang.Code;
        else
            s.UiLanguage = Loc.DefaultCulture;

        var prevTheme = s.UiTheme;
        s.UiTheme = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti
            ? ti.Id
            : ThemeService.Light;
        UiWallpaperStore.ApplyThemePolicy(
            s,
            ThemeService.SupportsWallpaper(s.UiTheme),
            switchedOntoWallpaperTheme: !ThemeService.SupportsWallpaper(prevTheme)
                && ThemeService.SupportsWallpaper(s.UiTheme));

        s.ReplaceLayoutSlots(
            _slots.Select(x => x.Enabled ? x.Name.Trim() : "").ToList(),
            _slots.Select(x => x.Enabled ? (x.DeviceId ?? "").Trim() : "").ToList());

        // 差异检测：只在真正变化时重刷外观/本地化，避免每次「应用」都整窗重排 + 全量重建控件
        // 注意必须放在所有字段写入之后，否则本页改动会被判成「无变化」
        var change = snapshot.Diff(s);
        if (change.Has(SettingsChange.Appearance))
        {
            ThemeService.Apply(s.UiTheme, this, s.UiWallpaperPath);
            RefreshWallpaperUi();
        }

        if (change.Has(SettingsChange.Language))
        {
            Loc.SetCulture(s.UiLanguage);
            ApplyLocalizedUi();
        }

        s.Save();
        _settingsBaseline = SettingsSnapshot.Capture(s);

        // 开机自启由 Apply_Click 等待完成，避免「应用成功」盖住失败提示、勾选被静默打回
        _pendingAutoStart = wantAutoStart;
        return change;
    }

    private bool? _pendingAutoStart;

    private async Task<string?> ApplyAutoStartAsync(bool wantAutoStart, bool autoChanged)
    {
        var error = "";
        var ok = await Task.Run(() =>
        {
            var success = AutoStartHelper.TrySetEnabled(wantAutoStart, out var why);
            error = why;
            return success;
        }).ConfigureAwait(true);
        // schtasks 查询会拉起进程（实测 60~100ms/次），不要留在 UI 线程上
        var actual = await Task.Run(AutoStartHelper.IsEnabled).ConfigureAwait(true);
        var s = _host.Settings;
        if (s.AutoStart != actual)
        {
            s.AutoStart = actual;
            s.Save();
        }

        PageOptions.AutoStartCheck.IsChecked = actual;
        var reason = string.IsNullOrWhiteSpace(error) ? "" : "：" + error;
        if (!ok || actual != wantAutoStart)
        {
            var fail = wantAutoStart
                ? Loc.T("AutoStart.EnableFail", reason)
                : Loc.T("AutoStart.DisableFail", reason);
            StatusText.Text = fail;
            return fail;
        }

        if (!autoChanged)
            return null;

        var done = wantAutoStart ? Loc.T("AutoStart.Enabled") : Loc.T("AutoStart.Disabled");
        StatusText.Text = done;
        return done;
    }
    private void ReloadEndpointListFromSettings()
    {
        var s = _host.Settings;
        s.EnsureCollections();
        var before = s.ConnectionEndpoints.Count;
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);
        if (s.ConnectionEndpoints.Count != before)
            s.Save();
        RebuildEndpointRows();
        if (PageNetwork.RelayNodeCheck != null)
        {
            // 回显本机级开关，不触发“已启用/已关闭”的提示
            _relayNodeSyncing = true;
            try { PageNetwork.RelayNodeCheck.IsChecked = s.ActAsRelayNode; }
            finally { _relayNodeSyncing = false; }
        }
    }

    private bool _relayNodeSyncing;

    /// <summary>按设置重建端点行并接管每行的类型监听（模型变即落盘，不依赖控件事件）。</summary>
    private void RebuildEndpointRows()
    {
        var s = _host.Settings;
        s.EnsureCollections();
        foreach (var ep in _endpoints)
            UntrackEndpoint(ep);
        _endpoints.Clear();
        foreach (var ep in s.ConnectionEndpoints)
        {
            _endpoints.Add(ep);
            TrackEndpoint(ep);
        }
        if (PageNetwork.EndpointList != null)
            PageNetwork.EndpointList.ItemsSource = _endpoints;
    }

    private readonly Dictionary<ConnectionEndpoint, int> _endpointKindSeen = [];

    /// <summary>监听行的 Kind：无论类型由绑定、代码还是同步改动，都在这里统一落盘与拆注册。</summary>
    private void TrackEndpoint(ConnectionEndpoint ep)
    {
        ep.PropertyChanged -= EndpointRow_PropertyChanged;
        ep.PropertyChanged += EndpointRow_PropertyChanged;
        _endpointKindSeen[ep] = ep.Kind;
    }

    private void UntrackEndpoint(ConnectionEndpoint ep)
    {
        ep.PropertyChanged -= EndpointRow_PropertyChanged;
        _endpointKindSeen.Remove(ep);
    }

    private void EndpointRow_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not ConnectionEndpoint ep || e.PropertyName != nameof(ConnectionEndpoint.Kind)) return;
        var previous = _endpointKindSeen.TryGetValue(ep, out var seen) ? seen : ep.Kind;
        if (previous == ep.Kind) return;
        _endpointKindSeen[ep] = ep.Kind;
        // 绑定/集合正在派发事件时不动列表，延后一拍处理
        Dispatcher.BeginInvoke(new Action(() => ApplyEndpointKindChange(ep, previous)));
    }

    private void PersistEndpoints(bool saveFile = true, bool rebuildList = true)
    {
        var s = _host.Settings;
        s.EnsureCollections();
        s.ConnectionEndpoints = _endpoints.ToList();
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);
        if (rebuildList)
        {
            RebuildEndpointRows();
        }
        else if (s.ConnectionEndpoints.Count != _endpoints.Count)
        {
            // 去重吞掉了行：等当前事件派发完再重建
            Dispatcher.BeginInvoke(new Action(RebuildEndpointRows));
        }
        if (saveFile)
            s.Save();
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
    }
internal void AddEndpoint_Click(object sender, RoutedEventArgs e)
    {
        var ep = new ConnectionEndpoint
        {
            Kind = ConnectionEndpoint.KindRemote,
            Address = "",
            State = ConnectionEndpoint.StateUnknown
        };
        _endpoints.Add(ep);
        TrackEndpoint(ep);
        PersistEndpoints();
        // 强制刷新容器：部分主题下嵌套模板首次加项不生成可视行
        PageNetwork.EndpointList.ItemsSource = null;
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        StatusText.Text = Loc.T("Net.EndpointAdded");
    }
    /// <summary>类型已由双向绑定写进模型：这里只按「上次生效值 → 当前值」做拆注册与发现刷新。</summary>
    private void ApplyEndpointKindChange(ConnectionEndpoint ep, int previousKind)
    {
        var kind = ep.Kind;
        if (previousKind == kind) return;

        if (kind == ConnectionEndpoint.KindDisabled)
        {
            ep.ApplyDisabledLocalState();
            _ = _host.Connections.ReleaseRelayEndpointAsync(ep.Id);
        }
        else if (previousKind == ConnectionEndpoint.KindRelay)
        {
            DropRelayRegistration(ep);
        }

        PersistEndpoints(saveFile: true, rebuildList: false);
        if (kind == ConnectionEndpoint.KindDisabled || previousKind == ConnectionEndpoint.KindRelay)
            RefreshDiscovery();
    }
internal void RelayNode_Changed(object sender, RoutedEventArgs e)
    {
        // ui:CheckBox 继承自 ToggleButton（不是 WPF 的 CheckBox），这里按基类匹配
        if (sender is not System.Windows.Controls.Primitives.ToggleButton box || _relayNodeSyncing) return;
        var enabled = box.IsChecked == true;
        var settings = _host.Settings;
        if (settings.ActAsRelayNode != enabled)
        {
            settings.ActAsRelayNode = enabled;
            // 本机级开关取代旧的逐行标记
            foreach (var ep in _endpoints)
                ep.ActAsRelayNode = false;
            settings.Save();
        }

        _host.Connections.NotifyRelayNodeOptionChanged();
        StatusText.Text = enabled ? "已启用本机中继节点" : "已关闭本机中继节点";
    }

    /// <summary>离开服务类型或删除配置：拆掉注册长连接，信令服务随即离线。</summary>
    private void DropRelayRegistration(ConnectionEndpoint ep)
    {
        ep.ClearVerification();
        ep.LastError = "";
        ep.State = ConnectionEndpoint.StateDisconnected;
        _ = _host.Connections.ReleaseRelayEndpointAsync(ep.Id);
    }
internal async void TestEndpoint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ConnectionEndpoint ep }) return;
        await TestEndpointAsync(ep).ConfigureAwait(true);
    }

    /// <summary>唤醒该行电脑：本机广播 / 信令服务代发 / 经中继节点转发。</summary>
    internal async void WakeEndpoint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ConnectionEndpoint ep }) return;
        await WakeEndpointAsync(ep).ConfigureAwait(true);
    }

    /// <summary>唤醒设备管理里的一行（含历史台账离线行）。</summary>
    internal async void DeviceWake_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceInventoryItem item }) return;
        if (item.IsLocalMachine) return;
        if (!item.CanWake)
        {
            StatusText.Text = item.Macs.Count > 0
                ? Loc.T("Net.WakeNoMac")
                : Loc.T("Net.WakeNotAnnounced");
            return;
        }

        StatusText.Text = Loc.T("Net.WakeSending");
        try
        {
            var result = await _host.Connections.WakeInventoryDeviceAsync(item).ConfigureAwait(true);
            StatusText.Text = result.Message;
            AppLog.Info($"唤醒设备：{item.Name} · {item.Address} → {result.Message}（{result.Sent} 包）");
        }
        catch (Exception ex)
        {
            StatusText.Text = "唤醒失败：" + ex.Message;
            AppLog.Warn($"唤醒设备异常：{item.Name} · {ex}");
        }
    }

    private async Task WakeEndpointAsync(ConnectionEndpoint ep, bool updateStatusBar = true)
    {
        if (ep.Kind == ConnectionEndpoint.KindDisabled) return;

        if (updateStatusBar)
            StatusText.Text = Loc.T("Net.WakeSending");

        try
        {
            var result = await _host.Connections.WakeEndpointAsync(ep.Id).ConfigureAwait(true);
            ep.LastError = result.Ok ? "" : result.Message;
            if (updateStatusBar)
                StatusText.Text = result.Message;
            AppLog.Info($"唤醒：{ep.Address} → {result.Message}（{result.Sent} 包）");
        }
        catch (Exception ex)
        {
            ep.LastError = ex.Message;
            if (updateStatusBar)
                StatusText.Text = "唤醒失败：" + ex.Message;
            AppLog.Warn($"唤醒异常：{ep.Address} · {ex}");
        }
    }

    private async Task RevalidateEndpointsAsync()
    {
        foreach (var ep in _endpoints.ToList())
        {
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            await TestEndpointAsync(ep, updateStatusBar: false).ConfigureAwait(true);
        }
    }

    private async Task ApplyBrowserGatewayPortIfChangedAsync(int previousBrowserPort)
    {
        if (_host.Settings.BrowserPort == previousBrowserPort) return;
        var port = FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(_host.Settings);
        try { await ConnectionDiagnostics.EnsureBrowserGatewayRuleAsync(port).ConfigureAwait(true); }
        catch { /* ignore */ }
        try { await _host.BrowserGateway.ApplyConfiguredPortAsync().ConfigureAwait(true); }
        catch (Exception ex) { StatusText.Text = "浏览器端口未能重绑：" + ex.Message; }
    }

    private int ReadUiTcpPort()
        => int.TryParse(PageNetwork.TcpPortBox?.Text, out var p) && p is > 0 and <= 65535
            ? p
            : (_host.Settings.TcpPort > 0 ? _host.Settings.TcpPort : 15155);

    private async Task TestEndpointAsync(ConnectionEndpoint ep, bool updateStatusBar = true)
    {
        if (ep.Kind == ConnectionEndpoint.KindDisabled) return;

        if (updateStatusBar)
            StatusText.Text = Loc.T("Net.TestingEndpoint");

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
        {
            // 服务行是真发 hello 注册；远程行只是 TCP 探测，措辞必须区分
            var isRelay = ep.Kind == ConnectionEndpoint.KindRelay;
            var prefix = Loc.T(ok
                ? (isRelay ? "Net.RegisterOk" : "Net.TestOk")
                : (isRelay ? "Net.RegisterFail" : "Net.TestFail"));
            StatusText.Text = $"{prefix}: {message}";
            AppLog.Info(isRelay
                ? $"中继注册{(ok ? "成功" : "失败")} · {ep.Address} · {message}"
                : $"远程探测{(ok ? "成功" : "失败")} · {ep.Address} · {message}");
        }
        RefreshDiscovery();
    }
internal void DeleteEndpoint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ConnectionEndpoint ep }) return;
        var bound = (_host.Settings.RemoteBindings ?? [])
            .Any(b => string.Equals(b.EndpointId, ep.Id, StringComparison.OrdinalIgnoreCase)
                      || string.Equals(b.Endpoint, ep.Address, StringComparison.OrdinalIgnoreCase));
        if (bound)
        {
            var confirm = MessageBox.Show(this,
                Loc.T("Net.DeleteEndpointBoundConfirm"),
                Loc.T("App.Name"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK) return;
            _host.Settings.EnsureCollections();
            _host.Settings.RemoteBindings!.RemoveAll(b =>
                string.Equals(b.EndpointId, ep.Id, StringComparison.OrdinalIgnoreCase)
                || string.Equals(b.Endpoint, ep.Address, StringComparison.OrdinalIgnoreCase));
            _host.Settings.Save();
        }
        DropRelayRegistration(ep);
        UntrackEndpoint(ep);
        _endpoints.Remove(ep);
        PersistEndpoints();
        PageNetwork.EndpointList.ItemsSource = null;
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        RefreshDiscovery();
    }
internal void DevicePrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceInventoryItem item }) return;
        if (item.HasLocalChannel)
        {
            // 布局中的其它电脑：与远程/服务一样，请对端作 Host 推到所选 Sink
            if (!item.IsLocalMachine && item.LayoutSlotIndex >= 0)
            {
                _ = ToggleDeviceProjectAsync(item);
                return;
            }

            if (item.LayoutSlotIndex >= 0)
                LocateLayoutSlot(item.LayoutSlotIndex);
            else if (item.Peer != null)
                TryAddPeer(item.Peer);
            else
                StatusText.Text = Loc.T("Net.NoPeerToAdd");
            return;
        }

        _ = ToggleDeviceProjectAsync(item);
    }
internal void DeviceSecondaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceInventoryItem item }) return;
        if (item.IsHistorical)
        {
            if (DeviceLedger.Current.Forget(item.Id))
            {
                StatusText.Text = string.Format(Loc.T("Net.LedgerDeleted"), item.Name);
                RefreshDiscovery();
            }
            return;
        }

        if (item.HasLocalChannel && item.LayoutSlotIndex >= 0 && !item.IsLocalMachine)
        {
            var slot = _slots.ElementAtOrDefault(item.LayoutSlotIndex);
            if (slot != null) TryRemoveSlot(slot);
            return;
        }

        if (!item.HasLocalChannel)
            PromptUnbindDevice(item);
    }

    /// <summary>设备管理：选目标电脑投影 / 停止投影（不绑布局）。</summary>
    private async Task ToggleDeviceProjectAsync(DeviceInventoryItem item)
    {
        var remote = (item.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(remote)) return;

        if (item.IsProjecting || IsDeviceProjectingPeer(remote))
        {
            try
            {
                await _host.ScreenExtend.RequestPeerEndHostAsync(remote).ConfigureAwait(true);
                // 只停这一路，勿 StopAsync 拆掉其它同时接收的投影
                await _host.ScreenExtend.StopSessionAsync(remote, "device-mgmt-stop").ConfigureAwait(true);
            }
            catch { /* ignore */ }
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            RefreshDiscovery();
            StatusText.Text = string.Format(Loc.T("Remote.ProjectStopped"), remote);
            return;
        }

        // 本机已在中继：禁止再开一路，且勿清掉上游「投影中」停止按钮
        if (_host.ScreenExtend.IsRelaying)
        {
            StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), "本机正在中继投影，请先结束");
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
            StatusText.Text = "无可达接收端";
            return;
        }

        var choice = RemoteBindDialog.ShowChoice(
            this, remote, targets, LocalPeerIdentity.MachineName, _host.Settings, BuildTargets);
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
            StatusText.Text = "所选接收端当前不可达";
            return;
        }
        var relayPeer = route.Kind == ProjectionRouteKind.ViaOperatorRelay
            ? (route.RelayPeer ?? LocalPeerIdentity.MachineName)
            : null;

        try
        {
            StatusText.Text = Loc.T("Remote.Projecting") + " · " + remote;
            await _host.Connections.EnsureAdHocPeerAsync(remote).ConfigureAwait(true);
            var st = _host.Connections.GetPeerStatus(remote);
            // 直连失败时仍可走 RequestPeerBecomeHost 内经中继节点代发（服务/代注册设备）
            if (!st.AnyAlive && !st.Bidirectional
                && string.IsNullOrWhiteSpace(_host.Connections.FindRelayNodeForServicePeer(remote)))
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                StatusText.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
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
                StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                RefreshDiscovery();
                return;
            }

            _deviceMgmtProjectRemotes.Add(remote);
            RefreshDiscovery();
            StatusText.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), "操作超时或已取消");
            RefreshDiscovery();
        }
        catch (Exception ex)
        {
            await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), ex.Message);
            RefreshDiscovery();
        }
    }

    private void PromptUnbindDevice(DeviceInventoryItem item)
    {
        var confirm = ConfirmDialog.Show(this,
            Loc.T("Net.BindTitle"),
            string.Format(Loc.T("Net.UnbindConfirm"), item.Name),
            Loc.T("Dlg.Ok"),
            secondaryText: null);
        if (confirm != UiConfirmChoice.Primary) return;

        RemoteBindingHelper.Unbind(_host.Settings, item);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        SyncRemoteBindingsToPeers("远程投影关联已同步到布局内电脑");
        StatusText.Text = string.Format(Loc.T("Net.UnbindDone"), item.Name);
    }

    private void LocateLayoutSlot(int index)
    {
        ShowPage(0);
        if (index < 0 || index >= _slots.Count) return;
        SelectSlot(_slots[index]);
        StatusText.Text = string.Format(Loc.T("Net.LocatedSlot"), _slots[index].PositionLabel);
    }
internal void AddMachine_Click(object sender, RoutedEventArgs e)
    {
        var unused = UnusedDiscoveredPeers();
        if (unused.Count == 0)
        {
            ShowPage(2);
            ShowNetworkSubPage("devices");
            RefreshDiscovery();
            StatusText.Text = "暂无新发现的电脑，请先刷新发现或确认对端已启动";
            return;
        }

        var menu = new System.Windows.Controls.ContextMenu();
        if (TryFindResource("ToolCardContextMenu") is Style menuStyle)
            menu.Style = menuStyle;
        if (TryFindResource("ToolCardMenuItem") is Style itemStyle)
            menu.ItemContainerStyle = itemStyle;

        foreach (var peer in unused)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = string.IsNullOrEmpty(peer.Ip) ? peer.MachineName : $"{peer.MachineName}  ({peer.Ip})",
                Tag = peer
            };
            item.Click += (_, _) =>
            {
                if (item.Tag is DiscoveredPeer p) TryAddPeer(p);
            };
            menu.Items.Add(item);
        }

        if (sender is FrameworkElement placementTarget)
        {
            menu.PlacementTarget = placementTarget;
            menu.Placement = PlacementMode.Bottom;
            menu.VerticalOffset = 2;
            placementTarget.ContextMenu = menu;
        }

        menu.IsOpen = true;
    }
    private FlowDocument BuildHelpDocument()
    {
        var muted = TryFindResource("Muted") as Media.Brush ?? Media.Brushes.Gray;
        var text = TryFindResource("Text") as Media.Brush ?? Media.Brushes.Black;
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new Media.FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 13,
            LineHeight = 22,
            Foreground = text
        };

        Paragraph DocTitle(string t) => new(new Run(t)
        {
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = text
        })
        { Margin = new Thickness(0, 0, 0, 10) };

        Paragraph Heading(string t) => new(new Run(t)
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = text
        })
        { Margin = new Thickness(0, 12, 0, 6) };

        Paragraph Para(string t) => new(new Run(t) { Foreground = muted })
        { Margin = new Thickness(0, 0, 0, 4) };

        List Numbered(params string[] items)
        {
            var list = new List { MarkerStyle = TextMarkerStyle.Decimal, Margin = new Thickness(8, 0, 0, 4) };
            foreach (var item in items)
                list.ListItems.Add(new ListItem(Para(item)));
            return list;
        }

        List Bullets(params string[] items)
        {
            var list = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(8, 0, 0, 4) };
            foreach (var item in items)
                list.ListItems.Add(new ListItem(Para(item)));
            return list;
        }

        doc.Blocks.Add(DocTitle(Loc.T("Help.Doc.Title")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.Intro")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Quick")));
        doc.Blocks.Add(Numbered(
            Loc.T("Help.Doc.Q1"), Loc.T("Help.Doc.Q2"), Loc.T("Help.Doc.Q3"),
            Loc.T("Help.Doc.Q4"), Loc.T("Help.Doc.Q5")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Clip")));
        doc.Blocks.Add(Bullets(
            Loc.T("Help.Doc.C1"), Loc.T("Help.Doc.C2"),
            Loc.T("Help.Doc.C3"), Loc.T("Help.Doc.C4"), Loc.T("Help.Doc.C5")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Opts")));
        doc.Blocks.Add(Bullets(
            Loc.T("Help.Doc.O1"), Loc.T("Help.Doc.O2"), Loc.T("Help.Doc.O3"),
            Loc.T("Help.Doc.O4"), Loc.T("Help.Doc.O5"), Loc.T("Help.Doc.O6"), Loc.T("Help.Doc.O7")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Hot")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.H1")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.H2")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Net")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.N1")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.N2")));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Update")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.U1")));
        doc.Blocks.Add(Para(GitHubUpdateService.ReleasesUrl));
        doc.Blocks.Add(Para(GitHubUpdateService.GiteeReleasesUrl));
        doc.Blocks.Add(Heading(Loc.T("Help.Doc.Diag")));
        doc.Blocks.Add(Para(Loc.T("Help.Doc.D1")));
        return doc;
    }

    /// <summary>诊断修复后刷新布局槽位与连接状态显示。</summary>
    public void ReloadAfterDiagnostics()
    {
        ApplyLayoutFromSettings();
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
    }

    private void RegisterToolUiBridge()
        => FlyScreen.Tools.Ui.ToolUiBootstrap.RegisterAll(this);

    private void RefreshToolsPage()
    {
        if (PageTools.ToolsList == null) return;
        ToolIconRegistry.EnsureFromLoadedAssemblies();
        ToolIconImageFactory.ClearCache();
        PageTools.ToolsList.ItemsSource = ToolCardRows.Build();
        Dispatcher.BeginInvoke(ApplyToolsWrapColumns, System.Windows.Threading.DispatcherPriority.Loaded);
        RefreshToolsShortcuts();
        RefreshToolsWorkspace();
    }

    private void RefreshToolsShortcuts()
    {
        if (PageTools.ToolsShortcutBar == null) return;
        PageTools.ToolsShortcutBar.Children.Clear();
        var rows = ToolCardRows.Build();
        var occupied = ToolService.Instance.Shortcuts.Occupied;
        var muted = TryFindResource("Muted") as System.Windows.Media.Brush
                    ?? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6B, 0x72, 0x80));
        var textBrush = TryFindResource("Text") as System.Windows.Media.Brush
                        ?? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x11, 0x18, 0x27));
        var line = TryFindResource("Line") as System.Windows.Media.Brush
                   ?? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE5, 0xE7, 0xEB));
        var subtle = TryFindResource("SubtleBg") as System.Windows.Media.Brush
                     ?? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF6));

        for (var i = 0; i < occupied.Count; i++)
        {
            var index = i;
            var id = occupied[i];
            var row = rows.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (row == null) continue;

            var slot = CreateToolsShortcutChrome(width: 64, allowDrop: true, tag: index);
            var iconBox = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = line,
                Background = subtle,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Child = CreateToolShortcutIcon(row.IconKey, size: 28)
            };
            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            stack.Children.Add(iconBox);
            stack.Children.Add(new TextBlock
            {
                Text = row.Name,
                FontSize = 11,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 64,
                Margin = new Thickness(0, 4, 0, 0)
            });
            slot.Child = stack;
            slot.MouseLeftButtonUp += async (_, _) =>
            {
                if (!row.IsInstalled) return;
                await HandleToolActionAsync(row, primary: true);
            };
            slot.MouseRightButtonUp += (_, e) =>
            {
                ToolService.Instance.Shortcuts.SetSlot(index, null);
                RefreshToolsShortcuts();
                e.Handled = true;
            };
            WireToolsShortcutDrop(slot, rows, replaceIndex: index);
            PageTools.ToolsShortcutBar.Children.Add(slot);
        }

        if (!ToolService.Instance.Shortcuts.IsFull)
        {
            var placeholder = CreateToolsShortcutChrome(width: 64, allowDrop: true, tag: -1);
            var dash = new System.Windows.Shapes.Rectangle
            {
                Width = 40,
                Height = 40,
                RadiusX = 8,
                RadiusY = 8,
                Stroke = muted,
                StrokeThickness = 1.5,
                StrokeDashArray = [3, 2],
                Fill = System.Windows.Media.Brushes.Transparent,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            stack.Children.Add(dash);
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T("Tool.Shortcut.DragHere"),
                FontSize = 11,
                Foreground = muted,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });
            placeholder.Child = stack;
            WireToolsShortcutDrop(placeholder, rows, replaceIndex: null);
            PageTools.ToolsShortcutBar.Children.Add(placeholder);
        }
    }

    private static Border CreateToolsShortcutChrome(double width, bool allowDrop, object? tag)
        => new()
        {
            Width = width,
            Margin = new Thickness(0, 0, 10, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            AllowDrop = allowDrop,
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = tag,
            VerticalAlignment = VerticalAlignment.Top
        };

    /// <summary>与工具卡片同一套 IconKey → 工具程序集贡献的位图。</summary>
    private static System.Windows.UIElement CreateToolShortcutIcon(string? iconKey, double size)
    {
        var src = ToolIconImageFactory.TryGet(iconKey);
        if (src != null)
        {
            return new System.Windows.Controls.Image
            {
                Source = src,
                Width = size,
                Height = size,
                Stretch = System.Windows.Media.Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var brush = Application.Current?.TryFindResource("Muted") as Media.Brush ?? Media.Brushes.Gray;
        var icon = WpfIcon.Create(FlyScreen.Ui.Icons.IconCodes.Placeholder, brush, size * 0.75);
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    private void WireToolsShortcutDrop(Border slot, IReadOnlyList<ToolCardRow> rows, int? replaceIndex)
    {
        slot.DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(System.Windows.DataFormats.StringFormat) || e.Data.GetDataPresent(typeof(string)))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        };
        slot.Drop += (_, e) =>
        {
            var toolId = e.Data.GetData(System.Windows.DataFormats.StringFormat) as string
                         ?? e.Data.GetData(typeof(string)) as string;
            if (string.IsNullOrWhiteSpace(toolId)) return;
            var hit = rows.FirstOrDefault(r =>
                string.Equals(r.Id, toolId, StringComparison.OrdinalIgnoreCase));
            if (hit == null || !hit.IsInstalled) return;
            if (replaceIndex is int idx)
                ToolService.Instance.Shortcuts.SetSlot(idx, toolId);
            else
                ToolService.Instance.Shortcuts.TryAppend(toolId);
            RefreshToolsShortcuts();
            e.Handled = true;
        };
    }
internal async void ToolsImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Tool.ImportTitle"),
            Filter = Loc.T("Tool.ImportFilter")
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var plan = ToolService.Instance.AnalyzeImport(dlg.FileName);
            if (!plan.Ok)
            {
                MessageBox.Show(this, plan.Message, Loc.T("Tool.ImportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var overwrite = true;
            if (plan.HasConflict)
            {
                var ask = ConfirmDialog.Show(
                    this,
                    Loc.T("Tool.ImportTitle"),
                    string.Format(Loc.T("Tool.ImportOverwrite"), plan.DisplayName),
                    primaryText: Loc.T("Tool.Overwrite"),
                    cancelText: Loc.T("Tool.Discard"));
                if (ask != UiConfirmChoice.Primary)
                {
                    StatusText.Text = Loc.T("Tool.ImportDiscarded");
                    return;
                }
            }

            var r = await ToolService.Instance.CommitImportAsync(plan, overwrite);
            StatusText.Text = r.Message;
            if (!r.Success)
                MessageBox.Show(this, r.Message, Loc.T("Tool.ImportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshToolsPage();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("Tool.ImportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private void ApplyLayoutFromSettings()
    {
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        _host.RepairLayoutSlotDisplayNames();

        SetLayoutSegIndex(s.TwoRow ? 1 : 0, apply: false);

        for (var i = 0; i < 4; i++)
        {
            var name = i < s.MachineSlots.Count ? s.MachineSlots[i] : "";
            name = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
            var slot = _slots[i];
            var isLocal = string.Equals(name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            // 该格身份键：同名两台靠它各自取状态与穿边目标
            var peerId = s.SlotPeerId(i);
            slot.Name = name;
            slot.DeviceId = isLocal ? "" : (peerId.Length > 0 ? peerId : name);
            slot.Enabled = !string.IsNullOrWhiteSpace(name);
            slot.IsLocal = isLocal;
            slot.ResolvedIp = "";
            if (isLocal)
            {
                slot.OutboundOk = true;
                slot.InboundOk = true;
                slot.StatusText = Loc.T("Slot.Local");
            }
            else
            {
                if (!string.IsNullOrEmpty(name))
                {
                    var st = _host.Connections.GetPeerStatus(slot.DeviceId);
                    slot.OutboundOk = st.Outbound;
                    slot.InboundOk = st.Inbound;
                    if (!string.IsNullOrEmpty(st.DiscoveredIp))
                        slot.ResolvedIp = st.DiscoveredIp;
                    else
                    {
                        var ip = _host.Connections.Discovery.FindIp(name);
                        if (ip != null) slot.ResolvedIp = ip;
                    }
                }
                else
                {
                    slot.OutboundOk = false;
                    slot.InboundOk = false;
                    slot.ResolvedIp = "";
                }

                slot.RefreshStatus();
            }
        }

        MachineSlot.SyncAddressHints(_slots);

        ApplyLayoutGrid();
        RefreshPositionLabels();
        RefreshSlotBoundRemotes();
        SyncSlotLocalFlags();
        RefreshDiscovery();
    }

    private void SyncSlotLocalFlags()
    {
        foreach (var slot in _slots)
        {
            slot.IsLocal = string.Equals(slot.Name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            if (slot.IsLocal) slot.RefreshStatus();
        }

        MachineSlot.SyncLocalLayoutIndices(_slots);
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => Hide();

    /// <summary>二次启动时激活已有窗口（含托盘隐藏状态）。</summary>
    public void BringToFront()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                if (Native.NativeMethods.IsIconic(hwnd))
                    Native.NativeMethods.ShowWindow(hwnd, Native.NativeMethods.SW_RESTORE);
                Native.NativeMethods.SetForegroundWindow(hwnd);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => ExitApp();

    private async void ExitApp()
    {
        try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
        DisposeTray();
        // DisposeAsync 内会 StopProjection 并等待 /internal，避免扩展拓扑残留
        try { await _host.DisposeAsync(); }
        catch { /* ignore */ }
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>自动更新：释放托盘后退出，供外部脚本覆盖单文件 exe 并重启。</summary>
    public void ExitForUpdate()
    {
        try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
        try { DisposeTray(); } catch { /* ignore */ }
        // 同步等拓扑收拢，避免更新重启后仍卡在扩展屏
        try { _host.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { /* ignore */ }
        Environment.Exit(0);
    }

    private void DisposeTray()
    {
        try { _trayAfterLogonRetry?.Stop(); } catch { /* ignore */ }
        _trayAfterLogonRetry = null;

        try { _desktopTray?.Dispose(); } catch { /* ignore */ }
        _desktopTray = null;

        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }

        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    private static System.Drawing.Icon? LoadAppIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(AppIconUri);
            if (info?.Stream == null) return null;
            // 托盘优先取 16/32 清晰尺寸；NotifyIcon 需要独立副本
            using var stream = info.Stream;
            var size = System.Windows.Forms.SystemInformation.SmallIconSize;
            var wh = Math.Clamp(Math.Max(size.Width, size.Height), 16, 32);
            using var temp = new System.Drawing.Icon(stream, wh, wh);
            return (System.Drawing.Icon)temp.Clone();
        }
        catch
        {
            return null;
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
    private void LoadUiFromSettings()
    {
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        _host.RepairLayoutSlotDisplayNames();
        SetSecurityKey(s.SecurityKey);
        SetLayoutSegIndex(s.TwoRow ? 1 : 0, apply: false);
        PageOptions.WrapMouseCheck.IsChecked = s.WrapMouse;
        PageOptions.ShareClipboardCheck.IsChecked = s.ShareClipboard;
        PageOptions.TransferFileCheck.IsChecked = s.TransferFile;
        PageOptions.HideMouseCheck.IsChecked = s.HideMouseAtEdge;
        PageOptions.DrawCursorCheck.IsChecked = s.DrawMouseCursor;
        PageOptions.SameSubnetCheck.IsChecked = s.SameSubnetOnly;
        PageOptions.ShowStatusCheck.IsChecked = s.ShowStatusMessages;
        PageOptions.BlockSaverCheck.IsChecked = s.BlockScreenSaver;
        PageOptions.ReleaseAllIdleCheck.IsChecked = s.ReleaseWhenAllIdle;
        RefreshIdleActiveCombo(s.IdleActiveSeconds);
        PageOptions.MoveRelCheck.IsChecked = s.MoveMouseRelatively;
        PageOptions.BlockCornerCheck.IsChecked = s.BlockMouseAtCorners;
        PageOptions.EasyMouseCheck.IsChecked = s.EasyMouse;
        LoadEdgeCrossModeUi(s.EdgeCrossMode);
        RefreshGameModeUi(s.GameMode);
        // 以计划任务实际状态为准；禁止 settings OR 强制重建（否则取消失败后下次启动又写回开启）
        var autoStart = AutoStartHelper.IsEnabled();
        PageOptions.AutoStartCheck.IsChecked = autoStart;
        if (s.AutoStart != autoStart)
        {
            s.AutoStart = autoStart;
            s.Save();
        }

        PageNetwork.TcpPortBox.Text = s.TcpPort.ToString();
        PageNetwork.UdpPortBox.Text = s.UdpPort.ToString();
        if (PageNetwork.BrowserPortBox != null)
            PageNetwork.BrowserPortBox.Text = FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(s).ToString();
        if (ConnectionEndpointStore.EnsureFromBindings(s) > 0)
            s.Save();
        ReloadEndpointListFromSettings();
        PageSettings.HotF.IsChecked = s.SwitchHotkeyMode == 0;
        PageSettings.HotNum.IsChecked = s.SwitchHotkeyMode == 1;
        PageSettings.HotOff.IsChecked = s.SwitchHotkeyMode == 2;
        PageSettings.HkSettings.Text = s.HotkeySettings;
        PageSettings.HkReconnect.Text = s.HotkeyReconnect;
        PageSettings.HkExit.Text = s.HotkeyExit;
        PageSettings.HkLock.Text = s.HotkeyLock;

        PageSettings.LanguageCombo.ItemsSource = Loc.Languages;
        var lang = Loc.Languages.FirstOrDefault(l =>
                       string.Equals(l.Code, s.UiLanguage, StringComparison.OrdinalIgnoreCase))
                   ?? Loc.Languages[0];
        PageSettings.LanguageCombo.SelectedItem = lang;
        Loc.SetCulture(lang.Code);

        BindThemeCombo(s.UiTheme);
        PageSettings.ThemeCombo.SelectionChanged -= ThemeCombo_SelectionChanged;
        PageSettings.ThemeCombo.SelectionChanged += ThemeCombo_SelectionChanged;
        UiWallpaperStore.ApplyThemePolicy(
            s,
            ThemeService.SupportsWallpaper(s.UiTheme),
            switchedOntoWallpaperTheme: false);
        ThemeService.Apply(s.UiTheme, this, s.UiWallpaperPath);
        RefreshWallpaperUi();

        ApplyLocalizedUi();

        _slots.Clear();
        for (var i = 0; i < 4; i++)
        {
            var name = i < s.MachineSlots.Count ? s.MachineSlots[i] : "";
            var isLocal = string.Equals(name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            _slots.Add(new MachineSlot
            {
                Index = i,
                Name = string.IsNullOrWhiteSpace(name) ? "" : name,
                Enabled = !string.IsNullOrWhiteSpace(name),
                IsLocal = isLocal,
                StatusText = isLocal
                    ? Loc.T("Slot.Local")
                    : (string.IsNullOrWhiteSpace(name) ? Loc.T("Slot.Disconnected") : Loc.T("Slot.RetryConnect"))
            });
        }

        PageSecurity.SecurityKeyBox.IsRevealed = false;
        ApplyLayoutGrid();
        RefreshPositionLabels();
        RefreshSlotBoundRemotes();
        var local = _slots.FirstOrDefault(s => s.IsLocal) ?? _slots.FirstOrDefault();
        if (local != null) SelectSlot(local);
        ShowPage(0);

        // 取差异基线：此后控件（含连接配置各行）对设置对象的任何改动都能在「应用」时被检出
        _settingsBaseline = SettingsSnapshot.Capture(s);
    }

    private void RefreshSlotBoundRemotes()
        => RemoteBindingHelper.ApplyToSlots(_slots, _host.Settings);

    private void RemoteShadowMenu_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe) return;
        var slot = ResolveMachineSlot(fe);
        if (slot == null || !slot.HasActiveRemote) return;
        OpenRemoteShadowMenu(fe, slot);
    }

    private void RemoteShadowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var slot = ResolveMachineSlot(fe);
        if (slot == null || !slot.HasActiveRemote) return;
        OpenRemoteShadowMenu(fe, slot);
        e.Handled = true;
    }

    private void SlotRetryConnect_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => e.Handled = true; // 仅拦截该按钮区域，避免拖拽/选中整卡；不触发全局刷新

    private void SlotRetryConnect_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is FrameworkElement fe)
            fe.ToolTip = Loc.T("Slot.RetryConnectTip");
    }

    private void SlotRetryConnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var slot = ResolveMachineSlot(fe);
        if (slot == null || !slot.ShowRetryConnect) return;
        _ = RetrySlotConnectAsync(slot);
        e.Handled = true;
    }

    /// <summary>仅重试该布局槽位对端，不影响其它设备的自动连接与「刷新连接」。</summary>
    private async Task RetrySlotConnectAsync(MachineSlot slot)
    {
        var name = slot.Name?.Trim() ?? "";
        if (string.IsNullOrEmpty(name)) return;
        StatusText.Text = string.Format(Loc.T("Status.RetryingPeer"), name);
        try
        {
            await _host.Connections.RetryOutboundAsync(name).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Loc.T("Status.RetryPeerFail"), name, ex.Message);
        }
    }

    private static MachineSlot? ResolveMachineSlot(FrameworkElement fe)
    {
        if (fe.Tag is MachineSlot tagged) return tagged;
        if (fe.DataContext is MachineSlot ctx) return ctx;
        for (DependencyObject? p = fe; p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is FrameworkElement { DataContext: MachineSlot s })
                return s;
            if (p is FrameworkElement { Tag: MachineSlot t })
                return t;
        }

        return null;
    }

    private void OpenRemoteShadowMenu(FrameworkElement placementTarget, MachineSlot slot)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        if (TryFindResource("ToolCardContextMenu") is Style menuStyle)
            menu.Style = menuStyle;
        if (TryFindResource("ToolCardMenuItem") is Style itemStyle)
            menu.ItemContainerStyle = itemStyle;

        menu.PlacementTarget = placementTarget;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.VerticalOffset = 2;
        placementTarget.ContextMenu = menu;

        if (slot.CanSwitchRemote)
        {
            var switchItem = new System.Windows.Controls.MenuItem { Header = Loc.T("Remote.Switch") };
            switchItem.Click += (_, _) => PromptSwitchRemote(slot);
            menu.Items.Add(switchItem);
        }

        var rebindItem = new System.Windows.Controls.MenuItem { Header = Loc.T("Remote.Rebind") };
        rebindItem.Click += (_, _) => PromptRebindRemote(slot);
        menu.Items.Add(rebindItem);

        var projecting = slot.ActiveRemoteIsProjecting;
        var projectItem = new System.Windows.Controls.MenuItem
        {
            Header = projecting ? Loc.T("Remote.StopProject") : Loc.T("Remote.Project")
        };
        projectItem.Click += async (_, _) =>
        {
            if (projecting) await StopRemoteProjectAsync(slot);
            else await StartRemoteProjectAsync(slot);
        };
        menu.Items.Add(projectItem);

        menu.IsOpen = true;
    }

    private void PromptSwitchRemote(MachineSlot slot)
    {
        if (slot.ActiveRemoteIsProjecting)
        {
            StatusText.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        var pool = RemoteBindingHelper.ListPool(_host.Settings, slot.Name);
        if (pool.Count <= 1) return;

        var menu = new System.Windows.Controls.ContextMenu();
        if (TryFindResource("ToolCardContextMenu") is Style menuStyle)
            menu.Style = menuStyle;
        if (TryFindResource("ToolCardMenuItem") is Style itemStyle)
            menu.ItemContainerStyle = itemStyle;

        foreach (var b in pool)
        {
            var mode = b.Mode == RemoteBinding.ModeP2P ? "P2P" : "中转";
            var mark = string.Equals(b.RemoteId, slot.ActiveRemoteId, StringComparison.OrdinalIgnoreCase) ? "● " : "○ ";
            var rtt = b.RttMs is int ms ? $" {ms}ms" : "";
            var item = new System.Windows.Controls.MenuItem
            {
                Header = $"{mark}{b.RemoteName}  [{mode}]{rtt}",
                Tag = b.RemoteId
            };
            item.Click += (_, _) =>
            {
                if (item.Tag is not string id) return;
                if (!RemoteBindingHelper.SetActive(_host.Settings, slot.Name, id))
                {
                    StatusText.Text = Loc.T("Remote.SwitchNeedStop");
                    return;
                }

                _host.Settings.Save();
                RefreshSlotBoundRemotes();
                SyncRemoteBindingsToPeers();
                StatusText.Text = string.Format(Loc.T("Remote.Switched"), b.RemoteName);
            };
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private async void PromptRebindRemote(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(_host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(_host.Settings, slot.Name);
        if (binding == null) return;

        if (binding.State == RemoteBinding.StateProjecting)
            await StopRemoteProjectAsync(slot);

        var targets = RemoteBindingHelper.ListLayoutTargets(_slots);
        if (targets.Count == 0)
        {
            StatusText.Text = Loc.T("Net.BindNoLayout");
            return;
        }

        var selected = RemoteBindDialog.Show(this, binding.RemoteName, targets, binding.BoundLocalDeviceId);
        if (string.IsNullOrWhiteSpace(selected)) return;
        if (string.Equals(selected, binding.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))
            return;

        RemoteBindingHelper.Rebind(_host.Settings, binding, selected);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        SyncRemoteBindingsToPeers("远程投影关联已同步到布局内电脑");
        var pos = targets.FirstOrDefault(t =>
            string.Equals(t.DeviceId, selected, StringComparison.OrdinalIgnoreCase)).Label;
        if (string.IsNullOrEmpty(pos)) pos = selected;
        StatusText.Text = string.Format(Loc.T("Remote.Rebound"), binding.RemoteName, pos);
    }

    private async Task StartRemoteProjectAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(_host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(_host.Settings, slot.Name);
        if (binding == null) return;

        await _host.Connections.RefreshConfiguredPeersAsync();
        var remote = binding.RemoteName.Trim();
        var st = _host.Connections.GetPeerStatus(remote);
        if (!st.AnyAlive && !st.Bidirectional)
        {
            StatusText.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
            return;
        }

        // 投影到本机槽位时统一用握手本机名，避免 Offer/首帧等待对不上
        var sink = binding.BoundLocalDeviceId.Trim();
        var localSlot = _slots.FirstOrDefault(s =>
            string.Equals(s.Name, sink, StringComparison.OrdinalIgnoreCase));
        if (localSlot?.IsLocal == true
            || string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            sink = LocalPeerIdentity.MachineName;
        try
        {
            // 请远程作为 Host，把画面推到绑定电脑（本机=绑定端时打开 Sink 播放器）
            var remembered = RemoteProjectChoice.FromSettings(_host.Settings, sink);
            var (ok, err) = await _host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                sink,
                preferredWidth: remembered.Width,
                preferredHeight: remembered.Height,
                fps: remembered.Fps,
                remoteControl: true,
                jpegQuality: remembered.JpegQuality);
            if (!ok)
            {
                StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                return;
            }

            RemoteBindingHelper.SetProjecting(_host.Settings, binding, true);
            _host.Settings.Save();
            RefreshSlotBoundRemotes();
            SyncRemoteBindingsToPeers();
            StatusText.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), "操作超时或已取消");
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), ex.Message);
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
                await _host.StopProjectionAsync();
            else
                await _host.ScreenExtend.RequestPeerEndHostAsync(remote, sink);
        }
        catch
        {
            // ignore stop errors; still clear projecting state
        }

        RemoteBindingHelper.SetProjecting(_host.Settings, binding, false);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        SyncRemoteBindingsToPeers();
        StatusText.Text = string.Format(Loc.T("Remote.ProjectStopped"), binding.RemoteName);
    }

    /// <summary>布局模式当前项（0=1×4，1=2×2）；按钮组无 SelectedIndex，由外观态体现。</summary>
    private int _layoutSegIndex = 1;
internal void LayoutSegOne_Click(object sender, RoutedEventArgs e) => SetLayoutSegIndex(0);
internal void LayoutSegTwo_Click(object sender, RoutedEventArgs e) => SetLayoutSegIndex(1);

    private void SetLayoutSegIndex(int index, bool apply = true)
    {
        _layoutSegIndex = index;
        if (PageBasic.LayoutSegOneBtn != null)
            PageBasic.LayoutSegOneBtn.Appearance = index == 0 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        if (PageBasic.LayoutSegTwoBtn != null)
            PageBasic.LayoutSegTwoBtn.Appearance = index == 1 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        if (apply)
            ApplyLayoutGrid();
    }

    private void ApplyLayoutGrid()
    {
        if (PageBasic.MachineMatrix == null) return;
        var twoRow = _layoutSegIndex == 1;

        // 只改现有 UniformGrid 行列，避免重建 ItemsPanel 导致卡片/图标丢失
        PageBasic.MachineMatrix.ApplyTemplate();
        PageBasic.MachineMatrix.UpdateLayout();
        var grid = FindVisualChild<UniformGrid>(PageBasic.MachineMatrix);
        if (grid != null)
        {
            grid.Rows = twoRow ? 2 : 1;
            grid.Columns = twoRow ? 2 : 4;
        }

        RefreshPositionLabels();
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) return typed;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }

        return null;
    }

    private void RefreshPositionLabels()
    {
        var twoRow = _layoutSegIndex == 1;
        for (var i = 0; i < _slots.Count; i++)
        {
            _slots[i].Index = i;
            _slots[i].SetLayoutHint(twoRow);
        }

        MachineSlot.SyncLocalLayoutIndices(_slots);
    }
    private void ApplyLocalizedUi()
    {
        // DataTemplate 内文案（StringBox 可通知绑定刷新）
        SetStr("Str.DeleteTip", Loc.T("Tip.DeleteTransfer"));
        SetStr("Str.Add", Loc.T("Btn.Add"));

        BuildNavItems();
        PageHelp.HelpDocBtn.Content = Loc.T("Help.ShowDoc");
        RefreshHelpToolbarLabels();
        RefreshAboutPage();
        RefreshHelpBreadcrumb();
        RefreshSettingsBreadcrumb();
        if (PageHelp.Visibility == Visibility.Visible)
            PageHelp.ShowHelpSubPage(_helpSubPage);
        if (PageSettings.Visibility == Visibility.Visible)
            PageSettings.ShowSettingsSubPage(_settingsSubPage);
        ApplyBtn.Content = Loc.T("Btn.Apply");
        HideTrayBtn.Content = Loc.T("Btn.HideTray");
        ExitBtn.Content = Loc.T("Btn.Exit");
        ApplyTrayLocalized();
        Title = Loc.T("App.Name");

        PageTools.ToolsTitleText.Text = Loc.T("Tool.Title");
        PageTools.ToolsHintText.Text = Loc.T("Tool.Hint");
        if (PageTools.ToolsImportBtn != null)
            PageTools.ToolsImportBtn.Content = Loc.T("Tool.Import");
        ShellNav.SearchPlaceholder = Loc.T("Search.Placeholder");
        RefreshToolsPage();
        PageLog.LogTitleText.Text = Loc.T("Log.Title");
        RefreshLogHint();
        PageLog.LogDownloadItem.Header = Loc.T("Log.Download");
        PageLog.LogCopyItem.Header = Loc.T("Log.Copy");
        PageLog.LogClearItem.Header = Loc.T("Log.Clear");
        PageLog.LogPrevItem.Header = Loc.T("Log.Prev");
        PageLog.LogNextItem.Header = Loc.T("Log.Next");
        PageLog.LogLatestItem.Header = Loc.T("Log.Latest");
        PageLog.LogDateItem.Header = Loc.T("Log.Date");
        PageLog.LogCopyItem.ToolTip = Loc.T("Log.SelectTip");
        EnsureLogLevelFilterItems();
        PagePrograms.ProgTitleText.Text = Loc.T("Prog.Title");
        PagePrograms.ProgHintText.Text = Loc.T("Prog.Hint");
        PagePrograms.ProgAddItem.Header = Loc.T("Prog.Add");
        PagePrograms.ProgDeleteItem.Header = Loc.T("Prog.Delete");
        PagePrograms.ProgStartItem.Header = Loc.T("Prog.Start");
        PagePrograms.ProgStopItem.Header = Loc.T("Prog.Stop");
        SetStr("Str.ProgActStart", Loc.T("Prog.ActStart"));
        SetStr("Str.ProgActStop", Loc.T("Prog.ActStop"));
        SetStr("Str.ProgActEdit", Loc.T("Prog.ActEdit"));
        SetStr("Str.ProgActDelete", Loc.T("Prog.ActDelete"));
        SetStr("Str.ProgActLog", Loc.T("Prog.ActLog"));
        SetStr("Str.ProgActShare", Loc.T("Prog.ActShare"));
        SetStr("Str.ProgActSettings", Loc.T("Prog.ActSettings"));
        PagePrograms.ProgColName.Header = Loc.T("Prog.ColName");
        PagePrograms.ProgColLang.Header = Loc.T("Prog.ColLang");
        PagePrograms.ProgColSize.Header = Loc.T("Prog.ColSize");
        PagePrograms.ProgColStatus.Header = Loc.T("Prog.ColStatus");
        PagePrograms.ProgColActions.Header = Loc.T("Prog.ColActions");

        PageSecurity.SecurityTitleText.Text = Loc.T("Sec.Title");
        PageSecurity.SecurityKeyBox.ShowPasswordTip = Loc.T("Sec.ShowPassword");
        PageSecurity.SecurityKeyBox.HidePasswordTip = Loc.T("Sec.HidePassword");
        PageSecurity.NewKeyBtn.Content = Loc.T("Sec.NewKey");
        if (PageSecurity.SyncKeyBtn != null) PageSecurity.SyncKeyBtn.Content = Loc.T("Sec.SyncKey");
        if (PageSecurity.CopyKeyBtn != null) PageSecurity.CopyKeyBtn.Content = Loc.T("Sec.CopyKey");
        if (PageSecurity.SecuritySyncHintText != null) PageSecurity.SecuritySyncHintText.Text = Loc.T("Sec.SyncHint");
        PageSecurity.SecurityHintText.Text = Loc.T("Sec.Hint");
        if (PageSecurity.SecuritySyncHintText != null) PageSecurity.SecuritySyncHintText.Text = Loc.T("Sec.SyncHint");
        PageBasic.LayoutTitleText.Text = Loc.T("Layout.Title");
        PageBasic.LayoutHintText.Text = Loc.T("Layout.Hint");
        PageBasic.AddMachineBtn.Header = Loc.T("Layout.Add");
        PageBasic.RemoveMachineBtn.Header = Loc.T("Layout.Remove");
        PageBasic.ReconnectBtn.Header = Loc.T("Layout.Reconnect");

        PageNetwork.NicTitleText.Text = Loc.T("Net.NicTitle");
        if (PageNetwork.NicHintText != null) PageNetwork.NicHintText.Text = Loc.T("Net.NicHint");
        PageNetwork.RefreshNicsBtn.ToolTip = Loc.T("Net.RefreshNics");
        PageNetwork.TcpPortLabel.Text = Loc.T("Net.TcpPortShort");
        PageNetwork.UdpPortLabel.Text = Loc.T("Net.UdpPortShort");
        if (PageNetwork.BrowserPortLabel != null)
            PageNetwork.BrowserPortLabel.Text = Loc.T("Net.BrowserPortShort");
        if (PageNetwork.ConnConfigTitleText != null) PageNetwork.ConnConfigTitleText.Text = Loc.T("Net.ConnConfigTitle");
        if (PageNetwork.ConnConfigHintText != null) PageNetwork.ConnConfigHintText.Text = Loc.T("Net.ConnConfigHint");
        if (PageNetwork.ConnColType != null) PageNetwork.ConnColType.Text = Loc.T("Net.Col.Type");
        if (PageNetwork.ConnColAddr != null) PageNetwork.ConnColAddr.Text = Loc.T("Net.Col.Address");
        if (PageNetwork.ConnColOp != null) PageNetwork.ConnColOp.Text = Loc.T("Net.Col.Action");
        if (PageNetwork.ConnRelayNodeText != null) PageNetwork.ConnRelayNodeText.Text = Loc.T("Net.RelayNode");
        if (PageNetwork.AddEndpointBtn != null) PageNetwork.AddEndpointBtn.ToolTip = Loc.T("Net.AddEndpoint");
        ApplyDevicePageChrome();
        PageNetwork.RefreshDiscoveryBtn.ToolTip = Loc.T("Net.RefreshDiscovery");
        PageNetwork.RefreshDiscoveryBtn.Content = Loc.T("Net.RefreshDiscovery");
        if (PageNetwork.DevFilterAll != null) PageNetwork.DevFilterAll.Content = Loc.T("Net.Filter.All");
        if (PageNetwork.DevFilterLocal != null) PageNetwork.DevFilterLocal.Content = Loc.T("Net.Filter.Local");
        if (PageNetwork.DevFilterRemote != null) PageNetwork.DevFilterRemote.Content = Loc.T("Net.Filter.Remote");
        if (PageNetwork.DevFilterService != null) PageNetwork.DevFilterService.Content = Loc.T("Net.Filter.Service");
        if (PageNetwork.DevColName != null) PageNetwork.DevColName.Text = Loc.T("Net.Col.DeviceName");
        if (PageNetwork.DevColKind != null) PageNetwork.DevColKind.Text = Loc.T("Net.Col.Kind");
        if (PageNetwork.DevColAddr != null) PageNetwork.DevColAddr.Text = Loc.T("Net.Col.Address");
        if (PageNetwork.DevColStatus != null) PageNetwork.DevColStatus.Text = Loc.T("Net.Col.Status");
        if (PageNetwork.DevColOp != null) PageNetwork.DevColOp.Text = Loc.T("Net.Col.Action");
        PageNetwork.SyncDeviceListColumns();
        RefreshNetworkBreadcrumb();

        PageTransfer.XferTitleText.Text = Loc.T("Xfer.Title");
        PageTransfer.XferHintText.Text = Loc.T("Xfer.Hint");
        PageTransfer.DirectTransferBtn.Header = Loc.T("Xfer.Direct");
        PageTransfer.DirectTransferBtn.ToolTip = Loc.T("Tip.DirectTransfer");
        PageTransfer.OpenInboxBtn.Header = Loc.T("Xfer.OpenInbox");
        PageTransfer.ReceiveClipboardBtn.Header = Loc.T("Xfer.ReceiveClipboard");
        PageTransfer.ClearTransfersBtn.Header = Loc.T("Xfer.ClearDone");
        PageTransfer.ClearTransfersBtn.ToolTip = Loc.T("Tip.ClearTransfers");
        PageTransfer.ColDir.Header = Loc.T("Xfer.Col.Dir");
        PageTransfer.ColName.Header = Loc.T("Xfer.Col.Name");
        PageTransfer.ColPeer.Header = Loc.T("Xfer.Col.Peer");
        PageTransfer.ColSize.Header = Loc.T("Xfer.Col.Size");
        PageTransfer.ColStatus.Header = Loc.T("Xfer.Col.Status");

        PageOptions.FeatTitleText.Text = Loc.T("Feat.Title");
        PageOptions.BehTitleText.Text = Loc.T("Beh.Title");
        PageSettings.BasicTitleText.Text = Loc.T("Basic.Title");
        PageSettings.EnableIpv6Check.Content = Loc.T("Basic.EnableIpv6");
        PageSettings.EnableIpv6Check.ToolTip = Loc.T("Basic.EnableIpv6Tip");
        PageSettings.HotTitleText.Text = Loc.T("Hot.Title");
        PageSettings.HotSwitchText.Text = Loc.T("Hot.Switch");
        PageSettings.HotF.Content = Loc.T("Hot.F14");
        PageSettings.HotNum.Content = Loc.T("Hot.Num");
        PageSettings.HotOff.Content = Loc.T("Hot.Off");
        PageSettings.HotSettingsLabel.Text = Loc.T("Hot.Settings");
        PageSettings.HotReconnectLabel.Text = Loc.T("Hot.Reconnect");
        PageSettings.HotExitLabel.Text = Loc.T("Hot.Exit");
        PageSettings.HotLockLabel.Text = Loc.T("Hot.Lock");

        PageSettings.SysTitleText.Text = Loc.T("Sys.Title");
        PageSettings.SysStyleLabel.Text = Loc.T("Sys.Style");
        PageSettings.SysLangLabel.Text = Loc.T("Sys.Language");
        PageSettings.SysWallpaperLabel.Text = Loc.T("Sys.Wallpaper");
        PageSettings.SysStyleLabel.ToolTip = Loc.T("Sys.StyleTip");
        PageSettings.SysLangLabel.ToolTip = Loc.T("Sys.LangTip");
        PageSettings.SysWallpaperLabel.ToolTip = Loc.T("Sys.WallpaperTip");
        PageSettings.ThemeCombo.ToolTip = Loc.T("Sys.StyleTip");
        PageSettings.LanguageCombo.ToolTip = Loc.T("Sys.LangTip");
        PageSettings.WallpaperPickBtn.Content = Loc.T("Sys.WallpaperPick");
        PageSettings.WallpaperClearBtn.Content = Loc.T("Sys.WallpaperClear");
        PageSettings.WallpaperPickBtn.ToolTip = Loc.T("Sys.WallpaperTip");
        PageSettings.WallpaperClearBtn.ToolTip = Loc.T("Sys.WallpaperTip");
        RefreshThemeComboLabels();
        RefreshWallpaperUi();

        SetOpt(PageOptions.WrapMouseCheck, "Opt.WrapMouse", "Tip.WrapMouse");
        SetOpt(PageOptions.ShareClipboardCheck, "Opt.ShareClipboard", "Tip.ShareClipboard");
        SetOpt(PageOptions.TransferFileCheck, "Opt.TransferFile", "Tip.TransferFile");
        SetOpt(PageOptions.HideMouseCheck, "Opt.HideMouse", "Tip.HideMouse");
        SetOpt(PageOptions.DrawCursorCheck, "Opt.DrawCursor", "Tip.DrawCursor");
        SetOpt(PageOptions.SameSubnetCheck, "Opt.SameSubnet", "Tip.SameSubnet");
        SetOpt(PageOptions.ShowStatusCheck, "Opt.ShowStatus", "Tip.ShowStatus");
        SetOpt(PageOptions.AutoStartCheck, "Opt.AutoStart", "Tip.AutoStart");
        SetOpt(PageOptions.BlockSaverCheck, "Opt.BlockSaver", "Tip.BlockSaver");
        SetOpt(PageOptions.ReleaseAllIdleCheck, "Opt.ReleaseAllIdle", "Tip.ReleaseAllIdle");
        PageOptions.IdleActiveLabel.Text = Loc.T("Opt.IdleActive");
        PageOptions.IdleActiveLabel.ToolTip = Loc.T("Tip.IdleActive");
        PageOptions.IdleActiveCombo.ToolTip = Loc.T("Tip.IdleActive");
        PageOptions.IdleActiveUnitLabel.Text = Loc.T("Opt.IdleActive.Unit");
        RefreshIdleActiveCombo(_host.Settings.IdleActiveSeconds);
        SetOpt(PageOptions.MoveRelCheck, "Opt.MoveRel", "Tip.MoveRel");
        SetOpt(PageOptions.BlockCornerCheck, "Opt.BlockCorner", "Tip.BlockCorner");
        SetOpt(PageOptions.EasyMouseCheck, "Opt.EasyMouse", "Tip.EasyMouse");
        if (PageHelp.HelpResetServiceBtn != null)
        {
            PageHelp.HelpResetServiceBtn.Content = Loc.T("Help.ResetService");
            PageHelp.HelpResetServiceBtn.ToolTip = Loc.T("Help.ResetService.Tip");
        }

        PageOptions.EdgeCrossTitleText.Text = Loc.T("Opt.EdgeCrossMode");
        PageOptions.EdgeCrossBarrierRadio.Content = Loc.T("Opt.EdgeCross.BarrierFree");
        PageOptions.EdgeCrossDoubleRadio.Content = Loc.T("Opt.EdgeCross.DoubleTap");
        PageOptions.EdgeCrossSpeedRadio.Content = Loc.T("Opt.EdgeCross.SpeedBurst");
        PageOptions.EdgeCrossHotkeyRadio.Content = Loc.T("Opt.EdgeCross.HotkeyOnly");
        RefreshEdgeCrossTip();
        PageOptions.GameModeLabel.Text = Loc.T("Opt.GameMode");
        PageOptions.GameModeAllowBtn.Content = Loc.T("Opt.GameMode.Allow");
        PageOptions.GameModeDenyBtn.Content = Loc.T("Opt.GameMode.Deny");
        RefreshGameModeUi(_host.Settings.GameMode);
        foreach (var item in _host.Transfers.Items.ToList())
            item.RefreshLocalized();

        foreach (var slot in _slots.ToList())
            slot.RefreshStatus();

        foreach (var ep in _endpoints.ToList())
            ep.RefreshLocalized();
        RefreshNics();
        RefreshListeningStatusLabel();

        // 强制刷新列表主题（避免系统默认白底）
        ThemeService.Apply(ThemeService.Current, this, _host.Settings.UiWallpaperPath);
        PageTransfer.TransferList.Background = (System.Windows.Media.Brush)Resources["ListBg"];
        PageTransfer.TransferList.Foreground = (System.Windows.Media.Brush)Resources["Text"];
        PageNetwork.DiscoveryList.Background = (System.Windows.Media.Brush)Resources["ListBg"];
        PageNetwork.DiscoveryList.Foreground = (System.Windows.Media.Brush)Resources["Text"];
    }

    private void SetStr(string key, string value)
    {
        // Str.* 壳在 App.xaml：先查窗口本地，再回退应用级
        if ((Resources[key] ?? System.Windows.Application.Current?.TryFindResource(key)) is StringBox box)
            box.Value = value;
    }

    private static void SetOpt(System.Windows.Controls.Primitives.ToggleButton box, string contentKey, string tipKey)
    {
        box.Content = Loc.T(contentKey);
        box.ToolTip = Loc.T(tipKey);
    }

    private void LoadEdgeCrossModeUi(int mode)
    {
        PageOptions.EdgeCrossBarrierRadio.Checked -= EdgeCrossMode_Changed;
        PageOptions.EdgeCrossDoubleRadio.Checked -= EdgeCrossMode_Changed;
        PageOptions.EdgeCrossSpeedRadio.Checked -= EdgeCrossMode_Changed;
        PageOptions.EdgeCrossHotkeyRadio.Checked -= EdgeCrossMode_Changed;
        PageOptions.EdgeCrossBarrierRadio.IsChecked = mode is < 1 or > 3;
        PageOptions.EdgeCrossDoubleRadio.IsChecked = mode == 1;
        PageOptions.EdgeCrossSpeedRadio.IsChecked = mode == 2;
        PageOptions.EdgeCrossHotkeyRadio.IsChecked = mode == 3;
        PageOptions.EdgeCrossBarrierRadio.Checked += EdgeCrossMode_Changed;
        PageOptions.EdgeCrossDoubleRadio.Checked += EdgeCrossMode_Changed;
        PageOptions.EdgeCrossSpeedRadio.Checked += EdgeCrossMode_Changed;
        PageOptions.EdgeCrossHotkeyRadio.Checked += EdgeCrossMode_Changed;
        RefreshEdgeCrossTip();
    }

    private int ReadEdgeCrossModeUi()
    {
        if (PageOptions.EdgeCrossDoubleRadio.IsChecked == true) return 1;
        if (PageOptions.EdgeCrossSpeedRadio.IsChecked == true) return 2;
        if (PageOptions.EdgeCrossHotkeyRadio.IsChecked == true) return 3;
        return 0;
    }
internal void EdgeCrossMode_Changed(object sender, RoutedEventArgs e) => RefreshEdgeCrossTip();

    // ---------------- 游戏模式（即时生效，与穿边模式一样全组同步） ----------------

    /// <summary>加载时重建下拉项会触发 SelectionChanged，这里挡住「回填」被当成用户修改。</summary>
    private bool _gameModeLoading;
    private bool _gameModeStatusHooked;

    /// <summary>下拉顺序与 GameModePolicy 数值一致（0 自动 / 1 始终 / 2 关闭）。</summary>
    private void RefreshGameModeUi(int mode)
    {
        EnsureGameModeStatusHook();
        _gameModeLoading = true;
        try
        {
            PageOptions.GameModeCombo.ItemsSource = new[]
            {
                Loc.T("Opt.GameMode.Auto"),
                Loc.T("Opt.GameMode.Always"),
                Loc.T("Opt.GameMode.Off")
            };
            PageOptions.GameModeCombo.SelectedIndex =
                (int)FlyScreen.Services.Input.GameModePolicies.Normalize(mode);
        }
        finally
        {
            _gameModeLoading = false;
        }

        RefreshGameModeStateUi();
    }

    internal void GameModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_gameModeLoading) return;

        var policy = Math.Clamp(PageOptions.GameModeCombo.SelectedIndex, 0, 2);
        if (_host.Settings.GameMode == policy)
        {
            RefreshGameModeStateUi();
            return;
        }

        _host.Settings.GameMode = policy;
        _host.Settings.Save();
        _ = _host.BroadcastBehaviorSyncAsync();
        RefreshGameModeStateUi();
    }

    private void RefreshGameModeStateUi()
    {
        if (PageOptions.GameModeStateText == null) return;
        var process = FlyScreen.Services.Input.GameModeStatus.ProcessName;
        PageOptions.GameModeStateText.Text = FlyScreen.Services.Input.GameModeStatus.Active
            ? string.Format(Loc.T("GameMode.State.Game"), process.Length > 0 ? process : "-")
            : Loc.T("GameMode.State.Idle");
        PageOptions.GameModeLabel.ToolTip = Loc.T("Tip.GameMode");

        // 主界面状态栏同步一条：在游戏里切出来一眼就能确认判定已生效
        StatusText.Text = FlyScreen.Services.Input.GameModeStatus.Active
            ? string.Format(Loc.T("GameMode.Status.On"), process.Length > 0 ? process : "-")
            : Loc.T("GameMode.Status.Off");
    }

    /// <summary>判定在输入线程，状态变化要回 UI 线程刷新；只挂一次。</summary>
    private void EnsureGameModeStatusHook()
    {
        if (_gameModeStatusHooked) return;
        _gameModeStatusHooked = true;
        FlyScreen.Services.Input.GameModeStatus.Changed += () =>
            Dispatcher.BeginInvoke(new Action(RefreshGameModeStateUi));
    }

    internal void GameModeAllow_Click(object sender, RoutedEventArgs e) => AddGameModeList(allow: true);

    internal void GameModeDeny_Click(object sender, RoutedEventArgs e) => AddGameModeList(allow: false);

    /// <summary>把当前前台程序写进肯定/否定名单（互斥、归一化去重），并同步到已连接设备。</summary>
    private void AddGameModeList(bool allow)
    {
        var s = _host.Settings;
        var name = FlyScreen.Services.Input.GameProcessNames.Normalize(
            FlyScreen.Services.Input.GameModeStatus.ProcessName);
        if (name.Length == 0)
        {
            StatusText.Text = Loc.T("GameMode.List.NoProgram");
            return;
        }

        var target = allow ? s.GameModeAllowList : s.GameModeDenyList;
        var opposite = allow ? s.GameModeDenyList : s.GameModeAllowList;
        _ = opposite.RemoveAll(n => string.Equals(
            FlyScreen.Services.Input.GameProcessNames.Normalize(n), name, StringComparison.OrdinalIgnoreCase));
        if (!target.Any(n => string.Equals(
                FlyScreen.Services.Input.GameProcessNames.Normalize(n), name, StringComparison.OrdinalIgnoreCase)))
            target.Add(name);

        s.GameModeAllowList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(s.GameModeAllowList);
        s.GameModeDenyList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(s.GameModeDenyList);
        s.Save();
        _ = _host.BroadcastBehaviorSyncAsync();

        StatusText.Text = string.Format(Loc.T("GameMode.List.Added"), name);
        RefreshGameModeStateUi();
    }

    private void RefreshEdgeCrossTip()
    {
        var key = ReadEdgeCrossModeUi() switch
        {
            1 => "Tip.EdgeCross.DoubleTap",
            2 => "Tip.EdgeCross.SpeedBurst",
            3 => "Tip.EdgeCross.HotkeyOnly",
            _ => "Tip.EdgeCross.BarrierFree"
        };
        PageOptions.EdgeCrossTipText.Text = Loc.T(key);
    }

    /// <summary>高级顶栏：宽屏功能/行为/穿边三列，窄屏纵向堆叠。</summary>
internal void OptionsFeatGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyOptionsFeatPlacement(PageOptions.OptionsFeatGrid.ActualWidth);

    private void ApplyOptionsFeatPlacement(double width)
    {
        if (!IsLoaded || width <= 1 || PageOptions.FeatCard == null || PageOptions.BehCard == null || PageOptions.EdgeCrossCard == null)
            return;
        var stacked = width < 640;
        if (stacked == _optionsFeatStacked
            && PageOptions.OptionsFeatGrid.ColumnDefinitions.Count == (stacked ? 1 : 3)
            && PageOptions.OptionsFeatGrid.RowDefinitions.Count == (stacked ? 3 : 1))
            return;
        _optionsFeatStacked = stacked;

        PageOptions.OptionsFeatGrid.ColumnDefinitions.Clear();
        PageOptions.OptionsFeatGrid.RowDefinitions.Clear();
        if (stacked)
        {
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(PageOptions.FeatCard, 0);
            Grid.SetColumn(PageOptions.FeatCard, 0);
            Grid.SetColumnSpan(PageOptions.FeatCard, 1);
            Grid.SetRow(PageOptions.BehCard, 1);
            Grid.SetColumn(PageOptions.BehCard, 0);
            Grid.SetColumnSpan(PageOptions.BehCard, 1);
            Grid.SetRow(PageOptions.EdgeCrossCard, 2);
            Grid.SetColumn(PageOptions.EdgeCrossCard, 0);
            Grid.SetColumnSpan(PageOptions.EdgeCrossCard, 1);
            PageOptions.FeatCard.Margin = new Thickness(0, 0, 0, 10);
            PageOptions.BehCard.Margin = new Thickness(0, 0, 0, 10);
            PageOptions.EdgeCrossCard.Margin = new Thickness(0, 0, 0, 12);
        }
        else
        {
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(PageOptions.FeatCard, 0);
            Grid.SetColumn(PageOptions.FeatCard, 0);
            Grid.SetColumnSpan(PageOptions.FeatCard, 1);
            Grid.SetRow(PageOptions.BehCard, 0);
            Grid.SetColumn(PageOptions.BehCard, 1);
            Grid.SetColumnSpan(PageOptions.BehCard, 1);
            Grid.SetRow(PageOptions.EdgeCrossCard, 0);
            Grid.SetColumn(PageOptions.EdgeCrossCard, 2);
            Grid.SetColumnSpan(PageOptions.EdgeCrossCard, 1);
            PageOptions.FeatCard.Margin = new Thickness(0, 0, 5, 12);
            PageOptions.BehCard.Margin = new Thickness(5, 0, 5, 12);
            PageOptions.EdgeCrossCard.Margin = new Thickness(5, 0, 0, 12);
        }
    }
    private void ShellNav_SearchQueryChanged(object sender, FlyScreen.Ui.Controls.GalleryNavSearchRoutedEventArgs e)
        => NavigateBySearch(e.Query);

    private void NavigateBySearch(string query)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return;
        if (q.Contains("网络") || q.Contains("网卡") || q.Contains("发现"))
            ShowPage(2);
        else if (q.Contains("文件") || q.Contains("传输") || q.Contains("共享") || q.Contains("剪贴"))
            ShowPage(3);
        else if (q.Contains("快捷") || q.Contains("热键") || q.Contains("主题") || q.Contains("IPv6") || q.Contains("ipv6") || q.Contains("语言") || q.Contains("背景"))
            ShowSettingsPage("settings");
        else if (q.Contains("高级") || q.Contains("选项"))
            ShowSettingsPage("advanced");
        else if (q.Contains("密钥") || q.Contains("安全"))
            ShowSettingsPage("secure");
        else if (q.Contains("程序") || q.Contains("脚本") || q.Contains("python"))
            ShowPage(8);
        else if (q.Contains("工具") || q.Contains("共享设备") || q.Contains("摄像头") || q.Contains("麦克风") || q.Contains("扬声器"))
            ShowPage(9);
        else if (q.Contains("日志") || q.Contains("错误"))
            ShowHelpPage("log");
        else if (q.Contains("关于") || q.Contains("版本"))
            ShowHelpPage("about");
        else if (q.Contains("帮助") || q.Contains("更新") || q.Contains("诊断") || q.Contains("修复"))
            ShowHelpPage("help");
        else if (q.Contains("布局") || q.Contains("基础"))
            ShowPage(0);
    }

    private void RefreshAboutPage()
    {
        PageAbout.AboutTitleText.Text = Loc.T("About.Title");
        PageAbout.AboutBodyText.Inlines.Clear();
        var docs = AboutDocument.Build(AppVersionDisplay.Current);
        for (var i = 0; i < docs.Count; i++)
        {
            var para = docs[i];
            if (para.Spans.Count == 0)
            {
                PageAbout.AboutBodyText.Inlines.Add(new LineBreak());
                continue;
            }

            foreach (var span in para.Spans)
            {
                if (!string.IsNullOrEmpty(span.Url))
                {
                    var link = new Hyperlink(new Run(span.Text))
                    {
                        NavigateUri = new Uri(span.Url),
                        Foreground = TryFindResource("Blue") as Media.Brush ?? Media.Brushes.DodgerBlue
                    };
                    link.RequestNavigate += (_, e) =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = e.Uri.AbsoluteUri,
                                UseShellExecute = true
                            });
                        }
                        catch { /* ignore */ }
                        e.Handled = true;
                    };
                    PageAbout.AboutBodyText.Inlines.Add(link);
                }
                else
                {
                    var run = new Run(span.Text);
                    if (para.IsHeading)
                        run.FontWeight = FontWeights.SemiBold;
                    PageAbout.AboutBodyText.Inlines.Add(run);
                }
            }

            if (i < docs.Count - 1)
                PageAbout.AboutBodyText.Inlines.Add(new LineBreak());
        }
    }

    private void RefreshHelpToolbarLabels()
    {
        PageHelp.HelpUpdateBtn.Content = _helpUpdateReady ? Loc.T("Help.ApplyUpdate") : Loc.T("Help.CheckUpdate");
        PageHelp.HelpDiagBtn.Content = _helpFixReady ? Loc.T("Help.DiagFix") : Loc.T("Help.DiagCheck");
        if (PageHelp.HelpResetServiceBtn != null)
            PageHelp.HelpResetServiceBtn.Content = Loc.T("Help.ResetService");
        PageHelp.HelpUpdateBtn.Style = (Style)FindResource(_helpUpdateReady ? "PrimaryBtn" : "SoftBlueBtn");
        PageHelp.HelpDiagBtn.Style = (Style)FindResource(_helpFixReady ? "PrimaryBtn" : "SoftWarnBtn");
    }
internal void HelpDoc_Click(object sender, RoutedEventArgs e) => ShowHelpDocument();

    internal void HelpRich_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.C ||
            (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0)
            return;
        if (PageHelp.HelpRich.Selection is { IsEmpty: false })
            return;

        e.Handled = true;
        CopyHelpShownText();
    }

    private void CopyHelpShownText()
    {
        var text = _helpShownText;
        if (string.IsNullOrWhiteSpace(text) && PageHelp.HelpRich?.Document != null)
            text = new TextRange(PageHelp.HelpRich.Document.ContentStart, PageHelp.HelpRich.Document.ContentEnd).Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = Loc.T("Help.CopyEmpty");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text.TrimEnd());
            StatusText.Text = Loc.T("Help.CopyOk");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }
internal async void HelpUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_helpUpdateReady)
            await ApplyHelpUpdateAsync();
        else
            await CheckHelpUpdateAsync();
    }
internal async void HelpDiag_Click(object sender, RoutedEventArgs e)
    {
        if (_helpFixReady)
            await FixHelpDiagAsync();
        else
            await CheckHelpDiagAsync();
    }

    /// <summary>
    /// 帮助 → 唤醒检查与修复（一个按钮）：先检查；正常只通知其他设备，
    /// 有问题才提权修复，修完复检，通过后再通知。
    /// </summary>
    internal async void HelpWolCheckFix_Click(object sender, RoutedEventArgs e)
        => await CheckFixWolAsync();

    private async Task CheckFixWolAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.Wol.Checking"));
            var report = await FlyScreen.Services.Network.Wol.WolSelfCheck.CheckAsync().ConfigureAwait(true);
            ShowHelpReport(report.ToReport());

            if (report.AllOk)
            {
                StatusText.Text = await AdvertiseWakeAsync().ConfigureAwait(true)
                    ? Loc.T("Help.Wol.NoFixNeeded")
                    : Loc.T("Help.Wol.NotifyPeersFailed");
                return;
            }

            if (!report.HasFixable)
            {
                StatusText.Text = Loc.T("Help.Wol.StillProblem");
                return;
            }

            SetHelpBusy(false);
            var confirm = MessageBox.Show(
                this,
                Loc.T("Help.Wol.FixConfirm"),
                Loc.T("Help.Wol.FixTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            SetHelpBusy(true);
            ShowHelpLog(Loc.T("Help.Wol.Fixing"));
            var repair = await FlyScreen.Services.Network.Wol.WolSelfCheck.RepairAsync().ConfigureAwait(true);
            ShowHelpLog(repair.Message);
            if (!repair.Ran)
            {
                StatusText.Text = repair.Message;
                return;
            }

            var after = await FlyScreen.Services.Network.Wol.WolSelfCheck.CheckAsync().ConfigureAwait(true);
            ShowHelpReport(after.ToReport(afterRepair: true));
            StatusText.Text = after.AllOk
                ? (await AdvertiseWakeAsync().ConfigureAwait(true)
                    ? Loc.T("Help.Wol.FixedAndReady")
                    : Loc.T("Help.Wol.NotifyPeersFailed"))
                : Loc.T("Help.Wol.StillProblem");
        }
        catch (Exception ex)
        {
            ShowHelpLog(ex.Message);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    /// <summary>把「本机可唤醒」告诉其他设备（置位 + 立即重播发现包）。</summary>
    private Task<bool> AdvertiseWakeAsync()
        => FlyScreen.Services.Network.Wol.WakeAdvertise.AdvertiseAsync(
            _host.Settings, _host.Connections.Discovery);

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
            {
                ShowHelpLog(string.IsNullOrWhiteSpace(result.Message) ? Loc.T("Help.NoUpdate") : result.Message);
            }
            else
            {
                ShowHelpLog(result.Message);
            }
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

        var confirm = MessageBox.Show(
            this,
            string.Format(
                Loc.T("Help.ConfirmUpdate"),
                _helpLastCheck.RemoteVersion,
                _helpLastCheck.AssetName ?? Loc.T("Help.AssetUnnamed")),
            Loc.T("Help.ConfirmUpdateTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        SetHelpBusy(true);
        ShowHelpUpdateProgress(0, indeterminate: false);
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(OnHelpUpdateProgress);
            var apply = await _helpUpdater.DownloadAndApplyAsync(_helpLastCheck, progress).ConfigureAwait(true);
            ShowHelpLog(apply.Message);
            if (apply.ShouldExit)
            {
                ShowHelpLog(Loc.T("Help.Restarting"));
                PageHelp.HelpUpdateProgressBar.IsIndeterminate = true;
                PageHelp.HelpUpdateProgressBar.Visibility = Visibility.Visible;
                await Task.Delay(300).ConfigureAwait(true);
                ExitForUpdate();
                return;
            }

            HideHelpUpdateProgress();
        }
        finally
        {
            if (IsLoaded)
                SetHelpBusy(false);
        }
    }

    private void OnHelpUpdateProgress(UpdateDownloadProgress p)
    {
        var msg = string.IsNullOrWhiteSpace(p.Message)
            ? string.Format(Loc.T("Help.Downloading"), Math.Max(0, p.Percent))
            : p.Message;
        ShowHelpLog(msg);
        ShowHelpUpdateProgress(p.Percent, p.IsIndeterminate);
    }

    private async Task CheckHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingConn"));
            var diag = new ConnectionDiagnostics(_host);
            var report = await diag.CheckAsync().ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is DiagnosticLevel.Error or DiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            ShowHelpReport(report.ToReport(_helpFixReady ? null : Loc.T("Help.NoProblems")));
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
            var diag = new ConnectionDiagnostics(_host);
            var progress = new Progress<string>(s => ShowHelpLog(s));
            var report = await diag.FixAsync(progress).ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is DiagnosticLevel.Error or DiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            ShowHelpReport(report.ToReport());
            ReloadAfterDiagnostics();
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private void SetHelpBusy(bool busy)
    {
        PageHelp.HelpDocBtn.IsEnabled = !busy;
        PageHelp.HelpUpdateBtn.IsEnabled = !busy;
        PageHelp.HelpDiagBtn.IsEnabled = !busy;
        if (PageHelp.HelpWolCheckFixBtn != null)
            PageHelp.HelpWolCheckFixBtn.IsEnabled = !busy;
        if (PageHelp.HelpResetServiceBtn != null)
            PageHelp.HelpResetServiceBtn.IsEnabled = !busy;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : System.Windows.Input.Cursors.Arrow;
    }
internal async void HelpResetService_Click(object sender, RoutedEventArgs e)
        => await RunHelpResetServiceAsync(promptElevate: true).ConfigureAwait(true);

    /// <param name="promptElevate">未提权时是否询问并以管理员重启。</param>
    private async Task RunHelpResetServiceAsync(bool promptElevate)
    {
        if (!FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
        {
            if (!promptElevate) return;
            var go = MessageBox.Show(
                this,
                Loc.T("Help.ResetService.NeedAdmin"),
                Loc.T("Help.ResetService.NeedAdminTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes;
            if (!go) return;

            try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
            App.ReleaseSingleInstanceForRelaunch();
            if (!WindowsElevation.TryStartElevatedSelf(WindowsElevation.ResetGuardArg))
            {
                App.TryReacquireSingleInstance();
                var msg = Loc.T("Help.ResetService.ElevateCancelled");
                StatusText.Text = msg;
                ShowHelpLog(msg);
                return;
            }

            // 管理员实例已拉起：尽快退出本进程
            ExitForUpdate();
            return;
        }

        SetHelpBusy(true);
        try
        {
            StatusText.Text = Loc.T("Help.ResetService.Working");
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
                StatusText.Text = msg;
                ShowHelpLog(msg);
                AppLog.Info(msg);
            }
            else
            {
                var detail = FlyScreen.LockInput.LockScreenInputServiceControl.LastError;
                var msg = string.IsNullOrWhiteSpace(detail)
                    ? Loc.T("Help.ResetService.Fail")
                    : $"{Loc.T("Help.ResetService.Fail")}：{detail}";
                StatusText.Text = msg;
                ShowHelpLog(msg);
                AppLog.Warn(msg);
            }
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private void ShowHelpUpdateProgress(double percent, bool indeterminate)
    {
        PageHelp.HelpUpdateProgressBar.Visibility = Visibility.Visible;
        PageHelp.HelpUpdateProgressBar.IsIndeterminate = indeterminate;
        if (!indeterminate)
            PageHelp.HelpUpdateProgressBar.Value = Math.Clamp(percent, 0, 100);
    }

    private void HideHelpUpdateProgress()
    {
        PageHelp.HelpUpdateProgressBar.IsIndeterminate = false;
        PageHelp.HelpUpdateProgressBar.Value = 0;
        PageHelp.HelpUpdateProgressBar.Visibility = Visibility.Collapsed;
    }

    private void ShowHelpDocument()
    {
        HideHelpUpdateProgress();
        var doc = BuildHelpDocument();
        PageHelp.HelpRich.Document = doc;
        PageHelp.HelpRich.Foreground = TryFindResource("Text") as Media.Brush ?? Media.Brushes.Black;
        PageHelp.HelpRich.Background = Media.Brushes.Transparent;
        _helpShownText = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
    }

    private void ShowHelpLog(string text)
        => ShowHelpReport(FlyScreen.Services.Report.ReportDocument.FromPlain(text));

    private void ShowHelpReport(FlyScreen.Services.Report.ReportDocument report)
    {
        _helpShownText = report.ToPlainText();
        var doc = HelpReportRenderer.Render(report, TryFindResource);
        PageHelp.HelpRich.Document = doc;
        PageHelp.HelpRich.Foreground = TryFindResource("Text") as Media.Brush ?? Media.Brushes.Black;
        PageHelp.HelpRich.Background = Media.Brushes.Transparent;
    }
internal void ProgList_SizeChanged(object sender, SizeChangedEventArgs e)
        => FitProgListColumns();
internal void TransferList_SizeChanged(object sender, SizeChangedEventArgs e)
        => FitTransferListColumns();

    /// <summary>传输列表：固定列定宽，文件名列吃满剩余空间，避免操作列后空白。</summary>
    private void FitTransferListColumns()
    {
        if (PageTransfer.TransferList == null || PageTransfer.ColName == null) return;
        var avail = PageTransfer.TransferList.ActualWidth;
        if (avail <= 1) return;
        // 预留纵向滚动条与边距，避免出现横向滚动条抖动
        var scroll = SystemParameters.VerticalScrollBarWidth + 8;
        const double fixedCols = 56 + 120 + 100 + 88 + 72; // 方向/对端/大小/状态/操作
        var nameW = Math.Max(120, avail - scroll - fixedCols);
        if (Math.Abs(PageTransfer.ColName.Width - nameW) > 0.5)
            PageTransfer.ColName.Width = nameW;
    }

    /// <summary>程序列表：固定列按内容宽度，名称列吃满剩余空间，避免右侧留白。</summary>
    private void FitProgListColumns()
    {
        if (PagePrograms.ProgList == null || PagePrograms.ProgColName == null) return;
        var avail = PagePrograms.ProgList.ActualWidth;
        if (avail <= 1) return;
        // 预留纵向滚动条与边距，避免出现横向滚动条抖动
        var scroll = SystemParameters.VerticalScrollBarWidth + 8;
        const double fixedCols = 110 + 70 + 70 + 176; // 语言/大小/状态/操作
        var nameW = Math.Max(120, avail - scroll - fixedCols);
        if (Math.Abs(PagePrograms.ProgColName.Width - nameW) > 0.5)
            PagePrograms.ProgColName.Width = nameW;
    }

    /// <summary>程序页顶部工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    private void RefreshProgramsPage()
    {
        var svc = ProgramService.Instance;
        foreach (var p in svc.Catalog.Items)
        {
            svc.Catalog.RefreshSize(p);
            svc.Runner.SyncStatus(p);
        }
        PagePrograms.ProgList.ItemsSource = null;
        PagePrograms.ProgList.ItemsSource = svc.Catalog.Items;
        Dispatcher.BeginInvoke(FitProgListColumns, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private IEnumerable<UserProgram> SelectedPrograms()
        => ProgramService.Instance.Catalog.Items.Where(p => p.IsSelected);
internal void ProgAdd_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ProgramAddDialog { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var prog = ProgramService.Instance.Catalog.Create(
                dlg.ProgramName, dlg.SelectedLanguage, dlg.NamespaceValue, dlg.FileNameValue, dlg.SelectedUiKind);
            RefreshProgramsPage();
            var folder = ProgramService.Instance.Catalog.GetFolder(prog);
            MessageBox.Show(this,
                Loc.T("Prog.CreatedExternalDev", prog.Name, folder),
                Loc.T("Prog.Add"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("Prog.Add"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
internal async void ProgDelete_Click(object sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Prog.SelectFirst"), Loc.T("Prog.Delete"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, Loc.T("Prog.ConfirmDelete"), Loc.T("Prog.Delete"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        await ProgramService.Instance.Runner.DeleteManyAsync(list);
        RefreshProgramsPage();
    }
internal async void ProgStart_Click(object sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Prog.SelectFirst"), Loc.T("Prog.Start"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await ProgramService.Instance.Runner.StartManyAsync(list);
        RefreshProgramsPage();
    }
internal async void ProgStop_Click(object sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Prog.SelectFirst"), Loc.T("Prog.Stop"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await ProgramService.Instance.Runner.StopManyAsync(list);
        RefreshProgramsPage();
    }
internal async void ProgRowStart_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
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
            MessageBox.Show(this, ex.Message,
                stop ? Loc.T("Prog.ActStop") : Loc.T("Prog.ActStart"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshProgramsPage();
    }
internal void ProgRowEdit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
        var win = new ProgramEditorWindow(prog) { Owner = this };
        win.ShowDialog();
        RefreshProgramsPage();
    }
internal void ProgRowSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
        var win = new ProgramSettingsWindow(prog) { Owner = this };
        win.ShowDialog();
    }
internal async void ProgRowDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
        if (prog.IsBuiltin
            || string.Equals(prog.Id, BuiltinPrograms.GenericSwipeId, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, Loc.T("Prog.BuiltinNoDelete"), Loc.T("Prog.ActDelete"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, Loc.T("Prog.ConfirmDelete"), Loc.T("Prog.ActDelete"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try { await ProgramService.Instance.Runner.DeleteAsync(prog); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Loc.T("Prog.ActDelete"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        RefreshProgramsPage();
    }
internal void ProgRowLog_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
        _logProgramId = prog.Id;
        _logProgramName = prog.Name;
        _logPageFromLatest = 0;
        _openProgramLog = true;
        ShowPage(7);
    }
internal async void ProgRowShare_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UserProgram prog) return;
        var share = ProgramShareService.Current;
        if (share == null)
        {
            MessageBox.Show(this, Loc.T("Prog.ShareNone"), Loc.T("Prog.ActShare"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ProgramShareResult result;
        try
        {
            result = await share.ShareAsync(prog);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("Prog.ActShare"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var text = result.Reachable == 0
            ? Loc.T("Prog.ShareNone")
            : string.Format(Loc.T("Prog.ShareSent"), result.Sent);
        MessageBox.Show(this, text, Loc.T("Prog.ActShare"), MessageBoxButton.OK,
            result.Reachable == 0 ? MessageBoxImage.Information : MessageBoxImage.Information);
    }

    private void RefreshLogHint()
    {
        var baseHint = string.IsNullOrEmpty(_logProgramName)
            ? Loc.T("Log.Hint")
            : string.Format(Loc.T("Prog.LogFilter"), _logProgramName);
        PageLog.LogHintText.Text = baseHint + " " + Loc.T("Log.SelectTip");
    }
    private readonly HashSet<string> _deviceMgmtProjectRemotes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>经中继时媒体 peer → 设备管理逻辑主机名。</summary>
    private readonly Dictionary<string, string> _deviceMgmtMediaToRemote =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>正在向本机投影 / 经本机中继的 Host 集合（多路并存）。</summary>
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

    private void OnDeviceProjectSessionEnded(string? peer = null)
    {
        // 中继仍在：勿清设备管理「投影中」
        if (_host.ScreenExtend.IsRelaying)
        {
            RefreshDiscovery();
            return;
        }

        if (!string.IsNullOrWhiteSpace(peer))
        {
            ClearDeviceProjectRemoteAlias(peer);
            _ = _host.Connections.ReleaseAdHocPeerAsync(peer);
            RefreshDiscovery();
            return;
        }

        // 全部结束
        if (_host.ScreenExtend.IsActive || _host.ScreenExtend.GetSinkPeers().Count > 0)
        {
            RefreshDiscovery();
            return;
        }

        foreach (var item in _deviceInventory.Where(i => i.IsProjecting).ToList())
            _ = _host.Connections.ReleaseAdHocPeerAsync(item.Name);
        foreach (var n in _deviceMgmtProjectRemotes.ToList())
            _ = _host.Connections.ReleaseAdHocPeerAsync(n);
        _deviceMgmtProjectRemotes.Clear();
        _deviceMgmtMediaToRemote.Clear();
        RefreshDiscovery();
    }

    private List<DiscoveredPeer> UnusedDiscoveredPeers()
    {
        var used = new HashSet<string>(
            _slots.Where(s => !string.IsNullOrWhiteSpace(s.Name)).Select(s => s.Name),
            StringComparer.OrdinalIgnoreCase);
        used.Add(LocalPeerIdentity.MachineName);
        return _host.Connections.Discovery.GetPeers()
            .Where(p => !string.IsNullOrWhiteSpace(p.MachineName) && !used.Contains(p.MachineName))
            .ToList();
    }

    private void RefreshNetworkBreadcrumb()
    {
        if (_networkBreadcrumb == null) return;
        var page = _networkSubPage;
        var onDevices = page == "devices";
        var onHistory = page == "history";
        _networkBreadcrumb.SetItems(
        [
            new BreadcrumbSegment
            {
                Id = "network",
                Title = Loc.T("Nav.Network"),
                IsActive = false,
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "conn",
                Title = Loc.T("Net.ConnConfigTitle"),
                IsActive = page == "conn",
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "devices",
                Title = Loc.T("Net.DeviceMgmtTitle"),
                IsActive = onDevices,
                IsClickable = true
            },
            new BreadcrumbSegment
            {
                Id = "history",
                Title = Loc.T("Net.DeviceHistoryTitle"),
                IsActive = onHistory,
                IsClickable = true
            }
        ]);
    }

    private void OnNetworkBreadcrumbClick(object? sender, Controls.CapsuleBreadcrumbSegmentEventArgs e)
    {
        var seg = e.Segment;
        if (seg.Id is "network" or "conn")
            ShowNetworkSubPage("conn");
        else if (seg.Id is "devices" or "history")
            ShowNetworkSubPage(seg.Id);
    }

    private void ShowNetworkSubPage(string page)
    {
        _networkSubPage = page is "devices" or "history" ? page : "conn";
        var onDevicePanel = _networkSubPage is "devices" or "history";
        var onHistory = _networkSubPage == "history";
        if (PageNetwork.PanelConnConfig != null)
            PageNetwork.PanelConnConfig.Visibility = _networkSubPage == "conn" ? Visibility.Visible : Visibility.Collapsed;
        if (PageNetwork.PanelDeviceMgmt != null)
            PageNetwork.PanelDeviceMgmt.Visibility = onDevicePanel ? Visibility.Visible : Visibility.Collapsed;
        // 历史设备不分本地/远程/服务：隐藏过滤胶囊与它前面的分隔线；标题、说明跟着子页走
        ApplyDevicePageChrome();
        ApplyDeviceListSource();
        RefreshNetworkBreadcrumb();
        // 历史页不刷新发现：台账由设备管理写入，这里只按当前清单重算在线/离线。
        if (onHistory)
            RefreshHistory();
        else if (onDevicePanel)
            QueueDiscoveryRefresh();
    }

    /// <summary>设备管理 / 历史设备共用一个面板：标题、说明与过滤胶囊按当前子页切换。</summary>
    private void ApplyDevicePageChrome()
    {
        var onHistory = _networkSubPage == "history";
        // 历史设备没有刷新/过滤：整行工具条收起，列表顶上去填满剩余高度
        if (PageNetwork?.DeviceToolbarHost != null)
            PageNetwork.DeviceToolbarHost.Visibility = onHistory ? Visibility.Collapsed : Visibility.Visible;
        if (PageNetwork?.RefreshDiscoveryBtn != null)
            PageNetwork.RefreshDiscoveryBtn.Visibility = onHistory ? Visibility.Collapsed : Visibility.Visible;
        if (PageNetwork?.DevFilterSeg != null)
            PageNetwork.DevFilterSeg.Visibility = onHistory ? Visibility.Collapsed : Visibility.Visible;
        if (PageNetwork?.DeviceToolbarDivider != null)
            PageNetwork.DeviceToolbarDivider.Visibility = onHistory ? Visibility.Collapsed : Visibility.Visible;
        if (PageNetwork?.DiscoveryTitleText != null)
            PageNetwork.DiscoveryTitleText.Text = Loc.T(onHistory ? "Net.DeviceHistoryTitle" : "Net.DeviceMgmtTitle");
        if (PageNetwork?.DiscoveryHintText != null)
            PageNetwork.DiscoveryHintText.Text = Loc.T(onHistory ? "Net.DeviceHistoryHint" : "Net.DeviceMgmtHint");
    }

    /// <summary>设备管理列表绑定实时发现，历史设备页绑定整本台账。</summary>
    private void ApplyDeviceListSource()
    {
        var list = PageNetwork?.DeviceInventoryList;
        if (list == null) return;
        var source = _networkSubPage == "history" ? _deviceHistory : _deviceInventory;
        if (!ReferenceEquals(list.ItemsSource, source))
            list.ItemsSource = source;
        PageNetwork?.SyncDeviceListColumns();
    }
internal void DevFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || !int.TryParse(tag, out var index))
            return;
        SetDeviceFilter(index);
    }

    /// <summary>设备筛选当前项（0 全部 / 1 本地 / 2 远程 / 3 服务）。</summary>
    private int _devFilterIndex;

    private void SetDeviceFilter(int index)
    {
        _devFilterIndex = index;
        var map = new[] { PageNetwork.DevFilterAll, PageNetwork.DevFilterLocal, PageNetwork.DevFilterRemote, PageNetwork.DevFilterService };
        for (var i = 0; i < map.Length; i++)
        {
            if (map[i] is { } btn)
                btn.Appearance = i == index ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        }

        if (IsLoaded) QueueDiscoveryRefresh();
    }
    private sealed class LogLevelOption
    {
        public string Name { get; init; } = "";
        public AppLogLevelFilter Filter { get; init; }
        public override string ToString() => Name;
    }

    private AppLogLevelFilter CurrentLogLevelFilter()
    {
        if (PageLog.LogLevelFilter.SelectedItem is LogLevelOption opt)
            return opt.Filter;
        return AppLogLevelFilter.All;
    }

    private void EnsureLogLevelFilterItems()
    {
        // 勿 new ComboBoxItem：未入视觉树时主题 Style 会 RelativeSource 找 ItemsControl，刷一串 Data Error 4
        var selected = CurrentLogLevelFilter();
        _logFilterReady = false;
        var options = new LogLevelOption[]
        {
            new() { Filter = AppLogLevelFilter.All, Name = Loc.T("Log.LevelAll") },
            new() { Filter = AppLogLevelFilter.Debug, Name = Loc.T("Log.LevelDebug") },
            new() { Filter = AppLogLevelFilter.Info, Name = Loc.T("Log.LevelInfo") },
            new() { Filter = AppLogLevelFilter.Warn, Name = Loc.T("Log.LevelWarn") },
            new() { Filter = AppLogLevelFilter.Error, Name = Loc.T("Log.LevelError") },
        };
        PageLog.LogLevelFilter.DisplayMemberPath = nameof(LogLevelOption.Name);
        PageLog.LogLevelFilter.ItemsSource = options;
        PageLog.LogLevelFilter.SelectedItem = options.FirstOrDefault(o => o.Filter == selected) ?? options[0];
        _logFilterReady = true;
    }

    private void ApplyLogPageChrome(AppLogPage page)
    {
        _logPageFromLatest = page.PageFromLatest;
        _logTotalPages = page.TotalPages;
        _logKnownTotal = page.TotalCount;
        PageLog.LogPageText.Text = FormatLogPageText(page.TotalCount, page.PageFromLatest, page.TotalPages);
        PageLog.LogPrevItem.IsEnabled = page.HasOlder;
        PageLog.LogNextItem.IsEnabled = page.HasNewer;
        PageLog.LogLatestItem.IsEnabled = page.HasNewer || _logFrom != null || _logTo != null;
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
            _logItems.Add(e);
    }

    /// <summary>日志工具栏由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    private static ScrollViewer? FindScrollViewer(DependencyObject? root)
    {
        if (root == null) return null;
        if (root is ScrollViewer sv) return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }

    private void ScrollLogToEndQuiet()
    {
        var sv = FindScrollViewer(PageLog.LogList);
        if (sv == null) return;
        sv.ScrollToVerticalOffset(sv.ExtentHeight);
    }

    /// <summary>最新页：水印增量追加；失配时整页替换尾部（禁止按时间重放整表）。</summary>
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
            // 水印掉出内存环时回读磁盘最新页，避免只剩当前进程尾巴、中间缺页
            var page = AppLog.GetPage(
                0, AppLog.DefaultPageSize, level, _logProgramId, _logProgramName, _logFrom, _logTo);
            uiChanged = !AppLog.SamePage(_logItems, page.Items);
            if (uiChanged)
            {
                ReplaceLogItems(page.Items);
                ApplyLogPageChrome(page);
            }

            _logWatermark = _logItems.Count > 0 ? _logItems[^1] : null;
            if (uiChanged)
                _logKnownTotal = page.TotalCount;
        }
        else if (delta.Items.Count > 0)
        {
            foreach (var e in delta.Items)
                _logItems.Add(e);
            _logWatermark = _logItems[^1];
            _logKnownTotal = Math.Max(_logKnownTotal + delta.Items.Count, _logItems.Count);
            uiChanged = true;
        }
        else
            return;

        if (!uiChanged)
            return;

        PageLog.LogPageText.Text = FormatLogPageText(_logKnownTotal, 0, _logTotalPages);
        PageLog.LogPrevItem.IsEnabled = _logKnownTotal > AppLog.DefaultPageSize || _logTotalPages > 1;
        PageLog.LogNextItem.IsEnabled = false;
        PageLog.LogLatestItem.IsEnabled = false;

        _logStickToBottom = stick;
        if (stick)
            Dispatcher.BeginInvoke(ScrollLogToEndQuiet, System.Windows.Threading.DispatcherPriority.Background);
    }

    private bool LogItemsSameTail(IReadOnlyList<AppLogEntry> items)
    {
        if (_logItems.Count != items.Count) return false;
        if (items.Count == 0) return true;
        return ReferenceEquals(_logItems[0], items[0])
               && ReferenceEquals(_logItems[^1], items[^1]);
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
            ReplaceLogItems(page.Items);
            // 始终记下尾部水印（含磁盘克隆）；DeltaSince 用 SameEntry 兜底，避免每条日志 Reset 整表
            _logWatermark = _logItems.Count > 0 ? _logItems[^1] : null;
            _logStickToBottom = true;
            Dispatcher.BeginInvoke(ScrollLogToEndQuiet, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        else
        {
            ReplaceLogItems(page.Items);
            _logWatermark = null;
            _logStickToBottom = page.PageFromLatest == 0;
            if (_logStickToBottom)
                Dispatcher.BeginInvoke(ScrollLogToEndQuiet, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }
internal void LogList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportHeight <= 0) return;
        // 程序化贴底滚动时忽略，避免 Add 导致 Extent 变化把 stick 打成 false
        if (e.ExtentHeightChange != 0 && e.VerticalChange == 0)
            return;
        _logStickToBottom = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 24;
    }
internal void LogFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_logFilterReady) return;
        _logPageFromLatest = 0;
        if (IsLoaded && IsLogPageActive)
            RefreshLogPage();
    }
internal void LogPrev_Click(object sender, RoutedEventArgs e)
    {
        _logPageFromLatest++;
        RefreshLogPage();
    }
internal void LogNext_Click(object sender, RoutedEventArgs e)
    {
        if (_logPageFromLatest > 0)
            _logPageFromLatest--;
        RefreshLogPage();
    }
internal void LogLatest_Click(object sender, RoutedEventArgs e)
    {
        _logFrom = null;
        _logTo = null;
        _logPageFromLatest = 0;
        RefreshLogPage();
    }
internal void LogDate_Click(object sender, RoutedEventArgs e)
    {
        var (kind, from, to) = LogDateRangeDialog.Show(this, _logFrom, _logTo);
        if (kind == LogDateRangeDialog.ResultKind.Cancel) return;
        if (kind == LogDateRangeDialog.ResultKind.Clear)
        {
            _logFrom = null;
            _logTo = null;
        }
        else
        {
            _logFrom = from;
            _logTo = to;
        }
        _logPageFromLatest = 0;
        RefreshLogPage();
    }
internal void LogClear_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Clear();
        _logPageFromLatest = 0;
        _logTotalPages = 0;
        _logKnownTotal = 0;
        _logFrom = null;
        _logTo = null;
        _logWatermark = null;
        _logItems.Clear();
        PageLog.LogPageText.Text = Loc.T("Log.Empty");
        PageLog.LogPrevItem.IsEnabled = false;
        PageLog.LogNextItem.IsEnabled = false;
        PageLog.LogLatestItem.IsEnabled = false;
    }
internal void LogDownload_Click(object sender, RoutedEventArgs e)
    {
        var text = AppLog.FormatExport(
            CurrentLogLevelFilter(),
            _logProgramId,
            _logProgramName,
            _logFrom,
            _logTo);
        if (string.IsNullOrEmpty(text))
        {
            StatusText.Text = Loc.T("Log.DownloadEmpty");
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Log.Download"),
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = AppLog.SuggestExportFileName(),
            DefaultExt = ".txt",
            AddExtension = true
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dlg.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            StatusText.Text = string.Format(Loc.T("Log.DownloadOk"), dlg.FileName);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Loc.T("Log.DownloadFail"), ex.Message);
        }
    }
internal void LogCopy_Click(object sender, RoutedEventArgs e)
        => CopySelectedLogEntries();

    internal void LogCopy_Executed(object sender, ExecutedRoutedEventArgs e)
        => CopySelectedLogEntries();

    private void CopySelectedLogEntries()
    {
        var selected = PageLog.LogList.SelectedItems.OfType<AppLogEntry>().ToList();
        var copyPage = selected.Count == 0;
        var source = copyPage ? _logItems.ToList() : selected;
        if (source.Count == 0)
        {
            StatusText.Text = Loc.T("Log.CopyEmpty");
            return;
        }

        // 按列表顺序（选中集合无序）
        var ordered = _logItems.Where(source.Contains).Select(e => e.Display);
        var text = string.Join(Environment.NewLine, ordered);
        try
        {
            System.Windows.Clipboard.SetText(text);
            StatusText.Text = string.Format(Loc.T(copyPage ? "Log.CopyPageOk" : "Log.CopyOk"), source.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }
internal void Matrix_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(PageBasic.MachineMatrix);
        _dragActive = false;
        _dragSlot = null;
        // 点在按钮上不开始拖拽
        if (IsOverInteractive(e.OriginalSource as DependencyObject))
            return;

        _dragSlot = FindSlotFromElement(e.OriginalSource as DependencyObject);
    }
internal void Matrix_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragSlot is not { } slot) return;
        // 在 TextBox/CheckBox 上拖动时不启动，避免干扰输入
        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase
            or System.Windows.Controls.Primitives.ButtonBase
            || IsOverInteractive(e.OriginalSource as DependencyObject))
            return;

        var pos = e.GetPosition(PageBasic.MachineMatrix);
        var dx = pos.X - _dragStart.X;
        var dy = pos.Y - _dragStart.Y;

        if (!_dragActive)
        {
            const double threshold = 10;
            if (Math.Abs(dx) < threshold && Math.Abs(dy) < threshold) return;

            // 卡片本体跟手（与 MAUI 一致）：不平移布局，只改 RenderTransform，避免系统拖放鬼影和光标变化
            var container = FindSlotContainer(slot);
            var border = container == null ? null : FindChildBorder(container);
            if (container == null || border == null)
            {
                _dragSlot = null;
                return;
            }

            _dragContainer = container;
            _dragBorder = border;
            _dragTransform = new System.Windows.Media.TranslateTransform();
            border.RenderTransform = _dragTransform;
            border.Opacity = 0.88;
            // ZIndex 必须设在 ItemsControl 的 item 容器上：卡片 Border 的父级是 ContentPresenter，
            // 只改 Border 的 ZIndex 无法盖过兄弟卡片。
            System.Windows.Controls.Panel.SetZIndex(container, 100);
            _dragActive = true;
            SelectSlot(slot);
            PageBasic.MachineMatrix.CaptureMouse();
            StatusText.Text = $"拖动 {slot.DisplayName}，放到目标格松开";
        }

        if (_dragTransform != null)
        {
            _dragTransform.X = dx;
            _dragTransform.Y = dy;
        }

        SetDropTarget(HitTestSlotAt(pos, slot));
        e.Handled = true;
    }
internal void Matrix_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragActive)
        {
            _dragSlot = null;
            return;
        }

        var slot = _dragSlot;
        var pos = e.GetPosition(PageBasic.MachineMatrix);
        EndDragVisual();
        var target = HitTestSlotAt(pos, slot);

        if (slot == null || target == null)
        {
            if (slot != null)
            {
                SelectSlot(slot);
                StatusText.Text = "未放到其它格子，已取消互换";
            }
            e.Handled = true;
            return;
        }

        // 互换两个格子内容，保持矩阵位置语义；远程池跟机器名走，刷新影子子卡
        SwapSlotData(slot, target);
        SyncSlotLocalFlags();
        RefreshPositionLabels();
        RefreshSlotBoundRemotes();
        SelectSlot(target);
        StatusText.Text = "已互换位置（请点「应用」同步）";
        e.Handled = true;
    }

    internal void Matrix_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragActive)
            EndDragVisual();
    }

    private void EndDragVisual()
    {
        if (_dragBorder != null)
        {
            _dragBorder.RenderTransform = System.Windows.Media.Transform.Identity;
            _dragBorder.Opacity = 1;
        }

        if (_dragContainer != null)
            System.Windows.Controls.Panel.SetZIndex(_dragContainer, 0);

        _dragContainer = null;
        _dragBorder = null;
        _dragTransform = null;
        _dragActive = false;
        _dragSlot = null;
        ClearDropTarget();
        if (PageBasic.MachineMatrix.IsMouseCaptured)
            PageBasic.MachineMatrix.ReleaseMouseCapture();
    }

    /// <summary>按容器布局位置命中槽位（不含拖拽中的 RenderTransform 位移）。</summary>
    private MachineSlot? HitTestSlotAt(System.Windows.Point pos, MachineSlot? exclude)
    {
        for (var i = 0; i < _slots.Count; i++)
        {
            if (PageBasic.MachineMatrix.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
                continue;
            if (!container.IsVisible)
                continue;

            var origin = container.TransformToAncestor(PageBasic.MachineMatrix).Transform(new System.Windows.Point(0, 0));
            if (pos.X < origin.X || pos.X > origin.X + container.ActualWidth ||
                pos.Y < origin.Y || pos.Y > origin.Y + container.ActualHeight)
                continue;

            var slot = _slots[i];
            return ReferenceEquals(slot, exclude) ? null : slot;
        }

        return null;
    }

    private FrameworkElement? FindSlotContainer(MachineSlot slot)
    {
        var index = _slots.IndexOf(slot);
        if (index < 0)
            return null;
        return PageBasic.MachineMatrix.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
    }

    private static Border? FindChildBorder(DependencyObject root)
    {
        if (root is Border border)
            return border;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindChildBorder(VisualTreeHelper.GetChild(root, i)) is { } found)
                return found;
        }

        return null;
    }

    private void SetDropTarget(MachineSlot? target)
    {
        foreach (var s in _slots)
            s.IsDropTarget = target != null && ReferenceEquals(s, target);
    }

    private void ClearDropTarget() => SetDropTarget(null);

    private static void SwapSlotData(MachineSlot a, MachineSlot b)
    {
        (a.Name, b.Name) = (b.Name, a.Name);
        (a.DeviceId, b.DeviceId) = (b.DeviceId, a.DeviceId);
        (a.Enabled, b.Enabled) = (b.Enabled, a.Enabled);
        (a.IsLocal, b.IsLocal) = (b.IsLocal, a.IsLocal);
        (a.ResolvedIp, b.ResolvedIp) = (b.ResolvedIp, a.ResolvedIp);
        var outA = a.OutboundOk;
        var inA = a.InboundOk;
        a.OutboundOk = b.OutboundOk;
        a.InboundOk = b.InboundOk;
        b.OutboundOk = outA;
        b.InboundOk = inA;
        a.RefreshStatus();
        b.RefreshStatus();
    }

    private static MachineSlot? FindSlotFromElement(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is FrameworkElement fe)
            {
                if (fe.DataContext is MachineSlot slot)
                    return slot;
                if (fe.Tag is MachineSlot tagged)
                    return tagged;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private static bool IsOverInteractive(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is System.Windows.Controls.Primitives.ButtonBase) return true;
            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    private static readonly string[] NavOrder = ["Basic", "Advanced", "Network", "Share", "Security", "About", "Help", "Log", "Programs", "Tools", "Settings"];

    /// <summary>构建左侧 GalleryNav 条目（库控件，支持 Fluent/Expanded/Compact）。</summary>
    private void BuildNavItems()
    {
        if (ShellNav is null) return;

        var current = ShellNav.SelectedKey;
        ShellNav.Items.Clear();
        ShellNav.Items.Add(GalleryNavEntry.Create("Basic", Loc.T("Nav.Basic"), Symbol.Home));
        ShellNav.Items.Add(GalleryNavEntry.Create("Network", Loc.T("Nav.Network"), Symbol.Network));
        ShellNav.Items.Add(GalleryNavEntry.Create("Share", Loc.T("Nav.Share"), Symbol.Share));
        ShellNav.Items.Add(GalleryNavEntry.Create("Programs", Loc.T("Nav.Programs"), Symbol.Programs));
        ShellNav.Items.Add(GalleryNavEntry.Create("Tools", Loc.T("Nav.Tools"), Symbol.Tools));
        // 设置 / 高级 / 安全已并入设置页，侧栏只留「设置」，放在帮助上方
        ShellNav.Items.Add(GalleryNavEntry.Create("Settings", Loc.T("Nav.Settings"), Symbol.Settings, footer: true));
        // 日志、关于已并入帮助页（帮助 > 日志 > 关于），侧栏不再单列
        ShellNav.Items.Add(GalleryNavEntry.Create("Help", Loc.T("Btn.Help").Replace("？ ", "").Replace("? ", ""), Symbol.Help, footer: true));

        if (string.IsNullOrEmpty(current) || Array.IndexOf(NavOrder, current) < 0)
            current = "Basic";
        ShellNav.SelectedKey = current;
    }

    private void ShellNav_ItemInvoked(object? sender, GalleryNavItemRoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (e.Entry.CyclesLayout) return;
        // 侧栏「帮助」总是先回到帮助文本子页
        if (string.Equals(e.Entry.Key, "Help", StringComparison.Ordinal))
            _helpSubPage = "help";
        // 侧栏「设置」默认进设置子页
        if (string.Equals(e.Entry.Key, "Settings", StringComparison.Ordinal))
            _settingsSubPage = "settings";

        var index = Array.IndexOf(NavOrder, e.Entry.Key);
        if (index >= 0 && !_syncingNav)
            ShowPage(index);
    }

    private void ShowPage(int index)
    {
        // 日志(7)、关于(5) 已并入帮助页：统一落到帮助页，用页内胶囊导航切子页
        var wantsProgramLog = index == 7;
        if (index == 5)
        {
            _helpSubPage = "about";
            index = 6;
        }
        else if (index == 7)
        {
            _helpSubPage = "log";
            index = 6;
        }
        // 高级(1)、安全(4) 已并入设置页：统一落到设置页，用页内胶囊导航切子页
        else if (index == 1)
        {
            _settingsSubPage = "advanced";
            index = 10;
        }
        else if (index == 4)
        {
            _settingsSubPage = "secure";
            index = 10;
        }

        PageBasic.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageNetwork.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageTransfer.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = index == 10 ? Visibility.Visible : Visibility.Collapsed;
        PageHelp.Visibility = index == 6 ? Visibility.Visible : Visibility.Collapsed;
        PagePrograms.Visibility = index == 8 ? Visibility.Visible : Visibility.Collapsed;
        PageTools.Visibility = index == 9 ? Visibility.Visible : Visibility.Collapsed;

        _syncingNav = true;
        try
        {
            if (index >= 0 && index < NavOrder.Length)
                ShellNav.SelectedKey = NavOrder[index];
        }
        finally { _syncingNav = false; }

        if (index == 3)
            Dispatcher.BeginInvoke(FitTransferListColumns, System.Windows.Threading.DispatcherPriority.Loaded);
        else if (index == 6)
            PageHelp.ShowHelpSubPage(_helpSubPage);
        else if (index == 10)
            PageSettings.ShowSettingsSubPage(_settingsSubPage);
        else if (index == 9)
            RefreshToolsPage();

        if (wantsProgramLog)
        {
            if (!_openProgramLog)
            {
                _logProgramId = null;
                _logProgramName = null;
            }
            _openProgramLog = false;
        }
        if (index == 8)
        {
            RefreshProgramsPage();
        }
    }

    /// <summary>把「高级」「安全」两个页面挂进设置页的胶囊导航宿主（设置 &gt; 高级 &gt; 安全）。</summary>
    private void MountSettingsSubPages()
    {
        // 子页自身的可见性由设置页宿主控制，这里先放开，避免仍被 XAML 的 Collapsed 挡住
        PageOptions.Visibility = Visibility.Visible;
        PageSecurity.Visibility = Visibility.Visible;
        PageRoot.Children.Remove(PageOptions);
        PageRoot.Children.Remove(PageSecurity);
        PageSettings.MountSettingsSubPages(PageOptions, PageSecurity);
    }

    /// <summary>打开设置页并切到指定子页（settings | advanced | secure）。</summary>
    private void ShowSettingsPage(string subPage)
    {
        _settingsSubPage = subPage is "secure" or "advanced" ? subPage : "settings";
        ShowPage(10);
    }

    private void EnsureSettingsBreadcrumb()
    {
        if (_settingsBreadcrumbWired || PageSettings.SettingsBreadcrumbHost == null) return;

        PageSettings.SettingsBreadcrumbHost.Children.Clear();
        PageSettings.SettingsBreadcrumbHost.Children.Add(_settingsBreadcrumb);
        _settingsBreadcrumb.SegmentClicked += (_, e) =>
        {
            var id = e.Segment.Id;
            ShowSettingsPage(id is "secure" or "advanced" or "settings" ? id : "settings");
        };
        _settingsBreadcrumbWired = true;
    }

    private void RefreshSettingsBreadcrumb()
    {
        EnsureSettingsBreadcrumb();
        if (!_settingsBreadcrumbWired) return;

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
            PageSecurity.SecurityKeyBox.IsRevealed = false;
        }
    }

    /// <summary>当前是否停在设置页的「高级」子页。</summary>
    private bool IsSettingsAdvancedActive => PageSettings.Visibility == Visibility.Visible && _settingsSubPage == "advanced";

    /// <summary>把「日志」「关于」两个页面挂进帮助页的胶囊导航宿主（帮助 &gt; 日志 &gt; 关于）。</summary>
    private void MountHelpSubPages()
    {
        // 子页自身的可见性由帮助页宿主控制，这里先放开，避免仍被 XAML 的 Collapsed 挡住
        PageLog.Visibility = Visibility.Visible;
        PageAbout.Visibility = Visibility.Visible;
        PageRoot.Children.Remove(PageLog);
        PageRoot.Children.Remove(PageAbout);
        PageHelp.MountHelpSubPages(PageLog, PageAbout);
    }

    /// <summary>当前是否停在帮助页的「日志」子页（决定日志实时刷新/筛选是否重载列表）。</summary>
    private bool IsLogPageActive => PageHelp.Visibility == Visibility.Visible && _helpSubPage == "log";

    private void EnsureHelpBreadcrumb()
    {
        if (_helpBreadcrumbWired || PageHelp.HelpBreadcrumbHost == null) return;

        PageHelp.HelpBreadcrumbHost.Children.Clear();
        PageHelp.HelpBreadcrumbHost.Children.Add(_helpBreadcrumb);
        _helpBreadcrumb.SegmentClicked += (_, e) =>
        {
            var id = e.Segment.Id;
            ShowHelpPage(id is "log" or "about" ? id : "help");
        };
        _helpBreadcrumbWired = true;
    }

    private void RefreshHelpBreadcrumb()
    {
        EnsureHelpBreadcrumb();
        if (!_helpBreadcrumbWired) return;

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

    /// <summary>打开帮助页并切到指定子页（help | log | about）。</summary>
    private void ShowHelpPage(string subPage)
    {
        _helpSubPage = subPage is "log" or "about" ? subPage : "help";
        ShowPage(6);
    }

    /// <summary>帮助页切换子页后由页视图回调：刷新面包屑与子页内容。</summary>
    internal void OnHelpSubPageShown(string subPage)
    {
        RefreshHelpBreadcrumb();
        if (subPage == "log")
        {
            RefreshLogHint();
            RefreshLogPage();
        }
        else if (subPage == "about")
        {
            RefreshAboutPage();
        }
        else
        {
            ShowHelpDocument();
        }
    }

internal void SlotCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var slot = FindSlotFromElement(sender as DependencyObject);
        if (slot == null) return;
        SelectSlot(slot);
        if (e.ClickCount >= 2)
        {
            e.Handled = true;
            TryRemoveSlot(slot);
            return;
        }
        // 单击不 Handled，以便继续支持拖拽
    }
internal void RemoveSelectedMachine_Click(object sender, RoutedEventArgs e)
    {
        var selected = _slots.FirstOrDefault(s => s.IsSelected);
        if (selected == null)
        {
            StatusText.Text = "请先单击选中一张电脑卡片";
            return;
        }

        TryRemoveSlot(selected);
    }

    private void SelectSlot(MachineSlot slot)
    {
        foreach (var s in _slots)
            s.IsSelected = ReferenceEquals(s, slot);
    }

    private void TryRemoveSlot(MachineSlot slot)
    {
        if (slot.IsLocal)
        {
            StatusText.Text = "本机不能从布局中移除";
            return;
        }

        if (string.IsNullOrWhiteSpace(slot.Name))
        {
            StatusText.Text = "该位置已经是空位";
            return;
        }

        var name = slot.Name;
        slot.Name = "";
        slot.DeviceId = "";
        slot.Enabled = false;
        slot.IsLocal = false;
        slot.ResolvedIp = "";
        slot.OutboundOk = false;
        slot.InboundOk = false;
        slot.RefreshStatus();
        PersistSlots();
        RefreshDiscovery();
        StatusText.Text = $"已移除 {name}，将从所有已连接电脑布局中踢出";
        _ = RemovePeerAndSyncAsync(name);
    }

    private void TryAddPeer(DiscoveredPeer peer)
    {
        if (string.Equals(peer.MachineName, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "不能添加本机";
            return;
        }

        if (_host.Connections.IsLayoutIneligiblePeer(peer.MachineName))
        {
            StatusText.Text = $"{peer.MachineName} 没有本地通道，不能加入电脑布局；请在设备管理中投影";
            return;
        }

        var peerId = PeerId.For(peer.DeviceId, peer.MachineName);
        // 只把「有名字的格子」算作已在布局：空位上残留的身份列（历史脏数据）不算，
        // 否则会提示「已在布局中」却看不到任何设备
        if (_slots.Any(s => !string.IsNullOrWhiteSpace(s.Name)
                            && string.Equals(s.DeviceId, peerId, StringComparison.OrdinalIgnoreCase))
            || (!PeerId.IsDeviceKey(peerId)
                && _slots.Any(s => string.Equals(s.Name, peer.MachineName, StringComparison.OrdinalIgnoreCase))))
        {
            StatusText.Text = $"{peer.MachineName} 已在布局中";
            return;
        }

        var empty = _slots.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.Name));
        if (empty == null)
        {
            System.Windows.MessageBox.Show("没有空的机器槽位（最多 4 台），请先移除一台电脑。", "玄鸟");
            return;
        }

        empty.Enabled = true;
        empty.Name = peer.MachineName;
        empty.DeviceId = PeerId.For(peer.DeviceId, peer.MachineName);
        empty.ResolvedIp = peer.Ip;
        empty.IsLocal = false;
        empty.OutboundOk = false;
        empty.InboundOk = false;
        empty.RefreshStatus();
        PersistSlots();
        _host.Connections.ArmLayoutJoin(peer.MachineName);
        RefreshDiscovery();
        StatusText.Text = $"已添加 {peer.MachineName}，正在与对端合并布局";
        _ = RestartAfterSlotChangeAsync(merge: true);
    }

    private void PersistSlots()
    {
        var s = _host.Settings;
        var names = _slots
            .Select(x => string.IsNullOrWhiteSpace(x.Name) ? "" : x.Name.Trim())
            .ToList();
        var ids = _slots
            .Select(x => string.IsNullOrWhiteSpace(x.Name) ? "" : (x.DeviceId ?? "").Trim())
            .ToList();
        s.ReplaceLayoutSlots(names, ids);
        s.Save();
        SyncSlotLocalFlags();
    }

    private async Task RestartAfterSlotChangeAsync(bool merge)
    {
        try
        {
            if (merge)
                await _host.BroadcastLayoutMergeAsync().ConfigureAwait(true);
            else
                await _host.BroadcastLayoutSyncAsync().ConfigureAwait(true);
            // 布局变更：剪枝+补连，不断开仍在布局中的链路
            await _host.Connections.RefreshConfiguredPeersAsync().ConfigureAwait(true);
        }
        catch
        {
            // ignore reconnect errors
        }
    }

    private async Task RemovePeerAndSyncAsync(string removedPeer)
    {
        try
        {
            await _host.Connections.DropPeerAsync(removedPeer).ConfigureAwait(true);
            await _host.BroadcastLayoutSyncAsync().ConfigureAwait(true);
            await _host.Connections.PruneUnconfiguredLinksAsync().ConfigureAwait(true);
            _host.RestoreCursorIfLayoutSolo();
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>按槽位绑定的身份键重取链路状态（低频自愈，不依赖 PeerLinkChanged 的事件名）。</summary>
    private void RefreshSlotLinkStatuses()
    {
        foreach (var slot in _slots)
        {
            if (slot.IsLocal || string.IsNullOrWhiteSpace(slot.Name)) continue;
            var key = string.IsNullOrWhiteSpace(slot.DeviceId) ? slot.Name : slot.DeviceId;
            var st = _host.Connections.GetPeerStatus(key);
            // 槽位绑的 DeviceId 可能是这台机器换 Id 前的旧值：按 Id 查不到时退回按名字查，避免自愈反而刷成「未连接」
            if (!st.Outbound && !st.Inbound && !string.Equals(key, slot.Name, StringComparison.OrdinalIgnoreCase))
                st = _host.Connections.GetPeerStatus(slot.Name);
            if (slot.OutboundOk == st.Outbound && slot.InboundOk == st.Inbound
                && (string.IsNullOrEmpty(st.DiscoveredIp) || slot.ResolvedIp == st.DiscoveredIp))
                continue;
            slot.OutboundOk = st.Outbound;
            slot.InboundOk = st.Inbound;
            if (!string.IsNullOrEmpty(st.DiscoveredIp))
                slot.ResolvedIp = st.DiscoveredIp;
            slot.RefreshStatus();
        }
    }

    private void OnPeerLinkChanged(string name, bool outbound, bool inbound)
    {
        Dispatcher.Invoke(() =>
        {
            var slot = _slots.FirstOrDefault(s =>
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            // 链路事件也可能按身份键（dev:{id}）发布：再按槽位绑定身份兜一次
            slot ??= _slots.FirstOrDefault(s =>
                !string.IsNullOrWhiteSpace(s.DeviceId)
                && string.Equals(s.DeviceId, name, StringComparison.OrdinalIgnoreCase));
            if (slot == null) return;
            slot.OutboundOk = outbound;
            slot.InboundOk = inbound;
            var lookup = string.IsNullOrWhiteSpace(slot.Name) ? name : slot.Name;
            var ip = _host.Connections.Discovery.FindIp(lookup);
            if (ip != null) slot.ResolvedIp = ip;
        });
    }
internal void DirectTransfer_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DirectTransferWindow(_host) { Owner = this };
        dlg.ShowDialog();
    }
internal void OpenInbox_Click(object sender, RoutedEventArgs e)
    {
        var dir = _host.Transfers.InboxDirectory;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }
internal async void ReceiveClipboardFiles_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Transfers.HasRemotePendingFiles)
        {
            StatusText.Text = Loc.T("Xfer.NoPendingClipboard");
            return;
        }

        StatusText.Text = Loc.T("Xfer.ReceivingClipboard");
        try
        {
            var files = await _host.Transfers.PullRemoteFilesForPasteAsync();
            StatusText.Text = files is { Count: > 0 }
                ? string.Format(Loc.T("Xfer.ReceivedClipboard"), files.Count)
                : Loc.T("Xfer.ReceiveClipboardFail");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }
internal void ClearTransfers_Click(object sender, RoutedEventArgs e)
    {
        var hasReceive = _host.Transfers.Items.Any(i =>
            i.Direction == TransferDirection.Receive
            && i.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled);
        if (!hasReceive)
        {
            _host.Transfers.ClearCompleted(deleteReceiveFiles: false);
            return;
        }

        var choice = ConfirmDialog.ShowTransferDelete(
            this,
            Loc.T("Xfer.ConfirmClearTitle"),
            Loc.T("Xfer.ConfirmClearReceive"));
        if (choice == UiConfirmChoice.Cancel) return;
        _host.Transfers.ClearCompleted(deleteReceiveFiles: choice == UiConfirmChoice.Primary);
    }
internal void RetryTransfer_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { Tag: TransferItem item }) return;
        _ = _host.Transfers.RetryTransferAsync(item);
    }
internal void DeleteTransfer_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { Tag: TransferItem item }) return;

        // 传输中：未完成文件无意义，直接删记录+文件
        if (item.State is TransferState.Queued or TransferState.Transferring)
        {
            _host.Transfers.RemoveItem(item, deleteCache: true);
            return;
        }

        // 发送项：不删本机源文件
        if (item.Direction != TransferDirection.Receive)
        {
            _host.Transfers.RemoveItem(item, deleteCache: false);
            return;
        }

        var choice = ConfirmDialog.ShowTransferDelete(
            this,
            Loc.T("Xfer.ConfirmDeleteTitle"),
            Loc.T("Xfer.ConfirmDeleteReceive"));
        if (choice == UiConfirmChoice.Cancel) return;
        _host.Transfers.RemoveItem(item, deleteCache: choice == UiConfirmChoice.Primary);
    }
internal void TransferFileName_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItem item })
            RevealTransferPath(item);
        e.Handled = true;
    }
internal void TransferList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PageTransfer.TransferList.SelectedItem is TransferItem item)
            RevealTransferPath(item);
    }

    private void RevealTransferPath(TransferItem item)
    {
        if (!PathReveal.TryReveal(item.FullPath, out var error))
            StatusText.Text = string.IsNullOrWhiteSpace(error) ? "无法打开所在文件夹" : error;
    }
    private void BindThemeCombo(string? selectedId)
    {
        var items = ThemeService.Options
            .Select(t => new ThemeListItem(t.Id, Loc.T(t.DisplayLocKey)))
            .ToList();
        PageSettings.ThemeCombo.ItemsSource = items;
        PageSettings.ThemeCombo.SelectedItem = items.FirstOrDefault(i =>
                                      string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                                  ?? items.FirstOrDefault();
    }

    private void RefreshThemeComboLabels()
    {
        var id = PageSettings.ThemeCombo.SelectedItem is ThemeListItem cur ? cur.Id : ThemeService.Current;
        BindThemeCombo(id);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => RefreshWallpaperUi();

    private void RefreshWallpaperUi()
    {
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : ThemeService.Current;
        var show = ThemeService.SupportsWallpaper(themeId);
        PageSettings.WallpaperPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        var name = UiWallpaperStore.DisplayName(_host.Settings.UiWallpaperPath);
        PageSettings.WallpaperPathText.Text = string.IsNullOrEmpty(name) ? Loc.T("Sys.WallpaperNone") : name;
    }
internal void WallpaperPick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Sys.Wallpaper"),
            Filter = "Image|*.jpg;*.jpeg;*.png;*.bmp;*.webp|All|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        var rel = UiWallpaperStore.Import(dlg.FileName, out var err);
        if (rel == null)
        {
            MessageBox.Show(this,
                string.Format(Loc.T("Sys.WallpaperImportFail"), err ?? ""),
                Loc.T("Sys.Wallpaper"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _host.Settings.UiWallpaperPath = rel;
        _host.Settings.UiWallpaperCleared = false;
        _host.Settings.Save();
        RefreshWallpaperUi();
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : ThemeService.Current;
        if (ThemeService.SupportsWallpaper(themeId))
            ThemeService.Apply(themeId, this, _host.Settings.UiWallpaperPath);
    }
internal void WallpaperClear_Click(object sender, RoutedEventArgs e)
    {
        _host.Settings.UiWallpaperPath = "";
        _host.Settings.UiWallpaperCleared = true;
        UiWallpaperStore.ClearFiles();
        _host.Settings.Save();
        RefreshWallpaperUi();
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : ThemeService.Current;
        ThemeService.Apply(themeId, this, null);
    }

    /// <summary>
    /// 主题项：<c>ui:ComboBox</c> 的选中项按 ToString 显示（不走 ItemTemplate），
    /// 与 <see cref="LanguageOption"/> 一致地重写，避免出现「ThemeListItem { Id = Dark, … }」。
    /// </summary>
    private sealed record ThemeListItem(string Id, string Display)
    {
        public override string ToString() => Display ?? Id;
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowRoundedShadow();
        InitTray();
        WireMessageInbox();
        // 先挂上面包屑再本地化/刷主题色，避免未入树时 FindResource 抛错
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        PageNetwork.DeviceInventoryList.ItemsSource = _deviceInventory;
        PageNetwork.NetworkBreadcrumbHost.Children.Clear();
        PageNetwork.NetworkBreadcrumbHost.Children.Add(_networkBreadcrumb);
        _networkBreadcrumb.SegmentClicked -= OnNetworkBreadcrumbClick;
        _networkBreadcrumb.SegmentClicked += OnNetworkBreadcrumbClick;
        LoadUiFromSettings();
        PageBasic.MachineMatrix.ItemsSource = _slots;
        PageTransfer.TransferList.ItemsSource = _host.Transfers.Items;
        RefreshNetworkBreadcrumb();
        RefreshNics();
        RefreshDiscovery();
        // 等可视化树就绪后再应用行列，避免 2×2 切换时图标丢失
        _ = Dispatcher.BeginInvoke(() =>
        {
            ApplyLayoutGrid();
        }, System.Windows.Threading.DispatcherPriority.Loaded);

        // BeginInvoke：避免网络线程 Sync Invoke 卡在 UI 刷新上，拖死信令/中继建连
        _host.StatusMessage += msg => Dispatcher.BeginInvoke(() => StatusText.Text = msg);
        // 后台先起网络时，订阅前推送的状态会错过事件；这里回放最近一条，避免状态条空白
        Dispatcher.BeginInvoke(() =>
        {
            PlatformLabel.Text = _host.PlatformBanner;
            StatusText.Text = string.IsNullOrWhiteSpace(_host.LastStatus)
                ? Loc.T("Status.Ready")
                : _host.LastStatus;
        });
        _host.ProjectionUserNotice += msg => Dispatcher.Invoke(() =>
            MessageBox.Show(this, msg, "投影", MessageBoxButton.OK, MessageBoxImage.Warning));
        _host.ScreenExtend.HostSessionReady += () => Dispatcher.Invoke(() =>
        {
            RefreshTitleProjectButton();
            RefreshDiscovery();
        });
        _host.ScreenExtend.SinkSessionReady += peer => Dispatcher.Invoke(() =>
        {
            RememberDeviceProjectMediaPeer(peer);
            RefreshTitleProjectButton();
            RefreshDiscovery();
        });
        _host.ScreenExtend.SessionEnded += peer => Dispatcher.Invoke(() =>
        {
            RefreshTitleProjectButton();
            OnDeviceProjectSessionEnded(peer);
        });
        _host.ScreenExtend.RelayChanged += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshTitleProjectButton();
            RefreshDiscovery();
        });
        RefreshTitleProjectButton();
        AppLog.Changed += () => Dispatcher.Invoke(() =>
        {
            // 仅在「实时」页增量追加，避免整表重绑闪烁回顶
            if (IsLogPageActive && IsLogLiveMode())
                RefreshLogPageLive();
        });
        PageLog.LogList.ItemsSource = _logItems;
        ProgramService.Instance.Catalog.Changed += () => Dispatcher.BeginInvoke(RefreshProgramsPage);
        RegisterToolUiBridge();
        ToolService.Instance.Catalog.Changed += () => Dispatcher.BeginInvoke(RefreshToolsPage);
        ToolService.Instance.InstallProgress.Changed += () => Dispatcher.BeginInvoke(RefreshToolsPage);
        ToolService.Instance.Workspace.Changed += () => Dispatcher.BeginInvoke(RefreshToolsWorkspace);
        foreach (var module in ToolService.Instance.Host.All)
            module.StateChanged += () => Dispatcher.BeginInvoke(RefreshToolsPage);
        _host.Connections.PeerLinkChanged += OnPeerLinkChanged;
        // 卡片状态不能只靠 PeerLinkChanged：链路可能由对端先建立、或事件键是 dev:{id} 而槽位存显示名，
        // 一旦漏一次卡片就永久停在「未连接」。这里每 2 秒按槽位绑定的身份键重取一次，显示跟着真实链路走。
        _slotStatusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _slotStatusTimer.Tick += (_, _) => RefreshSlotLinkStatuses();
        _slotStatusTimer.Start();
        // 发现表高频更新：合并到 UI 队列，避免 Clear/Add 与 ListBox 枚举重入抛 Collection was modified
        _host.Connections.Discovery.PeersUpdated += _ => QueueDiscoveryRefresh();
        _host.Connections.ConnectionEndpointsChanged += () => Dispatcher.BeginInvoke(QueueDiscoveryRefresh);
        _host.LayoutSyncedFromPeer += OnLayoutSyncedFromPeer;
        _host.BehaviorSyncedFromPeer += OnBehaviorSyncedFromPeer;
        _host.RemoteBindingSyncedFromPeer += OnRemoteBindingSyncedFromPeer;
        _host.SecurityKeySyncedFromPeer += OnSecurityKeySyncedFromPeer;
        // 任何路径把设置写盘后都视为新基线：控件直改设置对象（连接配置行、拖拽加机器等）不会漏判
        _host.Settings.Saved += s => _settingsBaseline = SettingsSnapshot.Capture(s);

        _host.Clipboard.Start(this);
        await _host.StartAsync();

        // 开机自启：隐藏到托盘，后台已自动连接（构造时已 Hidden，此处再 Hide 一次兜底）
        if (AutoStartHelper.IsAutostartLaunch(Environment.GetCommandLineArgs()))
        {
            StatusText.Text = Loc.T("Status.AutoStarted", $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}");
            ShowInTaskbar = false;
            Hide();
        }

        if (_host.Settings.CheckUpdatesOnStartup)
            _ = CheckUpdatesOnStartupQuietAsync();

        // 非管理员点「重置服务」后提权重启：自动继续重置
        if (WindowsElevation.HasArg(WindowsElevation.ResetGuardArg)
            && FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
            _ = RunHelpResetServiceAsync(promptElevate: false);
    }

    private async Task CheckUpdatesOnStartupQuietAsync()
    {
        try
        {
            var result = await _helpUpdater.CheckAsync().ConfigureAwait(true);
            if (result is { Success: true, UpdateAvailable: true })
            {
                StatusText.Text = $"发现新版本 {result.RemoteVersion}，可在「帮助」中自动更新";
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

    /// <summary>启动即挂托盘并登记让位。登录前实例可能走不到 OnLoaded，不能等主窗 Loaded。</summary>
    internal void EnsureStartupHosted()
    {
        EnsurePrelogonHandoff();
        if (!AutoStartHelper.IsAutostartLaunch(Environment.GetCommandLineArgs()))
            return;

        InitTray();
        if (!AutoStartHelper.IsPrelogonLaunch(Environment.GetCommandLineArgs()))
            ScheduleNotifyIconRetry();
    }

    private void InitTray()
    {
        if (_desktopTray != null)
            return;

        if (_tray != null)
        {
            try { _tray.Visible = true; } catch { /* ignore */ }
            return;
        }

        _trayIcon ??= LoadAppIcon();
        _tray = new WinForms.NotifyIcon
        {
            Text = Loc.T("Tray.Tip"),
            Visible = true,
            Icon = _trayIcon ?? System.Drawing.SystemIcons.Application
        };
        _tray.DoubleClick += (_, _) => ShowFromTray();
        // 不用 WinForms ContextMenuStrip（圆角/系统样式难控）；改用 WPF 直角投影菜单
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button != WinForms.MouseButtons.Right) return;
            Dispatcher.BeginInvoke(new Action(ShowTrayContextMenu));
        };
    }

    /// <summary>登录后 Explorer 托盘可能尚未就绪，隔几秒把图标再显示一次。</summary>
    private void ScheduleNotifyIconRetry()
    {
        try { _trayAfterLogonRetry?.Stop(); } catch { /* ignore */ }
        var left = 3;
        _trayAfterLogonRetry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _trayAfterLogonRetry.Tick += (_, _) =>
        {
            left--;
            try { InitTray(); } catch { /* ignore */ }
            if (left > 0) return;
            try { _trayAfterLogonRetry?.Stop(); } catch { /* ignore */ }
            _trayAfterLogonRetry = null;
        };
        _trayAfterLogonRetry.Start();
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private int _prelogonHandoffArmed;

    /// <summary>登录前让位只登记一次。构造阶段就要挂上，不能等 OnLoaded。</summary>
    private void EnsurePrelogonHandoff()
    {
        if (Interlocked.Exchange(ref _prelogonHandoffArmed, 1) != 0)
            return;

        if (AutoStartHelper.IsPrelogonLaunch(Environment.GetCommandLineArgs()))
        {
            ConsoleSessionWatcher.WhenLoggedOn(BeginYieldPrelogonToUserApp);
            return;
        }

        if (!ConsoleSessionWatcher.IsCurrentSessionLoggedOn())
            ConsoleSessionWatcher.WhenLoggedOn(() => PostToUi(RebuildTrayAfterLogon));
    }

    /// <summary>登录后让位：先投到 UI 线程，若主窗泵不动则由后台兜底强制退出。</summary>
    private void BeginYieldPrelogonToUserApp()
    {
        try { _host.SkipDisarmOnDispose = true; } catch { /* ignore */ }
        PostToUi(() => _ = YieldPrelogonToUserAppAsync());
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(2500).ConfigureAwait(false); }
            catch { /* ignore */ }
            try { Environment.Exit(0); } catch { /* ignore */ }
        });
    }

    private void PostToUi(Action action)
    {
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher;
            if (dispatcher.CheckAccess())
                action();
            else
                dispatcher.BeginInvoke(action);
        }
        catch
        {
            try { action(); } catch { /* ignore */ }
        }
    }

    /// <summary>登录前会话宿主退出，把座位让给随后启动的用户主程序。</summary>
    private async Task YieldPrelogonToUserAppAsync()
    {
        try
        {
            _host.SkipDisarmOnDispose = true;
            DisposeTray();
            AppLog.Info("用户已登录：登录前会话宿主退出，改由当前用户身份的主程序接管");
            var dispose = _host.DisposeAsync().AsTask();
            await Task.WhenAny(dispose, Task.Delay(2000)).ConfigureAwait(true);
        }
        catch
        {
            // 让位失败时仍尽量退出，避免占着端口
        }

        try { System.Windows.Application.Current?.Shutdown(); } catch { /* ignore */ }
        try { Environment.Exit(0); } catch { /* ignore */ }
    }

    /// <summary>
    /// 登录前实例若仍留在本进程：把托盘和穿边接到用户桌面。
    /// </summary>
    private void RebuildTrayAfterLogon()
    {
        try
        {
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
        }
        catch
        {
            // 旧图标清理失败不影响重建
        }

        _trayIcon ??= LoadAppIcon();
        _desktopTray ??= new FlyScreen.Tray.InteractiveDesktopTrayHost();
        _desktopTray.Show(_trayIcon, ShowFromTray, ShowTrayContextMenu, Dispatcher);

        try { _host.Input.RestartAfterLogon(); }
        catch (Exception ex) { AppLog.Warn("登录后重接穿边钩子失败：" + ex.Message); }

        AppLog.Info("用户已登录：托盘与穿边已接到用户桌面，程序仍以同一进程在线");
        ScheduleTrayAfterLogonRetry();
    }

    /// <summary>登录瞬间 Explorer 可能尚未就绪，隔几秒再挂一次托盘。</summary>
    private void ScheduleTrayAfterLogonRetry()
    {
        try { _trayAfterLogonRetry?.Stop(); } catch { /* ignore */ }
        var left = 3;
        _trayAfterLogonRetry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _trayAfterLogonRetry.Tick += (_, _) =>
        {
            left--;
            try
            {
                _desktopTray?.Show(_trayIcon, ShowFromTray, ShowTrayContextMenu, Dispatcher);
            }
            catch { /* ignore */ }

            if (left > 0) return;
            try { _trayAfterLogonRetry?.Stop(); } catch { /* ignore */ }
            _trayAfterLogonRetry = null;
        };
        _trayAfterLogonRetry.Start();
    }

    private void ShowTrayContextMenu()
    {
        var s = _host.Settings;
        var machines = TraySwitchMenu.BuildItems(s)
            .Select(x => (x.Label, (Action)(() => TraySwitchToMachine(x.MachineName))))
            .ToList();
        var tools = TrayToolsMenu.BuildItems()
            .Select(x =>
            {
                var toolId = x.ToolId;
                return (x.Label, (Action)(() => LaunchTrayToolShortcut(toolId)),
                    ToolIconImageFactory.TryGet(x.IconKey));
            })
            .ToList();
        var peers = TrayLockMenu.BuildItems(s, _host.Connections);
        var lockMachines = peers
            .Select(x =>
            {
                var name = x.MachineName;
                return (x.Label, (Action)(() =>
                    TrayLockMenu.LockMachine(_host.Connections, name, WindowsScreenLock.TryLock,
                        TrayLockMenu.GetTurnOffDisplay(s))));
            })
            .ToList();
        var unlockMachines = peers
            .Select(x =>
            {
                var name = x.MachineName;
                return (x.Label, (Action)(() => TrayUnlockMachine(name)));
            })
            .ToList();
        var shutdownMachines = peers
            .Select(x =>
            {
                var name = x.MachineName;
                return (x.Label, (Action)(() =>
                    TrayLockMenu.ShutdownMachine(_host.Connections, name, WindowsScreenShutdown.TryShutdown)));
            })
            .ToList();
        TrayContextMenuWindow.ShowNearCursor(
            onOpen: ShowFromTray,
            onReconnect: () => _ = _host.Connections.ReconnectNowAsync(),
            onProject: () => _ = OpenProjectionFromUiAsync(),
            projectPhase: ProjectionUi.Resolve(_host.ScreenExtend),
            onAbout: () =>
            {
                ShowFromTray();
                ShowPage(5);
            },
            onExit: ExitApp,
            switchMachines: machines,
            disableLabel: TraySwitchMenu.DisableLabel(s.SwitchHotkeyMode == 2),
            onToggleDisable: ToggleTraySwitchHotkeyDisable,
            toolShortcuts: tools,
            lockMachines: lockMachines,
            onLockAll: () => TrayLockMenu.LockAll(s, _host.Connections, WindowsScreenLock.TryLock,
                TrayLockMenu.GetTurnOffDisplay(s)),
            unlockMachines: unlockMachines,
            onUnlockAll: TrayUnlockAll,
            shutdownMachines: shutdownMachines,
            onShutdownAll: TrayShutdownAll,
            lockTurnOffDisplay: TrayLockMenu.GetTurnOffDisplay(s),
            onLockTurnOffDisplayChanged: v => TrayLockMenu.SetTurnOffDisplay(s, v));
    }

    private void TrayUnlockAll() => TrayUnlockMachine(null);

    private void TrayUnlockMachine(string? machineName)
    {
        // 托盘菜单刚 Close：下一帧再跑，避免与托盘 Deactivated 抢焦点
        Dispatcher.BeginInvoke(new Action(() => _ = TrayUnlockAsync(machineName)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private async Task TrayUnlockAsync(string? onlyMachineName)
    {
        try
        {
            await TrayLockMenu.UnlockAllWithRetryAsync(
                _host.Settings,
                _host.Connections,
                MachineUnlockCredentialStore.Shared,
                missing => Task.FromResult(UnlockPasswordsDialog.Prompt(missing)),
                onlyMachineName: onlyMachineName,
                isLocalLocked: () => FlyScreen.LockInput.LockScreenSession.IsLocked,
                unlockLocal: WindowsScreenUnlock.TryUnlock).ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }
    }

    private void TrayShutdownAll()
        => TrayLockMenu.ShutdownAll(_host.Settings, _host.Connections, WindowsScreenShutdown.TryShutdown);

    private void LaunchTrayToolShortcut(string toolId)
    {
        ShowFromTray();
        ShowPage(9);
        var row = TrayToolsMenu.ResolveRow(toolId);
        if (row == null) return;
        _ = HandleToolActionAsync(row, primary: true);
    }

    private void TraySwitchToMachine(string machineName)
    {
        if (TraySwitchMenu.EnsureSwitchHotkeyEnabled(_host.Settings))
        {
            ApplySwitchHotkeyRadiosFromSettings();
            _ = _host.BroadcastBehaviorSyncAsync();
        }

        _host.Input.TrySwitchToMachine(machineName);
    }

    private void ToggleTraySwitchHotkeyDisable()
    {
        TraySwitchMenu.ToggleSwitchHotkeyDisabled(_host.Settings);
        ApplySwitchHotkeyRadiosFromSettings();
        _ = _host.BroadcastBehaviorSyncAsync();
    }

    private void ApplySwitchHotkeyRadiosFromSettings()
    {
        var mode = _host.Settings.SwitchHotkeyMode;
        PageSettings.HotF.IsChecked = mode == 0;
        PageSettings.HotNum.IsChecked = mode == 1;
        PageSettings.HotOff.IsChecked = mode == 2;
    }

    private void ApplyTrayLocalized()
    {
        if (_tray != null)
            _tray.Text = Loc.T("Tray.Tip");
    }
internal void ToolsCatalogHost_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyToolsWrapColumns();

    /// <summary>对齐 Maui-Win：≥400 至少两列，更宽按 240 槽加列；列表置顶不垂直居中。</summary>
    private void ApplyToolsWrapColumns()
    {
        if (PageTools.ToolsCatalogHost == null || PageTools.ToolsList == null) return;
        var host = PageTools.ToolsCatalogHost.ActualWidth;
        if (host < 80) return;
        const double minCardSlot = 240;
        var byWidth = Math.Max(1, (int)Math.Floor(host / minCardSlot));
        var cols = host >= 400 ? Math.Max(2, byWidth) : byWidth;
        PageTools.ToolsList.VerticalAlignment = System.Windows.VerticalAlignment.Top;
        PageTools.ToolsList.ApplyTemplate();
        PageTools.ToolsList.UpdateLayout();
        var grid = FindVisualChild<UniformGrid>(PageTools.ToolsList);
        if (grid == null) return;
        if (grid.Columns != cols)
            grid.Columns = cols;
        var count = PageTools.ToolsList.Items?.Count ?? 0;
        var rows = Math.Max(1, (int)Math.Ceiling(count / (double)Math.Max(1, cols)));
        if (grid.Rows != rows)
            grid.Rows = rows;
        // 与 Maui 卡片间距一致：行列间距由卡片 Margin=6 承担；置顶避免单元格被拉高后卡片悬空
        grid.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
        grid.VerticalAlignment = System.Windows.VerticalAlignment.Top;
    }

    private void RefreshToolsWorkspace()
    {
        if (PageTools.ToolsWorkspaceNavPanel == null || PageTools.ToolsCatalogHost == null || PageTools.ToolsWorkspaceHost == null)
            return;

        var ws = ToolService.Instance.Workspace;
        var hasTabs = ws.HasOpenTabs;
        if (PageTools.ToolsHelpBtn != null)
            PageTools.ToolsHelpBtn.Visibility = hasTabs && !ws.IsShowingCatalog ? Visibility.Collapsed : Visibility.Visible;
        PageTools.ToolsHintText.Visibility = Visibility.Collapsed;
        PageTools.ToolsTitleText.Visibility = hasTabs ? Visibility.Collapsed : Visibility.Visible;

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

        PageTools.ToolsWorkspaceNavPanel.Children.Clear();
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
            PageTools.ToolsWorkspaceNavPanel.Children.Add(_toolsBreadcrumb);
        }

        var showCatalog = ws.IsShowingCatalog || !hasTabs;
        if (PageTools.ToolsShortcutHost != null)
            PageTools.ToolsShortcutHost.Visibility = showCatalog ? Visibility.Visible : Visibility.Collapsed;

        if (showCatalog)
        {
            PageTools.ToolsCatalogHost.Visibility = Visibility.Visible;
            PageTools.ToolsWorkspaceHost.Visibility = Visibility.Collapsed;
            // 有打开页签时保留 Content：视频墙画中画等浮窗依赖工具页未卸载。
            if (!hasTabs
                || (!string.IsNullOrEmpty(_toolsWorkspaceContentToolId)
                    && !ws.OpenTabs.Any(t =>
                        string.Equals(t.ToolId, _toolsWorkspaceContentToolId, StringComparison.OrdinalIgnoreCase))))
            {
                PageTools.ToolsWorkspaceHost.Content = null;
                _toolsWorkspaceContentToolId = null;
            }
        }
        else
        {
            PageTools.ToolsCatalogHost.Visibility = Visibility.Collapsed;
            PageTools.ToolsWorkspaceHost.Visibility = Visibility.Visible;
            var activeId = ws.ActiveToolId;
            if (string.IsNullOrEmpty(activeId))
                return;

            ToolService.Instance.RefreshToolUiContributors();
            object? content = null;
            try
            {
                content = ToolService.Instance.CreateWorkspaceContent(activeId);
            }
            catch (Exception ex)
            {
                content = new System.Windows.Controls.TextBlock
                {
                    Text = Loc.T("Tool.Workspace.LoadFailed", ex.Message),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8),
                    FontSize = 13,
                    Foreground = TryFindResource("Muted") as System.Windows.Media.Brush
                                 ?? System.Windows.Media.Brushes.Gray
                };
            }

            if (content == null)
            {
                content = new System.Windows.Controls.TextBlock
                {
                    Text = Loc.T("Tool.Workspace.NoUi"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8),
                    FontSize = 13,
                    Foreground = TryFindResource("Muted") as System.Windows.Media.Brush
                                 ?? System.Windows.Media.Brushes.Gray
                };
            }

            if (PageTools.ToolsWorkspaceHost.Content == null
                || PageTools.ToolsWorkspaceHost.Content.GetType() != content.GetType())
            {
                PageTools.ToolsWorkspaceHost.Content = content;
            }

            _toolsWorkspaceContentToolId = activeId;

            // 工具控件常自带一份 WpfTheme；打开后再同步色板，避免滚动条仍用浅色令牌
            if (PageTools.ToolsWorkspaceHost.Content is FrameworkElement toolRoot)
            {
                void SyncToolTheme(object? _, RoutedEventArgs __)
                {
                    toolRoot.Loaded -= SyncToolTheme;
                    ThemeService.SyncSubtree(toolRoot);
                }

                if (toolRoot.IsLoaded)
                    ThemeService.SyncSubtree(toolRoot);
                else
                    toolRoot.Loaded += SyncToolTheme;
            }
        }
    }

    private System.Windows.Point _toolDragStart;
    private ToolCardRow? _toolDragRow;
    private bool _toolDragStarted;
internal void ToolCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ToolCardRow row }) return;
        if (IsDescendantOfButton(e.OriginalSource as DependencyObject, sender as DependencyObject))
            return;
        _toolDragStart = e.GetPosition(this);
        _toolDragRow = row;
        _toolDragStarted = false;
    }
internal async void ToolCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ToolCardRow row }) return;
        if (IsDescendantOfButton(e.OriginalSource as DependencyObject, sender as DependencyObject))
            return;
        if (_toolDragStarted) return;
        if (e.ClickCount != 1) return;
        await HandleToolActionAsync(row, primary: true);
        _toolDragRow = null;
    }
internal void ToolCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _toolDragRow == null) return;
        if (sender is not FrameworkElement fe) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _toolDragStart.X) < 8 && Math.Abs(pos.Y - _toolDragStart.Y) < 8)
            return;
        if (!_toolDragRow.IsInstalled) return;
        _toolDragStarted = true;
        var data = new System.Windows.DataObject(System.Windows.DataFormats.StringFormat, _toolDragRow.Id);
        DragDrop.DoDragDrop(fe, data, DragDropEffects.Copy);
        _toolDragRow = null;
    }
internal void ToolCard_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Border card) return;
        if (TryFindResource("Blue") is System.Windows.Media.Brush blue)
            card.BorderBrush = blue;
        SetToolCardHoverWash(card, visible: true);
    }
internal void ToolCard_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Border card) return;
        if (TryFindResource("Line") is System.Windows.Media.Brush line)
            card.BorderBrush = line;
        SetToolCardHoverWash(card, visible: false);
    }

    private static void SetToolCardHoverWash(Border card, bool visible)
    {
        if (card.Child is not Grid root) return;
        foreach (var child in root.Children)
        {
            if (child is Border { Tag: "ToolCardHoverWash" } wash)
            {
                wash.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                break;
            }
        }
    }

    private static bool IsDescendantOfButton(DependencyObject? source, DependencyObject? stop)
    {
        for (var p = source; p != null && p != stop; p = VisualTreeHelper.GetParent(p))
        {
            if (p is System.Windows.Controls.Button)
                return true;
        }

        return false;
    }

    private ToolCardRow? ResolveToolCardRow(FrameworkElement fe)
    {
        if (fe.DataContext is ToolCardRow row)
            return row;
        if (fe.Tag is ToolCardRow tagged)
            return tagged;
        for (DependencyObject? p = fe; p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is FrameworkElement { Tag: ToolCardRow r })
                return r;
        }

        return null;
    }
internal void ToolCardMore_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 在 Preview 阶段直接弹菜单：Handled 会阻断 Button.Click，故不能只靠 Click
        e.Handled = true;
        if (sender is not FrameworkElement fe) return;
        var row = ResolveToolCardRow(fe);
        if (row == null) return;
        OpenToolCardMenu(fe, row);
    }
internal void ToolCardMore_Click(object sender, RoutedEventArgs e)
    {
        // Preview 已处理时通常不会到此；保留作兜底
        if (sender is not FrameworkElement fe) return;
        var row = ResolveToolCardRow(fe);
        if (row == null) return;
        OpenToolCardMenu(fe, row);
        e.Handled = true;
    }

    private void OpenToolCardMenu(FrameworkElement? placementTarget, ToolCardRow row)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        if (TryFindResource("ToolCardContextMenu") is Style menuStyle)
            menu.Style = menuStyle;
        if (TryFindResource("ToolCardMenuItem") is Style itemStyle)
            menu.ItemContainerStyle = itemStyle;

        if (placementTarget != null)
        {
            menu.PlacementTarget = placementTarget;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.VerticalOffset = 2;
            // 挂到按钮上，避免游离 ContextMenu 在部分主题下不显示
            placementTarget.ContextMenu = menu;
        }

        void AddItem(string header, RoutedEventHandler onClick)
        {
            var item = new System.Windows.Controls.MenuItem { Header = header };
            item.Click += onClick;
            menu.Items.Add(item);
        }

        if (row.IsLocalProgram)
        {
            if (row.CanStart)
                AddItem(Loc.T("Tool.Start"), async (_, _) => await HandleToolActionAsync(row, primary: true));
            AddItem(Loc.T("Tool.Shortcut.DragHere"), (_, _) =>
            {
                ToolService.Instance.Shortcuts.TryAppend(row.Id);
                RefreshToolsShortcuts();
            });
            AddItem(Loc.T("Tool.Remove"), async (_, _) => await HandleToolActionAsync(row, primary: false));
        }
        else if (!row.IsInstalled)
        {
            AddItem(Loc.T("Tool.Install"), async (_, _) => await HandleToolActionAsync(row, primary: true));
        }
        else
        {
            if (row.CanStart)
                AddItem(Loc.T("Tool.Start"), async (_, _) => await HandleToolActionAsync(row, primary: true));

            foreach (var contrib in ToolService.Instance.GetMenuContributions(row))
            {
                var actionId = contrib.ActionId;
                AddItem(contrib.Label, async (_, _) =>
                {
                    await ToolService.Instance.InvokeMenuAsync(row.Id, actionId);
                    RefreshToolsPage();
                });
            }

            if (row.SecondaryEnabled || row.IsInstalled)
                AddItem(Loc.T("Tool.Uninstall"), async (_, _) => await HandleToolActionAsync(row, primary: false));
        }

        if (menu.Items.Count == 0) return;
        menu.IsOpen = true;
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
                        StatusText.Text = message;
                    if (!ok && !string.IsNullOrWhiteSpace(message))
                        MessageBox.Show(this, message, Loc.T("Tool.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    var r = ToolService.Instance.RemoveLocalProgram(row.Id);
                    StatusText.Text = r.Message;
                    RefreshToolsPage();
                }
                return;
            }

            if (!row.IsInstalled && primary)
            {
                if (row.IsInstalling) return;
                var r = await ToolService.Instance.InstallAsync(row.Id);
                if (r.Success)
                    StatusText.Text = r.Message;
                else
                    MessageBox.Show(this, r.Message, Loc.T("Tool.Install"), MessageBoxButton.OK, MessageBoxImage.Warning);
                RefreshToolsPage();
                return;
            }

            if (!primary && row.IsInstalled)
            {
                var r = await ToolService.Instance.UninstallAsync(row.Id);
                if (r.Success)
                    StatusText.Text = r.Message;
                else
                    MessageBox.Show(this, r.Message, Loc.T("Tool.Uninstall"), MessageBoxButton.OK, MessageBoxImage.Warning);
                RefreshToolsPage();
                return;
            }

            if (primary)
            {
                var (ok, message) = await ToolService.Instance.PrimaryAsync(row, fromMenu);
                if (!string.IsNullOrWhiteSpace(message))
                    StatusText.Text = message;
                if (!ok && !string.IsNullOrWhiteSpace(message))
                    MessageBox.Show(this, message, Loc.T("Tool.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                RefreshToolsPage();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("Tool.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
internal void NewKey_Click(object sender, RoutedEventArgs e)
    {
        SetSecurityKey(AppSettings.GenerateKey());
        PageSecurity.SecurityKeyBox.IsRevealed = true;
    }
internal async void SyncKey_Click(object sender, RoutedEventArgs e)
    {
        var s = _host.Settings;
        var prevKey = s.SecurityKey ?? "";
        ApplySettingsFromUi();
        var (ok, msg) = await _host.SyncSecurityKeyAsync();
        if (ok)
            await _host.ApplyNetworkingAsync(s.TcpPort, s.UdpPort, s.PreferredNicId ?? "", s.PreferredLocalIp ?? "", prevKey);
        StatusText.Text = msg;
    }

internal void CopyKey_Click(object sender, RoutedEventArgs e)
    {
        var key = (GetSecurityKey() ?? "").Trim();
        if (string.IsNullOrEmpty(key))
        {
            StatusText.Text = Loc.T("Sec.CopyEmpty");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(key);
            StatusText.Text = Loc.T("Sec.CopyOk");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private string GetSecurityKey() => PageSecurity.SecurityKeyBox.Password;

    /// <summary>界面未装入密钥时保留已保存值。只有首次安装和用户点「生成新密钥」才换密钥。</summary>
    private void ApplySecurityKeyFromUi(AppSettings s)
    {
        var uiKey = (GetSecurityKey() ?? "").Trim();
        if (uiKey.Length == 0 && !string.IsNullOrWhiteSpace(s.SecurityKey))
            return;
        s.SecurityKey = uiKey;
    }

    private void SetSecurityKey(string key) => PageSecurity.SecurityKeyBox.Password = key ?? "";
internal async void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        var s = _host.Settings;
        var prevTcp = s.TcpPort;
        var prevUdp = s.UdpPort;
        var prevNic = s.PreferredNicId ?? "";
        var prevIp = s.PreferredLocalIp ?? "";
        var prevKey = s.SecurityKey ?? "";
        var prevBrowser = s.BrowserPort;
        ApplySettingsFromUi();
        await _host.ApplyNetworkingAsync(prevTcp, prevUdp, prevNic, prevIp, prevKey);
        await ApplyBrowserGatewayPortIfChangedAsync(prevBrowser);
        StatusText.Text = "正在重新连接…";
    }
internal void RefreshNics_Click(object sender, RoutedEventArgs e) => RefreshNics();

    private void RefreshNics()
    {
        var nics = NicService.ListSelectableIpv4Nics();
        PageNetwork.NicCombo.ItemsSource = nics;
        var preferred = NicService.ResolvePreferred(_host.Settings.PreferredNicId, _host.Settings.PreferredLocalIp);
        if (preferred != null)
            PageNetwork.NicCombo.SelectedItem = nics.FirstOrDefault(n => n.Id == preferred.Id && n.IPv4 == preferred.IPv4)
                                    ?? nics.FirstOrDefault();
        else if (nics.Count > 0)
            PageNetwork.NicCombo.SelectedIndex = 0;
    }

    private void RefreshListeningStatusLabel()
    {
        var endpoint = $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}";
        var text = StatusText.Text ?? "";
        if (text.Contains(endpoint, StringComparison.Ordinal)
            || text.Contains(_host.Connections.BindIp, StringComparison.Ordinal))
            StatusText.Text = Loc.T("Status.Listening", endpoint);
    }
internal async void RefreshDiscovery_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = Loc.T("Net.RefreshDiscovery");
        try
        {
            // 先测连通状态；再突发广播 + 握手学名（写入发现表，不进「远程」行）
            await RevalidateEndpointsAsync().ConfigureAwait(true);
            await _host.Connections.RefreshDiscoveryProbeAsync().ConfigureAwait(true);
        }
        catch
        {
            // 探测失败仍刷新清单
        }

        RefreshDiscovery();
        StatusText.Text = Loc.T("Net.DeviceMgmtTitle") + " · " + Loc.T("Net.RefreshDiscovery");
    }

    /// <summary>历史设备页只重算台账在线状态，不发起发现扫描。</summary>
    private void RefreshHistory()
    {
        RefreshDiscovery();
        ApplyDeviceListSource();
    }

    private void QueueDiscoveryRefresh()
    {
        var gen = Interlocked.Increment(ref _discoveryRefreshQueued);
        _ = Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(DiscoveryService.UiSettleMs).ConfigureAwait(true);
            if (gen != _discoveryRefreshQueued) return;
            RefreshDiscovery();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// 设备清单重建：同一帧内多次触发（一次握手会连发出入站两条 PeerLinkChanged）只跑一次，
    /// 真正重建推迟到 Background 优先级，避免在建连风暴里反复重建卡片与图标。
    /// </summary>
    private void RefreshDiscovery()
    {
        if (_refreshDiscoveryScheduled)
        {
            _refreshDiscoveryPending = true;
            return;
        }

        _refreshDiscoveryScheduled = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _refreshDiscoveryScheduled = false;
            RefreshDiscoveryNow();
        }));
    }

    private void RefreshDiscoveryNow()
    {
        if (_refreshDiscoveryRunning)
        {
            _refreshDiscoveryPending = true;
            return;
        }

        _refreshDiscoveryRunning = true;
        try
        {
            do
            {
                _refreshDiscoveryPending = false;
                RefreshDiscoveryCore();
            } while (_refreshDiscoveryPending);
        }
        finally
        {
            _refreshDiscoveryRunning = false;
        }
    }

    private void RefreshDiscoveryCore()
    {
        foreach (var slot in _slots.Where(s => s.Enabled && !s.IsLocal).ToList())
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
            _host.Connections.BuildPeerPathContext(),
            DeviceLedger.Current);

        // 设备管理只列本机发现的数据（台账离线行归「历史设备」，布局槽位占位不是本机发现，也不列）
        var live = items.Where(i => !i.IsHistorical && !i.IsSlotOnly).ToList();
        var filtered = _devFilterIndex <= 0
            ? live
            : live.Where(i => i.MatchesDeviceFilter(_devFilterIndex)).ToList();
        foreach (var item in filtered)
            item.RestrictChannelRows(_devFilterIndex);

        DeviceInventoryItem.ReplaceIfChanged(_deviceInventory, filtered);
        // 历史设备：只读台账。在线与否按设备管理当前清单判定，不受本页筛选影响。
        DeviceInventoryItem.ReplaceIfChanged(_deviceHistory, DeviceLedger.Current.History(live));
        ApplyDeviceListSource();

        // 兼容：旧 PageNetwork.DiscoveryList 仍可被其它路径引用（已折叠）
        if (PageNetwork.DiscoveryList != null)
            PageNetwork.DiscoveryList.ItemsSource = UnusedDiscoveredPeers();
    }

    /// <summary>设备管理发起的投影源（可多路；含投到布局内其它电脑时本机未必在会话中）。</summary>
}

