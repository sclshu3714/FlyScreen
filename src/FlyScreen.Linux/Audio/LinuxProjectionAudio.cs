using System.Collections.Concurrent;
using System.Diagnostics;
using FlyScreen.Services;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Linux.Audio;

/// <summary>
/// Linux：空输出接走正在播放的声音并录制，本机扬声器不再出声；对端 PCM 用 paplay 播放。
/// </summary>
public sealed class LinuxProjectionAudio : IProjectionAudioEngine
{
    private readonly object _gate = new();
    private Process? _record;
    private Process? _play;
    private int _playRate;
    private int _playChannels;
    private readonly ConcurrentQueue<byte[]> _playQ = new();
    private readonly AutoResetEvent _playSignal = new(false);
    private Thread? _playThread;
    private volatile bool _playRun;
    private volatile bool _playPrimed;
    private volatile bool _needFadeIn;
    private int _playQueuedBytes;
    private const int PrefillMs = 120;
    private const int UnderrunWaitMs = 180;
    private const int WarnQueueMs = 400;
    private int _queueWarns;
    private string? _savedSink;
    private string? _moduleId;
    private Thread? _readThread;
    private Thread? _watchThread;
    private Process? _subscribe;
    private volatile bool _run;
    private volatile bool _holdSink;

    public bool TryStartCapture(Action<byte[], int, int> onPcm, out string? error)
    {
        StopCapture();
        if (!OperatingSystem.IsLinux())
        {
            error = "非 Linux";
            return false;
        }

        var load = Run("pactl", "load-module module-null-sink sink_name=flyscreen_proj sink_properties=device.description=FlyScreen");
        if (load.Code != 0 || string.IsNullOrWhiteSpace(load.Text))
        {
            error = "无法创建投影用的空音频输出（需要 PulseAudio / PipeWire）";
            return false;
        }

        _moduleId = load.Text.Trim().Split('\n', '\r')[0].Trim();
        _savedSink = Run("pactl", "get-default-sink").Text.Trim();
        Run("pactl", "set-default-sink flyscreen_proj");
        MoveInputsTo("flyscreen_proj");

        try
        {
            _record = Process.Start(new ProcessStartInfo
            {
                FileName = "parec",
                Arguments = "-d flyscreen_proj.monitor --format=s16le --rate=48000 --channels=2 --latency-msec=40",
                RedirectStandardOutput = true,
                UseShellExecute = false
            });
        }
        catch
        {
            _record = null;
        }

        if (_record == null)
        {
            StopCapture();
            error = "无法录制投影声音（缺少 parec）";
            return false;
        }

        _run = true;
        _holdSink = true;
        _readThread = new Thread(() => ReadLoop(_record, onPcm)) { IsBackground = true, Name = "FlyScreen.ProjAudio" };
        _readThread.Start();
        _watchThread = new Thread(WatchSink) { IsBackground = true, Name = "FlyScreen.ProjAudioSink" };
        _watchThread.Start();
        error = null;
        return true;
    }

    public void StopCapture()
    {
        _run = false;
        _holdSink = false;
        try { _subscribe?.Kill(entireProcessTree: true); } catch { /* ignore */ }
        try { _record?.Kill(entireProcessTree: true); } catch { /* ignore */ }
        try { _readThread?.Join(800); } catch { /* ignore */ }
        try { _watchThread?.Join(2500); } catch { /* ignore */ }
        _record = null;
        _readThread = null;
        _watchThread = null;
        _subscribe = null;
        if (!string.IsNullOrWhiteSpace(_savedSink))
        {
            Run("pactl", "set-default-sink " + _savedSink);
            MoveInputsTo(_savedSink);
        }

        if (!string.IsNullOrWhiteSpace(_moduleId))
            Run("pactl", "unload-module " + _moduleId);
        _savedSink = null;
        _moduleId = null;
    }

    public bool TryStartPlayback(out string? error)
    {
        error = OperatingSystem.IsLinux() ? null : "非 Linux";
        if (!OperatingSystem.IsLinux()) return false;
        EnsurePlayThread();
        return true;
    }

    public void SubmitPlayback(byte[] pcm, int sampleRate, int channels)
    {
        if (!OperatingSystem.IsLinux() || pcm.Length == 0 || sampleRate <= 0 || channels is < 1 or > 2)
            return;
        var align = channels * 2;
        var length = pcm.Length - (pcm.Length % align);
        if (length <= 0) return;
        byte[] packet;
        if (length == pcm.Length) packet = pcm;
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
                ClosePlay();
                _playPrimed = false;
            }

