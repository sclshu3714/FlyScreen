using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice;
using Vortice.MediaFoundation;

namespace FlyScreen.ScreenExtend;

/// <summary>Media Foundation H.264 同步编码器（低延迟）。输入 NV12，输出 Annex-B。</summary>
public sealed class MfH264Encoder : IDisposable
{
    private static readonly Guid H264 = VideoFormatGuids.FromFourCC(new FourCC("H264"));
    private static readonly Guid MfLowLatency = new("FE23765D-0580-4A7B-BCC1-9B163D2BCEC6");
    private static readonly Guid CodecApiLowLatency = new("9C27891A-ED7A-40e1-88E8-B22727A024EE");
    private static readonly Guid CodecApiGopSize = new("95F31B26-95A4-41aa-930E-99ED0C1D5792");
    private static int _mfStarted;

    private readonly object _gate = new();
    private IMFTransform? _encoder;
    private int _width;
    private int _height;
    private int _fps;
    private int _bitrate;
    private long _frameIndex;
    private bool _disposed;

    public int Width => _width;
    public int Height => _height;
    public int Bitrate => _bitrate;
    public bool IsOpen => _encoder != null;

    public static void EnsureMf()
    {
        if (Interlocked.Exchange(ref _mfStarted, 1) == 0)
            MediaFactory.MFStartup(true);
    }

    public bool TryOpen(int width, int height, int fps, int bitrate)
    {
        lock (_gate)
            return TryOpenCore(width, height, fps, bitrate);
    }

    private bool TryOpenCore(int width, int height, int fps, int bitrate)
    {
        CloseCore();
        EnsureMf();
        width &= ~1;
        height &= ~1;
        if (width < 16 || height < 16 || fps <= 0 || bitrate <= 0)
            return false;

        try
        {
            MediaFactory.MFTEnumEx(
                TransformCategoryGuids.VideoEncoder,
                0x0000005F,
                new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 },
                new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = H264 },
                out var ptr, out var count);

            IMFTransform? chosen = null;
            try
            {
                // 优先同步软件编码器（可设低延迟）；硬件多为异步，另案再接。
                for (uint i = 0; i < count; i++)
                {
                    var p = Marshal.ReadIntPtr(ptr, (int)(i * (uint)IntPtr.Size));
                    using var act = new IMFActivate(p);
                    string name;
                    try { name = act.GetString(TransformAttributeKeys.MftFriendlyNameAttribute); }
                    catch { name = ""; }
                    if (!string.Equals(name, "H264 Encoder MFT", StringComparison.Ordinal))
                        continue;
                    act.ActivateObject(out chosen).CheckError();
                    break;
                }

                if (chosen == null && count > 0)
                {
                    // 回退：尝试最后一个（通常是软件）
                    var p = Marshal.ReadIntPtr(ptr, (int)((count - 1) * (uint)IntPtr.Size));
                    using var act = new IMFActivate(p);
                    act.ActivateObject(out chosen).CheckError();
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(ptr);
            }

            if (chosen == null)
                return false;

            try
            {
                var attrs = chosen.Attributes;
                try { attrs.Set(MfLowLatency, 1u); } catch { /* ignore */ }
                try { attrs.Set(CodecApiLowLatency, 1u); } catch { /* ignore */ }
                try { attrs.Set(CodecApiGopSize, (uint)Math.Clamp(fps, 1, 60)); } catch { /* ignore */ }
            }
            catch { /* ignore */ }

            using (var outType = MediaFactory.MFCreateMediaType())
            {
                outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                outType.Set(MediaTypeAttributeKeys.Subtype, H264);
                outType.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrate);
                outType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
                MediaFactory.MFSetAttributeSize(outType, MediaTypeAttributeKeys.FrameSize, (uint)width, (uint)height);
                MediaFactory.MFSetAttributeRatio(outType, MediaTypeAttributeKeys.FrameRate, (uint)fps, 1);
                outType.Set(MediaTypeAttributeKeys.Mpeg2Profile, 66u); // Baseline
                chosen.SetOutputType(0, outType, 0);
            }

            try
            {
                var attrs = chosen.Attributes;
                try { attrs.Set(CodecApiLowLatency, 1u); } catch { /* ignore */ }
                try { attrs.Set(CodecApiGopSize, (uint)Math.Clamp(fps, 1, 60)); } catch { /* ignore */ }
            }
            catch { /* ignore */ }

            using (var inType = MediaFactory.MFCreateMediaType())
            {
                inType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                inType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
                inType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
                MediaFactory.MFSetAttributeSize(inType, MediaTypeAttributeKeys.FrameSize, (uint)width, (uint)height);
                MediaFactory.MFSetAttributeRatio(inType, MediaTypeAttributeKeys.FrameRate, (uint)fps, 1);
                chosen.SetInputType(0, inType, 0);
            }

