using FlyScreen.H264;
using FlyScreen.Linux.Helpers;
using FlyScreen.Linux.Input;
using FlyScreen.Services.Input;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>
/// Linux 投影主机：对齐 Mac/Win 会话钩子。
/// 复制采主屏；扩展采副屏（需 Xinerama/多显示器，暂无虚拟副屏）。
/// 协商到 H.264 时用 OpenH264 软编；否则 JPEG。
/// </summary>
public sealed class LinuxProjectionHost : IDisposable
{
    private readonly ScreenExtendService _service;
    private readonly ILinuxInputInjector _injector;
    private readonly object _gate = new();
    private DisplayProjectionMode _mode = DisplayProjectionMode.Clone;
    private ProjectionDisplayChoice _choice = new();
    private CancellationTokenSource? _captureCts;
    private LinuxDisplayRect? _capture;
    private PlatformH264Encoder? _h264;
    private readonly ProjectionBgraCropper _bgraCrop = new();
    private long _hostReadyTick;
    private int _remoteDriving;
    private bool _disposed;
    private readonly RemoteKeyboardState _reverseInjectedKeys = new();

    public LinuxProjectionHost(ScreenExtendService service, ILinuxInputInjector injector)
    {
        _service = service;
        _injector = injector;
        _service.HostSessionReady += OnHostReady;
        _service.SessionEnded += OnSessionEnded;
        _service.ReverseInputReceived += OnReverseInput;
        _service.RemoteControlChanged += OnHostRemoteControlChanged;
    }

    public ProjectionDisplayChoice CurrentChoice
    {
        get { lock (_gate) return _choice.Clone(); }
    }

    public DisplayProjectionMode Mode
    {
        get { lock (_gate) return _mode; }
    }

    public void Configure(DisplayProjectionMode mode, ProjectionDisplayChoice choice, LayoutEdgeSide side)
    {
        _ = side;
        lock (_gate)
        {
            var next = choice.Clone();
            if (_choice.CropBlackBars != next.CropBlackBars)
                _bgraCrop.Reset();
            _mode = mode;
            _choice = next;
        }
    }

    public (bool Ok, string? Error) PrepareExtend()
    {
        if (!LinuxScreenCapture.CanCapture)
            return (false, "当前会话无法抓屏（需要 X11 或 Wayland+grim/ffmpeg）。");

        var secondary = LinuxScreenCapture.FindSecondary();
        if (secondary != null)
            return (true, $"第二块屏幕 {secondary.Value.Width}×{secondary.Value.Height}");

        return (false, "没有第二块屏幕。Linux 暂不支持虚拟副屏，请连接显示器或改用复制投影。");
    }

    public void ReleaseExtend()
    {
        /* 无虚拟屏可释放 */
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.HostSessionReady -= OnHostReady;
        _service.SessionEnded -= OnSessionEnded;
        _service.ReverseInputReceived -= OnReverseInput;
        _service.RemoteControlChanged -= OnHostRemoteControlChanged;
        FlushReverseInjectedKeys();
        StopCapture();
        ReleaseExtend();
    }

    private void OnHostReady()
    {
        _hostReadyTick = System.Environment.TickCount64;
        Interlocked.Exchange(ref _remoteDriving, 0);
        StartCapture();
    }

    private void OnSessionEnded(string? peer)
    {
        _ = peer;
        FlushReverseInjectedKeys();
        StopCapture();
        ReleaseExtend();
        Interlocked.Exchange(ref _remoteDriving, 0);
    }

    private void OnHostRemoteControlChanged()
    {
        if (_service.Role != ScreenExtendRole.Host) return;
        if (_service.RemoteControl) return;
        FlushReverseInjectedKeys();
    }

    private void FlushReverseInjectedKeys()
    {
        _reverseInjectedKeys.Flush((vk, down, ext) =>
            _injector.Key(new KeyEventPayload { VirtualKey = vk, Down = down, Extended = ext }));
    }