            _playRate = sampleRate;
            _playChannels = channels;
            EnsurePlayThread_NoLock();
            var queuedMs = sampleRate > 0 && channels > 0
                ? Volatile.Read(ref _playQueuedBytes) * 1000 / (sampleRate * channels * 2)
                : 0;
            if (queuedMs > WarnQueueMs && _queueWarns < 8)
            {
                _queueWarns++;
                AppLog.Warn($"播放队列 {queuedMs}ms，继续收包不丢 PCM");
            }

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
            ClosePlay();
        }
    }

    private void EnsurePlayThread()
    {
        lock (_gate) EnsurePlayThread_NoLock();
    }

    private void EnsurePlayThread_NoLock()
    {
        if (_playThread is { IsAlive: true }) return;
        _playRun = true;
        _playThread = new Thread(PlayLoop)
        {
            IsBackground = true,
            Name = "FlyScreen.ProjAudio.Play",
            Priority = ThreadPriority.AboveNormal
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
                try { _playSignal.WaitOne(40); } catch { /* ignore */ }
                continue;
            }

            if (!_playPrimed)
            {
                if (Volatile.Read(ref _playQueuedBytes) < BytesForMs(rate, channels, PrefillMs))
                {
                    try { _playSignal.WaitOne(15); } catch { /* ignore */ }
                    continue;
                }

                _playPrimed = true;
                _needFadeIn = true;
            }

            if (!_playQ.TryDequeue(out var packet))
            {
                var waited = 0;
                while (_playRun && waited < UnderrunWaitMs && !_playQ.TryDequeue(out packet))
                {
                    try { _playSignal.WaitOne(20); } catch { /* ignore */ }
                    waited += 20;
                }

                if (packet == null)
                {
                    _playPrimed = false;
                    _needFadeIn = true;
                    continue;
                }
            }

            if (_needFadeIn)
            {
                FadeInPcm16(packet, channels);
                _needFadeIn = false;
            }

            Interlocked.Add(ref _playQueuedBytes, -packet.Length);
            lock (_gate)
            {
                if (_play == null || _play.HasExited || _playRate != rate || _playChannels != channels)
                {
                    ClosePlayKeepFormat();
                    try
                    {
                        _play = Process.Start(new ProcessStartInfo
                        {
                            FileName = "paplay",
                            Arguments = $"--raw --format=s16le --rate={rate} --channels={channels} --latency-msec=80",
                            RedirectStandardInput = true,
                            UseShellExecute = false
                        });
                    }
                    catch
                    {
                        _play = null;
                    }
                }

                try
                {
                    _play?.StandardInput.BaseStream.Write(packet, 0, packet.Length);
                    _play?.StandardInput.BaseStream.Flush();
                }
                catch
                {
                    ClosePlayKeepFormat();
                    _playPrimed = false;
                }
            }
        }
    }

    private void ClearPlayQueue()
    {
        while (_playQ.TryDequeue(out _)) { }
        Volatile.Write(ref _playQueuedBytes, 0);
    }

    private static int BytesForMs(int sampleRate, int channels, int ms)
        => Math.Max(channels * 2, sampleRate * channels * 2 * Math.Max(1, ms) / 1000);

    private static void FadeInPcm16(byte[] pcm, int channels)
    {
        var align = Math.Max(1, channels) * 2;
        var frames = pcm.Length / align;
        var fade = Math.Min(frames, 240);
        for (var i = 0; i < fade; i++)
        {
            var gain = (i + 1) / (float)fade;
            for (var c = 0; c < channels; c++)
            {
                var o = i * align + c * 2;
                var sample = (short)(pcm[o] | (pcm[o + 1] << 8));
                var faded = (short)Math.Clamp((int)(sample * gain), short.MinValue, short.MaxValue);
                pcm[o] = (byte)faded;
                pcm[o + 1] = (byte)(faded >> 8);
            }
        }
    }

    private void ClosePlayKeepFormat()
    {
        var rate = _playRate;
        var ch = _playChannels;
        ClosePlay();
        _playRate = rate;
        _playChannels = ch;
    }

    private void ClosePlay()
    {
        try { _play?.StandardInput.Close(); } catch { /* ignore */ }
        try
        {
            if (_play is { HasExited: false })
                _play.Kill(entireProcessTree: true);
        }
        catch { /* ignore */ }
        _play = null;
        _playRate = 0;
        _playChannels = 0;
    }

    private void ReadLoop(Process proc, Action<byte[], int, int> onPcm)
    {
        var buf = new byte[3840];
        try
        {
            var stream = proc.StandardOutput.BaseStream;
            while (_run)
            {
                var n = stream.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                n -= n % 4;
                if (n <= 0) continue;
                var copy = new byte[n];
                Buffer.BlockCopy(buf, 0, copy, 0, n);
                try { onPcm(copy, 48000, 2); } catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>音量面板或新播放流会把输出拨回真实扬声器，投影期间持续接回空输出。</summary>
    private void WatchSink()
    {
        try
        {
            _subscribe = Process.Start(new ProcessStartInfo
            {
                FileName = "pactl",
                Arguments = "subscribe",
                RedirectStandardOutput = true,
                UseShellExecute = false
            });
        }
        catch
        {
            _subscribe = null;
        }

        ReapplySink();
        if (_subscribe == null)
        {
            while (_holdSink)
            {
                Thread.Sleep(300);
                ReapplySink();
            }

            return;
        }

        try
        {
            var stream = _subscribe.StandardOutput;
            while (_holdSink && !_subscribe.HasExited)
            {
                var line = stream.ReadLine();
                if (line == null) break;
                if (line.Contains("sink", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("server", StringComparison.OrdinalIgnoreCase))
                    ReapplySink();
            }
        }
        catch { /* ignore */ }
    }

    private void ReapplySink()
    {
        if (!_holdSink) return;
        var cur = Run("pactl", "get-default-sink").Text.Trim();
        if (!_holdSink) return;
        if (!string.Equals(cur, "flyscreen_proj", StringComparison.Ordinal))
            Run("pactl", "set-default-sink flyscreen_proj");
        if (!_holdSink) return;
        MoveInputsTo("flyscreen_proj");
    }

    private static void MoveInputsTo(string sink)
    {
        var list = Run("pactl", "list short sink-inputs").Text;
        foreach (var line in list.Split('\n'))
        {
            var parts = line.Split('\t');
            if (parts.Length < 2 || !int.TryParse(parts[0].Trim(), out var id)) continue;
            Run("pactl", $"move-sink-input {id} {sink}");
        }
    }

    private static (int Code, string Text) Run(string file, string args)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                RedirectStandardOutput = true,
                UseShellExecute = false
            });
            if (p == null) return (-1, "");
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return (p.ExitCode, text);
        }
        catch
        {
            return (-1, "");
        }
    }
}
