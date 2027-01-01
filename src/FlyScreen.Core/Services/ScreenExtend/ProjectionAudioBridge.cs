using FlyScreen.Services;
using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>投影声音：主机采集并静音，从机播放。各端提供 <see cref="IProjectionAudioEngine"/>。</summary>
public interface IProjectionAudioEngine
{
    /// <summary>采集本机正在播放的声音，并让本机扬声器不再播出。PCM 为 s16le。</summary>
    bool TryStartCapture(Action<byte[], int, int> onPcm, out string? error);

    void StopCapture();

    bool TryStartPlayback(out string? error);

    void SubmitPlayback(byte[] pcm, int sampleRate, int channels);

    void StopPlayback();
}

/// <summary>同一会话上 Host/Sink 若各挂一套桥，必须拆开采集和播放，否则手机会双开采集。</summary>
public enum ProjectionAudioBridgeMode
{
    Both,
    CaptureOnly,
    PlaybackOnly
}

/// <summary>把扩展屏会话和本机声音引擎接在一起。声音同步关闭时不采集、不播放。</summary>
public sealed class ProjectionAudioBridge : IDisposable
{
    private readonly ScreenExtendService _session;
    private readonly IProjectionAudioEngine _engine;
    private readonly ProjectionAudioBridgeMode _mode;
    private readonly ProjectionAvAligner _aligner = new();
    private readonly object _flushGate = new();
    private int _disposed;
    private int _playbackStarted;
    private int _captureStarted;
    private int _flushScheduled;

    public ProjectionAudioBridge(ScreenExtendService session, IProjectionAudioEngine engine,
        ProjectionAudioBridgeMode mode = ProjectionAudioBridgeMode.Both)
    {
        _session = session;
        _engine = engine;
        _mode = mode;
        _session.HostSessionReady += OnHostReady;
        _session.SinkSessionReady += OnSinkReady;
        _session.SessionEnded += OnSessionEnded;
        _session.FrameReceived += OnFrame;
        _session.AudioReceived += OnAudio;
        _session.AudioSyncChanged += OnAudioSyncChanged;
    }

