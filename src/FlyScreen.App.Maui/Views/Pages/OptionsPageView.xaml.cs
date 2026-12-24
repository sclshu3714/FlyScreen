using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using FlyScreen.AppMaui;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.AppMaui.Views.Pages;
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
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using System.Collections.ObjectModel;
using System.Text;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class OptionsPageView : ScrollView
{
    public OptionsPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private int _scrollTopGuardToken;
#if WINDOWS
    private bool _scrollGuardUserInputHooked;
#endif
    private void NotifyInject_Changed(object? sender, CheckedChangedEventArgs e) => Host?.PageTransfer.NotifyInject_Changed(sender, e);
    private void A11yInject_Changed(object? sender, CheckedChangedEventArgs e) => Host?.PageTransfer.A11yInject_Changed(sender, e);
    private MauiAppHost? Services => Host?.Services;

    /// <summary>当前主题 Id（选择器优先，其次全局当前主题）。</summary>
    internal string SelectedThemeId =>
        ThemePicker.SelectedItem is ThemeListItem ti ? ti.Id : MauiThemeService.Current;

    internal void BindThemePicker(string? selectedId)
    {
        var items = MauiThemeService.Options
            .Select(t => new ThemeListItem(t.Id, Loc.T(t.DisplayLocKey)))
            .ToList();
        ThemePicker.ItemsSource = items;
        ThemePicker.SelectedItem = items.FirstOrDefault(i =>
                                       string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                                   ?? items.FirstOrDefault();
    }

    internal void RefreshThemePickerLabels()
    {
        var id = ThemePicker.SelectedItem is ThemeListItem cur ? cur.Id : MauiThemeService.Current;
        BindThemePicker(id);
    }

    internal void ThemePicker_SelectedIndexChanged(object? sender, EventArgs e)
        => RefreshWallpaperUi();

    internal void RefreshWallpaperUi()
    {
        if (WallpaperPanel == null || WallpaperPathText == null) return;
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti ? ti.Id : MauiThemeService.Current;
        WallpaperPanel.IsVisible = MauiThemeService.SupportsWallpaper(themeId);
        var name = UiWallpaperStore.DisplayName(Services!.Settings.UiWallpaperPath);
        WallpaperPathText.Text = string.IsNullOrEmpty(name) ? Loc.T("Sys.WallpaperNone") : name;
        // 面板显隐后重测高级页高度，避免 Win 禁用滚动时底部按钮落在裁切区外
        Dispatcher.Dispatch(() =>
        {
            OptionsContentRoot?.InvalidateMeasure();
            EnsureOptionsScrollPolicy();
        });
    }


    internal async void WallpaperPick_Clicked(object? sender, EventArgs e)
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
                Host!.SetStatusText(string.Format(Loc.T("Sys.WallpaperImportFail"), err ?? ""));
                return;
            }

            Services!.Settings.UiWallpaperPath = rel;
            Services!.Settings.UiWallpaperCleared = false;
            Services!.Settings.Save();
            RefreshWallpaperUi();
            // 下拉已选自定义但未点「应用」时，Current 可能仍是淡色；以选择器为准立即预览
            var themeId = ThemePicker.SelectedItem is ThemeListItem ti
                ? ti.Id
                : MauiThemeService.Current;
            if (MauiThemeService.SupportsWallpaper(themeId))
                Host!.ApplyTheme(themeId, Services!.Settings.UiWallpaperPath);
        }
        catch (Exception ex)
        {
            Host!.SetStatusText(string.Format(Loc.T("Sys.WallpaperImportFail"), ex.Message));
        }
    }

    internal void WallpaperClear_Clicked(object? sender, EventArgs e)
    {
        Services!.Settings.UiWallpaperPath = "";
        Services!.Settings.UiWallpaperCleared = true;
        UiWallpaperStore.ClearFiles();
        Services!.Settings.Save();
        RefreshWallpaperUi();
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti
            ? ti.Id
            : MauiThemeService.Current;
        Host!.ApplyTheme(themeId, null);
    }

    internal sealed record ThemeListItem(string Id, string Display);
    internal void NewKey_Clicked(object? sender, EventArgs e)
    {
        Host!.PageSecurity.KeyEntry.Password = AppSettings.GenerateKey();
        Host!.PageSecurity.KeyEntry.IsRevealed = true;
    }

    internal async void SyncKey_Clicked(object? sender, EventArgs e)
    {
        var prevKey = Host!._host.Settings.SecurityKey ?? "";
        Host!._host.Settings.SecurityKey = (Host!.PageSecurity.KeyEntry.Password ?? "").Trim();
        Host!._host.Settings.Save();
        var (ok, msg) = await Host!._host.SyncSecurityKeyAsync();
        if (ok)
        {
            await Host!._host.ApplyNetworkingAsync(
                Host!._host.Settings.TcpPort,
                Host!._host.Settings.UdpPort,
                Host!._host.Settings.PreferredNicId ?? "",
                Host!._host.Settings.PreferredLocalIp ?? "",
                prevKey);
        }
        Host!.StatusMarquee.Text = msg;
    }

    internal async void Apply_Clicked(object? sender, EventArgs e)
    {
        // 端口与端点都已由连接配置页视图模型写回设置，这里只读结果
        var tcp = Host!._host.Settings.TcpPort > 0 ? Host!._host.Settings.TcpPort : 15155;
        var udp = Host!._host.Settings.UdpPort > 0 ? Host!._host.Settings.UdpPort : 15156;

        // 必须先采 prev，再写偏好网卡；否则 ApplyNetworking 永远认为网卡未变、不重绑监听
        var prevTcp = Host!._host.Settings.TcpPort;
        var prevUdp = Host!._host.Settings.UdpPort;
        var prevNic = Host!._host.Settings.PreferredNicId ?? "";
        var prevIp = Host!._host.Settings.PreferredLocalIp ?? "";
        var prevKey = Host!._host.Settings.SecurityKey ?? "";

        // 基线在界面加载时取（控件会直接把设置对象改掉），最迟也要在所有写入之前取
        var snapshot = Host!._settingsBaseline ?? SettingsSnapshot.Capture(Host!._host.Settings);

        if (Host!._connConfigVm.SelectedNic is NicInfo nic)
        {
            Host!._host.Settings.PreferredNicId = nic.Id;
            Host!._host.Settings.PreferredLocalIp = nic.IPv4;
        }

        // 防误清：界面行尚未装载时不要把已保存的连接配置写没
        var uiEndpoints = Host!.Endpoints.ToList();
        if (uiEndpoints.Count > 0 || Host!._host.Settings.ConnectionEndpoints.Count == 0)
            Host!._host.Settings.ConnectionEndpoints = uiEndpoints;
        else
            AppLog.Warn($"连接配置：界面无行但设置内有 {Host!._host.Settings.ConnectionEndpoints.Count} 个端点，本次不覆盖");

        var switchMode = HotF.IsChecked == true ? 0 : HotNum.IsChecked == true ? 1 : 2;
        var prevTheme = Host!._host.Settings.UiTheme;
        var theme = SelectedThemeId ?? MauiThemeService.Light;
        var lang = Host!.Nav.ReadSelectedLanguage();

        var prevSlots = Host!._host.Settings.MachineSlots.ToList();
        var newSlots = Host!.PageBasic.Slots.Select(s => s.Name).ToList();
        var prevSet = new HashSet<string>(
            LayoutSlotMerge.NonEmptyNames(prevSlots), StringComparer.OrdinalIgnoreCase);
        var newSet = new HashSet<string>(
            LayoutSlotMerge.NonEmptyNames(newSlots), StringComparer.OrdinalIgnoreCase);
        var removedAny = prevSet.Any(n => !newSet.Contains(n));
        // 只有「真的新增了设备」才走并集合并；仅调整格位是可互换的权威位置信息，走替换同步，
        // 否则对端按并集包里的空位重排，位置会跳回原处
        var layoutMerge = !removedAny && newSet.Count > prevSet.Count;

        var wantAutoStart = AutoStartCheck.IsChecked == true;
        using (var batch = Host!._host.Settings.BeginBatchSave())
        {
            Host!._host.ApplyFromUi(
            Host!.PageSecurity.KeyEntry.Password ?? "",
            newSlots,
            Host!.PageBasic.TwoRow,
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
            ReadEdgeCrossModeUi(),
            Host!.PageBasic.Slots.Select(s => s.DeviceId ?? "").ToList());

            Loc.SetCulture(lang);
            UiWallpaperStore.ApplyThemePolicy(
                Host!._host.Settings,
                MauiThemeService.SupportsWallpaper(theme),
                switchedOntoWallpaperTheme: !MauiThemeService.SupportsWallpaper(prevTheme)
                    && MauiThemeService.SupportsWallpaper(theme));
            Host!._host.Settings.Save();
        }

        // 差异检测：只重刷真正变化的部分，避免每次「应用」都把主线程铺满
        var change = snapshot.Diff(Host!._host.Settings);
        if (change == SettingsChange.None)
        {
            Host!.StatusMarquee.Text = "设置已是最新：即时生效项（如作为中继节点）在勾选时已自动保存并生效，无需再应用";
            return;
        }

        if (change.Has(SettingsChange.Appearance))
        {
            MauiThemeService.Apply(theme, Host!, Host!._host.Settings.UiWallpaperPath);
            RefreshWallpaperUi();
        }

        Host!.PageBasic.ApplyResponsiveLayout(Width);

        if (change.Has(SettingsChange.Language))
        {
            Host!.Nav.LoadUi();
            Host!.Nav.ApplyLocalizedUi();
            if (Host!.PageTools.IsVisible)
                Host!.PageTools.RefreshToolsPage();
            // 本地化会改 Radio 文案；再强制字色（含延迟，避免 WinUI 仍用旧主题前景）
            RefreshOptionsRadioChrome();
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), RefreshOptionsRadioChrome);
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), RefreshOptionsRadioChrome);
        }

        Host!.PageBasic.RebuildMatrix();

        if (change.Has(SettingsChange.Layout))
        {
            if (layoutMerge)
                await Host!._host.BroadcastLayoutMergeAsync();
            else
                await Host!._host.BroadcastLayoutSyncAsync();
        }
        // 默认保持连接；仅端口/网卡/密钥/连接配置变化才重新评估对端
        if (change.Has(SettingsChange.Networking)
            || change.Has(SettingsChange.SecurityKey)
            || change.Has(SettingsChange.Endpoints))
            await Host!._host.ApplyNetworkingAsync(prevTcp, prevUdp, prevNic, prevIp, prevKey);
        if (Host!._host.Platform.SupportsAutoStart
            && Host!._host.Platform.GetAutoStartEnabled() != wantAutoStart)
        {
            Host!.StatusMarquee.Text = wantAutoStart
                ? "开机自启设置失败（需权限登记玄鸟·守护托管）"
                : "关闭开机自启失败";
        }
        else
            Host!.StatusMarquee.Text = Loc.T("Sys.Applied");

        if (change.Has(SettingsChange.Behavior))
            await Host!._host.BroadcastBehaviorSyncAsync();
    }

    public async Task OpenProjectionDialogAsync()
    {
        if (Host!._host.ScreenExtend.IsRelaying)
        {
            await Host!.PageOptions.HandleProjectionTitleClickAsync();
            return;
        }

        if (Host!._host.ScreenExtend.IsActive
            && Host!._host.ScreenExtend.Role == FlyScreen.Services.ScreenExtend.ScreenExtendRole.Sink)
        {
            await Host!.ShowAlertAsync(
                "投影",
                FlyScreen.Services.ScreenExtend.ScreenExtendConflict.DescribeLocalBusy(
                    FlyScreen.Services.ScreenExtend.ScreenExtendRole.Sink,
                    Host!._host.ScreenExtend.Peer),
                "确定");
            return;
        }

        // 无 NavigationPage，避免系统顶栏白条；页内自定义标题 + 居中卡片
        await Navigation.PushModalAsync(new ProjectionDialogPage(Host!._host), animated: true);
#if WINDOWS
        // Modal 会重置 WinUI 标题栏模板为浅色默认 → 跟刷，避免左右两截
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
    }

    internal void PhoneProject_Clicked(object? sender, EventArgs e)
        => _ = RunProjectionEntryAsync();

    /// <summary>标题栏投影按钮入口（Maui-Win 原生标题栏回调）。</summary>
    public Task HandleProjectionTitleClickAsync() => RunProjectionEntryAsync();

    /// <summary>主界面 / 托盘投影入口：进行中则停止，中继确认停止，接收中则提示，否则弹窗。</summary>
    internal async Task RunProjectionEntryAsync()
    {
        try
        {
            if (Host!._host.ScreenExtend.IsRelaying)
            {
                var page = new ConfirmPage(
                    Loc.T("ProjUi.Relay.StopTitle"),
                    Loc.T("ProjUi.Relay.StopConfirm"),
                    Loc.T("ProjUi.Relay.StopPrimary"),
                    secondaryText: null);
                var choice = await Host!.PageLog.ShowConfirmAsync(page).ConfigureAwait(true);
                if (choice != UiConfirmChoice.Primary) return;
                await Host!._host.StopProjectionAsync();
                Host!.PageNetwork.OnDeviceProjectSessionEndedIfNeeded();
                RefreshPhoneProjectButton();
                Host!.PageNetwork.RefreshDiscovery();
                return;
            }

            if (Host!._host.ScreenExtend.IsActive
                && Host!._host.ScreenExtend.Role == FlyScreen.Services.ScreenExtend.ScreenExtendRole.Host)
            {
                await Host!._host.StopProjectionAsync();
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

    internal void RefreshPhoneProjectButton()
    {
        if (Host!.PhoneProjectBtn == null) return;
        var phase = ProjectionUi.Resolve(Host!._host.ScreenExtend);
        var chrome = ProjectionUi.Title(phase);
        MauiAppIcons.SetIconButton(Host!.PhoneProjectBtn, chrome.IconCode, ProjectionUi.FormatLine(chrome), 16, 3);
        Host!.PhoneProjectBtn.Appearance = chrome.Emphasized
            ? FlyScreen.Ui.Appearance.ControlAppearance.SoftPrimary
            : FlyScreen.Ui.Appearance.ControlAppearance.Secondary;
        ToolTipProperties.SetText(Host!.PhoneProjectBtn,
            phase == ProjectionUiPhase.Relaying
                ? ProjectionUi.RelayTooltip(Host!._host.ScreenExtend)
                : chrome.Tooltip);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.Refresh();
#endif
    }

    /// <summary>
    /// Maui-Win：内容放得下时禁用高级页滚动，避免滚轮橡皮筋「微压缩」；
    /// 窗口过矮仍允许纵向滚动。手机端保持默认可滚。
    /// </summary>
    internal void EnsureOptionsScrollPolicy()
    {
        if (Host!.PageOptions == null) return;
        if (!Host!._optionsScrollHooked)
        {
            Host!._optionsScrollHooked = true;
            SizeChanged += (_, _) => UpdateOptionsScrollPolicy();
            HandlerChanged += (_, _) => Dispatcher.Dispatch(UpdateOptionsScrollPolicy);
            if (OptionsContentRoot != null)
                OptionsContentRoot.SizeChanged += (_, _) => UpdateOptionsScrollPolicy();
            // 默认先关滚动，布局后再按需打开（矮屏/手机始终允许滚）
            Orientation = ScrollOrientation.Neither;
        }

        UpdateOptionsScrollPolicy();
    }

    internal void UpdateOptionsScrollPolicy()
    {
        if (Host!.PageOptions == null) return;
        var viewport = Height;
        // ScrollView 给子级无限高，* 行撑不开；用视口高度作最小高，功能卡才能填满
        if (OptionsContentRoot != null && viewport > 1
            && Host!._ui.Kind == MauiUiProfileKind.Desktop)
            OptionsContentRoot.MinimumHeightRequest = viewport;
        else if (OptionsContentRoot != null)
            OptionsContentRoot.ClearValue(VisualElement.MinimumHeightRequestProperty);

        var contentH = OptionsContentRoot?.Height ?? 0;
        var forceScroll = Host!._ui.Kind is MauiUiProfileKind.PhoneLandscape or MauiUiProfileKind.PhonePortrait
                          || Host!._ui.Kind == MauiUiProfileKind.Tablet;
        var needScroll = IsVisible
                         && viewport > 1
                         && (forceScroll || contentH > viewport + 2);
        // 手机/平板：高级页始终可竖滚，避免矮屏裁切
        if (forceScroll && IsVisible)
            needScroll = true;

        Orientation = needScroll ? ScrollOrientation.Vertical : ScrollOrientation.Neither;
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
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

    internal void LoadEdgeCrossModeUi(int mode)
    {
        EdgeCrossBarrierRadio.IsChecked = mode is < 1 or > 3;
        EdgeCrossDoubleRadio.IsChecked = mode == 1;
        EdgeCrossSpeedRadio.IsChecked = mode == 2;
        EdgeCrossHotkeyRadio.IsChecked = mode == 3;
        RefreshEdgeCrossTip();
    }

    internal int ReadEdgeCrossModeUi()
    {
        if (EdgeCrossDoubleRadio.IsChecked == true) return 1;
        if (EdgeCrossSpeedRadio.IsChecked == true) return 2;
        if (EdgeCrossHotkeyRadio.IsChecked == true) return 3;
        return 0;
    }

    // ---------------- 游戏模式（即时生效，与穿边模式一样全组同步） ----------------

    /// <summary>加载时重建下拉项会触发 SelectedIndexChanged，这里挡住，避免把界面回填当成用户修改。</summary>
    private bool _gameModeLoading;

    /// <summary>下拉顺序与 <see cref="FlyScreen.Services.Input.GameModePolicy"/> 数值一致（0 自动 / 1 始终 / 2 关闭）。</summary>
    internal void RefreshGameModePicker(int mode)
    {
        EnsureGameModeStatusHook();
        _gameModeLoading = true;
        try
        {
            GameModePicker.ItemsSource = new List<string>
            {
                Loc.T("Opt.GameMode.Auto"),
                Loc.T("Opt.GameMode.Always"),
                Loc.T("Opt.GameMode.Off")
            };
            GameModePicker.SelectedIndex = (int)FlyScreen.Services.Input.GameModePolicies.Normalize(mode);
        }
        finally
        {
            _gameModeLoading = false;
        }

        RefreshGameModeStateUi();
    }

    private void GameModePicker_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_gameModeLoading) return;
        var settings = Services?.Settings;
        if (settings == null) return;

        var policy = Math.Clamp(GameModePicker.SelectedIndex, 0, 2);
        if (settings.GameMode != policy)
        {
            settings.GameMode = policy;
            settings.Save();
            _ = Services!.BroadcastBehaviorSyncAsync();
        }

        RefreshGameModeStateUi();
    }

    /// <summary>状态小字：普通 / 游戏模式（进程）。</summary>
    internal void RefreshGameModeStateUi()
    {
        if (GameModeStateText == null) return;
        var process = FlyScreen.Services.Input.GameModeStatus.ProcessName;
        GameModeStateText.Text = FlyScreen.Services.Input.GameModeStatus.Active
            ? string.Format(Loc.T("GameMode.State.Game"), process.Length > 0 ? process : "-")
            : Loc.T("GameMode.State.Idle");

        // 主界面状态栏同步一条：在游戏里切出来一眼就能确认判定已生效
        if (Host != null)
        {
            Host.SetStatusText(FlyScreen.Services.Input.GameModeStatus.Active
                ? string.Format(Loc.T("GameMode.Status.On"), process.Length > 0 ? process : "-")
                : Loc.T("GameMode.Status.Off"));
        }
    }

    /// <summary>判定在输入线程，状态变化要回主线程刷新；只挂一次。</summary>
    private bool _gameModeStatusHooked;

    private void EnsureGameModeStatusHook()
    {
        if (_gameModeStatusHooked) return;
        _gameModeStatusHooked = true;
        FlyScreen.Services.Input.GameModeStatus.Changed += ()
            => MainThread.BeginInvokeOnMainThread(RefreshGameModeStateUi);
    }

    private void GameModeAllow_Clicked(object? sender, EventArgs e) => AddGameModeList(allow: true);

    private void GameModeDeny_Clicked(object? sender, EventArgs e) => AddGameModeList(allow: false);

    /// <summary>把当前前台程序写进肯定/否定名单（互斥，带归一化去重），并同步到已连接设备。</summary>
    private void AddGameModeList(bool allow)
    {
        var settings = Services?.Settings;
        if (settings == null) return;

        var name = FlyScreen.Services.Input.GameProcessNames.Normalize(
            FlyScreen.Services.Input.GameModeStatus.ProcessName);
        if (name.Length == 0)
        {
            Host!.StatusMarquee.Text = Loc.T("GameMode.List.NoProgram");
            return;
        }

        var target = allow ? settings.GameModeAllowList : settings.GameModeDenyList;
        var opposite = allow ? settings.GameModeDenyList : settings.GameModeAllowList;
        _ = opposite.RemoveAll(n => string.Equals(
            FlyScreen.Services.Input.GameProcessNames.Normalize(n), name, StringComparison.OrdinalIgnoreCase));
        if (!target.Any(n => string.Equals(
                FlyScreen.Services.Input.GameProcessNames.Normalize(n), name, StringComparison.OrdinalIgnoreCase)))
            target.Add(name);

        settings.GameModeAllowList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(settings.GameModeAllowList);
        settings.GameModeDenyList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(settings.GameModeDenyList);
        settings.Save();
        _ = Services!.BroadcastBehaviorSyncAsync();

        Host!.StatusMarquee.Text = string.Format(Loc.T("GameMode.List.Added"), name);
        RefreshGameModeStateUi();
    }

    /// <summary>「空闲判定」下拉预设（秒）。</summary>
    internal static readonly int[] IdleActiveOptions = [60, 120, 300, 600];

    /// <summary>重建「空闲判定」选择项（语言切换或加载设置时），并选中 <paramref name="seconds"/>。</summary>
    internal void RefreshIdleActivePicker(int seconds)
    {
        var target = IdleBlockPolicy.ClampActiveIdleSeconds(seconds);
        var items = IdleActiveOptions.ToList();
        if (!items.Contains(target)) items.Add(target);
        items.Sort();

        IdleActivePicker.ItemsSource = items;
        IdleActivePicker.SelectedItem = target;
    }

    internal int ReadIdleActiveSeconds()
        => IdleActivePicker.SelectedItem is int seconds
            ? IdleBlockPolicy.ClampActiveIdleSeconds(seconds)
            : IdleBlockPolicy.DefaultActiveIdleSeconds;

    internal void EdgeCrossMode_Changed(object? sender, CheckedChangedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: not true }) return;
        RefreshEdgeCrossTip();
    }

    internal void EnsureEdgeCrossTipWidthHook()
    {
        if (Host!._edgeCrossTipWidthHooked) return;
        Host!._edgeCrossTipWidthHooked = true;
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
    internal void ConstrainEdgeCrossTipWidth()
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

    internal void RefreshEdgeCrossTip()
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
    internal void RelayoutOptionsPage()
    {
        EnsureEdgeCrossTipWidthHook();
        RefreshEdgeCrossTip();
        HotSwitchRow?.InvalidateMeasure();
        HotCard?.InvalidateMeasure();
        EdgeCrossColumn?.InvalidateMeasure();
        OptionsContentRoot?.InvalidateMeasure();
        Host!.PageOptions?.InvalidateMeasure();
#if WINDOWS
        // 列宽往往在下一帧才稳定，连补两帧
        foreach (var ms in new[] { 16, 50 })
        {
            var delay = ms;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), () =>
            {
                if (Host!.PageOptions?.IsVisible != true) return;
                ConstrainEdgeCrossTipWidth();
                HotSwitchRow?.InvalidateMeasure();
                OptionsContentRoot?.InvalidateMeasure();
                UpdateOptionsScrollPolicy();
                ScrollOptionsToTop();
            });
        }
