#if ANDROID
using System.Collections.Concurrent;
using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// Android 投影从机：Accept Offer → 全屏页收 JPEG / H.264（MediaCodec）；可选声音由 ProjectionAudioBridge 播放。
/// </summary>
public sealed class AndroidScreenExtendSinkController : IDisposable
{
    private readonly ScreenExtendService _service;
    private readonly ProjectionAudioBridge _audio;
    private readonly ConcurrentDictionary<string, LatestFrameSlot> _framesByPeer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AndroidProjectionSinkPage> _pages =
        new(StringComparer.OrdinalIgnoreCase);
    private int _decodePosted;
    private bool _disposed;

    public AndroidScreenExtendSinkController(ScreenExtendService service)
    {
        _service = service;
        _audio = new ProjectionAudioBridge(service, new AndroidProjectionAudio(),
            ProjectionAudioBridgeMode.PlaybackOnly);
        _service.ShouldAcceptOffer = (_, _) => true;
        // 暂仅 JPEG：MediaCodec YUV 色度/stride 易花屏；OpenH264 会崩。稳画优先。
        _service.GetSinkVideoCodecs = () => ScreenExtendVideoCodecFlags.Jpeg;
        _service.GetSinkDisplayInfo = ReadPhoneDisplay;
        _service.SinkSessionReady += OnSinkReady;
        _service.SessionEnded += OnSessionEnded;
        _service.FrameReceived += OnFrame;
    }

    private static (int Width, int Height, int ScalePercent) ReadPhoneDisplay()
    {
        try
        {
            var activity = MainActivity.Current
                           ?? Microsoft.Maui.ApplicationModel.Platform.CurrentActivity as MainActivity;
            var metrics = activity?.Resources?.DisplayMetrics;
            if (metrics != null)
            {
                var w = Math.Max(1, metrics.WidthPixels);
                var h = Math.Max(1, metrics.HeightPixels);
                var scale = (int)Math.Round(metrics.Density * 100);
                return (w, h, Math.Clamp(scale, 100, 400));
            }
        }
        catch { /* ignore */ }

        return (1080, 1920, 100);
    }

    private void OnSinkReady(string peer)
    {
        if (_disposed || string.IsNullOrWhiteSpace(peer)) return;
        peer = peer.Trim();
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                if (_pages.ContainsKey(peer)) return;
                var page = new AndroidProjectionSinkPage(_service, peer);
                if (!_pages.TryAdd(peer, page))
                {
                    try { await page.CloseAsync().ConfigureAwait(true); } catch { /* ignore */ }
                    return;
                }

                var nav = Application.Current?.Windows.FirstOrDefault()?.Page?.Navigation
                          ?? Shell.Current?.Navigation;
                if (nav == null)
                {
                    AppLog.Warn("手机投影 Sink：无 Navigation，无法打开全屏页");
                    _pages.TryRemove(peer, out _);
                    return;
                }

                await nav.PushModalAsync(page, animated: true).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"手机投影 Sink 开页失败：{ex.Message}");
                _pages.TryRemove(peer, out _);
            }
        });
    }

    private void OnSessionEnded(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer))
        {
            foreach (var key in _pages.Keys.ToArray())
                ClosePage(key);
            return;
        }

        ClosePage(peer.Trim());
    }

    private void ClosePage(string peer)
    {
        if (!_pages.TryRemove(peer, out var page)) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { await page.CloseAsync().ConfigureAwait(true); }
            catch { /* ignore */ }
        });
    }

    private void OnFrame(ReadOnlyMemory<byte> body, int w, int h, long capturedUnixMs, string peer,
        ScreenExtendVideoCodec codec)
    {
        if (_disposed || string.IsNullOrWhiteSpace(peer)) return;
        // 仅收 JPEG，丢弃 H.264（避免错误色度花屏）
        if (codec != ScreenExtendVideoCodec.Jpeg) return;
        var slot = _framesByPeer.GetOrAdd(peer.Trim(), _ => new LatestFrameSlot());
        if (!slot.Offer(body, w, h, capturedUnixMs, peer.Trim(), codec)) return;
        KickDecode();
    }

    private void KickDecode()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _decodePosted, 1, 0) != 0) return;
        _ = Task.Run(DecodeLoop);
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
                    while (!_disposed && slot.TryTake(out var body, out var w, out var h, out _, out _, out _,
                               out _))
                    {
                        progressed = true;
                        if (!_pages.TryGetValue(kv.Key, out var page)) continue;
                        var copy = body.ToArray();
                        // 交给页面内部合并到主线程，避免堆积 BeginInvoke
                        page.PresentJpeg(copy, w, h);
                    }
                }

                if (!progressed) break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _decodePosted, 0);
            if (!_disposed && _framesByPeer.Values.Any(s => s.HasPending))
                KickDecode();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.SinkSessionReady -= OnSinkReady;
        _service.SessionEnded -= OnSessionEnded;
        _service.FrameReceived -= OnFrame;
        _audio.Dispose();
        foreach (var key in _pages.Keys.ToArray())
            ClosePage(key);
    }
}
#endif
