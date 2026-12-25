#if ANDROID
using FlyScreen.AppMaui.Services;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Models;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// Android 键鼠接收：
/// 1) 悬浮小窗画指针（其他应用上层可见）
/// 2) 未加窗成功前绝不关掉无障碍/应用内箭头（避免「能点但看不见」）
/// 3) 电脑主动穿入时解除触控板屏蔽
/// 4) 手机→电脑复制投影（MediaProjection Host）
/// 5) 电脑→手机全屏收流（JPEG Sink）
/// 6) 投影远程控制：接收从机播放器 ScreenExtendInput 并注入本机
/// </summary>
public sealed class AndroidMauiPlatformServices : IMauiPlatformServices
{
    private readonly AppSettings _settings;
    private readonly FileTransferService _transfers;
    private readonly MauiClipboardApplySink _clipSink = new();
    private readonly AndroidScreenExtendHostController _screenExtendHost;
    private readonly AndroidScreenExtendSinkController _screenExtendSink;
    private CancellationTokenSource? _clipCts;
    /// <summary>剪贴板变化信号：事件驱动 + 低频兜底，替代原来 1.2s 两次主线程读剪贴板。</summary>
    private readonly SemaphoreSlim _clipSignal = new(0, 1);
    private global::Android.Content.ClipboardManager? _clipboardManager;
    private ClipChangedListener? _clipListener;
    private volatile bool _appForeground = true;
    private string? _lastInlineKey;
    private string? _lastFilesKey;
    private bool _receiving;
    private bool _screenExtendReverse;
    private bool _promptedOverlay;
    private bool _promptedTouchInjection;
    private bool _remotePointerSuppressed;
    private bool _touchpadWantsSuppress;
    private string? _lastOverlayWarn;
    private long _lastOverlayWarnTicks;
    private bool? _a11yDrawCursor;
    private EdgeFileDragService? _edgeDrag;

    public AndroidMauiPlatformServices(
        AppSettings settings,
        FileTransferService transfers,
        ScreenExtendService screenExtend)
    {
        _settings = settings;
        _transfers = transfers;
        _screenExtendHost = new AndroidScreenExtendHostController(
            screenExtend,
            ArmScreenExtendReverse,
            DisarmScreenExtendReverse,
            ApplyScreenExtendReverseInput);
        _screenExtendSink = new AndroidScreenExtendSinkController(screenExtend);
        // 用户程序运行：WakeLock；可选「通知注入」前台通知（无子程序则不占通知）
        ProgramService.Instance.Runner.RunningCountChanged += count =>
            AndroidProgramWakeLock.SetProgramsRunning(count);
    }

    /// <summary>弹出录屏授权并启动采集；须在 StartHostAsync 之前调用。</summary>
    public Task<(bool Ok, string? Error)> PrepareScreenExtendCaptureAsync(CancellationToken ct = default)
        => _screenExtendHost.PrepareCaptureAsync(ct);

    public IClipboardApplySink ClipboardSink => _clipSink;
    public bool SupportsDesktopInput => false;
    public bool SupportsTray => false;
    public bool SupportsAutoStart => false;
    public bool IsFocusOnLocalMachine => !_receiving;
    public bool AcceptsRemoteInput => _receiving && !_remotePointerSuppressed;

    public event Action<string?>? ControlTargetChanged;

    public void AttachEdgeFileDrag(EdgeFileDragService drag)
    {
        if (_edgeDrag != null)
            _edgeDrag.CueChanged -= OnEdgeDragCue;
        _edgeDrag = drag;
        drag.CueChanged += OnEdgeDragCue;
    }

    private static void OnEdgeDragCue(EdgeDragCue? cue)
    {
        if (cue == null || cue.Count <= 0)
        {
            FlyScreenCursorOverlay.SetDragHint(null);
            return;
        }

        var names = string.Join("、", cue.Names.Where(n => !string.IsNullOrWhiteSpace(n)).Take(3));
        var text = cue.Count > 1 ? $"松开复制 {cue.Count} 项到收件箱" : "松开复制 1 项到收件箱";
        if (names.Length > 0)
            text += "\n" + names;
        FlyScreenCursorOverlay.SetDragHint(text);
    }