#endif
    }

    /// <summary>
    /// 进入高级页从顶部开始：底部三卡纵向排列后内容高于视口（实测 extent 738 / viewport 508），
    /// WinUI 会在焦点落到页内控件时把滚动位置带到该控件（实测 offset 0 → 129），
    /// 故归零后在短时间内持续钉住顶部。
    /// </summary>
    internal void ScrollOptionsToTop()
    {
        var token = ++_scrollTopGuardToken;
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
        {
            HookScrollGuardUserInput(sv);
            sv.ChangeView(null, 0, null, true);
            PinScrollTop(token, sv, 5);
            return;
        }
#endif
        _ = ScrollToAsync(0, 0, false);
    }

#if WINDOWS
    /// <summary>
    /// 归零守卫只负责抵消「焦点落到页内控件导致 WinUI 把 offset 带到 129」。
    /// 用户一旦自己滚轮/按住滚动条/按键翻页，立刻作废 token——否则切进高级页后
    /// 的第一次滚动会被这条归零链拽回顶部。
    /// </summary>
    private void HookScrollGuardUserInput(Microsoft.UI.Xaml.Controls.ScrollViewer sv)
    {
        if (_scrollGuardUserInputHooked) return;
        _scrollGuardUserInputHooked = true;
        var pointer = new Microsoft.UI.Xaml.Input.PointerEventHandler(OnScrollGuardUserInput);
        // handledEventsToo: 内层控件先处理了滚轮事件也要收到
        sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, pointer, true);
        sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, pointer, true);
        sv.AddHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(OnScrollGuardUserKey), true);
    }

    private void OnScrollGuardUserInput(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        => _scrollTopGuardToken++;

    private void OnScrollGuardUserKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        => _scrollTopGuardToken++;
#endif

#if WINDOWS
    private void PinScrollTop(int token, Microsoft.UI.Xaml.Controls.ScrollViewer sv, int remaining)
    {
        if (remaining <= 0 || token != _scrollTopGuardToken) return;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () =>
        {
            if (token != _scrollTopGuardToken) return;
            if (sv.VerticalOffset > 0.5) sv.ChangeView(null, 0, null, true);
            PinScrollTop(token, sv, remaining - 1);
        });
    }
