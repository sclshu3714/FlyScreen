using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FlyScreen.H264;
using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.DesktopUi;

/// <summary>Desktop：从机全屏收流（须在网络启动前挂好，避免 Accept 后无窗口）。</summary>
public sealed class ScreenExtendDesktopController : IDisposable
{
    private readonly ScreenExtendService _service;
    private ScreenExtendSinkWindow? _sink;
    private bool _disposed;
    private readonly ConcurrentDictionary<string, LatestFrameSlot> _framesByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PlatformH264Decoder> _h264ByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    private int _decodePosted;
    private int _decodeFailLogged;
    private int _presentLogged;

    public ScreenExtendDesktopController(ScreenExtendService service)
    {
        _service = service;
        _service.ShouldAcceptOffer = (_, _) => true;
        _service.GetSinkVideoCodecs = () =>
        {
            var flags = ScreenExtendVideoCodecFlags.Jpeg;
            if (PlatformH264Decoder.IsSupported)
                flags |= ScreenExtendVideoCodecFlags.H264;
            return flags;
        };
        _service.GetSinkDisplaySize = ReadPrimarySize;
        _service.SinkSessionReady += OnSinkReady;
        _service.SessionEnded += OnSessionEnded;
        _service.FrameReceived += OnFrame;
    }

    public Func<IReadOnlyList<string>>? ListAddablePeers { get; set; }
    public Func<string, Task>? StartExtraProjection { get; set; }

    /// <summary>投影回控剪贴板读写（由 Desktop 宿主注入 AvaloniaClipboardApplySink）。</summary>
    public Services.AvaloniaClipboardApplySink? ClipboardApply { get; set; }

    private static (int Width, int Height) ReadPrimarySize()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desk)
            {
                var win = desk.MainWindow;
                var screen = win?.Screens?.Primary ?? win?.Screens?.All.FirstOrDefault();
                if (screen != null)
                {
                    var b = screen.Bounds;
                    var w = Math.Max(1, b.Width);
                    var h = Math.Max(1, b.Height);
                    return (w, h);
                }
            }
        }
        catch { /* ignore */ }

        return (1920, 1080);
    }

    private void EnsureSinkWindow()
    {
        _sink ??= new ScreenExtendSinkWindow(
            peer => _ = _service.StopSessionAsync(peer, "sink-close"),
            () => _ = _service.StopAsync("sink-close"),
            () => ListAddablePeers?.Invoke() ?? [],
            remote => StartExtraProjection?.Invoke(remote) ?? Task.CompletedTask);
        WireSinkClipboard();
    }

    private void WireSinkClipboard()
    {
        if (_sink == null) return;
        var clip = ClipboardApply;
        if (clip == null) return;
        _sink.CaptureClipboardAsync = () => clip.TryCaptureInlineAsync();
        _sink.ApplyClipboard = d => clip.ApplyInline(d);
    }

    private void OnSinkReady(string peer)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                EnsureSinkWindow();
                _sink!.AddOrActivateTab(peer, _service);
                _sink.ShowFullscreen();
            }
            catch { /* ignore */ }
        });
    }

    private void OnFrame(ReadOnlyMemory<byte> body, int w, int h, long capturedUnixMs, string peer,
        ScreenExtendVideoCodec codec)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        if (codec is not (ScreenExtendVideoCodec.Jpeg or ScreenExtendVideoCodec.H264)) return;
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
                    while (!_disposed && slot.TryTake(out var body, out _, out _, out var capturedAt, out _,
                               out _, out var codec))
                    {
                        progressed = true;
                        Bitmap? src = null;
                        if (codec == ScreenExtendVideoCodec.H264)
                        {
                            var dec = _h264ByPeer.GetOrAdd(peerKey, _ => new PlatformH264Decoder());
                            var frame = dec.Decode(body);
                            if (frame != null)
                                src = ScreenExtendSinkWindow.CreateBgraBitmap(
                                    frame.Value.Bgra, frame.Value.Width, frame.Value.Height, frame.Value.Stride);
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

                        // 解码常慢于收帧间隔。若要求代数仍是最新才显示，高帧率下会一直丢帧，播放器停在等待画面。
                        var shown = src;
                        var capturedUnixMs = capturedAt;
                        var peer = peerKey;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_disposed || _service.Role != ScreenExtendRole.Sink)
                            {
                                shown.Dispose();
                                return;
                            }

                            try
                            {
                                EnsureSinkWindow();
                                _sink!.EnsureTab(peer, _service);
                                if (!_sink.IsVisible && _sink.WindowState != Avalonia.Controls.WindowState.Minimized)
                                    _sink.ShowFullscreen();
                                _sink.Present(peer, shown, capturedUnixMs);
                                if (Interlocked.Exchange(ref _presentLogged, 1) == 0)
                                    AppLog.Info($"投影已呈现首帧 {peer} {shown.PixelSize.Width}x{shown.PixelSize.Height}");
                            }
                            catch
                            {
                                shown.Dispose();
                            }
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
        if (!string.IsNullOrWhiteSpace(peer)
            && _framesByPeer.TryRemove(peer.Trim(), out var removed))
            removed.Clear();
        if (!string.IsNullOrWhiteSpace(peer)
            && _h264ByPeer.TryRemove(peer.Trim(), out var dec))
            dec.Dispose();
        if (string.IsNullOrWhiteSpace(peer))
        {
            foreach (var s in _framesByPeer.Values) s.Clear();
            _framesByPeer.Clear();
            foreach (var d in _h264ByPeer.Values) d.Dispose();
            _h264ByPeer.Clear();
        }

        Dispatcher.UIThread.Post(() =>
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
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.SinkSessionReady -= OnSinkReady;
        _service.SessionEnded -= OnSessionEnded;
        _service.FrameReceived -= OnFrame;
        try
        {
            if (_service.IsActive)
                _service.StopAsync("app-exit").GetAwaiter().GetResult();
        }
        catch { /* ignore */ }
        try { _sink?.CloseFromSession(); } catch { /* ignore */ }
        _sink = null;
        foreach (var d in _h264ByPeer.Values) d.Dispose();
        _h264ByPeer.Clear();
    }
}
