using System.IO.Pipes;
using System.Text;
using FlyScreen.ScreenExtend;

namespace FlyScreen.LockInput;

/// <summary>
/// 用户态 → 锁屏助手命名管道客户端。
/// 键鼠走注入管道（只写）；desktop/capture 走媒体管道（请求/应答），避免抓屏堵住鼠标。
/// </summary>
public static class LockScreenInputClient
{
    private static readonly object InputGate = new();
    private static readonly object MediaGate = new();
    private static NamedPipeClientStream? _inputPipe;
    private static StreamWriter? _inputWriter;
    private static StreamReader? _inputReader; // 仅旧助手无独立媒体管道时，请求回落到注入管道
    private static NamedPipeClientStream? _mediaPipe;
    private static StreamWriter? _mediaWriter;
    private static StreamReader? _mediaReader;
    private static bool _mediaPipeKnownMissing;
    private static long _mediaRetryAtMs;

    // 绝对移动合并：管道/助手跟不上时只发最新点，消灭数秒拖影
    private static double _pendingAbsNx;
    private static double _pendingAbsNy;
    private static int _absMoveDirty;
    private static int _absMovePumpRunning;

    public static bool TrySend(LockScreenInputProtocol.Command cmd)
    {
        try
        {
            lock (InputGate)
            {
                EnsureInputConnectedUnlocked(withReader: false);
                _inputWriter!.WriteLine(LockScreenInputProtocol.Encode(cmd));
                _inputWriter.Flush();
            }

            return true;
        }
        catch
        {
            ResetInput();
            return false;
        }
    }

    public static bool TryMoveAbsoluteNormalized(double nx, double ny)
    {
        Volatile.Write(ref _pendingAbsNx, Math.Clamp(nx, 0, 1));
        Volatile.Write(ref _pendingAbsNy, Math.Clamp(ny, 0, 1));
        Interlocked.Exchange(ref _absMoveDirty, 1);
        EnsureAbsMovePump();
        return true;
    }

    private static void EnsureAbsMovePump()
    {
        if (Interlocked.CompareExchange(ref _absMovePumpRunning, 1, 0) != 0)
            return;

        ThreadPool.UnsafeQueueUserWorkItem(static _ =>
        {
            try
            {
                while (true)
                {
                    if (Interlocked.Exchange(ref _absMoveDirty, 0) == 0)
                    {
                        Thread.Sleep(2);
                        if (Volatile.Read(ref _absMoveDirty) == 0)
                            break;
                        continue;
                    }

                    var nx = Volatile.Read(ref _pendingAbsNx);
                    var ny = Volatile.Read(ref _pendingAbsNy);
                    TrySend(new LockScreenInputProtocol.Command
                    {
                        Op = "moveAbs",
                        Nx = nx,
                        Ny = ny
                    });
                }
            }
            finally
            {
                Interlocked.Exchange(ref _absMovePumpRunning, 0);
                if (Volatile.Read(ref _absMoveDirty) != 0)
                    EnsureAbsMovePump();
            }
        }, null);
    }

    public static bool TryMoveRelative(int dx, int dy)
        => TrySend(new LockScreenInputProtocol.Command { Op = "moveRel", Dx = dx, Dy = dy });

    public static bool TryMouseButton(int button, bool down)
        => TrySend(new LockScreenInputProtocol.Command { Op = "button", Button = button, Down = down });

    public static bool TryMouseWheel(int delta, bool horizontal)
        => TrySend(new LockScreenInputProtocol.Command
        {
            Op = "wheel",
            Delta = delta,
            Horizontal = horizontal
        });

    public static bool TryKey(ushort vk, bool down, bool extended)
        => TrySend(new LockScreenInputProtocol.Command
        {
            Op = "key",
            Vk = vk,
            Down = down,
            Extended = extended
        });

    public static bool TryInsertText(string text)
        => TrySend(new LockScreenInputProtocol.Command { Op = "text", Text = text });

    public static bool TryPing()
        => TrySend(new LockScreenInputProtocol.Command { Op = "ping" });

    /// <summary>请助手在当前输入桌面（含 Winlogon）显示隐私遮罩（仅盖物理屏，不进抓帧）。</summary>
    public static bool TryPrivacyShow(int style)
        => TrySend(new LockScreenInputProtocol.Command
        {
            Op = "privacyShow",
            Style = style == 1 ? 1 : 0
        });