#endif

    /// <summary>
    /// 主题切换或进入高级页：强制 RadioButton 字色/背景与资源 Text 一致。
    /// WinUI 上 DynamicResource 常不刷新 Radio；Android 首次可见也会吃到 Material 深色底。
    /// </summary>
    internal void RefreshOptionsRadioChrome()
        => MauiThemeService.RefreshRadioButtonsInVisualTree(this);

    internal async void Reconnect_Clicked(object? sender, EventArgs e)
    {
        if (Host!._host.Connections.NeedsListenRebind())
        {
            Host!.StatusMarquee.Text = "网卡/端口已变化，正在重新绑定…";
            await Host!._host.RestartNetworkingAsync();
            Host!.StatusMarquee.Text = "已重新绑定端口并连接";
            return;
        }

        // 已双向连接的对端保持不动，只补未连接/单向连接的那几台
        Host!.StatusMarquee.Text = "正在刷新连接…";
        var result = await Host!._host.Connections.ReconnectNowAsync();
        Host!.StatusMarquee.Text = result.Total == 0
            ? "布局中没有需要连接的电脑"
            : result.Retried == 0
                ? $"全部已连接（{result.Skipped} 台），无需重连"
                : $"已刷新：{result.Retried} 台重连，{result.Skipped} 台已连接保持不变";
    }

    internal async void OpenTouchpad_Clicked(object? sender, EventArgs e)
    {
        if (Host!.PageBasic.Selected == null || Host!.PageBasic.Selected.IsEmpty)
        {
            Host!.StatusMarquee.Text = "请先在布局中选中要控制的电脑";
            return;
        }

        if (Host!.PageBasic.Selected.IsLocal)
        {
            Host!.StatusMarquee.Text = "请选择一台非本机的电脑再打开触控板";
            return;
        }

        var peer = (Host!.PageBasic.Selected.Name ?? "").Trim();
        if (string.IsNullOrEmpty(peer))
        {
            Host!.StatusMarquee.Text = "所选槽位无效";
            return;
        }

        if (!Host!._host.Connections.GetPeerStatus(peer).AnyAlive)
        {
            Host!.StatusMarquee.Text = $"「{peer}」未连接，请先点「刷新」或检查密钥/网络";
            return;
        }

        try
        {
            Host!.PageBasic.TouchpadBtn.IsEnabled = false;
            var page = new PhoneTouchpadPage(peer);
            // Shell 内 Push；若无 Shell 则用页内 Navigation
            var nav = Shell.Current?.Navigation ?? Navigation;
            await nav.PushAsync(page, animated: true);
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = $"打开触控板失败：{ex.Message}";
        }
        finally
        {
            Host!.PageBasic.TouchpadBtn.IsEnabled = true;
        }
    }
}

