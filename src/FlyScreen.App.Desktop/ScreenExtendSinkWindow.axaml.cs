using FlyScreen.DesktopUi.Dialogs;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Services.Input;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Ui.Avalonia;
using FlyScreen.Ui.Icons;

namespace FlyScreen.DesktopUi;

public partial class ScreenExtendSinkWindow : Window
{
    private readonly Action<string> _onStopTab;
    private readonly Action _onCloseWindow;
    private readonly Func<IReadOnlyList<string>> _listAddablePeers;
    private readonly Func<string, Task> _startProjection;
    private readonly SinkLocalCursorIdleHide _cursorIdle = new();
    private readonly ScreenExtendReverseMoveGate _reverseGate = new();
    private readonly RemoteKeyboardState _reverseKeys = new();
    private readonly List<SinkTabState> _tabs = [];
    private string? _activePeer;
    private ScreenExtendService? _session;
    private bool _closingFromSession;
    private bool _userCloseRaised;
    private bool _closeConfirmed;
    private bool _closeConfirmBusy;
    private bool _captureBound;
    private bool _chromeFullscreen;
    private bool _workAreaFilled;
    private Rect _normalBoundsDip = new(120, 80, 1100, 720);
    private PixelPoint _normalPosition = new(120, 80);
    private bool _preFsWorkAreaFilled;
    private Rect _preFsBoundsDip = new(120, 80, 1100, 720);
    private PixelPoint _preFsPosition = new(120, 80);
    private bool _fsToolbarExpanded = true;
    private bool _fsToolbarDragging;
    private bool _fsToolbarMoved;
    private Point _fsDragStart;
    private Point _fsToolbarOrigin;

    // ── Tab 信号状态面板（悬停/点击信号图标） ──
    private readonly DispatcherTimer _statusRefreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _statusHideTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private readonly List<double> _statusSpeedSamples = [];
    private string? _statusPeer;
    private bool _statusExpanded = true;
    private bool _statusOpen;

    private static readonly IBrush TabActiveBg = Brush.Parse("#2C2C30");
    private static readonly IBrush TabInactiveBg = Brush.Parse("#18181B");
    private static readonly IBrush SignalGreen = Brush.Parse("#22C55E");
    private static readonly IBrush SignalYellow = Brush.Parse("#EAB308");
    private static readonly IBrush SignalRed = Brush.Parse("#EF4444");
    private static readonly IBrush SignalMuted = Brush.Parse("#6B7280");

    private sealed class SinkTabState
    {
        public required string Peer { get; init; }
        public required Border TabBorder { get; init; }
        public required Canvas SignalCanvas { get; init; }
        public required TextBlock NameText { get; init; }
        public Bitmap? FrameBitmap;
        public int ContentW;
        public int ContentH;
        public double LatencyEma;
        public long LatencySkewBaseline = long.MinValue;
        public ProjectionLatency.Signal LastSignal;
        public string LatencyTip = "";
    }

    public ScreenExtendSinkWindow()
        : this(_ => { }, () => { }, () => [], _ => Task.CompletedTask) { }

