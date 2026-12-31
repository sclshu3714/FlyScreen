#if ANDROID
using System.Collections.Concurrent;
using Android.Content;
using Android.Database;
using Android.Media;
using Android.OS;
using Android.Provider;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>Android 10+：录制正在播放的声音并压低本机媒体音量；收到对端 PCM 时用 AudioTrack 播放。</summary>
public sealed class AndroidProjectionAudio : IProjectionAudioEngine
{
    /// <summary>起播前目标水位，吸收 Wi‑Fi/Bulk 抖动。</summary>
    private const int PrefillMs = 120;
    /// <summary>队列过深时丢最旧，约对齐 Win waveOut 池深度。</summary>
    private const int MaxQueueMs = 360;
    /// <summary>AudioTrack 硬件缓冲（偏稳定，非低延迟）。</summary>
    private const int TrackBufferMs = 300;

    private static AndroidProjectionAudio? _current;
    private readonly object _gate = new();
    private readonly ConcurrentQueue<byte[]> _playQ = new();
    private readonly AutoResetEvent _playSignal = new(false);
    private AudioRecord? _record;
    private AudioTrack? _track;
    private Thread? _thread;
    private Thread? _playThread;
    private volatile bool _run;
    private volatile bool _playRun;
    private volatile bool _playPrimed;
    private int _savedMusic = -1;
    private int _playRate;
    private int _playChannels;
    private int _trackRate;
    private int _trackChannels;
    private int _playQueuedBytes;
    private int _applyingDuck;
    private int _readTick;
    private volatile bool _holdDuck;
    private MusicVolumeObserver? _volumeObserver;
    private VolumeChangedReceiver? _volumeRx;

    public static void StopAny() => _current?.StopCapture();

    public bool TryStartCapture(Action<byte[], int, int> onPcm, out string? error)
    {
        StopCapture();
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            error = "需要 Android 10 或更高版本才能同步声音";
            return false;
        }

        var projection = FlyScreenMediaProjectionService.Instance?.Projection;
        if (projection == null)
        {
            error = "屏幕采集尚未就绪";
            return false;
        }