    public void SetRemotePointerSuppressed(bool suppressed)
    {
        _touchpadWantsSuppress = suppressed;
        ApplySuppressState();
    }

    /// <summary>Activity OnPause：退后台时允许电脑控制本机并显示指针。</summary>
    public void NotifyAppBackgrounded()
    {
        _appForeground = false;
        if (!_remotePointerSuppressed) return;
        _remotePointerSuppressed = false;
        AppLog.Info("已退到后台：允许电脑键鼠穿入并显示指针");
    }

    /// <summary>Activity OnResume：若仍在触控板页，恢复屏蔽。</summary>
    public void NotifyAppForegrounded()
    {
        _appForeground = true;
        FlyScreenCursorOverlay.InvalidateCanDrawCache();
        ApplySuppressState();
        // 回到前台＝网络环境可能已变化：解除「暂停自动拨号」，让未连对端重新尝试一次
        try { MauiAppHost.EnsureCreated().Connections.ResumeAllOutboundRetries(); }
        catch { /* ignore */ }
        // 前台才有剪贴板读取权限（Android 10+ 后台读不到），补一次采样
        try { _clipSignal.Release(); } catch (SemaphoreFullException) { /* already signaled */ }
    }

    private void ApplySuppressState()
    {
        // 投影回控期间：从机播放器键鼠优先，不因触控板页屏蔽
        if (_screenExtendReverse)
        {
            if (_remotePointerSuppressed)
                _remotePointerSuppressed = false;
            return;
        }

        // 触控板页优先：屏蔽电脑键鼠，避免双指针；离开触控板后再允许穿入
        var want = _touchpadWantsSuppress;
        if (_remotePointerSuppressed == want) return;
        _remotePointerSuppressed = want;
        if (want && _receiving)
        {
            EndRemoteCursor();
            ControlTargetChanged?.Invoke(null);
            AppLog.Info("触控板已启用：已断开电脑键鼠控制");
        }
    }

    /// <summary>投影 Host 开启远程控制：准备无障碍会话与指针，供从机播放器回控。</summary>
    private void ArmScreenExtendReverse()
    {
        if (_screenExtendReverse && _receiving) return;
        _screenExtendReverse = true;
        _remotePointerSuppressed = false;
        // 不走触控板门闩：回控来自对端全屏播放器，与穿边 EasyMouse 无关
        BeginReceivingRemoteControlCore(0.5, 0.5);
        AppLog.Info("投影远程控制：已就绪，等待从机播放器键鼠");
    }

    private void DisarmScreenExtendReverse()
    {
        if (!_screenExtendReverse) return;
        _screenExtendReverse = false;
        if (_receiving)
            EndRemoteCursor();
        ApplySuppressState();
        AppLog.Info("投影远程控制：已结束");
    }

    private void ApplyScreenExtendReverseInput(ScreenExtendInputPayload input)
    {
        if (!_screenExtendReverse || !_receiving)
            ArmScreenExtendReverse();
        if (!_receiving) return;

        _remotePointerSuppressed = false;
        // 去黑边时播放器坐标相对裁切画面，需映射回手机全屏
        FlyScreenMediaProjectionService.MapReverseInputToScreen(input.Nx, input.Ny, out var nx, out var ny);
        switch (input.Kind)
        {
            case ScreenExtendInputPayload.KindMove:
                InjectMouseMoveAbsolute(nx, ny);
                break;
            case ScreenExtendInputPayload.KindButton:
                InjectMouseMoveAbsolute(nx, ny);
                InjectMouseButton(input.Button, input.Down);
                break;
            case ScreenExtendInputPayload.KindWheel:
                InjectMouseMoveAbsolute(nx, ny);
                InjectMouseWheel(input.Delta, input.Horizontal);
                break;
            case ScreenExtendInputPayload.KindKey:
                if (!string.IsNullOrEmpty(input.Text))
                    InjectText(input.Text);
                else
                    InjectKey(input.VirtualKey, input.Down, input.Extended);
                break;
        }
    }

    public void StartDesktopInput() { }
    public void StopDesktopInput() { }
    public void SetEasyMouse(bool enabled) { }