    public ScreenExtendSinkWindow(
        Action<string> onStopTab,
        Action onCloseWindow,
        Func<IReadOnlyList<string>> listAddablePeers,
        Func<string, Task> startProjection)
    {
        _onStopTab = onStopTab;
        _onCloseWindow = onCloseWindow;
        _listAddablePeers = listAddablePeers;
        _startProjection = startProjection;
        InitializeComponent();
        _statusRefreshTimer.Tick += (_, _) => RefreshStatusPanel();
        _statusHideTimer.Tick += (_, _) =>
        {
            _statusHideTimer.Stop();
            HideStatusPanel();
        };
        AddHandler(PointerPressedEvent, OnStatusWindowPointerPressed,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        TextInput += OnTextInput;
        Activated += (_, _) =>
        {
            FocusPlaybackSurface();
            TryAttachCapture();
        };
        Deactivated += (_, _) =>
        {
            DetachCapture();
            HideStatusPanel();
        };
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            if (_session != null)
            {
                _session.RemoteControlChanged -= OnRemoteControlChanged;
                _session.ProjectionClipboardReceived -= OnProjectionClipboard;
            }
            DetachCapture();
            _cursorIdle.EndSession();
            _cursorIdle.Dispose();
            DisposeAllTabBitmaps();
            NotifyWindowClose();
        };
        _cursorIdle.ShowLocalCursorChanged += show =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_chromeFullscreen) return;
                Cursor = show
                    ? new Cursor(StandardCursorType.Arrow)
                    : new Cursor(StandardCursorType.None);
                if (_fsToolbarDragging) return;
                FsToolbar.IsVisible = show;
            });
        };
    }

    public bool HasTabs => _tabs.Count > 0;

    /// <summary>投影回控剪贴板：本机采集（可选，由宿主注入）。</summary>
    public Func<Task<FlyScreen.Services.Clipboard.ClipboardInlineData?>>? CaptureClipboardAsync { get; set; }

    /// <summary>投影回控剪贴板：写入本机（可选）。</summary>
    public Action<FlyScreen.Services.Clipboard.ClipboardInlineData>? ApplyClipboard { get; set; }

    public void BindSession(ScreenExtendService service)
    {
        if (_session != null)
        {
            _session.RemoteControlChanged -= OnRemoteControlChanged;
            _session.ProjectionClipboardReceived -= OnProjectionClipboard;
        }

        _session = service;
        _session.RemoteControlChanged += OnRemoteControlChanged;
        _session.ProjectionClipboardReceived += OnProjectionClipboard;
        var peer = service.Peer?.Trim();
        if (!string.IsNullOrWhiteSpace(peer))
            AddOrActivateTab(peer, service);
    }

    private void OnRemoteControlChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            DetachCapture();
            TryAttachCapture();
        });
    }

    private void OnProjectionClipboard(FlyScreen.Services.Clipboard.ClipboardInlineData data, bool fromSink)
    {
        if (fromSink || data == null || data.IsEmpty) return;
        Dispatcher.UIThread.Post(() =>
        {
            try { ApplyClipboard?.Invoke(data); }
            catch { /* ignore */ }
        });
    }

    private SinkTabState CreateTabUi(string peer)
    {
        var signalCanvas = new Canvas { Width = 14, Height = 12 };
        // 放大信号图标命中区，便于悬停/点击弹出状态面板
        var signalHit = new Border
        {
            Width = 20,
            Height = 20,
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 4, 0),
            Child = signalCanvas,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        AttachStatusTriggers(signalHit, peer);
        var nameText = new TextBlock
        {
            Text = peer,
            Foreground = Brush.Parse("#F3F4F6"),
            FontSize = 12,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var smartBtn = new Button
        {
            Width = 28,
            Height = 18,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = "智能",
            FontSize = 11,
            Foreground = Brush.Parse("#9CA3AF"),
            Tag = peer,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            Focusable = false
        };
        ToolTip.SetTip(smartBtn, "画面与功能");
        smartBtn.Click += TabSmart_Click;

        var closeBtn = new Button
        {
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = AvaloniaIcon.Create(IconCodes.Close, Brush.Parse("#9CA3AF"), 11),
            Tag = peer,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Focusable = false
        };
        ToolTip.SetTip(closeBtn, "结束投影");
        closeBtn.Click += TabClose_Click;

        var tabBody = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Spacing = 0,
            Children = { signalHit, nameText, smartBtn, closeBtn }
        };

        var tabBorder = new Border
        {
            Background = TabInactiveBg,
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 0, 6, 0),
            MinWidth = 120,
            Height = 28,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
            Child = tabBody,
            Tag = peer,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        tabBorder.PointerPressed += TabBorder_PointerPressed;

        var state = new SinkTabState
        {
            Peer = peer,
            TabBorder = tabBorder,
            SignalCanvas = signalCanvas,
            NameText = nameText,
            LatencyTip = Loc.T("Proj.LatencyTipWait")
        };
        // 信号悬停已有状态面板，不再额外弹「延迟 xx ms」气泡
        ToolTip.SetTip(tabBorder, null);
        DrawSignalOn(signalCanvas, ref state.LastSignal, new ProjectionLatency.Signal(0, 0));
        return state;
    }

    public void EnsureTab(string peer, ScreenExtendService? service = null)
    {
        if (service != null)
            _session = service;
        peer = peer.Trim();
        if (string.IsNullOrEmpty(peer)) return;
        if (FindTab(peer) != null) return;

        var created = CreateTabUi(peer);
        _tabs.Add(created);
        TabsHost.Children.Add(created.TabBorder);
        if (string.IsNullOrEmpty(_activePeer))
            SetActiveTab(peer);
        else
            RefreshTabChrome();
    }

    public void AddOrActivateTab(string peer, ScreenExtendService? service = null)
    {
        EnsureTab(peer, service);
        if (HasTab(peer))
            SetActiveTab(peer);
    }

    public void RemoveTab(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        peer = peer.Trim();
        var idx = _tabs.FindIndex(t => string.Equals(t.Peer, peer, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        var removed = _tabs[idx];
        TabsHost.Children.Remove(removed.TabBorder);
        try { removed.FrameBitmap?.Dispose(); } catch { /* ignore */ }
        _tabs.RemoveAt(idx);
        if (string.Equals(_statusPeer, peer, StringComparison.OrdinalIgnoreCase))
            HideStatusPanel();

        if (_tabs.Count == 0)
        {
            _activePeer = null;
            FrameImage.Source = null;
            WaitingText.IsVisible = true;
            return;
        }

        if (string.Equals(_activePeer, peer, StringComparison.OrdinalIgnoreCase))
            SetActiveTab(_tabs[Math.Min(idx, _tabs.Count - 1)].Peer);
        else
            RefreshTabChrome();
    }

    private void SetActiveTab(string peer)
    {
        peer = peer.Trim();
        if (!HasTab(peer)) return;
        var same = string.Equals(_activePeer, peer, StringComparison.OrdinalIgnoreCase);
        _activePeer = peer;
        if (_statusOpen && !string.Equals(_statusPeer, peer, StringComparison.OrdinalIgnoreCase))
            HideStatusPanel();
        _session?.SetActiveSinkPeer(peer);
        RefreshTabChrome();
        RefreshTitle();
        ShowActiveTabFrame();
        ApplyActiveLatencyTip();
        if (same) return;
        DetachCapture();
        TryAttachCapture();
    }

    private void SelectNextTab()
    {
        if (_tabs.Count <= 1) return;
        var idx = _tabs.FindIndex(t => string.Equals(t.Peer, _activePeer, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        var next = _tabs[(idx + 1) % _tabs.Count];
        SetActiveTab(next.Peer);
    }

    private void RefreshTabChrome()
    {
        foreach (var t in _tabs)
        {
            var active = string.Equals(t.Peer, _activePeer, StringComparison.OrdinalIgnoreCase);
            t.TabBorder.Background = active ? TabActiveBg : TabInactiveBg;
        }
    }

    private void RefreshTitle()
    {
        var peer = _activePeer?.Trim();
        Title = string.IsNullOrWhiteSpace(peer) ? "玄鸟投影" : $"玄鸟投影 · {peer}";
    }

    private void ShowActiveTabFrame()
    {
        var tab = FindTab(_activePeer);
        if (tab?.FrameBitmap != null)
        {
            FrameImage.Source = tab.FrameBitmap;
            WaitingText.IsVisible = false;
        }
        else
        {
            FrameImage.Source = null;
            WaitingText.IsVisible = true;
        }
    }

    private SinkTabState? FindTab(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return null;
        return _tabs.Find(t => string.Equals(t.Peer, peer.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private bool HasTab(string peer) => FindTab(peer) != null;

    private int ActiveContentW => FindTab(_activePeer)?.ContentW ?? 0;
    private int ActiveContentH => FindTab(_activePeer)?.ContentH ?? 0;

    private void TabBorder_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual src)
        {
            for (Visual? cur = src; cur != null; cur = cur.GetVisualParent())
            {
                if (cur is Button) return; // 关闭钮留给 Click
                if (cur == sender) break;
            }
        }

        var peer = (sender as Control)?.Tag as string;
        if (string.IsNullOrWhiteSpace(peer)) return;
        SetActiveTab(peer);
        e.Handled = true;
    }

    private async void TabClose_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var peer = (sender as Control)?.Tag as string ?? _activePeer;
        if (string.IsNullOrWhiteSpace(peer)) return;
        if (!await ConfirmCloseTabAsync(peer).ConfigureAwait(true)) return;
        RequestStopTab(peer);
    }

    private async void TabSmart_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Control anchor) return;
        var peer = anchor.Tag as string ?? _activePeer;
        if (string.IsNullOrWhiteSpace(peer) || _session == null) return;
        SetActiveTab(peer);
        await ShowSmartMenuAsync(anchor, peer.Trim()).ConfigureAwait(true);
    }

    private async Task ShowSmartMenuAsync(Control anchor, string peer)
    {
        if (_session == null) return;
        _session.TryGetSinkSessionState(peer, out var state);
        var menu = new MenuFlyout();

        var curW = state.PreferredWidth;
        var curH = state.PreferredHeight;
        var curFps = state.Fps;
        var curQ = state.JpegQuality;

        menu.Items.Add(new MenuItem { Header = "画面选项", IsEnabled = false });

        var res = new MenuItem { Header = ProjectionSmartMenuLabels.ResolutionParent(curW, curH) };
        if (!ProjectionSmartMenuLabels.ResolutionInPresets(curW, curH) && curW > 0 && curH > 0)
        {
            res.Items.Add(new MenuItem
            {
                Header = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.ResolutionLabel(curW, curH), selected: true),
                IsEnabled = false
            });
        }

        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
        {
            var ww = w;
            var hh = h;
            var on = ProjectionSmartMenuLabels.IsCurrentResolution(curW, curH, w, h);
            var mi = new MenuItem
            {
                Header = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.ResolutionLabel(w, h), on),
                FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal
            };
            mi.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.Size,
                    PreferredWidth = ww,
                    PreferredHeight = hh
                }).ConfigureAwait(true);
            };
            res.Items.Add(mi);
        }

        menu.Items.Add(res);

        var fps = new MenuItem { Header = ProjectionSmartMenuLabels.FpsParent(curFps) };
        if (!ProjectionSmartMenuLabels.FpsInPresets(curFps) && curFps > 0)
        {
            fps.Items.Add(new MenuItem
            {
                Header = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.FpsLabel(curFps), selected: true),
                IsEnabled = false
            });
        }

        foreach (var rate in ProjectionDisplayPresets.FrameRates)
        {
            var f = rate;
            var on = ProjectionSmartMenuLabels.IsCurrentFps(curFps, rate);
            var mi = new MenuItem
            {
                Header = ProjectionSmartMenuLabels.Mark(ProjectionDisplayPresets.FpsLabel(rate), on),
                FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal
            };
            mi.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.Fps,
                    Fps = f
                }).ConfigureAwait(true);
            };
            fps.Items.Add(mi);
        }

        menu.Items.Add(fps);

        var quality = new MenuItem { Header = ProjectionSmartMenuLabels.QualityParent(curQ) };
        foreach (var q in ProjectionDisplayPresets.JpegQualities)
        {
            var qq = q;
            var on = ProjectionSmartMenuLabels.IsCurrentQuality(curQ, q);
            var mi = new MenuItem
            {
                Header = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.JpegQualityLabel(q), on),
                FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal
            };
            mi.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.JpegQuality,
                    JpegQuality = qq
                }).ConfigureAwait(true);
            };
            quality.Items.Add(mi);
        }

        menu.Items.Add(quality);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "功能选项", IsEnabled = false });

        var audio = new MenuItem { Header = state.AudioSync ? "同步声音 ✓" : "同步声音" };
        audio.Click += async (_, _) =>
        {
            await ToggleFeatureAsync(peer, ScreenExtendFeatureKind.AudioSync, !state.AudioSync,
                state.AudioSyncAllowed || state.AudioSync).ConfigureAwait(true);
        };
        menu.Items.Add(audio);

        var rc = new MenuItem { Header = state.RemoteControl ? "远程控制 ✓" : "远程控制" };
        rc.Click += async (_, _) =>
        {
            await ToggleFeatureAsync(peer, ScreenExtendFeatureKind.RemoteControl, !state.RemoteControl,
                state.RemoteControlAllowed || state.RemoteControl).ConfigureAwait(true);
        };
        menu.Items.Add(rc);

        var privacy = new MenuItem { Header = state.PrivacyHostShield ? "隐私屏保 ✓" : "隐私屏保" };
        ToolTip.SetTip(privacy, "开启后投影源电脑遮盖屏幕；关闭后结束投影不再锁屏");
        privacy.Click += async (_, _) =>
        {
            await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.PrivacyHostShield,
                PrivacyHostShield = !state.PrivacyHostShield
            }).ConfigureAwait(true);
        };
        menu.Items.Add(privacy);

        var crop = new MenuItem { Header = state.CropBlackBars ? "去除黑边 ✓" : "去除黑边" };
        crop.Click += async (_, _) =>
        {
            await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.CropBlackBars,
                CropBlackBars = !state.CropBlackBars
            }).ConfigureAwait(true);
        };
        menu.Items.Add(crop);

        StyleSinkContextMenu(menu);
        menu.ShowAt(anchor, true);
        await Task.CompletedTask;
    }

    private static readonly IBrush SinkMenuFg = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
    private static readonly IBrush SinkMenuHeaderFg = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA));

    private static void StyleSinkMenuItem(MenuItem mi, bool header = false)
    {
        mi.Foreground = header || !mi.IsEnabled ? SinkMenuHeaderFg : SinkMenuFg;
        foreach (var child in mi.Items)
        {
            if (child is MenuItem childMi)
                StyleSinkMenuItem(childMi, !childMi.IsEnabled);
        }
    }

    private static void StyleSinkContextMenu(MenuFlyout menu)
    {
        foreach (var item in menu.Items)
        {
            if (item is MenuItem mi)
                StyleSinkMenuItem(mi, !mi.IsEnabled);
        }
    }

    private async Task ApplySinkSettingsAsync(string peer, ScreenExtendSettingsUpdatePayload update)
    {
        if (_session == null) return;
        var (ok, err) = await _session.SendSettingsUpdateAsync(peer, update).ConfigureAwait(true);
        if (!ok && !string.IsNullOrWhiteSpace(err) && VisualRoot is Window win)
            await new Window
            {
                Title = "投影设置",
                Width = 360,
                Height = 140,
                Content = new TextBlock
                {
                    Text = err,
                    Margin = new Thickness(16),
                    TextWrapping = TextWrapping.Wrap
                },
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            }.ShowDialog(win);
    }

    private async Task ToggleFeatureAsync(string peer, int feature, bool enable, bool allowed)
    {
        if (_session == null) return;
        if (!enable || allowed)
        {
            var flags = feature == ScreenExtendFeatureKind.AudioSync
                ? ScreenExtendSettingsFlags.AudioSync
                : ScreenExtendSettingsFlags.RemoteControl;
            await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)flags,
                AudioSync = feature == ScreenExtendFeatureKind.AudioSync && enable,
                RemoteControl = feature == ScreenExtendFeatureKind.RemoteControl && enable
            }).ConfigureAwait(true);
            return;
        }

        var name = feature == ScreenExtendFeatureKind.AudioSync ? "同步声音" : "远程控制";
        var (ok, err) = await _session.RequestFeatureAsync(peer, feature, $"申请开启{name}")
            .ConfigureAwait(true);
        if (!ok && VisualRoot is Window win)
        {
            await new Window
            {
                Title = "投影申请",
                Width = 360,
                Height = 140,
                Content = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(err) ? "申请未获同意" : err,
                    Margin = new Thickness(16),
                    TextWrapping = TextWrapping.Wrap
                },
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            }.ShowDialog(win);
        }
    }

    private async void CloseCurrentTab_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(_activePeer)) return;
        if (!await ConfirmCloseTabAsync(_activePeer).ConfigureAwait(true)) return;
        RequestStopTab(_activePeer);
    }

    private void NextTab_Click(object? sender, RoutedEventArgs e) => SelectNextTab();

    private void RequestStopTab(string peer)
    {
        try { _onStopTab(peer.Trim()); } catch { /* ignore */ }
    }

    private void WindowClose_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _ = TryConfirmAndCloseWindowAsync();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closingFromSession || _closeConfirmed)
        {
            NotifyWindowClose();
            return;
        }

        e.Cancel = true;
        _ = TryConfirmAndCloseWindowAsync();
    }

    private async Task TryConfirmAndCloseWindowAsync()
    {
        if (_closingFromSession || _closeConfirmed || _closeConfirmBusy) return;
        _closeConfirmBusy = true;
        try
        {
            if (!await ConfirmCloseWindowAsync().ConfigureAwait(true)) return;
            _closeConfirmed = true;
            NotifyWindowClose();
            Close();
        }
        finally
        {
            _closeConfirmBusy = false;
        }
    }

    private async Task<bool> ConfirmCloseTabAsync(string peer)
    {
        var choice = await ConfirmDialog.ShowAsync(
            this,
            Loc.T("Proj.ConfirmCloseTabTitle"),
            Loc.T("Proj.ConfirmCloseTab", peer.Trim()),
            Loc.T("Proj.ConfirmClose"),
            secondaryText: null).ConfigureAwait(true);
        return choice == UiConfirmChoice.Primary;
    }

    private async Task<bool> ConfirmCloseWindowAsync()
    {
        var choice = await ConfirmDialog.ShowAsync(
            this,
            Loc.T("Proj.ConfirmCloseWindowTitle"),
            Loc.T("Proj.ConfirmCloseWindow"),
            Loc.T("Proj.ConfirmClose"),
            secondaryText: null).ConfigureAwait(true);
        return choice == UiConfirmChoice.Primary;
    }

    private void NotifyWindowClose()
    {
        if (_closingFromSession || _userCloseRaised) return;
        _userCloseRaised = true;
        try { _onCloseWindow(); } catch { /* ignore */ }
    }

    private void AddTab_Click(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> items;
        try { items = _listAddablePeers(); }
        catch { items = []; }

        var menu = new ContextMenu();
        if (items.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = "无可用设备",
                IsEnabled = false,
                Icon = CreateAddMenuDeviceIcon(muted: true)
            });
        }
        else
        {
            foreach (var name in items)
            {
                var mi = new MenuItem
                {
                    Header = name,
                    Tag = name,
                    FontSize = 12,
                    Icon = CreateAddMenuDeviceIcon(muted: false)
                };
                mi.Click += async (_, _) =>
                {
                    if (mi.Tag is string remote)
                    {
                        try { await _startProjection(remote); }
                        catch { /* ignore */ }
                    }
                };
                menu.Items.Add(mi);
            }
        }

        menu.Open(AddTabBtn);
    }

    private static Viewbox CreateAddMenuDeviceIcon(bool muted)
    {
        var stroke = Brush.Parse(muted ? "#6B7280" : "#D1D5DB");
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(
                "M 1.5,2.5 H 12.5 V 9.5 H 1.5 Z M 5,11.5 H 9 M 7,9.5 V 11.5"),
            Stroke = stroke,
            StrokeThickness = 1.2,
            Stretch = Stretch.Uniform,
            Width = 14,
            Height = 12
        };
        return new Viewbox
        {
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Child = path
        };
    }

    private void TryAttachCapture()
    {
        if (_captureBound) return;
        if (_session?.CanSendReverseInput != true) return;
        _captureBound = true;
        _reverseGate.OnCaptureAttached();
        ContentHost.PointerMoved += OnPointerMoved;
        ContentHost.PointerPressed += OnPointerPressed;
        ContentHost.PointerReleased += OnPointerReleased;
        ContentHost.PointerWheelChanged += OnPointerWheel;
    }

    private void DetachCapture()
    {
        if (!_captureBound) return;
        _captureBound = false;
        FlushReverseKeys();
        _reverseGate.OnCaptureDetached();
        ContentHost.PointerMoved -= OnPointerMoved;
        ContentHost.PointerPressed -= OnPointerPressed;
        ContentHost.PointerReleased -= OnPointerReleased;
        ContentHost.PointerWheelChanged -= OnPointerWheel;
    }

    private void FlushReverseKeys()
    {
        var svc = _session;
        if (svc == null)
        {
            _reverseKeys.Clear();
            return;
        }

        _reverseKeys.Flush((vk, down, ext) =>
        {
            _ = down;
            _ = svc.SendReverseKeyReleaseAsync(vk, ext);
        });
    }

    private bool TryMap(PointerEventArgs e, out double nx, out double ny)
    {
        var p = e.GetPosition(ContentHost);
        return ScreenExtendReverseInput.TryMapUniformContent(
            ContentHost.Bounds.Width, ContentHost.Bounds.Height, ActiveContentW, ActiveContentH, p.X, p.Y, out nx, out ny);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        _cursorIdle.NotifyLocalMouseMoved();
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendMove(nx, ny)) return;
        _ = _session.SendReverseMoveAsync(nx, ny);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var button = MapButton(e);
        if (button < 0) return;
        e.Handled = true;
        _ = _session.SendReverseButtonAsync(nx, ny, button, down: true);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var button = MapButton(e);
        if (button < 0) return;
        e.Handled = true;
        _ = _session.SendReverseButtonAsync(nx, ny, button, down: false);
    }

    private void OnPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var delta = (int)Math.Round(e.Delta.Y * 120);
        if (delta == 0)
            delta = (int)Math.Round(e.Delta.X * 120);
        if (delta == 0) return;
        e.Handled = true;
        var horizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        _ = _session.SendReverseWheelAsync(nx, ny, delta, horizontal);
    }

    private static int MapButton(PointerEventArgs e)
    {
        var props = e.GetCurrentPoint(null).Properties;
        if (props.IsLeftButtonPressed || props.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed
            || props.PointerUpdateKind == PointerUpdateKind.LeftButtonReleased)
            return 0;
        if (props.IsRightButtonPressed || props.PointerUpdateKind == PointerUpdateKind.RightButtonPressed
            || props.PointerUpdateKind == PointerUpdateKind.RightButtonReleased)
            return 1;
        if (props.IsMiddleButtonPressed || props.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed
            || props.PointerUpdateKind == PointerUpdateKind.MiddleButtonReleased)
            return 2;
        return -1;
    }

    /// <summary>最近一次 KeyDown 的 VK；非 0 时 TextInput 不再发，避免字母双注入。</summary>
    private ushort _lastReverseKeyDownVk;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && _chromeFullscreen)
        {
            SelectNextTab();
            e.Handled = true;
            return;
        }

        if (_session?.CanSendReverseInput != true) return;
        var vk = ToWindowsVk(e.Key);
        _lastReverseKeyDownVk = vk;
        if (vk == 0) return; // IME 吞键时交给 TextInput
        e.Handled = true;
        _reverseKeys.Observe(vk, down: true, IsExtended(e.Key));

        var mods = e.KeyModifiers;
        if (vk == 0x56
            && mods.HasFlag(KeyModifiers.Control)
            && !mods.HasFlag(KeyModifiers.Alt))
        {
            _ = PushLocalClipboardThenPasteKeyAsync(vk, IsExtended(e.Key));
            return;
        }

        _ = _session.SendReverseKeyAsync(vk, down: true, extended: IsExtended(e.Key));
    }

    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (_session?.CanSendReverseInput != true) return;
        if (_lastReverseKeyDownVk != 0) return;
        if (string.IsNullOrEmpty(e.Text)) return;
        e.Handled = true;
        _ = _session.SendReverseKeyAsync(0, down: true, text: e.Text);
    }

    private async Task PushLocalClipboardThenPasteKeyAsync(ushort vk, bool extended)
    {
        if (_session == null) return;
        try
        {
            var capture = CaptureClipboardAsync;
            if (capture != null)
            {
                var inline = await capture().ConfigureAwait(true);
                if (inline is { IsEmpty: false })
                    await _session.SendProjectionClipboardAsync(inline, fromSink: true).ConfigureAwait(true);
                await Task.Delay(60).ConfigureAwait(true);
            }
        }
        catch { /* ignore */ }

        if (_session?.CanSendReverseInput == true)
            await _session.SendReverseKeyAsync(vk, down: true, extended: extended).ConfigureAwait(true);
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        _lastReverseKeyDownVk = 0;
        if (_session?.CanSendReverseInput != true) return;
        var vk = ToWindowsVk(e.Key);
        if (vk == 0) return;
        e.Handled = true;
        _reverseKeys.Observe(vk, down: false, IsExtended(e.Key));
        _ = _session.SendReverseKeyAsync(vk, down: false, extended: IsExtended(e.Key));
    }

    private static ushort ToWindowsVk(Key key) => key switch
    {
        Key.Back => 0x08,
        Key.Tab => 0x09,
        Key.Return => 0x0D,
        Key.Pause => 0x13,
        Key.CapsLock => 0x14,
        Key.Escape => 0x1B,
        Key.Space => 0x20,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        Key.End => 0x23,
        Key.Home => 0x24,
        Key.Left => 0x25,
        Key.Up => 0x26,
        Key.Right => 0x27,
        Key.Down => 0x28,
        Key.PrintScreen => 0x2C,
        Key.Insert => 0x2D,
        Key.Delete => 0x2E,
        Key.D0 => 0x30,
        Key.D1 => 0x31,
        Key.D2 => 0x32,
        Key.D3 => 0x33,
        Key.D4 => 0x34,
        Key.D5 => 0x35,
        Key.D6 => 0x36,
        Key.D7 => 0x37,
        Key.D8 => 0x38,
        Key.D9 => 0x39,
        Key.A => 0x41,
        Key.B => 0x42,
        Key.C => 0x43,
        Key.D => 0x44,
        Key.E => 0x45,
        Key.F => 0x46,
        Key.G => 0x47,
        Key.H => 0x48,
        Key.I => 0x49,
        Key.J => 0x4A,
        Key.K => 0x4B,
        Key.L => 0x4C,
        Key.M => 0x4D,
        Key.N => 0x4E,
        Key.O => 0x4F,
        Key.P => 0x50,
        Key.Q => 0x51,
        Key.R => 0x52,
        Key.S => 0x53,
        Key.T => 0x54,
        Key.U => 0x55,
        Key.V => 0x56,
        Key.W => 0x57,
        Key.X => 0x58,
        Key.Y => 0x59,
        Key.Z => 0x5A,
        Key.LWin => 0x5B,
        Key.RWin => 0x5C,
        Key.NumPad0 => 0x60,
        Key.NumPad1 => 0x61,
        Key.NumPad2 => 0x62,
        Key.NumPad3 => 0x63,
        Key.NumPad4 => 0x64,
        Key.NumPad5 => 0x65,
        Key.NumPad6 => 0x66,
        Key.NumPad7 => 0x67,
        Key.NumPad8 => 0x68,
        Key.NumPad9 => 0x69,
        Key.Multiply => 0x6A,
        Key.Add => 0x6B,
        Key.Subtract => 0x6D,
        Key.Decimal => 0x6E,
        Key.Divide => 0x6F,
        Key.F1 => 0x70,
        Key.F2 => 0x71,
        Key.F3 => 0x72,
        Key.F4 => 0x73,
        Key.F5 => 0x74,
        Key.F6 => 0x75,
        Key.F7 => 0x76,
        Key.F8 => 0x77,
        Key.F9 => 0x78,
        Key.F10 => 0x79,
        Key.F11 => 0x7A,
        Key.F12 => 0x7B,
        Key.NumLock => 0x90,
        Key.Scroll => 0x91,
        Key.LeftShift => 0xA0,
        Key.RightShift => 0xA1,
        Key.LeftCtrl => 0xA2,
        Key.RightCtrl => 0xA3,
        Key.LeftAlt => 0xA4,
        Key.RightAlt => 0xA5,
        Key.OemSemicolon => 0xBA,
        Key.OemPlus => 0xBB,
        Key.OemComma => 0xBC,
        Key.OemMinus => 0xBD,
        Key.OemPeriod => 0xBE,
        Key.OemQuestion => 0xBF,
        Key.OemTilde => 0xC0,
        Key.OemOpenBrackets => 0xDB,
        Key.OemPipe => 0xDC,
        Key.OemCloseBrackets => 0xDD,
        Key.OemQuotes => 0xDE,
        _ => 0
    };

    private static bool IsExtended(Key key)
        => key is Key.Left or Key.Right or Key.Up or Key.Down
            or Key.Insert or Key.Delete or Key.Home or Key.End
            or Key.PageUp or Key.PageDown or Key.NumLock
            or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt;

    public void ShowFullscreen()
    {
        _chromeFullscreen = false;
        ApplyChromeVisibility();
        Topmost = true;
        _cursorIdle.EndSession();
        Cursor = new Cursor(StandardCursorType.Arrow);
        Show();
        FillWorkArea(saveNormalBounds: true);
        Activate();
        FocusPlaybackSurface();
        TryAttachCapture();
    }

    /// <summary>
    /// 把键盘焦点钉到画面区，避免启动/最大化后空格、回车点开 Tab「智能」菜单而非回控。
    /// </summary>
    private void FocusPlaybackSurface()
    {
        try
        {
            ContentHost.Focusable = true;
            ContentHost.Focus();
        }
        catch
        {
            try { Focus(); } catch { /* ignore */ }
        }
    }

    private void SetChromeFullscreen(bool on)
    {
        if (on == _chromeFullscreen) return;
        if (on)
        {
            _preFsWorkAreaFilled = _workAreaFilled;
            if (!_workAreaFilled)
                RememberNormalBounds();
            _preFsBoundsDip = _normalBoundsDip;
            _preFsPosition = _normalPosition;
            _chromeFullscreen = true;
            _workAreaFilled = false;
            ApplyChromeVisibility();
            WindowState = WindowState.FullScreen;
        }
        else
        {
            _chromeFullscreen = false;
            ApplyChromeVisibility();
            WindowState = WindowState.Normal;
            var restoreWork = _preFsWorkAreaFilled;
            var restoreBounds = _preFsBoundsDip;
            var restorePos = _preFsPosition;
            Dispatcher.UIThread.Post(() =>
            {
                if (_chromeFullscreen) return;
                if (restoreWork)
                    FillWorkArea(saveNormalBounds: false);
                else
                    RestoreNormalBounds(restoreBounds, restorePos);
            }, DispatcherPriority.Background);
        }

        Activate();
        FocusPlaybackSurface();
    }

    private void ApplyChromeVisibility()
    {
        TitleBar.IsVisible = !_chromeFullscreen;
        TitleBar.Height = _chromeFullscreen ? 0 : 36;
        FsToolbarLayer.IsVisible = _chromeFullscreen;
        if (_chromeFullscreen)
        {
            FsToolbar.IsVisible = true;
            _fsToolbarExpanded = true;
            FsToolbarExtra.IsVisible = true;
            _cursorIdle.BeginSession();
            Cursor = new Cursor(StandardCursorType.None);
            ToolTip.SetTip(FullscreenBtn, "退出全屏");
            if (TitleFullscreenIcon != null)
                TitleFullscreenIcon.Data = AvaloniaIcon.Parse(IconCodes.FullscreenExit);
            Dispatcher.UIThread.Post(ResetFsToolbarToTopCenter, DispatcherPriority.Loaded);
        }
        else
        {
            _fsToolbarDragging = false;
            FsToolbar.IsVisible = true;
            _cursorIdle.EndSession();
            Cursor = new Cursor(StandardCursorType.Arrow);
            ToolTip.SetTip(FullscreenBtn, "全屏");
            if (TitleFullscreenIcon != null)
                TitleFullscreenIcon.Data = AvaloniaIcon.Parse(IconCodes.Fullscreen);
        }
    }

    private void RememberNormalBounds()
    {
        if (_chromeFullscreen || _workAreaFilled || WindowState != WindowState.Normal) return;
        var w = Bounds.Width > 80 ? Bounds.Width : Width;
        var h = Bounds.Height > 80 ? Bounds.Height : Height;
        if (w < 80 || h < 80) return;
        _normalBoundsDip = new Rect(0, 0, w, h);
        _normalPosition = Position;
    }

    private void FillWorkArea(bool saveNormalBounds)
    {
        try
        {
            if (saveNormalBounds && !_workAreaFilled)
                RememberNormalBounds();

            var savedBounds = _normalBoundsDip;
            var savedPos = _normalPosition;
            _chromeFullscreen = false;
            FsToolbarLayer.IsVisible = false;
            WindowState = WindowState.Normal;
            _workAreaFilled = true; // 先标记，避免 Bounds 变化覆盖还原尺寸
            ApplyWorkAreaBounds();
            _normalBoundsDip = savedBounds.Width > 80 ? savedBounds : _normalBoundsDip;
            _normalPosition = savedPos;
            RefreshMaxIcon();
            Activate();
            FocusPlaybackSurface();
            // 退出全屏后平台可能再改尺寸，空闲时再贴一次
            Dispatcher.UIThread.Post(() =>
            {
                if (_chromeFullscreen || !_workAreaFilled) return;
                ApplyWorkAreaBounds();
                _normalBoundsDip = savedBounds.Width > 80 ? savedBounds : _normalBoundsDip;
                _normalPosition = savedPos;
                FocusPlaybackSurface();
            }, DispatcherPriority.Background);
        }
        catch { /* ignore */ }
    }

    private void ApplyWorkAreaBounds()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return;
        var wa = screen.WorkingArea;
        var scale = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
        // WorkingArea 为物理像素；Width/Height 为 DIP
        Position = new PixelPoint(wa.X, wa.Y);
        Width = Math.Max(MinWidth, wa.Width / scale);
        Height = Math.Max(MinHeight, wa.Height / scale);
    }

    private void RestoreNormalBounds(Rect bounds, PixelPoint pos)
    {
        try
        {
            _workAreaFilled = false;
            WindowState = WindowState.Normal;
            Width = Math.Max(MinWidth, bounds.Width > 80 ? bounds.Width : 1100);
            Height = Math.Max(MinHeight, bounds.Height > 80 ? bounds.Height : 720);
            Position = pos;
            _normalBoundsDip = new Rect(0, 0, Width, Height);
            _normalPosition = Position;
            RefreshMaxIcon();
            Activate();
            FocusPlaybackSurface();
        }
        catch { /* ignore */ }
    }

    private void RefreshMaxIcon()
    {
        if (MaxBtnIcon != null)
            MaxBtnIcon.Data = AvaloniaIcon.Parse(_workAreaFilled ? IconCodes.WindowRestore : IconCodes.WindowMaximize);
        ToolTip.SetTip(MaxBtn, _workAreaFilled ? "还原" : "最大化");
    }

    private void ResetFsToolbarToTopCenter()
    {
        if (!_chromeFullscreen || FsToolbarLayer.Bounds.Width <= 0) return;
        FsToolbar.Measure(Size.Infinity);
        var tw = FsToolbar.DesiredSize.Width > 0 ? FsToolbar.DesiredSize.Width : 90;
        var x = Math.Max(8, (FsToolbarLayer.Bounds.Width - tw) / 2);
        Canvas.SetLeft(FsToolbar, x);
        Canvas.SetTop(FsToolbar, 10);
        FsToolbar.IsVisible = true;
    }

    private void FsToolbar_PointerEntered(object? sender, PointerEventArgs e)
    {
        _cursorIdle.NotifyLocalMouseMoved();
        Cursor = new Cursor(StandardCursorType.Arrow);
        if (_chromeFullscreen)
            FsToolbar.IsVisible = true;
    }

    private void FsToolbar_PointerExited(object? sender, PointerEventArgs e)
    {
        if (_chromeFullscreen && !_fsToolbarDragging && !_cursorIdle.ShowLocalCursor)
            Cursor = new Cursor(StandardCursorType.None);
    }

    private void FsToolbar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(FsToolbarLayer).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v)
        {
            for (Visual? cur = v; cur != null; cur = cur.GetVisualParent())
            {
                if (cur is Button btn && !ReferenceEquals(btn, FsGripBtn))
                    return;
            }
        }

        _fsToolbarDragging = true;
        _fsToolbarMoved = false;
        _fsDragStart = e.GetPosition(FsToolbarLayer);
        _fsToolbarOrigin = new Point(
            double.IsNaN(Canvas.GetLeft(FsToolbar)) ? 0 : Canvas.GetLeft(FsToolbar),
            double.IsNaN(Canvas.GetTop(FsToolbar)) ? 0 : Canvas.GetTop(FsToolbar));
        e.Pointer.Capture(FsToolbar);
        e.Handled = true;
    }

    private void FsToolbar_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_fsToolbarDragging) return;
        var p = e.GetPosition(FsToolbarLayer);
        var dx = p.X - _fsDragStart.X;
        var dy = p.Y - _fsDragStart.Y;
        if (!_fsToolbarMoved && dx * dx + dy * dy < 16) return;
        _fsToolbarMoved = true;
        PlaceFsToolbar(_fsToolbarOrigin.X + dx, _fsToolbarOrigin.Y + dy);
        _cursorIdle.NotifyLocalMouseMoved();
        e.Handled = true;
    }

    private void FsToolbar_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_fsToolbarDragging) return;
        e.Pointer.Capture(null);
        var wasDrag = _fsToolbarMoved;
        _fsToolbarDragging = false;
        _fsToolbarMoved = false;
        if (!wasDrag)
            ToggleFsToolbarExpanded();
        e.Handled = true;
    }

    private void FsToolbarLayer_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_fsToolbarDragging)
            FsToolbar_PointerMoved(FsToolbar, e);
    }

    private void FsToolbarLayer_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_fsToolbarDragging)
            FsToolbar_PointerReleased(FsToolbar, e);
    }

    private void ToggleFsToolbarExpanded()
    {
        _fsToolbarExpanded = !_fsToolbarExpanded;
        FsToolbarExtra.IsVisible = _fsToolbarExpanded;
        PlaceFsToolbar(Canvas.GetLeft(FsToolbar), Canvas.GetTop(FsToolbar));
    }

    private void PlaceFsToolbar(double x, double y)
    {
        FsToolbar.Measure(Size.Infinity);
        var tw = Math.Max(28, FsToolbar.Bounds.Width > 0 ? FsToolbar.Bounds.Width : FsToolbar.DesiredSize.Width);
        var th = Math.Max(28, FsToolbar.Bounds.Height > 0 ? FsToolbar.Bounds.Height : FsToolbar.DesiredSize.Height);
        var maxX = Math.Max(0, FsToolbarLayer.Bounds.Width - tw);
        var maxY = Math.Max(0, FsToolbarLayer.Bounds.Height - th);
        Canvas.SetLeft(FsToolbar, Math.Clamp(x, 0, maxX));
        Canvas.SetTop(FsToolbar, Math.Clamp(y, 0, maxY));
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        // 全屏标题已隐藏：禁止拖窗
        if (_chromeFullscreen) return;
        // Tab / 按钮上不拖窗
        if (e.Source is Visual v)
        {
            for (Visual? cur = v; cur != null; cur = cur.GetVisualParent())
            {
                if (cur is Border { Tag: string }) return;
                if (cur is Button) return;
            }
        }

        if (e.ClickCount == 2)
        {
            Maximize_Click(sender, e);
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            if (_workAreaFilled)
            {
                _workAreaFilled = false;
                Width = Math.Max(MinWidth, _normalBoundsDip.Width > 80 ? _normalBoundsDip.Width : Width * 0.7);
                Height = Math.Max(MinHeight, _normalBoundsDip.Height > 80 ? _normalBoundsDip.Height : Height * 0.7);
                RefreshMaxIcon();
            }

            try { BeginMoveDrag(e); } catch { /* ignore */ }
        }
    }

    private void ContentHost_PointerMoved(object? sender, PointerEventArgs e)
        => _cursorIdle.NotifyLocalMouseMoved();

    private void Fullscreen_Click(object? sender, RoutedEventArgs e)
        => SetChromeFullscreen(!_chromeFullscreen);

    private void Minimize_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e)
    {
        if (_chromeFullscreen)
        {
            SetChromeFullscreen(false);
            FocusPlaybackSurface();
            return;
        }

        if (_workAreaFilled)
            RestoreNormalBounds(_normalBoundsDip, _normalPosition);
        else
            FillWorkArea(saveNormalBounds: true);
        FocusPlaybackSurface();
    }

    public static Bitmap? DecodeJpeg(byte[] jpeg)
    {
        try
        {
            using var ms = new MemoryStream(jpeg);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    public static WriteableBitmap? CreateBgraBitmap(byte[] bgra, int width, int height, int stride)
    {
        if (bgra.Length == 0 || width <= 0 || height <= 0 || stride < width * 4)
            return null;
        try
        {
            var bmp = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
            using var locked = bmp.Lock();
            var dstStride = locked.RowBytes;
            var row = Math.Min(stride, dstStride);
            for (var y = 0; y < height; y++)
                System.Runtime.InteropServices.Marshal.Copy(
                    bgra, y * stride, locked.Address + y * dstStride, Math.Min(row, width * 4));
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void Present(string peer, Bitmap bmp, long capturedUnixMs = 0)
    {
        peer = peer.Trim();
        EnsureTab(peer);
        var tab = FindTab(peer);
        if (tab == null)
        {
            bmp.Dispose();
            return;
        }

        tab.ContentW = bmp.PixelSize.Width;
        tab.ContentH = bmp.PixelSize.Height;
        var old = tab.FrameBitmap;
        tab.FrameBitmap = bmp;
        try { old?.Dispose(); } catch { /* ignore */ }
        UpdateLatencyForTab(tab, capturedUnixMs);

        if (!string.Equals(_activePeer, peer, StringComparison.OrdinalIgnoreCase))
            return;

        FrameImage.Source = tab.FrameBitmap;
        if (WaitingText.IsVisible)
            WaitingText.IsVisible = false;
    }

    public void Present(Bitmap bmp, long capturedUnixMs = 0)
    {
        var peer = _activePeer ?? _session?.Peer?.Trim();
        if (string.IsNullOrWhiteSpace(peer))
        {
            bmp.Dispose();
            return;
        }

        Present(peer, bmp, capturedUnixMs);
    }

    private void UpdateLatencyForTab(SinkTabState tab, long capturedUnixMs)
    {
        var sample = ProjectionLatency.ComputeMs(capturedUnixMs, ref tab.LatencySkewBaseline);
        if (sample == null)
        {
            if (tab.LatencyEma <= 0)
            {
                ApplyLatencyTipForTab(tab, Loc.T("Proj.LatencyTipWait"));
                DrawSignalOn(tab.SignalCanvas, ref tab.LastSignal, new ProjectionLatency.Signal(0, 0));
            }
            return;
        }

        var ms = ProjectionLatency.Smooth(sample, ref tab.LatencyEma);
        ApplyLatencyTipForTab(tab, string.Format(Loc.T("Proj.LatencyTip"), ms));
        DrawSignalOn(tab.SignalCanvas, ref tab.LastSignal, ProjectionLatency.ToSignal(ms));
    }

    private void ApplyLatencyTipForTab(SinkTabState tab, string tip)
    {
        tab.LatencyTip = tip;
        // 悬停提示由状态面板承担，Tab 不再挂「延迟 xx ms」气泡（收帧高频调用，非空才清）
        if (ToolTip.GetTip(tab.TabBorder) != null) ToolTip.SetTip(tab.TabBorder, null);
        if (string.Equals(tab.Peer, _activePeer, StringComparison.OrdinalIgnoreCase))
            ApplyActiveLatencyTip();
    }

    private void ApplyActiveLatencyTip()
    {
        // 全屏手柄同样不再挂延迟气泡
        if (FsGripBtn != null)
            ToolTip.SetTip(FsGripBtn, null);
    }

    private void AttachStatusTriggers(Control hit, string peer)
    {
        hit.PointerEntered += (_, _) =>
        {
            if (_statusOpen && string.Equals(_statusPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                _statusHideTimer.Stop();
                return;
            }

            ShowStatusPanel(peer);
        };
        hit.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            ShowStatusPanel(peer, expand: true);
        };
    }

    private void ShowStatusPanel(string peer, bool expand = false)
    {
        var tab = FindTab(peer);
        if (tab == null) return;
        _statusPeer = tab.Peer;
        if (expand) _statusExpanded = true;
        _statusOpen = true;
        _statusHideTimer.Stop();
        TabStatusLayer.IsVisible = true;
        TabStatusPanel.IsVisible = true;
        ApplyStatusExpanded();
        RefreshStatusPanel();
        _statusRefreshTimer.Start();
    }

    private void HideStatusPanel()
    {
        if (!_statusOpen) return;
        _statusOpen = false;
        _statusRefreshTimer.Stop();
        _statusHideTimer.Stop();
        TabStatusLayer.IsVisible = false;
        TabStatusPanel.IsVisible = false;
        _statusSpeedSamples.Clear();
    }

    private void ApplyStatusExpanded()
    {
        TabStatusBody.IsVisible = _statusExpanded;
        TabStatusToggle.Content = _statusExpanded ? Loc.T("Proj.Link.Collapse") : Loc.T("Proj.Link.Expand");
        PositionStatusPanel();
    }

    private void PositionStatusPanel()
    {
        var tab = _statusPeer == null ? null : FindTab(_statusPeer);
        if (tab == null)
        {
            HideStatusPanel();
            return;
        }

        var origin = tab.SignalCanvas.TranslatePoint(new Point(0, 0), this) ?? new Point(0, 0);
        TabStatusPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var panelW = TabStatusPanel.Width;
        var panelH = TabStatusPanel.DesiredSize.Height > 0
            ? TabStatusPanel.DesiredSize.Height
            : TabStatusPanel.Bounds.Height;
        var winW = Bounds.Width > 0 ? Bounds.Width : 900;
        var winH = Bounds.Height > 0 ? Bounds.Height : 600;

        var left = Math.Clamp(origin.X - 44, 8, Math.Max(8, winW - panelW - 10));
        var top = 34.0;
        if (winH > 240 && top + panelH > winH - 8)
            top = Math.Max(34, winH - panelH - 8);

        Canvas.SetLeft(TabStatusPanel, left);
        Canvas.SetTop(TabStatusPanel, top);
    }

    private void RefreshStatusPanel()
    {
        var tab = _statusPeer == null ? null : FindTab(_statusPeer);
        if (tab == null)
        {
            HideStatusPanel();
            return;
        }

        ProjectionSinkStats? stats = null;
        if (_session != null && _session.TryGetSinkStats(tab.Peer, out var snapshot))
            stats = snapshot;

        var latency = tab.LatencyEma > 0 ? (int)Math.Round(tab.LatencyEma) : (int?)null;
        var quality = ProjectionSinkStats.Quality(latency);
        TabStatusQuality.Text = quality.Text;
        TabStatusQuality.Foreground = quality.Tier switch
        {
            1 => SignalGreen,
            2 => SignalYellow,
            3 => SignalYellow,
            4 => SignalRed,
            _ => SignalMuted
        };

        TabStatusChannel.Text = stats != null
            ? ProjectionLinkText.Channel(Environment.MachineName, stats)
            : $"{Environment.MachineName} → {tab.Peer}";
        TabStatusSpeed.Text = stats != null ? ProjectionLinkText.Speed(stats.Kbps) : "—";
        TabStatusLatency.Text = latency is int ms ? $"{ms} ms" : "—";
        TabStatusFps.Text = stats != null ? ProjectionLinkText.Fps(stats.Fps, stats.TargetFps) : "—";
        TabStatusFrame.Text = stats is { Width: > 0 }
            ? $"{stats.Width}x{stats.Height} · {(string.IsNullOrWhiteSpace(stats.CodecName) ? "—" : stats.CodecName)}"
            : "—";
        TabStatusRoute.Text = stats == null
            ? "—"
            : stats.IsRelay
                ? $"{Loc.T("Proj.Link.Relay")} · {stats.Peer}"
                : Loc.T("Proj.Link.Direct");
        TabStatusCpu.Text =
            $"{ProjectionLinkText.Percent(FlyScreen.Services.Diagnostics.SystemLoad.CpuPercent())} / {ProjectionLinkText.Percent(stats?.RemoteCpuPercent ?? -1)}";
        TabStatusMem.Text =
            $"{ProjectionLinkText.Percent(FlyScreen.Services.Diagnostics.SystemLoad.MemoryPercent())} / {ProjectionLinkText.Percent(stats?.RemoteMemPercent ?? -1)}";
        TabStatusGpu.Text =
            $"{ProjectionLinkText.Percent(FlyScreen.Services.Diagnostics.SystemLoad.GpuPercent())} / {ProjectionLinkText.Percent(stats?.RemoteGpuPercent ?? -1)}";

        UpdateStatusSpark(stats?.Kbps ?? 0);
        PositionStatusPanel();
    }

    private void UpdateStatusSpark(double kbps)
    {
        _statusSpeedSamples.Add(kbps <= 0 ? 0 : kbps);
        const int keep = 40;
        if (_statusSpeedSamples.Count > keep)
            _statusSpeedSamples.RemoveRange(0, _statusSpeedSamples.Count - keep);

        var w = Math.Max(120, TabStatusSparkHost.Bounds.Width);
        var h = Math.Max(20, TabStatusSparkHost.Bounds.Height) - 4;
        var max = Math.Max(2_000, _statusSpeedSamples.Count == 0 ? 2_000 : _statusSpeedSamples.Max());
        var points = new List<Point>(_statusSpeedSamples.Count);
        var step = _statusSpeedSamples.Count > 1 ? w / (_statusSpeedSamples.Count - 1) : w;
        for (var i = 0; i < _statusSpeedSamples.Count; i++)
        {
            var y = h - (_statusSpeedSamples[i] / max) * (h - 2);
            points.Add(new Point(i * step, Math.Clamp(y, 0, h)));
        }

        TabStatusSpark.Points = points;
    }

    /// <summary>点击面板以外任何位置即隐藏（不吞点击）。</summary>
    private void OnStatusWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_statusOpen) return;
        var p = e.GetPosition(TabStatusPanel);
        if (p.X >= 0 && p.Y >= 0 && p.X <= TabStatusPanel.Bounds.Width && p.Y <= TabStatusPanel.Bounds.Height)
            return;
        HideStatusPanel();
    }

    private void TabStatusPanel_PointerEntered(object? sender, PointerEventArgs e) => _statusHideTimer.Stop();

    private void TabStatusPanel_PointerExited(object? sender, PointerEventArgs e)
    {
        if (!_statusOpen) return;
        _statusHideTimer.Stop();
        _statusHideTimer.Start();
    }

    private void TabStatusToggle_Click(object? sender, RoutedEventArgs e)
    {
        _statusExpanded = !_statusExpanded;
        ApplyStatusExpanded();
        RefreshStatusPanel();
    }

    private void TabStatusCopy_Click(object? sender, RoutedEventArgs e)
    {
        var tab = _statusPeer == null ? null : FindTab(_statusPeer);
        ProjectionSinkStats? stats = null;
        if (tab != null && _session != null && _session.TryGetSinkStats(tab.Peer, out var snapshot))
            stats = snapshot;
        var latency = tab != null && tab.LatencyEma > 0 ? (int)Math.Round(tab.LatencyEma) : (int?)null;
        try
        {
            var text = ProjectionLinkText.CopyBlock(Environment.MachineName, stats, latency);
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null) _ = clipboard.SetTextAsync(text);
            TabStatusCopyBtn.Content = Loc.T("Proj.Link.Copied");
        }
        catch
        {
            /* 剪贴板被占用时静默 */
        }
    }

    private void TabStatusLog_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dir = FlyScreen.Services.FlyScreenDataPaths.LogsDirectory;
            System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch
        {
            /* ignore */
        }
    }

    private static void DrawSignalOn(Canvas canvas, ref ProjectionLatency.Signal last, ProjectionLatency.Signal signal)
    {
        if (last.Equals(signal) && canvas.Children.Count > 0)
            return;
        last = signal;
        canvas.Children.Clear();
        var brush = signal.Tier switch
        {
            1 => SignalGreen,
            2 => SignalYellow,
            3 => SignalRed,
            _ => SignalMuted
        };
        var active = Math.Clamp(signal.Bars, 0, 4);
        double[] heights = [3, 5.5, 8, 11];
        for (var i = 0; i < 4; i++)
        {
            var on = i < active;
            var bar = new Rectangle
            {
                Width = 2.2,
                Height = heights[i],
                Fill = on ? brush : SignalMuted,
                RadiusX = 0.6,
                RadiusY = 0.6,
                Opacity = on ? 1 : 0.35
            };
            Canvas.SetLeft(bar, i * 3.5);
            Canvas.SetBottom(bar, 0);
            canvas.Children.Add(bar);
        }
    }

    public void CloseFromSession()
    {
        _closingFromSession = true;
        DetachCapture();
        try
        {
            Topmost = false;
            WindowState = WindowState.Normal;
            Hide();
            Close();
        }
        catch { /* ignore */ }
    }

    private void DisposeAllTabBitmaps()
    {
        try
        {
            FrameImage.Source = null;
            foreach (var t in _tabs)
            {
                try { t.FrameBitmap?.Dispose(); } catch { /* ignore */ }
                t.FrameBitmap = null;
            }
        }
        catch { /* ignore */ }
    }
}