    private bool CanCapture => _mode != ProjectionAudioBridgeMode.PlaybackOnly;
    private bool CanPlay => _mode != ProjectionAudioBridgeMode.CaptureOnly;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _session.HostSessionReady -= OnHostReady;
        _session.SinkSessionReady -= OnSinkReady;
        _session.SessionEnded -= OnSessionEnded;
        _session.FrameReceived -= OnFrame;
        _session.AudioReceived -= OnAudio;
        _session.AudioSyncChanged -= OnAudioSyncChanged;
        _aligner.Clear(null);
        StopBoth();
    }

    private void OnAudioSyncChanged()
    {
        if (_session.Role == ScreenExtendRole.Host)
        {
            if (!CanCapture) return;
            if (_session.AudioSync)
                StartHostCapture();
            else
            {
                try { _engine.StopCapture(); } catch { /* ignore */ }
                Interlocked.Exchange(ref _captureStarted, 0);
                AppLog.Info("投影声音：已停止本机采集（中途关闭同步）");
            }

            return;
        }

        if (_session.Role == ScreenExtendRole.Sink)
        {
            if (!CanPlay) return;
            var peer = _session.Peer;
            if (!string.IsNullOrEmpty(peer)
                && _session.TryGetSinkSession(peer, out var audio, out _)
                && audio)
                StartSinkPlayback();
            else
            {
                try { _engine.StopPlayback(); } catch { /* ignore */ }
                Interlocked.Exchange(ref _playbackStarted, 0);
                _aligner.Clear(peer);
                AppLog.Info("投影声音：已停止播放（中途关闭同步）");
            }
        }
    }

    private void OnHostReady() => StartHostCapture();

    private void StartHostCapture()
    {
        if (!CanCapture || _session.Role != ScreenExtendRole.Host) return;
        if (!_session.AudioSync) return;
        // 接受投影和采集就绪会各通知一次。重复开采集会把正在送出的声音掐断。
        if (Interlocked.CompareExchange(ref _captureStarted, 1, 0) != 0) return;
        try
        {
            if (!_engine.TryStartCapture((pcm, rate, ch) => _session.PostAudio(pcm, rate, ch), out var error))
            {
                Interlocked.Exchange(ref _captureStarted, 0);
                AppLog.Warn("投影声音采集未启动" + (string.IsNullOrEmpty(error) ? "" : "：" + error));
            }
            else
                AppLog.Info("投影声音：开始把本机声音发往对端");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _captureStarted, 0);
            AppLog.Warn("投影声音采集失败：" + ex.Message);
        }
    }

    private void OnSinkReady(string peer)
    {
        if (!CanPlay) return;
        if (!_session.TryGetSinkSession(peer, out var audio, out _) || !audio) return;
        StartSinkPlayback();
    }

    private void StartSinkPlayback()
    {
        if (!CanPlay || _session.Role != ScreenExtendRole.Sink) return;
        if (Interlocked.Exchange(ref _playbackStarted, 1) == 1) return;
        try
        {
            if (!_engine.TryStartPlayback(out var error))
            {
                AppLog.Warn("投影声音播放未启动" + (string.IsNullOrEmpty(error) ? "" : "：" + error));
                Interlocked.Exchange(ref _playbackStarted, 0);
            }
            else
                AppLog.Info("投影声音：正在播放对端传来的声音");
        }
        catch (Exception ex)
        {
            AppLog.Warn("投影声音播放失败：" + ex.Message);
            Interlocked.Exchange(ref _playbackStarted, 0);
        }
    }

    private void OnFrame(ReadOnlyMemory<byte> _, int __, int ___, long capturedUnixMs, string peer,
        ScreenExtendVideoCodec ____)
    {
        if (!CanPlay || capturedUnixMs <= 0) return;
        _aligner.NoteVideo(peer, capturedUnixMs);
        FlushReady(peer);
    }

    private void OnAudio(byte[] pcm, int sampleRate, int channels, string peer, long capturedUnixMs)
    {
        if (!CanPlay) return;
        // 多 Tab：各路声音按自己的画面时间对齐；只把当前激活从机送进播放器。
        if (!_session.TryGetSinkSession(peer, out var audio, out _) || !audio) return;
        _aligner.Enqueue(peer, pcm, sampleRate, channels, capturedUnixMs, Environment.TickCount64);
        FlushReady(peer);
        if (_aligner.HasPending)
            ScheduleFlush();
    }

    private void FlushReady(string peer)
    {
        // 画面回调和声音回调会并发 TakeReady；必须连同 Submit 一起串行，否则后包先入播放队列。
        lock (_flushGate)
        {
            if (!string.Equals(peer, _session.Peer, StringComparison.OrdinalIgnoreCase))
            {
                _ = _aligner.TakeReady(peer, Environment.TickCount64);
                return;
            }

            foreach (var packet in _aligner.TakeReady(peer, Environment.TickCount64))
            {
                try { _engine.SubmitPlayback(packet.Pcm, packet.SampleRate, packet.Channels); }
                catch { /* ignore */ }
            }
        }
    }

    private void ScheduleFlush()
    {
        if (Interlocked.CompareExchange(ref _flushScheduled, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (Volatile.Read(ref _disposed) == 0 && _aligner.HasPending)
                {
                    await Task.Delay(20).ConfigureAwait(false);
                    var peer = _session.Peer;
                    lock (_flushGate)
                    {
                        foreach (var (readyPeer, packet) in _aligner.TakeReadyAll(Environment.TickCount64))
                        {
                            if (!string.Equals(readyPeer, peer, StringComparison.OrdinalIgnoreCase))
                                continue;
                            try { _engine.SubmitPlayback(packet.Pcm, packet.SampleRate, packet.Channels); }
                            catch { /* ignore */ }
                        }
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _flushScheduled, 0);
                if (Volatile.Read(ref _disposed) == 0 && _aligner.HasPending)
                    ScheduleFlush();
            }
        });
    }

    private void OnSessionEnded(string? peer)
    {
        _aligner.Clear(peer);
        if (peer == null)
        {
            StopBoth();
            return;
        }

        // 停掉某一从机：若无剩余从机再停播放
        if (_session.Role != ScreenExtendRole.Sink)
        {
            try { _engine.StopPlayback(); } catch { /* ignore */ }
            Interlocked.Exchange(ref _playbackStarted, 0);
        }

        if (_session.Role != ScreenExtendRole.Host)
        {
            try { _engine.StopCapture(); } catch { /* ignore */ }
            Interlocked.Exchange(ref _captureStarted, 0);
        }
    }

    private void StopBoth()
    {
        try { _engine.StopCapture(); } catch { /* ignore */ }
        try { _engine.StopPlayback(); } catch { /* ignore */ }
        Interlocked.Exchange(ref _playbackStarted, 0);
        Interlocked.Exchange(ref _captureStarted, 0);
    }
}
