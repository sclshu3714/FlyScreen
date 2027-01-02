using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using FlyScreen.Helpers;
using FlyScreen.Native;
using FlyScreen.ScreenExtend;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Input;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Win32Clipboard;
using FlyScreen.Ui.Icons;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>Maui-Win：主机推流 + 从机全屏（WinUI Window）。</summary>
public sealed class MauiScreenExtendController : IDisposable
{
    private readonly ScreenExtendService _service;
    private VirtualDisplaySession? _vdd;
    private CancellationTokenSource? _captureCts;
    private Task? _captureTask;
    private MauiScreenExtendSinkWindow? _sink;
    private DisplayProjectionMode _mode = DisplayProjectionMode.Extend;
    private LayoutEdgeSide _layoutSide = LayoutEdgeSide.Unknown;
    private ProjectionDisplayChoice _display = new();
    private bool _wantDisplay;
    private bool _hostSessionActive;
    private bool _disposed;
    private readonly ProjectionAudioBridge _audio;
    private readonly ConcurrentDictionary<string, LatestFrameSlot> _framesByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, MfH264Decoder> _h264ByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    private ProjectionH264Capture? _h264Capture;
    private readonly ProjectionBlackBorderCrop _blackBorderCrop = new();
    private int _decodePosted;
    private int _decodeFailLogged;
    private int _presentLogged;
    private int _hostFrameSent;
    private int _hostCaptureMissLogged;
    private readonly SemaphoreSlim _hostReadyGate = new(1, 1);
    private readonly RemoteKeyboardState _reverseInjectedKeys = new();

    public Func<IReadOnlyList<string>>? ListAddablePeers { get; set; }
    public Func<string, Task>? StartExtraProjection { get; set; }

    public MauiScreenExtendController(ScreenExtendService service)
    {
        _service = service;
        _audio = new ProjectionAudioBridge(service, new FlyScreen.ScreenExtend.WindowsProjectionAudio());
        _service.HostSessionReady += OnHostReady;
        _service.SinkSessionReady += OnSinkReady;
        _service.SessionEnded += OnSessionEnded;
        _service.FrameReceived += OnFrame;
        _service.ReverseInputReceived += OnReverseInput;
        _service.ProjectionClipboardReceived += OnProjectionClipboard;
        _service.RemoteControlChanged += OnHostRemoteControlChanged;
        _service.ShouldAcceptOffer = (_, _) => true;
        _service.GetSinkDisplayInfo = () =>
        {
            var info = DisplayModeHelper.ToDisplayInfoPayload();
            return (info.Width, info.Height, info.ScalePercent);
        };
        _service.GetSinkVideoCodecs = () =>
            ScreenExtendVideoCodecFlags.Jpeg | ScreenExtendVideoCodecFlags.H264;
        _service.GetHostVideoCodecs = () =>
            ProjectionH264Capture.IsSupported
                ? ScreenExtendVideoCodecFlags.Jpeg | ScreenExtendVideoCodecFlags.H264
                : ScreenExtendVideoCodecFlags.Jpeg;
    }

    public void SetProjectionMode(DisplayProjectionMode mode) => _mode = mode;

    private bool ManagesVirtualDisplay => _vdd?.UsedVirtualDriver == true;

    public void SetDisplayChoice(ProjectionDisplayChoice? choice)
    {
        var next = choice?.Clone() ?? new ProjectionDisplayChoice();
        if (_display.CropBlackBars != next.CropBlackBars)
            _blackBorderCrop.Reset();
        _display = next;
    }

    public async Task<(bool Ok, string? Error)> EnsureHostDisplayAsync(
        CancellationToken ct = default,
        LayoutEdgeSide layoutSide = LayoutEdgeSide.Unknown)
    {
        _wantDisplay = true;
        if (layoutSide != LayoutEdgeSide.Unknown)
            _layoutSide = layoutSide;

        var key = (_display.CaptureMonitorKey ?? "").Trim();
        // 扩展一律虚拟新建；非虚拟键仅复制模式绑定已有屏
        if (_mode == DisplayProjectionMode.Extend)
            key = ProjectionCaptureMonitor.VirtualNew;

        if (!ProjectionCaptureMonitor.NeedsVirtualDisplay(key))
        {
            var existing = DisplayMonitorEnum.FindByCaptureKey(
                string.IsNullOrEmpty(key) ? ProjectionCaptureMonitor.Primary : key);
            if (existing == null)
                return (false, "未找到所选采集显示器，请刷新后重选");

            _vdd ??= new VirtualDisplaySession();
            _vdd.BindExisting(existing.Value);
            return (true, $"{existing.Value.Width}x{existing.Value.Height}（已有显示器）");
        }

        var (sw, sh, srf) = ResolveSecondaryMode();
        if (_vdd != null)
        {
            var (okRepo, errRepo) = await _vdd.EnsureAsync(ct, layoutSide, sw, sh, srf).ConfigureAwait(false);
            if (!okRepo)
                return (false, errRepo);
            var tr = _vdd.Target!.Value;
            return (true, $"{tr.Width}x{tr.Height}" + (_vdd.UsedVirtualDriver ? "（虚拟）" : "（已有副屏）"));
        }

        var vdd = new VirtualDisplaySession();
        var (ok, err) = await vdd.EnsureAsync(ct, layoutSide, sw, sh, srf).ConfigureAwait(false);
        if (!ok)
        {
            await vdd.DisposeAsync().ConfigureAwait(false);
            return (false, err);
        }

        _vdd = vdd;
        var t = vdd.Target!.Value;
        return (true, $"{t.Width}x{t.Height}" + (vdd.UsedVirtualDriver ? "（虚拟）" : "（已有副屏）"));
    }

    private (int W, int H, int Refresh) ResolveSecondaryMode()
    {
        if (_display.Source == ProjectionDisplaySource.TargetPeer
            && _service.PeerSinkWidth > 0 && _service.PeerSinkHeight > 0)
            return (_service.PeerSinkWidth, _service.PeerSinkHeight,
                _display.RefreshHz > 0 ? _display.RefreshHz : 60);

        if (_display.Width > 0 && _display.Height > 0)
            return (_display.Width, _display.Height, _display.RefreshHz > 0 ? _display.RefreshHz : 60);

        var primary = DisplayModeHelper.GetPrimaryInfo();
        return (primary.Width, primary.Height, primary.RefreshHz);
    }

    private readonly SemaphoreSlim _finalizeGate = new(1, 1);

    public async Task ReleaseHostDisplayAsync()
    {
        _wantDisplay = false;
        await FinalizeAfterSessionEndedAsync(releaseHostDisplay: true).ConfigureAwait(false);
    }

    private long _hostReadyTick;

    private void OnHostReady()
    {
        _hostSessionActive = true;
        _hostReadyTick = Environment.TickCount64;
        MainThread.BeginInvokeOnMainThread(() => MauiProjectionTitleBar.SetProjecting(true));
        _ = OnHostReadyAsync();
    }

