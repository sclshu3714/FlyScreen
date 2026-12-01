using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FlyScreen.H264;

/// <summary>macOS VideoToolbox H.264 编码（BGRA → Annex-B）。非 Mac 上 <see cref="IsSupported"/> 为 false。</summary>
[SupportedOSPlatform("macos")]
public sealed class VtH264Encoder : IDisposable
{
    private const string VideoToolbox = "/System/Library/Frameworks/VideoToolbox.framework/VideoToolbox";
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string CoreMedia = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const uint kCMVideoCodecType_H264 = 0x61766331; // 'avc1'
    private const int kCVPixelFormatType_32BGRA = 0x42475241; // 'BGRA'
    private const int kCMTimeFlags_Valid = 1;

    private IntPtr _session;
    private CompressionOutputCallback? _callback;
    private GCHandle _selfHandle;
    private readonly object _gate = new();
    private readonly object _outGate = new();
    private byte[]? _pendingAnnexB;
    private byte[]? _sps;
    private byte[]? _pps;
    private int _width;
    private int _height;
    private int _fps = 30;
    private int _bitrate;
    private long _frameIndex;
    private bool _disposed;

    public int Width => _width;
    public int Height => _height;
    public bool IsOpen
    {
        get { lock (_gate) return _session != IntPtr.Zero; }
    }

