using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Database;
using Android.Graphics;
using Android.Hardware;
using Android.Hardware.Display;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using Color = Android.Graphics.Color;
using CompressFormat = Android.Graphics.Bitmap.CompressFormat;
using FlyScreen.Services;
using FlyScreen.Services.Programs;
using GmsTask = global::Android.Gms.Tasks.Task;
using Java.Util.Concurrent;
using MlText = Xamarin.Google.MLKit.Vision.Text.Text;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;
using ResOrientation = Android.Content.Res.Orientation;
using System.Text;
using View = Android.Views.View;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Chinese;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 玄鸟键鼠注入。必须在清单里登记（Service + BIND_ACCESSIBILITY_SERVICE +
/// accessibilityservice 意图 + 配置元数据），否则系统「无障碍 → 已下载的应用」里
/// 根本看不到玄鸟，也就无从开启。Name 固定，历史 enabled 列表里用它做匹配。
/// </summary>
[Service(
    Name = "com.xuanniao.flyscreen.InputAccessibilityService",
    Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE",
    Exported = true,
    Label = "@string/flyscreen_accessibility_label")]
[IntentFilter(new[] { "android.accessibilityservice.AccessibilityService" })]
[MetaData("android.accessibilityservice", Resource = "@xml/flyscreen_accessibility_config")]
public sealed partial class FlyScreenInputAccessibilityService : AccessibilityService
{
    public static FlyScreenInputAccessibilityService? Instance { get; private set; }

    private readonly Handler _ui = new(Looper.MainLooper!);
    private readonly object _cursorGate = new();
    private FlushRunnable? _flush;
    private IWindowManager? _wm;
    private PointerView? _cursorView;
    private WindowManagerLayoutParams? _cursorLp;
    private WindowManagerTypes _overlayType = WindowManagerTypes.AccessibilityOverlay;
    private FlyScreenImeProxy? _ime;
    private global::Android.Views.Accessibility.AccessibilityNodeInfo? _imeTarget;
    private float _nx = 0.5f;
    private float _ny = 0.5f;
    private bool _cursorWanted;
    private bool _cursorScheduled;
    private bool _cursorVisible;
    private bool _sessionActive;
    /// <summary>false 时只保留手势注入坐标，不画无障碍指针（改由系统悬浮窗画，后台也能看见）。</summary>
    private bool _drawCursor = true;
    private bool _reportedAddFailure;
    private bool _shift;
    private bool _ctrl;
    private bool _caps;
    private int _screenW = 1080;
    private int _screenH = 1920;
    private long _screenSizeTick;

    // 左键按住拖拽：GestureDescription willContinue + continueStroke
    private GestureDescription.StrokeDescription? _dragStroke;
    private bool _fingerDown;
    private bool _gestureBusy;
    private bool _pendingUp;
    private float _gx;
    private float _gy;
    private float _pendingX;
    private float _pendingY;
    private bool _hasPendingMove;