    private async Task OnHostReadyAsync()
    {
        await _hostReadyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ManagesVirtualDisplay)
            {
                try
                {
                    var (w, h, hz) = ResolveSecondaryMode();
                    var device = _vdd?.Target?.DeviceName;
                    if (!string.IsNullOrWhiteSpace(device))
                        DisplayModeHelper.TrySetSecondaryMode(w, h, hz, _layoutSide, device);
                    await Task.Delay(250).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }

            await RunHostCaptureAsync().ConfigureAwait(false);
        }
        finally
        {
            _hostReadyGate.Release();
        }
    }

    private async Task RunHostCaptureAsync()
    {
        await StopCaptureAsync(releaseDisplay: false).ConfigureAwait(false);

        if (_vdd?.Target == null && ResolveCaptureTarget() == null)
        {
            var (ok, err) = await EnsureHostDisplayAsync(layoutSide: _layoutSide).ConfigureAwait(false);
            if (!ok)
            {
                await _service.StopAsync(err ?? "no-display").ConfigureAwait(false);
                return;
            }
        }

        var cts = new CancellationTokenSource();
        _captureCts = cts;
        var token = cts.Token;
        var useH264 = _service.HostVideoCodec == ScreenExtendVideoCodec.H264
                      && ProjectionH264Capture.IsSupported;
        if (useH264)
            _h264Capture ??= new ProjectionH264Capture();
        else
        {
            _h264Capture?.Dispose();
            _h264Capture = null;
        }

        Interlocked.Exchange(ref _hostFrameSent, 0);
        Interlocked.Exchange(ref _hostCaptureMissLogged, 0);
        _captureTask = Task.Run(async () =>
        {
            // 息屏时先亮屏，随后锁屏欢迎页 / 屏保才能进帧。不发键鼠，避免直接跳到登录框。
            try { ConsoleDisplayPower.ForceWakeForCapture(); }
            catch (Exception ex) { NoteHostCaptureMiss("亮屏失败：" + ex.Message); }

            while (!token.IsCancellationRequested && _hostSessionActive
                   && _service.Role == ScreenExtendRole.Host)
            {
                MonitorRect? target;
                try { target = ResolveCaptureTarget(); }
                catch (Exception ex)
                {
                    NoteHostCaptureMiss("选择采集屏失败：" + ex.Message);
                    target = null;
                }

                if (target == null)
                {
                    NoteHostCaptureMiss("采集目标为空");
                    ConsoleDisplayPower.EnsureOnForCapture();
                    await Task.Delay(200, token).ConfigureAwait(false);
                    continue;
                }

                var display = _display;
                var interval = ProjectionDisplayPresets.FpsToIntervalMs(display.Fps);
                var started = Environment.TickCount64;
                try
                {
                    var picture = ProjectionDisplayPresets.DescribeQuality(display.JpegQuality);
                    var maxEdge = picture.Passthrough ? 0 : Math.Max(display.Width, display.Height);
                    if (!picture.Passthrough && picture.ExtraLongEdgeCap > 0)
                        maxEdge = Math.Min(maxEdge, picture.ExtraLongEdgeCap);

                    var sent = false;
                    var h264Idle = false;
                    if (useH264 && _h264Capture != null && !display.CropBlackBars)
                    {
                        try
                        {
                            var encoded = _h264Capture.Capture(target.Value, display.Fps, display.JpegQuality,
                                maxEdge);
                            if (encoded is { Payload.Length: > 0 })
                            {
                                await _service.SendFrameAsync(encoded.Value.Payload, encoded.Value.Width,
                                        encoded.Value.Height, encoded.Value.CapturedUnixMs, encoded.Value.Codec,
                                        token)
                                    .ConfigureAwait(false);
                                sent = true;
                            }
                            else
                            {
                                // DXGI 静止时 Capture 会返回空，等下一拍保活即可。
                                // 这里再抓 JPEG 会让浏览器通道在 H.264 和整帧 JPEG 之间交替，外网立刻被大图堵住。
                                h264Idle = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            // H264 失败时继续走下面的 JPEG，避免异常被吞掉后对端一直黑屏。
                            NoteHostCaptureMiss("H264采集失败：" + ex.GetType().Name + "：" + ex.Message);
                        }
                    }

                    if (!sent && !h264Idle)
                    {
                        var frame = ScreenCaptureJpeg.Capture(
                            target.Value, picture.EncodeQuality, maxEdge, _blackBorderCrop, display.CropBlackBars);
                        if (frame is { Jpeg.Length: > 0 })
                        {
                            var capturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                            await _service.SendFrameAsync(frame.Value.Jpeg, frame.Value.Width,
                                    frame.Value.Height, capturedAt, ScreenExtendVideoCodec.Jpeg, token)
                                .ConfigureAwait(false);
                            sent = true;
                        }
                    }

                    if (sent)
                        Interlocked.Exchange(ref _hostFrameSent, 1);
                    else if (!h264Idle)
                        NoteHostCaptureMiss("本帧采集为空");
                }
                catch (Exception ex)
                {
                    NoteHostCaptureMiss(ex.GetType().Name + "：" + ex.Message);
                }

                var wait = interval - (int)(Environment.TickCount64 - started);
                if (wait <= 0) continue;
                try { await Task.Delay(wait, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, token);
    }

    private void NoteHostCaptureMiss(string reason)
    {
        if (Volatile.Read(ref _hostFrameSent) != 0)
            return;
        if (Interlocked.Exchange(ref _hostCaptureMissLogged, 1) != 0)
            return;
        AppLog.Warn("投影：主机尚未送出画面，" + reason);
    }

    private MonitorRect? ResolveCaptureTarget()
    {
        var key = (_display.CaptureMonitorKey ?? "").Trim();
        if (_mode == DisplayProjectionMode.Extend
            || ProjectionCaptureMonitor.NeedsVirtualDisplay(key))
        {
            // 优先本会话虚拟屏；若已绑到非虚拟而枚举里有虚拟，改绑虚拟
            if (_vdd?.Target is { } bound)
            {
                if (!bound.IsVirtual)
                {
                    var virt = DisplayMonitorEnum.FindBestExtendTarget();
                    if (virt is { IsVirtual: true })
                    {
                        _vdd.RefreshTarget(virt.Value);
                        return virt;
                    }
                }

                return bound;
            }

            var secondary = DisplayMonitorEnum.FindBestExtendTarget();
            if (secondary != null)
            {
                _vdd?.RefreshTarget(secondary.Value);
                return secondary;
            }

            return null;
        }

        if (!string.IsNullOrEmpty(key))
        {
            var selected = DisplayMonitorEnum.FindByCaptureKey(key);
            if (selected != null)
            {
                _vdd?.RefreshTarget(selected.Value);
                return selected;
            }
        }

        return DisplayMonitorEnum.FindPrimary();
    }

    private void OnReverseInput(ScreenExtendInputPayload input)
    {
        try
        {
            var target = ResolveCaptureTarget();
            if (target == null) return;
            if (input.Kind == ScreenExtendInputPayload.KindMove
                && _hostReadyTick != 0
                && Environment.TickCount64 - _hostReadyTick < 500
                && input.Nx <= 0.03 && input.Ny <= 0.03)
                return;

            var rect = target.Value;
            var nx = input.Nx;
            var ny = input.Ny;
            if (_display.CropBlackBars && _blackBorderCrop.HasStable
                && _blackBorderCrop.StableFrameW > 1 && _blackBorderCrop.StableFrameH > 1)
            {
                _blackBorderCrop.CurrentStable.MapContentToFrame(
                    nx, ny, _blackBorderCrop.StableFrameW, _blackBorderCrop.StableFrameH,
                    out nx, out ny);
            }

            var px = rect.Left + (int)Math.Round(Math.Clamp(nx, 0, 1) * Math.Max(0, rect.Width - 1));
            var py = rect.Top + (int)Math.Round(Math.Clamp(ny, 0, 1) * Math.Max(0, rect.Height - 1));

            if (input.Kind is ScreenExtendInputPayload.KindMove
                or ScreenExtendInputPayload.KindButton
                or ScreenExtendInputPayload.KindWheel)
                ProjectionHostCursor.BeginRemoteDriving();

            switch (input.Kind)
            {
                case ScreenExtendInputPayload.KindMove:
                    MauiInputInjector.MoveAbsoluteDesktopPixels(px, py);
                    break;
                case ScreenExtendInputPayload.KindButton:
                    MauiInputInjector.MoveAbsoluteDesktopPixels(px, py);
                    MauiInputInjector.MouseButton(new MouseButtonPayload
                    {
                        Button = input.Button,
                        Down = input.Down
                    });
                    break;
                case ScreenExtendInputPayload.KindWheel:
                    MauiInputInjector.MoveAbsoluteDesktopPixels(px, py);
                    MauiInputInjector.MouseWheel(new MouseWheelPayload
                    {
                        Delta = input.Delta,
                        Horizontal = input.Horizontal
                    });
                    break;
                case ScreenExtendInputPayload.KindKey:
                    if (!string.IsNullOrEmpty(input.Text))
                        MauiInputInjector.InsertText(input.Text);
                    else
                    {
                        _reverseInjectedKeys.Observe(input.VirtualKey, input.Down, input.Extended);
                        MauiInputInjector.Key(new KeyEventPayload
                        {
                            VirtualKey = input.VirtualKey,
                            Down = input.Down,
                            Extended = input.Extended
                        });
                        if (!input.Down
                            && (input.VirtualKey is 0x43 or 0x58)
                            && (_reverseInjectedKeys.IsDown(0x11)
                                || _reverseInjectedKeys.IsDown(0xA2)
                                || _reverseInjectedKeys.IsDown(0xA3)))
                            _ = EchoHostClipboardToSinkAsync();
                    }
                    break;
            }
        }
        catch { /* ignore inject errors */ }
    }

    private void OnProjectionClipboard(ClipboardInlineData data, bool fromSink)
    {
        if (!fromSink) return;
        if (_service.Role != ScreenExtendRole.Host || !_service.RemoteControl) return;
        _ = MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                // 优先 Win32，失败再 WinRT
                if (!Win32InlineClipboard.TryApply(data))
                    await MauiWinClipboardInline.ApplyAsync(data).ConfigureAwait(true);
            }
            catch { /* ignore */ }
        });
    }

    private async Task EchoHostClipboardToSinkAsync()
    {
        try
        {
            await Task.Delay(80).ConfigureAwait(false);
            var inline = await MainThread.InvokeOnMainThreadAsync(MauiWinClipboardInline.TryCaptureAsync)
                .ConfigureAwait(false);
            if (inline == null || inline.IsEmpty) return;
            await _service.SendProjectionClipboardAsync(inline, fromSink: false).ConfigureAwait(false);
        }
        catch { /* ignore */ }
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
            MauiInputInjector.Key(new KeyEventPayload
            {
                VirtualKey = vk,
                Down = down,
                Extended = ext
            }));
    }

    private void EnsureSinkWindow()
    {
        _sink ??= new MauiScreenExtendSinkWindow(
            peer => _ = _service.StopSessionAsync(peer, "sink-close"),
            () => _ = _service.StopAsync("sink-close"),
            () => ListAddablePeers?.Invoke() ?? [],
            remote => StartExtraProjection?.Invoke(remote) ?? Task.CompletedTask);
    }

    private void OnSinkReady(string peer)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            EnsureSinkWindow();
            _sink!.AddOrActivateTab(peer, _service);
            _sink.ShowFullscreen();
        });
    }

    private void OnFrame(ReadOnlyMemory<byte> body, int w, int h, long capturedUnixMs, string peer,
        ScreenExtendVideoCodec codec)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        var slot = _framesByPeer.GetOrAdd(peer.Trim(), _ => new LatestFrameSlot());
        if (!slot.Offer(body, w, h, capturedUnixMs, peer.Trim(), codec)) return;
        KickDecode();
    }

    private void KickDecode()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _decodePosted, 1, 0) != 0) return;
        _ = DecodeLoopAsync();
    }

    private bool AnyFramePending()
    {
        foreach (var slot in _framesByPeer.Values)
        {
            if (slot.HasPending) return true;
        }

        return false;
    }

    private async Task DecodeLoopAsync()
    {
        try
        {
            while (!_disposed)
            {
                var progressed = false;
                foreach (var kv in _framesByPeer.ToArray())
                {
                    var slot = kv.Value;
                    var peerKey = kv.Key;
                    while (!_disposed && slot.TryTake(out var body, out var fw, out var fh, out var capturedAt,
                               out _, out _, out var codec))
                    {
                        progressed = true;
                        DecodedBgra? frame = null;
                        try
                        {
                            if (codec == ScreenExtendVideoCodec.H264)
                            {
                                var dec = _h264ByPeer.GetOrAdd(peerKey, _ => new MfH264Decoder());
                                var decoded = dec.Decode(body, fw, fh);
                                if (decoded != null)
                                    frame = new DecodedBgra(decoded.Value.Width, decoded.Value.Height,
                                        decoded.Value.Bgra);
                            }
                            else
                            {
                                frame = await DecodeBgraAsync(body).ConfigureAwait(false);
                            }
                        }
                        catch
                        {
                            continue;
                        }

                        if (frame == null)
                        {
                            if (Interlocked.Exchange(ref _decodeFailLogged, 1) == 0)
                                AppLog.Warn($"投影解码失败 {peerKey} {codec} {body.Length}B");
                            continue;
                        }
                        if (_service.Role != ScreenExtendRole.Sink)
                            continue;

                        // 解码常慢于收帧间隔。若要求代数仍是最新才显示，高帧率下会一直丢帧，播放器停在等待画面。
                        var shown = frame.Value;
                        var capturedUnixMs = capturedAt;
                        var peer = peerKey;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            if (_disposed || _service.Role != ScreenExtendRole.Sink)
                                return;

                            try
                            {
                                EnsureSinkWindow();
                                _sink!.EnsureTab(peer, _service);
                                // 最小化时 Visible 可能为 false；再 ShowFullscreen 会立刻还原，表现为无法最小化。
                                if (!_sink.IsVisible && !_sink.IsMinimized)
                                    _sink.ShowFullscreen();
                                _sink.Present(peer, shown.Width, shown.Height, shown.Pixels, capturedUnixMs);
                                if (Interlocked.Exchange(ref _presentLogged, 1) == 0)
                                    AppLog.Info($"投影已呈现首帧 {peer} {shown.Width}x{shown.Height}");
                            }
                            catch { /* ignore */ }
                        });
                    }
                }

                if (!progressed) break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _decodePosted, 0);
            if (!_disposed && AnyFramePending())
                KickDecode();
        }
    }

    private readonly record struct DecodedBgra(int Width, int Height, byte[] Pixels);

    private static async Task<DecodedBgra?> DecodeBgraAsync(byte[] jpeg)
    {
        using var ras = new InMemoryRandomAccessStream();
        await ras.WriteAsync(jpeg.AsBuffer()).AsTask().ConfigureAwait(false);
        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras).AsTask().ConfigureAwait(false);
        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);
        var pixels = data.DetachPixelData();
        var w = (int)decoder.PixelWidth;
        var h = (int)decoder.PixelHeight;
        if (w <= 0 || h <= 0 || pixels.Length < w * 4 * h)
            return null;
        return new DecodedBgra(w, h, pixels);
    }

    private void OnSessionEnded(string? peer)
    {
        MainThread.BeginInvokeOnMainThread(ProjectionHostCursor.EndSessionOnHookThread);
        FlushReverseInjectedKeys();

        if (!string.IsNullOrWhiteSpace(peer))
        {
            var key = peer.Trim();
            if (_framesByPeer.TryRemove(key, out var removed))
                removed.Clear();
            if (_h264ByPeer.TryRemove(key, out var dec))
                dec.Dispose();
        }

        var wasHost = _hostSessionActive;
        var hostEnded = wasHost && _service.Role != ScreenExtendRole.Host;
        if (hostEnded)
        {
            var releaseHost = wasHost || _wantDisplay || _vdd != null;
            _hostSessionActive = false;
            _wantDisplay = false;
            foreach (var s in _framesByPeer.Values) s.Clear();
            _framesByPeer.Clear();
            foreach (var d in _h264ByPeer.Values) d.Dispose();
            _h264ByPeer.Clear();
            _h264Capture?.Dispose();
            _h264Capture = null;
            _ = FinalizeAfterSessionEndedAsync(releaseHost);
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(peer))
                    _sink?.RemoveTab(peer);

                if (_sink != null && !_sink.HasTabs)
                {
                    _sink.CloseFromSession();
                    _sink = null;
                }
            }
            catch { /* ignore */ }

            if (!_hostSessionActive && _sink == null)
                MauiProjectionTitleBar.SetProjecting(false);
        });
    }

    private async Task FinalizeAfterSessionEndedAsync(bool releaseHostDisplay)
    {
        await _finalizeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var usedVdd = _vdd?.UsedVirtualDriver == true;
            var keepPhysical = _vdd?.HadPhysicalSecondaryAtStart == true;
            await StopCaptureAsync(releaseDisplay: releaseHostDisplay).ConfigureAwait(false);
            if (releaseHostDisplay)
            {
                await DisplayTopologyGuard.FinalizeAfterExtendStopAsync(
                        usedVdd, preservePhysicalSecondary: keepPhysical)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _finalizeGate.Release();
        }
    }

    private async Task StopCaptureAsync(bool releaseDisplay)
    {
        try { _captureCts?.Cancel(); } catch { /* ignore */ }
        var oldTask = Interlocked.Exchange(ref _captureTask, null);
        if (oldTask != null)
        {
            try { await oldTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
            catch { /* ignore timeout/cancel */ }
        }

        _captureCts?.Dispose();
        _captureCts = null;
        if (releaseDisplay)
        {
            _h264Capture?.Dispose();
            _h264Capture = null;
        }

        if (releaseDisplay && _vdd != null)
        {
            await _vdd.DisposeAsync().ConfigureAwait(false);
            _vdd = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _audio.Dispose();
        var releaseHost = _hostSessionActive || _wantDisplay || _vdd != null;
        _hostSessionActive = false;
        _wantDisplay = false;
        _service.HostSessionReady -= OnHostReady;
        _service.SinkSessionReady -= OnSinkReady;
        _service.SessionEnded -= OnSessionEnded;
        _service.FrameReceived -= OnFrame;
        _service.ReverseInputReceived -= OnReverseInput;
        _service.ProjectionClipboardReceived -= OnProjectionClipboard;
        _service.RemoteControlChanged -= OnHostRemoteControlChanged;
        FlushReverseInjectedKeys();
        foreach (var d in _h264ByPeer.Values) d.Dispose();
        _h264ByPeer.Clear();
        _h264Capture?.Dispose();
        _h264Capture = null;
        try
        {
            if (_service.IsActive)
                _service.StopAsync("app-exit").GetAwaiter().GetResult();
        }
        catch { /* ignore */ }

        // 必须等 Finalize（/internal + 清脏标记）完成再让进程退出
        try
        {
            FinalizeAfterSessionEndedAsync(releaseHost).GetAwaiter().GetResult();
        }
        catch { /* ignore */ }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            try { _sink?.CloseFromSession(); } catch { /* ignore */ }
            _sink = null;
            MauiProjectionTitleBar.SetProjecting(false);
        });
    }
}