    private static readonly Lazy<bool> Supported = new(() =>
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            using var enc = new VtH264Encoder();
            return enc.TryOpen(64, 64, 15, 400_000);
        }
        catch
        {
            return false;
        }
    });

    public static bool IsSupported => Supported.Value;

    public bool TryOpen(int width, int height, int fps, int bitrate)
    {
        lock (_gate)
        {
            CloseNoLock();
            width &= ~1;
            height &= ~1;
            if (width < 16 || height < 16 || fps <= 0 || bitrate <= 0)
                return false;
            if (!OperatingSystem.IsMacOS())
                return false;

            try
            {
                _selfHandle = GCHandle.Alloc(this);
                _callback = OnCompressed;
                var cbPtr = Marshal.GetFunctionPointerForDelegate(_callback);
                var status = VTCompressionSessionCreate(
                    IntPtr.Zero, width, height, kCMVideoCodecType_H264,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    cbPtr, GCHandle.ToIntPtr(_selfHandle), out var session);
                if (status != 0 || session == IntPtr.Zero)
                {
                    FreeSelfHandle();
                    return false;
                }

                _session = session;
                SetInt32Prop(session, "AverageBitRate", bitrate);
                SetInt32Prop(session, "ExpectedFrameRate", fps);
                SetInt32Prop(session, "MaxKeyFrameInterval", Math.Max(fps * 2, 30));
                VTCompressionSessionPrepareToEncodeFrames(session);

                _width = width;
                _height = height;
                _fps = fps;
                _bitrate = bitrate;
                _frameIndex = 0;
                return true;
            }
            catch
            {
                CloseNoLock();
                return false;
            }
        }
    }

    public void TryRetargetBitrate(int bitrate)
    {
        lock (_gate)
        {
            if (_session == IntPtr.Zero) return;
            try
            {
                SetInt32Prop(_session, "AverageBitRate", Math.Max(200_000, bitrate));
                _bitrate = bitrate;
            }
            catch { /* ignore */ }
        }
    }

    public void ForceKeyFrame()
    {
        /* 下一帧通过 frameProperties 强制 IDR；此处仅占位，EncodeBgra 首帧已带参数集 */
    }

    public byte[]? EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        lock (_gate)
        {
            if (_session == IntPtr.Zero || width != _width || height != _height)
                return null;
            if (!OperatingSystem.IsMacOS()) return null;

            IntPtr pixelBuffer = IntPtr.Zero;
            try
            {
                var status = CVPixelBufferCreate(
                    IntPtr.Zero, width, height, kCVPixelFormatType_32BGRA,
                    IntPtr.Zero, out pixelBuffer);
                if (status != 0 || pixelBuffer == IntPtr.Zero)
                    return null;

                CVPixelBufferLockBaseAddress(pixelBuffer, 0);
                try
                {
                    var dst = CVPixelBufferGetBaseAddress(pixelBuffer);
                    var dstStride = (int)CVPixelBufferGetBytesPerRow(pixelBuffer);
                    var row = Math.Min(width * 4, Math.Min(stride, dstStride));
                    for (var y = 0; y < height; y++)
                    {
                        var srcSlice = bgra.Slice(y * stride, row);
                        Marshal.Copy(srcSlice.ToArray(), 0, dst + y * dstStride, row);
                    }
                }
                finally
                {
                    CVPixelBufferUnlockBaseAddress(pixelBuffer, 0);
                }

                lock (_outGate) _pendingAnnexB = null;

                var pts = new CMTime
                {
                    Value = _frameIndex++,
                    Timescale = _fps,
                    Flags = kCMTimeFlags_Valid,
                    Epoch = 0
                };
                var dur = new CMTime
                {
                    Value = 1,
                    Timescale = _fps,
                    Flags = kCMTimeFlags_Valid,
                    Epoch = 0
                };

                status = VTCompressionSessionEncodeFrame(
                    _session, pixelBuffer, pts, dur, IntPtr.Zero, IntPtr.Zero, out _);
                if (status != 0) return null;

                // 同步会话：回调应已在 EncodeFrame 内完成
                VTCompressionSessionCompleteFrames(_session, new CMTime
                {
                    Value = 0, Timescale = 0, Flags = 0, Epoch = 0
                });

                lock (_outGate) return _pendingAnnexB;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (pixelBuffer != IntPtr.Zero)
                    CFRelease(pixelBuffer);
            }
        }
    }

    private static void OnCompressed(
        IntPtr outputCallbackRefCon,
        IntPtr sourceFrameRefCon,
        int status,
        uint infoFlags,
        IntPtr sampleBuffer)
    {
        if (status != 0 || sampleBuffer == IntPtr.Zero) return;
        if (outputCallbackRefCon == IntPtr.Zero) return;
        VtH264Encoder? self = null;
        try
        {
            var handle = GCHandle.FromIntPtr(outputCallbackRefCon);
            self = handle.Target as VtH264Encoder;
        }
        catch { return; }

        if (self == null) return;
        try
        {
            var annexB = SampleBufferToAnnexB(sampleBuffer, ref self._sps, ref self._pps);
            if (annexB == null || annexB.Length == 0) return;
            lock (self._outGate) self._pendingAnnexB = annexB;
        }
        catch { /* ignore */ }
    }

    private static byte[]? SampleBufferToAnnexB(IntPtr sampleBuffer, ref byte[]? sps, ref byte[]? pps)
    {
        var format = CMSampleBufferGetFormatDescription(sampleBuffer);
        if (format != IntPtr.Zero)
        {
            TryReadParameterSet(format, 0, ref sps);
            TryReadParameterSet(format, 1, ref pps);
        }

        var dataBuffer = CMSampleBufferGetDataBuffer(sampleBuffer);
        if (dataBuffer == IntPtr.Zero) return null;
        var total = (int)CMBlockBufferGetDataLength(dataBuffer);
        if (total <= 0) return null;
        var avcc = new byte[total];
        var status = CMBlockBufferCopyDataBytes(dataBuffer, 0, total, avcc);
        if (status != 0) return null;

        using var ms = new MemoryStream(total + 64);
        if (sps is { Length: > 0 })
        {
            WriteStartCode(ms);
            ms.Write(sps);
        }

        if (pps is { Length: > 0 })
        {
            WriteStartCode(ms);
            ms.Write(pps);
        }

        var offset = 0;
        while (offset + 4 <= avcc.Length)
        {
            var nalLen = (avcc[offset] << 24) | (avcc[offset + 1] << 16)
                         | (avcc[offset + 2] << 8) | avcc[offset + 3];
            offset += 4;
            if (nalLen <= 0 || offset + nalLen > avcc.Length) break;
            WriteStartCode(ms);
            ms.Write(avcc, offset, nalLen);
            offset += nalLen;
        }

        return ms.Length > 0 ? ms.ToArray() : null;
    }

    private static void TryReadParameterSet(IntPtr format, int index, ref byte[]? dest)
    {
        try
        {
            var status = CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                format, index, out var ptr, out var size, out _, out _);
            if (status != 0 || ptr == IntPtr.Zero || size <= 0) return;
            var buf = new byte[size];
            Marshal.Copy(ptr, buf, 0, (int)size);
            dest = buf;
        }
        catch { /* ignore */ }
    }

    private static void WriteStartCode(Stream ms)
    {
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.WriteByte(1);
    }

    private static void SetInt32Prop(IntPtr session, string key, int value)
    {
        var keyRef = CFStringCreateWithCString(IntPtr.Zero, key, 0x08000100);
        var num = CFNumberCreate(IntPtr.Zero, 3 /*kCFNumberSInt32Type*/, ref value);
        try
        {
            if (keyRef != IntPtr.Zero && num != IntPtr.Zero)
                VTSessionSetProperty(session, keyRef, num);
        }
        finally
        {
            if (num != IntPtr.Zero) CFRelease(num);
            if (keyRef != IntPtr.Zero) CFRelease(keyRef);
        }
    }

    private void FreeSelfHandle()
    {
        if (_selfHandle.IsAllocated) _selfHandle.Free();
    }

    private void CloseNoLock()
    {
        if (_session != IntPtr.Zero)
        {
            try { VTCompressionSessionInvalidate(_session); } catch { /* ignore */ }
            try { CFRelease(_session); } catch { /* ignore */ }
            _session = IntPtr.Zero;
        }

        FreeSelfHandle();
        _callback = null;
        _width = _height = _fps = _bitrate = 0;
        _sps = _pps = null;
        lock (_outGate) _pendingAnnexB = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate) CloseNoLock();
    }

    private delegate void CompressionOutputCallback(
        IntPtr outputCallbackRefCon, IntPtr sourceFrameRefCon, int status, uint infoFlags, IntPtr sampleBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct CMTime
    {
        public long Value;
        public int Timescale;
        public int Flags;
        public long Epoch;
    }

    [DllImport(VideoToolbox)]
    private static extern int VTCompressionSessionCreate(
        IntPtr allocator, int width, int height, uint codecType,
        IntPtr encoderSpecification, IntPtr imageBufferAttributes, IntPtr compressedDataAllocator,
        IntPtr outputCallback, IntPtr outputCallbackRefCon, out IntPtr compressionSessionOut);

    [DllImport(VideoToolbox)]
    private static extern int VTCompressionSessionPrepareToEncodeFrames(IntPtr session);

    [DllImport(VideoToolbox)]
    private static extern int VTCompressionSessionEncodeFrame(
        IntPtr session, IntPtr imageBuffer, CMTime presentationTimeStamp, CMTime duration,
        IntPtr frameProperties, IntPtr sourceFrameRefcon, out uint infoFlagsOut);

    [DllImport(VideoToolbox)]
    private static extern int VTCompressionSessionCompleteFrames(IntPtr session, CMTime completeUntilPresentationTimeStamp);

    [DllImport(VideoToolbox)]
    private static extern void VTCompressionSessionInvalidate(IntPtr session);

    [DllImport(VideoToolbox)]
    private static extern int VTSessionSetProperty(IntPtr session, IntPtr key, IntPtr value);

    [DllImport(CoreVideo)]
    private static extern int CVPixelBufferCreate(
        IntPtr allocator, nint width, nint height, int pixelFormatType,
        IntPtr pixelBufferAttributes, out IntPtr pixelBufferOut);

    [DllImport(CoreVideo)]
    private static extern int CVPixelBufferLockBaseAddress(IntPtr pixelBuffer, ulong lockFlags);

    [DllImport(CoreVideo)]
    private static extern int CVPixelBufferUnlockBaseAddress(IntPtr pixelBuffer, ulong lockFlags);

    [DllImport(CoreVideo)]
    private static extern IntPtr CVPixelBufferGetBaseAddress(IntPtr pixelBuffer);

    [DllImport(CoreVideo)]
    private static extern nuint CVPixelBufferGetBytesPerRow(IntPtr pixelBuffer);

    [DllImport(CoreMedia)]
    private static extern IntPtr CMSampleBufferGetFormatDescription(IntPtr sbuf);

    [DllImport(CoreMedia)]
    private static extern IntPtr CMSampleBufferGetDataBuffer(IntPtr sbuf);

    [DllImport(CoreMedia)]
    private static extern nint CMBlockBufferGetDataLength(IntPtr buffer);

    [DllImport(CoreMedia)]
    private static extern int CMBlockBufferCopyDataBytes(IntPtr buffer, nint offsetToData, nint dataLength, byte[] destination);

    [DllImport(CoreMedia)]
    private static extern int CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
        IntPtr videoDesc, nint parameterSetIndex, out IntPtr parameterSetPointerOut,
        out nint parameterSetSizeOut, out int parameterSetCountOut, out int nalUnitHeaderLengthOut);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, int encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFNumberCreate(IntPtr allocator, int theType, ref int value);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}
