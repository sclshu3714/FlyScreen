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

public partial class TransferPageView : Grid
{
    public TransferPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void XferHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, XferTitleText?.Text, XferHintText?.Text);
    private void XferToolBarHost_SizeChanged(object? sender, EventArgs e) => Host?.PageBasic.XferToolBarHost_SizeChanged(sender, e);
    private void TransferListHost_SizeChanged(object? sender, EventArgs e) => Host?.PageBasic.TransferListHost_SizeChanged(sender, e);

    /// <summary>当前绑定的传输集合；为空表示还没绑定。</summary>
    private ObservableCollection<TransferItem>? _transferItems;

    /// <summary>
    /// 传输列表绑定：集合变化即按行重建。
    /// 不用 CollectionView/WinUI 虚拟化——本页实测一行为都不渲染，且 EmptyView 也不显示；
    /// 行数受历史 200 条上限约束，直接建视图最稳。
    /// </summary>
    internal void BindTransferItems(ObservableCollection<TransferItem> items)
    {
        if (ReferenceEquals(_transferItems, items)) return;
        if (_transferItems != null)
            _transferItems.CollectionChanged -= OnTransferItemsChanged;

        _transferItems = items;
        _transferItems.CollectionChanged += OnTransferItemsChanged;
        RebuildTransferRows();
    }

    private void OnTransferItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => RunOnUi(() => ApplyTransferItemsChange(e));

    /// <summary>
    /// 集合变化：按 key（集合索引）做增量增删改，避免每次进度刷新都把整表行拆了重建。
    /// 整表重建每行都要新建 MAUI 视图，主线程单次要几百毫秒到 1 秒，
    /// 同时会持续新增 Android View（JNI 全局引用），是手机端越用越卡的来源之一。
    /// 只有 Reset 或行数与集合对不上时才退回整体重建。
    /// </summary>
    private void ApplyTransferItemsChange(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (TransferListRows == null) return;
        if (_transferItems == null || e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
        {
            RebuildTransferRows();
            return;
        }

        var rows = TransferListRows.Children.OfType<TransferListRowView>().ToList();
        var delta = e.Action switch
        {
            System.Collections.Specialized.NotifyCollectionChangedAction.Add => e.NewItems?.Count ?? 0,
            System.Collections.Specialized.NotifyCollectionChangedAction.Remove => -(e.OldItems?.Count ?? 0),
            System.Collections.Specialized.NotifyCollectionChangedAction.Replace => 0,
            _ => int.MinValue,
        };
        if (delta == int.MinValue || rows.Count + delta != _transferItems.Count)
        {
            RebuildTransferRows();
            return;
        }

        const int baseIndex = 1; // 0 号是空态文案，始终保留
        switch (e.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
            {
                var items = e.NewItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is not TransferItem item) continue;
                    var row = new TransferListRowView { BindingContext = item };
                    var at = Math.Min(baseIndex + e.NewStartingIndex + i, TransferListRows.Children.Count);
                    TransferListRows.Children.Insert(Math.Max(at, baseIndex), row);
                }
                break;
            }
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
            {
                var items = e.OldItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    var at = baseIndex + e.OldStartingIndex;
                    if (at >= baseIndex && at < TransferListRows.Children.Count)
                        TransferListRows.Children.RemoveAt(at);
                }
                break;
            }
            case System.Collections.Specialized.NotifyCollectionChangedAction.Replace:
            {
                var items = e.NewItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    var at = baseIndex + e.NewStartingIndex + i;
                    if (at >= 0 && at < TransferListRows.Children.Count
                        && TransferListRows.Children[at] is TransferListRowView row)
                        row.BindingContext = items[i];
                }
                break;
            }
            default:
                RebuildTransferRows();
                return;
        }

        XferEmptyText.IsVisible = _transferItems.Count == 0;
        foreach (var row in TransferListRows.Children.OfType<TransferListRowView>())
            row.ApplySharedWidths();
    }

    /// <summary>按集合重建全部行（首个子元素是空态文案，始终保留）。</summary>
    private void RebuildTransferRows()
    {
        if (TransferListRows == null) return;

        while (TransferListRows.Children.Count > 1)
            TransferListRows.Children.RemoveAt(TransferListRows.Children.Count - 1);

        var items = _transferItems;
        var count = items?.Count ?? 0;
        XferEmptyText.IsVisible = count == 0;

        if (items != null)
        {
            foreach (var item in items)
            {
                var row = new TransferListRowView { BindingContext = item };
                TransferListRows.Children.Add(row);
            }
        }

        foreach (var row in TransferListRows.Children.OfType<TransferListRowView>())
            row.ApplySharedWidths();

        AppLog.Info($"传输列表：已重建 {count} 行");
    }
    internal void WireHostOnce()
    {
        if (Host!._hostWired) return;
        Host!._hostWired = true;
        Host!._pageAlive = true;

        Host!._onStatusMessage = msg => RunOnUi(() => Host!.StatusMarquee.Text = msg);
        Host!._onProjectionNotice = msg => RunOnUi(async () =>
        {
            try { await Host!.ShowAlertAsync("投影", msg, "确定"); }
            catch { /* ignore */ }
        });
        Host!._onAppLogChanged = () => RunOnUi(() =>
        {
            if (Host!.IsHelpLogActive && Host!.PageLog.IsLogLiveMode())
                Host!.PageLog.RefreshLogPageLive();
        });
        Host!._onLayoutSynced = _ => RunOnUi(() =>
        {
            // Host!.Nav.LoadUi 会重建槽位对象，必须先丢掉进行中的拖拽引用
            Host!.PageBasic.AbortMatrixDragVisual();
            Host!.Nav.LoadUi();
            Host!.Nav.ApplyLocalizedUi();
            Host!.PageBasic.RebuildMatrix();
        });
        Host!._onBehaviorSynced = _ => RunOnUi(() =>
        {
            Host!.Nav.LoadUi();
            Host!.Nav.ApplyLocalizedUi();
        });
        Host!._onRemoteBindingSynced = from => RunOnUi(() =>
        {
            Host!.PageNetwork.RefreshSlotBoundRemotes();
            Host!.PageBasic.RebuildMatrix();
            Host!.PageNetwork.RefreshDiscovery();
            Host!.StatusMarquee.Text = $"已同步远程投影关联 ← {from}";
        });
        Host!._onSecurityKeySynced = from => RunOnUi(() =>
        {
            Host!.PageSecurity.KeyEntry.Password = Host!._host.Settings.SecurityKey ?? "";
            Host!.StatusMarquee.Text = $"已同步安全密钥 ← {from}";
        });
        Host!._onPeersUpdated = _ => RunOnUi(Host!.PageNetwork.QueueDiscoveryRefresh);
        Host!._onConnectionEndpointsChanged = () => RunOnUi(() =>
        {
            // 行内状态由绑定自动刷新，这里只跟进发现探测
            Host!.PageNetwork.QueueDiscoveryRefresh();
        });
        Host!._onPeerLinkChanged = (_, _, _) => RunOnUi(Host!.PageBasic.RefreshSlotStatuses);

        Host!._host.StatusMessage += Host!._onStatusMessage;
        // 后台先起网络时，订阅前推送的状态会错过事件；这里回放最近一条，避免状态条空白
        RunOnUi(() =>
        {
            var last = Host!._host.LastStatus;
            if (!string.IsNullOrWhiteSpace(last)) Host!.StatusMarquee.Text = last;
        });
        if (Host!._onProjectionNotice != null)
            Host!._host.ProjectionUserNotice += Host!._onProjectionNotice;
        AppLog.Changed += Host!._onAppLogChanged;
        Host!._host.LayoutSyncedFromPeer += Host!._onLayoutSynced;
        Host!._host.BehaviorSyncedFromPeer += Host!._onBehaviorSynced;
        Host!._host.RemoteBindingSyncedFromPeer += Host!._onRemoteBindingSynced;
        Host!._host.SecurityKeySyncedFromPeer += Host!._onSecurityKeySynced;
        // 任何路径把设置写盘后都视为新基线：控件直改设置对象（连接配置行等）不会漏判
        Host!._host.Settings.Saved += s => Host!._settingsBaseline = SettingsSnapshot.Capture(s);
        Host!._host.Connections.Discovery.PeersUpdated += Host!._onPeersUpdated;
        Host!._host.Connections.ConnectionEndpointsChanged += Host!._onConnectionEndpointsChanged;
        Host!._host.Connections.PeerLinkChanged += Host!._onPeerLinkChanged;
        Host!._host.ScreenExtend.HostSessionReady += OnProjectionSessionChanged;
        Host!._host.ScreenExtend.SinkSessionReady += OnProjectionSinkReady;
        Host!._host.ScreenExtend.SessionEnded += OnProjectionSessionEnded;
        Host!._host.ScreenExtend.RelayChanged += OnProjectionRelayChanged;
        Host!.PageTools.RegisterToolUiBridge();
        WireVideoPipBridge();
        ToolService.Instance.Catalog.Changed += OnToolsCatalogChanged;
        ToolService.Instance.InstallProgress.Changed += OnToolsCatalogChanged;
        ToolService.Instance.Workspace.Changed += Host!.PageTools.OnToolsWorkspaceChanged;
        Host!._onToolModuleStateChanged = OnToolsCatalogChanged;
        foreach (var module in ToolService.Instance.Host.All)
            module.StateChanged += Host!._onToolModuleStateChanged;
        DeviceDisplay.MainDisplayInfoChanged += Host!.PageTools.OnToolsDisplayInfoChanged;

        Host!._statusTimer = Dispatcher.CreateTimer();
        Host!._statusTimer.Interval = TimeSpan.FromSeconds(2);
        Host!._statusTimer.Tick += (_, _) =>
        {
            if (Host!._pageAlive && Handler != null)
                Host!.PageBasic.RefreshSlotStatuses();
        };
        Host!.PageOptions.RefreshPhoneProjectButton();
        // 侧栏在 Expanded(200)/Fluent(88)/Compact(56) 之间切换后，Host!.SidePane 宽度与主区让位都要重算，
        // 否则折叠后仍沿用上一档宽度，图标轨挂在 200 宽的实心栏里，两侧大片空白。
        Host!.ShellNav.LayoutModeChanged += (_, _) => Host!.PageBasic.ApplyResponsiveLayout(Width);
        WireMessageInbox();
    }

    internal void WireMessageInbox()
    {
        try { ProjectionFeatureToast.Attach(Host!.ToastOverlayHost); } catch { /* ignore */ }
        AppMessageInbox.Shared.Changed += OnMessageInboxChanged;
        AppMessageInbox.Shared.Added += OnMessageInboxAdded;
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.OpenMessages = () =>
            MainThread.BeginInvokeOnMainThread(() => _ = OpenMessagesAsync());
        Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#endif
    }

    internal void OnMessageInboxChanged(int count)
        => RunOnUi(() =>
        {
            RefreshMessageBadge(count);
#if WINDOWS
            Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(count);
#endif
        });

    internal void OnMessageInboxAdded(AppMessageItem item)
        => ProjectionFeatureToast.Show(Host!._host, item);

    internal void RefreshMessageBadge(int count)
    {
        if (Host!.PhoneMsgBadge == null || Host!.PhoneMsgBadgeText == null) return;
        if (count <= 0)
        {
            Host!.PhoneMsgBadge.IsVisible = false;
            return;
        }

        Host!.PhoneMsgBadgeText.Text = count > 99 ? "99+" : count.ToString();
        Host!.PhoneMsgBadge.IsVisible = true;
    }

    internal async void PhoneMsg_Clicked(object? sender, EventArgs e)
        => await OpenMessagesAsync();

    internal async Task OpenMessagesAsync()
    {
        // 消息中心是遮罩弹层页（MauiDialogShell 居中卡片），不要再包 NavigationPage，
        // 否则会变成整窗带标题栏的普通页面。
        await Navigation.PushModalAsync(new AppMessagePage(Host!._host));
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
#endif
    }

    internal void WireVideoPipBridge()
    {
        OsPictureInPictureBridge.PresentVideoFullscreen = PresentVideoPipPresentation;
        OsPictureInPictureBridge.DismissVideoFullscreen = Host!.PageTransfer.DismissVideoPipPresentation;
    }

    /// <summary>
    /// 系统 PiP 前：视频面盖到 Host!.RootGrid 最上层，只藏顶栏/底栏。
    /// 勿设 Host!.MainPane.IsVisible=false（会 Unload 工具页，退出 PiP 后面包屑被清掉）。
    /// </summary>
    internal bool PresentVideoPipPresentation(View video)
    {
        if (!OperatingSystem.IsAndroid()) return false;
        if (Host!._pipVideo is not null)
            return ReferenceEquals(Host!._pipVideo, video);

        try
        {
            Host!._pipVideo = video;
            Host!._pipVideoParent = video.Parent;
            Host!._pipVideoIndex = -1;
            if (video.Parent is Layout layout)
            {
                Host!._pipVideoIndex = layout.Children.IndexOf(video);
                layout.Children.Remove(video);
            }
            else if (video.Parent is Border border && ReferenceEquals(border.Content, video))
                border.Content = null;
            else if (video.Parent is ContentView cv && ReferenceEquals(cv.Content, video))
                cv.Content = null;
            else
            {
                Host!._pipVideo = null;
                Host!._pipVideoParent = null;
                return false;
            }

            Host!._pipPhoneTopVisible = Host!.PhoneTopBar.IsVisible;
            Host!._pipFooterVisible = Host!.FooterBar.IsVisible;
            Host!._pipSideVisible = Host!.SidePane.IsVisible;
            Host!._pipMainPadding = Host!.MainPane.Padding;

            Host!.PhoneTopBar.IsVisible = false;
            Host!.FooterBar.IsVisible = false;
            Host!.SidePane.IsVisible = false;
            Host!.NavScrim.IsVisible = false;
            // Host!.MainPane 保持可见：工具面包屑/工作区不卸载
            Host!.MainPane.Padding = new Thickness(0);

            video.HorizontalOptions = LayoutOptions.Fill;
            video.VerticalOptions = LayoutOptions.Fill;
            video.BackgroundColor = Colors.Black;
            Grid.SetRow(video, 0);
            Grid.SetRowSpan(video, 2);
            video.ZIndex = 200;
            Host!.RootGrid.Children.Add(video);
            return true;
        }
        catch
        {
            Host!.PageTransfer.DismissVideoPipPresentation();
            return false;
        }
    }

    internal void DismissVideoPipPresentation()
    {
        var video = Host!._pipVideo;
        var parent = Host!._pipVideoParent;
        var index = Host!._pipVideoIndex;
        Host!._pipVideo = null;
        Host!._pipVideoParent = null;
        Host!._pipVideoIndex = -1;

        if (video is not null)
        {
            try
            {
                if (ReferenceEquals(video.Parent, Host!.RootGrid))
                    Host!.RootGrid.Children.Remove(video);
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
            Host!.PhoneTopBar.IsVisible = Host!._pipPhoneTopVisible;
            Host!.FooterBar.IsVisible = Host!._pipFooterVisible;
            Host!.SidePane.IsVisible = Host!._pipSideVisible;
            Host!.MainPane.IsVisible = true;
            Host!.MainPane.Padding = Host!._pipMainPadding;
        }
        catch { /* ignore */ }

        // PiP 往返后立刻刷一次，再延迟一帧：缩窗时量宽失败的面包屑需在全屏布局后重建
        void restoreToolsNav()
        {
            try
            {
                if (Host!.PageTools.IsVisible)
                    Host!.PageTools.RefreshToolsWorkspace();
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

    internal void OnProjectionSessionChanged()
        => RunOnUi(() =>
        {
            Host!.PageOptions.RefreshPhoneProjectButton();
            Host!.PageNetwork.OnDeviceProjectSessionEndedIfNeeded();
            Host!.PageNetwork.RefreshDiscovery();
        });

    /// <summary>从机画面已接通。只刷新标记，不能当成会话结束去拆临时连接。</summary>
    internal void OnProjectionSinkReady(string? peer)
        => RunOnUi(() =>
        {
            Host!.PageNetwork.RememberDeviceProjectMediaPeer(peer);
            Host!.PageOptions.RefreshPhoneProjectButton();
            Host!.PageNetwork.RefreshDiscovery();
        });

    internal void OnProjectionSessionEnded(string? peer)
        => RunOnUi(() =>
        {
            Host!.PageOptions.RefreshPhoneProjectButton();
            Host!.PageNetwork.OnDeviceProjectSessionEndedIfNeeded(peer);
            Host!.PageNetwork.RefreshDiscovery();
        });

    /// <summary>中继建立/拆除：只刷标题栏，勿清设备管理「投影中」标记。</summary>
    internal void OnProjectionRelayChanged()
        => RunOnUi(() =>
        {
            Host!.PageOptions.RefreshPhoneProjectButton();
            Host!.PageNetwork.RefreshDiscovery();
        });

    internal void OnToolsCatalogChanged()
        => RunOnUi(Host!.PageTools.RefreshToolsPage);

    internal void UnwireHost()
    {
        if (!Host!._hostWired) return;
        Host!._hostWired = false;

        AppMessageInbox.Shared.Changed -= OnMessageInboxChanged;
        AppMessageInbox.Shared.Added -= OnMessageInboxAdded;
#if WINDOWS
        Platforms.Windows.MauiProjectionTitleBar.OpenMessages = null;
#endif

        if (Host!._onStatusMessage != null)
            Host!._host.StatusMessage -= Host!._onStatusMessage;
        if (Host!._onProjectionNotice != null)
            Host!._host.ProjectionUserNotice -= Host!._onProjectionNotice;
        if (Host!._onAppLogChanged != null)
            AppLog.Changed -= Host!._onAppLogChanged;
        if (Host!._onLayoutSynced != null)
            Host!._host.LayoutSyncedFromPeer -= Host!._onLayoutSynced;
        if (Host!._onBehaviorSynced != null)
            Host!._host.BehaviorSyncedFromPeer -= Host!._onBehaviorSynced;
        if (Host!._onRemoteBindingSynced != null)
            Host!._host.RemoteBindingSyncedFromPeer -= Host!._onRemoteBindingSynced;
        if (Host!._onSecurityKeySynced != null)
            Host!._host.SecurityKeySyncedFromPeer -= Host!._onSecurityKeySynced;
        if (Host!._onPeersUpdated != null)
            Host!._host.Connections.Discovery.PeersUpdated -= Host!._onPeersUpdated;
        if (Host!._onConnectionEndpointsChanged != null)
            Host!._host.Connections.ConnectionEndpointsChanged -= Host!._onConnectionEndpointsChanged;
        if (Host!._onPeerLinkChanged != null)
            Host!._host.Connections.PeerLinkChanged -= Host!._onPeerLinkChanged;
        Host!._host.ScreenExtend.HostSessionReady -= OnProjectionSessionChanged;
        Host!._host.ScreenExtend.SinkSessionReady -= OnProjectionSinkReady;
        Host!._host.ScreenExtend.SessionEnded -= OnProjectionSessionEnded;
        Host!._host.ScreenExtend.RelayChanged -= OnProjectionRelayChanged;
        ToolService.Instance.Catalog.Changed -= OnToolsCatalogChanged;
        ToolService.Instance.InstallProgress.Changed -= OnToolsCatalogChanged;
        ToolService.Instance.Workspace.Changed -= Host!.PageTools.OnToolsWorkspaceChanged;
        if (Host!._onToolModuleStateChanged != null)
        {
            foreach (var module in ToolService.Instance.Host.All)
                module.StateChanged -= Host!._onToolModuleStateChanged;
            Host!._onToolModuleStateChanged = null;
        }
        DeviceDisplay.MainDisplayInfoChanged -= Host!.PageTools.OnToolsDisplayInfoChanged;

        OsPictureInPictureBridge.PresentVideoFullscreen = null;
        OsPictureInPictureBridge.DismissVideoFullscreen = null;

        Host!._onStatusMessage = null;
        Host!._onProjectionNotice = null;
        Host!._onAppLogChanged = null;
        Host!._onLayoutSynced = null;
        Host!._onBehaviorSynced = null;
        Host!._onRemoteBindingSynced = null;
        Host!._onSecurityKeySynced = null;
        Host!._onPeersUpdated = null;
        Host!._onConnectionEndpointsChanged = null;
        Host!._onPeerLinkChanged = null;
    }

    /// <summary>关闭窗体后平台主线程可能不可用；先判断存活再调度，并吞掉关闭期异常。</summary>
    internal void RunOnUi(Action action)
    {
        if (!Host!._pageAlive || Handler is null) return;
        try
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!Host!._pageAlive || Handler is null) return;
                try { action(); }
                catch (ObjectDisposedException) { /* ignore */ }
                catch (InvalidOperationException) { /* ignore */ }
            });
        }
        catch (ObjectDisposedException) { /* ignore */ }
        catch (InvalidOperationException) { /* ignore */ }
    }

    internal async void OnLoaded(object? sender, EventArgs e)
    {
        // 列表绑定兜底：页面重新挂载/宿主重建后若绑定丢失，这里补回同一集合
        BindTransferItems(Host!._host.Transfers.Items);
        AppLog.Info($"传输列表：页已加载 · 行数 {Host!._host.Transfers.Items.Count}");

        // 未预热则在此补齐；已预热则跳过重活，只刷新状态
        if (!Host!._uiPrepared)
            Host!.PrepareHeavyUi();
        else
        {
            Host!.PageBasic.RefreshSlotStatuses();
            Host!.PageNetwork.RefreshDiscovery();
        }

        try
        {
            await Host!._host.StartAsync();
            Host!.StatusMarquee.Text = Loc.T("Status.Listening", $"{Host!._host.Connections.BindIp}:{Host!._host.Settings.TcpPort}");
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            Host!.StatusMarquee.Text =
                $"网络启动失败（{ex.SocketErrorCode}）。端口可能被占用：请退出同机其它玄鸟，或更换 TCP/发现端口后点「应用」。";
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = $"网络启动失败：{ex.Message}";
        }

        // 对齐 Win：启动即挂托盘；--autostart 时隐藏主窗（后台已连接）
        if (Host!._host.Platform.SupportsTray)
        {
            Host!.PageTransfer.EnsureDesktopTray();
#if WINDOWS
            if (FlyScreen.Helpers.AutoStartHelper.IsAutostartLaunch(Environment.GetCommandLineArgs()))
            {
                Host!.StatusMarquee.Text =
                    Loc.T("Status.AutoStarted", $"{Host!._host.Connections.BindIp}:{Host!._host.Settings.TcpPort}");
                Host!._host.Platform.HideToBackground(
                    showMain: () => { },
                    reconnect: () => _ = Host!._host.Connections.ReconnectNowAsync(),
                    project: () => MainThread.BeginInvokeOnMainThread(() => _ = Host!.PageTransfer.OpenProjectionFromTrayAsync()),
                    about: () => MainThread.BeginInvokeOnMainThread(() => Host!.Nav.ShowPage(5)),
                    exit: TransferPageView.RequestAppExit,
                    projectPhase: () => ProjectionUi.Resolve(Host!._host.ScreenExtend),
                    toolShortcuts: BuildTrayToolShortcutActions);
            }
#endif
        }

        Host!._statusTimer?.Start();

        if (Host!._host.Settings.CheckUpdatesOnStartup)
            _ = CheckUpdatesOnStartupQuietAsync();

#if WINDOWS
        // 非管理员点「重置服务」后提权重启：自动继续重置
        if (WindowsElevation.HasArg(WindowsElevation.ResetGuardArg)
            && FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
            _ = Host!.PageHelp.RunResetServiceAsync(promptElevate: false);
#endif
    }

    internal Task CheckUpdatesOnStartupQuietAsync() => Host!.PageHelp.CheckUpdateOnStartupAsync();

    internal void EnsureDesktopTray()
    {
        if (!Host!._host.Platform.SupportsTray) return;
#if WINDOWS
        if (Host!._host.Platform is Platforms.Windows.WindowsMauiPlatformServices winPlat)
        {
            winPlat.AfterSwitchHotkeyModeChanged = () =>
            {
                var mode = Host!._host.Settings.SwitchHotkeyMode;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Host!.PageSettings.HotF.IsChecked = mode == 0;
                    Host!.PageSettings.HotNum.IsChecked = mode == 1;
                    Host!.PageSettings.HotOff.IsChecked = mode == 2;
                });
                _ = Host!._host.BroadcastBehaviorSyncAsync();
            };
        }
