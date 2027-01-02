using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using FlyScreen.Input;
using FlyScreen.Models;
using FlyScreen.ScreenExtend;
using FlyScreen.Native;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Input;
using FlyScreen.Services.Network;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>
/// 低级键鼠钩子：在屏幕边缘切换控制权，远程控制时吞掉本地输入并转发。
/// </summary>
public sealed class MauiInputRouter : IDisposable
{
    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private NativeMethods.HookProc? _mouseProc;
    private NativeMethods.HookProc? _keyProc;
    private IntPtr _mouseHook;
    private IntPtr _keyHook;
    private volatile bool _controllingRemote;
    /// <summary>正在被其它电脑远程操控（光标由对端注入）。</summary>
    private bool _receivingRemoteControl;
    /// <summary>光标焦点是否在本机（本机操作或被远程操控本机）。</summary>
    private bool _focusOnLocal = true;
    private string? _activePeer;
    private int _lastX;
    private int _lastY;
    private int _savedLocalX;
    private int _savedLocalY;
    private bool _hasSavedLocalPos;
    private int _pinScreenW;
    private int _pinScreenH;
    private string? _linkHoldPeer;
    private int _linkHoldSide;
    private double _linkHoldNx;
    private double _linkHoldNy;
    private int _linkHoldGen;
    private long _switchedToRemoteAtTick;
    private long _lastPhysicalInputTick;
    private readonly EdgeCrossGate _edgeGate = new();
    /// <summary>控远端时的虚拟光标（含进入边粘滞，防止误甩回本机）。</summary>
    private readonly EdgeMouseVirtualCursor _remoteCursor = new();
    /// <summary>对端相对本机：-1 左, +1 右, -2 上, +2 下。</summary>
    private int _peerSide;
    /// <summary>当前受控对端是手机/平板：无光标，出边必须宽松放行，否则回不来。</summary>
    private bool _activePeerMobile;
    /// <summary>切换控制权后的短冷却，避免落在边缘时立刻被环形逻辑甩回。</summary>
    private long _switchCooldownUntilTick;
    private const int SwitchCooldownMs = 900;
    private long _edgeFileWaitStart;
    private bool _edgeDragSwallowLeftUp;
    /// <summary>由本机钩子消息维护的左键状态（勿用 GetAsyncKeyState：吞掉 UP 后会粘滞）。</summary>
    private volatile bool _hookLeftDown;
    private volatile bool _injectedLeftDown;

    /// <summary>按住文件拖过屏幕边缘时，把路径交给布局里的下一台。</summary>
    public EdgeFileDragService? EdgeFileDrag { get; set; }
    private const int LocalActivityGuardMs = 1000;
    private const int BriefRemoteMs = 450;
    /// <summary>贴边停留超过该毫秒则允许穿边（即使本帧没有继续外推）。</summary>
    private const int EdgeStickAdmitMs = 80;
    /// <summary>本机是否为当前活动电脑（显示操作光标的那一台）。</summary>
    private bool _isCursorOwner = true;
    private SynchronizationContext? _hookSync;
    private long _lastCursorOwnerBroadcastTick;
    /// <summary>本机最近一次按键/滚轮/点击；拒绝对端 SwitchFocus 只用这个（勿把鼠标微动当占用）。</summary>
    private long _lastLocalEngageTick;
    private int _edgeStickSide;
    private long _edgeStickTick;
    private long _lastEdgeDiagTick;
    /// <summary>远端出边（跨屏后回本机）失败原因节流。</summary>
    private long _remoteExitLogTick;
    private string _remoteExitLogKey = "";
    private readonly RemoteKeyboardState _forwardedKeys = new();
    private Thread? _hookThread;
    private int _hookThreadId;
    /// <summary>OS 线程 ID：PostThreadMessage 只认它，托管 ID 投递必失败。</summary>
    private int _hookNativeTid;
    /// <summary>钩子最近一次回调时刻（看门狗据此判断钩子是否被系统摘掉）。</summary>
    private long _lastHookEventTick;
    private readonly ManualResetEventSlim _hookReady = new(false);
    private readonly ConcurrentQueue<Action> _hookActions = new();

    // ---- 输入分发：钩子回调只记录，逐帧处理放到独立工作线程 ----
    private Thread? _worker;
    private volatile bool _workerStop;
    private readonly AutoResetEvent _workerSignal = new(false);
    private int _moveX;
    private int _moveY;
    private long _moveTick;
    private int _moveSeq;
    private int _wkSeq;
    private int _wkX;
    private int _wkY;
    /// <summary>下一帧鼠标样本是否作为「首帧」处理（无上一帧可比，别拿旧坐标判外推）。</summary>
    private bool _wkFirst = true;
    /// <summary>控远端时钩子只累计位移；出边判定、组包、写日志放到工作线程，避免 LL 钩子超时被摘掉。</summary>
    private readonly object _remoteCursorGate = new();
    private int _remoteMoveSeq;
    private int _wkRemoteSeq;
    private int _remoteNavDx;
    private int _remoteNavDy;
    private int _remoteRelDx;
    private int _remoteRelDy;
    /// <summary>最近一次布局快照（4 格）；仅在设置变更时重建，回调/处理路径直接读。</summary>
    private string?[] _slots = new string?[4];
    private int _slotsDirty = 1;

    // ---- 游戏模式：识别到前台游戏就暂停穿边并摘钩（钩子留在输入链上是丢点击的根因） ----
    private readonly GameModeDetector _gameDetector = new();
    private long _lastGameProbeTick;
    private volatile bool _gameModeActive;
    private GameModeState _lastGameModeState = GameModeState.Idle;
    private string _lastGameModeReason = "";
    /// <summary>判定采样周期：与 ForegroundFullscreen 的 500ms 缓存同频。</summary>
    private const int GameProbeIntervalMs = 500;
    /// <summary>游戏态连续无输入多久算「人不在玩」，退出游戏模式（全屏看视频时兜底）。</summary>
    /// <remarks>游戏过场/匹配/罚站动辄十几秒不动键鼠，10 秒会把真游戏踢出游戏模式，故取 5 分钟。</remarks>
    private const int GameIdleExitMs = 300_000;
    /// <summary>多近的输入算「刚刚动过鼠标」：用来识别「一动鼠标光标就显形」的播放器。</summary>
    private const int GameInputRecentMs = 600;

    // ---- 发送泵：按键/按钮有序单线程发送，鼠标移动合帧只留最新 ----
    private readonly ConcurrentQueue<OutPacket> _sendQueue = new();
    private readonly SemaphoreSlim _sendSignal = new(0);
    private readonly object _pendingMoveLock = new();
    private string? _pendingMovePeer;
    private byte[]? _pendingMovePayload;
    private Task? _sendPump;
    private CancellationTokenSource? _sendCts;

    // ---- 全局热键：RegisterHotKey，不依赖钩子是否还在 ----
    private readonly List<int> _hotkeyIds = [];
    private int[] _hotkeyVks = [];
    /// <summary>RegisterHotKey 全部注册失败时，退回钩子内识别热键。</summary>
    private bool _hotkeyHookFallback;
    /// <summary>由系统热键处理的触发键：按下已放行，抬起也不许转发给对端。</summary>
    private int _hotkeyDownVk;
    private Thread? _watchdog;
    private readonly ManualResetEventSlim _watchdogExit = new(false);

    private readonly record struct OutPacket(MessageType Type, string Peer, byte[] Payload);
    public bool HooksInstalled => _mouseHook != IntPtr.Zero && _keyHook != IntPtr.Zero;

    public bool EasyMouseEnabled { get; set; } = true;
    public bool IsControllingRemote => _controllingRemote;
    public bool IsReceivingRemoteControl => _receivingRemoteControl;
    /// <summary>游戏模式：穿边跨屏已暂停、键鼠钩子已摘除。</summary>
    public bool GameModeActive => _gameModeActive;
    /// <summary>最近一次判定的前台进程名（空闲时也有值，供「加入名单」用）。</summary>
    public string ForegroundProcessName => _gameDetector.ProcessName;
    /// <summary>判定结果变化：状态、原因、前台进程。回调在输入工作线程，订阅方自行切线程。</summary>
    public event Action<GameModeState, string, string>? GameModeChanged;
    /// <summary>光标是否在本机（用于剪贴板文件异步预取，勿在钩子里做重活）。</summary>
    public bool IsFocusOnLocalMachine => _focusOnLocal;
    public string? ActivePeer => _activePeer;

    public event Action<string?>? ControlTargetChanged;
    public event Action? RequestShowUi;

    /// <summary>本机 Ctrl+V / Shift+Insert：返回 true 表示已处理（吞键）。</summary>
    public Func<bool>? TryHandleLocalFilePasteHotkey { get; set; }
    /// <summary>扩展屏会话：排除该对端名的穿边切入。</summary>
    public Func<string, bool>? IsEdgeCrossExcluded { get; set; }
    /// <summary>扩展屏从机：暂停本机 EasyMouse。</summary>
    public Func<bool>? ShouldPauseEasyMouseForExtend { get; set; }

    public void SetEasyMousePaused(bool paused)
        => EasyMouseEnabled = !paused && _settings.EasyMouse;

    public MauiInputRouter(AppSettings settings, ConnectionManager connections)
    {
        _settings = settings;
        _connections = connections;
    }

    /// <summary>登录后把钩子线程重接到用户桌面；进程与网络连接保持不变。</summary>
    public void RestartAfterLogon()
    {
        AppLog.Info("用户已登录：重接键鼠钩子到用户桌面（同一进程，连接未重建）");
        Start();
    }

    public void Start()
    {
        // WinUI 主线程忙碌时 LL 钩子会被系统静默卸掉 → 穿边「很难/不能」。
        // 独立 STA + GetMessage 泵，与 EdgeFileDragCapture 同套路。
        Stop();
        Volatile.Write(ref _lastHookEventTick, Environment.TickCount64);
        _gameDetector.Reset();
        _gameModeActive = false;
        _lastGameModeState = GameModeState.Idle;
        SpawnHookThread();
        if (!_hookReady.Wait(5000))
            AppLog.Error("Maui-Win 键鼠钩子线程启动超时；穿边可能不可用");

        StartSendPump();
        StartWorker();
        StartWatchdog();
    }

    private void SpawnHookThread()
    {
        _hookReady.Reset();
        var t = new Thread(HookThreadMain)
        {
            IsBackground = true,
            Name = "FlyScreen.Maui.InputHooks",
            // 钩子线程必须优先于 UI：回调延迟超过 LowLevelHooksTimeout 就会被摘掉
            Priority = ThreadPriority.Highest
        };
        t.SetApartmentState(ApartmentState.STA);
        _hookThread = t;
        t.Start();
    }

