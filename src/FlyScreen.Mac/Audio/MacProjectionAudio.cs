using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using FlyScreen.Services;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Mac.Audio;

/// <summary>macOS：采集本机正在播放的声音并在采集期间静音；播放对端传来的 PCM。</summary>
public sealed class MacProjectionAudio : IProjectionAudioEngine
{
    private readonly object _gate = new();
    private IntPtr _queue;
    private int _rate;
    private int _channels;
    private readonly AudioQueueOutputCallback _done = OnBufferDone;
    private MacSystemAudioTap? _capture;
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

    public bool TryStartCapture(Action<byte[], int, int> onPcm, out string? error)
    {
        StopCapture();
        if (!OperatingSystem.IsMacOS())
        {
            error = "非 macOS";
            return false;
        }

        var tap = new MacSystemAudioTap();
        if (!tap.TryStart(onPcm, out error))
        {
            tap.Dispose();
            return false;
        }

        _capture = tap;
        return true;
    }

    public void StopCapture()
    {
        var tap = _capture;
        _capture = null;
        tap?.Dispose();
    }

    public bool TryStartPlayback(out string? error)
    {
        error = OperatingSystem.IsMacOS() ? null : "非 macOS";
        if (!OperatingSystem.IsMacOS()) return false;
        EnsurePlayThread();
        return true;
    }

    public void SubmitPlayback(byte[] pcm, int sampleRate, int channels)
    {
        if (!OperatingSystem.IsMacOS() || pcm.Length == 0 || sampleRate <= 0 || channels is < 1 or > 2)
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
            if (_rate != 0 && (_rate != sampleRate || _channels != channels))
            {
                ClearPlayQueue();
                CloseQueue();
                _playPrimed = false;
            }

            _rate = sampleRate;
            _channels = channels;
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
            CloseQueue();
            _rate = 0;
            _channels = 0;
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
                rate = _rate;
                channels = _channels;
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
                if (_queue == IntPtr.Zero || _rate != rate || _channels != channels)
                {
                    CloseQueue();
                    if (!OpenQueue(rate, channels))
                    {
                        _playPrimed = false;
                        continue;
                    }
                }

                EnqueueWave(packet);
            }
        }
    }

    private void EnqueueWave(byte[] pcm)
    {
        if (_queue == IntPtr.Zero) return;
        if (AudioQueueAllocateBuffer(_queue, (uint)pcm.Length, out var buffer) != 0 || buffer == IntPtr.Zero)
            return;
        var hdr = Marshal.PtrToStructure<AudioQueueBuffer>(buffer);
        if (hdr.mAudioData == IntPtr.Zero)
        {
            AudioQueueFreeBuffer(_queue, buffer);
            return;
        }

        Marshal.Copy(pcm, 0, hdr.mAudioData, pcm.Length);
        hdr.mAudioDataByteSize = (uint)pcm.Length;
        Marshal.StructureToPtr(hdr, buffer, false);
        if (AudioQueueEnqueueBuffer(_queue, buffer, 0, IntPtr.Zero) != 0)
            AudioQueueFreeBuffer(_queue, buffer);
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

    private bool OpenQueue(int sampleRate, int channels)
    {
        var fmt = new AudioStreamBasicDescription
        {
            SampleRate = sampleRate,
            FormatID = 0x6C70636D,
            FormatFlags = 12,
            BytesPerPacket = (uint)(channels * 2),
            FramesPerPacket = 1,
            BytesPerFrame = (uint)(channels * 2),
            ChannelsPerFrame = (uint)channels,
            BitsPerChannel = 16
        };
        if (AudioQueueNewOutput(ref fmt, _done, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out _queue) != 0
            || _queue == IntPtr.Zero)
        {
            _queue = IntPtr.Zero;
            return false;
        }

        _rate = sampleRate;
        _channels = channels;
        AudioQueueStart(_queue, IntPtr.Zero);
        return true;
    }

    private void CloseQueue()
    {
        if (_queue == IntPtr.Zero) return;
        AudioQueueStop(_queue, true);
        AudioQueueDispose(_queue, true);
        _queue = IntPtr.Zero;
        _rate = 0;
        _channels = 0;
    }

    private static void OnBufferDone(IntPtr user, IntPtr queue, IntPtr buffer)
    {
        try { AudioQueueFreeBuffer(queue, buffer); } catch { /* ignore */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioStreamBasicDescription
    {
        public double SampleRate;
        public uint FormatID;
        public uint FormatFlags;
        public uint BytesPerPacket;
        public uint FramesPerPacket;
        public uint BytesPerFrame;
        public uint ChannelsPerFrame;
        public uint BitsPerChannel;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioQueueBuffer
    {
        public uint mAudioDataBytesCapacity;
        public IntPtr mAudioData;
        public uint mAudioDataByteSize;
        public IntPtr mUserData;
        public uint mPacketDescriptionCapacity;
        public IntPtr mPacketDescriptions;
        public uint mPacketDescriptionCount;
    }

    private delegate void AudioQueueOutputCallback(IntPtr userData, IntPtr queue, IntPtr buffer);

    private const string AudioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueNewOutput(
        ref AudioStreamBasicDescription format,
        AudioQueueOutputCallback callback,
        IntPtr userData,
        IntPtr runLoop,
        IntPtr runLoopMode,
        uint flags,
        out IntPtr queue);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueAllocateBuffer(IntPtr queue, uint size, out IntPtr buffer);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueEnqueueBuffer(IntPtr queue, IntPtr buffer, uint descCount, IntPtr descs);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueFreeBuffer(IntPtr queue, IntPtr buffer);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueStart(IntPtr queue, IntPtr startTime);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueStop(IntPtr queue, [MarshalAs(UnmanagedType.I1)] bool immediate);

    [DllImport(AudioToolbox)]
    private static extern int AudioQueueDispose(IntPtr queue, [MarshalAs(UnmanagedType.I1)] bool immediate);
}