#endif
        Host!._host.Platform.EnsureTray(
            showMain: () => { },
            reconnect: () => _ = Host!._host.Connections.ReconnectNowAsync(),
            project: () => MainThread.BeginInvokeOnMainThread(() => _ = Host!.PageTransfer.OpenProjectionFromTrayAsync()),
            about: () => MainThread.BeginInvokeOnMainThread(() => Host!.Nav.ShowPage(5)),
            exit: TransferPageView.RequestAppExit,
            projectPhase: () => ProjectionUi.Resolve(Host!._host.ScreenExtend),
            toolShortcuts: BuildTrayToolShortcutActions);
    }

    internal IReadOnlyList<(string Label, Action Action, byte[]? IconPng)> BuildTrayToolShortcutActions()
    {
        var list = new List<(string Label, Action Action, byte[]? IconPng)>();
        foreach (var item in TrayToolsMenu.BuildItems())
        {
            var toolId = item.ToolId;
            list.Add((item.Label, () => MainThread.BeginInvokeOnMainThread(() =>
            {
                Host!.Nav.ShowPage(9);
                var row = TrayToolsMenu.ResolveRow(toolId);
                if (row != null)
                    _ = Host!.PageTools.HandleToolActionAsync(row, primary: true);
            }), TrayToolsMenu.TryGetIconPng(item.IconKey)));
        }

        return list;
    }

    /// <summary>托盘「关于」：显示关于页。</summary>
    public void ShowAboutFromTray() => Host!.Nav.ShowPage(5);

    /// <summary>托盘「投影」：与主界面投影按钮同一流程。</summary>
    public Task OpenProjectionFromTrayAsync() => Host!.PageOptions.RunProjectionEntryAsync();

    internal static void RequestAppExit()
    {
#if WINDOWS
        Platforms.Windows.MauiCloseToTray.RequestExit();
#else
        try { ProgramService.Instance.Runner.StopAllForShutdown(); }
        catch { /* ignore */ }
        Application.Current?.Quit();
#endif
    }

    internal void OnAppearing()
    {
        OnAppearing();
        Host!._pageAlive = true;
        // Unloaded 会反订阅；再次显示时补回
        if (!Host!._hostWired && Host!._uiPrepared)
            Host!.PageTransfer.WireHostOnce();
        // 工具模态（共享设备等）关闭后主页重现：按真宽恢复侧栏，避免弹层期间被误切成抽屉
        Host!.PageBasic.ApplyResponsiveLayout(Width);
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        if (!Host!._hostWired) return;
        Host!._statusTimer?.Start();
        Host!.PageBasic.RefreshSlotStatuses();
        Host!.PageNetwork.RefreshDiscovery();
    }

    internal void OnPageSizeChanged(object? sender, EventArgs e)
        => Host!.PageBasic.ApplyResponsiveLayout(Width);
    internal static bool SupportsPhoneInjectUi()
        => DeviceInfo.Platform == DevicePlatform.Android
           || DeviceInfo.Platform == DevicePlatform.iOS;

    internal void WireNotifyInjectUi()
    {
        Host!.PageOptions.NotifyInjectRow.IsVisible = SupportsPhoneInjectUi();
        if (!Host!.PageOptions.NotifyInjectRow.IsVisible) return;
        if (DeviceInfo.Platform == DevicePlatform.iOS)
            Host!.PageOptions.NotifyInjectTipLabel.Text = Loc.T("Opt.NotifyInjectTip.iOS");
    }

    internal void SyncNotifyInjectCheck()
    {
        if (!Host!.PageOptions.NotifyInjectRow.IsVisible) return;
        Host!._notifyInjectUpdating = true;
        try { Host!.PageOptions.NotifyInjectCheck.IsChecked = Host!._host.Settings.NotificationInject; }
        finally { Host!._notifyInjectUpdating = false; }
    }

    internal async void NotifyInject_Changed(object? sender, CheckedChangedEventArgs e)
    {
        // 仅改通知注入；不影响无障碍注入勾选/服务状态
        if (Host!._notifyInjectUpdating || !SupportsPhoneInjectUi()) return;
        var want = e.Value;
        Host!._host.Settings.NotificationInject = want;
        Host!._host.Settings.Save();

#if ANDROID
        if (want && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            try
            {
                var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
                if (status != PermissionStatus.Granted)
                    status = await Permissions.RequestAsync<Permissions.PostNotifications>();
                if (status != PermissionStatus.Granted)
                    Host!.StatusMarquee.Text = "未授予通知权限：系统可能不显示保活通知";
            }
            catch { /* ignore */ }
        }

        Platforms.Android.AndroidProgramWakeLock.RefreshNotificationInject(want);
        Host!.StatusMarquee.Text = want
            ? "已开启通知注入：有子程序运行时将显示前台通知"
            : "已关闭通知注入：不再使用通知保活";
#elif IOS && !MACCATALYST
        if (want)
        {
            var granted = await Platforms.iOS.IosProgramNotifyHelper.RequestPermissionAsync();
            if (!granted)
                Host!.StatusMarquee.Text = "未授予通知权限：系统可能不显示运行通知";
        }

        Platforms.iOS.IosProgramNotifyHelper.RefreshNotificationInject(want);
        Host!.StatusMarquee.Text = want
            ? "已开启通知注入：有子程序运行时将显示本地通知"
            : "已关闭通知注入：不再显示运行通知";
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>勾选无障碍时顺带打开通知注入（可再单独取消；取消不影响无障碍）。</summary>
    internal void EnsureNotificationInjectOnFromA11y()
    {
        if (!SupportsPhoneInjectUi()) return;
        if (Host!._host.Settings.NotificationInject && Host!.PageOptions.NotifyInjectCheck.IsChecked == true)
            return;
        Host!._host.Settings.NotificationInject = true;
        Host!._host.Settings.Save();
        Host!._notifyInjectUpdating = true;
        try { Host!.PageOptions.NotifyInjectCheck.IsChecked = true; }
        finally { Host!._notifyInjectUpdating = false; }
#if ANDROID
        Platforms.Android.AndroidProgramWakeLock.RefreshNotificationInject(true);
        _ = RequestNotifyPermissionQuietAsync();
#elif IOS && !MACCATALYST
        Platforms.iOS.IosProgramNotifyHelper.RefreshNotificationInject(true);
        _ = Platforms.iOS.IosProgramNotifyHelper.RequestPermissionAsync();
#endif
    }

#if ANDROID
    internal static async Task RequestNotifyPermissionQuietAsync()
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

    internal void WireA11yInjectUi()
    {
        Host!.PageOptions.A11yInjectRow.IsVisible = SupportsPhoneInjectUi();
        if (!Host!.PageOptions.A11yInjectRow.IsVisible) return;

        if (DeviceInfo.Platform == DevicePlatform.iOS)
        {
            Host!.PageOptions.A11yInjectTipLabel.Text = Loc.T("Opt.A11yInjectTip.iOS");
            return;
        }

#if ANDROID
        if (Host!._a11yInjectWired) return;
        Host!._a11yInjectWired = true;
        Platforms.Android.FlyScreenInputAccessibilityService.EnsureSettingsWatch();
        Platforms.Android.FlyScreenInputAccessibilityService.EnabledChanged += () =>
            MainThread.BeginInvokeOnMainThread(Host!.PageTransfer.SyncA11yInjectCheck);
#endif
    }

    internal void SyncA11yInjectCheck()
    {
        if (!Host!.PageOptions.A11yInjectRow.IsVisible) return;
        Host!._a11yInjectUpdating = true;
        try
        {
#if ANDROID
            // 只跟服务是否真的在跑。系统里开关还在、服务已停止时取消勾选。
            Host!.PageOptions.A11yInjectCheck.IsChecked = Platforms.Android.FlyScreenInputAccessibilityService.IsConnected;
#else
            // iOS 无跨应用注入服务，保持未勾选
            Host!.PageOptions.A11yInjectCheck.IsChecked = false;
#endif
        }
        finally
        {
            Host!._a11yInjectUpdating = false;
        }
    }

    /// <summary>从系统设置返回时可调用，刷新无障碍勾选状态。绑定可能略晚，补两次。</summary>
    public void RefreshA11yInjectFromResume()
    {
        Host!.PageTransfer.SyncA11yInjectCheck();
        var gen = ++Host!._a11yRefreshGen;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () =>
        {
            if (gen == Host!._a11yRefreshGen) Host!.PageTransfer.SyncA11yInjectCheck();
        });
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1200), () =>
        {
            if (gen == Host!._a11yRefreshGen) Host!.PageTransfer.SyncA11yInjectCheck();
        });
    }

    internal async void A11yInject_Changed(object? sender, CheckedChangedEventArgs e)
    {
        if (Host!._a11yInjectUpdating || !SupportsPhoneInjectUi()) return;

#if ANDROID
        var wantOn = e.Value;
        var connected = Platforms.Android.FlyScreenInputAccessibilityService.IsConnected;
        var listed = Platforms.Android.FlyScreenInputAccessibilityService.IsListedInSecureSettings();

        if (wantOn)
        {
            // 开启无障碍时自动勾选通知注入；之后可单独取消通知，不牵动无障碍
            EnsureNotificationInjectOnFromA11y();
            if (connected) return;
            // 系统里没登记服务（清单缺声明 / 装的是旧包）时，跳过去也是一张空列表
            if (!Platforms.Android.FlyScreenInputAccessibilityService.IsPresentInSystem())
            {
                await Host!.ShowAlertAsync(
                    Loc.T("Opt.A11yInjectOpenTitle"),
                    Loc.T("Opt.A11yInjectMissing"),
                    "确定");
                Host!.PageTransfer.SyncA11yInjectCheck();
                return;
            }
            // 设置里已开但未连上：仍引导去设置重新开关
            var go = await Host!.ShowAlertAsync(
                Loc.T("Opt.A11yInjectOpenTitle"),
                Loc.T("Opt.A11yInjectOpenBody"),
                Loc.T("Opt.A11yInjectGo"),
                Loc.T("Opt.A11yInjectLater"));
            if (go)
                Platforms.Android.FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
            // 未真正连上前：设置已开则保持勾选，否则弹回
            Host!.PageTransfer.SyncA11yInjectCheck();
            return;
        }

        // 关闭无障碍：不改动通知注入勾选。停用是异步的，成功时等服务断开再刷新，避免马上被旧状态勾回去。
        if (connected)
        {
            if (!Platforms.Android.FlyScreenInputAccessibilityService.TryDisableSelf())
                Host!.PageTransfer.SyncA11yInjectCheck();
            return;
        }

        if (listed)
            Platforms.Android.FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
        Host!.PageTransfer.SyncA11yInjectCheck();
#elif IOS && !MACCATALYST
        if (e.Value)
        {
            await Host!.ShowAlertAsync(
                Loc.T("Opt.A11yInjectOpenTitle"),
                Loc.T("Opt.A11yInjectOpenBody.iOS"),
                "确定");
            Host!.PageTransfer.SyncA11yInjectCheck();
        }
#else
        await Task.CompletedTask;
#endif
    }
    internal void AddPeer_Clicked(object? sender, EventArgs e)
    {
        Host!.PageNetwork.RefreshDiscovery();
        if (Host!._discovery.Count == 0)
        {
            Host!.Nav.ShowPage(2);
            Host!.PageNetwork.ShowNetworkSubPage("devices");
            Host!.StatusMarquee.Text = "暂无新发现的电脑，请先刷新发现";
            return;
        }

        var first = Host!._discovery[0];
        TryAddPeer(first.MachineName, first.DeviceId, first.Ip);
    }

    internal void RemovePeer_Clicked(object? sender, EventArgs e)
    {
        if (Host!.PageBasic.Selected == null || !Host!.PageBasic.Selected.CanRemove)
        {
            Host!.StatusMarquee.Text = "请先选中一台可移除的对端电脑";
            return;
        }

        RemoveSlot(Host!.PageBasic.Selected);
    }

    internal void RemoveSlot(MachineSlot slot)
    {
        var name = slot.Name;
        slot.Name = "";
        slot.IsLocal = false;
        slot.Enabled = false;
        slot.OutboundOk = false;
        slot.InboundOk = false;
        slot.RefreshStatus();
        Host!.PageBasic.Selected = null;
        PersistSlotsFromUi();
        if (!string.IsNullOrWhiteSpace(name))
            Host!._host.Connections.ClearLayoutJoin(name);
        Host!.PageBasic.RebuildMatrix();
        Host!.PageNetwork.RefreshDiscovery();
        Host!.StatusMarquee.Text = string.IsNullOrWhiteSpace(name) ? "已移除" : $"已移除 {name}";
        if (!string.IsNullOrWhiteSpace(name))
            _ = RemovePeerAndSyncAsync(name);
    }

    internal async Task RemovePeerAndSyncAsync(string name)
    {
        try
        {
            await Host!._host.Connections.DropPeerAsync(name);
            await Host!._host.BroadcastLayoutSyncAsync();
            await Host!._host.Connections.PruneUnconfiguredLinksAsync();
        }
        catch
        {
            // ignore
        }
    }

    internal void TryAddPeer(string name) => TryAddPeer(name, null, null);

    internal void TryAddPeer(string name, string? deviceId, string? ip)
    {
        if (Host!._host.Connections.IsLayoutIneligiblePeer(name))
        {
            Host!.StatusMarquee.Text = $"{name} 没有本地通道，不能加入电脑布局；请在设备管理中投影";
            return;
        }

        // 同名两台各按设备 Id 各占一格；没有设备 Id 的旧端才退回按名字判重
        // 只统计有名字的格子：空位残留身份（历史脏数据）不算，否则会「提示已在布局中但看不见」
        var peerId = FlyScreen.Services.Network.PeerId.For(deviceId, name);
        if (Host!.PageBasic.Slots.Any(s => !string.IsNullOrWhiteSpace(s.Name)
                                           && string.Equals(s.DeviceId, peerId, StringComparison.OrdinalIgnoreCase))
            || (!FlyScreen.Services.Network.PeerId.IsDeviceKey(peerId)
                && Host!.PageBasic.Slots.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))))
        {
            Host!.StatusMarquee.Text = $"{name} 已在布局中";
            return;
        }

        var empty = Host!.PageBasic.Slots.FirstOrDefault(s => s.IsEmpty);
        if (empty == null)
        {
            Host!.StatusMarquee.Text = "没有空的机器槽位，请先移除一台电脑。";
            return;
        }

        empty.Name = name;
        empty.DeviceId = peerId;
        if (!string.IsNullOrWhiteSpace(ip)) empty.ResolvedIp = ip!;
        empty.Enabled = true;
        empty.IsLocal = false;
        empty.RefreshStatus();
        MachineSlot.SyncAddressHints(Host!.PageBasic.Slots);
        PersistSlotsFromUi();
        Host!._host.Connections.ArmLayoutJoin(name);
        Host!.PageBasic.RebuildMatrix();
        Host!.StatusMarquee.Text = $"已添加 {name}，正在连接";
        Host!.PageNetwork.RefreshDiscovery();
        Host!.Nav.ShowPage(0);
        _ = ConnectAddedPeerAsync();
    }

    internal void PersistSlotsFromUi()
    {
        var slots = Host!.PageBasic.Slots.Select(s => s.Name?.Trim() ?? "").ToList();
        var ids = Host!.PageBasic.Slots.Select(s => (s.DeviceId ?? "").Trim()).ToList();
        Host!._host.Settings.ReplaceLayoutSlots(slots, ids);
        Host!._host.Settings.Save();
    }

    internal async Task ConnectAddedPeerAsync()
    {
        try
        {
            await Host!._host.BroadcastLayoutMergeAsync();
            await Host!._host.Connections.ReconnectNowAsync();
        }
        catch
        {
            // 密钥不一致时由连接层提示
        }
    }

    internal async void DirectTransfer_Clicked(object? sender, EventArgs e)
    {
        var page = new DirectTransferPage(Host!._host);
        // 与添加程序等同用 MauiDialogShell 遮罩卡，标题只在壳顶栏一次
        await Host!.PageLog.PushModalAsync(page, withNavBar: false);
        if (await page.Result)
            Host!.Nav.ShowPage(3);
    }

    internal async void OpenInbox_Clicked(object? sender, EventArgs e)
    {
        var dir = Host!._host.Transfers.InboxDirectory;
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
                await Host!.ShowAlertAsync(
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
            await Host!.ShowAlertAsync(Loc.T("Xfer.OpenInbox"), $"{dir}\n{ex.Message}", "OK");
        }
    }

    internal async void ReceiveClipboardFiles_Clicked(object? sender, EventArgs e)
    {
        if (!Host!._host.Transfers.HasRemotePendingFiles)
        {
            Host!.StatusMarquee.Text = Loc.T("Xfer.NoPendingClipboard");
            return;
        }

        Host!.StatusMarquee.Text = Loc.T("Xfer.ReceivingClipboard");
        try
        {
            var files = await Host!._host.Transfers.PullRemoteFilesForPasteAsync().ConfigureAwait(true);
            Host!.StatusMarquee.Text = files is { Count: > 0 }
                ? string.Format(Loc.T("Xfer.ReceivedClipboard"), files.Count)
                : Loc.T("Xfer.ReceiveClipboardFail");
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = ex.Message;
        }
    }

    internal async void ClearTransfers_Clicked(object? sender, EventArgs e)
    {
        var hasReceive = Host!._host.Transfers.Items.ToList().Any(i =>
            i.Direction == TransferDirection.Receive
            && i.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled);
        if (!hasReceive)
        {
            Host!._host.Transfers.ClearCompleted(deleteReceiveFiles: false);
            return;
        }

        var choice = await Host!.PageLog.ShowConfirmAsync(ConfirmPage.ForTransferDelete(
            Loc.T("Xfer.ConfirmClearTitle"),
            Loc.T("Xfer.ConfirmClearReceive")));
        if (choice == UiConfirmChoice.Cancel) return;
        Host!._host.Transfers.ClearCompleted(deleteReceiveFiles: choice == UiConfirmChoice.Primary);
    }

    internal void TransferFileName_Tapped(object? sender, TappedEventArgs e)
    {
        TransferItem? item = e.Parameter as TransferItem
            ?? (sender as BindableObject)?.BindingContext as TransferItem;
        if (item != null)
            RevealTransferPath(item);
    }

    internal void RevealTransferPath(TransferItem item)
    {
#if ANDROID
        if (!string.IsNullOrWhiteSpace(item.FullPath)
            && item.FullPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
            && File.Exists(item.FullPath))
        {
            var installError = Platforms.Android.AndroidReceivedFiles.TryStartInstall(item.FullPath);
            Host!.StatusMarquee.Text = string.IsNullOrWhiteSpace(installError)
                ? "已打开系统安装界面"
                : installError;
            return;
        }

        if (!string.IsNullOrWhiteSpace(item.FullPath) && File.Exists(item.FullPath))
        {
            _ = OpenAndroidReceivedFileAsync(item.FullPath);
            return;
        }
#endif
        if (!FlyScreen.Helpers.PathReveal.TryReveal(item.FullPath, out var error))
            Host!.StatusMarquee.Text = string.IsNullOrWhiteSpace(error) ? "无法打开所在文件夹" : error;
    }

#if ANDROID
    private async Task OpenAndroidReceivedFileAsync(string path)
    {
        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                File = new ReadOnlyFile(path)
            });
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = "无法打开文件: " + ex.Message;
        }
    }
#endif

    internal async void DeleteTransfer_Clicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: TransferItem item }) return;
        await DeleteTransferAsync(item);
    }

    internal async Task DeleteTransferAsync(TransferItem item)
    {
        if (item.State is TransferState.Queued or TransferState.Transferring)
        {
            Host!._host.Transfers.RemoveItem(item, deleteCache: true);
            return;
        }

        if (item.Direction != TransferDirection.Receive)
        {
            Host!._host.Transfers.RemoveItem(item, deleteCache: false);
            return;
        }

        var choice = await Host!.PageLog.ShowConfirmAsync(ConfirmPage.ForTransferDelete(
            Loc.T("Xfer.ConfirmDeleteTitle"),
            Loc.T("Xfer.ConfirmDeleteReceive")));
        if (choice == UiConfirmChoice.Cancel) return;
        Host!._host.Transfers.RemoveItem(item, deleteCache: choice == UiConfirmChoice.Primary);
    }
}

