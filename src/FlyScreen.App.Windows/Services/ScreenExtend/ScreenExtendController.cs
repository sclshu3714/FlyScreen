using System.Collections.Concurrent;
using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.ScreenExtend;
using FlyScreen.Services;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Input;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Win32Clipboard;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>Win 主机推流 + 从机全屏窗绑定。</summary>
public sealed class ScreenExtendController : IDisposable
{
    private readonly ScreenExtendService _service;
    private readonly Dispatcher _dispatcher;
    private VirtualDisplaySession? _vdd;
    private CancellationTokenSource? _captureCts;
    private Task? _captureTask;
    private ScreenExtendSinkWindow? _sinkWindow;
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
    private long _hostReadyTick;
    private readonly SemaphoreSlim _hostReadyGate = new(1, 1);
    /// <summary>投影回控注入到本机仍 Down 的按键。</summary>
    private readonly RemoteKeyboardState _reverseInjectedKeys = new();

    public ScreenExtendController(ScreenExtendService service, Dispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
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

    public ScreenExtendService Service => _service;
    public DisplayProjectionMode Mode => _mode;
    public ProjectionDisplayChoice DisplayChoice => _display;

    public Func<IReadOnlyList<string>>? ListAddablePeers { get; set; }
    public Func<string, Task>? StartExtraProjection { get; set; }

    public void SetProjectionMode(DisplayProjectionMode mode) => _mode = mode;

    /// <summary>本会话是否管理自建虚拟屏（停止时才收拢拓扑）。</summary>
    private bool ManagesVirtualDisplay => _vdd?.UsedVirtualDriver == true;

    public void SetDisplayChoice(ProjectionDisplayChoice? choice)
    {
        var next = choice?.Clone() ?? new ProjectionDisplayChoice();
        if (_display.CropBlackBars != next.CropBlackBars)
            _blackBorderCrop.Reset();
        _display = next;
    }

    /// <summary>
    /// 准备采集目标：已有监视器只绑定；仅 <c>virtual-new</c> 才创建虚拟屏。
    /// <paramref name="layoutSide"/>：新建虚拟屏时相对本机布局方位。
    /// </summary>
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

    public async Task ReleaseHostDisplayAsync()
    {
        _wantDisplay = false;
        await FinalizeAfterSessionEndedAsync(releaseHostDisplay: true).ConfigureAwait(false);
    }

    private void OnHostReady()
    {
        _hostSessionActive = true;
        _hostReadyTick = Environment.TickCount64;
        _ = OnHostReadyAsync();
    }

    private async Task OnHostReadyAsync()
    {
        await _hostReadyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            // 仅自建虚拟屏时按所选分辨率/布局方位摆放；只改该虚拟屏，不碰物理副屏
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
                    // 去黑边当前走 JPEG 裁切路径（H.264 裸帧裁切后续再接）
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
            // 会话刚开始时丢掉从机全屏合成的左上角回控，避免光标闪到采集屏角落
            if (input.Kind == ScreenExtendInputPayload.KindMove
                && _hostReadyTick != 0
                && Environment.TickCount64 - _hostReadyTick < 500
                && input.Nx <= 0.03 && input.Ny <= 0.03)
                return;

            var rect = target.Value;
            var nx = input.Nx;
            var ny = input.Ny;
            // 去黑边后从机看到的是裁切内容；回控需映射回采集全屏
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
                    InputInjector.MoveAbsoluteDesktopPixels(px, py);
                    break;
                case ScreenExtendInputPayload.KindButton:
                    InputInjector.MoveAbsoluteDesktopPixels(px, py);
                    InputInjector.MouseButton(new MouseButtonPayload
                    {
                        Button = input.Button,
                        Down = input.Down
                    });
                    break;
                case ScreenExtendInputPayload.KindWheel:
                    InputInjector.MoveAbsoluteDesktopPixels(px, py);
                    InputInjector.MouseWheel(new MouseWheelPayload
                    {
                        Delta = input.Delta,
                        Horizontal = input.Horizontal
                    });
                    break;
                case ScreenExtendInputPayload.KindKey:
                    if (!string.IsNullOrEmpty(input.Text))
                        InputInjector.InsertText(input.Text);
                    else
                    {
                        _reverseInjectedKeys.Observe(input.VirtualKey, input.Down, input.Extended);
                        InputInjector.Key(new KeyEventPayload
                        {
                            VirtualKey = input.VirtualKey,
                            Down = input.Down,
                            Extended = input.Extended
                        });
                        // 回控复制/剪切后，把主机剪贴板同步到播放器（非穿边宣告）
                        if (!input.Down
                            && (input.VirtualKey is 0x43 or 0x58) // C / X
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
        // 仅主机处理「从机→主机」粘贴前置推送；从机侧由播放器窗口订阅
        if (!fromSink) return;
        if (_service.Role != ScreenExtendRole.Host || !_service.RemoteControl) return;
        try
        {
            _ = _dispatcher.BeginInvoke(() =>
            {
                try { ClipboardBridge.ApplyInlineSuppressing(data); }
                catch { /* ignore */ }
            });
        }
        catch { /* ignore */ }
    }

    private async Task EchoHostClipboardToSinkAsync()
    {
        try
        {
            await Task.Delay(80).ConfigureAwait(false);
            ClipboardInlineData? inline = null;
            await _dispatcher.InvokeAsync(() =>
            {
                try { inline = ClipboardBridge.TryCaptureInline(); }
                catch { inline = null; }
            });
            if (inline == null || inline.IsEmpty) return;
            await _service.SendProjectionClipboardAsync(inline, fromSink: false).ConfigureAwait(false);
        }
        catch
        {
            /* ignore */
        }
    }

    private void OnHostRemoteControlChanged()
    {
        // 回控关闭后 sink 可能发不出 KeyUp：主机本地抬起残留修饰键
        if (_service.Role != ScreenExtendRole.Host) return;
        if (_service.RemoteControl) return;
        FlushReverseInjectedKeys();
    }

    private void FlushReverseInjectedKeys()
    {
        _reverseInjectedKeys.Flush((vk, down, ext) =>
        {
            InputInjector.Key(new KeyEventPayload
            {
                VirtualKey = vk,
                Down = down,
                Extended = ext
            });
        });
    }

    private void EnsureSinkWindow()
    {
        _sinkWindow ??= new ScreenExtendSinkWindow(
            peer => _ = _service.StopSessionAsync(peer, "sink-close"),
            () => _ = _service.StopAsync("sink-close"),
            () => ListAddablePeers?.Invoke() ?? [],
            remote => StartExtraProjection?.Invoke(remote) ?? Task.CompletedTask);
    }

    private void OnSinkReady(string peer)
    {
        _dispatcher.BeginInvoke(() =>
        {
            EnsureSinkWindow();
            _sinkWindow!.AddOrActivateTab(peer, _service);
            _sinkWindow.ShowFullscreen();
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
        Task.Run(DecodeLoop);
    }

    private bool AnyFramePending()
    {
        foreach (var slot in _framesByPeer.Values)
        {
            if (slot.HasPending) return true;
        }

        return false;
    }

    private void DecodeLoop()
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
                        ScreenExtendSinkWindow.DecodedFrame? src = null;
                        if (codec == ScreenExtendVideoCodec.H264)
                        {
                            var dec = _h264ByPeer.GetOrAdd(peerKey, _ => new MfH264Decoder());
                            var frame = dec.Decode(body, fw, fh);
                            if (frame != null)
                                src = new ScreenExtendSinkWindow.DecodedFrame(
                                    frame.Value.Width, frame.Value.Height, frame.Value.Bgra, frame.Value.Stride);
                        }
                        else
                        {
                            src = ScreenExtendSinkWindow.DecodeJpeg(body);
                        }

                        if (src == null)
                        {
                            if (Interlocked.Exchange(ref _decodeFailLogged, 1) == 0)
                                AppLog.Warn($"投影解码失败 {peerKey} {codec} {body.Length}B");
                            continue;
                        }
                        // 解码常慢于收帧间隔。若要求代数仍是最新才显示，高帧率下会一直丢帧，播放器停在「等待投影画面」。
                        var shown = src.Value;
                        var capturedUnixMs = capturedAt;
                        var peer = peerKey;
                        _dispatcher.BeginInvoke(() =>
                        {
                            if (_disposed || _service.Role != ScreenExtendRole.Sink)
                                return;
                            try
                            {
                                EnsureSinkWindow();
                                // 收帧只 Ensure，禁止强制切 Tab（否则多路会互相抢激活导致闪烁/无法切换）
                                _sinkWindow!.EnsureTab(peer, _service);
                                if (!_sinkWindow.IsVisible)
                                    _sinkWindow.ShowFullscreen();
                                _sinkWindow.Present(peer, shown, capturedUnixMs);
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

    private void OnSessionEnded(string? peer)
    {
        _dispatcher.BeginInvoke(ProjectionHostCursor.EndSessionOnHookThread);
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

        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(peer))
                    _sinkWindow?.RemoveTab(peer);

                if (_sinkWindow != null && !_sinkWindow.HasTabs)
                {
                    _sinkWindow.CloseFromSession();
                    _sinkWindow = null;
                }
            }
            catch { /* ignore */ }
        });
    }

    private readonly SemaphoreSlim _finalizeGate = new(1, 1);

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

        // 必须等 Finalize（/internal + 清脏标记）完成再让进程退出，否则托盘退出会残留扩展拓扑
        try
        {
            FinalizeAfterSessionEndedAsync(releaseHost).GetAwaiter().GetResult();
        }
        catch { /* ignore */ }

        _dispatcher.BeginInvoke(() =>
        {
            try { _sinkWindow?.CloseFromSession(); } catch { /* ignore */ }
            _sinkWindow = null;
        });
    }
}