        try
        {
            var config = new AudioPlaybackCaptureConfiguration.Builder(projection)
                .AddMatchingUsage(AudioUsageKind.Media)!
                .AddMatchingUsage(AudioUsageKind.Game)!
                .AddMatchingUsage(AudioUsageKind.Unknown)!
                .Build();
            var format = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(48000)!
                .SetChannelMask(ChannelOut.Stereo)!
                .Build();
            if (config == null || format == null)
            {
                error = "无法创建音频采集配置";
                return false;
            }

            var min = AudioRecord.GetMinBufferSize(48000, ChannelIn.Stereo, Encoding.Pcm16bit);
            _record = new AudioRecord.Builder()
                .SetAudioPlaybackCaptureConfig(config)!
                .SetAudioFormat(format)!
                .SetBufferSizeInBytes(Math.Max(min, 8192))!
                .Build();
            if (_record == null || _record.State != State.Initialized)
            {
                error = "无法开始录制播放中的声音";
                try { _record?.Release(); } catch { /* ignore */ }
                _record = null;
                return false;
            }

            DuckMusic();
            _record.StartRecording();
            _run = true;
            _current = this;
            var rec = _record;
            _thread = new Thread(() => ReadLoop(rec, onPcm)) { IsBackground = true, Name = "FlyScreen.ProjAudio" };
            _thread.Start();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            StopCapture();
            return false;
        }
    }

    public void StopCapture()
    {
        _run = false;
        _holdDuck = false;
        try { _record?.Stop(); } catch { /* ignore */ }
        try { _thread?.Join(800); } catch { /* ignore */ }
        try { _record?.Release(); } catch { /* ignore */ }
        _record = null;
        _thread = null;
        RestoreMusic();
        if (ReferenceEquals(_current, this)) _current = null;
    }

    public bool TryStartPlayback(out string? error)
    {
        error = null;
        EnsurePlayThread();
        return true;
    }

    /// <summary>
    /// 仅入队，禁止在 Bulk 收包线程上阻塞写 AudioTrack（否则音视频一起卡、underrun 出杂音）。
    /// </summary>
    public void SubmitPlayback(byte[] pcm, int sampleRate, int channels)
    {
        if (pcm.Length == 0 || sampleRate <= 0 || channels is < 1 or > 2) return;
        var align = channels * 2;
        var length = pcm.Length - (pcm.Length % align);
        if (length <= 0) return;

        byte[] packet;
        if (length == pcm.Length)
            packet = pcm;
        else
        {
            packet = new byte[length];
            Buffer.BlockCopy(pcm, 0, packet, 0, length);
        }

        lock (_gate)
        {
            if (_playRate != 0 && (_playRate != sampleRate || _playChannels != channels))
            {
                ClearPlayQueue();
                CloseTrackUnlocked();
                _playPrimed = false;
            }

            _playRate = sampleRate;
            _playChannels = channels;
            EnsurePlayThreadUnlocked();

            var maxBytes = BytesForMs(sampleRate, channels, MaxQueueMs);
            while (Volatile.Read(ref _playQueuedBytes) > maxBytes && _playQ.TryDequeue(out var drop))
                Interlocked.Add(ref _playQueuedBytes, -drop.Length);

            _playQ.Enqueue(packet);
            Interlocked.Add(ref _playQueuedBytes, packet.Length);
        }

        try { _playSignal.Set(); } catch { /* ignore */ }
    }

    public void StopPlayback()
    {
        _playRun = false;
        _playPrimed = false;
        try { _playSignal.Set(); } catch { /* ignore */ }
        try { _playThread?.Join(800); } catch { /* ignore */ }
        _playThread = null;
        lock (_gate)
        {
            ClearPlayQueue();
            CloseTrackUnlocked();
            _playRate = 0;
            _playChannels = 0;
        }
    }

    private void EnsurePlayThread()
    {
        lock (_gate) EnsurePlayThreadUnlocked();
    }

    private void EnsurePlayThreadUnlocked()
    {
        if (_playThread is { IsAlive: true }) return;
        _playRun = true;
        _playThread = new Thread(PlayLoop)
        {
            IsBackground = true,
            Name = "FlyScreen.ProjAudio.Play",
            Priority = System.Threading.ThreadPriority.AboveNormal
        };
        _playThread.Start();
    }

    private void PlayLoop()
    {
        while (_playRun)
        {
            int rate;
            int channels;
            lock (_gate)
            {
                rate = _playRate;
                channels = _playChannels;
            }

            if (rate <= 0 || channels <= 0)
            {
                try { _playSignal.WaitOne(50); } catch { /* ignore */ }
                continue;
            }

            if (!EnsureTrack())
            {
                try { _playSignal.WaitOne(50); } catch { /* ignore */ }
                continue;
            }

            var prefill = BytesForMs(rate, channels, PrefillMs);
            if (!_playPrimed)
            {
                if (Volatile.Read(ref _playQueuedBytes) < prefill)
                {
                    try { _playSignal.WaitOne(20); } catch { /* ignore */ }
                    continue;
                }

                _playPrimed = true;
            }

            if (!_playQ.TryDequeue(out var packet))
            {
                // underrun：重新蓄水，避免硬撕裂爆音
                _playPrimed = false;
                try { _playSignal.WaitOne(20); } catch { /* ignore */ }
                continue;
            }

            Interlocked.Add(ref _playQueuedBytes, -packet.Length);

            AudioTrack? track;
            lock (_gate) track = _track;
            if (track == null)
            {
                _playPrimed = false;
                continue;
            }

            try
            {
                var written = 0;
                while (written < packet.Length && _playRun)
                {
                    var n = track.Write(packet, written, packet.Length - written);
                    if (n < 0) break;
                    if (n == 0)
                    {
                        Thread.Sleep(2);
                        continue;
                    }

                    written += n;
                }
            }
            catch
            {
                lock (_gate) CloseTrackUnlocked();
                _playPrimed = false;
            }
        }
    }

    private bool EnsureTrack()
    {
        lock (_gate)
        {
            var sampleRate = _playRate;
            var channels = _playChannels;
            if (sampleRate <= 0 || channels <= 0) return false;
            if (_track != null && _trackRate == sampleRate && _trackChannels == channels)
                return true;

            CloseTrackUnlocked();
            var mask = channels == 1 ? ChannelOut.Mono : ChannelOut.Stereo;
            var min = AudioTrack.GetMinBufferSize(sampleRate, mask, Encoding.Pcm16bit);
            if (min <= 0) return false;
            var want = BytesForMs(sampleRate, channels, TrackBufferMs);
            var attrs = new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build();
            var format = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(sampleRate)!
                .SetChannelMask(mask)!
                .Build();
            if (attrs == null || format == null)
                return false;

            try
            {
                _track = new AudioTrack.Builder()
                    .SetAudioAttributes(attrs)!
                    .SetAudioFormat(format)!
                    .SetBufferSizeInBytes(Math.Max(min, want))!
                    .SetTransferMode(AudioTrackMode.Stream)!
                    .Build();
                if (_track == null || _track.State != AudioTrackState.Initialized)
                {
                    CloseTrackUnlocked();
                    return false;
                }

                _track.Play();
                _trackRate = sampleRate;
                _trackChannels = channels;
                return true;
            }
            catch
            {
                CloseTrackUnlocked();
                return false;
            }
        }
    }

    private void ClearPlayQueue()
    {
        while (_playQ.TryDequeue(out _)) { }
        Volatile.Write(ref _playQueuedBytes, 0);
    }

    private void CloseTrackUnlocked()
    {
        try { _track?.Stop(); } catch { /* ignore */ }
        try { _track?.Release(); } catch { /* ignore */ }
        _track = null;
        _trackRate = 0;
        _trackChannels = 0;
    }

    private static int BytesForMs(int sampleRate, int channels, int ms)
        => Math.Max(channels * 2, sampleRate * channels * 2 * Math.Max(1, ms) / 1000);

    private void ReadLoop(AudioRecord record, Action<byte[], int, int> onPcm)
    {
        var buf = new byte[3840];
        while (_run)
        {
            int n;
            try { n = record.Read(buf, 0, buf.Length); }
            catch { break; }
            if (n <= 0) { Thread.Sleep(10); continue; }
            n -= n % 4; // 48kHz stereo s16le，半帧会让对端按错位采样出电流声
            if (n <= 0) continue;
            if ((++_readTick & 7) == 0) KeepMusicSilent();
            var copy = new byte[n];
            Buffer.BlockCopy(buf, 0, copy, 0, n);
            try { onPcm(copy, 48000, 2); } catch { /* ignore */ }
        }
    }

    private void DuckMusic()
    {
        _holdDuck = true;
        WatchVolume();
        ForceMusicZero(remember: true);
    }

    private void RestoreMusic()
    {
        _holdDuck = false;
        UnwatchVolume();
        for (var i = 0; i < 40 && Volatile.Read(ref _applyingDuck) != 0; i++)
            Thread.Sleep(5);
        if (_savedMusic < 0) return;
        var saved = _savedMusic;
        _savedMusic = -1;
        try
        {
            Audio()?.SetStreamVolume(global::Android.Media.Stream.Music, saved, VolumeNotificationFlags.RemoveSoundAndVibrate);
        }
        catch { /* ignore */ }
    }

    /// <summary>音量键会把媒体音量从 0 抬回去，投影期间立刻压回 0，本机不再出声。</summary>
    private void KeepMusicSilent()
    {
        if (!_holdDuck) return;
        ForceMusicZero(remember: false);
    }

    private void ForceMusicZero(bool remember)
    {
        if (!_holdDuck) return;
        if (Interlocked.Exchange(ref _applyingDuck, 1) == 1) return;
        try
        {
            if (!_holdDuck) return;
            var am = Audio();
            if (am == null) return;
            var cur = am.GetStreamVolume(global::Android.Media.Stream.Music);
            if (remember && cur > 0) _savedMusic = cur;
            if (!_holdDuck || cur == 0) return;
            am.SetStreamVolume(global::Android.Media.Stream.Music, 0, VolumeNotificationFlags.RemoveSoundAndVibrate);
        }
        catch { /* ignore */ }
        finally
        {
            Interlocked.Exchange(ref _applyingDuck, 0);
        }
    }

    private void WatchVolume()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            var resolver = ctx?.ContentResolver;
            if (ctx == null || resolver == null) return;
            try
            {
                _volumeObserver = new MusicVolumeObserver(this, new Handler(Looper.MainLooper!));
                resolver.RegisterContentObserver(Settings.System.ContentUri!, true, _volumeObserver);
            }
            catch
            {
                _volumeObserver = null;
            }

            try
            {
                _volumeRx = new VolumeChangedReceiver(this);
                var filter = new IntentFilter("android.media.VOLUME_CHANGED_ACTION");
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    ctx.RegisterReceiver(_volumeRx, filter, ReceiverFlags.NotExported);
                else
                    ctx.RegisterReceiver(_volumeRx, filter);
            }
            catch
            {
                _volumeRx = null;
            }
        }
        catch
        {
            UnwatchVolume();
        }
    }

    private void UnwatchVolume()
    {
        var ctx = global::Android.App.Application.Context;
        try
        {
            if (_volumeObserver != null)
                ctx?.ContentResolver?.UnregisterContentObserver(_volumeObserver);
        }
        catch { /* ignore */ }
        _volumeObserver = null;
        try
        {
            if (_volumeRx != null) ctx?.UnregisterReceiver(_volumeRx);
        }
        catch { /* ignore */ }
        _volumeRx = null;
    }

    private static AudioManager? Audio()
        => (AudioManager?)global::Android.App.Application.Context
            .GetSystemService(global::Android.Content.Context.AudioService);

    private sealed class MusicVolumeObserver : ContentObserver
    {
        private readonly AndroidProjectionAudio _owner;
        public MusicVolumeObserver(AndroidProjectionAudio owner, Handler handler) : base(handler) => _owner = owner;
        public override void OnChange(bool selfChange) => _owner.KeepMusicSilent();
        public override void OnChange(bool selfChange, global::Android.Net.Uri? uri) => _owner.KeepMusicSilent();
    }

    private sealed class VolumeChangedReceiver : BroadcastReceiver
    {
        private readonly AndroidProjectionAudio _owner;
        public VolumeChangedReceiver(AndroidProjectionAudio owner) => _owner = owner;
        public override void OnReceive(Context? context, Intent? intent) => _owner.KeepMusicSilent();
    }
}
#endif