    /// <summary>收起助手侧隐私遮罩。</summary>
    public static bool TryPrivacyHide()
        => TrySend(new LockScreenInputProtocol.Command { Op = "privacyHide" });

    /// <summary>查询助手所见输入桌面名；失败返回 false。</summary>
    public static bool TryQueryDesktop(out string? name, out bool secure)
        => TryQueryDesktop(out name, out secure, out _);

    /// <summary>查询助手所见输入桌面，以及登录凭据页是否已经出现。</summary>
    public static bool TryQueryDesktop(out string? name, out bool secure, out bool loginCredential)
    {
        name = null;
        secure = false;
        loginCredential = false;
        var resp = TryRequest(new LockScreenInputProtocol.Command { Op = "desktop" });
        if (resp is not { Ok: true })
            return false;
        name = resp.Desktop;
        secure = resp.Secure == true
                 || SecureDesktopInjector.IsSecureDesktopName(name);
        loginCredential = resp.Login == true;
        return true;
    }

    /// <summary>由 SYSTEM 会话助手在输入桌面抓 JPEG。</summary>
    public static bool TryCaptureJpeg(
        int left, int top, int width, int height,
        long jpegQuality, int maxEdge, bool drawCursor,
        out ScreenCaptureJpeg.Frame frame)
    {
        frame = default;
        var resp = TryRequest(new LockScreenInputProtocol.Command
        {
            Op = "capture",
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            Quality = jpegQuality,
            MaxEdge = maxEdge,
            DrawCursor = drawCursor
        });
        if (resp is not { Ok: true } || string.IsNullOrEmpty(resp.JpegBase64))
            return false;
        try
        {
            var jpeg = Convert.FromBase64String(resp.JpegBase64);
            if (jpeg.Length == 0) return false;
            frame = new ScreenCaptureJpeg.Frame(
                jpeg,
                resp.Width ?? width,
                resp.Height ?? height);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static LockScreenInputProtocol.Response? TryRequest(LockScreenInputProtocol.Command cmd)
    {
        if (!_mediaPipeKnownMissing || Environment.TickCount64 >= _mediaRetryAtMs)
        {
            var media = TryRequestMedia(cmd);
            if (media != null)
                return media;
        }

        // 媒体管道只是这一帧超时：不要改走注入管道，否则抓屏应答会堵住键鼠。
        // 旧助手没有媒体管道时，重试间隔是 15 秒，这时才回落到注入管道。
        if (string.Equals(cmd.Op, "capture", StringComparison.OrdinalIgnoreCase)
            && _mediaRetryAtMs - Environment.TickCount64 < 10_000)
            return null;

        return TryRequestInputFallback(cmd);
    }

    private static LockScreenInputProtocol.Response? TryRequestMedia(LockScreenInputProtocol.Command cmd)
    {
        try
        {
            lock (MediaGate)
            {
                EnsureMediaConnectedUnlocked();
                _mediaWriter!.WriteLine(LockScreenInputProtocol.Encode(cmd));
                _mediaWriter.Flush();
                var line = ReadLineTimed(_mediaReader!, _mediaPipe!, 5000);
                if (string.IsNullOrWhiteSpace(line))
                    return null;
                return LockScreenInputProtocol.DecodeResponse(line);
            }
        }
        catch (Exception ex)
        {
            ResetMedia();
            _mediaPipeKnownMissing = true;
            // 读超时多半是这一帧抓屏慢，不能把媒体管道停 15 秒，否则 UAC 期间投影会一直空帧。
            var timeout = ex is TimeoutException
                          || ex.InnerException is TimeoutException
                          || (ex.Message?.Contains("timed out", StringComparison.OrdinalIgnoreCase) ?? false)
                          || (ex.Message?.Contains("超时", StringComparison.OrdinalIgnoreCase) ?? false);
            _mediaRetryAtMs = Environment.TickCount64 + (timeout ? 300 : 15_000);
            return null;
        }
    }

    private static LockScreenInputProtocol.Response? TryRequestInputFallback(LockScreenInputProtocol.Command cmd)
    {
        try
        {
            lock (InputGate)
            {
                EnsureInputConnectedUnlocked(withReader: true);
                _inputWriter!.WriteLine(LockScreenInputProtocol.Encode(cmd));
                _inputWriter.Flush();
                var line = ReadLineTimed(_inputReader!, _inputPipe!, 3000);
                if (string.IsNullOrWhiteSpace(line))
                    return null;
                return LockScreenInputProtocol.DecodeResponse(line);
            }
        }
        catch
        {
            ResetInput();
            return null;
        }
    }

    private static void EnsureInputConnectedUnlocked(bool withReader)
    {
        if (_inputPipe is { IsConnected: true } && _inputWriter != null
            && (!withReader || _inputReader != null))
            return;

        ResetInputUnlocked();
        _inputPipe = new NamedPipeClientStream(
            ".",
            LockScreenInputProtocol.PipeName,
            PipeDirection.InOut,
            withReader ? PipeOptions.Asynchronous : PipeOptions.None);
        _inputPipe.Connect(800);
        // 本机 NamedPipeClientStream 不支持 ReadTimeout（设置即抛「此流上不支持超时」）。
        // 读超时改由 ReadLineTimed 负责，避免锁屏/UAC 抓屏在连接阶段就整段失败。
        var encoding = new UTF8Encoding(false);
        _inputWriter = new StreamWriter(_inputPipe, encoding, bufferSize: 64 * 1024, leaveOpen: true)
        {
            AutoFlush = true
        };
        if (withReader)
        {
            _inputReader = new StreamReader(_inputPipe, encoding, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024 * 1024, leaveOpen: true);
        }
    }

    private static void EnsureMediaConnectedUnlocked()
    {
        if (_mediaPipe is { IsConnected: true } && _mediaWriter != null && _mediaReader != null)
            return;

        ResetMediaUnlocked();
        // 异步管道才能用 ReadLineAsync 做超时。同步管道上设置 ReadTimeout 会直接抛错，
        // 结果是 desktop/capture 全部失败：普通桌面还能走 DXGI，UAC/登录页就一帧都发不出去。
        _mediaPipe = new NamedPipeClientStream(
            ".",
            LockScreenInputProtocol.MediaPipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        _mediaPipe.Connect(400);
        var encoding = new UTF8Encoding(false);
        _mediaWriter = new StreamWriter(_mediaPipe, encoding, bufferSize: 64 * 1024, leaveOpen: true)
        {
            AutoFlush = true
        };
        _mediaReader = new StreamReader(_mediaPipe, encoding, detectEncodingFromByteOrderMarks: false,
            bufferSize: 1024 * 1024, leaveOpen: true);
        _mediaPipeKnownMissing = false;
        _mediaRetryAtMs = 0;
    }

    /// <summary>
    /// 限时读一行应答。不能依赖 NamedPipeClientStream.ReadTimeout：当前系统上设置该属性会抛错，
    /// 调用方会把媒体管道判成不可用，UAC 与登录页投影随即没有画面。
    /// </summary>
    private static string? ReadLineTimed(StreamReader reader, NamedPipeClientStream pipe, int timeoutMs)
    {
        var task = reader.ReadLineAsync();
        if (!task.Wait(timeoutMs))
        {
            try { pipe.Dispose(); } catch { /* 解开卡住的读 */ }
            try { task.Wait(500); } catch { /* ignore */ }
            throw new TimeoutException("pipe read timeout");
        }

        return task.GetAwaiter().GetResult();
    }

    public static void Reset()
    {
        ResetInput();
        ResetMedia();
        _mediaPipeKnownMissing = false;
        _mediaRetryAtMs = 0;
    }

    private static void ResetInput()
    {
        lock (InputGate) ResetInputUnlocked();
    }

    private static void ResetMedia()
    {
        lock (MediaGate) ResetMediaUnlocked();
    }

    private static void ResetInputUnlocked()
    {
        try { _inputWriter?.Dispose(); } catch { /* ignore */ }
        try { _inputReader?.Dispose(); } catch { /* ignore */ }
        try { _inputPipe?.Dispose(); } catch { /* ignore */ }
        _inputWriter = null;
        _inputReader = null;
        _inputPipe = null;
    }

    private static void ResetMediaUnlocked()
    {
        try { _mediaWriter?.Dispose(); } catch { /* ignore */ }
        try { _mediaReader?.Dispose(); } catch { /* ignore */ }
        try { _mediaPipe?.Dispose(); } catch { /* ignore */ }
        _mediaWriter = null;
        _mediaReader = null;
        _mediaPipe = null;
    }
}