    /// <summary>全屏指针层已经加到 WindowManager。加不上时为 false，调用方可改走悬浮窗。</summary>
    public bool IsCursorVisible => _cursorVisible;

    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        Instance = this;
        RefreshScreenSize(force: true);
        EnsureCursorOverlay();
        ProgramDevice.Current = AndroidProgramDeviceControl.Instance;
        Log.Info("FlyScreen", "a11y OnServiceConnected");
        AppLog.Info("无障碍「玄鸟键鼠注入」已连接");
        EnsureSettingsWatch();
        RaiseEnabledChanged();
    }

    public override bool OnUnbind(Intent? intent)
    {
        if (ReferenceEquals(Instance, this))
            Instance = null;
        var rebound = base.OnUnbind(intent);
        Log.Info("FlyScreen", "a11y OnUnbind");
        RaiseEnabledChanged();
        return rebound;
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        var prevW = _screenW;
        var prevH = _screenH;
        RefreshScreenSize(force: true);
        if (prevW == _screenW && prevH == _screenH)
            return;

        Log.Info("FlyScreen", $"朝向/分辨率变化 {prevW}x{prevH} → {_screenW}x{_screenH}");
        try { InvalidateShotCache(); } catch { /* ignore */ }
        try { InvalidateDebugOverlayContext(); } catch { /* ignore */ }
        try { ClearAllDebugSlots_NoPost(); } catch { /* ignore */ }

        // 横竖切换：旧规格是另一套区域键，丢掉等脚本重 Set；同横/同竖仅分辨率变则按归一化重放
        var aspectFlip = ProgramRegionKeys.IsLandscape(prevW, prevH)
                         != ProgramRegionKeys.IsLandscape(_screenW, _screenH);
        if (aspectFlip)
        {
            try { ClearDebugRectSpecsOnly(); } catch { /* ignore */ }
        }

        _ui.Post(() =>
        {
            try { FlyScreenDebugLogHud.Relayout(); } catch { /* ignore */ }
            try { EnsureCursorOverlay(); } catch { /* ignore */ }
            if (!aspectFlip)
            {
                try { RelayoutDebugRects(); } catch { /* ignore */ }
            }
        });
        // 系统旋转偶发延迟，再补一刀重放（同横/同竖）
        if (!aspectFlip)
        {
            _ui.PostDelayed(() =>
            {
                try { RelayoutDebugRects(); } catch { /* ignore */ }
                try { FlyScreenDebugLogHud.Relayout(); } catch { /* ignore */ }
            }, 400);
        }
    }

    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (e == null || !_cursorWanted) return;
        var type = e.EventType;
        if (type != global::Android.Views.Accessibility.EventTypes.ViewFocused
            && type != global::Android.Views.Accessibility.EventTypes.ViewClicked
            && type != global::Android.Views.Accessibility.EventTypes.WindowStateChanged)
            return;
        if (string.Equals(e.PackageName, PackageName, StringComparison.Ordinal))
            return;
        RememberExternalTarget();
    }

    public override void OnInterrupt() { }

    public override void OnDestroy()
    {
        RemoveCursorOverlay();
        try { SetDebugRectViewsVisible(false); } catch { /* ignore */ }
        try { ClearAllDebugSlots_NoPost(); } catch { /* ignore */ }
        try { InvalidateDebugOverlayContext(); } catch { /* ignore */ }
        try { InvalidateShotCache(); } catch { /* ignore */ }
        try { s_shotExecutor?.Shutdown(); } catch { /* ignore */ }
        s_shotExecutor = null;
        if (ReferenceEquals(Instance, this))
            Instance = null;
        base.OnDestroy();
        Log.Info("FlyScreen", "a11y OnDestroy");
        RaiseEnabledChanged();
    }

    /// <summary>服务实例已连接（可注入手势 / Fly API）。</summary>
    public static bool IsConnected => Instance != null;

    /// <summary>
    /// JNI/内存压力到「严重」时的主动降级：放掉截屏缓存与调试覆盖层，
    /// 停掉不必要的 JNI 活动，避免冲到 GREF 上限后整机卡死。
    /// </summary>
    public static void OnJniPressureCritical()
    {
        var inst = Instance;
        if (inst == null) return;
        // 压力守卫在后台线程回调，视图操作必须回主线程，否则会撞
        // 「Only the original thread that created a view hierarchy can touch its views」。
        void Apply()
        {
            try { inst.InvalidateShotCache(); } catch { /* ignore */ }
            try { inst.SetDebugRectViewsVisible(false); } catch { /* ignore */ }
            try { inst.ClearAllDebugSlots_NoPost(); } catch { /* ignore */ }
            try { inst.InvalidateDebugOverlayContext(); } catch { /* ignore */ }
        }
        try
        {
            if (global::Android.OS.Looper.MyLooper() == global::Android.OS.Looper.MainLooper) Apply();
            else new global::Android.OS.Handler(global::Android.OS.Looper.MainLooper!).Post(Apply);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 高级设置勾选：只认服务是否正在运行。系统里开关还在、但服务已停止时为 false。
    /// </summary>
    public static bool IsEnabled => IsConnected;

    /// <summary>
    /// Fly / 键鼠注入是否可用。设置已开但实例未到时短暂等待系统绑定，避免刚开启就误判。
    /// 服务长时间运行被系统重绑时，脚本每 700ms 会调多次 Fly.*，原来的「每次等 2 秒 + 每次写警告」
    /// 会让脚本线程几乎全在睡眠、日志同步写盘打满 IO（表现为整机点不动），这里加节流。
    /// </summary>
    public static bool IsReady
    {
        get
        {
            if (Instance != null) return true;
            if (!IsListedInSecureSettings()) return false;

            // 从设置返回或进程刚起来时，OnServiceConnected 可能略晚于 UI/脚本。
            // 以前这里 Thread.Sleep(50) × 12（最多 600ms）同步等：Fly.* 高频调用时会把
            // 调用线程（可能是主线程或线程池线程）整段占住，是卡顿/线程膨胀的来源之一。
            // 现在只“踢一次后台重绑等待”，立刻返回，由脚本下一拍自己再查。
            var now = System.Environment.TickCount64;
            if (now - Interlocked.Read(ref _readyWaitTick) >= 3000)
            {
                Interlocked.Exchange(ref _readyWaitTick, now);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        for (var i = 0; i < 20 && Instance == null; i++)
                            await Task.Delay(50).ConfigureAwait(false);
                    }
                    catch { /* ignore */ }
                });
            }

            // 同一警告 30 秒内只记一次：脚本高频调用会把日志刷爆（每条都同步写文件）
            if (Instance == null && now - Interlocked.Read(ref _readyWarnTick) >= 30_000)
            {
                Interlocked.Exchange(ref _readyWarnTick, now);
                AppLog.Warn(
                    "无障碍「玄鸟键鼠注入」在系统设置中已开启，但服务未连接。请关掉后再打开一次，或强行停止后重开玄鸟。");
            }

            return Instance != null;
        }
    }

    private static long _readyWaitTick;
    private static long _readyWarnTick;

    /// <summary>系统无障碍列表里是否已登记本服务（没登记时系统设置里根本找不到玄鸟）。</summary>
    public static bool IsPresentInSystem()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx?.PackageManager == null) return false;
            var intent = new Intent("android.accessibilityservice.AccessibilityService");
            var list = ctx.PackageManager.QueryIntentServices(
                intent, global::Android.Content.PM.PackageInfoFlags.MetaData);
            if (list == null) return false;
            foreach (var info in list)
            {
                if (info?.ServiceInfo?.PackageName != null
                    && string.Equals(info.ServiceInfo.PackageName, ctx.PackageName, StringComparison.Ordinal))
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "a11y installed list: " + ex.Message);
        }

        return false;
    }

    /// <summary>读取 Settings.Secure 中是否包含本包无障碍服务。</summary>
    public static bool IsListedInSecureSettings()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx?.ContentResolver == null) return false;
            var enabled = Settings.Secure.GetString(
                ctx.ContentResolver, Settings.Secure.EnabledAccessibilityServices);
            if (string.IsNullOrEmpty(enabled)) return false;

            var pkg = ctx.PackageName ?? "";
            // 稳定名 + 历史 crc 类名（升级前已开启的用户）
            foreach (var part in enabled.Split(':'))
            {
                if (part.Length == 0) continue;
                if (part.Contains("com.xuanniao.flyscreen.InputAccessibilityService", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (pkg.Length > 0
                    && part.Contains(pkg, StringComparison.OrdinalIgnoreCase)
                    && part.Contains("FlyScreenInputAccessibilityService", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "a11y settings read: " + ex.Message);
        }

        return false;
    }

    /// <summary>无障碍启停变化（高级设置复选框与提示入口共用）。</summary>
    public static event System.Action? EnabledChanged;

    /// <summary>系统无障碍开关变化时也通知 UI（服务停掉但设置项残留时能把勾选清掉）。</summary>
    public static void EnsureSettingsWatch()
    {
        if (Interlocked.Exchange(ref _settingsWatch, 1) == 1) return;
        try
        {
            var ctx = global::Android.App.Application.Context;
            var uri = Settings.Secure.GetUriFor(Settings.Secure.EnabledAccessibilityServices);
            if (ctx?.ContentResolver == null || uri == null) return;
            _settingsObserver = new A11ySettingsObserver(new Handler(Looper.MainLooper!));
            ctx.ContentResolver.RegisterContentObserver(uri, false, _settingsObserver);
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "a11y settings watch: " + ex.Message);
        }
    }

    private static int _settingsWatch;
    private static A11ySettingsObserver? _settingsObserver;

    private sealed class A11ySettingsObserver : ContentObserver
    {
        public A11ySettingsObserver(Handler handler) : base(handler) { }

        public override void OnChange(bool selfChange) => RaiseEnabledChanged();
    }

    public static void OpenAccessibilitySettings()
    {
        var ctx = global::Android.App.Application.Context;
        var intent = new Intent(global::Android.Provider.Settings.ActionAccessibilitySettings);
        intent.AddFlags(ActivityFlags.NewTask);
        ctx.StartActivity(intent);
    }

    /// <summary>关闭本服务（高级设置取消勾选）。无法静默开启，开启须走系统设置。</summary>
    public static bool TryDisableSelf()
    {
        var svc = Instance;
        if (svc == null) return true;
        try
        {
            svc.DisableSelf();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "a11y DisableSelf: " + ex.Message);
            return false;
        }
    }

    private static void RaiseEnabledChanged()
    {
        try { EnabledChanged?.Invoke(); } catch { /* ignore */ }
    }

    public void BeginSession(double entryX, double entryY)
    {
        lock (_cursorGate)
        {
            _nx = (float)Math.Clamp(entryX, 0, 1);
            _ny = (float)Math.Clamp(entryY, 0, 1);
            _sessionActive = true;
            _cursorWanted = _drawCursor;
        }
        ScheduleCursor();
    }

    public void EndSession()
    {
        lock (_cursorGate)
        {
            _sessionActive = false;
            _cursorWanted = false;
        }
        ScheduleCursor();
        _ui.Post(() =>
        {
            CancelDrag();
            ReleaseRemoteSession();
        });
    }

    /// <summary>
    /// 有「显示在其他应用上层」时关掉无障碍箭头，改用系统悬浮窗，避免切到其他应用后看不见指针。
    /// </summary>
    public void SetDrawCursor(bool enabled)
    {
        lock (_cursorGate)
        {
            if (_drawCursor == enabled)
            {
                _cursorWanted = _sessionActive && _drawCursor;
                return;
            }
            _drawCursor = enabled;
            _cursorWanted = _sessionActive && _drawCursor;
        }
        ScheduleCursor();
    }

    public void MoveAbsolute(double nx, double ny)
    {
        lock (_cursorGate)
        {
            _nx = (float)Math.Clamp(nx, 0, 1);
            _ny = (float)Math.Clamp(ny, 0, 1);
            _cursorWanted = _sessionActive && _drawCursor;
        }
        if (_drawCursor)
            ScheduleCursor();
        if (_fingerDown)
            _ui.Post(QueueDragMove);
    }

    public void MoveRelative(int dx, int dy)
    {
        lock (_cursorGate)
        {
            // 与悬浮窗一致：按 1920×1080 参考桌面换算，避免电脑像素在手机上乱跳
            _nx = Math.Clamp(_nx + dx / 1920f, 0f, 1f);
            _ny = Math.Clamp(_ny + dy / 1080f, 0f, 1f);
            _cursorWanted = _sessionActive && _drawCursor;
        }
        if (_drawCursor)
            ScheduleCursor();
        if (_fingerDown)
            _ui.Post(QueueDragMove);
    }

    public void Click(int button, bool down)
    {
        // 右键：长按
        if (button == 1)
        {
            if (!down) return;
            var (x, y) = ToPixels();
            DispatchLongPress(x, y);
            _ui.PostDelayed(RememberExternalTarget, 320);
            return;
        }

        // 左键：按下开始拖拽手势，抬起结束（支持按住拖动）
        if (button != 0) return;
        if (down)
            _ui.Post(BeginDrag);
        else
            _ui.Post(EndDrag);
    }

    public void Wheel(int delta, bool horizontal)
    {
        if (_fingerDown) return; // 拖拽中不打滚轮手势，避免打断
        var (x, y) = ToPixels();
        // 桌面一格约 ±120；原先 /3 只有约 40px，文本几乎不动
        var notches = Math.Max(1f, Math.Abs(delta) / 120f);
        var dist = Math.Clamp(notches * 280f, 160f, 900f);
        float x2 = x, y2 = y;
        if (horizontal)
            x2 = delta > 0 ? x - dist : x + dist;
        else
            y2 = delta > 0 ? y - dist : y + dist;
        DispatchSwipe(x, y, x2, y2, 70);
    }

    public void Key(ushort vk, bool down)
    {
        _ui.Post(() => ApplyKey(vk, down));
    }

    private void ApplyKey(ushort vk, bool down)
    {
        switch (vk)
        {
            case 0x10 or 0xA0 or 0xA1:
                _shift = down;
                break;
            case 0x11 or 0xA2 or 0xA3:
                _ctrl = down;
                break;
            case 0x14:
                if (down) _caps = !_caps;
                break;
            case 0x12 or 0xA4 or 0xA5:
                return;
        }

        // 程序编辑器：跨屏按键直写 Monaco，不走透明 IME 代理
        if (RemoteTextInputHub.HasSink
            && RemoteTextInputHub.TryHandleRemoteKey(vk, down, _shift, _caps, _ctrl))
            return;

        var keyCode = VkToAndroidKeyCode(vk);
        if (!down)
        {
            if (keyCode > 0)
                _ime?.Dispatch(keyCode, false, false);
            return;
        }

        if (vk is 0x10 or 0xA0 or 0xA1)
        {
            _ime?.Dispatch((int)global::Android.Views.Keycode.ShiftLeft, down, false);
            return;
        }

        if (vk == 0x1B)
        {
            PerformGlobalAction(global::Android.AccessibilityServices.GlobalAction.Back);
            return;
        }
        if (vk == 0x5B || vk == 0x5C)
        {
            PerformGlobalAction(global::Android.AccessibilityServices.GlobalAction.Home);
            return;
        }

        // 非编辑器：IME 代理（其它 App 输入框）
        RememberExternalTarget();
        if (TryThroughPhoneIme(vk, keyCode))
            return;

        var node = CurrentTarget();
        if (node != null && EditText(node, vk))
            return;

        if (vk == 0x08)
            PerformGlobalAction(global::Android.AccessibilityServices.GlobalAction.Back);
    }

    private bool EditText(global::Android.Views.Accessibility.AccessibilityNodeInfo node, ushort vk)
    {
        try
        {
            node.Refresh();
            if (_ctrl && vk == 0x41)
                return SelectRange(node, 0, CurrentText(node).Length);
            if (_ctrl && vk == 0x43)
                return node.PerformAction(global::Android.Views.Accessibility.Action.Copy);
            if (_ctrl && vk == 0x58)
                return node.PerformAction(global::Android.Views.Accessibility.Action.Cut);
            if (_ctrl && vk == 0x56)
                return InsertText(node, ReadClipboard());
            if (vk == 0x09)
                return MoveFocus(node);
            if (vk == 0x08)
                return DeleteBackward(node);
            if (vk == 0x2E)
                return DeleteForward(node);
            if (vk == 0x0D)
                return SubmitOrNewline(node);
            if (vk is 0x25 or 0x26 or 0x27 or 0x28)
                return MoveCaret(node, vk);
            if (_ctrl)
                return false;

            var upper = vk is >= 0x41 and <= 0x5A ? (_shift ^ _caps) : _shift;
            var text = RemoteVkMap.ToChar(vk, upper);
            if (string.IsNullOrEmpty(text)) return false;
            return InsertText(node, text);
        }
        catch
        {
            return false;
        }
    }

    private static string CurrentText(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
        => AndroidA11yNodes.TextOf(node) ?? "";

    private static (int start, int end) Selection(global::Android.Views.Accessibility.AccessibilityNodeInfo node, string text)
    {
        var start = node.TextSelectionStart;
        var end = node.TextSelectionEnd;
        if (start < 0 || end < 0)
            start = end = text.Length;
        if (start > end)
            (start, end) = (end, start);
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, 0, text.Length);
        return (start, end);
    }

    private bool InsertText(global::Android.Views.Accessibility.AccessibilityNodeInfo node, string? insert)
    {
        if (string.IsNullOrEmpty(insert)) return false;
        var text = CurrentText(node);
        var (start, end) = Selection(node, text);
        var next = text.Remove(start, end - start).Insert(start, insert);
        if (!SetText(node, next)) return false;
        var caret = start + insert.Length;
        SelectRange(node, caret, caret);
        return true;
    }

    private bool DeleteBackward(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
    {
        var text = CurrentText(node);
        var (start, end) = Selection(node, text);
        if (start != end)
            return Replace(node, text, start, end, "");
        if (start == 0) return true;
        var from = start - 1;
        if (from > 0 && char.IsLowSurrogate(text[start - 1]) && char.IsHighSurrogate(text[from - 1]))
            from--;
        return Replace(node, text, from, start, "");
    }

    private bool DeleteForward(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
    {
        var text = CurrentText(node);
        var (start, end) = Selection(node, text);
        if (start != end)
            return Replace(node, text, start, end, "");
        if (start >= text.Length) return true;
        var to = start + 1;
        if (to < text.Length && char.IsHighSurrogate(text[start]) && char.IsLowSurrogate(text[to]))
            to++;
        return Replace(node, text, start, to, "");
    }

    private bool Replace(global::Android.Views.Accessibility.AccessibilityNodeInfo node, string text, int start, int end, string insert)
    {
        var next = text.Remove(start, end - start).Insert(start, insert);
        if (!SetText(node, next)) return false;
        var caret = start + insert.Length;
        SelectRange(node, caret, caret);
        return true;
    }

    private bool MoveCaret(global::Android.Views.Accessibility.AccessibilityNodeInfo node, ushort vk)
    {
        var text = CurrentText(node);
        var (start, end) = Selection(node, text);
        var caret = vk is 0x25 or 0x26 ? start : end;
        if (_shift)
        {
            caret = vk switch
            {
                0x25 => Math.Max(0, start - 1),
                0x27 => Math.Min(text.Length, end + 1),
                0x26 => PreviousLine(text, start),
                _ => NextLine(text, end)
            };
            return vk is 0x25 or 0x26
                ? SelectRange(node, caret, end)
                : SelectRange(node, start, caret);
        }

        if (start != end && vk is 0x25 or 0x27)
            return SelectRange(node, vk == 0x25 ? start : end, vk == 0x25 ? start : end);

        caret = vk switch
        {
            0x25 => Math.Max(0, caret - 1),
            0x27 => Math.Min(text.Length, caret + 1),
            0x26 => PreviousLine(text, caret),
            _ => NextLine(text, caret)
        };
        return SelectRange(node, caret, caret);
    }

    private static int PreviousLine(string text, int caret)
    {
        var line = text.LastIndexOf('\n', Math.Max(0, caret - 1));
        if (line < 0) return 0;
        var prev = text.LastIndexOf('\n', Math.Max(0, line - 1));
        var col = caret - line - 1;
        var start = prev + 1;
        return Math.Min(start + col, line);
    }

    private static int NextLine(string text, int caret)
    {
        var line = text.LastIndexOf('\n', Math.Max(0, caret - 1));
        var next = text.IndexOf('\n', caret);
        if (next < 0) return text.Length;
        var col = caret - (line < 0 ? 0 : line + 1);
        var start = next + 1;
        var end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        return Math.Min(start + col, end);
    }

    private bool SubmitOrNewline(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
    {
        // AccessibilityNodeInfo.ACTION_IME_ENTER
        if (OperatingSystem.IsAndroidVersionAtLeast(30)
            && node.PerformAction((global::Android.Views.Accessibility.Action)0x00200000))
            return true;
        return InsertText(node, "\n");
    }

    private static bool MoveFocus(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
    {
        var next = node.FocusSearch(global::Android.Views.FocusSearchDirection.Forward);
        if (next == null) return false;
        try
        {
            return next.PerformAction(global::Android.Views.Accessibility.Action.Focus)
                   || next.PerformAction(global::Android.Views.Accessibility.Action.AccessibilityFocus);
        }
        finally
        {
            if (!ReferenceEquals(next, node))
                next.Dispose();
        }
    }

    private string? ReadClipboard()
    {
        try
        {
            var clipboard = GetSystemService(ClipboardService) as global::Android.Content.ClipboardManager;
            var clip = clipboard?.PrimaryClip;
            if (clip == null || clip.ItemCount == 0) return null;
            return clip.GetItemAt(0)?.Text;
        }
        catch
        {
            return null;
        }
    }

    private static bool SetText(global::Android.Views.Accessibility.AccessibilityNodeInfo node, string text)
    {
        var bundle = new Bundle();
        bundle.PutString(global::Android.Views.Accessibility.AccessibilityNodeInfo.ActionArgumentSetTextCharsequence, text);
        return node.PerformAction(global::Android.Views.Accessibility.Action.SetText, bundle);
    }

    private static bool SelectRange(global::Android.Views.Accessibility.AccessibilityNodeInfo node, int start, int end)
    {
        var bundle = new Bundle();
        bundle.PutInt(global::Android.Views.Accessibility.AccessibilityNodeInfo.ActionArgumentSelectionStartInt, start);
        bundle.PutInt(global::Android.Views.Accessibility.AccessibilityNodeInfo.ActionArgumentSelectionEndInt, end);
        return node.PerformAction(global::Android.Views.Accessibility.Action.SetSelection, bundle);
    }

    private bool TryThroughPhoneIme(ushort vk, int keyCode)
    {
        if (keyCode <= 0 || _ctrl) return false;
        if (_ime?.HasContent != true && vk is 0x08 or 0x2E or 0x0D or 0x25 or 0x26 or 0x27 or 0x28)
            return false;

        // 先钉住外部输入框，再给 IME 代理焦点，避免提交时目标节点丢失
        RememberExternalTarget();
        if (!EnsureIme()) return false;

        var before = _ime!.TextSnapshot;
        var shift = vk is >= 0x41 and <= 0x5A ? (_shift ^ _caps) : _shift;
        var dispatched = _ime.Dispatch(keyCode, true, shift);
        if (!dispatched)
            return false;

        // 已组字或代理框已出字：由 OnImeCommitted 写入目标
        if (_ime.IsComposing)
            return true;
        if (!string.Equals(_ime.TextSnapshot, before, StringComparison.Ordinal))
            return true;

        // 中文 IME 有时吞掉 KeyEvent 却不组字：放行给 ACTION_SET_TEXT，保证至少能输入
        return false;
    }

    private bool EnsureIme()
    {
        EnsureForeground();
        EnsureCursorOverlay();
        RefreshScreenSize();
        if (_wm == null) return false;
        if (!_cursorVisible && TryAddCursor())
            _cursorVisible = true;
        RememberExternalTarget();
        _ime ??= new FlyScreenImeProxy(this, OnImeCommitted, OnImeDeleted);
        return _ime.Ensure(_wm, _overlayType);
    }

    /// <summary>电脑侧组字确认的文本（不经本机软键盘）。</summary>
    public void InsertCommittedText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (RemoteTextInputHub.TryAcceptText(text))
            return;

        var node = CurrentTarget() ?? FindEditable() ?? FindEditableAtCursor();
        if (node == null) return;
        if (!ReferenceEquals(node, _imeTarget)
            && !string.Equals(AndroidA11yNodes.PackageOf(node), PackageName, StringComparison.Ordinal))
        {
            _imeTarget?.Dispose();
            _imeTarget = node;
        }
        if (text == "\n")
            SubmitOrNewline(node);
        else
            InsertText(node, text);
    }

    private void OnImeCommitted(string text)
    {
        if (text.Length == 0) return;
        // 编辑器已由 RemoteTextInputHub 接管；此处仅服务其它 App 输入框
        if (RemoteTextInputHub.HasSink)
            return;

        InsertCommittedText(text);
    }

    private void OnImeDeleted(int utf16Count)
    {
        if (utf16Count <= 0) return;
        if (RemoteTextInputHub.HasSink)
            return;

        var node = CurrentTarget();
        if (node == null) return;
        try
        {
            node.Refresh();
            var text = CurrentText(node);
            var (start, end) = Selection(node, text);
            if (start != end)
            {
                Replace(node, text, start, end, "");
                return;
            }
            Replace(node, text, Math.Max(0, start - utf16Count), start, "");
        }
        catch
        {
            /* 目标输入框已失效 */
        }
    }

    private void RememberExternalTarget()
    {
        // 优先：输入焦点；其次：指针坐标下的可编辑控件（点击后焦点可能尚未就绪）
        var found = FindEditable() ?? FindEditableAtCursor();
        if (found == null) return;
        if (!ReferenceEquals(found, _imeTarget))
        {
            _imeTarget?.Dispose();
            _imeTarget = found;
        }
    }

    private global::Android.Views.Accessibility.AccessibilityNodeInfo? CurrentTarget()
    {
        if (_imeTarget != null)
        {
            try
            {
                // 即使焦点被 IME 代理抢走，节点引用仍可用于 ACTION_SET_TEXT
                if (_imeTarget.Refresh()
                    && !string.Equals(AndroidA11yNodes.PackageOf(_imeTarget), PackageName, StringComparison.Ordinal)
                    && IsEditable(_imeTarget))
                    return _imeTarget;
            }
            catch
            {
                /* 节点已失效 */
            }
            try { _imeTarget.Dispose(); } catch { /* ignore */ }
            _imeTarget = null;
        }
        RememberExternalTarget();
        return _imeTarget;
    }

    private void ReleaseRemoteSession()
    {
        _ime?.Detach();
        _ime = null;
        _imeTarget?.Dispose();
        _imeTarget = null;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24))
                StopForeground(StopForegroundFlags.Remove);
        }
        catch
        {
            /* 通知渠道还没建时忽略 */
        }
    }

    private void EnsureForeground()
    {
        // 无障碍服务由系统保活，不在此 StartForeground。
        // 远程指针通知见 FlyScreenCursorOverlayService（specialUse + PROPERTY）。
        // 旧版曾对本服务声明 specialUse 且缺 PROPERTY，部分机型上会导致绑定异常 / Ready 一直为 false。
    }

    private static int VkToAndroidKeyCode(ushort vk) => RemoteVkMap.ToAndroidKeyCode(vk);

    private global::Android.Views.Accessibility.AccessibilityNodeInfo? FindEditable()
    {
        try
        {
            var windows = Windows;
            if (windows != null)
            {
                foreach (var window in windows)
                {
                    var found = TakeEditable(window?.Root);
                    if (found != null) return found;
                }
            }
        }
        catch
        {
            /* 部分系统读窗口列表会抛 */
        }
        return TakeEditable(RootInActiveWindow);
    }

    /// <summary>指针坐标下的可编辑节点（点击后焦点尚未到齐时用）。</summary>
    private global::Android.Views.Accessibility.AccessibilityNodeInfo? FindEditableAtCursor()
    {
        var (px, py) = ToPixels();
        try
        {
            var windows = Windows;
            if (windows != null)
            {
                foreach (var window in windows)
                {
                    var found = TakeEditableAt(window?.Root, px, py);
                    if (found != null) return found;
                }
            }
        }
        catch
        {
            /* ignore */
        }
        return TakeEditableAt(RootInActiveWindow, px, py);
    }

    private global::Android.Views.Accessibility.AccessibilityNodeInfo? TakeEditable(global::Android.Views.Accessibility.AccessibilityNodeInfo? root)
    {
        if (root == null) return null;
        global::Android.Views.Accessibility.AccessibilityNodeInfo? focus = null;
        try
        {
            focus = root.FindFocus(global::Android.Views.Accessibility.NodeFocus.Input);
        }
        catch
        {
            root.Dispose();
            return null;
        }

        if (focus != null && IsEditable(focus)
            && !string.Equals(AndroidA11yNodes.PackageOf(focus), PackageName, StringComparison.Ordinal))
        {
            if (!ReferenceEquals(focus, root))
                root.Dispose();
            return focus;
        }

        focus?.Dispose();
        root.Dispose();
        return null;
    }

    private global::Android.Views.Accessibility.AccessibilityNodeInfo? TakeEditableAt(
        global::Android.Views.Accessibility.AccessibilityNodeInfo? root, float x, float y)
    {
        if (root == null) return null;
        try
        {
            var hit = FindEditableHit(root, x, y);
            if (hit != null
                && !string.Equals(AndroidA11yNodes.PackageOf(hit), PackageName, StringComparison.Ordinal))
            {
                if (!ReferenceEquals(hit, root))
                    root.Dispose();
                return hit;
            }
            hit?.Dispose();
        }
        catch
        {
            /* ignore */
        }
        root.Dispose();
        return null;
    }

    private static global::Android.Views.Accessibility.AccessibilityNodeInfo? FindEditableHit(
        global::Android.Views.Accessibility.AccessibilityNodeInfo node, float x, float y)
    {
        var bounds = new global::Android.Graphics.Rect();
        node.GetBoundsInScreen(bounds);
        if (!bounds.Contains((int)x, (int)y))
            return null;

        global::Android.Views.Accessibility.AccessibilityNodeInfo? best = null;
        var count = node.ChildCount;
        for (var i = 0; i < count; i++)
        {
            global::Android.Views.Accessibility.AccessibilityNodeInfo? child = null;
            try
            {
                child = node.GetChild(i);
                if (child == null) continue;
                var deeper = FindEditableHit(child, x, y);
                if (deeper != null)
                {
                    if (!ReferenceEquals(deeper, child))
                        child.Dispose();
                    best?.Dispose();
                    best = deeper;
                }
            }
            catch
            {
                try { child?.Dispose(); } catch { /* ignore */ }
            }
        }

        if (best != null)
            return best;
        if (IsEditable(node))
            return AndroidA11yNodes.ObtainCopy(node);
        return null;
    }

    private static bool IsEditable(global::Android.Views.Accessibility.AccessibilityNodeInfo node)
    {
        if (node.Editable) return true;
        var className = node.ClassName?.ToString() ?? "";
        return className.Contains("EditText", StringComparison.Ordinal)
               || className.Contains("AutoCompleteTextView", StringComparison.Ordinal)
               || className.Contains("TextInput", StringComparison.Ordinal);
    }

    /// <summary>远程光标屏幕像素（供组字浮层锚定）。</summary>
    public bool TryGetCursorScreenPixels(out int x, out int y)
    {
        var (fx, fy) = ToPixels();
        x = (int)Math.Round(fx);
        y = (int)Math.Round(fy);
        return true;
    }

    /// <summary>当前可编辑焦点框大致插入点（框底边左侧），用于非 Monaco 场景。</summary>
    public bool TryGetFocusedEditableCaretScreenPixels(out int x, out int y)
    {
        x = y = 0;
        try
        {
            var node = CurrentTarget() ?? FindEditable() ?? FindEditableAtCursor();
            if (node == null) return false;
            var bounds = new global::Android.Graphics.Rect();
            node.GetBoundsInScreen(bounds);
            if (bounds.Width() <= 0 || bounds.Height() <= 0) return false;
            x = bounds.Left + Math.Min(24, bounds.Width() / 4);
            y = bounds.Bottom;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private (float x, float y) ToPixels()
    {
        // 有系统悬浮指针时，以箭头尖真实屏幕坐标为准，消除「指针在 V、点到 G」类上下偏移
        if (FlyScreenCursorOverlay.TryGetHotspotPixels(out var hx, out var hy))
            return (hx, hy);

        RefreshScreenSize();
        lock (_cursorGate)
            return (_nx * Math.Max(_screenW - 1, 1), _ny * Math.Max(_screenH - 1, 1));
    }

    private void RefreshScreenSize(bool force = false)
    {
        // 脚本每轮会分别读 Fly.ScreenWidth / Fly.ScreenHeight（两次都落到这里），
        // 400ms 内复用上次结果，避免高频呼叫 WindowManager（旋转时 OnConfigurationChanged 会 force）。
        if (!force && _screenW > 0 && _screenH > 0
            && System.Environment.TickCount64 - _screenSizeTick < 400)
            return;
        _screenSizeTick = System.Environment.TickCount64;

        // 手势归一化必须跟「当前旋转后的物理像素」一致。
        // MaximumWindowMetrics 在部分机型上仍是竖屏自然尺寸，横屏会把 Y 算到屏外导致上滑无效。
        try
        {
            _wm ??= GetSystemService(WindowService) as IWindowManager;

            // 当前窗口（会随旋转），不要用 MaximumWindowMetrics
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var cur = _wm?.CurrentWindowMetrics?.Bounds;
                if (cur != null && cur.Width() > 0 && cur.Height() > 0)
                {
                    _screenW = cur.Width();
                    _screenH = cur.Height();
                    AlignScreenSizeWithConfiguration();
                    return;
                }
            }

            global::Android.Views.Display? display = null;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                display = Display;
            display ??= _wm?.DefaultDisplay;
            if (AndroidDisplaySize.TryGetPixels(display, out var rw, out var rh))
            {
                _screenW = rw;
                _screenH = rh;
                AlignScreenSizeWithConfiguration();
                return;
            }
        }
        catch
        {
            /* 旧接口失败时用 DisplayMetrics */
        }

        var dm = Resources?.DisplayMetrics;
        if (dm == null) return;
        _screenW = dm.WidthPixels;
        _screenH = dm.HeightPixels;
        AlignScreenSizeWithConfiguration();
    }

    /// <summary>
    /// 部分 OEM 上 GetRealSize 与 Configuration.orientation 短暂不一致；
    /// 以 Configuration 为准对调宽高，避免竖屏误选横屏识别区去跑 OCR。
    /// </summary>
    private void AlignScreenSizeWithConfiguration()
    {
        try
        {
            var orient = Resources?.Configuration?.Orientation
                         ?? global::Android.Content.Res.Orientation.Undefined;
            if (orient == global::Android.Content.Res.Orientation.Portrait && _screenW > _screenH)
            {
                (_screenW, _screenH) = (_screenH, _screenW);
                Log.Info("FlyScreen", $"朝向对齐 Portrait → {_screenW}x{_screenH}");
            }
            else if (orient == global::Android.Content.Res.Orientation.Landscape && _screenW < _screenH)
            {
                (_screenW, _screenH) = (_screenH, _screenW);
                Log.Info("FlyScreen", $"朝向对齐 Landscape → {_screenW}x{_screenH}");
            }
        }
        catch
        {
            /* ignore */
        }
    }

    private void BeginDrag()
    {
        if (_fingerDown) return;
        var (x, y) = ToPixels();
        _gx = x;
        _gy = y;
        _pendingX = x;
        _pendingY = y;
        _hasPendingMove = false;
        _pendingUp = false;
        _fingerDown = true;

        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            DispatchTap(x, y);
            _fingerDown = false;
            _ui.PostDelayed(RememberExternalTarget, 320);
            return;
        }

        var path = new Path();
        path.MoveTo(x, y);
        try
        {
            _dragStroke = new GestureDescription.StrokeDescription(path, 0, 40, willContinue: true);
            DispatchOngoingStroke();
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "begin drag: " + ex.Message);
            _dragStroke = null;
            _fingerDown = false;
            DispatchTap(x, y);
        }
    }

    private void QueueDragMove()
    {
        if (!_fingerDown || _dragStroke == null) return;
        var (x, y) = ToPixels();
        _pendingX = x;
        _pendingY = y;
        _hasPendingMove = true;
        if (!_gestureBusy)
            FlushDragQueue();
    }

    private void EndDrag()
    {
        if (!_fingerDown)
            return;
        _pendingUp = true;
        if (!_gestureBusy)
            FlushDragQueue();
    }

    private void CancelDrag()
    {
        _fingerDown = false;
        _dragStroke = null;
        _gestureBusy = false;
        _hasPendingMove = false;
        _pendingUp = false;
    }

    private void FlushDragQueue()
    {
        if (_gestureBusy || _dragStroke == null) return;

        if (_hasPendingMove)
        {
            _hasPendingMove = false;
            var x = _pendingX;
            var y = _pendingY;
            var dx = x - _gx;
            var dy = y - _gy;
            if (Math.Abs(dx) < 0.5f && Math.Abs(dy) < 0.5f)
            {
                if (_pendingUp)
                    FinishDragStroke();
                return;
            }

            var path = new Path();
            path.MoveTo(_gx, _gy);
            path.LineTo(x, y);
            var duration = (long)Math.Clamp(Math.Sqrt(dx * dx + dy * dy), 16, 80);
            try
            {
                // ContinueStroke：API 26+；移动段保持 willContinue；抬起由 FinishDragStroke 收尾
                if (!OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    CancelDrag();
                    return;
                }

                _dragStroke = _dragStroke.ContinueStroke(path, 0, duration, willContinue: true);
                _gx = x;
                _gy = y;
                DispatchOngoingStroke();
            }
            catch (Exception ex)
            {
                Log.Warn("FlyScreen", "drag move: " + ex.Message);
                CancelDrag();
            }
            return;
        }

        if (_pendingUp)
            FinishDragStroke();
    }

    private void FinishDragStroke()
    {
        if (_dragStroke == null)
        {
            CancelDrag();
            return;
        }

        var path = new Path();
        path.MoveTo(_gx, _gy);
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                CancelDrag();
                DispatchTap(_gx, _gy);
                return;
            }

            _dragStroke = _dragStroke.ContinueStroke(path, 0, 20, willContinue: false);
            _pendingUp = false;
            _fingerDown = false;
            DispatchOngoingStroke(ending: true);
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "drag end: " + ex.Message);
            CancelDrag();
            DispatchTap(_gx, _gy);
        }
    }

    private void DispatchOngoingStroke(bool ending = false)
    {
        if (_dragStroke == null) return;
        var builder = new GestureDescription.Builder();
        builder.AddStroke(_dragStroke);
        var gesture = builder.Build();
        if (gesture == null)
        {
            CancelDrag();
            return;
        }

        _gestureBusy = true;
        var ok = DispatchGesture(gesture, new DragGestureCallback(this, ending), null);
        if (!ok)
        {
            _gestureBusy = false;
            if (ending)
            {
                CancelDrag();
                _ui.PostDelayed(RememberExternalTarget, 320);
            }
            else
            {
                // 派发失败时降级为点击，避免卡死
                var (x, y) = (_gx, _gy);
                CancelDrag();
                DispatchTap(x, y);
            }
        }
    }

    private void OnDragGestureDone(bool ending, bool completed)
    {
        _gestureBusy = false;
        if (ending || !completed)
        {
            if (ending)
                _ui.PostDelayed(RememberExternalTarget, 320);
            _dragStroke = null;
            _fingerDown = false;
            _pendingUp = false;
            _hasPendingMove = false;
            return;
        }

        FlushDragQueue();
    }

    private sealed class DragGestureCallback : AccessibilityService.GestureResultCallback
    {
        private readonly FlyScreenInputAccessibilityService _owner;
        private readonly bool _ending;

        public DragGestureCallback(FlyScreenInputAccessibilityService owner, bool ending)
        {
            _owner = owner;
            _ending = ending;
        }

        public override void OnCompleted(GestureDescription? gestureDescription)
            => _owner.OnDragGestureDone(_ending, completed: true);

        public override void OnCancelled(GestureDescription? gestureDescription)
            => _owner.OnDragGestureDone(_ending, completed: false);
    }

    private void DispatchTap(float x, float y)
    {
        var path = new Path();
        path.MoveTo(x, y);
        var stroke = new GestureDescription.StrokeDescription(path, 0, 50);
        var builder = new GestureDescription.Builder();
        builder.AddStroke(stroke);
        var gesture = builder.Build();
        if (gesture != null)
            DispatchGesture(gesture, null, null);
    }

    private void DispatchLongPress(float x, float y)
    {
        var path = new Path();
        path.MoveTo(x, y);
        var stroke = new GestureDescription.StrokeDescription(path, 0, 700);
        var builder = new GestureDescription.Builder();
        builder.AddStroke(stroke);
        var gesture = builder.Build();
        if (gesture != null)
            DispatchGesture(gesture, null, null);
    }

    private void DispatchSwipe(float x1, float y1, float x2, float y2, int durationMs)
    {
        var path = new Path();
        path.MoveTo(x1, y1);
        path.LineTo(x2, y2);
        var stroke = new GestureDescription.StrokeDescription(path, 0, durationMs);
        var builder = new GestureDescription.Builder();
        builder.AddStroke(stroke);
        var gesture = builder.Build();
        if (gesture != null)
            DispatchGesture(gesture, null, null);
    }

    private sealed class SwipeGestureCallback : AccessibilityService.GestureResultCallback
    {
        private readonly Action<bool> _onDone;

        public SwipeGestureCallback(Action<bool> onDone) => _onDone = onDone;

        public override void OnCompleted(GestureDescription? gestureDescription)
            => _onDone(true);

        public override void OnCancelled(GestureDescription? gestureDescription)
            => _onDone(false);
    }

    private void EnsureCursorOverlay()
    {
        if (_cursorView != null) return;
        _wm = GetSystemService(WindowService) as IWindowManager;
        if (_wm == null) return;

        var density = Resources?.DisplayMetrics?.Density ?? 2f;
        _cursorView = new PointerView(this, density);
        _cursorLp = new WindowManagerLayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent,
            WindowManagerTypes.AccessibilityOverlay,
            WindowManagerFlags.NotFocusable
            | WindowManagerFlags.NotTouchable
            | WindowManagerFlags.NotTouchModal
            | WindowManagerFlags.LayoutInScreen,
            Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
            X = 0,
            Y = 0,
            Alpha = 1f
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            _cursorLp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
    }

    private void ScheduleCursor()
    {
        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
        {
            FlushCursor();
            return;
        }

        lock (_cursorGate)
        {
            if (_cursorScheduled) return;
            _cursorScheduled = true;
        }
        _flush ??= new FlushRunnable(this);
        _ui.Post(_flush);
    }

    private void FlushCursor()
    {
        bool want;
        float nx, ny;
        lock (_cursorGate)
        {
            want = _cursorWanted;
            nx = _nx;
            ny = _ny;
            _cursorScheduled = false;
        }

        if (!want)
        {
            HideCursor();
            return;
        }

        EnsureForeground();
        EnsureCursorOverlay();
        RefreshScreenSize();
        if (_wm == null || _cursorView == null || _cursorLp == null) return;
        _cursorLp.X = 0;
        _cursorLp.Y = 0;
        _cursorLp.Width = Math.Max(_screenW, 1);
        _cursorLp.Height = Math.Max(_screenH, 1);
        _cursorView.SetPoint(nx, ny, _screenW, _screenH);
        if (!_cursorVisible)
        {
            if (!TryAddCursor())
            {
                ReportAddFailure();
                return;
            }
            _cursorVisible = true;
        }
        else
        {
            try { _wm.UpdateViewLayout(_cursorView, _cursorLp); }
            catch
            {
                _cursorVisible = false;
                return;
            }
        }

        _cursorView.Invalidate();
    }

    private bool TryAddCursor()
    {
        if (_wm == null || _cursorView == null || _cursorLp == null) return false;
        var types = new List<WindowManagerTypes> { WindowManagerTypes.AccessibilityOverlay, WindowManagerTypes.SystemAlert };
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && Settings.CanDrawOverlays(this))
            types.Insert(0, WindowManagerTypes.ApplicationOverlay);
        foreach (var type in types)
        {
            if (type == WindowManagerTypes.ApplicationOverlay && !Settings.CanDrawOverlays(this))
                continue;
            _cursorLp.Type = type;
            try
            {
                _wm.AddView(_cursorView, _cursorLp);
                _overlayType = type;
                Log.Info("FlyScreen", $"cursor window added type={type}");
                return true;
            }
            catch (System.Exception ex)
            {
                Log.Warn("FlyScreen", $"cursor add {type} failed: {ex.Message}");
                try { _wm.RemoveView(_cursorView); } catch { /* 未加上 */ }
            }
        }
        return false;
    }

    private void ReportAddFailure()
    {
        if (_reportedAddFailure) return;
        _reportedAddFailure = true;
        Toast.MakeText(this, "看不到指针时，请允许玄鸟「显示在其他应用上层」和「后台弹出界面」", ToastLength.Long)?.Show();
    }

    private void HideCursor()
    {
        if (!_cursorVisible) return;
        try { _wm?.RemoveView(_cursorView); } catch { /* ignore */ }
        _cursorVisible = false;
    }

    private void RemoveCursorOverlay()
    {
        HideCursor();
        _cursorView = null;
        _cursorLp = null;
    }

    private sealed class FlushRunnable : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly FlyScreenInputAccessibilityService _service;
        public FlushRunnable(FlyScreenInputAccessibilityService service) => _service = service;
        public void Run() => _service.FlushCursor();
    }

    /// <summary>箭头尖在窗口左上角。窗口跟着坐标移动，不铺满全屏，玄鸟退到后台后仍然盖在其他应用上。</summary>
    private sealed class PointerView : View
    {
        private readonly float _density;
        private readonly global::Android.Graphics.Paint _fill;
        private readonly global::Android.Graphics.Paint _stroke;
        private readonly Path _arrow;

        private float _nx = 0.5f;
        private float _ny = 0.5f;
        private int _screenW = 1080;
        private int _screenH = 1920;

        public PointerView(Context context, float density) : base(context)
        {
            _density = density <= 0 ? 2f : density;
            SetWillNotDraw(false);
            SetLayerType(LayerType.Software, null);
            SetBackgroundColor(global::Android.Graphics.Color.Transparent);
            _fill = new global::Android.Graphics.Paint(PaintFlags.AntiAlias);
            _fill.Color = global::Android.Graphics.Color.White;
            _fill.SetStyle(global::Android.Graphics.Paint.Style.Fill);
            _stroke = new global::Android.Graphics.Paint(PaintFlags.AntiAlias);
            _stroke.Color = global::Android.Graphics.Color.Black;
            _stroke.StrokeWidth = 0.55f;
            _stroke.StrokeJoin = global::Android.Graphics.Paint.Join.Round;
            _stroke.SetStyle(global::Android.Graphics.Paint.Style.Stroke);
            _arrow = new Path();
            _arrow.MoveTo(1, 1);
            _arrow.LineTo(1, 26);
            _arrow.LineTo(7, 20);
            _arrow.LineTo(12, 30);
            _arrow.LineTo(16, 28);
            _arrow.LineTo(11, 18);
            _arrow.LineTo(18, 18);
            _arrow.Close();
        }

        public void SetPoint(float nx, float ny, int screenW, int screenH)
        {
            _nx = nx;
            _ny = ny;
            _screenW = Math.Max(screenW, 1);
            _screenH = Math.Max(screenH, 1);
        }

        protected override void OnDraw(Canvas canvas)
        {
            var w = Width > 1 ? Width : _screenW;
            var h = Height > 1 ? Height : _screenH;
            canvas.Save();
            canvas.Translate(_nx * (w - 1), _ny * (h - 1));
            canvas.Scale(_density, _density);
            canvas.DrawPath(_arrow, _fill);
            canvas.DrawPath(_arrow, _stroke);
            canvas.Restore();
        }
    }
    public string? TryGetForegroundPackage()
    {
        try
        {
            var root = RootInActiveWindow;
            if (root == null) return null;
            try
            {
                return AndroidA11yNodes.PackageOf(root);
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(root);
            }
        }
        catch
        {
            return null;
        }
    }

    public (int W, int H) GetScreenPixels()
    {
        RefreshScreenSize();
        return (_screenW, _screenH);
    }

    /// <summary>当前显示旋转：0 / 90 / 180 / 270（度）。失败为 0。</summary>
    public int GetDisplayRotationDegrees()
    {
        try
        {
            _wm ??= GetSystemService(WindowService) as IWindowManager;
            global::Android.Views.Display? display = null;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                display = Display;
            display ??= _wm?.DefaultDisplay;
            if (display == null) return 0;
            var rot = display.Rotation;
            return rot switch
            {
                SurfaceOrientation.Rotation0 => 0,
                SurfaceOrientation.Rotation90 => 90,
                SurfaceOrientation.Rotation180 => 180,
                SurfaceOrientation.Rotation270 => 270,
                _ => 0
            };
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 系统 UI 朝向是否横屏。优先 Configuration.Orientation，
    /// 避免 GetRealSize 滞后时把竖屏误判成横屏（从而误用横屏 OCR 区）。
    /// </summary>
    public bool? GetUiIsLandscape()
    {
        try
        {
            var orient = Resources?.Configuration?.Orientation;
            if (orient == ResOrientation.Landscape) return true;
            if (orient == ResOrientation.Portrait) return false;
        }
        catch { /* ignore */ }

        RefreshScreenSize();
        if (_screenW > 0 && _screenH > 0)
            return ProgramRegionKeys.IsLandscape(_screenW, _screenH);
        return null;
    }

    public bool ContainsVisibleText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        // 走与 ContainsAnyVisibleText 同一套「先活动窗口、带节点预算」的遍历：
        // 原来的 FindFirstNodeByText 每次都是无限预算全树查找，脚本高频调用时无障碍 IPC 会被打满
        return ContainsAnyVisibleText([text]);
    }

    /// <summary>
    /// 一次树遍历判断是否命中任一文案。脚本有多条提示词（如 7 条「上滑继续观看」变体）时，
    /// 逐条调用 <see cref="ContainsVisibleText"/> 等于每轮 7 次全树查找，长期高频会把无障碍 IPC 打满。
    /// </summary>
    public bool ContainsAnyVisibleText(IReadOnlyList<string> texts)
    {
        if (texts == null || texts.Count == 0) return false;
        var keys = new List<string>(texts.Count);
        foreach (var t in texts)
        {
            if (!string.IsNullOrWhiteSpace(t))
                keys.Add(t.Trim());
        }
        if (keys.Count == 0) return false;
        var arr = keys.Distinct(StringComparer.Ordinal).ToArray();

        try
        {
            // 先看活动窗口（脚本判的就是前台 App），命中即返回；
            // 原实现把全部窗口遍历一遍再遍历活动窗口，等于每轮白走两遍全树。
            var active = RootInActiveWindow;
            var activeWindowId = int.MinValue;
            if (active != null)
            {
                try
                {
                    activeWindowId = active.WindowId;
                    if (ContainsAnyInTree(active, arr)) return true;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(active);
                }
            }

            // 活动窗口没命中：补查浮层窗口（广告条/提示条常独立成窗）
            try
            {
                var windows = Windows;
                if (windows != null)
                {
                    foreach (var window in windows)
                    {
                        if (window == null) continue;
                        try
                        {
                            if (window.Id == activeWindowId) continue;
                            var root = window.Root;
                            if (root == null) continue;
                            try
                            {
                                if (ContainsAnyInTree(root, arr)) return true;
                            }
                            finally
                            {
                                AndroidA11yNodes.RecycleQuiet(root);
                            }
                        }
                        finally
                        {
                            AndroidA11yNodes.RecycleQuiet(window);
                        }
                    }
                }
            }
            catch { /* 部分系统读窗口列表会抛 */ }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsAnyInTree(AccessibilityNodeInfo root, string[] keys)
    {
        // 现在每轮只走一次活动窗口（原来是「全部窗口 + 活动窗口」两遍），预算按单树给即可
        var budget = A11yWalkBudgetNodes;
        return ContainsAnyInTreeCore(root, keys, ref budget, 0);
    }

    private static bool ContainsAnyInTreeCore(
        AccessibilityNodeInfo node, string[] keys, ref int budget, int depth)
    {
        if (budget-- <= 0 || depth > 60) return false;
        try
        {
            var t = AndroidA11yNodes.TextOf(node);
            var d = AndroidA11yNodes.DescOf(node);
            foreach (var k in keys)
            {
                if ((!string.IsNullOrEmpty(t) && t.Contains(k, StringComparison.Ordinal))
                    || (!string.IsNullOrEmpty(d) && d.Contains(k, StringComparison.Ordinal)))
                    return true;
            }

            var childCount = node.ChildCount;
            for (var i = 0; i < childCount; i++)
            {
                if (budget <= 0) return false;
                var child = node.GetChild(i);
                if (child == null) continue;
                try
                {
                    if (ContainsAnyInTreeCore(child, keys, ref budget, depth + 1)) return true;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(child);
                }
            }
        }
        catch { /* ignore */ }
        return false;
    }

    public List<string> CollectVisibleTexts(int max)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var limit = Math.Clamp(max, 1, 200);
        try
        {
            try
            {
                var windows = Windows;
                if (windows != null)
                {
                    foreach (var window in windows)
                    {
                        if (window == null) continue;
                        try
                        {
                            var root = window.Root;
                            if (root == null) continue;
                            try { WalkTexts(root, list, seen, limit); }
                            finally
                            {
                                AndroidA11yNodes.RecycleQuiet(root);
                            }
                        }
                        finally
                        {
                            AndroidA11yNodes.RecycleQuiet(window);
                        }
                        if (list.Count >= limit) return list;
                    }
                }
            }
            catch { /* ignore */ }

            if (list.Count == 0)
            {
                var root = RootInActiveWindow;
                if (root == null) return list;
                try { WalkTexts(root, list, seen, limit); }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(root);
                }
            }
        }
        catch { /* ignore */ }
        return list;
    }

    public bool TryTapText(string text)
    {
        if (!FindFirstNodeByText(text, out var node) || node == null)
            return false;
        try
        {
            if (TryGetBounds(node, out var r) && r.Width() > 0 && r.Height() > 0)
            {
                var cx = r.CenterX();
                var cy = r.CenterY();
                return RunOnUi(() =>
                {
                    DispatchTap(cx, cy);
                    return true;
                });
            }

            // 无 bounds 时尝试无障碍 Click
            return RunOnUi(() => node.PerformAction(global::Android.Views.Accessibility.Action.Click));
        }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool TryTapNormalized(double nx, double ny)
    {
        RefreshScreenSize();
        var x = (float)(Math.Clamp(nx, 0, 1) * Math.Max(_screenW - 1, 1));
        var y = (float)(Math.Clamp(ny, 0, 1) * Math.Max(_screenH - 1, 1));
        return RunOnUi(() =>
        {
            DispatchTap(x, y);
            return true;
        });
    }

    public bool TrySwipeNormalized(double x1, double y1, double x2, double y2, int durationMs)
    {
        RefreshScreenSize();
        var a = (float)(Math.Clamp(x1, 0, 1) * Math.Max(_screenW - 1, 1));
        var b = (float)(Math.Clamp(y1, 0, 1) * Math.Max(_screenH - 1, 1));
        var c = (float)(Math.Clamp(x2, 0, 1) * Math.Max(_screenW - 1, 1));
        var d = (float)(Math.Clamp(y2, 0, 1) * Math.Max(_screenH - 1, 1));
        var ms = Math.Clamp(durationMs, 50, 3000);

        // 主线程不能 Wait 回调（会死锁），只能 fire-and-forget
        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
        {
            DispatchSwipe(a, b, c, d, ms);
            return true;
        }

        var done = new ManualResetEventSlim(false);
        // 回调可能在 binder 线程；用数组盒避免可见性问题
        var box = new[] { false };
        _ui.Post(() =>
        {
            try
            {
                var path = new Path();
                path.MoveTo(a, b);
                path.LineTo(c, d);
                var stroke = new GestureDescription.StrokeDescription(path, 0, ms);
                var builder = new GestureDescription.Builder();
                builder.AddStroke(stroke);
                var gesture = builder.Build();
                if (gesture == null)
                {
                    done.Set();
                    return;
                }

                var accepted = DispatchGesture(
                    gesture,
                    new SwipeGestureCallback(ok =>
                    {
                        box[0] = ok;
                        done.Set();
                    }),
                    null);
                if (!accepted)
                    done.Set();
            }
            catch
            {
                box[0] = false;
                done.Set();
            }
        });

        if (!done.Wait(ms + 2500))
            return false;
        return box[0];
    }

    public bool TryGlobalBack()
        => RunOnUi(() => PerformGlobalAction(GlobalAction.Back));

    public bool TryGlobalHome()
        => RunOnUi(() => PerformGlobalAction(GlobalAction.Home));

    public bool TryGlobalRecents()
        => RunOnUi(() => PerformGlobalAction(GlobalAction.Recents));

    public bool TryGlobalNotifications()
        => RunOnUi(() => PerformGlobalAction(GlobalAction.Notifications));

    public bool TryGlobalQuickSettings()
    {
        try
        {
            return RunOnUi(() => PerformGlobalAction(GlobalAction.QuickSettings));
        }
        catch
        {
            return false;
        }
    }

    public bool TryGlobalLockScreen()
    {
        try
        {
            // Android 9+：LockScreen = 8
            return RunOnUi(() => PerformGlobalAction((GlobalAction)8));
        }
        catch
        {
            return false;
        }
    }

    public bool TryGlobalTakeScreenshot()
    {
        try
        {
            // Android 9+：TakeScreenshot = 9
            return RunOnUi(() => PerformGlobalAction((GlobalAction)9));
        }
        catch
        {
            return false;
        }
    }

    public bool ContainsViewId(string viewId)
    {
        if (string.IsNullOrWhiteSpace(viewId)) return false;
        if (!FindFirstNodeByViewId(viewId, out var node) || node == null)
            return false;
        try { return true; }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool ContainsDesc(string desc)
    {
        if (string.IsNullOrWhiteSpace(desc)) return false;
        if (!FindFirstNodeByDesc(desc, out var node) || node == null)
            return false;
        try { return true; }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public int[]? FindTextBounds(string text)
    {
        if (!FindFirstNodeByText(text, out var node) || node == null)
            return null;
        try
        {
            if (!TryGetBounds(node, out var r) || r.Width() <= 0 || r.Height() <= 0)
                return null;
            return [r.Left, r.Top, r.Right, r.Bottom];
        }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool TryLongPressText(string text, int durationMs)
    {
        if (!FindFirstNodeByText(text, out var node) || node == null)
            return false;
        try
        {
            if (TryGetBounds(node, out var r) && r.Width() > 0 && r.Height() > 0)
                return TryLongPressPx(r.CenterX(), r.CenterY(), durationMs);
            return RunOnUi(() => node.PerformAction(global::Android.Views.Accessibility.Action.LongClick));
        }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool TryTapViewId(string viewId)
    {
        if (!FindFirstNodeByViewId(viewId, out var node) || node == null)
            return false;
        try { return TapNodeCenter(node); }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool TryTapDesc(string desc)
    {
        if (!FindFirstNodeByDesc(desc, out var node) || node == null)
            return false;
        try { return TapNodeCenter(node); }
        finally
        {
            AndroidA11yNodes.RecycleQuiet(node);
        }
    }

    public bool TryTapPx(int x, int y)
    {
        RefreshScreenSize();
        var px = Math.Clamp(x, 0, Math.Max(_screenW - 1, 0));
        var py = Math.Clamp(y, 0, Math.Max(_screenH - 1, 0));
        return RunOnUi(() =>
        {
            DispatchTap(px, py);
            return true;
        });
    }

    public bool TryDoubleTapNormalized(double nx, double ny)
    {
        RefreshScreenSize();
        var x = (float)(Math.Clamp(nx, 0, 1) * Math.Max(_screenW - 1, 1));
        var y = (float)(Math.Clamp(ny, 0, 1) * Math.Max(_screenH - 1, 1));
        return RunOnUi(() =>
        {
            DispatchTap(x, y);
            Thread.Sleep(80);
            DispatchTap(x, y);
            return true;
        });
    }

    public bool TryLongPressNormalized(double nx, double ny, int durationMs)
    {
        RefreshScreenSize();
        var x = (int)(Math.Clamp(nx, 0, 1) * Math.Max(_screenW - 1, 1));
        var y = (int)(Math.Clamp(ny, 0, 1) * Math.Max(_screenH - 1, 1));
        return TryLongPressPx(x, y, durationMs);
    }

    public bool TryLongPressPx(int x, int y, int durationMs)
    {
        var ms = Math.Clamp(durationMs <= 0 ? 700 : durationMs, 200, 5000);
        return RunOnUi(() =>
        {
            var path = new Path();
            path.MoveTo(x, y);
            var stroke = new GestureDescription.StrokeDescription(path, 0, ms);
            var builder = new GestureDescription.Builder();
            builder.AddStroke(stroke);
            var gesture = builder.Build();
            if (gesture == null) return false;
            return DispatchGesture(gesture, null, null);
        });
    }

    public bool TryScrollForward()
    {
        if (TryPerformScroll(global::Android.Views.Accessibility.Action.ScrollForward))
            return true;
        // 兜底：上滑
        return TrySwipeNormalized(0.5, 0.72, 0.5, 0.28, 320);
    }

    public bool TryScrollBackward()
    {
        if (TryPerformScroll(global::Android.Views.Accessibility.Action.ScrollBackward))
            return true;
        return TrySwipeNormalized(0.5, 0.28, 0.5, 0.72, 320);
    }

    public bool WaitForText(string text, int timeoutMs, int pollMs)
        => WaitForTextAsync(text, timeoutMs, pollMs).GetAwaiter().GetResult();

    public bool WaitTextGone(string text, int timeoutMs, int pollMs)
        => WaitTextGoneAsync(text, timeoutMs, pollMs).GetAwaiter().GetResult();

    /// <summary>异步等待可见文字。超时上限收到 30s，避免一次调用把线程占住两分钟。</summary>
    public async Task<bool> WaitForTextAsync(string text, int timeoutMs, int pollMs,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var timeout = Math.Clamp(timeoutMs, 100, 30_000);
        var poll = Math.Clamp(pollMs, 120, 2000);
        var end = System.Environment.TickCount64 + timeout;
        while (System.Environment.TickCount64 < end)
        {
            if (ct.IsCancellationRequested) return false;
            if (ContainsVisibleText(text))
                return true;
            await Task.Delay(poll, ct).ConfigureAwait(false);
        }
        return ContainsVisibleText(text);
    }

    /// <summary>异步等待文字消失；语义同 <see cref="WaitForTextAsync"/>。</summary>
    public async Task<bool> WaitTextGoneAsync(string text, int timeoutMs, int pollMs,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var timeout = Math.Clamp(timeoutMs, 100, 30_000);
        var poll = Math.Clamp(pollMs, 120, 2000);
        var end = System.Environment.TickCount64 + timeout;
        while (System.Environment.TickCount64 < end)
        {
            if (ct.IsCancellationRequested) return false;
            if (!ContainsVisibleText(text))
                return true;
            await Task.Delay(poll, ct).ConfigureAwait(false);
        }
        return !ContainsVisibleText(text);
    }

    public bool TryInputText(string text)
    {
        text ??= "";
        return RunOnUi(() =>
        {
            var node = FindEditable();
            if (node == null) return false;
            try
            {
                node.PerformAction(global::Android.Views.Accessibility.Action.Focus);
                return SetText(node, text);
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(node);
            }
        });
    }

    public bool TryClearInput()
        => TryInputText("");

    public bool TryEnter()
    {
        return RunOnUi(() =>
        {
            var node = FindEditable();
            if (node == null) return false;
            try
            {
                // ACTION_IME_ENTER
                if (node.PerformAction((global::Android.Views.Accessibility.Action)0x00200000))
                    return true;
                return node.PerformAction(global::Android.Views.Accessibility.Action.Click);
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(node);
            }
        });
    }

    private bool TapNodeCenter(AccessibilityNodeInfo node)
    {
        if (TryGetBounds(node, out var r) && r.Width() > 0 && r.Height() > 0)
        {
            return RunOnUi(() =>
            {
                DispatchTap(r.CenterX(), r.CenterY());
                return true;
            });
        }

        return RunOnUi(() => node.PerformAction(global::Android.Views.Accessibility.Action.Click));
    }

    private bool TryPerformScroll(global::Android.Views.Accessibility.Action action)
    {
        try
        {
            var root = RootInActiveWindow;
            if (root == null) return false;
            try
            {
                var scrollable = FindScrollable(root);
                if (scrollable == null) return false;
                try
                {
                    return RunOnUi(() => scrollable.PerformAction(action));
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(scrollable);
                }
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(root);
            }
        }
        catch
        {
            return false;
        }
    }

    private static AccessibilityNodeInfo? FindScrollable(AccessibilityNodeInfo node)
    {
        try
        {
            if (node.Scrollable)
                return AndroidA11yNodes.ObtainCopy(node);
            var childCount = node.ChildCount;
            for (var i = 0; i < childCount; i++)
            {
                var child = node.GetChild(i);
                if (child == null) continue;
                try
                {
                    var hit = FindScrollable(child);
                    if (hit != null) return hit;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(child);
                }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private bool FindFirstNodeByViewId(string viewId, out AccessibilityNodeInfo? found)
    {
        found = null;
        if (string.IsNullOrWhiteSpace(viewId)) return false;
        try
        {
            var root = RootInActiveWindow;
            if (root == null) return false;
            try
            {
                var hits = root.FindAccessibilityNodeInfosByViewId(viewId);
                if (hits == null) return false;
                foreach (var n in hits)
                {
                    if (n == null) continue;
                    if (found == null) found = n;
                    else AndroidA11yNodes.RecycleQuiet(n);
                }
                return found != null;
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(root);
            }
        }
        catch
        {
            found = null;
            return false;
        }
    }

    private bool FindFirstNodeByDesc(string desc, out AccessibilityNodeInfo? found)
    {
        found = null;
        if (string.IsNullOrWhiteSpace(desc)) return false;
        try
        {
            var root = RootInActiveWindow;
            if (root == null) return false;
            try
            {
                found = FindNodeByDescContains(root, desc);
                return found != null;
            }
            finally
            {
                AndroidA11yNodes.RecycleQuiet(root);
            }
        }
        catch
        {
            found = null;
            return false;
        }
    }

    private static AccessibilityNodeInfo? FindNodeByDescContains(AccessibilityNodeInfo node, string desc)
    {
        try
        {
            var d = AndroidA11yNodes.DescOf(node);
            if (!string.IsNullOrEmpty(d) && d.Contains(desc, StringComparison.Ordinal))
                return AndroidA11yNodes.ObtainCopy(node);

            var childCount = node.ChildCount;
            for (var i = 0; i < childCount; i++)
            {
                var child = node.GetChild(i);
                if (child == null) continue;
                try
                {
                    var hit = FindNodeByDescContains(child, desc);
                    if (hit != null) return hit;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(child);
                }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private bool FindFirstNodeByText(string text, out AccessibilityNodeInfo? found)
    {
        found = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            // 先查活动窗口（绝大多数命中都在这里），再补查浮层窗口，避免每轮白走两遍全树
            var active = RootInActiveWindow;
            var activeWindowId = int.MinValue;
            if (active != null)
            {
                try
                {
                    activeWindowId = active.WindowId;
                    if (TryFindTextInRoot(active, text, out found) && found != null)
                        return true;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(active);
                }
            }

            // 浮层/广告条常不在 ActiveWindow
            try
            {
                var windows = Windows;
                if (windows != null)
                {
                    foreach (var window in windows)
                    {
                        if (window == null) continue;
                        try
                        {
                            if (window.Id == activeWindowId) continue;
                            var root = window.Root;
                            if (root == null) continue;
                            try
                            {
                                if (TryFindTextInRoot(root, text, out found) && found != null)
                                    return true;
                            }
                            finally
                            {
                                AndroidA11yNodes.RecycleQuiet(root);
                            }
                        }
                        finally
                        {
                            AndroidA11yNodes.RecycleQuiet(window);
                        }
                    }
                }
            }
            catch { /* 部分系统读窗口列表会抛 */ }

            return false;
        }
        catch
        {
            found = null;
            return false;
        }
    }

    private static bool TryFindTextInRoot(AccessibilityNodeInfo root, string text, out AccessibilityNodeInfo? found)
    {
        found = null;
        var hits = root.FindAccessibilityNodeInfosByText(text);
        if (hits != null)
        {
            foreach (var n in hits)
            {
                if (n == null) continue;
                if (found == null)
                    found = n;
                else
                    AndroidA11yNodes.RecycleQuiet(n);
            }
            if (found != null) return true;
        }

        found = FindNodeContains(root, text);
        return found != null;
    }

    // 单次文本查找的节点访问预算：短剧列表/详情页节点可达数千，
    // 脚本 7 条 hint 每轮各遍历一次全树会把无障碍 IPC 打满（长期运行后整机输入变钝）
    private const int A11yWalkBudgetNodes = 1200;

    private static AccessibilityNodeInfo? FindNodeContains(AccessibilityNodeInfo node, string text)
    {
        var budget = A11yWalkBudgetNodes;
        return FindNodeContainsCore(node, text, ref budget);
    }

    private static AccessibilityNodeInfo? FindNodeContainsCore(
        AccessibilityNodeInfo node, string text, ref int budget)
    {
        if (budget-- <= 0) return null;
        try
        {
            var t = AndroidA11yNodes.TextOf(node);
            var d = AndroidA11yNodes.DescOf(node);
            if ((!string.IsNullOrEmpty(t) && t.Contains(text, StringComparison.Ordinal))
                || (!string.IsNullOrEmpty(d) && d.Contains(text, StringComparison.Ordinal)))
                return AndroidA11yNodes.ObtainCopy(node);

            var childCount = node.ChildCount;
            for (var i = 0; i < childCount; i++)
            {
                if (budget <= 0) return null;
                var child = node.GetChild(i);
                if (child == null) continue;
                try
                {
                    var hit = FindNodeContainsCore(child, text, ref budget);
                    if (hit != null) return hit;
                }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(child);
                }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private static void WalkTexts(
        AccessibilityNodeInfo node, List<string> list, HashSet<string> seen, int max)
    {
        if (list.Count >= max) return;
        try
        {
            void Add(string? s)
            {
                if (string.IsNullOrWhiteSpace(s)) return;
                s = s.Trim();
                if (s.Length == 0 || s.Length > 120) return;
                if (seen.Add(s))
                    list.Add(s);
            }

            Add(AndroidA11yNodes.TextOf(node));
            Add(AndroidA11yNodes.DescOf(node));

            for (var i = 0; i < node.ChildCount && list.Count < max; i++)
            {
                var child = node.GetChild(i);
                if (child == null) continue;
                try { WalkTexts(child, list, seen, max); }
                finally
                {
                    AndroidA11yNodes.RecycleQuiet(child);
                }
            }
        }
        catch { /* ignore */ }
    }

    private bool RunOnUi(Func<bool> action)
    {
        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
            return action();

        var done = new ManualResetEventSlim(false);
        var ok = false;
        _ui.Post(() =>
        {
            try { ok = action(); }
            catch { ok = false; }
            finally { done.Set(); }
        });
        return done.Wait(5000) && ok;
    }

    private static bool TryGetBounds(AccessibilityNodeInfo node, out global::Android.Graphics.Rect rect)
    {
        rect = new global::Android.Graphics.Rect();
        try
        {
            node.GetBoundsInScreen(rect);
            return true;
        }
        catch
        {
            return false;
        }
    }
    private readonly object _debugRectGate = new();
    private int _debugRectSeq;
    private readonly Dictionary<string, DebugRectSlot> _debugSlots = new(StringComparer.Ordinal);
    /// <summary>常驻框的归一化规格；旋转后用新屏尺寸重放，避免仍画旧像素。</summary>
    private readonly Dictionary<string, DebugRectSpec> _debugSpecs = new(StringComparer.Ordinal);
    private Context? _debugRectWindowCtx;
    private string? _debugRectLastError;
    private int _debugRectCtxScreenW;
    private int _debugRectCtxScreenH;

    private sealed class DebugRectSpec
    {
        public double X;
        public double Y;
        public double W;
        public double H;
        public uint Argb;
    }

    private sealed class DebugRectSlot
    {
        public required View View;
        public required IWindowManager Wm;
        public int ExpireSeq;
        // 复用所需：窗口类型/布局上限/视图内容尺寸（DebugRectView 的描边几何在构造时固定）
        public WindowManagerTypes Type;
        public bool NoLimits;
        public int ContentW;
        public int ContentH;
        public int Pad;
    }

    /// <summary>旋转后丢弃 createWindowContext，避免仍按旧朝向加窗。</summary>
    private void InvalidateDebugOverlayContext()
    {
        try { _debugRectWindowCtx?.Dispose(); } catch { /* ignore */ }
        _debugRectWindowCtx = null;
        _debugRectCtxScreenW = 0;
        _debugRectCtxScreenH = 0;
    }

    /// <summary>
    /// 在屏幕上描边矩形，持续 <paramref name="durationMs"/> 后自动移除（槽位 <c>_draw</c>）。
    /// </summary>
    public bool TryDrawRect(int left, int top, int right, int bottom, uint argb, int durationMs)
        => TryUpsertDebugRectPixels("_draw", left, top, right, bottom, argb, durationMs, storeSpec: false);

    /// <summary>持久调试框（像素）；内部转成归一化后存储，便于旋转重放。</summary>
    public bool TrySetDebugRect(string id, int left, int top, int right, int bottom, uint argb)
    {
        id = string.IsNullOrWhiteSpace(id) ? "default" : id.Trim();
        RefreshScreenSize();
        var sw = Math.Max(_screenW, 1);
        var sh = Math.Max(_screenH, 1);
        var nr = NormRect.FromPixels(left, top, right, bottom, sw, sh);
        return TrySetDebugRectNorm(id, nr.X, nr.Y, nr.W, nr.H, argb);
    }

    /// <summary>持久调试框（归一化 0..1）；旋转后由 <see cref="RelayoutDebugRects"/> 按新屏重画。</summary>
    public bool TrySetDebugRectNorm(string id, double x, double y, double w, double h, uint argb)
    {
        id = string.IsNullOrWhiteSpace(id) ? "default" : id.Trim();
        var nr = new NormRect(x, y, w, h);
        if (nr.IsEmpty)
        {
            LogDrawRectFail("无效归一化矩形");
            return false;
        }

        lock (_debugRectGate)
        {
            _debugSpecs[id] = new DebugRectSpec
            {
                X = nr.X,
                Y = nr.Y,
                W = nr.W,
                H = nr.H,
                Argb = argb
            };
        }

        RefreshScreenSize();
        var (l, t, r, b) = nr.ToPixels(_screenW, _screenH);
        return TryUpsertDebugRectPixels(id, l, t, r, b, argb, durationMs: 0, storeSpec: false);
    }

    /// <summary>清除指定 id；id 为空则清除全部调试框与规格。</summary>
    public bool TryClearDebugRect(string? id = null)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Work()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    ClearAllDebugSlots_NoPost();
                    lock (_debugRectGate)
                        _debugSpecs.Clear();
                }
                else
                {
                    var key = id.Trim();
                    RemoveDebugSlot_NoPost(key);
                    lock (_debugRectGate)
                        _debugSpecs.Remove(key);
                }
                tcs.TrySetResult(true);
            }
            catch
            {
                tcs.TrySetResult(false);
            }
        }

        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
            Work();
        else
        {
            _ui.Post(Work);
            if (!tcs.Task.Wait(TimeSpan.FromSeconds(2)))
                return false;
        }

        return tcs.Task.IsCompletedSuccessfully && tcs.Task.Result;
    }

    /// <summary>
    /// 旋转后：按已存归一化规格用最新屏尺寸重画常驻框。
    /// 横竖切换时规格由脚本换成另一套键后再 Set；此处只负责「同套键、新像素」。
    /// </summary>
    public void RelayoutDebugRects()
    {
        void Work()
        {
            try
            {
                RefreshScreenSize();
                InvalidateDebugOverlayContext();
                ClearAllDebugSlots_NoPost();

                List<KeyValuePair<string, DebugRectSpec>> specs;
                lock (_debugRectGate)
                    specs = _debugSpecs.ToList();

                foreach (var (id, spec) in specs)
                {
                    var nr = new NormRect(spec.X, spec.Y, spec.W, spec.H);
                    if (nr.IsEmpty) continue;
                    var (l, t, r, b) = nr.ToPixels(_screenW, _screenH);
                    TryUpsertDebugRectPixels(id, l, t, r, b, spec.Argb, durationMs: 0, storeSpec: false);
                }

                Log.Info("FlyScreen", $"DebugRect relayout {_screenW}x{_screenH} count={specs.Count}");
            }
            catch (Exception ex)
            {
                Log.Warn("FlyScreen", "DebugRect relayout: " + ex.Message);
            }
        }

        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
            Work();
        else
            _ui.Post(Work);
    }

    /// <summary>横竖切换时丢掉旧规格（Portrait/Landscape 键不同），避免用竖屏比例画在横屏上。</summary>
    public void ClearDebugRectSpecsOnly()
    {
        lock (_debugRectGate)
            _debugSpecs.Clear();
    }

    private bool TryUpsertDebugRectPixels(
        string id, int left, int top, int right, int bottom, uint argb, int durationMs, bool storeSpec)
    {
        var l = Math.Min(left, right);
        var t = Math.Min(top, bottom);
        var r = Math.Max(left, right);
        var b = Math.Max(top, bottom);
        if (r <= l || b <= t)
        {
            LogDrawRectFail("无效矩形");
            return false;
        }

        var persist = durationMs <= 0;
        var ms = persist ? 0 : Math.Clamp(durationMs, 50, 60_000);
        var a = (byte)((argb >> 24) & 0xFF);
        var rr = (byte)((argb >> 16) & 0xFF);
        var g = (byte)((argb >> 8) & 0xFF);
        var bl = (byte)(argb & 0xFF);
        if (a == 0) a = 0xFF;
        var color = Color.Argb(a, rr, g, bl);

        if (storeSpec && persist)
        {
            RefreshScreenSize();
            var nr = NormRect.FromPixels(l, t, r, b, Math.Max(_screenW, 1), Math.Max(_screenH, 1));
            lock (_debugRectGate)
            {
                _debugSpecs[id] = new DebugRectSpec
                {
                    X = nr.X, Y = nr.Y, W = nr.W, H = nr.H, Argb = argb
                };
            }
        }

        int expireSeq;
        lock (_debugRectGate)
            expireSeq = ++_debugRectSeq;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Show()
        {
            try
            {
                RefreshScreenSize();
                if (_debugRectCtxScreenW > 0 && _debugRectCtxScreenH > 0
                    && (_debugRectCtxScreenW != _screenW || _debugRectCtxScreenH != _screenH))
                {
                    InvalidateDebugOverlayContext();
                    ClearAllDebugSlots_NoPost();
                }

                var density = Resources?.DisplayMetrics?.Density ?? 2f;
                var stroke = Math.Max(8f, density * 5f);
                var pad = Math.Max(16, (int)Math.Ceiling(stroke + 4));
                var contentW = r - l;
                var contentH = b - t;

                // 同 id、同区域：只更新布局与可见性，不再 RemoveView + 新建 View + AddView。
                // 原实现每轮都重建 overlay 窗口（脚本 1s 级重画），长期运行会让 WindowManager
                // 与主线程合成负担持续累积，最终整个界面点不动。
                if (TryReuseDebugSlot(id, l, t, r, b, pad, contentW, contentH, expireSeq, persist, ms))
                {
                    var reuseMsg = $"DrawRect[{id}] reuse {_screenW}x{_screenH} ({l},{t})-({r},{b}) {(persist ? "persist" : ms + "ms")}";
                    AppLog.Info(reuseMsg);
                    try { Console.WriteLine(reuseMsg); } catch { /* ignore */ }
                    tcs.TrySetResult(true);
                    return;
                }

                RemoveDebugSlot_NoPost(id);

                if (!TryAddDebugRectLayers(id, l, t, r, b, color, stroke, out var view, out var wm))
                {
                    var canDraw = SafeCanDrawOverlays();
                    var detail = string.IsNullOrEmpty(_debugRectLastError)
                        ? "加窗失败"
                        : _debugRectLastError;
                    LogDrawRectFail($"{detail}; canDrawOverlays={canDraw}; screen={_screenW}x{_screenH}");
                    try { view?.Dispose(); } catch { /* ignore */ }
                    tcs.TrySetResult(false);
                    return;
                }

                lock (_debugRectGate)
                {
                    _debugSlots[id] = new DebugRectSlot
                    {
                        View = view,
                        Wm = wm,
                        ExpireSeq = expireSeq,
                        Type = _overlayType,
                        NoLimits = _overlayType == WindowManagerTypes.ApplicationOverlay,
                        ContentW = contentW,
                        ContentH = contentH,
                        Pad = pad
                    };
                }

                ScheduleDebugRectExpiry(id, expireSeq, persist, ms);

                var okMsg = $"DrawRect[{id}] ok {_screenW}x{_screenH} ({l},{t})-({r},{b}) {(persist ? "persist" : ms + "ms")} type={_overlayType}";
                AppLog.Info(okMsg);
                try { Console.WriteLine(okMsg); } catch { /* ignore */ }
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                _debugRectLastError = ex.Message;
                LogDrawRectFail("异常: " + ex.Message);
                tcs.TrySetResult(false);
            }
        }

        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
            Show();
        else
        {
            _ui.Post(Show);
            if (!tcs.Task.Wait(TimeSpan.FromSeconds(3)))
            {
                LogDrawRectFail("主线程加窗超时（3s）");
                return false;
            }
        }

        return tcs.Task.IsCompletedSuccessfully && tcs.Task.Result;
    }

    /// <summary>同 id、同区域时复用既有 overlay 窗口：只 UpdateViewLayout + 置可见。</summary>
    private bool TryReuseDebugSlot(
        string id, int l, int t, int r, int b, int pad, int contentW, int contentH,
        int expireSeq, bool persist, int ms)
    {
        lock (_debugRectGate)
        {
            if (!_debugSlots.TryGetValue(id, out var slot))
                return false;
            // 描边几何在 DebugRectView 构造时固定，尺寸不同只能重建
            if (slot.ContentW != contentW || slot.ContentH != contentH || slot.Pad != pad)
                return false;
            if (slot.View == null || slot.View.Handle == IntPtr.Zero)
            {
                _debugSlots.Remove(id);
                return false;
            }

            try
            {
                var lp = BuildDebugLp(slot.Type, slot.NoLimits, l, t, r, b, pad);
                slot.Wm.UpdateViewLayout(slot.View, lp);
                slot.View.Visibility = ViewStates.Visible;
                slot.ExpireSeq = expireSeq;
            }
            catch (Exception ex)
            {
                _debugRectLastError = "复用失败: " + ex.Message;
                return false;
            }
        }

        ScheduleDebugRectExpiry(id, expireSeq, persist, ms);
        return true;
    }

    /// <summary>到期移除（持久框 durationMs&lt;=0 不排）；seq 已变说明被新一轮重画，跳过。</summary>
    private void ScheduleDebugRectExpiry(string id, int expireSeq, bool persist, int ms)
    {
        if (persist) return;
        var seq = expireSeq;
        var slotId = id;
        _ui.PostDelayed(() =>
        {
            lock (_debugRectGate)
            {
                if (!_debugSlots.TryGetValue(slotId, out var slot) || slot.ExpireSeq != seq)
                    return;
                _debugSlots.Remove(slotId);
                try { slot.Wm.RemoveView(slot.View); } catch { /* ignore */ }
                try { slot.View.Dispose(); } catch { /* ignore */ }
            }
        }, ms);
    }

    private static void LogDrawRectFail(string detail)
    {
        Log.Warn("FlyScreen", "DrawRect: " + detail);
        try { AppLog.Warn("DrawRect 失败：" + detail); } catch { /* ignore */ }
        try { Console.WriteLine("DrawRect 失败：" + detail); } catch { /* ignore */ }
    }

    private bool SafeCanDrawOverlays()
    {
        try
        {
            return OperatingSystem.IsAndroidVersionAtLeast(23)
                && global::Android.Provider.Settings.CanDrawOverlays(this);
        }
        catch
        {
            return false;
        }
    }

    private void RemoveDebugSlot_NoPost(string id)
    {
        DebugRectSlot? old;
        lock (_debugRectGate)
        {
            if (!_debugSlots.Remove(id, out old))
                return;
        }
        try { old.Wm.RemoveView(old.View); } catch { /* ignore */ }
        try { old.View.Dispose(); } catch { /* ignore */ }
    }

    private void ClearAllDebugSlots_NoPost()
    {
        List<DebugRectSlot> all;
        lock (_debugRectGate)
        {
            all = _debugSlots.Values.ToList();
            _debugSlots.Clear();
            _debugRectSeq++;
        }
        foreach (var slot in all)
        {
            try { slot.Wm.RemoveView(slot.View); } catch { /* ignore */ }
            try { slot.View.Dispose(); } catch { /* ignore */ }
        }
    }

    private static string CaptionForDebugId(string id) => id switch
    {
        "ocr" => "识别区",
        "action" => "操作区",
        _ => id
    };

    private bool TryAddDebugRectLayers(
        string id, int l, int t, int r, int b,
        Color color, float stroke,
        out View view, out IWindowManager wm)
    {
        view = null!;
        wm = null!;
        _debugRectLastError = null;
        var errors = new List<string>(4);
        var caption = CaptionForDebugId(id);
        // 描边外扩，避免线宽被窗裁切；窗只覆盖矩形一带，避免全屏层吞触摸
        var pad = Math.Max(16, (int)Math.Ceiling(stroke + 4));

        _wm ??= GetSystemService(WindowService) as IWindowManager;
        if (_wm != null)
        {
            var a11yView = new DebugRectView(this, r - l, b - t, pad, color, stroke, caption);
            var a11yLp = BuildDebugLp(
                WindowManagerTypes.AccessibilityOverlay,
                layoutNoLimits: false,
                l, t, r, b, pad);
            try
            {
                a11yView.Clickable = false;
                a11yView.Focusable = false;
                a11yView.ImportantForAccessibility = ImportantForAccessibility.No;
                _wm.AddView(a11yView, a11yLp);
                _overlayType = WindowManagerTypes.AccessibilityOverlay;
                view = a11yView;
                wm = _wm;
                Log.Info("FlyScreen", "DrawRect ok type=AccessibilityOverlay");
                return true;
            }
            catch (Exception ex)
            {
                errors.Add($"AccessibilityOverlay: {ex.Message}");
                Log.Warn("FlyScreen", $"DrawRect add AccessibilityOverlay: {ex.Message}");
                try { _wm.RemoveView(a11yView); } catch { /* 未加上 */ }
                try { a11yView.Dispose(); } catch { /* ignore */ }
            }
        }
        else
        {
            errors.Add("AccessibilityOverlay: 无 WindowManager");
        }

        if (!SafeCanDrawOverlays())
        {
            errors.Add("ApplicationOverlay: 无「显示在其他应用上层」权限");
            _debugRectLastError = string.Join(" | ", errors);
            return false;
        }

        var overlayType = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? WindowManagerTypes.ApplicationOverlay
            : WindowManagerTypes.SystemAlert;
        var ctx = EnsureDebugOverlayContext((int)overlayType);
        var overlayWm = ctx != null ? ResolveDebugWindowManager(ctx) : null;
        if (ctx == null || overlayWm == null)
        {
            errors.Add("ApplicationOverlay: WindowContext/WM 为空");
            _debugRectLastError = string.Join(" | ", errors);
            return false;
        }

        var overlayView = new DebugRectView(ctx, r - l, b - t, pad, color, stroke, caption);
        var overlayLp = BuildDebugLp(overlayType, layoutNoLimits: true, l, t, r, b, pad);
        try
        {
            overlayView.Clickable = false;
            overlayView.Focusable = false;
            overlayView.ImportantForAccessibility = ImportantForAccessibility.No;
            overlayWm.AddView(overlayView, overlayLp);
            _overlayType = overlayType;
            view = overlayView;
            wm = overlayWm;
            Log.Info("FlyScreen", $"DrawRect ok type={overlayType}");
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"{overlayType}: {ex.Message}");
            Log.Warn("FlyScreen", $"DrawRect add {overlayType}: {ex.Message}");
            try { overlayWm.RemoveView(overlayView); } catch { /* 未加上 */ }
            try { overlayView.Dispose(); } catch { /* ignore */ }
        }

        _debugRectLastError = string.Join(" | ", errors);
        return false;
    }

    /// <summary>仅覆盖目标矩形（含描边 padding），禁止全屏 MATCH_PARENT（会挡触摸）。</summary>
    private WindowManagerLayoutParams BuildDebugLp(
        WindowManagerTypes type, bool layoutNoLimits,
        int l, int t, int r, int b, int pad)
    {
        var flags = WindowManagerFlags.NotFocusable
                    | WindowManagerFlags.NotTouchable
                    | WindowManagerFlags.NotTouchModal
                    | WindowManagerFlags.LayoutInScreen;
        if (layoutNoLimits)
            flags |= WindowManagerFlags.LayoutNoLimits;

        var x = Math.Max(0, l - pad);
        var y = Math.Max(0, t - pad);
        var w = Math.Max(1, (r - l) + pad * 2);
        var h = Math.Max(1, (b - t) + pad * 2);

        var lp = new WindowManagerLayoutParams(
            w,
            h,
            type,
            flags,
            Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
            X = x,
            Y = y,
            Width = w,
            Height = h,
            Alpha = 1f,
            Title = "FlyScreen.DebugRect"
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            lp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
        return lp;
    }

    private Context? EnsureDebugOverlayContext(int overlayType)
    {
        if (_debugRectWindowCtx != null)
            return _debugRectWindowCtx;
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            return this;

        try
        {
            var dmRaw = GetSystemService(DisplayService);
            var dm = dmRaw as DisplayManager ?? dmRaw?.JavaCast<DisplayManager>();
            var display = dm?.GetDisplay(global::Android.Views.Display.DefaultDisplay);
            if (display == null)
            {
                var displays = dm?.GetDisplays();
                if (displays is { Length: > 0 })
                    display = displays[0];
            }
            if (display == null)
                return null;

            var displayCtx = CreateDisplayContext(display);
            if (displayCtx == null)
                return null;

            _debugRectWindowCtx = displayCtx.CreateWindowContext(overlayType, null);
            _debugRectCtxScreenW = _screenW;
            _debugRectCtxScreenH = _screenH;
            return _debugRectWindowCtx;
        }
        catch (Exception ex)
        {
            Log.Warn("FlyScreen", "DrawRect window context: " + ex.Message);
            return null;
        }
    }

    private static IWindowManager? ResolveDebugWindowManager(Context ctx)
    {
        try
        {
            var raw = ctx.GetSystemService(WindowService);
            if (raw == null) return null;
            return raw as IWindowManager ?? raw.JavaCast<IWindowManager>();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>局部坐标描边：窗已定位到屏幕 (l,t)，内部从 pad 起画 contentW×contentH。</summary>
    private sealed class DebugRectView : View
    {
        private readonly Paint _stroke;
        private readonly Paint _corner;
        private readonly Paint _labelBg;
        private readonly Paint _labelFg;
        private readonly global::Android.Graphics.RectF _rect;
        private readonly float _strokeWidth;
        private readonly string _caption;

        public DebugRectView(
            Context context, int contentW, int contentH, int pad,
            Color color, float strokeWidth, string caption)
            : base(context)
        {
            _caption = caption ?? "";
            _strokeWidth = strokeWidth;
            var inset = strokeWidth * 0.5f;
            _rect = new global::Android.Graphics.RectF(
                pad + inset,
                pad + inset,
                pad + contentW - inset,
                pad + contentH - inset);
            _stroke = new Paint(PaintFlags.AntiAlias)
            {
                Color = color,
                StrokeWidth = strokeWidth
            };
            _stroke.SetStyle(Paint.Style.Stroke);
            _corner = new Paint(PaintFlags.AntiAlias)
            {
                Color = color,
                StrokeWidth = strokeWidth + 2f
            };
            _corner.SetStyle(Paint.Style.Stroke);
            _labelBg = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.Argb(0xCC, color.R, color.G, color.B)
            };
            _labelBg.SetStyle(Paint.Style.Fill);
            _labelFg = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.White,
                TextSize = Math.Max(28f, strokeWidth * 3.5f),
                FakeBoldText = true
            };
            SetWillNotDraw(false);
            ImportantForAccessibility = ImportantForAccessibility.No;
            SetLayerType(LayerType.Software, null);
            try { Elevation = 64f; } catch { /* ignore */ }
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            canvas.DrawRect(_rect, _stroke);

            var len = Math.Max(28f, _strokeWidth * 6f);
            float l = _rect.Left, t = _rect.Top, r = _rect.Right, b = _rect.Bottom;
            canvas.DrawLine(l, t, l + len, t, _corner);
            canvas.DrawLine(l, t, l, t + len, _corner);
            canvas.DrawLine(r, t, r - len, t, _corner);
            canvas.DrawLine(r, t, r, t + len, _corner);
            canvas.DrawLine(l, b, l + len, b, _corner);
            canvas.DrawLine(l, b, l, b - len, _corner);
            canvas.DrawLine(r, b, r - len, b, _corner);
            canvas.DrawLine(r, b, r, b - len, _corner);

            if (!string.IsNullOrEmpty(_caption))
            {
                var tw = _labelFg.MeasureText(_caption);
                var th = _labelFg.TextSize;
                var bx = l + 4;
                var by = t + 4;
                canvas.DrawRect(bx, by, bx + tw + 12, by + th + 8, _labelBg);
                canvas.DrawText(_caption, bx + 6, by + th, _labelFg);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stroke.Dispose();
                _corner.Dispose();
                _labelBg.Dispose();
                _labelFg.Dispose();
            }
            base.Dispose(disposing);
        }
    }
#if FLY_ENABLE_MLKIT
    private static readonly object OcrGate = new();
    private static ITextRecognizer? s_recognizer;
#endif
    private static long _lastOcrGeomLogMs;
    private static long _lastShotFailLogMs;

    // 短时复用截屏：脚本连调多次 Ocr 时避免触发 TakeScreenshot 间隔限制（否则横屏恒空）
    private readonly object _shotCacheGate = new();
    private Bitmap? _shotCache;
    private long _shotCacheAtMs;
    // 与常见脚本周期（1s 左右）对齐：一次截屏覆盖两轮 OCR，资源占用减半
    private const int ShotCacheTtlMs = 2200;

    // 截屏线程池复用：原实现每次 Ocr 新建 SingleThreadExecutor（长期高频=线程反复创建）
    private static IExecutorService? s_shotExecutor;

    // OCR 节流：同一区域在极短间隔内重复调用直接复用上次结果（脚本每 1.1s 一轮会来回抖动）
    private readonly object _ocrThrottleGate = new();
    private long _lastOcrAtMs;
    private string _lastOcrText = "";
    private const int OcrThrottleMs = 300;
    private const int OcrThrottleEmptyMs = 800;

    /// <summary>最近一次 TakeScreenshot 失败说明（供抽样 txt / Toast）。</summary>
    private string _lastShotFailDetail = "";
    // 防止 Java 回调被 GC 提前回收导致一直等不到 OnSuccess/OnFailure
    private ShotCallback? _pinnedShotCallback;

    /// <summary>
    /// 截取屏幕矩形并 OCR；失败 / 无文字 / API&lt;30 返回 <c>""</c>。
    /// 坐标为屏幕像素（与 Fly.ScreenWidth / ScreenHeight 同源），对角顺序可颠倒。
    /// 若截图像素尺寸与当前旋转不一致，会先旋转/缩放再裁切，避免横屏 OCR 恒为空。
    /// </summary>
    public string TryOcrRegion(int left, int top, int right, int bottom)
        => TryOcrRegionCore(left, top, right, bottom, savePngPath: null);

    /// <summary>公共目录：文件管理 → 下载 → XuanNiao → ocr_samples。</summary>
    public const string OcrSamplePublicRelativeDir = AndroidXuanniaoDownloads.MediaRelativeRoot + "/ocr_samples";

    /// <summary>
    /// 标定抽样：截取识别区 → OCR → 保存到 <c>下载/XuanNiao/ocr_samples</c>（PNG + 识别 TXT）。
    /// </summary>
    public string? TrySampleOcrRegion(int left, int top, int right, int bottom, string? fileStem, out string ocrText)
    {
        ocrText = "";
        var stem = string.IsNullOrWhiteSpace(fileStem) ? "ocr_sample" : SanitizeFileStem(fileStem);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        // 文件名避免过长；明确 ocr_ 前缀，勿与占位文件混淆
        if (stem.Length > 40) stem = stem[..40];
        var pngName = $"ocr_{stem}_{stamp}.png";
        var txtName = $"ocr_{stem}_{stamp}.txt";

        var ctx = global::Android.App.Application.Context;
        var cacheDir = ctx?.CacheDir?.AbsolutePath;
        if (string.IsNullOrEmpty(cacheDir))
        {
            AppLog.Warn("抽样失败：无 CacheDir");
            return null;
        }

        var tempPng = System.IO.Path.Combine(cacheDir, pngName);
        try
        {
            if (File.Exists(tempPng))
                File.Delete(tempPng);
        }
        catch { /* ignore */ }

        _lastShotFailDetail = "";
        AppLog.Info($"抽样开始 rect=({left},{top})-({right},{bottom}) → {pngName}");
        ocrText = TryOcrRegionCoreRaw(left, top, right, bottom, tempPng);
        // 抽样要求最新图，绕过节流后清掉节流窗口，避免脚本紧接着拿到旧结果
        lock (_ocrThrottleGate)
        {
            _lastOcrAtMs = 0;
            _lastOcrText = "";
        }

        if (!File.Exists(tempPng) || new FileInfo(tempPng).Length <= 0)
        {
            var failHint = string.IsNullOrWhiteSpace(_lastShotFailDetail)
                ? "未能截取识别区图片（检查无障碍已开、Android 11+、目标页未禁止截屏）"
                : _lastShotFailDetail;
            var failBody = string.IsNullOrWhiteSpace(ocrText)
                ? "抽样失败：" + failHint
                : ocrText;
            try
            {
                AndroidXuanniaoDownloads.PublishText(failBody, "ocr_samples", txtName);
            }
            catch { /* ignore */ }

            AppLog.Warn("抽样失败：未生成临时 PNG — " + failHint);
            ocrText = failBody;
            return null;
        }

        var publicPng = AndroidXuanniaoDownloads.PublishFile(tempPng, "ocr_samples", pngName, "image/png");
        // PNG 失败再试 JPEG
        if (string.IsNullOrEmpty(publicPng))
        {
            var jpgName = $"ocr_{stem}_{stamp}.jpg";
            var tempJpg = System.IO.Path.Combine(cacheDir, jpgName);
            try
            {
                if (TryConvertPngFileToJpeg(tempPng, tempJpg)
                    && File.Exists(tempJpg))
                {
                    publicPng = AndroidXuanniaoDownloads.PublishFile(tempJpg, "ocr_samples", jpgName, "image/jpeg");
                    try { File.Delete(tempJpg); } catch { /* ignore */ }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("FlyOcr", "jpeg fallback: " + ex.Message);
            }
        }

        try { File.Delete(tempPng); } catch { /* ignore */ }

        var ocrBody = string.IsNullOrWhiteSpace(ocrText) ? "(无文字)" : ocrText;
        try
        {
            AndroidXuanniaoDownloads.PublishText(ocrBody, "ocr_samples", txtName);
        }
        catch (Exception ex)
        {
            Log.Warn("FlyOcr", "sample txt: " + ex.Message);
        }

        if (string.IsNullOrEmpty(publicPng))
        {
            // 图没写出去时，仍把识别文案落盘到 txt，避免只剩旧版 keep 占位被误认
            AppLog.Warn("抽样图未能写入「下载/XuanNiao/ocr_samples」（OCR 文案已尽量写入同名 txt）");
            return string.IsNullOrWhiteSpace(ocrText) ? null : $"{OcrSamplePublicRelativeDir}/{txtName}";
        }

        AppLog.Info($"抽样完成 PNG={publicPng} OCR={ocrBody}");
        return publicPng;
    }

    private static bool TryConvertPngFileToJpeg(string pngPath, string jpgPath)
    {
        Bitmap? bmp = null;
        try
        {
            bmp = BitmapFactory.DecodeFile(pngPath);
            if (bmp == null) return false;
            using var fs = new FileStream(jpgPath, FileMode.Create, FileAccess.Write);
            return bmp.Compress(CompressFormat.Jpeg!, 92, fs);
        }
        catch
        {
            return false;
        }
        finally
        {
            try { bmp?.Recycle(); } catch { /* ignore */ }
        }
    }

    private static string SanitizeFileStem(string stem)
    {
        var sb = new StringBuilder(stem.Length);
        foreach (var ch in stem.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.')
                sb.Append(ch);
            else
                sb.Append('_');
        }
        var s = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(s) ? "ocr_sample" : s;
    }

    private static bool TrySavePng(Bitmap bmp, string path)
    {
        try
        {
            var parent = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            if (!bmp.Compress(CompressFormat.Png!, 100, fs))
                return false;
            fs.Flush();
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }
        catch (Exception ex)
        {
            Log.Warn("FlyOcr", "save png: " + ex.Message);
            return false;
        }
    }

    private string TryOcrRegionCore(int left, int top, int right, int bottom, string? savePngPath)
    {
        // 节流：脚本 1s 级轮询 + 偶发抖动会在 300ms 内连发两次；此时复用上次结果，
        // 避免每次调用都整套「截屏→多次 ML Kit→位图旋转」把堆和 CPU 打满。
        var startedAt = System.Environment.TickCount64;
        lock (_ocrThrottleGate)
        {
            // 空结果那次最贵（要试 3 个角度），窗口放宽；命中时保持短窗口
            var window = string.IsNullOrEmpty(_lastOcrText) ? OcrThrottleEmptyMs : OcrThrottleMs;
            // JNI/内存压力偏高时把 OCR 节流窗拉到 2 秒：截屏+ML Kit 是进程里最重的 JNI 活动，
            // 压力高时宁可识别得慢一点，也不要把进程推到 GREF 上限（那会整机点不动）
            if (AndroidJniPressureGuard.Level != JniPressureLevel.Normal)
                window = Math.Max(window, 2000);
            if (startedAt - _lastOcrAtMs < window)
                return _lastOcrText;
        }

        var text = TryOcrRegionCoreRaw(left, top, right, bottom, savePngPath);
        lock (_ocrThrottleGate)
        {
            _lastOcrAtMs = System.Environment.TickCount64;
            _lastOcrText = text;
        }
        return text;
    }

    private string TryOcrRegionCoreRaw(int left, int top, int right, int bottom, string? savePngPath)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.R)
            return "";

        var l = Math.Min(left, right);
        var t = Math.Min(top, bottom);
        var r = Math.Max(left, right);
        var b = Math.Max(top, bottom);
        if (r <= l || b <= t)
            return "";

        Bitmap? full = null;
        Bitmap? aligned = null;
        Bitmap? crop = null;
        Bitmap? scaled = null;
        var ownFull = false;
        try
        {
            // DrawRect 是 ApplicationOverlay，会被 TakeScreenshot 一并截入；半透明红罩盖住白字会导致 ML Kit 空结果
            HideDebugRectBeforeOcr();

            full = AcquireScreenshot(TimeSpan.FromSeconds(5), out ownFull);
            if (full == null || full.Width <= 0 || full.Height <= 0)
            {
                if (string.IsNullOrWhiteSpace(_lastShotFailDetail))
                    _lastShotFailDetail = "截屏为空（可能限流/安全窗口/显示 ID 无效）";
                LogOcrGeomOnce($"OCR 截屏为空 screen={_screenW}x{_screenH} rect=({l},{t})-({r},{b}) {_lastShotFailDetail}");
                return "";
            }

            RefreshScreenSize();
            aligned = AlignScreenshotToScreen(full, _screenW, _screenH, out var geomNote);
            var src = aligned ?? full;

            var swappedBuffer = aligned == null
                && Near(full.Width, _screenH) && Near(full.Height, _screenW)
                && (_screenW > _screenH) != (full.Width > full.Height);

            bool mapped;
            int cl, ct, cr, cb;
            if (swappedBuffer)
            {
                // 旋转失败时：先试 CCW 角点映射，识别为空再试 CW（部分机型缓冲方向相反）
                mapped = MapSwappedScreenRectToBitmap(l, t, r, b, _screenW, _screenH, full.Width, full.Height,
                    out cl, out ct, out cr, out cb, clockwise: false);
                if (mapped && string.IsNullOrEmpty(geomNote))
                    geomNote = "corner-map-ccw";
            }
            else
            {
                mapped = MapScreenRectToBitmap(l, t, r, b, _screenW, _screenH, src.Width, src.Height,
                    out cl, out ct, out cr, out cb);
            }

            if (!mapped)
            {
                LogOcrGeomOnce($"OCR 裁切无效 screen={_screenW}x{_screenH} shot={full.Width}x{full.Height} aligned={src.Width}x{src.Height} rect=({l},{t})-({r},{b}) {geomNote}");
                return "";
            }

            if (!string.IsNullOrEmpty(geomNote))
                LogOcrGeomOnce($"OCR 几何适配 screen={_screenW}x{_screenH} shot={full.Width}x{full.Height} → {src.Width}x{src.Height} {geomNote}");

            crop = Bitmap.CreateBitmap(src, cl, ct, cr - cl, cb - ct);
            if (crop == null)
                return "";

            if (!string.IsNullOrEmpty(savePngPath))
                TrySavePng(crop, savePngPath);

            var text = RecognizeCropWithRetries(crop, ref scaled);
            if (string.IsNullOrWhiteSpace(text) && swappedBuffer)
            {
                try { scaled?.Recycle(); } catch { /* ignore */ }
                scaled = null;
                try { crop.Recycle(); } catch { /* ignore */ }
                crop = null;
                if (MapSwappedScreenRectToBitmap(l, t, r, b, _screenW, _screenH, full.Width, full.Height,
                        out cl, out ct, out cr, out cb, clockwise: true)
                    && cr > cl && cb > ct)
                {
                    LogOcrGeomOnce($"OCR 空结果，改用 CW 角点映射 screen={_screenW}x{_screenH} shot={full.Width}x{full.Height}");
                    crop = Bitmap.CreateBitmap(full, cl, ct, cr - cl, cb - ct);
                    if (crop != null)
                    {
                        if (!string.IsNullOrEmpty(savePngPath))
                            TrySavePng(crop, savePngPath);
                        text = RecognizeCropWithRetries(crop, ref scaled);
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                LogOcrGeomOnce(
                    $"OCR 无文字 screen={_screenW}x{_screenH} shot={full.Width}x{full.Height} crop={cl},{ct}-{cr},{cb} size={cr - cl}x{cb - ct} {geomNote}");
            }
            else
            {
                try
                {
                    Console.WriteLine(
                        $"OCR hit screen={_screenW}x{_screenH} shot={full.Width}x{full.Height} crop={cl},{ct}-{cr},{cb} len={text.Length}");
                }
                catch { /* ignore */ }
            }

            return text;
        }
        catch (Exception ex)
        {
            Log.Warn("FlyOcr", "OcrRegion failed: " + ex.Message);
            return "";
        }
        finally
        {
            if (scaled != null && !ReferenceEquals(scaled, crop))
            {
                try { scaled.Recycle(); } catch { /* ignore */ }
            }
            if (crop != null && !ReferenceEquals(crop, aligned) && !ReferenceEquals(crop, full))
            {
                try { crop.Recycle(); } catch { /* ignore */ }
            }
            if (aligned != null && !ReferenceEquals(aligned, full))
            {
                try { aligned.Recycle(); } catch { /* ignore */ }
            }
            if (ownFull && full != null)
            {
                try { full.Recycle(); } catch { /* ignore */ }
            }
            // 调试框在 OCR 期间被隐藏，结束恢复显示
            try { RestoreDebugRectAfterOcr(); } catch { /* ignore */ }
        }
    }

    /// <summary>OCR 前把调试红框置为不可见并清截屏缓存（窗口保留，避免每轮重建 overlay）。</summary>
    private void HideDebugRectBeforeOcr()
    {
        void Hide()
        {
            try { SetDebugRectViewsVisible(false); } catch { /* ignore */ }
            InvalidateShotCache();
        }

        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
        {
            Hide();
            return;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            try { Hide(); }
            finally { tcs.TrySetResult(true); }
        });
        tcs.Task.Wait(TimeSpan.FromMilliseconds(800));
        // 等一帧合成，避免隐藏后立刻截仍带旧层
        try { System.Threading.Thread.Sleep(50); } catch { /* ignore */ }
    }

    /// <summary>OCR 结束恢复红框；脚本下一轮 DrawRect 也会置可见。</summary>
    private void RestoreDebugRectAfterOcr()
    {
        if (Looper.MainLooper != null && Looper.MyLooper() == Looper.MainLooper)
        {
            try { SetDebugRectViewsVisible(true); } catch { /* ignore */ }
            return;
        }
        _ui.Post(() => { try { SetDebugRectViewsVisible(true); } catch { /* ignore */ } });
    }

    private void SetDebugRectViewsVisible(bool visible)
    {
        List<DebugRectSlot> slots;
        lock (_debugRectGate)
            slots = _debugSlots.Values.ToList();
        var state = visible ? ViewStates.Visible : ViewStates.Invisible;
        foreach (var slot in slots)
        {
            try
            {
                if (slot.View.Handle != IntPtr.Zero)
                    slot.View.Visibility = state;
            }
            catch { /* ignore */ }
        }
    }

    private void InvalidateShotCache()
    {
        lock (_shotCacheGate)
        {
            try { _shotCache?.Recycle(); } catch { /* ignore */ }
            _shotCache = null;
            _shotCacheAtMs = 0;
        }
    }

    private Bitmap? AcquireScreenshot(TimeSpan timeout, out bool callerOwns)
    {
        callerOwns = false;
        lock (_shotCacheGate)
        {
            var now = System.Environment.TickCount64;
            if (_shotCache != null && !_shotCache.IsRecycled
                && now - _shotCacheAtMs <= ShotCacheTtlMs
                && _shotCache.Width > 0 && _shotCache.Height > 0)
            {
                return _shotCache;
            }

            try { _shotCache?.Recycle(); } catch { /* ignore */ }
            _shotCache = null;
        }

        var shot = CaptureScreenBitmap(timeout);
        if (shot == null)
            return null;

        lock (_shotCacheGate)
        {
            try { _shotCache?.Recycle(); } catch { /* ignore */ }
            _shotCache = shot;
            _shotCacheAtMs = System.Environment.TickCount64;
            callerOwns = false; // 由缓存持有，OCR 结束不回收
            return _shotCache;
        }
    }

    private static Bitmap? UpscaleBitmap(Bitmap src, float scale)
    {
        try
        {
            var w = Math.Max(1, (int)(src.Width * scale));
            var h = Math.Max(1, (int)(src.Height * scale));
            return Bitmap.CreateScaledBitmap(src, w, h, true);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>顶栏小字：放大后再认；空则试 90°/270°（缓冲方向偶发反了）。</summary>
    private static string RecognizeCropWithRetries(Bitmap crop, ref Bitmap? scaled)
    {
        var recognizeBmp = crop;
        var minW = 960;
        var minH = 220;
        if (crop.Width < minW || crop.Height < minH)
        {
            var sx = Math.Max(2f, minW / (float)Math.Max(crop.Width, 1));
            var sy = Math.Max(2f, minH / (float)Math.Max(crop.Height, 1));
            var scale = Math.Min(3.5f, Math.Max(sx, sy));
            scaled = UpscaleBitmap(crop, scale);
            if (scaled != null)
                recognizeBmp = scaled;
        }

        // 只试正交角 0/90/270：原实现还跑 180 与 ±15/±30 四个倾斜角，
        // 空结果时一轮要 8 次 ML Kit + 8 张旋转位图，1s 级轮询下直接打满堆和 CPU。
        foreach (var deg in new[] { 0, 90, 270 })
        {
            var text = RecognizeText(recognizeBmp, rotationDegrees: deg) ?? "";
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (deg != 0)
                {
                    try { Console.WriteLine($"OCR hit rotation={deg} len={text.Length}"); } catch { /* ignore */ }
                }
                return PreferHintish(text);
            }
        }

        return "";
    }

    /// <summary>多段 OCR 结果时优先保留含「上滑/继续观看」的行。</summary>
    private static string PreferHintish(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length <= 1) return text;
        var hit = lines.FirstOrDefault(l =>
            l.Contains("上滑", StringComparison.Ordinal)
            || l.Contains("继续观看", StringComparison.Ordinal));
        return string.IsNullOrEmpty(hit) ? text : hit;
    }

    /// <summary>
    /// 把截图对齐到当前屏幕宽高方向：尺寸一致则原样；宽高对调则旋转 90°；否则按比例缩放。
    /// </summary>
    private static Bitmap? AlignScreenshotToScreen(Bitmap shot, int screenW, int screenH, out string note)
    {
        note = "";
        if (screenW <= 0 || screenH <= 0)
            return null;

        var bw = shot.Width;
        var bh = shot.Height;
        if (Near(bw, screenW) && Near(bh, screenH))
            return null; // 已对齐，调用方用原图

        // 宽高对调：常见于横屏时截图仍按自然竖屏缓冲
        if (Near(bw, screenH) && Near(bh, screenW))
        {
            // 先试逆时针 90°（竖→横常见映射），尺寸对不上再试顺时针
            var ccw = RotateBitmap90(shot, clockwise: false);
            if (ccw != null && Near(ccw.Width, screenW) && Near(ccw.Height, screenH))
            {
                note = "rotate=-90";
                return ccw;
            }
            try { ccw?.Recycle(); } catch { /* ignore */ }

            var cw = RotateBitmap90(shot, clockwise: true);
            if (cw != null && Near(cw.Width, screenW) && Near(cw.Height, screenH))
            {
                note = "rotate=+90";
                return cw;
            }
            try { cw?.Recycle(); } catch { /* ignore */ }
            note = "swap-unresolved";
            return null;
        }

        // 同比缩放（含小幅分辨率差异）
        if (bw > 0 && bh > 0)
        {
            var sx = screenW / (double)bw;
            var sy = screenH / (double)bh;
            if (Math.Abs(sx - sy) < 0.08)
            {
                note = $"scale≈{sx:0.###}";
                // 不预先缩放整图，交给 MapScreenRectToBitmap 按比例映射即可
                return null;
            }
        }

        note = "size-mismatch";
        return null;
    }

    private static bool MapScreenRectToBitmap(
        int l, int t, int r, int b,
        int screenW, int screenH,
        int bmpW, int bmpH,
        out int cl, out int ct, out int cr, out int cb)
    {
        cl = ct = cr = cb = 0;
        if (screenW <= 0 || screenH <= 0 || bmpW <= 0 || bmpH <= 0)
            return false;

        double sx = bmpW / (double)screenW;
        double sy = bmpH / (double)screenH;
        cl = (int)Math.Floor(l * sx);
        ct = (int)Math.Floor(t * sy);
        cr = (int)Math.Ceiling(r * sx);
        cb = (int)Math.Ceiling(b * sy);

        cl = Math.Clamp(cl, 0, bmpW);
        ct = Math.Clamp(ct, 0, bmpH);
        cr = Math.Clamp(cr, 0, bmpW);
        cb = Math.Clamp(cb, 0, bmpH);
        return cr > cl && cb > ct;
    }

    /// <summary>
    /// 屏幕横屏、截图竖屏（宽高对调）时映射四角后取包围盒。
    /// CCW：屏幕 (x,y) → 图 (y, screenW-1-x)；CW：屏幕 (x,y) → 图 (screenH-1-y, x)。
    /// </summary>
    private static bool MapSwappedScreenRectToBitmap(
        int l, int t, int r, int b,
        int screenW, int screenH,
        int bmpW, int bmpH,
        out int cl, out int ct, out int cr, out int cb,
        bool clockwise = false)
    {
        cl = ct = cr = cb = 0;
        if (screenW <= 0 || screenH <= 0 || bmpW <= 0 || bmpH <= 0)
            return false;

        void Map(int x, int y, out int bx, out int by)
        {
            int nx, ny;
            if (clockwise)
            {
                nx = screenH - 1 - y;
                ny = x;
            }
            else
            {
                nx = y;
                ny = screenW - 1 - x;
            }
            bx = (int)Math.Round(nx * (bmpW / (double)screenH));
            by = (int)Math.Round(ny * (bmpH / (double)screenW));
        }

        Map(l, t, out var x0, out var y0);
        Map(r, t, out var x1, out var y1);
        Map(l, b, out var x2, out var y2);
        Map(r, b, out var x3, out var y3);
        cl = Math.Clamp(Math.Min(Math.Min(x0, x1), Math.Min(x2, x3)), 0, bmpW);
        ct = Math.Clamp(Math.Min(Math.Min(y0, y1), Math.Min(y2, y3)), 0, bmpH);
        cr = Math.Clamp(Math.Max(Math.Max(x0, x1), Math.Max(x2, x3)), 0, bmpW);
        cb = Math.Clamp(Math.Max(Math.Max(y0, y1), Math.Max(y2, y3)), 0, bmpH);
        return cr > cl && cb > ct;
    }

    private static Bitmap? RotateBitmap90(Bitmap src, bool clockwise)
    {
        try
        {
            var m = new Matrix();
            m.PostRotate(clockwise ? 90f : -90f);
            return Bitmap.CreateBitmap(src, 0, 0, src.Width, src.Height, m, true);
        }
        catch (Exception ex)
        {
            Log.Warn("FlyOcr", "RotateBitmap90: " + ex.Message);
            return null;
        }
    }

    private static bool Near(int a, int b, int tol = 8)
        => Math.Abs(a - b) <= tol;

    private static void LogOcrGeomOnce(string msg)
    {
        var now = System.Environment.TickCount64;
        if (now - _lastOcrGeomLogMs < 3000)
            return;
        _lastOcrGeomLogMs = now;
        Log.Warn("FlyOcr", msg);
        try { AppLog.Warn(msg); } catch { /* ignore */ }
        try { Console.WriteLine(msg); } catch { /* ignore */ }
    }

    private Bitmap? CaptureScreenBitmap(TimeSpan timeout)
    {
        // 优先当前 Display，失败再试默认屏 0（部分横屏机型 DisplayId 异常）
        var ids = new List<int>();
        try
        {
            var id = 0;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                id = Display?.DisplayId ?? 0;
            ids.Add(id);
            if (id != 0) ids.Add(0);
        }
        catch
        {
            ids.Add(0);
        }

        foreach (var displayId in ids)
        {
            // 间隔过短时最多再试 2 次
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                {
                    try { System.Threading.Thread.Sleep(350 * attempt); } catch { /* ignore */ }
                }

                var bmp = CaptureScreenBitmapOnce(displayId, timeout);
                if (bmp != null && bmp.Width > 0 && bmp.Height > 0)
                {
                    _lastShotFailDetail = "";
                    return bmp;
                }

                // 非「间隔过短」不必空转重试
                if (!_lastShotFailDetail.Contains("间隔过短", StringComparison.Ordinal))
                    break;
            }
        }

        return null;
    }

    private Bitmap? CaptureScreenBitmapOnce(int displayId, TimeSpan timeout)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            _lastShotFailDetail = "TakeScreenshot 需要 Android 11+";
            return null;
        }

        var tcs = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        IExecutorService? executor = null;
        ShotCallback? callback = null;
        try
        {
            // 复用单线程执行器：原实现每次 Ocr 都新建线程池，长期高频会反复创建/销毁线程
            executor = GetShotExecutor();
            callback = new ShotCallback(tcs, detail => _lastShotFailDetail = detail);
            _pinnedShotCallback = callback; // 钉住 JNI 回调，避免 GC

            // 部分 OEM 要求在主线程发起 TakeScreenshot（守卫需在闭包内，供 CA1416 识别）
            void Start()
            {
                try
                {
                    if (!OperatingSystem.IsAndroidVersionAtLeast(30))
                    {
                        _lastShotFailDetail = "TakeScreenshot 需要 Android 11+";
                        tcs.TrySetResult(null);
                        return;
                    }

                    TakeScreenshot(displayId, executor!, callback);
                }
                catch (Exception ex)
                {
                    _lastShotFailDetail = "TakeScreenshot 异常: " + ex.Message;
                    tcs.TrySetResult(null);
                }
            }

            if (Looper.MainLooper != null && Looper.MyLooper() != Looper.MainLooper)
                _ui.Post(Start);
            else
                Start();

            if (!tcs.Task.Wait(timeout))
            {
                _lastShotFailDetail = $"截屏超时 display={displayId}";
                AppLog.Warn(_lastShotFailDetail);
                return null;
            }

            return tcs.Task.Result;
        }
        catch (Exception ex)
        {
            _lastShotFailDetail = "TakeScreenshot 异常: " + ex.Message;
            Log.Warn("FlyOcr", _lastShotFailDetail);
            return null;
        }
        finally
        {
            if (ReferenceEquals(_pinnedShotCallback, callback))
                _pinnedShotCallback = null;
        }
    }

    /// <summary>截屏专用执行器：全服务复用一个单线程池，避免每次 Ocr 新建线程。</summary>
    private static IExecutorService GetShotExecutor()
        => s_shotExecutor ??= Executors.NewSingleThreadExecutor();

    private static string? RecognizeText(Bitmap bitmap, int rotationDegrees = 0)
    {
#if !FLY_ENABLE_MLKIT
        _ = bitmap;
        _ = rotationDegrees;
        Log.Warn("FlyOcr", "ML Kit 未启用（FlyEnableMlKit=false）；见 docs/THIRD_PARTY.md");
        return null;
#else
        InputImage? image = null;
        MlText? mlText = null;
        try
        {
            var recognizer = GetRecognizer();
            var rot = rotationDegrees % 360;
            if (rot < 0) rot += 360;
            image = InputImage.FromBitmap(bitmap, rot);
            mlText = AwaitGmsResult(recognizer.Process(image), TimeSpan.FromSeconds(12));
            if (mlText == null)
                return null;
            var raw = mlText.GetText();
            if (string.IsNullOrWhiteSpace(raw))
                return "";
            return NormalizeOcrText(raw);
        }
        catch (Exception ex)
        {
            Log.Warn("FlyOcr", "ML Kit failed: " + ex.Message);
            try { Console.WriteLine("OCR ML Kit failed: " + ex.Message); } catch { /* ignore */ }
            return null;
        }
        finally
        {
            try { image?.Dispose(); } catch { /* ignore */ }
            // 结果对象也是 JNI 包装：显式释放，避免高频识别累积全局引用
            try { mlText?.Dispose(); } catch { /* ignore */ }
        }
#endif
    }

#if FLY_ENABLE_MLKIT
    private static ITextRecognizer GetRecognizer()
    {
        lock (OcrGate)
        {
            if (s_recognizer != null)
                return s_recognizer;
            var options = new ChineseTextRecognizerOptions.Builder().Build();
            s_recognizer = TextRecognition.GetClient(options);
            return s_recognizer;
        }
    }

    private static MlText? AwaitGmsResult(GmsTask gms, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<MlText?>(TaskCreationOptions.RunContinuationsAsynchronously);
        gms.AddOnSuccessListener(new SuccessListener(o => tcs.TrySetResult(o as MlText)));
        gms.AddOnFailureListener(new FailureListener(_ => tcs.TrySetResult(null)));
        return tcs.Task.Wait(timeout) ? tcs.Task.Result : null;
    }
#endif

    private static string NormalizeOcrText(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        using var reader = new StringReader(raw);
        string? line;
        var first = true;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;
            if (!first)
                sb.Append('\n');
            sb.Append(trimmed);
            first = false;
        }
        return sb.ToString();
    }

    private sealed class ShotCallback : Java.Lang.Object, ITakeScreenshotCallback
    {
        private readonly TaskCompletionSource<Bitmap?> _tcs;
        private readonly Action<string> _onFailDetail;

        public ShotCallback(TaskCompletionSource<Bitmap?> tcs, Action<string> onFailDetail)
        {
            _tcs = tcs;
            _onFailDetail = onFailDetail;
        }

        public void OnSuccess(AccessibilityService.ScreenshotResult? screenshot)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                _onFailDetail("截屏需要 Android 11+");
                _tcs.TrySetResult(null);
                return;
            }

            if (screenshot == null)
            {
                _onFailDetail("截屏结果为空");
                _tcs.TrySetResult(null);
                return;
            }

            HardwareBuffer? buffer = null;
            try
            {
                buffer = screenshot.HardwareBuffer;
                if (buffer == null)
                {
                    _onFailDetail("HardwareBuffer 为空");
                    _tcs.TrySetResult(null);
                    return;
                }

                using var hwBmp = Bitmap.WrapHardwareBuffer(buffer, screenshot.ColorSpace);
                if (hwBmp == null)
                {
                    _onFailDetail("WrapHardwareBuffer 失败");
                    _tcs.TrySetResult(null);
                    return;
                }

                // 部分机型 Copy(Argb8888) 失败，再试硬件配置直接用 / RGB_565
                var soft = hwBmp.Copy(Bitmap.Config.Argb8888!, false)
                           ?? hwBmp.Copy(Bitmap.Config.Rgb565!, false);
                if (soft == null)
                {
                    _onFailDetail("Bitmap.Copy 失败");
                    _tcs.TrySetResult(null);
                    return;
                }

                _tcs.TrySetResult(soft);
            }
            catch (Exception ex)
            {
                _onFailDetail("截屏位图转换失败: " + ex.Message);
                _tcs.TrySetResult(null);
            }
            finally
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    try { buffer?.Close(); } catch { /* ignore */ }
                }
                // ScreenshotResult 是 JNI 包装：不 Dispose 会一直挂全局引用，
                // 1s 级截屏跑一整天会逼近 JNI 引用上限，最终整进程调用变慢/异常
                try { screenshot.Dispose(); } catch { /* ignore */ }
            }
        }

        public void OnFailure(int errorCode)
        {
            // 1=内部 2=无权限 3=间隔过短 4=无效显示 5=无效窗口 6=安全窗口
            var hint = errorCode switch
            {
                1 => "内部错误",
                2 => "无障碍无截屏权限（请关掉再开无障碍）",
                3 => "间隔过短",
                4 => "无效显示 ID",
                5 => "无效窗口",
                6 => "目标应用禁止截屏(FLAG_SECURE)",
                _ => "系统码 " + errorCode
            };
            var detail = $"截屏失败 code={errorCode}（{hint}）";
            _onFailDetail(detail);

            var now = System.Environment.TickCount64;
            if (now - _lastShotFailLogMs > 1000)
            {
                _lastShotFailLogMs = now;
                Log.Warn("FlyOcr", "TakeScreenshot OnFailure " + detail);
                try { AppLog.Warn("OCR" + detail); } catch { /* ignore */ }
            }
            _tcs.TrySetResult(null);
        }
    }

#if FLY_ENABLE_MLKIT
    private sealed class SuccessListener : Java.Lang.Object, global::Android.Gms.Tasks.IOnSuccessListener
    {
        private readonly Action<Java.Lang.Object?> _onSuccess;
        public SuccessListener(Action<Java.Lang.Object?> onSuccess) => _onSuccess = onSuccess;
        public void OnSuccess(Java.Lang.Object? result) => _onSuccess(result);
    }

    private sealed class FailureListener : Java.Lang.Object, global::Android.Gms.Tasks.IOnFailureListener
    {
        private readonly Action<Java.Lang.Exception> _onFailure;
        public FailureListener(Action<Java.Lang.Exception> onFailure) => _onFailure = onFailure;
        public void OnFailure(Java.Lang.Exception e) => _onFailure(e);
    }
#endif
}

