using FlyScreen.Services;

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

/// <summary>把扩展屏会话和本机声音引擎接在一起。声音同步关闭时不采集、不播放。</summary>
public sealed class ProjectionAudioBridge : IDisposable
{
    private readonly ScreenExtendService _session;
    private readonly IProjectionAudioEngine _engine;
    private int _disposed;
    private int _playbackStarted;

    public ProjectionAudioBridge(ScreenExtendService session, IProjectionAudioEngine engine)
    {
        _session = session;
        _engine = engine;
        _session.HostSessionReady += OnHostReady;
        _session.SinkSessionReady += OnSinkReady;
        _session.SessionEnded += OnSessionEnded;
        _session.AudioReceived += OnAudio;
        _session.AudioSyncChanged += OnAudioSyncChanged;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _session.HostSessionReady -= OnHostReady;
        _session.SinkSessionReady -= OnSinkReady;
        _session.SessionEnded -= OnSessionEnded;
        _session.AudioReceived -= OnAudio;
        _session.AudioSyncChanged -= OnAudioSyncChanged;
        StopBoth();
    }

    private void OnAudioSyncChanged()
    {
        if (_session.Role == ScreenExtendRole.Host)
        {
            if (_session.AudioSync)
                StartHostCapture();
            else
            {
                try { _engine.StopCapture(); } catch { /* ignore */ }
                AppLog.Info("投影声音：已停止本机采集（中途关闭同步）");
            }

            return;
        }

        if (_session.Role == ScreenExtendRole.Sink)
        {
            var peer = _session.Peer;
            if (!string.IsNullOrEmpty(peer)
                && _session.TryGetSinkSession(peer, out var audio, out _)
                && audio)
                StartSinkPlayback();
            else
            {
                try { _engine.StopPlayback(); } catch { /* ignore */ }
                Interlocked.Exchange(ref _playbackStarted, 0);
                AppLog.Info("投影声音：已停止播放（中途关闭同步）");
            }
        }
    }

    private void OnHostReady() => StartHostCapture();

    private void StartHostCapture()
    {
        if (!_session.AudioSync) return;
        try
        {
            // 先停再开，避免中途重入双采集
            try { _engine.StopCapture(); } catch { /* ignore */ }
            if (!_engine.TryStartCapture((pcm, rate, ch) => _session.PostAudio(pcm, rate, ch), out var error))
                AppLog.Warn("投影声音采集未启动" + (string.IsNullOrEmpty(error) ? "" : "：" + error));
            else
                AppLog.Info("投影声音：开始把本机声音发往对端");
        }
        catch (Exception ex)
        {
            AppLog.Warn("投影声音采集失败：" + ex.Message);
        }
    }

    private void OnSinkReady(string peer)
    {
        if (!_session.TryGetSinkSession(peer, out var audio, out _) || !audio) return;
        StartSinkPlayback();
    }

    private void StartSinkPlayback()
    {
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

    private void OnAudio(byte[] pcm, int sampleRate, int channels, string peer)
    {
        // 多 Tab：只播当前激活从机
        if (!string.Equals(peer, _session.Peer, StringComparison.OrdinalIgnoreCase)) return;
        if (!_session.TryGetSinkSession(peer, out var audio, out _) || !audio) return;
        try { _engine.SubmitPlayback(pcm, sampleRate, channels); }
        catch { /* ignore */ }
    }

    private void OnSessionEnded(string? peer)
    {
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
        }
    }

    private void StopBoth()
    {
        try { _engine.StopCapture(); } catch { /* ignore */ }
        try { _engine.StopPlayback(); } catch { /* ignore */ }
        Interlocked.Exchange(ref _playbackStarted, 0);
    }
}
