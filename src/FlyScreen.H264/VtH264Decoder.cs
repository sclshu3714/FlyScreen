using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FlyScreen.H264;

/// <summary>macOS VideoToolbox H.264 解码（Annex-B → BGRA32）。非 Mac 上 <see cref="IsSupported"/> 为 false。</summary>
[SupportedOSPlatform("macos")]
public sealed class VtH264Decoder : IDisposable
{
    private const string VideoToolbox = "/System/Library/Frameworks/VideoToolbox.framework/VideoToolbox";
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string CoreMedia = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const int kCVPixelFormatType_32BGRA = 0x42475241;
    private const int kCMTimeFlags_Valid = 1;

    public readonly record struct Frame(int Width, int Height, byte[] Bgra, int Stride);

    private IntPtr _session;
    private IntPtr _formatDesc;
    private DecompressionOutputCallback? _callback;
    private GCHandle _selfHandle;
    private readonly object _gate = new();
    private readonly object _outGate = new();
    private Frame? _pending;
    private byte[]? _sps;
    private byte[]? _pps;
    private bool _disposed;

    public static bool IsSupported => OperatingSystem.IsMacOS();

    public bool Ensure() => OperatingSystem.IsMacOS();

    public Frame? Decode(ReadOnlySpan<byte> annexB)
    {
        if (annexB.Length == 0 || !OperatingSystem.IsMacOS()) return null;
        lock (_gate)
        {
            try
            {
                if (!ParseAnnexB(annexB, out var newSps, out var newPps, out var avcc))
                    return null;

                var formatChanged = false;
                if (newSps is { Length: > 0 })
                {
                    formatChanged = _sps == null || !newSps.AsSpan().SequenceEqual(_sps);
                    _sps = newSps;
                }

                if (newPps is { Length: > 0 })
                {
                    formatChanged = formatChanged || _pps == null || !newPps.AsSpan().SequenceEqual(_pps);
                    _pps = newPps;
                }

                if (_sps == null || _pps == null || avcc.Length == 0)
                    return null;

                if (_session == IntPtr.Zero || formatChanged)
                {
                    if (!RebuildSession())
                        return null;
                }

                return DecodeAvcc(avcc);
            }
            catch
            {
                ResetSession();
                return null;
            }
        }
    }

    private bool RebuildSession()
    {
        ResetSession();
        if (_sps == null || _pps == null) return false;

        var pointers = new IntPtr[2];
        var sizes = new nint[2];
        var spsHandle = GCHandle.Alloc(_sps, GCHandleType.Pinned);
        var ppsHandle = GCHandle.Alloc(_pps, GCHandleType.Pinned);
        try
        {
            pointers[0] = spsHandle.AddrOfPinnedObject();
            pointers[1] = ppsHandle.AddrOfPinnedObject();
            sizes[0] = _sps.Length;
            sizes[1] = _pps.Length;
            var status = CMVideoFormatDescriptionCreateFromH264ParameterSets(
                IntPtr.Zero, 2, pointers, sizes, 4, out _formatDesc);
            if (status != 0 || _formatDesc == IntPtr.Zero)
                return false;
        }
        finally
        {
            spsHandle.Free();
            ppsHandle.Free();
        }

        _selfHandle = GCHandle.Alloc(this);
        _callback = OnDecoded;
        var cb = new VTDecompressionOutputCallbackRecord
        {
            DecompressionOutputCallback = Marshal.GetFunctionPointerForDelegate(_callback),
            DecompressionOutputRefCon = GCHandle.ToIntPtr(_selfHandle)
        };

        var pixelFormat = kCVPixelFormatType_32BGRA;
        var pixelKey = CFStringCreateWithCString(IntPtr.Zero, "PixelFormatType", 0x08000100);
        var pixelVal = CFNumberCreate(IntPtr.Zero, 3, ref pixelFormat);
        IntPtr attrs = IntPtr.Zero;
        try
        {
            if (pixelKey != IntPtr.Zero && pixelVal != IntPtr.Zero)
                attrs = CFDictionaryCreate(IntPtr.Zero, [pixelKey], [pixelVal], 1, IntPtr.Zero, IntPtr.Zero);

            var st = VTDecompressionSessionCreate(
                IntPtr.Zero, _formatDesc, IntPtr.Zero, attrs, ref cb, out _session);
            return st == 0 && _session != IntPtr.Zero;
        }
        finally
        {
            if (attrs != IntPtr.Zero) CFRelease(attrs);
            if (pixelVal != IntPtr.Zero) CFRelease(pixelVal);
            if (pixelKey != IntPtr.Zero) CFRelease(pixelKey);
        }
    }

