using System.Runtime.InteropServices;
using FlyScreen.Mac.Native;
using FlyScreen.Mac.Permissions;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Mac.ScreenExtend;

/// <summary>
/// Mac 投影抓屏。当前：CoreGraphics <c>CGDisplayCreateImage</c>（对标 Win GDI SoftJPEG）。
/// ScreenCaptureKit（对标 DXGI）需 ObjC block/SCStream 原生桥，见 <see cref="MacScreenCaptureKit"/>。
/// </summary>
internal static class MacScreenCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);
    public readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride);

    public static Frame? Capture(uint displayId, int jpegQuality, int maxEdge, bool drawCursor)
    {
        if (!AccessibilityPermission.IsMacOS || displayId == 0) return null;

        // SCKit 就绪时优先（持续流式采集）；否则回落 CG 单帧
        var sck = MacScreenCaptureKit.TryCapture(displayId, jpegQuality, maxEdge, drawCursor);
        if (sck != null) return sck;

        IntPtr image = IntPtr.Zero;
        IntPtr rendered = IntPtr.Zero;
        try
        {
            image = MacDisplayNative.CGDisplayCreateImage(displayId);
            if (image == IntPtr.Zero) return null;

            var srcW = (int)MacDisplayNative.CGImageGetWidth(image);
            var srcH = (int)MacDisplayNative.CGImageGetHeight(image);
            if (srcW <= 0 || srcH <= 0) return null;

            var (outW, outH) = Fit(srcW, srcH, maxEdge);
            var encode = image;
            if (outW != srcW || outH != srcH || drawCursor)
            {
                double cx = 0, cy = 0;
                var hasCursor = drawCursor && TryCursorInImage(displayId, srcW, srcH, outW, outH, out cx, out cy);
                rendered = Render(image, outW, outH, hasCursor, cx, cy);
                if (rendered == IntPtr.Zero) return null;
                encode = rendered;
            }

            var quality = jpegQuality <= 0 ? 1.0 : Math.Clamp(jpegQuality, 1, 100) / 100.0;
            var jpeg = EncodeJpeg(encode, quality);
            return jpeg == null ? null : new Frame(jpeg, outW, outH);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (rendered != IntPtr.Zero) MacDisplayNative.CGImageRelease(rendered);
            if (image != IntPtr.Zero) MacDisplayNative.CGImageRelease(image);
        }
    }

    public static RawFrame? CaptureBgra(uint displayId, int maxEdge, bool drawCursor)
    {
        if (!AccessibilityPermission.IsMacOS || displayId == 0) return null;

        IntPtr image = IntPtr.Zero;
        IntPtr ctx = IntPtr.Zero;
        try
        {
            image = MacDisplayNative.CGDisplayCreateImage(displayId);
            if (image == IntPtr.Zero) return null;

            var srcW = (int)MacDisplayNative.CGImageGetWidth(image);
            var srcH = (int)MacDisplayNative.CGImageGetHeight(image);
            if (srcW <= 0 || srcH <= 0) return null;

            var (outW, outH) = Fit(srcW, srcH, maxEdge);
            outW &= ~1;
            outH &= ~1;
            if (outW < 2 || outH < 2) return null;

            double cx = 0, cy = 0;
            var hasCursor = drawCursor && TryCursorInImage(displayId, srcW, srcH, outW, outH, out cx, out cy);
            var space = MacDisplayNative.CGColorSpaceCreateDeviceRGB();
            if (space == IntPtr.Zero) return null;
            var info = MacDisplayNative.kCGBitmapByteOrder32Little | MacDisplayNative.kCGImageAlphaPremultipliedFirst;
            ctx = MacDisplayNative.CGBitmapContextCreate(
                IntPtr.Zero, (nuint)outW, (nuint)outH, 8, (nuint)(outW * 4), space, info);
            MacDisplayNative.CGColorSpaceRelease(space);
            if (ctx == IntPtr.Zero) return null;

            MacDisplayNative.CGContextTranslateCTM(ctx, 0, outH);
            MacDisplayNative.CGContextScaleCTM(ctx, 1, -1);
            MacDisplayNative.CGContextDrawImage(ctx, new MacDisplayNative.CGRect
            {
                Origin = new MacDisplayNative.CGPoint(),
                Size = new MacDisplayNative.CGSize { Width = outW, Height = outH }
            }, image);
            if (hasCursor)
                DrawArrowCursor(ctx, cx, cy);

            var ptr = MacDisplayNative.CGBitmapContextGetData(ctx);
            var stride = (int)MacDisplayNative.CGBitmapContextGetBytesPerRow(ctx);
            if (ptr == IntPtr.Zero || stride < outW * 4) return null;
            var bgra = new byte[stride * outH];
            Marshal.Copy(ptr, bgra, 0, bgra.Length);
            return new RawFrame(bgra, outW, outH, stride);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ctx != IntPtr.Zero) MacDisplayNative.CGContextRelease(ctx);
            if (image != IntPtr.Zero) MacDisplayNative.CGImageRelease(image);
        }
    }

    private static (int W, int H) Fit(int w, int h, int maxEdge)
    {
        if (maxEdge <= 0) return (w, h);
        var longEdge = Math.Max(w, h);
        if (longEdge <= maxEdge) return (w, h);
        var scale = maxEdge / (double)longEdge;
        return (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
    }

    private static bool TryCursorInImage(uint displayId, int srcW, int srcH, int outW, int outH, out double x, out double y)
    {
        x = y = 0;
        try
        {
            using var probe = new CursorEvent(CgEventNative.CGEventCreate(IntPtr.Zero));
            if (probe.Ptr == IntPtr.Zero) return false;
            var loc = CgEventNative.CGEventGetLocation(probe.Ptr);
            var bounds = MacDisplayNative.CGDisplayBounds(displayId);
            if (bounds.Size.Width < 1 || bounds.Size.Height < 1) return false;
            if (loc.X < bounds.Origin.X || loc.Y < bounds.Origin.Y
                || loc.X >= bounds.Origin.X + bounds.Size.Width
                || loc.Y >= bounds.Origin.Y + bounds.Size.Height)
                return false;

            var nx = (loc.X - bounds.Origin.X) / bounds.Size.Width;
            var ny = (bounds.Origin.Y + bounds.Size.Height - loc.Y) / bounds.Size.Height;
            x = nx * outW;
            y = ny * outH;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static IntPtr Render(IntPtr source, int width, int height, bool cursor, double cx, double cy)
    {
        var space = MacDisplayNative.CGColorSpaceCreateDeviceRGB();
        if (space == IntPtr.Zero) return IntPtr.Zero;
        var info = MacDisplayNative.kCGBitmapByteOrder32Little | MacDisplayNative.kCGImageAlphaPremultipliedFirst;
        var ctx = MacDisplayNative.CGBitmapContextCreate(
            IntPtr.Zero, (nuint)width, (nuint)height, 8, (nuint)(width * 4), space, info);
        MacDisplayNative.CGColorSpaceRelease(space);
        if (ctx == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            MacDisplayNative.CGContextTranslateCTM(ctx, 0, height);
            MacDisplayNative.CGContextScaleCTM(ctx, 1, -1);
            MacDisplayNative.CGContextDrawImage(ctx, new MacDisplayNative.CGRect
            {
                Origin = new MacDisplayNative.CGPoint(),
                Size = new MacDisplayNative.CGSize { Width = width, Height = height }
            }, source);
            if (cursor)
                DrawArrowCursor(ctx, cx, cy);

            return MacDisplayNative.CGBitmapContextCreateImage(ctx);
        }
        finally
        {
            MacDisplayNative.CGContextRelease(ctx);
        }
    }

    /// <summary>软件箭头光标（CG 帧不含系统指针；对标 Win DrawIconEx / Linux XFixes）。</summary>
    private static void DrawArrowCursor(IntPtr ctx, double cx, double cy)
    {
        // 与 Android VirtualCursorOverlay / Linux X11 fallback 同形
        ReadOnlySpan<(double X, double Y)> tip =
        [
            (0, 0), (0, 17), (4, 13), (7, 20), (10, 18), (7, 11), (12, 11)
        ];

        MacDisplayNative.CGContextBeginPath(ctx);
        MacDisplayNative.CGContextMoveToPoint(ctx, cx + tip[0].X, cy + tip[0].Y);
        for (var i = 1; i < tip.Length; i++)
            MacDisplayNative.CGContextAddLineToPoint(ctx, cx + tip[i].X, cy + tip[i].Y);
        MacDisplayNative.CGContextClosePath(ctx);
        MacDisplayNative.CGContextSetRGBFillColor(ctx, 1, 1, 1, 1);
        MacDisplayNative.CGContextFillPath(ctx);

        MacDisplayNative.CGContextBeginPath(ctx);
        MacDisplayNative.CGContextMoveToPoint(ctx, cx + tip[0].X, cy + tip[0].Y);
        for (var i = 1; i < tip.Length; i++)
            MacDisplayNative.CGContextAddLineToPoint(ctx, cx + tip[i].X, cy + tip[i].Y);
        MacDisplayNative.CGContextClosePath(ctx);
        MacDisplayNative.CGContextSetRGBStrokeColor(ctx, 0.08, 0.08, 0.08, 1);
        MacDisplayNative.CGContextSetLineWidth(ctx, 1.1);
        MacDisplayNative.CGContextStrokePath(ctx);
    }

    private static byte[]? EncodeJpeg(IntPtr image, double quality)
    {
        var type = MacDisplayNative.CFStringCreateWithCString(IntPtr.Zero, "public.jpeg", MacDisplayNative.kCFStringEncodingUTF8);
        var key = MacDisplayNative.CFStringCreateWithCString(
            IntPtr.Zero, "kCGImageDestinationLossyCompressionQuality", MacDisplayNative.kCFStringEncodingUTF8);
        var q = quality;
        var number = MacDisplayNative.CFNumberCreate(IntPtr.Zero, MacDisplayNative.kCFNumberFloat64Type, ref q);
        var data = MacDisplayNative.CFDataCreateMutable(IntPtr.Zero, 0);
        IntPtr dest = IntPtr.Zero;
        IntPtr props = IntPtr.Zero;
        try
        {
            if (type == IntPtr.Zero || data == IntPtr.Zero) return null;
            if (key != IntPtr.Zero && number != IntPtr.Zero)
            {
                props = MacDisplayNative.CFDictionaryCreate(
                    IntPtr.Zero, [key], [number], 1, IntPtr.Zero, IntPtr.Zero);
            }

            dest = MacDisplayNative.CGImageDestinationCreateWithData(data, type, 1, IntPtr.Zero);
            if (dest == IntPtr.Zero) return null;
            MacDisplayNative.CGImageDestinationAddImage(dest, image, props);
            if (!MacDisplayNative.CGImageDestinationFinalize(dest)) return null;
            var len = MacDisplayNative.CFDataGetLength(data);
            if (len <= 0) return null;
            var ptr = MacDisplayNative.CFDataGetBytePtr(data);
            if (ptr == IntPtr.Zero) return null;
            var jpeg = new byte[len];
            Marshal.Copy(ptr, jpeg, 0, (int)len);
            return jpeg;
        }
        finally
        {
            if (dest != IntPtr.Zero) MacDisplayNative.CFRelease(dest);
            if (props != IntPtr.Zero) MacDisplayNative.CFRelease(props);
            if (number != IntPtr.Zero) MacDisplayNative.CFRelease(number);
            if (key != IntPtr.Zero) MacDisplayNative.CFRelease(key);
            if (type != IntPtr.Zero) MacDisplayNative.CFRelease(type);
            if (data != IntPtr.Zero) MacDisplayNative.CFRelease(data);
        }
    }

    private sealed class CursorEvent : IDisposable
    {
        public IntPtr Ptr { get; }
        public CursorEvent(IntPtr ptr) => Ptr = ptr;
        public void Dispose()
        {
            if (Ptr != IntPtr.Zero)
            {
                try { CgEventNative.CFRelease(Ptr); } catch { /* ignore */ }
            }
        }
    }
}