    public void InjectMouseMoveAbsolute(double nx, double ny)
    {
        if (_remotePointerSuppressed || !_receiving) return;

        // 无障碍只更新点击坐标，不画（画交给系统悬浮窗）
        if (FlyScreenInputAccessibilityService.IsConnected)
            FlyScreenInputAccessibilityService.Instance?.MoveAbsolute(nx, ny);

        UpdateCursorVisual(nx, ny, relative: false, 0, 0);
    }

    public void InjectMouseMoveRelative(int dx, int dy)
    {
        if (_remotePointerSuppressed || !_receiving) return;

        if (FlyScreenInputAccessibilityService.IsConnected)
            FlyScreenInputAccessibilityService.Instance?.MoveRelative(dx, dy);

        UpdateCursorVisual(0, 0, relative: true, dx, dy);
    }

    public void InjectMouseButton(int button, bool down)
    {
        if (_remotePointerSuppressed || !_receiving) return;
        // 组字浮层可见时：点空白取消词条（点在候选条上则保留，供选词）
        if (down)
            RemoteCompositionOverlay.DismissIfPointerOutside();
        InjectTouch(() => FlyScreenInputAccessibilityService.Instance?.Click(button, down));
    }

    public void InjectMouseWheel(int delta, bool horizontal)
    {
        if (_remotePointerSuppressed || !_receiving) return;
        InjectTouch(() => FlyScreenInputAccessibilityService.Instance?.Wheel(delta, horizontal));
    }

    private bool _shiftKey;
    private bool _capsKey;

    public void InjectKey(ushort vk, bool down, bool extended)
    {
        if (_remotePointerSuppressed || !_receiving) return;
        SoftKeyboardGuard.Hide();

        // 无障碍已开：完整 IME + 手势路径（跨屏字母由电脑组字，此处多为功能键）
        if (FlyScreenInputAccessibilityService.IsConnected)
        {
            FlyScreenInputAccessibilityService.Instance?.Key(vk, down);
            return;
        }

        // 无障碍未开：程序编辑器仍可直写 Monaco
        TrackModifierKeys(vk, down);
        if (RemoteTextInputHub.HasSink
            && RemoteTextInputHub.TryHandleRemoteKey(vk, down, _shiftKey, _capsKey, ctrl: false))
            return;

        PromptTouchInjectionOnce();
    }

    public void InjectText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        SoftKeyboardGuard.Hide();

        // 编辑器 sink 优先：不依赖被控态，避免 TextInput 被 _receiving 门闩丢掉
        if (RemoteTextInputHub.TryAcceptText(text))
            return;

        if (_remotePointerSuppressed || !_receiving) return;

        if (FlyScreenInputAccessibilityService.IsConnected)
        {
            FlyScreenInputAccessibilityService.Instance?.InsertCommittedText(text);
            return;
        }