    private Frame? DecodeAvcc(byte[] avcc)
    {
        if (_session == IntPtr.Zero) return null;

        // 拷贝到非托管块，避免 pinned GCHandle 生命周期问题
        var native = Marshal.AllocHGlobal(avcc.Length);
        var block = IntPtr.Zero;
        var sample = IntPtr.Zero;
        try
        {
            Marshal.Copy(avcc, 0, native, avcc.Length);
            var st = CMBlockBufferCreateWithMemoryBlock(
                IntPtr.Zero, native, avcc.Length,
                IntPtr.Zero, IntPtr.Zero, 0, avcc.Length, 0, out block);
            if (st != 0 || block == IntPtr.Zero)
                return null;
            // block 持有 memoryBlock 时由我们负责释放：传 kCFAllocatorNull 作为 blockAllocator
            // 简化：CMBlockBuffer 默认不释放外部块，下面 finally 里 FreeHGlobal

            var timing = new CMSampleTimingInfo
            {
                Duration = new CMTime { Value = 1, Timescale = 30, Flags = kCMTimeFlags_Valid },
                PresentationTimeStamp = new CMTime { Value = 0, Timescale = 30, Flags = kCMTimeFlags_Valid },
                DecodeTimeStamp = new CMTime { Value = 0, Timescale = 0, Flags = 0 }
            };
            var sampleSize = (nint)avcc.Length;
            st = CMSampleBufferCreateReady(
                IntPtr.Zero, block, _formatDesc, 1, 1, ref timing, 1, ref sampleSize, out sample);
            if (st != 0 || sample == IntPtr.Zero) return null;

            lock (_outGate) _pending = null;
            st = VTDecompressionSessionDecodeFrame(_session, sample, 0, IntPtr.Zero, out _);
            if (st != 0) return null;
            VTDecompressionSessionWaitForAsynchronousFrames(_session);
            lock (_outGate) return _pending;
        }
        finally
        {
            if (sample != IntPtr.Zero) CFRelease(sample);
            else if (block != IntPtr.Zero) CFRelease(block);
            Marshal.FreeHGlobal(native);
        }
    }

    private static void OnDecoded(
        IntPtr decompressionOutputRefCon,
        IntPtr sourceFrameRefCon,
        int status,
        uint infoFlags,
        IntPtr imageBuffer,
        CMTime presentationTimeStamp,
        CMTime presentationDuration)
    {
        _ = sourceFrameRefCon;
        _ = infoFlags;
        _ = presentationTimeStamp;
        _ = presentationDuration;
        if (status != 0 || imageBuffer == IntPtr.Zero || decompressionOutputRefCon == IntPtr.Zero)
            return;
        VtH264Decoder? self;
        try
        {
            self = GCHandle.FromIntPtr(decompressionOutputRefCon).Target as VtH264Decoder;
        }
        catch
        {
            return;
        }

        if (self == null) return;
        try
        {
            CVPixelBufferLockBaseAddress(imageBuffer, 0);
            try
            {
                var w = (int)CVPixelBufferGetWidth(imageBuffer);
                var h = (int)CVPixelBufferGetHeight(imageBuffer);
                var stride = (int)CVPixelBufferGetBytesPerRow(imageBuffer);
                var src = CVPixelBufferGetBaseAddress(imageBuffer);
                if (w <= 0 || h <= 0 || src == IntPtr.Zero) return;
                var bgra = new byte[stride * h];
                Marshal.Copy(src, bgra, 0, bgra.Length);
                lock (self._outGate) self._pending = new Frame(w, h, bgra, stride);
            }
            finally
            {
                CVPixelBufferUnlockBaseAddress(imageBuffer, 0);
            }
        }
        catch
        {
            /* ignore */
        }
    }

    private static bool ParseAnnexB(
        ReadOnlySpan<byte> data,
        out byte[]? sps,
        out byte[]? pps,
        out byte[] avcc)
    {
        sps = null;
        pps = null;
        using var ms = new MemoryStream();
        var i = 0;
        while (i + 3 < data.Length)
        {
            int start;
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
                start = i + 3;
            else if (i + 4 < data.Length && data[i] == 0 && data[i + 1] == 0
                     && data[i + 2] == 0 && data[i + 3] == 1)
                start = i + 4;
            else
            {
                i++;
                continue;
            }

            var next = start;
            while (next + 3 < data.Length)
            {
                if (data[next] == 0 && data[next + 1] == 0
                    && (data[next + 2] == 1
                        || (next + 4 <= data.Length && data[next + 2] == 0 && data[next + 3] == 1)))
                    break;
                next++;
            }

            if (start < next)
            {
                var nal = data[start..next];
                if (nal.Length > 0)
                {
                    var nalType = nal[0] & 0x1F;
                    if (nalType == 7) sps = nal.ToArray();
                    else if (nalType == 8) pps = nal.ToArray();
                    else
                    {
                        var len = nal.Length;
                        ms.WriteByte((byte)(len >> 24));
                        ms.WriteByte((byte)(len >> 16));
                        ms.WriteByte((byte)(len >> 8));
                        ms.WriteByte((byte)len);
                        ms.Write(nal);
                    }
                }
            }

            i = next;
        }

        avcc = ms.ToArray();
        return avcc.Length > 0 || sps != null || pps != null;
    }