            chosen.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, UIntPtr.Zero);
            chosen.ProcessMessage(TMessageType.MessageNotifyStartOfStream, UIntPtr.Zero);

            _encoder = chosen;
            _width = width;
            _height = height;
            _fps = fps;
            _bitrate = bitrate;
            _frameIndex = 0;
            return true;
        }
        catch
        {
            CloseCore();
            return false;
        }
    }

    /// <summary>编码一帧 NV12，返回 Annex-B（可能含多 NAL）。无输出时返回 null。</summary>
    public byte[]? Encode(ReadOnlySpan<byte> nv12)
    {
        lock (_gate)
        {
            if (_disposed || _encoder == null) return null;
            var need = _width * _height * 3 / 2;
            if (nv12.Length < need) return null;
            return EncodeCore(nv12, need);
        }
    }

    private byte[]? EncodeCore(ReadOnlySpan<byte> nv12, int need)
    {
        try
        {
            using var sample = MediaFactory.MFCreateSample();
            using var buffer = MediaFactory.MFCreateMemoryBuffer(need);
            buffer.Lock(out var data, out _, out _);
            Marshal.Copy(nv12.ToArray(), 0, data, need);
            buffer.Unlock();
            buffer.CurrentLength = need;
            sample.AddBuffer(buffer);
            sample.SampleTime = _frameIndex * 10_000_000L / Math.Max(1, _fps);
            sample.SampleDuration = 10_000_000L / Math.Max(1, _fps);
            _frameIndex++;
            _encoder.ProcessInput(0, sample, 0);

            byte[]? packed = null;
            for (;;)
            {
                var outInfo = _encoder.GetOutputStreamInfo(0);
                IMFSample? outSample = null;
                if ((outInfo.Flags & (int)OutputStreamInfoFlags.OutputStreamProvidesSamples) == 0)
                {
                    outSample = MediaFactory.MFCreateSample();
                    var ob = MediaFactory.MFCreateMemoryBuffer(Math.Max(256 * 1024, outInfo.Size));
                    outSample.AddBuffer(ob);
                    ob.Dispose();
                }

                var odb = new OutputDataBuffer { StreamID = 0, Sample = outSample! };
                var hr = _encoder.ProcessOutput(ProcessOutputFlags.None, 1, ref odb, out _);
                if (hr.Code == unchecked((int)0xC00D6D72)) // NEED_MORE_INPUT
                {
                    outSample?.Dispose();
                    break;
                }

                if (hr.Code == unchecked((int)0xC00D6D68)) // STREAM_CHANGE
                {
                    using var nt = _encoder.GetOutputAvailableType(0, 0);
                    _encoder.SetOutputType(0, nt, 0);
                    outSample?.Dispose();
                    continue;
                }

                if (hr.Failure)
                {
                    outSample?.Dispose();
                    break;
                }

                using var produced = odb.Sample ?? outSample;
                if (produced == null) continue;
                using var contig = produced.ConvertToContiguousBuffer();
                contig.Lock(out var pdata, out _, out var len);
                try
                {
                    if (len <= 0) continue;
                    var chunk = new byte[len];
                    Marshal.Copy(pdata, chunk, 0, len);
                    if (packed == null)
                        packed = chunk;
                    else
                    {
                        var merged = new byte[packed.Length + chunk.Length];
                        Buffer.BlockCopy(packed, 0, merged, 0, packed.Length);
                        Buffer.BlockCopy(chunk, 0, merged, packed.Length, chunk.Length);
                        packed = merged;
                    }
                }
                finally
                {
                    contig.Unlock();
                }
            }

            return packed is { Length: > 0 } ? packed : null;
        }
        catch
        {
            try { CloseCore(); } catch { /* ignore */ }
            return null;
        }
    }

    /// <summary>按目标码率重开（分辨率/帧率不变）。</summary>
    public bool TryRetargetBitrate(int bitrate)
    {
        lock (_gate)
        {
            if (_encoder == null || bitrate <= 0 || bitrate == _bitrate) return _encoder != null;
            return TryOpenCore(_width, _height, _fps, bitrate);
        }
    }

    public void Close()
    {
        lock (_gate) CloseCore();
    }

    private void CloseCore()
    {
        try
        {
            _encoder?.ProcessMessage(TMessageType.MessageNotifyEndOfStream, UIntPtr.Zero);
            _encoder?.ProcessMessage(TMessageType.MessageNotifyEndStreaming, UIntPtr.Zero);
        }
        catch { /* ignore */ }

        try { _encoder?.Dispose(); } catch { /* ignore */ }
        _encoder = null;
        _frameIndex = 0;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            CloseCore();
        }
    }
}
