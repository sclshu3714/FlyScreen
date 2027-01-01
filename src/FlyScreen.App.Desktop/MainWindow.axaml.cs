using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using FlyBreadcrumbBar = FlyScreen.Ui.Avalonia.Controls.CapsuleBreadcrumbBar;
using FlyScreen.DesktopUi.Dialogs;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.DesktopUi.Services;
using FlyScreen.DesktopUi.Shell;
using FlyScreen.DesktopUi.Tools;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Avalonia;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Theme;
using GalleryNavEntry = FlyScreen.Ui.Navigation.GalleryNavEntry;
using GalleryNavItemEventArgs = FlyScreen.Ui.Navigation.GalleryNavItemEventArgs;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ToolBarItem = FlyScreen.Ui.Avalonia.Controls.ToolBarItem;

namespace FlyScreen.DesktopUi;

public partial class MainWindow : Window
{
    private readonly IDesktopShellHost _host;
    private readonly ObservableCollection<MachineSlot> _slots = [];
    private bool _syncingNav;
    private bool _syncingLayout;
    private bool _twoRowLayout = true;
    private DispatcherTimer? _refreshTimer;
    private Point _dragStart;
    private MachineSlot? _dragSlot;
    private Control? _dragSourceVisual;
    private bool _dragStarted;
    private MachineSlot? _selectedSlot;
    private MachineSlot? _lastClickSlot;
    private long _lastClickTicks;
    private Border? _dragGhost;
    private Control? _dragHighlight;
    private Cursor? _savedCursor;
    /// <summary>是否已把窗口光标改成 DragMove；结束拖拽时必须清，不能依赖 _savedCursor!=null（默认 Cursor 常为 null）。</summary>
    private bool _dragCursorActive;
    private readonly GitHubReleaseChecker _helpUpdater = new();
    private UpdateCheckResult? _helpLastCheck;
    private bool _helpUpdateReady;
    private bool _helpFixReady;
    private string _helpShownText = "";
    private bool _optionsFeatStacked;
    private string? _logProgramId;
    private string? _logProgramName;
    private int _logPageFromLatest;
    private int _logTotalPages;
    private DateTime? _logFrom;
    private DateTime? _logTo;
    private readonly ObservableCollection<AppLogEntry> _logItems = new();
    private bool _logStickToBottom = true;
    private bool _logFilterReady;
    private int _logKnownTotal;
    private AppLogEntry? _logWatermark;
    private bool _openProgramLog;
    private EdgeFileDragOverlay? _edgeFileDrag;
    private TrayIcon? _trayIcon;
    private readonly ObservableCollection<ConnectionEndpoint> _endpoints = [];
    private SettingsSnapshot? _settingsBaseline;
    private bool? _autoStartWant;
    private readonly ObservableCollection<DeviceInventoryItem> _deviceInventory = [];
    /// <summary>历史设备页的行（全部发现过、已合并去重）。</summary>
    private readonly ObservableCollection<DeviceInventoryItem> _deviceHistory = [];
    private string _networkSubPage = "conn";
    private int _discoveryRefreshQueued;
    private readonly FlyBreadcrumbBar _networkBreadcrumb = CreateBreadcrumb();
    private readonly FlyBreadcrumbBar _toolsBreadcrumb = CreateBreadcrumb();
    private bool _toolsBreadcrumbWired;
    /// <summary>帮助页内的胶囊导航（帮助 / 日志 / 关于），日志与关于已并入帮助页。</summary>
    private readonly FlyBreadcrumbBar _helpBreadcrumb = CreateBreadcrumb();
    private bool _helpBreadcrumbWired;
    private string _helpSubPage = "help"; // help | log | about
    /// <summary>设置页内的胶囊导航（设置 / 高级 / 安全），高级与安全已并入设置页。</summary>
    private readonly FlyBreadcrumbBar _settingsBreadcrumb = CreateBreadcrumb();

    /// <summary>胶囊导航统一外观：无边框外形、※ 自定义分隔、激活项底部短线、落 4 字宽。</summary>
    private static FlyBreadcrumbBar CreateBreadcrumb() => new()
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

    // 标题栏拖动：Wayland→BeginMoveDrag；X11→屏幕绝对坐标 - 抓取偏移
    private bool _titleMoving;
    private int _titleGrabOffsetX;
    private int _titleGrabOffsetY;

    /// <summary>满足 AVLN3001（XAML 运行时加载器/预览器）；正式启动请用带 host 的构造函数。</summary>
    public MainWindow()
    {
        if (!Design.IsDesignMode)
            throw new InvalidOperationException("MainWindow requires IDesktopShellHost.");
        _host = null!;
        InitializeComponent();
    }