        PromptTouchInjectionOnce();
    }

    private void TrackModifierKeys(ushort vk, bool down)
    {
        switch (vk)
        {
            case 0x10 or 0xA0 or 0xA1:
                _shiftKey = down;
                break;
            case 0x14:
                if (down) _capsKey = !_capsKey;
                break;
        }
    }

    public void BeginReceivingRemoteControl(double entryX, double entryY)
    {
        // 触控板正在控制电脑时，拒绝被电脑反控（投影回控走 ArmScreenExtendReverse）
        if (_touchpadWantsSuppress && !_screenExtendReverse)
        {
            AppLog.Info("触控板模式：忽略电脑键鼠穿入");
            return;
        }

        BeginReceivingRemoteControlCore(entryX, entryY);
    }

    private void BeginReceivingRemoteControlCore(double entryX, double entryY)
    {
        _remotePointerSuppressed = false;
        _receiving = true;
        _a11yDrawCursor = null;
        FlyScreenCursorOverlay.InvalidateCanDrawCache();

        // 禁止应用内 DecorView 箭头——它只活在玄鸟窗口里，退后台必消失
        VirtualCursorOverlay.Hide();

        var canOverlay = FlyScreenCursorOverlay.CanDraw();
        if (FlyScreenInputAccessibilityService.IsReady)
        {
            // 有悬浮窗权限时不画无障碍箭头，避免双指针乱跳
            SetA11yDrawCursor(!canOverlay);
            FlyScreenInputAccessibilityService.Instance!.BeginSession(entryX, entryY);
        }
        else
            PromptTouchInjectionOnce();

        if (canOverlay)
            FlyScreenCursorOverlay.ShowAt(entryX, entryY);
        else
            PromptOverlayOnce();

        UpdateCursorVisual(entryX, entryY, relative: false, 0, 0);
        // 跨屏打字由电脑后台组字，手机只显示候选条，禁止本机软键盘
        SoftKeyboardGuard.SuppressWhileReceiving = true;
        SoftKeyboardGuard.Hide();

        ControlTargetChanged?.Invoke(null);
        AppLog.Info($"开始接收电脑键鼠 @ ({entryX:0.##},{entryY:0.##}) overlay={FlyScreenCursorOverlay.CanDraw()} showing={FlyScreenCursorOverlay.IsShowing} a11y={FlyScreenInputAccessibilityService.IsConnected}");
    }

    public void OnCursorOwnerChanged(string ownerMachine)
    {
        if (_screenExtendReverse) return; // 投影回控不走穿边 CursorOwner
        if (string.IsNullOrWhiteSpace(ownerMachine)) return;
        var local = string.Equals(ownerMachine, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ownerMachine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        if (local) return;
        if (_receiving)
            EndRemoteCursor();
    }

    public void RestoreCursorWhenLeavingCluster()
    {
        if (_screenExtendReverse) return;
        if (!_receiving) return;
        EndRemoteCursor();
        ControlTargetChanged?.Invoke(null);
    }

    public void StartClipboardMonitor()
    {
        _clipCts = new CancellationTokenSource();
        // 事件驱动：系统剪贴板一变就处理，不再靠 1.2s 轮询（轮询每次都要在主线程往返两次，
        // 还会在后台白读——Android 10+ 后台根本读不到剪贴板，纯属烧 CPU 与 JNI 引用）
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (_clipboardManager == null)
                _clipboardManager = ctx?.GetSystemService(global::Android.Content.Context.ClipboardService)
                    as global::Android.Content.ClipboardManager;
            if (_clipboardManager != null && _clipListener == null)
            {
                _clipListener = new ClipChangedListener(OnClipboardChanged);
                _clipboardManager.AddPrimaryClipChangedListener(_clipListener);
            }
        }
        catch { /* 无剪贴板服务时退回轮询兜底 */ }

        _ = LoopAsync(_clipCts.Token);
    }

    public void StopClipboardMonitor()
    {
        try { _clipCts?.Cancel(); } catch { /* ignore */ }
        _clipCts?.Dispose();
        _clipCts = null;
        try
        {
            if (_clipboardManager != null && _clipListener != null)
                _clipboardManager.RemovePrimaryClipChangedListener(_clipListener);
        }
        catch { /* ignore */ }
        _clipListener?.Dispose();
        _clipListener = null;
        _clipboardManager = null;
    }

    private void OnClipboardChanged()
    {
        // 可能来自 binder 线程：只发信号，真正的读取仍在后台循环里做
        if (!_settings.ShareClipboard) return;
        try
        {
            if (_clipSignal.CurrentCount == 0) _clipSignal.Release();
        }
        catch (SemaphoreFullException) { /* already signaled */ }
        catch { /* ignore */ }
    }

    private sealed class ClipChangedListener : Java.Lang.Object,
        global::Android.Content.ClipboardManager.IOnPrimaryClipChangedListener
    {
        private readonly Action _onChanged;
        public ClipChangedListener(Action onChanged) => _onChanged = onChanged;
        public void OnPrimaryClipChanged() => _onChanged();
    }

    /// <summary>是否有已认证链路（没有对端时读剪贴板毫无意义，纯浪费）。</summary>
    private static bool HasAuthenticatedPeer()
    {
        try { return MauiAppHost.EnsureCreated().Connections.AnyControlAlive; }
        catch { return false; }
    }

    public void ArmRemoteClipboardForPaste()
    {
        if (!_settings.ShareClipboard) return;
        PrefetchRemoteInline();
        // 文件：与 Win 对齐，宣告时不拉取；由「接收剪贴板文件」显式拉取
    }

    public void PrefetchRemoteInline()
    {
        if (!_settings.ShareClipboard) return;
        if (_transfers.HasRemotePendingInline)
            _ = ArmInlineAsync();
    }


    public bool GetAutoStartEnabled() => false;
    public bool SetAutoStartEnabled(bool enabled) => !enabled;

    public void EnsureTray(
        Action showMain,
        Action? reconnect = null,
        Action? project = null,
        Action? about = null,
        Action? exit = null,
        Func<FlyScreen.Helpers.ProjectionUiPhase>? projectPhase = null,
        Func<IReadOnlyList<(string Label, Action Action, byte[]? IconPng)>>? toolShortcuts = null) { }

    public void HideToBackground(
        Action showMain,
        Action? reconnect = null,
        Action? project = null,
        Action? about = null,
        Action? exit = null,
        Func<FlyScreen.Helpers.ProjectionUiPhase>? projectPhase = null,
        Func<IReadOnlyList<(string Label, Action Action, byte[]? IconPng)>>? toolShortcuts = null)
    {
        var activity = Platform.CurrentActivity;
        activity?.MoveTaskToBack(true);
    }

    public void DisposeTray() { }

    public Task<(bool Ok, string? InfoOrError)> EnsureScreenExtendHostDisplayAsync(
        LayoutEdgeSide layoutSide = LayoutEdgeSide.Unknown)
        // 手机仅复制，无虚拟副屏；采集在 PrepareScreenExtendCaptureAsync
        => Task.FromResult<(bool, string?)>((true, "手机复制投影"));

    public Task ReleaseScreenExtendHostDisplayAsync()
        => _screenExtendHost.ReleaseAsync();

    public void SetScreenExtendProjectionMode(DisplayProjectionMode mode) { }

    public void SetScreenExtendDisplayChoice(ProjectionDisplayChoice? choice)
        => _screenExtendHost.SetDisplayChoice(choice);

    /// <summary>
    /// 指针只走系统层：悬浮窗 或 无障碍 Overlay。
    /// 绝不走 VirtualCursorOverlay（DecorView），否则退后台/多任务预览里像「画在玄鸟里面」。
    /// 热路径：不每帧 Hide / 不每帧查权限 / 不每帧 SetDrawCursor。
    /// </summary>
    private void UpdateCursorVisual(double nx, double ny, bool relative, int dx, int dy)
    {
        if (FlyScreenCursorOverlay.CanDraw())
        {
            if (!FlyScreenCursorOverlay.IsShowing)
                FlyScreenCursorOverlay.ShowAt(relative ? 0.5 : nx, relative ? 0.5 : ny);

            if (relative)
                FlyScreenCursorOverlay.MoveRelative(dx, dy);
            else
                FlyScreenCursorOverlay.MoveAbsolute(nx, ny);

            if (FlyScreenCursorOverlay.IsShowing)
            {
                SetA11yDrawCursor(false);
                return;
            }

            // 悬浮窗尚未加上：短暂用无障碍层顶上（仍可盖其他应用）
            var err = FlyScreenCursorOverlay.LastError;
            if (!string.IsNullOrEmpty(err))
            {
                var now = Environment.TickCount64;
                if (!string.Equals(err, _lastOverlayWarn, StringComparison.Ordinal) || now - _lastOverlayWarnTicks > 5000)
                {
                    _lastOverlayWarn = err;
                    _lastOverlayWarnTicks = now;
                    AppLog.Warn($"系统悬浮指针未就绪: {err}");
                }
            }
        }
        else
        {
            PromptOverlayOnce();
        }

        // 唯一备用：无障碍系统 Overlay（不要 VirtualCursorOverlay）
        SetA11yDrawCursor(true);
    }

    private void SetA11yDrawCursor(bool enabled)
    {
        if (_a11yDrawCursor == enabled) return;
        _a11yDrawCursor = enabled;
        FlyScreenInputAccessibilityService.Instance?.SetDrawCursor(enabled);
    }

    private void EndRemoteCursor()
    {
        _receiving = false;
        _a11yDrawCursor = null;
        SoftKeyboardGuard.SuppressWhileReceiving = false;
        VirtualCursorOverlay.Hide();
        RemoteCompositionOverlay.DismissAndCancel();
        FlyScreenCursorOverlay.End();
        FlyScreenInputAccessibilityService.Instance?.EndSession();
        ApplySuppressState();
    }

    private void InjectTouch(Action inject)
    {
        if (FlyScreenInputAccessibilityService.IsReady)
        {
            inject();
            return;
        }
        PromptTouchInjectionOnce();
    }

    private void PromptOverlayOnce()
    {
        if (_promptedOverlay) return;
        _promptedOverlay = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var page = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page == null)
            {
                OpenOverlaySettings();
                return;
            }

            var go = await page.DisplayAlertAsync(
                "需要悬浮窗权限",
                "电脑鼠标控制手机时要看到指针，请允许「显示在其他应用上层」。",
                "去开启",
                "稍后");
            if (go)
                OpenOverlaySettings();
        });
    }

    private void PromptTouchInjectionOnce()
    {
        if (_promptedTouchInjection) return;
        _promptedTouchInjection = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var page = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page == null)
            {
                FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
                return;
            }

            var go = await page.DisplayAlertAsync(
                "模拟点击需要系统接口",
                "在其他应用上点击/滑动需要开启「玄鸟键鼠注入」无障碍服务。\n也可在「高级 → 行为 → 无障碍注入」中开启（仅手机、无电脑时同样可用）。",
                "去开启",
                "稍后");
            if (go)
                FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
        });
    }

    private static void OpenOverlaySettings()
    {
        var ctx = global::Android.App.Application.Context;
        if (ctx == null) return;
        var uri = global::Android.Net.Uri.Parse("package:" + ctx.PackageName);
        var intent = new global::Android.Content.Intent(
            global::Android.Provider.Settings.ActionManageOverlayPermission, uri);
        intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
        ctx.StartActivity(intent);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // 事件驱动：剪贴板变化立刻处理；15 秒兜底一次（链路刚建立、系统漏发事件）
                await _clipSignal.WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;
                // 连续多次变化时合并成一次读取，避免复制大图时反复解析
                await Task.Delay(150, ct).ConfigureAwait(false);

                if (!_settings.ShareClipboard || _clipSink.IsSuppressed) continue;
                // 无对端不读：读剪贴板要回主线程碰 ClipboardManager，每次都会造一批 Java 对象
                if (!HasAuthenticatedPeer()) continue;
                // Android 10+ 只有前台应用能读剪贴板，后台读永远是空，别空转
                if (!_appForeground) continue;

                if (_settings.TransferFile)
                {
                    var files = await MainThread.InvokeOnMainThreadAsync(TryCaptureAndroidFilePaths)
                        .ConfigureAwait(false);
                    if (files is { Count: > 0 })
                    {
                        var real = files.Where(p => !_transfers.IsInboxPath(p)).ToList();
                        if (real.Count > 0)
                        {
                            var key = string.Join("|", real);
                            if (key != _lastFilesKey
                                && await _transfers.AnnounceLocalFilesAsync(real).ConfigureAwait(false))
                                _lastFilesKey = key;
                            continue;
                        }
                    }
                }

                var inline = await MainThread.InvokeOnMainThreadAsync(TryCaptureAndroidInline)
                    .ConfigureAwait(false);
                if (inline == null || inline.IsEmpty) continue;
                if (_clipSink.IsSameAsLastApplied(inline)) continue;

                var inlineKey = inline.BuildKey();
                if (inlineKey == _lastInlineKey) continue;
                await _transfers.AnnounceLocalInlineAsync(inline).ConfigureAwait(false);
                _lastInlineKey = inlineKey;
            }
            catch (OperationCanceledException) { break; }
            catch { /* ignore */ }
        }
    }

    private static ClipboardInlineData? TryCaptureAndroidInline()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx == null) return null;
            var cm = ctx.GetSystemService(global::Android.Content.Context.ClipboardService)
                as global::Android.Content.ClipboardManager;
            var clip = cm?.PrimaryClip;
            if (clip == null || clip.ItemCount <= 0) return null;

            string? text = null;
            string? html = null;
            byte[]? png = null;

            for (var i = 0; i < clip.ItemCount; i++)
            {
                var item = clip.GetItemAt(i);
                if (item == null) continue;

                if (string.IsNullOrEmpty(html))
                {
                    try
                    {
                        html = item.HtmlText;
                        if (string.IsNullOrEmpty(html)) html = null;
                    }
                    catch
                    {
                        html = null;
                    }
                }

                if (string.IsNullOrEmpty(text))
                {
                    text = item.Text;
                    if (string.IsNullOrEmpty(text))
                        text = item.CoerceToText(ctx)?.ToString();
                    if (string.IsNullOrEmpty(text)) text = null;
                }

                if (png == null)
                {
                    var uri = item.Uri;
                    if (uri != null && IsLikelyImageUri(ctx, uri))
                        png = TryReadImagePng(ctx, uri);
                }
            }

            // 输入法编辑条用的占位符，不能当成用户剪贴板同步到电脑
            if (PhoneRemoteEditText.IsRemoteOnlyText(text))
                text = null;

            var data = new ClipboardInlineData { Text = text, Html = html, Png = png };
            return data.IsEmpty ? null : data;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>非图片 URI → 物化到缓存后宣告为文件（TransferFile 开启时）。</summary>
    private static IReadOnlyList<string>? TryCaptureAndroidFilePaths()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx == null) return null;
            var cm = ctx.GetSystemService(global::Android.Content.Context.ClipboardService)
                as global::Android.Content.ClipboardManager;
            var clip = cm?.PrimaryClip;
            if (clip == null || clip.ItemCount <= 0) return null;

            var paths = new List<string>();
            for (var i = 0; i < clip.ItemCount; i++)
            {
                var item = clip.GetItemAt(i);
                var uri = item?.Uri;
                if (uri == null) continue;
                if (IsLikelyImageUri(ctx, uri)) continue;

                var path = TryMaterializeUriToCache(ctx, uri);
                if (!string.IsNullOrWhiteSpace(path))
                    paths.Add(path);
            }

            return paths.Count > 0 ? paths : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsLikelyImageUri(global::Android.Content.Context ctx, global::Android.Net.Uri uri)
    {
        try
        {
            var mime = ctx.ContentResolver?.GetType(uri);
            if (!string.IsNullOrEmpty(mime) && mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return true;

            var path = uri.Path ?? uri.ToString() ?? "";
            return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? TryMaterializeUriToCache(
        global::Android.Content.Context ctx, global::Android.Net.Uri uri)
    {
        try
        {
            if (string.Equals(uri.Scheme, "file", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(uri.Path)
                && File.Exists(uri.Path))
                return uri.Path;

            using var input = ctx.ContentResolver?.OpenInputStream(uri);
            if (input == null) return null;

            var name = uri.LastPathSegment;
            if (string.IsNullOrWhiteSpace(name) || name.Contains('/'))
                name = "clip-" + Guid.NewGuid().ToString("N");

            var dir = Path.Combine(ctx.CacheDir?.AbsolutePath ?? Path.GetTempPath(), "flyscreen-clip");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            using (var fs = File.Create(path))
                input.CopyTo(fs);
            return path;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? TryReadImagePng(global::Android.Content.Context ctx, global::Android.Net.Uri uri)
    {
        try
        {
            using var input = ctx.ContentResolver?.OpenInputStream(uri);
            if (input == null) return null;

            using var bmp = global::Android.Graphics.BitmapFactory.DecodeStream(input);
            if (bmp == null) return null;

            using var ms = new MemoryStream();
            if (!bmp.Compress(global::Android.Graphics.Bitmap.CompressFormat.Png!, 100, ms))
                return null;
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private async Task ArmInlineAsync()
    {
        try
        {
            var seq = _transfers.GetRemotePendingInlineSequence();
            var data = await _transfers.PullRemoteInlineForPasteAsync().ConfigureAwait(false);
            if (data == null || data.IsEmpty) return;
            var ok = await _clipSink.ApplyInlineAsync(data).ConfigureAwait(false);
            if (ok && seq != 0)
                _transfers.MarkRemoteInlineConsumed(seq);
        }
        catch { /* ignore */ }
    }
}
#endif