/// <summary>WinUI 投影播放器：自定义标题栏 + 多 Tab 信号延迟。</summary>
public sealed class MauiScreenExtendSinkWindow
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
    private readonly Microsoft.UI.Xaml.Window _window;
    private readonly Microsoft.UI.Xaml.Controls.Grid _shell;
    private readonly Microsoft.UI.Xaml.Controls.Border _titleBar;
    /// <summary>仅中间空白作 SetTitleBar 拖拽区；Tab/按钮留在客户区以便 ToolTip。</summary>
    private readonly Microsoft.UI.Xaml.Controls.Border _titleDragFill;
    private readonly Microsoft.UI.Xaml.Controls.StackPanel _tabsHost;
    private readonly Microsoft.UI.Xaml.Controls.Button _addTabBtn;
    private readonly Microsoft.UI.Xaml.Controls.Grid _contentHost;
    private readonly Microsoft.UI.Xaml.Controls.Image _image;
    private readonly Microsoft.UI.Xaml.Controls.TextBlock _waiting;
    private readonly Microsoft.UI.Xaml.Controls.Button _fullscreenBtn;
    private readonly Microsoft.UI.Xaml.Controls.Button _maxBtn;
    private readonly Microsoft.UI.Xaml.Controls.Canvas _fsToolbarLayer;
    private readonly Microsoft.UI.Xaml.Controls.Border _fsToolbar;
    private readonly Microsoft.UI.Xaml.Controls.StackPanel _fsToolbarExtra;
    private readonly Microsoft.UI.Xaml.Controls.Button _fsGripBtn;
    private bool _closingFromSession;
    private bool _userCloseRaised;
    private bool _closeConfirmed;
    private bool _closeConfirmBusy;
    private int _showCursorHideDepth;
    private ScreenExtendService? _session;
    private bool _captureBound;
    private bool _windowActive;
    private bool _chromeFullscreen;
    private bool _preFsMaximized;
    private bool _hasPreFsBounds;
    private global::Windows.Graphics.RectInt32 _preFsBounds;
    private IntPtr _dragBlockOldWndProc;
    private DragBlockWndProc? _dragBlockWndProcKeepAlive;
    private bool _fsToolbarExpanded = true;
    private bool _fsToolbarDragging;
    private bool _fsToolbarMoved;
    private double _fsDragStartX;
    private double _fsDragStartY;
    private double _fsToolbarOriginX;
    private double _fsToolbarOriginY;

    // ── Tab 信号状态面板（悬停/点击信号图标） ──
    private Microsoft.UI.Xaml.Controls.Canvas _statusLayer = null!;
    private Microsoft.UI.Xaml.Controls.Border _statusPanel = null!;
    private Microsoft.UI.Xaml.Controls.StackPanel _statusBody = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusQuality = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusChannel = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusSpeed = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusLatency = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusFps = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusFrame = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusRoute = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusCpu = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusMem = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusGpu = null!;
    private Microsoft.UI.Xaml.Controls.TextBlock _statusToggleText = null!;
    private Microsoft.UI.Xaml.Controls.Canvas _statusSparkHost = null!;
    private Microsoft.UI.Xaml.Shapes.Polyline _statusSpark = null!;
    private Microsoft.UI.Xaml.Controls.Button _statusCopyBtn = null!;
    private Microsoft.UI.Xaml.DispatcherTimer? _statusRefreshTimer;
    private Microsoft.UI.Xaml.DispatcherTimer? _statusHideTimer;
    private readonly List<double> _statusSpeedSamples = [];
    private string? _statusPeer;
    private bool _statusExpanded = true;
    private bool _statusOpen;

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush TabActiveBg = HexBrushStatic("#2C2C30");
    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush TabInactiveBg = HexBrushStatic("#18181B");

    private sealed class SinkTabState
    {
        public required string Peer { get; init; }
        public required Microsoft.UI.Xaml.Controls.Border TabBorder { get; init; }
        public required Microsoft.UI.Xaml.Controls.StackPanel SignalPanel { get; init; }
        public required Microsoft.UI.Xaml.Controls.TextBlock NameText { get; init; }
        public Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap? FrameBitmap;
        public int ContentW;
        public int ContentH;
        public double LatencyEma;
        public long LatencySkewBaseline = long.MinValue;
        public ProjectionLatency.Signal LastSignal;
        public string LatencyTip = "";
    }

    public MauiScreenExtendSinkWindow(
        Action<string> onStopTab,
        Action onCloseWindow,
        Func<IReadOnlyList<string>> listAddablePeers,
        Func<string, Task> startProjection)
    {
        _onStopTab = onStopTab;
        _onCloseWindow = onCloseWindow;
        _listAddablePeers = listAddablePeers;
        _startProjection = startProjection;
        _image = new Microsoft.UI.Xaml.Controls.Image
        {
            Stretch = Microsoft.UI.Xaml.Media.Stretch.None,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };
        _waiting = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = "等待投影画面…",
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
            Opacity = 0.7,
            FontSize = 18,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };

        _tabsHost = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal
        };
        _addTabBtn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "+",
                FontSize = 16,
                Foreground = HexBrush("#9CA3AF"),
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
            },
            Width = 28,
            Height = 28,
            Margin = new Microsoft.UI.Xaml.Thickness(0, 0, 4, 4),
            Padding = new Microsoft.UI.Xaml.Thickness(0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom,
            IsTabStop = false,
            AllowFocusOnInteraction = false
        };
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_addTabBtn, "添加投影");
        _addTabBtn.Click += (_, _) => ShowAddTabMenu();

        var titleTabRow = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom,
            Margin = new Microsoft.UI.Xaml.Thickness(8, 4, 0, 0),
            Children =
            {
                _tabsHost,
                new Microsoft.UI.Xaml.Controls.Border
                {
                    Width = 1,
                    Height = 18,
                    Background = HexBrush("#3F3F46"),
                    Margin = new Microsoft.UI.Xaml.Thickness(6, 0, 4, 4),
                    VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom
                },
                _addTabBtn
            }
        };

        _fullscreenBtn = WinUiThemeIcon.CreateChromeButton(IconCodes.Fullscreen, 46, ToggleFullscreen);
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fullscreenBtn, "全屏");
        _maxBtn = WinUiThemeIcon.CreateChromeButton(IconCodes.WindowMaximize, 46, ToggleMaximize);
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_maxBtn, "最大化");
        var chrome = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            Children =
            {
                _fullscreenBtn,
                WinUiThemeIcon.CreateChromeButton(IconCodes.WindowMinimize, 46, () => SetWindowState(minimized: true)),
                _maxBtn,
                WinUiThemeIcon.CreateChromeButton(IconCodes.Close, 46, CloseWindow)
            }
        };

        var titleGrid = new Microsoft.UI.Xaml.Controls.Grid();
        titleGrid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
        titleGrid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
        titleGrid.Children.Add(titleTabRow);
        // 中间空白：唯一 SetTitleBar 拖拽层（勿把整条标题栏设成拖拽，否则 Tab Border 悬停不出延迟 tip）
        _titleDragFill = new Microsoft.UI.Xaml.Controls.Border
        {
            Background = HexBrush("#01000000")
        };
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(_titleDragFill, 1);
        titleGrid.Children.Add(_titleDragFill);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(chrome, 2);
        titleGrid.Children.Add(chrome);

        _titleBar = new Microsoft.UI.Xaml.Controls.Border
        {
            Background = HexBrush("#1A1A1D"),
            Height = 36,
            Child = titleGrid
        };
        // 双击走自定义工作区最大化。SetTitleBar 系统双击也会 Maximize，靠 AppWindow.Changed 纠偏。
        _titleBar.DoubleTapped += (_, _) =>
        {
            if (!_chromeFullscreen)
                ToggleMaximize();
        };

        _contentHost = new Microsoft.UI.Xaml.Controls.Grid
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black)
        };
        _contentHost.Children.Add(new Microsoft.UI.Xaml.Controls.Viewbox
        {
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
            StretchDirection = Microsoft.UI.Xaml.Controls.StretchDirection.Both,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
            Child = _image
        });
        _contentHost.Children.Add(_waiting);
        _contentHost.PointerMoved += (_, _) => _cursorIdle.NotifyLocalMouseMoved();

        _fsGripBtn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = WinUiThemeIcon.Create(IconCodes.Menu, HexBrush("#C8C8CE"), 14),
            Width = 28,
            Height = 28,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            Foreground = HexBrush("#C8C8CE"),
            FontSize = 11,
            Padding = new Microsoft.UI.Xaml.Thickness(0)
        };
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fsGripBtn, null);
        _fsGripBtn.IsHitTestVisible = false;

        _fsToolbarExtra = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Children =
            {
                FsToolBtn(IconCodes.SwapHorizontal, SelectNextTab),
                FsToolBtn(IconCodes.Fullscreen, ToggleFullscreen),
                FsToolBtn(IconCodes.Close, CloseCurrentTab)
            }
        };
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fsToolbarExtra.Children[0], "切换标签");
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fsToolbarExtra.Children[1], "退出全屏");
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fsToolbarExtra.Children[2], "结束投影");

        _fsToolbar = new Microsoft.UI.Xaml.Controls.Border
        {
            Background = HexBrush("#E01A1A1D"),
            CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
            BorderBrush = HexBrush("#33FFFFFF"),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(1),
            Padding = new Microsoft.UI.Xaml.Thickness(2),
            Child = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                Children = { _fsGripBtn, _fsToolbarExtra }
            }
        };
        _fsToolbar.PointerPressed += FsToolbar_PointerPressed;
        _fsToolbar.PointerMoved += FsToolbar_PointerMoved;
        _fsToolbar.PointerReleased += FsToolbar_PointerReleased;
        _fsToolbar.PointerCaptureLost += (_, _) =>
        {
            _fsToolbarDragging = false;
            _fsToolbarMoved = false;
        };
        _fsToolbar.PointerEntered += (_, _) =>
        {
            _cursorIdle.NotifyLocalMouseMoved();
            ForceShowLocalCursor();
            _fsToolbar.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        };
        _fsToolbar.PointerExited += (_, _) =>
        {
            if (_chromeFullscreen && !_fsToolbarDragging && !_cursorIdle.ShowLocalCursor)
                ForceHideLocalCursor();
        };

        _fsToolbarLayer = new Microsoft.UI.Xaml.Controls.Canvas
        {
            Visibility = Microsoft.UI.Xaml.Visibility.Collapsed,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
        };
        _fsToolbarLayer.Children.Add(_fsToolbar);
        _fsToolbarLayer.PointerMoved += FsToolbar_PointerMoved;
        _fsToolbarLayer.PointerReleased += FsToolbar_PointerReleased;
        _fsToolbarLayer.SizeChanged += (_, _) =>
        {
            if (_chromeFullscreen)
                ResetFsToolbarToTopCenter();
        };

        _shell = new Microsoft.UI.Xaml.Controls.Grid
        {
            Background = HexBrush("#0B0B0C")
        };        _shell.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition { Height = new Microsoft.UI.Xaml.GridLength(36) });
        _shell.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition { Height = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        _shell.Children.Add(_titleBar);
        Microsoft.UI.Xaml.Controls.Grid.SetRow(_contentHost, 1);
        _shell.Children.Add(_contentHost);
        Microsoft.UI.Xaml.Controls.Grid.SetRowSpan(_fsToolbarLayer, 2);
        Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(_fsToolbarLayer, 100);
        _shell.Children.Add(_fsToolbarLayer);

        InitStatusPanel();
        _statusLayer.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
        _statusLayer.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch;
        Microsoft.UI.Xaml.Controls.Grid.SetRowSpan(_statusLayer, 2);
        Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(_statusLayer, 200);
        _shell.Children.Add(_statusLayer);
        _shell.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => ShellStatusDismiss(e)),
            handledEventsToo: true);
        _shell.IsTabStop = true;
        _shell.AllowFocusOnInteraction = true;
        _contentHost.IsTabStop = true;
        _contentHost.AllowFocusOnInteraction = true;
        _shell.KeyDown += Root_KeyDown;
        _shell.KeyUp += Root_KeyUp;
        _shell.CharacterReceived += Root_CharacterReceived;
        _cursorIdle.ShowLocalCursorChanged += ApplyLocalCursor;

        _window = new Microsoft.UI.Xaml.Window { Title = "玄鸟投影", Content = _shell };
        try
        {
            _window.ExtendsContentIntoTitleBar = true;
            // 只注册中间拖拽带；TabsHost / 系统按钮保持客户区命中（对齐 WPF IsHitTestVisibleInChrome）
            _window.SetTitleBar(_titleDragFill);
        }
        catch { /* ignore */ }
        _window.Activated += (_, args) =>
        {
            _windowActive = args.WindowActivationState
                != Microsoft.UI.Xaml.WindowActivationState.Deactivated;
            if (_windowActive)
            {
                FocusPlaybackSurface();
                EnsureDragBlockSubclass();
                TryAttachCapture();
            }
            else
            {
                DetachCapture();
            }
        };
        _window.Closed += (_, _) =>
        {
            DetachCapture();
            RemoveDragBlockSubclass();
            ForceShowLocalCursor();
            _cursorIdle.EndSession();
            _cursorIdle.Dispose();
            NotifyWindowClose();
        };
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            appWindow.Closing += (s, args) =>
            {
                if (_closingFromSession || _closeConfirmed)
                {
                    NotifyWindowClose();
                    return;
                }

                args.Cancel = true;
                _ = TryConfirmAndCloseWindowAsync();
            };
            // SetTitleBar 双击会走系统 Maximize（盖任务栏）→ 纠偏为工作区填充
            appWindow.Changed += AppWindow_Changed;
        }
        catch { /* Activate 后再绑 Closing 亦可 */ }
    }

    private bool _convertingSystemMaximize;

    private void AppWindow_Changed(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        try
        {
            if (_chromeFullscreen || _convertingSystemMaximize) return;
            // 最小化过程中不要改尺寸/可调边框，否则 WinUI 会立刻 Restore。
            if (sender.Presenter is Microsoft.UI.Windowing.OverlappedPresenter opMin
                && opMin.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
                return;

            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                sender.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

            // 非最大化时持续记住普通尺寸，供还原
            if (sender.Presenter is Microsoft.UI.Windowing.OverlappedPresenter opTrack
                && opTrack.State == Microsoft.UI.Windowing.OverlappedPresenterState.Restored
                && !IsWorkAreaFilled(sender, area))
            {
                var pos = sender.Position;
                var size = sender.Size;
                if (size.Width > 80 && size.Height > 80)
                {
                    _preFsBounds = new global::Windows.Graphics.RectInt32(pos.X, pos.Y, size.Width, size.Height);
                    _hasPreFsBounds = true;
                }
            }

            if (sender.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op
                && op.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized)
            {
                // 系统 Maximize → 还原后贴工作区（不盖任务栏）
                _convertingSystemMaximize = true;
                try
                {
                    op.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
                    op.Restore();
                    FillWorkArea(sender, area);
                }
                finally { _convertingSystemMaximize = false; }
                RefreshMaxIcon(sender, area);
                return;
            }

            // 窗化 ↔ 工作区填充时同步可否拖边（对齐 WPF SyncResizeBorder）
            SyncResizable(sender);
            RefreshMaxIcon(sender, area);
        }
        catch { /* ignore */ }
    }

    /// <summary>对齐 Win/Desktop：工作区填充时显示「还原」图标 ❐，否则「最大化」□。</summary>
    private void RefreshMaxIcon(
        Microsoft.UI.Windowing.AppWindow? appWindow = null,
        Microsoft.UI.Windowing.DisplayArea? area = null)
    {
        try
        {
            if (appWindow == null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
                var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
                area ??= Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                    id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            }

            var filled = IsWorkAreaFilled(appWindow, area)
                         || (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op
                             && op.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized);
            WinUiThemeIcon.SetButtonIcon(_maxBtn, filled ? IconCodes.FullscreenExit : IconCodes.WindowMaximize);
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_maxBtn, filled ? "还原" : "最大化");
        }
        catch
        {
            WinUiThemeIcon.SetButtonIcon(_maxBtn, IconCodes.WindowMaximize);
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_maxBtn, "最大化");
        }
    }

    private static Microsoft.UI.Xaml.Media.SolidColorBrush HexBrush(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        var v = Convert.ToUInt32(hex, 16);
        return new(global::Windows.UI.Color.FromArgb(
            (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v));
    }

    private static Microsoft.UI.Xaml.Media.SolidColorBrush HexBrushStatic(string hex) => HexBrush(hex);

    private static Microsoft.UI.Xaml.Controls.Button ChromeGlyphBtn(string glyph, double width, Action click)
    {
        var btn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = glyph,
            Width = width,
            Height = 32,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            Foreground = HexBrush("#D1D5DB"),
            FontSize = 12,
            Padding = new Microsoft.UI.Xaml.Thickness(0),
            IsTabStop = false,
            AllowFocusOnInteraction = false
        };
        btn.Click += (_, _) => click();
        return btn;
    }

    private static Microsoft.UI.Xaml.Controls.Button FsToolBtn(string iconCode, Action click)
    {
        var fill = HexBrush("#C8C8CE");
        var btn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = WinUiThemeIcon.Create(iconCode, fill, 14),
            Width = 28,
            Height = 28,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            Padding = new Microsoft.UI.Xaml.Thickness(0),
            IsTabStop = false,
            AllowFocusOnInteraction = false
        };
        btn.Click += (_, _) => click();
        return btn;
    }

    public bool HasTabs => _tabs.Count > 0;

    public void EnsureTab(string peer, ScreenExtendService? service = null)
    {
        if (service != null)
            _session = service;
        peer = peer.Trim();
        if (string.IsNullOrEmpty(peer)) return;
        if (FindTab(peer) != null) return;

        var created = CreateTabUi(peer);
        _tabs.Add(created);
        _tabsHost.Children.Add(created.TabBorder);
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
        _tabsHost.Children.Remove(removed.TabBorder);
        _tabs.RemoveAt(idx);
        if (string.Equals(_statusPeer, peer, StringComparison.OrdinalIgnoreCase))
            HideStatusPanel();

        if (_tabs.Count == 0)
        {
            _activePeer = null;
            _image.Source = null;
            _waiting.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            return;
        }

        if (string.Equals(_activePeer, peer, StringComparison.OrdinalIgnoreCase))
            SetActiveTab(_tabs[Math.Min(idx, _tabs.Count - 1)].Peer);
        else
            RefreshTabChrome();
    }

    /// <summary>构建 Tab 信号状态面板（收起/展开两态，内容与 WPF 播放器一致）。</summary>
    private void InitStatusPanel()
    {
        var fg = HexBrush("#E5E7EB");
        var dim = HexBrush("#9CA3AF");
        var faint = HexBrush("#6B7280");

        Microsoft.UI.Xaml.Controls.TextBlock Label(string text, double size = 11, Microsoft.UI.Xaml.Media.Brush? brush = null)
            => new()
            {
                Text = text,
                FontSize = size,
                Foreground = brush ?? dim,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.NoWrap
            };

        _statusQuality = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = FlyScreen.Helpers.Localization.Loc.T("Proj.Link.QualityWait"),
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = HexBrush("#F3F4F6"),
            TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis
        };
        _statusChannel = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = "—",
            FontSize = 11,
            Foreground = dim,
            Margin = new Microsoft.UI.Xaml.Thickness(0, 3, 0, 0),
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
        };

        var iconBars = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };
        foreach (var h in new[] { 7.0, 11.0, 15.0 })
        {
            iconBars.Children.Add(new Microsoft.UI.Xaml.Controls.Border
            {
                Width = 3,
                Height = h,
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(1.5),
                Background = HexBrush("#22C55E"),
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom
            });
        }

        var icon = new Microsoft.UI.Xaml.Controls.Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new Microsoft.UI.Xaml.CornerRadius(17),
            Background = HexBrush("#2A2A30"),
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Top,
            Child = iconBars
        };

        _statusToggleText = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Collapse"),
            FontSize = 11,
            Foreground = HexBrush("#93C5FD")
        };
        var toggleBtn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = _statusToggleText,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            Padding = new Microsoft.UI.Xaml.Thickness(4, 2, 4, 2),
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Top,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right
        };
        toggleBtn.Click += (_, _) =>
        {
            _statusExpanded = !_statusExpanded;
            ApplyStatusExpanded();
            RefreshStatusPanel();
        };

        var center = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Margin = new Microsoft.UI.Xaml.Thickness(10, 0, 6, 0),
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            Children = { _statusQuality, _statusChannel }
        };

        var header = new Microsoft.UI.Xaml.Controls.Grid
        {
            Margin = new Microsoft.UI.Xaml.Thickness(12, 10, 12, 8)
        };
        header.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Auto) });
        header.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        header.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Auto) });
        header.Children.Add(icon);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(center, 1);
        header.Children.Add(center);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(toggleBtn, 2);
        header.Children.Add(toggleBtn);

        _statusBody = new Microsoft.UI.Xaml.Controls.StackPanel();

        Microsoft.UI.Xaml.Controls.Border Sep() => new()
        {
            Height = 1,
            Background = HexBrush("#2A2A30"),
            Margin = new Microsoft.UI.Xaml.Thickness(12, 0, 12, 8)
        };

        Microsoft.UI.Xaml.Controls.Grid SectionHeader(string title, string hint)
        {
            var g = new Microsoft.UI.Xaml.Controls.Grid { Margin = new Microsoft.UI.Xaml.Thickness(12, 0, 12, 2) };
            g.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = fg
            });
            g.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = hint,
                FontSize = 10,
                Foreground = faint,
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
            });
            return g;
        }

        Microsoft.UI.Xaml.Controls.Grid Pair(string label, Microsoft.UI.Xaml.Controls.TextBlock value, double top, double bottom = 0)
        {
            var g = new Microsoft.UI.Xaml.Controls.Grid
            {
                Margin = new Microsoft.UI.Xaml.Thickness(12, top, 12, bottom)
            };
            g.Children.Add(Label(label));
            value.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right;
            value.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            g.Children.Add(value);
            return g;
        }

        Microsoft.UI.Xaml.Controls.TextBlock Value(string text)
            => new() { Text = text, FontSize = 12, Foreground = fg };

        _statusSpeed = Value("—");
        _statusLatency = Value("—");
        _statusFps = Value("—");
        _statusFrame = Value("—");
        _statusRoute = Value("—");
        _statusCpu = Value("— / —");
        _statusMem = Value("— / —");
        _statusGpu = Value("— / —");

        _statusBody.Children.Add(Sep());
        _statusBody.Children.Add(SectionHeader(
            FlyScreen.Helpers.Localization.Loc.T("Proj.Link.NetTitle"),
            FlyScreen.Helpers.Localization.Loc.T("Proj.Link.NetHint")));
        _statusBody.Children.Add(Pair("速度", _statusSpeed, 4));

        _statusSparkHost = new Microsoft.UI.Xaml.Controls.Canvas
        {
            Height = 36,
            Margin = new Microsoft.UI.Xaml.Thickness(12, 2, 12, 2)
        };
        _statusSpark = new Microsoft.UI.Xaml.Shapes.Polyline
        {
            Stroke = HexBrush("#22C55E"),
            StrokeThickness = 1.6
        };
        _statusSparkHost.Children.Add(_statusSpark);
        _statusBody.Children.Add(_statusSparkHost);

        var quad = new Microsoft.UI.Xaml.Controls.Grid
        {
            Margin = new Microsoft.UI.Xaml.Thickness(12, 4, 12, 0)
        };
        quad.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        quad.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        quad.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition
            { Height = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Auto) });
        quad.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition
            { Height = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Auto) });

        Microsoft.UI.Xaml.Controls.StackPanel Cell(string label, Microsoft.UI.Xaml.Controls.TextBlock value, int row, int col)
        {
            var sp = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Margin = new Microsoft.UI.Xaml.Thickness(col == 0 ? 0 : 6, 0, col == 0 ? 6 : 0, row == 0 ? 8 : 0),
                Children =
                {
                    new Microsoft.UI.Xaml.Controls.TextBlock
                    {
                        Text = label,
                        FontSize = 10.5,
                        Foreground = faint
                    },
                    value
                }
            };
            Microsoft.UI.Xaml.Controls.Grid.SetRow(sp, row);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(sp, col);
            return sp;
        }

        quad.Children.Add(Cell("延迟", _statusLatency, 0, 0));
        quad.Children.Add(Cell("帧率", _statusFps, 0, 1));
        quad.Children.Add(Cell("画面", _statusFrame, 1, 0));
        quad.Children.Add(Cell("线路", _statusRoute, 1, 1));
        _statusBody.Children.Add(quad);

        _statusBody.Children.Add(new Microsoft.UI.Xaml.Controls.Border
        {
            Height = 1,
            Background = HexBrush("#2A2A30"),
            Margin = new Microsoft.UI.Xaml.Thickness(12, 10, 12, 8)
        });
        _statusBody.Children.Add(SectionHeader(
            FlyScreen.Helpers.Localization.Loc.T("Proj.Link.SysTitle"),
            FlyScreen.Helpers.Localization.Loc.T("Proj.Link.SysHint")));
        _statusBody.Children.Add(Pair(FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Cpu"), _statusCpu, 6));
        _statusBody.Children.Add(Pair(FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Mem"), _statusMem, 6));
        _statusBody.Children.Add(Pair(FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Gpu"), _statusGpu, 6));

        _statusCopyBtn = StatusActionButton(FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Copy"), StatusCopy_Click);
        var logBtn = StatusActionButton(FlyScreen.Helpers.Localization.Loc.T("Proj.Link.OpenLog"), StatusLog_Click);
        var actions = new Microsoft.UI.Xaml.Controls.Grid
        {
            Margin = new Microsoft.UI.Xaml.Thickness(12, 12, 12, 12)
        };
        actions.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(8) });
        actions.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition
            { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
        actions.Children.Add(_statusCopyBtn);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(logBtn, 2);
        actions.Children.Add(logBtn);
        _statusBody.Children.Add(actions);

        var root = new Microsoft.UI.Xaml.Controls.StackPanel { Children = { header, _statusBody } };
        _statusPanel = new Microsoft.UI.Xaml.Controls.Border
        {
            Width = 336,
            Background = HexBrush("#F21A1A1E"),
            CornerRadius = new Microsoft.UI.Xaml.CornerRadius(10),
            BorderBrush = HexBrush("#33FFFFFF"),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(1),
            Visibility = Microsoft.UI.Xaml.Visibility.Collapsed,
            Child = root
        };
        _statusPanel.PointerEntered += (_, _) => _statusHideTimer?.Stop();
        _statusPanel.PointerExited += (_, _) =>
        {
            if (!_statusOpen) return;
            _statusHideTimer?.Stop();
            _statusHideTimer?.Start();
        };

        _statusLayer = new Microsoft.UI.Xaml.Controls.Canvas
        {
            Visibility = Microsoft.UI.Xaml.Visibility.Collapsed
        };
        _statusLayer.Children.Add(_statusPanel);

        _statusRefreshTimer = new Microsoft.UI.Xaml.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _statusRefreshTimer.Tick += (_, _) => RefreshStatusPanel();
        _statusHideTimer = new Microsoft.UI.Xaml.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.6)
        };
        _statusHideTimer.Tick += (_, _) =>
        {
            _statusHideTimer.Stop();
            HideStatusPanel();
        };
    }

    private Microsoft.UI.Xaml.Controls.Button StatusActionButton(string text, Microsoft.UI.Xaml.RoutedEventHandler handler)
    {
        var btn = new Microsoft.UI.Xaml.Controls.Button
        {
            Content = new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = HexBrush("#E5E7EB"),
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center
            },
            Height = 28,
            Background = HexBrush("#2A2A30"),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
            Padding = new Microsoft.UI.Xaml.Thickness(0),
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch
        };
        btn.Click += handler;
        return btn;
    }

    private void AttachStatusTriggers(Microsoft.UI.Xaml.FrameworkElement hit, string peer)
    {
        hit.PointerEntered += (_, _) =>
        {
            if (_statusOpen && string.Equals(_statusPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                _statusHideTimer?.Stop();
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
        _statusHideTimer?.Stop();
        _statusLayer.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        _statusPanel.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        ApplyStatusExpanded();
        RefreshStatusPanel();
        _statusRefreshTimer?.Start();
    }

    private void HideStatusPanel()
    {
        if (!_statusOpen) return;
        _statusOpen = false;
        _statusRefreshTimer?.Stop();
        _statusHideTimer?.Stop();
        _statusLayer.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        _statusPanel.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        _statusSpeedSamples.Clear();
    }

    private void ApplyStatusExpanded()
    {
        if (_statusBody == null) return;
        _statusBody.Visibility = _statusExpanded
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;
        _statusToggleText.Text = FlyScreen.Helpers.Localization.Loc.T(
            _statusExpanded ? "Proj.Link.Collapse" : "Proj.Link.Expand");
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

        var origin = tab.SignalPanel
            .TransformToVisual(_shell)
            .TransformPoint(new global::Windows.Foundation.Point(0, 0));
        _statusPanel.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _statusPanel.DesiredSize;
        var panelW = _statusPanel.Width;
        var panelH = size.Height > 0 ? size.Height : _statusPanel.ActualHeight;
        var shellW = _shell.ActualWidth > 0 ? _shell.ActualWidth : 900;
        var shellH = _shell.ActualHeight > 0 ? _shell.ActualHeight : 600;

        var left = Math.Clamp(origin.X - 44, 8, Math.Max(8, shellW - panelW - 10));
        var top = 34.0;
        if (shellH > 240 && top + panelH > shellH - 8)
            top = Math.Max(34, shellH - panelH - 8);

        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(_statusPanel, left);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(_statusPanel, top);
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
        _statusQuality.Text = quality.Text;
        _statusQuality.Foreground = quality.Tier switch
        {
            1 => HexBrush("#22C55E"),
            2 => HexBrush("#EAB308"),
            3 => HexBrush("#EAB308"),
            4 => HexBrush("#EF4444"),
            _ => HexBrush("#6B7280")
        };

        _statusChannel.Text = stats != null
            ? ProjectionLinkText.Channel(Environment.MachineName, stats)
            : $"{Environment.MachineName} → {tab.Peer}";
        _statusSpeed.Text = stats != null ? ProjectionLinkText.Speed(stats.Kbps) : "—";
        _statusLatency.Text = latency is int ms ? $"{ms} ms" : "—";
        _statusFps.Text = stats != null ? ProjectionLinkText.Fps(stats.Fps, stats.TargetFps) : "—";
        _statusFrame.Text = stats is { Width: > 0 }
            ? $"{stats.Width}x{stats.Height} · {(string.IsNullOrWhiteSpace(stats.CodecName) ? "—" : stats.CodecName)}"
            : "—";
        _statusRoute.Text = stats == null
            ? "—"
            : stats.IsRelay
                ? $"{FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Relay")} · {stats.Peer}"
                : FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Direct");
        _statusCpu.Text =
            $"{ProjectionLinkText.Percent(FlyScreen.Services.Diagnostics.SystemLoad.CpuPercent())} / {ProjectionLinkText.Percent(stats?.RemoteCpuPercent ?? -1)}";
        _statusMem.Text =
            $"{ProjectionLinkText.Percent(FlyScreen.Services.Diagnostics.SystemLoad.MemoryPercent())} / {ProjectionLinkText.Percent(stats?.RemoteMemPercent ?? -1)}";
        _statusGpu.Text =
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

        var w = Math.Max(120, _statusSparkHost.ActualWidth);
        var h = Math.Max(20, _statusSparkHost.ActualHeight) - 4;
        var max = Math.Max(2_000, _statusSpeedSamples.Count == 0 ? 2_000 : _statusSpeedSamples.Max());
        var points = new Microsoft.UI.Xaml.Media.PointCollection();
        var step = _statusSpeedSamples.Count > 1 ? w / (_statusSpeedSamples.Count - 1) : w;
        for (var i = 0; i < _statusSpeedSamples.Count; i++)
        {
            var y = h - (_statusSpeedSamples[i] / max) * (h - 2);
            points.Add(new global::Windows.Foundation.Point(i * step, Math.Clamp(y, 0, h)));
        }

        _statusSpark.Points = points;
    }

    /// <summary>点击面板以外任何位置即隐藏。</summary>
    private void ShellStatusDismiss(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_statusOpen) return;
        var p = e.GetCurrentPoint(_statusPanel);
        if (p.Position.X >= 0 && p.Position.Y >= 0
            && p.Position.X <= _statusPanel.ActualWidth && p.Position.Y <= _statusPanel.ActualHeight)
            return;
        HideStatusPanel();
    }

    private void StatusCopy_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var tab = _statusPeer == null ? null : FindTab(_statusPeer);
        ProjectionSinkStats? stats = null;
        if (tab != null && _session != null && _session.TryGetSinkStats(tab.Peer, out var snapshot))
            stats = snapshot;
        var latency = tab != null && tab.LatencyEma > 0 ? (int)Math.Round(tab.LatencyEma) : (int?)null;
        try
        {
            var dp = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(ProjectionLinkText.CopyBlock(Environment.MachineName, stats, latency));
            global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
            if (_statusCopyBtn.Content is Microsoft.UI.Xaml.Controls.TextBlock tb)
                tb.Text = FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Copied");
            var restore = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
            restore.Tick += (_, _) =>
            {
                restore.Stop();
                if (_statusCopyBtn.Content is Microsoft.UI.Xaml.Controls.TextBlock t2)
                    t2.Text = FlyScreen.Helpers.Localization.Loc.T("Proj.Link.Copy");
            };
            restore.Start();
        }
        catch
        {
            /* 剪贴板被占用时静默 */
        }
    }

    private void StatusLog_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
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


    private SinkTabState CreateTabUi(string peer)
    {
        var signalPanel = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Spacing = 1.3,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            Width = 14,
            Height = 12
        };
        // 放大信号图标命中区，便于悬停/点击弹出状态面板
        var signalHit = new Microsoft.UI.Xaml.Controls.Border
        {
            Width = 20,
            Height = 20,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Child = signalPanel
        };
        AttachStatusTriggers(signalHit, peer);
        var nameText = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = peer,
            Foreground = HexBrush("#F3F4F6"),
            FontSize = 12,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            MaxWidth = 180,
            TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis
        };
        var smartBtn = ChromeGlyphBtn("智能", 28, () => ShowSmartMenu(peer));
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(smartBtn, "画面与功能");
        var closeBtn = WinUiThemeIcon.CreateChromeButton(IconCodes.Close, 18, () => _ = ConfirmAndStopTabAsync(peer));
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(closeBtn, "结束投影");

        var tabBody = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            Children = { signalHit, nameText, smartBtn, closeBtn }
        };

        var tabBorder = new Microsoft.UI.Xaml.Controls.Border
        {
            Background = TabInactiveBg,
            CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6, 6, 0, 0),
            Margin = new Microsoft.UI.Xaml.Thickness(0, 0, 4, 0),
            Padding = new Microsoft.UI.Xaml.Thickness(10, 0, 6, 0),
            MinWidth = 120,
            Height = 28,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom,
            Child = tabBody,
            Tag = peer
        };
        tabBorder.PointerPressed += (_, e) =>
        {
            if (tabBorder.Tag is string p && e.GetCurrentPoint(tabBorder).Properties.IsLeftButtonPressed)
            {
                SetActiveTab(p);
                e.Handled = true;
            }
        };

        var state = new SinkTabState
        {
            Peer = peer,
            TabBorder = tabBorder,
            SignalPanel = signalPanel,
            NameText = nameText,
            LatencyTip = FlyScreen.Helpers.Localization.Loc.T("Proj.LatencyTipWait")
        };
        // 信号悬停已有状态面板，不再额外弹「延迟 xx ms」气泡
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(tabBorder, null);
        DrawSignalOn(signalPanel, ref state.LastSignal, new ProjectionLatency.Signal(0, 0));
        return state;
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
        SetActiveTab(_tabs[(idx + 1) % _tabs.Count].Peer);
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
        _window.Title = string.IsNullOrWhiteSpace(peer) ? "玄鸟投影" : $"玄鸟投影 · {peer}";
    }

    private void ShowActiveTabFrame()
    {
        var tab = FindTab(_activePeer);
        if (tab?.FrameBitmap != null)
        {
            _image.Source = tab.FrameBitmap;
            _waiting.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }
        else
        {
            _image.Source = null;
            _waiting.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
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

    private void RequestStopTab(string peer)
    {
        try { _onStopTab(peer.Trim()); } catch { /* ignore */ }
    }

    private void ShowSmartMenu(string peer)
    {
        peer = peer.Trim();
        if (_session == null || string.IsNullOrEmpty(peer)) return;
        SetActiveTab(peer);
        _session.TryGetSinkSessionState(peer, out var state);

        var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout
        {
            AreOpenCloseAnimationsEnabled = true
        };
        flyout.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
        {
            Text = "画面选项",
            IsEnabled = false
        });

        var curW = state.PreferredWidth;
        var curH = state.PreferredHeight;
        var curFps = state.Fps;
        var curQ = state.JpegQuality;

        var res = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem
        {
            Text = ProjectionSmartMenuLabels.ResolutionParent(curW, curH)
        };
        if (!ProjectionSmartMenuLabels.ResolutionInPresets(curW, curH) && curW > 0 && curH > 0)
        {
            res.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.ResolutionLabel(curW, curH), selected: true),
                IsEnabled = false
            });
        }

        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
        {
            var ww = w;
            var hh = h;
            var on = ProjectionSmartMenuLabels.IsCurrentResolution(curW, curH, w, h);
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.ResolutionLabel(w, h), on),
                FontWeight = on
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal
            };
            item.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.Size,
                    PreferredWidth = ww,
                    PreferredHeight = hh
                }).ConfigureAwait(true);
            };
            res.Items.Add(item);
        }

        flyout.Items.Add(res);

        var fps = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem
        {
            Text = ProjectionSmartMenuLabels.FpsParent(curFps)
        };
        if (!ProjectionSmartMenuLabels.FpsInPresets(curFps) && curFps > 0)
        {
            fps.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.FpsLabel(curFps), selected: true),
                IsEnabled = false
            });
        }

        foreach (var rate in ProjectionDisplayPresets.FrameRates)
        {
            var f = rate;
            var on = ProjectionSmartMenuLabels.IsCurrentFps(curFps, rate);
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = ProjectionSmartMenuLabels.Mark(ProjectionDisplayPresets.FpsLabel(rate), on),
                FontWeight = on
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal
            };
            item.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.Fps,
                    Fps = f
                }).ConfigureAwait(true);
            };
            fps.Items.Add(item);
        }

        flyout.Items.Add(fps);

        var quality = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem
        {
            Text = ProjectionSmartMenuLabels.QualityParent(curQ)
        };
        foreach (var q in ProjectionDisplayPresets.JpegQualities)
        {
            var qq = q;
            var on = ProjectionSmartMenuLabels.IsCurrentQuality(curQ, q);
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.JpegQualityLabel(q), on),
                FontWeight = on
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal
            };
            item.Click += async (_, _) =>
            {
                await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
                {
                    Flags = (int)ScreenExtendSettingsFlags.JpegQuality,
                    JpegQuality = qq
                }).ConfigureAwait(true);
            };
            quality.Items.Add(item);
        }

        flyout.Items.Add(quality);
        flyout.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutSeparator());
        flyout.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
        {
            Text = "功能选项",
            IsEnabled = false
        });

        var audio = new Microsoft.UI.Xaml.Controls.ToggleMenuFlyoutItem
        {
            Text = "同步声音",
            IsChecked = state.AudioSync
        };
        audio.Click += async (_, _) =>
        {
            await ToggleFeatureAsync(peer, ScreenExtendFeatureKind.AudioSync, !state.AudioSync,
                state.AudioSyncAllowed || state.AudioSync).ConfigureAwait(true);
        };
        flyout.Items.Add(audio);

        var rc = new Microsoft.UI.Xaml.Controls.ToggleMenuFlyoutItem
        {
            Text = "远程控制",
            IsChecked = state.RemoteControl
        };
        rc.Click += async (_, _) =>
        {
            await ToggleFeatureAsync(peer, ScreenExtendFeatureKind.RemoteControl, !state.RemoteControl,
                state.RemoteControlAllowed || state.RemoteControl).ConfigureAwait(true);
        };
        flyout.Items.Add(rc);

        var privacy = new Microsoft.UI.Xaml.Controls.ToggleMenuFlyoutItem
        {
            Text = "隐私屏保",
            IsChecked = state.PrivacyHostShield
        };
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(privacy,
            "开启后投影源电脑遮盖屏幕；关闭后结束投影不再锁屏");
        privacy.Click += async (_, _) =>
        {
            await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.PrivacyHostShield,
                PrivacyHostShield = !state.PrivacyHostShield
            }).ConfigureAwait(true);
        };
        flyout.Items.Add(privacy);

        var crop = new Microsoft.UI.Xaml.Controls.ToggleMenuFlyoutItem
        {
            Text = "去除黑边",
            IsChecked = state.CropBlackBars
        };
        crop.Click += async (_, _) =>
        {
            await ApplySinkSettingsAsync(peer, new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.CropBlackBars,
                CropBlackBars = !state.CropBlackBars
            }).ConfigureAwait(true);
        };
        flyout.Items.Add(crop);

        // 勿对 MenuFlyoutItem/Toggle 设 Foreground：WinUI 上易触发 E_NOINTERFACE / STOWED_EXCEPTION。
        // 投影窗常为 Dark：仅设 Presenter.Foreground 深色字、背景仍深 → 黑底黑字。
        // 整棵菜单强制 Light，用系统浅色项刷 + 浅色 Presenter。
        StyleSinkFlyout(flyout);

        var tab = FindTab(peer);
        if (tab?.TabBorder != null)
            flyout.ShowAt(tab.TabBorder);
    }

    private static void StyleSinkFlyout(Microsoft.UI.Xaml.Controls.MenuFlyout flyout)
    {
        try
        {
            // MenuFlyout（FlyoutBase）无 RequestedTheme；打在 Presenter + 各 Item 上
            ApplySinkFlyoutItemTheme(flyout.Items);

            var style = new Microsoft.UI.Xaml.Style(typeof(Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.FrameworkElement.RequestedThemeProperty,
                Microsoft.UI.Xaml.ElementTheme.Light));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.Controls.Control.BackgroundProperty, HexBrush("#F8FAFC")));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.Controls.Control.BorderBrushProperty, HexBrush("#CBD5E1")));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.Controls.Control.BorderThicknessProperty,
                new Microsoft.UI.Xaml.Thickness(1)));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.Controls.Control.CornerRadiusProperty,
                new Microsoft.UI.Xaml.CornerRadius(8)));
            style.Setters.Add(new Microsoft.UI.Xaml.Setter(
                Microsoft.UI.Xaml.Controls.Control.PaddingProperty,
                new Microsoft.UI.Xaml.Thickness(4)));
            flyout.MenuFlyoutPresenterStyle = style;
        }
        catch
        {
            /* ignore */
        }
    }

    private static void ApplySinkFlyoutItemTheme(
        System.Collections.Generic.IList<Microsoft.UI.Xaml.Controls.MenuFlyoutItemBase> items)
    {
        foreach (var item in items)
        {
            try { item.RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Light; }
            catch { /* ignore */ }
            if (item is Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem sub)
                ApplySinkFlyoutItemTheme(sub.Items);
        }
    }

    private async Task ApplySinkSettingsAsync(string peer, ScreenExtendSettingsUpdatePayload update)
    {
        if (_session == null) return;
        var (ok, err) = await _session.SendSettingsUpdateAsync(peer, update).ConfigureAwait(true);
        if (!ok && !string.IsNullOrWhiteSpace(err))
        {
            try
            {
                var dlg = new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    Title = "投影设置",
                    Content = err,
                    CloseButtonText = "确定",
                    XamlRoot = _window.Content?.XamlRoot
                };
                await dlg.ShowAsync();
            }
            catch { /* ignore */ }
        }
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
        if (!ok)
        {
            try
            {
                var dlg = new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    Title = "投影申请",
                    Content = string.IsNullOrWhiteSpace(err) ? "申请未获同意" : err,
                    CloseButtonText = "确定",
                    XamlRoot = _window.Content?.XamlRoot
                };
                await dlg.ShowAsync();
            }
            catch { /* ignore */ }
        }
    }

    private void CloseCurrentTab()
    {
        if (string.IsNullOrWhiteSpace(_activePeer)) return;
        _ = ConfirmAndStopTabAsync(_activePeer);
    }

    private void CloseWindow() => _ = TryConfirmAndCloseWindowAsync();

    private async Task ConfirmAndStopTabAsync(string peer)
    {
        if (!await ConfirmCloseTabAsync(peer).ConfigureAwait(true)) return;
        RequestStopTab(peer);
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
            try { _window.Close(); } catch { /* ignore */ }
        }
        finally
        {
            _closeConfirmBusy = false;
        }
    }

    private async Task<bool> ConfirmCloseTabAsync(string peer)
    {
        try
        {
            var dlg = new Microsoft.UI.Xaml.Controls.ContentDialog
            {
                Title = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmCloseTabTitle"),
                Content = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmCloseTab", peer.Trim()),
                PrimaryButtonText = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmClose"),
                CloseButtonText = FlyScreen.Helpers.Localization.Loc.T("Dlg.Cancel"),
                DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
                XamlRoot = _window.Content?.XamlRoot
            };
            return await dlg.ShowAsync() == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> ConfirmCloseWindowAsync()
    {
        try
        {
            var dlg = new Microsoft.UI.Xaml.Controls.ContentDialog
            {
                Title = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmCloseWindowTitle"),
                Content = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmCloseWindow"),
                PrimaryButtonText = FlyScreen.Helpers.Localization.Loc.T("Proj.ConfirmClose"),
                CloseButtonText = FlyScreen.Helpers.Localization.Loc.T("Dlg.Cancel"),
                DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
                XamlRoot = _window.Content?.XamlRoot
            };
            return await dlg.ShowAsync() == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
        }
        catch
        {
            return false;
        }
    }

    private void ShowAddTabMenu()
    {
        IReadOnlyList<string> items;
        try { items = _listAddablePeers(); }
        catch { items = []; }

        var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        if (items.Count == 0)
        {
            var disabled = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
            {
                Text = "无可用设备",
                IsEnabled = false,
                Icon = CreateAddMenuDeviceIcon(muted: true)
            };
            flyout.Items.Add(disabled);
        }
        else
        {
            foreach (var name in items)
            {
                var remote = name;
                var mi = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
                {
                    Text = remote,
                    Tag = remote,
                    Icon = CreateAddMenuDeviceIcon(muted: false)
                };
                mi.Click += async (_, _) =>
                {
                    if (mi.Tag is string r)
                    {
                        try { await _startProjection(r); }
                        catch { /* ignore */ }
                    }
                };
                flyout.Items.Add(mi);
            }
        }

        StyleSinkFlyout(flyout);
        flyout.ShowAt(_addTabBtn);
    }

    private static Microsoft.UI.Xaml.Controls.PathIcon CreateAddMenuDeviceIcon(bool muted)
    {
        var data = FlyScreen.Ui.Icons.IconCatalog.GetPath(
            FlyScreen.Ui.Icons.IconCodes.Computer);
        // 浅色菜单上用深灰图标
        var icon = new Microsoft.UI.Xaml.Controls.PathIcon
        {
            Foreground = HexBrush(muted ? "#9CA3AF" : "#374151"),
            Width = 14,
            Height = 14
        };
        try { icon.Data = WinUiPathGeometry.Parse(data); }
        catch { /* ignore bad/shared geometry */ }
        return icon;
    }

    private void ToggleFullscreen()
    {
        _chromeFullscreen = !_chromeFullscreen;
        ApplyChromeFullscreen();
    }

    private void ToggleMaximize()
    {
        try
        {
            if (_chromeFullscreen)
            {
                _chromeFullscreen = false;
                ApplyChromeFullscreen();
                FocusPlaybackSurface();
                return;
            }

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
                op.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);

            if (IsWorkAreaFilled(appWindow, area)
                || (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter opMax
                    && opMax.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized))
            {
                if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter opRest
                    && opRest.State != Microsoft.UI.Windowing.OverlappedPresenterState.Restored)
                    opRest.Restore();
                if (_hasPreFsBounds)
                    appWindow.MoveAndResize(_preFsBounds);
                SyncResizable(appWindow);
            }
            else
            {
                // 记住还原尺寸，再贴工作区（不要用 Maximize，会盖任务栏）
                var pos = appWindow.Position;
                var size = appWindow.Size;
                if (size.Width > 80 && size.Height > 80)
                {
                    _preFsBounds = new global::Windows.Graphics.RectInt32(pos.X, pos.Y, size.Width, size.Height);
                    _hasPreFsBounds = true;
                }

                _convertingSystemMaximize = true;
                try { FillWorkArea(appWindow, area); }
                finally { _convertingSystemMaximize = false; }
            }

            RefreshMaxIcon(appWindow, area);
            FocusPlaybackSurface();
        }
        catch { /* ignore */ }
    }

    private static bool IsWorkAreaFilled(
        Microsoft.UI.Windowing.AppWindow appWindow,
        Microsoft.UI.Windowing.DisplayArea? area)
    {
        if (area == null) return false;
        var wa = area.WorkArea;
        var pos = appWindow.Position;
        var size = appWindow.Size;
        return Math.Abs(pos.X - wa.X) <= 4
               && Math.Abs(pos.Y - wa.Y) <= 4
               && Math.Abs(size.Width - wa.Width) <= 8
               && Math.Abs(size.Height - wa.Height) <= 8;
    }

    /// <summary>
    /// 对齐 WPF <c>SyncResizeBorder</c>：工作区填充 / 全屏时禁止拖边改大小，普通窗化可调。
    /// WinUI 无 ResizeBorderThickness，用 <see cref="Microsoft.UI.Windowing.OverlappedPresenter.IsResizable"/>。
    /// </summary>
    private void SyncResizable(Microsoft.UI.Windowing.AppWindow appWindow)
    {
        try
        {
            if (appWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter op)
                return;

            if (_chromeFullscreen)
            {
                op.IsResizable = false;
                return;
            }

            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                appWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            op.IsResizable = !IsWorkAreaFilled(appWindow, area);
        }
        catch { /* ignore */ }
    }

    private void FillWorkArea(
        Microsoft.UI.Windowing.AppWindow appWindow,
        Microsoft.UI.Windowing.DisplayArea? area)
    {
        if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
        {
            op.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
            if (op.State != Microsoft.UI.Windowing.OverlappedPresenterState.Restored)
                op.Restore();
        }

        if (area != null)
            appWindow.MoveAndResize(area.WorkArea);
        SyncResizable(appWindow);
    }

    private void SetWindowState(bool minimized)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op && minimized)
            {
                op.IsMinimizable = true;
                op.Minimize();
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 关闭扩展标题栏拖拽。WinUI：FullScreen + ExtendsContentIntoTitleBar=true 时顶部仍可拖窗。
    /// </summary>
    private void DisableTitleBarDrag(Microsoft.UI.Windowing.AppWindow appWindow)
    {
        // 顺序重要：先清 SetTitleBar，再关 Extends（微软 issue #2606 / #10694）
        try { _window.SetTitleBar(null); } catch { /* ignore */ }
        try { _window.ExtendsContentIntoTitleBar = false; } catch { /* ignore */ }
        try
        {
            if (appWindow.TitleBar != null)
                appWindow.TitleBar.ExtendsContentIntoTitleBar = false;
        }
        catch { /* Win10 等可能无 TitleBar API */ }

        try
        {
            var src = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(appWindow.Id);
            src.SetRegionRects(
                Microsoft.UI.Input.NonClientRegionKind.Caption,
                Array.Empty<global::Windows.Graphics.RectInt32>());
        }
        catch { /* ignore */ }

        EnsureDragBlockSubclass();
    }

    private void EnableTitleBarDrag(Microsoft.UI.Windowing.AppWindow appWindow)
    {
        try
        {
            _window.ExtendsContentIntoTitleBar = true;
            _window.SetTitleBar(_titleDragFill);
        }
        catch { /* ignore */ }

        try
        {
            if (appWindow.TitleBar != null)
                appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        }
        catch { /* ignore */ }
    }

    private delegate IntPtr DragBlockWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private void EnsureDragBlockSubclass()
    {
        if (_dragBlockWndProcKeepAlive != null) return;
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            if (hwnd == IntPtr.Zero) return;
            _dragBlockWndProcKeepAlive = DragBlockWndProcImpl;
            var procPtr = Marshal.GetFunctionPointerForDelegate(_dragBlockWndProcKeepAlive);
            _dragBlockOldWndProc = SetWindowLongPtr(hwnd, GwlpWndProc, procPtr);
        }
        catch
        {
            _dragBlockWndProcKeepAlive = null;
            _dragBlockOldWndProc = IntPtr.Zero;
        }
    }

    private void RemoveDragBlockSubclass()
    {
        if (_dragBlockWndProcKeepAlive == null || _dragBlockOldWndProc == IntPtr.Zero) return;
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            if (hwnd != IntPtr.Zero)
                _ = SetWindowLongPtr(hwnd, GwlpWndProc, _dragBlockOldWndProc);
        }
        catch { /* ignore */ }
        _dragBlockWndProcKeepAlive = null;
        _dragBlockOldWndProc = IntPtr.Zero;
    }

    private IntPtr DragBlockWndProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // 全屏：顶部 caption 命中一律当客户区，吞掉非客户区左键按下，彻底禁止拖窗
        if (_chromeFullscreen)
        {
            if (msg == WmNcHitTest)
                return (IntPtr)HtClient;
            if (msg == WmNcLButtonDown)
                return IntPtr.Zero;
        }

        return _dragBlockOldWndProc != IntPtr.Zero
            ? CallWindowProc(_dragBlockOldWndProc, hWnd, msg, wParam, lParam)
            : DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private const int GwlpWndProc = -4;
    private const uint WmNcHitTest = 0x0084;
    private const uint WmNcLButtonDown = 0x00A1;
    private const int HtClient = 1;

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private void ApplyChromeFullscreen()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            if (_chromeFullscreen)
            {
                // 记住进入前状态，退出时还原
                var areaSave = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                    id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
                _preFsMaximized = IsWorkAreaFilled(appWindow, areaSave)
                    || (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter opSave
                        && opSave.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized);
                var pos = appWindow.Position;
                var size = appWindow.Size;
                if (!_preFsMaximized && size.Width > 80 && size.Height > 80)
                {
                    _preFsBounds = new global::Windows.Graphics.RectInt32(pos.X, pos.Y, size.Width, size.Height);
                    _hasPreFsBounds = true;
                }

                // 全屏：盖住任务栏 + 浮动工具条。
                // WinUI 已知：FullScreen 后若仍 ExtendsContentIntoTitleBar=true，顶部 caption 拖拽区还在；
                // 必须先关掉扩展标题栏并清空拖拽区域（仅 SetTitleBar(null) 不够）。
                _titleBar.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
                _shell.RowDefinitions[0].Height = new Microsoft.UI.Xaml.GridLength(0);
                DisableTitleBarDrag(appWindow);
                _fsToolbarExpanded = true;
                _fsToolbarExtra.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                _fsToolbar.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                _fsToolbarLayer.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                if (areaSave != null)
                    appWindow.MoveAndResize(areaSave.OuterBounds);
                appWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
                // Presenter 切换后拖拽区可能被系统重建，再清一次
                DisableTitleBarDrag(appWindow);
                _cursorIdle.BeginSession();
                ForceHideLocalCursor();
                Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fullscreenBtn, "退出全屏");
                _ = _fsToolbarLayer.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                    () =>
                    {
                        ResetFsToolbarToTopCenter();
                        try { DisableTitleBarDrag(appWindow); } catch { /* ignore */ }
                    });
            }
            else
            {
                // 退出全屏：隐藏浮动条，还原进入前窗体，恢复标题栏拖拽
                _titleBar.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                _shell.RowDefinitions[0].Height = new Microsoft.UI.Xaml.GridLength(36);
                _fsToolbarLayer.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
                _fsToolbar.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                _fsToolbarDragging = false;
                appWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.Overlapped);
                EnableTitleBarDrag(appWindow);
                var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                    id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
                if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
                    op.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
                if (_preFsMaximized)
                    FillWorkArea(appWindow, area);
                else if (_hasPreFsBounds)
                {
                    appWindow.MoveAndResize(_preFsBounds);
                    SyncResizable(appWindow);
                }
                else
                    FillWorkArea(appWindow, area);
                _cursorIdle.EndSession();
                ForceShowLocalCursor();
                Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fullscreenBtn, "全屏");
                RefreshMaxIcon(appWindow, area);
            }

            FocusPlaybackSurface();
        }
        catch { /* ignore */ }
    }

    public void BindSession(ScreenExtendService service)
    {
        if (_session != null)
        {
            _session.RemoteControlChanged -= OnRemoteControlChanged;
            _session.ProjectionClipboardReceived -= OnSinkProjectionClipboard;
        }

        _session = service;
        _session.RemoteControlChanged += OnRemoteControlChanged;
        _session.ProjectionClipboardReceived += OnSinkProjectionClipboard;
        var peer = service.Peer?.Trim();
        if (!string.IsNullOrWhiteSpace(peer))
            AddOrActivateTab(peer, service);
    }

    private void OnRemoteControlChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DetachCapture();
            TryAttachCapture();
        });
    }

    private void TryAttachCapture()
    {
        if (_captureBound) return;
        if (_session?.CanSendReverseInput != true) return;
        _captureBound = true;
        _reverseGate.OnCaptureAttached();
        _contentHost.PointerMoved += OnPointerMoved;
        _contentHost.PointerPressed += OnPointerPressed;
        _contentHost.PointerReleased += OnPointerReleased;
        _contentHost.PointerWheelChanged += OnPointerWheel;
    }

    private void DetachCapture()
    {
        if (!_captureBound) return;
        _captureBound = false;
        FlushReverseKeys();
        _reverseGate.OnCaptureDetached();
        _contentHost.PointerMoved -= OnPointerMoved;
        _contentHost.PointerPressed -= OnPointerPressed;
        _contentHost.PointerReleased -= OnPointerReleased;
        _contentHost.PointerWheelChanged -= OnPointerWheel;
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

    private bool TryMap(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e, out double nx, out double ny)
    {
        var pt = e.GetCurrentPoint(_contentHost).Position;
        return ScreenExtendReverseInput.TryMapUniformContent(
            _contentHost.ActualWidth, _contentHost.ActualHeight, ActiveContentW, ActiveContentH, pt.X, pt.Y, out nx, out ny);
    }

    private void OnPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _cursorIdle.NotifyLocalMouseMoved();
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendMove(nx, ny)) return;
        _ = _session.SendReverseMoveAsync(nx, ny);
    }

    private void OnPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var button = MapButton(e);
        if (button < 0) return;
        e.Handled = true;
        _ = _session.SendReverseButtonAsync(nx, ny, button, down: true);
    }

    private void OnPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var button = MapButton(e);
        if (button < 0) return;
        e.Handled = true;
        _ = _session.SendReverseButtonAsync(nx, ny, button, down: false);
    }

    private void OnPointerWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_session == null || !TryMap(e, out var nx, out var ny)) return;
        if (!_reverseGate.ShouldSendPointer(nx, ny)) return;
        var props = e.GetCurrentPoint(_contentHost).Properties;
        var delta = props.MouseWheelDelta;
        if (delta == 0) return;
        e.Handled = true;
        _ = _session.SendReverseWheelAsync(nx, ny, delta, horizontal: false);
    }

    private static int MapButton(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(null).Properties;
        if (props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.LeftButtonPressed
            || props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased)
            return 0;
        if (props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.RightButtonPressed
            || props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.RightButtonReleased)
            return 1;
        if (props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.MiddleButtonPressed
            || props.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.MiddleButtonReleased)
            return 2;
        if (props.IsLeftButtonPressed) return 0;
        if (props.IsRightButtonPressed) return 1;
        if (props.IsMiddleButtonPressed) return 2;
        return -1;
    }

    private void ApplyLocalCursor(bool show)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (!_chromeFullscreen) return;
                if (show) ForceShowLocalCursor();
                else ForceHideLocalCursor();
                if (_fsToolbarDragging) return;
                _fsToolbar.Visibility = show
                    ? Microsoft.UI.Xaml.Visibility.Visible
                    : Microsoft.UI.Xaml.Visibility.Collapsed;
            }
            catch { /* ignore */ }
        });
    }

    private void ForceHideLocalCursor()
    {
        while (NativeMethods.ShowCursor(false) >= 0)
            _showCursorHideDepth++;
        if (_showCursorHideDepth == 0)
            _showCursorHideDepth = 1;
    }

    private void ForceShowLocalCursor()
    {
        while (_showCursorHideDepth > 0)
        {
            NativeMethods.ShowCursor(true);
            _showCursorHideDepth--;
        }
        while (NativeMethods.ShowCursor(true) < 0) { /* restore display count */ }
    }

    private void NotifyWindowClose()
    {
        if (_closingFromSession || _userCloseRaised) return;
        _userCloseRaised = true;
        try { _onCloseWindow(); } catch { /* ignore */ }
    }

    private void OnSinkProjectionClipboard(ClipboardInlineData data, bool fromSink)
    {
        if (fromSink || data == null || data.IsEmpty) return;
        _ = MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                if (!Win32InlineClipboard.TryApply(data))
                    await MauiWinClipboardInline.ApplyAsync(data).ConfigureAwait(true);
            }
            catch { /* ignore */ }
        });
    }

    /// <summary>最近一次 KeyDown 的 VK；非 0 时 CharacterReceived 不再发，避免字母双注入。</summary>
    private ushort _lastReverseKeyDownVk;

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Tab && _chromeFullscreen)
        {
            SelectNextTab();
            e.Handled = true;
            return;
        }

        if (_session?.CanSendReverseInput != true) return;
        DisablePlaybackIme();
        var vk = (ushort)e.Key;
        _lastReverseKeyDownVk = vk;
        if (vk == 0) return; // IME 吞键时交给 CharacterReceived
        e.Handled = true;
        _reverseKeys.Observe(vk, down: true, IsExtended(e.Key));

        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
                       global::Windows.System.VirtualKey.Control)
                   .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
                      global::Windows.System.VirtualKey.Menu)
                  .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (vk == 0x56 && ctrl && !alt)
        {
            _ = PushLocalClipboardThenPasteKeyAsync(vk, IsExtended(e.Key));
            return;
        }

        _ = _session.SendReverseKeyAsync(vk, down: true, extended: IsExtended(e.Key));
    }

    /// <summary>
    /// IME 开启时字母 KeyDown 常为 None；用字符回退发送 Text，主机 InsertText。
    /// </summary>
    private void Root_CharacterReceived(Microsoft.UI.Xaml.UIElement sender,
        Microsoft.UI.Xaml.Input.CharacterReceivedRoutedEventArgs e)
    {
        if (_session?.CanSendReverseInput != true) return;
        if (_lastReverseKeyDownVk != 0) return;
        var ch = e.Character;
        if (char.IsControl(ch)) return;
        e.Handled = true;
        _ = _session.SendReverseKeyAsync(0, down: true, text: ch.ToString());
    }

    private async Task PushLocalClipboardThenPasteKeyAsync(ushort vk, bool extended)
    {
        if (_session == null) return;
        try
        {
            var inline = await MauiWinClipboardInline.TryCaptureAsync().ConfigureAwait(true);
            if (inline is { IsEmpty: false })
                await _session.SendProjectionClipboardAsync(inline, fromSink: true).ConfigureAwait(true);
            await Task.Delay(60).ConfigureAwait(true);
        }
        catch { /* ignore */ }

        if (_session?.CanSendReverseInput == true)
            await _session.SendReverseKeyAsync(vk, down: true, extended: extended).ConfigureAwait(true);
    }

    private void Root_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        _lastReverseKeyDownVk = 0;
        if (_session?.CanSendReverseInput != true) return;
        var vk = (ushort)e.Key;
        if (vk == 0) return;
        e.Handled = true;
        _reverseKeys.Observe(vk, down: false, IsExtended(e.Key));
        _ = _session.SendReverseKeyAsync(vk, down: false, extended: IsExtended(e.Key));
    }

    private static bool IsExtended(global::Windows.System.VirtualKey key)
        => key is global::Windows.System.VirtualKey.Left or global::Windows.System.VirtualKey.Right
            or global::Windows.System.VirtualKey.Up or global::Windows.System.VirtualKey.Down
            or global::Windows.System.VirtualKey.Insert or global::Windows.System.VirtualKey.Delete
            or global::Windows.System.VirtualKey.Home or global::Windows.System.VirtualKey.End
            or global::Windows.System.VirtualKey.PageUp or global::Windows.System.VirtualKey.PageDown
            or global::Windows.System.VirtualKey.NumberKeyLock
            or global::Windows.System.VirtualKey.LeftControl or global::Windows.System.VirtualKey.RightControl
            or global::Windows.System.VirtualKey.LeftMenu or global::Windows.System.VirtualKey.RightMenu;

    public bool IsVisible
    {
        get
        {
            try { return _window.Visible || IsMinimized; }
            catch { return false; }
        }
    }

    public bool IsMinimized
    {
        get
        {
            try
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
                if (hwnd != IntPtr.Zero && IsIconic(hwnd))
                    return true;
                var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
                return appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op
                       && op.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized;
            }
            catch { return false; }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    /// <summary>
    /// 把键盘焦点钉到画面壳层，避免启动/最大化后空格、回车点开 Tab「智能」菜单而非回控。
    /// </summary>
    private void FocusPlaybackSurface()
    {
        try
        {
            DisablePlaybackIme();
            if (!_contentHost.Focus(Microsoft.UI.Xaml.FocusState.Programmatic))
                _shell.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
        }
        catch
        {
            try { _shell.Focus(Microsoft.UI.Xaml.FocusState.Programmatic); } catch { /* ignore */ }
        }
    }

    /// <summary>回控要发物理键/字符到远端，解绑本机 IME，避免字母被组字吞掉。</summary>
    private void DisablePlaybackIme()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            if (hwnd != IntPtr.Zero)
                ImmAssociateContext(hwnd, IntPtr.Zero);
        }
        catch { /* ignore */ }
    }

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmAssociateContext(IntPtr hWnd, IntPtr hIMC);

    public void ShowFullscreen()
    {
        // 默认：贴工作区（不盖任务栏）+ 标题栏；不用 Maximize
        _chromeFullscreen = false;
        _cursorIdle.EndSession();
        ForceShowLocalCursor();
        _titleBar.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        _fsToolbarLayer.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        _shell.RowDefinitions[0].Height = new Microsoft.UI.Xaml.GridLength(36);
        _window.Activate();
        FocusPlaybackSurface();
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            appWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.Overlapped);
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            FillWorkArea(appWindow, area);
            RefreshMaxIcon(appWindow, area);
            appWindow.Show();
            FocusPlaybackSurface();
        }
        catch
        {
            _window.Activate();
            RefreshMaxIcon();
            FocusPlaybackSurface();
        }

        _windowActive = true;
        TryAttachCapture();
    }

    public void Present(string peer, int width, int height, byte[] pixels, long capturedUnixMs = 0)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * 4 * height)
            return;

        peer = peer.Trim();
        EnsureTab(peer);
        var tab = FindTab(peer);
        if (tab == null) return;

        tab.ContentW = width;
        tab.ContentH = height;
        if (tab.FrameBitmap == null || tab.FrameBitmap.PixelWidth != width || tab.FrameBitmap.PixelHeight != height)
            tab.FrameBitmap = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(width, height);

        using (var stream = tab.FrameBitmap.PixelBuffer.AsStream())
        {
            stream.Position = 0;
            stream.Write(pixels, 0, width * 4 * height);
        }

        tab.FrameBitmap.Invalidate();
        UpdateLatencyForTab(tab, capturedUnixMs);

        if (!string.Equals(_activePeer, peer, StringComparison.OrdinalIgnoreCase))
            return;

        _image.Source = tab.FrameBitmap;
        if (_waiting.Visibility != Microsoft.UI.Xaml.Visibility.Collapsed)
            _waiting.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    private void UpdateLatencyForTab(SinkTabState tab, long capturedUnixMs)
    {
        var sample = ProjectionLatency.ComputeMs(capturedUnixMs, ref tab.LatencySkewBaseline);
        if (sample == null)
        {
            if (tab.LatencyEma <= 0)
            {
                ApplyLatencyTipForTab(tab, FlyScreen.Helpers.Localization.Loc.T("Proj.LatencyTipWait"));
                DrawSignalOn(tab.SignalPanel, ref tab.LastSignal, new ProjectionLatency.Signal(0, 0));
            }
            return;
        }

        var ms = ProjectionLatency.Smooth(sample, ref tab.LatencyEma);
        ApplyLatencyTipForTab(tab, string.Format(FlyScreen.Helpers.Localization.Loc.T("Proj.LatencyTip"), ms));
        DrawSignalOn(tab.SignalPanel, ref tab.LastSignal, ProjectionLatency.ToSignal(ms));
    }

    private void ApplyLatencyTipForTab(SinkTabState tab, string tip)
    {
        tab.LatencyTip = tip;
        // 悬停提示由状态面板承担，Tab 不再挂「延迟 xx ms」气泡（收帧高频调用，非空才清）
        if (Microsoft.UI.Xaml.Controls.ToolTipService.GetToolTip(tab.TabBorder) != null)
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(tab.TabBorder, null);
        if (string.Equals(tab.Peer, _activePeer, StringComparison.OrdinalIgnoreCase))
            ApplyActiveLatencyTip();
    }

    private void ApplyActiveLatencyTip()
    {
        // 全屏手柄同样不再挂延迟气泡
        if (_fsGripBtn != null)
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(_fsGripBtn, null);
    }

    private void ResetFsToolbarToTopCenter()
    {
        if (!_chromeFullscreen) return;
        _fsToolbar.UpdateLayout();
        var tw = _fsToolbar.ActualWidth > 0 ? _fsToolbar.ActualWidth : 90;
        var layerW = _fsToolbarLayer.ActualWidth;
        if (layerW <= 0) return;
        var x = Math.Max(8, (layerW - tw) / 2);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(_fsToolbar, x);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(_fsToolbar, 10);
    }

    private void ToggleFsToolbarExpanded()
    {
        _fsToolbarExpanded = !_fsToolbarExpanded;
        _fsToolbarExtra.Visibility = _fsToolbarExpanded
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;
        PlaceFsToolbar(
            Microsoft.UI.Xaml.Controls.Canvas.GetLeft(_fsToolbar),
            Microsoft.UI.Xaml.Controls.Canvas.GetTop(_fsToolbar));
    }

    private void PlaceFsToolbar(double x, double y)
    {
        _fsToolbar.UpdateLayout();
        var tw = Math.Max(28, _fsToolbar.ActualWidth);
        var th = Math.Max(28, _fsToolbar.ActualHeight);
        var maxX = Math.Max(0, _fsToolbarLayer.ActualWidth - tw);
        var maxY = Math.Max(0, _fsToolbarLayer.ActualHeight - th);
        if (double.IsNaN(x)) x = 0;
        if (double.IsNaN(y)) y = 0;
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(_fsToolbar, Math.Clamp(x, 0, maxX));
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(_fsToolbar, Math.Clamp(y, 0, maxY));
    }

    private static bool IsFsToolbarButtonHit(Microsoft.UI.Xaml.DependencyObject? src)
    {
        for (Microsoft.UI.Xaml.DependencyObject? cur = src; cur != null;
             cur = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cur))
        {
            if (cur is Microsoft.UI.Xaml.Controls.Button)
                return true;
        }

        return false;
    }

    private void FsToolbar_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_fsToolbarLayer);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (IsFsToolbarButtonHit(e.OriginalSource as Microsoft.UI.Xaml.DependencyObject))
            return;
        _fsToolbarDragging = true;
        _fsToolbarMoved = false;
        _fsDragStartX = pt.Position.X;
        _fsDragStartY = pt.Position.Y;
        var left = Microsoft.UI.Xaml.Controls.Canvas.GetLeft(_fsToolbar);
        var top = Microsoft.UI.Xaml.Controls.Canvas.GetTop(_fsToolbar);
        _fsToolbarOriginX = double.IsNaN(left) ? 0 : left;
        _fsToolbarOriginY = double.IsNaN(top) ? 0 : top;
        _fsToolbar.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void FsToolbar_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_fsToolbarDragging) return;
        var pt = e.GetCurrentPoint(_fsToolbarLayer);
        if (!pt.Properties.IsLeftButtonPressed) return;
        var dx = pt.Position.X - _fsDragStartX;
        var dy = pt.Position.Y - _fsDragStartY;
        if (!_fsToolbarMoved && dx * dx + dy * dy < 16) return;
        _fsToolbarMoved = true;
        PlaceFsToolbar(_fsToolbarOriginX + dx, _fsToolbarOriginY + dy);
        _cursorIdle.NotifyLocalMouseMoved();
        e.Handled = true;
    }

    private void FsToolbar_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_fsToolbarDragging) return;
        try { _fsToolbar.ReleasePointerCapture(e.Pointer); } catch { /* ignore */ }
        var wasDrag = _fsToolbarMoved;
        _fsToolbarDragging = false;
        _fsToolbarMoved = false;
        if (!wasDrag)
            ToggleFsToolbarExpanded();
        e.Handled = true;
    }

    private static void DrawSignalOn(
        Microsoft.UI.Xaml.Controls.StackPanel panel,
        ref ProjectionLatency.Signal last,
        ProjectionLatency.Signal signal)
    {
        if (last.Equals(signal) && panel.Children.Count > 0)
            return;
        last = signal;
        panel.Children.Clear();
        var color = HexBrush(signal.Tier switch
        {
            1 => "#22C55E",
            2 => "#EAB308",
            3 => "#EF4444",
            _ => "#6B7280"
        });
        var muted = HexBrush("#6B7280");
        var active = Math.Clamp(signal.Bars, 0, 4);
        double[] heights = [3, 5.5, 8, 11];
        for (var i = 0; i < 4; i++)
        {
            var on = i < active;
            panel.Children.Add(new Microsoft.UI.Xaml.Controls.Border
            {
                Width = 2.2,
                Height = heights[i],
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(0.6),
                Background = on ? color : muted,
                Opacity = on ? 1 : 0.35,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom
            });
        }
    }

    public void CloseFromSession()
    {
        _closingFromSession = true;
        DetachCapture();
        ForceShowLocalCursor();
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            // 全屏 Presenter 下直接 Close 经常关不掉，窗口会留在屏幕上。
            appWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.Overlapped);
            appWindow.Hide();
        }
        catch { /* ignore */ }
        try { _window.Close(); } catch { /* ignore */ }
    }
}