    public MainWindow(IDesktopShellHost host)
    {
        ProgramUiHost.Register(new AvaloniaProgramUiHost());
        _host = host ?? throw new ArgumentNullException(nameof(host));
        InitializeComponent();
        // 日志、关于并进帮助页：由页内胶囊导航切换，侧栏不再单列
        MountHelpSubPages();
        // 高级、安全并进设置页：由页内胶囊导航切换，侧栏不再单列
        MountSettingsSubPages();
        Title = "玄鸟";
        TryApplyWindowIcon();
        ConfigureClientTitleBar();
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
                fps: choice.Fps, remoteControl: true, jpegQuality: choice.JpegQuality,
                privacyHostShield: choice.PrivacyHostShield,
                privacyHostShieldStyle: choice.PrivacyHostShieldStyle)
                .ConfigureAwait(true);
            if (!ok)
            {
                await _host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
            }
        };
        Opened += OnOpened;
        Closing += OnClosing;

        // 库 ToolBar 在 Relayout/换肤时会重设底色与下边线；本窗口内要求「无底色无边框」，此处守住
        FlattenToolBar(PageBasic.LayoutActionsBar);
        FlattenToolBar(PageTransfer.XferToolBar);
    }

    /// <summary>让库 ToolBar 保持透明无边框（库 ApplyChrome 会写回 Layer 底色 + 1px 下边线）。</summary>
    private static void FlattenToolBar(FlyScreen.Ui.Avalonia.Controls.ToolBar? bar)
    {
        if (bar is null) return;
        void Sync()
        {
            if (!bar.Background.Equals(Brushes.Transparent))
                bar.Background = Brushes.Transparent;
            if (bar.BorderThickness != default)
                bar.BorderThickness = default;
        }
        bar.PropertyChanged += (_, e) =>
        {
            if (e.Property == Border.BackgroundProperty || e.Property == Border.BorderThicknessProperty)
                Sync();
        };
        Sync();
    }

    /// <summary>
    /// 自绘标题栏（含投影按钮）。Linux 另规避系统标题栏中文乱码。
    /// </summary>
    private void ConfigureClientTitleBar()
    {
        SystemDecorations = SystemDecorations.None;
        ClientTitleBar.IsVisible = true;
        Title = "玄鸟";
        // 关掉系统装饰后窗口是直角。客户区保持透明，铺色只发生在圆角裁切内。
        TransparencyLevelHint =
        [
            WindowTransparencyLevel.Transparent,
            WindowTransparencyLevel.None
        ];
        Background = Brushes.Transparent;
        TransparencyBackgroundFallback = TryBrush("WinBg") ?? Brushes.White;
        UpdateWindowCornerRadius();

        SizeChanged += (_, _) => ApplyWindowRegion();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty
                || e.Property == ActualTransparencyLevelProperty
                || e.Property == OffScreenMarginProperty)
                UpdateWindowCornerRadius();
        };
    }

    private const double ChromeCornerRadius = 8;
    private int _regionKey = int.MinValue;

    private void ApplyWindowRegion()
    {
        var max = WindowState is WindowState.Maximized or WindowState.FullScreen;
        var radius = max ? 0 : ChromeCornerRadius;
        var key = HashCode.Combine(Bounds.Width, Bounds.Height, radius, RenderScaling);
        if (key == _regionKey)
            return;
        if (WindowsWindowCorner.Apply(this, radius))
            _regionKey = key;
    }

    private void UpdateWindowCornerRadius()
    {
        if (_updatingChrome || WindowChrome == null) return;
        _updatingChrome = true;
        try
        {
            // 分层透明窗在 Windows 最大化后整条标题栏收不到鼠标：按钮无悬停、双击/拖动也不还原。
            var max = WindowState is WindowState.Maximized or WindowState.FullScreen;
            var wantTransparent = !max;
            if (_chromeWantsTransparent != wantTransparent)
            {
                _chromeWantsTransparent = wantTransparent;
                if (wantTransparent)
                {
                    TransparencyLevelHint =
                    [
                        WindowTransparencyLevel.Transparent,
                        WindowTransparencyLevel.None
                    ];
                    Background = Brushes.Transparent;
                }
                else
                {
                    TransparencyLevelHint = [WindowTransparencyLevel.None];
                    Background = TryBrush("WinBg") ?? Brushes.White;
                }
            }

            if (max)
            {
                if (Background is SolidColorBrush { Color.A: 0 })
                    Background = TryBrush("WinBg") ?? Brushes.White;
                ApplyChromeShape(round: false);
                // 无边框最大化时系统把窗口伸出屏幕，不内缩则标题栏落在屏幕外
                if (WindowClip != null)
                    WindowClip.Margin = OffScreenMargin;
                ApplyWindowRegion();
                return;
            }

            // 还原后继续透明。不要因 ActualTransparencyLevel 还不是 Transparent 就把整窗铺成不透明直角。
            Background = Brushes.Transparent;
            TransparencyBackgroundFallback = TryBrush("WinBg") ?? Brushes.White;
            if (WindowClip != null)
                WindowClip.Margin = default;
            ApplyChromeShape(round: true);
            ApplyWindowRegion();
        }
        finally
        {
            _updatingChrome = false;
        }
    }

    /// <summary>外层按圆角裁切并铺色，直角不画，不描边。</summary>
    private void ApplyChromeShape(bool round)
    {
        if (WindowClip == null) return;
        WindowClip.ClipToBounds = round;
        WindowClip.CornerRadius = round ? new CornerRadius(ChromeCornerRadius) : default;
        WindowClip.Background = round
            ? TryBrush("WinBg") ?? Brushes.White
            : Brushes.Transparent;
    }

    private void ClientTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        // 点在标题按钮上时不要拖窗
        if (e.Source is Control src && IsTitleBarButton(src))
            return;

        if (e.ClickCount >= 2)
        {
            EndTitleMove(e.Pointer);
            // 拖动过程中已经还原过时，第二次按下不要再最大化回去
            if (!_restoredByTitleDrag)
                TitleMax_Click(sender, e);
            _restoredByTitleDrag = false;
            e.Handled = true;
            return;
        }

        _restoredByTitleDrag = false;

        // Wayland 只能走平台拖动；X11/WSL 上 BeginMoveDrag 常“假成功”却不动窗，必须用手势
        var wayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        if (wayland)
        {
            try
            {
                BeginMoveDrag(e);
                e.Handled = true;
                return;
            }
            catch
            {
                // fall through
            }
        }

        StartManualTitleMove(e);
    }

    private void StartManualTitleMove(PointerPressedEventArgs e)
    {
        // 屏幕绝对坐标 - 窗口左上角 = 抓取偏移（与客户区坐标无关，不会因 Position 异步更新而抖动）
        if (!LinuxScreenPointer.TryGetPosition(out var px, out var py))
        {
            // 无 X11 时退回 PointToScreen（仍可能略抖，但优于客户区增量）
            var screen = this.PointToScreen(e.GetPosition(this));
            px = screen.X;
            py = screen.Y;
        }

        _titleGrabOffsetX = px - Position.X;
        _titleGrabOffsetY = py - Position.Y;
        _titleMoving = true;
        e.Pointer.Capture(ClientTitleBar);
        e.Handled = true;
    }

    private void ClientTitleBar_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_titleMoving) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndTitleMove(e.Pointer);
            return;
        }

        int px, py;
        if (!LinuxScreenPointer.TryGetPosition(out px, out py))
        {
            var screen = this.PointToScreen(e.GetPosition(this));
            px = screen.X;
            py = screen.Y;
        }

        if (WindowState is WindowState.Maximized or WindowState.FullScreen)
        {
            RestoreFromTitleDrag(px, py);
            e.Handled = true;
            return;
        }

        var next = new PixelPoint(px - _titleGrabOffsetX, py - _titleGrabOffsetY);
        if (next != Position)
            Position = next;

        e.Handled = true;
    }

    /// <summary>最大化时拖标题栏先还原，并让光标仍落在标题栏抓取点附近。</summary>
    private void RestoreFromTitleDrag(int pointerX, int pointerY)
    {
        _restoredByTitleDrag = true;
        var scale = RenderScaling > 0 ? RenderScaling : 1;
        var maxWidthPx = Math.Max(1, Bounds.Width * scale);
        var ratio = Math.Clamp(_titleGrabOffsetX / maxWidthPx, 0, 1);
        WindowState = WindowState.Normal;

        var restoredPx = Math.Max(1, (int)Math.Round(Width * scale));
        var x = pointerX - (int)Math.Round(ratio * restoredPx);
        var captionGrab = (int)Math.Min(Math.Max(0, _titleGrabOffsetY), 32 * scale);
        var y = pointerY - captionGrab;
        Position = new PixelPoint(x, y);
        _titleGrabOffsetX = pointerX - Position.X;
        _titleGrabOffsetY = pointerY - Position.Y;
    }

    private void ClientTitleBar_PointerReleased(object? sender, PointerReleasedEventArgs e)
        => EndTitleMove(e.Pointer);

    private void ClientTitleBar_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        => EndTitleMove(null);

    private void EndTitleMove(IPointer? pointer)
    {
        if (!_titleMoving && pointer == null) return;
        _titleMoving = false;
        try { pointer?.Capture(null); } catch { /* ignore */ }
    }

    private static bool IsTitleBarButton(Control? c)
    {
        while (c != null)
        {
            if (c is Button) return true;
            c = c.GetVisualParent() as Control;
        }

        return false;
    }
    private void RefreshSlotBoundRemotes()
        => RemoteBindingHelper.ApplyToSlots(_slots, _host.Settings);

    internal void RemoteShadowMenu_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control fe) return;
        var slot = SlotFromControl(fe);
        if (slot == null || !slot.HasActiveRemote) return;
        e.Handled = true;
        OpenRemoteShadowMenu(fe, slot);
    }

    private void OpenRemoteShadowMenu(Control anchor, MachineSlot slot)
    {
        var menu = new ContextMenu();
        if (slot.CanSwitchRemote)
        {
            var switchItem = new MenuItem { Header = Loc.T("Remote.Switch") };
            switchItem.Click += async (_, _) => await PromptSwitchRemoteAsync(slot).ConfigureAwait(true);
            menu.Items.Add(switchItem);
        }

        var rebindItem = new MenuItem { Header = Loc.T("Remote.Rebind") };
        rebindItem.Click += async (_, _) => await PromptRebindRemoteAsync(slot).ConfigureAwait(true);
        menu.Items.Add(rebindItem);

        var projecting = slot.ActiveRemoteIsProjecting;
        var projectItem = new MenuItem
        {
            Header = projecting ? Loc.T("Remote.StopProject") : Loc.T("Remote.Project")
        };
        projectItem.Click += async (_, _) =>
        {
            if (projecting) await StopRemoteProjectAsync(slot).ConfigureAwait(true);
            else await StartRemoteProjectAsync(slot).ConfigureAwait(true);
        };
        menu.Items.Add(projectItem);
        menu.Open(anchor);
    }

    private async Task PromptSwitchRemoteAsync(MachineSlot slot)
    {
        if (slot.ActiveRemoteIsProjecting)
        {
            StatusText.Text = Loc.T("Remote.SwitchNeedStop");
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

        var choice = await PromptPickAsync(Loc.T("Remote.SwitchTitle"), labels).ConfigureAwait(true);
        if (choice < 0 || choice >= pool.Count) return;
        var pick = pool[choice];
        if (!RemoteBindingHelper.SetActive(_host.Settings, slot.Name, pick.RemoteId))
        {
            StatusText.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        _ = _host.BroadcastRemoteBindingSyncAsync();
        StatusText.Text = string.Format(Loc.T("Remote.Switched"), pick.RemoteName);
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
            StatusText.Text = Loc.T("Net.BindNoLayout");
            return;
        }

        var selected = await RemoteBindDialog.ShowAsync(this, binding.RemoteName, targets, binding.BoundLocalDeviceId)
            .ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(selected)) return;
        if (string.Equals(selected, binding.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))
            return;

        RemoteBindingHelper.Rebind(_host.Settings, binding, selected);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        _ = _host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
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

        await _host.Connections.RefreshConfiguredPeersAsync().ConfigureAwait(true);
        var remote = binding.RemoteName.Trim();
        var st = _host.Connections.GetPeerStatus(remote);
        if (!st.AnyAlive && !st.Bidirectional)
        {
            StatusText.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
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
                StatusText.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                return;
            }

            RemoteBindingHelper.SetProjecting(_host.Settings, binding, true);
            _host.Settings.Save();
            RefreshSlotBoundRemotes();
            _ = _host.BroadcastRemoteBindingSyncAsync();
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
        _ = _host.BroadcastRemoteBindingSyncAsync();
        StatusText.Text = string.Format(Loc.T("Remote.ProjectStopped"), binding.RemoteName);
    }

    private async Task<int> PromptPickAsync(string title, string[] options)
    {
        if (options.Length == 0) return -1;
        var dlg = new Window
        {
            Title = title,
            Width = 360,
            Height = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        var list = new ListBox { ItemsSource = options, Margin = new Thickness(12) };
        list.SelectedIndex = 0;
        var ok = new Button { Content = Loc.T("Dlg.Ok"), Width = 88 };
        var cancel = new Button { Content = Loc.T("Dlg.Cancel"), Width = 88, Margin = new Thickness(0, 0, 8, 0) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12),
            Spacing = 8,
            Children = { cancel, ok }
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(list);
        dlg.Content = root;

        var tcs = new TaskCompletionSource<int>();
        var settled = false;
        ok.Click += (_, _) =>
        {
            settled = true;
            tcs.TrySetResult(list.SelectedIndex);
            dlg.Close();
        };
        cancel.Click += (_, _) =>
        {
            settled = true;
            tcs.TrySetResult(-1);
            dlg.Close();
        };
        dlg.Closed += (_, _) =>
        {
            if (!settled) tcs.TrySetResult(-1);
        };
        await dlg.ShowDialog(this).ConfigureAwait(true);
        return await tcs.Task.ConfigureAwait(true);
    }

    private void LocateLayoutSlot(int index)
    {
        ShowPage(0);
        if (index < 0 || index >= _slots.Count) return;
        SelectSlot(_slots[index]);
        StatusText.Text = string.Format(Loc.T("Net.LocatedSlot"), _slots[index].PositionLabel);
    }
    internal void DevicePrimaryAction_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: DeviceInventoryItem item }) return;
        if (item.HasLocalChannel)
        {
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

    internal void DeviceSecondaryAction_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: DeviceInventoryItem item }) return;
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
            _ = PromptUnbindDeviceAsync(item);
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
            StatusText.Text = string.Format(Loc.T("Remote.ProjectStopped"), remote);
            return;
        }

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

        var choice = await RemoteBindDialog.ShowChoiceAsync(
                this, remote, targets, LocalPeerIdentity.MachineName, _host.Settings, BuildTargets)
            .ConfigureAwait(true);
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

    private async Task PromptUnbindDeviceAsync(DeviceInventoryItem item)
    {
        var confirm = await ConfirmDialog.ShowAsync(this,
            Loc.T("Net.BindTitle"),
            string.Format(Loc.T("Net.UnbindConfirm"), item.Name),
            Loc.T("Dlg.Ok")).ConfigureAwait(true);
        if (confirm != UiConfirmChoice.Primary) return;

        RemoteBindingHelper.Unbind(_host.Settings, item);
        _host.Settings.Save();
        RefreshSlotBoundRemotes();
        RefreshDiscovery();
        _ = _host.Connections.RefreshConfiguredPeersAsync();
        _ = _host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
        StatusText.Text = string.Format(Loc.T("Net.UnbindDone"), item.Name);
    }
    private IBrush? TryGetHelpBrush(string key)
    {
        if (Application.Current?.Resources.TryGetResource(key, null, out var r) == true && r is IBrush b)
            return b;
        if (Resources.TryGetResource(key, null, out var local) && local is IBrush lb)
            return lb;
        return null;
    }

    private TextBlock HelpDocTitle(string text) => new()
    {
        Text = text,
        FontSize = 16,
        FontWeight = FontWeight.SemiBold,
        Foreground = HelpTextBrush(),
        Margin = new Thickness(0, 0, 0, 10),
        TextWrapping = TextWrapping.Wrap
    };

    private TextBlock HelpHeading(string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontWeight = FontWeight.SemiBold,
        Foreground = HelpTextBrush(),
        Margin = new Thickness(0, 12, 0, 6),
        TextWrapping = TextWrapping.Wrap
    };

    private TextBlock HelpPara(string text, bool muted = true) => new()
    {
        Text = text,
        Foreground = muted ? HelpMutedBrush() : HelpTextBrush(),
        Margin = new Thickness(0, 0, 0, 4),
        TextWrapping = TextWrapping.Wrap,
        FontFamily = muted
            ? FontFamily
            : new FontFamily("Consolas, DejaVu Sans Mono, monospace")
    };

    private void AddHelpNumbered(params string[] items)
    {
        for (var i = 0; i < items.Length; i++)
            PageHelp.HelpContent.Children.Add(HelpPara($"{i + 1}. {items[i]}"));
    }

    private void AddHelpBullets(params string[] items)
    {
        foreach (var item in items)
            PageHelp.HelpContent.Children.Add(HelpPara("• " + item));
    }

    private static void TryOpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }
    internal void LayoutSegOne_Click(object? sender, RoutedEventArgs e) => SetLayoutSegIndex(0);

    internal void LayoutSegTwo_Click(object? sender, RoutedEventArgs e) => SetLayoutSegIndex(1);

    private void SetLayoutSegIndex(int index, bool apply = true)
    {
        if (PageBasic.LayoutSegOneBtn != null)
            PageBasic.LayoutSegOneBtn.Appearance = index == 0 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        if (PageBasic.LayoutSegTwoBtn != null)
            PageBasic.LayoutSegTwoBtn.Appearance = index == 1 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        if (!apply) return;
        if (_syncingLayout) return;
        _twoRowLayout = index == 1;
        ApplyLayoutGrid();
    }

    private void ApplyLayoutGrid()
    {
        if (PageBasic.MachineMatrix == null) return;

        _syncingLayout = true;
        try
        {
            var index = _twoRowLayout ? 1 : 0;
            SetLayoutSegIndex(index, apply: false);
        }
        finally
        {
            _syncingLayout = false;
        }

        ApplyUniformGridDimensions(_twoRowLayout);
        RefreshPositionLabels(_twoRowLayout);
    }

    private void ApplyUniformGridDimensions(bool twoRow)
    {
        // 重建 ItemsPanel，避免仅改 Rows/Columns 时 Avalonia UniformGrid 不刷新
        PageBasic.MachineMatrix.ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid
        {
            Rows = twoRow ? 2 : 1,
            Columns = twoRow ? 2 : 4
        });
        PageBasic.MachineMatrix.InvalidateMeasure();
        PageBasic.MachineMatrix.InvalidateArrange();
        PageBasic.MachineMatrix.UpdateLayout();
    }

    private void RefreshPositionLabels(bool? twoRowOverride = null)
    {
        var twoRow = twoRowOverride ?? _twoRowLayout;
        for (var i = 0; i < _slots.Count; i++)
        {
            _slots[i].Index = i;
            _slots[i].SetLayoutHint(twoRow);
        }

        MachineSlot.SyncLocalLayoutIndices(_slots);
    }

    private void ApplyLayoutFromSettings()
    {
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        if (s.RepairDeviceKeySlotNames(k => _host.Connections.DisplayNameOf(k)))
        {
            s.Save();
            _ = _host.BroadcastLayoutSyncAsync();
        }
        _twoRowLayout = s.TwoRow;
        SetLayoutSegIndex(_twoRowLayout ? 1 : 0, apply: false);

        for (var i = 0; i < 4; i++)
        {
            var name = i < s.MachineSlots.Count ? s.MachineSlots[i] : "";
            name = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
            var slot = _slots[i];
            var isLocal = string.Equals(name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            slot.Name = name;
            slot.DeviceId = isLocal ? "" : s.SlotPeerId(i);
            slot.Enabled = !string.IsNullOrWhiteSpace(name);
            slot.IsLocal = isLocal;
            if (slot.IsLocal)
            {
                slot.OutboundOk = true;
                slot.InboundOk = true;
            }
            else if (!string.IsNullOrEmpty(name))
            {
                var st = _host.Connections.GetPeerStatus(slot.DeviceId);
                slot.OutboundOk = st.Outbound;
                slot.InboundOk = st.Inbound;
                if (!string.IsNullOrEmpty(st.DiscoveredIp))
                    slot.ResolvedIp = st.DiscoveredIp;
            }
            else
            {
                slot.OutboundOk = false;
                slot.InboundOk = false;
                slot.ResolvedIp = "";
            }

            slot.RefreshStatus();
        }

        MachineSlot.SyncAddressHints(_slots);
        MachineSlot.SyncLocalLayoutIndices(_slots);
        ApplyLayoutGrid();
        RefreshSlotBoundRemotes();
        RefreshDiscovery();
    }
    private string GetSecurityKey() => PageSecurity.SecurityKeyBox.Password ?? "";

    /// <summary>界面未装入密钥时保留已保存值。只有首次安装和用户点「生成新密钥」才换密钥。</summary>
    private void ApplySecurityKeyFromUi(FlyScreen.Models.AppSettings s)
    {
        var uiKey = GetSecurityKey().Trim();
        if (uiKey.Length == 0 && !string.IsNullOrWhiteSpace(s.SecurityKey))
            return;
        s.SecurityKey = uiKey;
    }

    private void SetSecurityKey(string key) => PageSecurity.SecurityKeyBox.Password = key ?? "";

    internal void NewKey_Click(object? sender, RoutedEventArgs e)
    {
        SetSecurityKey(AppSettings.GenerateKey());
        PageSecurity.SecurityKeyBox.IsPasswordRevealed = true;
    }

    internal async void SyncKey_Click(object? sender, RoutedEventArgs e)
    {
        var s = _host.Settings;
        var prevKey = s.SecurityKey ?? "";
        ApplySettingsFromUi();
        var (ok, msg) = await _host.SyncSecurityKeyAsync();
        if (ok)
            await _host.ApplyNetworkingAsync(s.TcpPort, s.UdpPort, s.PreferredNicId ?? "", s.PreferredLocalIp ?? "", prevKey);
        StatusText.Text = msg;
    }

    internal async void CopyKey_Click(object? sender, RoutedEventArgs e)
    {
        var key = GetSecurityKey().Trim();
        if (string.IsNullOrEmpty(key))
        {
            StatusText.Text = Loc.T("Sec.CopyEmpty");
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
            {
                StatusText.Text = Loc.T("Sec.CopyFail");
                return;
            }

            await clipboard.SetTextAsync(key).ConfigureAwait(true);
            StatusText.Text = Loc.T("Sec.CopyOk");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    internal async void Reconnect_Click(object? sender, RoutedEventArgs e)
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
        if (s.BrowserPort != prevBrowser)
            await _host.ApplyBrowserGatewayPortAsync();
        StatusText.Text = "正在重新连接…";
    }

    internal void RefreshNics_Click(object? sender, RoutedEventArgs e) => RefreshNics();

    private void RefreshNics()
    {
        var nics = NicService.ListSelectableIpv4Nics();
        PageNetwork.NicCombo.ItemsSource = nics;
        PageNetwork.NicCombo.SelectedItem = null;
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

    internal async void RefreshDiscovery_Click(object? sender, RoutedEventArgs e)
    {
        StatusText.Text = Loc.T("Net.RefreshDiscovery");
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
        StatusText.Text = Loc.T("Net.DeviceMgmtTitle") + " · " + Loc.T("Net.RefreshDiscovery");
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
            _host.Connections.BuildPeerPathContext(),
            DeviceLedger.Current);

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

        if (PageNetwork.DiscoveryList != null)
            PageNetwork.DiscoveryList.ItemsSource = UnusedDiscoveredPeers();
    }
    private void ApplyLocalizedChrome()
    {
        BuildNavItems();
        PageTools.ToolsTitleText.Text = Loc.T("Tool.Title");
        PageTools.ToolsHintText.Text = Loc.T("Tool.Hint");
        if (PageTools.ToolsImportBtn != null)
            PageTools.ToolsImportBtn.Content = Loc.T("Tool.Import");
        PageLog.LogTitleText.Text = Loc.T("Log.Title");
        RefreshToolsPage();
        BuildToolBars();
        EnsureLogLevelFilterItems();
        RefreshLogHint();
        PagePrograms.ProgTitleText.Text = Loc.T("Prog.Title");
        PagePrograms.ProgHintText.Text = Loc.T("Prog.Hint");
        PagePrograms.ProgColName.Text = Loc.T("Prog.ColName");
        PagePrograms.ProgColLang.Text = Loc.T("Prog.ColLang");
        PagePrograms.ProgColSize.Text = Loc.T("Prog.ColSize");
        PagePrograms.ProgColStatus.Text = Loc.T("Prog.ColStatus");
        PagePrograms.ProgColActions.Text = Loc.T("Prog.ColActions");
        PageHelp.HelpDocBtn.Content = Loc.T("Help.ShowDoc");
        RefreshHelpToolbarLabels();
        RefreshAboutPage();
        RefreshHelpBreadcrumb();
        RefreshSettingsBreadcrumb();
        if (PageHelp.IsVisible)
            PageHelp.ShowHelpSubPage(_helpSubPage);
        if (PageSettings.IsVisible)
            PageSettings.ShowSettingsSubPage(_settingsSubPage);
        ApplyBtn.Content = Loc.T("Btn.Apply");
        HideTrayBtn.Content = Loc.T("Btn.HideTray");
        ExitBtn.Content = Loc.T("Btn.Exit");
        if (PageSettings.BasicTitleText != null) PageSettings.BasicTitleText.Text = Loc.T("Basic.Title");
        if (PageSettings.EnableIpv6Check != null) PageSettings.EnableIpv6Check.Content = Loc.T("Basic.EnableIpv6");
        if (PageSettings.EnableIpv6Check != null) ToolTip.SetTip(PageSettings.EnableIpv6Check, Loc.T("Basic.EnableIpv6Tip"));
        if (PageSettings.HotTitleText != null) PageSettings.HotTitleText.Text = Loc.T("Hot.Title");
        if (PageSettings.HotSwitchText != null) PageSettings.HotSwitchText.Text = Loc.T("Hot.Switch");
        if (PageSettings.HotF != null) PageSettings.HotF.Content = Loc.T("Hot.F14");
        if (PageSettings.HotNum != null) PageSettings.HotNum.Content = Loc.T("Hot.Num");
        if (PageSettings.HotOff != null) PageSettings.HotOff.Content = Loc.T("Hot.Off");
        if (PageSettings.HotSettingsLabel != null) PageSettings.HotSettingsLabel.Text = Loc.T("Hot.Settings");
        if (PageSettings.HotReconnectLabel != null) PageSettings.HotReconnectLabel.Text = Loc.T("Hot.Reconnect");
        if (PageSettings.HotExitLabel != null) PageSettings.HotExitLabel.Text = Loc.T("Hot.Exit");
        if (PageSettings.HotLockLabel != null) PageSettings.HotLockLabel.Text = Loc.T("Hot.Lock");
        if (PageSettings.SysTitleText != null) PageSettings.SysTitleText.Text = Loc.T("Sys.Title");
        if (PageSettings.SysStyleLabel != null) PageSettings.SysStyleLabel.Text = Loc.T("Sys.Style");
        if (PageSettings.SysLangLabel != null) PageSettings.SysLangLabel.Text = Loc.T("Sys.Language");
        if (PageSettings.SysWallpaperLabel != null) PageSettings.SysWallpaperLabel.Text = Loc.T("Sys.Wallpaper");
        if (PageSettings.WallpaperPickBtn != null) PageSettings.WallpaperPickBtn.Content = Loc.T("Sys.WallpaperPick");
        if (PageSettings.WallpaperClearBtn != null) PageSettings.WallpaperClearBtn.Content = Loc.T("Sys.WallpaperClear");
        ToolTip.SetTip(PageSettings.ThemeCombo, Loc.T("Sys.StyleTip"));
        ToolTip.SetTip(PageSettings.LanguageCombo, Loc.T("Sys.LangTip"));
        if (PageSettings.SysWallpaperLabel != null) ToolTip.SetTip(PageSettings.SysWallpaperLabel, Loc.T("Sys.WallpaperTip"));
        if (PageSettings.WallpaperPickBtn != null) ToolTip.SetTip(PageSettings.WallpaperPickBtn, Loc.T("Sys.WallpaperTip"));
        RefreshThemeComboLabels();
        RefreshWallpaperUi();
        ApplyTrayLocalized();
        if (PageTransfer.XferTitleText != null) PageTransfer.XferTitleText.Text = Loc.T("Xfer.Title");
        if (PageTransfer.XferHintText != null) PageTransfer.XferHintText.Text = Loc.T("Xfer.Hint");
        if (PageTransfer.DirectTransferBtn != null) PageTransfer.DirectTransferBtn.Header = Loc.T("Xfer.Direct");
        if (PageTransfer.OpenInboxBtn != null) PageTransfer.OpenInboxBtn.Header = Loc.T("Xfer.OpenInbox");
        if (PageTransfer.ReceiveClipboardBtn != null) PageTransfer.ReceiveClipboardBtn.Header = Loc.T("Xfer.ReceiveClipboard");
        if (PageTransfer.ClearTransfersBtn != null) PageTransfer.ClearTransfersBtn.Header = Loc.T("Xfer.ClearDone");
        if (PageTransfer.XferColDir != null) PageTransfer.XferColDir.Text = Loc.T("Xfer.Col.Dir");
        if (PageTransfer.XferColName != null) PageTransfer.XferColName.Text = Loc.T("Xfer.Col.Name");
        if (PageTransfer.XferColPeer != null) PageTransfer.XferColPeer.Text = Loc.T("Xfer.Col.Peer");
        if (PageTransfer.XferColSize != null) PageTransfer.XferColSize.Text = Loc.T("Xfer.Col.Size");
        if (PageTransfer.XferColStatus != null) PageTransfer.XferColStatus.Text = Loc.T("Xfer.Col.Status");
        if (PageTransfer.TransferPlaceholder != null) PageTransfer.TransferPlaceholder.Text = Loc.T("Xfer.Empty");
        if (PageNetwork.NicTitleText != null) PageNetwork.NicTitleText.Text = Loc.T("Net.NicTitle");
        if (PageNetwork.NicHintText != null) PageNetwork.NicHintText.Text = Loc.T("Net.NicHint");
        if (PageNetwork.RefreshNicsBtn != null) ToolTip.SetTip(PageNetwork.RefreshNicsBtn, Loc.T("Net.RefreshNics"));
        if (PageNetwork.TcpPortLabel != null) PageNetwork.TcpPortLabel.Text = Loc.T("Net.TcpPortShort");
        if (PageNetwork.UdpPortLabel != null) PageNetwork.UdpPortLabel.Text = Loc.T("Net.UdpPortShort");
        if (PageNetwork.BrowserPortLabel != null) PageNetwork.BrowserPortLabel.Text = Loc.T("Net.BrowserPortShort");
        if (PageNetwork.ConnConfigTitleText != null) PageNetwork.ConnConfigTitleText.Text = Loc.T("Net.ConnConfigTitle");
        if (PageNetwork.ConnConfigHintText != null) PageNetwork.ConnConfigHintText.Text = Loc.T("Net.ConnConfigHint");
        if (PageNetwork.ConnColType != null) PageNetwork.ConnColType.Text = Loc.T("Net.Col.Type");
        if (PageNetwork.ConnColAddr != null) PageNetwork.ConnColAddr.Text = Loc.T("Net.Col.Address");
        if (PageNetwork.ConnColOp != null) PageNetwork.ConnColOp.Text = Loc.T("Net.Col.Action");
        if (PageNetwork.ConnRelayNodeText != null) PageNetwork.ConnRelayNodeText.Text = Loc.T("Net.RelayNode");
        if (PageNetwork.AddEndpointBtn != null) ToolTip.SetTip(PageNetwork.AddEndpointBtn, Loc.T("Net.AddEndpoint"));
        if (PageNetwork.DiscoveryTitleText != null) ApplyDevicePageChrome();
        if (PageNetwork.RefreshDiscoveryBtn != null) ToolTip.SetTip(PageNetwork.RefreshDiscoveryBtn, Loc.T("Net.RefreshDiscovery"));
        if (PageNetwork.RefreshDiscoveryBtn != null) PageNetwork.RefreshDiscoveryBtn.Content = Loc.T("Net.RefreshDiscovery");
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
        Title = Loc.T("App.Name");
        if (PageSecurity.SecurityTitleText != null) PageSecurity.SecurityTitleText.Text = Loc.T("Sec.Title");
        if (PageSecurity.SecurityHintText != null) PageSecurity.SecurityHintText.Text = Loc.T("Sec.Hint");
        if (PageSecurity.NewKeyBtn != null) PageSecurity.NewKeyBtn.Content = Loc.T("Sec.NewKey");
        if (PageSecurity.SyncKeyBtn != null) PageSecurity.SyncKeyBtn.Content = Loc.T("Sec.SyncKey");
        if (PageSecurity.CopyKeyBtn != null) PageSecurity.CopyKeyBtn.Content = Loc.T("Sec.CopyKey");
        if (PageSecurity.SecuritySyncHintText != null) PageSecurity.SecuritySyncHintText.Text = Loc.T("Sec.SyncHint");

        if (PageOptions.FeatTitleText != null) PageOptions.FeatTitleText.Text = Loc.T("Feat.Title");
        if (PageOptions.BehTitleText != null) PageOptions.BehTitleText.Text = Loc.T("Beh.Title");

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
        ToolTip.SetTip(PageOptions.IdleActiveLabel, Loc.T("Tip.IdleActive"));
        ToolTip.SetTip(PageOptions.IdleActiveCombo, Loc.T("Tip.IdleActive"));
        PageOptions.IdleActiveUnitLabel.Text = Loc.T("Opt.IdleActive.Unit");
        RefreshIdleActiveCombo(_host.Settings.IdleActiveSeconds);
        SetOpt(PageOptions.MoveRelCheck, "Opt.MoveRel", "Tip.MoveRel");
        SetOpt(PageOptions.BlockCornerCheck, "Opt.BlockCorner", "Tip.BlockCorner");
        SetOpt(PageOptions.EasyMouseCheck, "Opt.EasyMouse", "Tip.EasyMouse");
        if (PageHelp.HelpResetServiceBtn != null)
        {
            PageHelp.HelpResetServiceBtn.Content = Loc.T("Help.ResetService");
            ToolTip.SetTip(PageHelp.HelpResetServiceBtn, Loc.T("Help.ResetService.Tip"));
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
    }

    private static void SetOpt(CheckBox box, string contentKey, string tipKey)
    {
        box.Content = Loc.T(contentKey);
        ToolTip.SetTip(box, Loc.T(tipKey));
    }

    private void LoadEdgeCrossModeUi(int mode)
    {
        PageOptions.EdgeCrossBarrierRadio.IsChecked = mode is < 1 or > 3;
        PageOptions.EdgeCrossDoubleRadio.IsChecked = mode == 1;
        PageOptions.EdgeCrossSpeedRadio.IsChecked = mode == 2;
        PageOptions.EdgeCrossHotkeyRadio.IsChecked = mode == 3;
        RefreshEdgeCrossTip();
    }

    private int ReadEdgeCrossModeUi()
    {
        if (PageOptions.EdgeCrossDoubleRadio.IsChecked == true) return 1;
        if (PageOptions.EdgeCrossSpeedRadio.IsChecked == true) return 2;
        if (PageOptions.EdgeCrossHotkeyRadio.IsChecked == true) return 3;
        return 0;
    }

    internal void EdgeCrossMode_Changed(object? sender, RoutedEventArgs e)
        => RefreshEdgeCrossTip();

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
            PageOptions.GameModeCombo.ItemsSource = new List<string>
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

    internal void GameModeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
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
        ToolTip.SetTip(PageOptions.GameModeLabel, Loc.T("Tip.GameMode"));

        // 主界面状态栏同步一条：在游戏里切出来一眼就能确认判定已生效
        if (StatusText != null)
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
            Dispatcher.UIThread.Post(RefreshGameModeStateUi);
    }

    internal void GameModeAllow_Click(object? sender, RoutedEventArgs e) => AddGameModeList(allow: true);

    internal void GameModeDeny_Click(object? sender, RoutedEventArgs e) => AddGameModeList(allow: false);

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
        if (PageOptions.EdgeCrossTipText == null) return;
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
    internal void OptionsFeatGrid_SizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyOptionsFeatPlacement(PageOptions.OptionsFeatGrid.Bounds.Width);

    private void ApplyOptionsFeatPlacement(double width)
    {
        if (!IsLoaded || width <= 1 || PageOptions.FeatCard == null || PageOptions.BehCard == null || PageOptions.EdgeCrossCard == null)
            return;
        var stacked = width < 640;
        if (stacked == _optionsFeatStacked && PageOptions.OptionsFeatGrid.ColumnDefinitions.Count == (stacked ? 1 : 3))
            return;
        _optionsFeatStacked = stacked;

        PageOptions.OptionsFeatGrid.ColumnDefinitions.Clear();
        PageOptions.OptionsFeatGrid.RowDefinitions.Clear();
        if (stacked)
        {
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(PageOptions.FeatCard, 0);
            Grid.SetColumn(PageOptions.FeatCard, 0);
            Grid.SetRow(PageOptions.BehCard, 1);
            Grid.SetColumn(PageOptions.BehCard, 0);
            Grid.SetRow(PageOptions.EdgeCrossCard, 2);
            Grid.SetColumn(PageOptions.EdgeCrossCard, 0);
            PageOptions.FeatCard.Margin = new Thickness(0, 0, 0, 10);
            PageOptions.BehCard.Margin = new Thickness(0, 0, 0, 10);
            PageOptions.EdgeCrossCard.Margin = new Thickness(0, 0, 0, 0);
        }
        else
        {
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            PageOptions.OptionsFeatGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            PageOptions.OptionsFeatGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(PageOptions.FeatCard, 0);
            Grid.SetColumn(PageOptions.FeatCard, 0);
            Grid.SetRow(PageOptions.BehCard, 0);
            Grid.SetColumn(PageOptions.BehCard, 1);
            Grid.SetRow(PageOptions.EdgeCrossCard, 0);
            Grid.SetColumn(PageOptions.EdgeCrossCard, 2);
            PageOptions.FeatCard.Margin = new Thickness(0, 0, 4, 12);
            PageOptions.BehCard.Margin = new Thickness(4, 0, 4, 12);
            PageOptions.EdgeCrossCard.Margin = new Thickness(4, 0, 0, 12);
        }
    }
    private SettingsChange ApplySettingsFromUi()
    {
        var s = _host.Settings;
        // 基线在「界面加载时」取（控件可能直接改设置对象），否则这些改动会被判成「无变化」
        var snapshot = _settingsBaseline ?? SettingsSnapshot.Capture(s);
        using var batch = s.BeginBatchSave();
        ApplySecurityKeyFromUi(s);
        s.TwoRow = _twoRowLayout;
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
        _host.RefreshScreenSaverBlock();
        s.EdgeCrossMode = ReadEdgeCrossModeUi();

        _autoStartWant = null;
        if (_host.SupportsAutoStart)
        {
            var wantAuto = PageOptions.AutoStartCheck.IsChecked == true;
            _autoStartWant = wantAuto;
            _host.SetAutoStartEnabled(wantAuto);
            // 以实际写入结果为准（关闭失败时不要把设置落成 false）
            s.AutoStart = _host.GetAutoStartEnabled();
            PageOptions.AutoStartCheck.IsChecked = s.AutoStart;
        }

        TraySwitchMenu.ApplyMode(s, PageSettings.HotNum.IsChecked == true ? 1 : PageSettings.HotOff.IsChecked == true ? 2 : 0);
        s.HotkeySettings = PageSettings.HkSettings.Text?.Trim() ?? "";
        s.HotkeyReconnect = PageSettings.HkReconnect.Text?.Trim() ?? "";
        s.HotkeyExit = PageSettings.HkExit.Text?.Trim() ?? "";
        s.HotkeyLock = PageSettings.HkLock.Text?.Trim() ?? "";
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

        if (_endpoints.Count > 0 || s.ConnectionEndpoints.Count == 0)
            s.ConnectionEndpoints = _endpoints.ToList();

        if (PageSettings.LanguageCombo.SelectedItem is LanguageOption lang)
            s.UiLanguage = lang.Code;
        else
            s.UiLanguage = Loc.DefaultCulture;

        var prevTheme = s.UiTheme;
        s.UiTheme = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti
            ? ti.Id
            : DesktopThemeService.Light;
        UiWallpaperStore.ApplyThemePolicy(
            s,
            DesktopThemeService.SupportsWallpaper(s.UiTheme),
            switchedOntoWallpaperTheme: !DesktopThemeService.SupportsWallpaper(prevTheme)
                && DesktopThemeService.SupportsWallpaper(s.UiTheme));

        s.ReplaceLayoutSlots(
            _slots.Select(x => x.Enabled ? x.Name.Trim() : "").ToList(),
            _slots.Select(x => x.Enabled ? (x.DeviceId ?? "").Trim() : "").ToList());

        // 差异检测必须放在所有字段写入之后，否则本页改动会被判成「无变化」
        var change = snapshot.Diff(s);
        if (change.Has(SettingsChange.Appearance))
        {
            DesktopThemeService.Apply(s.UiTheme, this, s.UiWallpaperPath);
            RefreshWallpaperUi();
        }

        if (change.Has(SettingsChange.Language))
        {
            Loc.SetCulture(s.UiLanguage);
            ApplyLocalizedChrome();
        }

        s.Save();
        return change;
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e)
    {
        var s = _host.Settings;
        var prevTcp = s.TcpPort;
        var prevUdp = s.UdpPort;
        var prevBrowser = s.BrowserPort;
        var prevNic = s.PreferredNicId ?? "";
        var prevIp = s.PreferredLocalIp ?? "";
        var prevKey = s.SecurityKey ?? "";

        var change = ApplySettingsFromUi();
        var autoMismatch = _host.SupportsAutoStart
            && _autoStartWant is { } wantAutoCheck
            && _host.GetAutoStartEnabled() != wantAutoCheck;
        if (change == SettingsChange.None && s.BrowserPort == prevBrowser && !autoMismatch)
        {
            StatusText.Text = "设置已是最新：即时生效项（如作为中继节点）在勾选时已自动保存并生效，无需再应用";
            return;
        }

        if (s.BrowserPort != prevBrowser)
            await _host.ApplyBrowserGatewayPortAsync();
        if (change == SettingsChange.None)
        {
            _settingsBaseline = SettingsSnapshot.Capture(_host.Settings);
            if (autoMismatch && _autoStartWant is { } wantFail)
            {
                StatusText.Text = wantFail
                    ? Loc.T("AutoStart.EnableFail", "")
                    : Loc.T("AutoStart.DisableFail", "");
                return;
            }

            StatusText.Text = Loc.T("Sys.Applied");
            return;
        }

        if (change.Has(SettingsChange.Layout))
            await _host.BroadcastLayoutSyncAsync();

        if (change.Has(SettingsChange.Networking)
            || change.Has(SettingsChange.SecurityKey)
            || change.Has(SettingsChange.Endpoints))
            await _host.ApplyNetworkingAsync(prevTcp, prevUdp, prevNic, prevIp, prevKey);

        SyncSlotLocalFlags();

        if (change.Has(SettingsChange.Behavior))
            await _host.BroadcastBehaviorSyncAsync();

        if (_host.SupportsAutoStart && _autoStartWant is { } wantAuto)
        {
            var actual = _host.GetAutoStartEnabled();
            PageOptions.AutoStartCheck.IsChecked = actual;
            if (actual != wantAuto)
            {
                StatusText.Text = wantAuto
                    ? Loc.T("AutoStart.EnableFail", "")
                    : Loc.T("AutoStart.DisableFail", "");
                return;
            }

            if (change.Has(SettingsChange.AutoStart))
            {
                StatusText.Text = wantAuto ? Loc.T("AutoStart.Enabled") : Loc.T("AutoStart.Disabled");
                return;
            }
        }

        StatusText.Text = Loc.T("Sys.Applied");
    }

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
        // 穿边模式与切换快捷键都由对端同步而来：收音机必须跟着设置走，否则下次「应用」会把旧值推回去
        ApplySwitchHotkeyRadiosFromSettings();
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

    private void Hide_Click(object? sender, RoutedEventArgs e)
    {
        if (_host.SupportsTray)
            Hide();
        else
            WindowState = WindowState.Minimized;
    }

    private void Exit_Click(object? sender, RoutedEventArgs e)
    {
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desk)
            desk.Shutdown();
        else
            Close();
    }

    /// <summary>诊断修复后刷新布局槽位与连接状态显示。</summary>
    public void ReloadAfterDiagnostics()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyLayoutFromSettings();
            RefreshDiscovery();
            RefreshPositionLabels();
        });
    }
    private void RefreshAboutPage()
    {
        PageAbout.AboutTitleText.Text = Loc.T("About.Title");
        PageAbout.AboutBodyHost.Children.Clear();
        var linkBrush = this.TryFindResource("Blue", ActualThemeVariant, out var br) && br is IBrush b
            ? b
            : Brushes.DodgerBlue;

        foreach (var para in AboutDocument.Build(AppVersionDisplay.Current))
        {
            if (para.Spans.Count == 0)
            {
                PageAbout.AboutBodyHost.Children.Add(new Border { Height = 8 });
                continue;
            }

            var wrap = new WrapPanel();
            foreach (var span in para.Spans)
            {
                if (!string.IsNullOrEmpty(span.Url))
                {
                    var url = span.Url;
                    var btn = new HyperlinkButton
                    {
                        Content = span.Text,
                        NavigateUri = new Uri(url),
                        Padding = new Thickness(0),
                        FontSize = 13,
                        Foreground = linkBrush
                    };
                    btn.Click += (_, _) => TryOpenUrl(url);
                    wrap.Children.Add(btn);
                }
                else
                {
                    wrap.Children.Add(new TextBlock
                    {
                        Text = span.Text,
                        FontSize = 13,
                        FontWeight = para.IsHeading ? FontWeight.SemiBold : FontWeight.Normal,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
            }

            PageAbout.AboutBodyHost.Children.Add(wrap);
        }

        if (!string.IsNullOrWhiteSpace(_host.PlatformStatusLine))
        {
            PageAbout.AboutBodyHost.Children.Add(new Border { Height = 8 });
            PageAbout.AboutBodyHost.Children.Add(new TextBlock
            {
                Text = _host.PlatformStatusLine,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
        }
    }

    private void RefreshHelpToolbarLabels()
    {
        PageHelp.HelpUpdateBtn.Content = _helpUpdateReady ? Loc.T("Help.ApplyUpdate") : Loc.T("Help.CheckUpdate");
        PageHelp.HelpDiagBtn.Content = _helpFixReady ? Loc.T("Help.DiagFix") : Loc.T("Help.DiagCheck");
        if (PageHelp.HelpResetServiceBtn != null)
            PageHelp.HelpResetServiceBtn.Content = Loc.T("Help.ResetService");
        PageHelp.HelpUpdateBtn.Classes.Set("primary", _helpUpdateReady);
        PageHelp.HelpUpdateBtn.Classes.Set("softBlue", !_helpUpdateReady);
        PageHelp.HelpDiagBtn.Classes.Set("primary", _helpFixReady);
        PageHelp.HelpDiagBtn.Classes.Set("softWarn", !_helpFixReady);
    }

    internal void HelpDoc_Click(object? sender, RoutedEventArgs e) => ShowHelpDocument();

    internal async void HelpCopy_Click(object? sender, RoutedEventArgs e)
    {
        var text = _helpShownText;
        if (string.IsNullOrWhiteSpace(text))
            text = CollectHelpContentText();
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = Loc.T("Help.CopyEmpty");
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
            {
                StatusText.Text = Loc.T("Help.CopyEmpty");
                return;
            }

            await clipboard.SetTextAsync(text.TrimEnd()).ConfigureAwait(true);
            StatusText.Text = Loc.T("Help.CopyOk");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private string CollectHelpContentText()
    {
        var lines = new List<string>();
        foreach (var child in PageHelp.HelpContent.Children)
        {
            if (child is TextBlock block)
            {
                var plain = block.Inlines is { Count: > 0 }
                    ? string.Concat(block.Inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text))
                    : block.Text;
                if (!string.IsNullOrEmpty(plain))
                    lines.Add(plain);
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    internal async void HelpUpdate_Click(object? sender, RoutedEventArgs e)
    {
        if (_helpUpdateReady)
            await ApplyHelpUpdateAsync();
        else
            await CheckHelpUpdateAsync();
    }

    internal async void HelpDiag_Click(object? sender, RoutedEventArgs e)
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
    internal async void HelpWolCheckFix_Click(object? sender, RoutedEventArgs e) => await CheckFixWolAsync();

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
            var confirm = await ConfirmDialog.ShowAsync(
                this,
                Loc.T("Help.Wol.FixTitle"),
                Loc.T("Help.Wol.FixConfirm"),
                primaryText: "确定",
                cancelText: "取消").ConfigureAwait(true);
            if (confirm != UiConfirmChoice.Primary) return;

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
                ? GitHubReleaseChecker.ReleasesUrl
                : _helpLastCheck.ReleaseUrl;
            ShowHelpLog(_helpLastCheck.Message + "\n\n" + url + "\n" + GitHubReleaseChecker.GiteeReleasesUrl);
            TryOpenUrl(url);
            return;
        }

        var confirm = await ConfirmDialog.ShowAsync(
            this,
            Loc.T("Help.ConfirmUpdateTitle"),
            string.Format(
                Loc.T("Help.ConfirmUpdate"),
                _helpLastCheck.RemoteVersion,
                _helpLastCheck.AssetName ?? Loc.T("Help.AssetUnnamed")),
            primaryText: "是",
            cancelText: "否").ConfigureAwait(true);
        if (confirm != UiConfirmChoice.Primary) return;

        SetHelpBusy(true);
        ShowHelpUpdateProgress(0, indeterminate: false);
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(OnHelpUpdateProgress);
            var apply = await _helpUpdater.DownloadAndApplyAsync(_helpLastCheck, progress)
                .ConfigureAwait(true);
            ShowHelpLog(apply.Message);
            if (apply.ShouldExit)
            {
                ShowHelpLog(Loc.T("Help.Restarting"));
                PageHelp.HelpUpdateProgressBar.IsIndeterminate = true;
                PageHelp.HelpUpdateProgressBar.IsVisible = true;
                await Task.Delay(400).ConfigureAwait(true);
                if (Application.Current?.ApplicationLifetime is IControlledApplicationLifetime lifetime)
                    lifetime.Shutdown();
                else
                    Environment.Exit(0);
                return;
            }

            HideHelpUpdateProgress();
        }
        catch (Exception ex)
        {
            HideHelpUpdateProgress();
            ShowHelpLog(ex.Message);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    private void OnHelpUpdateProgress(UpdateDownloadProgress p)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var msg = string.IsNullOrWhiteSpace(p.Message)
                ? string.Format(Loc.T("Help.Downloading"), Math.Max(0, p.Percent))
                : p.Message;
            ShowHelpLog(msg);
            ShowHelpUpdateProgress(p.Percent, p.IsIndeterminate);
        });
    }

    private void ShowHelpUpdateProgress(double percent, bool indeterminate)
    {
        PageHelp.HelpUpdateProgressBar.IsVisible = true;
        PageHelp.HelpUpdateProgressBar.IsIndeterminate = indeterminate;
        if (!indeterminate)
            PageHelp.HelpUpdateProgressBar.Value = Math.Clamp(percent, 0, 100);
    }

    private void HideHelpUpdateProgress()
    {
        PageHelp.HelpUpdateProgressBar.IsIndeterminate = false;
        PageHelp.HelpUpdateProgressBar.Value = 0;
        PageHelp.HelpUpdateProgressBar.IsVisible = false;
    }

    private async Task CheckHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingConn"));
            var diag = new DesktopConnectionDiagnostics(_host);
            var report = await diag.CheckAsync().ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is DesktopDiagnosticLevel.Error or DesktopDiagnosticLevel.Warn);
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
            var diag = new DesktopConnectionDiagnostics(_host);
            var progress = new Progress<string>(s =>
                Dispatcher.UIThread.Post(() => ShowHelpLog(s)));
            var report = await diag.FixAsync(progress).ConfigureAwait(true);
            _helpFixReady = report.Items.Any(i =>
                i.Level is DesktopDiagnosticLevel.Error or DesktopDiagnosticLevel.Warn);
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
        Cursor = busy
            ? new Cursor(StandardCursorType.Wait)
            : Cursor.Default;
    }

    internal async void HelpResetService_Click(object? sender, RoutedEventArgs e)
    {
        if (!_host.SupportsGuardReset) return;
        SetHelpBusy(true);
        try
        {
            StatusText.Text = Loc.T("Help.ResetService.Working");
            ShowHelpLog(Loc.T("Help.ResetService.Working"));
            var ok = await Task.Run(() => _host.ResetGuardService()).ConfigureAwait(true);
            var s = _host.Settings;
            var actual = ok && _host.IsLockInputHelperRunning;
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
                var msg = Loc.T("Help.ResetService.Fail");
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

    private void ShowHelpDocument()
    {
        PageHelp.HelpUpdateProgressBar.IsVisible = false;
        PageHelp.HelpContent.Children.Clear();
        _helpShownText = "";
        PageHelp.HelpContent.Children.Add(HelpDocTitle(Loc.T("Help.Doc.Title")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.Intro")));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Quick")));
        AddHelpNumbered(
            Loc.T("Help.Doc.Q1"), Loc.T("Help.Doc.Q2"), Loc.T("Help.Doc.Q3"),
            Loc.T("Help.Doc.Q4"), Loc.T("Help.Doc.Q5"));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Clip")));
        AddHelpBullets(
            Loc.T("Help.Doc.C1"), Loc.T("Help.Doc.C2"),
            Loc.T("Help.Doc.C3"), Loc.T("Help.Doc.C4"), Loc.T("Help.Doc.C5"));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Opts")));
        AddHelpBullets(
            Loc.T("Help.Doc.O1"), Loc.T("Help.Doc.O2"), Loc.T("Help.Doc.O3"),
            Loc.T("Help.Doc.O4"), Loc.T("Help.Doc.O5"), Loc.T("Help.Doc.O6"), Loc.T("Help.Doc.O7"));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Hot")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H1")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H2")));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Net")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.N1")));
        PageHelp.HelpContent.Children.Add(HelpPara(HelpConfigDirLine()));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Update")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.U1")));
        PageHelp.HelpContent.Children.Add(HelpPara(GitHubReleaseChecker.ReleasesUrl));
        PageHelp.HelpContent.Children.Add(HelpPara(GitHubReleaseChecker.GiteeReleasesUrl));
        PageHelp.HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Diag")));
        PageHelp.HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.D1")));
        _helpShownText = CollectHelpContentText();
    }

    private void ShowHelpLog(string text)
        => ShowHelpReport(FlyScreen.Services.Report.ReportDocument.FromPlain(text));

    private void ShowHelpReport(FlyScreen.Services.Report.ReportDocument report)
    {
        _helpShownText = report.ToPlainText();
        PageHelp.HelpContent.Children.Clear();
        foreach (var child in HelpReportRenderer.Render(report, TryGetHelpBrush))
            PageHelp.HelpContent.Children.Add(child);
    }

    private static string HelpConfigDirLine()
    {
        if (OperatingSystem.IsWindows())
            return Loc.T("Help.Doc.N2");
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FlyScreen");
        return $"配置目录：{dir}";
    }

    private IBrush? HelpTextBrush()
        => TryGetHelpBrush("Text") ?? Brushes.Black;

    private IBrush? HelpMutedBrush()
        => TryGetHelpBrush("Muted") ?? Brushes.Gray;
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
    }

    private void RefreshToolsPage()
    {
        if (PageTools.ToolsList == null) return;
        ToolIconRegistry.EnsureFromLoadedAssemblies();
        ToolCardIcons.ClearCache();
        PageTools.ToolsList.ItemsSource = ToolCardRows.Build();
        Dispatcher.UIThread.Post(ApplyToolsWrapColumns, DispatcherPriority.Loaded);
        RefreshToolsShortcuts();
        RefreshToolsWorkspace();
    }

    private void RefreshToolsShortcuts()
    {
        if (PageTools.ToolsShortcutBar == null) return;
        PageTools.ToolsShortcutBar.Children.Clear();
        var rows = ToolCardRows.Build();
        var occupied = ToolService.Instance.Shortcuts.Occupied;
        TryGetThemeBrush("Muted", out var muted);
        TryGetThemeBrush("Text", out var textBrush);
        TryGetThemeBrush("Line", out var line);
        TryGetThemeBrush("SubtleBg", out var subtle);
        if (subtle == null)
            TryGetThemeBrush("CardBg", out subtle);

        for (var i = 0; i < occupied.Count; i++)
        {
            var index = i;
            var id = occupied[i];
            var row = rows.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (row == null) continue;

            var slot = new Border
            {
                Width = 64,
                Background = Brushes.Transparent,
                Tag = index,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
            };
            var iconBox = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = line,
                Background = subtle,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Child = CreateToolShortcutIcon(row.IconKey, textBrush, size: 28)
            };
            var name = new TextBlock
            {
                Text = row.Name,
                FontSize = 11,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 64,
                Margin = new Thickness(0, 4, 0, 0)
            };
            slot.Child = new StackPanel
            {
                Spacing = 0,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Children = { iconBox, name }
            };
            slot.PointerReleased += async (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Left)
                    await HandleToolActionAsync(row, primary: true);
                else if (e.InitialPressMouseButton == MouseButton.Right)
                {
                    ToolService.Instance.Shortcuts.SetSlot(index, null);
                    RefreshToolsShortcuts();
                }
            };
            WireToolsShortcutDrop(slot, rows, replaceIndex: index);
            PageTools.ToolsShortcutBar.Children.Add(slot);
        }

        if (!ToolService.Instance.Shortcuts.IsFull)
        {
            var placeholder = new Border
            {
                Width = 64,
                Background = Brushes.Transparent,
                Tag = -1,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
            };
            var dash = new Avalonia.Controls.Shapes.Rectangle
            {
                Width = 40,
                Height = 40,
                RadiusX = 8,
                RadiusY = 8,
                Stroke = muted,
                StrokeThickness = 1.5,
                StrokeDashArray = [3, 2],
                Fill = Brushes.Transparent,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = Loc.T("Tool.Shortcut.DragHere"),
                FontSize = 11,
                Foreground = muted,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };
            placeholder.Child = new StackPanel
            {
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Children = { dash, label }
            };
            WireToolsShortcutDrop(placeholder, rows, replaceIndex: null);
            PageTools.ToolsShortcutBar.Children.Add(placeholder);
        }
    }

    private static Control CreateToolShortcutIcon(string? iconKey, IBrush? textBrush, double size)
    {
        if (ToolCardIcons.TryGet(iconKey) is { } bmp)
        {
            return new Image
            {
                Source = bmp,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
        }

        var path = AvaloniaIcon.Create(IconCodes.Placeholder, textBrush ?? Brushes.Gray, size * 0.65);
        path.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        path.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        return path;
    }

    private static string ResolvePlatformActionIcon(string? icon) => icon switch
    {
        "⌨" => IconCodes.Keyboard,
        "⏺" => IconCodes.Cast,
        _ when !string.IsNullOrWhiteSpace(icon) && IconCatalog.TryGetPath(icon, out _) => icon!,
        _ => IconCodes.Settings
    };

    private void WireToolsShortcutDrop(Border slot, IReadOnlyList<ToolCardRow> rows, int? replaceIndex)
    {
        DragDrop.SetAllowDrop(slot, true);
        slot.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.Data.Contains(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        slot.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var toolId = e.Data.GetText();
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
        });
    }

    internal async void ToolsImport_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Tool.ImportTitle"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("flytool") { Patterns = ["*.flytool"] },
                new FilePickerFileType("executable")
                {
                    Patterns = ["*.exe", "*.bat", "*.cmd", "*.sh", "*.AppImage", "*"]
                }
            ]
        });
        if (files.Count == 0) return;
        try
        {
            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;

            var plan = ToolService.Instance.AnalyzeImport(path);
            if (!plan.Ok)
            {
                StatusText.Text = plan.Message;
                return;
            }

            var overwrite = true;
            if (plan.HasConflict)
            {
                var choice = await ConfirmDialog.ShowAsync(
                    this,
                    Loc.T("Tool.ImportTitle"),
                    string.Format(Loc.T("Tool.ImportOverwrite"), plan.DisplayName),
                    primaryText: Loc.T("Tool.Overwrite"),
                    cancelText: Loc.T("Tool.Discard"));
                if (choice != UiConfirmChoice.Primary)
                {
                    StatusText.Text = Loc.T("Tool.ImportDiscarded");
                    return;
                }
            }

            var r = await ToolService.Instance.CommitImportAsync(plan, overwrite);
            StatusText.Text = r.Message;
            RefreshToolsPage();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    internal void ToolsCatalogHost_SizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyToolsWrapColumns();

    /// <summary>对齐 Win/Maui：≥400 至少两列，更宽按 240 槽加列；列表置顶不垂直居中。</summary>
    private void ApplyToolsWrapColumns()
    {
        if (PageTools.ToolsCatalogHost == null || PageTools.ToolsList == null) return;
        var host = PageTools.ToolsCatalogHost.Bounds.Width;
        if (host < 80) return;
        const double minCardSlot = 240;
        var byWidth = Math.Max(1, (int)Math.Floor(host / minCardSlot));
        var cols = host >= 400 ? Math.Max(2, byWidth) : byWidth;
        PageTools.ToolsList.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        var grid = PageTools.ToolsList.GetVisualDescendants().OfType<UniformGrid>().FirstOrDefault();
        if (grid == null) return;
        if (grid.Columns != cols)
            grid.Columns = cols;
        var count = 0;
        if (PageTools.ToolsList.ItemsSource is System.Collections.ICollection col)
            count = col.Count;
        else if (PageTools.ToolsList.ItemCount > 0)
            count = PageTools.ToolsList.ItemCount;
        var rows = Math.Max(1, (int)Math.Ceiling(count / (double)Math.Max(1, cols)));
        if (grid.Rows != rows)
            grid.Rows = rows;
        grid.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        grid.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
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
            _relayNodeSyncing = true;
            try { PageNetwork.RelayNodeCheck.IsChecked = s.ActAsRelayNode; }
            finally { _relayNodeSyncing = false; }
        }
    }

    private bool _relayNodeSyncing;

    /// <summary>按设置重建端点行，并接管每行的类型监听（模型变即落盘，不依赖控件事件）。</summary>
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
        Dispatcher.UIThread.Post(() => ApplyEndpointKindChange(ep, previous));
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
            Dispatcher.UIThread.Post(RebuildEndpointRows);
        }
        if (saveFile)
            s.Save();
        try { _host.Connections.RefreshDiscoveryProbeHosts(); } catch { /* ignore */ }
    }

    internal void AddEndpoint_Click(object? sender, RoutedEventArgs e)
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
        PageNetwork.EndpointList.ItemsSource = null;
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        StatusText.Text = Loc.T("Net.EndpointAdded");
    }

    /// <summary>类型已由双向绑定写进模型：这里只按「上次生效值 → 当前值」拆注册并刷新发现。</summary>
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

    internal void RelayNode_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || _relayNodeSyncing) return;
        var enabled = box.IsChecked == true;
        var settings = _host.Settings;
        if (settings.ActAsRelayNode != enabled)
        {
            settings.ActAsRelayNode = enabled;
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

    internal async void TestEndpoint_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: ConnectionEndpoint ep }) return;
        await TestEndpointAsync(ep).ConfigureAwait(true);
    }

    /// <summary>唤醒该行电脑：本机广播 / 信令服务代发 / 经中继节点转发。</summary>
    internal async void WakeEndpoint_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: ConnectionEndpoint ep }) return;
        await WakeEndpointAsync(ep).ConfigureAwait(true);
    }

    /// <summary>唤醒设备管理里的一行（含历史台账离线行）。</summary>
    internal async void DeviceWake_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: DeviceInventoryItem item }) return;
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

    internal async void DeleteEndpoint_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: ConnectionEndpoint ep }) return;
        var bound = (_host.Settings.RemoteBindings ?? [])
            .Any(b => string.Equals(b.EndpointId, ep.Id, StringComparison.OrdinalIgnoreCase)
                      || string.Equals(b.Endpoint, ep.Address, StringComparison.OrdinalIgnoreCase));
        if (bound)
        {
            var confirm = await ConfirmDialog.ShowAsync(
                this,
                Loc.T("App.Name"),
                Loc.T("Net.DeleteEndpointBoundConfirm"),
                primaryText: Loc.T("Btn.Ok"),
                cancelText: Loc.T("Btn.Cancel")).ConfigureAwait(true);
            if (confirm != UiConfirmChoice.Primary) return;
            _host.Settings.RemoteBindings.RemoveAll(b =>
                string.Equals(b.EndpointId, ep.Id, StringComparison.OrdinalIgnoreCase)
                || string.Equals(b.Endpoint, ep.Address, StringComparison.OrdinalIgnoreCase));
            _host.Settings.Save();
        }
        DropRelayRegistration(ep);
        _endpoints.Remove(ep);
        PersistEndpoints();
        PageNetwork.EndpointList.ItemsSource = null;
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        RefreshDiscovery();
    }
    private AppLogLevelFilter CurrentLogLevelFilter()
    {
        if (PageLog.LogLevelFilter.SelectedItem is ComboBoxItem { Tag: AppLogLevelFilter f })
            return f;
        return AppLogLevelFilter.All;
    }

    private void EnsureLogLevelFilterItems()
    {
        var selected = CurrentLogLevelFilter();
        _logFilterReady = false;
        PageLog.LogLevelFilter.Items.Clear();
        void Add(AppLogLevelFilter f, string key)
            => PageLog.LogLevelFilter.Items.Add(new ComboBoxItem { Content = Loc.T(key), Tag = f });
        Add(AppLogLevelFilter.All, "Log.LevelAll");
        Add(AppLogLevelFilter.Debug, "Log.LevelDebug");
        Add(AppLogLevelFilter.Info, "Log.LevelInfo");
        Add(AppLogLevelFilter.Warn, "Log.LevelWarn");
        Add(AppLogLevelFilter.Error, "Log.LevelError");
        var idx = 0;
        for (var i = 0; i < PageLog.LogLevelFilter.Items.Count; i++)
        {
            if (PageLog.LogLevelFilter.Items[i] is ComboBoxItem { Tag: AppLogLevelFilter f } && f == selected)
            {
                idx = i;
                break;
            }
        }
        PageLog.LogLevelFilter.SelectedIndex = idx;
        _logFilterReady = true;
    }

    private void ApplyLogPageChrome(AppLogPage page)
    {
        _logPageFromLatest = page.PageFromLatest;
        _logTotalPages = page.TotalPages;
        _logKnownTotal = page.TotalCount;
        PageLog.LogPageText.Text = FormatLogPageText(page.TotalCount, page.PageFromLatest, page.TotalPages);
        if (LogPrevItem is not null) LogPrevItem.IsEnabled = page.HasOlder;
        if (LogNextItem is not null) LogNextItem.IsEnabled = page.HasNewer;
        if (LogLatestItem is not null) LogLatestItem.IsEnabled = page.HasNewer || _logFrom != null || _logTo != null;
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

    /// <summary>日志工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    private void ScrollLogToEndQuiet()
    {
        var sv = PageLog.LogList.FindDescendantOfType<ScrollViewer>();
        sv?.ScrollToEnd();
    }

    private bool LogItemsSameTail(IReadOnlyList<AppLogEntry> items)
    {
        if (_logItems.Count != items.Count) return false;
        if (items.Count == 0) return true;
        return ReferenceEquals(_logItems[0], items[0])
               && ReferenceEquals(_logItems[^1], items[^1]);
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
        if (LogPrevItem is not null) LogPrevItem.IsEnabled = _logKnownTotal > AppLog.DefaultPageSize || _logTotalPages > 1;
        if (LogNextItem is not null) LogNextItem.IsEnabled = false;
        if (LogLatestItem is not null) LogLatestItem.IsEnabled = false;

        _logStickToBottom = stick;
        if (stick)
            Dispatcher.UIThread.Post(ScrollLogToEndQuiet, DispatcherPriority.Background);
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
            // 始终记下尾部水印；DeltaSince 用 SameEntry 兜底，避免每条日志 Reset 整表
            _logWatermark = _logItems.Count > 0 ? _logItems[^1] : null;
            _logStickToBottom = true;
            Dispatcher.UIThread.Post(ScrollLogToEndQuiet, DispatcherPriority.Loaded);
        }
        else
        {
            ReplaceLogItems(page.Items);
            _logWatermark = null;
            _logStickToBottom = page.PageFromLatest == 0;
            if (_logStickToBottom)
                Dispatcher.UIThread.Post(ScrollLogToEndQuiet, DispatcherPriority.Loaded);
        }
    }

    internal void LogFilter_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_logFilterReady) return;
        _logPageFromLatest = 0;
        if (IsLogPageActive)
            RefreshLogPage();
    }

    private void LogPrev_Click(object? sender, RoutedEventArgs e)
    {
        _logPageFromLatest++;
        RefreshLogPage();
    }

    private void LogNext_Click(object? sender, RoutedEventArgs e)
    {
        if (_logPageFromLatest > 0)
            _logPageFromLatest--;
        RefreshLogPage();
    }

    private void LogLatest_Click(object? sender, RoutedEventArgs e)
    {
        _logFrom = null;
        _logTo = null;
        _logPageFromLatest = 0;
        RefreshLogPage();
    }

    private async void LogDate_Click(object? sender, RoutedEventArgs e)
    {
        var (kind, from, to) = await LogDateRangeDialog.ShowAsync(this, _logFrom, _logTo).ConfigureAwait(true);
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

    private void LogClear_Click(object? sender, RoutedEventArgs e)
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
        if (LogPrevItem is not null) LogPrevItem.IsEnabled = false;
        if (LogNextItem is not null) LogNextItem.IsEnabled = false;
        if (LogLatestItem is not null) LogLatestItem.IsEnabled = false;
    }

    private async void LogDownload_Click(object? sender, RoutedEventArgs e)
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

        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("Log.Download"),
                SuggestedFileName = AppLog.SuggestExportFileName(),
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new FilePickerFileType("Text") { Patterns = ["*.txt"] },
                    new FilePickerFileType("All") { Patterns = ["*.*"] }
                ]
            }).ConfigureAwait(true);

            if (file == null) return;

            await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                await writer.WriteAsync(text).ConfigureAwait(true);

            var path = file.TryGetLocalPath() ?? file.Name;
            StatusText.Text = string.Format(Loc.T("Log.DownloadOk"), path);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Loc.T("Log.DownloadFail"), ex.Message);
        }
    }

    private void LogCopy_Click(object? sender, RoutedEventArgs e)
        => _ = CopySelectedLogEntriesAsync();

    internal void LogList_KeyDown(object? sender, KeyEventArgs e)
    {
        var mod = e.KeyModifiers;
        if (e.Key == Key.C && (mod.HasFlag(KeyModifiers.Control) || mod.HasFlag(KeyModifiers.Meta)))
        {
            e.Handled = true;
            _ = CopySelectedLogEntriesAsync();
        }
    }

    private async Task CopySelectedLogEntriesAsync()
    {
        var selected = PageLog.LogList.SelectedItems?
            .OfType<AppLogEntry>()
            .ToList() ?? [];
        var copyPage = selected.Count == 0;
        var source = copyPage ? _logItems.ToList() : selected;
        if (source.Count == 0)
        {
            StatusText.Text = Loc.T("Log.CopyEmpty");
            return;
        }

        var ordered = _logItems.Where(source.Contains).Select(entry => entry.Display);
        var text = string.Join(Environment.NewLine, ordered);
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
            {
                StatusText.Text = Loc.T("Log.CopyEmpty");
                return;
            }

            await clipboard.SetTextAsync(text).ConfigureAwait(true);
            StatusText.Text = string.Format(Loc.T(copyPage ? "Log.CopyPageOk" : "Log.CopyOk"), source.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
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

    private void OnDeviceProjectSessionEnded(string? peer = null)
    {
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

    private void RefreshNetworkBreadcrumb()
    {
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

    private void OnNetworkBreadcrumbClick(BreadcrumbSegment seg)
    {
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
            PageNetwork.PanelConnConfig.IsVisible = _networkSubPage == "conn";
        if (PageNetwork.PanelDeviceMgmt != null)
            PageNetwork.PanelDeviceMgmt.IsVisible = onDevicePanel;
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
            PageNetwork.DeviceToolbarHost.IsVisible = !onHistory;
        if (PageNetwork?.RefreshDiscoveryBtn != null)
            PageNetwork.RefreshDiscoveryBtn.IsVisible = !onHistory;
        if (PageNetwork?.DevFilterSeg != null)
            PageNetwork.DevFilterSeg.IsVisible = !onHistory;
        if (PageNetwork?.DeviceToolbarDivider != null)
            PageNetwork.DeviceToolbarDivider.IsVisible = !onHistory;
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

    internal void DevFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control c || c.Tag is not string tag || !int.TryParse(tag, out var index))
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

    /// <summary>历史设备页只重算台账在线状态，不发起发现扫描。</summary>
    private void RefreshHistory()
    {
        RefreshDiscovery();
        ApplyDeviceListSource();
    }

    private void QueueDiscoveryRefresh()
    {
        var gen = Interlocked.Increment(ref _discoveryRefreshQueued);
        Dispatcher.UIThread.Post(async () =>
        {
            await Task.Delay(DiscoveryService.UiSettleMs);
            if (gen != _discoveryRefreshQueued) return;
            RefreshDiscovery();
        }, DispatcherPriority.Background);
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
        ShellNav.Items.Add(GalleryNavEntry.Create("Help", Loc.T("Btn.Help").Replace("？ ", "").Replace("? ", ""), Symbol.Help, footer: true));;

        if (string.IsNullOrEmpty(current) || Array.IndexOf(NavOrder, current) < 0)
            current = "Basic";
        ShellNav.SelectedKey = current;
    }

    private void ShellNav_ItemInvoked(object? sender, GalleryNavItemEventArgs e)
    {
        if (e.Entry.CyclesLayout || _syncingNav) return;
        // 侧栏「帮助」总是先回到帮助文本子页
        if (string.Equals(e.Entry.Key, "Help", StringComparison.Ordinal))
            _helpSubPage = "help";
        // 侧栏「设置」默认进设置子页
        if (string.Equals(e.Entry.Key, "Settings", StringComparison.Ordinal))
            _settingsSubPage = "settings";
        var index = Array.IndexOf(NavOrder, e.Entry.Key);
        if (index >= 0)
            ShowPage(index);
    }

    private void ShellNav_SearchQueryChanged(object? sender, FlyScreen.Ui.Navigation.GalleryNavSearchEventArgs e)
        => NavigateBySearch(e.Query);

    private void NavigateBySearch(string? query)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return;
        if (q.Contains("传输") || q.Contains("文件") || q.Contains("共享") || q.Contains("剪贴")) ShowPage(3);
        else if (q.Contains("网络") || q.Contains("发现") || q.Contains("网卡") || q.Contains("端口")) ShowPage(2);
        else if (q.Contains("快捷") || q.Contains("热键") || q.Contains("主题") || q.Contains("IPv6") || q.Contains("ipv6") || q.Contains("语言") || q.Contains("背景")) ShowSettingsPage("settings");
        else if (q.Contains("高级") || q.Contains("选项")) ShowSettingsPage("advanced");
        else if (q.Contains("密钥") || q.Contains("安全")) ShowSettingsPage("secure");
        else if (q.Contains("程序") || q.Contains("脚本") || q.Contains("python")) ShowPage(8);
        else if (q.Contains("工具") || q.Contains("共享设备") || q.Contains("摄像头") || q.Contains("麦克风") || q.Contains("扬声器")) ShowPage(9);
        else if (q.Contains("日志") || q.Contains("错误")) ShowHelpPage("log");
        else if (q.Contains("关于") || q.Contains("版本")) ShowHelpPage("about");
        else if (q.Contains("帮助") || q.Contains("更新") || q.Contains("诊断") || q.Contains("修复")) ShowHelpPage("help");
        else if (q.Contains("布局") || q.Contains("基础")) ShowPage(0);
    }

    private void Nav_Changed(object? sender, RoutedEventArgs e)
    {
        if (_syncingNav) return;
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

        _syncingNav = true;
        try
        {
            PageBasic.IsVisible = index == 0;
            PageNetwork.IsVisible = index == 2;
            PageTransfer.IsVisible = index == 3;
            PageSettings.IsVisible = index == 10;
            PageHelp.IsVisible = index == 6;
            PagePrograms.IsVisible = index == 8;
            PageTools.IsVisible = index == 9;

            if (index >= 0 && index < NavOrder.Length)
                ShellNav.SelectedKey = NavOrder[index];
        }
        finally
        {
            _syncingNav = false;
        }

        if (index == 6)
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
        // 子页自身的可见性由设置页宿主控制，这里先放开，避免仍被 axaml 的 IsVisible=False 挡住
        PageOptions.IsVisible = true;
        PageSecurity.IsVisible = true;
        PageRoot.Children.Remove(PageOptions);
        PageRoot.Children.Remove(PageSecurity);
        PageSettings.MountSettingsSubPages(PageOptions, PageSecurity);
    }

    /// <summary>当前是否停在设置页的「高级」子页。</summary>
    private bool IsSettingsAdvancedActive => PageSettings.IsVisible && _settingsSubPage == "advanced";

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

    /// <summary>把「日志」「关于」两个页面挂进帮助页的胶囊导航宿主（帮助 &gt; 日志 &gt; 关于）。</summary>
    private void MountHelpSubPages()
    {
        // 子页自身的可见性由帮助页宿主控制，这里先放开，避免仍被 axaml 的 IsVisible=False 挡住
        PageLog.IsVisible = true;
        PageAbout.IsVisible = true;
        PageRoot.Children.Remove(PageLog);
        PageRoot.Children.Remove(PageAbout);
        PageHelp.MountHelpSubPages(PageLog, PageAbout);
    }

    /// <summary>当前是否停在帮助页的「日志」子页（决定日志实时刷新/筛选是否重载列表）。</summary>
    private bool IsLogPageActive => PageHelp.IsVisible && _helpSubPage == "log";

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
    private static MachineSlot? SlotFromControl(Control? c)
    {
        while (c != null)
        {
            if (c.DataContext is MachineSlot dc) return dc;
            if (c.Tag is MachineSlot tag) return tag;
            c = c.GetVisualParent() as Control;
        }

        return null;
    }

    internal void SlotCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control c) return;
        var slot = SlotFromControl(c);
        if (slot == null) return;

        // 按下只改选中态，不刷状态栏（避免拖动时反复弹「已选中」）
        SelectSlot(slot, announce: false);

        var now = Environment.TickCount64;
        var isDouble = e.ClickCount >= 2
                       || (ReferenceEquals(slot, _lastClickSlot) && now - _lastClickTicks < 400);
        _lastClickSlot = slot;
        _lastClickTicks = now;

        if (isDouble)
        {
            e.Handled = true;
            ClearDragState();
            TryRemoveSlot(slot);
            return;
        }

        if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return;
        _dragSlot = slot;
        _dragSourceVisual = c;
        _dragStarted = false;
        _dragStart = e.GetPosition(this);
        e.Pointer.Capture(c);
        e.Handled = true;
    }

    internal void SlotCard_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSlot == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            FinishSlotDrag(e, commit: false);
            return;
        }

        var pos = e.GetPosition(this);
        if (!_dragStarted)
        {
            if (Math.Abs(pos.X - _dragStart.X) < 6 && Math.Abs(pos.Y - _dragStart.Y) < 6)
                return;

            // 自管拖拽：不走系统 DnD（X11 上慢且无拖影）
            _dragStarted = true;
            SuppressSlotTooltips();
            _dragSourceVisual?.Classes.Add("slot-dragging");
            _savedCursor = Cursor;
            _dragCursorActive = true;
            Cursor = new Cursor(StandardCursorType.DragMove);
            ShowDragGhost(_dragSlot, _dragSourceVisual, e.GetPosition(DragGhostLayer));
        }
        else
        {
            MoveDragGhost(e.GetPosition(DragGhostLayer));
            UpdateDropHighlight(pos);
        }

        e.Handled = true;
    }

    internal void SlotCard_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        FinishSlotDrag(e, commit: true);
    }

    internal void SlotCard_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // 失焦/切窗时可能没有 Released，仍要清拖拽光标
        if (_dragSlot == null && !_dragCursorActive) return;
        ClearDragState();
    }

    private void FinishSlotDrag(PointerEventArgs e, bool commit)
    {
        var wasDragging = _dragStarted;
        var src = _dragSlot;
        var pos = e.GetPosition(this);

        if (wasDragging && commit && src != null)
        {
            var targetBorder = HitTestSlotBorder(pos);
            var target = SlotFromControl(targetBorder);
            if (target != null && !ReferenceEquals(src, target))
            {
                SwapSlotData(src, target);
                SyncSlotLocalFlags();
                RefreshPositionLabels();
                RefreshSlotBoundRemotes();
                PersistSlots();
                StatusText.Text = "已互换布局位置（点「应用」同步到其他电脑）";
                SelectSlot(target, announce: false);
            }
        }
        else if (!wasDragging && commit && src != null)
        {
            // 单击才提示选中
            SelectSlot(src, announce: true);
        }

        ClearDragState();
        try { e.Pointer.Capture(null); } catch { /* ignore */ }
        e.Handled = true;
    }

    private void ClearDragState()
    {
        _dragSlot = null;
        _dragStarted = false;
        HideDragGhost();
        ClearDragHighlights();
        if (_dragSourceVisual != null)
        {
            _dragSourceVisual.Classes.Remove("slot-dragging");
            _dragSourceVisual = null;
        }

        // 默认 Cursor 常为 null，不能用 _savedCursor!=null 判断是否改过光标
        if (_dragCursorActive)
        {
            Cursor = _savedCursor ?? Cursor.Default;
            _savedCursor = null;
            _dragCursorActive = false;
        }
    }

    /// <summary>拖动中关闭可能残留的 tip，避免跟指针闪烁。</summary>
    private void SuppressSlotTooltips()
    {
        if (PageBasic.MachineMatrix == null) return;
        foreach (var c in PageBasic.MachineMatrix.GetVisualDescendants().OfType<Control>())
        {
            ToolTip.SetIsOpen(c, false);
            ToolTip.SetTip(c, null);
        }
    }

    private void ClearDragHighlights()
    {
        if (_dragHighlight != null)
        {
            _dragHighlight.Classes.Remove("slot-drop-target");
            _dragHighlight = null;
        }

        foreach (var s in _slots)
            s.IsDropTarget = false;
    }

    private void UpdateDropHighlight(Point windowPos)
    {
        var border = HitTestSlotBorder(windowPos);
        if (border != null && (ReferenceEquals(border, _dragSourceVisual) || border.Classes.Contains("slot-dragging")))
            border = null;

        if (ReferenceEquals(border, _dragHighlight)) return;
        ClearDragHighlights();
        if (border == null) return;
        border.Classes.Add("slot-drop-target");
        _dragHighlight = border;
        if (border.DataContext is MachineSlot slot)
            slot.IsDropTarget = true;
    }

    private Border? HitTestSlotBorder(Point windowPos)
    {
        // 幽灵层不参与命中；从窗口命中结果向上找 slot
        var hit = this.InputHitTest(windowPos);
        return FindSlotBorder(hit as Visual);
    }

    private void ShowDragGhost(MachineSlot slot, Control? source, Point posInLayer)
    {
        HideDragGhost();
        if (DragGhostLayer == null) return;

        var w = source is { Bounds.Width: > 8 } ? source.Bounds.Width : 120;
        var h = source is { Bounds.Height: > 8 } ? source.Bounds.Height : 88;
        var blue = TryBrush("Blue") ?? Brushes.DodgerBlue;
        var bg = TryBrush("BlueSoft") ?? TryBrush("CardBg") ?? Brushes.White;
        var text = TryBrush("Text") ?? Brushes.Black;

        // 轻量幽灵：无阴影，减少每帧绘制开销
        _dragGhost = new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            BorderBrush = blue,
            Background = bg,
            Opacity = 0.88,
            Padding = new Thickness(8),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = slot.DisplayName,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = text,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            }
        };

        Canvas.SetLeft(_dragGhost, posInLayer.X - w / 2);
        Canvas.SetTop(_dragGhost, posInLayer.Y - h / 2);
        DragGhostLayer.Children.Add(_dragGhost);
    }

    private void MoveDragGhost(Point posInLayer)
    {
        if (_dragGhost == null) return;
        Canvas.SetLeft(_dragGhost, posInLayer.X - _dragGhost.Width / 2);
        Canvas.SetTop(_dragGhost, posInLayer.Y - _dragGhost.Height / 2);
    }

    private void HideDragGhost()
    {
        if (_dragGhost == null) return;
        DragGhostLayer?.Children.Remove(_dragGhost);
        _dragGhost = null;
    }

    private static IBrush? TryBrush(string key)
    {
        if (Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var r) == true
            && r is IBrush b)
            return b;
        return null;
    }

    private static Border? FindSlotBorder(Visual? v)
    {
        while (v != null)
        {
            if (v is Border b && (b.DataContext is MachineSlot || b.Classes.Contains("slot")))
                return b;
            v = v.GetVisualParent();
        }

        return null;
    }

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
    internal void RemoveSelectedMachine_Click(object? sender, RoutedEventArgs e)
    {
        var selected = _selectedSlot ?? _slots.FirstOrDefault(s => s.IsSelected);
        if (selected == null)
        {
            StatusText.Text = "请先单击选中一张电脑卡片";
            return;
        }

        TryRemoveSlot(selected);
    }

    private void SelectSlot(MachineSlot slot, bool announce = true)
    {
        _selectedSlot = slot;
        foreach (var s in _slots)
            s.IsSelected = ReferenceEquals(s, slot);
        if (!announce) return;
        StatusText.Text = string.IsNullOrWhiteSpace(slot.Name)
            ? $"已选中空位（{slot.PositionLabel}）"
            : $"已选中 {slot.DisplayName}（{slot.PositionLabel}）";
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
        // 只把有名字的格子算作已在布局：空位残留身份会让提示与画面不一致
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
            StatusText.Text = "没有空的机器槽位（最多 4 台），请先移除一台电脑。";
            return;
        }

        empty.Enabled = true;
        empty.Name = peer.MachineName;
        empty.DeviceId = peerId;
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

    private void SyncSlotLocalFlags()
    {
        foreach (var slot in _slots)
        {
            slot.IsLocal = string.Equals(slot.Name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            if (slot.IsLocal) slot.RefreshStatus();
        }
    }

    private async Task RestartAfterSlotChangeAsync(bool merge)
    {
        try
        {
            if (merge)
                await _host.BroadcastLayoutMergeAsync().ConfigureAwait(true);
            else
                await _host.BroadcastLayoutSyncAsync().ConfigureAwait(true);
            await _host.Connections.RefreshConfiguredPeersAsync().ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }
    }

    private async Task RemovePeerAndSyncAsync(string removedPeer)
    {
        try
        {
            await _host.Connections.DropPeerAsync(removedPeer).ConfigureAwait(true);
            await _host.BroadcastLayoutSyncAsync().ConfigureAwait(true);
            await _host.Connections.PruneUnconfiguredLinksAsync().ConfigureAwait(true);
            // Desktop 壳无 InputRouter；被踢/仅本机时由各平台 Host 的 LayoutSync 回调恢复光标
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
        Dispatcher.UIThread.Post(() =>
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

    private void DiscoveryList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (PageNetwork.DiscoveryList.SelectedItem is DiscoveredPeer peer)
            TryAddPeer(peer);
    }

    private void AddDiscovered_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: DiscoveredPeer peer })
            TryAddPeer(peer);
        else if (PageNetwork.DiscoveryList.SelectedItem is DiscoveredPeer selected)
            TryAddPeer(selected);
    }

    internal async void AddMachine_Click(object? sender, RoutedEventArgs e)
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

        if (unused.Count == 1)
        {
            TryAddPeer(unused[0]);
            return;
        }

        var menu = new ContextMenu();
        foreach (var peer in unused)
        {
            var item = new MenuItem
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

        if (sender is Control c)
        {
            menu.Open(c);
        }
    }
    private void BuildPlatformActions()
    {
        TitlePlatformActionsPanel.Children.Clear();
        foreach (var (label, icon, invoke) in _host.PlatformActions)
        {
            var iconCode = ResolvePlatformActionIcon(icon);
            IBrush? fg = null;
            if (Application.Current?.TryGetResource("Text", ActualThemeVariant, out var fgRes) == true && fgRes is IBrush b)
                fg = b;
            var btn = new Button
            {
                Content = AvaloniaIcon.Create(iconCode, fg ?? Brushes.Gray, 16),
                Classes = { "link" },
                Width = 36,
                Height = 32,
                Padding = new Thickness(0),
                Margin = new Thickness(0)
            };
            ToolTip.SetTip(btn, label);
            btn.Click += (_, _) => invoke();
            TitlePlatformActionsPanel.Children.Add(btn);
        }
    }

    private void LoadUiFromSettings()
    {
        if (_host.Settings.RepairDeviceKeySlotNames(k => _host.Connections.DisplayNameOf(k)))
        {
            _host.Settings.Save();
            _ = _host.BroadcastLayoutSyncAsync();
        }
        var s = _host.Settings;
        s.EnsureLocalMachineSlot();
        SetSecurityKey(s.SecurityKey);
        _twoRowLayout = s.TwoRow;
        SetLayoutSegIndex(_twoRowLayout ? 1 : 0, apply: false);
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
        if (PageHelp.HelpResetServiceBtn != null)
            PageHelp.HelpResetServiceBtn.IsVisible = _host.SupportsGuardReset;
        LoadEdgeCrossModeUi(s.EdgeCrossMode);
        RefreshGameModeUi(s.GameMode);

        // 以实际自启状态为准，禁止 settings OR 强制写回
        var autoStart = _host.SupportsAutoStart && _host.GetAutoStartEnabled();
        PageOptions.AutoStartCheck.IsChecked = autoStart;
        if (_host.SupportsAutoStart && s.AutoStart != autoStart)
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
        UiWallpaperStore.ApplyThemePolicy(
            s,
            DesktopThemeService.SupportsWallpaper(s.UiTheme),
            switchedOntoWallpaperTheme: false);
        DesktopThemeService.Apply(s.UiTheme, this, s.UiWallpaperPath);
        RefreshWallpaperUi();

        Title = Loc.T("App.Name");
        ApplyLocalizedChrome();

        _slots.Clear();
        for (var i = 0; i < 4; i++)
        {
            var name = i < s.MachineSlots.Count ? s.MachineSlots[i] : "";
            var isLocal = string.Equals(name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);
            _slots.Add(new MachineSlot
            {
                Index = i,
                Name = string.IsNullOrWhiteSpace(name) ? "" : name,
                DeviceId = isLocal ? "" : s.SlotPeerId(i),
                Enabled = !string.IsNullOrWhiteSpace(name),
                IsLocal = isLocal,
                StatusText = isLocal
                    ? Loc.T("Slot.Local")
                    : (string.IsNullOrWhiteSpace(name) ? Loc.T("Slot.Disconnected") : Loc.T("Slot.RetryConnect"))
            });
        }

        MachineSlot.SyncAddressHints(_slots);

        PageSecurity.SecurityKeyBox.IsPasswordRevealed = false;
        ApplyLayoutGrid();
        RefreshPositionLabels();
        RefreshSlotBoundRemotes();
        var local = _slots.FirstOrDefault(x => x.IsLocal) ?? _slots.FirstOrDefault();
        if (local != null) SelectSlot(local, announce: false);
        ShowPage(0);

        // 取差异基线：此后控件对设置对象的任何直接改动都能在「应用」时被检出
        _settingsBaseline = SettingsSnapshot.Capture(s);
    }
    private void BindThemeCombo(string? selectedId)
    {
        var items = DesktopThemeService.Options
            .Select(t => new ThemeListItem(t.Id, Loc.T(t.DisplayLocKey)))
            .ToList();
        PageSettings.ThemeCombo.ItemsSource = items;
        PageSettings.ThemeCombo.SelectedItem = items.FirstOrDefault(i =>
                                      string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                                  ?? items.FirstOrDefault();
    }

    private void RefreshThemeComboLabels()
    {
        var id = PageSettings.ThemeCombo.SelectedItem is ThemeListItem cur ? cur.Id : DesktopThemeService.Current;
        BindThemeCombo(id);
    }

    internal void ThemeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        => RefreshWallpaperUi();

    private void RefreshWallpaperUi()
    {
        if (PageSettings.WallpaperPanel == null || PageSettings.WallpaperPathText == null) return;
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : DesktopThemeService.Current;
        PageSettings.WallpaperPanel.IsVisible = DesktopThemeService.SupportsWallpaper(themeId);
        var name = UiWallpaperStore.DisplayName(_host.Settings.UiWallpaperPath);
        PageSettings.WallpaperPathText.Text = string.IsNullOrEmpty(name) ? Loc.T("Sys.WallpaperNone") : name;
    }

    internal async void WallpaperPick_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Sys.Wallpaper"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Image")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp"]
                }
            ]
        });
        var file = files.FirstOrDefault();
        if (file == null) return;
        var local = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(local)) return;
        var rel = UiWallpaperStore.Import(local, out var err);
        if (rel == null)
        {
            if (StatusText != null)
                StatusText.Text = string.Format(Loc.T("Sys.WallpaperImportFail"), err ?? "");
            return;
        }

        _host.Settings.UiWallpaperPath = rel;
        _host.Settings.UiWallpaperCleared = false;
        _host.Settings.Save();
        RefreshWallpaperUi();
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : DesktopThemeService.Current;
        if (DesktopThemeService.SupportsWallpaper(themeId))
            DesktopThemeService.Apply(themeId, this, _host.Settings.UiWallpaperPath);
    }

    internal void WallpaperClear_Click(object? sender, RoutedEventArgs e)
    {
        _host.Settings.UiWallpaperPath = "";
        _host.Settings.UiWallpaperCleared = true;
        UiWallpaperStore.ClearFiles();
        _host.Settings.Save();
        RefreshWallpaperUi();
        var themeId = PageSettings.ThemeCombo.SelectedItem is ThemeListItem ti ? ti.Id : DesktopThemeService.Current;
        DesktopThemeService.Apply(themeId, this, null);
    }

    private sealed record ThemeListItem(string Id, string Display)
    {
        public override string ToString() => Display;
    }
    private async void OnOpened(object? sender, EventArgs e)
    {
        UpdateWindowCornerRadius();
        WireMessageInbox();
        _edgeFileDrag = new EdgeFileDragOverlay(this, _host);
        // 应用层可能已写入含 CJK 的 UiFont
        if (Application.Current?.Resources.TryGetResource("UiFont", null, out var font) == true
            && font is FontFamily ff)
            FontFamily = ff;

        LoadUiFromSettings();
        PageBasic.MachineMatrix.ItemsSource = _slots;
        PageNetwork.EndpointList.ItemsSource = _endpoints;
        PageNetwork.DeviceInventoryList.ItemsSource = _deviceInventory;
        PageNetwork.NetworkBreadcrumbHost.Children.Clear();
        PageNetwork.NetworkBreadcrumbHost.Children.Add(_networkBreadcrumb);
        _networkBreadcrumb.SegmentClicked += (_, e) => OnNetworkBreadcrumbClick(e.Segment);
        RefreshNetworkBreadcrumb();
        PageTransfer.TransferList.ItemsSource = _host.TransferItems;
        _host.TransferItems.CollectionChanged += (_, _) =>
            PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
        PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
        BuildPlatformActions();
        RefreshNics();
        RefreshDiscovery();
        ApplyLayoutGrid();

        _host.StatusMessage += msg => Dispatcher.UIThread.Post(() => StatusText.Text = msg);
        ToolService.Instance.AttachColorSampler(new DesktopScreenColorSampler());
        RegisterToolUiBridge();
        ToolService.Instance.Catalog.Changed += () => Dispatcher.UIThread.Post(RefreshToolsPage);
        ToolService.Instance.InstallProgress.Changed += () => Dispatcher.UIThread.Post(RefreshToolsPage);
        ToolService.Instance.Workspace.Changed += () => Dispatcher.UIThread.Post(RefreshToolsWorkspace);
        foreach (var module in ToolService.Instance.Host.All)
            module.StateChanged += () => Dispatcher.UIThread.Post(RefreshToolsPage);
        _host.ScreenExtend.UserNotice += msg => Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await ConfirmDialog.ShowAsync(this, "投影", msg, primaryText: "确定", cancelText: null);
            }
            catch { /* ignore */ }
        });
        AppLog.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            if (IsLogPageActive && IsLogLiveMode())
                RefreshLogPageLive();
        });
        PageLog.LogList.ItemsSource = _logItems;
        PageLog.LogList.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => _logStickToBottom = false, RoutingStrategies.Tunnel);
        _host.LayoutSyncedFromPeer += from => Dispatcher.UIThread.Post(() =>
        {
            ApplyLayoutFromSettings();
            StatusText.Text = $"已同步布局 ← {from}";
        });
        _host.BehaviorSyncedFromPeer += from => Dispatcher.UIThread.Post(() =>
        {
            ApplyBehaviorFromSettings();
            StatusText.Text = $"已同步功能与行为 ← {from}";
        });
        _host.RemoteBindingSyncedFromPeer += from => Dispatcher.UIThread.Post(() =>
        {
            RefreshSlotBoundRemotes();
            RefreshDiscovery();
            StatusText.Text = $"已同步远程投影关联 ← {from}";
        });
        _host.SecurityKeySyncedFromPeer += from => Dispatcher.UIThread.Post(() =>
        {
            SetSecurityKey(_host.Settings.SecurityKey ?? "");
            StatusText.Text = $"已同步安全密钥 ← {from}";
        });
        // 任何路径把设置写盘后都视为新基线：控件直改设置对象（连接配置行等）不会漏判
        _host.Settings.Saved += s => _settingsBaseline = SettingsSnapshot.Capture(s);
        _host.Connections.PeerLinkChanged += OnPeerLinkChanged;
        _host.Connections.Discovery.PeersUpdated += _ => Dispatcher.UIThread.Post(QueueDiscoveryRefresh);
        _host.Connections.ConnectionEndpointsChanged += () => Dispatcher.UIThread.Post(QueueDiscoveryRefresh);
        _host.ScreenExtend.HostSessionReady += () => Dispatcher.UIThread.Post(() =>
        {
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            RefreshDiscovery();
        });
        _host.ScreenExtend.SinkSessionReady += peer => Dispatcher.UIThread.Post(() =>
        {
            RememberDeviceProjectMediaPeer(peer);
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            RefreshDiscovery();
        });
        _host.ScreenExtend.SessionEnded += peer => Dispatcher.UIThread.Post(() =>
        {
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            OnDeviceProjectSessionEnded(peer);
        });
        _host.ScreenExtend.RelayChanged += () => Dispatcher.UIThread.Post(() =>
        {
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            RefreshDiscovery();
        });
        RefreshTitleProjectButton();

        await _host.StartAsync();
        StatusText.Text = Loc.T("Status.Listening", $"{_host.Connections.BindIp}:{_host.Settings.TcpPort}");
        PlatformStatusText.Text = _host.PlatformStatusLine;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        // 顺带做槽位状态自愈：链路可能由对端先建立，事件名对不上时卡片会长期停在「未连接」
        _refreshTimer.Tick += (_, _) =>
        {
            PlatformStatusText.Text = _host.PlatformStatusLine;
            RefreshSlotLinkStatuses();
        };
        _refreshTimer.Start();

        HideTrayBtn.IsVisible = _host.SupportsTray;
        PageOptions.AutoStartCheck.IsEnabled = _host.SupportsAutoStart;
        EnsureDesktopTray();

        if (_host.Settings.CheckUpdatesOnStartup)
            _ = CheckUpdatesOnStartupQuietAsync();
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

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        _refreshTimer?.Stop();
        _edgeFileDrag?.Dispose();
        _edgeFileDrag = null;
        DisposeDesktopTray();
    }

    private void ShowFromTray() => BringToFront();

    /// <summary>二次启动 / 托盘：显示并激活主窗。</summary>
    public void BringToFront()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void EnsureDesktopTray()
    {
        if (!_host.SupportsTray || Design.IsDesignMode) return;
        if (_trayIcon != null)
        {
            ApplyTrayLocalized();
            return;
        }

        try
        {
            _trayIcon = new TrayIcon
            {
                IsVisible = true,
                ToolTipText = Loc.T("Tray.Tip"),
                Icon = Icon ?? LoadAppWindowIcon(),
                Menu = BuildTrayMenu()
            };
            _trayIcon.Clicked += (_, _) => Dispatcher.UIThread.Post(ShowFromTray);
            if (Application.Current != null)
                TrayIcon.SetIcons(Application.Current, [_trayIcon]);
        }
        catch
        {
            try { _trayIcon?.Dispose(); } catch { /* ignore */ }
            _trayIcon = null;
        }
    }

    private NativeMenu BuildTrayMenu()
    {
        var menu = new NativeMenu();
        menu.Add(TrayItem(Loc.T("Tray.Open"), ShowFromTray));
        menu.Add(TrayItem(Loc.T("Tray.Reconnect"),
            () => _ = _host.Connections.ReconnectNowAsync()));
        var projectChrome = ProjectionUi.Tray(ProjectionUi.Resolve(_host.ScreenExtend));
        menu.Add(TrayItem(ProjectionUi.FormatLine(projectChrome), () => _ = OpenProjectionFromUiAsync()));
        menu.Add(new NativeMenuItemSeparator());

        var toolsRoot = new NativeMenuItem(Loc.T("Tray.Tools"));
        var toolsSub = new NativeMenu();
        var shortcuts = TrayToolsMenu.BuildItems();
        if (shortcuts.Count > 0)
        {
            foreach (var item in shortcuts)
            {
                var toolId = item.ToolId;
                toolsSub.Add(TrayItem(item.Label, () => LaunchTrayToolShortcut(toolId),
                    TrayToolsMenu.TryGetIconPng(item.IconKey)));
            }
        }
        else
        {
            toolsSub.Add(new NativeMenuItem(TrayToolsMenu.EmptyLabel) { IsEnabled = false });
        }

        toolsRoot.Menu = toolsSub;
        menu.Add(toolsRoot);

        var switchRoot = new NativeMenuItem(Loc.T("Tray.Switch"));
        var switchSub = new NativeMenu();
        foreach (var item in TraySwitchMenu.BuildItems(_host.Settings))
        {
            var machine = item.MachineName;
            switchSub.Add(TrayItem(item.Label,
                () => TraySwitchToMachine(machine)));
        }

        if (switchSub.Items.Count > 0)
            switchSub.Add(new NativeMenuItemSeparator());
        var disabled = _host.Settings.SwitchHotkeyMode == 2;
        switchSub.Add(TrayItem(TraySwitchMenu.DisableLabel(disabled), ToggleTraySwitchHotkeyDisable));
        switchRoot.Menu = switchSub;

        var peers = TrayLockMenu.BuildItems(_host.Settings, _host.Connections);
        var powerRoot = new NativeMenuItem(Loc.T("Tray.Power"));
        var powerSub = new NativeMenu();
        powerSub.Add(switchRoot);
        powerSub.Add(BuildPeerActionMenu(
            TrayLockMenu.LockLabel,
            peers,
            machine => TrayLockMachine(machine),
            TrayLockAll,
            includeTurnOff: true));
        powerSub.Add(BuildPeerActionMenu(
            TrayLockMenu.UnlockLabel,
            peers,
            machine => TrayUnlockMachine(machine),
            TrayUnlockAll,
            includeTurnOff: false));
        powerSub.Add(BuildPeerActionMenu(
            TrayLockMenu.ShutdownLabel,
            peers,
            machine => TrayShutdownMachine(machine),
            TrayShutdownAll,
            includeTurnOff: false));
        powerRoot.Menu = powerSub;
        menu.Add(powerRoot);

        menu.Add(new NativeMenuItemSeparator());
        menu.Add(TrayItem(Loc.T("Tray.About"), () =>
        {
            ShowFromTray();
            ShowPage(5);
        }));
        menu.Add(TrayItem(Loc.T("Tray.Exit"),
            () => Exit_Click(null, new RoutedEventArgs())));
        return menu;
    }

    private NativeMenuItem BuildPeerActionMenu(
        string title,
        IReadOnlyList<(string MachineName, string Label, bool IsLocal)> peers,
        Action<string> onMachine,
        Action onAll,
        bool includeTurnOff)
    {
        var root = new NativeMenuItem(title);
        var sub = new NativeMenu();
        foreach (var item in peers)
        {
            var machine = item.MachineName;
            sub.Add(TrayItem(item.Label, () => onMachine(machine)));
        }

        if (sub.Items.Count > 0)
            sub.Add(new NativeMenuItemSeparator());
        sub.Add(TrayItem(TrayLockMenu.AllLabel, onAll));
        if (includeTurnOff && TrayLockMenu.TurnOffDisplayUiEnabled)
        {
            var turnOffItem = new NativeMenuItem(TrayLockMenu.TurnOffDisplayLabel)
            {
                ToggleType = NativeMenuItemToggleType.CheckBox,
                IsChecked = TrayLockMenu.GetTurnOffDisplay(_host.Settings)
            };
            turnOffItem.Click += (_, _) =>
                TrayLockMenu.SetTurnOffDisplay(_host.Settings, turnOffItem.IsChecked == true);
            sub.Add(turnOffItem);
        }

        root.Menu = sub;
        return root;
    }

    private void TrayLockMachine(string machineName)
        => TrayLockMenu.LockMachine(
            _host.Connections,
            machineName,
            turnOff => _host.LockLocalScreen(turnOff),
            TrayLockMenu.GetTurnOffDisplay(_host.Settings));

    private void TrayLockAll()
        => TrayLockMenu.LockAll(
            _host.Settings,
            _host.Connections,
            turnOff => _host.LockLocalScreen(turnOff),
            TrayLockMenu.GetTurnOffDisplay(_host.Settings));

    private void TrayUnlockMachine(string machineName) => _ = TrayUnlockAsync(machineName);

    private void TrayUnlockAll() => _ = TrayUnlockAsync(null);

    private async Task TrayUnlockAsync(string? onlyMachineName)
    {
        try
        {
            await TrayLockMenu.UnlockAllWithRetryAsync(
                _host.Settings,
                _host.Connections,
                MachineUnlockCredentialStore.Shared,
                missing => UnlockPasswordsWindow.PromptAsync(owner: null, missing),
                onlyMachineName: onlyMachineName,
                isLocalLocked: () => _host.IsLocalScreenLocked,
                unlockLocal: password => _host.UnlockLocalScreen(password)).ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }
    }

    private void TrayShutdownMachine(string machineName)
        => TrayLockMenu.ShutdownMachine(_host.Connections, machineName, () => _host.ShutdownLocalScreen());

    private void TrayShutdownAll()
        => TrayLockMenu.ShutdownAll(_host.Settings, _host.Connections, () => _host.ShutdownLocalScreen());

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
            ApplyTrayLocalized();
        }

        _host.TrySwitchToMachine(machineName);
    }

    private void ToggleTraySwitchHotkeyDisable()
    {
        TraySwitchMenu.ToggleSwitchHotkeyDisabled(_host.Settings);
        ApplySwitchHotkeyRadiosFromSettings();
        _ = _host.BroadcastBehaviorSyncAsync();
        ApplyTrayLocalized();
    }

    private void ApplySwitchHotkeyRadiosFromSettings()
    {
        var mode = _host.Settings.SwitchHotkeyMode;
        PageSettings.HotF.IsChecked = mode == 0;
        PageSettings.HotNum.IsChecked = mode == 1;
        PageSettings.HotOff.IsChecked = mode == 2;
    }

    private static NativeMenuItem TrayItem(string header, Action action, byte[]? iconPng = null)
    {
        var item = new NativeMenuItem(header);
        if (iconPng is { Length: > 0 })
        {
            try
            {
                using var ms = new MemoryStream(iconPng);
                item.Icon = new Avalonia.Media.Imaging.Bitmap(ms);
            }
            catch
            {
                /* ignore */
            }
        }

        item.Click += (_, _) =>
        {
            try { action(); } catch { /* ignore */ }
        };
        return item;
    }

    private void ApplyTrayLocalized()
    {
        if (_trayIcon == null) return;
        _trayIcon.ToolTipText = Loc.T("Tray.Tip");
        _trayIcon.Menu = BuildTrayMenu();
    }

    private void DisposeDesktopTray()
    {
        try
        {
            if (Application.Current != null)
                TrayIcon.SetIcons(Application.Current, null);
        }
        catch { /* ignore */ }

        try
        {
            if (_trayIcon != null)
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
            }
        }
        catch { /* ignore */ }

        _trayIcon = null;
    }
    private void BuildToolBars()
    {
        BuildProgToolBar();
        BuildLogToolBar();
    }

    private void BuildProgToolBar()
    {
        if (PagePrograms.ProgToolBar is null) return;

        PagePrograms.ProgToolBar.Items.Clear();
        PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Add, Loc.T("Prog.Add"), ProgAdd_Click));
        PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Prog.Delete"), ProgDelete_Click));
        PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Play, Loc.T("Prog.Start"), ProgStart_Click));
        PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Stop, Loc.T("Prog.Stop"), ProgStop_Click));
    }

    private void BuildLogToolBar()
    {
        if (PageLog.LogToolBar is null) return;

        PageLog.LogToolBar.Items.Clear();
        LogPrevItem = CreateToolItem(Symbol.ChevronLeft, Loc.T("Log.Prev"), LogPrev_Click);
        LogNextItem = CreateToolItem(Symbol.ChevronRight, Loc.T("Log.Next"), LogNext_Click);
        LogLatestItem = CreateToolItem(Symbol.Refresh, Loc.T("Log.Latest"), LogLatest_Click);
        PageLog.LogToolBar.Items.Add(LogPrevItem);
        PageLog.LogToolBar.Items.Add(LogNextItem);
        PageLog.LogToolBar.Items.Add(LogLatestItem);
        PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Calendar, Loc.T("Log.Date"), LogDate_Click));
        PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Download, Loc.T("Log.Download"), LogDownload_Click));
        PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Copy, Loc.T("Log.Copy"), LogCopy_Click,
            toolTip: Loc.T("Log.SelectTip")));
        PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Log.Clear"), LogClear_Click));
    }

    private static ToolBarItem CreateToolItem(
        Symbol symbol, string header, EventHandler<RoutedEventArgs>? clicked, string? toolTip = null)
    {
        var item = new ToolBarItem { Header = header, Icon = symbol };
        ToolTip.SetTip(item, toolTip ?? header);
        if (clicked is not null)
            item.Click += clicked;
        return item;
    }

    private ToolBarItem? LogPrevItem;
    private ToolBarItem? LogNextItem;
    private ToolBarItem? LogLatestItem;

    private async void ProgAdd_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new ProgramAddDialog();
        await dlg.ShowDialog(this);
        if (!dlg.Confirmed) return;
        try
        {
            var prog = ProgramService.Instance.Catalog.Create(
                dlg.ProgramName, dlg.SelectedLanguage, dlg.NamespaceValue, dlg.FileNameValue, dlg.SelectedUiKind);
            RefreshProgramsPage();
            var folder = ProgramService.Instance.Catalog.GetFolder(prog);
            StatusText.Text = Loc.T("Prog.CreatedExternalDev", prog.Name, folder);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            AppLog.Error(ex, "添加程序失败");
        }
    }

    private async void ProgDelete_Click(object? sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            StatusText.Text = Loc.T("Prog.SelectFirst");
            return;
        }
        await ProgramService.Instance.Runner.DeleteManyAsync(list);
        RefreshProgramsPage();
    }

    private async void ProgStart_Click(object? sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            StatusText.Text = Loc.T("Prog.SelectFirst");
            return;
        }
        await ProgramService.Instance.Runner.StartManyAsync(list);
        RefreshProgramsPage();
    }

    private async void ProgStop_Click(object? sender, RoutedEventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            StatusText.Text = Loc.T("Prog.SelectFirst");
            return;
        }
        await ProgramService.Instance.Runner.StopManyAsync(list);
        RefreshProgramsPage();
    }

    internal async void ProgRowStart_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        var runner = ProgramService.Instance.Runner;
        var stop = runner.IsRunning(prog.Id)
                   || prog.RuntimeStatus is ProgramStatus.Running or ProgramStatus.Stopping;
        try
        {
            if (stop) await runner.StopAsync(prog);
            else await runner.StartAsync(prog);
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        RefreshProgramsPage();
    }

    internal async void ProgRowEdit_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        var win = new ProgramEditorWindow(prog);
        await win.ShowDialog(this);
        RefreshProgramsPage();
    }

    internal async void ProgRowSettings_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        var win = new ProgramSettingsWindow(prog);
        await win.ShowDialog(this);
    }

    internal async void ProgRowDelete_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        if (prog.IsBuiltin
            || string.Equals(prog.Id, BuiltinPrograms.GenericSwipeId, StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = Loc.T("Prog.BuiltinNoDelete");
            return;
        }
        try { await ProgramService.Instance.Runner.DeleteAsync(prog); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        RefreshProgramsPage();
    }

    internal void ProgRowLog_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        _logProgramId = prog.Id;
        _logProgramName = prog.Name;
        _logPageFromLatest = 0;
        _openProgramLog = true;
        ShowPage(7);
    }

    internal async void ProgRowShare_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not UserProgram prog) return;
        var share = ProgramShareService.Current;
        if (share == null)
        {
            StatusText.Text = Loc.T("Prog.ShareNone");
            return;
        }

        try
        {
            var result = await share.ShareAsync(prog);
            StatusText.Text = result.Reachable == 0
                ? Loc.T("Prog.ShareNone")
                : string.Format(Loc.T("Prog.ShareSent"), result.Sent);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void RefreshLogHint()
    {
        var baseHint = string.IsNullOrEmpty(_logProgramName)
            ? Loc.T("Log.Hint")
            : string.Format(Loc.T("Prog.LogFilter"), _logProgramName);
        PageLog.LogHintText.Text = baseHint + " " + Loc.T("Log.SelectTip");
    }
    private void RefreshToolsWorkspace()
    {
        if (PageTools.ToolsWorkspaceNavPanel == null || PageTools.ToolsCatalogHost == null || PageTools.ToolsWorkspaceHost == null)
            return;

        var ws = ToolService.Instance.Workspace;
        var hasTabs = ws.HasOpenTabs;
        if (PageTools.ToolsHelpBtn != null)
            PageTools.ToolsHelpBtn.IsVisible = !hasTabs || ws.IsShowingCatalog;
        PageTools.ToolsHintText.IsVisible = false;
        PageTools.ToolsTitleText.IsVisible = !hasTabs;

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
            PageTools.ToolsShortcutHost.IsVisible = showCatalog;

        if (showCatalog)
        {
            PageTools.ToolsCatalogHost.IsVisible = true;
            PageTools.ToolsWorkspaceHost.IsVisible = false;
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
            PageTools.ToolsCatalogHost.IsVisible = false;
            PageTools.ToolsWorkspaceHost.IsVisible = true;
            var activeId = ws.ActiveToolId;
            if (string.IsNullOrEmpty(activeId))
                return;

            ToolService.Instance.RefreshToolUiContributors();
            TryGetThemeBrush("Muted", out var mutedBrush);
            object? content = null;
            try
            {
                content = ToolService.Instance.CreateWorkspaceContent(activeId);
            }
            catch (Exception ex)
            {
                content = new TextBlock
                {
                    Text = Loc.T("Tool.Workspace.LoadFailed", ex.Message),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8),
                    FontSize = 13,
                    Foreground = mutedBrush
                };
            }

            if (content == null)
            {
                content = new TextBlock
                {
                    Text = Loc.T("Tool.Workspace.NoUi"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8),
                    FontSize = 13,
                    Foreground = mutedBrush
                };
            }

            if (PageTools.ToolsWorkspaceHost.Content == null
                || PageTools.ToolsWorkspaceHost.Content.GetType() != content.GetType())
            {
                PageTools.ToolsWorkspaceHost.Content = content;
            }

            _toolsWorkspaceContentToolId = activeId;
        }
    }

    internal async void ToolCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: ToolCardRow row }) return;
        // 三点按钮自行弹出菜单，勿触发卡片主操作
        if (e.Source is Button)
            return;

        var props = e.GetCurrentPoint(sender as Visual).Properties;
        if (props.IsLeftButtonPressed)
        {
            await HandleToolActionAsync(row, primary: true);
            e.Handled = true;
        }
    }

    internal void ToolCard_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is not Border card) return;
        if (TryGetThemeBrush("Blue", out var brush))
            card.BorderBrush = brush;
        SetToolCardHoverWash(card, visible: true);
    }

    internal void ToolCard_PointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is not Border card) return;
        if (TryGetThemeBrush("Line", out var brush))
            card.BorderBrush = brush;
        SetToolCardHoverWash(card, visible: false);
    }

    private bool TryGetThemeBrush(string key, out IBrush brush)
    {
        if (Application.Current?.TryGetResource(key, ActualThemeVariant, out var res) == true
            && res is IBrush b)
        {
            brush = b;
            return true;
        }

        brush = Brushes.Transparent;
        return false;
    }

    private static void SetToolCardHoverWash(Border card, bool visible)
    {
        if (card.Child is not Panel panel) return;
        foreach (var child in panel.Children)
        {
            if (child is Border wash && wash.Classes.Contains("toolCardHoverWash"))
                wash.IsVisible = visible;
        }
    }

    internal void ToolCardMore_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control fe) return;
        var row = fe.DataContext as ToolCardRow;
        if (row == null)
        {
            for (var p = fe.Parent; p != null; p = p.Parent)
            {
                if (p is Control { Tag: ToolCardRow r })
                {
                    row = r;
                    break;
                }
            }
        }

        if (row == null) return;
        OpenToolCardMenu(fe, row);
        e.Handled = true;
    }

    private void OpenToolCardMenu(Control? anchor, ToolCardRow row)
    {
        var menu = new ContextMenu();
        if (row.IsLocalProgram)
        {
            if (row.CanStart)
            {
                var start = new MenuItem { Header = Loc.T("Tool.Start") };
                start.Click += async (_, _) => await HandleToolActionAsync(row, primary: true);
                menu.Items.Add(start);
            }

            var pin = new MenuItem { Header = Loc.T("Tool.Shortcut.DragHere") };
            pin.Click += (_, _) =>
            {
                ToolService.Instance.Shortcuts.TryAppend(row.Id);
                RefreshToolsShortcuts();
            };
            menu.Items.Add(pin);

            var remove = new MenuItem { Header = Loc.T("Tool.Remove") };
            remove.Click += async (_, _) => await HandleToolActionAsync(row, primary: false);
            menu.Items.Add(remove);
        }
        else if (!row.IsInstalled)
        {
            var install = new MenuItem { Header = Loc.T("Tool.Install") };
            install.Click += async (_, _) => await HandleToolActionAsync(row, primary: true);
            menu.Items.Add(install);
        }
        else
        {
            if (row.CanStart)
            {
                var start = new MenuItem { Header = Loc.T("Tool.Start") };
                start.Click += async (_, _) => await HandleToolActionAsync(row, primary: true);
                menu.Items.Add(start);
            }

            foreach (var contrib in ToolService.Instance.GetMenuContributions(row))
            {
                var actionId = contrib.ActionId;
                var item = new MenuItem { Header = contrib.Label };
                item.Click += async (_, _) =>
                {
                    await ToolService.Instance.InvokeMenuAsync(row.Id, actionId);
                    RefreshToolsPage();
                };
                menu.Items.Add(item);
            }

            if (row.IsInstalled)
            {
                var pin = new MenuItem { Header = Loc.T("Tool.Shortcut.DragHere") };
                pin.Click += (_, _) =>
                {
                    ToolService.Instance.Shortcuts.TryAppend(row.Id);
                    RefreshToolsShortcuts();
                };
                menu.Items.Add(pin);
            }

            var uninstall = new MenuItem { Header = Loc.T("Tool.Uninstall") };
            uninstall.Click += async (_, _) => await HandleToolActionAsync(row, primary: false);
            menu.Items.Add(uninstall);
        }

        menu.Open(anchor);
    }

    private void RegisterToolUiBridge()
        => FlyScreen.DesktopUi.Tools.Ui.ToolUiBootstrap.RegisterAll(this, s => StatusText.Text = s);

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
                RefreshToolsPage();
                return;
            }

            if (!primary && row.IsInstalled)
            {
                var r = await ToolService.Instance.UninstallAsync(row.Id);
                StatusText.Text = r.Message;
                if (!r.Success)
                {
                    await ConfirmDialog.ShowAsync(
                        this,
                        Loc.T("Tool.Uninstall"),
                        r.Message,
                        primaryText: Loc.T("Dlg.Ok"),
                        cancelText: null);
                }
                RefreshToolsPage();
                return;
            }

            if (primary)
            {
                var (ok, message) = await ToolService.Instance.PrimaryAsync(row, fromMenu);
                if (!string.IsNullOrWhiteSpace(message))
                    StatusText.Text = message;
                RefreshToolsPage();
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private IEnumerable<UserProgram> SelectedPrograms()
        => ProgramService.Instance.Catalog.Items.Where(p => p.IsSelected);

    internal void ProgSelectAll_Changed(object? sender, RoutedEventArgs e)
    {
        var on = PagePrograms.ProgSelectAll.IsChecked == true;
        foreach (var p in ProgramService.Instance.Catalog.Items)
            p.IsSelected = on;
    }

    /// <summary>程序/日志工具条：由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    internal async void SlotRetryConnect_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control c || c.DataContext is not MachineSlot slot || !slot.ShowRetryConnect)
            return;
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

    internal void DirectTransfer_Click(object? sender, RoutedEventArgs e)
    {
        var win = new DirectTransferWindow(_host);
        win.Show(this);
    }

    internal async void ClearTransfers_Click(object? sender, RoutedEventArgs e)
    {
        var hasReceive = _host.Transfers.Items.Any(i =>
            i.Direction == TransferDirection.Receive
            && i.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled);
        if (hasReceive)
        {
            var choice = await ConfirmDialog.ShowTransferDeleteAsync(
                this,
                Loc.T("Xfer.ConfirmClearTitle"),
                Loc.T("Xfer.ConfirmClearReceive")).ConfigureAwait(true);
            if (choice == UiConfirmChoice.Cancel) return;
            _host.Transfers.ClearCompleted(deleteReceiveFiles: choice == UiConfirmChoice.Primary);
        }
        else
        {
            _host.Transfers.ClearCompleted(deleteReceiveFiles: false);
        }

        PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
    }

    internal void RetryTransfer_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: TransferItem item }) return;
        _ = _host.Transfers.RetryTransferAsync(item);
    }

    internal async void DeleteTransfer_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: TransferItem item }) return;

        if (item.State is TransferState.Queued or TransferState.Transferring)
        {
            _host.Transfers.RemoveItem(item, deleteCache: true);
            PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
            return;
        }

        if (item.Direction != TransferDirection.Receive)
        {
            _host.Transfers.RemoveItem(item, deleteCache: false);
            PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
            return;
        }

        var choice = await ConfirmDialog.ShowTransferDeleteAsync(
            this,
            Loc.T("Xfer.ConfirmDeleteTitle"),
            Loc.T("Xfer.ConfirmDeleteReceive")).ConfigureAwait(true);
        if (choice == UiConfirmChoice.Cancel) return;
        _host.Transfers.RemoveItem(item, deleteCache: choice == UiConfirmChoice.Primary);
        PageTransfer.TransferPlaceholder.IsVisible = _host.TransferItems.Count == 0;
    }

    internal void OpenInbox_Click(object? sender, RoutedEventArgs e)
    {
        var inbox = _host.Transfers.InboxDirectory;
        if (DesktopFolderOpen.TryOpen(inbox, out var error))
        {
            StatusText.Text = Loc.T("Xfer.OpenInbox") + ": " + inbox;
            return;
        }

        StatusText.Text = string.IsNullOrWhiteSpace(error)
            ? $"无法打开收件箱: {inbox}"
            : $"无法打开收件箱: {error}（{inbox}）";
    }

    internal async void ReceiveClipboardFiles_Click(object? sender, RoutedEventArgs e)
    {
        if (!_host.Transfers.HasRemotePendingFiles)
        {
            StatusText.Text = Loc.T("Xfer.NoPendingClipboard");
            return;
        }

        StatusText.Text = Loc.T("Xfer.ReceivingClipboard");
        try
        {
            var files = await _host.Transfers.PullRemoteFilesForPasteAsync().ConfigureAwait(true);
            if (files is not { Count: > 0 })
            {
                StatusText.Text = Loc.T("Xfer.ReceiveClipboardFail");
                return;
            }

            // 写入系统剪贴板 Files，便于 Finder/文件管理器 Ctrl+V（不仅落盘）
            byte[]? png = null;
            if (ClipboardImagePaths.AreAllImageFilePaths(files))
            {
                foreach (var path in files)
                {
                    try
                    {
                        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
                        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50)
                        {
                            png = bytes;
                            break;
                        }
                    }
                    catch { /* next */ }
                }
            }

            var ok = await _host.ClipboardApply.ApplyFilesAsync(files, png).ConfigureAwait(true);
            StatusText.Text = ok
                ? string.Format(Loc.T("Xfer.ReceivedClipboard"), files.Count)
                : string.Format(Loc.T("Xfer.ReceivedClipboard"), files.Count) + "（已落盘，挂剪贴板失败）";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    internal void TransferFileName_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount < 1) return;
        if (sender is Control { DataContext: TransferItem item })
            RevealTransferPath(item);
    }

    internal void TransferFileName_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: TransferItem item })
            RevealTransferPath(item);
    }

    private void RevealTransferPath(TransferItem item)
    {
        if (!FlyScreen.Helpers.PathReveal.TryReveal(item.FullPath, out var error))
            StatusText.Text = string.IsNullOrWhiteSpace(error) ? "无法打开所在文件夹" : error;
    }
    private bool _titleProjectHovered;
    private bool _updatingChrome;
    private bool? _chromeWantsTransparent;
    private bool _restoredByTitleDrag;

    private async void TitleMsg_Click(object? sender, RoutedEventArgs e)
    {
        var win = new AppMessageWindow(_host);
        await win.ShowDialog(this);
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
    }

    private void WireMessageInbox()
    {
        AppMessageInbox.Shared.Changed += count =>
            Dispatcher.UIThread.Post(() => RefreshMessageBadge(count));
        AppMessageInbox.Shared.Added += item =>
            Dispatcher.UIThread.Post(() => ProjectionFeatureToastWindow.ShowFor(this, _host, item));
        RefreshMessageBadge(AppMessageInbox.Shared.UnreadCount);
    }

    private void RefreshMessageBadge(int count)
    {
        if (TitleMsgBadge == null || TitleMsgBadgeText == null) return;
        if (count <= 0)
        {
            TitleMsgBadge.IsVisible = false;
            return;
        }

        TitleMsgBadgeText.Text = count > 99 ? "99+" : count.ToString();
        TitleMsgBadge.IsVisible = true;
    }

    private void TitleProject_Click(object? sender, RoutedEventArgs e)
        => _ = OpenProjectionFromUiAsync();

    /// <summary>标题栏 / 托盘「投影」：与主界面同一流程。</summary>
    private async Task OpenProjectionFromUiAsync()
    {
        if (_host.ScreenExtend.IsRelaying)
        {
            var confirm = await ConfirmDialog.ShowAsync(this,
                Loc.T("ProjUi.Relay.StopTitle"),
                Loc.T("ProjUi.Relay.StopConfirm"),
                primaryText: Loc.T("ProjUi.Relay.StopPrimary"),
                secondaryText: null).ConfigureAwait(true);
            if (confirm != UiConfirmChoice.Primary) return;
            await _host.StopProjectionAsync();
            OnDeviceProjectSessionEnded();
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            return;
        }

        if (_host.ScreenExtend.IsActive && _host.ScreenExtend.Role == ScreenExtendRole.Host)
        {
            await _host.StopProjectionAsync();
            RefreshTitleProjectButton();
            ApplyTrayLocalized();
            return;
        }

        if (_host.ScreenExtend.IsActive && _host.ScreenExtend.Role == ScreenExtendRole.Sink)
        {
            await ConfirmDialog.ShowAsync(this, "投影",
                ScreenExtendConflict.DescribeLocalBusy(
                    ScreenExtendRole.Sink, _host.ScreenExtend.Peer),
                primaryText: "确定", cancelText: null);
            return;
        }

        ShowFromTray();
        var dlg = new ProjectionDialog(_host);
        await dlg.ShowDialog(this);
        RefreshTitleProjectButton();
        ApplyTrayLocalized();
    }

    private void EnsureTitleProjectHoverHooks()
    {
        if (TitleProjectBtn == null || TitleProjectBtn.Tag as string == "projHover") return;
        TitleProjectBtn.Tag = "projHover";
        TitleProjectBtn.PointerEntered += (_, _) =>
        {
            _titleProjectHovered = true;
            RefreshTitleProjectButton();
        };
        TitleProjectBtn.PointerExited += (_, _) =>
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
        ToolTip.SetTip(TitleProjectBtn, phase == ProjectionUiPhase.Relaying
            ? ProjectionUi.RelayTooltip(_host.ScreenExtend)
            : chrome.Tooltip);
        TitleProjectBtn.Width = chrome.SuggestedWidth;
        TitleProjectBtn.Padding = new Thickness(8, 0, 8, 0);
        IBrush? fg = null;
        if (chrome.Emphasized)
        {
            fg = new SolidColorBrush(Color.Parse("#2563EB"));
            if (Application.Current?.TryGetResource("Blue", ActualThemeVariant, out var res) == true
                && res is IBrush b)
                fg = b;
            TitleProjectBtn.Foreground = fg;
        }
        else
        {
            TitleProjectBtn.ClearValue(Button.ForegroundProperty);
            fg = TitleProjectBtn.Foreground;
        }

        TitleProjectBtn.Content = BuildProjectionTitleContent(chrome, fg);
    }

    private static StackPanel BuildProjectionTitleContent(ProjectionUiChrome chrome, IBrush? foreground)
    {
        var fg = foreground ?? Brushes.Gray;
        var icon = AvaloniaIcon.Create(chrome.IconCode, fg, 14);
        icon.Margin = new Thickness(0, 0, 5, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var label = new TextBlock
        {
            Text = chrome.Label,
            FontSize = 11,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Children = { icon, label }
        };
    }

    private void TitleMin_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void TitleMax_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void TitleClose_Click(object? sender, RoutedEventArgs e)
        => Close();

    private void TryApplyWindowIcon()
    {
        Icon = LoadAppWindowIcon();
    }

    private static WindowIcon? LoadAppWindowIcon()
    {
        foreach (var path in new[]
                 {
                     "avares://FlyScreen.App.Desktop/Assets/app_icon.png",
                     "avares://FlyScreen.App.Desktop/Assets/wlogo_tu.ico"
                 })
        {
            try
            {
                return new WindowIcon(AssetLoader.Open(new Uri(path)));
            }
            catch
            {
                // try next
            }
        }

        return null;
    }
}