    private void ResetSession()
    {
        if (_session != IntPtr.Zero)
        {
            try { VTDecompressionSessionInvalidate(_session); } catch { /* ignore */ }
            try { CFRelease(_session); } catch { /* ignore */ }
            _session = IntPtr.Zero;
        }

        if (_formatDesc != IntPtr.Zero)
        {
            try { CFRelease(_formatDesc); } catch { /* ignore */ }
            _formatDesc = IntPtr.Zero;
        }

        if (_selfHandle.IsAllocated) _selfHandle.Free();
        _callback = null;
        lock (_outGate) _pending = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate) ResetSession();
    }

    private delegate void DecompressionOutputCallback(
        IntPtr decompressionOutputRefCon, IntPtr sourceFrameRefCon, int status, uint infoFlags,
        IntPtr imageBuffer, CMTime presentationTimeStamp, CMTime presentationDuration);

    [StructLayout(LayoutKind.Sequential)]
    private struct CMTime
    {
        public long Value;
        public int Timescale;
        public int Flags;
        public long Epoch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMSampleTimingInfo
    {
        public CMTime Duration;
        public CMTime PresentationTimeStamp;
        public CMTime DecodeTimeStamp;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VTDecompressionOutputCallbackRecord
    {
        public IntPtr DecompressionOutputCallback;
        public IntPtr DecompressionOutputRefCon;
    }

    [DllImport(VideoToolbox)]
    private static extern int VTDecompressionSessionCreate(
        IntPtr allocator, IntPtr formatDescription, IntPtr decoderSpecification,
        IntPtr destinationImageBufferAttributes,
        ref VTDecompressionOutputCallbackRecord outputCallback, out IntPtr sessionOut);

    [DllImport(VideoToolbox)]
    private static extern int VTDecompressionSessionDecodeFrame(
        IntPtr session, IntPtr sampleBuffer, uint decodeFlags, IntPtr sourceFrameRefCon, out uint infoFlagsOut);

    [DllImport(VideoToolbox)]
    private static extern int VTDecompressionSessionWaitForAsynchronousFrames(IntPtr session);

    [DllImport(VideoToolbox)]
    private static extern void VTDecompressionSessionInvalidate(IntPtr session);

    [DllImport(CoreMedia)]
    private static extern int CMVideoFormatDescriptionCreateFromH264ParameterSets(
        IntPtr allocator, nint parameterSetCount, IntPtr[] parameterSetPointers,
        nint[] parameterSetSizes, int nalUnitHeaderLength, out IntPtr formatDescriptionOut);

    [DllImport(CoreMedia)]
    private static extern int CMBlockBufferCreateWithMemoryBlock(
        IntPtr structureAllocator, IntPtr memoryBlock, nint blockLength,
        IntPtr blockAllocator, IntPtr customBlockSource, nint offsetToData, nint dataLength,
        uint flags, out IntPtr blockBufferOut);

    [DllImport(CoreMedia)]
    private static extern int CMSampleBufferCreateReady(
        IntPtr allocator, IntPtr dataBuffer, IntPtr formatDescription, nint numSamples,
        nint numSampleTimingEntries, ref CMSampleTimingInfo sampleTimingArray,
        nint numSampleSizeEntries, ref nint sampleSizeArray, out IntPtr sampleBufferOut);

    [DllImport(CoreVideo)]
    private static extern int CVPixelBufferLockBaseAddress(IntPtr pixelBuffer, ulong lockFlags);

    [DllImport(CoreVideo)]
    private static extern int CVPixelBufferUnlockBaseAddress(IntPtr pixelBuffer, ulong lockFlags);

    [DllImport(CoreVideo)]
    private static extern IntPtr CVPixelBufferGetBaseAddress(IntPtr pixelBuffer);

    [DllImport(CoreVideo)]
    private static extern nuint CVPixelBufferGetBytesPerRow(IntPtr pixelBuffer);

    [DllImport(CoreVideo)]
    private static extern nuint CVPixelBufferGetWidth(IntPtr pixelBuffer);

    [DllImport(CoreVideo)]
    private static extern nuint CVPixelBufferGetHeight(IntPtr pixelBuffer);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, int encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFNumberCreate(IntPtr allocator, int theType, ref int value);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDictionaryCreate(
        IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint numValues,
        IntPtr keyCallBacks, IntPtr valueCallBacks);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}