    private void StartCapture()
    {
        StopCapture();
        var cts = new CancellationTokenSource();
        _captureCts = cts;
        var token = cts.Token;
        var useH264 = _service.HostVideoCodec == ScreenExtendVideoCodec.H264
                      && PlatformH264Encoder.IsSupported;
        if (useH264)
            _h264 ??= new PlatformH264Encoder();
        else
        {
            _h264?.Dispose();
            _h264 = null;
        }

        _ = Task.Run(async () =>
        {
            LinuxScreenLock.TryWakeDisplay();
            while (!token.IsCancellationRequested && _service.Role == ScreenExtendRole.Host)
            {
                var monitor = ResolveCaptureTarget();
                if (monitor == null)
                {
                    LinuxScreenLock.TryWakeDisplay();
                    try { await Task.Delay(200, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }

                _capture = monitor;
                var choice = _choice;
                var picture = ProjectionDisplayPresets.DescribeQuality(choice.JpegQuality);
                var maxEdge = picture.Passthrough ? 0 : Math.Max(choice.Width, choice.Height);
                if (!picture.Passthrough && picture.ExtraLongEdgeCap > 0)
                    maxEdge = maxEdge > 0 ? Math.Min(maxEdge, picture.ExtraLongEdgeCap) : picture.ExtraLongEdgeCap;
                var interval = ProjectionDisplayPresets.FpsToIntervalMs(choice.Fps);
                var started = System.Environment.TickCount64;
                try
                {
                    var capturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var drawCursor = Volatile.Read(ref _remoteDriving) == 0;
                    if (useH264 && _h264 != null)
                    {
                        var raw = LinuxScreenCapture.CaptureBgra(monitor.Value, maxEdge, drawCursor);
                        if (raw is { Bgra.Length: > 0, Width: > 0, Height: > 0 })
                        {
                            var bgra = raw.Value.Bgra;
                            var w = raw.Value.Width & ~1;
                            var h = raw.Value.Height & ~1;
                            var stride = raw.Value.Stride;
                            _bgraCrop.TryApply(bgra, w, h, stride, choice.CropBlackBars,
                                out bgra, out w, out h, out stride);
                            w &= ~1;
                            h &= ~1;
                            var br = PlatformH264Encoder.SuggestBitrate(w, h, choice.Fps, choice.JpegQuality);
                            if (!_h264.IsOpen || _h264.Width != w || _h264.Height != h)
                            {
                                if (!_h264.TryOpen(w, h, choice.Fps, br))
                                {
                                    // 回落本帧 JPEG
                                    var jpeg = LinuxJpeg.EncodeBgra(bgra, w, h, stride, picture.EncodeQuality, 0);
                                    if (jpeg is { Length: > 0 })
                                    {
                                        await _service.SendFrameAsync(jpeg, w, h,
                                                capturedAt, ScreenExtendVideoCodec.Jpeg, token)
                                            .ConfigureAwait(false);
                                    }
                                }
                            }

                            if (_h264.IsOpen)
                            {
                                var annexB = _h264.EncodeBgra(bgra, w, h, stride);
                                if (annexB is { Length: > 0 })
                                {
                                    await _service.SendFrameAsync(annexB, w, h, capturedAt,
                                            ScreenExtendVideoCodec.H264, token)
                                        .ConfigureAwait(false);
                                }
                            }
                        }
                    }
                    else if (choice.CropBlackBars)
                    {
                        var raw = LinuxScreenCapture.CaptureBgra(monitor.Value, maxEdge, drawCursor);
                        if (raw is { Bgra.Length: > 0, Width: > 0, Height: > 0 })
                        {
                            var bgra = raw.Value.Bgra;
                            var w = raw.Value.Width;
                            var h = raw.Value.Height;
                            var stride = raw.Value.Stride;
                            _bgraCrop.TryApply(bgra, w, h, stride, true, out bgra, out w, out h, out stride);
                            var jpeg = LinuxJpeg.EncodeBgra(bgra, w, h, stride, picture.EncodeQuality, 0);
                            if (jpeg is { Length: > 0 })
                            {
                                await _service.SendFrameAsync(jpeg, w, h, capturedAt, token)
                                    .ConfigureAwait(false);
                            }
                        }
                    }
                    else
                    {
                        var frame = LinuxScreenCapture.Capture(
                            monitor.Value, picture.EncodeQuality, maxEdge, drawCursor);
                        if (frame is { Jpeg.Length: > 0, Width: > 0, Height: > 0 })
                        {
                            await _service.SendFrameAsync(frame.Value.Jpeg, frame.Value.Width, frame.Value.Height,
                                    capturedAt, token)
                                .ConfigureAwait(false);
                        }
                    }
                }
                catch
                {
                    /* 单帧失败继续 */
                }

                var wait = interval - (int)(System.Environment.TickCount64 - started);
                if (wait <= 0) continue;
                try { await Task.Delay(wait, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, token);
    }

    private void StopCapture()
    {
        var cts = _captureCts;
        _captureCts = null;
        if (cts == null) return;
        try { cts.Cancel(); } catch { /* ignore */ }
        _h264?.Dispose();
        _h264 = null;
    }

    private LinuxDisplayRect? ResolveCaptureTarget()
    {
        if (_mode == DisplayProjectionMode.Clone)
            return LinuxScreenCapture.FindPrimary();

        // 扩展：禁止回退主屏（与 Win 一致）
        return LinuxScreenCapture.FindSecondary();
    }

    private void OnReverseInput(ScreenExtendInputPayload input)
    {
        try
        {
            if (!_injector.IsAvailable) return;
            var monitor = _capture ?? ResolveCaptureTarget();
            if (monitor == null) return;

            if (input.Kind == ScreenExtendInputPayload.KindMove
                && _hostReadyTick != 0
                && System.Environment.TickCount64 - _hostReadyTick < 500
                && input.Nx <= 0.03 && input.Ny <= 0.03)
                return;

            if (input.Kind is ScreenExtendInputPayload.KindMove
                or ScreenExtendInputPayload.KindButton
                or ScreenExtendInputPayload.KindWheel)
                Interlocked.Exchange(ref _remoteDriving, 1);

            var m = monitor.Value;
            var nx = Math.Clamp(input.Nx, 0, 1);
            var ny = Math.Clamp(input.Ny, 0, 1);
            if (_choice.CropBlackBars && _bgraCrop.HasStable
                && _bgraCrop.StableFrameW > 1 && _bgraCrop.StableFrameH > 1)
            {
                _bgraCrop.CurrentStable.MapContentToFrame(
                    nx, ny, _bgraCrop.StableFrameW, _bgraCrop.StableFrameH, out nx, out ny);
            }

            // 采集区局部坐标 → 根窗口全局 → 全桌面归一化
            var primary = LinuxScreenCapture.FindPrimary() ?? m;
            var rootW = Math.Max(primary.Width, m.Right);
            var rootH = Math.Max(primary.Height, m.Bottom);
            foreach (var d in LinuxScreenCapture.ListMonitors())
            {
                rootW = Math.Max(rootW, d.Right);
                rootH = Math.Max(rootH, d.Bottom);
            }

            var gx = m.X + nx * Math.Max(1, m.Width - 1);
            var gy = m.Y + ny * Math.Max(1, m.Height - 1);
            var gnx = gx / Math.Max(1, rootW - 1);
            var gny = gy / Math.Max(1, rootH - 1);

            switch (input.Kind)
            {
                case ScreenExtendInputPayload.KindMove:
                    _injector.MoveAbsoluteNormalized(gnx, gny);
                    break;
                case ScreenExtendInputPayload.KindButton:
                    _injector.MoveAbsoluteNormalized(gnx, gny);
                    _injector.MouseButton(new MouseButtonPayload { Button = input.Button, Down = input.Down });
                    break;
                case ScreenExtendInputPayload.KindWheel:
                    _injector.MoveAbsoluteNormalized(gnx, gny);
                    _injector.MouseWheel(new MouseWheelPayload { Delta = input.Delta, Horizontal = input.Horizontal });
                    break;
                case ScreenExtendInputPayload.KindKey:
                    if (!string.IsNullOrEmpty(input.Text))
                        _injector.Key(new KeyEventPayload { Text = input.Text, Down = input.Down });
                    else
                    {
                        _reverseInjectedKeys.Observe(input.VirtualKey, input.Down, input.Extended);
                        _injector.Key(new KeyEventPayload
                        {
                            VirtualKey = input.VirtualKey,
                            Down = input.Down,
                            Extended = input.Extended
                        });
                    }
                    break;
            }
        }
        catch
        {
            /* 注入失败不影响推流 */
        }
    }
}