    public void Stop()
    {
        var peerToFlush = _controllingRemote ? _activePeer : null;
        _controllingRemote = false;
        _gameModeActive = false;
        _lastGameModeState = GameModeState.Idle;
        FlushForwardedKeysTo(peerToFlush);

        var thread = _hookThread;
        var tid = _hookNativeTid;

        // 先直接摘钩子：这一步跨线程安全，且能让回调立刻停止
        SafeUnhook();

        try
        {
            if (tid != 0)
                NativeMethods.PostThreadMessage(tid, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        catch { /* ignore */ }

        if (thread != null && thread.IsAlive)
        {
            if (!thread.Join(1500))
                AppLog.Warn("Maui-Win 键鼠钩子线程未能及时退出");
        }

        StopWatchdog();
        StopWorker();
        StopSendPump();

        _hookThread = null;
        _hookThreadId = 0;
        _hookNativeTid = 0;
        _hookSync = null;
        _mouseHook = IntPtr.Zero;
        _keyHook = IntPtr.Zero;
    }

    private void SafeUnhook()
    {
        var m = Interlocked.Exchange(ref _mouseHook, IntPtr.Zero);
        if (m != IntPtr.Zero)
        {
            try { NativeMethods.UnhookWindowsHookEx(m); } catch { /* ignore */ }
        }

        var k = Interlocked.Exchange(ref _keyHook, IntPtr.Zero);
        if (k != IntPtr.Zero)
        {
            try { NativeMethods.UnhookWindowsHookEx(k); } catch { /* ignore */ }
        }
    }

    private void HookThreadMain()
    {
        _hookThreadId = Environment.CurrentManagedThreadId;
        _hookNativeTid = (int)NativeMethods.GetCurrentThreadId();
        _hookSync = new HookThreadSynchronizationContext(this);
        SynchronizationContext.SetSynchronizationContext(_hookSync);
        try
        {
            // 登录前线程可能停在 Winlogon；装钩前先接到当前输入桌面
            FlyScreen.Helpers.InteractiveDesktop.TryAttachCurrentThreadToInput();
            _mouseProc = MouseHookCallback;
            _keyProc = KeyHookCallback;
            InstallHooks();
            ShowLocalCursor();
            // 强制创建消息队列，否则启动瞬间 PostThreadMessage 会失败
            NativeMethods.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            RegisterHotkeys();
            _hookReady.Set();

            while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == NativeMethods.WM_APP_HOOK_ACTION)
                    DrainHookActions();
                else if (msg.message == NativeMethods.WM_HOTKEY)
                    OnHotkeyMessage((int)msg.wParam);
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Maui-Win 键鼠钩子线程异常: " + ex.Message);
        }
        finally
        {
            SafeUnhook();
            UnregisterHotkeys();
            try { NativeMethods.ShowCursor(true); } catch { /* ignore */ }
            _hookReady.Set();
        }
    }

    private void InstallHooks()
    {
        SafeUnhook();
        var hMod = NativeMethods.GetModuleHandle(null);
        var mouse = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc!, hMod, 0);
        var key = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc!, hMod, 0);
        _mouseHook = mouse;
        _keyHook = key;
        if (mouse == IntPtr.Zero || key == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            AppLog.Error(
                $"键鼠钩子安装失败 mouse={mouse} key={key} win32={err} thread={_hookThreadId}；穿边将不可用（请以管理员运行）");
        }
        else
        {
            AppLog.Info(FlyScreen.Helpers.Localization.Loc.T("Log.InputHookInstalled", _hookThreadId));
        }
    }

    private void DrainHookActions()
    {
        while (_hookActions.TryDequeue(out var action))
        {
            try { action(); }
            catch { /* ignore */ }
        }
    }

    private void PostToHookThread(Action action)
    {
        _hookActions.Enqueue(action);
        var tid = _hookNativeTid;
        if (tid != 0)
            NativeMethods.PostThreadMessage(tid, NativeMethods.WM_APP_HOOK_ACTION, IntPtr.Zero, IntPtr.Zero);
    }

    private sealed class HookThreadSynchronizationContext(MauiInputRouter owner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
            => owner.PostToHookThread(() => d(state));

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (Environment.CurrentManagedThreadId == owner._hookThreadId)
            {
                d(state);
                return;
            }

            using var done = new ManualResetEventSlim(false);
            Exception? error = null;
            owner.PostToHookThread(() =>
            {
                try { d(state); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            });
            if (!done.Wait(500) || error != null)
            {
                // 超时则放弃；ShowCursor 偶发失败可接受
            }
        }
    }

    public void TakeLocalControl(double? localX = null, double? localY = null)
    {
        ClearLinkHold();
        VirtualScreen.GetBounds(out var screenL, out var screenT, out var screenW, out var screenH);
        var side = _peerSide;
        var briefRemote = _switchedToRemoteAtTick > 0
                          && Environment.TickCount64 - _switchedToRemoteAtTick < BriefRemoteMs;
        var peerToFlush = _controllingRemote ? _activePeer : null;
        _controllingRemote = false;
        _receivingRemoteControl = false;
        _focusOnLocal = true;
        _activePeer = null;
        _peerSide = 0;
        ResetRemoteMoveState();
        _activePeerMobile = false;
        _remoteCursor.RelaxedExit = false;
        FlushForwardedKeysTo(peerToFlush);
        _edgeGate.Reset();
        _wkFirst = true;
        _switchedToRemoteAtTick = 0;
        ArmSwitchCooldown();
        if (localX is double x && localY is double y)
        {
            NativeMethods.SetCursorPos((int)x, (int)y);
            _lastX = (int)x;
            _lastY = (int)y;
        }
        else if (briefRemote && _hasSavedLocalPos)
        {
            NativeMethods.SetCursorPos(_savedLocalX, _savedLocalY);
            _lastX = _savedLocalX;
            _lastY = _savedLocalY;
        }
        else
        {
            var insetX = Math.Max(48, screenW / 8);
            var insetY = Math.Max(48, screenH / 8);
            var (vx, vy) = _remoteCursor.Clamped01();
            var px = screenL + screenW / 2;
            var py = screenT + (int)(Math.Clamp(vy, 0.05, 0.95) * Math.Max(1, screenH - 1));
            switch (side)
            {
                case -1:
                    px = screenL + insetX;
                    break;
                case 1:
                    px = screenL + screenW - insetX;
                    break;
                case -2:
                    px = screenL + (int)(Math.Clamp(vx, 0.05, 0.95) * Math.Max(1, screenW - 1));
                    py = screenT + insetY;
                    break;
                case 2:
                    px = screenL + (int)(Math.Clamp(vx, 0.05, 0.95) * Math.Max(1, screenW - 1));
                    py = screenT + screenH - insetY;
                    break;
            }

            NativeMethods.SetCursorPos(px, py);
            _lastX = px;
            _lastY = py;
        }

        BecomeCursorOwner(broadcast: true);
        ControlTargetChanged?.Invoke(null);
        EdgeFileDrag?.NotifyCursorPeer(null);
    }

    /// <summary>对端 SwitchFocus 到本机：显示光标并进入「被远程控制」状态。</summary>
    public void BeginReceivingRemoteControl(double entryX, double entryY)
    {
        // 已在被控：忽略重复 SwitchFocus，避免 AbsPointer 每次触控都把光标拽回入口点
        if (_receivingRemoteControl) return;
        ClearLinkHold();

        // 游戏态：穿边跨屏已暂停，任何远端穿入都不接（否则会把正在玩的人的控制权抢走）
        if (_gameModeActive)
        {
            AppLog.Debug($"忽略 SwitchFocus：游戏模式（{_gameDetector.ProcessName}）");
            return;
        }

        // 仅按键/点击/滚轮算「本机占用」；鼠标微动会让对端永远穿不进来
        if (!_controllingRemote
            && Environment.TickCount64 - _lastLocalEngageTick < LocalActivityGuardMs)
        {
            AppLog.Debug("忽略 SwitchFocus：本机刚有点击/按键");
            return;
        }

        _controllingRemote = false;
        _activePeer = null;
        _peerSide = 0;
        _receivingRemoteControl = true;
        _focusOnLocal = true;
        ArmSwitchCooldown();
        BecomeCursorOwner(broadcast: false);
        RemoteInjectPump.PostAbsoluteMove(() => MauiInputInjector.MoveAbsoluteNormalized(entryX, entryY));
        ControlTargetChanged?.Invoke(null);
    }

    /// <summary>
    /// 对端宣告活动电脑：启用「隐藏光标」时非活动机隐藏；关闭时非活动机居中可见。
    /// 正在控远端且 Owner=当前对端时保持控制（勿误掐）。
    /// </summary>
    public void OnCursorOwnerChanged(string ownerMachine)
    {
        if (string.IsNullOrWhiteSpace(ownerMachine)) return;

        if (IsLocalMachine(ownerMachine))
        {
            // 活动权回到本机：若还控着远端，必须放下，否则光标已显示本机、钩子仍在吞输入
            if (_controllingRemote)
            {
                TakeLocalControl();
                return;
            }

            _isCursorOwner = true;
            ShowLocalCursor();
            return;
        }

        // 本机正在控该对端：Owner=对端是预期状态。布局用 dev:{id}，对端夺回时常广播机器名，必须按身份比。
        if (_controllingRemote
            && !string.IsNullOrEmpty(_activePeer)
            && _connections.SamePeerIdentity(ownerMachine, _activePeer))
        {
            _isCursorOwner = false;
            _focusOnLocal = false;
            ApplyInactiveCursorPresentation();
            return;
        }

        // 活动权归其它机器：本机变为非活动；若在控远端则放下（第三方抢了归属）
        _isCursorOwner = false;
        _focusOnLocal = false;
        ApplyInactiveCursorPresentation();
        if (_controllingRemote)
        {
            var peerToFlush = _activePeer;
            _controllingRemote = false;
            _activePeer = null;
            _peerSide = 0;
            _activePeerMobile = false;
            _remoteCursor.RelaxedExit = false;
            FlushForwardedKeysTo(peerToFlush);
            ControlTargetChanged?.Invoke(null);
            AppLog.Info($"活动权归 {ownerMachine}，已放下对 {_connections.DisplayNameOf(peerToFlush)} 的控制");
        }

        _receivingRemoteControl = false;
    }

    /// <summary>活动对端断线：补发未抬起的按键（含修饰键）。</summary>
    public void OnPeerDisconnected(string peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        if (_controllingRemote
            && _connections.SamePeerIdentity(_activePeer, peer))
        {
            BeginLinkHold();
            return;
        }

        if (!_controllingRemote)
            _forwardedKeys.Clear();
    }

    private void BeginLinkHold()
    {
        var peer = _activePeer;
        if (string.IsNullOrEmpty(peer)) return;
        FlushForwardedKeysTo(peer);
        var (nx, ny) = _remoteCursor.Clamped01();
        _linkHoldPeer = peer;
        _linkHoldSide = _peerSide;
        _linkHoldNx = nx;
        _linkHoldNy = ny;
        var gen = Interlocked.Increment(ref _linkHoldGen);
        AppLog.Info($"对端短暂断开，保持控屏等待重连 peer={peer}");
        _ = ResumeOrDropLinkHoldAsync(gen);
    }

    private async Task ResumeOrDropLinkHoldAsync(int gen)
    {
        var deadline = Environment.TickCount64 + RemoteControlLinkHold.GraceMs;
        while (Environment.TickCount64 < deadline)
        {
            if (gen != Volatile.Read(ref _linkHoldGen)) return;
            var peer = _linkHoldPeer;
            if (string.IsNullOrEmpty(peer)) return;
            if (_connections.IsPeerReachable(peer))
            {
                PostToHookThread(() => FinishLinkHoldResume(gen));
                return;
            }

            try { await Task.Delay(RemoteControlLinkHold.PollMs).ConfigureAwait(false); }
            catch { return; }
        }

        if (gen != Volatile.Read(ref _linkHoldGen)) return;
        PostToHookThread(() => FinishLinkHoldDrop(gen));
    }

    private void FinishLinkHoldResume(int gen)
    {
        if (gen != _linkHoldGen) return;
        var peer = _linkHoldPeer;
        var side = _linkHoldSide;
        var nx = _linkHoldNx;
        var ny = _linkHoldNy;
        ClearLinkHold();
        if (string.IsNullOrEmpty(peer) || !_connections.IsPeerReachable(peer))
        {
            DropControlAfterLinkLoss(peer);
            return;
        }

        AppLog.Info($"对端已重连，恢复控屏 peer={peer}");
        SwitchToPeer(peer, nx, ny, side);
    }

    private void FinishLinkHoldDrop(int gen)
    {
        if (gen != _linkHoldGen) return;
        var peer = _linkHoldPeer;
        ClearLinkHold();
        DropControlAfterLinkLoss(peer);
    }

    private void DropControlAfterLinkLoss(string? peer)
    {
        _controllingRemote = false;
        _activePeer = null;
        _peerSide = 0;
        _activePeerMobile = false;
        _remoteCursor.RelaxedExit = false;
        if (!string.IsNullOrEmpty(peer))
            FlushForwardedKeysTo(peer);
        ControlTargetChanged?.Invoke(null);
        BecomeCursorOwner(broadcast: true);
    }

    private void ClearLinkHold()
    {
        Interlocked.Increment(ref _linkHoldGen);
        _linkHoldPeer = null;
        _linkHoldSide = 0;
        _linkHoldNx = 0;
        _linkHoldNy = 0;
    }

    public void SwitchToPeer(string peer, double entryX, double entryY, int peerSide)
    {
        // 控对端需可达，且交集含 InjectInput（旧端无 Caps 视为具备全量本机能力）
        if (!_connections.IsPeerReachable(peer))
        {
            AppLog.Warn($"穿边中止：对端不可达 {peer}");
            return;
        }

        if (!_connections.PeerSupports(peer, PeerCaps.InjectInput))
        {
            AppLog.Warn($"穿边中止：对端无 InjectInput {peer}");
            return;
        }

        AppLog.Info($"穿边切换 → {peer} side={peerSide} mobile={_connections.IsMobilePeer(peer)}");
        var wasControllingOther = _controllingRemote;
        if (_controllingRemote
            && !string.IsNullOrEmpty(_activePeer)
            && !_connections.SamePeerIdentity(_activePeer, peer))
            FlushForwardedKeysTo(_activePeer);

        if (_hasSavedLocalPos == false && _lastX != 0)
        {
            _savedLocalX = _lastX;
            _savedLocalY = _lastY;
            _hasSavedLocalPos = true;
        }

        _controllingRemote = true;
        _receivingRemoteControl = false;
        _focusOnLocal = false;
        _activePeer = peer;
        _peerSide = peerSide;
        _activePeerMobile = _connections.IsMobilePeer(peer);
        SyncEdgeCrossMode();
        _edgeGate.Reset();
        _switchedToRemoteAtTick = Environment.TickCount64;
        _remoteCursor.RelaxedExit = _activePeerMobile;
        _remoteCursor.EntryStickyEnabled = _edgeGate.UseEntrySticky && !_activePeerMobile;
        _remoteCursor.BeginRemote(entryX, entryY, peerSide);
        ResetRemoteMoveState();
        ArmSwitchCooldown();
        _isCursorOwner = false;
        PinLocalCursorForRemoteControl();
        ApplyInactiveCursorPresentation();
        _ = BroadcastCursorOwnerAsync(peer);

        ControlTargetChanged?.Invoke(peer);
        var (sx, sy) = _remoteCursor.Clamped01();
        SendSwitchAsync(peer, sx, sy);
        EdgeFileDrag?.NotifyCursorPeer(peer);
        SyncHeldModifiersIntoPeer(peer, injectLocalUp: !wasControllingOther);
    }

    /// <summary>控远端时将本机光标钉在虚拟桌面中部，用相对位移驱动对端虚拟坐标。</summary>
    private void PinLocalCursorForRemoteControl()
    {
        VirtualScreen.GetCenter(out var cx, out var cy);
        NativeMethods.SetCursorPos(cx, cy);
        _lastX = cx;
        _lastY = cy;
        VirtualScreen.GetBounds(out _, out _, out _pinScreenW, out _pinScreenH);
    }

    private void ArmSwitchCooldown()
        => _switchCooldownUntilTick = Environment.TickCount64 + SwitchCooldownMs;

    private bool InSwitchCooldown()
        => Environment.TickCount64 < _switchCooldownUntilTick;

    private void SendSwitchAsync(string peer, double x, double y)
    {
        // 与后续修饰键 Down 同一队列，保证「先切焦点、再补修饰键」的顺序
        EnqueueSend(peer, MessageType.SwitchFocus, MessageCodec.JsonBytes(new SwitchFocusPayload
        {
            TargetMachine = peer,
            EntryX = x,
            EntryY = y
        }));
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);

        var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
        var injectedMouse = MauiInputInjector.IsInjectedMouse(info.flags, info.dwExtraInfo);
        ProjectionHostCursor.OnHookMouse(injectedMouse);
        var msg = wParam.ToInt32();
        if (injectedMouse)
        {
            if (_receivingRemoteControl && _settings.TransferFile)
                CaptureRemoteInjectedDrag(msg, info.pt.X, info.pt.Y);
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        Volatile.Write(ref _lastHookEventTick, Environment.TickCount64);
        if (msg == NativeMethods.WM_LBUTTONDOWN)
            _hookLeftDown = true;
        else if (msg == NativeMethods.WM_LBUTTONUP)
            _hookLeftDown = false;

        if (msg == NativeMethods.WM_LBUTTONUP)
        {
            WindowsDragPaths.NoteButtonUp();
            EdgeFileDragCapture.Disarm();
            if (_edgeDragSwallowLeftUp)
            {
                _edgeDragSwallowLeftUp = false;
                if (_controllingRemote)
                    return (IntPtr)1;
            }

            if (EdgeFileDrag?.IsRemoteHolding == true)
            {
                EdgeFileDrag.ReleaseRemoteHold();
                return (IntPtr)1;
            }

            if (EdgeFileDrag?.IsHolding == true)
            {
                EdgeFileDrag.Finish();
                if (_controllingRemote)
                    return (IntPtr)1;
            }
        }

        VirtualScreen.GetBounds(out var screenL, out var screenT, out var screenW, out var screenH);
        var centerX = screenL + screenW / 2;
        var centerY = screenT + screenH / 2;
        if (_controllingRemote && _pinScreenW > 0
            && (screenW != _pinScreenW || screenH != _pinScreenH))
        {
            PinLocalCursorForRemoteControl();
            return (IntPtr)1;
        }

        if (msg is NativeMethods.WM_MOUSEMOVE or NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_MOUSEWHEEL or NativeMethods.WM_MOUSEHWHEEL)
        {
            _lastPhysicalInputTick = Environment.TickCount64;
            if (!_controllingRemote)
            {
                _savedLocalX = info.pt.X;
                _savedLocalY = info.pt.Y;
                _hasSavedLocalPos = true;
            }
        }

        // 物理键鼠夺回活动权（注入已在上方过滤，故被控时移动也可夺回）
        if (msg is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_MOUSEWHEEL or NativeMethods.WM_MOUSEHWHEEL)
        {
            _lastLocalEngageTick = Environment.TickCount64;
            TryClaimPhysicalInput();
        }

        // 穿边拖文件：只记按下时刻；真正读 Shell 在靠近边缘时 Prefetch（避免每次点击起线程）
        if (msg == NativeMethods.WM_LBUTTONDOWN && !_controllingRemote && _settings.TransferFile)
            WindowsDragPaths.NoteButtonDown(info.pt.X, info.pt.Y);
        else if (msg == NativeMethods.WM_MOUSEMOVE && !_controllingRemote)
        {
            TryClaimPhysicalInput();
        }

        if (!_controllingRemote && msg == NativeMethods.WM_MOUSEMOVE)
        {
            // 回调内只登记最新坐标：边缘判定/切换/日志交给工作线程（≤250Hz 合帧），
            // 高回报率鼠标下也不再占满回调线程（占满即被系统摘钩子 → 成串丢键）。
            PublishMove(info.pt.X, info.pt.Y);
            _lastX = info.pt.X;
            _lastY = info.pt.Y;
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        if (_controllingRemote && !string.IsNullOrEmpty(_activePeer))
        {
            if (msg == NativeMethods.WM_MOUSEMOVE)
            {
                // 本机光标钉在虚拟桌面中部：位移相对该中心（与是否「隐藏边缘光标」无关）
                var dx = info.pt.X - centerX;
                var dy = info.pt.Y - centerY;
                _lastX = info.pt.X;
                _lastY = info.pt.Y;

                // 钉中心自己产生的回声：不再转发，避免钩子被空事件占满
                if (dx == 0 && dy == 0)
                    return (IntPtr)1;

                bool applied;
                lock (_remoteCursorGate)
                {
                    applied = _remoteCursor.TryApplyPixelDelta(dx, dy, screenW, screenH);
                    if (applied)
                    {
                        _remoteNavDx = dx;
                        _remoteNavDy = dy;
                        if (_settings.MoveMouseRelatively)
                        {
                            _remoteRelDx += dx;
                            _remoteRelDy += dy;
                        }
                    }
                }

                if (!applied)
                {
                    // 钉中心失败导致巨位移：忽略本帧，重新钉住，避免虚拟坐标冲出界甩回本机
                    PinLocalCursorForRemoteControl();
                    return (IntPtr)1;
                }

                PublishRemoteMove();
                NativeMethods.SetCursorPos(centerX, centerY);
                return (IntPtr)1;
            }

            if (msg is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_LBUTTONUP
                or NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_RBUTTONUP
                or NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_MBUTTONUP)
            {
                if (EdgeFileDrag?.IsHolding == true)
                    return (IntPtr)1;
                var (button, down) = msg switch
                {
                    NativeMethods.WM_LBUTTONDOWN => (0, true),
                    NativeMethods.WM_LBUTTONUP => (0, false),
                    NativeMethods.WM_RBUTTONDOWN => (1, true),
                    NativeMethods.WM_RBUTTONUP => (1, false),
                    NativeMethods.WM_MBUTTONDOWN => (2, true),
                    _ => (2, false)
                };
                EnqueueSend(_activePeer, MessageType.MouseButton,
                    MessageCodec.JsonBytes(new MouseButtonPayload { Button = button, Down = down }));
                return (IntPtr)1;
            }

            if (msg is NativeMethods.WM_MOUSEWHEEL or NativeMethods.WM_MOUSEHWHEEL)
            {
                if (EdgeFileDrag?.IsHolding == true)
                    return (IntPtr)1;
                var delta = (short)((info.mouseData >> 16) & 0xFFFF);
                EnqueueSend(_activePeer, MessageType.MouseWheel,
                    MessageCodec.JsonBytes(new MouseWheelPayload
                    {
                        Delta = delta,
                        Horizontal = msg == NativeMethods.WM_MOUSEHWHEEL
                    }));
                return (IntPtr)1;
            }
        }

        _lastX = info.pt.X;
        _lastY = info.pt.Y;
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
            return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);

        var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
        if (MauiInputInjector.IsInjectedKey(info.flags, info.dwExtraInfo))
            return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);

        Volatile.Write(ref _lastHookEventTick, Environment.TickCount64);
        var msg = wParam.ToInt32();
        var down = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;

        ModifierKeyRelease.ObservePhysicalKey((int)info.vkCode, down);

        if (down)
        {
            _lastPhysicalInputTick = Environment.TickCount64;
            _lastLocalEngageTick = Environment.TickCount64;
            TryClaimPhysicalInput();
        }

        // 热键走 RegisterHotKey：钩子既不转发也不吞组合键。
        // 注意：在 LL 钩子里 return 1 会让该键不再进入系统热键匹配，WM_HOTKEY 就不会来，
        // 所以这里一律放行，只是别把触发键当成普通按键转给对端。
        if (!_hotkeyHookFallback && IsRegisteredHotkeyKey(info.vkCode))
        {
            if (down && ModifierKeyRelease.IsCtrlAltPhysicallyHeld())
            {
                _hotkeyDownVk = (int)info.vkCode;
                return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
            }

            if (!down && _hotkeyDownVk == (int)info.vkCode)
            {
                _hotkeyDownVk = 0;
                return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
            }
        }

        if (_hotkeyHookFallback && down && ModifierKeyRelease.IsCtrlAltPhysicallyHeld())
        {
            var peerBefore = _controllingRemote ? _activePeer : null;
            var triggerVk = (ushort)info.vkCode;
            if (HandleHotkey(triggerVk))
            {
                ReleaseModifiersAfterHotkey(peerBefore, triggerVk);
                return (IntPtr)1;
            }
        }

        if (EdgeFileDrag?.IsRemoteHolding == true)
        {
            if (down && info.vkCode == 0x1B)
            {
                EdgeFileDrag.CancelRemoteHold();
                _edgeDragSwallowLeftUp = true;
            }

            return (IntPtr)1;
        }

        if (EdgeFileDrag?.IsHolding == true && _controllingRemote)
        {
            if (down && info.vkCode == 0x1B)
            {
                EdgeFileDrag.Cancel();
                _edgeDragSwallowLeftUp = true;
            }

            return (IntPtr)1;
        }

        // 本机懒粘贴：Ctrl+V / Shift+Insert 先拉取再重放
        if (!_controllingRemote && down)
        {
            var vk = (int)info.vkCode;
            var isPaste = (vk == 0x56 && IsCtrlDown() && !IsAltDown() && !IsWinDown())
                          || (vk == 0x2D && IsShiftDown() && !IsCtrlDown() && !IsAltDown() && !IsWinDown());
            if (isPaste && TryHandleLocalFilePasteHotkey?.Invoke() == true)
                return (IntPtr)1;
        }

        if (_controllingRemote && !string.IsNullOrEmpty(_activePeer))
        {
            var extended = (info.flags & 1) != 0;
            SendKeyAsync(_activePeer, (ushort)info.vkCode, down, extended);
            return (IntPtr)1;
        }

        return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    /// <summary>
    /// 本机物理键鼠活动：成为活动电脑、显示光标，并通知其它机器进入非活动态。
    /// 正在主动控制远端时不抢（活动面应留在对端）。
    /// </summary>
    private void TryClaimPhysicalInput()
    {
        if (_controllingRemote) return; // 本机正在控远端：输入仍转发，活动面在对端
        if (_isCursorOwner && !_receivingRemoteControl) return; // 已是活动机
        if (InSwitchCooldown() && _receivingRemoteControl) return; // 刚切入被控，忽略切入瞬间误判
        if (_receivingRemoteControl && EdgeCrossSuppress.IsActive) return;

        _receivingRemoteControl = false;
        BecomeCursorOwner(broadcast: true);
    }

    private void BecomeCursorOwner(bool broadcast)
    {
        _isCursorOwner = true;
        ShowLocalCursor();
        if (broadcast)
            _ = BroadcastCursorOwnerAsync(LocalPeerIdentity.LocalOwnerKey());
    }

    /// <summary>
    /// 退出集群 / 布局仅剩本机 / 断开前：结束远端控制态并强制显示本机光标。
    /// </summary>
    public void RestoreCursorWhenLeavingCluster()
    {
        ClearLinkHold();
        var wasRemote = _controllingRemote || _receivingRemoteControl || !_isCursorOwner;
        _controllingRemote = false;
        _receivingRemoteControl = false;
        _activePeer = null;
        _peerSide = 0;
        _activePeerMobile = false;
        _remoteCursor.RelaxedExit = false;
        _focusOnLocal = true;
        _isCursorOwner = true;
        _edgeGate.Reset();
        ShowLocalCursor();
        if (wasRemote)
        {
            try { ControlTargetChanged?.Invoke(null); } catch { /* ignore */ }
        }
    }

    /// <summary>非活动机：启用隐藏则藏光标；关闭则居中可见。</summary>
    private void ApplyInactiveCursorPresentation()
    {
        if (_settings.HideMouseAtEdge)
            HideLocalCursor();
        else
        {
            ShowLocalCursor();
            PinLocalCursorForRemoteControl();
        }
    }

    /// <summary>
    /// ShowCursor 计数按线程维护；必须在安装 LL 钩子的线程上调整。
    /// 钩子在独立泵线程时用其 SynchronizationContext.Send 短等。
    /// </summary>
    private void RunOnHookThread(Action action)
    {
        if (_hookThreadId != 0 && Environment.CurrentManagedThreadId == _hookThreadId)
        {
            action();
            return;
        }

        var sc = _hookSync;
        if (sc == null)
        {
            action();
            return;
        }

        try
        {
            sc.Send(_ =>
            {
                try { action(); }
                catch { /* ignore */ }
            }, null);
        }
        catch (NotSupportedException)
        {
            try { sc.Post(_ => { try { action(); } catch { /* ignore */ } }, null); }
            catch { /* ignore */ }
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void UpdateEdgeStick(int x, int y, int screenL, int screenT, int right, int bottom)
    {
        var side = 0;
        if (x <= screenL) side = -1;
        else if (x >= right) side = 1;
        else if (_settings.TwoRow && y <= screenT) side = -2;
        else if (_settings.TwoRow && y >= bottom) side = 2;

        if (side == 0)
        {
            _edgeStickSide = 0;
            _edgeStickTick = 0;
            return;
        }

        if (_edgeStickSide != side)
        {
            _edgeStickSide = side;
            _edgeStickTick = Environment.TickCount64;
        }
    }

    private bool EdgeStickReady(int side)
        => side != 0
           && _edgeStickSide == side
           && _edgeStickTick > 0
           && Environment.TickCount64 - _edgeStickTick >= EdgeStickAdmitMs;

    /// <summary>远端出边（跨屏后回到本机）失败原因：同一原因 1.2 秒只记一次。</summary>
    private void LogRemoteExit(string stage, string detail)
    {
        // 按时间节流：出边失败阶段会在「未达阈值 / 没有邻居」之间交替，只按 stage 会每帧刷屏
        var now = Environment.TickCount64;
        if (now - _remoteExitLogTick < 1200)
            return;
        _remoteExitLogKey = stage;
        _remoteExitLogTick = now;
        AppLog.Info($"远端出边未通过：{stage}；{detail} activePeer={_activePeer} peerSide={_peerSide}");
    }

    private void MaybeLogEdgeBlocked(bool onEdge, bool pauseExtend, bool easyOff = false, bool cooldown = false,
        bool fullscreen = false)
    {
        if (!onEdge) return;
        var now = Environment.TickCount64;
        if (now - _lastEdgeDiagTick < 1500) return;
        _lastEdgeDiagTick = now;
        var slots = GetLayoutSlots();
        var localIdx = FindLocalSlotIndex(slots);
        var side = _edgeStickSide;
        var neighbor = side == 0
            ? null
            : FindOccupiedNeighborOf(slots, localIdx, horizontal: side is -1 or 1, dir: side < 0 ? -1 : 1);
        AppLog.Info(
            $"穿边未切换 side={side} neighbor={neighbor ?? "(无)"} easyOff={easyOff} pauseExtend={pauseExtend} " +
            $"fullscreen={fullscreen} cooldown={cooldown} localIdx={localIdx} stickMs={Math.Max(0, now - _edgeStickTick)} hooks={HooksInstalled}");
    }

    private void HideLocalCursor()
    {
        if (!_settings.HideMouseAtEdge) return;
        RunOnHookThread(() =>
        {
            // 确保本线程计数 < 0；限次，避免异常计数把钩子线程卡死
            for (var i = 0; i < 8 && NativeMethods.ShowCursor(false) >= 0; i++) { }
        });
    }

    private void ShowLocalCursor()
    {
        RunOnHookThread(() =>
        {
            // 恢复本线程计数到可见 (>= 0)；限次，避免死循环
            for (var i = 0; i < 8 && NativeMethods.ShowCursor(true) < 0; i++) { }
        });
    }

    private async Task BroadcastCursorOwnerAsync(string ownerMachine)
    {
        try
        {
            // 防抖：避免物理移动每帧狂广播
            var now = Environment.TickCount64;
            if (now - _lastCursorOwnerBroadcastTick < 80) return;
            _lastCursorOwnerBroadcastTick = now;

            var payload = MessageCodec.JsonBytes(new CursorOwnerPayload { OwnerMachine = ownerMachine });
            await _connections.BroadcastAsync(MessageType.CursorOwner, payload).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    private bool HandleHotkey(int vk)
    {
        // 切换机器 F1-F4 / 1-4 → 布局固定 4 格（单行左→右；双行上排 F1 F2、下排 F3 F4）
        if (_settings.SwitchHotkeyMode != 2)
        {
            var slots = GetLayoutSlots();
            int idx = -1;
            if (_settings.SwitchHotkeyMode == 0 && vk is >= 0x70 and <= 0x73) // F1-F4 → 布局格 0-3
                idx = vk - 0x70;
            if (_settings.SwitchHotkeyMode == 1 && vk is >= 0x31 and <= 0x34) // 1-4
                idx = vk - 0x31;
            if (idx >= 0 && idx < slots.Length && !string.IsNullOrWhiteSpace(slots[idx]))
            {
                var target = slots[idx]!;
                if (IsLocalMachine(target))
                {
                    VirtualScreen.GetBounds(out var l, out var t, out var w, out var h);
                    TakeLocalControl(l + w * 0.5, t + h * 0.5);
                }
                else
                    _ = TryHotkeySwitchToPeer(target);
                return true;
            }
        }

        if (MatchKey(vk, _settings.HotkeyReconnect))
        {
            _ = _connections.ReconnectNowAsync();
            return true;
        }

        if (MatchKey(vk, _settings.HotkeyExit))
        {
            MainThread.BeginInvokeOnMainThread(MauiCloseToTray.RequestExit);
            return true;
        }

        if (MatchKey(vk, _settings.HotkeySettings))
        {
            RequestShowUi?.Invoke();
            return true;
        }

        if (MatchKey(vk, _settings.HotkeyLock))
        {
            EasyMouseEnabled = !EasyMouseEnabled;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 热键触发后：对端补发修饰键抬起；本机注入抬起，避免切换控制权后物理 KEYUP 被吞。
    /// </summary>
    private void ReleaseModifiersAfterHotkey(string? peerThatReceivedMods, ushort triggerVk)
    {
        if (!string.IsNullOrEmpty(peerThatReceivedMods))
        {
            foreach (var (vk, ext) in ModifierKeyRelease.All)
                SendKeyAsync(peerThatReceivedMods, vk, down: false, extended: ext);
            SendKeyAsync(peerThatReceivedMods, triggerVk, down: false, extended: false);
        }

        foreach (var (vk, ext) in ModifierKeyRelease.All)
        {
            if (!ModifierKeyRelease.IsPhysicallyDown(vk)) continue;
            MauiInputInjector.Key(new KeyEventPayload
            {
                VirtualKey = vk,
                Down = false,
                Extended = ext
            });
        }

        if (ModifierKeyRelease.IsPhysicallyDown(triggerVk))
        {
            MauiInputInjector.Key(new KeyEventPayload
            {
                VirtualKey = triggerVk,
                Down = false,
                Extended = false
            });
        }
    }

    private static bool MatchKey(int vk, string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Equals("Disable", StringComparison.OrdinalIgnoreCase))
            return false;
        key = key.Trim().ToUpperInvariant();
        if (key.Length == 1) return vk == key[0];
        return false;
    }

    /// <summary>
    /// 托盘/UI 强制跳转到布局中的机器：任意穿边模式可用，落点屏幕中央。
    /// 与鼠标穿边门控 / EasyMouse / SwitchHotkeyMode 无关。
    /// </summary>
    public bool TrySwitchToMachine(string machineName)
    {
        if (string.IsNullOrWhiteSpace(machineName)) return false;
        machineName = machineName.Trim();

        _switchCooldownUntilTick = 0;
        _edgeGate.Reset();

        if (IsLocalMachine(machineName))
        {
            VirtualScreen.GetBounds(out var l, out var t, out var w, out var h);
            TakeLocalControl(l + w * 0.5, t + h * 0.5);
            return true;
        }

        if (!_connections.IsPeerReachable(machineName))
        {
            AppLog.Warn($"托盘切换失败：对端不可达 {machineName}");
            return false;
        }

        if (!_connections.PeerSupports(machineName, PeerCaps.InjectInput))
        {
            AppLog.Warn($"托盘切换失败：对端无 InjectInput（手机/平板请开启无障碍）{machineName}");
            return false;
        }

        if (IsEdgeCrossExcluded?.Invoke(machineName) == true)
        {
            AppLog.Warn($"托盘切换失败：对端被扩展屏排除 {machineName}");
            return false;
        }

        SwitchToPeer(machineName, 0.5, 0.5, peerSide: 0);
        return true;
    }

    /// <summary>热键切换到布局中的对端（含手机/平板：有 InjectInput 即可）。</summary>
    private bool TryHotkeySwitchToPeer(string peer)
    {
        if (!_connections.IsPeerReachable(peer))
        {
            AppLog.Warn($"热键切换失败：对端不可达 {peer}");
            return false;
        }

        if (!_connections.PeerSupports(peer, PeerCaps.InjectInput))
        {
            AppLog.Warn($"热键切换失败：对端无 InjectInput（手机/平板请开启无障碍）{peer}");
            return false;
        }

        if (IsEdgeCrossExcluded?.Invoke(peer) == true)
        {
            AppLog.Warn($"热键切换失败：对端被扩展屏排除 {peer}");
            return false;
        }

        SwitchToPeer(peer, 0.5, 0.5, ResolvePeerSide(peer));
        return true;
    }

    private static bool IsCtrlDown() => ModifierKeyRelease.IsCtrlHeld();
    private static bool IsShiftDown() => ModifierKeyRelease.IsShiftHeld();
    private static bool IsAltDown() => ModifierKeyRelease.IsAltHeld();
    private static bool IsWinDown() => ModifierKeyRelease.IsWinHeld();

    /// <summary>
    /// 固定 4 格布局（与设置页矩阵一致）：
    /// 单行 [0][1][2][3]；双行 [0][1] / [2][3]。空槽占位，不压缩序号。
    /// </summary>
    private string?[] GetLayoutSlots()
    {
        if (Interlocked.Exchange(ref _slotsDirty, 0) == 1)
            RebuildSlots();

        return _slots;
    }

    private void RebuildSlots()
    {
        _settings.EnsureLocalMachineSlot();
        var slots = new string?[4];
        for (var i = 0; i < 4; i++)
        {
            var name = i < _settings.MachineSlots.Count ? (_settings.MachineSlots[i] ?? "").Trim() : "";
            if (name.Length == 0)
            {
                slots[i] = null;
                continue;
            }

            // 该格自己的身份键（同名两台各到自己那台）
            var key = _settings.SlotPeerId(i);
            // 本机槽位永远存机器名：从对端穿回来时靠 IsLocalMachine(名字) 认领本机，
            // 存成 dev:{id} 会让「回到本机」被判成「不可达对端」而卡在远端出不去。
            slots[i] = IsLocalMachine(name) ? name : ResolveEdgePeerNameForInput(key.Length > 0 ? key : name);
        }

        _slots = slots;
    }

    private string ResolveEdgePeerNameForInput(string slotKey)
    {
        var slotName = _connections.DisplayNameOf(slotKey);
        var resolved = RemoteBindingHelper.ResolveEdgePeerName(_settings, slotName);
        if (string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved, slotName, StringComparison.OrdinalIgnoreCase))
            return slotKey;
        if (_connections.IsPeerEdgeMouseCapable(resolved))
            return resolved;
        return slotKey;
    }

    private int ResolvePeerSide(string peer)
    {
        var slots = GetLayoutSlots();
        var localIdx = FindLocalSlotIndex(slots);
        var peerIdx = FindSlotIndex(slots, peer);
        if (localIdx < 0 || peerIdx < 0) return 0;

        var cols = _settings.TwoRow ? 2 : 4;
        var localRow = localIdx / cols;
        var localCol = localIdx % cols;
        var peerRow = peerIdx / cols;
        var peerCol = peerIdx % cols;

        if (peerRow == localRow && peerCol < localCol) return -1;
        if (peerRow == localRow && peerCol > localCol) return 1;
        if (peerCol == localCol && peerRow < localRow) return -2;
        if (peerCol == localCol && peerRow > localRow) return 2;
        // 不相邻时按主轴近似
        if (Math.Abs(peerCol - localCol) >= Math.Abs(peerRow - localRow))
            return peerCol < localCol ? -1 : 1;
        return peerRow < localRow ? -2 : 2;
    }

    private int FindSlotIndex(string?[] slots, string peer)
    {
        for (var i = 0; i < slots.Length; i++)
        {
            if (string.Equals(slots[i], peer, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        // 传进来的是机器名（托盘/热键）而槽位存的是身份键时，按显示名再比一次
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { Length: > 0 } key) continue;
            if (string.Equals(_connections.DisplayNameOf(key), peer, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private int FindLocalSlotIndex(string?[] slots)
    {
        _ = slots;
        _settings.EnsureLocalMachineSlot();
        for (var i = 0; i < 4; i++)
        {
            var physical = i < _settings.MachineSlots.Count ? _settings.MachineSlots[i] : null;
            if (!string.IsNullOrWhiteSpace(physical) && IsLocalMachine(physical))
                return i;
        }

        return -1;
    }

    private static bool IsLocalMachine(string? name)
        => LocalPeerIdentity.MatchesLocal(name);

    /// <summary>该格是不是本机：机器名直接比，身份键（dev:{id}）先解析成显示名再比。</summary>
    private bool IsLocalSlot(string? key)
    {
        if (IsLocalMachine(key)) return true;
        if (string.IsNullOrWhiteSpace(key) || !PeerId.IsDeviceKey(key)) return false;
        return IsLocalMachine(_connections.DisplayNameOf(key));
    }

    private void CaptureRemoteInjectedDrag(int msg, int x, int y)
    {
        if (msg == NativeMethods.WM_LBUTTONDOWN)
        {
            _injectedLeftDown = true;
            WindowsDragPaths.NoteButtonDown(x, y);
            return;
        }

        if (msg == NativeMethods.WM_LBUTTONUP)
        {
            _injectedLeftDown = false;
            if (EdgeFileDrag?.IsHolding != true)
            {
                WindowsDragPaths.NoteButtonUp();
                EdgeFileDragCapture.Disarm();
            }

            return;
        }

        if (msg != NativeMethods.WM_MOUSEMOVE || !_injectedLeftDown)
            return;

        VirtualScreen.GetBounds(out var screenL, out var screenT, out var screenW, out var screenH);
        if (NearVirtualEdge(x, y, screenL, screenT, screenW, screenH))
        {
            EdgeFileDragCapture.Arm();
            WindowsDragPaths.PrefetchIfNeeded();
        }
        else
            EdgeFileDragCapture.Disarm();
    }

    /// <summary>距虚拟桌面外缘 ≤ margin 像素（用于提前挂拖放接收条，又不干扰中央拖影）。</summary>
    private static bool NearVirtualEdge(int x, int y, int screenL, int screenT, int screenW, int screenH, int margin = 28)
    {
        var right = screenL + screenW - 1;
        var bottom = screenT + screenH - 1;
        return x <= screenL + margin || x >= right - margin
               || y <= screenT + margin || y >= bottom - margin;
    }

    /// <summary>
    /// 仅在「虚拟桌面」外缘且继续向外移动时切换，避免副屏整块被当成主屏右/左边缘。
    /// </summary>
    private bool TryDetectEdgePeer(int x, int y, int prevX, int prevY,
        int screenL, int screenT, int screenW, int screenH,
        out string? peer, out double entryX, out double entryY, out int peerSide)
    {
        peer = null;
        entryX = 0.5;
        entryY = screenH <= 1 ? 0.5 : Math.Clamp((y - screenT) / (double)(screenH - 1), 0, 1);
        peerSide = 0;

        var right = screenL + screenW - 1;
        var bottom = screenT + screenH - 1;

        if (_settings.BlockMouseAtCorners)
        {
            const int c = 8;
            if ((x <= screenL + c || x >= right - c) && (y <= screenT + c || y >= bottom - c))
                return false;
        }

        var slots = GetLayoutSlots();
        var localIdx = FindLocalSlotIndex(slots);
        if (localIdx < 0) return false;

        bool IsValidPeer(string? name) =>
            !string.IsNullOrWhiteSpace(name)
            && !IsLocalSlot(name)
            && _connections.IsPeerEdgeMouseCapable(name!)
            && IsEdgeCrossExcluded?.Invoke(name!) != true;

        var nx = screenW <= 1 ? 0.5 : Math.Clamp((x - screenL) / (double)(screenW - 1), 0, 1);
        var ey = entryY;
        var now = Environment.TickCount64;

        // 继续外推，或已贴边停留足够久（Windows 夹住光标后常不再产生「更外」位移）
        if (x <= screenL && (x <= prevX || EdgeStickReady(-1)))
        {
            var name = FindOccupiedNeighborOf(slots, localIdx, horizontal: true, dir: -1);
            if (IsValidPeer(name) && _edgeGate.TryAdmit(-1, now))
            {
                peer = name;
                peerSide = -1;
                entryX = 0.999;
                entryY = ey;
                return true;
            }

            return false;
        }

        if (x >= right && (x >= prevX || EdgeStickReady(1)))
        {
            var name = FindOccupiedNeighborOf(slots, localIdx, horizontal: true, dir: +1);
            if (IsValidPeer(name) && _edgeGate.TryAdmit(1, now))
            {
                peer = name;
                peerSide = 1;
                entryX = 0.001;
                entryY = ey;
                return true;
            }

            return false;
        }

        if (_settings.TwoRow)
        {
            if (y <= screenT && (y <= prevY || EdgeStickReady(-2)))
            {
                var name = FindOccupiedNeighborOf(slots, localIdx, horizontal: false, dir: -1);
                if (IsValidPeer(name) && _edgeGate.TryAdmit(-2, now))
                {
                    peer = name;
                    peerSide = -2;
                    entryX = nx;
                    entryY = 0.999;
                    return true;
                }

                return false;
            }

            if (y >= bottom && (y >= prevY || EdgeStickReady(2)))
            {
                var name = FindOccupiedNeighborOf(slots, localIdx, horizontal: false, dir: +1);
                if (IsValidPeer(name) && _edgeGate.TryAdmit(2, now))
                {
                    peer = name;
                    peerSide = 2;
                    entryX = nx;
                    entryY = 0.001;
                    return true;
                }

                return false;
            }
        }

        return false;
    }

    private void SyncEdgeCrossMode()
    {
        var mode = _settings.EdgeCrossMode switch
        {
            1 => EdgeCrossMode.DoubleTap,
            2 => EdgeCrossMode.SpeedBurst,
            3 => EdgeCrossMode.HotkeyOnly,
            _ => EdgeCrossMode.BarrierFree
        };
        if (_edgeGate.Mode == mode) return; // 逐帧调用也不重建内部状态
        _edgeGate.Mode = mode;
        if (_controllingRemote)
            _remoteCursor.EntryStickyEnabled = _edgeGate.UseEntrySticky && !_activePeerMobile;
    }

    /// <summary>
    /// 控制远端时虚拟光标出界：按远端机器在布局中的位置找下一台。
    /// 下一台是本机则收回控制；是其它电脑则切换过去（环形两端可互通）。
    /// </summary>
    private bool TryNavigateFromRemoteVirtual(int dx, int dy)
    {
        if (string.IsNullOrEmpty(_activePeer)) return false;
        if (EdgeCrossSuppress.IsActive)
        {
            _remoteCursor.ClampInside();
            return false;
        }

        var now = Environment.TickCount64;
        var (cx0, cy0) = _remoteCursor.Clamped01();

        // 粘滞进入边 + 过冲：避免入口微抖立刻甩回本机
        if (!_remoteCursor.TryGetExitDirection(dx, dy, _settings.TwoRow, out var dirH, out var dirVSide))
        {
            // 过冲积累中已算出界几何边，勿标成「内侧」，否则极速 inlandDepth 会被贴边坐标冲掉
            var onGeomEdge = _remoteCursor.Nx <= 0 || _remoteCursor.Nx >= 1
                || (_settings.TwoRow && (_remoteCursor.Ny <= 0 || _remoteCursor.Ny >= 1));
            _edgeGate.Observe(cx0, cy0, onGeomEdge, now);
            // 远端出边失败的每一段都留痕：只靠代码推理已经排除了三轮，必须以运行时数据为准
            LogRemoteExit("未达出界阈值", $"nx={_remoteCursor.Nx:F3} ny={_remoteCursor.Ny:F3} " +
                                          $"dx={dx} dy={dy} sticky={_remoteCursor.EntryStickyEnabled} " +
                                          $"mode={_edgeGate.Mode}");
            return false;
        }

        var exitSide = dirH != 0 ? dirH : dirVSide;
        if (!_edgeGate.TryAdmitRemoteExit(exitSide, cx0, cy0, dx, dy, now, relaxed: _activePeerMobile))
        {
            if (_edgeGate.ShouldClampVirtualCursorOnReject)
                _remoteCursor.ClampInside();
            return false;
        }

        // dirVSide 为 -2/+2；布局邻居查找用 -1/+1
        var dirV = dirVSide == 0 ? 0 : (dirVSide < 0 ? -1 : 1);

        var slots = GetLayoutSlots();
        var activeIdx = FindSlotIndex(slots, _activePeer);
        if (activeIdx < 0)
        {
            LogRemoteExit("当前对端不在布局格内", $"activePeer={_activePeer} slots=[{string.Join(",", slots)}]");
            return false;
        }

        var horizontal = dirH != 0;
        var dir = horizontal ? dirH : dirV;
        var next = FindOccupiedNeighborOf(slots, activeIdx, horizontal, dir);

        if (string.IsNullOrWhiteSpace(next))
        {
            LogRemoteExit("出边方向没有邻居格", $"dirH={dirH} dirV={dirVSide} activeIdx={activeIdx} " +
                                                $"slots=[{string.Join(",", slots)}]");
            _remoteCursor.ClampInside();
            return false;
        }

        var (vx, vy) = _remoteCursor.Clamped01();
        if (IsLocalSlot(next))
        {
            AppLog.Info($"远端出边 → 回到本机 dirH={dirH} dirV={dirVSide} activeIdx={activeIdx}");
            // 远端往右出 → 进本机左边；远端往左出 → 进本机右边
            _peerSide = dirH != 0 ? -dirH : -dirVSide;
            if (dirH != 0)
                _remoteCursor.Set(dirH > 0 ? 0.08 : 0.92, Math.Clamp(vy, 0.05, 0.95));
            else
                _remoteCursor.Set(Math.Clamp(vx, 0.05, 0.95), dirV > 0 ? 0.08 : 0.92);
            var sourcePeer = _activePeer;
            var pullDrag = _hookLeftDown && _settings.TransferFile
                           && EdgeFileDrag?.IsRemoteHolding != true;
            TakeLocalControl();
            if (pullDrag && !string.IsNullOrEmpty(sourcePeer))
                EdgeFileDrag?.RequestRemoteOffer(sourcePeer, LocalPeerIdentity.MachineName);
            return true;
        }

        if (!_connections.IsPeerEdgeMouseCapable(next) || IsEdgeCrossExcluded?.Invoke(next) == true)
        {
            LogRemoteExit("邻居不能接收穿边", $"next={next} reachable={_connections.IsPeerReachable(next)} " +
                                              $"edgeCap={_connections.PeerSupports(next, PeerCaps.EdgeMouse)} " +
                                              $"excluded={IsEdgeCrossExcluded?.Invoke(next) == true}");
            _remoteCursor.ClampInside();
            return false;
        }

        // 跳到另一台远端
        var entryX = dirH < 0 ? 0.92 : dirH > 0 ? 0.08 : Math.Clamp(vx, 0.05, 0.95);
        var entryY = dirV < 0 ? 0.92 : dirV > 0 ? 0.08 : Math.Clamp(vy, 0.05, 0.95);
        var peerSide = dirH != 0 ? dirH : dirVSide;
        var hopSource = _activePeer;
        var hopPull = _hookLeftDown && _settings.TransferFile
                      && EdgeFileDrag?.IsRemoteHolding != true;
        SwitchToPeer(next, entryX, entryY, peerSide);
        if (hopPull && !string.IsNullOrEmpty(hopSource))
            EdgeFileDrag?.RequestRemoteOffer(hopSource, next);
        return true;
    }

    /// <summary>
    /// 按物理布局找邻居，再按需改写为投影远程名（远程未具备穿边能力时保持电脑名）。
    /// </summary>
    private string? FindOccupiedNeighborOf(string?[] slots, int fromIndex, bool horizontal, int dir)
    {
        // 必须用已解析的 slots：本机格已归一成机器名、对端格可能是投影改写名。
        // 早先这里回到 settings 重取 LayoutEdge.Neighbor(settings,…) → 拿到的是 dev:{id} 身份键，
        // 「回到本机」就被判成「不可达对端」而卡在远端，这是跨屏后回不来的直接原因。
        var key = LayoutEdge.Neighbor(slots, _settings.TwoRow, _settings.WrapMouse, fromIndex, horizontal, dir);
        return key == null ? null : ResolveEdgePeerNameForInput(key);
    }

    /// <summary>
    /// 按键只登记账本并入有序发送队列；真正的 socket 写由发送泵单线程串行执行。
    /// 钩子回调里绝不能 await，否则一次网络抖动就丢几十个按键。
    /// </summary>
    private void SendKeyAsync(string peer, ushort vk, bool down, bool extended)
    {
        _forwardedKeys.Observe(vk, down, extended);
        EnqueueSend(peer, MessageType.KeyEvent,
            MessageCodec.JsonBytes(new KeyEventPayload { VirtualKey = vk, Down = down, Extended = extended }));
    }

    /// <summary>离开对端/断线时补发 KeyUp；不经过 Observe，避免账本抖动。</summary>
    private void FlushForwardedKeysTo(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer))
        {
            _forwardedKeys.Clear();
            return;
        }

        var peerName = peer;
        _forwardedKeys.Flush((vk, down, ext) =>
        {
            EnqueueSend(peerName, MessageType.KeyEvent,
                MessageCodec.JsonBytes(new KeyEventPayload
                {
                    VirtualKey = vk,
                    Down = down,
                    Extended = ext
                }));
        });
    }

    /// <summary>
    /// 按住 Ctrl/Alt/Shift/Win 再穿入对端：对端补 Down；
    /// 仅当这些键确实发给过本机（本机→远端）时才在本机注入 Up，
    /// 否则（远端→远端）会在本机游戏里凭空松键、打断正在进行的操作。
    /// </summary>
    private void SyncHeldModifiersIntoPeer(string peer, bool injectLocalUp)
    {
        foreach (var (vk, ext) in RemoteKeyboardState.SyncModifiers)
        {
            if (!ModifierKeyRelease.IsPhysicallyDown(vk)) continue;
            SendKeyAsync(peer, vk, down: true, extended: ext);
            if (!injectLocalUp) continue;
            MauiInputInjector.Key(new KeyEventPayload
            {
                VirtualKey = vk,
                Down = false,
                Extended = ext
            });
        }
    }

    // ---------------- 输入工作线程：逐帧处理本地鼠标边缘 ----------------

    private void PublishMove(int x, int y)
    {
        Volatile.Write(ref _moveX, x);
        Volatile.Write(ref _moveY, y);
        Volatile.Write(ref _moveTick, Environment.TickCount64);
        Interlocked.Increment(ref _moveSeq);
        _workerSignal.Set();
    }

    private void PublishRemoteMove()
    {
        Interlocked.Increment(ref _remoteMoveSeq);
        _workerSignal.Set();
    }

    private void ResetRemoteMoveState()
    {
        lock (_remoteCursorGate)
        {
            _remoteNavDx = 0;
            _remoteNavDy = 0;
            _remoteRelDx = 0;
            _remoteRelDy = 0;
        }

        Volatile.Write(ref _wkRemoteSeq, Volatile.Read(ref _remoteMoveSeq));
    }

    private void StartWorker()
    {
        StopWorker();
        var t = new Thread(WorkerMain)
        {
            IsBackground = true,
            Name = "FlyScreen.Maui.InputWorker",
            Priority = ThreadPriority.AboveNormal
        };
        _worker = t;
        t.Start();
    }

    private void StopWorker()
    {
        _workerStop = true;
        _workerSignal.Set();
        var t = _worker;
        _worker = null;
        if (t != null && t.IsAlive && !t.Join(800))
            AppLog.Warn("Maui-Win 输入处理线程未能及时退出");
        _workerStop = false;
    }

    private void WorkerMain()
    {
        while (!_workerStop)
        {
            _workerSignal.WaitOne(4);
            if (_workerStop) break;

            SampleGameModeIfDue();

            var seq = Volatile.Read(ref _moveSeq);
            if (seq != _wkSeq)
            {
                _wkSeq = seq;
                var x = Volatile.Read(ref _moveX);
                var y = Volatile.Read(ref _moveY);
                var tick = Volatile.Read(ref _moveTick);
                var first = _wkFirst;
                _wkFirst = false;
                try
                {
                    ProcessLocalMove(x, y, tick, first);
                }
                catch (Exception ex)
                {
                    AppLog.Debug("输入处理异常: " + ex.Message);
                }

                // 上限 ~250Hz：再快的回报率也只做这么多次判定
                Thread.Sleep(2);
            }

            var remoteSeq = Volatile.Read(ref _remoteMoveSeq);
            if (remoteSeq == _wkRemoteSeq) continue;
            _wkRemoteSeq = remoteSeq;
            try
            {
                ProcessRemoteMove();
            }
            catch (Exception ex)
            {
                AppLog.Debug("远端鼠标处理异常: " + ex.Message);
            }
        }
    }

    /// <summary>工作线程：把钩子累计的远端位移发出去，并做出边判定。</summary>
    private void ProcessRemoteMove()
    {
        if (!_controllingRemote || string.IsNullOrEmpty(_activePeer)) return;

        var peer = _activePeer;
        int dx, dy, relDx, relDy;
        double nx, ny;
        var relative = _settings.MoveMouseRelatively;
        lock (_remoteCursorGate)
        {
            dx = _remoteNavDx;
            dy = _remoteNavDy;
            relDx = _remoteRelDx;
            relDy = _remoteRelDy;
            _remoteRelDx = 0;
            _remoteRelDy = 0;
            (nx, ny) = _remoteCursor.Clamped01();
        }

        if (relative)
        {
            if (relDx != 0 || relDy != 0)
            {
                EnqueueMove(peer, MessageCodec.JsonBytes(
                    new MouseMovePayload { Relative = true, Dx = relDx, Dy = relDy }));
            }
        }
        else
        {
            EnqueueMove(peer, MessageCodec.JsonBytes(new MouseMovePayload { Nx = nx, Ny = ny }));
        }

        SyncEdgeCrossMode();
        if (!InSwitchCooldown())
            TryNavigateFromRemoteVirtual(dx, dy);
    }

    private void ProcessLocalMove(int x, int y, long tick, bool first)
    {
        if (_controllingRemote) return;
        // 游戏态：贴边判定、文件预取、穿边全部停掉（钩子此时也已摘除，这里只是兜底）
        if (_gameModeActive) return;

        var prevX = first ? x : _wkX;
        var prevY = first ? y : _wkY;
        _wkX = x;
        _wkY = y;

        VirtualScreen.GetBounds(out var screenL, out var screenT, out var screenW, out var screenH);
        var right = screenL + screenW - 1;
        var bottom = screenT + screenH - 1;
        var nx = screenW <= 1 ? 0.5 : Math.Clamp((x - screenL) / (double)(screenW - 1), 0, 1);
        var ny = screenH <= 1 ? 0.5 : Math.Clamp((y - screenT) / (double)(screenH - 1), 0, 1);
        var onEdge = x <= screenL || x >= right || y <= screenT || y >= bottom;

        UpdateEdgeStick(x, y, screenL, screenT, right, bottom);
        _edgeGate.Observe(nx, ny, onEdge, tick);

        var leftDown = _hookLeftDown;
        var nearEdge = NearVirtualEdge(x, y, screenL, screenT, screenW, screenH);
        if (_settings.TransferFile && leftDown && nearEdge)
        {
            EdgeFileDragCapture.Arm();
            WindowsDragPaths.PrefetchIfNeeded();
        }
        else
        {
            EdgeFileDragCapture.Disarm();
        }

        var dragged = Array.Empty<string>();
        var haveDrag = _settings.TransferFile && leftDown && onEdge && WindowsDragPaths.TryGet(out dragged);
        if (_settings.TransferFile && leftDown && onEdge && !haveDrag)
        {
            if (_edgeFileWaitStart == 0)
                _edgeFileWaitStart = tick;
            if (_edgeFileWaitStart > 0 && tick - _edgeFileWaitStart < WindowsDragPaths.EdgePathWaitMs)
                return;
            if (_edgeFileWaitStart > 0)
                AppLog.Info("穿边拖放：贴边等待后仍无路径，按鼠标穿边");
            _edgeFileWaitStart = -1;
        }
        else if (!onEdge || !leftDown)
        {
            _edgeFileWaitStart = 0;
        }

        var pauseExtend = ShouldPauseEasyMouseForExtend?.Invoke() == true;
        if (EasyMouseEnabled && _settings.EasyMouse && !pauseExtend && !InSwitchCooldown()
            && !EdgeCrossSuppress.IsActive)
        {
            // 全屏游戏/全屏视频：贴边不抢焦点（热键切换仍然可用）
            if (onEdge && ForegroundFullscreen.IsActive())
            {
                MaybeLogEdgeBlocked(onEdge, pauseExtend, fullscreen: true);
                return;
            }

            if (TryDetectEdgePeer(x, y, first ? x : prevX, first ? y : prevY,
                    screenL, screenT, screenW, screenH,
                    out var peer, out var entryX, out var entryY, out var peerSide))
            {
                if (haveDrag && EdgeFileDrag?.TryBegin(dragged) == true)
                {
                    EdgeFileDragCapture.DismissLocalDrag();
                    EdgeFileDragCapture.Disarm();
                }

                SwitchToPeer(peer!, entryX, entryY, peerSide);
                return;
            }

            MaybeLogEdgeBlocked(onEdge, pauseExtend);
        }
        else if (onEdge)
        {
            MaybeLogEdgeBlocked(onEdge, pauseExtend,
                easyOff: !EasyMouseEnabled || !_settings.EasyMouse,
                cooldown: InSwitchCooldown());
        }
    }

    // ---------------- 发送泵：单线程有序写，鼠标移动只保留最新 ----------------

    private void EnqueueSend(string peer, MessageType type, byte[] payload)
        => EnqueueSend(new OutPacket(type, peer, payload));

    private void EnqueueSend(OutPacket packet)
    {
        _sendQueue.Enqueue(packet);
        try { _sendSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
    }

    private void EnqueueMove(string peer, byte[] payload)
    {
        lock (_pendingMoveLock)
        {
            _pendingMovePeer = peer;
            _pendingMovePayload = payload;
        }

        try { _sendSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
    }

    private void StartSendPump()
    {
        StopSendPump();
        var cts = new CancellationTokenSource();
        _sendCts = cts;
        _sendPump = Task.Run(() => SendPumpLoopAsync(cts.Token));
    }

    private void StopSendPump()
    {
        var cts = _sendCts;
        _sendCts = null;
        try { cts?.Cancel(); } catch { /* ignore */ }
        cts?.Dispose();
        _sendPump = null;

        // 残余（通常是补发的 KeyUp）异步兜底发出，不能丢
        var rest = new List<OutPacket>();
        while (_sendQueue.TryDequeue(out var packet)) rest.Add(packet);
        lock (_pendingMoveLock)
        {
            _pendingMovePayload = null;
            _pendingMovePeer = null;
        }

        if (rest.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                foreach (var packet in rest)
                    await SendOneAsync(packet.Peer, packet.Type, packet.Payload).ConfigureAwait(false);
            });
        }
    }

    private async Task SendPumpLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                string? movePeer = null;
                byte[]? movePayload = null;
                lock (_pendingMoveLock)
                {
                    movePeer = _pendingMovePeer;
                    movePayload = _pendingMovePayload;
                    _pendingMovePeer = null;
                    _pendingMovePayload = null;
                }

                if (movePeer != null && movePayload != null)
                    await SendOneAsync(movePeer, MessageType.MouseMove, movePayload).ConfigureAwait(false);

                if (_sendQueue.TryDequeue(out var packet))
                {
                    await SendOneAsync(packet.Peer, packet.Type, packet.Payload).ConfigureAwait(false);
                    continue;
                }

                await _sendSignal.WaitAsync(20, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                AppLog.Debug("输入发送异常: " + ex.Message);
                await Task.Delay(5, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task SendOneAsync(string peer, MessageType type, byte[] payload)
    {
        try
        {
            await _connections.SendToAsync(peer, type, payload).ConfigureAwait(false);
        }
        catch
        {
            // 对端不可达：丢弃本帧，勿让发送泵停摆
        }
    }

    // ---------------- 全局热键 ----------------

    private static readonly int[] SlotHotkeyVksF = [0x70, 0x71, 0x72, 0x73];
    private static readonly int[] SlotHotkeyVksDigit = [0x31, 0x32, 0x33, 0x34];
    private const int HotkeyIdBase = 0x9100;

    private List<int> CollectHotkeyVks()
    {
        var list = new List<int>(8);
        if (_settings.SwitchHotkeyMode != 2)
        {
            var keys = _settings.SwitchHotkeyMode == 1 ? SlotHotkeyVksDigit : SlotHotkeyVksF;
            list.AddRange(keys);
        }

        AddHotkey(list, _settings.HotkeyReconnect);
        AddHotkey(list, _settings.HotkeyExit);
        AddHotkey(list, _settings.HotkeySettings);
        AddHotkey(list, _settings.HotkeyLock);
        return list;

        static void AddHotkey(List<int> target, string key)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Equals("Disable", StringComparison.OrdinalIgnoreCase))
                return;
            key = key.Trim().ToUpperInvariant();
            if (key.Length == 1 && !target.Contains(key[0]))
                target.Add(key[0]);
        }
    }

    private void RegisterHotkeys()
    {
        UnregisterHotkeys();
        var vks = CollectHotkeyVks();
        var ok = true;
        for (var i = 0; i < vks.Count; i++)
        {
            var id = HotkeyIdBase + i;
            if (NativeMethods.RegisterHotKey(IntPtr.Zero, id,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, (uint)vks[i]))
            {
                _hotkeyIds.Add(id);
                continue;
            }

            ok = false;
            AppLog.Warn($"全局热键注册失败 vk=0x{vks[i]:X2} win32={Marshal.GetLastWin32Error()}；将退回钩子识别");
            break;
        }

        if (!ok)
        {
            UnregisterHotkeys();
            _hotkeyHookFallback = true;
            _hotkeyVks = [];
            return;
        }

        _hotkeyHookFallback = false;
        _hotkeyVks = vks.ToArray();
    }

    private void UnregisterHotkeys()
    {
        foreach (var id in _hotkeyIds)
        {
            try { NativeMethods.UnregisterHotKey(IntPtr.Zero, id); } catch { /* ignore */ }
        }

        _hotkeyIds.Clear();
        _hotkeyVks = [];
    }

    private bool IsRegisteredHotkeyKey(uint vk)
    {
        var keys = _hotkeyVks;
        for (var i = 0; i < keys.Length; i++)
        {
            if (keys[i] == (int)vk) return true;
        }

        return false;
    }

    private void OnHotkeyMessage(int id)
    {
        var index = id - HotkeyIdBase;
        var keys = _hotkeyVks;
        if (index < 0 || index >= keys.Length) return;
        var peerBefore = _controllingRemote ? _activePeer : null;
        if (HandleHotkey((ushort)keys[index]))
            AppLog.Debug($"热键 vk=0x{keys[index]:X2} 已处理 peer={peerBefore ?? "(本机)"}");
    }

    /// <summary>设置变更后刷新：布局快照、穿边门控与全局热键。</summary>
    public void RefreshEdgeCrossFromSettings()
    {
        Interlocked.Exchange(ref _slotsDirty, 1);
        SyncEdgeCrossMode();
        PostToHookThread(RegisterHotkeys);
    }

    // ---------------- 游戏模式：判定 + 进入/退出执行层 ----------------

    /// <summary>工作线程每 500ms 采样一次；判定在纯逻辑状态机里，这里只负责喂证据与执行。</summary>
    private void SampleGameModeIfDue()
    {
        try
        {
            var now = Environment.TickCount64;
            if (now - Volatile.Read(ref _lastGameProbeTick) < GameProbeIntervalMs) return;
            Volatile.Write(ref _lastGameProbeTick, now);

            var options = new GameModeOptions(
                FlyScreen.Services.Input.GameModePolicies.Normalize(_settings.GameMode),
                _settings.GameModeAllowList ?? [],
                _settings.GameModeDenyList ?? []);

            // 本程序自己隐藏的光标（控远端 / 本机非活动）不算游戏特征
            var selfHiddenCursor = !_isCursorOwner || _receivingRemoteControl || _controllingRemote;
            var sample = GameModeProbe.Capture(
                cursorHiddenBySelf: selfHiddenCursor,
                userInputRecently: now - Volatile.Read(ref _lastPhysicalInputTick) < GameInputRecentMs,
                idleTooLong: IsSystemIdleBeyond(GameIdleExitMs));

            var state = _gameDetector.Sample(sample, options);
            var reason = _gameDetector.Reason;
            var process = _gameDetector.ProcessName;

            if (state == GameModeState.Game && !_gameModeActive)
                EnterGameMode(reason, process);
            else if (state != GameModeState.Game && _gameModeActive)
                ExitGameMode(reason, process);
            else if (state != _lastGameModeState)
                NotifyGameModeChanged(state, reason, process);

            if (state != _lastGameModeState || !string.Equals(reason, _lastGameModeReason, StringComparison.Ordinal))
            {
                // 判定原因变化时留一条证据快照：现场定位「为什么没进游戏模式」只能靠它
                AppLog.Debug(
                    $"游戏判定 state={state} reason={reason} 前台={process} 全屏={sample.WindowFullscreen} " +
                    $"无边框={sample.FramelessWindow} 独占={sample.ExclusiveFullScreen} 遮蔽={sample.WindowCloaked} " +
                    $"工具窗={sample.ToolWindow} 光标锁={sample.CursorClipped} 光标藏={sample.CursorHidden} " +
                    $"busy={sample.ShellBusy} 输入近={sample.UserInputRecently} 空闲久={sample.IdleTooLong} " +
                    $"类名={sample.WindowClass}");
                _lastGameModeReason = reason;
            }

            _lastGameModeState = state;
        }
        catch (Exception ex)
        {
            AppLog.Debug("游戏模式采样异常: " + ex.Message);
        }
    }

    private void EnterGameMode(string reason, string process)
    {
        _gameModeActive = true;

        // 控着远端就先收回控制权：游戏里不能把键鼠留在别人机器上
        if (_controllingRemote) TakeLocalControl();

        _edgeGate.Reset();
        _wkFirst = true;
        _edgeStickTick = 0;
        _edgeStickSide = 0;

        // 摘钩：钩子留在输入链上，回调一卡就整条键鼠排队（游戏里表现为丢点击/丢按键）
        PostToHookThread(SafeUnhook);

        AppLog.Info($"进入游戏模式：{reason}；前台={process}；暂停穿边跨屏并摘除键鼠钩子");
        NotifyGameModeChanged(GameModeState.Game, reason, process);
    }

    private void ExitGameMode(string reason, string process)
    {
        _gameModeActive = false;

        // 复位边缘门控与粘滞，避免刚退出就按残留状态误切
        _edgeGate.Reset();
        _wkFirst = true;
        _edgeStickTick = 0;
        _edgeStickSide = 0;

        PostToHookThread(InstallHooks);
        AppLog.Info($"退出游戏模式：{reason}；前台={process}；恢复键鼠钩子与穿边");
        NotifyGameModeChanged(GameModeState.Idle, reason, process);
    }

    private void NotifyGameModeChanged(GameModeState state, string reason, string process)
    {
        // 界面只读这个静态快照（跨端同一入口），不必为它扩展平台服务接口
        FlyScreen.Services.Input.GameModeStatus.Publish(state == GameModeState.Game, process);
        try { GameModeChanged?.Invoke(state, reason, process); }
        catch { /* 订阅方异常不能打断输入线程 */ }
    }

    /// <summary>系统级空闲时长（GetLastInputInfo）：全屏看视频这类长时间无输入会退游戏模式。</summary>
    private static bool IsSystemIdleBeyond(int thresholdMs)
    {
        var info = new NativeMethods.LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>()
        };
        if (!NativeMethods.GetLastInputInfo(ref info)) return false;
        var idle = unchecked((uint)Environment.TickCount) - info.dwTime;
        return idle > (uint)thresholdMs;
    }

    // ---------------- 钩子看门狗 ----------------

    private void StartWatchdog()
    {
        StopWatchdog();
        _watchdogExit.Reset();
        var t = new Thread(WatchdogMain)
        {
            IsBackground = true,
            Name = "FlyScreen.Maui.InputWatchdog"
        };
        _watchdog = t;
        t.Start();
    }

    private void StopWatchdog()
    {
        var t = _watchdog;
        _watchdog = null;
        _watchdogExit.Set();
        if (t == null) return;
        try { t.Join(600); } catch { /* ignore */ }
    }

    private void WatchdogMain()
    {
        while (!_watchdogExit.Wait(1500))
        {
            try
            {
                if (_hookThread is not { IsAlive: true })
                {
                    AppLog.Warn("键鼠钩子线程已退出，正在重建");
                    SpawnHookThread();
                    continue;
                }

                // 游戏态：钩子是主动摘掉的，既不能重装也不能按空窗判故障
                if (_gameModeActive) continue;

                if (!HooksInstalled)
                {
                    AppLog.Warn("键鼠钩子已丢失，正在重装");
                    PostToHookThread(InstallHooks);
                    continue;
                }

                var lii = new NativeMethods.LASTINPUTINFO
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>()
                };
                if (!NativeMethods.GetLastInputInfo(ref lii)) continue;

                // 系统 0.4s 内有输入，但我们的钩子 1.5s 没收到任何事件 → 回调链已被摘掉
                var sysIdle = unchecked((uint)Environment.TickCount) - lii.dwTime;
                var hookIdle = Environment.TickCount64 - Volatile.Read(ref _lastHookEventTick);
                if (sysIdle < 400 && hookIdle > 1500)
                {
                    AppLog.Warn($"键鼠钩子无回调已达 {hookIdle}ms（系统输入正常），重装钩子");
                    PostToHookThread(InstallHooks);
                }
            }
            catch
            {
                // 看门狗自身不能抛
            }
        }
    }

    public void Dispose()
    {
        Stop();
        _hookReady.Dispose();
    }
}

